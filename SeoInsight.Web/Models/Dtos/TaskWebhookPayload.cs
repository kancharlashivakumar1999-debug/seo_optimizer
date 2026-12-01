using System.Text.Json.Serialization;

namespace SeoInsight.Web.Models.Dtos;

/// <summary>Event names understood by the Power Automate flow.</summary>
public static class WebhookEvents
{
    public const string TaskCreated = "TaskCreated";
    public const string SerpCompleted = "SerpCompleted";
    public const string AnalysisCompleted = "AnalysisCompleted";
}

/// <summary>eventType = TaskCreated. Sent after a new task is saved.</summary>
public sealed class TaskWebhookPayload
{
    [JsonPropertyName("eventType")] public string EventType { get; set; } = WebhookEvents.TaskCreated;
    /// <summary>Saved task id; pass it to RunSerpAnalysis (as taskId) so the run is linked to this task.</summary>
    [JsonPropertyName("taskId")] public string TaskId { get; set; } = string.Empty;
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

/// <summary>eventType = SerpCompleted. Sent at the end of RunSerpAnalysis.</summary>
public sealed class SerpCompletedWebhookPayload
{
    [JsonPropertyName("eventType")] public string EventType { get; set; } = WebhookEvents.SerpCompleted;
    [JsonPropertyName("runId")] public string RunId { get; set; } = string.Empty;
    [JsonPropertyName("taskName")] public string TaskName { get; set; } = string.Empty;
    [JsonPropertyName("website")] public string Website { get; set; } = string.Empty;
    [JsonPropertyName("keyword")] public string Keyword { get; set; } = string.Empty;
    [JsonPropertyName("location")] public string Location { get; set; } = string.Empty;
    [JsonPropertyName("checkEngine")] public string CheckEngine { get; set; } = string.Empty;
    [JsonPropertyName("userEmail")] public string UserEmail { get; set; } = string.Empty;
    /// <summary>Omitted when the site was not found: the flow trigger schema rejects null for an integer field.</summary>
    [JsonPropertyName("currentPosition")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? CurrentPosition { get; set; }
    [JsonPropertyName("ragInputs")] public List<RagInputDto> RagInputs { get; set; } = [];
}

/// <summary>eventType = AnalysisCompleted. Sent at the end of StartAnalyzing.</summary>
public sealed class AnalysisCompletedWebhookPayload
{
    [JsonPropertyName("eventType")] public string EventType { get; set; } = WebhookEvents.AnalysisCompleted;
    [JsonPropertyName("runId")] public string RunId { get; set; } = string.Empty;
    [JsonPropertyName("taskName")] public string TaskName { get; set; } = string.Empty;
    [JsonPropertyName("website")] public string Website { get; set; } = string.Empty;
    [JsonPropertyName("keyword")] public string Keyword { get; set; } = string.Empty;
    [JsonPropertyName("location")] public string Location { get; set; } = string.Empty;
    [JsonPropertyName("userEmail")] public string UserEmail { get; set; } = string.Empty;
    [JsonPropertyName("success")] public bool Success { get; set; }
    /// <summary>Structured analysis object matching the Power Automate trigger schema ({ "summary": "..." }).</summary>
    [JsonPropertyName("analysis")] public AnalysisSummaryPayload Analysis { get; set; } = new();
}

public sealed class AnalysisSummaryPayload
{
    [JsonPropertyName("summary")] public string Summary { get; set; } = string.Empty;
}
