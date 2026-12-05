using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rolehound.Api.Features.Accounts;
using Rolehound.Api.Features.Collection;
using Rolehound.Api.Features.Jobs;
using Rolehound.Api.Features.ScoreProfiles;
using Rolehound.Api.Infrastructure.Persistence;
using Rolehound.Api.Tests.Infrastructure;
using Rolehound.Connectors;

namespace Rolehound.Api.Tests.Jobs;

public sealed class JobsTests(ApiFactory factory) : ApiTest(factory)
{
    private static readonly ProfileDocument PythonProfile = new(
        [new ProfileGroup("Stack", 12, ["python"], Stack: true), new ProfileGroup("Nível", 10, ["junior"])],
        25,
        [],
        []);

    [Fact]
    public async Task People_see_only_jobs_their_profile_matches_with_highlights_first_by_score()
    {
        var ana = await OnboardedAsync("ana@exemplo.test");
        await CollectAsync(
            FakeJobSource.Job("1", "Desenvolvedor Python Júnior"),
            FakeJobSource.Job("2", "Analista Python"),
            FakeJobSource.Job("3", "Recepcionista"));

        using var browser = await SignedInAsync("ana@exemplo.test");
        var all = await ListAsync(browser, "all");
        var highlights = await ListAsync(browser, "highlights");

        Assert.Equal(2, all.Total);
        Assert.DoesNotContain(all.Items, j => j.Title == "Recepcionista");
        Assert.Equal("Desenvolvedor Python Júnior", Assert.Single(highlights.Items).Title);
        Assert.Equal(new JobCounts(2, 1, 0, 0), all.Counts);
        Assert.Contains("python", highlights.Items[0].Tags);
        _ = ana;
    }

    [Fact]
    public async Task Jobs_that_arrive_after_the_previous_visit_are_new()
    {
        var ana = await OnboardedAsync("ana@exemplo.test");
        await CollectAsync(FakeJobSource.Job("1", "Dev Python"));
        using var browser = await SignedInAsync("ana@exemplo.test");
        Assert.False((await ListAsync(browser, "all")).Items.Single().IsNew);

        await EndVisitAsync(ana.Id);
        await CollectAsync(FakeJobSource.Job("1", "Dev Python"), FakeJobSource.Job("2", "Dev Python Pleno"));

        var list = await ListAsync(browser, "all");
        Assert.True(list.Items.Single(j => j.Title == "Dev Python Pleno").IsNew);
        Assert.False(list.Items.Single(j => j.Title == "Dev Python").IsNew);
        Assert.Equal(1, list.Counts.New);
        Assert.Equal("Dev Python Pleno", list.Items[0].Title);
    }

