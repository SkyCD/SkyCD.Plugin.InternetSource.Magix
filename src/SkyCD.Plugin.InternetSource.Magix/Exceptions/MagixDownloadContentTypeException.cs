namespace SkyCD.Plugin.InternetSource.Magix.Exceptions;

internal sealed class MagixDownloadContentTypeException(string expected, string? actual)
    : IOException($"Expected MAGIX download content type '{expected}', but received '{actual ?? "(missing)"}'.");
