using System.Text;
using System.Text.Json;
using FwLiteRoundTrip.Tests.Compare;

namespace FwLiteRoundTrip.Tests;

/// <summary>Per-project report (markdown + json) and a summary across every project in the work folder.</summary>
public static class RoundTripReport
{
    public sealed record KeySummary(string Key, int Diffs, int ObjectsWithData, string? IgnoredBy, List<FieldDiff> Examples);

    public sealed record ProjectReport(
        string Project,
        DateTimeOffset RunAt,
        double Minutes,
        string? Error,
        int OriginalObjectsInScope,
        int RoundTripObjectsInScope,
        List<KeySummary> Failures,
        List<KeySummary> Ignored,
        List<string> StaleBlacklistEntries,
        Dictionary<string, int> IgnoredClassObjects,
        Dictionary<string, int> UnloadedTexts);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static ProjectReport Build(string project, RoundTripComparison result, Blacklist blacklist, TimeSpan elapsed)
    {
        static KeySummary Summary(KeyStats k) => new(k.Key, k.Diffs, k.ObjectsWithData, k.IgnoredBy, k.Examples);
        return new ProjectReport(project, DateTimeOffset.Now, elapsed.TotalMinutes, null,
            result.OriginalObjectsInScope, result.RoundTripObjectsInScope,
            result.Failures.Select(Summary).ToList(),
            result.Ignored.Select(Summary).ToList(),
            StaleEntries(result, blacklist),
            result.IgnoredClassObjects,
            result.UnloadedTexts);
    }

    public static ProjectReport Failed(string project, Exception error, TimeSpan elapsed) =>
        new(project, DateTimeOffset.Now, elapsed.TotalMinutes, error.ToString(), 0, 0, [], [], [], [], []);

    /// <summary>
    /// Field-level blacklist entries that matched fields with data but saw no diffs: support may have landed,
    /// so the entry can probably go. Class entries prune the comparison, so they can't be judged this way.
    /// </summary>
    private static List<string> StaleEntries(RoundTripComparison result, Blacklist blacklist)
    {
        return blacklist.Entries
            .Where(e => !e.IsClassEntry)
            .Select(e => (e.Key, Matched: result.Keys.Values.Where(k => k.IgnoredBy == e.Key).ToList()))
            .Where(x => x.Matched.Count > 0 && x.Matched.Sum(k => k.Diffs) == 0 && x.Matched.Sum(k => k.ObjectsWithData) > 0)
            .Select(x => x.Key)
            .ToList();
    }

    public static string Write(string workFolder, ProjectReport report)
    {
        var folder = Path.Combine(workFolder, "reports");
        Directory.CreateDirectory(folder);
        var basePath = Path.Combine(folder, report.Project);
        File.WriteAllText(basePath + ".json", JsonSerializer.Serialize(report, JsonOptions));
        File.WriteAllText(basePath + ".md", Markdown(report));
        WriteSummary(workFolder);
        return basePath + ".md";
    }

