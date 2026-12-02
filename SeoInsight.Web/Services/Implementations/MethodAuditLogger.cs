using System.Text.Json;
using SeoInsight.Web.Infrastructure.Data;
using SeoInsight.Web.Models.Database;
using SeoInsight.Web.Repositories.Interfaces;
using SeoInsight.Web.Services.Interfaces;

namespace SeoInsight.Web.Services.Implementations;

/// <summary>
/// Persists structured step-by-step method execution and accuracy logs into PostgreSQL.
/// Failures in audit persistence are logged as warnings and never break primary business execution.
/// </summary>
public sealed class MethodAuditLogger : IMethodAuditLogger
{
    private readonly ISeoAuditRepository _auditRepository;
    private readonly ILogger<MethodAuditLogger> _logger;

    public MethodAuditTrace? ActiveTrace { get; private set; }

    public MethodAuditLogger(
        ISeoAuditRepository auditRepository,
        ILogger<MethodAuditLogger> logger)
    {
        _auditRepository = auditRepository;
        _logger = logger;
    }

    public MethodAuditTrace StartTrace(
        string controllerName,
        string methodName,
        string? correlationId = null,
        Guid? taskId = null,
        Guid? runId = null,
        bool setAsActive = true)
    {
        var trace = new MethodAuditTrace(
            DbConstants.NewUuidV7(),
            controllerName,
            methodName,
            correlationId,
            taskId,
            runId);
        if (setAsActive)
        {
            ActiveTrace = trace;
        }
        return trace;
    }

    public async Task LogStepAsync(
        MethodAuditTrace trace,
        string stepName,
        string stepStatus,
        string message,
        object? accuracyMetrics = null,
        Exception? exception = null,
        long? durationMs = null,
        CancellationToken ct = default)
    {
        try
        {
            var normalizedStatus = NormalizeStatus(stepStatus);
            var logLevel = normalizedStatus switch
            {
                "Failed" => "Error",
                "Warning" => "Warning",
                _ => "Information"
            };

            var metricsJson = accuracyMetrics == null
                ? "{}"
                : JsonSerializer.Serialize(accuracyMetrics);

            var entity = new MethodAuditLogEntity
            {
                LogId = DbConstants.NewUuidV7(),
                TraceId = trace.TraceId,
                CorrelationId = trace.CorrelationId,
                ControllerName = trace.ControllerName,
                MethodName = trace.MethodName,
                StepOrder = trace.NextStepOrder(),
                StepName = stepName,
                StepStatus = normalizedStatus,
                LogLevel = logLevel,
                TaskId = trace.TaskId,
                RunId = trace.RunId,
                DurationMs = durationMs,
                AccuracyMetricsJson = metricsJson,
                Message = message,
                ErrorDetails = exception?.ToString(),
                CreatedAt = DateTime.UtcNow
            };

            // Use CancellationToken.None when logging failures/rollbacks so aborted requests still capture audit trails.
            var effectiveCt = normalizedStatus == "Failed" ? CancellationToken.None : ct;
            await _auditRepository.SaveMethodAuditLogAsync(entity, effectiveCt);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist method audit log for {Controller}.{Method} step {StepName}",
                trace.ControllerName, trace.MethodName, stepName);
        }
    }

    public async Task LogActiveStepAsync(
        string stepName,
        string stepStatus,
        string message,
        object? accuracyMetrics = null,
        Exception? exception = null,
        long? durationMs = null,
        CancellationToken ct = default)
    {
        if (ActiveTrace == null)
        {
            return;
        }

        await LogStepAsync(ActiveTrace, stepName, stepStatus, message, accuracyMetrics, exception, durationMs, ct);
    }

    private static string NormalizeStatus(string status) => status switch
    {
        "Started" or "Success" or "Warning" or "Skipped" or "Failed" => status,
        _ => "Information".Equals(status, StringComparison.OrdinalIgnoreCase) ? "Success" : "Started"
    };
}
