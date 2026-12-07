using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Rolehound.Api.Features.Accounts;
using Rolehound.Api.Features.Jobs;
using Rolehound.Api.Features.Telegram;
using Rolehound.Api.Infrastructure.Http;
using Rolehound.Api.Infrastructure.Persistence;

namespace Rolehound.Api.Features.Social;

/// <summary>How the signed-in person relates to someone: none, sent (they asked), received (asked them) or friends.</summary>
public static class Relation
{
    public const string None = "none";
    public const string Sent = "sent";
    public const string Received = "received";
    public const string Friends = "friends";
}

public sealed record PersonSummary(string Username, string? Name, string? Headline, string? Location, string Relation, int Unread, LastMessage? Last = null);

/// <summary>
/// The newest message of a conversation, for the list: its start, who sent it, whether it
/// carries a job, and <see cref="Read"/>: for a message the person sent, whether the friend
/// opened it; for one they received, whether they did.
/// </summary>
public sealed record LastMessage(string Text, bool Mine, bool HasJob, DateTimeOffset CreatedAt, bool Read);

/// <summary>
/// Someone's profile as the signed-in person may see it. Friends see every field; others
/// only what the person chose to show. Dossier, funnel and scores never.
/// <see cref="Friends"/>: how many friends the person has, shown to everyone.
/// </summary>
public sealed record PersonProfile(
    string Username,
    string? Name,
    string? Headline,
    string? Location,
    IReadOnlyList<string> Skills,
    string Relation,
    int Friends = 0);

public sealed record PublicProfileSettings(bool ShowName, bool ShowHeadline, bool ShowLocation, bool ShowSkills);

public sealed record PublicProfileResponse(PublicProfileSettings Settings, PersonProfile Preview);

public sealed record SharedJob(Guid Id, string Title, string Company, string Location);

public sealed record MessageItem(Guid Id, bool Mine, string Body, SharedJob? Job, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);

/// <summary>A page of the conversation; <see cref="ReadUpTo"/>: the friend has read every message the person sent up to this moment.</summary>
public sealed record MessagesResponse(IReadOnlyList<MessageItem> Items, bool HasMore, DateTimeOffset? ReadUpTo);

public sealed record SendMessageRequest(string? Body, Guid? JobId);

public sealed record UnreadResponse(int Messages, int Requests);

/// <summary>What <c>GET /social/events</c> answers: the person's version and the unread counts at that moment.</summary>
public sealed record SocialEventsResponse(long Version, int Messages, int Requests);

/// <summary>
/// Profiles, friendships and messages between Rolehound users. Inside the app only, for
/// signed-in people. Messages go only between friends; shared jobs open for the friend.
/// </summary>
internal static class SocialEndpoints
{
    public const int PageSize = 50;
    public const int MaxSkills = 20;

    /// <summary>How much of the newest message the list shows.</summary>
    public const int PreviewLength = 90;

    /// <summary>
    /// How long <c>GET /social/events</c> holds a request when nothing changes. Under the 100 s
    /// Cloudflare gives a proxied request, and short enough that a dropped connection is noticed.
    /// </summary>
    public static readonly TimeSpan EventsWait = TimeSpan.FromSeconds(25);

