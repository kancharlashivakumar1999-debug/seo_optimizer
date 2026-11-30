namespace SeoInsight.Web.Models.Options;

/// <summary>
/// Power Automate HTTP trigger invoked whenever a task is created.
/// The URL contains a signature (sig=...), so keep it out of source control.
/// </summary>
public sealed class TaskWebhookOptions
{
    public const string SectionName = "TaskWebhook";

    public string Url { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 30;
}
