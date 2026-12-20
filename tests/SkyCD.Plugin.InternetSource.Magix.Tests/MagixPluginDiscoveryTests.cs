using SkyCD.Plugin.InternetSource.Magix.Configuration;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Models;
using SkyCD.SDK.Properties;
using System.IO;
using System.Linq;
using System;
using System.Reflection;
using System.Collections.Generic;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using System.Threading;
using SkyCD.SDK.Capabilities.Catalog;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog.Exceptions;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.Exceptions;
using SkyCD.SDK.Attributes;
using SkyCD.SDK.Services;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities.Ui;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

public sealed class MagixPluginDiscoveryTests
{
    [Fact]
    public async Task InspectionWithoutAMimeTypeIsUnsupported()
    {
        ICatalogFileSource source = new MagixAccountSession(new TestIconResolver(), new TestNetworkAvailability(true),
            new MagixSnapshotStoreTests.TestStorage(), new MagixSnapshotStoreTests.TestProperties(), new TestCatalog());
        var file = new CatalogItem("manual", "manual.pdf", CatalogItemKind.File)
        {
            Properties = new SkyCD.SDK.Properties.PropertiesCollection
            {
                [MagixRemoteSession.RecordIdProperty] = "magix:license:example",
                ["URL"] = "https://downloads.magix.com/manual.pdf"
            }
        };

        await Assert.ThrowsAsync<CatalogFileSourceNotSupportedException>(() =>
            source.OpenCatalogItemAsStreamAsync(file, CancellationToken.None));
    }

    [Fact]
    public void AssemblyExposesTheLiveSourceCapabilityAndStablePluginId()
    {
        var assembly = typeof(MagixAccountSession).Assembly;
        Assert.Equal("SkyCD.Plugin.InternetSource.Magix", assembly.GetCustomAttribute<PluginIdAttribute>()?.Id);
        Assert.Contains("SkyCD.Plugin.Icon.ico", assembly.GetManifestResourceNames());
        var resolver = new TestIconResolver();
        var session = CreateSession(resolver, online: false);
        Assert.Equal(LiveSourceType.InternetSource, Assert.IsAssignableFrom<ILiveSource>(session).Type);
        Assert.Equal("magix.account", Assert.Single(session.SupportedFolderTypes));
        Assert.Equal("magix", session.Scheme);
        Assert.Empty(assembly.GetCustomAttributes<RequiredPluginAttribute>());
        Assert.Same(resolver.Image, session.Icon);
    }

    [Fact]
    public async Task OfflineStateDisablesSignInAndRefresh()
    {
        var session = CreateSession(new TestIconResolver(), online: false);
        var result = await session.ConnectAsync();
        Assert.False(result.Success);
        Assert.Contains("offline", result.Error);
        var location = Location();
        Assert.Throws<RemoteConnectionException>(() => session.Connect(location, default));
        await Assert.ThrowsAsync<RemoteAuthenticationException>(() => session.RequestCredentialsAsync(location, default));
    }

    [Fact]
    public async Task OfflineSignInErrorUsesTheRegisteredPluginCatalog()
    {
        var translations = new LithuanianTranslations();
        var session = new MagixAccountSession(new TestIconResolver(), new TestNetworkAvailability(false),
            new MagixSnapshotStoreTests.TestStorage(), new MagixSnapshotStoreTests.TestProperties(), new TestCatalog(),
            translations: translations);

        Assert.Single(typeof(MagixAccountSession).GetConstructors());
        var catalog = Assert.IsType<EmbeddedTranslationCatalog>(translations.Catalog);
        Assert.Contains("sign_in_offline:", catalog.GetCatalog("en"));
        Assert.Contains(LithuanianTranslations.Offline, catalog.GetCatalog("lt"));
        Assert.Equal(LithuanianTranslations.Offline, (await session.ConnectAsync()).Error);
    }

    private sealed class LithuanianTranslations : ITranslationService
    {
        public EmbeddedTranslationCatalog? Catalog { get; private set; }

        public void RegisterCatalog(EmbeddedTranslationCatalog catalog) => Catalog = catalog;

