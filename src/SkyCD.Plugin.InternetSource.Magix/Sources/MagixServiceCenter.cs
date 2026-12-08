using System.Net;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.SDK.Capabilities.Accounts;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal static class MagixServiceCenter
{
    internal const string BrowserPluginId = "SkyCD.Plugin.WebBrowser";
    internal const string Portal = "https://ap.magix.com/servicecenter/index.php?lang=US&style=embed14&module=";

    internal static async Task<ConnectedAccount?> ConnectAsync(IBrowserSignIn browser,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        ConnectedAccount? result = null;
        var cookies = await browser.SignInAsync(new Uri(Portal + "quickregister"), async (captured, cancel) =>
        {
            var (names, state, products) = await MagixHttpRefresh.ReadAsync(MagixHttpRefresh.SaveCookies(captured), cancel);
            if (names is null || state is null || products is null)
            {
                return false;
            }

            var (fingerprint, email) = await MagixHttpRefresh.ReadIdentityAsync(state, cancel);
            result = new ConnectedAccount(names, state, fingerprint, email, products);
            return true;
        }, timeout.Token);

        return cookies is null ? null : result;
    }

    internal sealed record ConnectedAccount(string[] Names, string State, string Fingerprint, string Email,
        MagixProductDetails[] Products);

}
