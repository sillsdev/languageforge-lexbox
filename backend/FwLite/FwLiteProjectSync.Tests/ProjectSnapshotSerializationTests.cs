using FwDataMiniLcmBridge;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using FwLiteProjectSync.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;

namespace FwLiteProjectSync.Tests;

public class ProjectSnapshotSerializationTests
{
    private const string LiveSnapshotName = "sena-3-live_snapshot.verified.txt";

    private readonly ProjectSnapshotService snapshotService;

    public ProjectSnapshotSerializationTests()
    {
        var crdtServices = new ServiceCollection()
            .AddSyncServices(nameof(ProjectSnapshotSerializationTests));
        snapshotService = crdtServices.BuildServiceProvider()
            .GetRequiredService<ProjectSnapshotService>();
    }

    public static IEnumerable<object[]> GetFrozenSena3SnapshotNames()
    {
        return Directory.GetFiles(RelativePath("Snapshots"), "sena-3_snapshot.*.verified.txt")
            .Select(file => new object[] { Path.GetFileName(file) });
    }

    // The dated files are frozen: old on-disk formats that must keep loading. Never edit them.
    [Theory]
    [MemberData(nameof(GetFrozenSena3SnapshotNames))]
    public async Task FrozenSena3SnapshotsDeserialize(string sourceSnapshotName)
    {
        var fwDataProject = CopySnapshotToProject(Path.Combine("Snapshots", sourceSnapshotName));

        var snapshot = await snapshotService.GetProjectSnapshot(fwDataProject)
            ?? throw new InvalidOperationException("Failed to load verified snapshot");

        snapshot.Entries.Single(e => e.Id == Guid.Parse("cd045907-e8fc-46a3-8f8d-f71bd956275f"))
            .Senses.Single().ExampleSentences.Single().Translations.Single().Text.Should().NotBeEmpty();
    }

    [Fact]
    [Trait("Category", "Verified")]
    public async Task LiveSena3SnapshotRoundTrips()
    {
        var fwDataProject = CopySnapshotToProject(LiveSnapshotName);
        var snapshotPath = ProjectSnapshotService.SnapshotPath(fwDataProject);
        var original = await ReadIndentedJson(snapshotPath);

        var snapshot = await snapshotService.GetProjectSnapshot(fwDataProject)
            ?? throw new InvalidOperationException("Failed to load verified snapshot");
        await ProjectSnapshotService.SaveProjectSnapshot(fwDataProject, snapshot);

        var roundTripped = await ReadIndentedJson(snapshotPath);
        // not Should().Be(): on a mismatch it prints both 4 MB strings
        if (roundTripped != original)
        {
            Assert.Fail(
                $"Loading and saving {LiveSnapshotName} changed it. {FirstDifference(original, roundTripped)}. " +
                $"If the model changed, update the file with {nameof(Sena3SyncTests)}.{nameof(Sena3SyncTests.LiveSena3Sync)}. " +
                "If a property was renamed, moved or retyped, first freeze the old format (backend/FwLite/AGENTS.md, Verify snapshots).");
        }
    }

    private static FwDataProject CopySnapshotToProject(string relativeSourcePath, [CallerMemberName] string fwDataProjectName = "")
    {
        var fwDataProject = new FwDataProject(
            fwDataProjectName,
            Path.Combine(".", nameof(ProjectSnapshotSerializationTests)));
        var snapshotPath = ProjectSnapshotService.SnapshotPath(fwDataProject);
        Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
        File.Copy(RelativePath(relativeSourcePath), snapshotPath, overwrite: true);
        return fwDataProject;
    }

    private static async Task<string> ReadIndentedJson(string path)
    {
        await using var stream = File.OpenRead(path);
        var node = await JsonNode.ParseAsync(stream) ?? throw new InvalidOperationException("Could not parse json node");
        return node.ToJsonString(IndentedDefaultJsonOptions);
    }

    private static string FirstDifference(string expected, string actual)
    {
        var expectedLines = expected.Split('\n');
        var actualLines = actual.Split('\n');
        var line = 0;
        while (line < expectedLines.Length && line < actualLines.Length && expectedLines[line] == actualLines[line]) line++;
        return $"First difference at line {line + 1}: expected '{expectedLines.ElementAtOrDefault(line)?.Trim()}', got '{actualLines.ElementAtOrDefault(line)?.Trim()}'";
    }

    private static readonly JsonSerializerOptions IndentedDefaultJsonOptions = new()
    {
        WriteIndented = true,
    };

    private static string RelativePath(string name, [CallerFilePath] string sourceFile = "")
    {
        return Path.Combine(
            Path.GetDirectoryName(sourceFile) ??
            throw new InvalidOperationException("Could not get directory of source file"),
            name);
    }
}
