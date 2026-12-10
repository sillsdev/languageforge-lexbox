namespace FwLiteShared.Events;

/// <summary>
/// An <see cref="EntriesChangedEvent"/> named by the code of the project it happened in.
/// </summary>
public record ProjectEntriesChanged(string ProjectCode, Guid[] ChangedEntryIds, Guid[] DeletedEntryIds);
