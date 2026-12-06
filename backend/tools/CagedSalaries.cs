// Builds the market salary table the API ships with, from the Novo CAGED public microdata
// (Ministério do Trabalho e Emprego, non-identified records). Run it on a machine in Brazil:
// the ministry's FTP is known to refuse some foreign addresses.
//
//   dotnet run backend/tools/CagedSalaries.cs -- [months, default 12]
//
// Needs curl and a tar that reads 7z (bsdtar, the default tar on macOS). Downloads land in
// $TMPDIR/rolehound-caged and are reused on the next run. Writes, next to the API's code:
//   Features/Jobs/Market/caged-salaries.csv   occupation;state;hires;p25;p50;p75 (whole reais)
//   Features/Jobs/Market/cbo-occupations.csv  occupation;name
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

const string Ftp = "ftp://ftp.mtps.gov.br/pdet/microdados/NOVO%20CAGED/";
const int MinimumHires = 10;

var months = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 12;
var work = Path.Combine(Path.GetTempPath(), "rolehound-caged");
Directory.CreateDirectory(work);
var output = Path.GetFullPath(Path.Combine(AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory(), "../src/Rolehound.Api/Features/Jobs/Market"));
Directory.CreateDirectory(output);

// IBGE state codes, as the microdata writes them.
var states = new Dictionary<string, string>
{
    ["11"] = "RO", ["12"] = "AC", ["13"] = "AM", ["14"] = "RR", ["15"] = "PA", ["16"] = "AP", ["17"] = "TO",
    ["21"] = "MA", ["22"] = "PI", ["23"] = "CE", ["24"] = "RN", ["25"] = "PB", ["26"] = "PE", ["27"] = "AL", ["28"] = "SE", ["29"] = "BA",
    ["31"] = "MG", ["32"] = "ES", ["33"] = "RJ", ["35"] = "SP", ["41"] = "PR", ["42"] = "SC", ["43"] = "RS",
    ["50"] = "MS", ["51"] = "MT", ["52"] = "GO", ["53"] = "DF",
};

var latest = Latest();
var periods = Enumerable.Range(0, months).Select(back => latest.AddMonths(-back)).OrderBy(d => d).ToList();
Console.WriteLine($"Months: {periods[0]:yyyyMM} to {periods[^1]:yyyyMM}");

var salaries = new Dictionary<(string Occupation, string State), List<int>>();
foreach (var period in periods)
{
    foreach (var kind in new[] { "MOV", "FOR" })
    {
        var name = $"CAGED{kind}{period:yyyyMM}.7z";
        var file = Path.Combine(work, name);
        if (!File.Exists(file))
        {
            Run("curl", $"-sS --fail --retry 3 -o \"{file}.part\" \"{Ftp}{period:yyyy}/{period:yyyyMM}/{name}\"");
            File.Move(file + ".part", file);
        }

        var kept = Read(file);
        Console.WriteLine($"{name}: {kept:N0} hires kept");
    }
}

using (var writer = new StreamWriter(Path.Combine(output, "caged-salaries.csv")))
{
    writer.WriteLine($"# Novo CAGED {periods[0]:yyyyMM}-{periods[^1]:yyyyMM}; full-time CLT hires, monthly pay");
    foreach (var ((occupation, state), values) in salaries.OrderBy(p => p.Key.Occupation, StringComparer.Ordinal).ThenBy(p => p.Key.State, StringComparer.Ordinal))
    {
        if (values.Count < MinimumHires)
        {
            continue;
        }

        values.Sort();
        writer.WriteLine($"{occupation};{state};{values.Count};{Percentile(values, 0.25)};{Percentile(values, 0.5)};{Percentile(values, 0.75)}");
    }
}

WriteOccupations();
Console.WriteLine($"Written to {output}");

// The newest month the FTP has: the last folder of the newest year.
DateOnly Latest()
{
    var year = Folders(Ftp).Where(f => f.Length == 4 && f.All(char.IsAsciiDigit)).Max()!;
    var month = Folders($"{Ftp}{year}/").Where(f => f.Length == 6 && f.All(char.IsAsciiDigit)).Max()!;
    return new DateOnly(int.Parse(month[..4], CultureInfo.InvariantCulture), int.Parse(month[4..], CultureInfo.InvariantCulture), 1);
}

IEnumerable<string> Folders(string url) =>
    Run("curl", $"-sS --fail --list-only \"{url}\"").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

