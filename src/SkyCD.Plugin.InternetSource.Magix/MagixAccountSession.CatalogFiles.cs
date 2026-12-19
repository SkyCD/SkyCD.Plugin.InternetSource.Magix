using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Models;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.Exceptions;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession
{
    private static readonly MagixCatalogFiles CatalogFiles = new(MagixCatalogFiles.Client);

    async Task<Stream> ICatalogFileSource.OpenCatalogItemAsStreamAsync(CatalogItem file,
        CancellationToken cancellationToken)
    {
        return MagixCatalogFiles.GetInspectionSource(file) is { } source
            ? await CatalogFiles.OpenAsync(source.Address, cancellationToken, source.MimeType).ConfigureAwait(false)
            : throw new CatalogFileSourceNotSupportedException(file.Name);
    }
}
