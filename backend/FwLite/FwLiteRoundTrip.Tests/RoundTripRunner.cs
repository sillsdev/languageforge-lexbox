using System.Diagnostics;
using FwDataMiniLcmBridge;
using FwDataMiniLcmBridge.Api;
using FwDataMiniLcmBridge.LcmUtils;
using FwLiteProjectSync;
using FwLiteProjectSync.Tests.Fixtures;
using FwLiteRoundTrip.Tests.Compare;
using LcmCrdt;
using LcmCrdt.FieldWorks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MiniLcm;
using MiniLcm.Models;
using MiniLcm.Models.FieldWorks;
using MiniLcm.SyncHelpers;
using SIL.LCModel.Infrastructure;
using Xunit.Abstractions;

namespace FwLiteRoundTrip.Tests;

/// <summary>What the data goes through between the two FwData projects.</summary>
public enum RoundTripRoute
{
    /// <summary>The production import into CRDT and back: what a sync keeps.</summary>
    Crdt,
    /// <summary>The FLEx API's own objects, with no CRDT: what the FieldWorks subclasses of the MiniLcm models carry.</summary>
    FieldWorks,
}

public sealed record RoundTripPaths(string Root, string FwDataFolder, string CrdtFolder, string RoundTripFolder)
{
    public static RoundTripPaths For(string workFolder, string projectName, RoundTripRoute route)
    {
        var root = Path.Combine(workFolder, "projects", $"{projectName}-{route}");
        return new(root, Path.Combine(root, "original"), Path.Combine(root, "crdt"), Path.Combine(root, "roundtrip"));
    }
}

