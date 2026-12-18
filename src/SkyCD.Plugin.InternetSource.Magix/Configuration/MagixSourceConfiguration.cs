using System.Text.Json.Serialization;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Plugin.InternetSource.Magix.Configuration;

internal sealed class MagixSourceConfiguration : ILiveSourceConfigurationModel
{
    [JsonPropertyName("skycd.magix_account_id")]
    public string? AccountId { get; init; }

    [JsonPropertyName("skycd.remote_sync_enabled")]
    public object? AutomaticRefresh { get; init; }
}
