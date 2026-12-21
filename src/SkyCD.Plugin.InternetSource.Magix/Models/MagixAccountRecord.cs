using System.Text.Json.Serialization;
using SkyCD.SDK.Database.Collections;

namespace SkyCD.Plugin.InternetSource.Magix.Models;

internal sealed record MagixAccountRecord : IModel<string>
{
    public string Id { get; init; } = string.Empty;
    [JsonPropertyName("skycd.magix_session")]
    public string? ProtectedSnapshot { get; init; }
    [JsonPropertyName("skycd.magix_account_id")]
    public string? SelectedAccountId { get; init; }
}
