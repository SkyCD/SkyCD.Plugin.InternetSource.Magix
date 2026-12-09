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
        IPluginDocumentService storage, IEncryptedPropertyService protectedProperties)
    {
        this.iconResolver = iconResolver;
        this.networkAvailability = networkAvailability;
        snapshotStore = new MagixSnapshotStore(storage, protectedProperties);
    }

    public object Icon => iconResolver.ResolvePluginIcon<MagixAccountSession>();

    public async Task<AccountConnectionResult> ConnectAsync(CancellationToken cancellationToken = default) =>
        await SignInAsync(null, cancellationToken) ?? SignInFailure("MAGIX sign-in is required.");

    public async Task RequestCredentialsAsync(RemoteLocation location, CancellationToken cancellationToken)
    {
        var accountId = GetAccountId(location);
        var result = await SignInAsync(accountId, cancellationToken);
        if (result is null)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        if (!result.Success)
        {
            throw new RemoteAuthenticationException(Provider);
        }
    }

    private async Task<AccountConnectionResult?> SignInAsync(string? requestedAccount, CancellationToken cancellationToken)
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
                return null;
            }

            try
            {
                var previous = snapshotStore.Read(cancellationToken, requestedAccount);
                if (requestedAccount is not null && previous is not null &&
                    !string.Equals(previous.AccountFingerprint, signedIn.Fingerprint, StringComparison.Ordinal))
                {
                    return SignInFailure("Sign in to the MAGIX account originally used for this source.");
                }

                var id = requestedAccount ?? (previous?.AccountFingerprint == signedIn.Fingerprint
                    ? previous.AccountId
                    : Guid.NewGuid().ToString("N"));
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

            await RefreshSnapshotAsync(snapshot, state, cancellationToken, selectAccount: true);
        }
        finally
        {
            Gate.Release();
        }
    }

    public IReadOnlyList<IRemoteCatalogConnector> Connectors => [this];

    public string Scheme => Provider;
    public bool ManagesCredentials => true;
    public int DefaultPort => 443;
    public RemoteTlsMode DefaultTlsMode => RemoteTlsMode.Implicit;
    public StringComparer PathComparer => StringComparer.Ordinal;

    public string NormalizePath(string? path) => "/" + (path ?? string.Empty).Trim('/');

    public bool CanConfirmCredentials(RemoteCredentials credentials) => false;

    public (string Username, string Password) ResolveCredentials(RemoteCredentials credentials) =>
        throw new RemoteAuthenticationException(Provider);

    public RemoteConnectionException ConnectionFailed(RemoteLocation location, Exception? cause = null,
        string? detail = null) => new(Provider, location.PublicUrl, cause, detail);

    public IRemoteCatalogSession Connect(RemoteLocation location, RemoteCredentials credentials,
        CancellationToken cancellationToken) => Connect(location, cancellationToken);

    public IRemoteCatalogSession Connect(RemoteLocation location, CancellationToken cancellationToken)
    {
        var accountId = GetAccountId(location);
        if (!networkAvailability.IsOnline)
        {
            throw ConnectionFailed(location);
        }

        Gate.Wait(cancellationToken);
        try
        {
            if (snapshotStore.Read(cancellationToken, accountId) is not { BrowserState: { } state } snapshot)
            {
                throw new RemoteAuthenticationException(Provider);
            }

            var refreshed = RefreshSnapshotAsync(snapshot, state, cancellationToken, selectAccount: false)
                .GetAwaiter().GetResult();
            if (refreshed is not { BrowserState: not null, ProductDetails: { } products })
            {
                throw new RemoteAuthenticationException(Provider);
            }

            return new MagixRemoteSession(location.Path, products);
        }
        catch (MagixServiceCenterException exception)
        {
            throw ConnectionFailed(location, exception);
        }
        finally
        {
            Gate.Release();
        }
    }

    private string GetAccountId(RemoteLocation location)
    {
        var accountId = location.Path.Trim('/');
        if (location.Scheme != Scheme || location.Host != "account" || location.Port != DefaultPort ||
            location.TlsMode != DefaultTlsMode || !Guid.TryParseExact(accountId, "N", out _))
        {
            throw ConnectionFailed(location);
        }

        return accountId;
    }

    private async Task<MagixSnapshot> RefreshSnapshotAsync(MagixSnapshot snapshot, string state,
        CancellationToken cancellationToken, bool selectAccount)
    {
        var (names, renewedState, products) = await MagixHttpRefresh.ReadAsync(state, cancellationToken)
            .ConfigureAwait(false);
        var next = names is null
            ? snapshot with { BrowserState = null }
            : snapshot with
            {
                BrowserState = renewedState,
                SyncedAt = DateTimeOffset.UtcNow,
                ProductNames = names,
                ProductDetails = products
            };
        snapshotStore.Save(next, cancellationToken, selectAccount);
        return next;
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
