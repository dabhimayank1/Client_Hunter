using System.Text.Json;
using System.Text.RegularExpressions;
using System.Net;

namespace AiClientHunter.Api.Services;

public record EnrichedContact(
    string Name,
    string? City,
    string? Phone,
    string? Website,
    string? Email,
    string? Address,
    bool Enriched
);

public class ContactEnrichmentService(HttpClient http, ILogger<ContactEnrichmentService> log)
{
    private static readonly HashSet<string> DirectoryDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "justdial.com", "practo.com", "indiamart.com", "sulekha.com", "facebook.com",
        "instagram.com", "linkedin.com", "yellowpages.in", "tradeindia.com", "youtube.com",
        "twitter.com", "x.com", "wikipedia.org", "mapquest.com", "tripadvisor.com"
    };

    public async Task<IReadOnlyDictionary<string, EnrichedContact>> EnrichBatchAsync(
        IEnumerable<(string Name, string? City)> items,
        CancellationToken ct)
    {
        var results = new Dictionary<string, EnrichedContact>(StringComparer.OrdinalIgnoreCase);
        var itemList = items
            .Where(x => !string.IsNullOrWhiteSpace(x.Name))
            .DistinctBy(x => x.Name.Trim())
            .Take(15) // Process top candidates
            .ToList();

        if (itemList.Count == 0) return results;

        log.LogInformation("Enriching {Count} businesses via pure C# search lookup...", itemList.Count);

        foreach (var item in itemList)
        {
            if (ct.IsCancellationRequested) break;

            try
            {
                var enriched = await EnrichSingleAsync(item.Name.Trim(), item.City?.Trim(), ct);
                results[item.Name.Trim()] = enriched;
            }
            catch (Exception ex)
            {
                log.LogDebug(ex, "Failed lookup for {Name}", item.Name);
                results[item.Name.Trim()] = new EnrichedContact(item.Name, item.City, null, null, null, null, false);
            }
        }

        return results;
    }

    private async Task<EnrichedContact> EnrichSingleAsync(string name, string? city, CancellationToken ct)
    {
        var query = string.IsNullOrWhiteSpace(city) ? $"{name} phone contact" : $"{name} {city} phone contact";
        var url = $"https://www.bing.com/search?q={Uri.EscapeDataString(query)}";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36");
        req.Headers.Add("Accept-Language", "en-US,en;q=0.9");

        using var res = await http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            return new EnrichedContact(name, city, null, null, null, null, false);
        }

        var html = await res.Content.ReadAsStringAsync(ct);

        // Extract phone number: Indian mobile/landline regex
        string? phone = null;
        var phoneMatch = Regex.Match(html, @"(?:\+?91[\s-]?)?[6-9]\d{9}|0\d{2,4}[\s-]?\d{6,8}");
        if (phoneMatch.Success)
        {
            phone = Normalizer.Phone(phoneMatch.Value);
        }

        // Extract email
        string? email = null;
        var emailMatch = Regex.Match(html, @"[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}");
        if (emailMatch.Success && !emailMatch.Value.EndsWith(".png") && !emailMatch.Value.EndsWith(".jpg") && !emailMatch.Value.Contains("bing.com"))
        {
            email = Normalizer.Email(emailMatch.Value);
        }

        // Extract official website (first non-aggregator destination)
        string? website = null;
        var linkMatches = Regex.Matches(html, @"<li class=""b_algo""[^>]*>[\s\S]*?<h2><a[^>]*href=""([^""]+)""", RegexOptions.IgnoreCase);
        foreach (Match m in linkMatches)
        {
            var rawLink = m.Groups[1].Value;
            var decoded = DecodeBingUrl(rawLink) ?? rawLink;
            if (decoded.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                var domain = Normalizer.Domain(decoded);
                if (domain != null && !DirectoryDomains.Contains(domain) && !domain.Contains("bing.com"))
                {
                    website = decoded;
                    break;
                }
            }
        }

        string? address = !string.IsNullOrWhiteSpace(city) ? $"{city}, India" : null;
        bool isEnriched = phone != null || website != null || email != null;

        return new EnrichedContact(name, city, phone, website, email, address, isEnriched);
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
}
