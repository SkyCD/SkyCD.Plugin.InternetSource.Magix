using System.Text.Json;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Storage;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal sealed class MagixSnapshotStore(IPluginDataStorage storage, IEncryptedPropertyService protection)
{
    private const string CollectionName = "account";
    private const string RecordId = "current";
    private const string SnapshotKey = "skycd.magix_snapshot";

    public MagixSnapshot? Read(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = storage.OpenCollection(CollectionName).Get(RecordId)?.Fields.GetValueOrDefault(SnapshotKey);
        if (value is null)
        {
            return null;
        }

        var properties = protection.ApplicationData;
        if (!properties.IsPropertyEncrypted(value) || properties.Parse(SnapshotKey, value) is not string json ||
            ReferenceEquals(json, value))
        {
            throw new MagixProtectedPropertyException(SnapshotKey);
        }

        return JsonSerializer.Deserialize<MagixSnapshot>(json);
    }

    public void Save(MagixSnapshot snapshot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var properties = protection.ApplicationData;
        var value = properties.Prepare(SnapshotKey, JsonSerializer.Serialize(snapshot));
        if (!properties.IsPropertyEncrypted(value))
        {
            throw new MagixProtectedPropertyException(SnapshotKey);
        }

        cancellationToken.ThrowIfCancellationRequested();
        storage.OpenCollection(CollectionName).Upsert(RecordId, new Dictionary<string, object?> { [SnapshotKey] = value });
    }

    public void Delete() => storage.OpenCollection(CollectionName).Upsert(RecordId, new Dictionary<string, object?>());
}
