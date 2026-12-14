using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Net;
using System.Net.Http.Headers;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Properties;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

public sealed class MagixCatalogFilesTests
{
    [Theory]
    [InlineData("https://downloads.magix.com/installer.exe", true)]
    [InlineData("https://downloads.magix.com.attacker.invalid/installer.exe", false)]
    [InlineData("https://user@downloads.magix.com/installer.exe", false)]
    [InlineData("https://downloads.magix.com/installer.exe?token=secret", false)]
    [InlineData("http://downloads.magix.com/installer.exe", false)]
    public void LegacyTransferRequiresAValidatedAddressAndMatchingParent(string address, bool valid)
    {
        var parent = new CatalogRecord("account", "Account", CatalogRecordKind.Folder)
        {
            Properties = new Dictionary<string, object?>
            {
                ["AccountProvider"] = "magix",
                ["AccountKey"] = "account"
            }
        };
        var file = CreateFile("installer.exe", address);

        Assert.Equal(valid, MagixCatalogFiles.GetLegacyAddress(file, parent) is not null);
        Assert.Null(MagixCatalogFiles.GetLegacyAddress(file, parent with { Id = "other" }));
        Assert.Null(MagixCatalogFiles.GetInspectionSource(file));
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
        var notified = false;
        var source = new MagixCatalogFiles(client);
        var file = CreateFile("manual.pdf", "https://downloads.magix.com/manual.pdf", recordedType);

        var mimeType = await source.CopyForInspectionAsync(file, destination,
            () => notified = true, CancellationToken.None);

        Assert.Equal(copied ? "application/pdf" : null, mimeType);
        Assert.Equal(copied ? new byte[] { 1, 2, 3 } : [], destination.ToArray());
        Assert.Equal(requests, handler.RequestCount);
        Assert.Equal(requests == 2, notified);
    }

    private static CatalogRecord CreateFile(string name, string address, string? mimeType = null) => new("file", name, CatalogRecordKind.File)
    {
        ParentId = "account",
        Properties = new Dictionary<string, object?>
        {
            ["AccountProvider"] = "magix",
            ["AccountKey"] = "account",
            [KnownPropertyKeys.MimeType] = mimeType,
            ["URL"] = address
        }
    };

    private sealed class AssetHandler(string headType, string getType) : HttpMessageHandler
    {
        internal int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            var content = new ByteArrayContent(request.Method == HttpMethod.Head ? [] : [1, 2, 3]);
            content.Headers.ContentType = new MediaTypeHeaderValue(request.Method == HttpMethod.Head ? headType : getType);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
