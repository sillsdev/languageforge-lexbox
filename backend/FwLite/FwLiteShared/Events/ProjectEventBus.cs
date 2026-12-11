using System.Reactive.Linq;
using System.Threading.Channels;
using LcmCrdt;
using Microsoft.Extensions.Logging;
using MiniLcm.Models;

namespace FwLiteShared.Events;

public class ProjectEventBus : IDisposable
{

    private readonly GlobalEventBus _globalEventBus;
    private readonly ILogger<ProjectEventBus> _logger;

    public ProjectEventBus(GlobalEventBus globalEventBus,
        ILogger<ProjectEventBus> logger
        )
    {
        _globalEventBus = globalEventBus;
        _logger = logger;
    }

    public void PublishEvent(IProjectIdentifier project, IFwEvent @event)
    {
        if (@event.IsGlobal)
        {
            _globalEventBus.PublishEvent(@event);
            return;
        }
        _logger.LogTrace("Publishing project event {@event}", @event);
        _globalEventBus.PublishEvent(new ProjectEvent(@event, project));
    }

    public void PublishEntriesChanged(IProjectIdentifier project,
        Guid[] changedEntryIds,
        Guid[] deletedEntryIds)
    {
        PublishEvent(project, new EntriesChangedEvent(changedEntryIds, deletedEntryIds));
    }

    public void PublishEntryChanged(IProjectIdentifier project, Guid entryId)
    {
        PublishEntriesChanged(project, [entryId], []);
    }

    public void PublishEntryDeleted(IProjectIdentifier project, Guid entryId)
    {
        PublishEntriesChanged(project, [], [entryId]);
    }

    public void PublishCommentsChanged(IProjectIdentifier project)
    {
        PublishEvent(project, new CommentsChangedEvent());
    }

    private IObservable<T> OnProjectEvent<T>(IProjectIdentifier project) where T : IFwEvent
    {
        return _globalEventBus.OnGlobalEvent
            .OfType<ProjectEvent>()
            .Where(e => e.MatchesProject(project) && e.Event is T)
            .Select(e => (T)e.Event);
    }

    public IObservable<EntriesChangedEvent> OnEntriesChanged(IProjectIdentifier project)
    {
        return OnProjectEvent<EntriesChangedEvent>(project);
    }

    public IObservable<CommentsChangedEvent> OnCommentsChanged(IProjectIdentifier project)
    {
        return OnProjectEvent<CommentsChangedEvent>(project);
    }

    internal const int MaxQueuedEntriesChanges = 100;

    /// <summary>
    /// Subscribes to the entry changes of every project, from now on. A reader that falls
    /// <see cref="MaxQueuedEntriesChanges"/> behind gets the changes queued and then nothing more, so that it can tell
    /// it missed some, as it does when the bus completes.
    /// </summary>
    public EntriesChangedSubscription SubscribeToEntriesChanged()
    {
        var channel = Channel.CreateBounded<ProjectEntriesChanged>(
            new BoundedChannelOptions(MaxQueuedEntriesChanges) { SingleReader = true });
        var subscription = _globalEventBus.OnGlobalEvent
            .OfType<ProjectEvent>()
            .Where(e => e.Event is EntriesChangedEvent)
            .Subscribe(
                e =>
                {
                    var changed = (EntriesChangedEvent)e.Event;
                    if (channel.Writer.TryWrite(new(e.Project.Name, changed.ChangedEntryIds, changed.DeletedEntryIds)))
                        return;
                    if (channel.Writer.TryComplete())
                        _logger.LogWarning("Entry change subscription fell {Max} changes behind and was ended",
                            MaxQueuedEntriesChanges);
                },
                () => channel.Writer.TryComplete());
        return new EntriesChangedSubscription(channel, subscription);
    }

    public void Dispose()
    {
    }
}
