using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession : ICatalogFileSource
{
    private static readonly MagixCatalogFiles CatalogFiles = new(MagixCatalogFiles.Client);

    async Task<bool> ICatalogFileSource.CanCopyFileAsync(CatalogRecord file, CancellationToken cancellationToken) =>
        await GetLegacyAddressAsync(file, cancellationToken).ConfigureAwait(false) is not null;

    async Task<Stream?> ICatalogFileSource.OpenCatalogItemAsStreamAsync(CatalogRecord file,
        CancellationToken cancellationToken, bool forInspection)
    {
        if (forInspection)
        {
            return MagixCatalogFiles.GetInspectionSource(file) is { } source
                ? await CatalogFiles.OpenAsync(source.Address, cancellationToken, source.MimeType).ConfigureAwait(false)
                : null;
        }

        return await GetLegacyAddressAsync(file, cancellationToken).ConfigureAwait(false) is { } address
            ? await CatalogFiles.OpenAsync(address, cancellationToken).ConfigureAwait(false)
            : null;
    }

    bool ICatalogFileSource.CanInspect(CatalogRecord file) =>
        MagixCatalogFiles.GetInspectionSource(file) is not null;

    private async Task<Uri?> GetLegacyAddressAsync(CatalogRecord file, CancellationToken cancellationToken) =>
        Equals(file.Properties.GetValueOrDefault("AccountProvider"), Provider) &&
        file.ParentId is { } parentId &&
        await catalog.GetDocumentAsync(parentId, cancellationToken).ConfigureAwait(false) is { } parent
            ? MagixCatalogFiles.GetLegacyAddress(file, parent)
            : null;
}
