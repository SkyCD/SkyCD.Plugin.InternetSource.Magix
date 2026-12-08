using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Services;
using SkyCD.SDK.Capabilities.Storage;
using SkyCD.SDK.Capabilities.Provisioning;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Accounts;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed class MagixAccountSession : IAccountCatalogSession, IRequiredPluginConsumer
{
    private static readonly SemaphoreSlim Gate = new(1);
    private const string Provider = "magix";
    public string ProviderId => Provider;

    private const string SessionProperty = "skycd.magix_session";

    public string[] SecretPropertiesNames => [SessionProperty];

    private readonly IPluginIconResolver iconResolver;
    private readonly INetworkAvailability networkAvailability;
    private readonly IEncryptedPropertyService protectedProperties;
    private readonly MagixSnapshotStore snapshotStore;
    private IBrowserSignIn? browser;

    string IRequiredPluginConsumer.ProviderId => MagixServiceCenter.BrowserPluginId;

    public void InitializeRequiredPlugin(IPluginServiceContainer? provider) =>
        browser = provider?.GetService<IBrowserSignIn>();

    public MagixAccountSession(IPluginIconResolver iconResolver, INetworkAvailability networkAvailability,
        IPluginDataStorage storage, IEncryptedPropertyService protectedProperties)
    {
        this.iconResolver = iconResolver;
        this.networkAvailability = networkAvailability;
        this.protectedProperties = protectedProperties;
        snapshotStore = new MagixSnapshotStore(storage, protectedProperties);
    }

    public object Icon => iconResolver.ResolvePluginIcon<MagixAccountSession>();

    public async Task<AccountConnectionResult> ConnectAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (!networkAvailability.IsOnline)
            {
                return SignInFailure("MAGIX sign-in is unavailable while offline.");
            }

            MagixServiceCenter.ConnectedAccount? connection;
            try
            {
                connection = await MagixServiceCenter.ConnectAsync(browser ?? throw new MagixBrowserPluginException(), cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return SignInFailure(exception is MagixBrowserPluginException or MagixServiceCenterException
                    ? exception.Message
                    : $"SkyCD could not complete the MAGIX browser handoff ({exception.GetType().Name}).");
            }

            if (connection is not { } signedIn)
            {
                return SignInFailure("MAGIX sign-in is required.");
            }

            try
            {
                var previous = snapshotStore.Read(cancellationToken);
                var id = previous?.AccountFingerprint == signedIn.Fingerprint ? previous.AccountId : Guid.NewGuid().ToString("N");
                snapshotStore.Save(new MagixSnapshot(id, signedIn.Fingerprint, signedIn.State,
                    DateTimeOffset.UtcNow, signedIn.Names, signedIn.Products, signedIn.Email), cancellationToken);
                return new AccountConnectionResult { Success = true, AccountId = id };
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return SignInFailure($"SkyCD could not save the encrypted MAGIX session ({exception.GetType().Name}).");
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    private static AccountConnectionResult SignInFailure(string message) => new()
    {
        Success = false,
        Error = message
    };

    public async Task<AccountSessionStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        MagixSnapshot? snapshot;
        try
        {
            snapshot = snapshotStore.Read(cancellationToken);
        }
        finally
        {
            Gate.Release();
        }

        return BuildStatus(snapshot);
    }

    private static AccountSessionStatus BuildStatus(MagixSnapshot? snapshot) =>
        new()
        {
            ProviderId = Provider,
            DisplayName = "MAGIX",
            AccountId = snapshot?.AccountId ?? string.Empty,
            AccountEmail = snapshot is null ? null : snapshot.AccountEmail ?? "MAGIX Service Center",
            IsConnected = snapshot?.BrowserState is not null,
            LastSyncedUtc = snapshot?.SyncedAt,
            Products = snapshot?.ProductNames.Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(name => new AccountOwnedProduct
                {
                    Id = RecordId(name),
                    Product = name,
                    Status = "active"
                }).ToArray() ?? []
        };

    public async Task SyncAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            EnsureRefreshAvailable();
            if (snapshotStore.Read(cancellationToken) is not { BrowserState: { } state } snapshot)
            {
                return;
            }

            var (names, renewedState, products) = await MagixHttpRefresh.ReadAsync(state, cancellationToken);
            var next = names is null
                ? snapshot with { BrowserState = null }
                : snapshot with
                {
                    BrowserState = renewedState,
                    SyncedAt = DateTimeOffset.UtcNow,
                    ProductNames = names,
                    ProductDetails = products
                };
            snapshotStore.Save(next, cancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<IReadOnlyDictionary<string, AccountCatalogProduct>> GetCatalogProductsAsync(string accountId,
        CancellationToken cancellationToken = default)
    {
        var products = await ReadProductDetailsAsync(accountId, cancellationToken);
        return BuildCatalogProducts(products);
    }

    private static IReadOnlyDictionary<string, AccountCatalogProduct> BuildCatalogProducts(MagixProductDetails[] products) =>
        products.GroupBy(product => RecordId(product.Name), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => new AccountCatalogProduct(
                group.Select(product => product.SerialNumber).FirstOrDefault(serial => serial is not null),
                group.SelectMany(product => product.Downloads).DistinctBy(download => download.Url).ToArray()),
                StringComparer.Ordinal);

    public async Task<string?> ExportFolderConnectionAsync(string accountId, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            var snapshot = snapshotStore.Read(cancellationToken);
            return snapshot?.AccountId == accountId && snapshot.BrowserState is { } state
                ? ProtectFolderState(state)
                : null;
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<AccountCatalogRefresh?> RefreshFolderAsync(string accountId, string encryptedConnection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureRefreshAvailable();
        var state = ReadFolderState(encryptedConnection);
        if (state is null)
        {
            return null;
        }

        var (names, renewedState, products) = await MagixHttpRefresh.ReadAsync(state, cancellationToken);
        if (names is null || renewedState is null || products is null)
        {
            return null;
        }

        var snapshot = new MagixSnapshot(accountId, string.Empty, renewedState, DateTimeOffset.UtcNow, names);
        return new AccountCatalogRefresh(BuildStatus(snapshot), ProtectFolderState(renewedState),
            BuildCatalogProducts(products));
    }

    private void EnsureRefreshAvailable()
    {
        if (!networkAvailability.IsOnline)
        {
            throw new MagixOfflineException();
        }
    }

    private string? ReadFolderState(string connection)
    {
        if (!protectedProperties.IsPropertyEncrypted(connection))
        {
            return null;
        }

        var value = protectedProperties.Parse(SessionProperty, connection);
        return ReferenceEquals(value, connection) ? null : value as string;
    }

    private string ProtectFolderState(string state)
    {
        var value = protectedProperties.Prepare(SessionProperty, state);
        return protectedProperties.IsPropertyEncrypted(value) && value is string encrypted
            ? encrypted
            : throw new MagixProtectedPropertyException(SessionProperty);
    }

    private static string RecordId(string product) => AccountNormalization.BuildId(Provider, "license", product);

    private async Task<MagixProductDetails[]> ReadProductDetailsAsync(string accountId,
        CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            var snapshot = snapshotStore.Read(cancellationToken);
            return snapshot?.AccountId == accountId ? snapshot.ProductDetails ?? [] : [];
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task EndImportSessionAsync(string accountId)
    {
        await Gate.WaitAsync();
        try
        {
            if (snapshotStore.Read(CancellationToken.None) is { BrowserState: not null } snapshot &&
                string.Equals(snapshot.AccountId, accountId, StringComparison.Ordinal))
            {
                snapshotStore.Save(snapshot with { BrowserState = null }, CancellationToken.None);
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            snapshotStore.Delete();
        }
        finally
        {
            Gate.Release();
        }
    }
}
