using SkyCD.SDK.Services;
using System.Text.Json;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Storage;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal sealed class MagixSnapshotStore(IPluginDatabaseService storage, IEncryptedPropertyService protection)
{
    private const string CollectionName = "account";
    private const string RecordId = "current";
    private const string SnapshotKey = "skycd.magix_session";

    private const string SelectedAccountKey = "skycd.magix_account_id";

    public MagixSnapshot? Read(CancellationToken cancellationToken, string? accountId = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var collection = storage.OpenCollection(CollectionName);
        if (accountId is not null && collection.Get(accountId) is { } account)
        {
            return Decode(account.Fields.GetValueOrDefault(SnapshotKey));
        }

        var current = collection.Get(RecordId);
        if (current?.Fields.GetValueOrDefault(SelectedAccountKey) is string selected)
        {
            return accountId is null && collection.Get(selected) is { } record
                ? Decode(record.Fields.GetValueOrDefault(SnapshotKey))
                : null;
        }

        var legacy = Decode(current?.Fields.GetValueOrDefault(SnapshotKey));
        return accountId is null || legacy?.AccountId == accountId ? legacy : null;
    }

    public IReadOnlyList<MagixSnapshot> ReadAccounts(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return storage.OpenCollection(CollectionName).GetAll()
            .Select(record => Decode(record.Fields.GetValueOrDefault(SnapshotKey)))
            .OfType<MagixSnapshot>()
            .GroupBy(snapshot => snapshot.AccountId, StringComparer.Ordinal)
            .Select(group => group.MaxBy(snapshot => snapshot.SyncedAt)!)
            .ToArray();
    }

    private MagixSnapshot? Decode(object? value)
    {
        if (value is null)
        {
            return null;
        }

        if (!protection.IsPropertyEncrypted(value))
        {
            throw new MagixProtectedPropertyException(SnapshotKey);
        }

        var plaintext = protection.Parse(SnapshotKey, value);
        return plaintext is string json && !ReferenceEquals(json, value)
            ? JsonSerializer.Deserialize<MagixSnapshot>(json)
            : null;
    }

    public void Save(MagixSnapshot snapshot, CancellationToken cancellationToken, bool selectAccount = true)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = protection.Prepare(SnapshotKey, JsonSerializer.Serialize(snapshot));
        if (!protection.IsPropertyEncrypted(value))
        {
            throw new MagixProtectedPropertyException(SnapshotKey);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var collection = storage.OpenCollection(CollectionName);
        collection.Upsert(snapshot.AccountId, new Dictionary<string, object?> { [SnapshotKey] = value });
        if (selectAccount ||
            Decode(collection.Get(RecordId)?.Fields.GetValueOrDefault(SnapshotKey))?.AccountId == snapshot.AccountId)
        {
            collection.Upsert(RecordId, new Dictionary<string, object?> { [SelectedAccountKey] = snapshot.AccountId });
        }
    }

    public void Delete() => storage.OpenCollection(CollectionName).Upsert(RecordId, new Dictionary<string, object?>());
}
