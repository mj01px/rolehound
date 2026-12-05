using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Rolehound.Api.Features.Funnel;
using Rolehound.Api.Infrastructure.Persistence;

namespace Rolehound.Api.Features.Collection;

public sealed record DueCollectionResponse(bool Ran, DateTimeOffset Slot, CollectionSummary? Summary);

/// <summary>
/// FR-JOB-05: runs at 09:00, 12:00, 15:00 and 18:00 (America/Sao_Paulo) with
/// catch-up. The scheduler calls POST /tasks/collect-due often; it collects
/// only when the latest slot has no run yet, so a missed slot is caught up on
/// the next call and repeated calls do nothing.
/// </summary>
internal static class CollectionSchedule
{
    public static readonly int[] Hours = [9, 12, 15, 18];

    /// <summary>The most recent slot at or before <paramref name="now"/>, as a UTC instant.</summary>
    public static DateTimeOffset LatestSlot(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, FunnelEndpoints.Zone);
        var day = local.Date;
        var hour = Hours.LastOrDefault(h => h <= local.Hour, -1);
        if (hour < 0)
        {
            day = day.AddDays(-1);
            hour = Hours[^1];
        }

        var slotLocal = day.AddHours(hour);
        return new DateTimeOffset(slotLocal, FunnelEndpoints.Zone.GetUtcOffset(slotLocal)).ToUniversalTime();
    }

    /// <summary>The first slot after <paramref name="now"/>, as a UTC instant.</summary>
    public static DateTimeOffset NextSlot(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, FunnelEndpoints.Zone);
        var day = local.Date;
        var hour = Hours.FirstOrDefault(h => day.AddHours(h) > local.DateTime, -1);
        if (hour < 0)
        {
            day = day.AddDays(1);
            hour = Hours[0];
        }

        var slotLocal = day.AddHours(hour);
        return new DateTimeOffset(slotLocal, FunnelEndpoints.Zone.GetUtcOffset(slotLocal)).ToUniversalTime();
    }

    /// <summary>Errors that may pass: the source asked to slow down, did not answer, or failed on its side.</summary>
    private static readonly string[] Passing = ["rate_limited", "source_unreachable", "source_error"];

    /// <summary>Reads again after a passing error, at most this many times per slot.</summary>
    public const int RetriesPerSlot = 2;

    /// <summary>How long a source rests before it is read again.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Enabled sources whose last read in this slot failed for a passing reason, rested
    /// long enough, and still have retries left. Workday, for one, answers 429 at some
    /// hours and lists normally at others.
    /// </summary>
    internal static async Task<List<Guid>> DueRetriesAsync(RolehoundDbContext db, DateTimeOffset slot, DateTimeOffset now, CancellationToken ct)
    {
        var runs = await db.CollectionRuns.AsNoTracking()
            .Where(r => r.StartedAt >= slot && db.SourceTargets.Any(t => t.Id == r.TargetId && t.Enabled))
            .Select(r => new { r.TargetId, r.StartedAt, r.FinishedAt, r.ErrorCode })
            .ToListAsync(ct);
        return runs.GroupBy(r => r.TargetId)
            .Where(g => g.Count() <= RetriesPerSlot)
            .Select(g => (g.Key, Last: g.MaxBy(r => r.StartedAt)!))
            .Where(t => t.Last.ErrorCode is { } code && Passing.Contains(code) && now - t.Last.FinishedAt >= RetryAfter)
            .Select(t => t.Key)
            .ToList();
    }

    /// <remarks>
    /// The run goes on if the scheduler stops waiting for the answer: a run cut
    /// halfway would still count as the slot's run and leave the last sources unread.
    /// Only the API shutting down stops it.
    /// </remarks>
    public static async Task<Ok<DueCollectionResponse>> RunIfDue(RolehoundDbContext db, CollectionRunner runner, TimeProvider time, IHostApplicationLifetime lifetime)
    {
        var ct = lifetime.ApplicationStopping;
        var slot = LatestSlot(time.GetUtcNow());
        // A source read on its own (just added) is not the collection of the hour.
        if (await db.CollectionRuns.AnyAsync(r => r.StartedAt >= slot && !r.Partial, ct))
        {
            var retry = await DueRetriesAsync(db, slot, time.GetUtcNow(), ct);
            return TypedResults.Ok(retry.Count == 0
                ? new DueCollectionResponse(false, slot, null)
                : new DueCollectionResponse(true, slot, await runner.RetryAsync(retry, ct)));
        }

        return TypedResults.Ok(new DueCollectionResponse(true, slot, await runner.RunAsync(ct)));
    }
}
