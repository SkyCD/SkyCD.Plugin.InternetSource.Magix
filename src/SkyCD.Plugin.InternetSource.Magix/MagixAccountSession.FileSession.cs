using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.Database.Catalog.Properties;
using System.Linq;

using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession
{
    public async Task<bool> ExistsAsync(CatalogItem item, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (item.Kind != CatalogItemKind.File || item.Properties.GetValue<string>(KnownPropertyKeys.LiveSourceRecordId) is not { } path)
            return false;
        try
        {
            var (location, recordPath, folderId) = ResolveFilePath(path);
            using var session = await Task.Run(() => Connect(location, cancellationToken), cancellationToken).ConfigureAwait(false);
            if (snapshotStore.Read(cancellationToken, GetAccountId(location)) is { BrowserState: { } state })
            {
                await PersistSessionAsync(folderId, state, cancellationToken).ConfigureAwait(false);
            }
            var entry = session.ListDirectory(location.Path).FirstOrDefault(entry => entry.FullName == recordPath);
            if (entry?.Properties?.GetValueOrDefault("URL") is not string url || !Uri.TryCreate(url, UriKind.Absolute, out var address))
                return false;
            return await CatalogFiles.ExistsAsync(address, cancellationToken).ConfigureAwait(false);
        }
        catch (RemoteDirectoryNotFoundException)
        {
            return false;
        }
    }

    public async Task DownloadAsync(CatalogItem item, Stream destination, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = item.Kind == CatalogItemKind.File ? item.Properties.GetValue<string>(KnownPropertyKeys.LiveSourceRecordId) : null;
        if (path is null) throw new FileNotFoundException(item.Name);
        var (location, recordPath, folderId) = ResolveFilePath(path);
        using var session = await Task.Run(() => Connect(location, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        if (snapshotStore.Read(cancellationToken, GetAccountId(location)) is { BrowserState: { } state })
        {
            await PersistSessionAsync(folderId, state, cancellationToken).ConfigureAwait(false);
        }
        if (session is not IRemoteCatalogFileSession files)
        {
            throw new RemotePlatformNotSupportedException(Scheme);
        }

        await files.CopyFileToAsync(recordPath, destination, cancellationToken).ConfigureAwait(false);
    }

    void IDisposable.Dispose() => registered.Clear();

    private (RemoteLocation Location, string RecordPath, string FolderId) ResolveFilePath(string path)
    {
        if (path.Length < 3 || !path.StartsWith('/'))
        {
            throw new RemoteDirectoryNotFoundException(path);
        }

        var separator = path.IndexOf('/', 1);
        if (separator <= 1 || !registered.TryGetValue(path[1..separator], out var registration))
        {
            throw new RemoteDirectoryNotFoundException(path);
        }

        var accountPath = "/" + registration.AccountId;
        var recordId = path[(separator + 1)..];
        if (recordId.Length == 0 || recordId.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new RemoteDirectoryNotFoundException(path);
        }

        return (new RemoteLocation(Scheme, "account", DefaultPort, accountPath, "magix://account" + accountPath, DefaultTlsMode),
            accountPath + "/" + recordId, path[1..separator]);
    }
}