        public System.Collections.Generic.IReadOnlyList<SkyCD.SDK.Capabilities.AutoTranslation.ConfiguredAutomaticTranslator>
            ConfiguredAutomaticTranslators => [];

        public System.Threading.Tasks.Task<string> DoAutomaticTranslatationAsync(string serviceId, string text,
            string? langFrom, string langTo, System.Threading.CancellationToken cancellationToken = default)
            => throw new System.NotSupportedException();

        internal const string Offline = "Be interneto ryšio prisijungti prie „MAGIX“ negalima.";

        public IReadOnlyDictionary<string, string> GetTranslations() => new Dictionary<string, string>();

        public string Get(string key) => key == "message.magix.sign_in_offline" ? Offline : key;
    }

    [Fact]
    public async Task SetupCanReuseAnotherSavedAccountAndProvideItsProtectedSession()
    {
        var storage = new MagixSnapshotStoreTests.TestStorage();
        var protection = new MagixSnapshotStoreTests.TestProperties();
        var store = new MagixSnapshotStore(storage, protection);
        var first = Guid.NewGuid().ToString("N");
        var second = Guid.NewGuid().ToString("N");
        var signedOut = Guid.NewGuid().ToString("N");
        store.Save(new MagixSnapshot(first, "first", "private browser state", DateTimeOffset.UtcNow, [],
            AccountEmail: "first@example.test"), CancellationToken.None);
        store.Save(new MagixSnapshot(second, "second", "another browser state", DateTimeOffset.UtcNow, [],
            AccountEmail: "second@example.test"), CancellationToken.None);
        store.Save(new MagixSnapshot(signedOut, "signed-out", null, DateTimeOffset.UtcNow, []),
            CancellationToken.None, selectAccount: false);
        var session = new MagixAccountSession(new TestIconResolver(), new TestNetworkAvailability(false),
            storage, protection, new TestCatalog());
        using var page = Assert.IsType<SkyCD.SDK.Capabilities.Configuration.PluginConfigurationPage>(
            await session.GetFormFieldsForCreateAsync("magix.account", null, null));
        var picker = Assert.IsAssignableFrom<Avalonia.Controls.ComboBox>(page.Content);
        Assert.Equal(3, picker.ItemCount);
        Assert.Equal(second, (await page.AcceptAsync()).Settings["accountId"]);

        var selected = picker.SelectedIndex;
        picker.SelectedIndex = selected == 0 ? 1 : 0;
        var result = await page.AcceptAsync();

        Assert.True(result.Success);
        Assert.Equal(4, result.Settings.Count);
        Assert.Equal(first, result.Settings["accountId"]);
        Assert.Equal("first", result.Settings["accountFingerprint"]);
        Assert.Equal("private browser state", result.Settings["session"]);
        Assert.Contains("skycd.live_source_configuration.session", session.SecretPropertiesNames);
        Assert.Equal(bool.TrueString, result.Settings["isEnabled"]);
        Assert.Equal(second, store.Read(CancellationToken.None)?.AccountId);
    }

