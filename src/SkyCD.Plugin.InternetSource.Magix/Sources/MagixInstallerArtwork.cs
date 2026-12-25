using Espresso3389.HttpStream;
using System.Net;
using SkyCD.IO.IconResolver;
using SkyCD.Plugin.InternetSource.Magix.Models;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal static class MagixInstallerArtwork
{
    private static readonly HttpClient Client = new(new PartialResponseHandler(
        new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }));

    internal static async Task<IReadOnlyDictionary<Uri, byte[]>> GetAsync(
        MagixProductDetails[] products, bool online, CancellationToken cancellationToken,
        Func<Uri, CancellationToken, Task<byte[]?>>? extract = null)
    {
        var icons = new Dictionary<Uri, byte[]>();
        if (!online)
        {
            return icons;
        }

        foreach (var address in products.SelectMany(product => product.Downloads)
            .Select(download => download.Url).Where(IsInstallerAddress).Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                if (await (extract ?? ReadIconAsync)(address, timeout.Token).ConfigureAwait(false) is { Length: > 0 } icon)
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

    private static async Task<byte[]?> ReadIconAsync(Uri address, CancellationToken cancellationToken)
    {
        using var cache = new MemoryStream();
        using var source = await HttpStream.CreateAsync(address, cache, false, 4096, null, Client, cancellationToken)
            .ConfigureAwait(false);
        await foreach (var frame in FileIconResolver.ExtractExecutableIconFramesAsync(
            source, 256 * 1024, 3, cancellationToken).ConfigureAwait(false))
        {
            return frame.Data.ToArray();
        }

        return null;
    }

    internal sealed class PartialResponseHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (request.Method == HttpMethod.Head && response.IsSuccessStatusCode &&
                response.Content.Headers.ContentLength is > 0)
            {
                return response;
            }

            var requested = request.Headers.Range?.Ranges.SingleOrDefault();
            var actual = response.Content.Headers.ContentRange;
            if (response.StatusCode == HttpStatusCode.PartialContent && requested?.From is long start &&
                requested.To is long end && actual is { Unit: "bytes", Length: long total } &&
                actual.From == start && actual.To == end && end < total &&
                response.Content.Headers.ContentLength == end - start + 1 &&
                response.Content.Headers.ContentEncoding.Count == 0)
            {
                return response;
            }

            response.Dispose();
            throw new HttpRequestException("The installer server did not return the requested partial response.");
        }
    }
}