    private static string Markdown(ProjectReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Round-trip: {r.Project}").AppendLine();
        sb.AppendLine($"Run {r.RunAt:yyyy-MM-dd HH:mm}, {r.Minutes:F1} min. Objects in scope: {r.OriginalObjectsInScope} original, {r.RoundTripObjectsInScope} round-tripped.").AppendLine();
        if (r.Error is not null)
        {
            sb.AppendLine("## Run failed").AppendLine().AppendLine("```").AppendLine(r.Error).AppendLine("```");
            return sb.ToString();
        }

        sb.AppendLine($"## Failures ({r.Failures.Count} keys, {r.Failures.Sum(f => f.Diffs)} diffs)").AppendLine();
        KeyTable(sb, r.Failures, withReason: false);
        if (r.StaleBlacklistEntries.Count > 0)
        {
            sb.AppendLine("## Blacklist entries with no diffs here (support may have landed)").AppendLine();
            foreach (var key in r.StaleBlacklistEntries) sb.AppendLine($"- `{key}`");
            sb.AppendLine();
        }
        sb.AppendLine($"## Ignored by blacklist ({r.Ignored.Sum(f => f.Diffs)} diffs)").AppendLine();
        KeyTable(sb, r.Ignored, withReason: true);
        if (r.IgnoredClassObjects.Count > 0)
        {
            sb.AppendLine("## Objects skipped by class blacklist").AppendLine();
            foreach (var (cls, count) in r.IgnoredClassObjects.OrderByDescending(x => x.Value)) sb.AppendLine($"- {cls}: {count}");
            sb.AppendLine();
        }

        if (r.UnloadedTexts is { Count: > 0 })
        {
            sb.AppendLine("## Texts not compared: liblcm doesn't load them, because the project doesn't define their writing system").AppendLine();
            foreach (var (key, count) in r.UnloadedTexts.OrderByDescending(x => x.Value)) sb.AppendLine($"- `{key}`: {count}");
            sb.AppendLine();
        }

        sb.AppendLine("## Failure examples").AppendLine();
        foreach (var key in r.Failures)
        {
            sb.AppendLine($"### `{key.Key}` ({key.Diffs} of {key.ObjectsWithData} with data)").AppendLine();
            foreach (var ex in key.Examples)
            {
                sb.AppendLine($"- object `{ex.Object}`{(ex.Entry is { } e && e != ex.Object ? $" in entry `{e}`" : "")}");
                sb.AppendLine($"  - original:   `{Escape(ex.Expected)}`");
                sb.AppendLine($"  - round-trip: `{Escape(ex.Actual)}`");
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static void KeyTable(StringBuilder sb, List<KeySummary> keys, bool withReason)
    {
        if (keys.Count == 0)
        {
            sb.AppendLine("None.").AppendLine();
            return;
        }
        sb.AppendLine(withReason ? "| Key | Diffs | With data | Blacklist entry |" : "| Key | Diffs | With data |");
        sb.AppendLine(withReason ? "|---|---:|---:|---|" : "|---|---:|---:|");
        foreach (var k in keys)
            sb.AppendLine(withReason ? $"| `{k.Key}` | {k.Diffs} | {k.ObjectsWithData} | `{k.IgnoredBy}` |" : $"| `{k.Key}` | {k.Diffs} | {k.ObjectsWithData} |");
        sb.AppendLine();
    }

    private static string Escape(string value) => value.Replace("`", "'").Replace("\r", "").Replace("\n", "⏎");

    private static void WriteSummary(string workFolder)
    {
        var reports = Directory.EnumerateFiles(Path.Combine(workFolder, "reports"), "*.json")
            .Select(f => JsonSerializer.Deserialize<ProjectReport>(File.ReadAllText(f), JsonOptions)!)
            .OrderBy(r => r.Project, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var sb = new StringBuilder();
        sb.AppendLine("# Round-trip summary").AppendLine();
        sb.AppendLine("| Project | Result | Failing keys | Diffs | Minutes | Run at |");
        sb.AppendLine("|---|---|---:|---:|---:|---|");
        foreach (var r in reports)
        {
            var status = r.Error is not null ? "error" : r.Failures.Count == 0 ? "pass" : "fail";
            sb.AppendLine($"| [{r.Project}](reports/{Uri.EscapeDataString(r.Project)}.md) | {status} | {r.Failures.Count} | {r.Failures.Sum(f => f.Diffs)} | {r.Minutes:F1} | {r.RunAt:yyyy-MM-dd HH:mm} |");
        }
        sb.AppendLine().AppendLine("## Failing keys across projects").AppendLine();
        sb.AppendLine("| Key | Projects | Diffs |").AppendLine("|---|---:|---:|");
        foreach (var g in reports.SelectMany(r => r.Failures.Select(f => (r.Project, f))).GroupBy(x => x.f.Key)
                     .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Sum(x => x.f.Diffs)))
            sb.AppendLine($"| `{g.Key}` | {g.Count()} | {g.Sum(x => x.f.Diffs)} |");
        File.WriteAllText(Path.Combine(workFolder, "summary.md"), sb.ToString());
    }
}
