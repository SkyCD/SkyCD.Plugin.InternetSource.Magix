using System.Collections.Concurrent;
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
    private readonly ConcurrentDictionary<string, (ICatalogMediaToken Token, string AccountId)> registered = new(StringComparer.Ordinal);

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

            var transferPath = "/" + folder.Id + "/" + recordId;
            activeIds.Add(transferPath);
            await catalog.UpsertAsync(token,
                new CatalogRecord(transferPath, record.Name, CatalogRecordKind.File) { Properties = record.Properties },
                cancellationToken).ConfigureAwait(false);
        }

        await foreach (var record in catalog.ReadDocumentsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (record.ParentId == folder.Id &&
                record.Properties.GetValueOrDefault("AccountProvider") is "magix" &&
                record.Properties.GetValueOrDefault("AccountRecordId") is string recordId)
            {
                var transferPath = "/" + folder.Id + "/" + recordId;
                if (!activeIds.Contains(transferPath))
                {
                    await catalog.DeleteAsync(token, transferPath, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        registered[folder.Id] = (token, accountId);
    }

    public Task UnregisterAsync(ICatalogMediaToken token, CancellationToken cancellationToken)
    {
        foreach (var registration in registered)
        {
            if (ReferenceEquals(registration.Value.Token, token))
            {
                registered.TryRemove(registration);
            }
        }

        return Task.CompletedTask;
    }
}
