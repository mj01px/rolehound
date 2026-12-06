using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Rolehound.Api.Features.Jobs.Market;

/// <summary>
/// What full-time CLT hires were paid for the occupation closest to a job's title, in the job's
/// state (or Brazil when the state has too few hires or the job names none). <see cref="Low"/>
/// and <see cref="High"/> hold the middle half of the hires; amounts in whole reais a month.
/// </summary>
public sealed record MarketSalary(string Occupation, string Area, int Hires, int Low, int Median, int High, string Period);

/// <summary>
/// Market pay from the Novo CAGED table that ships with the API (built by
/// <c>backend/tools/CagedSalaries.cs</c>). Matching a job title to an occupation is a
/// best effort: a title that fits no occupation gets no market pay rather than a wrong one.
/// </summary>
public static partial class MarketSalaries
{
    private static readonly Lazy<Table> Data = new(Load);

    public static MarketSalary? Find(string title, string? location)
    {
        var table = Data.Value;
        var occupation = OccupationFor(title, table);
        if (occupation is null)
        {
            return null;
        }

        var state = StateOf(location);
        var row = (state is not null ? table.Rows.GetValueOrDefault((occupation, state)) : null) ?? table.Rows.GetValueOrDefault((occupation, "BR"));
        if (row is null)
        {
            return null;
        }

        return new MarketSalary(table.Names[occupation], row.State == "BR" ? "Brasil" : row.State, row.Hires, row.Low, row.Median, row.High, table.Period);
    }

    /// <summary>The occupation code for a title: the rules first, then an occupation name the title contains.</summary>
    internal static string? OccupationFor(string title, Table table)
    {
        var folded = Fold(title);
        if (NotCovered().IsMatch(folded))
        {
            return null;
        }

        foreach (var (pattern, code) in Rules)
        {
            if (pattern.IsMatch(folded))
            {
                return table.Names.ContainsKey(code) && table.Rows.ContainsKey((code, "BR")) ? code : null;
            }
        }

        var padded = $" {folded} ";
        return table.Phrases
            .Where(p => padded.Contains($" {p.Phrase} ", StringComparison.Ordinal) && table.Rows.ContainsKey((p.Code, "BR")))
            .OrderByDescending(p => p.Phrase.Length)
            .Select(p => p.Code)
            .FirstOrDefault();
    }

