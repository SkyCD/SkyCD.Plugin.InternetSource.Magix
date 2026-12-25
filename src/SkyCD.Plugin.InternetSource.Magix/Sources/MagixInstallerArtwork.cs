using SkyCD.IO.IconResolver;
using SkyCD.SDK.Networking;
using SkyCD.Plugin.InternetSource.Magix.Models;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal static class MagixInstallerArtwork
{
    internal static async Task<IReadOnlyDictionary<Uri, byte[]>> GetAsync(
        IHttpClientService httpClient, MagixProductDetails[] products, bool online, CancellationToken cancellationToken,
        Func<Uri, CancellationToken, Task<byte[]?>>? extract = null)
    {
        var icons = new Dictionary<Uri, byte[]>();
        if (!online)
        {
            return icons;
        }

        using var client = new HttpClient(new PluginHttpMessageHandler(httpClient));
        foreach (var address in products.SelectMany(product => product.Downloads)
            .Select(download => download.Url).Where(IsInstallerAddress).Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                var icon = extract is null
                    ? await ReadIconAsync(client, address, timeout.Token).ConfigureAwait(false)
                    : await extract(address, timeout.Token).ConfigureAwait(false);
                if (icon is { Length: > 0 })
                {
                    icons.Add(address, icon);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or HttpRequestException)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        return icons;
    }

    private static bool IsInstallerAddress(Uri address) =>
        address.IsAbsoluteUri && address.Scheme == Uri.UriSchemeHttps && address.IsDefaultPort &&
        address.Host.EndsWith(".magix.com", StringComparison.OrdinalIgnoreCase) &&
        address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0 &&
        Path.GetExtension(address.AbsolutePath).Equals(".exe", StringComparison.OrdinalIgnoreCase);

    private static async Task<byte[]?> ReadIconAsync(HttpClient client, Uri address, CancellationToken cancellationToken)
    {
        await foreach (var frame in FileIconResolver.ExtractExecutableIconFramesAsync(
            client, address, 256 * 1024, 3, cancellationToken).ConfigureAwait(false))
        {
            return frame.Data.ToArray();
        }

        return null;
    }
}
