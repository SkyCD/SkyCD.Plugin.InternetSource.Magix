using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

public sealed class MagixHttpRefreshTests
{
    [Fact]
    public async Task RawHtmlReadsSerialAndSeparatesInstallerFromManual()
    {
        var names = await ReadAsync("""
            <table class="FrameTable"><tr><td>
                <table class="myProductsDetailTable">
                    <tr><td class="tableColumnTypeHeadline"><b>Movie &amp; Audio</b></td></tr>
                    <tr><td class="myproducts_left_col"><b>Serial number:</b></td>
                        <td><span>test-serial</span><a href="#details">Show more details</a></td></tr>
                    <tr><td>Downloads:</td><td>
                        <a class="download" href="https://dl03-cdn-1.magix.com/setup.exe">Installation program</a>
                        <a class="download" href="https://dl03-cdn-1.magix.com/manual.pdf">Instructions</a>
                        <a class="download" href="https://dl03-cdn-1.magix.com/unsafe.exe?session=private">Private link</a>
                    </td></tr>
                </table>
            </td></tr></table>
            """);

        var product = Assert.Single(names!);
        Assert.Equal("Movie & Audio", product.Name);
        Assert.Equal("test-serial", product.SerialNumber);
        Assert.Collection(product.Downloads, installer => Assert.True(installer.IsInstaller), manual =>
        {
            Assert.False(manual.IsInstaller);
            Assert.EndsWith(".pdf", manual.Url.AbsolutePath);
        });
    }

    [Fact]
    public async Task DistinguishesEmptyLibraryFromSignIn()
    {
        Assert.Empty((await ReadAsync("<table class='FrameTable'><tr><td><div>My products</div></td></tr></table>"))!);
        Assert.Null(await ReadAsync("<form><input type='password'></form>"));
        await Assert.ThrowsAsync<MagixServiceCenterException>(() => ReadAsync("<p>Service unavailable</p>"));
    }

    [Fact]
    public async Task UnrelatedCookiesCannotBeReused()
    {
        var stored = MagixHttpRefresh.SaveCookies(
            [new Cookie("session", "secret", "/", "unrelated.invalid")]);

        var result = await MagixHttpRefresh.ReadAsync(stored, CancellationToken.None);

        Assert.Null(result.Names);
        Assert.Null(result.State);
    }

    private static async Task<MagixProductDetails[]?> ReadAsync(string html)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(html));
        return await MagixHttpRefresh.ReadProductsAsync(stream, CancellationToken.None);
    }
}
