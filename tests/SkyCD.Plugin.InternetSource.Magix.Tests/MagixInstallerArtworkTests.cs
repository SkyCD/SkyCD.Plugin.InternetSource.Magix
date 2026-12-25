using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

public sealed class MagixInstallerArtworkTests
{
    [Fact]
    public async Task UsesEachDistinctInstallerUrlAndSkipsManualsAndUntrustedHosts()
    {
        var first = new Uri("https://downloads.magix.com/first.exe");
        var second = new Uri("https://downloads.magix.com/second.exe");
        MagixProductDetails[] products =
        [
            new("Example", null, [
                new("First", first, true), new("Second", second, true), new("Duplicate", first, true),
                new("Manual", new Uri("https://downloads.magix.com/manual.pdf"), false),
                new("Untrusted", new Uri("https://magix.com.example.test/setup.exe"), true)])
        ];
        var requests = new List<Uri>();
        var icons = await MagixInstallerArtwork.GetAsync(new TestHttpClientService(), products, true, default, (address, _) =>
        {
            requests.Add(address);
            return Task.FromResult<byte[]?>(address == first ? [1] : [2]);
        });

        Assert.Equal([first, second], requests);
        Assert.Equal(new byte[] { 1 }, icons[first]);
        Assert.Equal(new byte[] { 2 }, icons[second]);
    }

    [Fact]
    public async Task SendsInstallerRangeRequestsThroughTheHostService()
    {
        var address = new Uri("https://downloads.magix.com/setup.exe");
        MagixProductDetails[] products = [new("Example", null, [new("Setup", address, true)])];
        var methods = new List<HttpMethod>();
        var httpClient = new TestHttpClientService(request =>
        {
            methods.Add(request.Method);
            Assert.Equal(address, request.RequestUri);
            if (request.Method == HttpMethod.Head)
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
                response.Content.Headers.ContentLength = 4096;
                return response;
            }

            Assert.NotNull(request.Headers.Range);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[4096]) };
        });

        Assert.Empty(await MagixInstallerArtwork.GetAsync(httpClient, products, true, default));
        Assert.Equal([HttpMethod.Head, HttpMethod.Get], methods);
    }
}
