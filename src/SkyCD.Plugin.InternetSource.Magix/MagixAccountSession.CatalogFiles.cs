using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession : ICatalogFileSource
{
    private static readonly MagixCatalogFiles CatalogFiles = new(MagixCatalogFiles.Client);

    async Task<bool> ICatalogFileSource.CanCopyFileAsync(CatalogRecord file, CancellationToken cancellationToken) =>
        await GetLegacyAddressAsync(file, cancellationToken).ConfigureAwait(false) is not null;

    async Task ICatalogFileSource.CopyFileAsync(CatalogRecord file, Stream destination, CancellationToken cancellationToken)
    {
        var address = await GetLegacyAddressAsync(file, cancellationToken).ConfigureAwait(false)
            ?? throw new FileNotFoundException(null, file.Name);
        await CatalogFiles.CopyAsync(address, destination, cancellationToken).ConfigureAwait(false);
    }

    bool ICatalogFileSource.CanInspect(CatalogRecord file) =>
        MagixCatalogFiles.GetInspectionSource(file) is not null;

    Task<string?> ICatalogFileSource.CopyForInspectionAsync(CatalogRecord file, Stream destination,
        Action downloading, CancellationToken cancellationToken) =>
        CatalogFiles.CopyForInspectionAsync(file, destination, downloading, cancellationToken);

    private async Task<Uri?> GetLegacyAddressAsync(CatalogRecord file, CancellationToken cancellationToken) =>
        Equals(file.Properties.GetValueOrDefault("AccountProvider"), Provider) &&
        file.ParentId is { } parentId &&
        await catalog.GetDocumentAsync(parentId, cancellationToken).ConfigureAwait(false) is { } parent
            ? MagixCatalogFiles.GetLegacyAddress(file, parent)
            : null;
}
