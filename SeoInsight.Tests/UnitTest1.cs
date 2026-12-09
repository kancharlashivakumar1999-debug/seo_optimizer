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
        Assert.Contains("Report objective: use this run's target-page and competitor evidence", prompt);
        Assert.Contains("the exact recommended change to the target", prompt);
        Assert.Contains("summarize each supplied competitor's observed rank", prompt);
        Assert.Contains("currentIntentFit\": \"Poor | Moderate | High | Unassessed", prompt);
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
    public async Task TestRunCompetitiveAnalysisAsync_OverridesUnsupportedGeminiClaimsWithoutTargetPageChunks()
    {
        var generatedResult = new SeoAnalysisOutputDto
        {
            TargetAnalysis = new TargetAnalysisDto { TargetUrl = "https://sparity.com", CurrentIntentFit = "Moderate", OverallDrawbackSummary = "The page mentions BIport on Reddit." },
            GapAnalysis = new GapAnalysisDto { CompetitorAdvantages = ["Competitors have more authority and better product pages."] },
            CompetitorDeepDive = [new CompetitorDeepDiveDto { CompetitorName = "Example", WhyTheyAreAhead = "They have better authority." }],
            RecommendedModifications = new RecommendedModificationsDto
            {
                TitleTag = new TagRecommendationDto { Recommended = "Tableau Migration | Sparity" },
                MetaDescription = new TagRecommendationDto { Recommended = "Migrate with BIport." },
                H1 = "Migration guide",
                StructuralChanges = [new StructuralChangeDto { Section = "New tool comparison" }]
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
            candidates = new[] { new { content = new { parts = new[] { new { text = generatedJson } } } } }
        });
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(apiResponse, Encoding.UTF8, "application/json")
        }));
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
                new RagCompetitorItemDto { Position = 6, Domain = "www.sparity.com", Url = targetArticleUrl, Title = "Tableau Migration", IsTargetSite = true }
            ]
        });

        Assert.Equal(targetArticleUrl, result.TargetAnalysis!.TargetUrl);
        Assert.Equal("Unassessed (evidence-only fallback)", result.TargetAnalysis.CurrentIntentFit);
        Assert.Contains("No verified target-page content or crawl diagnostic was provided", result.TargetAnalysis.OverallDrawbackSummary);
        Assert.DoesNotContain("Reddit", result.TargetAnalysis.OverallDrawbackSummary, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Not estimated: target-page evidence is unavailable", result.RankPrediction!.ProjectedRange);
        Assert.Equal("Not estimated until the target page is verified and changes are defined", result.RankPrediction.TimelineWeeks);
        Assert.Equal("Pending verified target-page crawl", result.RecommendedModifications!.TitleTag!.Recommended);
        Assert.Empty(result.RecommendedModifications.StructuralChanges);
        Assert.All(result.GapAnalysis!.CompetitorAdvantages, item => Assert.Contains("SERP observation only", item));
        Assert.DoesNotContain("authority", string.Join(" ", result.GapAnalysis.CompetitorAdvantages), StringComparison.OrdinalIgnoreCase);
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
                new RagCompetitorItemDto { Position = 1, Domain = "example.com", Title = "Tableau to Power BI Migration", Snippet = "Migration guide." },
                new RagCompetitorItemDto { Position = 7, Domain = "sparity.com", Url = "https://www.sparity.com/blogs/tableau-to-power-bi-migration-guide/", Title = "Tableau Migration", IsTargetSite = true }
            ],
            IngestedChunks =
            [
                new RagChunkDto { Source = "own", Url = "https://www.sparity.com/", Text = "Homepage content that is not from the target article." }
            ]
        });

        Assert.Contains("No ingested target page content chunks provided", prompt);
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

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            sendAsync(request, cancellationToken);
    }
}
