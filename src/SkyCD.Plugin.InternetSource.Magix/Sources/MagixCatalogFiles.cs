using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Properties;
using SkyCD.Plugin.InternetSource.Magix.Configuration;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal sealed class MagixCatalogFiles(HttpClient client)
{
    internal static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    });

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
        file.Properties.GetValueOrDefault(MagixSourceConfiguration.RecordIdProperty) is string recordId &&
        recordId.StartsWith("magix:license:", StringComparison.Ordinal) &&
        Uri.TryCreate(file.Properties.GetValueOrDefault("URL") as string, UriKind.Absolute, out var address) &&
        address.Scheme == Uri.UriSchemeHttps && address.IsDefaultPort &&
        address.Host.EndsWith(".magix.com", StringComparison.OrdinalIgnoreCase) &&
        address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0 &&
        Path.GetExtension(address.AbsolutePath).Length > 0
            ? address
            : null;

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