    [Fact]
    public async Task RegistrationUsesSavedProductsAndDeletesOnlyStaleRecordsFromTheSourceFolder()
    {
        var storage = new MagixSnapshotStoreTests.TestStorage();
        var protection = new MagixSnapshotStoreTests.TestProperties();
        var store = new MagixSnapshotStore(storage, protection);
        var accountId = Guid.NewGuid().ToString("N");
        store.Save(new MagixSnapshot(accountId, "account", "protected browser state", DateTimeOffset.UtcNow,
            ["Music Maker"], [new MagixProductDetails("Music Maker", null, [])]), CancellationToken.None);
        var catalog = new TestCatalog();
        var old = new CatalogItem("old", "Old product", CatalogItemKind.File)
        {
            ParentId = "magix-folder",
            Properties = new SkyCD.SDK.Properties.PropertiesCollection { [MagixRemoteSession.RecordIdProperty] = "stale" },
        };
        catalog.Records.Add(old);
        catalog.Records.Add(old with { Id = "unrelated", ParentId = "other-folder" });
        var session = new MagixAccountSession(new TestIconResolver(), new TestNetworkAvailability(false),
            storage, protection, catalog);
        var token = new TestMediaToken(catalog);

        await session.RegisterAsync(new CatalogItem("magix-folder", "MAGIX", CatalogItemKind.Folder)
        {
            Properties = new SkyCD.SDK.Properties.PropertiesCollection { [KnownPropertyKeys.LiveSourceConfiguration] = new MagixSourceConfiguration { AccountId = accountId, AccountFingerprint = "account", Session = "protected browser state" } },
        }, token, CancellationToken.None);

        Assert.Collection(catalog.Upserts, update =>
        {
            Assert.Same(token, update.Token);
            Assert.Equal("Music Maker.exe", update.Record.Name);
            Assert.Equal("/magix-folder/magix:license:music-maker", update.Record.Id);
            Assert.Equal("Music Maker", update.Record.Properties[KnownPropertyKeys.Title]);
        });
        Assert.Equal((token, "/magix-folder/stale"), Assert.Single(catalog.Deletions));
        var files = Assert.IsAssignableFrom<IRemoteCatalogFileSession>(session);
        using var destination = new MemoryStream();
        await Assert.ThrowsAsync<RemoteDirectoryNotFoundException>(() =>
            files.CopyFileToAsync("/other-folder/stale", destination, CancellationToken.None));
        await session.UnregisterAsync(token, CancellationToken.None);
        await Assert.ThrowsAsync<RemoteDirectoryNotFoundException>(() =>
            files.CopyFileToAsync("/magix-folder/stale", destination, CancellationToken.None));
    }

    [Fact]
    public async Task CatalogSessionRestoresAnAccountAndPersistsRenewedCookies()
    {
        var storage = new MagixSnapshotStoreTests.TestStorage();
        var protection = new MagixSnapshotStoreTests.TestProperties();
        var catalog = new TestCatalog();
        var accountId = Guid.NewGuid().ToString("N");
        var sessions = new Queue<(string Previous, string Renewed)>([("catalog cookies", "renewed cookies"), ("renewed cookies", "hourly cookies")]);
        var session = new MagixAccountSession(new TestIconResolver(), new TestNetworkAvailability(true),
            storage, protection, catalog)
        {
            ReadSessionAsync = (state, _) =>
            {
                var expected = sessions.Dequeue();
                Assert.Equal(expected.Previous, state);
                return Task.FromResult<(string[]?, string?, MagixProductDetails[]?)>(([], expected.Renewed, []));
            }
        };
        var token = new TestMediaToken(catalog);
        var folder = new CatalogItem("magix-folder", "MAGIX", CatalogItemKind.Folder)
        {
            Properties = new PropertiesCollection
            {
                [KnownPropertyKeys.LiveSourceConfiguration] = new MagixSourceConfiguration
                {
                    AccountId = accountId,
                    AccountFingerprint = "fingerprint",
                    Session = "catalog cookies"
                }
            }
        };

        await session.RegisterAsync(folder, token, default);

        var snapshot = Assert.IsType<MagixSnapshot>(new MagixSnapshotStore(storage, protection).Read(default, accountId));
        Assert.Equal("renewed cookies", snapshot.BrowserState);
        var update = Assert.Single(catalog.Upserts, item => item.Record.Kind == CatalogItemKind.Folder);
        Assert.Same(token, update.Token);
        Assert.Equal(folder.Id, update.Record.Id);
        var fields = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(update.Record.Properties[KnownPropertyKeys.LiveSourceConfiguration]);
        Assert.Equal("renewed cookies", fields["session"]);

        catalog.Upserts.Clear();
        await session.RefreshAsync(folder, token, progress: null, default);
        var hourlyUpdate = Assert.Single(catalog.Upserts, item => item.Record.Kind == CatalogItemKind.Folder);
        var hourlyFields = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(hourlyUpdate.Record.Properties[KnownPropertyKeys.LiveSourceConfiguration]);
        Assert.Equal("hourly cookies", hourlyFields["session"]);
        Assert.Empty(sessions);
    }

