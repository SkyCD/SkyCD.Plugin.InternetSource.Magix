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
    public void SnapshotIsSavedAsAProtectedPropertyAndSignOutClearsIt()
    {
        var storage = new TestStorage();
        var protection = new TestProperties();
        var expected = new MagixSnapshot("account", "fingerprint", "test-cookie", DateTimeOffset.UtcNow, ["Test product"]);
        var store = new MagixSnapshotStore(storage, protection);

        store.Save(expected, default);
        var record = Assert.IsType<PluginDocumentRecord>(storage.Get("current"));
        Assert.Equal("protected-value", record.Fields["skycd.magix_session"]);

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

    internal sealed class TestStorage : IPluginDataStorage, IPluginCollection
    {
        private PluginDocumentRecord? record;

        public string Name => "account";

        public IPluginCollection OpenCollection(string name)
        {
            Assert.Equal(Name, name);
            return this;
        }

        public IPluginTemporaryCollection CreateTemporaryCollection(string name) => throw new NotSupportedException();

        public PluginDocumentRecord? Get(string id) => record?.Id == id ? record : null;
        public IReadOnlyList<PluginDocumentRecord> GetAll() => record is { } value ? [value] : [];
        public void Upsert(string id, IReadOnlyDictionary<string, object?> fields) => record = new(id, fields);
        public void Delete(string id) => record = null;
    }

    internal sealed class TestProperties(bool canProtect = true) : IEncryptedPropertyService
    {
        private object? plaintext;

        public bool IsPropertyEncrypted(object? value) => Equals(value, "protected-value");

        public object? Prepare(string propertyName, object? value)
        {
            if (!canProtect)
            {
                return value;
            }

            plaintext = value;
            return "protected-value";
        }

        public object? Parse(string propertyName, object? value) => IsPropertyEncrypted(value) ? plaintext ?? value : value;
    }
}
