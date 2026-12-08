using System;
using System.Collections.Generic;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.SDK.Capabilities.Provisioning;
using SkyCD.SDK.Lifecycle;
using SkyCD.SDK.Services;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

public sealed class MagixPluginDiscoveryTests
{
    [Fact]
    public void AssemblyExposesTheAccountCapabilityAndStablePluginId()
    {
        var assembly = typeof(MagixAccountSession).Assembly;
        Assert.Equal("SkyCD.Plugin.InternetSource.Magix", assembly.GetCustomAttribute<PluginIdAttribute>()?.Id);
        Assert.Contains("SkyCD.Plugin.Icon.ico", assembly.GetManifestResourceNames());
        var resolver = new TestIconResolver();
        var session = CreateSession(resolver, online: false);
        Assert.IsAssignableFrom<IAccountCatalogSession>(session);
        Assert.Equal("SkyCD.Plugin.WebBrowser", ((IRequiredPluginConsumer)session).ProviderId);
        Assert.Same(resolver.Image, session.Icon);
    }

    [Fact]
    public async Task OfflineStateDisablesSignInAndRefresh()
    {
        var session = CreateSession(new TestIconResolver(), online: false);
        var result = await session.ConnectAsync();
        Assert.False(result.Success);
        Assert.Contains("offline", result.Error);
        await Assert.ThrowsAsync<MagixOfflineException>(() => session.SyncAsync());
        await Assert.ThrowsAsync<MagixOfflineException>(() => session.RefreshFolderAsync("account", "unused", default));
    }

    [Fact]
    public async Task SignInUsesTheRequiredPluginContainerAndHandlesProviderRemoval()
    {
        var session = CreateSession(new TestIconResolver(), online: true);
        var browser = new TestBrowser();
        session.InitializeRequiredPlugin(browser);

        var result = await session.ConnectAsync();
        Assert.False(result.Success);
        Assert.Equal("ap.magix.com", browser.SignInUrl?.Host);

        session.InitializeRequiredPlugin(null);
        var unavailable = await session.ConnectAsync();
        Assert.Equal(new MagixBrowserPluginException().Message, unavailable.Error);
    }

    private static MagixAccountSession CreateSession(TestIconResolver resolver, bool online) =>
        new(resolver, new TestNetworkAvailability(online), new MagixSnapshotStoreTests.TestSettings(),
            new MagixSnapshotStoreTests.ReversibleTestProtector());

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

    private sealed class TestBrowser : IBrowserSignIn, IPluginServiceContainer
    {
        public Uri? SignInUrl { get; private set; }

        public Task<IReadOnlyList<Cookie>?> SignInAsync(Uri signInUrl,
            Func<IReadOnlyList<Cookie>, CancellationToken, Task<bool>> hasSignedIn, CancellationToken cancellationToken)
        {
            SignInUrl = signInUrl;
            return Task.FromResult<IReadOnlyList<Cookie>?>(null);
        }

        public TService? GetService<TService>() where TService : class => this as TService;
    }
}