    public static IEndpointRouteBuilder MapSocialEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var people = endpoints.MapGroup("/people").WithTags("Social");
        people.MapGet(string.Empty, List);
        people.MapGet("/{username}", Profile);
        people.MapPost("/{username}/friendship", Befriend);
        people.MapDelete("/{username}/friendship", Unfriend);
        people.MapGet("/{username}/messages", Messages);
        people.MapPost("/{username}/messages", Send);
        people.MapPost("/{username}/messages/read", MarkRead);
        endpoints.MapGet("/social/unread", Unread).WithTags("Social");
        endpoints.MapGet("/social/events", Events).WithTags("Social");
        endpoints.MapGet("/profile/public", MySettings).WithTags("Social");
        endpoints.MapPut("/profile/public", SaveSettings).WithTags("Social");
        return endpoints;
    }

    private static async Task<Ok<List<PersonSummary>>> List(ClaimsPrincipal principal, RolehoundDbContext db, CancellationToken ct)
    {
        var me = principal.GetUserId();
        var others = await People(db).Where(u => u.Id != me).Select(u => new { u.Id, u.UserName }).ToListAsync(ct);
        var ids = others.Select(o => o.Id).ToList();
        var relations = await RelationsAsync(db, me, ids, ct);
        var settings = await db.PublicProfiles.AsNoTracking().Where(p => ids.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId, ct);
        var dossiers = await LatestDossiersAsync(db, ids, ct);
        var unread = await db.DirectMessages.AsNoTracking()
            .Where(m => m.RecipientId == me && m.ReadAt == null)
            .GroupBy(m => m.SenderId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var last = await LastMessagesAsync(db, me, ct);

        var result = others
            .Select(o =>
            {
                var relation = relations.GetValueOrDefault(o.Id, Relation.None);
                var view = View(o.UserName!, dossiers.GetValueOrDefault(o.Id), settings.GetValueOrDefault(o.Id), relation);
                return new PersonSummary(view.Username, view.Name, view.Headline, view.Location, relation, unread.GetValueOrDefault(o.Id), last.GetValueOrDefault(o.Id));
            })
            .OrderBy(p => p.Relation switch { Relation.Received => 0, Relation.Friends => 1, Relation.Sent => 2, _ => 3 })
            .ThenBy(p => p.Name ?? p.Username, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return TypedResults.Ok(result);
    }

    private static async Task<Results<Ok<PersonProfile>, ProblemHttpResult>> Profile(string username, ClaimsPrincipal principal, RolehoundDbContext db, CancellationToken ct)
    {
        var me = principal.GetUserId();
        var other = await FindAsync(db, username, me, ct);
        if (other is null)
        {
            return Problems.NotFound("Pessoa não encontrada.");
        }

        var relation = (await RelationsAsync(db, me, [other.Id], ct)).GetValueOrDefault(other.Id, Relation.None);
        var settings = await db.PublicProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == other.Id, ct);
        var dossier = (await LatestDossiersAsync(db, [other.Id], ct)).GetValueOrDefault(other.Id);
        var friends = await db.Friendships.CountAsync(f => (f.RequesterId == other.Id || f.AddresseeId == other.Id) && f.AcceptedAt != null, ct);
        return TypedResults.Ok(View(other.UserName!, dossier, settings, relation) with { Friends = friends });
    }

    /// <summary>Asks for the friendship; when the other person had already asked, accepts it.</summary>
    private static async Task<Results<Ok<PersonProfile>, ProblemHttpResult>> Befriend(
        string username, ClaimsPrincipal principal, RolehoundDbContext db, TelegramNotifier telegram, SocialSignals signals, TimeProvider time, CancellationToken ct)
    {
        var me = principal.GetUserId();
        var other = await FindAsync(db, username, me, ct);
        if (other is null)
        {
            return Problems.NotFound("Pessoa não encontrada.");
        }

        var row = await db.Friendships.SingleOrDefaultAsync(f => (f.RequesterId == me && f.AddresseeId == other.Id) || (f.RequesterId == other.Id && f.AddresseeId == me), ct);
        var now = time.GetUtcNow();
        if (row is null)
        {
            db.Friendships.Add(new Friendship { RequesterId = me, AddresseeId = other.Id, CreatedAt = now });
            await db.SaveChangesAsync(ct);
            await telegram.NotifyFriendRequestAsync(other.Id, await UsernameAsync(db, me, ct), ct);
        }
        else if (row.AcceptedAt is null && row.AddresseeId == me)
        {
            row.AcceptedAt = now;
            await db.SaveChangesAsync(ct);
        }

        signals.Notify(me, other.Id);
        return await Profile(username, principal, db, ct);
    }

    /// <summary>Cancels a request, declines one, or ends a friendship. The messages stay for both.</summary>
    private static async Task<Results<NoContent, ProblemHttpResult>> Unfriend(string username, ClaimsPrincipal principal, RolehoundDbContext db, SocialSignals signals, CancellationToken ct)
    {
        var me = principal.GetUserId();
        var other = await FindAsync(db, username, me, ct);
        if (other is null)
        {
            return Problems.NotFound("Pessoa não encontrada.");
        }

        await db.Friendships.Where(f => (f.RequesterId == me && f.AddresseeId == other.Id) || (f.RequesterId == other.Id && f.AddresseeId == me)).ExecuteDeleteAsync(ct);
        signals.Notify(me, other.Id);
        return TypedResults.NoContent();
    }

    /// <summary>
    /// The conversation, newest page first in time order. <paramref name="after"/> returns only
    /// what arrived since (the open chat asks every few seconds); <paramref name="before"/> pages back.
    /// </summary>
    private static async Task<Results<Ok<MessagesResponse>, ProblemHttpResult>> Messages(
        string username, DateTimeOffset? after, DateTimeOffset? before, ClaimsPrincipal principal, RolehoundDbContext db, CancellationToken ct)
    {
        var me = principal.GetUserId();
        var other = await FindAsync(db, username, me, ct);
        if (other is null)
        {
            return Problems.NotFound("Pessoa não encontrada.");
        }

        var query = Between(db, me, other.Id);
        if (after is { } since)
        {
            query = query.Where(m => m.CreatedAt > since);
        }

        if (before is { } until)
        {
            query = query.Where(m => m.CreatedAt < until);
        }

        var page = await query.OrderByDescending(m => m.CreatedAt).Take(PageSize + 1)
            .GroupJoin(db.Jobs.AsNoTracking(), m => m.JobId, j => j.Id, (m, jobs) => new { m, jobs })
            .SelectMany(x => x.jobs.DefaultIfEmpty(), (x, j) => new { x.m, Job = j == null ? null : new SharedJob(j.Id, j.Title, j.Company, j.Location) })
            .ToListAsync(ct);
        var items = page.OrderByDescending(x => x.m.CreatedAt).Take(PageSize)
            .OrderBy(x => x.m.CreatedAt)
            .Select(x => new MessageItem(x.m.Id, x.m.SenderId == me, x.m.Body, x.Job, x.m.CreatedAt, x.m.ReadAt))
            .ToList();
        var readUpTo = await db.DirectMessages.AsNoTracking()
            .Where(m => m.SenderId == me && m.RecipientId == other.Id && m.ReadAt != null)
            .MaxAsync(m => (DateTimeOffset?)m.CreatedAt, ct);
        return TypedResults.Ok(new MessagesResponse(items, page.Count > PageSize, readUpTo));
    }

    /// <summary>The newest message with each person the signed-in one has talked to, by that person's id.</summary>
    private static async Task<Dictionary<Guid, LastMessage>> LastMessagesAsync(RolehoundDbContext db, Guid me, CancellationToken ct)
    {
        var newest = await db.DirectMessages.AsNoTracking()
            .Where(m => m.SenderId == me || m.RecipientId == me)
            .GroupBy(m => m.SenderId == me ? m.RecipientId : m.SenderId)
            .Select(g => g.OrderByDescending(m => m.CreatedAt).First())
            .ToListAsync(ct);

        return newest.ToDictionary(
            m => m.SenderId == me ? m.RecipientId : m.SenderId,
            m => new LastMessage(Preview(m.Body), m.SenderId == me, m.JobId != null, m.CreatedAt, m.ReadAt != null));
    }

    private static string Preview(string body)
    {
        var line = string.Join(' ', body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= PreviewLength ? line : string.Concat(line.AsSpan(0, PreviewLength).TrimEnd(), "...");
    }

    private static async Task<Results<Created<MessageItem>, ValidationProblem, ProblemHttpResult>> Send(
        string username, SendMessageRequest request, ClaimsPrincipal principal, RolehoundDbContext db, TelegramNotifier telegram, SocialSignals signals, TimeProvider time, CancellationToken ct)
    {
        var body = request.Body?.Trim() ?? string.Empty;
        if (body.Length > DirectMessage.MaxBody)
        {
            return Problems.Validation("body", $"A mensagem pode ter até {DirectMessage.MaxBody} caracteres.");
        }

        if (body.Length == 0 && request.JobId is null)
        {
            return Problems.Validation("body", "Escreva a mensagem.");
        }

        var me = principal.GetUserId();
        var other = await FindAsync(db, username, me, ct);
        if (other is null)
        {
            return Problems.NotFound("Pessoa não encontrada.");
        }

        if (!await AreFriendsAsync(db, me, other.Id, ct))
        {
            return Problems.Conflict("not_friends", "Vocês precisam ser amigos para trocar mensagens.");
        }

        SharedJob? shared = null;
        if (request.JobId is { } jobId)
        {
            var job = await db.Jobs.AsNoTracking().SingleOrDefaultAsync(j => j.Id == jobId, ct);
            if (job is null || !await JobAccess.Usable(db, me, jobId).AnyAsync(ct))
            {
                return Problems.NotFound("Vaga não encontrada.");
            }

            // A job pasted by hand is the person's own text, not a collected job the friend can open.
            if (job.OwnerId is not null || !await db.UserJobs.AnyAsync(u => u.UserId == other.Id && u.JobId == jobId, ct))
            {
                return Problems.Conflict("job_not_shareable", "Essa vaga foi colada à mão e fica só com você. Mande o link dela na mensagem.");
            }

            shared = new SharedJob(job.Id, job.Title, job.Company, job.Location);
        }

        var firstUnread = !await db.DirectMessages.AnyAsync(m => m.SenderId == me && m.RecipientId == other.Id && m.ReadAt == null, ct);
        var message = new DirectMessage { SenderId = me, RecipientId = other.Id, Body = body, JobId = request.JobId, CreatedAt = time.GetUtcNow() };
        db.DirectMessages.Add(message);
        await db.SaveChangesAsync(ct);
        signals.Notify(other.Id, me);

        // One Telegram notice per batch of unread messages, never the text itself.
        if (firstUnread)
        {
            await telegram.NotifyMessageAsync(other.Id, await UsernameAsync(db, me, ct), shared is not null, ct);
        }

        return TypedResults.Created($"/people/{other.UserName}/messages", new MessageItem(message.Id, true, message.Body, shared, message.CreatedAt, null));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> MarkRead(
        string username, ClaimsPrincipal principal, RolehoundDbContext db, SocialSignals signals, TimeProvider time, CancellationToken ct)
    {
        var me = principal.GetUserId();
        var other = await FindAsync(db, username, me, ct);
        if (other is null)
        {
            return Problems.NotFound("Pessoa não encontrada.");
        }

        var now = time.GetUtcNow();
        var read = await db.DirectMessages.Where(m => m.SenderId == other.Id && m.RecipientId == me && m.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(m => m.ReadAt, now), ct);
        if (read > 0)
        {
            // The friend's chat turns the checks green; the reader's other tabs drop the count.
            signals.Notify(other.Id, me);
        }

        return TypedResults.NoContent();
    }

    private static async Task<Ok<UnreadResponse>> Unread(ClaimsPrincipal principal, RolehoundDbContext db, CancellationToken ct)
    {
        var me = principal.GetUserId();
        var messages = await db.DirectMessages.CountAsync(m => m.RecipientId == me && m.ReadAt == null, ct);
        var requests = await db.Friendships.CountAsync(f => f.AddresseeId == me && f.AcceptedAt == null, ct);
        return TypedResults.Ok(new UnreadResponse(messages, requests));
    }

    /// <summary>
    /// Waits until something social changes for the person, then answers with the new version and
    /// the unread counts. Without <paramref name="since"/>, or with a version that is not the
    /// current one, it answers at once. The browser asks again right away, so one request is
    /// always waiting: new messages, read receipts and requests show up within a network trip.
    /// </summary>
    private static async Task<Ok<SocialEventsResponse>> Events(long? since, ClaimsPrincipal principal, RolehoundDbContext db, SocialSignals signals, CancellationToken ct)
    {
        var me = principal.GetUserId();
        var version = since is { } known ? await signals.WaitAsync(me, known, EventsWait, ct) : signals.Version(me);
        var unread = await Unread(principal, db, ct);
        return TypedResults.Ok(new SocialEventsResponse(version, unread.Value!.Messages, unread.Value.Requests));
    }

    private static async Task<Ok<PublicProfileResponse>> MySettings(ClaimsPrincipal principal, RolehoundDbContext db, CancellationToken ct)
    {
        var me = principal.GetUserId();
        var settings = await db.PublicProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == me, ct);
        return TypedResults.Ok(await SettingsResponseAsync(db, me, settings, ct));
    }

    private static async Task<Ok<PublicProfileResponse>> SaveSettings(PublicProfileSettings request, ClaimsPrincipal principal, RolehoundDbContext db, TimeProvider time, CancellationToken ct)
    {
        var me = principal.GetUserId();
        var settings = await db.PublicProfiles.SingleOrDefaultAsync(p => p.UserId == me, ct);
        if (settings is null)
        {
            settings = new PublicProfile { UserId = me };
            db.PublicProfiles.Add(settings);
        }

        settings.ShowName = request.ShowName;
        settings.ShowHeadline = request.ShowHeadline;
        settings.ShowLocation = request.ShowLocation;
        settings.ShowSkills = request.ShowSkills;
        settings.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(await SettingsResponseAsync(db, me, settings, ct));
    }

    /// <summary>The settings, and the profile as someone who is not a friend sees it now.</summary>
    private static async Task<PublicProfileResponse> SettingsResponseAsync(RolehoundDbContext db, Guid me, PublicProfile? settings, CancellationToken ct)
    {
        var username = await db.Users.Where(u => u.Id == me).Select(u => u.UserName).SingleAsync(ct);
        var dossier = (await LatestDossiersAsync(db, [me], ct)).GetValueOrDefault(me);
        var values = new PublicProfileSettings(settings?.ShowName ?? false, settings?.ShowHeadline ?? false, settings?.ShowLocation ?? false, settings?.ShowSkills ?? false);
        return new PublicProfileResponse(values, View(username!, dossier, settings, Relation.None));
    }

    /// <summary>Active people who finished onboarding: the only ones others can find.</summary>
    private static IQueryable<User> People(RolehoundDbContext db) =>
        db.Users.AsNoTracking().Where(u => u.IsActive && u.OnboardingCompletedAt != null && u.UserName != null);

    private static Task<User?> FindAsync(RolehoundDbContext db, string username, Guid me, CancellationToken ct)
    {
        var normalized = username.Trim().ToUpperInvariant();
        return People(db).SingleOrDefaultAsync(u => u.NormalizedUserName == normalized && u.Id != me, ct);
    }

    private static IQueryable<DirectMessage> Between(RolehoundDbContext db, Guid me, Guid other) =>
        db.DirectMessages.AsNoTracking().Where(m => (m.SenderId == me && m.RecipientId == other) || (m.SenderId == other && m.RecipientId == me));

    internal static Task<bool> AreFriendsAsync(RolehoundDbContext db, Guid a, Guid b, CancellationToken ct) =>
        db.Friendships.AnyAsync(f => f.AcceptedAt != null && ((f.RequesterId == a && f.AddresseeId == b) || (f.RequesterId == b && f.AddresseeId == a)), ct);

    private static async Task<Dictionary<Guid, string>> RelationsAsync(RolehoundDbContext db, Guid me, IReadOnlyCollection<Guid> others, CancellationToken ct)
    {
        var rows = await db.Friendships.AsNoTracking()
            .Where(f => (f.RequesterId == me && others.Contains(f.AddresseeId)) || (f.AddresseeId == me && others.Contains(f.RequesterId)))
            .ToListAsync(ct);
        return rows.ToDictionary(
            f => f.RequesterId == me ? f.AddresseeId : f.RequesterId,
            f => f.AcceptedAt is not null ? Relation.Friends : f.RequesterId == me ? Relation.Sent : Relation.Received);
    }

    private static async Task<Dictionary<Guid, JsonObject>> LatestDossiersAsync(RolehoundDbContext db, IReadOnlyCollection<Guid> users, CancellationToken ct)
    {
        var rows = await db.DossierVersions.AsNoTracking()
            .Where(d => users.Contains(d.UserId) && d.Number == db.DossierVersions.Where(x => x.UserId == d.UserId).Max(x => x.Number))
            .Select(d => new { d.UserId, d.Content })
            .ToListAsync(ct);
        var result = new Dictionary<Guid, JsonObject>();
        foreach (var row in rows)
        {
            try
            {
                if (JsonNode.Parse(row.Content) is JsonObject content)
                {
                    result[row.UserId] = content;
                }
            }
            catch (JsonException)
            {
                // A Dossier that no longer parses shows nothing, never an error to someone else.
            }
        }

        return result;
    }

    /// <summary>Builds what the viewer may see. Friends see everything; the rest, only what was chosen.</summary>
    private static PersonProfile View(string username, JsonObject? dossier, PublicProfile? settings, string relation)
    {
        var friends = relation == Relation.Friends;
        var person = dossier?["person"] as JsonObject;
        var name = friends || settings?.ShowName == true ? Text(person?["name"]) : null;
        var headline = friends || settings?.ShowHeadline == true ? Text(person?["headline"]?["pt"]) ?? Text(person?["headline"]?["en"]) : null;
        var location = friends || settings?.ShowLocation == true ? Text(person?["location"]) : null;
        var skills = friends || settings?.ShowSkills == true
            ? (dossier?["skills"] as JsonArray ?? []).Select(s => Text(s?["name"])).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxSkills).ToList()
            : [];
        return new PersonProfile(username, name, headline, location, skills, relation);
    }

    private static string? Text(JsonNode? node)
    {
        if (node is not JsonValue value || !value.TryGetValue<string>(out var text))
        {
            return null;
        }

        text = text.Trim();
        return text.Length == 0 ? null : text;
    }

    private static async Task<string> UsernameAsync(RolehoundDbContext db, Guid me, CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => u.Id == me).Select(u => u.UserName).SingleAsync(ct) ?? "alguém";
}
