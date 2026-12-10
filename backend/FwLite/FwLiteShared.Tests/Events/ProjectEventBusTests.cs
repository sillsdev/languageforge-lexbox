using FwLiteShared.Events;
using Microsoft.Extensions.Logging.Abstractions;
using MiniLcm.Models;

namespace FwLiteShared.Tests.Events;

public class ProjectEventBusTests
{
    private record Project(string Name, ProjectDataFormat DataFormat) : IProjectIdentifier;

    private readonly GlobalEventBus _globalBus = new(NullLogger<GlobalEventBus>.Instance);
    private readonly ProjectEventBus _bus;
    private readonly Project _project = new("lexicon-a", ProjectDataFormat.Harmony);

    public ProjectEventBusTests()
    {
        _bus = new ProjectEventBus(_globalBus, NullLogger<ProjectEventBus>.Instance);
    }

    private static async Task<List<ProjectEntriesChanged>> ReadUntilEnded(EntriesChangedSubscription subscription)
    {
        var changes = new List<ProjectEntriesChanged>();
        await foreach (var change in subscription.ReadAllAsync(CancellationToken.None)) changes.Add(change);
        return changes;
    }

    [Fact]
    public async Task SubscribeToEntriesChanged_YieldsEachProjectsChangesPublishedAfterSubscribing()
    {
        _bus.PublishEntryChanged(_project, Guid.NewGuid());
        var subscription = _bus.SubscribeToEntriesChanged();
        var otherProject = new Project("lexicon-b", ProjectDataFormat.FwData);
        var changed = Guid.NewGuid();
        var deleted = Guid.NewGuid();

        _bus.PublishEntriesChanged(_project, [changed], []);
        _bus.PublishEntriesChanged(otherProject, [], [deleted]);
        subscription.Dispose();

        (await ReadUntilEnded(subscription)).Should().BeEquivalentTo(
            [
                new ProjectEntriesChanged(_project.Name, [changed], []),
                new ProjectEntriesChanged(otherProject.Name, [], [deleted]),
            ],
            options => options.WithStrictOrdering());
    }

    [Fact]
    public async Task SubscribeToEntriesChanged_SkipsOtherEvents()
    {
        using var subscription = _bus.SubscribeToEntriesChanged();
        var changed = Guid.NewGuid();

        _bus.PublishCommentsChanged(_project);
        _globalBus.PublishEvent(new UserNotificationEvent("not an entry change"));
        _bus.PublishEntryChanged(_project, changed);
        subscription.Dispose();

        (await ReadUntilEnded(subscription)).Should().BeEquivalentTo(
            [new ProjectEntriesChanged(_project.Name, [changed], [])]);
    }

    [Fact]
    public async Task SubscribeToEntriesChanged_StopsReceiving_OnceDisposed()
    {
        var subscription = _bus.SubscribeToEntriesChanged();

        subscription.Dispose();
        _bus.PublishEntryChanged(_project, Guid.NewGuid());

        (await ReadUntilEnded(subscription)).Should().BeEmpty();
    }

    [Fact]
    public async Task SubscribeToEntriesChanged_Ends_WhenTheBusCompletes()
    {
        using var subscription = _bus.SubscribeToEntriesChanged();

        _globalBus.Dispose();

        (await ReadUntilEnded(subscription)).Should().BeEmpty();
    }

    [Fact]
    public async Task SubscribeToEntriesChanged_EndsAfterTheQueuedChanges_WhenTheReaderFallsBehind()
    {
        using var subscription = _bus.SubscribeToEntriesChanged();
        var changes = Enumerable.Range(0, ProjectEventBus.MaxQueuedEntriesChanges + 2)
            .Select(_ => Guid.NewGuid()).ToArray();

        foreach (var change in changes) _bus.PublishEntryChanged(_project, change);

        (await ReadUntilEnded(subscription)).Select(c => c.ChangedEntryIds.Single())
            .Should().Equal(changes.Take(ProjectEventBus.MaxQueuedEntriesChanges));
    }

    [Fact]
    public async Task ReadAllAsync_Ends_WhenCancelled()
    {
        using var subscription = _bus.SubscribeToEntriesChanged();
        using var cancellation = new CancellationTokenSource();
        var reading = ReadAll(subscription, cancellation.Token);

        await cancellation.CancelAsync();

        await reading.Awaiting(r => r).Should().ThrowAsync<OperationCanceledException>();
    }

    private static async Task ReadAll(EntriesChangedSubscription subscription, CancellationToken cancellationToken)
    {
        await foreach (var _ in subscription.ReadAllAsync(cancellationToken)) { }
    }
}
