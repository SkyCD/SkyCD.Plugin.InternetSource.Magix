using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Properties;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal sealed class MagixCatalogFiles(HttpClient client)
{
    internal static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    });

    internal static Uri? GetLegacyAddress(CatalogRecord file, CatalogRecord parent) =>
        file.ParentId == parent.Id && parent.Kind == CatalogRecordKind.Folder &&
        Equals(parent.Properties.GetValueOrDefault("AccountProvider"), "magix") &&
        parent.Properties.GetValueOrDefault("AccountKey") is string { Length: > 0 } account &&
        Equals(file.Properties.GetValueOrDefault("AccountKey"), account)
            ? GetAddress(file)
            : null;

    internal static (Uri Address, string MimeType)? GetInspectionSource(CatalogRecord file)
    {
        var address = GetAddress(file);
        var extension = Path.GetExtension(file.Name);
        return address is not null &&
               file.Properties.GetValueOrDefault(KnownPropertyKeys.MimeType) is string { Length: > 0 } mimeType &&
               !string.Equals(extension, ".exe", StringComparison.OrdinalIgnoreCase) &&
               string.Equals(extension, Path.GetExtension(address.AbsolutePath), StringComparison.OrdinalIgnoreCase)
            ? (address, mimeType)
            : null;
    }

    private static Uri? GetAddress(CatalogRecord file) =>
        file.Kind == CatalogRecordKind.File &&
        Equals(file.Properties.GetValueOrDefault("AccountProvider"), "magix") &&
        Uri.TryCreate(file.Properties.GetValueOrDefault("URL") as string, UriKind.Absolute, out var address) &&
        address.Scheme == Uri.UriSchemeHttps && address.IsDefaultPort &&
        address.Host.EndsWith(".magix.com", StringComparison.OrdinalIgnoreCase) &&
        address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0 &&
        Path.GetExtension(address.AbsolutePath).Length > 0
            ? address
            : null;

    internal async Task CopyAsync(Uri address, Stream destination, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
    }

    internal async Task<string?> CopyForInspectionAsync(CatalogRecord file,
        Stream destination, Action downloading, CancellationToken cancellationToken)
    {
        if (GetInspectionSource(file) is not { } source)
        {
            return null;
        }

        using var head = new HttpRequestMessage(HttpMethod.Head, source.Address);
        using var headers = await client.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        var mime = headers.Content.Headers.ContentType?.MediaType;
        if (!headers.IsSuccessStatusCode || !string.Equals(mime, source.MimeType, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        downloading();
        using var response = await client.GetAsync(source.Address, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode ||
            !string.Equals(response.Content.Headers.ContentType?.MediaType, mime, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        await response.Content.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
        return mime;
    }
}
