using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SeoInsight.Web.Models.Options;
using SeoInsight.Web.Services.Interfaces;

namespace SeoInsight.Web.Services.Implementations;

public sealed class TaskWebhookService : ITaskWebhookService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TaskWebhookOptions _options;
    private readonly ILogger<TaskWebhookService> _logger;

    public TaskWebhookService(
        IHttpClientFactory httpClientFactory,
        IOptions<TaskWebhookOptions> options,
        ILogger<TaskWebhookService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Serializes the payload and posts it to the flow in the background, so the browser request is not
    /// held up by the flow and is not cancelled if the browser disconnects (the caller's token is intentionally ignored).
    /// </summary>
    public Task SendAsync<TPayload>(TPayload payload, CancellationToken ct = default) where TPayload : class
    {
        var name = typeof(TPayload).Name;

        if (string.IsNullOrWhiteSpace(_options.Url))
        {
            _logger.LogWarning("TaskWebhook:Url is not configured; skipping {Payload} webhook.", name);
            return Task.CompletedTask;
        }

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var url = _options.Url;
        _logger.LogInformation("Webhook {Payload} queued.", name);

        _ = Task.Run(async () =>
        {
            try
            {
                var client = _httpClientFactory.CreateClient("TaskWebhookClient");
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await client.PostAsync(url, content);
                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Webhook {Payload} delivered (HTTP {Status}).", name, (int)response.StatusCode);
                }
                else
                {
                    _logger.LogError("Webhook {Payload} returned HTTP {Status}.", name, (int)response.StatusCode);
                }
            }
            catch (Exception ex)
            {
                // A timeout here usually means the flow answered late; the request was still delivered.
                _logger.LogError(ex, "Webhook {Payload} call failed.", name);
            }
        });

        return Task.CompletedTask;
    }
}
