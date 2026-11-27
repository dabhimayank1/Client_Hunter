using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AiClientHunter.Api.Services;

namespace AiClientHunter.Api.Sources;

public class GoogleWebSearchAdapter(HttpClient http, ILogger<GoogleWebSearchAdapter> log) : ISourceAdapter
{
    public string Name => "google";

    private static readonly HashSet<string> DirectoryDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "justdial.com", "practo.com", "indiamart.com", "sulekha.com", "facebook.com",
        "instagram.com", "linkedin.com", "yellowpages.in", "tradeindia.com", "youtube.com",
        "twitter.com", "x.com", "wikipedia.org", "mapquest.com", "tripadvisor.com"
    };

    public async Task<IReadOnlyList<RawRecord>> FetchAsync(SearchRequest req, CancellationToken ct)
    {
        log.LogInformation("Starting pure C# Web search for {Category} in {City}...", req.Category, req.City);

        var records = new List<RawRecord>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fetchLimit = Math.Clamp(req.Limit * 3, 30, 90);

        // 1. Primary engine: OpenStreetMap Nominatim Local Search (pure C# HTTP)
        var searchItems = await FetchNominatimAsync(req.City, req.Category, fetchLimit, ct);

        // 2. Secondary engine: Bing Search Index
        if (searchItems.Count < req.Limit)
        {
            var bingItems = await FetchBingAsync(req.City, req.Category, ct);
            searchItems.AddRange(bingItems);
        }

        // 3. Fallback engine: DuckDuckGo Search Index
        if (searchItems.Count < req.Limit)
        {
            var ddgItems = await FetchDuckDuckGoAsync(req.City, req.Category, ct);
            searchItems.AddRange(ddgItems);
        }

        foreach (var item in searchItems)
        {
            if (records.Count >= fetchLimit) break;

            if (IsAggregatorListing(item.Title, item.DestinationUrl)) continue;

            var cleanName = CleanBusinessName(item.Title, req.City, req.Category);
            if (string.IsNullOrWhiteSpace(cleanName)) continue;

            if (seenNames.Contains(cleanName)) continue;
            seenNames.Add(cleanName);

            var rawPhone = item.Phone ?? ExtractPhone(item.Snippet) ?? ExtractPhone(item.Title);
            var phone = Normalizer.Phone(rawPhone);

            var rawEmail = item.Email ?? ExtractEmail(item.Snippet);
            var email = Normalizer.Email(rawEmail);

            string? officialWebsite = null;
            if (!string.IsNullOrWhiteSpace(item.DestinationUrl))
            {
                var domain = Normalizer.Domain(item.DestinationUrl);
                if (domain != null && !IsDirectoryDomain(domain))
                {
                    officialWebsite = item.DestinationUrl;
                }
            }

            var record = new RawRecord(
                SourceName: "google",
                SourceId: $"web/{Guid.NewGuid():N}",
                SourceUrl: item.DestinationUrl ?? "https://www.google.com",
                Name: cleanName,
                Category: req.Category,
                City: req.City,
                Phone: phone,
                Website: officialWebsite,
                RawJson: JsonSerializer.Serialize(new
                {
                    title = item.Title,
                    snippet = item.Snippet,
                    address = item.Address,
                    url = item.DestinationUrl,
                    city = req.City,
                    category = req.Category
                }),
                RetrievedAt: DateTime.UtcNow,
                Email: email
            );

            records.Add(record);
        }

        log.LogInformation("Pure C# Web search extracted {Count} local businesses for {Category} in {City}.", records.Count, req.Category, req.City);
        return records;
    }

    private async Task<List<SearchItem>> FetchNominatimAsync(string city, string category, int limit, CancellationToken ct)
    {
        var items = new List<SearchItem>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var queries = new List<string> { $"{category} in {city}" };
        var lowerCat = category.ToLowerInvariant();
        if (lowerCat.Contains("dent")) queries.Add($"dentist in {city}");
        else if (lowerCat.Contains("clinic") || lowerCat.Contains("doctor")) queries.Add($"hospital in {city}");
        else if (lowerCat.Contains("interior")) queries.Add($"architect in {city}");
        else if (lowerCat.Contains("restaurant")) queries.Add($"cafe in {city}");
        else if (lowerCat.Contains("salon")) queries.Add($"beauty in {city}");
        else if (lowerCat.Contains("gym")) queries.Add($"fitness in {city}");

        foreach (var q in queries)
        {
            if (items.Count >= limit) break;
            try
            {
                var url = $"https://nominatim.openstreetmap.org/search?q={Uri.EscapeDataString(q)}&format=json&addressdetails=1&extratags=1&limit={Math.Max(limit, 20)}";

                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Add("User-Agent", "AiClientHunterApp/1.0 (dev@aiclienthunter.local)");
                req.Headers.Add("Accept", "application/json");

                using var res = await http.SendAsync(req, ct);
                if (!res.IsSuccessStatusCode) continue;

                var json = await res.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);

                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in doc.RootElement.EnumerateArray())
                    {
                        string name = "";
                        if (el.TryGetProperty("name", out var nameProp) && !string.IsNullOrWhiteSpace(nameProp.GetString()))
                        {
                            name = nameProp.GetString()!;
                        }

                        string display = el.TryGetProperty("display_name", out var dProp) ? dProp.GetString() ?? "" : "";
                        if (string.IsNullOrWhiteSpace(name))
                        {
                            var parts = display.Split(',');
                            name = parts.Length > 0 ? parts[0].Trim() : "";
                        }

                        if (string.IsNullOrWhiteSpace(name) || name.Length < 3) continue;
                        if (name.Contains("road", StringComparison.OrdinalIgnoreCase) || 
                            name.Contains("highway", StringComparison.OrdinalIgnoreCase) || 
                            name.Contains("expressway", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("bypass", StringComparison.OrdinalIgnoreCase)) continue;
                        if (seenNames.Contains(name)) continue;
                        seenNames.Add(name);

                        string? website = null;
                        string? phone = null;
                        string? email = null;

                        if (el.TryGetProperty("extratags", out var extras) && extras.ValueKind == JsonValueKind.Object)
                        {
                            if (extras.TryGetProperty("website", out var w)) website = w.GetString();
                            if (extras.TryGetProperty("contact:website", out var cw)) website ??= cw.GetString();
                            if (extras.TryGetProperty("phone", out var p)) phone = p.GetString();
                            if (extras.TryGetProperty("contact:phone", out var cp)) phone ??= cp.GetString();
                            if (extras.TryGetProperty("contact:mobile", out var cm)) phone ??= cm.GetString();
                            if (extras.TryGetProperty("email", out var e)) email = e.GetString();
                            if (extras.TryGetProperty("contact:email", out var ce)) email ??= ce.GetString();
                        }

                        items.Add(new SearchItem(name, display, website, phone, email, Address: display));
                    }
                }
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Nominatim local search failed for query: {Query}", q);
            }
        }

        return items;
    }

    private async Task<List<SearchItem>> FetchBingAsync(string city, string category, CancellationToken ct)
    {
        var items = new List<SearchItem>();
        try
        {
            var query = $"{category} in {city} phone contact";
            var url = $"https://www.bing.com/search?q={Uri.EscapeDataString(query)}";

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36");
            req.Headers.Add("Accept-Language", "en-US,en;q=0.9");

            using var res = await http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) return items;

            var html = await res.Content.ReadAsStringAsync(ct);
            var regex = new Regex(@"<li class=""b_algo""[^>]*>[\s\S]*?<h2><a[^>]*href=""([^""]+)""[^>]*>([\s\S]*?)<\/a><\/h2>(?:[\s\S]*?<div class=""b_caption""><p[^>]*>([\s\S]*?)<\/p>)?", RegexOptions.IgnoreCase);
            var matches = regex.Matches(html);

            foreach (Match m in matches)
            {
                var clickUrl = m.Groups[1].Value;
                var rawTitle = m.Groups[2].Value;
                var rawSnippet = m.Groups[3].Success ? m.Groups[3].Value : "";

                var cleanTitle = StripHtml(rawTitle);
                var cleanSnippet = StripHtml(rawSnippet);

                if (!cleanTitle.Contains(city, StringComparison.OrdinalIgnoreCase) &&
                    !cleanSnippet.Contains(city, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? destUrl = DecodeBingUrl(clickUrl);

                if (!string.IsNullOrWhiteSpace(cleanTitle))
                {
                    items.Add(new SearchItem(cleanTitle, cleanSnippet, destUrl));
                }
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Bing web search attempt failed.");
        }

        return items;
    }

    private async Task<List<SearchItem>> FetchDuckDuckGoAsync(string city, string category, CancellationToken ct)
    {
        var items = new List<SearchItem>();
        var query = $"{category} {city} contact phone";

        try
        {
            var url = $"https://html.duckduckgo.com/html/?q={Uri.EscapeDataString(query)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36");

            using var res = await http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) return items;

            var html = await res.Content.ReadAsStringAsync(ct);
            var regex = new Regex(@"<a class=""result__snippet[^""]*""[^>]*href=""([^""]+)""[^>]*>([\s\S]*?)<\/a>", RegexOptions.IgnoreCase);
            var matches = regex.Matches(html);

            foreach (Match m in matches)
            {
                var snippet = StripHtml(m.Groups[2].Value);
                items.Add(new SearchItem(category, snippet, null));
            }
        }
        catch { }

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

        return clickUrl.Contains("bing.com") ? null : clickUrl;
    }

    private static string StripHtml(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        return Regex.Replace(input, @"<[^>]+>|&nbsp;|&amp;|&quot;|&#39;", " ").Trim();
    }

    private static string CleanBusinessName(string rawTitle, string city, string category)
    {
        if (string.IsNullOrWhiteSpace(rawTitle)) return "";
        var name = rawTitle.Split(new[] { " - ", " | ", " – ", " — ", " : ", " :: " }, StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        name = Regex.Replace(name, @"^(Top|Best|List of|10 Best|5 Best)\s+", "", RegexOptions.IgnoreCase);
        name = Regex.Replace(name, $@"\s+in\s+{Regex.Escape(city)}.*$", "", RegexOptions.IgnoreCase);
        name = Regex.Replace(name, $@"\s+{Regex.Escape(city)}.*$", "", RegexOptions.IgnoreCase);
        return name.Trim();
    }

    private static bool IsAggregatorListing(string title, string? url)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            var domain = Normalizer.Domain(url);
            if (domain != null && DirectoryDomains.Contains(domain)) return true;
        }

        var t = title.ToLowerInvariant();
        return t.Contains("top 10") || t.Contains("top 5") || t.Contains("best ") || t.Contains("list of") ||
               t.Contains("directory") || t.Contains("yellow pages") || t.Contains("justdial");
    }

    private static bool IsDirectoryDomain(string domain)
    {
        return DirectoryDomains.Contains(domain);
    }

    private static string? ExtractPhone(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Regex.Match(text, @"(?:\+?91[\s-]?)?[6-9]\d{9}|0\d{2,4}[\s-]?\d{6,8}");
        return m.Success ? m.Value : null;
    }

    private static string? ExtractEmail(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Regex.Match(text, @"[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}");
        return m.Success && !m.Value.EndsWith(".png") && !m.Value.EndsWith(".jpg") ? m.Value : null;
    }

    private record SearchItem(string Title, string Snippet, string? DestinationUrl, string? Phone = null, string? Email = null, string? Address = null);
}
