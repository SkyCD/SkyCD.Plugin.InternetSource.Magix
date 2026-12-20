using SkyCD.SDK.Services;
using System.Text.Json;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Collections;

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
        var collection = storage.GetCollection<MagixAccountRecord, string>(CollectionName);
        if (accountId is not null && collection.FindById(accountId) is { } account)
        {
            return Decode(account.ProtectedSnapshot);
        }

        var current = collection.FindById(RecordId);
        if (current?.SelectedAccountId is string selected)
        {
            return accountId is null && collection.FindById(selected) is { } record
                ? Decode(record.ProtectedSnapshot)
                : null;
        }

        var legacy = Decode(current?.ProtectedSnapshot);
        return accountId is null || legacy?.AccountId == accountId ? legacy : null;
    }

    public IReadOnlyList<MagixSnapshot> ReadAccounts(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return storage.GetCollection<MagixAccountRecord, string>(CollectionName).AsEnumerable()
            .Select(record => Decode(record.ProtectedSnapshot))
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
        if (value is not string || !protection.IsPropertyEncrypted(value))
        {
            throw new MagixProtectedPropertyException(SnapshotKey);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var collection = storage.GetCollection<MagixAccountRecord, string>(CollectionName);
        collection[snapshot.AccountId] = new MagixAccountRecord { Id = snapshot.AccountId, ProtectedSnapshot = value as string };
        if (selectAccount ||
            Decode(collection.FindById(RecordId)?.ProtectedSnapshot)?.AccountId == snapshot.AccountId)
        {
            collection[RecordId] = new MagixAccountRecord { Id = RecordId, SelectedAccountId = snapshot.AccountId };
        }
    }
}