// Keeps full-time admissions of regular CLT employees paid by the month: no apprentices,
// part-time or intermittent contracts, and no amounts that are clearly typos.
int Read(string archive)
{
    var kept = 0;
    using var tar = Process.Start(new ProcessStartInfo("tar", $"-xOf \"{archive}\"") { RedirectStandardOutput = true, UseShellExecute = false })!;
    var reader = tar.StandardOutput;
    var header = reader.ReadLine()!.Split(';');
    int Column(string name) => Array.IndexOf(header, name) is >= 0 and var index ? index : throw new InvalidOperationException($"Column {name} missing in {archive}");
    var (balance, category, occupation, state, hours, intermittent, partial, apprentice, unit, salary) =
        (Column("saldomovimentação"), Column("categoria"), Column("cbo2002ocupação"), Column("uf"), Column("horascontratuais"), Column("indtrabintermitente"),
         Column("indtrabparcial"), Column("indicadoraprendiz"), Column("unidadesaláriocódigo"), Column("salário"));

    while (reader.ReadLine() is { } line)
    {
        var c = line.Split(';');
        if (c[balance] != "1" || c[category] != "101" || c[intermittent] != "0" || c[partial] != "0" || c[apprentice] != "0" || c[unit] != "5")
        {
            continue;
        }

        if (!decimal.TryParse(c[hours], NumberStyles.Number, CultureInfo.GetCultureInfo("pt-BR"), out var weekly) || weekly < 30
            || !decimal.TryParse(c[salary], NumberStyles.Number, CultureInfo.GetCultureInfo("pt-BR"), out var pay) || pay < 1_000 || pay > 200_000
            || !states.TryGetValue(c[state], out var uf))
        {
            continue;
        }

        var reais = (int)Math.Round(pay);
        Add((c[occupation], uf), reais);
        Add((c[occupation], "BR"), reais);
        kept++;
    }

    tar.WaitForExit();
    return tar.ExitCode == 0 ? kept : throw new InvalidOperationException($"tar failed on {archive}");
}

void Add((string, string) key, int value)
{
    if (!salaries.TryGetValue(key, out var list))
    {
        salaries[key] = list = [];
    }

    list.Add(value);
}

static int Percentile(List<int> sorted, double p)
{
    var rank = p * (sorted.Count - 1);
    var low = (int)Math.Floor(rank);
    var high = Math.Min(low + 1, sorted.Count - 1);
    return (int)Math.Round(sorted[low] + ((sorted[high] - sorted[low]) * (rank - low)));
}

// Occupation names come from the official layout workbook, sheet "cbo2002ocupação".
void WriteOccupations()
{
    var layout = Path.Combine(work, "layout.xlsx");
    Run("curl", $"-sS --fail -o \"{layout}\" \"{Ftp}Layout%20N%E3o-identificado%20Novo%20Caged%20Movimenta%E7%E3o.xlsx\"");
    using var zip = ZipFile.OpenRead(layout);
    XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    XNamespace pr = "http://schemas.openxmlformats.org/package/2006/relationships";
    XDocument Load(string path) => XDocument.Load(zip.GetEntry(path)!.Open());

    var shared = Load("xl/sharedStrings.xml").Root!.Elements(m + "si").Select(si => string.Concat(si.Descendants(m + "t").Select(t => t.Value))).ToList();
    var sheet = Load("xl/workbook.xml").Descendants(m + "sheet").Single(s => s.Attribute("name")!.Value == "cbo2002ocupação");
    var target = Load("xl/_rels/workbook.xml.rels").Root!.Elements(pr + "Relationship").Single(x => x.Attribute("Id")!.Value == sheet.Attribute(r + "id")!.Value).Attribute("Target")!.Value;

    using var writer = new StreamWriter(Path.Combine(output, "cbo-occupations.csv"));
    foreach (var row in Load("xl/" + target.TrimStart('/').Replace("xl/", string.Empty, StringComparison.Ordinal)).Descendants(m + "row").Skip(1))
    {
        var cells = row.Elements(m + "c").Select(c => c.Attribute("t")?.Value == "s" ? shared[int.Parse(c.Element(m + "v")!.Value, CultureInfo.InvariantCulture)] : c.Element(m + "v")?.Value).ToList();
        if (cells is [{ } code, { } name])
        {
            writer.WriteLine($"{code.PadLeft(6, '0')};{name.Replace(';', ',').Trim()}");
        }
    }
}

static string Run(string file, string arguments)
{
    using var process = Process.Start(new ProcessStartInfo(file, arguments) { RedirectStandardOutput = true, UseShellExecute = false })!;
    var text = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0 ? text : throw new InvalidOperationException($"{file} {arguments} failed with {process.ExitCode}");
}
