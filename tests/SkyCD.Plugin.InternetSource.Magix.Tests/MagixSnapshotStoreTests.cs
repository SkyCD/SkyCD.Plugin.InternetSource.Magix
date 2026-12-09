using SkyCD.SDK.Services;
using System;
using System.Collections.Generic;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Storage;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

public sealed class MagixSnapshotStoreTests
{
    [Fact]
    public void SnapshotIsSavedAsAProtectedPropertyAndCanBeDeselected()
    {
        var storage = new TestStorage();
        var protection = new TestProperties();
        var expected = new MagixSnapshot("account", "fingerprint", "test-cookie", DateTimeOffset.UtcNow, ["Test product"]);
        var store = new MagixSnapshotStore(storage, protection);

        store.Save(expected, default);
        var record = Assert.IsType<PluginDocumentRecord>(storage.Get("account"));
        Assert.StartsWith("protected-", Assert.IsType<string>(record.Fields["skycd.magix_session"]));

        var reopened = new MagixSnapshotStore(storage, protection);
        var snapshot = Assert.IsType<MagixSnapshot>(reopened.Read(default));
        Assert.Equal(expected.BrowserState, snapshot.BrowserState);
        Assert.Equal(expected.ProductNames, snapshot.ProductNames);

        reopened.Delete();
        Assert.Null(reopened.Read(default));
    }

    [Fact]
    public void SnapshotRefusesToStorePlaintext()
    {
        var storage = new TestStorage();
        var store = new MagixSnapshotStore(storage, new TestProperties(canProtect: false));
        var snapshot = new MagixSnapshot("account", "fingerprint", "test-cookie", DateTimeOffset.UtcNow, []);

        Assert.Throws<MagixProtectedPropertyException>(() => store.Save(snapshot, default));
        Assert.Null(storage.Get("current"));
    }

    [Fact]
    public void SnapshotWithADifferentCatalogPasswordStaysLocked()
    {
        var storage = new TestStorage();
        var snapshot = new MagixSnapshot("account", "fingerprint", "test-cookie", DateTimeOffset.UtcNow, []);
        new MagixSnapshotStore(storage, new TestProperties()).Save(snapshot, default);

        var locked = new MagixSnapshotStore(storage, new TestProperties());
        Assert.Null(locked.Read(default));
        Assert.NotNull(storage.Get("current"));
    }

    [Fact]
    public void RenewingOneAccountsCredentialsDoesNotReplaceAnotherAccountsSnapshot()
    {
        var store = new MagixSnapshotStore(new TestStorage(), new TestProperties());
        var first = new MagixSnapshot("first", "fingerprint-1", "cookie-1", DateTimeOffset.UtcNow, []);
        var second = new MagixSnapshot("second", "fingerprint-2", "cookie-2", DateTimeOffset.UtcNow, []);
        store.Save(first, default);
        store.Save(second, default);

        store.Save(first with { BrowserState = "renewed-cookie" }, default, selectAccount: false);

        Assert.Equal("second", store.Read(default)?.AccountId);
        Assert.Equal("cookie-2", store.Read(default)?.BrowserState);
        Assert.Equal("renewed-cookie", store.Read(default, "first")?.BrowserState);
    }

    internal sealed class TestStorage : IPluginDocumentService, IPluginCollection
    {
        private readonly Dictionary<string, PluginDocumentRecord> records = new();

        public string Name => "account";

        public IPluginCollection OpenCollection(string name)
        {
            Assert.Equal(Name, name);
            return this;
        }

        public IPluginTemporaryCollection CreateTemporaryCollection(string name) => throw new NotSupportedException();

        public PluginDocumentRecord? Get(string id) => records.GetValueOrDefault(id);
        public IReadOnlyList<PluginDocumentRecord> GetAll() => [.. records.Values];
        public void Upsert(string id, IReadOnlyDictionary<string, object?> fields) => records[id] = new(id, fields);
        public void Delete(string id) => records.Remove(id);
    }

    internal sealed class TestProperties(bool canProtect = true) : IEncryptedPropertyService
    {
        private readonly Dictionary<string, object?> values = new();

        public bool IsPropertyEncrypted(object? value) => value is string text && text.StartsWith("protected-");

        public object? Prepare(string propertyName, object? value)
        {
            if (!canProtect)
            {
                return value;
            }

            var encrypted = $"protected-{Guid.NewGuid():N}";
            values.Add(encrypted, value);
            return encrypted;
        }

        public object? Parse(string propertyName, object? value) => value is string text ? values.GetValueOrDefault(text, value) : value;
    }
}
