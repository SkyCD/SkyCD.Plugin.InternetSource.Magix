using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Avalonia.Controls;
using Avalonia.Platform;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;

namespace SkyCD.Plugin.InternetSource.Magix.Views;

/// <summary>Opens the MAGIX sign-in window with a private session for interactive HTTPS sign-in.</summary>
internal static class MagixSignInWindow
{
    /// <summary>
    /// Returns cookies scoped to the sign-in host after validation, or null if the window closes first.
    /// The validation callback must return false until the service recognizes the session as authenticated.
    /// </summary>
    public static Task<IReadOnlyList<Cookie>?> SignInAsync(Uri signInUrl,
        Func<IReadOnlyList<Cookie>, CancellationToken, Task<bool>> hasSignedIn,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(signInUrl);
        ArgumentNullException.ThrowIfNull(hasSignedIn);
        if (!signInUrl.IsAbsoluteUri || signInUrl.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("The sign-in URL must be an absolute HTTPS URL.", nameof(signInUrl));
        }

        return Dispatcher.UIThread.InvokeAsync(() => CaptureCookiesAsync(
            signInUrl, hasSignedIn, cancellationToken), DispatcherPriority.Normal, cancellationToken).GetTask().Unwrap();
    }

    internal static async Task<IReadOnlyList<Cookie>?> CaptureCookiesAsync(Uri initialUrl,
        Func<IReadOnlyList<Cookie>, CancellationToken, Task<bool>> hasSignedIn, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var window = new NativeWebDialog
        {
            Title = "MAGIX Sign-in",
            AdapterPreference = [WebViewAdapterType.WebView2, WebViewAdapterType.WkWebView, WebViewAdapterType.WebKitGtk]
        };
        window.EnvironmentRequested += ConfigurePrivateSession;
        var completed = new TaskCompletionSource<IReadOnlyList<Cookie>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = lifetime.Token;
        var validating = false;
        var navigationPending = false;
        window.Closing += (_, _) => completed.TrySetResult(null);
        window.NavigationCompleted += async (_, args) =>
        {
            if (completed.Task.IsCompleted || token.IsCancellationRequested)
            {
                return;
            }

            if (!args.IsSuccess)
            {
                completed.TrySetException(new MagixBrowserException("load the sign-in page"));
                return;
            }

            navigationPending = true;
            if (validating)
            {
                return;
            }

            var manager = window.TryGetCookieManager();
            if (manager is null)
            {
                completed.TrySetException(new MagixBrowserException("read session cookies"));
                return;
            }

            validating = true;
            try
            {
                while (navigationPending && !completed.Task.IsCompleted && !token.IsCancellationRequested)
                {
                    navigationPending = false;
                    var available = await manager.GetCookiesAsync();
                    var cookies = available.Where(cookie => MatchesDomain(initialUrl, cookie)).ToArray();
                    if (cookies.Length > 0 && await hasSignedIn(cookies, token))
                    {
                        completed.TrySetResult(cookies);
                    }
                }
            }
            catch (Exception exception)
            {
                completed.TrySetException(exception);
            }
            finally
            {
                validating = false;
            }
        };

        try
        {
            window.Source = initialUrl;
            window.Show();
            return await completed.Task.WaitAsync(token);
        }
        finally
        {
            await lifetime.CancelAsync();
            window.Close();
        }
    }

    internal static bool MatchesDomain(Uri origin, Cookie cookie)
    {
        var domain = cookie.Domain.TrimStart('.');
        return domain.Length > 0 && !cookie.Expired &&
            (origin.IdnHost.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
             (cookie.Domain.StartsWith('.') && origin.IdnHost.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)));
    }

    private static void ConfigurePrivateSession(object? sender, WebViewEnvironmentRequestedEventArgs args)
    {
        switch (args)
        {
            case WindowsWebView2EnvironmentRequestedEventArgs windows:
                windows.IsInPrivateModeEnabled = true;
                windows.ProfileName = Guid.NewGuid().ToString("N");
                windows.UserDataFolder = Path.Combine(Path.GetTempPath(), "SkyCD", "MagixSignIn");
                break;
            case AppleWKWebViewEnvironmentRequestedEventArgs apple:
                apple.NonPersistentDataStore = true;
                break;
            case GtkWebViewEnvironmentRequestedEventArgs gtk:
                gtk.EphemeralDataManager = true;
                break;
            default:
                throw new MagixBrowserException("isolate the sign-in session");
        }
    }
}
