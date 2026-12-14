using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using SkyCD.UI.Dialogs;
using SkyCD.SDK.Capabilities.Ui;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession
{
    private const string RefreshCommand = "magix.source.refresh";
    private const string SignOutCommand = "magix.source.sign_out";

    internal Func<string, string, Task<bool>> ConfirmAccountActionAsync { get; init; } = async (title, question) =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime &&
        await Dispatcher.UIThread.InvokeAsync(() => QuestionDialog.AskAsync(title, question, icon: QuestionIcon.Question))
            == QuestionResult.Yes;

    public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
    [
        new(RefreshCommand, Text("menu.tools.magix.refresh", "Refresh MAGIX products"), "Tools", RequiresWritableFormat: true) { IsInteractive = true },
        new(SignOutCommand, Text("menu.tools.magix.sign_out", "Sign out of MAGIX"), "Tools") { IsInteractive = true },
    ];

    public async Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
        CancellationToken cancellationToken = default)
    {
        if (commandId is not (RefreshCommand or SignOutCommand))
        {
            return;
        }

        var folderId = context.Properties?.GetValueOrDefault("EntryId");
        if (folderId is null || !registered.TryGetValue(folderId, out var registration))
        {
            if (context.HostApi is { } host)
            {
                await host.NotifyAsync(Text("message.magix.selected_source_required",
                    "Select a MAGIX source folder first."), cancellationToken);
            }

            return;
        }

        if (commandId == RefreshCommand)
        {
            try
            {
                await RefreshRegisteredFolderAsync(folderId, registration.AccountId, registration.Token, cancellationToken);
            }
            catch (RemoteAuthenticationException)
            {
                if (!await ConfirmAccountActionAsync(
                        Text("dialog.magix.reconnect.title", "Reconnect MAGIX"),
                        Text("dialog.magix.reconnect.question", "Sign in to the account that supplies this folder?")))
                {
                    return;
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (!registered.TryGetValue(folderId, out var active) || !ReferenceEquals(active.Token, registration.Token))
                {
                    return;
                }

                var signIn = await SignInAsync(registration.AccountId, cancellationToken);
                if (signIn?.Success == true &&
                    snapshotStore.Read(cancellationToken, registration.AccountId) is { BrowserState: not null, ProductDetails: { } products })
                {
                    await PublishProductsAsync(folderId, registration.AccountId, products, registration.Token, cancellationToken);
                }
                else if (signIn?.Error is { } error && context.HostApi is { } host)
                {
                    await host.NotifyAsync(error, cancellationToken);
                }
            }
            return;
        }

        if (!await ConfirmAccountActionAsync(
                Text("dialog.magix.sign_out.title", "Sign out of MAGIX"),
                Text("dialog.magix.sign_out.question", "Sign out of the selected account? Imported catalog entries will remain.")))
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (registered.TryGetValue(folderId, out var selected) && ReferenceEquals(selected.Token, registration.Token))
        {
            await SignOutAsync(registration.AccountId, cancellationToken);
        }
    }

    private async Task RefreshRegisteredFolderAsync(string folderId, string accountId,
        ICatalogMediaToken token, CancellationToken cancellationToken)
    {
        MagixProductDetails[] products;
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!networkAvailability.IsOnline)
            {
                throw new RemoteConnectionException(Provider, "MAGIX Service Center");
            }

            if (snapshotStore.Read(cancellationToken, accountId) is not { BrowserState: { } state } snapshot)
            {
                throw new RemoteAuthenticationException(Provider);
            }

            var refreshed = await RefreshSnapshotAsync(snapshot, state, cancellationToken, selectAccount: false)
                .ConfigureAwait(false);
            if (refreshed is not { BrowserState: not null, ProductDetails: { } currentProducts })
            {
                throw new RemoteAuthenticationException(Provider);
            }

            products = currentProducts;
        }
        finally
        {
            Gate.Release();
        }

        await PublishProductsAsync(folderId, accountId, products, token, cancellationToken).ConfigureAwait(false);
    }
}
