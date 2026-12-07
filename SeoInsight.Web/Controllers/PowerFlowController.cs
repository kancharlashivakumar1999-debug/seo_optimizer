using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using SeoInsight.Web.Models.Dtos;
using SeoInsight.Web.Repositories.Interfaces;
using SeoInsight.Web.Services.Interfaces;

namespace SeoInsight.Web.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PowerFlowController : ControllerBase
{
    private readonly DashboardController _dashboardController;
    private readonly ISeoAuditRepository _auditRepository;
    private readonly IScheduledTaskService _scheduledTaskService;
    private readonly ILogger<PowerFlowController> _logger;

    public PowerFlowController(
        DashboardController dashboardController,
        ISeoAuditRepository auditRepository,
        IScheduledTaskService scheduledTaskService,
        ILogger<PowerFlowController> logger)
    {
        _dashboardController = dashboardController;
        _auditRepository = auditRepository;
        _scheduledTaskService = scheduledTaskService;
        _logger = logger;
    }

    [HttpPost("scheduled-run")]
    public async Task<IActionResult> RunScheduledTasks(CancellationToken ct)
    {
        _logger.LogInformation("PowerFlow: Scheduled run requested");
        var tasks = (await _auditRepository.GetAllTasksAsync(false, ct))
            .Where(task => string.Equals(task.Status, "Active", StringComparison.OrdinalIgnoreCase))
            .ToList();

        _dashboardController.ControllerContext = new ControllerContext { HttpContext = HttpContext };
        var results = new List<object>();
        int failedCount = 0;

        foreach (var task in tasks)
        {
            try
            {
                var runResult = await _dashboardController.RunScheduledSerpAnalysisAsync(new RunTaskRequest
                {
                    TaskId = task.TaskId.ToString(),
                    TaskName = task.TaskName,
                    Website = task.TargetWebsite,
                    Email = task.TargetEmail,
                    Keyword = task.TargetKeyword,
                    Location = task.TargetLocation,
                    Note = "Weekly scheduled analysis"
                }, ct);

                if (runResult is not OkObjectResult { Value: RunSerpAnalysisResponse serpResult } || !serpResult.Success)
                {
                    failedCount++;
                    int statusCode = runResult is ObjectResult objectResult ? objectResult.StatusCode ?? 500 : 500;
                    _logger.LogWarning("Scheduled SERP run failed for task {TaskId} with HTTP {StatusCode}", task.TaskId, statusCode);
                    results.Add(new
                    {
                        taskId = task.TaskId,
                        taskName = task.TaskName,
                        success = false,
                        error = $"SERP run failed with HTTP {statusCode}."
                    });
                    continue;
                }

                if (serpResult.RagInputs.Count == 0)
                {
                    failedCount++;
                    results.Add(new
                    {
                        taskId = task.TaskId,
                        taskName = task.TaskName,
                        runId = serpResult.RunId,
                        success = false,
                        error = "SERP run completed without analysis input."
                    });
                    continue;
                }

                var analyses = new List<object>();
                bool taskSucceeded = true;
                foreach (var ragInput in serpResult.RagInputs)
                {
                    var analysisResult = await _dashboardController.StartAnalyzing(ragInput,true, ct);
                    if (analysisResult is OkObjectResult analysis)
                    {
                        analyses.Add(analysis.Value!);
                    }
                    else
                    {
                        taskSucceeded = false;
                        int statusCode = analysisResult is ObjectResult analysisObjectResult
                            ? analysisObjectResult.StatusCode ?? 500
                            : 500;
                        analyses.Add(new { success = false, error = $"Analysis failed with HTTP {statusCode}." });
                    }
                }

                if (!taskSucceeded) failedCount++;
                results.Add(new
                {
                    taskId = task.TaskId,
                    taskName = task.TaskName,
                    runId = serpResult.RunId,
                    success = taskSucceeded,
                    analyses
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failedCount++;
                _logger.LogError(ex, "Scheduled analysis failed for task {TaskId}", task.TaskId);
                results.Add(new
                {
                    taskId = task.TaskId,
                    taskName = task.TaskName,
                    success = false,
                    error = ex.Message
                });
            }
        }

        return Ok(new
        {
            success = failedCount == 0,
            processedCount = tasks.Count,
            failedCount,
            results
        });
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
        return await _dashboardController.StartAnalyzing(ragInput!,true, ct);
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

    [HttpGet("task-details")]
    [HttpGet("scheduled-tasks")]
    public async Task<IActionResult> GetScheduledTaskDetails(CancellationToken ct)
    {
        _logger.LogInformation("PowerFlow: GetScheduledTaskDetails requested");
        var tasks = await _scheduledTaskService.GetScheduledTaskDetailsAsync(ct);
        return Ok(new { success = true, count = tasks.Count, tasks });
    }

    [HttpPost("run-task-flow")]
    [HttpPost("execute-task")]
    public async Task<IActionResult> RunTaskFlow([FromBody] RunTaskByIdRequest request, CancellationToken ct)
    {
        if (request == null || !Guid.TryParse(request.TaskId, out var taskId) || taskId == Guid.Empty)
        {
            return BadRequest(new { message = "A valid taskId is required." });
        }

        var task = await _auditRepository.GetTaskByIdAsync(taskId, ct);
        if (task == null)
        {
            return NotFound(new { message = $"Task '{taskId}' not found." });
        }

        _logger.LogInformation("PowerFlow: Executing full SERP + StartAnalyzing flow for TaskId {TaskId}", taskId);

        var runRequest = new RunTaskRequest
        {
            TaskId = task.TaskId.ToString(),
            TaskName = task.TaskName,
            Website = task.TargetWebsite,
            Email = !string.IsNullOrWhiteSpace(request.Email) ? request.Email : task.TargetEmail,
            Keyword = task.TargetKeyword,
            Location = task.TargetLocation,
            Note = request.Note ?? string.Empty
        };

        var serpActionResult = await _dashboardController.RunSerpAnalysis(runRequest, ct);
        if (serpActionResult is not OkObjectResult serpOk || serpOk.Value == null)
        {
            return serpActionResult;
        }

        var webJsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var serpJson = JsonSerializer.Serialize(serpOk.Value, webJsonOptions);
        using var doc = JsonDocument.Parse(serpJson);
        if (!doc.RootElement.TryGetProperty("ragInputs", out var ragInputsEl) ||
            ragInputsEl.ValueKind != JsonValueKind.Array ||
            ragInputsEl.GetArrayLength() == 0)
        {
            return StatusCode(500, new { message = "SERP analysis completed but did not produce any RAG input payload." });
        }

        var ragInput = JsonSerializer.Deserialize<RagInputDto>(
            ragInputsEl[0].GetRawText(),
            webJsonOptions);

        if (ragInput == null)
        {
            return StatusCode(500, new { message = "Failed to build RAG input payload for StartAnalyzing." });
        }

        return await _dashboardController.StartAnalyzing(ragInput, true, ct);
    }

    public sealed class RunTaskByIdRequest
    {
        public string TaskId { get; set; } = string.Empty;
        public string? Note { get; set; }
        public string? Email { get; set; }
    }
}
