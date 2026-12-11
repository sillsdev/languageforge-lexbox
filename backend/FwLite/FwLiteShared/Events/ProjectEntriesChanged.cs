using System.Threading.Channels;

namespace FwLiteShared.Events;

/// <summary>
/// An <see cref="EntriesChangedEvent"/> named by the code of the project it happened in.
/// </summary>
public record ProjectEntriesChanged(string ProjectCode, Guid[] ChangedEntryIds, Guid[] DeletedEntryIds);

/// <summary>
/// The entry changes published since <see cref="ProjectEventBus.SubscribeToEntriesChanged"/>, until disposed.
/// </summary>
public sealed class EntriesChangedSubscription(Channel<ProjectEntriesChanged> channel, IDisposable subscription)
    : IDisposable
{
    /// <summary>
    /// The changes, in publish order, until <paramref name="cancellationToken"/> is cancelled or the subscription ends.
    /// </summary>
    public IAsyncEnumerable<ProjectEntriesChanged> ReadAllAsync(CancellationToken cancellationToken) =>
        channel.Reader.ReadAllAsync(cancellationToken);

    public void Dispose()
    {
        subscription.Dispose();
        channel.Writer.TryComplete();
    }
}
