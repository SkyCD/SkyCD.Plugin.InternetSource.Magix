namespace SkyCD.Plugin.InternetSource.Magix.Models;

internal sealed record MagixSnapshot(string AccountId, string AccountFingerprint, string? BrowserState,
    DateTimeOffset SyncedAt, string[] ProductNames, MagixProductDetails[]? ProductDetails = null,
    string? AccountEmail = null);
