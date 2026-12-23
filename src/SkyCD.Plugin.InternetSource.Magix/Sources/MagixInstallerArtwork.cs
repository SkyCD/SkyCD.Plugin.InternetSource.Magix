using System.Runtime.InteropServices;
using SkyCD.IO.IconResolver;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal static class MagixInstallerArtwork
{
    // Windows 11 Windows Installer 5.0.26100.712. The pinned PE's ranges are available from Microsoft.
    private static readonly Uri RemoteInstaller = new("https://msdl.microsoft.com/download/symbols/msiexec.exe/EC036D9E2d000/msiexec.exe");
    private const long RemoteInstallerLength = 180224;
    private static readonly HttpClient Client = new(new HttpClientHandler { UseCookies = false });
    private static readonly SemaphoreSlim Gate = new(1);
    private static byte[]? icon;

    internal static async Task<byte[]?> GetAsync(bool online, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (icon is not null)
            {
                return icon;
            }

            if (OperatingSystem.IsWindows())
            {
                try
                {
                    var path = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
                    if (File.Exists(path) && FileIconResolver.ResolveWindowsPath(path, 32) is { } local)
                    {
                        return icon = local.Data.ToArray();
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or COMException)
                {
                    // The Windows Installer artwork is optional; the usual association remains usable.
                }
            }

            if (!online)
            {
                return null;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                return icon = await ReadRemoteIconAsync(Client, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or HttpRequestException)
            {
                return null;
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    internal static async Task<byte[]?> ReadRemoteIconAsync(HttpClient client, CancellationToken cancellationToken)
    {
        var ranges = new HttpExecutableRangeReader(client, RemoteInstaller, RemoteInstallerLength, cancellationToken);
        await foreach (var frame in FileIconResolver.ExtractExecutableIconFramesAsync(
            RemoteInstallerLength, ranges.OpenRange, 16 * 1024, 1, cancellationToken).ConfigureAwait(false))
        {
            return frame.Data.ToArray();
        }

        return null;
    }
}
