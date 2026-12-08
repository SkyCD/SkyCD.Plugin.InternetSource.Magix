using System;
using System.Linq;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

public sealed class MagixRemoteSessionTests
{
    [Fact]
    public void ListsInstallerAndManualWithStablePathsAndRefreshedCredentials()
    {
        var installer = new Uri("https://dl03-cdn-1.magix.com/setup.exe");
        var manual = new Uri("https://dl03-cdn-1.magix.com/manual.pdf");
        MagixProductDetails[] products =
        [
            new("Example", "test-serial", [new("Installer", installer, true), new("Manual", manual, false)])
        ];
        using var session = new MagixRemoteSession("account", "renewed-cookie", products);
        var entries = session.ListDirectory("/");
        Assert.Collection(entries, entry =>
        {
            Assert.Equal("Example.exe", entry.Name);
            Assert.Equal("test-serial", entry.Properties!["Serial number"]);
            Assert.Equal(installer.AbsoluteUri, entry.Properties["URL"]);
            Assert.Equal("magix:license:example", entry.Properties["AccountRecordId"]);
        }, entry =>
        {
            Assert.Equal("manual.pdf", entry.Name);
            Assert.Equal(manual.AbsoluteUri, entry.Properties!["URL"]);
            Assert.False(entry.Properties.ContainsKey("Serial number"));
        });

        using var reopened = new MagixRemoteSession("account", "another-cookie", products);
        Assert.Equal(entries.Select(entry => entry.FullName), reopened.ListDirectory("/").Select(entry => entry.FullName));
        Assert.Throws<RemoteDirectoryNotFoundException>(() => session.ListDirectory("/missing"));
        Assert.Equal("account", session.GetCredentialsForStorage().Username);
        Assert.Equal("renewed-cookie", session.GetCredentialsForStorage().Password);
    }
}
