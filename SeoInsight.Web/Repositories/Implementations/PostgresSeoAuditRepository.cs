using System.Data;
using System.Text.Json;
using Dapper;
using SeoInsight.Web.Infrastructure.Data;
using SeoInsight.Web.Models.Database;
using SeoInsight.Web.Models.Domain;
using SeoInsight.Web.Models.Dtos;
using SeoInsight.Web.Repositories.Interfaces;

namespace SeoInsight.Web.Repositories.Implementations;

/// <summary>
/// High-performance Dapper repository implementation persisting all SEO data to PostgreSQL.
/// All execution data (SERP competitors, chunks, RAG payloads, Gap analysis) is linked to run_id.
/// Supports Task editing and full audit columns.
/// </summary>
public sealed class PostgresSeoAuditRepository : ISeoAuditRepository, ITaskRepository
{
    private readonly IDbConnectionFactory _connectionFactory;
    private readonly ILogger<PostgresSeoAuditRepository> _logger;

    public PostgresSeoAuditRepository(
        IDbConnectionFactory connectionFactory,
        ILogger<PostgresSeoAuditRepository> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    // --- Task Operations ---
    public async Task<IEnumerable<TaskSummaryProjection>> GetAllTasksAsync(bool isFromDashboard = false, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        if (isFromDashboard)
        {
            var limit= await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(SqlQueries.GetDashboardSettingByKey, new { SettingKey = "dashboard_analyze_count" }, cancellationToken: ct));

            limit = limit > 0 ? limit : 5;
            return await conn.QueryAsync<TaskSummaryProjection>(
        new CommandDefinition(SqlQueries.GetTaskDetailsForDashboard, new { Limit = limit }, cancellationToken: ct));
        }
        return await conn.QueryAsync<TaskSummaryProjection>(
            new CommandDefinition(SqlQueries.GetAllTasksProjected, cancellationToken: ct));
    }

