using System.Diagnostics;
using FwDataMiniLcmBridge;
using FwLiteProjectSync;
using LcmCrdt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SIL.Harmony.Db;
using SIL.LCModel;
using SIL.LCModel.Core.Text;
using SIL.LCModel.Infrastructure;
using Xunit.Abstractions;

namespace LcmStore.Tests;

/// <summary>
/// Real projects through the CRDT store. Set LCM_STORE_PROJECTS to a folder with copies of projects, one folder for each.
/// They aren't changed. Large projects take many minutes, most of it for the import. To use that of an earlier run of the
/// same project, set LCM_STORE_IMPORTED to its folder in "work".
/// </summary>
[Trait("Category", "WholeProject")]
public sealed class WholeProjectTests(ITestOutputHelper output)
{
    private static readonly string? ProjectsFolder = Environment.GetEnvironmentVariable("LCM_STORE_PROJECTS");
    private static readonly string? ImportedFolder = Environment.GetEnvironmentVariable("LCM_STORE_IMPORTED");

    public static TheoryData<string> Projects()
    {
        var data = new TheoryData<string>();
        if (ProjectsFolder is null) return data;
        foreach (var folder in Directory.EnumerateDirectories(ProjectsFolder)) data.Add(Path.GetFileName(folder));
        return data;
    }

    private sealed class WholeProjectTheoryAttribute : TheoryAttribute
    {
        public WholeProjectTheoryAttribute()
        {
            if (ProjectsFolder is null) Skip = "LCM_STORE_PROJECTS isn't set";
        }
    }