    [Fact]
    public async Task MenuSignOutClearsOnlyTheSelectedAccountsCredentialsAfterConfirmation()
    {
        var storage = new MagixSnapshotStoreTests.TestStorage();
        var protection = new MagixSnapshotStoreTests.TestProperties();
        var store = new MagixSnapshotStore(storage, protection);
        var selected = Guid.NewGuid().ToString("N");
        var other = Guid.NewGuid().ToString("N");
        var products = new[] { new MagixProductDetails("Music Maker", null, []) };
        store.Save(new MagixSnapshot(selected, "first", "private browser state", DateTimeOffset.UtcNow,
            ["Music Maker"], products), default);
        store.Save(new MagixSnapshot(other, "other", "different browser state", DateTimeOffset.UtcNow, []), default);
        var catalog = new TestCatalog();
        var confirm = new TestDialogs();
        var session = new MagixAccountSession(new TestIconResolver(), new TestNetworkAvailability(false),
            storage, protection, catalog)
        { ConfirmAccountActionAsync = confirm.AskAsync };
        var token = new TestMediaToken(catalog);
        var folder = new CatalogItem("magix-folder", "MAGIX", CatalogItemKind.Folder)
        {
            Properties = new SkyCD.SDK.Properties.PropertiesCollection { [KnownPropertyKeys.LiveSourceConfiguration] = new MagixSourceConfiguration { AccountId = selected, AccountFingerprint = "first", Session = "private browser state" } }
        };
        await session.RegisterAsync(folder, token, default);
        var context = new MenuCommandContext { Properties = new Dictionary<string, string> { ["EntryId"] = "magix-folder" } };

        await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            session.RefreshAsync(folder, token, progress: null, default));
        Assert.Single(catalog.Upserts);
        Assert.Empty(catalog.Deletions);
        await session.ExecuteMenuCommandAsync("magix.source.sign_out", context);
        Assert.NotNull(store.Read(default, selected)?.BrowserState);

        confirm.Answer = QuestionResult.Yes;
        await session.ExecuteMenuCommandAsync("magix.source.sign_out", context);

