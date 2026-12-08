namespace SkyCD.Plugin.InternetSource.Magix.Exceptions;

internal sealed class MagixServiceCenterException()
    : Exception("MAGIX Service Center could not be read. Check the connection and try again.");
