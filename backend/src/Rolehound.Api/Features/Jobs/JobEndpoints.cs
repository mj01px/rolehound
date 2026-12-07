using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Rolehound.Api.Features.Accounts;
using Rolehound.Api.Features.Jobs.Market;
using Rolehound.Api.Infrastructure.Http;
using Rolehound.Api.Infrastructure.Persistence;
using Rolehound.Connectors;
using Rolehound.Scoring;

namespace Rolehound.Api.Features.Jobs;

public sealed record JobListItem(
    Guid Id,
    string Title,
    string Company,
    string Location,
    string Source,
    string WorkMode,
    string Seniority,
    int Score,
    bool IsHighlight,
    bool IsNew,
    IReadOnlyList<string> Tags,
    DateTimeOffset? PublishedAt,
    DateTimeOffset FirstSeenAt,
    bool ClosedAtSource,
    string? ArchiveReason,
    MarketSalary? Market = null);

public sealed record JobCounts(int All, int Highlights, int Archived, int New);

/// <summary>A city found in the jobs of the open view, with how many of them are there.</summary>
public sealed record JobCity(string Name, int Count);

public sealed record JobListResponse(IReadOnlyList<JobListItem> Items, int Total, int Offset, int Limit, JobCounts Counts, IReadOnlyList<JobCity> Cities);

public sealed record JobDetailResponse(
    JobListItem Job,
    string Description,
    string Url,
    IReadOnlyList<string> MatchedGroups,
    bool AddedByUser,
    Guid? ApplicationId,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? ArchivedAt,
    string? ArchiveNote,
    JobCompany? Company);

/// <summary>The company behind a job, when it is one people can follow (InHire, Greenhouse, Lever, Ashby and the other company pages).</summary>
public sealed record JobCompany(Guid TargetId, string Name, bool Following);

/// <summary>New jobs from one followed company that match the person's profile; <see cref="Latest"/>: when the newest arrived.</summary>
public sealed record FollowedCompanyNews(Guid TargetId, string Name, string Search, int Count, DateTimeOffset Latest);

/// <summary>New highlights since the last visit and when the newest arrived.</summary>
public sealed record HighlightNews(int Count, DateTimeOffset? Latest);

public sealed record ArchiveJobRequest(string? Reason, string? Note);

