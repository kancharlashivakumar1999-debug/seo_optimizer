using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using SeoInsight.Web.Infrastructure.Data;
using SeoInsight.Web.Models.Database;
using SeoInsight.Web.Models.Domain;
using SeoInsight.Web.Models.Dtos;
using SeoInsight.Web.Repositories.Interfaces;
using SeoInsight.Web.Services.Implementations;
using SeoInsight.Web.Services.Interfaces;

namespace SeoInsight.Web.Controllers;

public class DashboardController : Controller
{
    private readonly ISerpService _serpService;
    private readonly ICompetitorScraperService _scraperService;
    private readonly IChunkingService _chunkingService;
    private readonly IVectorStore _vectorStore;
    private readonly ISeoAuditRepository _auditRepository;
    private readonly IRagAnalysisService _ragAnalysisService;
    private readonly ILogger<DashboardController> _logger;
    private readonly ITaskWebhookService _webhook;
    private readonly IMethodAuditLogger _methodAudit;

    /// <summary>Run IDs whose analysis is currently executing (guards against duplicate StartAnalyzing calls).</summary>
    private static readonly ConcurrentDictionary<Guid, byte> AnalysesInFlight = new();

    public DashboardController(
        ISerpService serpService,
        ICompetitorScraperService scraperService,
        IChunkingService chunkingService,
        IVectorStore vectorStore,
        ISeoAuditRepository auditRepository,
        IRagAnalysisService ragAnalysisService,
        ILogger<DashboardController> logger,
        ITaskWebhookService webhook,
        IMethodAuditLogger methodAudit)
    {
        _webhook = webhook;
        _methodAudit = methodAudit;
        _serpService = serpService;
        _scraperService = scraperService;
        _chunkingService = chunkingService;
        _vectorStore = vectorStore;
        _auditRepository = auditRepository;
        _ragAnalysisService = ragAnalysisService;
        _logger = logger;
    }

    public IActionResult Index()
    {
        return View();
    }

    [HttpGet]
    public async Task<IActionResult> GetDashboardState(CancellationToken ct)
    {
        var taskList = (await _auditRepository.GetAllTasksAsync(true, ct)).ToList();
        var recentRanksMap = await _auditRepository.GetRecentRanksForAllTasksAsync(ct);

        int totalKeywords = 0;
        int top10Hits = 0;
        int notRankingHits = 0;
        int improvedCount = 0;
        int droppedCount = 0;
        int unchangedCount = 0;

        var biggestMoves = new List<BiggestMoveProjection>();

        foreach (var task in taskList)
        {
            if (recentRanksMap.TryGetValue(task.TaskId, out var ranks))
            {
                task.RecentRanks = ranks.Count > 4 ? ranks.TakeLast(4).ToList() : ranks;
            }
            else if (task.LatestAverageRank.HasValue)
            {
                task.RecentRanks = new List<decimal> { task.LatestAverageRank.Value };
            }

            totalKeywords++;

            if (task.LatestAverageRank.HasValue)
            {
                if (task.LatestAverageRank.Value <= 10m)
                {
                    top10Hits++;
                }
                else if (task.LatestAverageRank.Value > 100m)
                {
                    notRankingHits++;
                }

                if (task.PreviousAverageRank.HasValue)
                {
                    decimal diff = task.PreviousAverageRank.Value - task.LatestAverageRank.Value;
                    if (diff > 0) improvedCount++;
                    else if (diff < 0) droppedCount++;
                    else unchangedCount++;

                    biggestMoves.Add(new BiggestMoveProjection
                    {
                        TaskName = task.TaskName,
                        Domain = task.TargetWebsite,
                        Keyword = task.TargetKeyword,
                        Location = task.TargetLocation,
                        PreviousRank = (int)Math.Round(task.PreviousAverageRank.Value),
                        CurrentRank = (int)Math.Round(task.LatestAverageRank.Value),
                        Delta = (int)Math.Round(diff)
                    });
                }
                else
                {
                    unchangedCount++;
                }
            }
            else
            {
                notRankingHits++;
            }
        }

        biggestMoves = biggestMoves
            .OrderByDescending(m => Math.Abs(m.Delta))
            .Take(5)
            .ToList();

        var rankedTasks = taskList.Where(t => t.LatestAverageRank.HasValue).ToList();
        decimal? overallAvgRank = rankedTasks.Any() ? rankedTasks.Average(t => t.LatestAverageRank!.Value) : null;
        var prevRankedTasks = taskList.Where(t => t.PreviousAverageRank.HasValue).ToList();
        decimal? prevOverallAvgRank = prevRankedTasks.Any() ? prevRankedTasks.Average(t => t.PreviousAverageRank!.Value) : null;
        decimal? avgRankDelta = (overallAvgRank.HasValue && prevOverallAvgRank.HasValue) 
            ? (prevOverallAvgRank.Value - overallAvgRank.Value) 
            : null;

        var metrics = new DashboardMetricsProjection
        {
            AvgRank = overallAvgRank.HasValue ? Math.Round(overallAvgRank.Value, 1) : null,
            AvgRankDelta = avgRankDelta.HasValue ? Math.Round(avgRankDelta.Value, 1) : null,
            Top10Count = top10Hits,
            TotalKeywords = totalKeywords,
            ImprovedCount = improvedCount,
            DroppedCount = droppedCount,
            UnchangedCount = unchangedCount,
            NotRankingCount = notRankingHits
        };

        var settingsMap = await _auditRepository.GetDashboardSettingsAsync(ct);
        int dashboardAnalyzeCount = settingsMap.TryGetValue("dashboard_analyze_count", out var countStr)
            && int.TryParse(countStr, out var parsedCount)
            && parsedCount > 0
                ? parsedCount
                : 6;
        bool defaultIsScheduled = settingsMap.TryGetValue("default_is_scheduled", out var schedStr)
            && bool.TryParse(schedStr, out var parsedSched)
            && parsedSched;

        return Ok(new
        {
            success = true,
            metrics,
            tasks = taskList,
            biggestMoves,
            settings = new
            {
                dashboardAnalyzeCount,
                defaultIsScheduled
            }
        });
    }

    [HttpGet]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        var settingsMap = await _auditRepository.GetDashboardSettingsAsync(ct);
        int dashboardAnalyzeCount = settingsMap.TryGetValue("dashboard_analyze_count", out var countStr)
            && int.TryParse(countStr, out var parsedCount)
            && parsedCount > 0
                ? parsedCount
                : 6;
        bool defaultIsScheduled = settingsMap.TryGetValue("default_is_scheduled", out var schedStr)
            && bool.TryParse(schedStr, out var parsedSched)
            && parsedSched;

