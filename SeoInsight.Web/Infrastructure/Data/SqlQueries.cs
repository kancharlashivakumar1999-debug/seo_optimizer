namespace SeoInsight.Web.Infrastructure.Data;

/// <summary>
/// Static class housing all optimized, projected SQL queries for Dapper.
/// Explicit column projections with aliases. Every child record is linked to run_id.
/// </summary>
public static class SqlQueries
{
    // --- Audit Tasks ---
    public const string GetAllTasksProjected = @"
        SELECT 
            t.task_id AS TaskId,
            t.task_name AS TaskName,
            t.target_website AS TargetWebsite,
            COALESCE(t.target_email, '') AS TargetEmail,
            COALESCE(t.target_keyword, '') AS TargetKeyword,
            COALESCE(t.target_location, '') AS TargetLocation,
            t.target_keywords::text AS TargetKeywordsJson,
            t.target_locations::text AS TargetLocationsJson,
            t.prompt_template AS PromptTemplate,
            t.check_engine AS CheckEngine,
            t.repeats_per_run AS RepeatsPerRun,
            COALESCE(t.is_scheduled, FALSE) AS IsScheduled,
            t.status AS Status,
            t.created_at AS CreatedAt,
            t.updated_at AS UpdatedAt,
            t.created_by AS CreatedBy,
            t.updated_by AS UpdatedBy,
            COUNT(r.run_id)::int AS TotalRuns,
            (SELECT r2.average_rank FROM task_runs r2 WHERE r2.task_id = t.task_id AND r2.is_active = TRUE ORDER BY r2.created_at DESC LIMIT 1) AS LatestAverageRank,
            (SELECT r3.average_rank FROM task_runs r3 WHERE r3.task_id = t.task_id AND r3.is_active = TRUE ORDER BY r3.created_at DESC OFFSET 1 LIMIT 1) AS PreviousAverageRank,
            (SELECT r4.started_at FROM task_runs r4 WHERE r4.task_id = t.task_id AND r4.is_active = TRUE ORDER BY r4.created_at DESC LIMIT 1) AS LastRunAt
        FROM audit_tasks t
        LEFT JOIN task_runs r ON r.task_id = t.task_id AND r.is_active = TRUE
        WHERE t.is_active = TRUE
        GROUP BY t.task_id, t.task_name, t.target_website, t.target_email, t.target_keyword, t.target_location, t.target_keywords, t.target_locations, t.prompt_template, t.check_engine, t.repeats_per_run, t.is_scheduled, t.status, t.created_at, t.updated_at, t.created_by, t.updated_by
        ORDER BY t.created_at DESC;";


    public const string GetTaskDetailsForDashboard = @"
WITH latest_5_tasks AS (
   SELECT task_id
FROM (
    SELECT
        task_id,
        MAX(created_at) AS latest_created_at
    FROM public.task_runs
    WHERE average_rank IS NOT NULL
      AND average_rank <> 0
    GROUP BY task_id
    HAVING COUNT(*) > 1
) AS latest_runs
ORDER BY latest_created_at DESC
LIMIT  @limit
)
SELECT 
    t.task_id AS TaskId,
    t.task_name AS TaskName,
    t.target_website AS TargetWebsite,
    COALESCE(t.target_email, '') AS TargetEmail,
    COALESCE(t.target_keyword, '') AS TargetKeyword,
    COALESCE(t.target_location, '') AS TargetLocation,
    t.target_keywords::text AS TargetKeywordsJson,
    t.target_locations::text AS TargetLocationsJson,
    t.prompt_template AS PromptTemplate,
    t.check_engine AS CheckEngine,
    t.repeats_per_run AS RepeatsPerRun,
    COALESCE(t.is_scheduled, FALSE) AS IsScheduled,
    t.status AS Status,
    t.created_at AS CreatedAt,
    t.updated_at AS UpdatedAt,
    t.created_by AS CreatedBy,
    t.updated_by AS UpdatedBy,
    COUNT(r.run_id)::int AS TotalRuns,

