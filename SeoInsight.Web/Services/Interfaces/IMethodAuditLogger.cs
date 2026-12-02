using System.Diagnostics;

namespace SeoInsight.Web.Services.Interfaces;

/// <summary>
/// Represents a single execution trace for a controller or service method.
/// </summary>
public sealed class MethodAuditTrace
{
    private int _stepOrder;
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    public Guid TraceId { get; }
    public string? CorrelationId { get; }
    public string ControllerName { get; }
    public string MethodName { get; }
    public Guid? TaskId { get; set; }
    public Guid? RunId { get; set; }
    public long TotalElapsedMs => _stopwatch.ElapsedMilliseconds;

    public MethodAuditTrace(
        Guid traceId,
        string controllerName,
        string methodName,
        string? correlationId = null,
        Guid? taskId = null,
        Guid? runId = null)
    {
        TraceId = traceId;
        ControllerName = controllerName;
        MethodName = methodName;
        CorrelationId = correlationId;
        TaskId = taskId;
        RunId = runId;
    }

    public int NextStepOrder() => Interlocked.Increment(ref _stepOrder);
}

/// <summary>
/// Reusable method-level step and accuracy audit logger backed by PostgreSQL.
/// </summary>
public interface IMethodAuditLogger
{
    MethodAuditTrace? ActiveTrace { get; }

    MethodAuditTrace StartTrace(
        string controllerName,
        string methodName,
        string? correlationId = null,
        Guid? taskId = null,
        Guid? runId = null,
        bool setAsActive = true);

    Task LogStepAsync(
        MethodAuditTrace trace,
        string stepName,
        string stepStatus,
        string message,
        object? accuracyMetrics = null,
        Exception? exception = null,
        long? durationMs = null,
        CancellationToken ct = default);

    Task LogActiveStepAsync(
        string stepName,
        string stepStatus,
        string message,
        object? accuracyMetrics = null,
        Exception? exception = null,
        long? durationMs = null,
        CancellationToken ct = default);
}
