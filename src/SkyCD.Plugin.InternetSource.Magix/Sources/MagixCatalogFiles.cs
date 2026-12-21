using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.SDK.Database.Catalog.Items;

using SkyCD.SDK.Database.Catalog.Properties;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal sealed class MagixCatalogFiles(HttpClient client)
{
    internal static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    });

    internal static (Uri Address, string MimeType)? GetInspectionSource(CatalogItem file)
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

    private static Uri? GetAddress(CatalogItem file) =>
        file.Kind == CatalogItemKind.File &&
        file.Properties.GetValueOrDefault(MagixRemoteSession.RecordIdProperty) is string recordId &&
        recordId.StartsWith("magix:license:", StringComparison.Ordinal) &&
        Uri.TryCreate(file.Properties.GetValueOrDefault("URL") as string, UriKind.Absolute, out var address) &&
        address.Scheme == Uri.UriSchemeHttps && address.IsDefaultPort &&
        address.Host.EndsWith(".magix.com", StringComparison.OrdinalIgnoreCase) &&
        address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0 &&
        Path.GetExtension(address.AbsolutePath).Length > 0
            ? address
            : null;

    internal async Task<bool> ExistsAsync(Uri address, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, address);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone)
            return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    internal async Task<Stream> OpenAsync(Uri address, CancellationToken cancellationToken, string? expectedMimeType = null)
    {
        if (expectedMimeType is null)
        {
            return await client.GetStreamAsync(address, cancellationToken).ConfigureAwait(false);
        }

        using var head = new HttpRequestMessage(HttpMethod.Head, address);
        using var headers = await client.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        ValidateResponse(headers, expectedMimeType);

        var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            ValidateResponse(response, expectedMimeType);
            var content = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return new MagixDownloadStream(content, response);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private static void ValidateResponse(HttpResponseMessage response, string expectedMimeType)
    {
        response.EnsureSuccessStatusCode();
        var actualMimeType = response.Content.Headers.ContentType?.MediaType;
        if (!string.Equals(actualMimeType, expectedMimeType, StringComparison.OrdinalIgnoreCase))
        {
            throw new MagixDownloadContentTypeException(expectedMimeType, actualMimeType);
        }
    }
}
