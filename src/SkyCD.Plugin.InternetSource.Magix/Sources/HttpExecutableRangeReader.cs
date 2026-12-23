using System.Net;
using System.Net.Http.Headers;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

/// <summary>Reads bounded ranges without fetching the entire remote executable.</summary>
internal sealed class HttpExecutableRangeReader(HttpClient client, Uri address, long length, CancellationToken cancellationToken)
{
    private const int PageSize = 4096;
    private const int MaximumDownloadedBytes = 64 * 1024;
    private readonly Dictionary<long, byte[]> pages = new();
    private int downloadedBytes;

    internal Stream OpenRange(long offset, int count)
    {
        if (offset < 0 || count <= 0 || offset > length - count)
        {
            throw new InvalidDataException("The executable resource range is outside the file.");
        }

        var result = new byte[count];
        var written = 0;
        while (written < count)
        {
            var position = offset + written;
            var pageOffset = position / PageSize * PageSize;
            if (!pages.TryGetValue(pageOffset, out var page))
            {
                page = ReadPage(pageOffset);
                pages.Add(pageOffset, page);
            }

            var start = (int)(position - pageOffset);
            var available = Math.Min(count - written, page.Length - start);
            page.AsSpan(start, available).CopyTo(result.AsSpan(written));
            written += available;
        }

        return new MemoryStream(result, writable: false);
    }

    private byte[] ReadPage(long offset)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var count = (int)Math.Min(PageSize, length - offset);
        if (count > MaximumDownloadedBytes - downloadedBytes)
        {
            throw new InvalidDataException("The installer icon range budget was exceeded.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.Range = new RangeHeaderValue(offset, offset + count - 1);
        using var response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .GetAwaiter().GetResult();
        var range = response.Content.Headers.ContentRange;
        if (response.StatusCode != HttpStatusCode.PartialContent || range?.Unit != "bytes" ||
            range.From != offset || range.To != offset + count - 1 || range.Length != length ||
            response.Content.Headers.ContentLength != count)
        {
            throw new InvalidDataException("The server did not return the requested executable range.");
        }

        var page = new byte[count];
        using var stream = response.Content.ReadAsStream(cancellationToken);
        stream.ReadExactlyAsync(page, cancellationToken).AsTask().GetAwaiter().GetResult();
        downloadedBytes += count;
        return page;
    }
}
