using LcmCrdt;
using LcmCrdt.Changes;
using LcmCrdt.Data;
using LcmCrdt.Harmony;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniLcm.Models.Lcm;
using SIL.Harmony;
using SIL.Harmony.Changes;
using SIL.LCModel;
using SIL.LCModel.Infrastructure;

namespace LcmStore;

/// <summary>Kept in the project's database, but not synced.</summary>
/// <param name="LastCommitRow">Every commit up to this one is in what liblcm loads.</param>
/// <param name="LastCommitId">Tells whether <paramref name="LastCommitRow"/> still is the same commit.</param>
/// <param name="NotInMiniLcm">Objects liblcm changed that MiniLcm doesn't have the change of yet.</param>
internal sealed record StoreState(long LastCommitRow, Guid LastCommitId, HashSet<Guid> NotInMiniLcm)
{
    public const string Key = "lcm-store:state";
}

/// <summary>
/// Writes to MiniLcm what liblcm saves. It has two steps because liblcm's objects can only be read on the thread that saves,
/// and the CRDT project can only be written on another.
/// </summary>
internal interface IMiniLcmWriter
{
    /// <summary>Reads the current MiniLcm data of the objects from liblcm.</summary>
    /// <param name="newSenses">What <see cref="SenseStore"/> has for senses that have to be created.</param>
    /// <returns>Writes it to the CRDT project, as part of the current transaction.</returns>
    Func<Task> Prepare(IEnumerable<Guid> changedObjects, IEnumerable<Guid> deletedEntries, IReadOnlyDictionary<Guid, SenseDetails> newSenses);
}

/// <summary>
/// Keeps an LCM project in an FW Lite project's database. A save is one transaction. The part FW Lite knows is written through
/// <see cref="IMiniLcmWriter"/>, as the changes FW Lite makes itself. The rest of a sense goes to the same
/// <see cref="Sense"/> with <see cref="SenseStore"/>. Everything else is written as <see cref="LcmObject"/>s, which also repeat
/// what FW Lite has of those.
/// </summary>
internal sealed class CrdtObjectStore(IServiceProvider services, CrdtProject project) : IObjectStore
{
    private readonly IDbContextFactory<LcmCrdtDbContext> _dbContextFactory = services.GetRequiredService<IDbContextFactory<LcmCrdtDbContext>>();
    private readonly HarmonyChangeWriter _changeWriter = services.GetRequiredService<HarmonyChangeWriter>();
    private readonly ScopeTransaction _transaction = services.GetRequiredService<ScopeTransaction>();
    private readonly DataModel _dataModel = services.GetRequiredService<DataModel>();
    private readonly SenseStore _senses = new(services.GetRequiredService<DataModel>());
    private List<IChange> _repairs = [];
    private FileStream? _lock;
    private int? _newProjectVersion;
    private (long Row, Guid Id) _seen;

    /// <summary>Null while liblcm is opening the project, when its objects can't be used yet.</summary>
    public IMiniLcmWriter? MiniLcmWriter { get; set; }

    public StoreState? State { get; private set; }
    public bool HasUnseenCommits => State is null || State.LastCommitRow != _seen.Row;

    public ObjectStoreHeader Open(string path, bool create, int currentModelVersion)
    {
        _lock = Lock(path);
        return Wait(async () =>
        {
            await using var db = await _dbContextFactory.CreateDbContextAsync();
            var info = await FindInfo(db);
            if (create)
            {
                if (info is not null) throw new InvalidOperationException("The project already has LCM data");
                _newProjectVersion = currentModelVersion;
                return new ObjectStoreHeader(currentModelVersion, []);
            }
            if (info is null) throw new InvalidOperationException("The project has no LCM data, so only FW Lite can open it");
            State = await _dataModel.GetLocalState<StoreState>(StoreState.Key);
            // After a rebuild of the database the rows can have other numbers. Then everything counts as new.
            if (State is not null && await CommitAt(db, State.LastCommitRow) != State.LastCommitId) State = null;
            _seen = await LastCommit(db);
            _senses.SetCustomFields(info.CustomFields.Values);
            return new ObjectStoreHeader(info.ModelVersion, [.. info.CustomFields.Values.Select(ToStored)]);
        });
    }

    public IEnumerable<StoredObject> ReadAll()
    {
        return Wait(async () =>
        {
            await using var db = await _dbContextFactory.CreateDbContextAsync();
            var info = await FindInfo(db) ?? throw new InvalidOperationException("The project has no LCM data");
            var objects = await db.LcmObjects.ToListAsync();
            (var senses, _repairs) = await _senses.Read(db, objects);
            return LcmObjectReader.Read([.. objects, .. senses], info);
        });
    }

    private static Task<LcmProjectInfo?> FindInfo(LcmCrdtDbContext db) =>
        db.LcmProjectInfo.SingleOrDefaultAsync(info => info.Id == LcmProjectInfo.ProjectInfoId);

