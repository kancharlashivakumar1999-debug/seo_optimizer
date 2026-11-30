using System.Text.Json.Serialization;

namespace SeoInsight.Web.Models.Dtos;

/// <summary>Payload expected by the Power Automate "task created" flow.</summary>
public sealed class TaskWebhookPayload
{
    [JsonPropertyName("taskName")] public string TaskName { get; set; } = string.Empty;
    [JsonPropertyName("website")] public string Website { get; set; } = string.Empty;
    [JsonPropertyName("keyword")] public string Keyword { get; set; } = string.Empty;
    [JsonPropertyName("location")] public string Location { get; set; } = string.Empty;
    [JsonPropertyName("prompt")] public string Prompt { get; set; } = string.Empty;
    [JsonPropertyName("checkEngine")] public string CheckEngine { get; set; } = string.Empty;
    [JsonPropertyName("checksPerRun")] public int ChecksPerRun { get; set; } = 1;
    [JsonPropertyName("userEmail")] public string UserEmail { get; set; } = string.Empty;
    [JsonPropertyName("createdAt")] public string CreatedAt { get; set; } = string.Empty;
}
