using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SeoInsight.Web.Models.Dtos;
using SeoInsight.Web.Models.Options;

namespace SeoInsight.Web.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PowerFlowController : ControllerBase
{
    private readonly DashboardController _dashboardController;
    private readonly ILogger<PowerFlowController> _logger;
    private readonly string _scheduledFlowKey;

    public PowerFlowController(
        DashboardController dashboardController,
        ILogger<PowerFlowController> logger,
        IOptions<TaskWebhookOptions> webhookOptions)
    {
        _dashboardController = dashboardController;
        _logger = logger;
        _scheduledFlowKey = webhookOptions.Value.ScheduledFlowKey;
    }

    [HttpGet("dashboard-state")]
    public async Task<IActionResult> GetDashboardState(CancellationToken ct)
    {
        _logger.LogInformation("PowerFlow: GetDashboardState requested");
        return await _dashboardController.GetDashboardState(ct);
    }

    [HttpGet("recent-runs")]
    public async Task<IActionResult> GetRecentRunsPaged(
        [FromQuery] Guid? taskId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 8,
        CancellationToken ct = default)
    {
        _logger.LogInformation("PowerFlow: GetRecentRunsPaged requested for taskId {TaskId}, page {Page}", taskId, page);
        return await _dashboardController.GetRecentRunsPaged(taskId, page, pageSize, ct);
    }

    [HttpGet("tasks")]
    public async Task<IActionResult> GetTasksPaged(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken ct = default)
    {
        _logger.LogInformation("PowerFlow: GetTasksPaged requested (page {Page})", page);
        return await _dashboardController.GetTasksPaged(page, pageSize, ct);
    }

    [HttpGet("tasks/{id:guid}")]
    public async Task<IActionResult> GetTaskDetail(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken ct = default)
    {
        _logger.LogInformation("PowerFlow: GetTaskDetail requested for task {TaskId}", id);
        return await _dashboardController.GetTaskDetail(id, page, pageSize, ct);
    }

    [HttpGet("tasks/{id:guid}/chart-data")]
    public async Task<IActionResult> GetTaskChartData(Guid id, CancellationToken ct)
    {
        _logger.LogInformation("PowerFlow: GetTaskChartData requested for task {TaskId}", id);
        return await _dashboardController.GetTaskChartData(id, ct);
    }

    [HttpDelete("tasks/{id:guid}")]
    public async Task<IActionResult> DeleteTask(Guid id, CancellationToken ct)
    {
        _logger.LogInformation("PowerFlow: DeleteTask requested for task {TaskId}", id);
        return await _dashboardController.DeleteTask(id, ct);
    }

    [HttpPost("save-task")]
    [HttpPost("create-task")]
    public async Task<IActionResult> SaveTask([FromBody] JsonElement task, CancellationToken ct)
    {
        _logger.LogInformation("PowerFlow: SaveTask/CreateTask requested");
        return await _dashboardController.SaveTask(task, ct);
    }

    [HttpPost("run-serp-analysis")]
    [HttpPost("serp-analyzer")]
    public async Task<IActionResult> RunSerpAnalysis([FromBody] RunTaskRequest request, CancellationToken ct)
    {
        _logger.LogInformation("PowerFlow: RunSerpAnalysis/SerpAnalyzer requested for task {TaskId}, keyword {Keyword}", request?.TaskId, request?.Keyword);
        return await _dashboardController.RunSerpAnalysis(request!, ct);
    }

    [HttpPost("start-analyzing")]
    [HttpPost("start-analyzer")]
    public async Task<IActionResult> StartAnalyzing([FromBody] RagInputDto ragInput, CancellationToken ct)
    {
        _logger.LogInformation("PowerFlow: StartAnalyzing/StartAnalyzer requested for task {TaskId}", ragInput?.TaskId);
        return await _dashboardController.StartAnalyzing(ragInput!, ct);
    }

    [HttpPost("scheduled-run/{taskId:guid}")]
    public async Task<IActionResult> RunScheduledTask(
        Guid taskId,
        [FromHeader(Name = "X-Scheduled-Flow-Key")] string? suppliedKey,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_scheduledFlowKey))
        {
            _logger.LogError("Scheduled task execution is disabled because TaskWebhook:ScheduledFlowKey is not configured.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { success = false, message = "Scheduled task execution is not configured." });
        }

        var expectedBytes = Encoding.UTF8.GetBytes(_scheduledFlowKey);
        var suppliedBytes = Encoding.UTF8.GetBytes(suppliedKey ?? string.Empty);
        if (expectedBytes.Length != suppliedBytes.Length || !CryptographicOperations.FixedTimeEquals(expectedBytes, suppliedBytes))
        {
            return Unauthorized();
        }

        _logger.LogInformation("PowerFlow: scheduled run requested for task {TaskId}", taskId);
        return await _dashboardController.RunScheduledTask(taskId, ct);
    }

    [HttpGet("runs/{id:guid}")]
    public async Task<IActionResult> GetRunDetail(Guid id, CancellationToken ct)
    {
        _logger.LogInformation("PowerFlow: GetRunDetail requested for run {RunId}", id);
        return await _dashboardController.GetRunDetail(id, ct);
    }

    [HttpPost("save-run")]
    public async Task<IActionResult> SaveRun([FromBody] JsonElement runPayload, CancellationToken ct)
    {
        _logger.LogInformation("PowerFlow: SaveRun requested");
        return await _dashboardController.SaveRun(runPayload, ct);
    }

    [HttpGet("audit-logs")]
    public async Task<IActionResult> GetMethodAuditLogs(
        [FromQuery] Guid? runId = null,
        [FromQuery] Guid? traceId = null,
        [FromQuery] string? methodName = null,
        [FromQuery] int limit = 200,
        CancellationToken ct = default)
    {
        _logger.LogInformation("PowerFlow: GetMethodAuditLogs requested for runId {RunId}, method {Method}", runId, methodName);
        return await _dashboardController.GetMethodAuditLogs(runId, traceId, methodName, limit, ct);
    }
}
