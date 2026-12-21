using SkyCD.SDK.Sources.Live.Configuration;

namespace SkyCD.Plugin.InternetSource.Magix.Configuration;

internal sealed class MagixSourceConfiguration : ILiveSourceConfigurationModel
{
    public bool IsEnabled { get; init; } = true;

    public string? AccountId { get; init; }

    public string? AccountFingerprint { get; init; }

    public string? Session { get; init; }
}