    public void Commit(ObjectStoreCommit commit)
    {
        if (commit.CustomFields is not null) _senses.SetCustomFields(commit.CustomFields.Select(FromStored));
        var senses = _senses.Analyze(commit);
        var writeMiniLcm = MiniLcmWriter?.Prepare(commit.Saved.Select(obj => obj.Id),
            EntriesAmong(commit.Deleted), _senses.ReadDetails(senses));
        Wait(async () =>
        {
            if (_newProjectVersion is not null)
            {
                // One transaction of its own, which is much faster for a whole project. MiniLcm has the data already.
                var all = await FindChanges(commit, senses.Ids);
                await using (var db = await _dbContextFactory.CreateDbContextAsync())
                {
                    all.AddRange((await _senses.FindChanges(db, senses, isImport: true, isInMiniLcm: true)).SelectMany(changes => changes));
                }
                await _changeWriter.AddChanges(all);
                await using (var db = await _dbContextFactory.CreateDbContextAsync()) await _senses.Verify(db, senses, isInMiniLcm: true);
                _newProjectVersion = null;
                await MarkSeen([]);
                return true;
            }
            await _transaction.Run(project.DbPath, async () =>
            {
                await using (var db = await _dbContextFactory.CreateDbContextAsync())
                {
                    if (await LastCommit(db) != _seen)
                    {
                        throw new InvalidOperationException(
                            "Another program changed the project while it was open here. Close the project and open it again.");
                    }
                }
                if (_repairs.Count > 0) await _changeWriter.AddChanges(_repairs);
                var changes = await FindChanges(commit, senses.Ids);
                if (changes.Count > 0) await _changeWriter.AddChanges(changes);
                HashSet<Guid> notInMiniLcm = [.. State?.NotInMiniLcm ?? []];
                var isInMiniLcm = writeMiniLcm is not null;
                if (writeMiniLcm is null) notInMiniLcm.UnionWith([.. commit.Saved.Select(obj => obj.Id), .. commit.Deleted]);
                else await writeMiniLcm();
                await using (var db = await _dbContextFactory.CreateDbContextAsync())
                {
                    foreach (var group in InCommits(await _senses.FindChanges(db, senses, isImport: false, isInMiniLcm))) await _changeWriter.AddChanges(group);
                }
                await using (var db = await _dbContextFactory.CreateDbContextAsync()) await _senses.Verify(db, senses, isInMiniLcm);
                await MarkSeen(notInMiniLcm, keepState: !isInMiniLcm);
            });
            _repairs = [];
            // Only now, because a failed transaction leaves the database as it was
            await using var after = await _dbContextFactory.CreateDbContextAsync();
            _seen = await LastCommit(after);
            State = await _dataModel.GetLocalState<StoreState>(StoreState.Key);
            return true;
        });
    }

    /// <summary>Records that liblcm and MiniLcm have the same data now, and writes what is left to do for that.</summary>
    public void Reconciled(Func<Task>? writeMiniLcm)
    {
        Wait(async () =>
        {
            await _transaction.Run(project.DbPath, async () =>
            {
                if (_repairs.Count > 0) await _changeWriter.AddChanges(_repairs);
                if (writeMiniLcm is not null) await writeMiniLcm();
                await MarkSeen([]);
            });
            _repairs = [];
            await using var db = await _dbContextFactory.CreateDbContextAsync();
            _seen = await LastCommit(db);
            State = await _dataModel.GetLocalState<StoreState>(StoreState.Key);
            return true;
        });
    }

    /// <summary>The ids that are of an entry, also if it is deleted.</summary>
    public List<Guid> EntriesAmong(IReadOnlyCollection<Guid> ids) => Wait(() => FindEntries(ids));

    public void Dispose()
    {
        // liblcm renames a project by moving its files, which an open connection prevents
        using (var connection = new SqliteConnection(LcmCrdtKernel.DbConnectionString(project.DbPath))) SqliteConnection.ClearPool(connection);
        _lock?.Dispose();
        _lock = null;
    }

