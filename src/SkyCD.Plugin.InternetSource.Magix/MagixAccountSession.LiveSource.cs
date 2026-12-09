using Avalonia.Controls;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession
{
    private const string FolderType = "magix.account";
    private const string AccountIdSetting = "skycd.magix_account_id";
    private MagixSnapshot? pendingAccount;

    public LiveSourceType Type => LiveSourceType.InternetSource;

    public IReadOnlyCollection<string> SupportedFolderTypes { get; } = [FolderType];

    public Task<PluginConfigurationPage?> GetFormFieldsForCreateAsync(string folderType, string? catalogPath,
        string? catalogParentId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(folderType);
        if (folderType != FolderType)
        {
            return Task.FromResult<PluginConfigurationPage?>(null);
        }

        var useAnotherAccount = new CheckBox { Content = "Sign in with a different MAGIX account" };
        return Task.FromResult<PluginConfigurationPage?>(new(() => useAnotherAccount, async token =>
        {
            token.ThrowIfCancellationRequested();
            var current = snapshotStore.Read(token);
            var connection = current is { BrowserState: not null } && useAnotherAccount.IsChecked != true
                ? new MagixSignInResult(true, current.AccountId)
                : await SignInAsync(null, token, stageForNewSource: true);
            return connection is { Success: true, AccountId: { } accountId }
                ? new PluginConfigurationResult
                {
                    Success = true,
                    Settings = new Dictionary<string, string?> { [AccountIdSetting] = accountId },
                }
                : new PluginConfigurationResult { Success = false, Canceled = connection is null, Error = connection?.Error };
        }));
    }

    public async Task RegisterAsync(CatalogRecord folder, ICatalogMediaToken token, CancellationToken cancellationToken)
    {
        if (folder.Properties.GetValueOrDefault(AccountIdSetting) is not string accountId ||
            !Guid.TryParseExact(accountId, "N", out _))
        {
            return;
        }

        MagixSnapshot? snapshot;
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (pendingAccount is { } pending && pending.AccountId == accountId)
            {
                snapshotStore.Save(pending, cancellationToken);
                pendingAccount = null;
                snapshot = pending;
            }
            else
            {
                snapshot = snapshotStore.Read(cancellationToken, accountId);
                if (networkAvailability.IsOnline && snapshot is { BrowserState: { } state })
                {
                    snapshot = await RefreshSnapshotAsync(snapshot, state, cancellationToken, selectAccount: false)
                        .ConfigureAwait(false);
                }
            }
        }
        finally
        {
            Gate.Release();
        }

        if (snapshot?.ProductDetails is not { } products)
        {
            return;
        }

        using var session = new MagixRemoteSession("/" + accountId, products);
        var records = session.ListDirectory("/" + accountId);
        var activeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            if (record.Properties?.GetValueOrDefault("AccountRecordId") is not string recordId)
            {
                continue;
            }

            activeIds.Add(recordId);
            await catalog.UpsertAsync(token,
                new CatalogRecord(recordId, record.Name, CatalogRecordKind.File) { Properties = record.Properties },
                cancellationToken).ConfigureAwait(false);
        }

        await foreach (var record in catalog.ReadDocumentsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (record.ParentId == folder.Id &&
                record.Properties.GetValueOrDefault("AccountProvider") is "magix" &&
                record.Properties.GetValueOrDefault("AccountRecordId") is string recordId && !activeIds.Contains(recordId))
            {
                await catalog.DeleteAsync(token, recordId, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public Task UnregisterAsync(ICatalogMediaToken token, CancellationToken cancellationToken) => Task.CompletedTask;
}