        return Ok(new
        {
            success = true,
            dashboardAnalyzeCount,
            defaultIsScheduled
        });
    }

    [HttpPost]
    public async Task<IActionResult> SaveSettings([FromBody] JsonElement payload, CancellationToken ct)
    {
        int count = payload.TryGetProperty("dashboardAnalyzeCount", out var prop) && prop.TryGetInt32(out var val)
            ? val
            : 0;

        if (count < 1 || count > 50)
        {
            return BadRequest(new { message = "Dashboard analyze count must be between 1 and 50." });
        }

        await _auditRepository.SaveDashboardSettingAsync(
            "dashboard_analyze_count",
            count.ToString(),
            "Number of latest tasks/analyzers (ordered by created_at DESC) to display in Dashboard Average Rank chart and Tasks Overview.",
            ct);

        bool defaultIsScheduled = payload.TryGetProperty("defaultIsScheduled", out var schedProp)
            && (schedProp.ValueKind == JsonValueKind.True || (schedProp.ValueKind == JsonValueKind.String && bool.TryParse(schedProp.GetString(), out var b) && b));

        await _auditRepository.SaveDashboardSettingAsync(
            "default_is_scheduled",
            defaultIsScheduled ? "true" : "false",
            "Default isScheduled boolean value applied when creating a new task.",
            ct);

        return Ok(new
        {
            success = true,
            dashboardAnalyzeCount = count,
            defaultIsScheduled
        });
    }

    [HttpGet]
    public async Task<IActionResult> GetRecentRunsPaged([FromQuery] Guid? taskId = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 8, CancellationToken ct = default)
    {
        var pagedRuns = await _auditRepository.GetRecentRunsPagedAsync(taskId, page, pageSize, ct);
        return Ok(new
        {
            success = true,
            paged = pagedRuns
        });
    }

    [HttpGet]
    public async Task<IActionResult> GetTasksPaged([FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default)
    {
        var pagedTasks = await _auditRepository.GetTasksPagedAsync(page, pageSize, ct);
        return Ok(new
        {
            success = true,
            paged = pagedTasks
        });
    }

    [HttpGet]
    public async Task<IActionResult> GetTaskDetail(Guid id, [FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default)
    {
        var task = await _auditRepository.GetTaskByIdAsync(id, ct);
        if (task == null) return NotFound(new { message = "Task not found." });

        var pagedRuns = await _auditRepository.GetRunsByTaskIdPagedAsync(id, page, pageSize, ct);

        return Ok(new
        {
            success = true,
            task,
            pagedRuns,
            runs = pagedRuns.Items
        });
    }

    [HttpGet]
    public async Task<IActionResult> GetTaskChartData(Guid id, CancellationToken ct)
    {
        var task = await _auditRepository.GetTaskByIdAsync(id, ct);
        if (task == null) return NotFound(new { message = "Task not found." });

        var chartRuns = (await _auditRepository.GetTaskChartRunsAsync(id, ct)).ToList();

        // Ensure chronological numbering: if DB has identical RunNumbers or fallback, guarantee distinct sequential run labels
        var labels = chartRuns.Select((r, i) => $"Run #{i + 1}").ToList();
        var dataPoints = chartRuns.Select(r => r.AverageRank.HasValue ? Math.Round(r.AverageRank.Value, 1) : (decimal?)null).ToList();
        var dates = chartRuns.Select(r => r.StartedAt).ToList();

        return Ok(new
        {
            success = true,
            taskId = task.TaskId,
            taskName = task.TaskName,
            website = task.TargetWebsite,
            keyword = task.TargetKeyword,
            location = task.TargetLocation,
            totalRuns = chartRuns.Count,
            labels,
            ranks = dataPoints,
            dates,
            runs = chartRuns
        });
    }

    [HttpDelete]
    public async Task<IActionResult> DeleteTask(Guid id, CancellationToken ct)
    {
        var deleted = await _auditRepository.DeleteTaskAsync(id, ct);
        return Ok(new { success = deleted });
    }

    [HttpPost]
    public Task<IActionResult> RunSerpAnalysis([FromBody] RunTaskRequest request, CancellationToken ct)
    {
        return RunSerpAnalysisAsync(request, skipApprovalTrigger: true, ct);
    }

    internal Task<IActionResult> RunScheduledSerpAnalysisAsync(RunTaskRequest request, CancellationToken ct)
    {
        return RunSerpAnalysisAsync(request, skipApprovalTrigger: true, ct);
    }

    private async Task<IActionResult> RunSerpAnalysisAsync(
        RunTaskRequest request,
        bool skipApprovalTrigger,
        CancellationToken ct)
    {
        Guid? initialTaskId = Guid.TryParse(request?.TaskId, out var initTid) && initTid != Guid.Empty ? initTid : null;
        string? correlationId = HttpContext?.Response.Headers["X-Correlation-ID"].FirstOrDefault()
            ?? HttpContext?.Request.Headers["X-Correlation-ID"].FirstOrDefault()
            ?? HttpContext?.TraceIdentifier;

        var trace = _methodAudit.StartTrace(
            nameof(DashboardController),
            nameof(RunSerpAnalysisAsync),
            correlationId,
            initialTaskId,
            runId: null);

        // Resolve single target keyword and location from request
        string kw = !string.IsNullOrWhiteSpace(request?.Keyword) 
            ? request.Keyword.Trim() 
            : (request?.Keywords?.FirstOrDefault() ?? "").Trim();

        string loc = !string.IsNullOrWhiteSpace(request?.Location) 
            ? request.Location.Trim() 
            : (request?.Locations?.FirstOrDefault() ?? "").Trim();

        if (string.IsNullOrWhiteSpace(kw) || string.IsNullOrWhiteSpace(loc))
        {
            await _methodAudit.LogStepAsync(
                trace,
                "ValidatePayload",
                "Failed",
                "RunSerpAnalysisAsync rejected request: keyword and location are required.",
                new { website = request?.Website, keyword = kw, location = loc },
                ct: ct);
            return BadRequest(new { message = "Keyword and location are required." });
        }

        await _methodAudit.LogStepAsync(
            trace,
            "ValidatePayload",
            "Success",
            "Validated RunSerpAnalysisAsync input payload.",
            new { website = request!.Website, keyword = kw, location = loc, skipApprovalTrigger },
            ct: ct);

        _logger.LogInformation("Executing live SERP fetch for website: {Website}, keyword: '{Keyword}', location: '{Location}'", 
            request.Website, kw, loc);

        // Ensure task exists in DB or find matching task
        Guid taskId = Guid.Empty;
        if (!string.IsNullOrWhiteSpace(request.TaskId) && Guid.TryParse(request.TaskId, out var parsedTaskId))
        {
            taskId = parsedTaskId;
            var existingTask = await _auditRepository.GetTaskByIdAsync(taskId, ct);
            if (existingTask == null)
            {
                var newTask = new AuditTaskEntity
                {
                    TaskId = taskId,
                    TaskName = string.IsNullOrWhiteSpace(request.TaskName) ? request.Website : request.TaskName,
                    TargetWebsite = request.Website,
                    TargetEmail = request.Email ?? "",
                    TargetKeyword = kw,
                    TargetLocation = loc,
                    TargetKeywordsJson = JsonSerializer.Serialize(new List<string> { kw }),
                    TargetLocationsJson = JsonSerializer.Serialize(new List<string> { loc }),
                    Status = "Active",
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                await _auditRepository.SaveTaskAsync(newTask, ct);
            }
        }
        else
        {
            var allTasks = await _auditRepository.GetAllTasksAsync(false, ct);
            var existingTask = allTasks.FirstOrDefault(t =>
                t.TargetWebsite.Equals(request.Website, StringComparison.OrdinalIgnoreCase) ||
                t.TaskName.Equals(request.TaskName, StringComparison.OrdinalIgnoreCase));

            taskId = existingTask?.TaskId ?? DbConstants.NewUuidV7();
            if (existingTask == null)
            {
                var newTask = new AuditTaskEntity
                {
                    TaskId = taskId,
                    TaskName = string.IsNullOrWhiteSpace(request.TaskName) ? request.Website : request.TaskName,
                    TargetWebsite = request.Website,
                    TargetEmail = request.Email ?? "",
                    TargetKeyword = kw,
                    TargetLocation = loc,
                    TargetKeywordsJson = JsonSerializer.Serialize(new List<string> { kw }),
                    TargetLocationsJson = JsonSerializer.Serialize(new List<string> { loc }),
                    Status = "Active",
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                await _auditRepository.SaveTaskAsync(newTask, ct);
            }
        }

        // Generate isolated execution run_id (UUIDv7)
        Guid runId = DbConstants.NewUuidV7();
        var startTime = DateTime.UtcNow;

        var report = new RunReport
        {
            Id = runId.ToString(),
            TaskName = string.IsNullOrWhiteSpace(request.TaskName) ? request.Website : request.TaskName,
            Website = request.Website,
            Note = request.Note,
            ImplementedChanges = request.Implemented,
            StartedAtUtc = startTime
        };

        // Persist execution run mapping to task_runs table FIRST before child records
        await _auditRepository.SaveTaskRunAsync(new TaskRunEntity
        {
            RunId = runId,
            TaskId = taskId,
            TargetKeyword = kw,
            TargetLocation = loc,
            RunNumber = 1,
            RunStatus = "Running",
            RunNote = request.Note,
            ImplementedChangesJson = JsonSerializer.Serialize(request.Implemented),
            VisibilityScore = 0,
            AverageRank = null,
            TotalKeywordsChecked = 1,
            Top10Hits = 0,
            Summary = "Live SERP & RAG processing in progress",
            DurationSeconds = 0,
            StartedAt = startTime,
            CreatedAt = startTime,
            UpdatedAt = startTime
        }, ct);

        var allRagInputs = new List<RagInputDto>();
        var competitorsToSave = new List<SerpCompetitorEntity>();

        trace.TaskId = taskId;
        trace.RunId = runId;
        await _methodAudit.LogStepAsync(
            trace,
            "ResolveTaskAndRunIds",
            "Success",
            $"Resolved TaskId ({taskId}) and RunId ({runId}).",
            new { taskId, runId, website = request.Website, keyword = kw, location = loc },
            ct: ct);

        var serpSw = Stopwatch.StartNew();

        // 1. Fetch live SERP with pagination loop up to 5 pages for single (keyword, location)
        string normalizedTarget = request.Website.Trim().ToLowerInvariant()
            .Replace("https://", "")
            .Replace("http://", "")
            .Replace("www.", "")
            .TrimEnd('/');

        SerpResult serp = null!;
        SerpItem? ownItem = null;
        int? cumulativeOwnRank = null;
        var allOrganicResults = new List<SerpItem>();
        var allPaa = new List<string>();

        for (int page = 1; page <= 5; page++)
        {
            SerpResult pageSerp;
            try
            {
                pageSerp = await _serpService.GetSerpAsync(kw, loc, page, runId, ct);
            }
            catch (Polly.Timeout.TimeoutRejectedException ex)
            {
                _logger.LogWarning(ex, "Timeout fetching SERP page {Page} for '{Keyword}' ({Location}). Continuing with gathered results.", page, kw, loc);
                break;
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Operation canceled while fetching SERP page {Page} for '{Keyword}' ({Location}). Continuing with gathered results.", page, kw, loc);
                break;
            }
            catch (Exception ex) when (page > 1)
            {
                _logger.LogWarning(ex, "Failed to fetch SERP page {Page} for '{Keyword}' ({Location}). Continuing with gathered results.", page, kw, loc);
                break;
            }

            if (serp == null)
            {
                serp = pageSerp;
            }

             
            if (pageSerp.PeopleAlsoAsk.Count > 0)
            {
                foreach (var paa in pageSerp.PeopleAlsoAsk)
                {
                    if (!allPaa.Contains(paa)) allPaa.Add(paa);
                }
            }

            int previousOrganicCount = allOrganicResults.Count;

            for (int i = 0; i < pageSerp.OrganicResults.Count; i++)
            {
                var item = pageSerp.OrganicResults[i];
                item.Position = previousOrganicCount + i + 1;
                string itemDomain = (item.Domain ?? "").Trim().ToLowerInvariant().Replace("www.", "");
                string itemUrl = (item.Url ?? "").Trim().ToLowerInvariant();

                bool isMatch = (!string.IsNullOrEmpty(normalizedTarget) &&
                               (itemDomain.Contains(normalizedTarget, StringComparison.OrdinalIgnoreCase) ||
                                itemUrl.Contains(normalizedTarget, StringComparison.OrdinalIgnoreCase)));

                if (isMatch)
                {
                    item.IsOwnDomain = true;
                    if (ownItem == null)
                    {
                        ownItem = item;
                        // Calculate rank: previous organic results count + current page index (1-based)
                        cumulativeOwnRank = previousOrganicCount + (i + 1);
                        ownItem.Position = cumulativeOwnRank.Value;
                    }
                }

                allOrganicResults.Add(item);

                // Stop immediately when target is matched
                if (ownItem != null)
                {
                    break;
                }
            }

            // Check if target website is found in this page - exit outer pagination loop immediately
            if (ownItem != null)
            {
                _logger.LogInformation("Found target website '{Target}' at position {Pos} on SERP page {Page} for keyword '{Keyword}'. Halting further SERP page calls and preparing RAG input.",
                    request.Website, cumulativeOwnRank ?? ownItem.Position, page, kw);
                break;
            }

            // If fewer results returned than requested depth, reached end of SERP
            if (pageSerp.OrganicResults.Count == 0)
            {
                break;
            }
        }

        // Attach consolidated organic results and PAA
        if (serp == null)
        {
            serp = new SerpResult
            {
                Keyword = kw,
                Location = loc,
                SearchEngine = "google",
                FetchedAtUtc = DateTime.UtcNow
            };
        }
        serp.OrganicResults = allOrganicResults;
        serp.PeopleAlsoAsk = allPaa;

        // 2. Identify target rank (based on previous page organic count + matching index on current page)
        serpSw.Stop();
        int? rank = cumulativeOwnRank ?? ownItem?.Position;

        await _methodAudit.LogStepAsync(
            trace,
            "FetchSerpPages",
            "Success",
            $"Fetched live SERP results ({allOrganicResults.Count} organic, {allPaa.Count} PAA). Target rank: {(rank.HasValue ? rank.Value.ToString() : "50+")}.",
            new { taskId, runId, totalOrganicResults = allOrganicResults.Count, paaCount = allPaa.Count, ownRank = rank, foundTarget = ownItem != null },
            durationMs: serpSw.ElapsedMilliseconds,
            ct: ct);

        var kwResult = new KeywordRunResult
        {
            Keyword = kw,
            Location = loc,
            Rank = rank,
            Hits = rank.HasValue ? 1 : 0,
            TotalSamples = 1,
            Top10 = serp.OrganicResults.Take(10).ToList()
        };
        report.KeywordResults.Add(kwResult);

        // 3. Add competitors linked to runId:
        //    - If 50+ (not found): top 10 organic results
        //    - If found on page 1 (loop 0): results up to the matched position
        //    - If found on loop 1..4 (pos > 10): loop 0 (top 10) + the matched ownItem position
        var selectedCompetitors = serp.OrganicResults
            .OrderBy(c => c.Position)
            .Take(10)
            .ToList();

        if (ownItem != null && !selectedCompetitors.Any(c => c.IsOwnDomain))
        {
            selectedCompetitors.Add(ownItem);
        }

        foreach (var comp in selectedCompetitors)
        {
            competitorsToSave.Add(new SerpCompetitorEntity
            {
                CompetitorId = DbConstants.NewUuidV7(),
                RunId = runId,
                TaskId = taskId,
                Keyword = kw,
                Location = loc,
                Position = comp.Position,
                Domain = comp.Domain,
                Title = comp.Title,
                Url = comp.Url,
                Snippet = comp.Snippet,
                SerpHighlights = comp.Snippet,
                IsTargetSite = comp.IsOwnDomain,
                CreatedAt = DateTime.UtcNow
            });
        }

        // 4. Scrape competitor content and chunk into Vector Store
        var ingestedChunks = new List<RagChunkDto>();
        var competitorsToScrape = serp.OrganicResults
            .Where(item => !item.IsOwnDomain)
            .OrderBy(item => item.Position)
            .Take(5)
            .ToList();
        string targetPageUrl = ownItem?.Url ?? request.Website.Trim();
        if (!Uri.TryCreate(targetPageUrl, UriKind.Absolute, out var targetUri))
        {
            targetPageUrl = $"https://{targetPageUrl.Trim('/') }";
            Uri.TryCreate(targetPageUrl, UriKind.Absolute, out targetUri);
        }

        string NormalizeHost(string value)
        {
            string candidate = value.Contains("://", StringComparison.Ordinal) ? value : $"https://{value}";
            string host = Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
                ? uri.Host
                : value.Trim().TrimEnd('/');
            return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
        }

        string targetHost = targetUri == null ? string.Empty : NormalizeHost(targetUri.Host);
        string crawledTargetPageUrl = targetPageUrl;

        async Task AddPageChunksAsync(string url, string source, int position)
        {
            var page = await _scraperService.ScrapeAsync(url, ct);
            if (!page.IsSuccess)
            {
                _logger.LogWarning("Skipping unavailable page extraction for {Url} in run {RunId}: {Reason}", url, runId, page.ErrorMessage);
                if (source == "own")
                {
                    ingestedChunks.Add(new RagChunkDto
                    {
                        Source = "crawl-error",
                        Domain = request.Website,
                        Url = url,
                        Heading = "Target page crawl status",
                        Text = page.ErrorMessage ?? "The target page returned no extractable content."
                    });
                }
                return;
            }

            if (source == "own")
            {
                crawledTargetPageUrl = page.Url;
            }

            var chunks = _chunkingService.ChunkPage(page, kw, source, position);
            foreach (var chunk in chunks)
            {
                chunk.Id = $"{runId:N}|{taskId:N}";
            }

            await _vectorStore.UpsertChunksAsync(chunks, ct);
            ingestedChunks.AddRange(chunks.Take(source == "own" ? 4 : 3).Select(chunk => new RagChunkDto
            {
                Source = chunk.Source,
                Domain = chunk.Domain,
                Url = chunk.Url,
                Heading = chunk.SectionHeading,
                Text = chunk.Content.Length > 1000 ? chunk.Content[..1000] + "..." : chunk.Content,
                RelevanceScore = 0.85
            }));
        }

        // 5. Create RAG Input DTO (with run_id and task_id)
        var topCompetitorDtos = serp.OrganicResults.OrderBy(c => c.Position).Take(10).Select(c => new RagCompetitorItemDto
        {
            Position = c.Position,
            Domain = c.Domain,
            Url = c.Url,
            Title = c.Title,
            Snippet = c.Snippet,
            WhyItRanks = c.Snippet,
            IsTargetSite = c.IsOwnDomain
        }).ToList();

        var ragInput = new RagInputDto
        {
            RunId = runId.ToString(),
            TaskId = taskId.ToString(),
            Keyword = kw,
            Location = loc,
            TargetWebsite = request.Website,
            TargetPageUrl = crawledTargetPageUrl,
            OwnRankPosition = rank,
            PeopleAlsoAsk = serp.PeopleAlsoAsk,
            TopCompetitors = topCompetitorDtos,
            IngestedChunks = ingestedChunks,
            SystemPrompt = "Principal Technical SEO & AI Search Specialist",
            UserPrompt = string.Empty
        };
        ragInput.UserPrompt = RagAnalysisService.BuildPrompt(ragInput);

        allRagInputs.Add(ragInput);

        // Save RAG payload snapshot to database linked to run_id
        await _auditRepository.SaveRagPayloadAsync(new RagInputPayloadEntity
        {
            PayloadId = DbConstants.NewUuidV7(),
            RunId = runId,
            TaskId = taskId,
            TargetKeyword = kw,
            TargetLocation = loc,
            TargetWebsite = request.Website,
            OwnRankPosition = rank,
            TopCompetitorsJson = JsonSerializer.Serialize(ragInput.TopCompetitors),
            PeopleAlsoAskJson = JsonSerializer.Serialize(ragInput.PeopleAlsoAsk),
            IngestedChunksJson = JsonSerializer.Serialize(ragInput.IngestedChunks),
            SystemPrompt = ragInput.SystemPrompt,
            UserPrompt = ragInput.UserPrompt,
            CreatedAt = DateTime.UtcNow
        }, ct);

        await _methodAudit.LogStepAsync(
            trace,
            "PersistRagPayload",
            "Success",
            "Saved RAG input payload snapshot to PostgreSQL.",
            new { taskId, runId, topCompetitorsCount = ragInput.TopCompetitors.Count, paaCount = ragInput.PeopleAlsoAsk.Count },
            ct: ct);

        // Generate baseline visibility score
        int totalPairs = report.KeywordResults.Count;
        int inTop10 = report.KeywordResults.Count(r => r.Rank.HasValue && r.Rank.Value <= 10);
        int visibility = totalPairs > 0 ? (int)((inTop10 / (double)totalPairs) * 100) : 50;
        var ranksFound = report.KeywordResults.Where(r => r.Rank.HasValue).Select(r => (decimal)r.Rank!.Value).ToList();
        decimal? avgRank = ranksFound.Count > 0 ? ranksFound.Average() : null;

        report.VisibilityScore = visibility;
        report.Summary = $"Live SERP query completed for {request.Website}. Retrieved {totalPairs} keyword checks. Found {inTop10} in top 10 positions.";
        report.FinishedAtUtc = DateTime.UtcNow;
        report.Status = "Completed";

        // Calculate next run number for this task
        var existingRuns = await _auditRepository.GetRunsByTaskIdAsync(taskId, ct);
        int nextRunNumber = existingRuns.Any() ? existingRuns.Max(r => r.RunNumber) + 1 : 1;

        // Persist execution run mapping to task_runs table
        await _auditRepository.SaveTaskRunAsync(new TaskRunEntity
        {
            RunId = runId,
            TaskId = taskId,
            RunNumber = nextRunNumber,
            RunStatus = "Completed",
            RunNote = request.Note,
            ImplementedChangesJson = JsonSerializer.Serialize(request.Implemented),
            VisibilityScore = visibility,
            AverageRank = avgRank,
            TotalKeywordsChecked = totalPairs,
            Top10Hits = inTop10,
            Summary = report.Summary,
            DurationSeconds = (decimal)(DateTime.UtcNow - startTime).TotalSeconds,
            StartedAt = startTime,
            FinishedAt = DateTime.UtcNow
        }, ct);

        // Save SERP Competitors linked to run_id
        await _auditRepository.SaveCompetitorsAsync(runId, taskId, competitorsToSave, ct);

        await _methodAudit.LogStepAsync(
            trace,
            "PersistTaskRunAndCompetitors",
            "Success",
            $"Saved TaskRun (#{nextRunNumber}) and {competitorsToSave.Count} competitors to PostgreSQL.",
            new { taskId, runId, runNumber = nextRunNumber, visibility, avgRank, competitorsSaved = competitorsToSave.Count },
            ct: ct);

        if (!skipApprovalTrigger)
        {
            var hookSw = Stopwatch.StartNew();
            var taskInfo = await ResolveTaskInfoAsync(taskId.ToString(), report.TaskName, request.Email ?? string.Empty, ct);
            await _webhook.SendAsync(new SerpCompletedWebhookPayload
            {
                RunId = runId.ToString(),
                TaskName = taskInfo.Name,
                Website = request.Website,
                Keyword = kw,
                Location = loc,
                CheckEngine = taskInfo.Engine,
                UserEmail = taskInfo.Email,
                CurrentPosition = rank,
                RagInputs = allRagInputs
            }, ct);
            hookSw.Stop();

            await _methodAudit.LogStepAsync(
                trace,
                "SendSerpWebhook",
                "Success",
                "Dispatched SerpCompleted webhook notification.",
                new { taskId, runId, taskName = taskInfo.Name, hasUserEmail = !string.IsNullOrWhiteSpace(taskInfo.Email) },
                durationMs: hookSw.ElapsedMilliseconds,
                ct: ct);
        }
        else
        {
            await _methodAudit.LogStepAsync(
                trace,
                "SendSerpWebhook",
                "Skipped",
                "Skipped SerpCompleted webhook because skipApprovalTrigger=true.",
                new { taskId, runId, skipApprovalTrigger = true },
                ct: ct);
        }

        await _methodAudit.LogStepAsync(
            trace,
            "CompleteRunSerpAnalysis",
            "Success",
            "RunSerpAnalysisAsync workflow finished successfully.",
            new { taskId, runId, rank, visibility, totalElapsedMs = trace.TotalElapsedMs },
            durationMs: trace.TotalElapsedMs,
            ct: ct);

        return Ok(new RunSerpAnalysisResponse
        {
            Success = true,
            RunId = runId.ToString(),
            TaskId = taskId.ToString(),
            AvgRank = avgRank,
            Report = report,
            RagInputs = allRagInputs
        });
    }

    [HttpPost]
    public async Task<IActionResult> StartAnalyzing([FromBody] RagInputDto ragInput, bool skipApprovalTrigger = false, CancellationToken ct = default, [FromQuery] bool forceRefresh = false)
    {
        Guid? dedupRunId = ragInput != null && Guid.TryParse(ragInput.RunId, out var rid) && rid != Guid.Empty ? rid : null;
        Guid? initialTaskId = ragInput != null && Guid.TryParse(ragInput.TaskId, out var tid) && tid != Guid.Empty ? tid : null;
        string? correlationId = HttpContext?.Response.Headers["X-Correlation-ID"].FirstOrDefault()
            ?? HttpContext?.Request.Headers["X-Correlation-ID"].FirstOrDefault()
            ?? HttpContext?.TraceIdentifier;

        var trace = _methodAudit.StartTrace(
            nameof(DashboardController),
            nameof(StartAnalyzing),
            correlationId,
            initialTaskId,
            dedupRunId);

        if (ragInput == null || string.IsNullOrWhiteSpace(ragInput.Keyword))
        {
            await _methodAudit.LogStepAsync(
                trace,
                "ValidatePayload",
                "Failed",
                "StartAnalyzing rejected request: missing payload or empty keyword.",
                new { hasPayload = ragInput != null, keyword = ragInput?.Keyword },
                ct: ct);
            return BadRequest(new { message = "Valid RAG Input payload is required." });
        }

        await _methodAudit.LogStepAsync(
            trace,
            "ValidatePayload",
            "Success",
            "Validated StartAnalyzing RAG input payload.",
            new
            {
                keyword = ragInput.Keyword,
                location = ragInput.Location,
                targetWebsite = ragInput.TargetWebsite,
                ownRankPosition = ragInput.OwnRankPosition,
                topCompetitorsCount = ragInput.TopCompetitors?.Count ?? 0,
                ingestedChunksCount = ragInput.IngestedChunks?.Count ?? 0,
                peopleAlsoAskCount = ragInput.PeopleAlsoAsk?.Count ?? 0
            },
            ct: ct);

        _logger.LogInformation("Starting Principal SEO RAG analysis for keyword: {Keyword}, Target Site: {Site}", ragInput.Keyword, ragInput.TargetWebsite);

        // Ignore repeat requests for the same run (e.g. analysis already started in the app, then approved by email).
        if (dedupRunId.HasValue)
        {
            var checkSw = Stopwatch.StartNew();
            var existing = await _auditRepository.GetGapAnalysisByRunIdAsync(dedupRunId.Value, ct);
            checkSw.Stop();

            if (existing != null && !forceRefresh)
            {
                _logger.LogInformation("Analysis for run {RunId} already exists; returning cached result.", dedupRunId);
                SeoAnalysisOutputDto? cached = null;
                bool cachedParsed = false;
                try
                {
                    cached = JsonSerializer.Deserialize<SeoAnalysisOutputDto>(existing.RawResponse ?? "null");
                    cachedParsed = cached != null;
                }
                catch (JsonException ex)
                {
                    _logger.LogWarning(ex, "Stored analysis for run {RunId} could not be parsed", dedupRunId);
                }

                await _methodAudit.LogStepAsync(
                    trace,
                    "CheckExistingAnalysis",
                    "Skipped",
                    $"Gap analysis already exists for RunId {dedupRunId.Value}; returned cached result.",
                    new { runId = dedupRunId.Value, alreadyAnalyzed = true, cachedParsed },
                    durationMs: checkSw.ElapsedMilliseconds,
                    ct: ct);

                return Ok(new { success = true, alreadyAnalyzed = true, analysis = cached, traceId = trace.TraceId });
            }

            await _methodAudit.LogStepAsync(
                trace,
                "CheckExistingAnalysis",
                forceRefresh ? "Warning" : "Success",
                forceRefresh
                    ? $"Forced reanalysis requested for RunId {dedupRunId.Value}; bypassed the cached analysis."
                    : $"Verified no existing gap analysis exists for RunId {dedupRunId.Value}.",
                new { runId = dedupRunId.Value, alreadyAnalyzed = existing != null, forceRefresh },
                durationMs: checkSw.ElapsedMilliseconds,
                ct: ct);

            if (!AnalysesInFlight.TryAdd(dedupRunId.Value, 0))
            {
                _logger.LogInformation("Analysis for run {RunId} is already running; ignoring duplicate request.", dedupRunId);
                await _methodAudit.LogStepAsync(
                    trace,
                    "AcquireInFlightLock",
                    "Warning",
                    $"Duplicate StartAnalyzing request detected while RunId {dedupRunId.Value} is already in flight.",
                    new { runId = dedupRunId.Value, lockAcquired = false, inProgress = true },
                    ct: ct);
                return Ok(new { success = true, inProgress = true, analysis = (SeoAnalysisOutputDto?)null, traceId = trace.TraceId });
            }

            await _methodAudit.LogStepAsync(
                trace,
                "AcquireInFlightLock",
                "Success",
                $"Acquired in-flight execution lock for RunId {dedupRunId.Value}.",
                new { runId = dedupRunId.Value, lockAcquired = true },
                ct: ct);
        }

        try
        {
            return await ExecuteAnalysisAsync(ragInput, trace, skipApprovalTrigger, ct);
        }
        finally
        {
            if (dedupRunId.HasValue) AnalysesInFlight.TryRemove(dedupRunId.Value, out _);
        }
    }

    private async Task EnsureTargetPageEvidenceAsync(RagInputDto ragInput, MethodAuditTrace trace, CancellationToken ct)
    {
        ragInput.IngestedChunks ??= [];
        string targetPageUrl = ResolveTargetPageUrlForAnalysis(ragInput);
        if (string.IsNullOrWhiteSpace(targetPageUrl))
        {
            return;
        }

        if (!HasTargetPageEvidence(ragInput, targetPageUrl))
        {
            ragInput.TargetPageUrl = targetPageUrl;
            var page = await _scraperService.ScrapeAsync(targetPageUrl, ct);
            ragInput.IngestedChunks.RemoveAll(chunk =>
                string.Equals(chunk.Source, "crawl-error", StringComparison.OrdinalIgnoreCase) &&
                IsSameAnalysisPage(chunk.Url, targetPageUrl));
            if (!page.IsSuccess)
            {
                ragInput.IngestedChunks.Add(new RagChunkDto
                {
                    Source = "crawl-error",
                    Domain = page.Domain,
                    Url = targetPageUrl,
                    Heading = "Target page crawl status",
                    Text = page.ErrorMessage ?? "The target page returned no extractable content."
                });
                _logger.LogWarning("Target-page crawl failed for {Url} in run {RunId}: {Reason}", targetPageUrl, ragInput.RunId, page.ErrorMessage);
                await _methodAudit.LogStepAsync(
                    trace,
                    "TargetPageCrawl",
                    "Warning",
                    "The exact target SERP URL could not be extracted; page-level recommendations will be withheld.",
                    new { url = targetPageUrl, reason = page.ErrorMessage },
                    ct: ct);
            }
            else
            {
                ragInput.IngestedChunks.RemoveAll(chunk =>
                    string.Equals(chunk.Source, "own", StringComparison.OrdinalIgnoreCase) &&
                    IsSameAnalysisPage(chunk.Url, targetPageUrl));
                ragInput.TargetPageUrl = page.Url;
                var chunks = _chunkingService.ChunkPage(page, ragInput.Keyword, "own", ragInput.OwnRankPosition ?? 0);
                ragInput.IngestedChunks.AddRange(chunks.Take(4).Select(chunk => new RagChunkDto
                {
                    Source = "own",
                    Domain = chunk.Domain,
                    Url = chunk.Url,
                    Heading = chunk.SectionHeading,
                    Text = chunk.Content.Length > 1200 ? chunk.Content[..1200] + "..." : chunk.Content,
                    RelevanceScore = 1
                }));
                await _methodAudit.LogStepAsync(
                    trace,
                    "TargetPageCrawl",
                    "Success",
                    "Crawled the exact target SERP URL and refreshed its page excerpts for analysis.",
                    new { url = page.Url, chunksAdded = Math.Min(chunks.Count, 4), page.WordCount },
                    ct: ct);
            }
        }

        await EnsureCompetitorPageEvidenceAsync(ragInput, trace, ct);
    }

    private async Task EnsureCompetitorPageEvidenceAsync(RagInputDto ragInput, MethodAuditTrace trace, CancellationToken ct)
    {
        foreach (var competitor in ragInput.TopCompetitors
                     .Where(item => !item.IsTargetSite && Uri.TryCreate(item.Url, UriKind.Absolute, out _))
                     .OrderBy(item => item.Position)
                     .Take(3))
        {
            var existingChunks = ragInput.IngestedChunks
                .Where(chunk => string.Equals(chunk.Source, "competitor", StringComparison.OrdinalIgnoreCase) &&
                                IsSameAnalysisPage(chunk.Url, competitor.Url))
                .ToList();
            if (existingChunks.Count >= 2 && existingChunks.Sum(chunk => chunk.Text.Length) >= 700)
            {
                continue;
            }

            var page = await _scraperService.ScrapeAsync(competitor.Url, ct);
            if (!page.IsSuccess)
            {
                _logger.LogInformation("Competitor page extraction was unavailable for {Url} in run {RunId}: {Reason}", competitor.Url, ragInput.RunId, page.ErrorMessage);
                continue;
            }

            ragInput.IngestedChunks.RemoveAll(chunk =>
                string.Equals(chunk.Source, "competitor", StringComparison.OrdinalIgnoreCase) &&
                IsSameAnalysisPage(chunk.Url, competitor.Url));
            var chunks = _chunkingService.ChunkPage(page, ragInput.Keyword, "competitor", competitor.Position);
            ragInput.IngestedChunks.AddRange(chunks.Take(2).Select(chunk => new RagChunkDto
            {
                Source = "competitor",
                Domain = chunk.Domain,
                Url = chunk.Url,
                Heading = chunk.SectionHeading,
                Text = chunk.Content.Length > 1000 ? chunk.Content[..1000] + "..." : chunk.Content,
                RelevanceScore = 0.85
            }));
            await _methodAudit.LogStepAsync(
                trace,
                "CompetitorPageCrawl",
                "Success",
                "Refreshed page excerpts for a leading supplied SERP competitor.",
                new { position = competitor.Position, url = page.Url, chunksAdded = Math.Min(chunks.Count, 2) },
                ct: ct);
        }
    }

    private static string ResolveTargetPageUrlForAnalysis(RagInputDto ragInput)
    {
        if (Uri.TryCreate(ragInput.TargetPageUrl, UriKind.Absolute, out _))
        {
            return ragInput.TargetPageUrl;
        }

        string targetHost = NormalizeAnalysisHost(ragInput.TargetWebsite);
        string? serpTargetUrl = ragInput.TopCompetitors
            .Where(competitor => Uri.TryCreate(competitor.Url, UriKind.Absolute, out _))
            .FirstOrDefault(competitor => competitor.IsTargetSite ||
                string.Equals(NormalizeAnalysisHost(competitor.Url), targetHost, StringComparison.OrdinalIgnoreCase))?.Url;
        return serpTargetUrl ?? (string.IsNullOrWhiteSpace(ragInput.TargetWebsite)
            ? string.Empty
            : ragInput.TargetWebsite.Contains("://", StringComparison.Ordinal)
                ? ragInput.TargetWebsite
                : $"https://{ragInput.TargetWebsite}");
    }

    private static bool HasTargetPageEvidence(RagInputDto ragInput, string targetPageUrl)
    {
        var matchingChunks = ragInput.IngestedChunks
            .Where(chunk => string.Equals(chunk.Source, "own", StringComparison.OrdinalIgnoreCase) &&
                            !string.IsNullOrWhiteSpace(chunk.Text) &&
                            IsSameAnalysisPage(chunk.Url, targetPageUrl))
            .ToList();
        return matchingChunks.Count >= 2 && matchingChunks.Sum(chunk => chunk.Text.Length) >= 700;
    }

    private static bool IsSameAnalysisPage(string firstUrl, string secondUrl)
    {
        if (!Uri.TryCreate(firstUrl, UriKind.Absolute, out var firstUri) ||
            !Uri.TryCreate(secondUrl, UriKind.Absolute, out var secondUri))
        {
            return false;
        }

        return string.Equals(NormalizeAnalysisHost(firstUri.Host), NormalizeAnalysisHost(secondUri.Host), StringComparison.OrdinalIgnoreCase) &&
               string.Equals(firstUri.AbsolutePath.TrimEnd('/'), secondUri.AbsolutePath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeAnalysisHost(string value)
    {
        string candidate = value.Contains("://", StringComparison.Ordinal) ? value : $"https://{value}";
        string host = Uri.TryCreate(candidate, UriKind.Absolute, out var uri) ? uri.Host : value.Trim().TrimEnd('/');
        return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
    }

    private async Task<IActionResult> ExecuteAnalysisAsync(RagInputDto ragInput, MethodAuditTrace trace, bool skipApprovalTrigger = false, CancellationToken ct = default)
    {
        SeoAnalysisOutputDto analysisResult;
        var ragSw = Stopwatch.StartNew();
        try
        {
            await EnsureTargetPageEvidenceAsync(ragInput, trace, ct);
            analysisResult = await _ragAnalysisService.RunCompetitiveAnalysisAsync(ragInput, ct);
            ragSw.Stop();

            await _methodAudit.LogStepAsync(
                trace,
                "RunCompetitiveAnalysis",
                "Success",
                "Completed RAG competitive analysis generation.",
                new
                {
                    baselinePosition = analysisResult.RankPrediction?.BaselinePosition,
                    projectedPosition = analysisResult.RankPrediction?.ProjectedPosition,
                    confidenceScore = analysisResult.RankPrediction?.ConfidenceScore,
                    intentFit = analysisResult.TargetAnalysis?.CurrentIntentFit,
                    competitorsAnalyzed = analysisResult.CompetitorDeepDive.Count,
                    drawbacksCount = analysisResult.GapAnalysis?.OurMajorDrawbacks?.Count ?? 0,
                    actionPlanCount = analysisResult.RecommendedModifications?.ActionPlan?.Count ?? 0
                },
                durationMs: ragSw.ElapsedMilliseconds,
                ct: ct);
        }
        catch (Exception ex)
        {
            ragSw.Stop();
            await _methodAudit.LogStepAsync(
                trace,
                "RunCompetitiveAnalysis",
                "Failed",
                $"RAG competitive analysis failed: {ex.Message}",
                new { keyword = ragInput.Keyword, targetWebsite = ragInput.TargetWebsite },
                exception: ex,
                durationMs: ragSw.ElapsedMilliseconds,
                ct: ct);

            var failedInfo = await ResolveTaskInfoAsync(ragInput.TaskId, ragInput.TargetWebsite, string.Empty, ct);
            await _webhook.SendAsync(new AnalysisCompletedWebhookPayload
            {
                RunId = ragInput.RunId ?? string.Empty,
                TaskName = failedInfo.Name,
                Website = ragInput.TargetWebsite,
                Keyword = ragInput.Keyword,
                Location = ragInput.Location,
                UserEmail = failedInfo.Email,
                Success = false,
                Analysis = new AnalysisSummaryPayload { Summary = $"Analysis failed: {ex.Message}" }
            }, CancellationToken.None);
            throw;
        }

        // Persist structured Gap Analysis result into PostgreSQL linked to run_id
        var dbSw = Stopwatch.StartNew();
        try
        {
            bool runIdGenerated = false;
            Guid runId = Guid.Empty;
            if (!string.IsNullOrWhiteSpace(ragInput.RunId) && Guid.TryParse(ragInput.RunId, out var parsedRunId))
            {
                runId = parsedRunId;
            }
            else
            {
                runId = DbConstants.NewUuidV7();
                runIdGenerated = true;
            }

            bool taskIdMatchedFromDb = false;
            Guid taskId = Guid.Empty;
            if (!string.IsNullOrWhiteSpace(ragInput.TaskId) && Guid.TryParse(ragInput.TaskId, out var parsedTaskId))
            {
                taskId = parsedTaskId;
            }
            else
            {
                var allTasks = await _auditRepository.GetAllTasksAsync(false, ct);
                var matched = allTasks.FirstOrDefault(t =>
                    t.TargetWebsite.Contains(ragInput.TargetWebsite, StringComparison.OrdinalIgnoreCase));
                taskIdMatchedFromDb = matched != null;
                taskId = matched?.TaskId ?? DbConstants.NewUuidV7();
            }

            trace.RunId = runId;
            trace.TaskId = taskId;

            await _methodAudit.LogStepAsync(
                trace,
                "ResolveIds",
                "Success",
                $"Resolved RunId ({runId}) and TaskId ({taskId}) for persistence.",
                new { runId, taskId, runIdGenerated, taskIdMatchedFromDb },
                ct: ct);

            var gapEntity = new GapAnalysisResultEntity
            {
                ResultId = DbConstants.NewUuidV7(),
                RunId = runId,
                TaskId = taskId,
                LlmModel = "gemini-3.5-flash-lite",
                TargetIntentFit = analysisResult.TargetAnalysis?.CurrentIntentFit,
                OverallDrawbackSummary = analysisResult.TargetAnalysis?.OverallDrawbackSummary,
                TargetAnalysis = JsonSerializer.Serialize(analysisResult.TargetAnalysis),
                CompetitorDeepDive = JsonSerializer.Serialize(analysisResult.CompetitorDeepDive),
                GapAnalysis = JsonSerializer.Serialize(analysisResult.GapAnalysis),
                RecommendedModifications = JsonSerializer.Serialize(analysisResult.RecommendedModifications),
                RankPrediction = JsonSerializer.Serialize(analysisResult.RankPrediction),
                RawPrompt = ragInput.UserPrompt,
                RawResponse = JsonSerializer.Serialize(analysisResult),
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
                CreatedBy = "System",
                IsActive = true
            };

            await _auditRepository.SaveGapAnalysisResultAsync(gapEntity, ct);
            dbSw.Stop();
            _logger.LogInformation("Successfully saved gap analysis result to PostgreSQL for RunId: {RunId}, TaskId: {TaskId}", runId, taskId);

            await _methodAudit.LogStepAsync(
                trace,
                "PersistGapAnalysis",
                "Success",
                $"Persisted gap analysis result ({gapEntity.ResultId}) to PostgreSQL.",
                new
                {
                    resultId = gapEntity.ResultId,
                    runId,
                    taskId,
                    llmModel = gapEntity.LlmModel,
                    rawPromptLength = gapEntity.RawPrompt?.Length ?? 0,
                    rawResponseLength = gapEntity.RawResponse?.Length ?? 0
                },
                durationMs: dbSw.ElapsedMilliseconds,
                ct: ct);
        }
        catch (Exception ex)
        {
            dbSw.Stop();
            _logger.LogError(ex, "Failed to persist gap analysis to PostgreSQL for run {RunId}", ragInput.RunId);
            await _methodAudit.LogStepAsync(
                trace,
                "PersistGapAnalysis",
                "Failed",
                $"Failed to persist gap analysis result to PostgreSQL: {ex.Message}",
                new { runId = ragInput.RunId, taskId = ragInput.TaskId },
                exception: ex,
                durationMs: dbSw.ElapsedMilliseconds,
                ct: ct);
            throw new InvalidOperationException($"Unable to save RAG analysis output into database: {ex.Message}", ex);
        }
        if (!skipApprovalTrigger) 
        { 
        var hookSw = Stopwatch.StartNew();
        var doneInfo = await ResolveTaskInfoAsync(ragInput.TaskId, ragInput.TargetWebsite, string.Empty, ct);
        await _webhook.SendAsync(new AnalysisCompletedWebhookPayload
        {
            RunId = ragInput.RunId ?? string.Empty,
            TaskName = doneInfo.Name,
            Website = ragInput.TargetWebsite,
            Keyword = ragInput.Keyword,
            Location = ragInput.Location,
            UserEmail = doneInfo.Email,
            Success = true,
            Analysis = new AnalysisSummaryPayload { Summary = BuildAnalysisSummary(analysisResult) }
        }, ct);
        hookSw.Stop();

        await _methodAudit.LogStepAsync(
            trace,
            "SendCompletionWebhook",
            "Success",
            "Dispatched analysis completion webhook notification.",
            new { taskName = doneInfo.Name, hasUserEmail = !string.IsNullOrWhiteSpace(doneInfo.Email) },
            durationMs: hookSw.ElapsedMilliseconds,
            ct: ct);
        }
        
        await _methodAudit.LogStepAsync(
            trace,
            "CompleteStartAnalyzing",
            "Success",
            "StartAnalyzing workflow finished successfully.",
            new
            {
                totalElapsedMs = trace.TotalElapsedMs,
                baselinePosition = analysisResult.RankPrediction?.BaselinePosition,
                projectedPosition = analysisResult.RankPrediction?.ProjectedPosition,
                confidenceScore = analysisResult.RankPrediction?.ConfidenceScore
            },
            durationMs: trace.TotalElapsedMs,
            ct: ct);

        return Ok(new
        {
            success = true,
            runId = ragInput.RunId,
            traceId = trace.TraceId,
            currentPosition = (string.IsNullOrEmpty(analysisResult.RankPrediction?.BaselinePosition) ||  analysisResult.RankPrediction?.BaselinePosition == "50" ) ? "50+" : analysisResult.RankPrediction?.BaselinePosition.ToString(),
            analysis = analysisResult
        });
    }

    [HttpGet]
    public async Task<IActionResult> GetMethodAuditLogs(
        [FromQuery] Guid? runId = null,
        [FromQuery] Guid? traceId = null,
        [FromQuery] string? methodName = null,
        [FromQuery] int limit = 200,
        CancellationToken ct = default)
    {
        var logs = await _auditRepository.GetMethodAuditLogsAsync(runId, traceId, methodName, limit, ct);
        return Ok(new { success = true, count = logs.Count(), logs });
    }

    [HttpGet]
    public async Task<IActionResult> GetRunDetail(Guid id, CancellationToken ct)
    {
        var run = await _auditRepository.GetRunByIdAsync(id, ct);
        var competitors = await _auditRepository.GetCompetitorsByRunIdAsync(id, ct);
        var analysis = await _auditRepository.GetGapAnalysisByRunIdAsync(id, ct);
        var ragPayload = await _auditRepository.GetRagPayloadByRunIdAsync(id, ct);

        return Ok(new
        {
            success = true,
            runId = id,
            run,
            avgRank = run?.AverageRank,
            competitors,
            analysis,
            ragPayload
        });
    }

    [HttpPost]
    public async Task<IActionResult> SaveTask([FromBody] JsonElement task, CancellationToken ct)
    {
        try
        {
            string idStr = task.TryGetProperty("id", out var idProp) ? idProp.GetString() ?? "" : "";
            Guid taskId = Guid.TryParse(idStr, out var g) ? g : DbConstants.NewUuidV7();
            string name = task.TryGetProperty("name", out var nProp) ? nProp.GetString() ?? "" : "";
            string website = task.TryGetProperty("website", out var wProp) ? wProp.GetString() ?? "" : "";
            string email = task.TryGetProperty("email", out var eProp) ? eProp.GetString() ?? "" : "";
            string prompt = task.TryGetProperty("prompt", out var pProp) ? pProp.GetString() ?? "" : "";

            string targetKeyword = task.TryGetProperty("keyword", out var kwSingleProp) ? kwSingleProp.GetString() ?? "" : "";
            string targetLocation = task.TryGetProperty("location", out var locSingleProp) ? locSingleProp.GetString() ?? "" : "";

            var kwList = new List<string>();
            if (task.TryGetProperty("keywords", out var kwProp) && kwProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in kwProp.EnumerateArray()) kwList.Add(el.GetString() ?? "");
            }

            var locList = new List<string>();
            if (task.TryGetProperty("locations", out var locProp) && locProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in locProp.EnumerateArray()) locList.Add(el.GetString() ?? "");
            }

            if (string.IsNullOrWhiteSpace(targetKeyword))
            {
                targetKeyword = kwList.FirstOrDefault() ?? "";
            }
            if (string.IsNullOrWhiteSpace(targetLocation))
            {
                targetLocation = locList.FirstOrDefault() ?? "";
            }

            if (kwList.Count == 0 && !string.IsNullOrWhiteSpace(targetKeyword))
            {
                kwList.Add(targetKeyword);
            }
            if (locList.Count == 0 && !string.IsNullOrWhiteSpace(targetLocation))
            {
                locList.Add(targetLocation);
            }

            bool isScheduled;
            if (task.TryGetProperty("isScheduled", out var schedProp) &&
                (schedProp.ValueKind == JsonValueKind.True || schedProp.ValueKind == JsonValueKind.False))
            {
                isScheduled = schedProp.GetBoolean();
            }
            else
            {
                var settingsMap = await _auditRepository.GetDashboardSettingsAsync(ct);
                isScheduled = settingsMap.TryGetValue("default_is_scheduled", out var sVal)
                    && bool.TryParse(sVal, out var parsedSched)
                    && parsedSched;
            }

            var entity = new AuditTaskEntity
            {
                TaskId = taskId,
                TaskName = name,
                TargetWebsite = website,
                TargetEmail = email,
                TargetKeyword = targetKeyword,
                TargetLocation = targetLocation,
                TargetKeywordsJson = JsonSerializer.Serialize(kwList),
                TargetLocationsJson = JsonSerializer.Serialize(locList),
                PromptTemplate = prompt,
                CheckEngine = "live-serp-rag",
                RepeatsPerRun = 1,
                IsScheduled = isScheduled,
                Status = "Active",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
                CreatedBy = "System",
                UpdatedBy = "System",
                IsActive = true
            };

            await _auditRepository.SaveTaskAsync(entity, ct);

            // New task only (no id supplied by the client) -> notify the Power Automate flow.
            if (string.IsNullOrWhiteSpace(idStr))
            {
                await _webhook.SendAsync(new TaskWebhookPayload
                {
                    TaskId = taskId.ToString(),
                    TaskName = name,
                    Website = website,
                    Keyword = targetKeyword,
                    Location = targetLocation,
                    Prompt = prompt,
                    CheckEngine = entity.CheckEngine,
                    ChecksPerRun = entity.RepeatsPerRun,
                    UserEmail = email,
                    CreatedAt = entity.CreatedAt.ToString("o")
                }, ct);
            }

            return Ok(new { success = true, taskId });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save/edit task in PostgreSQL");
            return StatusCode(500, new { message = ex.Message });
        }
    }

    /// <summary>Task details for webhook emails; falls back to request values if the task row is missing.</summary>
    private async Task<(string Name, string Email, string Engine)> ResolveTaskInfoAsync(
        string? taskId, string fallbackName, string fallbackEmail, CancellationToken ct)
    {
        try
        {
            if (Guid.TryParse(taskId, out var id) && id != Guid.Empty)
            {
                var task = await _auditRepository.GetTaskByIdAsync(id, ct);
                if (task != null)
                {
                    return (
                        string.IsNullOrWhiteSpace(task.TaskName) ? fallbackName : task.TaskName,
                        string.IsNullOrWhiteSpace(task.TargetEmail) ? fallbackEmail : task.TargetEmail,
                        string.IsNullOrWhiteSpace(task.CheckEngine) ? "live-serp-rag" : task.CheckEngine);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load task {TaskId} for webhook; using request values", taskId);
        }

        return (fallbackName, fallbackEmail, "live-serp-rag");
    }

    /// <summary>Plain-text digest of the analysis, printed as-is in the AnalysisCompleted email.</summary>
    private static string BuildAnalysisSummary(SeoAnalysisOutputDto? a)
    {
        if (a == null) return "Analysis completed.";

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(a.TargetAnalysis?.CurrentIntentFit))
            sb.AppendLine($"Intent fit: {a.TargetAnalysis.CurrentIntentFit}");
        if (!string.IsNullOrWhiteSpace(a.TargetAnalysis?.OverallDrawbackSummary))
            sb.AppendLine().AppendLine(a.TargetAnalysis.OverallDrawbackSummary);
        if (a.RankPrediction != null)
            sb.AppendLine().AppendLine($"Rank: #{a.RankPrediction.BaselinePosition} -> projected {a.RankPrediction.ProjectedRange} in {a.RankPrediction.TimelineWeeks} weeks");
        var actions = a.RecommendedModifications?.ActionPlan?.OrderBy(x => x.Priority).Take(3).ToList();
        if (actions is { Count: > 0 })
        {
            sb.AppendLine().AppendLine("Top actions:");
            foreach (var x in actions) sb.AppendLine($"{x.Priority}. {x.Action}");
        }

        var text = sb.ToString().Trim();
        return text.Length > 0 ? text : "Analysis completed.";
    }

    [HttpPost]
    public async Task<IActionResult> SaveRun([FromBody] JsonElement runPayload, CancellationToken ct)
    {
        await Task.CompletedTask;
        return Ok(new { success = true });
    }
}
