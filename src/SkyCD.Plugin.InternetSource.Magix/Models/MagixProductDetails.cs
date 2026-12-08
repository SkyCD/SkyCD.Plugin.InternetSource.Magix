namespace SkyCD.Plugin.InternetSource.Magix.Models;

internal sealed record MagixProductDetails(string Name, string? SerialNumber, MagixDownload[] Downloads);
