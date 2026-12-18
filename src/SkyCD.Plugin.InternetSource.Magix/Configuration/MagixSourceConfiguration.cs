using System.Text.Json.Serialization;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Plugin.InternetSource.Magix.Configuration;

internal sealed class MagixSourceConfiguration : ILiveSourceConfigurationModel
{
    internal const string RecordIdProperty = "skycd.magix_record_id";

    [JsonPropertyName(LiveSourceConfiguration.IsEnabledProperty)]
    public bool IsEnabled { get; init; } = true;

    [JsonPropertyName("skycd.magix_account_id")]
    public string? AccountId { get; init; }

}
