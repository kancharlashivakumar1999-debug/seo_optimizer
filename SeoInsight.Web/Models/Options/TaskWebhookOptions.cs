namespace SeoInsight.Web.Models.Options;

/// <summary>
/// Power Automate webhook settings, including the key used by scheduled task execution.
/// </summary>
public sealed class TaskWebhookOptions
{
    public const string SectionName = "TaskWebhook";

    public string Url { get; set; } = string.Empty;

    public string ScheduledFlowUrl { get; set; } = string.Empty;

    public string ScheduledFlowKey { get; set; } = string.Empty;

    public int ScheduledFlowIntervalMinutes { get; set; } = 10080;

    public int TimeoutSeconds { get; set; } = 30;
}
