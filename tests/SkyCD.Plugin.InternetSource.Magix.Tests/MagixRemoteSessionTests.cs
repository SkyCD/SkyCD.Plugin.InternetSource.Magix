using SkyCD.SDK.Database.Catalog.Properties;
using System;
using System.Linq;
using System.Collections.Generic;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

public sealed class MagixRemoteSessionTests
{
    [Theory]
    [InlineData("  Video ++ Pro – Édition  ", "magix:license:video-pro-édition")]
    [InlineData(" +! ", "magix:license:unnamed")]
    public void ProductRecordIdKeepsTheOriginalNormalization(string product, string expected) =>
        Assert.Equal(expected, MagixRemoteSession.RecordId(product));

    [Fact]
    public void ListsInstallerAndManualWithStableSourcePaths()
    {
        var installer = new Uri("https://dl03-cdn-1.magix.com/setup.exe");
        var manual = new Uri("https://dl03-cdn-1.magix.com/manual.pdf");
        MagixProductDetails[] products =
        [
            new("Example", "test-serial", [new("Installer", installer, true), new("Manual", manual, false)])
        ];
        byte[] installerIcon = [0, 0, 1, 0, 1, 0];
        using var session = new MagixRemoteSession("/account", products, new Dictionary<Uri, byte[]> { [installer] = installerIcon });
        var entries = session.ListDirectory("/account");
        Assert.Collection(entries, entry =>
        {
            Assert.Equal("Example.exe", entry.Name);
            Assert.Equal("test-serial", entry.Properties!["Serial number"]);
            Assert.Equal(installer.AbsoluteUri, entry.Properties["URL"]);
            Assert.Equal("/account/magix:license:example", entry.FullName);
            Assert.Equal("Example", entry.Properties[KnownPropertyKeys.Title]);
            var icon = Assert.IsType<byte[]>(entry.Properties[KnownPropertyKeys.Icon]);
            Assert.Equal(installerIcon, icon);
        }, entry =>
        {
            Assert.Equal("manual.pdf", entry.Name);
            Assert.Equal(manual.AbsoluteUri, entry.Properties!["URL"]);
            Assert.False(entry.Properties.ContainsKey("Serial number"));
            Assert.False(entry.Properties.ContainsKey(KnownPropertyKeys.Title));
            Assert.False(entry.Properties.ContainsKey(KnownPropertyKeys.Icon));
        });

        using var reopened = new MagixRemoteSession("/account", products);
        Assert.DoesNotContain(KnownPropertyKeys.Icon, reopened.ListDirectory("/account").First().Properties!.Keys);
        Assert.Equal(entries.Select(entry => entry.FullName), reopened.ListDirectory("/account").Select(entry => entry.FullName));
        Assert.Throws<RemoteDirectoryNotFoundException>(() => session.ListDirectory("/missing"));
    }
}
