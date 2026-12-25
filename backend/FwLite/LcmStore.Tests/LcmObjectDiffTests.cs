using LcmCrdt.Changes;
using MiniLcm.Models.Lcm;
using SIL.Harmony.Core;
using SIL.LCModel.Infrastructure;

namespace LcmStore.Tests;

/// <summary>From liblcm's objects to changes, and from what those make in the database back to liblcm's objects.</summary>
public class LcmObjectDiffTests
{
    private readonly Dictionary<Guid, LcmObject> _stored = [];
    private readonly LcmProjectInfo _info = new() { CustomFields = { ["Thing/Known"] = new("Thing", "Known", null, "String", 0, 0, null, Guid.Empty) } };
    private readonly Guid _root = Guid.NewGuid();
    private readonly Guid _a = Guid.NewGuid();
    private readonly Guid _b = Guid.NewGuid();
    private readonly Guid _c = Guid.NewGuid();

    private static StoredObject Thing(Guid id, Guid? owner, params StoredField[] fields) => new(id, "Thing", owner, fields);
    private static StoredField Children(params Guid[] ids) => StoredField.Objects("Children", StoredFieldKind.OwningSequence, ids);
    private static StoredField Child(Guid id) => StoredField.Objects("Child", StoredFieldKind.OwningAtomic, [id]);
    private static StoredField See(params Guid[] ids) => StoredField.Objects("See", StoredFieldKind.ReferenceSequence, ids);

    private async Task<List<SaveLcmObjectChange>> Save(StoredObject[] saved, params Guid[] deleted)
    {
        var changes = LcmObjectDiff.Diff(saved, deleted, _stored);
        foreach (var change in changes) await Apply(change);
        return changes;
    }

    private async Task Apply(SaveLcmObjectChange change)
    {
        if (_stored.TryGetValue(change.ObjectId, out var obj)) await change.ApplyChange(obj, new Context(_stored));
        else _stored[change.ObjectId] = await change.NewEntity(null!, new Context(_stored));
    }

    private Dictionary<Guid, StoredObject> Read() => LcmObjectReader.Read(_stored.Values, _info).ToDictionary(obj => obj.Id);

    private Guid[] ReadTargets(Guid id, string field) => [.. Read()[id].Fields.Single(f => f.Name == field).Targets];

    private Task<List<SaveLcmObjectChange>> SaveTree() => Save([
        Thing(_root, null, Children(_a, _b, _c), StoredField.Value("Name", "<N/>")),
        Thing(_a, _root, StoredField.MultiAlt("Gloss", "en", "<A/>"), StoredField.MultiAlt("Gloss", "fr", "<F/>")),
        Thing(_b, _root, See(_a, _c, _a)),
        Thing(_c, _root),
    ]);

    [Fact]
    public async Task WhatIsSavedIsRead()
    {
        await SaveTree();

        var objects = Read();
        objects.Keys.Should().BeEquivalentTo([_root, _a, _b, _c]);
        objects[_a].OwnerId.Should().Be(_root);
        objects[_a].Fields.Select(f => (f.Alt, f.Xml)).Should().BeEquivalentTo([("en", "<A/>"), ("fr", "<F/>")]);
        ReadTargets(_root, "Children").Should().Equal(_a, _b, _c);
        ReadTargets(_b, "See").Should().Equal(_a, _c, _a);
    }

    [Fact]
    public async Task SavingTheSameAgainChangesNothing()
    {
        await SaveTree();
        (await SaveTree()).Should().BeEmpty();
    }

    [Fact]
    public async Task AChangeHasOnlyWhatChanged()
    {
        await SaveTree();

        var changes = await Save([Thing(_a, _root, StoredField.MultiAlt("Gloss", "en", "<New/>"), StoredField.MultiAlt("Gloss", "fr", "<F/>"))]);

        var change = changes.Should().ContainSingle().Subject;
        change.Alternatives!["Gloss"].Should().Equal(new Dictionary<string, string?> { ["en"] = "<New/>" });
        (change.Owner, change.Values, change.References, change.IsDeleted).Should().Be((null, null, null, null));
    }

    [Fact]
    public async Task MovingAnItemChangesOnlyThatItem()
    {
        await SaveTree();

        var changes = await Save([Thing(_root, null, Children(_c, _a, _b), StoredField.Value("Name", "<N/>"))]);

        changes.Should().ContainSingle().Which.ObjectId.Should().Be(_c);
        ReadTargets(_root, "Children").Should().Equal(_c, _a, _b);
    }

    [Fact]
    public async Task RemovedValuesAndReferencesAreRemoved()
    {
        await SaveTree();
        await Save([Thing(_root, null, Children(_a, _b, _c)), Thing(_a, _root), Thing(_b, _root, See(_c))]);

        Read()[_root].Fields.Should().ContainSingle();
        Read()[_a].Fields.Should().BeEmpty();
        ReadTargets(_b, "See").Should().Equal(_c);
    }

