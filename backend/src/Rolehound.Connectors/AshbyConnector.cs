using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rolehound.Connectors;

/// <summary>
/// Ashby public job posting API, documented:
/// GET https://api.ashbyhq.com/posting-api/job-board/{board}.
/// The target is the board name (the name in jobs.ashbyhq.com/{board}).
/// Ashby states the work mode, which wins over the text (BR-SCO work mode rules).
/// </summary>
public sealed partial class AshbyConnector(HttpClient http) : IJobConnector, IJobLinkReader, ICompanyLinkReader
{
    public const string BaseUrl = "https://api.ashbyhq.com/posting-api/job-board/";

    private const string Host = "jobs.ashbyhq.com";

    public JobSource Source => JobSource.Ashby;

    public async Task<Snapshot> FetchAsync(string target, KnownPages known, CancellationToken ct)
    {
        var result = new List<CollectedJob>();
        foreach (var posting in await PostingsAsync(target, ct))
        {
            // Only jobs in Brazil (BR-JOB-07): a job counts when any of its places is in Brazil.
            if (posting.TryGetProperty("isListed", out var listed) && listed.ValueKind == JsonValueKind.False)
            {
                continue;
            }

            if (Parse(posting, target) is { } job && InBrazil(posting))
            {
                result.Add(job);
            }
        }

        return new Snapshot(result);
    }

    /// <summary>jobs.ashbyhq.com/{board}[/{id}].</summary>
    public string? CompanyOf(Uri url)
    {
        var board = url.Host == Host ? url.AbsolutePath.Trim('/').Split('/').FirstOrDefault() : null;
        return board is not null && BoardPattern().IsMatch(board) ? board : null;
    }

    public JobLink? Parse(Uri url)
    {
        var match = LinkPath().Match(url.AbsolutePath);
        return url.Host == Host && match.Success ? new JobLink(match.Groups[1].Value, match.Groups[2].Value.ToLowerInvariant()) : null;
    }

    /// <summary>The public API has no call for one job: the board is read and the job picked from it, wherever it is.</summary>
    public async Task<CollectedJob> FetchOneAsync(JobLink link, Uri url, CancellationToken ct)
    {
        var subject = $"Ashby {link.Target}";
        foreach (var posting in await PostingsAsync(link.Target, ct))
        {
            if (string.Equals(posting.String("id"), link.ExternalId, StringComparison.OrdinalIgnoreCase))
            {
                return Parse(posting, link.Target) ?? throw new ConnectorException("source_invalid", $"{subject}: vaga fora do formato esperado.");
            }
        }

        throw new ConnectorException("job_not_found", $"{subject}: a vaga não está mais publicada.");
    }

    private async Task<List<JsonElement>> PostingsAsync(string target, CancellationToken ct)
    {
        var board = Uri.EscapeDataString(target.Trim());
        using var document = await HttpJson.GetAsync(http, new Uri($"{BaseUrl}{board}"), $"Ashby {target}", ct);
        if (!document.RootElement.TryGetProperty("jobs", out var jobs) || jobs.ValueKind != JsonValueKind.Array)
        {
            throw new ConnectorException("source_invalid", $"Ashby {target}: resposta sem a lista de vagas.");
        }

        // Cloned so the elements outlive the document.
        return jobs.EnumerateArray().Select(j => j.Clone()).ToList();
    }

    private static CollectedJob? Parse(JsonElement posting, string target)
    {
        var id = posting.String("id");
        var title = posting.String("title")?.Trim();
        var url = posting.String("jobUrl");
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(title) || string.IsNullOrEmpty(url))
        {
            return null;
        }

        DateTimeOffset? published = DateTimeOffset.TryParse(posting.String("publishedAt"), System.Globalization.CultureInfo.InvariantCulture, out var at) ? at : null;
        var description = posting.String("descriptionPlain") ?? HtmlText.ToPlain(posting.String("descriptionHtml"));
        if (description.Length > HtmlText.MaxLength)
        {
            description = description[..HtmlText.MaxLength];
        }

        return new CollectedJob(id.ToLowerInvariant(), title, target, Place(posting), description.Trim(), url, HttpJson.WorkModeOf(posting.String("workplaceType")), published);
    }

    /// <summary>Every place of the job: the main one first, then the others Ashby lists.</summary>
    private static IEnumerable<JsonElement> Places(JsonElement posting)
    {
        yield return posting;
        if (posting.TryGetProperty("secondaryLocations", out var others) && others.ValueKind == JsonValueKind.Array)
        {
            foreach (var other in others.EnumerateArray())
            {
                yield return other;
            }
        }
    }

    private static JsonElement? Address(JsonElement place) =>
        place.TryGetProperty("address", out var address) && address.ValueKind == JsonValueKind.Object
            && address.TryGetProperty("postalAddress", out var postal) && postal.ValueKind == JsonValueKind.Object
            ? postal
            : null;

    private static bool InBrazil(JsonElement posting) =>
        Places(posting).Any(place => Address(place) is { } postal && postal.String("addressCountry") is { Length: > 0 } country
            ? Brazil.IsCountry(country)
            : Brazil.KeepJob(null, place.String("location")));

    /// <summary>The place in Brazil, read as "City, State, Brasil"; the main place when none names Brazil.</summary>
    private static string Place(JsonElement posting)
    {
        var places = Places(posting).ToList();
        var place = places.FirstOrDefault(p => Address(p) is { } postal && Brazil.IsCountry(postal.String("addressCountry")));
        if (place.ValueKind == JsonValueKind.Object && Address(place) is { } address)
        {
            var parts = new[] { address.String("addressLocality"), address.String("addressRegion") }
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Append("Brasil");
            return string.Join(", ", parts);
        }

        return posting.String("location")?.Trim() ?? string.Empty;
    }

    [GeneratedRegex("^/([A-Za-z0-9_.-]+)/([0-9a-fA-F-]{36})(/application)?/?$")]
    private static partial Regex LinkPath();

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,100}$")]
    private static partial Regex BoardPattern();
}
