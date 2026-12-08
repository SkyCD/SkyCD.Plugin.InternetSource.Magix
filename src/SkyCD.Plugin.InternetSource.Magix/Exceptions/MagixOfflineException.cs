namespace SkyCD.Plugin.InternetSource.Magix.Exceptions;

internal sealed class MagixOfflineException()
    : Exception("MAGIX refresh is unavailable while offline.");
