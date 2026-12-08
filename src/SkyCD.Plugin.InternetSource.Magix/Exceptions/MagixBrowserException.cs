namespace SkyCD.Plugin.InternetSource.Magix.Exceptions;

internal sealed class MagixBrowserException(string operation)
    : InvalidOperationException($"The MAGIX sign-in window could not {operation}.");
