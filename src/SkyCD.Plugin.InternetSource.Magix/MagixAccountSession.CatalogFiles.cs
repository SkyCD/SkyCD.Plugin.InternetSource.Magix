using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession : ICatalogFileSource
{
    private static readonly MagixCatalogFiles CatalogFiles = new(MagixCatalogFiles.Client);

    bool ICatalogFileSource.CanCopyFile(CatalogRecord file, CatalogRecord parent) =>
        MagixCatalogFiles.GetLegacyAddress(file, parent) is not null;

    Task ICatalogFileSource.CopyFileAsync(CatalogRecord file, CatalogRecord parent, Stream destination,
        CancellationToken cancellationToken) =>
        CatalogFiles.CopyAsync(MagixCatalogFiles.GetLegacyAddress(file, parent)
            ?? throw new FileNotFoundException(null, file.Name), destination, cancellationToken);

    bool ICatalogFileSource.CanInspect(CatalogRecord file, string expectedMimeType) =>
        MagixCatalogFiles.GetInspectionAddress(file) is not null;

    Task<string?> ICatalogFileSource.CopyForInspectionAsync(CatalogRecord file, string expectedMimeType,
        Stream destination, Action downloading, CancellationToken cancellationToken) =>
        CatalogFiles.CopyForInspectionAsync(file, expectedMimeType, destination, downloading, cancellationToken);
}
