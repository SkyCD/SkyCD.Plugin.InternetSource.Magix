using System.Text.Json;
using SkyCD.Plugin.InternetSource.Magix.Configuration;
using SkyCD.SDK.Properties;
using System.Collections.Concurrent;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.Plugin.InternetSource.Magix.Views;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession
{
    private const string FolderType = "magix.account";
    private static readonly string AccountIdSetting = JsonNamingPolicy.CamelCase.ConvertName(nameof(MagixSourceConfiguration.AccountId));
    private static readonly string AccountFingerprintSetting = JsonNamingPolicy.CamelCase.ConvertName(nameof(MagixSourceConfiguration.AccountFingerprint));
    private static readonly string SessionSetting = JsonNamingPolicy.CamelCase.ConvertName(nameof(MagixSourceConfiguration.Session));
    private readonly ConcurrentDictionary<string, (ICatalogMediaToken Token, string AccountId)> registered = new(StringComparer.Ordinal);

    public LiveSourceType Type => LiveSourceType.InternetSource;

    public System.Type ConfigurationModelType => typeof(MagixSourceConfiguration);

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

        var existingAccounts = snapshotStore.ReadAccounts(cancellationToken)
            .Where(snapshot => snapshot.BrowserState is not null)
            .ToArray();
        var current = snapshotStore.Read(cancellationToken);
        var choices = existingAccounts
            .Select((snapshot, index) => new AccountChoice(snapshot.AccountId,
                snapshot.AccountEmail ?? $"MAGIX account {index + 1}"))
            .Append(new AccountChoice(null, "Sign in to a MAGIX account"))
            .ToArray();
        var selected = Array.FindIndex(choices, choice => current is not null && choice.Id == current.AccountId);
        var picker = new MagixAccountPicker
        {
            ItemsSource = choices,
            SelectedIndex = selected >= 0 ? selected : 0
        };
        return Task.FromResult<PluginConfigurationPage?>(new(() => picker, async token =>
        {
            token.ThrowIfCancellationRequested();
            var choice = picker.SelectedItem as AccountChoice;
            var connection = choice?.Id is { } id
                ? snapshotStore.Read(token, id) is { BrowserState: not null }
                    ? new MagixSignInResult(true, id)
                    : SignInFailure(Text("message.magix.account_required", "Select a signed-in MAGIX account."))
                : await SignInAsync(null, token);
            return connection is { Success: true, AccountId: { } accountId } &&
                snapshotStore.Read(token, accountId) is { BrowserState: not null } snapshot
                ? new PluginConfigurationResult
                {
                    Success = true,
                    Settings = new Dictionary<string, string?>
                    {
                        [AccountIdSetting] = accountId,
                        [AccountFingerprintSetting] = snapshot.AccountFingerprint,
                        [SessionSetting] = snapshot.BrowserState,
                        ["isEnabled"] = bool.TrueString,
                    },
                }
                : new PluginConfigurationResult { Success = false, Canceled = connection is null, Error = connection?.Error };
        }));
    }

    private sealed record AccountChoice(string? Id, string Label);

    public async Task RegisterAsync(CatalogRecord folder, ICatalogMediaToken token, CancellationToken cancellationToken)
    {
        var configuration = folder.Properties.GetValue<MagixSourceConfiguration>(KnownPropertyKeys.LiveSourceConfiguration);
        if (configuration is null ||
            configuration.AccountId is not string accountId ||
            !Guid.TryParseExact(accountId, "N", out _) ||
            configuration.AccountFingerprint is not { Length: > 0 } fingerprint)
        {
            return;
        }

        MagixSnapshot snapshot;
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var cached = snapshotStore.Read(cancellationToken, accountId);
            snapshot = cached is { } && cached.AccountFingerprint == fingerprint
                ? cached with { BrowserState = configuration.Session }
                : new MagixSnapshot(accountId, fingerprint, configuration.Session, DateTimeOffset.UtcNow, []);
            snapshotStore.Save(snapshot, cancellationToken, selectAccount: false);
            if (networkAvailability.IsOnline && configuration.IsEnabled && snapshot.BrowserState is { } state)
            {
                snapshot = await RefreshSnapshotAsync(snapshot, state, cancellationToken, selectAccount: false)
                    .ConfigureAwait(false);
                if (snapshot.BrowserState != configuration.Session)
                {
                    await PersistSessionAsync(folder.Id, token, snapshot.BrowserState, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            Gate.Release();
        }

        if (snapshot.ProductDetails is { } products)
        {
            await PublishProductsAsync(folder.Id, accountId, products, token, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        registered[folder.Id] = (token, accountId);
    }

    private async Task PersistSessionAsync(string folderId, ICatalogMediaToken token, string? state,
        CancellationToken cancellationToken)
    {
        using var repository = catalog.GetCatalogRepository();
        await repository.UpsertAsync(token, new CatalogRecord(folderId, string.Empty, CatalogRecordKind.Folder)
        {
            Properties = new PropertiesCollection
            {
                [KnownPropertyKeys.LiveSourceConfiguration] = new Dictionary<string, object?> { [SessionSetting] = state }
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task PublishProductsAsync(string folderId, string accountId, MagixProductDetails[] products,
        ICatalogMediaToken token, CancellationToken cancellationToken)
    {
        using var session = new MagixRemoteSession("/" + accountId, products);
        var records = session.ListDirectory("/" + accountId);
        using var repository = catalog.GetCatalogRepository();
        var activeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            var transferPath = "/" + folderId + "/" + Path.GetFileName(record.FullName);
            activeIds.Add(transferPath);
            await repository.UpsertAsync(token,
                new CatalogRecord(transferPath, record.Name, CatalogRecordKind.File) { Properties = new SkyCD.SDK.Properties.PropertiesCollection(record.Properties ?? new Dictionary<string, object?>()) },
                cancellationToken).ConfigureAwait(false);
        }

        await foreach (var record in repository.ReadDocumentsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (record.ParentId == folderId &&
                record.Properties.GetValueOrDefault(MagixRemoteSession.RecordIdProperty) is string recordId)
            {
                var transferPath = "/" + folderId + "/" + recordId;
                if (!activeIds.Contains(transferPath))
                {
                    await repository.DeleteAsync(token, transferPath, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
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
