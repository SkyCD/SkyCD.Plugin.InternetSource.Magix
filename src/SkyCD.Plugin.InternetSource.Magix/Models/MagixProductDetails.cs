using SkyCD.SDK.Capabilities.Accounts;
namespace SkyCD.Plugin.InternetSource.Magix.Models;

internal sealed record MagixProductDetails(string Name, string? SerialNumber, AccountCatalogDownload[] Downloads);
