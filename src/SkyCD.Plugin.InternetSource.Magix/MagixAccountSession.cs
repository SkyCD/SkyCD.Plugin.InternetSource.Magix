using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Services;
using SkyCD.SDK.Capabilities.Storage;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed class MagixAccountSession : IAccountSession, IHasSecretProperties, IRemoteCatalogConnectorProvider, IRemoteCatalogConnector
{
    private static readonly SemaphoreSlim Gate = new(1);
    private const string Provider = "magix";

    private const string SessionProperty = "skycd.magix_session";

    public string[] SecretPropertiesNames => [SessionProperty];

    private readonly IPluginIconResolver iconResolver;
    private readonly INetworkAvailability networkAvailability;
    private readonly MagixSnapshotStore snapshotStore;

    public MagixAccountSession(IPluginIconResolver iconResolver, INetworkAvailability networkAvailability,
        IPluginDataStorage storage, IEncryptedPropertyService protectedProperties)
    {
        this.iconResolver = iconResolver;
        this.networkAvailability = networkAvailability;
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
                connection = await MagixServiceCenter.ConnectAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return SignInFailure(exception is MagixBrowserException or MagixServiceCenterException
                    ? exception.Message
                    : $"SkyCD could not complete the MAGIX sign-in ({exception.GetType().Name}).");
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
                    Id = MagixRemoteSession.RecordId(name),
                    Product = name,
                    Status = "active"
                }).ToArray() ?? []
        };

    public async Task SyncAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (!networkAvailability.IsOnline)
            {
                throw new RemoteConnectionException(Provider, "MAGIX Service Center");
            }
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

    public IReadOnlyList<IRemoteCatalogConnector> Connectors => [this];

    public string Scheme => Provider;
    public int DefaultPort => 443;
    public RemoteTlsMode DefaultTlsMode => RemoteTlsMode.Implicit;
    public StringComparer PathComparer => StringComparer.Ordinal;

    public string NormalizePath(string? path) => string.IsNullOrEmpty(path) ? "/" : path;

    public bool CanConfirmCredentials(RemoteCredentials credentials) =>
        !credentials.Anonymous && Guid.TryParseExact(credentials.Username, "N", out _);

    public (string Username, string Password) ResolveCredentials(RemoteCredentials credentials) =>
        CanConfirmCredentials(credentials)
            ? (credentials.Username!, credentials.Password ?? string.Empty)
            : throw new RemoteAuthenticationException(Provider);

    public RemoteConnectionException ConnectionFailed(RemoteLocation location, Exception? cause = null,
        string? detail = null) => new(Provider, location.PublicUrl, cause, detail);

    public IRemoteCatalogSession Connect(RemoteLocation location, RemoteCredentials credentials,
        CancellationToken cancellationToken)
    {
        if (location.Host != "account" || location.Port != DefaultPort || location.Path != "/" ||
            location.TlsMode != DefaultTlsMode || !networkAvailability.IsOnline)
        {
            throw ConnectionFailed(location);
        }

        var (accountId, state) = ResolveCredentials(credentials);
        if (state.Length == 0)
        {
            Gate.Wait(cancellationToken);
            try
            {
                if (snapshotStore.Read(cancellationToken) is not { BrowserState: { } saved } snapshot ||
                    snapshot.AccountId != accountId)
                {
                    throw new RemoteAuthenticationException(Provider);
                }

                state = saved;
            }
            finally
            {
                Gate.Release();
            }
        }

        try
        {
            var (_, renewedState, products) = MagixHttpRefresh.ReadAsync(state, cancellationToken).GetAwaiter().GetResult();
            if (renewedState is null || products is null)
            {
                throw new RemoteAuthenticationException(Provider);
            }

            return new MagixRemoteSession(accountId, renewedState, products);
        }
        catch (MagixServiceCenterException exception)
        {
            throw ConnectionFailed(location, exception);
        }
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (snapshotStore.Read(cancellationToken) is { } snapshot)
            {
                snapshotStore.Save(snapshot with
                {
                    BrowserState = null,
                    ProductDetails = null,
                    ProductNames = [],
                    AccountEmail = null
                }, cancellationToken);
            }
            else
            {
                snapshotStore.Delete();
            }
        }
        finally
        {
            Gate.Release();
        }
    }
}
