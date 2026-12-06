using System.Text;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rolehound.Api.Features.Funnel;
using Rolehound.Api.Infrastructure;
using Rolehound.Api.Infrastructure.Persistence;
using Rolehound.Scoring;

namespace Rolehound.Api.Features.Telegram;

/// <summary>
/// The messages Rolehound sends (PRD 11). They carry what the job posting says
/// (title, company, place, work mode, seniority), the score and links to
/// Rolehound only; never Dossier data (FR-NOT-04). Messages about jobs open
/// with the Rolehound banner.
/// </summary>
public sealed partial class TelegramNotifier(RolehoundDbContext db, TelegramClient telegram, IOptions<TelegramOptions> options, IOptions<WebOptions> web, TimeProvider time)
{
    public const int MaxJobsPerMessage = 10;

    private const int TitleMax = 150;
    private const int CompanyMax = 80;
    private const int CardTitleMax = 80;
    private const int PlaceMax = 40;
    private const int JobsPerCompany = 3;

    /// <summary>Telegram's limit for a photo caption, in visible characters.</summary>
    private const int CaptionMax = 1024;

    /// <summary>Room kept for the closing line ("E mais 4 no Rolehound.").</summary>
    private const int FooterRoom = 60;

    /// <summary>Served by the web app. A new picture gets a new name: Telegram keeps what it fetched from a URL.</summary>
    private const string BannerPath = "/telegram/banner-v1.png";

    private static readonly System.Globalization.CultureInfo Br = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>FR-NOT-02: after a run, one message per person with new highlights, best score first.</summary>
    public async Task NotifyHighlightsAsync(IReadOnlyCollection<Guid> jobIds, CancellationToken ct)
    {
        if (!options.Value.Enabled || jobIds.Count == 0)
        {
            return;
        }

        var links = await ActiveLinks.AsNoTracking().ToListAsync(ct);
        foreach (var link in links)
        {
            var jobs = await db.UserJobs.AsNoTracking()
                .Where(u => u.UserId == link.UserId && jobIds.Contains(u.JobId) && u.IsHighlight && u.ArchivedAt == null)
                .Where(u => !db.Applications.Any(a => a.UserId == link.UserId && a.JobId == u.JobId))
                .Join(db.Jobs.AsNoTracking(), u => u.JobId, j => j.Id, (u, j) => new { j.Id, j.Title, j.Company, j.Location, j.WorkMode, j.Seniority, u.Score })
                .OrderByDescending(j => j.Score)
                .ToListAsync(ct);
            if (jobs.Count == 0)
            {
                continue;
            }

            var header = $"<b>{(jobs.Count == 1 ? "1 destaque novo para você" : $"{jobs.Count} destaques novos para você")}</b>";
            var blocks = new List<string>();
            var buttons = new List<IReadOnlyList<TelegramButton>>();
            foreach (var job in jobs.Take(MaxJobsPerMessage))
            {
                var number = blocks.Count + 1;
                var block = $"<b>{number}.</b> {JobLink(job.Id, job.Title)}\n{Facts(job.Company, job.Location, job.WorkMode, job.Seniority)}<b>{job.Score} pontos</b>";
                if (!Fits(header, blocks, block))
                {
                    break;
                }

                blocks.Add(block);
                buttons.Add([
                    new TelegramButton($"{number}. Abrir", Url: $"{BaseUrl}/vagas/{job.Id}"),
                    new TelegramButton($"{number}. Sem interesse", CallbackData: $"archive:{job.Id:N}"),
                ]);
            }

            var rest = jobs.Count - blocks.Count;
            buttons.Add([new TelegramButton("Ver todas no Rolehound", Url: $"{BaseUrl}/vagas")]);
            await SendCardAsync(link.ChatId, Compose(header, blocks, rest > 0 ? $"<i>E mais {rest} no Rolehound.</i>" : null), buttons, ct);
        }
    }