    (
        SELECT r2.average_rank
        FROM public.task_runs r2
        WHERE r2.task_id = t.task_id
          AND r2.is_active = TRUE
        ORDER BY r2.created_at DESC
        LIMIT 1
    ) AS LatestAverageRank,

    (
        SELECT r3.average_rank
        FROM public.task_runs r3
        WHERE r3.task_id = t.task_id
          AND r3.is_active = TRUE
        ORDER BY r3.created_at DESC
        OFFSET 1
        LIMIT 1
    ) AS PreviousAverageRank,

    (
        SELECT r4.started_at
        FROM public.task_runs r4
        WHERE r4.task_id = t.task_id
          AND r4.is_active = TRUE
        ORDER BY r4.created_at DESC
        LIMIT 1
    ) AS LastRunAt

FROM public.audit_tasks t

INNER JOIN latest_5_tasks l5
    ON l5.task_id = t.task_id

LEFT JOIN public.task_runs r
    ON r.task_id = t.task_id
    AND r.is_active = TRUE

WHERE t.is_active = TRUE

GROUP BY 
    t.task_id,
    t.task_name,
    t.target_website,
    t.target_email,
    t.target_keyword,
    t.target_location,
    t.target_keywords,
    t.target_locations,
    t.prompt_template,
    t.check_engine,
    t.repeats_per_run,
    t.is_scheduled,
    t.status,
    t.created_at,
    t.updated_at,
    t.created_by,
    t.updated_by

ORDER BY (
    SELECT MAX(r5.created_at)
    FROM public.task_runs r5
    WHERE r5.task_id = t.task_id
) DESC;";


    public const string GetTasksPaged = @"
        SELECT 
            t.task_id AS TaskId,
            t.task_name AS TaskName,
            t.target_website AS TargetWebsite,
            COALESCE(t.target_email, '') AS TargetEmail,
            COALESCE(t.target_keyword, '') AS TargetKeyword,
            COALESCE(t.target_location, '') AS TargetLocation,
            t.target_keywords::text AS TargetKeywordsJson,
            t.target_locations::text AS TargetLocationsJson,
            t.prompt_template AS PromptTemplate,
            t.check_engine AS CheckEngine,
            t.repeats_per_run AS RepeatsPerRun,
            COALESCE(t.is_scheduled, FALSE) AS IsScheduled,
            t.status AS Status,
            t.created_at AS CreatedAt,
            t.updated_at AS UpdatedAt,
            t.created_by AS CreatedBy,
            t.updated_by AS UpdatedBy,
            COUNT(r.run_id)::int AS TotalRuns,
            (SELECT r2.average_rank FROM task_runs r2 WHERE r2.task_id = t.task_id AND r2.is_active = TRUE ORDER BY r2.created_at DESC LIMIT 1) AS LatestAverageRank,
            (SELECT r3.average_rank FROM task_runs r3 WHERE r3.task_id = t.task_id AND r3.is_active = TRUE ORDER BY r3.created_at DESC OFFSET 1 LIMIT 1) AS PreviousAverageRank,
            (SELECT r4.started_at FROM task_runs r4 WHERE r4.task_id = t.task_id AND r4.is_active = TRUE ORDER BY r4.created_at DESC LIMIT 1) AS LastRunAt
        FROM audit_tasks t
        LEFT JOIN task_runs r ON r.task_id = t.task_id AND r.is_active = TRUE
        WHERE t.is_active = TRUE
        GROUP BY t.task_id, t.task_name, t.target_website, t.target_email, t.target_keyword, t.target_location, t.target_keywords, t.target_locations, t.prompt_template, t.check_engine, t.repeats_per_run, t.is_scheduled, t.status, t.created_at, t.updated_at, t.created_by, t.updated_by
        ORDER BY t.created_at DESC
        OFFSET @Offset LIMIT @Limit;

        SELECT COUNT(*) FROM audit_tasks WHERE is_active = TRUE;";