        var snapshot = Assert.IsType<MagixSnapshot>(store.Read(default, selected));
        Assert.Null(snapshot.BrowserState);
        Assert.Null(snapshot.ProductDetails);
        var update = Assert.Single(catalog.Upserts, item => item.Record.Kind == CatalogItemKind.Folder);
        var fields = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(update.Record.Properties[KnownPropertyKeys.LiveSourceConfiguration]);
        Assert.Null(fields["session"]);
        Assert.Equal("different browser state", store.Read(default, other)?.BrowserState);
        Assert.Equal(other, store.Read(default)?.AccountId);
        Assert.Empty(catalog.Deletions);
    }

    [Fact]
    public async Task RefreshingASignedOutFolderOnlyOpensSignInWithConsent()
    {
        var storage = new MagixSnapshotStoreTests.TestStorage();
        var protection = new MagixSnapshotStoreTests.TestProperties();
        var accountId = Guid.NewGuid().ToString("N");
        new MagixSnapshotStore(storage, protection).Save(
            new MagixSnapshot(accountId, "existing", null, DateTimeOffset.UtcNow, []), default);
        var confirm = new TestDialogs();
        var catalog = new TestCatalog();
        var session = new MagixAccountSession(new TestIconResolver(), new TestNetworkAvailability(true),
            storage, protection, catalog)
        { ConfirmAccountActionAsync = confirm.AskAsync };
        var token = new TestMediaToken(catalog);
        var folder = new CatalogItem("magix-folder", "MAGIX", CatalogItemKind.Folder)
        {
            Properties = new SkyCD.SDK.Properties.PropertiesCollection { [KnownPropertyKeys.LiveSourceConfiguration] = new MagixSourceConfiguration { AccountId = accountId, AccountFingerprint = "existing" } }
        };
        await session.RegisterAsync(folder, token, default);

        await session.RefreshAsync(folder, token, progress: null, default);

        Assert.Equal(1, confirm.Questions);
        Assert.Empty(catalog.Upserts);
        Assert.Empty(catalog.Deletions);
    }

    private sealed class TestDialogs
    {
        public QuestionResult Answer { get; set; } = QuestionResult.No;

        public int Questions { get; private set; }

        public Task<bool> AskAsync(string title, string question)
        {
            Questions++;
            return Task.FromResult(Answer == QuestionResult.Yes);
        }
    }

    [Fact]
    public void MissingPluginCredentialsRaiseSignInFailure()
    {
        var session = CreateSession(new TestIconResolver(), online: true);
        Assert.True(session.ManagesCredentials);
        Assert.Throws<RemoteAuthenticationException>(() => session.Connect(Location(), default));
    }

    private static RemoteLocation Location()
    {
        var path = "/" + Guid.NewGuid().ToString("N");
        return new RemoteLocation("magix", "account", 443, path, "magix://account" + path, RemoteTlsMode.Implicit);
    }

    private static MagixAccountSession CreateSession(TestIconResolver resolver, bool online) =>
        new(resolver, new TestNetworkAvailability(online), new MagixSnapshotStoreTests.TestStorage(),
            new MagixSnapshotStoreTests.TestProperties(), new TestCatalog());

    private sealed class TestMediaToken(TestCatalog catalog) : ILiveSourceWriter
    {
        public Task UpsertAsync(CatalogItem record, CancellationToken cancellationToken = default) => catalog.UpsertAsync(this, record, cancellationToken);
        public Task DeleteAsync(string sourceRecordId, CancellationToken cancellationToken = default) => catalog.DeleteAsync(this, sourceRecordId, cancellationToken);
    }

    private sealed class TestCatalog : ICatalogCollection, ICatalog, ICatalogItemsCollection
    {
        public string Id => "test";
        public ICatalog Active => this;
        public ICatalog CreateTemporary() => throw new NotSupportedException();
        public ICatalogItemsCollection Items => this;
        public SkyCD.SDK.Properties.PropertiesCollection Properties { get; } = new();
        public Task SaveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        ICatalog? ICatalogQueryableCollection<ICatalog>.FindById(string id) => id == Id ? this : null;
        Type IQueryable.ElementType => typeof(CatalogItem);
        System.Linq.Expressions.Expression IQueryable.Expression => QueryDocuments().Expression;
        IQueryProvider IQueryable.Provider => QueryDocuments().Provider;
        IEnumerator<ICatalog> IEnumerable<ICatalog>.GetEnumerator() => ((IEnumerable<ICatalog>)new ICatalog[] { this }).GetEnumerator();
        IEnumerator<CatalogItem> IEnumerable<CatalogItem>.GetEnumerator() => QueryDocuments().GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => QueryDocuments().GetEnumerator();
        public void Dispose() { }

        public List<CatalogItem> Records { get; } = [];
        public List<(ILiveSourceWriter Token, CatalogItem Record)> Upserts { get; } = [];
        public List<(ILiveSourceWriter Token, string RecordId)> Deletions { get; } = [];
        public string? OpenedCatalogPath => null;

        public IQueryable<CatalogItem> QueryDocuments() => Records.AsQueryable();

        public Task<CatalogItem?> GetDocumentAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Records.FirstOrDefault(record => record.Id == id));

        public async IAsyncEnumerable<CatalogItem> GetAll(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            foreach (var record in Records)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return record;
            }
        }

        public Task ReplaceAsync(IAsyncEnumerable<CatalogItem> documents,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task UpsertAsync(ILiveSourceWriter token, CatalogItem record,
            CancellationToken cancellationToken = default)
        {
            Upserts.Add((token, record));
            return Task.CompletedTask;
        }

        public Task DeleteAsync(ILiveSourceWriter token, string sourceRecordId,
            CancellationToken cancellationToken = default)
        {
            Deletions.Add((token, sourceRecordId));
            return Task.CompletedTask;
        }
    }

    private sealed class TestNetworkAvailability(bool isOnline) : INetworkAvailability
    {
        public bool IsOnline => isOnline;
        public event EventHandler? ChangedState { add { } remove { } }
    }

    private sealed class TestIconResolver : IPluginIconResolver
    {
        public object Image { get; } = new();

        public object ResolveEmoji(string emoji) => throw new NotSupportedException();
        public object ResolveImage(byte[] encodedImage) => throw new NotSupportedException();

        public object ResolvePluginIcon<T>()
        {
            Assert.Equal(typeof(MagixAccountSession), typeof(T));
            return Image;
        }
    }

}
