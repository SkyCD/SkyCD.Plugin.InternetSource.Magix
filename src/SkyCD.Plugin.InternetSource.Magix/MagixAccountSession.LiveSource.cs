using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Plugin.InternetSource.Magix.Configuration;
using SkyCD.SDK.Database.Catalog.Properties;
using System.Collections.Concurrent;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.Plugin.InternetSource.Magix.Views;

using SkyCD.SDK.UI.Configuration;
using SkyCD.SDK.Sources.Live.Configuration;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession
{
    private const string FolderType = "magix.account";
    private static readonly string AccountIdSetting = JsonNamingPolicy.CamelCase.ConvertName(nameof(MagixSourceConfiguration.AccountId));
    private static readonly string AccountFingerprintSetting = JsonNamingPolicy.CamelCase.ConvertName(nameof(MagixSourceConfiguration.AccountFingerprint));
    private static readonly string SessionSetting = JsonNamingPolicy.CamelCase.ConvertName(nameof(MagixSourceConfiguration.Session));
    private readonly ConcurrentDictionary<string, RegisteredAccount> registered = new(StringComparer.Ordinal);


    public System.Type ConfigurationModelType => typeof(MagixSourceConfiguration);

    public IReadOnlyCollection<string> SupportedFolderTypes { get; } = [FolderType];

    public Task<ILiveSourceConfigurationArea> CreateConfigurationAreaAsync(string folderType, string? catalogPath,
        string? catalogParentId, ILiveSourceConfigurationModel? initialConfiguration,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (folderType != FolderType) throw new ArgumentOutOfRangeException(nameof(folderType), folderType, "Unsupported source type.");
        var existingAccounts = snapshotStore.ReadAccounts(cancellationToken)
            .Where(snapshot => snapshot.BrowserState is not null).ToArray();
        var current = snapshotStore.Read(cancellationToken);
        var choices = existingAccounts.Select((snapshot, index) => new AccountChoice(snapshot.AccountId,
                snapshot.AccountEmail ?? $"MAGIX account {index + 1}"))
            .Append(new AccountChoice(null, "Sign in to a MAGIX account")).ToArray();
        var initial = initialConfiguration as MagixSourceConfiguration;
        var selected = Array.FindIndex(choices, choice => choice.Id == (initial?.AccountId ?? current?.AccountId));
        var picker = new MagixAccountPicker { ItemsSource = choices, SelectedIndex = selected >= 0 ? selected : 0 };
        return Task.FromResult<ILiveSourceConfigurationArea>(new ConfigurationArea(this, picker, initial));
    }

    private sealed class ConfigurationArea(MagixAccountSession owner, MagixAccountPicker picker,
        MagixSourceConfiguration? initial) : ILiveSourceConfigurationArea
    {
        private readonly object? originalSelection = picker.SelectedItem;
        private MagixSourceConfiguration configuration = initial ?? new();
        public object Content => picker;
        public bool IsChanged => !Equals(originalSelection, picker.SelectedItem);
        public ILiveSourceConfigurationModel Configuration => configuration;
        public void Dispose() { }
        public async Task<bool> ValidateAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Avalonia.Controls.DataValidationErrors.SetErrors(picker, null);
            var choice = picker.SelectedItem as AccountChoice;
            var connection = choice?.Id is { } id
                ? owner.snapshotStore.Read(cancellationToken, id) is { BrowserState: not null }
                    ? new MagixSignInResult(true, id)
                    : SignInFailure(owner.Text("message.magix.account_required", "Select a signed-in MAGIX account."))
                : await owner.SignInAsync(null, cancellationToken);
            if (connection is { Success: true, AccountId: { } accountId } &&
                owner.snapshotStore.Read(cancellationToken, accountId) is { BrowserState: not null } snapshot)
            {
                configuration = new MagixSourceConfiguration
                {
                    AccountId = accountId,
                    AccountFingerprint = snapshot.AccountFingerprint,
                    Session = snapshot.BrowserState,
                    IsEnabled = initial?.IsEnabled ?? true
                };
                return true;
            }
            if (connection?.Error is { } error) Avalonia.Controls.DataValidationErrors.SetErrors(picker, new[] { error });
            return false;
        }
    }

    private sealed record AccountChoice(string? Id, string Label);

    public async Task RegisterAsync(CatalogItem folder, CancellationToken cancellationToken)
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
                    await PersistSessionAsync(folder.Id, snapshot.BrowserState, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            Gate.Release();
        }

        if (snapshot.ProductDetails is { } products)
        {
            await PublishProductsAsync(folder.Id, accountId, products, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        registered[folder.Id] = new RegisteredAccount(accountId);
    }

    private async Task PersistSessionAsync(string folderId, string? state,
        CancellationToken cancellationToken)
    {
        using var repository = catalog.Active;
        await repository.Items.UpsertAsync(new CatalogItem(folderId, string.Empty, CatalogItemKind.Folder)
        {
            Properties = new PropertiesCollection
            {
                [KnownPropertyKeys.LiveSourceConfiguration] = new Dictionary<string, object?> { [SessionSetting] = state }
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task PublishProductsAsync(string folderId, string accountId, MagixProductDetails[] products,
        CancellationToken cancellationToken)
    {
        var installerIcon = products.Length > 0
            ? await MagixInstallerArtwork.GetAsync(networkAvailability.IsOnline, cancellationToken).ConfigureAwait(false)
            : null;
        using var session = new MagixRemoteSession("/" + accountId, products, installerIcon);
        var records = session.ListDirectory("/" + accountId);
        using var repository = catalog.Active;
        var activeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            var transferPath = "/" + folderId + "/" + Path.GetFileName(record.FullName);
            activeIds.Add(transferPath);
            const string pluginId = "SkyCD.Plugin.InternetSource.Magix";
            var identity = $"4:live{pluginId.Length}:{pluginId}{folderId.Length}:{folderId}{transferPath.Length}:{transferPath}";
            var itemId = "source-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
            await repository.Items.UpsertAsync(new CatalogItem(itemId, record.Name, CatalogItemKind.File)
            {
                ParentId = folderId,
                Properties = new PropertiesCollection(record.Properties ?? new Dictionary<string, object?>())
                {
                    [KnownPropertyKeys.LiveSourceRecordId] = transferPath
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        await foreach (var record in repository.Items.GetAll(cancellationToken).ConfigureAwait(false))
        {
            if (record.ParentId == folderId &&
                record.Properties.GetValueOrDefault(MagixRemoteSession.RecordIdProperty) is string recordId)
            {
                var transferPath = "/" + folderId + "/" + recordId;
                if (!activeIds.Contains(transferPath))
                {
                    await repository.Items.DeleteAsync(record.Id, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    public Task UnregisterAsync(string folderId, CancellationToken cancellationToken)
    {
        registered.TryRemove(folderId, out _);
        return Task.CompletedTask;
    }

    private sealed record RegisteredAccount(string AccountId);
}
