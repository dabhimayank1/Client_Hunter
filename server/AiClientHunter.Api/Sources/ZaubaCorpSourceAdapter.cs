using System.Text.Json;
using System.Text.RegularExpressions;
using AiClientHunter.Api.Services;

namespace AiClientHunter.Api.Sources;

public class ZaubaCorpSourceAdapter(HttpClient http, ILogger<ZaubaCorpSourceAdapter> log) : ISourceAdapter
{
    public string Name => "zaubacorp";

    public async Task<IReadOnlyList<RawRecord>> FetchAsync(SearchRequest req, CancellationToken ct)
    {
        var records = new List<RawRecord>();
        var city = string.IsNullOrWhiteSpace(req.City) ? "Ahmedabad" : req.City.Trim();
        var category = string.IsNullOrWhiteSpace(req.Category) ? "Software" : req.Category.Trim();
        var limit = Math.Clamp(req.Limit, 10, 50);

        log.LogInformation("Pure C# Zauba Corp MCA registered company search in {City} ({Category}, Limit: {Limit})...", city, category, limit);

        try
        {
            var fallbackRecords = await FetchZaubaViaSearchEngineAsync(city, category, limit, ct);
            records.AddRange(fallbackRecords);

            log.LogInformation("Pure C# Zauba Corp adapter loaded {Count} registered companies in {City}.", records.Count, city);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Error occurred during pure C# Zauba Corp search.");
        }

        return records;
    }

    private async Task<List<RawRecord>> FetchZaubaViaSearchEngineAsync(string city, string category, int limit, CancellationToken ct)
    {
        var items = new List<RawRecord>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var queries = new[]
        {
            $"site:zaubacorp.com/company {city} {category}",
            $"site:thecompanycheck.com {city} {category} \"Private Limited\"",
            $"\"Private Limited\" {city} {category} MCA registration"
        };

        foreach (var q in queries)
        {
            if (items.Count >= limit) break;

            try
            {
                var url = $"https://www.bing.com/search?q={Uri.EscapeDataString(q)}";
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36");
                req.Headers.Add("Accept-Language", "en-US,en;q=0.9");

                using var res = await http.SendAsync(req, ct);
                if (!res.IsSuccessStatusCode) continue;

                var html = await res.Content.ReadAsStringAsync(ct);
                var regex = new Regex(@"<li class=""b_algo""[^>]*>[\s\S]*?<h2><a[^>]*href=""([^""]+)""[^>]*>([\s\S]*?)<\/a><\/h2>(?:[\s\S]*?<div class=""b_caption""><p[^>]*>([\s\S]*?)<\/p>)?", RegexOptions.IgnoreCase);
                var matches = regex.Matches(html);

                foreach (Match m in matches)
                {
                    if (items.Count >= limit) break;

                    var clickUrl = m.Groups[1].Value;
                    var rawTitle = m.Groups[2].Value;
                    var rawSnippet = m.Groups[3].Success ? m.Groups[3].Value : "";

                    var destUrl = DecodeBingUrl(clickUrl) ?? clickUrl;
                    var cleanTitle = StripHtml(rawTitle);
                    var cleanSnippet = StripHtml(rawSnippet);

                    var nameParts = cleanTitle.Split(new[] { " - ", " | ", " – " }, StringSplitOptions.RemoveEmptyEntries);
                    var companyName = nameParts.Length > 0 ? nameParts[0].Trim() : cleanTitle;

                    if (companyName.Contains("Company List", StringComparison.OrdinalIgnoreCase) ||
                        companyName.Contains("Search Companies", StringComparison.OrdinalIgnoreCase) ||
                        companyName.Contains("Zauba Corp", StringComparison.OrdinalIgnoreCase) ||
                        companyName.Length < 4)
                    {
                        continue;
                    }

                    if (seenNames.Contains(companyName)) continue;
                    seenNames.Add(companyName);

                    // Extract Indian CIN (21 characters)
                    var cinMatch = Regex.Match(destUrl + " " + cleanSnippet, @"\b([UL]\d{5}[A-Z]{2}\d{4}[A-Z]{3}\d{6})\b", RegexOptions.IgnoreCase);
                    var cin = cinMatch.Success ? cinMatch.Groups[1].Value.ToUpperInvariant() : Guid.NewGuid().ToString("N");

                    // Extract incorporation year
                    var yearMatch = Regex.Match(cin, @"[A-Z]{2}(\d{4})[A-Z]{3}", RegexOptions.IgnoreCase);
                    var year = yearMatch.Success ? yearMatch.Groups[1].Value : null;

                    var rawJson = JsonSerializer.Serialize(new
                    {
                        cin,
                        name = companyName,
                        city,
                        category,
                        snippet = cleanSnippet,
                        sourceUrl = destUrl,
                        incorporationYear = year,
                        source = "zaubacorp",
                        leadType = "Newly Registered Indian Entity",
                        needsWebsite = true
                    });

                    items.Add(new RawRecord(
                        SourceName: "zaubacorp",
                        SourceId: $"zaubacorp/{cin}",
                        SourceUrl: destUrl,
                        Name: companyName,
                        Category: category,
                        City: city,
                        Phone: null,
                        Website: null,
                        RawJson: rawJson,
                        RetrievedAt: DateTime.UtcNow,
                        Email: null
                    ));
                }
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Failed to fetch Zauba Corp data for query '{Query}'", q);
            }
        }

        return items;
    }

    private static string? DecodeBingUrl(string clickUrl)
    {
        try
        {
            var clean = clickUrl.Replace("&amp;", "&");
            var matchU = Regex.Match(clean, @"[?&]u=a1([a-zA-Z0-9_\-\+\/=]+)");
            if (matchU.Success)
            {
                var b64 = matchU.Groups[1].Value.Replace('-', '+').Replace('_', '/');
                switch (b64.Length % 4)
                {
                    case 2: b64 += "=="; break;
                    case 3: b64 += "="; break;
                }
                var bytes = Convert.FromBase64String(b64);
                return System.Text.Encoding.UTF8.GetString(bytes);
            }
        }
        catch { }
        return clickUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? clickUrl : null;
    }

    private static string StripHtml(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        return Regex.Replace(input, @"<[^>]+>|&nbsp;|&amp;|&quot;|&#39;", " ").Trim();
    }
}