    /// <summary>"Barueri, SP, BR" is SP; "São Paulo, São Paulo" is SP; "BR" and "Remoto" are none.</summary>
    internal static string? StateOf(string? location)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return null;
        }

        var parts = location.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts.Skip(1).Reverse())
        {
            if (part.Length == 2 && States.ContainsValue(part.ToUpperInvariant()))
            {
                return part.ToUpperInvariant();
            }

            if (States.TryGetValue(Fold(part), out var named))
            {
                return named;
            }
        }

        return null;
    }

    internal static string Fold(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            plain.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }

        return Spaces().Replace(plain.ToString(), " ").Trim();
    }

    /// <summary>Internships and apprenticeships are not CLT hires in the data, so they get no market pay.</summary>
    [GeneratedRegex(@"\b(estagio|estagiari[oa]s?|aprendiz|intern|internship)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NotCovered();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Spaces();

    private static Regex Rule(string pattern) => new(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Titles the occupation names do not cover, in order: the first rule that fits wins. Data,
    /// AI and engineering roles have no occupation of their own and are hired mostly as systems
    /// development analysts, so they map there; the occupation shown next to the pay says so.
    /// </summary>
    private static readonly (Regex Pattern, string Code)[] Rules =
    [
        (Rule(@"\b(gerente|head|lider|lead|coordenador[a]?|diretor[a]?)\b.*\b(seguranca|security|ciberseguranca|cybersecurity)\b|\b(seguranca|security)\b.*\b(gerente|head|lider|lead|coordenador[a]?)\b"), "142525"),
        (Rule(@"\b(seguranca da informacao|ciberseguranca|cybersecurity|security|infosec|pentest|pentester|appsec|soc)\b"), "212320"),
        (Rule(@"\b(dba|banco de dados|database administrator)\b"), "212305"),
        (Rule(@"\b(qa|quality assurance|testes?|tester|sdet)\b"), "212430"),
        (Rule(@"\b(arquitet[oa]s? de (solucoes|software|sistemas|dados)|solutions? architect|software architect|data architect)\b"), "212425"),
        (Rule(@"\b(gerente|head|diretor[a]?|coordenador[a]?)\b.*\b(projetos?|pmo)\b"), "142520"),
        (Rule(@"\b(gerente|head|diretor[a]?|coordenador[a]?|engineering manager)\b.*\b(engenharia|tecnologia|ti|desenvolvimento|software|dados|data|sistemas|produto)\b|\bengineering manager\b"), "142510"),
        (Rule(@"\b(devops|sre|site reliability|cloud|infraestrutura|infra|platform engineer|sysadmin|administrador de sistemas)\b"), "212315"),
        (Rule(@"\b(help ?desk|service desk|tecnic[oa] de (suporte|ti|informatica))\b"), "317210"),
        (Rule(@"\b(analista de suporte|suporte tecnico|suporte de ti|support analyst)\b"), "212420"),
        (Rule(@"\b(analista de redes|network engineer|engenheir[oa] de redes)\b"), "212410"),
        (Rule(@"\bprogramador[a]?\b"), "317110"),
        (Rule(@"\b(desenvolvedor[a]?|developer|dev|engenheir[oa] de (software|dados|ia|machine learning|ml|computacao)|software engineer|data engineer|analytics engineer|ml engineer|ai engineer|cientista de dados|data scientist|analista de dados|data analyst|analista de bi|business intelligence|front ?end|back ?end|full ?stack|mobile|android|ios|tech lead|lider tecnico|analista de sistemas|analista desenvolvedor)\b"), "212405"),
        (Rule(@"\b(engenheir[oa] quimic[oa])\b"), "214505"),
        (Rule(@"\b(tecnic[oa] (em |de )?quimic[oa])\b"), "311105"),
        (Rule(@"\b(quimic[oa])\b"), "213205"),
        (Rule(@"\b(consultor[a]? de vendas|vendedor[a]?)\b"), "521110"),
        (Rule(@"\b(analista de (rh|recursos humanos|gente|pessoas|people)|business partner de rh|hrbp)\b"), "252405"),
        (Rule(@"\b(recrutador[a]?|recruiter|talent acquisition|recrutamento)\b"), "351315"),
    ];

    private static readonly Dictionary<string, string> States = new()
    {
        ["acre"] = "AC",
        ["alagoas"] = "AL",
        ["amapa"] = "AP",
        ["amazonas"] = "AM",
        ["bahia"] = "BA",
        ["ceara"] = "CE",
        ["distrito federal"] = "DF",
        ["espirito santo"] = "ES",
        ["goias"] = "GO",
        ["maranhao"] = "MA",
        ["mato grosso"] = "MT",
        ["mato grosso do sul"] = "MS",
        ["minas gerais"] = "MG",
        ["para"] = "PA",
        ["paraiba"] = "PB",
        ["parana"] = "PR",
        ["pernambuco"] = "PE",
        ["piaui"] = "PI",
        ["rio de janeiro"] = "RJ",
        ["rio grande do norte"] = "RN",
        ["rio grande do sul"] = "RS",
        ["rondonia"] = "RO",
        ["roraima"] = "RR",
        ["santa catarina"] = "SC",
        ["sao paulo"] = "SP",
        ["sergipe"] = "SE",
        ["tocantins"] = "TO",
    };

    internal sealed record Row(string State, int Hires, int Low, int Median, int High);

    internal sealed record Table(Dictionary<(string Code, string State), Row> Rows, Dictionary<string, string> Names, List<(string Phrase, string Code)> Phrases, string Period);

    private static Table Load()
    {
        var rows = new Dictionary<(string, string), Row>();
        var period = string.Empty;
        foreach (var line in Lines("caged-salaries.csv"))
        {
            if (line.StartsWith('#'))
            {
                period = PeriodOf(line);
                continue;
            }

            var c = line.Split(';');
            rows[(c[0], c[1])] = new Row(c[1], Int(c[2]), Int(c[3]), Int(c[4]), Int(c[5]));
        }

        var names = new Dictionary<string, string>();
        var phrases = new Dictionary<string, string>();
        foreach (var line in Lines("cbo-occupations.csv"))
        {
            var c = line.Split(';', 2);
            names[c[0]] = c[1];

            // "Engenheiro Civil (Edificacoes)" is found as "engenheiro civil"; the plain name wins over the qualified ones.
            var qualified = c[1].Contains('(', StringComparison.Ordinal);
            var phrase = Fold(qualified ? c[1][..c[1].IndexOf('(', StringComparison.Ordinal)] : c[1]);
            if (phrase.Length >= 6 && (!phrases.ContainsKey(phrase) || !qualified))
            {
                phrases[phrase] = c[0];
            }
        }

        return new Table(rows, names, [.. phrases.Select(p => (p.Key, p.Value))], period);
    }

    private static int Int(string text) => int.Parse(text, CultureInfo.InvariantCulture);

    /// <summary>"# Novo CAGED 202512-202611; ..." reads "dez/2025 a nov/2026".</summary>
    private static string PeriodOf(string header)
    {
        var match = Regex.Match(header, @"(\d{6})-(\d{6})", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        if (!match.Success)
        {
            return string.Empty;
        }

        var pt = CultureInfo.GetCultureInfo("pt-BR");
        string Month(string yyyymm) => DateTime.ParseExact(yyyymm, "yyyyMM", CultureInfo.InvariantCulture).ToString("MMM'/'yyyy", pt).Replace(".", string.Empty, StringComparison.Ordinal);
        return $"{Month(match.Groups[1].Value)} a {Month(match.Groups[2].Value)}";
    }

    private static IEnumerable<string> Lines(string name)
    {
        using var stream = typeof(MarketSalaries).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"Embedded resource {name} is missing.");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0)
            {
                yield return line;
            }
        }
    }
}
