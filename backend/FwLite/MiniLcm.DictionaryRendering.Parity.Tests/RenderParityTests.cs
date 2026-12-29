using FlexDictionaryGenerator;
using Xunit.Abstractions;

namespace MiniLcm.DictionaryRendering.Parity.Tests;

/// <summary>
/// The renderer, reading Sena 3 through MiniLcm, against FLEx's own generator on the same project: entry for entry,
/// character for character. Measures where the port stands; it fails only when the renderer throws. The full report
/// (mismatches by where they start, what MiniLcm lacks) is written to parity-reports/ beside the test assembly.
/// </summary>
[Trait("Category", "Parity")]
public class RenderParityTests(Sena3ParityFixture fixture, ITestOutputHelper output) : IClassFixture<Sena3ParityFixture>
{
    public static TheoryData<string> Ids => new() { "Dictionary/Hybrid", "Dictionary/Lexeme", "Dictionary/Root" };

    [Theory]
    [MemberData(nameof(Ids))]
    public async Task RendersAsFlexDoes(string id)
    {
        var flex = FlexDictionary.GenerateDictionary(fixture.Api.Cache, FlexDictionary.ConfigurationPath(fixture.Api.Cache, id));
        var setup = await RenderSetup.Read(fixture.Api, id, Inputs(flex.Inputs));
        var report = RenderParity.Measure(setup, flex.Entries.Select(e => (e.EntryId, e.Html)));

        var summary = $"{id}: {report.Identical}/{report.Entries} identical ({report.Share:P1}), " +
                      $"{report.ShouldBeEmpty} rendered that FLEx left out, {report.Seconds:F1}s";
        var text = Report(summary, report, setup.Gaps);
        var path = Path.Combine(AppContext.BaseDirectory, "parity-reports", id.Replace('/', '-') + ".txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, text);
        output.WriteLine(text.Length > 20_000 ? text[..20_000] + "\n…" : text);
        output.WriteLine("Full report: " + path);

        report.Mismatches.Where(m => m.Actual.Contains("Exception:")).Should().BeEmpty("the renderer should not throw");
    }

    internal static RenderInputs Inputs(FlexRenderInputs flex) => new()
    {
        ClassNames = flex.ClassNames.ToDictionary(),
        RunStyles = flex.RunStyles.ToDictionary(p => p.Key, p => p.Value.ToDictionary()),
        Pictures = flex.Pictures.ToDictionary(p => p.Key, p => new PictureFacts
        {
            Missing = p.Value.Missing,
            Creator = p.Value.Creator,
            CopyrightAndLicense = p.Value.CopyrightAndLicense,
        }),
        SortRanks = flex.SortRanks.ToDictionary(),
    };

    private static string Report(string summary, ParityReport report, IReadOnlyList<string> gaps)
    {
        var lines = new List<string> { summary, "", "Mismatches by where they start:" };
        foreach (var group in report.Mismatches.GroupBy(m => m.Where).OrderByDescending(g => g.Count()))
            lines.Add($"  {group.Count(),5}  {group.Key}");
        lines.Add("");
        lines.Add("Unsupported, with how often a render met it:");
        foreach (var (what, count) in report.UnsupportedUses.OrderByDescending(p => p.Value))
            lines.Add($"  {count,7}  {what}");
        lines.Add("");
        lines.Add("Gaps of the MiniLcm read:");
        lines.AddRange(gaps.Select(g => "  " + g));
        lines.Add("");
        lines.Add("First mismatch of each place:");
        foreach (var group in report.Mismatches.GroupBy(m => m.Where).OrderByDescending(g => g.Count()))
        {
            var first = group.First();
            lines.Add($"-- {group.Key} ({group.Count()}), entry {first.Entry}");
            lines.Add("FLEx: " + first.Expected);
            lines.Add("ours: " + first.Actual);
        }
        return string.Join('\n', lines);
    }
}
