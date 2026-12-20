using SkyCD.SDK.Capabilities.Sources;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.SDK.Models;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog.Exceptions;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession
{
    public async Task RefreshAsync(CatalogItem folder, ILiveSourceWriter token, IProgress<int>? progress,
        CancellationToken cancellationToken)
    {
        var folderId = folder.Id;
        if (!registered.TryGetValue(folderId, out var registration) || !ReferenceEquals(registration.Token, token))
        {
            return;
        }

        progress?.Report(10);
        try
        {
            await RefreshRegisteredFolderAsync(folderId, registration.AccountId, token, progress, cancellationToken);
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
            if (!registered.TryGetValue(folderId, out var active) || !ReferenceEquals(active.Token, token))
            {
                return;
            }

            var signIn = await SignInAsync(registration.AccountId, cancellationToken);
            if (signIn?.Success == true &&
                snapshotStore.Read(cancellationToken, registration.AccountId) is { BrowserState: { } state, ProductDetails: { } products })
            {
                await PersistSessionAsync(folderId, token, state, cancellationToken);
                progress?.Report(70);
                await PublishProductsAsync(folderId, registration.AccountId, products, token, cancellationToken);
            }
            else if (signIn?.Error is not null)
            {
                throw;
            }
        }

        progress?.Report(100);
    }

    private async Task RefreshRegisteredFolderAsync(string folderId, string accountId,
        ILiveSourceWriter token, IProgress<int>? progress, CancellationToken cancellationToken)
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
            await PersistSessionAsync(folderId, token, refreshed.BrowserState, cancellationToken).ConfigureAwait(false);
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

        progress?.Report(70);
        await PublishProductsAsync(folderId, accountId, products, token, cancellationToken).ConfigureAwait(false);
    }
}