/// <summary>
/// FwData copy → CRDT (the production import, <see cref="MiniLcmImport"/>) → a blank FwData project made
/// from the liblcm template (as FwHeadless does) → filled from CRDT with the same sync helpers, in the same
/// order, that <see cref="CrdtFwdataProjectSyncService"/> uses for the FwData side. Then
/// <see cref="FieldWorksWriter"/> adds the FieldWorks subclasses' data, which the import stored in CRDT too. The FieldWorks route leaves CRDT
/// out: the sync helpers read the copy's own API, then <see cref="FieldWorksWriter"/> adds what its objects carry
/// beyond MiniLcm.
/// </summary>
public sealed class RoundTripRunner(RoundTripSettings settings, ITestOutputHelper output)
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public async Task<(RoundTripComparison Result, RoundTripPaths Paths, TimeSpan Elapsed)> Run(string projectName, RoundTripRoute route, Blacklist blacklist)
    {
        var paths = RoundTripPaths.For(settings.WorkFolder, projectName, route);
        var reuse = settings.ReuseImport && Directory.Exists(paths.CrdtFolder);
        if (reuse) Directory.Delete(paths.RoundTripFolder, true);
        else if (Directory.Exists(paths.Root)) Directory.Delete(paths.Root, true);
        Directory.CreateDirectory(paths.FwDataFolder);
        Directory.CreateDirectory(paths.CrdtFolder);
        Directory.CreateDirectory(paths.RoundTripFolder);

        var original = new FwDataProject(projectName, paths.FwDataFolder);
        if (!reuse)
        {
            Log($"Copying '{projectName}'");
            CopyProject(Path.Combine(settings.SourceFolder, projectName), original.ProjectFolder);
        }

        var services = new ServiceCollection()
            .AddSyncServices(paths.Root, mockFwProjectLoader: false)
            .Configure<FwDataBridgeConfig>(c =>
            {
                c.ProjectsFolder = paths.FwDataFolder;
                c.AutoMigrateLcmData = true; // a copy, so migrating an older model version is fine
            })
            .Configure<LcmCrdtConfig>(c =>
            {
                c.ProjectPath = paths.CrdtFolder;
                c.StoreFieldWorksData = true;
            })
            .BuildServiceProvider();
        await using (services)
        await using (var scope = services.CreateAsyncScope())
        {
            var sp = scope.ServiceProvider;
            var fwDataFactory = sp.GetRequiredService<FwDataFactory>();
            // SQL logging makes a large import several times slower; fail loudly if something turns it on.
            var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
            foreach (var category in new[] { "Microsoft.EntityFrameworkCore.Database.Command", "LinqToDB" })
            {
                if (loggerFactory.CreateLogger(category).IsEnabled(LogLevel.Information))
                    throw new InvalidOperationException($"SQL logging is enabled for '{category}'; it slows the import down");
            }

            // Read before liblcm opens the file, which locks it.
            var unloadedWritingSystems = FwDataFile.UnicodeWritingSystems(FwDataFile.OpenFile(original.FilePath));
            LcmModelInfo model;
            string linkedFilesRoot;
            using (var originalApi = fwDataFactory.GetFwDataMiniLcmApi(original, false))
            {
                model = LcmModelInfo.FromCache(originalApi.Cache);
                // The same test liblcm's loader uses to drop a text (MultiUnicodeAccessor.ReadMultiUnicodeAlternative).
                unloadedWritingSystems.RemoveWhere(ws => originalApi.Cache.WritingSystemFactory.GetWsFromStr(ws) != 0);
                linkedFilesRoot = originalApi.Cache.LangProject.LinkedFilesRootDir;
                Log($"Opened, {originalApi.EntryCount} entries");
            }

            IMiniLcmReadApi source;
            if (route != RoundTripRoute.FieldWorks)
            {
                Log(reuse ? "Reusing the last run's import" : "Importing into CRDT");
                var crdtProject = reuse
                    ? sp.GetRequiredService<CrdtProjectsService>().ListProjects().Single()
                    : (CrdtProject)await sp.GetRequiredService<MiniLcmImport>().Import(original);
                // From here on everything comes from CRDT.
                await fwDataFactory.CloseProjectAsync(original);
                await sp.OpenCrdtProject(crdtProject);
                source = sp.GetRequiredService<FieldWorksDataService>().OpenReader();
            }
            else
            {
                source = fwDataFactory.GetFwDataMiniLcmApi(original, false);
            }
            var writingSystems = await source.GetWritingSystems();
            var roundTrip = new FwDataProject(projectName + "-roundtrip", paths.RoundTripFolder);
            Log("Creating blank FwData project from template");
            sp.GetRequiredService<IProjectLoader>().NewProject(roundTrip,
                writingSystems.Analysis.Select(ws => ws.WsId.Code).ToList(),
                writingSystems.Vernacular.Select(ws => ws.WsId.Code).ToList()).Dispose();
            // Text can be in writing systems that are defined but not in the current lists; the real project has their LDML.
            CopyMissingWritingSystemDefinitions(original.ProjectFolder, roundTrip.ProjectFolder);

            using (var roundTripApi = fwDataFactory.GetFwDataMiniLcmApi(roundTrip, false))
            {
                // Media ids are hashes of absolute paths, so point at the original's files to make them resolve.
                NonUndoableUnitOfWorkHelper.Do(roundTripApi.Cache.ActionHandlerAccessor,
                    () => roundTripApi.Cache.LangProject.LinkedFilesRootDir = linkedFilesRoot);
                Log("Syncing into the blank FwData project");
                // Without the validators: FLEx lets people save data they reject, such as a semantic domain without a code.
                // A real sync doesn't create those in FwData, since that's where they came from.
                var changes = await Fill(source, roundTripApi);
                Log($"Applied {changes} changes");
                Log("Writing what the FieldWorks subclasses add");
                await new FieldWorksWriter(roundTripApi).Write(source, (IFieldWorksReadApi)source);
                roundTripApi.Save();
            }
            await fwDataFactory.CloseProjectAsync(roundTrip);
            if (route == RoundTripRoute.FieldWorks)
            {
                ((IDisposable)source).Dispose();
                await fwDataFactory.CloseProjectAsync(original);
            }

            Log("Comparing fwdata files");
            var result = new FwDataComparer(model, blacklist, unloadedWritingSystems: unloadedWritingSystems).Compare(
                FwDataFile.OpenFile(original.FilePath),
                FwDataFile.OpenFile(roundTrip.FilePath));
            Log($"Compared {result.OriginalObjectsInScope} original objects with {result.RoundTripObjectsInScope} round-tripped");
            return (result, paths, _clock.Elapsed);
        }
    }

    /// <summary>The FwData half of <c>CrdtFwdataProjectSyncService.SyncInternal</c>, diffing against the blank project.</summary>
    private static async Task<int> Fill(IMiniLcmReadApi source, IMiniLcmApi fw)
    {
        var changes = await WritingSystemSync.Sync(await fw.GetWritingSystems(), await source.GetWritingSystems(), fw);
        changes += await PublicationSync.Sync(await fw.GetPublications().ToArrayAsync(), await source.GetPublications().ToArrayAsync(), fw);
        changes += await PartOfSpeechSync.Sync(await fw.GetPartsOfSpeech().ToArrayAsync(), await source.GetPartsOfSpeech().ToArrayAsync(), fw);
        changes += await SemanticDomainSync.Sync(await fw.GetSemanticDomains().ToArrayAsync(), await source.GetSemanticDomains().ToArrayAsync(), fw);
        changes += await ComplexFormTypeSync.Sync(await fw.GetComplexFormTypes().ToArrayAsync(), await source.GetComplexFormTypes().ToArrayAsync(), fw);
        changes += await MorphTypeSync.Sync(await fw.GetMorphTypes().ToArrayAsync(), await source.GetMorphTypes().ToArrayAsync(), fw);
        var before = await fw.GetAllEntries().ToArrayAsync();
        var after = await source.GetAllEntries().ToArrayAsync();
        AssertComponentsMatchEntryRefs(after.Cast<FwEntry>());
        // FieldWorksWriter writes components from FwEntry.EntryRefs, and deleting the ones made here first takes liblcm
        // more than ten minutes on a project with 12,000 entries.
        return changes + (await EntrySync.SyncWithoutComplexFormsAndComponents(before, after, fw)).Changes;
    }

    /// <summary>
    /// The blank project gets its components from <see cref="FwEntry.EntryRefs"/>, so nothing else would notice that
    /// <see cref="Entry.Components"/> lost some.
    /// </summary>
    private static void AssertComponentsMatchEntryRefs(IEnumerable<FwEntry> entries)
    {
        var different = entries.Where(entry => !entry.Components.Select(c => c.ComponentSenseId ?? c.ComponentEntryId).ToHashSet()
            .SetEquals(entry.EntryRefs.Where(r => r.Kind == FwEntryRefKind.ComplexForm).SelectMany(r => r.ComponentIds)));
        different.Select(entry => entry.Id).Should().BeEmpty("the components are the same data as the complex form references");
    }

    private static void CopyMissingWritingSystemDefinitions(string originalFolder, string roundTripFolder)
    {
        var source = Path.Combine(originalFolder, "WritingSystemStore");
        var destination = Path.Combine(roundTripFolder, "WritingSystemStore");
        if (!Directory.Exists(source)) return;
        Directory.CreateDirectory(destination);
        foreach (var ldml in Directory.EnumerateFiles(source, "*.ldml"))
        {
            var target = Path.Combine(destination, Path.GetFileName(ldml));
            if (!File.Exists(target)) File.Copy(ldml, target);
        }
    }

    private static readonly string[] SkipDirectories = [".hg", "Temp", "BackupSettings"];
    private static readonly string[] SkipExtensions = [".bak", ".fwbackup", ".lock"];

    private static void CopyProject(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            if (SkipExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) continue;
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }
        foreach (var dir in Directory.EnumerateDirectories(source))
        {
            var name = Path.GetFileName(dir);
            if (SkipDirectories.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            CopyProject(dir, Path.Combine(destination, name));
        }
    }

    private void Log(string message) => output.WriteLine($"[{_clock.Elapsed:mm\\:ss}] {message}");
}