    public const string GetRunsByTaskIdPaged = @"
        SELECT 
            r.run_id AS RunId,
            r.task_id AS TaskId,
            r.run_number AS RunNumber,
            r.run_status AS RunStatus,
            r.run_note AS RunNote,
            r.implemented_changes::text AS ImplementedChangesJson,
            r.visibility_score AS VisibilityScore,
            r.average_rank AS AverageRank,
            r.total_keywords_checked AS TotalKeywordsChecked,
            r.top10_hits AS Top10Hits,
            r.summary AS Summary,
            r.duration_seconds AS DurationSeconds,
            r.started_at AS StartedAt,
            r.finished_at AS FinishedAt,
            r.created_at AS CreatedAt,
            CASE WHEN g.result_id IS NOT NULL THEN TRUE ELSE FALSE END AS HasGapAnalysis
        FROM task_runs r
        LEFT JOIN gap_analysis_results g ON g.run_id = r.run_id
        WHERE r.task_id = @TaskId AND r.is_active = TRUE
        ORDER BY r.created_at ASC
        OFFSET @Offset LIMIT @Limit;

        SELECT COUNT(*) FROM task_runs WHERE task_id = @TaskId AND is_active = TRUE;";

    public const string GetRecentRunsPaged = @"
        SELECT
            r.run_id AS RunId,
            r.task_id AS TaskId,
            t.task_name AS TaskName,
            (
                SELECT previous.average_rank - r.average_rank
                FROM task_runs previous
                WHERE previous.task_id = r.task_id
                    AND previous.is_active = TRUE
                    AND (previous.started_at, previous.run_id) < (r.started_at, r.run_id)
                ORDER BY previous.started_at DESC, previous.run_id DESC
                LIMIT 1
            ) AS RankChange,
            r.run_number AS RunNumber,
            r.run_status AS RunStatus,
            r.run_note AS RunNote,
            r.implemented_changes::text AS ImplementedChangesJson,
            r.visibility_score AS VisibilityScore,
            r.average_rank AS AverageRank,
            r.total_keywords_checked AS TotalKeywordsChecked,
            r.top10_hits AS Top10Hits,
            r.summary AS Summary,
            r.duration_seconds AS DurationSeconds,
            r.started_at AS StartedAt,
            r.finished_at AS FinishedAt,
            r.created_at AS CreatedAt,
            EXISTS (SELECT 1 FROM gap_analysis_results g WHERE g.run_id = r.run_id) AS HasGapAnalysis
        FROM task_runs r
        INNER JOIN audit_tasks t ON t.task_id = r.task_id AND t.is_active = TRUE
        WHERE r.is_active = TRUE AND (@TaskId IS NULL OR r.task_id = @TaskId)
        ORDER BY r.started_at DESC, r.run_id DESC
        OFFSET @Offset LIMIT @Limit;

        SELECT COUNT(*)
        FROM task_runs r
        INNER JOIN audit_tasks t ON t.task_id = r.task_id AND t.is_active = TRUE
        WHERE r.is_active = TRUE AND (@TaskId IS NULL OR r.task_id = @TaskId);";

    public const string GetTaskByIdProjected = @"
        SELECT 
            t.task_id AS TaskId,
            t.task_name AS TaskName,
            t.target_website AS TargetWebsite,
            COALESCE(t.target_email, '') AS TargetEmail,
            COALESCE(t.target_keyword, '') AS TargetKeyword,
            COALESCE(t.target_location, '') AS TargetLocation,
            t.target_keywords::text AS TargetKeywordsJson,
            t.target_locations::text AS TargetLocationsJson,
            t.prompt_template AS PromptTemplate,
            t.check_engine AS CheckEngine,
            t.repeats_per_run AS RepeatsPerRun,
            COALESCE(t.is_scheduled, FALSE) AS IsScheduled,
            t.status AS Status,
            t.created_at AS CreatedAt,
            t.updated_at AS UpdatedAt,
            t.created_by AS CreatedBy,
            t.updated_by AS UpdatedBy,
            COUNT(r.run_id)::int AS TotalRuns,
            (SELECT r2.average_rank FROM task_runs r2 WHERE r2.task_id = t.task_id AND r2.is_active = TRUE ORDER BY r2.started_at DESC LIMIT 1) AS LatestAverageRank,
            (SELECT r3.average_rank FROM task_runs r3 WHERE r3.task_id = t.task_id AND r3.is_active = TRUE ORDER BY r3.started_at DESC OFFSET 1 LIMIT 1) AS PreviousAverageRank,
            (SELECT r4.started_at FROM task_runs r4 WHERE r4.task_id = t.task_id AND r4.is_active = TRUE ORDER BY r4.started_at DESC LIMIT 1) AS LastRunAt
        FROM audit_tasks t
        LEFT JOIN task_runs r ON r.task_id = t.task_id AND r.is_active = TRUE
        WHERE t.task_id = @TaskId AND t.is_active = TRUE
        GROUP BY t.task_id, t.task_name, t.target_website, t.target_email, t.target_keyword, t.target_location, t.target_keywords, t.target_locations, t.prompt_template, t.check_engine, t.repeats_per_run, t.is_scheduled, t.status, t.created_at, t.updated_at, t.created_by, t.updated_by;";

