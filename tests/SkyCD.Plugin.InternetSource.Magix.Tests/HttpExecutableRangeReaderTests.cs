using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Net;
using System.Net.Http.Headers;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

public sealed class HttpExecutableRangeReaderTests
{
    private static readonly Uri Source = new("https://example.test/installer.exe");

    [Fact]
    public async Task OfflineInstallerArtworkDoesNotRequirePlatformSpecificFiles()
    {
        Assert.Null(await MagixInstallerArtwork.GetAsync(online: false, CancellationToken.None));
    }

    [Fact]
    public void ReadsAcrossPagesAndReusesAlreadyFetchedRanges()
    {
        var data = Enumerable.Range(0, 10000).Select(index => (byte)(index % 251)).ToArray();
        using var handler = new RangeHandler(data);
        using var client = new HttpClient(handler);
        var reader = new HttpExecutableRangeReader(client, Source, data.Length, default);

        using var first = reader.OpenRange(4090, 20);
        using var buffer = new MemoryStream();
        first.CopyTo(buffer);
        Assert.Equal(data[4090..4110], buffer.ToArray());

        using var second = reader.OpenRange(4092, 8);
        buffer.SetLength(0);
        second.CopyTo(buffer);
        Assert.Equal(data[4092..4100], buffer.ToArray());
        Assert.Equal([(0L, 4095L), (4096L, 8191L)], handler.Requests);
    }

    [Fact]
    public void RejectsFullExecutableResponses()
    {
        var data = new byte[8192];
        using var handler = new RangeHandler(data, ignoreRange: true);
        using var client = new HttpClient(handler);
        var reader = new HttpExecutableRangeReader(client, Source, data.Length, default);

        Assert.Throws<InvalidDataException>(() => reader.OpenRange(10, 4));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public void EnforcesTheTotalRangeBudget()
    {
        var data = new byte[128 * 1024];
        using var handler = new RangeHandler(data);
        using var client = new HttpClient(handler);
        var reader = new HttpExecutableRangeReader(client, Source, data.Length, default);

        for (var offset = 0; offset < 64 * 1024; offset += 4096)
        {
            using var page = reader.OpenRange(offset, 1);
        }

        Assert.Throws<InvalidDataException>(() => reader.OpenRange(64 * 1024, 1));
        Assert.Equal(16, handler.Requests.Count);
    }

    private sealed class RangeHandler(byte[] data, bool ignoreRange = false) : HttpMessageHandler
    {
        public List<(long Start, long End)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var range = Assert.Single(request.Headers.Range!.Ranges);
            var start = range.From!.Value;
            var end = range.To!.Value;
            Requests.Add((start, end));
            if (ignoreRange)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
            }

            var content = new ByteArrayContent(data[(int)start..((int)end + 1)]);
            content.Headers.ContentRange = new ContentRangeHeaderValue(start, end, data.Length);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content });
        }
    }
}
