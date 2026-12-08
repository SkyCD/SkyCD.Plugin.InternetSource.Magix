namespace SkyCD.Plugin.InternetSource.Magix.Exceptions;

internal sealed class MagixBrowserPluginException()
    : Exception("MAGIX sign-in requires an enabled Web Browser plugin with cookie-session support.");
