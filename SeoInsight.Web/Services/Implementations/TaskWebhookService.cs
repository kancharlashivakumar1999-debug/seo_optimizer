using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SeoInsight.Web.Models.Dtos;
using SeoInsight.Web.Models.Options;
using SeoInsight.Web.Services.Interfaces;

namespace SeoInsight.Web.Services.Implementations;

public sealed class TaskWebhookService : ITaskWebhookService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TaskWebhookOptions _options;
    private readonly ILogger<TaskWebhookService> _logger;
    private readonly IMethodAuditLogger? _methodAudit;
    private readonly IServiceScopeFactory? _scopeFactory;

    public TaskWebhookService(
        IHttpClientFactory httpClientFactory,
        IOptions<TaskWebhookOptions> options,
        ILogger<TaskWebhookService> logger,
        IMethodAuditLogger? methodAudit = null,
        IServiceScopeFactory? scopeFactory = null)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
        _methodAudit = methodAudit;
        _scopeFactory = scopeFactory;
    }

    /// <summary>
    /// Serializes the payload and posts it to the flow in the background, so the browser request is not
    /// held up by the flow and is not cancelled if the browser disconnects (the caller's token is intentionally ignored).
    /// </summary>
    public async Task SendAsync<TPayload>(TPayload payload, CancellationToken ct = default) where TPayload : class
    {
        var name = typeof(TPayload).Name;
        var metadata = ExtractPayloadMetadata(payload);
        var parentTrace = _methodAudit?.ActiveTrace;
        var trace = _methodAudit?.StartTrace(
            nameof(TaskWebhookService),
            nameof(SendAsync),
            parentTrace?.CorrelationId,
            metadata.TaskId ?? parentTrace?.TaskId,
            metadata.RunId ?? parentTrace?.RunId,
            setAsActive: false);

        if (string.IsNullOrWhiteSpace(_options.Url))
        {
            _logger.LogWarning("TaskWebhook:Url is not configured; skipping {Payload} webhook.", name);
            if (_methodAudit != null && trace != null)
            {
                await _methodAudit.LogStepAsync(
                    trace,
                    "CheckWebhookConfig",
                    "Warning",
                    $"TaskWebhook:Url is not configured; skipped {name} webhook.",
                    new
                    {
                        payloadType = name,
                        metadata.EventType,
                        metadata.TaskName,
                        metadata.Website,
                        parentTraceId = parentTrace?.TraceId,
                        urlConfigured = false
                    },
                    ct: CancellationToken.None);
            }
            return;
        }

        var url = _options.Url;
        var sanitizedEndpoint = SanitizeWebhookUrl(url);

        if (_methodAudit != null && trace != null)
        {
            await _methodAudit.LogStepAsync(
                trace,
                "CheckWebhookConfig",
                "Success",
                $"Validated TaskWebhook configuration for {name}.",
                new
                {
                    payloadType = name,
                    metadata.EventType,
                    targetEndpoint = sanitizedEndpoint,
                    parentTraceId = parentTrace?.TraceId,
                    urlConfigured = true
                },
                ct: CancellationToken.None);
        }

        string json;
        var serSw = Stopwatch.StartNew();
        try
        {
            json = JsonSerializer.Serialize(payload, JsonOptions);
            serSw.Stop();
        }
        catch (Exception ex)
        {
            serSw.Stop();
            _logger.LogError(ex, "Failed to serialize webhook payload {Payload}.", name);
            if (_methodAudit != null && trace != null)
            {
                await _methodAudit.LogStepAsync(
                    trace,
                    "SerializePayload",
                    "Failed",
                    $"Failed to serialize {name} payload: {ex.Message}",
                    new { payloadType = name, metadata.EventType, parentTraceId = parentTrace?.TraceId },
                    exception: ex,
                    durationMs: serSw.ElapsedMilliseconds,
                    ct: CancellationToken.None);
            }
            return;
        }

        if (_methodAudit != null && trace != null)
        {
            await _methodAudit.LogStepAsync(
                trace,
                "SerializePayload",
                "Success",
                $"Serialized {name} webhook payload ({json.Length} bytes).",
                new
                {
                    payloadType = name,
                    metadata.EventType,
                    metadata.TaskName,
                    metadata.Website,
                    hasUserEmail = !string.IsNullOrWhiteSpace(metadata.UserEmail),
                    payloadBytes = json.Length,
                    parentTraceId = parentTrace?.TraceId
                },
                durationMs: serSw.ElapsedMilliseconds,
                ct: CancellationToken.None);
        }

        _logger.LogInformation("Webhook {Payload} queued.", name);
        if (_methodAudit != null && trace != null)
        {
            await _methodAudit.LogStepAsync(
                trace,
                "QueueBackgroundDelivery",
                "Started",
                $"Queued background HTTP POST for {name} webhook.",
                new { payloadType = name, metadata.EventType, targetEndpoint = sanitizedEndpoint, payloadBytes = json.Length },
                ct: CancellationToken.None);
        }

        _ = Task.Run(async () =>
        {
            var postSw = Stopwatch.StartNew();
            try
            {
                var client = _httpClientFactory.CreateClient("TaskWebhookClient");
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await client.PostAsync(url, content);
                postSw.Stop();

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Webhook {Payload} delivered (HTTP {Status}).", name, (int)response.StatusCode);
                    await LogBackgroundStepAsync(
                        trace,
                        "DeliverWebhookHttpPost",
                        "Success",
                        $"Webhook {name} delivered (HTTP {(int)response.StatusCode}).",
                        new
                        {
                            payloadType = name,
                            metadata.EventType,
                            targetEndpoint = sanitizedEndpoint,
                            httpStatusCode = (int)response.StatusCode,
                            payloadBytes = json.Length,
                            parentTraceId = parentTrace?.TraceId
                        },
                        durationMs: postSw.ElapsedMilliseconds);
                }
                else
                {
                    var responseBody = await response.Content.ReadAsStringAsync();
                    var preview = responseBody.Length > 500 ? responseBody[..500] : responseBody;
                    _logger.LogError("Webhook {Payload} returned HTTP {Status}.", name, (int)response.StatusCode);
                    await LogBackgroundStepAsync(
                        trace,
                        "DeliverWebhookHttpPost",
                        "Failed",
                        $"Webhook {name} returned HTTP {(int)response.StatusCode}.",
                        new
                        {
                            payloadType = name,
                            metadata.EventType,
                            targetEndpoint = sanitizedEndpoint,
                            httpStatusCode = (int)response.StatusCode,
                            responsePreview = preview,
                            parentTraceId = parentTrace?.TraceId
                        },
                        durationMs: postSw.ElapsedMilliseconds);
                }
            }
            catch (Exception ex)
            {
                postSw.Stop();
                // A timeout here usually means the flow answered late; the request was still delivered.
                _logger.LogError(ex, "Webhook {Payload} call failed.", name);
                await LogBackgroundStepAsync(
                    trace,
                    "DeliverWebhookHttpPost",
                    "Failed",
                    $"Webhook {name} HTTP POST failed: {ex.Message}",
                    new
                    {
                        payloadType = name,
                        metadata.EventType,
                        targetEndpoint = sanitizedEndpoint,
                        exceptionType = ex.GetType().Name,
                        parentTraceId = parentTrace?.TraceId
                    },
                    exception: ex,
                    durationMs: postSw.ElapsedMilliseconds);
            }
        });
    }

    private async Task LogBackgroundStepAsync(
        MethodAuditTrace? trace,
        string stepName,
        string stepStatus,
        string message,
        object? accuracyMetrics,
        Exception? exception = null,
        long? durationMs = null)
    {
        if (trace == null) return;

        try
        {
            if (_scopeFactory != null)
            {
                using var scope = _scopeFactory.CreateScope();
                var scopedAudit = scope.ServiceProvider.GetService<IMethodAuditLogger>();
                if (scopedAudit != null)
                {
                    await scopedAudit.LogStepAsync(trace, stepName, stepStatus, message, accuracyMetrics, exception, durationMs, CancellationToken.None);
                    return;
                }
            }

            if (_methodAudit != null)
            {
                await _methodAudit.LogStepAsync(trace, stepName, stepStatus, message, accuracyMetrics, exception, durationMs, CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to log background webhook audit step {StepName}", stepName);
        }
    }

    private static string SanitizeWebhookUrl(string rawUrl)
    {
        if (Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
        {
            return $"{uri.Scheme}://{uri.Authority}{uri.AbsolutePath}";
        }
        return "(configured)";
    }

    private static (string EventType, Guid? TaskId, Guid? RunId, string TaskName, string Website, string UserEmail) ExtractPayloadMetadata<TPayload>(TPayload payload)
    {
        return payload switch
        {
            TaskWebhookPayload p => (p.EventType, TryParseGuid(p.TaskId), null, p.TaskName, p.Website, p.UserEmail),
            SerpCompletedWebhookPayload p => (p.EventType, null, TryParseGuid(p.RunId), p.TaskName, p.Website, p.UserEmail),
            AnalysisCompletedWebhookPayload p => (p.EventType, null, TryParseGuid(p.RunId), p.TaskName, p.Website, p.UserEmail),
            _ => (typeof(TPayload).Name, null, null, string.Empty, string.Empty, string.Empty)
        };
    }

    private static Guid? TryParseGuid(string? value) =>
        Guid.TryParse(value, out var g) && g != Guid.Empty ? g : null;
}
