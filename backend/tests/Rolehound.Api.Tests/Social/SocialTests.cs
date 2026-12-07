using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rolehound.Api.Features.Dossier;
using Rolehound.Api.Features.Jobs;
using Rolehound.Api.Features.Social;
using Rolehound.Api.Infrastructure.Persistence;
using Rolehound.Api.Tests.Infrastructure;
using Rolehound.Connectors;

namespace Rolehound.Api.Tests.Social;

public sealed class SocialTests(ApiFactory factory) : ApiTest(factory)
{
    [Fact]
    public async Task A_profile_shows_only_what_was_chosen_until_people_are_friends()
    {
        var (ana, bia, _) = await PairAsync();

        var hidden = await ReadAsync<PersonProfile>(await bia.GetAsync(new Uri("/people/ana", UriKind.Relative), Ct));
        Assert.Null(hidden.Name);
        Assert.Empty(hidden.Skills);
        Assert.Equal(Relation.None, hidden.Relation);

        var saved = await ReadAsync<PublicProfileResponse>(await ana.PutAsJsonAsync("/profile/public", new PublicProfileSettings(ShowName: true, ShowHeadline: false, ShowLocation: false, ShowSkills: true), Ct));
        Assert.NotNull(saved.Preview.Name);
        var chosen = await ReadAsync<PersonProfile>(await bia.GetAsync(new Uri("/people/ana", UriKind.Relative), Ct));
        Assert.NotNull(chosen.Name);
        Assert.NotEmpty(chosen.Skills);
        Assert.Null(chosen.Headline);

        await BefriendAsync(ana, bia);
        var friend = await ReadAsync<PersonProfile>(await bia.GetAsync(new Uri("/people/ana", UriKind.Relative), Ct));
        Assert.Equal(Relation.Friends, friend.Relation);
        Assert.NotNull(friend.Headline);

        Assert.Equal(HttpStatusCode.NotFound, (await bia.GetAsync(new Uri("/people/ninguem", UriKind.Relative), Ct)).StatusCode);
        ana.Dispose();
        bia.Dispose();
    }

