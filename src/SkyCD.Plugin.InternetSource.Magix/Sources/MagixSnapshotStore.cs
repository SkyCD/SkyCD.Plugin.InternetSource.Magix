using System.Security.Cryptography;
using System.Text.Json;
using SkyCD.SDK.Services;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.SDK.Capabilities.Configuration;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal sealed class MagixSnapshotStore(IPluginSettingsStore store, ILocalDataProtector protector,
    string legacyPath)
{
    private const string SnapshotKey = "encryptedSnapshot";
    private static readonly byte[] Purpose = "SkyCD.Magix.ServiceCenter"u8.ToArray();
    private static readonly string LegacyPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "Magix", "snapshot");

    public MagixSnapshotStore(IPluginSettingsStore store, ILocalDataProtector protector)
        : this(store, protector, LegacyPath)
    {
    }

    public async Task<MagixSnapshot?> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] encrypted;
        if (store.TryGetValue(SnapshotKey, out var snapshot))
        {
            if (string.IsNullOrEmpty(snapshot))
            {
                return null;
            }

            encrypted = Convert.FromBase64String(snapshot);
        }
        else
        {
            if (!File.Exists(legacyPath))
            {
                return null;
            }

            encrypted = await File.ReadAllBytesAsync(legacyPath, cancellationToken);
        }

        var plaintext = protector.Unprotect(encrypted, Purpose);
        try
        {
            return JsonSerializer.Deserialize<MagixSnapshot>(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public void Save(MagixSnapshot snapshot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(snapshot);
        try
        {
            var encrypted = protector.Protect(plaintext, Purpose);
            cancellationToken.ThrowIfCancellationRequested();
            SaveEncrypted(Convert.ToBase64String(encrypted));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public void Delete() => SaveEncrypted(string.Empty);

    private void SaveEncrypted(string snapshot) =>
        store.SetValue(SnapshotKey, snapshot);
}
