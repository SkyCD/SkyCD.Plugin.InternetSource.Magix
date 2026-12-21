using SkyCD.SDK.Database.PluginData;
using System;
using System.Collections.Generic;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Database.Catalog.Properties.Security;
using SkyCD.SDK.Database.Collections;
using System.Collections;
using System.Linq;
using System.Linq.Expressions;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

public sealed class MagixSnapshotStoreTests
{
    [Fact]
    public void SnapshotIsSavedAsAProtectedProperty()
    {
        var storage = new TestStorage();
        var protection = new TestProperties();
        var expected = new MagixSnapshot("account", "fingerprint", "test-cookie", DateTimeOffset.UtcNow, ["Test product"]);
        var store = new MagixSnapshotStore(storage, protection);

        store.Save(expected, default);
        var record = Assert.IsType<MagixAccountRecord>(storage.FindById("account"));
        Assert.StartsWith("protected-", Assert.IsType<string>(record.ProtectedSnapshot));

        var reopened = new MagixSnapshotStore(storage, protection);
        var snapshot = Assert.IsType<MagixSnapshot>(reopened.Read(default));
        Assert.Equal(expected.BrowserState, snapshot.BrowserState);
        Assert.Equal(expected.ProductNames, snapshot.ProductNames);
    }

    [Fact]
    public void SnapshotRefusesToStorePlaintext()
    {
        var storage = new TestStorage();
        var store = new MagixSnapshotStore(storage, new TestProperties(canProtect: false));
        var snapshot = new MagixSnapshot("account", "fingerprint", "test-cookie", DateTimeOffset.UtcNow, []);

        Assert.Throws<MagixProtectedPropertyException>(() => store.Save(snapshot, default));
        Assert.Null(storage.FindById("current"));
    }

    [Fact]
    public void SnapshotWithADifferentCatalogPasswordStaysLocked()
    {
        var storage = new TestStorage();
        var snapshot = new MagixSnapshot("account", "fingerprint", "test-cookie", DateTimeOffset.UtcNow, []);
        new MagixSnapshotStore(storage, new TestProperties()).Save(snapshot, default);

        var locked = new MagixSnapshotStore(storage, new TestProperties());
        Assert.Null(locked.Read(default));
        Assert.NotNull(storage.FindById("current"));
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

    internal sealed class TestStorage : IPluginDatabaseService, IPluginCollection<MagixAccountRecord, string>
    {
        private readonly Dictionary<string, MagixAccountRecord> records = new();
        public string Name => "account";
        public IPluginCollection<TRecord, TId> GetCollection<TRecord, TId>(string name) where TRecord : class, IModel<TId> where TId : notnull
        {
            Assert.Equal(Name, name);
            return (IPluginCollection<TRecord, TId>)(object)this;
        }
        public IPluginSettingsCollection<TSettings, TId> GetSettingsCollection<TSettings, TId>() where TSettings : class, IModel<TId>, new() where TId : notnull => throw new NotSupportedException();
        public ITemporaryCollection<TRecord, TId> CreateTemporaryCollection<TRecord, TId>(string name) where TRecord : class, IModel<TId> where TId : notnull => throw new NotSupportedException();
        public event EventHandler<MagixAccountRecord>? Changed { add { } remove { } }
        public MagixAccountRecord? FindById(string id) => records.GetValueOrDefault(id);
        public MagixAccountRecord? this[string id] { get => FindById(id); set { if (value is null) records.Remove(id); else records[id] = value; } }
        private IQueryable<MagixAccountRecord> Query => records.Values.AsQueryable();
        public Type ElementType => Query.ElementType;
        public Expression Expression => Query.Expression;
        public IQueryProvider Provider => Query.Provider;
        public bool IsReadOnly => false;
        public void Add(MagixAccountRecord item) => records[item.Id] = item;
        public void Clear() => records.Clear();
        public bool Contains(MagixAccountRecord item) => Equals(FindById(item.Id), item);
        public bool Remove(MagixAccountRecord item) => records.Remove(item.Id);
        public IEnumerator<MagixAccountRecord> GetEnumerator() => Query.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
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