    public const string IsTaskNameExists = @"
        SELECT EXISTS (
            SELECT 1
            FROM audit_tasks
            WHERE is_active = TRUE
              AND LOWER(TRIM(task_name)) = LOWER(TRIM(@TaskName))
              AND (@ExcludeTaskId IS NULL OR task_id <> @ExcludeTaskId)
        );";

    public const string UpsertTask = @"
        INSERT INTO audit_tasks (
            task_id, task_name, target_website, target_email, target_keyword, target_location, target_keywords, target_locations,
            prompt_template, check_engine, repeats_per_run, is_scheduled, status, created_at, updated_at, created_by, updated_by, is_active
        ) VALUES (
            @TaskId, @TaskName, @TargetWebsite, @TargetEmail, @TargetKeyword, @TargetLocation, @TargetKeywordsJson::jsonb, @TargetLocationsJson::jsonb,
            @PromptTemplate, @CheckEngine, @RepeatsPerRun, @IsScheduled, @Status, @CreatedAt, @UpdatedAt, @CreatedBy, @UpdatedBy, @IsActive
        )
        ON CONFLICT (task_id) DO UPDATE SET
            task_name = EXCLUDED.task_name,
            target_website = EXCLUDED.target_website,
            target_email = EXCLUDED.target_email,
            target_keyword = EXCLUDED.target_keyword,
            target_location = EXCLUDED.target_location,
            target_keywords = EXCLUDED.target_keywords,
            target_locations = EXCLUDED.target_locations,
            prompt_template = EXCLUDED.prompt_template,
            check_engine = EXCLUDED.check_engine,
            repeats_per_run = EXCLUDED.repeats_per_run,
            is_scheduled = EXCLUDED.is_scheduled,
            status = EXCLUDED.status,
            updated_at = EXCLUDED.updated_at,
            updated_by = EXCLUDED.updated_by,
            is_active = EXCLUDED.is_active;";

    public const string DeleteTaskSoft = @"
        UPDATE audit_tasks 
        SET is_active = FALSE, updated_at = clock_timestamp(), updated_by = 'System' 
        WHERE task_id = @TaskId;";

    // --- Task Runs ---
    public const string InsertTaskRun = @"
        INSERT INTO task_runs (
            run_id, task_id, target_keyword, target_location, run_number, run_status, run_note, implemented_changes,
            visibility_score, average_rank, total_keywords_checked, top10_hits, summary, duration_seconds,
            started_at, finished_at, created_at, updated_at, created_by, updated_by, is_active
        ) VALUES (
            @RunId, @TaskId, @TargetKeyword, @TargetLocation, @RunNumber, @RunStatus, @RunNote, @ImplementedChangesJson::jsonb,
            @VisibilityScore, @AverageRank, @TotalKeywordsChecked, @Top10Hits, @Summary, @DurationSeconds,
            @StartedAt, @FinishedAt, @CreatedAt, @UpdatedAt, @CreatedBy, @UpdatedBy, @IsActive
        )
        ON CONFLICT (run_id) DO UPDATE SET
            target_keyword = EXCLUDED.target_keyword,
            target_location = EXCLUDED.target_location,
            run_status = EXCLUDED.run_status,
            run_note = EXCLUDED.run_note,
            implemented_changes = EXCLUDED.implemented_changes,
            visibility_score = EXCLUDED.visibility_score,
            average_rank = EXCLUDED.average_rank,
            total_keywords_checked = EXCLUDED.total_keywords_checked,
            top10_hits = EXCLUDED.top10_hits,
            summary = EXCLUDED.summary,
            duration_seconds = EXCLUDED.duration_seconds,
            finished_at = EXCLUDED.finished_at,
            updated_at = EXCLUDED.updated_at,
            updated_by = EXCLUDED.updated_by;";

