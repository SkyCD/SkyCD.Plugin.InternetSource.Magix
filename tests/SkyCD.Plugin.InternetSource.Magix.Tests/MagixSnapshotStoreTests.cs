using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Services;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

public sealed class MagixSnapshotStoreTests
{
    [Fact]
    public async Task SnapshotUsesExistingSettingAndSignOutClearsIt()
    {
        var settings = new TestSettings();
        var protector = new ReversibleTestProtector();
        var expected = new MagixSnapshot("account", "fingerprint", "test-cookie", DateTimeOffset.UtcNow, ["Test product"]);
        var store = new MagixSnapshotStore(settings, protector, "unused");
        store.Save(expected, CancellationToken.None);
        Assert.True(settings.TryGetValue("encryptedSnapshot", out var encrypted));
        Assert.DoesNotContain("test-cookie", encrypted);

        var reopened = new MagixSnapshotStore(settings, protector, "unused");
        var actual = Assert.IsType<MagixSnapshot>(await reopened.ReadAsync(CancellationToken.None));
        Assert.Equal(expected.BrowserState, actual.BrowserState);
        Assert.Equal(expected.ProductNames, actual.ProductNames);

        reopened.Delete();
        Assert.Null(await reopened.ReadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task LegacySnapshotIsReadableAndSignOutDoesNotReopenIt()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "snapshot");
            var snapshot = new MagixSnapshot("account", "fingerprint", "test-cookie", DateTimeOffset.UtcNow, []);
            var protector = new ReversibleTestProtector();
            await File.WriteAllBytesAsync(path, protector.Protect(JsonSerializer.SerializeToUtf8Bytes(snapshot),
                "SkyCD.Magix.ServiceCenter"u8.ToArray()));

            var store = new MagixSnapshotStore(new TestSettings(), protector, path);
            Assert.Equal(snapshot.AccountId, (await store.ReadAsync(CancellationToken.None))?.AccountId);

            store.Delete();
            Assert.Null(await store.ReadAsync(CancellationToken.None));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    internal sealed class TestSettings : IPluginSettingsStore
    {
        private readonly Dictionary<string, string?> values = new();

        public bool TryGetValue(string key, out string? value) => values.TryGetValue(key, out value);
        public void SetValue(string key, string? value) => values[key] = value;
    }

    internal sealed class ReversibleTestProtector : ILocalDataProtector
    {
        public byte[] Protect(byte[] plaintext, byte[] purpose)
        {
            Assert.Equal("SkyCD.Magix.ServiceCenter"u8.ToArray(), purpose);
            return plaintext.Reverse().ToArray();
        }

        public byte[] Unprotect(byte[] ciphertext, byte[] purpose) => Protect(ciphertext, purpose);
    }
}