    [Fact]
    public async Task Archiving_needs_a_reason_moves_the_job_for_that_person_only_and_can_be_undone()
    {
        await OnboardedAsync("ana@exemplo.test");
        await OnboardedAsync("bia@exemplo.test");
        await CollectAsync(FakeJobSource.Job("1", "Dev Python"));
        using var ana = await SignedInAsync("ana@exemplo.test");
        var id = (await ListAsync(ana, "all")).Items.Single().Id;

        Assert.Equal(HttpStatusCode.BadRequest, (await ana.PutAsJsonAsync($"/jobs/{id}/archive", new { reason = "boring" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ana.PutAsJsonAsync($"/jobs/{id}/archive", new { reason = "compensation", note = "Salário baixo" }, Ct)).StatusCode);

        Assert.Empty((await ListAsync(ana, "all")).Items);
        Assert.Equal("compensation", Assert.Single((await ListAsync(ana, "archived")).Items).ArchiveReason);
        var detail = await ReadAsync<JobDetailResponse>(await ana.GetAsync(new Uri($"/jobs/{id}", UriKind.Relative), Ct));
        Assert.Equal("Salário baixo", detail.ArchiveNote);

        using (var bia = await SignedInAsync("bia@exemplo.test"))
        {
            Assert.Single((await ListAsync(bia, "all")).Items);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await ana.DeleteAsync(new Uri($"/jobs/{id}/archive", UriKind.Relative), Ct)).StatusCode);
        Assert.Single((await ListAsync(ana, "all")).Items);
    }

    [Fact]
    public async Task Jobs_closed_at_the_source_go_to_archived()
    {
        await OnboardedAsync("ana@exemplo.test");
        await CollectAsync(FakeJobSource.Job("1", "Dev Python"));
        await CollectAsync();

        using var browser = await SignedInAsync("ana@exemplo.test");
        Assert.True(Assert.Single((await ListAsync(browser, "archived")).Items).ClosedAtSource);
    }

    [Fact]
    public async Task A_search_job_outside_the_profile_is_not_found()
    {
        await OnboardedAsync("ana@exemplo.test");
        await CollectAsync(FakeJobSource.Job("3", "Recepcionista"));
        Guid id;
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RolehoundDbContext>();
            id = await db.Jobs.Select(j => j.Id).SingleAsync(Ct);

            // Company pages show every job; a general search only shows what matches.
            await db.SourceTargets.ExecuteUpdateAsync(s => s.SetProperty(t => t.Kind, TargetKind.Search), Ct);
        }

        using var browser = await SignedInAsync("ana@exemplo.test");
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(new Uri($"/jobs/{id}", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.PutAsJsonAsync($"/jobs/{id}/archive", new { reason = "other" }, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_link_without_connector_needs_the_pasted_text_and_joins_the_list_even_without_a_match()
    {
        await OnboardedAsync("ana@exemplo.test");
        using var browser = await SignedInAsync("ana@exemplo.test");

        var bare = await browser.PostAsJsonAsync("/jobs/links", new { url = "https://www.linkedin.com/jobs/view/123" }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, bare.StatusCode);
        Assert.Equal("link_needs_text", await ProblemCodeAsync(bare));

        var request = new { url = "https://www.linkedin.com/jobs/view/123#topo", title = "Contador", company = "Exemplo", description = "Contabilidade geral." };
        var created = await browser.PostAsJsonAsync("/jobs/links", request, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var added = await ReadAsync<AddJobLinkResponse>(created);
        Assert.False(added.Fetched);

        var again = await browser.PostAsJsonAsync("/jobs/links", request with { url = "https://www.linkedin.com/jobs/view/123" }, Ct);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        var job = Assert.Single((await ListAsync(browser, "all")).Items);
        Assert.Equal("link", job.Source);
        Assert.Equal(added.Id, job.Id);
    }

    [Fact]
    public async Task A_pasted_job_is_seen_only_by_the_person_who_pasted_it()
    {
        await OnboardedAsync("ana@exemplo.test");
        await OnboardedAsync("bia@exemplo.test");
        var request = new { url = "https://www.linkedin.com/jobs/view/555", title = "Dev Python", company = "Exemplo", description = "Python e Django." };
        using var ana = await SignedInAsync("ana@exemplo.test");
        var anaJob = await ReadAsync<AddJobLinkResponse>(await ana.PostAsJsonAsync("/jobs/links", request, Ct));

        using var bia = await SignedInAsync("bia@exemplo.test");
        Assert.Empty((await ListAsync(bia, "all")).Items);
        Assert.Equal(HttpStatusCode.NotFound, (await bia.GetAsync(new Uri($"/jobs/{anaJob.Id}", UriKind.Relative), Ct)).StatusCode);

        // The same link pasted by someone else is their own job, with their own text.
        var biaJob = await ReadAsync<AddJobLinkResponse>(await bia.PostAsJsonAsync("/jobs/links", request with { title = "Outro título" }, Ct));
        Assert.NotEqual(anaJob.Id, biaJob.Id);
        Assert.Equal("Dev Python", Assert.Single((await ListAsync(ana, "all")).Items).Title);
    }

    [Fact]
    public async Task A_link_with_connector_is_fetched_and_brings_a_deleted_job_back()
    {
        await OnboardedAsync("ana@exemplo.test");
        await AddTargetAsync();
        Factory.JobSource.Lists("exemplo", FakeJobSource.Job("7", "Recepcionista"));
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RolehoundDbContext>();
            db.JobTombstones.Add(new JobTombstone { Source = JobSource.Greenhouse, ExternalId = "7", LastListedAt = DateTimeOffset.UtcNow, DeletedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
        }

        using var browser = await SignedInAsync("ana@exemplo.test");
        var response = await browser.PostAsJsonAsync("/jobs/links", new { url = "https://example.test/exemplo/jobs/7" }, Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True((await ReadAsync<AddJobLinkResponse>(response)).Fetched);
        Assert.Equal("Recepcionista", Assert.Single((await ListAsync(browser, "all")).Items).Title);
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RolehoundDbContext>();
            Assert.False(await db.JobTombstones.AnyAsync(Ct));
            Assert.NotNull((await db.Jobs.SingleAsync(Ct)).TargetId);
        }

        var gone = await browser.PostAsJsonAsync("/jobs/links", new { url = "https://example.test/exemplo/jobs/8" }, Ct);
        Assert.Equal("job_not_found", await ProblemCodeAsync(gone));
    }

    [Fact]
    public async Task Search_ignores_accents_and_case()
    {
        await OnboardedAsync("ana@exemplo.test");
        await CollectAsync(FakeJobSource.Job("1", "Dev Python de Segurança"), FakeJobSource.Job("2", "Analista Python"));

        using var browser = await SignedInAsync("ana@exemplo.test");
        Assert.Equal("Dev Python de Segurança", Assert.Single((await ListAsync(browser, "all", "&q=SEGURANCA")).Items).Title);
        Assert.Equal(2, (await ListAsync(browser, "all", "&q=empresa exemplo")).Items.Count);
    }

    [Fact]
    public async Task Search_and_filters_narrow_the_list()
    {
        await OnboardedAsync("ana@exemplo.test");
        await CollectAsync(
            FakeJobSource.Job("1", "Dev Python", "Trabalho 100% remoto."),
            FakeJobSource.Job("2", "Analista Python", "Presencial em São Paulo."));

        using var browser = await SignedInAsync("ana@exemplo.test");
        Assert.Equal("Analista Python", Assert.Single((await ListAsync(browser, "all", "&q=analista")).Items).Title);
        Assert.Equal("Dev Python", Assert.Single((await ListAsync(browser, "all", "&workMode=remote")).Items).Title);
        Assert.Empty((await ListAsync(browser, "all", "&q=%25")).Items);
    }

    [Fact]
    public async Task The_city_filter_lists_the_cities_of_the_view_and_ignores_accents()
    {
        await OnboardedAsync("ana@exemplo.test");
        await CollectAsync(
            FakeJobSource.Job("1", "Dev Python") with { Location = "São Paulo, SP, BR" },
            FakeJobSource.Job("2", "Analista Python") with { Location = "Sao Paulo, São Paulo" },
            FakeJobSource.Job("3", "Engenheiro Python") with { Location = "Campinas, SP, BR" },
            FakeJobSource.Job("4", "Python Backend") with { Location = "BR" });

        using var browser = await SignedInAsync("ana@exemplo.test");
        var all = await ListAsync(browser, "all", string.Empty);
        Assert.Equal([new JobCity("São Paulo", 2), new JobCity("Campinas", 1)], all.Cities);

        var saoPaulo = await ListAsync(browser, "all", "&city=sao paulo");
        Assert.Equal(["Analista Python", "Dev Python"], saoPaulo.Items.Select(j => j.Title).Order().ToList());
        Assert.Equal("Engenheiro Python", Assert.Single((await ListAsync(browser, "all", "&city=Campinas")).Items).Title);
        Assert.Empty((await ListAsync(browser, "all", "&city=Camp")).Items);
    }

    [Fact]
    public async Task Admins_collect_one_source_on_its_own_and_hear_when_it_ends()
    {
        await CreateUserAsync("rafael@exemplo.test", UserRole.Admin);
        await AddTargetAsync();
        Factory.JobSource.Lists("exemplo", FakeJobSource.Job("1", "Dev Python"));
        using var admin = await SignedInAsync("rafael@exemplo.test");
        Guid id;
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            id = await scope.ServiceProvider.GetRequiredService<RolehoundDbContext>().SourceTargets.Select(t => t.Id).SingleAsync(Ct);
        }

        var run = new Uri($"/admin/sources/{id}/run", UriKind.Relative);
        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync(run, null, Ct)).StatusCode);

        var notified = await WaitForAsync(admin, "collection");
        Assert.Contains("lida: 1 vaga nova", notified.Title, StringComparison.Ordinal);
        Assert.Equal("run_too_soon", await ProblemCodeAsync(await admin.PostAsync(run, null, Ct)));
        Assert.Equal("not_found", await ProblemCodeAsync(await admin.PostAsync(new Uri($"/admin/sources/{Guid.NewGuid()}/run", UriKind.Relative), null, Ct)));
    }

    [Fact]
    public async Task Admins_run_collection_by_hand_at_most_every_15_minutes()
    {
        await CreateUserAsync("rafael@exemplo.test", UserRole.Admin);
        await AddTargetAsync();
        using var admin = await SignedInAsync("rafael@exemplo.test");

        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync(new Uri("/admin/sources/run", UriKind.Relative), null, Ct)).StatusCode);
        var again = await admin.PostAsync(new Uri("/admin/sources/run", UriKind.Relative), null, Ct);
        var code = await ProblemCodeAsync(again);
        Assert.True(code is "run_in_progress" or "run_too_soon", code);

        // The collection runs in the background; the person who asked hears when it ends.
        var notified = await WaitForAsync(admin, "collection");
        Assert.StartsWith("Coleta terminou", notified.Title, StringComparison.Ordinal);
        Assert.Equal("run_too_soon", await ProblemCodeAsync(await admin.PostAsync(new Uri("/admin/sources/run", UriKind.Relative), null, Ct)));

        var collections = await ReadAsync<List<CollectionBatchResponse>>(await admin.GetAsync(new Uri("/admin/sources/collections", UriKind.Relative), Ct));
        var collection = Assert.Single(collections);
        Assert.DoesNotContain((await admin.GetFromJsonAsync<List<Rolehound.Api.Features.Notifications.Notification>>("/notifications", Ct))!, n => n.Kind == "collection");
        Assert.Equal(1, collection.Targets);
        Assert.Equal(collection.Targets, collection.Changes.Count + collection.Unchanged);

        var status = await ReadAsync<SourcesStatusResponse>(await admin.GetAsync(new Uri("/admin/sources/status", UriKind.Relative), Ct));
        Assert.NotNull(status.ManualAvailableAt);
        Assert.True(status.NextScheduledAt > DateTimeOffset.UtcNow);
    }

    private static async Task<Rolehound.Api.Features.Notifications.Notification> WaitForAsync(HttpClient browser, string kind)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var found = (await browser.GetFromJsonAsync<List<Rolehound.Api.Features.Notifications.Notification>>("/notifications", Ct))!.FirstOrDefault(n => n.Kind == kind);
            if (found is not null)
            {
                return found;
            }

            await Task.Delay(100, Ct);
        }

