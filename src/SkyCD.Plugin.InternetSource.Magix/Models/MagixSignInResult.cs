namespace SkyCD.Plugin.InternetSource.Magix.Models;

internal sealed record MagixSignInResult(bool Success, string? AccountId = null, string? Error = null);
