using SkyCD.SDK.Database.Catalog.Properties;
using System.Security.Cryptography;
using System.Text;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal sealed class MagixRemoteSession(string rootPath, MagixProductDetails[] products, IReadOnlyDictionary<Uri, byte[]>? installerIcons = null)
    : IRemoteCatalogFileSession
{
    internal const string RecordIdProperty = "skycd.magix_record_id";

    private static readonly MagixCatalogFiles CatalogFiles = new(MagixCatalogFiles.Client);
    private readonly RemoteEntry[] entries = BuildEntries(rootPath, products, installerIcons);

    public IReadOnlyList<RemoteEntry> ListDirectory(string path) =>
        path == rootPath ? entries : throw new RemoteDirectoryNotFoundException(path);

    public async Task CopyFileToAsync(string path, Stream destination, CancellationToken cancellationToken)
    {
        var url = entries.FirstOrDefault(entry => entry.FullName == path)?.Properties?.GetValueOrDefault("URL") as string;
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var address))
        {
            throw new FileNotFoundException(path);
        }

        await using var stream = await CatalogFiles.OpenAsync(address, cancellationToken).ConfigureAwait(false);
        await stream.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
    }

    internal static string RecordId(string product)
    {
        var normalized = new string(product.Trim().ToLowerInvariant()
            .Select(character => char.IsLetterOrDigit(character) ? character : '-').ToArray());
        var slug = string.Join("-", normalized.Split('-', StringSplitOptions.RemoveEmptyEntries));
        return $"magix:license:{(slug.Length == 0 ? "unnamed" : slug)}";
    }

    private static RemoteEntry[] BuildEntries(string rootPath, IEnumerable<MagixProductDetails> products, IReadOnlyDictionary<Uri, byte[]>? installerIcons)
    {
        var entries = new List<RemoteEntry>();
        foreach (var group in products.GroupBy(product => RecordId(product.Name), StringComparer.Ordinal))
        {
            var serial = group.Select(product => product.SerialNumber).FirstOrDefault(value => value is not null);
            var downloads = group.SelectMany(product => product.Downloads).DistinctBy(download => download.Url).ToArray();
            var primary = downloads.FirstOrDefault(download => download.IsInstaller);
            var productName = group.First().Name;
            entries.Add(CreateEntry(rootPath, productName + ".exe", group.Key, primary?.Url, serial, installerIcons, productName));

            foreach (var asset in downloads.Where(download => download != primary))
            {
                var assetId = $"{group.Key}-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(asset.Url.AbsoluteUri)))[..16]}";
                var name = Path.GetFileName(Uri.UnescapeDataString(asset.Url.AbsolutePath));
                entries.Add(CreateEntry(rootPath, name, assetId, asset.Url, asset.IsInstaller ? serial : null, installerIcons));
            }
        }

        return entries.ToArray();
    }

    private static RemoteEntry CreateEntry(string rootPath, string name, string recordId, Uri? url, string? serial,
        IReadOnlyDictionary<Uri, byte[]>? installerIcons, string? productName = null)
    {
        var properties = new Dictionary<string, object?> { [RecordIdProperty] = recordId };
        if (productName is not null)
        {
            properties[KnownPropertyKeys.Title] = productName;
        }

        if (url is not null)
        {
            properties["URL"] = url.AbsoluteUri;
        }

        if (serial is not null)
        {
            properties["Serial number"] = serial;
        }

        if (Path.GetExtension(name).Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
            url is not null && installerIcons is not null &&
            installerIcons.TryGetValue(url, out var installerIcon))
        {
            properties[KnownPropertyKeys.Icon] = installerIcon;
        }

        var safeName = name.Replace('/', '_').Replace('\\', '_');
        return new RemoteEntry(safeName, rootPath + "/" + recordId, rootPath, false, 0, null, null)
        {
            Properties = properties
        };
    }
}