    /// <summary>After a run, one message per person listing the followed companies with new jobs that match them.</summary>
    public async Task NotifyCompaniesAsync(IReadOnlyCollection<Guid> jobIds, CancellationToken ct)
    {
        if (!options.Value.Enabled || jobIds.Count == 0)
        {
            return;
        }

        var links = await ActiveLinks.AsNoTracking().ToListAsync(ct);
        foreach (var link in links)
        {
            var followed = db.CompanyAlerts.Where(a => a.UserId == link.UserId).Select(a => a.TargetId);
            var rows = await db.UserJobs.AsNoTracking()
                .Where(u => u.UserId == link.UserId && jobIds.Contains(u.JobId) && u.IsRelevant && u.Score > 0 && u.ArchivedAt == null)
                .Where(u => !db.Applications.Any(a => a.UserId == link.UserId && a.JobId == u.JobId))
                .Join(db.Jobs.AsNoTracking(), u => u.JobId, j => j.Id, (u, j) => new { j, u.Score })
                .Where(r => r.j.TargetId != null && followed.Contains(r.j.TargetId.Value))
                .Select(r => new { TargetId = r.j.TargetId!.Value, r.j.Company, r.j.Id, r.j.Title, r.Score })
                .ToListAsync(ct);
            if (rows.Count == 0)
            {
                continue;
            }

            var ids = rows.Select(r => r.TargetId).Distinct().ToList();
            var labels = await db.SourceTargets.AsNoTracking().Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Label, ct);
            var companies = rows.GroupBy(r => r.TargetId)
                .Select(g =>
                {
                    var search = g.GroupBy(r => r.Company).OrderByDescending(c => c.Count()).First().Key;
                    var best = g.OrderByDescending(r => r.Score).Select(r => (r.Id, r.Title, r.Score)).ToList();
                    return (Name: labels.GetValueOrDefault(g.Key) ?? search, TargetId: g.Key, Jobs: best);
                })
                .OrderByDescending(c => c.Jobs.Count)
                .ToList();

            const string header = "<b>Novidades das empresas que você segue</b>";
            var blocks = new List<string>();
            var buttons = new List<IReadOnlyList<TelegramButton>>();
            foreach (var company in companies.Take(MaxJobsPerMessage))
            {
                var count = company.Jobs.Count;
                var block = new StringBuilder($"<b>{TelegramEndpoints.Html(Clip(company.Name, CompanyMax))}</b> · {(count == 1 ? "1 vaga nova" : $"{count} vagas novas")} para você");
                foreach (var job in company.Jobs.Take(JobsPerCompany))
                {
                    block.Append(Br, $"\n• {JobLink(job.Id, job.Title)} · {job.Score} pts");
                }

                if (count > JobsPerCompany)
                {
                    block.Append(Br, $"\n<i>e mais {count - JobsPerCompany}</i>");
                }

                if (!Fits(header, blocks, block.ToString()))
                {
                    break;
                }

                blocks.Add(block.ToString());
                buttons.Add([new TelegramButton($"Ver vagas da {Short(company.Name)}", Url: $"{BaseUrl}/empresas/{company.TargetId}")]);
            }

            var rest = companies.Count - blocks.Count;
            await SendCardAsync(link.ChatId, Compose(header, blocks, rest > 0 ? $"<i>E mais {rest} empresas no Rolehound.</i>" : null), buttons, ct);
        }
    }

    /// <summary>A collection the person asked for ended: what it brought, with a link to see it.</summary>
    public async Task NotifyCollectionAsync(Collection.CollectionRequest request, CancellationToken ct)
    {
        if (!options.Value.Enabled || request.RequestedBy is not { } person)
        {
            return;
        }

        var link = await ActiveLinks.AsNoTracking().SingleOrDefaultAsync(l => l.UserId == person, ct);
        if (link is null)
        {
            return;
        }

        var name = request.TargetId is { } targetId
            ? await db.SourceTargets.AsNoTracking().Where(t => t.Id == targetId).Select(t => t.Label ?? t.Key).SingleOrDefaultAsync(ct)
            : null;
        var done = request.Status == Collection.CollectionRequestStatus.Done;
        var text = $"<b>{TelegramEndpoints.Html(Collection.CollectionMessages.Title(request, name))}</b>\n\n{TelegramEndpoints.Html(Collection.CollectionMessages.Detail(request))}";
        IReadOnlyList<IReadOnlyList<TelegramButton>> buttons = [[new TelegramButton(done ? "Ver no Rolehound" : "Abrir no Rolehound", Url: $"{BaseUrl}{Collection.CollectionMessages.Link(request)}")]];

        // A company read that brought jobs is a message about jobs; the admin's full run and failures stay plain.
        if (done && request.TargetId is not null)
        {
            await SendCardAsync(link.ChatId, text, buttons, ct);
        }
        else
        {
            await telegram.SendAsync(link.ChatId, text, buttons, ct);
        }
    }

    /// <summary>Tells the people who asked for a platform that it can be followed now.</summary>
    public async Task NotifyConnectorReadyAsync(string platform, IReadOnlyCollection<Guid> people, CancellationToken ct)
    {
        if (!options.Value.Enabled || people.Count == 0)
        {
            return;
        }

        var hosts = await db.ConnectorRequests.AsNoTracking()
            .Where(r => people.Contains(r.UserId) && r.Platform == platform && r.Announced)
            .Select(r => new { r.UserId, r.Host })
            .ToListAsync(ct);
        foreach (var link in await ActiveLinks.AsNoTracking().Where(l => people.Contains(l.UserId)).ToListAsync(ct))
        {
            var mine = hosts.Where(h => h.UserId == link.UserId).Select(h => h.Host).Distinct().ToList();
            var text = $"<b>{TelegramEndpoints.Html(Companies.ConnectorRequestEndpoints.ReadyTitle(platform))}</b>\n\n{TelegramEndpoints.Html(Companies.ConnectorRequestEndpoints.ReadyDetail(mine))}";
            await telegram.SendAsync(link.ChatId, text, [[new TelegramButton("Abrir Empresas", Url: $"{BaseUrl}/empresas")]], ct);
        }
    }

    /// <summary>A friendship request, with a button to answer it in the app.</summary>
    public async Task NotifyFriendRequestAsync(Guid userId, string from, CancellationToken ct)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        foreach (var link in await ActiveLinks.AsNoTracking().Where(l => l.UserId == userId).ToListAsync(ct))
        {
            var text = $"<b>@{TelegramEndpoints.Html(from)} quer ser seu amigo no Rolehound</b>\n\nAceite para trocar mensagens e mandar vagas um para o outro.";
            await telegram.SendAsync(link.ChatId, text, [[new TelegramButton("Responder", Url: $"{BaseUrl}/amigos/{Uri.EscapeDataString(from)}")]], ct);
        }
    }

    /// <summary>A new message from a friend. Never the text itself: only who wrote and where to read it.</summary>
    public async Task NotifyMessageAsync(Guid userId, string from, bool withJob, CancellationToken ct)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        foreach (var link in await ActiveLinks.AsNoTracking().Where(l => l.UserId == userId).ToListAsync(ct))
        {
            var text = withJob ? $"<b>@{TelegramEndpoints.Html(from)} te mandou uma vaga</b>" : $"<b>Nova mensagem de @{TelegramEndpoints.Html(from)}</b>";
            await telegram.SendAsync(link.ChatId, text, [[new TelegramButton("Abrir conversa", Url: $"{BaseUrl}/amigos/{Uri.EscapeDataString(from)}?conversa={Uri.EscapeDataString(from)}")]], ct);
        }
    }

    /// <summary>FR-NOT-07: tells every admin on Telegram about sources whose incident just opened.</summary>
    public async Task NotifySourceHealthAsync(IReadOnlyCollection<Collection.SourceTarget> targets, CancellationToken ct)
    {
        if (!options.Value.Enabled || targets.Count == 0)
        {
            return;
        }

        var admins = await db.Users.AsNoTracking().Where(u => u.Role == Accounts.UserRole.Admin && u.IsActive).Select(u => u.Id).ToListAsync(ct);
        var links = await ActiveLinks.AsNoTracking().Where(l => admins.Contains(l.UserId)).ToListAsync(ct);
        foreach (var link in links)
        {
            var text = new StringBuilder("<b>Fontes com problema</b>\n");
            foreach (var target in targets.Take(MaxJobsPerMessage))
            {
                text.Append(Br, $"\n• <b>{TelegramEndpoints.Html(Clip(target.Label ?? target.Key, CompanyMax))}</b>: {TelegramEndpoints.Html(Clip(Collection.SourceHealth.Detail(target.HealthIssue!, target.LastError), TitleMax))}");
            }

            await telegram.SendAsync(link.ChatId, text.ToString(), [[new TelegramButton("Abrir Fontes", Url: $"{BaseUrl}/admin/fontes")]], ct);
        }
    }

    /// <summary>FR-NOT-03: once a day, the person's overdue applications. Safe to call more than once a day.</summary>
    public async Task<int> NotifyOverdueAsync(CancellationToken ct)
    {
        if (!options.Value.Enabled)
        {
            return 0;
        }

        var today = FunnelEndpoints.Today(time);
        var links = await ActiveLinks.Where(l => l.LastOverdueDigestOn == null || l.LastOverdueDigestOn < today).ToListAsync(ct);
        var sent = 0;
        foreach (var link in links)
        {
            var overdue = await db.Applications.AsNoTracking()
                .Where(a => a.UserId == link.UserId && a.NextStepOn < today
                    && a.Status != ApplicationStatus.Rejected && a.Status != ApplicationStatus.Withdrawn)
                .Join(db.Jobs.AsNoTracking(), a => a.JobId, j => j.Id, (a, j) => new { a.Id, j.Title, j.Company, a.NextStep, NextStepOn = a.NextStepOn!.Value })
                .OrderBy(a => a.NextStepOn)
                .ToListAsync(ct);

            if (overdue.Count == 0)
            {
                link.LastOverdueDigestOn = today;
                continue;
            }

            var text = new StringBuilder($"<b>{(overdue.Count == 1 ? "1 follow-up atrasado" : $"{overdue.Count} follow-ups atrasados")}</b>\n");
            foreach (var item in overdue.Take(MaxJobsPerMessage))
            {
                var company = string.IsNullOrWhiteSpace(item.Company) ? string.Empty : $" · {TelegramEndpoints.Html(Clip(item.Company, CompanyMax))}";
                var late = today.DayNumber - item.NextStepOn.DayNumber;
                var step = string.IsNullOrWhiteSpace(item.NextStep) ? string.Empty : $"\nPróximo passo: {TelegramEndpoints.Html(Clip(item.NextStep, TitleMax))}";
                text.Append(Br, $"\n<b><a href=\"{BaseUrl}/funil/{item.Id}\">{TelegramEndpoints.Html(Clip(item.Title, TitleMax))}</a></b>{company}");
                text.Append(Br, $"\nEra para {item.NextStepOn:dd/MM} ({(late == 1 ? "ontem" : $"há {late} dias")}){step}\n");
            }

            if (overdue.Count > MaxJobsPerMessage)
            {
                text.Append(Br, $"\n<i>E mais {overdue.Count - MaxJobsPerMessage} no funil.</i>");
            }

            // A digest that did not reach Telegram is tried again at the next call of the day.
            if (await telegram.SendAsync(link.ChatId, text.ToString(), [[new TelegramButton("Abrir o funil", Url: $"{BaseUrl}/funil")]], ct))
            {
                link.LastOverdueDigestOn = today;
                sent++;
            }
        }

        await db.SaveChangesAsync(ct);
        return sent;
    }

    internal static async Task<Ok<int>> HandleOverdue(TelegramNotifier notifier, CancellationToken ct) => TypedResults.Ok(await notifier.NotifyOverdueAsync(ct));

    private string BaseUrl => web.Value.BaseUrl.TrimEnd('/');

    // Deactivated people keep no channel: their chats get nothing even if a link row is left.
    private IQueryable<TelegramLink> ActiveLinks => db.TelegramLinks.Where(l => db.Users.Any(u => u.Id == l.UserId && u.IsActive));

    private static string Short(string title) => Clip(title, 24);

    private string JobLink(Guid id, string title) => $"<a href=\"{BaseUrl}/vagas/{id}\">{TelegramEndpoints.Html(Clip(title, CardTitleMax))}</a>";

    /// <summary>One line with what the posting says about where and how; empty when it says nothing.</summary>
    private static string Facts(string company, string location, WorkMode workMode, Seniority seniority)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(company))
        {
            parts.Add($"{TelegramEndpoints.Html(Clip(company, CompanyMax))}");
        }

        if (!string.IsNullOrWhiteSpace(location))
        {
            parts.Add($"{TelegramEndpoints.Html(Clip(location, PlaceMax))}");
        }

        parts.AddRange(new[] { WorkModeLabel(workMode), SeniorityLabel(seniority) }.OfType<string>());
        return parts.Count == 0 ? string.Empty : $"{string.Join(" · ", parts)}\n";
    }

    private static string? WorkModeLabel(WorkMode mode) => mode switch
    {
        WorkMode.Remote => "Remoto",
        WorkMode.Hybrid => "Híbrido",
        WorkMode.Onsite => "Presencial",
        _ => null,
    };

    private static string? SeniorityLabel(Seniority seniority) => seniority switch
    {
        Seniority.Internship => "Estágio",
        Seniority.Junior => "Júnior",
        Seniority.Mid => "Pleno",
        Seniority.Senior => "Sênior",
        _ => null,
    };

    private static string Compose(string header, IEnumerable<string> blocks, string? footer) =>
        string.Join("\n\n", new[] { header }.Concat(blocks).Concat(footer is null ? [] : [footer]));

    /// <summary>Whether one more block still leaves the caption under Telegram's limit, with room for the closing line.</summary>
    private static bool Fits(string header, List<string> blocks, string block) =>
        blocks.Count == 0 || Visible(Compose(header, blocks.Append(block), null)) <= CaptionMax - FooterRoom;

    /// <summary>What Telegram counts in a caption: the text without tags, with entities decoded.</summary>
    internal static int Visible(string html) => System.Net.WebUtility.HtmlDecode(Tags().Replace(html, string.Empty)).Length;

    [System.Text.RegularExpressions.GeneratedRegex("<[^>]+>")]
    private static partial System.Text.RegularExpressions.Regex Tags();

    /// <summary>
    /// A message about jobs: the banner with the text as its caption. When the
    /// picture does not go through, or the text is too long for a caption, the
    /// text goes alone so the person still hears about the jobs.
    /// </summary>
    private async Task<bool> SendCardAsync(long chatId, string html, IReadOnlyList<IReadOnlyList<TelegramButton>> buttons, CancellationToken ct) =>
        (Visible(html) <= CaptionMax && await telegram.SendPhotoAsync(chatId, $"{BaseUrl}{BannerPath}", html, buttons, ct))
        || await telegram.SendAsync(chatId, html, buttons, ct);

    /// <summary>
    /// Shortens third-party text so a full message stays far below Telegram's 4096
    /// characters, without splitting a character made of two UTF-16 units.
    /// </summary>
    internal static string Clip(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        var cut = max - 1;
        if (char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return $"{text[..cut]}…";
    }
}