    public const string GetRunsByTaskIdProjected = @"
        SELECT 
            r.run_id AS RunId,
            r.task_id AS TaskId,
            r.run_number AS RunNumber,
            r.run_status AS RunStatus,
            r.run_note AS RunNote,
            r.implemented_changes::text AS ImplementedChangesJson,
            r.visibility_score AS VisibilityScore,
            r.average_rank AS AverageRank,
            r.total_keywords_checked AS TotalKeywordsChecked,
            r.top10_hits AS Top10Hits,
            r.summary AS Summary,
            r.duration_seconds AS DurationSeconds,
            r.started_at AS StartedAt,
            r.finished_at AS FinishedAt,
            r.created_at AS CreatedAt,
            CASE WHEN g.result_id IS NOT NULL THEN TRUE ELSE FALSE END AS HasGapAnalysis
        FROM task_runs r
        LEFT JOIN gap_analysis_results g ON g.run_id = r.run_id
        WHERE r.task_id = @TaskId AND r.is_active = TRUE
        ORDER BY r.started_at DESC;";

    public const string GetRunByIdProjected = @"
        SELECT 
            r.run_id AS RunId,
            r.task_id AS TaskId,
            r.run_number AS RunNumber,
            r.run_status AS RunStatus,
            r.run_note AS RunNote,
            r.implemented_changes::text AS ImplementedChangesJson,
            r.visibility_score AS VisibilityScore,
            r.average_rank AS AverageRank,
            r.total_keywords_checked AS TotalKeywordsChecked,
            r.top10_hits AS Top10Hits,
            r.summary AS Summary,
            r.duration_seconds AS DurationSeconds,
            r.started_at AS StartedAt,
            r.finished_at AS FinishedAt,
            r.created_at AS CreatedAt,
            CASE WHEN g.result_id IS NOT NULL THEN TRUE ELSE FALSE END AS HasGapAnalysis
        FROM task_runs r
        LEFT JOIN gap_analysis_results g ON g.run_id = r.run_id
        WHERE r.run_id = @RunId AND r.is_active = TRUE;";

    public const string GetTaskChartRuns = @"
        SELECT 
            run_id AS RunId,
            task_id AS TaskId,
            run_number AS RunNumber,
            run_status AS RunStatus,
            visibility_score AS VisibilityScore,
            average_rank AS AverageRank,
            created_at AS StartedAt
        FROM (
            SELECT 
                r.run_id,
                r.task_id,
                r.run_number,
                r.run_status,
                r.visibility_score,
                r.average_rank,
                r.created_at
            FROM task_runs r
            WHERE r.task_id = @TaskId AND r.is_active = TRUE
            ORDER BY r.created_at DESC
            LIMIT 50
        ) sub
        ORDER BY created_at ASC;";

    // --- SERP Competitors (Linked by run_id) ---
    public const string InsertCompetitors = @"
        INSERT INTO serp_competitors (
            competitor_id, run_id, task_id, keyword, location, position, domain, title, url, snippet, serp_highlights, is_target_site, crawled_summary, created_at, updated_at, created_by, is_active
        ) VALUES (
            @CompetitorId, @RunId, @TaskId, @Keyword, @Location, @Position, @Domain, @Title, @Url, @Snippet, @SerpHighlights, @IsTargetSite, @CrawledSummary, @CreatedAt, @UpdatedAt, @CreatedBy, @IsActive
        )
        ON CONFLICT (run_id, keyword, position) DO UPDATE SET
            domain = EXCLUDED.domain,
            title = EXCLUDED.title,
            url = EXCLUDED.url,
            snippet = EXCLUDED.snippet,
            serp_highlights = EXCLUDED.serp_highlights,
            is_target_site = EXCLUDED.is_target_site,
            crawled_summary = EXCLUDED.crawled_summary,
            updated_at = EXCLUDED.updated_at;";

