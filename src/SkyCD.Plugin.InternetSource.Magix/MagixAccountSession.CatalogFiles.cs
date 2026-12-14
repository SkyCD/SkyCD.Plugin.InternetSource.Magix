using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession : ICatalogFileSource
{
    private static readonly MagixCatalogFiles CatalogFiles = new(MagixCatalogFiles.Client);

    bool ICatalogFileSource.CanCopyFile(CatalogRecord file) => GetLegacyAddress(file) is not null;

    Task ICatalogFileSource.CopyFileAsync(CatalogRecord file, Stream destination, CancellationToken cancellationToken) =>
        CatalogFiles.CopyAsync(GetLegacyAddress(file)
            ?? throw new FileNotFoundException(null, file.Name), destination, cancellationToken);

    bool ICatalogFileSource.CanInspect(CatalogRecord file) =>
        MagixCatalogFiles.GetInspectionSource(file) is not null;

    Task<string?> ICatalogFileSource.CopyForInspectionAsync(CatalogRecord file, Stream destination,
        Action downloading, CancellationToken cancellationToken) =>
        CatalogFiles.CopyForInspectionAsync(file, destination, downloading, cancellationToken);

    private Uri? GetLegacyAddress(CatalogRecord file) =>
        file.ParentId is { } parentId && catalog.GetDocument(parentId) is { } parent
            ? MagixCatalogFiles.GetLegacyAddress(file, parent)
            : null;
}
