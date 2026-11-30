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

    public async Task SendAsync<TPayload>(TPayload payload, CancellationToken ct = default) where TPayload : class
    {
        if (string.IsNullOrWhiteSpace(_options.Url))
        {
            _logger.LogWarning("TaskWebhook:Url is not configured; skipping {Payload} webhook.", typeof(TPayload).Name);
            return;
        }

        try
        {
            var client = _httpClientFactory.CreateClient("TaskWebhookClient");
            using var content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(_options.Url, content, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Webhook {Payload} returned {Status}", typeof(TPayload).Name, (int)response.StatusCode);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogError(ex, "Webhook {Payload} call failed", typeof(TPayload).Name);
        }
    }
}
