using SkyCD.Plugin.InternetSource.Magix.Configuration;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Net;
using System.Net.Http.Headers;
using SkyCD.Plugin.InternetSource.Magix.Sources;

using SkyCD.SDK.Database.Catalog.Properties;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

public sealed class MagixCatalogFilesTests
{
    [Theory]
    [InlineData("https://downloads.magix.com/manual.pdf", true)]
    [InlineData("https://downloads.magix.com.attacker.invalid/manual.pdf", false)]
    [InlineData("https://user@downloads.magix.com/manual.pdf", false)]
    [InlineData("https://downloads.magix.com/manual.pdf?token=secret", false)]
    [InlineData("http://downloads.magix.com/manual.pdf", false)]
    public void InspectionRequiresAValidatedAddress(string address, bool valid)
    {
        var file = CreateFile("manual.pdf", address, "application/pdf");

        Assert.Equal(valid, MagixCatalogFiles.GetInspectionSource(file) is not null);
        Assert.Null(MagixCatalogFiles.GetInspectionSource(CreateFile("installer.exe",
            "https://downloads.magix.com/installer.exe", "application/octet-stream")));
    }

    [Theory]
    [InlineData("application/pdf", "application/pdf", "application/pdf", 2, true)]
    [InlineData(null, "application/pdf", "application/pdf", 0, false)]
    [InlineData("application/pdf", "text/html", "application/pdf", 1, false)]
    [InlineData("application/pdf", "application/pdf", "text/html", 2, false)]
    public async Task InspectionCopiesOnlyWhenBothResponsesMatchTheExpectedType(
        string? recordedType, string headType, string getType, int requests, bool copied)
    {
        using var handler = new AssetHandler(headType, getType);
        using var client = new HttpClient(handler);
        using var destination = new MemoryStream();
        var source = new MagixCatalogFiles(client);
        var file = CreateFile("manual.pdf", "https://downloads.magix.com/manual.pdf", recordedType);

        if (MagixCatalogFiles.GetInspectionSource(file) is { } inspection)
        {
            if (copied)
            {
                await using var stream = await source.OpenAsync(inspection.Address, CancellationToken.None, inspection.MimeType);
                Assert.False(handler.BodyDisposed);
                await stream.CopyToAsync(destination);
            }
            else
            {
                await Assert.ThrowsAsync<MagixDownloadContentTypeException>(() =>
                    source.OpenAsync(inspection.Address, CancellationToken.None, inspection.MimeType));
            }
        }
        else
        {
            Assert.Null(recordedType);
        }

        Assert.Equal(copied ? new byte[] { 1, 2, 3 } : [], destination.ToArray());
        Assert.Equal(requests, handler.RequestCount);
        Assert.Equal(requests == 2, handler.BodyDisposed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InspectionReportsHttpFailures(bool failHead)
    {
        using var handler = new AssetHandler("application/pdf", "application/pdf",
            headStatus: failHead ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK,
            getStatus: failHead ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable);
        using var client = new HttpClient(handler);
        var source = new MagixCatalogFiles(client);

        var failure = await Assert.ThrowsAsync<HttpRequestException>(() =>
            source.OpenAsync(new Uri("https://downloads.magix.com/manual.pdf"), CancellationToken.None, "application/pdf"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.StatusCode);
        Assert.Equal(failHead ? 1 : 2, handler.RequestCount);
        Assert.Equal(!failHead, handler.BodyDisposed);
    }

    [Fact]
    public async Task OrdinaryDownloadUsesOneRequestWithoutCheckingTheMediaType()
    {
        using var handler = new AssetHandler("text/html", "application/octet-stream");
        using var client = new HttpClient(handler);
        using var destination = new MemoryStream();
        var source = new MagixCatalogFiles(client);

        await using var stream = await source.OpenAsync(new Uri("https://downloads.magix.com/installer.exe"),
            CancellationToken.None);
        Assert.NotNull(stream);
        await stream.CopyToAsync(destination);

        Assert.Equal(1, handler.RequestCount);
        Assert.Equal(new byte[] { 1, 2, 3 }, destination.ToArray());
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.Gone, false)]
    public async Task ExistenceCheckUsesOnlyResponseHeaders(HttpStatusCode status, bool exists)
    {
        using var handler = new AssetHandler("application/octet-stream", "application/octet-stream", headStatus: status);
        using var client = new HttpClient(handler);
        var source = new MagixCatalogFiles(client);
        Assert.Equal(exists, await source.ExistsAsync(new Uri("https://downloads.magix.com/installer.exe"), CancellationToken.None));
        Assert.Equal(1, handler.RequestCount);
        Assert.False(handler.BodyDisposed);
    }

    [Fact]
    public async Task ExistenceCheckPropagatesAuthenticationFailure()
    {
        using var handler = new AssetHandler("application/octet-stream", "application/octet-stream", headStatus: HttpStatusCode.Unauthorized);
        using var client = new HttpClient(handler);
        var source = new MagixCatalogFiles(client);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            source.ExistsAsync(new Uri("https://downloads.magix.com/installer.exe"), CancellationToken.None));
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
    }

    private static CatalogItem CreateFile(string name, string address, string? mimeType = null) => new("file", name, CatalogItemKind.File)
    {
        ParentId = "account",
        Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection
        {
            [MagixRemoteSession.RecordIdProperty] = "magix:license:example",
            [KnownPropertyKeys.MimeType] = mimeType,
            ["URL"] = address
        }
    };

    private sealed class AssetHandler(string headType, string getType, HttpStatusCode headStatus = HttpStatusCode.OK,
        HttpStatusCode getStatus = HttpStatusCode.OK) : HttpMessageHandler
    {
        internal int RequestCount { get; private set; }
        internal bool BodyDisposed { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            var content = request.Method == HttpMethod.Head
                ? new ByteArrayContent([])
                : new TrackedContent(() => BodyDisposed = true);
            content.Headers.ContentType = new MediaTypeHeaderValue(request.Method == HttpMethod.Head ? headType : getType);
            return Task.FromResult(new HttpResponseMessage(request.Method == HttpMethod.Head ? headStatus : getStatus) { Content = content });
        }
    }

    private sealed class TrackedContent(Action disposed) : ByteArrayContent(new byte[] { 1, 2, 3 })
    {
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                disposed();
            }

            base.Dispose(disposing);
        }
    }
}
