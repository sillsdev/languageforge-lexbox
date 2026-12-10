using FwLiteShared.Events;
using Microsoft.Extensions.Logging.Abstractions;
using MiniLcm.Models;

namespace FwLiteShared.Tests.Events;

public class ProjectEventBusTests
{
    private record Project(string Name, ProjectDataFormat DataFormat) : IProjectIdentifier;

    private readonly GlobalEventBus _globalBus = new(NullLogger<GlobalEventBus>.Instance);
    private readonly ProjectEventBus _bus;

    public ProjectEventBusTests()
    {
        _bus = new ProjectEventBus(_globalBus, NullLogger<ProjectEventBus>.Instance);
    }

    /// <summary>Starts reading the stream, so the changes published after this are in it.</summary>
    private async Task<(IAsyncEnumerator<ProjectEntriesChanged> reader, ValueTask<bool> next)> StartReading(
        CancellationToken cancellationToken = default)
    {
        var reader = _bus.StreamEntriesChanged(cancellationToken).GetAsyncEnumerator(cancellationToken);
        var next = reader.MoveNextAsync();
        await Task.Yield();
        return (reader, next);
    }

    [Fact]
    public async Task StreamEntriesChanged_YieldsEachProjectsChanges_NamedByProjectCode()
    {
        var (reader, next) = await StartReading();
        await using var _ = reader;
        var changed = Guid.NewGuid();
        var deleted = Guid.NewGuid();

        _bus.PublishEntriesChanged(new Project("lexicon-a", ProjectDataFormat.Harmony), [changed], []);
        _bus.PublishEntriesChanged(new Project("lexicon-b", ProjectDataFormat.FwData), [], [deleted]);

        (await next).Should().BeTrue();
        reader.Current.Should().BeEquivalentTo(new ProjectEntriesChanged("lexicon-a", [changed], []));
        (await reader.MoveNextAsync()).Should().BeTrue();
        reader.Current.Should().BeEquivalentTo(new ProjectEntriesChanged("lexicon-b", [], [deleted]));
    }

    [Fact]
    public async Task StreamEntriesChanged_SkipsOtherEvents()
    {
        var (reader, next) = await StartReading();
        await using var _ = reader;
        var project = new Project("lexicon-a", ProjectDataFormat.Harmony);
        var changed = Guid.NewGuid();

        _bus.PublishCommentsChanged(project);
        _globalBus.PublishEvent(new UserNotificationEvent("not an entry change"));
        _bus.PublishEntryChanged(project, changed);

        (await next).Should().BeTrue();
        reader.Current.Should().BeEquivalentTo(new ProjectEntriesChanged("lexicon-a", [changed], []));
    }

    [Fact]
    public async Task StreamEntriesChanged_Ends_WhenCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        var (reader, next) = await StartReading(cancellation.Token);
        await using var _ = reader;

        await cancellation.CancelAsync();

        var reading = async () => await next;
        await reading.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task StreamEntriesChanged_Ends_WhenTheBusCompletes()
    {
        var (reader, next) = await StartReading();
        await using var _ = reader;

        _globalBus.Dispose();

        (await next).Should().BeFalse();
    }

    [Fact]
    public async Task StreamEntriesChanged_KeepsTheNewestChanges_WhenTheReaderFallsBehind()
    {
        var (reader, next) = await StartReading();
        await using var _ = reader;
        var project = new Project("lexicon-a", ProjectDataFormat.Harmony);
        _bus.PublishEntryChanged(project, Guid.NewGuid());
        (await next).Should().BeTrue();
        var changes = Enumerable.Range(0, ProjectEventBus.MaxQueuedEntriesChanges + 2)
            .Select(_ => Guid.NewGuid()).ToArray();

        foreach (var change in changes) _bus.PublishEntryChanged(project, change);

        (await reader.MoveNextAsync()).Should().BeTrue();
        reader.Current.ChangedEntryIds.Should().Equal(changes[2]);
    }
}