    public async Task<PagedResult<TaskSummaryProjection>> GetTasksPagedAsync(int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Max(1, Math.Min(100, pageSize));
        int offset = (page - 1) * pageSize;

        using var conn = _connectionFactory.CreateConnection();
        using var multi = await conn.QueryMultipleAsync(new CommandDefinition(SqlQueries.GetTasksPaged, new { Offset = offset, Limit = pageSize }, cancellationToken: ct));
        var items = (await multi.ReadAsync<TaskSummaryProjection>()).ToList();
        var totalCount = await multi.ReadFirstAsync<int>();

        return new PagedResult<TaskSummaryProjection>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<TaskSummaryProjection?> GetTaskByIdAsync(Guid taskId, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<TaskSummaryProjection>(
            new CommandDefinition(SqlQueries.GetTaskByIdProjected, new { TaskId = taskId }, cancellationToken: ct));
    }

    public async Task<bool> IsTaskNameExistsAsync(string taskName, Guid? excludeTaskId = null, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        return await conn.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                SqlQueries.IsTaskNameExists,
                new { TaskName = taskName, ExcludeTaskId = excludeTaskId },
                cancellationToken: ct));
    }

    public async Task<Guid> SaveTaskAsync(AuditTaskEntity task, CancellationToken ct = default)
    {
        if (task.TaskId == Guid.Empty)
        {
            task.TaskId = DbConstants.NewUuidV7();
        }

        task.UpdatedAt = DateTime.UtcNow;

        using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(SqlQueries.UpsertTask, task, cancellationToken: ct));
        return task.TaskId;
    }

    public async Task<bool> DeleteTaskAsync(Guid taskId, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        var rows = await conn.ExecuteAsync(new CommandDefinition(SqlQueries.DeleteTaskSoft, new { TaskId = taskId }, cancellationToken: ct));
        return rows > 0;
    }

    public async Task<Dictionary<Guid, List<decimal>>> GetRecentRanksForAllTasksAsync(CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        var rows = await conn.QueryAsync<(Guid TaskId, decimal AverageRank, DateTime StartedAt)>(
            new CommandDefinition(SqlQueries.GetRecentRanksForAllTasks, cancellationToken: ct));

        var dict = new Dictionary<Guid, List<decimal>>();
        foreach (var r in rows)
        {
            if (!dict.TryGetValue(r.TaskId, out var list))
            {
                list = new List<decimal>();
                dict[r.TaskId] = list;
            }
            list.Add(r.AverageRank);
        }
        return dict;
    }

    // --- Task Runs Mapping ---
    public async Task<Guid> SaveTaskRunAsync(TaskRunEntity run, CancellationToken ct = default)
    {
        if (run.RunId == Guid.Empty)
        {
            run.RunId = DbConstants.NewUuidV7();
        }

        if (string.IsNullOrWhiteSpace(run.ImplementedChangesJson))
        {
            run.ImplementedChangesJson = "[]";
        }

        run.UpdatedAt = DateTime.UtcNow;

        try
        {
            using var conn = _connectionFactory.CreateConnection();
            await conn.ExecuteAsync(new CommandDefinition(SqlQueries.InsertTaskRun, run, cancellationToken: ct));
            return run.RunId;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save task run record into task_runs table. RunId: {RunId}, TaskId: {TaskId}, Error: {Message}", run.RunId, run.TaskId, ex.Message);
            throw new InvalidOperationException($"Unable to persist task run {run.RunId} for task {run.TaskId}: {ex.Message}", ex);
        }
    }

    public async Task<TaskRunSummaryProjection?> GetRunByIdAsync(Guid runId, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<TaskRunSummaryProjection>(
            new CommandDefinition(SqlQueries.GetRunByIdProjected, new { RunId = runId }, cancellationToken: ct));
    }

    public async Task<IEnumerable<TaskRunSummaryProjection>> GetRunsByTaskIdAsync(Guid taskId, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryAsync<TaskRunSummaryProjection>(
            new CommandDefinition(SqlQueries.GetRunsByTaskIdProjected, new { TaskId = taskId }, cancellationToken: ct));
    }

    public async Task<PagedResult<TaskRunSummaryProjection>> GetRunsByTaskIdPagedAsync(Guid taskId, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Max(1, Math.Min(100, pageSize));
        int offset = (page - 1) * pageSize;

        using var conn = _connectionFactory.CreateConnection();
        using var multi = await conn.QueryMultipleAsync(new CommandDefinition(SqlQueries.GetRunsByTaskIdPaged, new { TaskId = taskId, Offset = offset, Limit = pageSize }, cancellationToken: ct));
        var items = (await multi.ReadAsync<TaskRunSummaryProjection>()).ToList();
        var totalCount = await multi.ReadFirstAsync<int>();

        return new PagedResult<TaskRunSummaryProjection>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<PagedResult<TaskRunSummaryProjection>> GetRecentRunsPagedAsync(Guid? taskId, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Max(1, Math.Min(100, pageSize));
        int offset = (page - 1) * pageSize;

        using var conn = _connectionFactory.CreateConnection();
        using var multi = await conn.QueryMultipleAsync(new CommandDefinition(
            SqlQueries.GetRecentRunsPaged,
            new { TaskId = taskId, Offset = offset, Limit = pageSize },
            cancellationToken: ct));
        var items = (await multi.ReadAsync<TaskRunSummaryProjection>()).ToList();
        var totalCount = await multi.ReadFirstAsync<int>();

        return new PagedResult<TaskRunSummaryProjection>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<IEnumerable<TaskRunSummaryProjection>> GetTaskChartRunsAsync(Guid taskId, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryAsync<TaskRunSummaryProjection>(
            new CommandDefinition(SqlQueries.GetTaskChartRuns, new { TaskId = taskId }, cancellationToken: ct));
    }

    // --- SERP Competitors (Linked by run_id) ---
    public async Task SaveCompetitorsAsync(Guid runId, Guid taskId, IEnumerable<SerpCompetitorEntity> competitors, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        if (conn.State != ConnectionState.Open) conn.Open();
        using var transaction = conn.BeginTransaction();

        try
        {
            foreach (var comp in competitors)
            {
                if (comp.CompetitorId == Guid.Empty) comp.CompetitorId = DbConstants.NewUuidV7();
                comp.RunId = runId;
                comp.TaskId = taskId;
                await conn.ExecuteAsync(new CommandDefinition(SqlQueries.InsertCompetitors, comp, transaction: transaction, cancellationToken: ct));
            }
            transaction.Commit();
        }
        catch (Exception ex)
        {
            transaction.Rollback();
            _logger.LogError(ex, "Failed to save SERP competitors for run {RunId}", runId);
            throw;
        }
    }

    public async Task<IEnumerable<CompetitorItemProjection>> GetCompetitorsByRunIdAsync(Guid runId, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryAsync<CompetitorItemProjection>(
            new CommandDefinition(SqlQueries.GetCompetitorsByRunIdProjected, new { RunId = runId }, cancellationToken: ct));
    }

    // --- RAG Input Payload Snapshot (Linked by run_id) ---
    public async Task SaveRagPayloadAsync(RagInputPayloadEntity payload, CancellationToken ct = default)
    {
        if (payload.PayloadId == Guid.Empty) payload.PayloadId = DbConstants.NewUuidV7();

        using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(SqlQueries.InsertRagPayload, payload, cancellationToken: ct));
    }

    public async Task<RagInputPayloadEntity?> GetRagPayloadByRunIdAsync(Guid runId, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<RagInputPayloadEntity>(
            new CommandDefinition(SqlQueries.GetRagPayloadByRunId, new { RunId = runId }, cancellationToken: ct));
    }

    // --- Content Chunks (Linked by run_id) ---
    public async Task SaveChunksAsync(IEnumerable<ContentChunkEntity> chunks, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        if (conn.State != ConnectionState.Open) conn.Open();
        using var transaction = conn.BeginTransaction();

        try
        {
            foreach (var chunk in chunks)
            {
                if (chunk.ChunkId == Guid.Empty) chunk.ChunkId = DbConstants.NewUuidV7();
                await conn.ExecuteAsync(new CommandDefinition(SqlQueries.InsertChunk, chunk, transaction: transaction, cancellationToken: ct));
            }
            transaction.Commit();
        }
        catch (Exception ex)
        {
            transaction.Rollback();
            _logger.LogError(ex, "Failed to save content chunks");
            throw;
        }
    }

    public async Task<IEnumerable<ContentChunkProjection>> GetChunksByRunIdAsync(Guid runId, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryAsync<ContentChunkProjection>(
            new CommandDefinition(SqlQueries.GetChunksByRunIdProjected, new { RunId = runId }, cancellationToken: ct));
    }

    public async Task<IEnumerable<ContentChunkProjection>> GetAllChunksAsync(CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryAsync<ContentChunkProjection>(
            new CommandDefinition(SqlQueries.GetAllChunksProjected, cancellationToken: ct));
    }

    // --- Gap Analysis Results (Linked by run_id) ---
    public async Task SaveGapAnalysisResultAsync(GapAnalysisResultEntity analysisResult, CancellationToken ct = default)
    {
        if (analysisResult.ResultId == Guid.Empty) analysisResult.ResultId = DbConstants.NewUuidV7();

        using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(SqlQueries.UpsertGapAnalysisResult, analysisResult, cancellationToken: ct));
    }

    public async Task<GapAnalysisProjection?> GetGapAnalysisByRunIdAsync(Guid runId, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<GapAnalysisProjection>(
            new CommandDefinition(SqlQueries.GetGapAnalysisByRunIdProjected, new { RunId = runId }, cancellationToken: ct));
    }

    // --- Legacy RunReport Compatibility ---
    public async Task<List<RunReport>> GetAllReportsAsync(CancellationToken ct = default)
    {
        try
        {
            var tasks = await GetAllTasksAsync(false, ct);
            var list = new List<RunReport>();
            foreach (var t in tasks)
            {
                var runs = await GetRunsByTaskIdAsync(t.TaskId, ct);
                foreach (var r in runs)
                {
                    list.Add(new RunReport
                    {
                        Id = r.RunId.ToString(),
                        TaskName = t.TaskName,
                        Website = t.TargetWebsite,
                        StartedAtUtc = r.StartedAt,
                        FinishedAtUtc = r.FinishedAt,
                        Status = r.RunStatus,
                        VisibilityScore = r.VisibilityScore,
                        Summary = r.Summary ?? string.Empty
                    });
                }
            }
            return list.OrderByDescending(r => r.StartedAtUtc).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reading reports from PostgreSQL");
            return [];
        }
    }

    // --- Debug Logs ---
    public async Task SaveSerpDebugLogAsync(SerpRequestDebugLogEntity log, CancellationToken ct = default)
    {
        if (log.Id == Guid.Empty)
        {
            log.Id = DbConstants.NewUuidV7();
        }

        using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(SqlQueries.InsertSerpDebugLog, log, cancellationToken: ct));
    }

    public async Task<IEnumerable<SerpRequestDebugLogEntity>> GetSerpDebugLogsByRunIdAsync(Guid runId, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryAsync<SerpRequestDebugLogEntity>(
            new CommandDefinition(SqlQueries.GetSerpDebugLogsByRunId, new { RunId = runId }, cancellationToken: ct));
    }

    // --- Method Audit Logs ---
    public async Task SaveMethodAuditLogAsync(MethodAuditLogEntity log, CancellationToken ct = default)
    {
        if (log.LogId == Guid.Empty)
        {
            log.LogId = DbConstants.NewUuidV7();
        }

        using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(SqlQueries.InsertMethodAuditLog, log, cancellationToken: ct));
    }

    public async Task<IEnumerable<MethodAuditLogEntity>> GetMethodAuditLogsAsync(
        Guid? runId = null,
        Guid? traceId = null,
        string? methodName = null,
        int limit = 200,
        CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryAsync<MethodAuditLogEntity>(
            new CommandDefinition(
                SqlQueries.GetMethodAuditLogsFiltered,
                new { RunId = runId, TraceId = traceId, MethodName = methodName, Limit = Math.Clamp(limit, 1, 1000) },
                cancellationToken: ct));
    }

    // --- Dashboard Settings ---
    public async Task<Dictionary<string, string>> GetDashboardSettingsAsync(CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        var rows = await conn.QueryAsync<DashboardSettingEntity>(
            new CommandDefinition(SqlQueries.GetDashboardSettings, cancellationToken: ct));

        return rows.ToDictionary(r => r.SettingKey, r => r.SettingValue, StringComparer.OrdinalIgnoreCase);
    }

    public async Task SaveDashboardSettingAsync(string key, string value, string? description = null, CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(
            SqlQueries.UpsertDashboardSetting,
            new { SettingKey = key, SettingValue = value, Description = description, UpdatedBy = "System" },
            cancellationToken: ct));
    }

    // --- Scheduled Tasks (PowerFlow) ---
    public async Task<IEnumerable<ScheduledTaskDto>> GetScheduledTaskDetailsAsync(CancellationToken ct = default)
    {
        using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryAsync<ScheduledTaskDto>(
            new CommandDefinition(SqlQueries.GetScheduledTaskDetails, cancellationToken: ct));
    }

    public async Task<RunReport?> GetReportByIdAsync(string id, CancellationToken ct = default)
    {
        var all = await GetAllReportsAsync(ct);
        return all.FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    public Task SaveReportAsync(RunReport report, CancellationToken ct = default)
    {
        return Task.CompletedTask;
    }
}