    [Fact]
    public async Task ADeletedObjectCanComeBack()
    {
        await SaveTree();
        var deletion = await Save([Thing(_root, null, Children(_b, _c), StoredField.Value("Name", "<N/>"))], _a);
        deletion.Should().ContainSingle().Which.IsDeleted.Should().BeTrue();
        Read().Should().NotContainKey(_a);
        ReadTargets(_b, "See").Should().Equal(_c);

        await SaveTree();
        Read().Should().ContainKey(_a);
        ReadTargets(_root, "Children").Should().Equal(_a, _b, _c);
    }

    [Fact]
    public async Task SwappingAnOwnerAndWhatItOwnsWorks()
    {
        await Save([Thing(_root, null, Child(_a)), Thing(_a, _root, Child(_b)), Thing(_b, _a)]);
        await Save([Thing(_root, null, Child(_b)), Thing(_b, _root, Child(_a)), Thing(_a, _b)]);

        ReadTargets(_root, "Child").Should().Equal(_b);
        ReadTargets(_b, "Child").Should().Equal(_a);
    }

    [Fact]
    public async Task TwoPeopleAddingToAListBothKeepTheirItem()
    {
        await SaveTree();
        var before = _stored.ToDictionary(pair => pair.Key, pair => pair.Value.Copy());
        Guid one = Guid.NewGuid(), two = Guid.NewGuid();
        var first = LcmObjectDiff.Diff([Thing(_root, null, Children(_a, one, _b, _c), StoredField.Value("Name", "<N/>")), Thing(one, _root)], [], before);
        var second = LcmObjectDiff.Diff([Thing(_root, null, Children(_a, _b, _c, two), StoredField.Value("Name", "<N/>")), Thing(two, _root)], [], before);
        foreach (var change in first.Concat(second)) await Apply(change);

        ReadTargets(_root, "Children").Should().Equal(_a, one, _b, _c, two);
    }

    [Fact]
    public async Task TwoPeopleMovingObjectsIntoEachOtherMakesNoLoop()
    {
        await SaveTree();
        await Apply(new SaveLcmObjectChange(_a, "Thing") { Owner = new LcmOwner(_b, "Child", LcmFieldKind.Atomic, 0) });
        await Apply(new SaveLcmObjectChange(_b, "Thing") { Owner = new LcmOwner(_a, "Child", LcmFieldKind.Atomic, 0) });

        Read().Keys.Should().BeEquivalentTo([_root, _a, _b, _c]);
        ReadTargets(_b, "Child").Should().Equal(_a);
    }

    [Fact]
    public async Task OfTwoObjectsInAFieldForOneTheSecondIsLeftOutAndThenDeleted()
    {
        await Save([Thing(_root, null)]);
        foreach (var id in new[] { _a, _b })
            await Apply(new SaveLcmObjectChange(id, "Thing") { Owner = new LcmOwner(_root, "Child", LcmFieldKind.Atomic, 0) });
        var (kept, left) = _a.CompareTo(_b) < 0 ? (_a, _b) : (_b, _a);
        ReadTargets(_root, "Child").Should().Equal(kept);
        Read().Should().NotContainKey(left);

        await Save([Thing(_root, null, Child(kept))]);
        _stored[left].IsDeleted.Should().BeTrue();
    }

    [Fact]
    public async Task WhatIsAddedToADeletedObjectIsLeftOut()
    {
        await SaveTree();
        await Apply(new SaveLcmObjectChange(_a, "Thing") { IsDeleted = true });
        var added = Guid.NewGuid();
        await Apply(new SaveLcmObjectChange(added, "Thing") { Owner = new LcmOwner(_a, "Child", LcmFieldKind.Atomic, 0) });
        await Apply(new SaveLcmObjectChange(_c, "Thing") { References = new() { ["See"] = new(LcmFieldKind.Sequence, [new(added)]) } });

        Read().Should().NotContainKeys(_a, added);
        Read()[_c].Fields.Should().BeEmpty();
    }

    [Fact]
    public async Task FieldsWithoutADefinitionAreLeftOut()
    {
        await Save([Thing(_root, null, StoredField.Value("custom:Known", "<K/>"), StoredField.Value("custom:Gone", "<G/>"))]);
        Read()[_root].Fields.Should().ContainSingle().Which.Name.Should().Be("custom:Known");
    }

    private sealed class Context(Dictionary<Guid, LcmObject> objects) : IChangeContext
    {
        public CommitBase Commit => throw new NotSupportedException();
        public ValueTask<T?> GetCurrent<T>(Guid entityId) where T : class =>
            ValueTask.FromResult(objects.Values.SingleOrDefault(obj => obj.Id == entityId) as T);
        public ValueTask<IObjectSnapshot?> GetSnapshot(Guid entityId) => throw new NotSupportedException();
        public IAsyncEnumerable<object> GetObjectsReferencing(Guid entityId, bool includeDeleted = false) => throw new NotSupportedException();
        public IAsyncEnumerable<T> GetObjectsOfType<T>(string jsonTypeName, bool includeDeleted = false) where T : class => throw new NotSupportedException();
    }
}