    public const string GetCompetitorsByRunIdProjected = @"
        SELECT 
            c.competitor_id AS CompetitorId,
            c.run_id AS RunId,
            c.task_id AS TaskId,
            c.keyword AS Keyword,
            c.location AS Location,
            c.position AS Position,
            c.domain AS Domain,
            c.title AS Title,
            c.url AS Url,
            c.snippet AS Snippet,
            c.serp_highlights AS SerpHighlights,
            c.is_target_site AS IsTargetSite,
            c.created_at AS CreatedAt
        FROM serp_competitors c
        WHERE c.run_id = @RunId AND c.is_active = TRUE
        ORDER BY c.position ASC;";

    // --- RAG Input Payload Snapshot (Linked by run_id) ---
    public const string InsertRagPayload = @"
        INSERT INTO rag_input_payloads (
            payload_id, run_id, task_id, target_keyword, target_location, target_website, own_rank_position,
            top_competitors_json, people_also_ask, ingested_chunks_json, system_prompt, user_prompt,
            created_at, updated_at, created_by, is_active
        ) VALUES (
            @PayloadId, @RunId, @TaskId, @TargetKeyword, @TargetLocation, @TargetWebsite, @OwnRankPosition,
            @TopCompetitorsJson::jsonb, @PeopleAlsoAskJson::jsonb, @IngestedChunksJson::jsonb, @SystemPrompt, @UserPrompt,
            @CreatedAt, @UpdatedAt, @CreatedBy, @IsActive
        );";

    public const string GetRagPayloadByRunId = @"
        SELECT 
            p.payload_id AS PayloadId,
            p.run_id AS RunId,
            p.task_id AS TaskId,
            p.target_keyword AS TargetKeyword,
            p.target_location AS TargetLocation,
            p.target_website AS TargetWebsite,
            p.own_rank_position AS OwnRankPosition,
            p.top_competitors_json::text AS TopCompetitorsJson,
            p.people_also_ask::text AS PeopleAlsoAskJson,
            p.ingested_chunks_json::text AS IngestedChunksJson,
            p.system_prompt AS SystemPrompt,
            p.user_prompt AS UserPrompt,
            p.created_at AS CreatedAt
        FROM rag_input_payloads p
        WHERE p.run_id = @RunId AND p.is_active = TRUE
        LIMIT 1;";

    // --- Content Chunks (Linked by run_id) ---
    public const string InsertChunk = @"
        INSERT INTO content_chunks (
            chunk_id, run_id, task_id, source_type, source_url, competitor_rank, heading_hierarchy, chunk_text, token_count, embedding, created_at, updated_at, created_by, is_active
        ) VALUES (
            @ChunkId, @RunId, @TaskId, @SourceType, @SourceUrl, @CompetitorRank, @HeadingHierarchy, @ChunkText, @TokenCount, @Embedding, @CreatedAt, @UpdatedAt, @CreatedBy, @IsActive
        );";

    public const string GetChunksByRunIdProjected = @"
        SELECT 
            k.chunk_id AS ChunkId,
            k.run_id AS RunId,
            k.task_id AS TaskId,
            k.source_type AS SourceType,
            k.source_url AS SourceUrl,
            k.competitor_rank AS CompetitorRank,
            k.heading_hierarchy AS HeadingHierarchy,
            k.chunk_text AS ChunkText,
            k.token_count AS TokenCount,
            k.embedding AS Embedding
        FROM content_chunks k
        WHERE k.run_id = @RunId AND k.is_active = TRUE;";

