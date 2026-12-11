namespace SkyCD.Plugin.InternetSource.Magix.Exceptions;

internal abstract class MagixBrowserException(string operation)
    : InvalidOperationException($"The MAGIX sign-in window could not {operation}.");
