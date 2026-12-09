using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using Microsoft.Extensions.Options;
using SeoInsight.Web.Models.Domain;
using SeoInsight.Web.Models.Options;
using SeoInsight.Web.Services.Interfaces;

namespace SeoInsight.Web.Services.Implementations;

/// <summary>Fetches and extracts observable HTML page content without synthesizing page claims.</summary>
public sealed class CompetitorScraperService : ICompetitorScraperService
{
    private const int MaximumRedirects = 5;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptionsMonitor<ScraperOptions> _scraperOptions;
    private readonly ILogger<CompetitorScraperService> _logger;

    public CompetitorScraperService(
        IHttpClientFactory httpClientFactory,
        IOptionsMonitor<ScraperOptions> scraperOptions,
        ILogger<CompetitorScraperService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _scraperOptions = scraperOptions;
        _logger = logger;
    }

    public async Task<CompetitorPage> ScrapeAsync(string url, CancellationToken ct = default)
    {
        var page = new CompetitorPage
        {
            Url = url,
            Domain = GetDomain(url),
            ScrapedAtUtc = DateTime.UtcNow,
            IsSuccess = false
        };

        if (!Uri.TryCreate(url, UriKind.Absolute, out var currentUri) ||
            (currentUri.Scheme != Uri.UriSchemeHttp && currentUri.Scheme != Uri.UriSchemeHttps))
        {
            page.ErrorMessage = "The page URL must be an absolute HTTP or HTTPS URL.";
            return page;
        }

        var options = _scraperOptions.CurrentValue;
        int maximumBytes = Math.Max(1, options.MaxContentLength);
        var client = _httpClientFactory.CreateClient("ScraperClient");

        try
        {
            for (int redirectCount = 0; redirectCount <= MaximumRedirects; redirectCount++)
            {
                if (!await IsPublicHttpDestinationAsync(currentUri, ct))
                {
                    page.ErrorMessage = "The page URL resolves to a non-public network address and cannot be crawled.";
                    return page;
                }

                using var response = await client.GetAsync(currentUri, HttpCompletionOption.ResponseHeadersRead, ct);
                if (IsRedirect(response.StatusCode))
                {
                    if (redirectCount == MaximumRedirects || response.Headers.Location == null)
                    {
                        page.ErrorMessage = "The page returned an invalid or excessive redirect chain.";
                        return page;
                    }

                    currentUri = response.Headers.Location.IsAbsoluteUri
                        ? response.Headers.Location
                        : new Uri(currentUri, response.Headers.Location);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    page.ErrorMessage = $"The page returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).";
                    return page;
                }

                if (response.Content.Headers.ContentLength > maximumBytes)
                {
                    page.ErrorMessage = $"The HTML response exceeded the configured {maximumBytes}-byte limit.";
                    return page;
                }

                byte[] htmlBytes = await ReadLimitedContentAsync(response.Content, maximumBytes, ct);
                string html = DecodeHtml(htmlBytes, response.Content.Headers.ContentType?.CharSet);
                return ExtractPage(html, currentUri, page);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or TaskCanceledException or SocketException or UriFormatException)
        {
            page.ErrorMessage = $"Page fetch failed: {ex.Message}";
            _logger.LogWarning(ex, "Could not fetch page HTML from {Url}.", url);
        }

        return page;
    }

    private static bool IsRedirect(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or
            HttpStatusCode.RedirectMethod or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private static async Task<bool> IsPublicHttpDestinationAsync(Uri uri, CancellationToken ct)
    {
        if ((uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        IPAddress[] addresses;
        if (IPAddress.TryParse(uri.Host, out var address))
        {
            addresses = [address];
        }
        else
        {
            addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, ct);
        }

        return addresses.Length > 0 && addresses.All(IsPublicAddress);
    }

    private static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            return IsPublicAddress(address.MapToIPv4());
        }

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ||
            address.IsIPv6LinkLocal || address.IsIPv6SiteLocal)
        {
            return false;
        }

        byte[] bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] != 0 && bytes[0] != 10 && bytes[0] != 127 && bytes[0] < 224 &&
                   !(bytes[0] == 169 && bytes[1] == 254) &&
                   !(bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) &&
                   !(bytes[0] == 192 && bytes[1] == 168) &&
                   !(bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127);
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6 &&
               (bytes[0] & 0xFE) != 0xFC && (bytes[0] & 0xE0) == 0x20;
    }

    private static async Task<byte[]> ReadLimitedContentAsync(HttpContent content, int maximumBytes, CancellationToken ct)
    {
        await using var input = await content.ReadAsStreamAsync(ct);
        using var output = new MemoryStream();
        byte[] buffer = new byte[8192];
        int bytesRead;
        while ((bytesRead = await input.ReadAsync(buffer, ct)) > 0)
        {
            if (output.Length + bytesRead > maximumBytes)
            {
                throw new InvalidDataException($"The HTML response exceeded the configured {maximumBytes}-byte limit.");
            }
            await output.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
        }
        return output.ToArray();
    }

    private static string DecodeHtml(byte[] bytes, string? charset)
    {
        Encoding encoding = Encoding.UTF8;
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try
            {
                encoding = Encoding.GetEncoding(charset.Trim('"', '\''));
            }
            catch (ArgumentException)
            {
                // Use UTF-8 when the page declares an unsupported charset.
            }
        }
        return encoding.GetString(bytes);
    }

    private static CompetitorPage ExtractPage(string html, Uri finalUri, CompetitorPage page)
    {
        var document = new HtmlDocument();
        document.LoadHtml(html);
        page.Url = finalUri.AbsoluteUri;
        page.Domain = finalUri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? finalUri.Host[4..] : finalUri.Host;
        page.Title = CleanText(document.DocumentNode.SelectSingleNode("//title")?.InnerText ?? string.Empty);
        page.MetaDescription = CleanText(document.DocumentNode.SelectSingleNode("//meta[translate(@name,'ABCDEFGHIJKLMNOPQRSTUVWXYZ','abcdefghijklmnopqrstuvwxyz')='description']")?.GetAttributeValue("content", string.Empty) ?? string.Empty);

        foreach (var heading in document.DocumentNode.SelectNodes("//h1|//h2|//h3")?.ToList() ?? new List<HtmlNode>())
        {
            string text = CleanText(heading.InnerText);
            if (!string.IsNullOrWhiteSpace(text))
            {
                page.Headings.Add(new HeadingNode { Level = heading.Name.ToUpperInvariant(), Text = text });
            }
        }

        ExtractSchemaTypes(document, page);
        var contentNode = document.DocumentNode.SelectSingleNode("//main") ??
                          document.DocumentNode.SelectSingleNode("//article") ??
                          document.DocumentNode.SelectSingleNode("//body") ??
                          document.DocumentNode;
        foreach (var node in contentNode.SelectNodes(".//script|.//style|.//noscript|.//svg|.//iframe|.//nav|.//footer|.//header|.//aside|.//form|.//button")?.ToList() ?? new List<HtmlNode>())
        {
            node.Remove();
        }
        page.CleanedBodyText = CleanText(contentNode.InnerText);
        page.WordCount = page.CleanedBodyText.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        page.IsSuccess = !string.IsNullOrWhiteSpace(page.Title) || page.Headings.Count > 0 || !string.IsNullOrWhiteSpace(page.CleanedBodyText);
        page.ErrorMessage = page.IsSuccess ? null : "The fetched HTML contained no extractable title, headings, or body text.";
        return page;
    }

    private static void ExtractSchemaTypes(HtmlDocument document, CompetitorPage page)
    {
        foreach (var script in document.DocumentNode.SelectNodes("//script[@type='application/ld+json']")?.ToList() ?? new List<HtmlNode>())
        {
            try
            {
                using var json = JsonDocument.Parse(script.InnerText);
                CollectSchemaTypes(json.RootElement, page.SchemaTypes);
            }
            catch (JsonException)
            {
                // Ignore invalid JSON-LD blocks; they are not usable schema evidence.
            }
        }
    }

    private static void CollectSchemaTypes(JsonElement element, List<string> types)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.NameEquals("@type"))
                {
                    if (property.Value.ValueKind == JsonValueKind.String)
                    {
                        types.Add(property.Value.GetString()!);
                    }
                    else if (property.Value.ValueKind == JsonValueKind.Array)
                    {
                        types.AddRange(property.Value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!));
                    }
                }
                else
                {
                    CollectSchemaTypes(property.Value, types);
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
            {
                CollectSchemaTypes(child, types);
            }
        }
    }

    private static string CleanText(string text) =>
        Regex.Replace(WebUtility.HtmlDecode(text), @"\s+", " ").Trim();

    private static string GetDomain(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        }
        return url;
    }
}