    public const string GetAllChunksProjected = @"
        SELECT 
            k.chunk_id AS ChunkId,
            k.run_id AS RunId,
            k.task_id AS TaskId,
            k.source_type AS SourceType,
            k.source_url AS SourceUrl,
            k.competitor_rank AS CompetitorRank,
            k.heading_hierarchy AS HeadingHierarchy,
            k.chunk_text AS ChunkText,
            k.token_count AS TokenCount,
            k.embedding AS Embedding
        FROM content_chunks k
        WHERE k.is_active = TRUE;";

    // --- Gap Analysis Results (Linked by run_id) ---
    public const string UpsertGapAnalysisResult = @"
        INSERT INTO gap_analysis_results (
            result_id, run_id, task_id, llm_model, target_intent_fit, overall_drawback_summary,
            target_analysis, competitor_deep_dive, gap_analysis, recommended_modifications, rank_prediction,
            raw_prompt, raw_response, created_at, updated_at, created_by, is_active
        ) VALUES (
            @ResultId, @RunId, @TaskId, @LlmModel, @TargetIntentFit, @OverallDrawbackSummary,
            @TargetAnalysis::jsonb, @CompetitorDeepDive::jsonb, @GapAnalysis::jsonb, @RecommendedModifications::jsonb, @RankPrediction::jsonb,
            @RawPrompt, @RawResponse, @CreatedAt, @UpdatedAt, @CreatedBy, @IsActive
        )
        ON CONFLICT (run_id) DO UPDATE SET
            llm_model = EXCLUDED.llm_model,
            target_intent_fit = EXCLUDED.target_intent_fit,
            overall_drawback_summary = EXCLUDED.overall_drawback_summary,
            target_analysis = EXCLUDED.target_analysis,
            competitor_deep_dive = EXCLUDED.competitor_deep_dive,
            gap_analysis = EXCLUDED.gap_analysis,
            recommended_modifications = EXCLUDED.recommended_modifications,
            rank_prediction = EXCLUDED.rank_prediction,
            raw_prompt = EXCLUDED.raw_prompt,
            raw_response = EXCLUDED.raw_response,
            updated_at = EXCLUDED.updated_at;";

    public const string GetGapAnalysisByRunIdProjected = @"
        SELECT 
            g.result_id AS ResultId,
            g.run_id AS RunId,
            g.task_id AS TaskId,
            g.llm_model AS LlmModel,
            g.target_intent_fit AS TargetIntentFit,
            g.overall_drawback_summary AS OverallDrawbackSummary,
            g.target_analysis::text AS TargetAnalysisJson,
            g.competitor_deep_dive::text AS CompetitorDeepDiveJson,
            g.gap_analysis::text AS GapAnalysisJson,
            g.recommended_modifications::text AS RecommendedModificationsJson,
            g.rank_prediction::text AS RankPredictionJson,
            g.raw_prompt AS RawPrompt,
            g.raw_response AS RawResponse,
            g.created_at AS CreatedAt
        FROM gap_analysis_results g
        WHERE g.run_id = @RunId AND g.is_active = TRUE;";
    // --- Debug Logs ---
    public const string InsertSerpDebugLog = @"
        INSERT INTO serp_request_debug_logs (id, run_id, url, page, created_at)
        VALUES (@Id, @RunId, @Url, @Page, @CreatedAt);";

    public const string GetSerpDebugLogsByRunId = @"
        SELECT id AS Id, run_id AS RunId, url AS Url, created_at AS CreatedAt
        FROM serp_request_debug_logs
        WHERE run_id = @RunId
        ORDER BY created_at ASC;";

    // --- Method Audit Logs ---
    public const string InsertMethodAuditLog = @"
        INSERT INTO method_audit_logs (
            log_id, trace_id, correlation_id, controller_name, method_name,
            step_order, step_name, step_status, log_level, task_id, run_id,
            duration_ms, accuracy_metrics, message, error_details, created_at
        ) VALUES (
            @LogId, @TraceId, @CorrelationId, @ControllerName, @MethodName,
            @StepOrder, @StepName, @StepStatus, @LogLevel, @TaskId, @RunId,
            @DurationMs, @AccuracyMetricsJson::jsonb, @Message, @ErrorDetails, @CreatedAt
        );";

