using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using SeoInsight.Web.Infrastructure.Data;
using SeoInsight.Web.Models.Database;
using SeoInsight.Web.Models.Dtos;
using SeoInsight.Web.Models.Options;
using SeoInsight.Web.Repositories.Interfaces;
using SeoInsight.Web.Services.Implementations;
using Xunit;

namespace SeoInsight.Tests;

public class UnitTest1
{
    [Fact]
    public void TestFlexiblePositionStringConverter_With50Plus_Returns50Plus()
    {
        var json = @"{ ""baselinePosition"": ""50+"", ""projectedPosition"": 4.5, ""confidenceScore"": 0.85 }";
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var result = JsonSerializer.Deserialize<RankPredictionDto>(json, options);

        Assert.NotNull(result);
        Assert.Equal("50+", result.BaselinePosition);
        Assert.Equal(4.5, result.ProjectedPosition);
    }

    [Fact]
    public void TestFlexiblePositionStringConverter_WithAbove50_Returns50Plus()
    {
        var json = @"{ ""baselinePosition"": ""Above 50"", ""projectedPosition"": 4.5, ""confidenceScore"": 0.85 }";
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var result = JsonSerializer.Deserialize<RankPredictionDto>(json, options);

        Assert.NotNull(result);
        Assert.Equal("50+", result.BaselinePosition);
    }

    [Fact]
    public void TestFlexiblePositionStringConverter_WithNumericRank_PreservesRank()
    {
        var json = @"{ ""baselinePosition"": 14.5, ""projectedPosition"": 4.0, ""confidenceScore"": 0.90 }";
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var result = JsonSerializer.Deserialize<RankPredictionDto>(json, options);

        Assert.NotNull(result);
        Assert.Equal("14.5", result.BaselinePosition);
    }

    [Fact]
    public void TestBuildPrompt_WhenUnrankedIn5Loops_Sets50Plus()
    {
        var input = new RagInputDto
        {
            Keyword = "cloud erp",
            Location = "US",
            TargetWebsite = "mycompany.com",
            OwnRankPosition = null,
            TopCompetitors = new List<RagCompetitorItemDto>
            {
                new() { Position = 1, Domain = "competitor.com", Url = "https://competitor.com" }
            }
        };

        var prompt = RagAnalysisService.BuildPrompt(input);

        Assert.Contains("50+", prompt);
        Assert.Contains("\"currentPosition\": \"50+\"", prompt);
        Assert.Contains("\"baselinePosition\": \"50+\"", prompt);
    }

    [Fact]
    public async Task TestMethodAuditLogger_RecordsSequentialStepsAndAccuracyMetrics()
    {
        var saved = new List<MethodAuditLogEntity>();
        var repoMock = new Mock<ISeoAuditRepository>();
        repoMock
            .Setup(r => r.SaveMethodAuditLogAsync(It.IsAny<MethodAuditLogEntity>(), It.IsAny<CancellationToken>()))
            .Callback<MethodAuditLogEntity, CancellationToken>((e, _) => saved.Add(e))
            .Returns(Task.CompletedTask);

        var loggerMock = new Mock<ILogger<MethodAuditLogger>>();
        var auditLogger = new MethodAuditLogger(repoMock.Object, loggerMock.Object);

        var trace = auditLogger.StartTrace("DashboardController", "StartAnalyzing", "corr-123");
        await auditLogger.LogStepAsync(trace, "ValidatePayload", "Success", "Valid payload", new { count = 5 });
        await auditLogger.LogActiveStepAsync("GeminiApiCall", "Warning", "Used fallback", new { usedFallback = true });
        await auditLogger.LogStepAsync(trace, "PersistGapAnalysis", "Failed", "DB failed", exception: new InvalidOperationException("boom"));

        Assert.Equal(3, saved.Count);
        Assert.Equal(1, saved[0].StepOrder);
        Assert.Equal(2, saved[1].StepOrder);
        Assert.Equal(3, saved[2].StepOrder);
        Assert.All(saved, s => Assert.Equal(trace.TraceId, s.TraceId));
        Assert.Equal("Information", saved[0].LogLevel);
        Assert.Equal("Warning", saved[1].LogLevel);
        Assert.Equal("Error", saved[2].LogLevel);
        Assert.Contains("\"count\":5", saved[0].AccuracyMetricsJson);
        Assert.Contains("InvalidOperationException: boom", saved[2].ErrorDetails);
    }

