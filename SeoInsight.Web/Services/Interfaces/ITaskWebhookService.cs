namespace SeoInsight.Web.Services.Interfaces;

/// <summary>Posts events to the Power Automate flow. Implementations must never throw.</summary>
public interface ITaskWebhookService
{
    Task SendAsync<TPayload>(TPayload payload, CancellationToken ct = default) where TPayload : class;
}
