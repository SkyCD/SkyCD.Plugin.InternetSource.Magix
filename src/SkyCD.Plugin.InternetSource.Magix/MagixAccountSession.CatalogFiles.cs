using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.Exceptions;
using SkyCD.SDK.Properties;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession
{
    private static readonly MagixCatalogFiles CatalogFiles = new(MagixCatalogFiles.Client);

    async Task<Stream> ICatalogFileSource.OpenCatalogItemAsStreamAsync(CatalogRecord file,
        CancellationToken cancellationToken)
    {
        if (file.Properties.ContainsKey(KnownPropertyKeys.MimeType))
        {
            return MagixCatalogFiles.GetInspectionSource(file) is { } source
                ? await CatalogFiles.OpenAsync(source.Address, cancellationToken, source.MimeType).ConfigureAwait(false)
                : throw new CatalogFileSourceNotSupportedException(file.Name);
        }

        return await GetLegacyAddressAsync(file, cancellationToken).ConfigureAwait(false) is { } address
            ? await CatalogFiles.OpenAsync(address, cancellationToken).ConfigureAwait(false)
            : throw new CatalogFileSourceNotSupportedException(file.Name);
    }

    private async Task<Uri?> GetLegacyAddressAsync(CatalogRecord file, CancellationToken cancellationToken)
    {
        using var repository = catalog.GetCatalogRepository();
        return Equals(file.Properties.GetValueOrDefault("AccountProvider"), Provider) &&
        file.ParentId is { } parentId &&
        await repository.GetDocumentAsync(parentId, cancellationToken).ConfigureAwait(false) is { } parent
            ? MagixCatalogFiles.GetLegacyAddress(file, parent)
            : null;
    }
}
