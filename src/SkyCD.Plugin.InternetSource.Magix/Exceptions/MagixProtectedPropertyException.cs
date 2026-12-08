namespace SkyCD.Plugin.InternetSource.Magix.Exceptions;

internal sealed class MagixProtectedPropertyException(string name)
    : InvalidOperationException($"SkyCD could not protect or unlock the MAGIX property '{name}'.");
