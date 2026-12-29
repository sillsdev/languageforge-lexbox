using MiniLcm;
using MiniLcm.Models;
using MiniLcm.SyncHelpers;

namespace LcmStore;

/// <summary>The parts of a project's MiniLcm data that a change can have touched. Lists are taken as a whole.</summary>
internal sealed class MiniLcmParts
{
    /// <summary>More entries than this are faster to read all at once.</summary>
    private const int ReadAllThreshold = 1000;

    public bool WritingSystems { get; set; }
    public bool Publications { get; set; }
    public bool PartsOfSpeech { get; set; }
    public bool SemanticDomains { get; set; }
    public bool ComplexFormTypes { get; set; }
    public bool MorphTypes { get; set; }
    /// <summary>Entries that don't exist (any more) can be among them.</summary>
    public HashSet<Guid> EntryIds { get; } = [];
    private bool _allEntries;
    /// <summary>A new publication can change any entry. So can a new writing system, see <see cref="AddEntriesOfNewWritingSystems"/>.</summary>
    public bool AllEntries
    {
        get => _allEntries || Publications;
        set => _allEntries = value;
    }

    public bool IsEmpty => !(AllEntries || WritingSystems || PartsOfSpeech || SemanticDomains || ComplexFormTypes || MorphTypes) && EntryIds.Count == 0;

    public static MiniLcmParts Everything() => new()
    {
        WritingSystems = true,
        Publications = true,
        PartsOfSpeech = true,
        SemanticDomains = true,
        ComplexFormTypes = true,
        MorphTypes = true,
        AllEntries = true,
    };

    /// <summary>A writing system that isn't in the target yet can have texts in any entry. Another change to one can't.</summary>
    public async Task AddEntriesOfNewWritingSystems(IMiniLcmReadApi source, IMiniLcmReadApi target)
    {
        if (!WritingSystems || AllEntries) return;
        AllEntries = !(await Ids(target)).IsSupersetOf(await Ids(source));

        static async Task<HashSet<(WritingSystemType, WritingSystemId)>> Ids(IMiniLcmReadApi api)
        {
            var writingSystems = await api.GetWritingSystems();
            return [.. writingSystems.Vernacular.Concat(writingSystems.Analysis).Select(ws => (ws.Type, ws.WsId))];
        }
    }

    public async Task<MiniLcmData> Read(IMiniLcmReadApi api)
    {
        return new MiniLcmData(
            WritingSystems ? await api.GetWritingSystems() : null,
            Publications ? await api.GetPublications().ToArrayAsync() : [],
            PartsOfSpeech ? await api.GetPartsOfSpeech().ToArrayAsync() : [],
            SemanticDomains ? await api.GetSemanticDomains().ToArrayAsync() : [],
            ComplexFormTypes ? await api.GetComplexFormTypes().ToArrayAsync() : [],
            MorphTypes ? await api.GetMorphTypes().ToArrayAsync() : [],
            await ReadEntries(api));
    }

    private async Task<Entry[]> ReadEntries(IMiniLcmReadApi api)
    {
        if (AllEntries) return await api.GetAllEntries().ToArrayAsync();
        if (EntryIds.Count > ReadAllThreshold)
            return await api.GetAllEntries().Where(entry => EntryIds.Contains(entry.Id)).ToArrayAsync();
        var entries = new List<Entry>();
        foreach (var id in EntryIds)
        {
            if (await api.GetEntry(id) is { } entry) entries.Add(entry);
        }
        return [.. entries];
    }
}

internal sealed record MiniLcmData(
    WritingSystems? WritingSystems,
    Publication[] Publications,
    PartOfSpeech[] PartsOfSpeech,
    SemanticDomain[] SemanticDomains,
    ComplexFormType[] ComplexFormTypes,
    MorphType[] MorphTypes,
    Entry[] Entries)
{
    /// <summary>
    /// Changes the project behind <paramref name="api"/>, which has this data now, to have <paramref name="after"/>. In the
    /// same order as the sync with a .fwdata file, so what entries refer to is there before them.
    /// </summary>
    /// <returns>The number of changes.</returns>
    public async Task<int> SyncTo(MiniLcmData after, IMiniLcmApi api)
    {
        var changes = 0;
        if (WritingSystems is not null && after.WritingSystems is not null)
            changes += await WritingSystemSync.Sync(WritingSystems, after.WritingSystems, api);
        changes += await PublicationSync.Sync(Publications, after.Publications, api);
        changes += await PartOfSpeechSync.Sync(PartsOfSpeech, after.PartsOfSpeech, api);
        changes += await SemanticDomainSync.Sync(SemanticDomains, after.SemanticDomains, api);
        changes += await ComplexFormTypeSync.Sync(ComplexFormTypes, after.ComplexFormTypes, api);
        changes += await MorphTypeSync.Sync(MorphTypes, after.MorphTypes, api);
        changes += await EntrySync.SyncFull(Entries, after.Entries, api);
        return changes;
    }

    /// <summary>The ids of everything that can be deleted.</summary>
    public IEnumerable<Guid> Ids() =>
    [
        .. Publications.Select(p => p.Id),
        .. PartsOfSpeech.Select(p => p.Id),
        .. SemanticDomains.Select(d => d.Id),
        .. ComplexFormTypes.Select(t => t.Id),
        .. Entries.Select(e => e.Id),
    ];

    public MiniLcmData Without(IReadOnlySet<Guid> ids)
    {
        if (ids.Count == 0) return this;
        return this with
        {
            Publications = [.. Publications.Where(p => !ids.Contains(p.Id))],
            PartsOfSpeech = [.. PartsOfSpeech.Where(p => !ids.Contains(p.Id))],
            SemanticDomains = [.. SemanticDomains.Where(d => !ids.Contains(d.Id))],
            ComplexFormTypes = [.. ComplexFormTypes.Where(t => !ids.Contains(t.Id))],
            Entries = [.. Entries.Where(e => !ids.Contains(e.Id))],
        };
    }
}
