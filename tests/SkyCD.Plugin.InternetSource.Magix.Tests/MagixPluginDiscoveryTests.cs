using System;
using System.Reflection;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Capabilities.Accounts;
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
        Assert.IsAssignableFrom<IAccountSession>(session);
        Assert.Same(session, Assert.Single(session.Connectors));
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
        await Assert.ThrowsAsync<RemoteConnectionException>(() => session.SyncAsync());
        Assert.Throws<RemoteConnectionException>(() => session.Connect(
            new RemoteLocation("magix", "account", 443, "/", "magix://account/", RemoteTlsMode.Implicit),
            new RemoteCredentials(Guid.NewGuid().ToString("N"), "unused", false), default));
    }

    private static MagixAccountSession CreateSession(TestIconResolver resolver, bool online) =>
        new(resolver, new TestNetworkAvailability(online), new MagixSnapshotStoreTests.TestStorage(),
            new MagixSnapshotStoreTests.TestProperties());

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