    private async Task MarkSeen(HashSet<Guid> notInMiniLcm, bool keepState = false)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var last = await LastCommit(db);
        // While opening, the commits from elsewhere still have to go to liblcm. Its own commit will then count as one of those.
        if (keepState) last = State is null ? (0, Guid.Empty) : (State.LastCommitRow, State.LastCommitId);
        await _dataModel.SetLocalState(StoreState.Key, new StoreState(last.Row, last.Id, notInMiniLcm));
    }

    /// <summary>Lists for one commit each, which <see cref="HarmonyChangeWriter"/> would otherwise split in any place.</summary>
    private static IEnumerable<List<IChange>> InCommits(List<List<IChange>> groups)
    {
        var commit = new List<IChange>();
        foreach (var group in groups)
        {
            if (commit.Count > 0 && commit.Count + group.Count > 100)
            {
                yield return commit;
                commit = [];
            }
            commit.AddRange(group);
        }
        if (commit.Count > 0) yield return commit;
    }

    private async Task<List<IChange>> FindChanges(ObjectStoreCommit commit, HashSet<Guid> keptElsewhere)
    {
        var changes = new List<IChange>();
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var info = await FindInfo(db);
        var fields = commit.CustomFields is null ? null : DiffCustomFields(info?.CustomFields ?? [], commit.CustomFields);
        if (info is null || info.ModelVersion < commit.ModelVersion || fields is { Count: > 0 })
            changes.Add(new SaveLcmProjectInfoChange { ModelVersion = commit.ModelVersion, CustomFields = fields is { Count: > 0 } ? fields : null });

        var stored = info is null ? [] : await LoadStored(db, commit);
        changes.AddRange(LcmObjectDiff.Diff(commit.Saved, commit.Deleted, stored, keptElsewhere));
        return changes;
    }

    /// <summary>What <see cref="LcmObjectDiff.Diff"/> needs.</summary>
    private static async Task<Dictionary<Guid, LcmObject>> LoadStored(LcmCrdtDbContext db, ObjectStoreCommit commit)
    {
        var stored = new Dictionary<Guid, LcmObject>();
        var savedIds = commit.Saved.Select(obj => obj.Id).ToList();
        await Load([.. savedIds, .. commit.Deleted, .. commit.Saved.SelectMany(obj => obj.Fields).Where(field => field.IsOwning).SelectMany(field => field.Targets)]);
        foreach (var ids in savedIds.Chunk(500))
        {
            foreach (var child in await db.LcmObjects.Where(obj => obj.OwnerId != null && ids.Contains(obj.OwnerId.Value)).ToListAsync())
                stored[child.ObjectId] = child;
        }
        while (await Load(stored.Values.Select(obj => obj.OwnerId).OfType<Guid>()))
        {
        }
        return stored;

        async Task<bool> Load(IEnumerable<Guid> ids)
        {
            var any = false;
            foreach (var chunk in ids.Where(id => !stored.ContainsKey(id)).Distinct().ToList().Chunk(500))
            {
                foreach (var obj in await db.LcmObjects.Where(obj => chunk.Contains(obj.ObjectId)).ToListAsync())
                {
                    stored[obj.ObjectId] = obj;
                    any = true;
                }
            }
            return any;
        }
    }

    private async Task<List<Guid>> FindEntries(IReadOnlyCollection<Guid> ids)
    {
        var entries = new List<Guid>();
        if (ids.Count == 0) return entries;
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        foreach (var chunk in ids.Chunk(500))
        {
            entries.AddRange(await db.LcmObjects.Where(obj => obj.ClassName == LexEntryTags.kClassName && chunk.Contains(obj.ObjectId))
                .Select(obj => obj.ObjectId).ToListAsync());
        }
        return entries;
    }

    private static Dictionary<string, LcmCustomField?> DiffCustomFields(Dictionary<string, LcmCustomField> before,
        IReadOnlyList<StoredCustomField> after)
    {
        var fields = after.Select(FromStored).ToDictionary(field => LcmCustomField.Key(field.ClassName, field.Name));
        var changes = fields.Where(field => before.GetValueOrDefault(field.Key) != field.Value)
            .ToDictionary(field => field.Key, LcmCustomField? (field) => field.Value);
        foreach (var key in before.Keys.Except(fields.Keys)) changes.Add(key, null);
        return changes;
    }

    private static LcmCustomField FromStored(StoredCustomField field) => new(field.ClassName, field.Name, field.Label,
        field.Type, field.DestinationClass, field.WritingSystemSelector, field.HelpString, field.ListRoot);

    private static StoredCustomField ToStored(LcmCustomField field) => new()
    {
        ClassName = field.ClassName,
        Name = field.Name,
        Label = field.Label,
        Type = field.Type,
        DestinationClass = field.DestinationClass,
        WritingSystemSelector = field.WritingSystemSelector,
        HelpString = field.HelpString,
        ListRoot = field.ListRoot,
    };

    // Harmony only adds commits, so the row number tells what is new. Their dates don't: a synced commit can be older.
    private static async Task<(long Row, Guid Id)> LastCommit(LcmCrdtDbContext db)
    {
        var last = await db.Database.SqlQueryRaw<CommitRow>("SELECT rowid AS \"Row\", \"Id\" FROM \"Commits\" ORDER BY rowid DESC LIMIT 1").ToListAsync();
        return last is [var commit] ? (commit.Row, commit.Id) : (0, Guid.Empty);
    }

    private static async Task<Guid> CommitAt(LcmCrdtDbContext db, long row)
    {
        var commits = await db.Database.SqlQueryRaw<CommitRow>("SELECT rowid AS \"Row\", \"Id\" FROM \"Commits\" WHERE rowid = {0}", row).ToListAsync();
        return commits is [var commit] ? commit.Id : Guid.Empty;
    }

    private sealed record CommitRow(long Row, Guid Id);

    private static FileStream Lock(string path)
    {
        try
        {
            return new FileStream(path + ".lcm-lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException)
        {
            throw new LcmFileLockedException($"The project '{path}' is open in another program.");
        }
    }

    // liblcm isn't async, and the caller can be a UI thread that the awaited work would wait for.
    private static T Wait<T>(Func<Task<T>> run) => Task.Run(run).GetAwaiter().GetResult();
}