/// <summary>
/// The person's jobs (FR-TRI): views all, highlights and archived, search and
/// filters, detail, archive and restore. Only jobs that matched a positive
/// group of the person's profile, or that they added, are visible (BR-VIS-01).
/// </summary>
internal static class JobEndpoints
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 100;
    private const int MaxCities = 200;

    /// <summary>What a location's first part sometimes holds instead of a city.</summary>
    private static readonly HashSet<string> Countries = new(["BR", "Brasil", "Brazil", "Remoto", "Remote"], StringComparer.OrdinalIgnoreCase);

    /// <summary>BR-VIS-03: a visit ends after this long without activity.</summary>
    public static readonly TimeSpan VisitGap = TimeSpan.FromMinutes(20);

    private static readonly TimeSpan ActivityResolution = TimeSpan.FromMinutes(1);

    /// <summary>BR-TRI-01.</summary>
    public static readonly string[] ArchiveReasons = ["not_interested", "requirements", "onsite", "hybrid", "remote", "compensation", "closed", "other"];

    public static IEndpointRouteBuilder MapJobEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var jobs = endpoints.MapGroup("/jobs").WithTags("Jobs");
        jobs.MapGet(string.Empty, List);
        jobs.MapGet("/{id:guid}", Detail);
        jobs.MapPut("/{id:guid}/archive", Archive);
        jobs.MapDelete("/{id:guid}/archive", Restore);
        jobs.MapPost("/links", JobLinks.Add);
        return endpoints;
    }

    private static async Task<Results<Ok<JobListResponse>, ValidationProblem>> List(
        ClaimsPrincipal principal,
        RolehoundDbContext db,
        TimeProvider time,
        CancellationToken ct,
        string? view = null,
        string? q = null,
        string? source = null,
        string? workMode = null,
        string? seniority = null,
        string? city = null,
        int offset = 0,
        int limit = DefaultLimit)
    {
        if (view is not (null or "all" or "highlights" or "archived"))
        {
            return Problems.Validation("view", "Use all, highlights ou archived.");
        }

        if (offset < 0 || limit is < 1 or > MaxLimit)
        {
            return Problems.Validation("limit", $"Use offset a partir de 0 e limit de 1 a {MaxLimit}.");
        }

        var userId = principal.GetUserId();
        var since = await TouchVisitAsync(db, userId, time, ct);
        var visible = Listed(db, userId);

        var filtered = visible;
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = $"%{EscapeLike(q.Trim())}%";
            // Case and accents do not matter: "itau" finds "Itaú", "seguranca" finds "Segurança".
            filtered = filtered.Where(r => EF.Functions.ILike(EF.Functions.Unaccent(r.Job.Title), EF.Functions.Unaccent(pattern), "\\")
                || EF.Functions.ILike(EF.Functions.Unaccent(r.Job.Company), EF.Functions.Unaccent(pattern), "\\"));
        }

        if (Validation.TryEnum<JobSource>(source, out var sourceValue))
        {
            filtered = filtered.Where(r => r.Job.Source == sourceValue);
        }

        if (Validation.TryEnum<WorkMode>(workMode, out var workModeValue))
        {
            filtered = filtered.Where(r => r.Job.WorkMode == workModeValue);
        }

        if (Validation.TryEnum<Seniority>(seniority, out var seniorityValue))
        {
            filtered = filtered.Where(r => r.Job.Seniority == seniorityValue);
        }

        var inView = view switch
        {
            "highlights" => Open(filtered).Where(r => r.User.IsHighlight),
            "archived" => filtered.Where(r => r.Job.Status == SourceStatus.Closed || r.User.ArchivedAt != null),
            _ => Open(filtered),
        };

        // The city list comes from the view with every other filter, so each city shown has jobs.
        var cities = await CitiesAsync(inView, ct);
        if (!string.IsNullOrWhiteSpace(city))
        {
            var name = EscapeLike(city.Trim());
            inView = inView.Where(r => EF.Functions.ILike(EF.Functions.Unaccent(r.Job.Location), EF.Functions.Unaccent(name), "\\")
                || EF.Functions.ILike(EF.Functions.Unaccent(r.Job.Location), EF.Functions.Unaccent(name + ",%"), "\\"));
        }

        // Only the columns a row shows: the description alone averages kilobytes per job.
        var withNew = inView.Select(r => new ListRow
        {
            Id = r.Job.Id,
            Title = r.Job.Title,
            Company = r.Job.Company,
            Location = r.Job.Location,
            Source = r.Job.Source,
            WorkMode = r.Job.WorkMode,
            Seniority = r.Job.Seniority,
            PublishedAt = r.Job.PublishedAt,
            FirstSeenAt = r.Job.FirstSeenAt,
            Closed = r.Job.Status == SourceStatus.Closed,
            Score = r.User.Score,
            IsHighlight = r.User.IsHighlight,
            Tags = r.User.Tags,
            ArchiveReason = r.User.ArchiveReason,
            IsNew = since != null && (r.Job.OpenedAt > r.User.FirstScoredAt ? r.Job.OpenedAt : r.User.FirstScoredAt) > since,
            Recent = r.Job.PublishedAt ?? r.Job.FirstSeenAt,
        });

        var ordered = view == "highlights"
            ? withNew.OrderByDescending(r => r.Score).ThenByDescending(r => r.IsNew).ThenByDescending(r => r.Recent).ThenBy(r => r.Title)
            : withNew.OrderByDescending(r => r.IsNew).ThenByDescending(r => r.Recent).ThenBy(r => r.Title);

        var total = await inView.CountAsync(ct);
        var page = await ordered.Skip(offset).Take(limit).ToListAsync(ct);
        var counts = await CountsAsync(visible, since, ct);

        return TypedResults.Ok(new JobListResponse(page.Select(ToItem).ToList(), total, offset, limit, counts, cities));
    }

    private static async Task<Results<Ok<JobDetailResponse>, ProblemHttpResult>> Detail(
        Guid id, ClaimsPrincipal principal, RolehoundDbContext db, TimeProvider time, CancellationToken ct)
    {
        var userId = principal.GetUserId();
        var since = await TouchVisitAsync(db, userId, time, ct);
        var row = await Visible(db, userId).AsNoTracking().SingleOrDefaultAsync(r => r.Job.Id == id, ct)
            ?? await FromCompanyPages(db, userId).AsNoTracking().SingleOrDefaultAsync(r => r.Job.Id == id, ct)
            ?? await SentByFriends(db, userId).AsNoTracking().SingleOrDefaultAsync(r => r.Job.Id == id, ct);
        if (row is null)
        {
            return Problems.NotFound("Vaga não encontrada.");
        }

        var (job, user) = (row.Job, row.User);
        var arrived = job.OpenedAt > user.FirstScoredAt ? job.OpenedAt : user.FirstScoredAt;
        var applicationId = await db.Applications.Where(a => a.UserId == userId && a.JobId == id).Select(a => (Guid?)a.Id).SingleOrDefaultAsync(ct);
        JobCompany? company = null;
        if (job.TargetId is { } targetId)
        {
            var target = await db.SourceTargets.AsNoTracking()
                .Where(Companies.CompanyEndpoints.IsCompany)
                .Where(t => t.Id == targetId)
                .Select(t => new { t.Label, t.Key })
                .SingleOrDefaultAsync(ct);
            if (target is not null)
            {
                var following = await db.CompanyAlerts.AnyAsync(a => a.UserId == userId && a.TargetId == targetId, ct);
                company = new JobCompany(targetId, target.Label ?? (string.IsNullOrWhiteSpace(job.Company) ? target.Key : job.Company), following);
            }
        }

        return TypedResults.Ok(new JobDetailResponse(
            ToItem(job, user, applicationId is null && since != null && arrived > since),
            job.Description,
            job.Url,
            user.MatchedGroups,
            user.AddedByUser,
            applicationId,
            job.ClosedAt,
            user.ArchivedAt,
            user.ArchiveNote,
            company));
    }

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Archive(
        Guid id, ArchiveJobRequest request, ClaimsPrincipal principal, RolehoundDbContext db, TimeProvider time, CancellationToken ct)
    {
        if (request.Reason is null || !ArchiveReasons.Contains(request.Reason))
        {
            return Problems.Validation("reason", "Escolha um motivo.");
        }

        var note = request.Note?.Trim();
        if (note?.Length > 500)
        {
            return Problems.Validation("note", "A observação pode ter até 500 caracteres.");
        }

        var userJob = await VisibleUserJobAsync(db, principal.GetUserId(), id, ct);
        if (userJob is null)
        {
            return Problems.NotFound("Vaga não encontrada.");
        }

        if (await db.Applications.AnyAsync(a => a.UserId == userJob.UserId && a.JobId == id, ct))
        {
            return Problems.Conflict("application_exists", "Essa vaga está no seu funil. Mude o status lá.");
        }

        var now = time.GetUtcNow();
        userJob.ArchivedAt = now;
        userJob.ArchiveReason = request.Reason;
        userJob.ArchiveNote = string.IsNullOrEmpty(note) ? null : note;
        userJob.LastInteractionAt = now;
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    // BR-TRI-02: only the person restores their archive.
    private static async Task<Results<NoContent, ProblemHttpResult>> Restore(
        Guid id, ClaimsPrincipal principal, RolehoundDbContext db, TimeProvider time, CancellationToken ct)
    {
        var userJob = await VisibleUserJobAsync(db, principal.GetUserId(), id, ct);
        if (userJob is null)
        {
            return Problems.NotFound("Vaga não encontrada.");
        }

        userJob.ArchivedAt = null;
        userJob.ArchiveReason = null;
        userJob.ArchiveNote = null;
        userJob.LastInteractionAt = time.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    // Member-init, not a constructor: EF can only filter on properties set this way.
    internal sealed class Row
    {
        public required Job Job { get; init; }

        public required UserJob User { get; init; }

        public bool InFunnel { get; init; }
    }

    /// <summary>BR-VIS-01: matched the profile, added by the person, or in their funnel.</summary>
    private static IQueryable<Row> Visible(RolehoundDbContext db, Guid userId) =>
        db.UserJobs
            .Where(u => u.UserId == userId && (u.IsRelevant || u.AddedByUser || db.Applications.Any(a => a.UserId == userId && a.JobId == u.JobId)))
            .Join(db.Jobs, u => u.JobId, j => j.Id, (u, j) => new Row { Job = j, User = u, InFunnel = db.Applications.Any(a => a.UserId == userId && a.JobId == j.Id) });

    /// <summary>A job a friend sent in a message opens for the person who got it, even outside their profile.</summary>
    private static IQueryable<Row> SentByFriends(RolehoundDbContext db, Guid userId) =>
        db.UserJobs
            .Where(u => u.UserId == userId && db.DirectMessages.Any(m => m.RecipientId == userId && m.JobId == u.JobId))
            .Join(db.Jobs, u => u.JobId, j => j.Id, (u, j) => new Row { Job = j, User = u, InFunnel = db.Applications.Any(a => a.UserId == userId && a.JobId == j.Id) });

    /// <summary>
    /// Any job a company page lists, even outside the person's profile: the company page shows them
    /// all, so each one opens. Only the detail uses this; the lists stay what matches the person.
    /// </summary>
    private static IQueryable<Row> FromCompanyPages(RolehoundDbContext db, Guid userId) =>
        db.UserJobs
            .Where(u => u.UserId == userId)
            .Join(db.Jobs.Where(j => db.SourceTargets.Any(t => t.Id == j.TargetId && t.Kind == TargetKind.Company)), u => u.JobId, j => j.Id, (u, j) => new Row
            {
                Job = j,
                User = u,
                InFunnel = db.Applications.Any(a => a.UserId == userId && a.JobId == j.Id),
            });

    /// <summary>
    /// What the list views show: the visible jobs minus the person's funnel (BR-VIS-01, BR-VIS-02,
    /// BR-FUN-03). Written on its own rather than as <see cref="Visible"/> minus the funnel: the
    /// funnel branch of Visible can never match here, and leaving it out lets PostgreSQL start from
    /// the person's rows instead of reading every job (about 15 times fewer pages read).
    /// </summary>
    private static IQueryable<Row> Listed(RolehoundDbContext db, Guid userId) =>
        db.UserJobs
            .Where(u => u.UserId == userId && (u.IsRelevant || u.AddedByUser) && !db.Applications.Any(a => a.UserId == userId && a.JobId == u.JobId))
            .Join(db.Jobs, u => u.JobId, j => j.Id, (u, j) => new Row { Job = j, User = u, InFunnel = false });

    private static IQueryable<Row> Open(IQueryable<Row> rows) =>
        rows.Where(r => r.Job.Status == SourceStatus.Active && r.User.ArchivedAt == null);

    private static Task<UserJob?> VisibleUserJobAsync(RolehoundDbContext db, Guid userId, Guid jobId, CancellationToken ct) =>
        db.UserJobs.SingleOrDefaultAsync(u => u.UserId == userId && u.JobId == jobId && (u.IsRelevant || u.AddedByUser), ct);

    private static async Task<JobCounts> CountsAsync(IQueryable<Row> visible, DateTimeOffset? since, CancellationToken ct)
    {
        var counts = await visible
            .GroupBy(_ => 1)
            .Select(g => new
            {
                All = g.Count(r => r.Job.Status == SourceStatus.Active && r.User.ArchivedAt == null),
                Highlights = g.Count(r => r.Job.Status == SourceStatus.Active && r.User.ArchivedAt == null && r.User.IsHighlight),
                Archived = g.Count(r => r.Job.Status == SourceStatus.Closed || r.User.ArchivedAt != null),
                New = g.Count(r => r.Job.Status == SourceStatus.Active && r.User.ArchivedAt == null && since != null
                    && (r.Job.OpenedAt > r.User.FirstScoredAt ? r.Job.OpenedAt : r.User.FirstScoredAt) > since),
            })
            .SingleOrDefaultAsync(ct);

        return counts is null ? new JobCounts(0, 0, 0, 0) : new JobCounts(counts.All, counts.Highlights, counts.Archived, counts.New);
    }

    /// <summary>
    /// Open highlights that arrived since the person's previous visit (BR-VIS-03), without
    /// recording a visit: a visit not recorded yet counts from the end of the last one.
    /// </summary>
    internal static async Task<HighlightNews> NewHighlightsAsync(RolehoundDbContext db, Guid userId, TimeProvider time, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct);
        var since = user.LastActivityAt is null || time.GetUtcNow() - user.LastActivityAt > VisitGap ? user.LastActivityAt : user.PreviousVisitEndedAt;
        if (since is null)
        {
            return new HighlightNews(0, null);
        }

        var arrivals = await Open(Listed(db, userId))
            .Where(r => r.User.IsHighlight)
            .Select(r => r.Job.OpenedAt > r.User.FirstScoredAt ? r.Job.OpenedAt : r.User.FirstScoredAt)
            .Where(arrived => arrived > since)
            .ToListAsync(ct);
        return new HighlightNews(arrivals.Count, arrivals.Count > 0 ? arrivals.Max() : null);
    }

    /// <summary>
    /// New jobs since the last visit, per followed company, that matched the
    /// person's profile (score above zero), open and not archived or in the funnel.
    /// </summary>
    internal static async Task<List<FollowedCompanyNews>> NewFromFollowedAsync(RolehoundDbContext db, Guid userId, TimeProvider time, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct);
        var since = user.LastActivityAt is null || time.GetUtcNow() - user.LastActivityAt > VisitGap ? user.LastActivityAt : user.PreviousVisitEndedAt;
        if (since is null)
        {
            return [];
        }

        var followed = db.CompanyAlerts.Where(a => a.UserId == userId).Select(a => a.TargetId);
        var rows = await Open(Listed(db, userId))
            .Where(r => r.User.Score > 0 && r.Job.TargetId != null && followed.Contains(r.Job.TargetId.Value))
            .Where(r => (r.Job.OpenedAt > r.User.FirstScoredAt ? r.Job.OpenedAt : r.User.FirstScoredAt) > since)
            .Select(r => new { TargetId = r.Job.TargetId!.Value, r.Job.Company, Arrived = r.Job.OpenedAt > r.User.FirstScoredAt ? r.Job.OpenedAt : r.User.FirstScoredAt })
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        var ids = rows.Select(r => r.TargetId).Distinct().ToList();
        var labels = await db.SourceTargets.AsNoTracking().Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Label, ct);
        return rows.GroupBy(r => r.TargetId).Select(g =>
        {
            var search = g.GroupBy(r => r.Company).OrderByDescending(c => c.Count()).First().Key;
            return new FollowedCompanyNews(g.Key, labels.GetValueOrDefault(g.Key) ?? search, search, g.Count(), g.Max(r => r.Arrived));
        }).OrderByDescending(n => n.Count).ToList();
    }

    /// <summary>Records activity and returns the end of the previous visit (BR-VIS-03).</summary>
    private static async Task<DateTimeOffset?> TouchVisitAsync(RolehoundDbContext db, Guid userId, TimeProvider time, CancellationToken ct)
    {
        var user = await db.Users.SingleAsync(u => u.Id == userId, ct);
        var now = time.GetUtcNow();
        if (user.LastActivityAt is null || now - user.LastActivityAt > VisitGap)
        {
            user.PreviousVisitEndedAt = user.LastActivityAt;
        }

        // Every list and detail call lands here; writing the row once a minute is enough for a
        // 20 minute gap and saves a write on almost every click.
        if (user.LastActivityAt is null || now - user.LastActivityAt >= ActivityResolution)
        {
            user.LastActivityAt = now;
            await db.SaveChangesAsync(ct);
        }

        return user.PreviousVisitEndedAt;
    }

    internal static JobListItem ToItem(Job job, UserJob user, bool isNew) => new(
        job.Id,
        job.Title,
        job.Company,
        job.Location,
        Lower(job.Source.ToString()),
        Lower(job.WorkMode.ToString()),
        Lower(job.Seniority.ToString()),
        user.Score,
        user.IsHighlight,
        isNew,
        user.Tags,
        job.PublishedAt,
        job.FirstSeenAt,
        job.Status == SourceStatus.Closed,
        user.ArchiveReason,
        MarketSalaries.Find(job.Title, job.Location));

    private static JobListItem ToItem(ListRow r) => new(
        r.Id,
        r.Title,
        r.Company,
        r.Location,
        Lower(r.Source.ToString()),
        Lower(r.WorkMode.ToString()),
        Lower(r.Seniority.ToString()),
        r.Score,
        r.IsHighlight,
        r.IsNew,
        r.Tags,
        r.PublishedAt,
        r.FirstSeenAt,
        r.Closed,
        r.ArchiveReason,
        MarketSalaries.Find(r.Title, r.Location));

    private static string Lower(string value) => value.ToLowerInvariant();

    /// <summary>A row of the list as read from the database: what <see cref="JobListItem"/> needs, nothing more.</summary>
    private sealed class ListRow
    {
        public Guid Id { get; init; }

        public required string Title { get; init; }

        public required string Company { get; init; }

        public required string Location { get; init; }

        public JobSource Source { get; init; }

        public WorkMode WorkMode { get; init; }

        public Seniority Seniority { get; init; }

        public DateTimeOffset? PublishedAt { get; init; }

        public DateTimeOffset FirstSeenAt { get; init; }

        public bool Closed { get; init; }

        public int Score { get; init; }

        public bool IsHighlight { get; init; }

        public required List<string> Tags { get; init; }

        public string? ArchiveReason { get; init; }

        public bool IsNew { get; init; }

        public DateTimeOffset Recent { get; init; }
    }

    /// <summary>
    /// The cities of the jobs in a view, most jobs first. A location reads
    /// "City, State, Country"; one without a comma ("BR", "Remoto") names no city.
    /// Spellings that differ only in case or accents count as one city, shown as
    /// the most common one (on a tie, the one with accents).
    /// </summary>
    private static async Task<List<JobCity>> CitiesAsync(IQueryable<Row> jobs, CancellationToken ct)
    {
        var locations = await jobs.GroupBy(r => r.Job.Location).Select(g => new { Location = g.Key, Count = g.Count() }).ToListAsync(ct);
        return locations
            .Select(l => (City: CityOf(l.Location), l.Count))
            .Where(l => l.City is not null)
            .GroupBy(l => Fold(l.City!))
            .Select(g => new JobCity(g.GroupBy(l => l.City!).OrderByDescending(s => s.Sum(l => l.Count)).ThenByDescending(s => s.Key.Count(c => c > 127)).First().Key, g.Sum(l => l.Count)))
            .OrderByDescending(c => c.Count)
            .ThenBy(c => c.Name, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), true))
            .Take(MaxCities)
            .ToList();
    }

    internal static string? CityOf(string location)
    {
        var comma = location.IndexOf(',', StringComparison.Ordinal);
        if (comma <= 0)
        {
            return null;
        }

        var city = location[..comma].Trim();
        return city.Length < 2 || Countries.Contains(city) ? null : city;
    }

    private static string Fold(string text)
    {
        var decomposed = text.ToUpperInvariant().Normalize(System.Text.NormalizationForm.FormD);
        return new string(decomposed.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
    }

    internal static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}
