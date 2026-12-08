using System;
using System.Net;
using Xunit;

using SkyCD.Plugin.InternetSource.Magix.Views;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

public sealed class MagixSignInWindowTests
{
    [Theory]
    [InlineData("ap.magix.com", true)]
    [InlineData(".magix.com", true)]
    [InlineData("magix.com", false)]
    [InlineData(".notmagix.com", false)]
    [InlineData("other.magix.com", false)]
    public void ScopesCookiesToTheSignInHost(string domain, bool expected)
    {
        var cookie = new Cookie("session", "sample", "/", domain);

        Assert.Equal(expected, MagixSignInWindow.MatchesDomain(new Uri("https://ap.magix.com/"), cookie));
    }
}
