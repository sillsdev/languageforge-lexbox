using System.Diagnostics;
using FwLiteRoundTrip.Tests.Compare;
using Xunit.Abstractions;

namespace FwLiteRoundTrip.Tests;

/// <summary>
/// For each local FLEx project: copy → CRDT → new FwData → compare the .fwdata files. Fails on any diff not
/// covered by roundtrip-blacklist.json. Opt-in (see <see cref="RoundTripTheoryAttribute"/>); reports land
/// in the work folder (README.md).
/// </summary>
[Trait("Category", "LocalRoundTrip")]
public class FwDataRoundTripTests(ITestOutputHelper output)
{
    private static readonly RoundTripSettings Settings = RoundTripSettings.FromEnvironment();

    public static IEnumerable<object[]> Projects()
    {
        var projects = Settings.FindProjects().ToList();
        // xUnit fails a theory with no data, so give it one row that reports the problem.
        return projects.Count > 0
            ? projects.Select(p => new object[] { p })
            : [[$"(no projects matching '{string.Join(",", Settings.ProjectFilters)}' in '{Settings.SourceFolder}')"]];
    }

    [RoundTripTheory]
    [MemberData(nameof(Projects))]
    public Task RoundTripPreservesData(string project) =>
        RoundTrip(project, RoundTripRoute.Crdt, "roundtrip-blacklist.json");

    /// <summary>Through CRDT with the FieldWorks data stored there too, held to the FieldWorks route's stricter blacklist.</summary>
    [RoundTripTheory]
    [MemberData(nameof(Projects))]
    public Task FieldWorksDataSurvivesCrdt(string project) =>
        RoundTrip(project, RoundTripRoute.CrdtWithFieldWorksData, "roundtrip-blacklist-fieldworks.json");

    /// <summary>Without CRDT: do the objects the FLEx API returns carry enough to rebuild the project?</summary>
    [RoundTripTheory]
    [MemberData(nameof(Projects))]
    public Task FieldWorksModelsPreserveData(string project) =>
        RoundTrip(project, RoundTripRoute.FieldWorks, "roundtrip-blacklist-fieldworks.json");

    private async Task RoundTrip(string project, RoundTripRoute route, string blacklistFile)
    {
        Directory.Exists(Path.Combine(Settings.SourceFolder, project)).Should().BeTrue(project);
        var blacklist = Blacklist.Load(Path.Combine(AppContext.BaseDirectory, blacklistFile));
        var clock = Stopwatch.StartNew();
        RoundTripReport.ProjectReport report;
        RoundTripPaths? paths = null;
        try
        {
            var run = await new RoundTripRunner(Settings, output).Run(project, route, blacklist);
            paths = run.Paths;
            report = RoundTripReport.Build($"{project}-{route}", run.Result, blacklist, run.Elapsed);
        }
        catch (Exception e)
        {
            var failedReport = RoundTripReport.Write(Settings.WorkFolder, RoundTripReport.Failed($"{project}-{route}", e, clock.Elapsed));
            output.WriteLine($"Report: {failedReport}");
            throw;
        }

        var reportPath = RoundTripReport.Write(Settings.WorkFolder, report);
        output.WriteLine($"Report: {reportPath}");
        foreach (var stale in report.StaleBlacklistEntries) output.WriteLine($"Blacklist entry with no diffs: {stale}");
        foreach (var f in report.Failures) output.WriteLine($"FAIL {f.Key}: {f.Diffs} of {f.ObjectsWithData}");

        if (report.Failures.Count == 0 && !Settings.KeepWorkFiles && paths is not null)
            Directory.Delete(paths.Root, true);

        report.Failures.Select(f => $"{f.Key}: {f.Diffs} of {f.ObjectsWithData}").Should().BeEmpty(
            $"every diff should be fixed or blacklisted, see {reportPath}" +
            $" (work files kept in {paths?.Root})");
    }
}