    [Fact]
    public async Task TestMethodAuditLogger_SwallowsRepositoryException()
    {
        var repoMock = new Mock<ISeoAuditRepository>();
        repoMock
            .Setup(r => r.SaveMethodAuditLogAsync(It.IsAny<MethodAuditLogEntity>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("DB down"));

        var loggerMock = new Mock<ILogger<MethodAuditLogger>>();
        var auditLogger = new MethodAuditLogger(repoMock.Object, loggerMock.Object);

        var trace = auditLogger.StartTrace("DashboardController", "StartAnalyzing");
        var ex = await Record.ExceptionAsync(() => auditLogger.LogStepAsync(trace, "ValidatePayload", "Success", "msg"));

        Assert.Null(ex);
    }

    [Fact]
    public async Task TestTaskWebhookSendAsync_WhenUrlMissing_LogsWarningAuditStep()
    {
        var saved = new List<MethodAuditLogEntity>();
        var repoMock = new Mock<ISeoAuditRepository>();
        repoMock
            .Setup(r => r.SaveMethodAuditLogAsync(It.IsAny<MethodAuditLogEntity>(), It.IsAny<CancellationToken>()))
            .Callback<MethodAuditLogEntity, CancellationToken>((e, _) => saved.Add(e))
            .Returns(Task.CompletedTask);

        var auditLogger = new MethodAuditLogger(repoMock.Object, new Mock<ILogger<MethodAuditLogger>>().Object);
        var httpFactory = new Mock<IHttpClientFactory>();
        var options = Options.Create(new TaskWebhookOptions { Url = "" });
        var svc = new TaskWebhookService(httpFactory.Object, options, new Mock<ILogger<TaskWebhookService>>().Object, auditLogger);

        var runId = Guid.NewGuid();
        await svc.SendAsync(new AnalysisCompletedWebhookPayload
        {
            RunId = runId.ToString(),
            TaskName = "seo-task",
            Website = "example.com",
            Success = true
        });

        Assert.Single(saved);
        Assert.Equal("TaskWebhookService", saved[0].ControllerName);
        Assert.Equal("SendAsync", saved[0].MethodName);
        Assert.Equal("CheckWebhookConfig", saved[0].StepName);
        Assert.Equal("Warning", saved[0].StepStatus);
        Assert.Equal(runId, saved[0].RunId);
    }

    [Fact]
    public async Task TestTaskWebhookSendAsync_WhenUrlConfigured_LogsDeliveryAndMasksQuerySecret()
    {
        var saved = new List<MethodAuditLogEntity>();
        var allLogged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var repoMock = new Mock<ISeoAuditRepository>();
        repoMock
            .Setup(r => r.SaveMethodAuditLogAsync(It.IsAny<MethodAuditLogEntity>(), It.IsAny<CancellationToken>()))
            .Callback<MethodAuditLogEntity, CancellationToken>((e, _) =>
            {
                lock (saved)
                {
                    saved.Add(e);
                    if (saved.Count >= 4) allLogged.TrySetResult();
                }
            })
            .Returns(Task.CompletedTask);

        var auditLogger = new MethodAuditLogger(repoMock.Object, new Mock<ILogger<MethodAuditLogger>>().Object);
        var handler = new StubHttpMessageHandler(HttpStatusCode.Accepted, "{}");
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient("TaskWebhookClient")).Returns(new HttpClient(handler));

        var options = Options.Create(new TaskWebhookOptions
        {
            Url = "https://prod-01.westus.logic.azure.com/workflows/abc/triggers/manual/paths/invoke?sig=SUPER_SECRET"
        });

        var svc = new TaskWebhookService(httpFactory.Object, options, new Mock<ILogger<TaskWebhookService>>().Object, auditLogger);

        await svc.SendAsync(new TaskWebhookPayload
        {
            TaskId = Guid.NewGuid().ToString(),
            TaskName = "test-task",
            Website = "example.com",
            UserEmail = "user@example.com"
        });

        await allLogged.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(4, saved.Count);
        Assert.Equal(new[] { "CheckWebhookConfig", "SerializePayload", "QueueBackgroundDelivery", "DeliverWebhookHttpPost" },
            saved.Select(s => s.StepName).ToArray());
        Assert.Equal("Success", saved[3].StepStatus);
        Assert.Contains("httpStatusCode", saved[3].AccuracyMetricsJson);
        Assert.DoesNotContain("SUPER_SECRET", saved[0].AccuracyMetricsJson);
        Assert.DoesNotContain("SUPER_SECRET", saved[3].AccuracyMetricsJson);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;
        private readonly string _body;

        public StubHttpMessageHandler(HttpStatusCode statusCode, string body)
        {
            _statusCode = statusCode;
            _body = body;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(_statusCode) { Content = new StringContent(_body) });
    }
}

