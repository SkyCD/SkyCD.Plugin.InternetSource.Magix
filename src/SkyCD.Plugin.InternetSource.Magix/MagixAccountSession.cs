using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.SDK.Database.Catalog;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Database.PluginData;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Networking;
using SkyCD.SDK.UI;
using SkyCD.SDK.Database.Catalog.Properties.Security;
using SkyCD.SDK.Sources.Live;
using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.Database.Catalog.Properties;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession : IInternetSourceCapability, IHasSecretProperties, IDisposable, IMenuPluginCapability
{
    private static readonly SemaphoreSlim Gate = new(1);
    private const string Provider = "magix";

    private const string SessionProperty = "skycd.magix_session";

    public string[] SecretPropertiesNames => [SessionProperty, $"{KnownPropertyKeys.LiveSourceConfiguration}.{SessionSetting}", "Serial number"];

    private readonly IPluginIconResolver iconResolver;
    private readonly INetworkAvailability networkAvailability;
    private readonly IHttpClientService httpClient;
    private readonly MagixSnapshotStore snapshotStore;
    private readonly ICatalogCollection catalog;
    private readonly ITranslationService? translations;
    private readonly IUserInterfaceService? hostApi;
    private static readonly EmbeddedTranslationCatalog Catalogs =
        new(typeof(MagixAccountSession).Assembly, "SkyCD.Plugin.InternetSource.Magix.Translations.");

    public MagixAccountSession(IPluginIconResolver iconResolver, INetworkAvailability networkAvailability,
        IPluginDatabaseService storage, IEncryptedPropertyService protectedProperties, ICatalogCollection catalog,
        IHttpClientService httpClient, ITranslationService? translations = null, IUserInterfaceService? hostApi = null)
    {
        this.iconResolver = iconResolver;
        this.networkAvailability = networkAvailability;
        this.httpClient = httpClient;
        this.catalog = catalog;
        this.translations = translations;
        this.hostApi = hostApi;
        translations?.RegisterCatalog(Catalogs);
        snapshotStore = new MagixSnapshotStore(storage, protectedProperties);
    }

    private string Text(string key, string fallback) =>
        translations?.Get(key) is { } localized && localized != key ? localized : fallback;

    public object Icon => iconResolver.ResolvePluginIcon<MagixAccountSession>();

    internal async Task<MagixSignInResult> ConnectAsync(CancellationToken cancellationToken = default) =>
        await SignInAsync(null, cancellationToken) ?? SignInFailure(Text("message.magix.sign_in_required",
                    "MAGIX sign-in is required."));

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

    private async Task<MagixSignInResult?> SignInAsync(string? requestedAccount, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (!networkAvailability.IsOnline)
            {
                return SignInFailure(Text("message.magix.sign_in_offline",
                    "MAGIX sign-in is unavailable while offline."));
            }

            MagixServiceCenter.ConnectedAccount? connection;
            try
            {
                connection = await MagixServiceCenter.ConnectAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return SignInFailure(DescribeSignInFailure(exception));
            }

            if (connection is not { } signedIn)
            {
                return null;
            }

            try
            {
                var previous = requestedAccount is null
                    ? snapshotStore.ReadAccounts(cancellationToken).FirstOrDefault(snapshot =>
                        string.Equals(snapshot.AccountFingerprint, signedIn.Fingerprint, StringComparison.Ordinal))
                    : snapshotStore.Read(cancellationToken, requestedAccount);
                if (requestedAccount is not null && previous is not null &&
                    !string.Equals(previous.AccountFingerprint, signedIn.Fingerprint, StringComparison.Ordinal))
                {
                    return SignInFailure(Text("message.magix.wrong_account",
                    "Sign in to the MAGIX account originally used for this source."));
                }

                var id = requestedAccount ?? (previous?.AccountFingerprint == signedIn.Fingerprint
                    ? previous.AccountId
                    : Guid.NewGuid().ToString("N"));
                var snapshot = new MagixSnapshot(id, signedIn.Fingerprint, signedIn.State,
                    DateTimeOffset.UtcNow, signedIn.Names, signedIn.Products, signedIn.Email);
                snapshotStore.Save(snapshot, cancellationToken);
                return new MagixSignInResult(true, id);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return SignInFailure(FormatFailure("message.magix.session_save_failed",
                    "SkyCD could not save the encrypted MAGIX session ({0}).", exception));
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    private string DescribeSignInFailure(Exception exception) => exception switch
    {
        MagixSignInPageLoadException => DescribeKnownFailure("magix_sign_in_page_load_exception", exception),
        MagixSessionCookieReadException => DescribeKnownFailure("magix_session_cookie_read_exception", exception),
        MagixSessionIsolationException => DescribeKnownFailure("magix_session_isolation_exception", exception),
        MagixServiceCenterException => DescribeKnownFailure("magix_service_center_exception", exception),
        _ => FormatFailure("message.magix.sign_in_failed", "SkyCD could not complete the MAGIX sign-in ({0}).", exception)
    };

    private string DescribeKnownFailure(string key, Exception exception) =>
        Text("exceptions.sky_cd.plugin.internet_source.magix.exceptions." + key, exception.Message);

    private string FormatFailure(string key, string fallback, Exception exception)
    {
        // Only the exception type is safe to show for unexpected provider and storage failures.
        var typeName = exception.GetType().Name;
        return translations?.Format(key, typeName) is { } localized && localized != key
            ? localized
            : string.Format(System.Globalization.CultureInfo.InvariantCulture, fallback, typeName);
    }

    private static MagixSignInResult SignInFailure(string message) => new(false, Error: message);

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

            var installerIcons = Task.Run(() => MagixInstallerArtwork.GetAsync(httpClient, products, networkAvailability.IsOnline, cancellationToken),
                cancellationToken).GetAwaiter().GetResult();
            return new MagixRemoteSession(location.Path, products, installerIcons);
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

    internal Func<string, CancellationToken, Task<(string[]? Names, string? State, MagixProductDetails[]? Products)>> ReadSessionAsync { get; init; } = MagixHttpRefresh.ReadAsync;

    private async Task<MagixSnapshot> RefreshSnapshotAsync(MagixSnapshot snapshot, string state,
        CancellationToken cancellationToken, bool selectAccount)
    {
        var (names, renewedState, products) = await ReadSessionAsync(state, cancellationToken)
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

    private async Task SignOutAsync(string accountId, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (snapshotStore.Read(cancellationToken, accountId) is { } snapshot)
            {
                snapshotStore.Save(snapshot with
                {
                    BrowserState = null,
                    ProductDetails = null,
                    ProductNames = [],
                    AccountEmail = null
                }, cancellationToken, selectAccount: false);
            }
        }
        finally
        {
            Gate.Release();
        }
    }
}