    [Fact]
    public async Task A_request_waits_for_the_other_person_and_either_side_can_end_it()
    {
        var (ana, bia, _) = await PairAsync();

        var asked = await ReadAsync<PersonProfile>(await ana.PostAsync(new Uri("/people/bia/friendship", UriKind.Relative), null, Ct));
        Assert.Equal(Relation.Sent, asked.Relation);
        Assert.Equal(1, (await ReadAsync<UnreadResponse>(await bia.GetAsync(new Uri("/social/unread", UriKind.Relative), Ct))).Requests);
        var list = await ReadAsync<List<PersonSummary>>(await bia.GetAsync(new Uri("/people", UriKind.Relative), Ct));
        Assert.Equal(Relation.Received, list.Single(p => p.Username == "ana").Relation);

        Assert.Equal(HttpStatusCode.Conflict, (await ana.PostAsJsonAsync("/people/bia/messages", new { body = "Oi" }, Ct)).StatusCode);

        var accepted = await ReadAsync<PersonProfile>(await bia.PostAsync(new Uri("/people/ana/friendship", UriKind.Relative), null, Ct));
        Assert.Equal(Relation.Friends, accepted.Relation);

        Assert.Equal(HttpStatusCode.NoContent, (await ana.DeleteAsync(new Uri("/people/bia/friendship", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(Relation.None, (await ReadAsync<PersonProfile>(await bia.GetAsync(new Uri("/people/ana", UriKind.Relative), Ct))).Relation);
        ana.Dispose();
        bia.Dispose();
    }

    [Fact]
    public async Task Friends_exchange_messages_and_a_shared_job_opens_for_the_friend()
    {
        var (ana, bia, jobId) = await PairAsync();
        Assert.Equal(0, (await ReadAsync<PersonProfile>(await ana.GetAsync(new Uri("/people/bia", UriKind.Relative), Ct))).Friends);
        await BefriendAsync(ana, bia);
        Assert.Equal(1, (await ReadAsync<PersonProfile>(await ana.GetAsync(new Uri("/people/bia", UriKind.Relative), Ct))).Friends);

        Assert.Equal(HttpStatusCode.NotFound, (await bia.GetAsync(new Uri($"/jobs/{jobId}", UriKind.Relative), Ct)).StatusCode);

        var sent = await ana.PostAsJsonAsync("/people/bia/messages", new { body = "Olha essa", jobId }, Ct);
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        Assert.Equal(1, (await ReadAsync<UnreadResponse>(await bia.GetAsync(new Uri("/social/unread", UriKind.Relative), Ct))).Messages);

        var chat = await ReadAsync<MessagesResponse>(await bia.GetAsync(new Uri("/people/ana/messages", UriKind.Relative), Ct));
        var message = Assert.Single(chat.Items);
        Assert.False(message.Mine);
        Assert.Equal("Olha essa", message.Body);
        Assert.Equal(jobId, message.Job!.Id);
        Assert.Equal(HttpStatusCode.OK, (await bia.GetAsync(new Uri($"/jobs/{jobId}", UriKind.Relative), Ct)).StatusCode);

        var since = Uri.EscapeDataString(message.CreatedAt.ToString("O"));
        Assert.Empty((await ReadAsync<MessagesResponse>(await bia.GetAsync(new Uri($"/people/ana/messages?after={since}", UriKind.Relative), Ct))).Items);

        var unseen = await ReadAsync<List<PersonSummary>>(await ana.GetAsync(new Uri("/people", UriKind.Relative), Ct));
        var last = unseen.Single(p => p.Username == "bia").Last!;
        Assert.True(last.Mine);
        Assert.True(last.HasJob);
        Assert.Equal("Olha essa", last.Text);
        Assert.False(last.Read);
        Assert.Null((await ReadAsync<MessagesResponse>(await ana.GetAsync(new Uri("/people/bia/messages", UriKind.Relative), Ct))).ReadUpTo);

        Assert.Equal(HttpStatusCode.NoContent, (await bia.PostAsync(new Uri("/people/ana/messages/read", UriKind.Relative), null, Ct)).StatusCode);
        Assert.Equal(0, (await ReadAsync<UnreadResponse>(await bia.GetAsync(new Uri("/social/unread", UriKind.Relative), Ct))).Messages);
        Assert.True((await ReadAsync<List<PersonSummary>>(await ana.GetAsync(new Uri("/people", UriKind.Relative), Ct))).Single(p => p.Username == "bia").Last!.Read);
        Assert.Equal(message.CreatedAt, (await ReadAsync<MessagesResponse>(await ana.GetAsync(new Uri("/people/bia/messages", UriKind.Relative), Ct))).ReadUpTo);

        Assert.Equal(HttpStatusCode.BadRequest, (await bia.PostAsJsonAsync("/people/ana/messages", new { body = " " }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await bia.PostAsJsonAsync("/people/ana/messages", new { body = new string('x', 2_001) }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bia.PostAsJsonAsync("/people/ana/messages", new { jobId = Guid.NewGuid() }, Ct)).StatusCode);
        ana.Dispose();
        bia.Dispose();
    }

    [Fact]
    public async Task A_waiting_events_request_answers_as_soon_as_a_message_arrives()
    {
        var (ana, bia, _) = await PairAsync();
        await BefriendAsync(ana, bia);

        var now = await ReadAsync<SocialEventsResponse>(await bia.GetAsync(new Uri("/social/events", UriKind.Relative), Ct));
        Assert.Equal(0, now.Messages);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var waiting = bia.GetAsync(new Uri($"/social/events?since={now.Version}", UriKind.Relative), Ct);
        await Task.Delay(200, Ct);
        Assert.False(waiting.IsCompleted);
        (await ana.PostAsJsonAsync("/people/bia/messages", new { body = "Oi" }, Ct)).EnsureSuccessStatusCode();

        var changed = await ReadAsync<SocialEventsResponse>(await waiting);
        Assert.True(clock.Elapsed < SocialEndpoints.EventsWait);
        Assert.NotEqual(now.Version, changed.Version);
        Assert.Equal(1, changed.Messages);

        // A version the server does not hold, as after a restart, answers at once.
        var stale = await ReadAsync<SocialEventsResponse>(await bia.GetAsync(new Uri("/social/events?since=1", UriKind.Relative), Ct));
        Assert.Equal(changed.Version, stale.Version);
        ana.Dispose();
        bia.Dispose();
    }

    private static async Task BefriendAsync(HttpClient ana, HttpClient bia)
    {
        (await ana.PostAsync(new Uri("/people/bia/friendship", UriKind.Relative), null, Ct)).EnsureSuccessStatusCode();
        (await bia.PostAsync(new Uri("/people/ana/friendship", UriKind.Relative), null, Ct)).EnsureSuccessStatusCode();
    }

    /// <summary>Two onboarded people with a Dossier each, and a job relevant to ana only.</summary>
    private async Task<(HttpClient Ana, HttpClient Bia, Guid JobId)> PairAsync()
    {
        var ana = await CreateUserAsync("ana@exemplo.test");
        var bia = await CreateUserAsync("bia@exemplo.test");
        var job = new Job
        {
            Source = JobSource.Greenhouse,
            ExternalId = "1",
            Title = "Dev Python",
            Company = "Exemplo",
            Location = "São Paulo, SP",
            Description = "Vaga de Python.",
            Url = "https://boards.greenhouse.io/exemplo/jobs/1",
            FirstSeenAt = DateTimeOffset.UtcNow,
            OpenedAt = DateTimeOffset.UtcNow,
            LastSeenAt = DateTimeOffset.UtcNow,
        };
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RolehoundDbContext>();
            foreach (var user in new[] { ana, bia })
            {
                db.DossierVersions.Add(new DossierVersion { UserId = user.Id, Number = 1, SchemaVersion = 1, Content = SampleDossier.Valid, CreatedAt = DateTimeOffset.UtcNow });
            }

            db.Jobs.Add(job);
            db.UserJobs.Add(new UserJob { UserId = ana.Id, JobId = job.Id, Score = 40, IsRelevant = true, FirstScoredAt = DateTimeOffset.UtcNow, ScoredAt = DateTimeOffset.UtcNow });
            db.UserJobs.Add(new UserJob { UserId = bia.Id, JobId = job.Id, Score = 0, IsRelevant = false, FirstScoredAt = DateTimeOffset.UtcNow, ScoredAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
        }

        return (await SignedInAsync("ana@exemplo.test"), await SignedInAsync("bia@exemplo.test"), job.Id);
    }
}