        throw new TimeoutException($"No {kind} notification.");
    }

    private async Task<User> OnboardedAsync(string email)
    {
        var user = await CreateUserAsync(email);
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RolehoundDbContext>();
        db.ScoreProfiles.Add(new UserScoreProfile { UserId = user.Id, Document = JsonSerializer.Serialize(PythonProfile, ScoreProfileEndpoints.Json), UpdatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(Ct);
        return user;
    }

    private async Task AddTargetAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RolehoundDbContext>();
        if (!await db.SourceTargets.AnyAsync(Ct))
        {
            db.SourceTargets.Add(new SourceTarget { Source = JobSource.Greenhouse, Key = "exemplo", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
        }
    }

    private async Task CollectAsync(params CollectedJob[] jobs)
    {
        await AddTargetAsync();
        Factory.JobSource.Lists("exemplo", jobs);
        using var client = Factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/tasks/collect");
        request.Headers.Add("X-Task-Key", ApiFactory.TaskKey);
        (await client.SendAsync(request, Ct)).EnsureSuccessStatusCode();
    }

    private async Task EndVisitAsync(Guid userId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RolehoundDbContext>();
        var past = DateTimeOffset.UtcNow.AddMinutes(-30);
        await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.LastActivityAt, past), Ct);
        await db.UserJobs.Where(u => u.UserId == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.FirstScoredAt, past.AddMinutes(-1)), Ct);
        await db.Jobs.ExecuteUpdateAsync(s => s.SetProperty(j => j.OpenedAt, past.AddMinutes(-1)), Ct);
    }

    private static async Task<JobListResponse> ListAsync(HttpClient browser, string view, string extra = "") =>
        await ReadAsync<JobListResponse>(await browser.GetAsync(new Uri($"/jobs?view={view}{extra}", UriKind.Relative), Ct));
}
