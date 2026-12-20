using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog.Exceptions;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession
{
    IReadOnlyList<RemoteEntry> IRemoteCatalogSession.ListDirectory(string path)
    {
        var (location, _, _, _) = ResolveFilePath(path);
        using var session = Connect(location, CancellationToken.None);
        return session.ListDirectory(location.Path);
    }

    async Task IRemoteCatalogFileSession.CopyFileToAsync(string path, Stream destination, CancellationToken cancellationToken)
    {
        var (location, recordPath, folderId, token) = ResolveFilePath(path);
        using var session = await Task.Run(() => Connect(location, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        if (snapshotStore.Read(cancellationToken, GetAccountId(location)) is { BrowserState: { } state })
        {
            await PersistSessionAsync(folderId, token, state, cancellationToken).ConfigureAwait(false);
        }
        if (session is not IRemoteCatalogFileSession files)
        {
            throw new RemotePlatformNotSupportedException(Scheme);
        }

        await files.CopyFileToAsync(recordPath, destination, cancellationToken).ConfigureAwait(false);
    }

    void IDisposable.Dispose() => registered.Clear();

    private (RemoteLocation Location, string RecordPath, string FolderId, ILiveSourceWriter Token) ResolveFilePath(string path)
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
            accountPath + "/" + recordId, path[1..separator], registration.Token);
    }
}