    [WholeProjectTheory]
    [MemberData(nameof(Projects))]
    public async Task ImportOpenEditAndSyncKeepEverything(string name)
    {
        var folder = Path.Combine("work", $"{Guid.NewGuid():N}"[..12]);
        await using var first = new Device(Path.Combine(folder, "first"));
        await using var second = new Device(Path.Combine(folder, "second"));
        CopyFolder(Path.Combine(ProjectsFolder!, name), Path.Combine(first.Folder, "fwdata", name));
        var source = new FwDataProject(name, Path.Combine(first.Folder, "fwdata"));

        // Not the file itself: liblcm migrates an old one, and repairs some things when it opens a project.
        string expected;
        using (var api = first.FwDataFactory.GetFwDataMiniLcmApi(source, false))
            expected = first.Export(api.Cache, "expected");
        FwDataDiff.CountTexts(expected).Should().BeEquivalentTo(FwDataDiff.CountTexts(source.FilePath), "liblcm must not have lost any before");
        output.WriteLine($"{FwDataDiff.CountObjects(expected)} objects, {new FileInfo(expected).Length / 1_000_000} MB as .fwdata");

        if (ImportedFolder is null) await Time("Import", () => first.Import(source));
        else
        {
            foreach (var part in new[] { "crdt", "lcm" }) CopyFolder(Path.Combine(ImportedFolder, "first", part), Path.Combine(first.Folder, part));
            await first.UseExisting();
        }
        output.WriteLine($"{new FileInfo(first.Project.DbPath).Length / 1_000_000} MB as CRDT");
        var commits = await CountCommits(first);
        await first.WithScope(async services =>
        {
            await using var db = await services.GetRequiredService<IDbContextFactory<LcmCrdtDbContext>>().CreateDbContextAsync();
            var counts = new List<string>();
            foreach (var kind in EntityKinds.All)
            {
                foreach (var group in (await kind.Load(db, null)).GroupBy(row => row.Entity.GetType().Name)) counts.Add($"{group.Count()} {group.Key}");
            }
            var classes = await db.LcmObjects.GroupBy(obj => obj.ClassName).Select(group => new { Name = group.Key, Count = group.Count() }).OrderByDescending(group => group.Count).ToListAsync();
            output.WriteLine($"Entities as objects, {string.Join(", ", counts)}");
            output.WriteLine($"{classes.Sum(group => group.Count)} other objects, {string.Join(", ", classes.Select(group => $"{group.Count} {group.Name}"))}");
            // An example can also be in an extended note, but that is an entity too
            string[] entityClasses = [.. EntityKinds.All.SelectMany(kind => kind.Classes)];
            (await db.LcmObjects.Where(obj => entityClasses.Contains(obj.ClassName) && obj.OwnerField != "LeftMsa" && obj.OwnerField != "RightMsa" && obj.OwnerField != "OverridingMsa"
                && obj.OwnerField != "ToMsa").Select(obj => obj.ClassName).Distinct().ToListAsync()).Should().BeEmpty();
            return true;
        });

        await using (var project = await Time("Open", first.OpenWithLcm))
        {
            project.ChangesFromOthers.Should().Be(0);
            AssertSame(expected, first, project);

            var inLcm = await MiniLcmParts.Everything().Read(project.MiniLcm);
            var inFwLite = await first.FromFwLite(api => MiniLcmParts.Everything().Read(api));
            var recorder = new RecordingMiniLcmApi(new WriteIgnoringMiniLcmApi(project.MiniLcm));
            await inLcm.SyncTo(inFwLite, recorder);
            foreach (var record in recorder.RunRecords.Take(20)) output.WriteLine($"Differs in MiniLcm: {record}");
            recorder.RunRecords.Should().BeEmpty();
        }
        (await CountCommits(first)).Should().Be(commits, "opening it changes nothing");

        // The second one compares all of MiniLcm's data with liblcm's, as it has never been open there
        await Time("First sync", () => second.SyncWith(first));
        // These files aren't in the database. Without them it would take what MiniLcm has of the writing systems.
        foreach (var settings in new[] { "WritingSystemStore", "SharedSettings" })
        {
            CopyFolder(Path.Combine(first.LcmFolder, first.Project.Name, settings),
                Path.Combine(second.LcmFolder, second.Project.Name, settings));
        }
        await using (var project = await Time("Open on the second device", second.OpenWithLcm))
        {
            project.ChangesFromOthers.Should().Be(0);
            AssertSame(expected, second, project);
        }
        (await CountCommits(second)).Should().Be(commits, "opening it changes nothing");

        var entryId = Guid.Empty;
        await using (var project = await first.OpenWithLcm())
        {
            var services = project.Cache.ServiceLocator;
            NonUndoableUnitOfWorkHelper.Do(project.Cache.ActionHandlerAccessor, () =>
            {
                var entry = services.GetInstance<ILexEntryRepository>().AllInstances().FirstOrDefault(e => e.SensesOS.Count > 0);
                if (entry is null)
                {
                    entry = services.GetInstance<ILexEntryFactory>().Create();
                    entry.LexemeFormOA = services.GetInstance<IMoStemAllomorphFactory>().Create();
                    entry.SensesOS.Add(services.GetInstance<ILexSenseFactory>().Create());
                }
                entryId = entry.Guid;
                entry.SensesOS[0].Gloss.set_String(project.Cache.DefaultAnalWs, "changed in LCM");
                entry.SensesOS[0].Source = TsStringUtils.MakeString("only LCM", project.Cache.DefaultAnalWs);
            });
            await Time("Save one change", () => Task.Run(project.Save));
            expected = first.Export(project.Cache, "edited");
        }
        await Time("Sync one change", () => second.SyncWith(first));
        var analysis = (await second.FromFwLite(api => api.GetEntry(entryId)))!.Senses[0].Gloss;
        analysis.Values.Values.Should().Contain("changed in LCM");
        await using (var project = await Time("Open with one change", second.OpenWithLcm)) AssertSame(expected, second, project);
        (await CountCommits(second)).Should().Be(await CountCommits(first));
    }

    private void AssertSame(string expected, Device device, LcmProject project)
    {
        var differences = FwDataDiff.Compare(expected, device.Export(project.Cache, "actual"),
            project.Cache.ServiceLocator.GetInstance<IFwMetaDataCacheManaged>());
        foreach (var difference in differences.Take(20)) output.WriteLine(difference);
        differences.Count.Should().Be(0);
    }

    private static Task<int> CountCommits(Device device) => device.WithScope(async services =>
    {
        await using var db = await services.GetRequiredService<IDbContextFactory<LcmCrdtDbContext>>().CreateDbContextAsync();
        return await ((ICrdtDbContext)db).Commits.CountAsync();
    });

    private async Task<T> Time<T>(string what, Func<Task<T>> run)
    {
        var start = Stopwatch.GetTimestamp();
        var result = await run();
        output.WriteLine($"{what}: {Stopwatch.GetElapsedTime(start).TotalSeconds:F1} s");
        return result;
    }

    private Task Time(string what, Func<Task> run) => Time(what, async () =>
    {
        await run();
        return true;
    });

    private static void CopyFolder(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        foreach (var folder in Directory.EnumerateDirectories(source))
        {
            if (Path.GetFileName(folder) is not (".hg" or "Temp" or "BackupSettings")) CopyFolder(folder, Path.Combine(destination, Path.GetFileName(folder)));
        }
    }
}
