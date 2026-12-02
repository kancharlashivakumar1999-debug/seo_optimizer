using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using SeoInsight.Web.Models.Options;

namespace SeoInsight.Web.Services.Implementations;

public sealed class PowerAutomateScheduleService : BackgroundService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TaskWebhookOptions _options;
    private readonly ILogger<PowerAutomateScheduleService> _logger;

    public PowerAutomateScheduleService(
        IHttpClientFactory httpClientFactory,
        IOptions<TaskWebhookOptions> options,
        ILogger<PowerAutomateScheduleService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(_options.ScheduledFlowUrl))
        {
            _logger.LogWarning("Scheduled Power Automate flow is disabled because TaskWebhook:ScheduledFlowUrl is not configured.");
            return;
        }

        if (!Uri.TryCreate(_options.ScheduledFlowUrl, UriKind.Absolute, out var flowUri) || flowUri.Scheme != Uri.UriSchemeHttps)
        {
            _logger.LogError("Scheduled Power Automate flow URL is invalid; expected an absolute HTTPS URL.");
            return;
        }

        var interval = TimeSpan.FromMinutes(_options.ScheduledFlowIntervalMinutes);
        _logger.LogInformation("Power Automate scheduled flow trigger is active with an interval of {IntervalMinutes} minutes.", _options.ScheduledFlowIntervalMinutes);

        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await TriggerFlowAsync(flowUri, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Power Automate scheduled flow service is stopping.");
        }
    }

    private async Task TriggerFlowAsync(Uri flowUri, CancellationToken stoppingToken)
    {
        var payload = new
        {
            eventType = "ScheduledTaskRun",
            triggeredAtUtc = DateTimeOffset.UtcNow
        };

        try
        {
            using var response = await _httpClientFactory.CreateClient("TaskWebhookClient")
                .PostAsJsonAsync(flowUri, payload, stoppingToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Scheduled Power Automate flow returned HTTP {StatusCode}.", (int)response.StatusCode);
                return;
            }

            _logger.LogInformation("Triggered scheduled Power Automate flow at {TriggeredAtUtc}.", payload.triggeredAtUtc);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Could not reach the scheduled Power Automate flow.");
        }
        catch (TaskCanceledException ex) when (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Scheduled Power Automate flow request timed out.");
        }
    }
}