    public const string GetMethodAuditLogsFiltered = @"
        SELECT
            log_id AS LogId,
            trace_id AS TraceId,
            correlation_id AS CorrelationId,
            controller_name AS ControllerName,
            method_name AS MethodName,
            step_order AS StepOrder,
            step_name AS StepName,
            step_status AS StepStatus,
            log_level AS LogLevel,
            task_id AS TaskId,
            run_id AS RunId,
            duration_ms AS DurationMs,
            accuracy_metrics::text AS AccuracyMetricsJson,
            message AS Message,
            error_details AS ErrorDetails,
            created_at AS CreatedAt
        FROM method_audit_logs
        WHERE (@RunId IS NULL OR run_id = @RunId)
          AND (@TraceId IS NULL OR trace_id = @TraceId)
          AND (@MethodName IS NULL OR method_name = @MethodName)
        ORDER BY created_at DESC, step_order ASC
        LIMIT @Limit;";

    // --- Dashboard Settings ---
    public const string GetDashboardSettings = @"
        SELECT
            setting_key AS SettingKey,
            setting_value AS SettingValue,
            description AS Description,
            updated_at AS UpdatedAt,
            updated_by AS UpdatedBy
        FROM dashboard_settings;";

    public const string GetDashboardSettingByKey = @"    
        SELECT 
        setting_value::numeric  AS SettingValue
    FROM dashboard_settings
    WHERE setting_key = @settingKey;";

    public const string UpsertDashboardSetting = @"
        INSERT INTO dashboard_settings (setting_key, setting_value, description, updated_at, updated_by)
        VALUES (@SettingKey, @SettingValue, @Description, clock_timestamp(), @UpdatedBy)
        ON CONFLICT (setting_key) DO UPDATE SET
            setting_value = EXCLUDED.setting_value,
            description = COALESCE(EXCLUDED.description, dashboard_settings.description),
            updated_at = clock_timestamp(),
            updated_by = EXCLUDED.updated_by;";

    // --- Scheduled Tasks (PowerFlow) ---
    public const string GetScheduledTaskDetails = @"
        SELECT
            t.task_id AS TaskId,
            COALESCE(t.target_email, '') AS Email,
            t.task_name AS Name
        FROM audit_tasks t
        WHERE t.is_active = TRUE
          AND t.is_scheduled = TRUE
        ORDER BY t.created_at DESC;";

    public const string GetRecentRanksForAllTasks = @"
        SELECT 
            task_id AS TaskId,
            average_rank AS AverageRank,
            started_at AS StartedAt
        FROM (
            SELECT 
                run_id,
                task_id, 
                average_rank, 
                started_at,
                ROW_NUMBER() OVER (PARTITION BY task_id ORDER BY started_at DESC, run_id DESC) AS rn,
                COUNT(*) OVER (PARTITION BY task_id) AS total_runs
            FROM task_runs
            WHERE is_active = TRUE AND average_rank IS NOT NULL
        ) sub
        WHERE total_runs > 1 AND rn <= 4
        ORDER BY task_id, started_at ASC, run_id ASC;";

    public const string GetAllTaskRunsOrdered = @"
        SELECT 
            r.run_id AS RunId,
            r.task_id AS TaskId,
            t.task_name AS TaskName,
            r.target_keyword AS TargetKeyword,
            r.target_location AS TargetLocation,
            r.run_number AS RunNumber,
            r.run_status AS RunStatus,
            r.run_note AS RunNote,
            r.visibility_score AS VisibilityScore,
            r.average_rank AS AverageRank,
            r.total_keywords_checked AS TotalKeywordsChecked,
            r.top10_hits AS Top10Hits,
            r.summary AS Summary,
            r.duration_seconds AS DurationSeconds,
            r.started_at AS StartedAt,
            r.finished_at AS FinishedAt,
            r.created_at AS CreatedAt
        FROM task_runs r
        LEFT JOIN audit_tasks t ON t.task_id = r.task_id
        WHERE r.is_active = TRUE
        ORDER BY r.started_at DESC;";
}
