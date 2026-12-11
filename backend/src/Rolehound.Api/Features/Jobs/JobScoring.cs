using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rolehound.Api.Features.ScoreProfiles;
using Rolehound.Api.Infrastructure.Persistence;
using Rolehound.Scoring;

namespace Rolehound.Api.Features.Jobs;

public sealed record ScoreSummary(int JobsAnalyzed, int JobsMatching, int Highlights);

public sealed record ProfileImpact(int JobsAnalyzed, int MatchingBefore, int MatchingAfter, int HighlightsBefore, int HighlightsAfter);

/// <summary>
/// Scores jobs for people with the scoring engine and their own profile.
/// Everyone active, onboarded and with a profile gets a score for every
/// active job (FR-SCO-03, FR-SCO-07, FR-ONB-04).
/// </summary>
public sealed class JobScoring(RolehoundDbContext db, TimeProvider time)
{
    /// <summary>Scores these jobs for every person; used after a collection run.</summary>
    public async Task ScoreJobsAsync(IReadOnlyCollection<Job> jobs, CancellationToken ct)
    {
        if (jobs.Count == 0)
        {
            return;
        }

        var jobIds = jobs.Select(j => j.Id).ToList();
        foreach (var (userId, scorer) in await ScorersAsync(null, ct))
        {
            var existing = await db.UserJobs.Where(u => u.UserId == userId && jobIds.Contains(u.JobId)).ToDictionaryAsync(u => u.JobId, ct);
            Apply(userId, scorer, jobs.Where(j => j.OwnerId is null || j.OwnerId == userId), existing, ct);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Jobs scored per round trip in a rescore: memory stays flat however many jobs there are.</summary>
    public const int RescoreBatch = 500;

    // One rescore at a time in the process: each reads every active job, and the API shares a small memory limit.
    private static readonly SemaphoreSlim RescoreGate = new(1, 1);

    /// <summary>Scores every active job for one person; used when their profile changes or onboarding ends.</summary>
    public async Task<ScoreSummary> RescoreUserAsync(Guid userId, CancellationToken ct)
    {
        var scorers = await ScorersAsync(userId, ct);
        if (scorers.Count == 0)
        {
            return new ScoreSummary(0, 0, 0);
        }

        await RescoreGate.WaitAsync(ct);
        try
        {
            int analyzed = 0, matching = 0, highlights = 0;
            Guid? after = null;
            while (true)
            {
                var jobs = await db.Jobs.AsNoTracking()
                    .Where(j => j.Status == SourceStatus.Active && (j.OwnerId == null || j.OwnerId == userId) && (after == null || j.Id > after))
                    .OrderBy(j => j.Id)
                    .Take(RescoreBatch)
                    .ToListAsync(ct);
                if (jobs.Count == 0)
                {
                    break;
                }

                var ids = jobs.Select(j => j.Id).ToList();
                var existing = await db.UserJobs.Where(u => u.UserId == userId && ids.Contains(u.JobId)).ToDictionaryAsync(u => u.JobId, ct);
                var scored = Apply(userId, scorers[0].Scorer, jobs, existing, ct);
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();

                analyzed += jobs.Count;
                matching += scored.Count(u => u.IsRelevant);
                highlights += scored.Count(u => u.IsRelevant && u.IsHighlight);
                after = jobs[^1].Id;
            }

            return new ScoreSummary(analyzed, matching, highlights);
        }
        finally
        {
            RescoreGate.Release();
        }
    }

    /// <summary>
    /// What two profiles would do to the active jobs, without saving anything: how many
    /// match and how many are highlights under each. Answers "did this change help?".
    /// </summary>
    public async Task<ProfileImpact> CompareAsync(ScoreProfile before, ScoreProfile after, CancellationToken ct)
    {
        var (oldScorer, newScorer) = (new JobScorer(before), new JobScorer(after));
        int analyzed = 0, matchingBefore = 0, highlightsBefore = 0, matchingAfter = 0, highlightsAfter = 0;
        Guid? last = null;
        while (true)
        {
            // In batches and only the fields scoring reads, so memory stays flat like a rescore.
            var batch = await db.Jobs.AsNoTracking()
                .Where(j => j.Status == SourceStatus.Active && j.OwnerId == null && (last == null || j.Id > last))
                .OrderBy(j => j.Id)
                .Take(RescoreBatch)
                .Select(j => new { j.Id, Text = new JobText(j.Title, j.Description, j.Company, j.Location, j.SourceWorkMode) })
                .ToListAsync(ct);
            if (batch.Count == 0)
            {
                break;
            }

            foreach (var job in batch)
            {
                var (old, now) = (oldScorer.Score(job.Text), newScorer.Score(job.Text));
                matchingBefore += old.IsRelevant ? 1 : 0;
                highlightsBefore += old.IsRelevant && old.IsHighlight ? 1 : 0;
                matchingAfter += now.IsRelevant ? 1 : 0;
                highlightsAfter += now.IsRelevant && now.IsHighlight ? 1 : 0;
            }

            analyzed += batch.Count;
            last = batch[^1].Id;
        }

        return new ProfileImpact(analyzed, matchingBefore, matchingAfter, highlightsBefore, highlightsAfter);
    }

    private List<UserJob> Apply(Guid userId, JobScorer scorer, IEnumerable<Job> jobs, Dictionary<Guid, UserJob> existing, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var result = new List<UserJob>();
        foreach (var job in jobs)
        {
            ct.ThrowIfCancellationRequested();
            var score = scorer.Score(job.ToText());
            if (!existing.TryGetValue(job.Id, out var userJob))
            {
                userJob = new UserJob { UserId = userId, JobId = job.Id, FirstScoredAt = now, ArrivedAsHighlight = score.IsHighlight };
                db.UserJobs.Add(userJob);
            }

            userJob.Score = score.Score;
            userJob.IsHighlight = score.IsHighlight;
            userJob.IsRelevant = score.IsRelevant;
            userJob.Tags = [.. score.Tags];
            userJob.MatchedGroups = [.. score.MatchedGroups];
            userJob.ScoredAt = now;
            result.Add(userJob);
        }

        return result;
    }

    private async Task<List<(Guid UserId, JobScorer Scorer)>> ScorersAsync(Guid? only, CancellationToken ct)
    {
        var rows = await db.ScoreProfiles.AsNoTracking()
            .Join(db.Users.AsNoTracking(), p => p.UserId, u => u.Id, (p, u) => new { p.UserId, p.Document, u.IsActive, u.OnboardingCompletedAt })
            .Where(r => r.IsActive && (only == null ? r.OnboardingCompletedAt != null : r.UserId == only))
            .ToListAsync(ct);

        return rows
            .Select(r => (r.UserId, new JobScorer(JsonSerializer.Deserialize<ProfileDocument>(r.Document, ScoreProfileEndpoints.Json)!.ToEngineProfile())))
            .ToList();
    }
}
