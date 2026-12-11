using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using SeoInsight.Web.Infrastructure.Data;
using SeoInsight.Web.Models.Database;
using SeoInsight.Web.Models.Dtos;
using SeoInsight.Web.Models.Options;
using SeoInsight.Web.Middleware;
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
    public void TestBuildPrompt_RequiresQuerySerpAlignmentAndEvidenceBasedForecasts()
    {
        var prompt = RagAnalysisService.BuildPrompt(new RagInputDto
        {
            Keyword = "hrml in hyderabad, india",
            TargetWebsite = "keka.com",
            TopCompetitors =
            [
                new RagCompetitorItemDto
                {
                    Position = 1,
                    Domain = "w3schools.com",
                    Title = "HTML Tutorial",
                    Snippet = "HTML is the standard markup language for Web pages."
                }
            ]
        });

        Assert.Contains("Do not silently correct or rewrite the query", prompt);
        Assert.Contains("Use Gemini URL Context to retrieve the supplied target and relevant competitor pages", prompt);
        Assert.Contains("Retrieve the target URL and up to three supplied competitor URLs listed below with Gemini URL Context", prompt);
        Assert.Contains("the exact recommended change to the target", prompt);
        Assert.Contains("Compare this target only with supplied competitors whose listings are relevant to the exact query", prompt);
        Assert.Contains("currentIntentFit\": \"Poor | Moderate | High", prompt);
        Assert.Contains("broad positions 41-50 directional range", prompt);
        Assert.DoesNotContain("confidenceScore\": <dynamic decimal between 0.50 and 0.95", prompt);
    }

    [Fact]
    public async Task TestRunCompetitiveAnalysisAsync_WhenApiKeyMissing_ThrowsInsteadOfReturningFallback()
    {
        var options = new Mock<IOptionsMonitor<GoogleGeminiOptions>>();
        options.SetupGet(item => item.CurrentValue).Returns(new GoogleGeminiOptions());
        var service = new RagAnalysisService(
            Mock.Of<IHttpClientFactory>(),
            options.Object,
            Mock.Of<ILogger<RagAnalysisService>>());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RunCompetitiveAnalysisAsync(new RagInputDto { Keyword = "tableau migration" }));

        Assert.Contains("Google Gemini API key is not configured", exception.Message);
    }

    [Fact]
    public async Task TestRunCompetitiveAnalysisAsync_WhenGeminiReturns503_ThrowsInsteadOfReturningFallback()
    {
        const string errorBody = "Gemini service temporarily unavailable";
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent(errorBody, Encoding.UTF8, "application/json")
        }));
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(item => item.CreateClient("GoogleGeminiClient")).Returns(new HttpClient(handler));
        var options = new Mock<IOptionsMonitor<GoogleGeminiOptions>>();
        options.SetupGet(item => item.CurrentValue).Returns(new GoogleGeminiOptions { ApiKey = "test-key" });
        var service = new RagAnalysisService(factory.Object, options.Object, Mock.Of<ILogger<RagAnalysisService>>());

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.RunCompetitiveAnalysisAsync(new RagInputDto { Keyword = "tableau migration" }));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, exception.StatusCode);
        Assert.Contains(errorBody, exception.Message);
    }

    [Fact]
    public async Task TestRunCompetitiveAnalysisAsync_WhenTargetPageChunksAreMissing_UsesGeminiUrlContextWithoutInventingCrawlGap()
    {
        var generatedResult = new SeoAnalysisOutputDto
        {
            TargetAnalysis = new TargetAnalysisDto { TargetUrl = "https://sparity.com", CurrentIntentFit = "Moderate", OverallDrawbackSummary = "Gemini analysis based on supplied SERP evidence." },
            GapAnalysis = new GapAnalysisDto { CompetitorAdvantages = ["SERP observation from the generated analysis."] },
            CompetitorDeepDive = [new CompetitorDeepDiveDto { CompetitorName = "Example", WhyTheyAreAhead = "Observed listing at rank one." }],
            RecommendedModifications = new RecommendedModificationsDto
            {
                TitleTag = new TagRecommendationDto { Recommended = "Tableau Migration | Sparity" },
                MetaDescription = new TagRecommendationDto { Recommended = "Migrate with verified expertise." },
                H1 = "Migration guide",
                StructuralChanges = [new StructuralChangeDto { Section = "Migration process" }]
            },
            RankPrediction = new RankPredictionDto
            {
                BaselinePosition = "6",
                ProjectedPosition = 5,
                ProjectedRange = "Position 5",
                TimelineWeeks = "4-6 weeks",
                ConfidenceScore = 0.2
            }
        };
        string generatedJson = JsonSerializer.Serialize(generatedResult);
        string apiResponse = JsonSerializer.Serialize(new
        {
            steps = new[]
            {
                new
                {
                    type = "model_output",
                    content = new[] { new { type = "text", text = generatedJson } }
                }
            }
        });
        HttpRequestMessage? capturedRequest = null;
        string? capturedPayload = null;
        var handler = new StubHttpMessageHandler(async (request, cancellationToken) =>
        {
            capturedRequest = request;
            capturedPayload = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(apiResponse, Encoding.UTF8, "application/json")
            };
        });
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(item => item.CreateClient("GoogleGeminiClient")).Returns(new HttpClient(handler));
        var options = new Mock<IOptionsMonitor<GoogleGeminiOptions>>();
        options.SetupGet(item => item.CurrentValue).Returns(new GoogleGeminiOptions { ApiKey = "test-key" });
        var service = new RagAnalysisService(factory.Object, options.Object, Mock.Of<ILogger<RagAnalysisService>>());
        const string targetArticleUrl = "https://www.sparity.com/blogs/tableau-to-power-bi-migration-guide/";

        var result = await service.RunCompetitiveAnalysisAsync(new RagInputDto
        {
            Keyword = "tableau migration",
            Location = "India",
            TargetWebsite = "sparity.com",
            TargetPageUrl = targetArticleUrl,
            OwnRankPosition = 6,
            TopCompetitors =
            [
                new RagCompetitorItemDto { Position = 1, Domain = "guide.example", Url = "https://guide.example/tableau", Title = "Tableau Migration Guide", Snippet = "Migration guide." },
                new RagCompetitorItemDto { Position = 2, Domain = "guide2.example", Url = "https://guide2.example/tableau", Title = "Migration Overview", Snippet = "Migration overview." },
                new RagCompetitorItemDto { Position = 3, Domain = "guide3.example", Url = "https://guide3.example/tableau", Title = "Migration Steps", Snippet = "Migration steps." },
                new RagCompetitorItemDto { Position = 4, Domain = "guide4.example", Url = "https://guide4.example/tableau", Title = "Migration Tools", Snippet = "Migration tools." },
                new RagCompetitorItemDto { Position = 6, Domain = "www.sparity.com", Url = targetArticleUrl, Title = "Tableau Migration", IsTargetSite = true }
            ]
        });

        Assert.Equal(targetArticleUrl, result.TargetAnalysis!.TargetUrl);
        Assert.Equal("tableau migration", result.TargetAnalysis.TargetKeyword);
        Assert.Equal("Moderate", result.TargetAnalysis.CurrentIntentFit);
        Assert.Equal("Gemini analysis based on supplied SERP evidence.", result.TargetAnalysis.OverallDrawbackSummary);
        Assert.DoesNotContain(result.TargetAnalysis.InsufficientEvidence, item => item.Contains("Target-page excerpts were not available", StringComparison.Ordinal));
        Assert.Equal("SERP observation from the generated analysis.", Assert.Single(result.GapAnalysis!.CompetitorAdvantages));
        Assert.Equal("Tableau Migration | Sparity", result.RecommendedModifications!.TitleTag!.Recommended);
        Assert.Equal("6", result.RankPrediction!.BaselinePosition);
        Assert.NotNull(capturedRequest);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/interactions", capturedRequest.RequestUri!.ToString());
        Assert.Equal("test-key", capturedRequest.Headers.GetValues("x-goog-api-key").Single());
        using var requestJson = JsonDocument.Parse(capturedPayload!);
        Assert.Equal(1, requestJson.RootElement.GetProperty("tools").GetArrayLength());
        Assert.Equal("url_context", requestJson.RootElement.GetProperty("tools")[0].GetProperty("type").GetString());
        string inputPrompt = requestJson.RootElement.GetProperty("input").GetString()!;
        Assert.Contains(targetArticleUrl, inputPrompt);
        Assert.Contains("retrieve with Gemini URL Context", inputPrompt);
        Assert.Contains("https://guide.example/tableau", inputPrompt);
        Assert.Contains("https://guide3.example/tableau", inputPrompt);
        Assert.DoesNotContain("https://guide4.example/tableau", inputPrompt);
    }

    [Fact]
    public void TestBuildPrompt_ExcludesOwnChunksFromTheWrongPagePath()
    {
        var prompt = RagAnalysisService.BuildPrompt(new RagInputDto
        {
            Keyword = "tableau to power bi migration",
            TargetWebsite = "sparity.com",
            TargetPageUrl = "https://www.sparity.com/blogs/tableau-to-power-bi-migration-guide/",
            TopCompetitors =
            [
                new RagCompetitorItemDto { Position = 1, Domain = "example.com", Url = "https://example.com/tableau-guide", Title = "Tableau to Power BI Migration", Snippet = "Migration guide." },
                new RagCompetitorItemDto { Position = 7, Domain = "sparity.com", Url = "https://www.sparity.com/blogs/tableau-to-power-bi-migration-guide/", Title = "Tableau Migration", IsTargetSite = true }
            ],
            IngestedChunks =
            [
                new RagChunkDto { Source = "own", Url = "https://www.sparity.com/", Text = "Homepage content that is not from the target article." }
            ]
        });

        Assert.Contains("No application-scraped competitor excerpts are supplied; retrieve the competitor URLs below with Gemini URL Context", prompt);
        Assert.Contains("https://example.com", prompt);
        Assert.DoesNotContain("Homepage content that is not from the target article", prompt);
    }

    [Fact]
    public async Task CompetitorScraperService_ScrapeAsync_ExtractsObservedHtmlAndSchema()
    {
        const string html = """
            <html><head><title>Tableau migration guide</title><meta name="description" content="Observed meta description">
            <script type="application/ld+json">{"@type":"Article","headline":"Guide"}</script></head>
            <body><nav>Navigation text</nav><main><h1>Migration guide</h1><p>Verified body text.</p><script>hidden script text</script></main></body></html>
            """;
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html, Encoding.UTF8, "text/html")
        }));
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(item => item.CreateClient("ScraperClient")).Returns(new HttpClient(handler));
        var options = new Mock<IOptionsMonitor<ScraperOptions>>();
        options.SetupGet(item => item.CurrentValue).Returns(new ScraperOptions());
        var scraper = new CompetitorScraperService(factory.Object, options.Object, Mock.Of<ILogger<CompetitorScraperService>>());

        var page = await scraper.ScrapeAsync("https://93.184.216.34/tableau-guide");

        Assert.True(page.IsSuccess);
        Assert.Equal("Tableau migration guide", page.Title);
        Assert.Equal("Observed meta description", page.MetaDescription);
        Assert.Contains(page.Headings, heading => heading.Level == "H1" && heading.Text == "Migration guide");
        Assert.Contains("Verified body text", page.CleanedBodyText);
        Assert.DoesNotContain("hidden script text", page.CleanedBodyText);
        Assert.Contains("Article", page.SchemaTypes);
    }

    [Fact]
    public async Task CompetitorScraperService_ScrapeAsync_AcceptsHtmlLargerThanPreviousLimit()
    {
        string html = $"<html><head><title>Large guide</title></head><body><main><h1>Migration guide</h1><p>{new string('x', 600_000)}</p></main></body></html>";
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html, Encoding.UTF8, "text/html")
        }));
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(item => item.CreateClient("ScraperClient")).Returns(new HttpClient(handler));
        var options = new Mock<IOptionsMonitor<ScraperOptions>>();
        options.SetupGet(item => item.CurrentValue).Returns(new ScraperOptions());
        var scraper = new CompetitorScraperService(factory.Object, options.Object, Mock.Of<ILogger<CompetitorScraperService>>());

        var page = await scraper.ScrapeAsync("https://93.184.216.34/large-guide");

        Assert.True(page.IsSuccess, page.ErrorMessage);
        Assert.Equal("Large guide", page.Title);
        Assert.Contains("Migration guide", page.CleanedBodyText);
    }

    [Fact]
    public async Task CompetitorScraperService_ScrapeAsync_RejectsLoopbackDestination()
    {
        int requestCount = 0;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            requestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(item => item.CreateClient("ScraperClient")).Returns(new HttpClient(handler));
        var options = new Mock<IOptionsMonitor<ScraperOptions>>();
        options.SetupGet(item => item.CurrentValue).Returns(new ScraperOptions());
        var scraper = new CompetitorScraperService(factory.Object, options.Object, Mock.Of<ILogger<CompetitorScraperService>>());

        var page = await scraper.ScrapeAsync("http://127.0.0.1/admin");

        Assert.False(page.IsSuccess);
        Assert.Contains("non-public network address", page.ErrorMessage);
        Assert.Equal(0, requestCount);
    }

    [Fact]
    public async Task GlobalExceptionMiddleware_WhenUpstreamReturns429_RespondsWithRateLimitError()
    {
        var middleware = new GlobalExceptionMiddleware(
            _ => throw new HttpRequestException("Gemini quota exceeded", null, HttpStatusCode.TooManyRequests),
            Mock.Of<ILogger<GlobalExceptionMiddleware>>());
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.Path = "/Dashboard/StartAnalyzing";
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal((int)HttpStatusCode.TooManyRequests, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        using var responseJson = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("External Service Rate Limit Exceeded", responseJson.RootElement.GetProperty("title").GetString());
        Assert.Equal((int)HttpStatusCode.TooManyRequests, responseJson.RootElement.GetProperty("status").GetInt32());
        Assert.Contains("quota or rate limit", responseJson.RootElement.GetProperty("message").GetString());
        Assert.DoesNotContain(" at ", responseJson.RootElement.GetProperty("detail").GetString());
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            sendAsync(request, cancellationToken);
    }
}
