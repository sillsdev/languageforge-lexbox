using FluentAssertions.Execution;
using MiniLcm.Models;
using MiniLcm.SyncHelpers;

namespace MiniLcm.Tests;

public abstract class ComplexFormComponentTestsBase : MiniLcmTestBase
{
    protected readonly Guid _complexFormEntryId = Guid.NewGuid();
    protected readonly Guid _componentEntryId = Guid.NewGuid();
    protected readonly Guid _componentSenseId1 = Guid.NewGuid();
    protected readonly Guid _componentSenseId2 = Guid.NewGuid();
    private Entry _complexFormEntry = null!;
    private Entry _componentEntry = null!;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _complexFormEntry = await Api.CreateEntry(new()
        {
            Id = _complexFormEntryId,
            LexemeForm = { { "en", "complex form" } }
        });
        _componentEntry = await Api.CreateEntry(new()
        {
            Id = _componentEntryId,
            LexemeForm = { { "en", "component" } },
            Senses =
            [
                new Sense
                {
                    Id = _componentSenseId1,
                    Gloss = { { "en", "component sense 1" } }
                },
                new Sense
                {
                    Id = _componentSenseId2,
                    Gloss = { { "en", "component sense 2" } }
                }
            ]
        });
    }

    [Fact]
    public async Task CreateComplexFormComponent_Works()
    {
        var component = await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        component.ComplexFormEntryId.Should().Be(_complexFormEntryId);
        component.ComponentEntryId.Should().Be(_componentEntryId);
        component.ComponentSenseId.Should().BeNull();
        component.ComplexFormHeadword.Should().Be("complex form");
        component.ComponentHeadword.Should().Be("component");
    }

    private async Task<Entry> CreateOtherEntry() =>
        await Api.CreateEntry(new() { Id = Guid.NewGuid(), LexemeForm = { { "en", "other" } } });

    private ComplexFormComponent SenseLinkedToWrongEntry(Entry wrongEntry) => new()
    {
        Id = Guid.NewGuid(),
        ComplexFormEntryId = _complexFormEntryId,
        ComponentEntryId = wrongEntry.Id,
        ComponentSenseId = _componentSenseId1,
    };

    [Fact]
    public async Task CreateComplexFormComponent_SenseFromAnotherEntry_Throws()
    {
        var other = await CreateOtherEntry();

        var act = () => Api.CreateComplexFormComponent(SenseLinkedToWrongEntry(other));

        await act.Should().ThrowAsync<FluentValidation.ValidationException>();
        (await Api.GetEntry(_complexFormEntryId))!.Components.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateEntry_AddingComponentWithSenseFromAnotherEntry_Throws()
    {
        var other = await CreateOtherEntry();
        var before = (await Api.GetEntry(_complexFormEntryId))!;
        var after = before.Copy();
        after.Components.Add(SenseLinkedToWrongEntry(other));

        var act = () => Api.UpdateEntry(before, after);

        await act.Should().ThrowAsync<FluentValidation.ValidationException>();
        (await Api.GetEntry(_complexFormEntryId))!.Components.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateEntry_WithComponentSenseFromAnotherEntry_Throws()
    {
        var other = await CreateOtherEntry();
        var entryId = Guid.NewGuid();
        var component = SenseLinkedToWrongEntry(other);
        component.ComplexFormEntryId = entryId;

        var act = () => Api.CreateEntry(new()
        {
            Id = entryId,
            LexemeForm = { { "en", "new complex form" } },
            Components = [component]
        });

        await act.Should().ThrowAsync<FluentValidation.ValidationException>();
        (await Api.GetEntry(entryId)).Should().BeNull();
    }

    [Fact]
    public async Task SubmitCreateComplexFormComponent_SenseFromAnotherEntry_LinksTheSensesEntry()
    {
        var other = await CreateOtherEntry();

        await Api.SubmitCreateComplexFormComponent(SenseLinkedToWrongEntry(other));

        var component = (await Api.GetEntry(_complexFormEntryId))!.Components.Should().ContainSingle().Subject;
        component.ComponentEntryId.Should().Be(_componentEntryId);
        component.ComponentSenseId.Should().Be(_componentSenseId1);
        component.ComponentHeadword.Should().Be("component");
        (await Api.GetEntry(other.Id))!.ComplexForms.Should().BeEmpty();
    }

    [Fact]
    public async Task ComplexFormComponentHeadwords_UpdateWhenReferencedEntriesChange()
    {
        // a suffix component so the headword carries a morph token ("-s"), not just the bare form
        var suffix = await Api.CreateEntry(new()
        {
            Id = Guid.NewGuid(),
            LexemeForm = { { "en", "s" } },
            MorphType = MorphTypeKind.Suffix,
        });
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, suffix));

        var component = (await Api.GetEntry(_complexFormEntryId))!.Components.Should().ContainSingle().Subject;
        component.ComponentHeadword.Should().Be("-s");
        component.ComplexFormHeadword.Should().Be("complex form");

        var beforeSuffix = suffix.Copy();
        suffix.LexemeForm["en"] = "es";
        await Api.UpdateEntry(beforeSuffix, suffix);

        var complexFormEntry = (await Api.GetEntry(_complexFormEntryId))!;
        var beforeComplexForm = complexFormEntry.Copy();
        complexFormEntry.LexemeForm["en"] = "renamed complex form";
        await Api.UpdateEntry(beforeComplexForm, complexFormEntry);

        // headwords are recomputed from the referenced entries on read (with morph tokens), not stored on the component
        var updated = (await Api.GetEntry(_complexFormEntryId))!.Components.Should().ContainSingle().Subject;
        updated.ComponentHeadword.Should().Be("-es");
        updated.ComplexFormHeadword.Should().Be("renamed complex form");
    }

    [Fact]
    public async Task RemoveComplexFormComponent_Works()
    {
        var component = await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        component.ComplexFormEntryId.Should().Be(_complexFormEntryId);
        component.ComponentEntryId.Should().Be(_componentEntryId);
        await Api.DeleteComplexFormComponent(component);
        var entries = await Api.GetEntries().ToArrayAsync();
        var complexFormEntry = entries.Should().ContainSingle(e => e.Id == _complexFormEntryId).Subject;
        var componentEntry = entries.Should().ContainSingle(e => e.Id == _componentEntryId).Subject;
        complexFormEntry.Components.Should().BeEmpty();
        componentEntry.ComplexForms.Should().BeEmpty();
    }

    [Fact]
    public async Task ComplexForms_SortAlphabeticallyAcrossEntryAndSenseComponents()
    {
        var apple = await Api.CreateEntry(new() { LexemeForm = { { "en", "apple" } } });
        var zebra = await Api.CreateEntry(new() { LexemeForm = { { "en", "zebra" } } });
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(zebra, _componentEntry));
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(apple, _componentEntry, _componentSenseId1));

        var entry = await Api.GetEntry(_componentEntryId);

        entry!.ComplexForms.Select(c => c.ComplexFormHeadword).Should().Equal("apple", "zebra");
    }

    [Fact]
    public async Task ComplexForms_OneComplexFormUsingSeveralParts_SortsEntryFirstThenSenseOrder()
    {
        // sense ids in the opposite order to the senses, so sorting by id would fail
        Guid[] senseIds = [Guid.NewGuid(), Guid.NewGuid()];
        Array.Sort(senseIds);
        var component = await Api.CreateEntry(new()
        {
            Id = Guid.NewGuid(),
            LexemeForm = { { "en", "multi-part component" } },
            Senses =
            [
                new Sense { Id = senseIds[1], Gloss = { { "en", "first" } } },
                new Sense { Id = senseIds[0], Gloss = { { "en", "second" } } },
            ]
        });
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, component, senseIds[0]));
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, component, senseIds[1]));
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, component));

        var entry = await Api.GetEntry(component.Id);

        entry!.ComplexForms.Select(c => c.ComponentSenseId).Should().Equal(null, senseIds[1], senseIds[0]);
    }

    [Fact]
    public async Task GetEntries_Works()
    {
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        var entries = await Api.GetEntries().ToArrayAsync();
        var complexFormEntry = entries.Should().ContainSingle(e => e.Id == _complexFormEntryId).Subject;
        var componentEntry = entries.Should().ContainSingle(e => e.Id == _componentEntryId).Subject;
        complexFormEntry.Components.Should().ContainSingle(r => r.ComponentEntryId == _componentEntryId);
        componentEntry.ComplexForms.Should().ContainSingle(r => r.ComplexFormEntryId == _complexFormEntryId);
    }

    [Fact]
    public async Task CreateComplexFormComponent_UsingTheSameComponentWithNullSenseDoesNothing()
    {
        var component1 = await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        var component2 = await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        component2.Should().BeEquivalentTo(component1);
    }

    [Fact]
    public async Task CreateComplexFormComponent_ReplayingReturnedObject_IsIdempotent()
    {
        // Sync can be interrupted and replayed, so the exact same object (including its
        // internal entity ID) may be passed to CreateComplexFormComponent again.
        var created = await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        var again = await Api.CreateComplexFormComponent(created);
        again.Should().BeEquivalentTo(created);
    }

    [Fact]
    public async Task CreateComplexFormComponent_BetweenWithNoAnchors_DoesNotReorderExisting()
    {
        // Sync can revisit the same CFC with (null, null) — once via SyncComplexForms,
        // again via SyncComplexFormComponents. The second call must not reorder.
        var first = await Api.CreateComplexFormComponent(
            ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        var second = await Api.CreateComplexFormComponent(
            ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry),
            new BetweenPosition<ComplexFormComponent>(null, null));

        second.Order.Should().Be(first.Order);
        var entry = await Api.GetEntry(_complexFormEntryId);
        entry!.Components.Should().ContainSingle().Which.Order.Should().Be(first.Order);
    }

    [Fact]
    public async Task CreateComplexFormComponent_UsingTheSameComponentWithSenseDoesNothing()
    {
        var component1 = await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry, _componentSenseId1));
        var component2 = await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry, _componentSenseId1));
        component2.Should().BeEquivalentTo(component1);
    }

    [Fact]
    public async Task CreateComplexFormComponent_WorksWithSense()
    {
        var component = await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry, _componentSenseId1));
        component.ComplexFormEntryId.Should().Be(_complexFormEntryId);
        component.ComponentEntryId.Should().Be(_componentEntryId);
        component.ComponentSenseId.Should().Be(_componentSenseId1);
        component.ComplexFormHeadword.Should().Be("complex form");
        component.ComponentHeadword.Should().Be("component");
    }

    [Fact]
    public async Task DeleteSense_RemovesOnlyTheComplexFormLinksToThatSense()
    {
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry, _componentSenseId1));
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry, _componentSenseId2));

        await Api.DeleteSense(_componentEntryId, _componentSenseId1);

        var component = await Api.GetEntry(_componentEntryId);
        component.Should().NotBeNull();
        component.ComplexForms.Select(c => c.ComponentSenseId).Should().BeEquivalentTo(new Guid?[] {null, _componentSenseId2});
        var complexForm = await Api.GetEntry(_complexFormEntryId);
        complexForm.Should().NotBeNull();
        complexForm.Components.Select(c => c.ComponentSenseId).Should().BeEquivalentTo(new Guid?[] {null, _componentSenseId2});
    }

    [Fact]
    public async Task UpdateEntry_ReorderedComplexFormsChangeNothing()
    {
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry, _componentSenseId1));
        var before = await Api.GetEntry(_componentEntryId);
        before.Should().NotBeNull();
        var after = before.Copy();
        after.ComplexForms = [.. after.ComplexForms.AsEnumerable().Reverse()];

        await Api.UpdateEntry(before, after);

        var updated = await Api.GetEntry(_componentEntryId);
        updated.Should().NotBeNull();
        updated.ComplexForms.Should().BeEquivalentTo(before.ComplexForms);
    }

    [Fact]
    public async Task CreateComplexFormComponent_CanCreateMultipleComponentSenses()
    {
        var component1 = await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry, _componentSenseId1));
        component1.ComplexFormEntryId.Should().Be(_complexFormEntryId);
        component1.ComponentEntryId.Should().Be(_componentEntryId);
        component1.ComponentSenseId.Should().Be(_componentSenseId1);

        var component2 = await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry, _componentSenseId2));
        component2.ComplexFormEntryId.Should().Be(_complexFormEntryId);
        component2.ComponentEntryId.Should().Be(_componentEntryId);
        component2.ComponentSenseId.Should().Be(_componentSenseId2);

        // ensure our sync code can handle them too
        _complexFormEntry = (await Api.GetEntry(_complexFormEntryId))!;
        await Api.UpdateEntry(_complexFormEntry, _complexFormEntry);
        _componentEntry = (await Api.GetEntry(_componentEntryId))!;
        await Api.UpdateEntry(_componentEntry, _componentEntry);
    }

    [Fact]
    public async Task CreateComplexFormComponent_ChangingPropertyAndCreatingAgain_CreatesBoth()
    {
        var newComponentEntry = await Api.CreateEntry(new()
        {
            Id = Guid.NewGuid(),
            LexemeForm = { { "en", "new component" } }
        });

        var input = ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry);
        var first = await Api.CreateComplexFormComponent(input);
        first.ComponentEntryId.Should().Be(_componentEntryId);

        // Mutate a property on the same object and create again.
        // The sync diff does this when a property changes (remove + add).
        input.ComponentEntryId = newComponentEntry.Id;
        var second = await Api.CreateComplexFormComponent(input);
        second.ComponentEntryId.Should().Be(newComponentEntry.Id);

        var entry = await Api.GetEntry(_complexFormEntryId);
        entry!.Components.Should().HaveCount(2);
    }

    [Fact]
    public async Task CreateComplexFormComponent_WithBetweenComponentsLackingIds_PositionsCorrectly()
    {
        // Components from LibLCM don't carry CRDT entity IDs (MaybeId == null).
        // BetweenPosition anchors are resolved by property lookup, not by entity ID.
        var componentB = await Api.CreateEntry(new()
        {
            Id = Guid.NewGuid(),
            LexemeForm = { { "en", "Component B" } }
        });
        var componentC = await Api.CreateEntry(new()
        {
            Id = Guid.NewGuid(),
            LexemeForm = { { "en", "Component C" } }
        });

        await Api.CreateComplexFormComponent(
            ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        await Api.CreateComplexFormComponent(
            ComplexFormComponent.FromEntries(_complexFormEntry, componentB));

        // Anchors without entity IDs — as they'd arrive from LibLCM.
        var anchorBefore = new ComplexFormComponent
        {
            ComplexFormEntryId = _complexFormEntryId,
            ComponentEntryId = _componentEntryId,
        };
        var anchorAfter = new ComplexFormComponent
        {
            ComplexFormEntryId = _complexFormEntryId,
            ComponentEntryId = componentB.Id,
        };
        anchorBefore.MaybeId.Should().BeNull();

        await Api.CreateComplexFormComponent(
            ComplexFormComponent.FromEntries(_complexFormEntry, componentC),
            new BetweenPosition<ComplexFormComponent>(anchorBefore, anchorAfter));

        // Order is [MiniLcmInternal], so verify the observable sequence instead.
        var entry = await Api.GetEntry(_complexFormEntryId);
        var componentIds = entry!.Components.Select(c => c.ComponentEntryId).ToList();
        componentIds.Should().Equal(_componentEntryId, componentC.Id, componentB.Id);
    }

    [Fact]
    public async Task CreateComplexFormComponent_ThrowsWhenMakingASimpleReferenceCycle()
    {
        var act = async () => await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_componentEntry, _componentEntry));
        await act.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task CreateComplexFormComponent_ThrowsWhenUsingASenseOfItself()
    {
        var act = async () => await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_componentEntry, _componentEntry, _componentSenseId1));
        await act.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task CreateComplexFormComponent_CanUseAnEntryAndOneOfItsSenses()
    {
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry, _componentSenseId1));

        var complexForm = await Api.GetEntry(_complexFormEntryId);
        complexForm!.Components.Select(c => c.ComponentSenseId).Should().BeEquivalentTo([null, (Guid?)_componentSenseId1]);
    }

    [Fact]
    public async Task CreateComplexFormComponent_ThrowsWhenMakingA2LayerReferenceCycle()
    {
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        var act = async () => await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_componentEntry, _complexFormEntry));
        await act.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task CreateComplexFormComponent_ThrowsWhenMakingA3LayerReferenceCycle()
    {
        var entry3 = await Api.CreateEntry(new()
        {
            Id = Guid.NewGuid(),
            LexemeForm = { { "en", "entry3" } }
        });
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, entry3));
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(entry3, _componentEntry));
        var act = async () => await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_componentEntry, _complexFormEntry));
        await act.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task CreateComplexFormComponent_WorksWhenAComponentWasDeletedWhichWouldCauseACycle()
    {
        var entry3 = await Api.CreateEntry(new()
        {
            Id = Guid.NewGuid(),
            LexemeForm = { { "en", "entry3" } }
        });
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, entry3));
        var complexFormComponent = await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(entry3, _componentEntry));
        await Api.DeleteComplexFormComponent(complexFormComponent);
        var act = async () => await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_componentEntry, _complexFormEntry));
        await act.Should().NotThrowAsync("a component was deleted which was part of the cycle");
    }

    [Fact]
    public async Task CreateComplexFormType_Works()
    {
        var complexFormType = new ComplexFormType() { Id = Guid.NewGuid(), Name = new() { { "en", "test" } } };
        await Api.CreateComplexFormType(complexFormType);
        var types = await Api.GetComplexFormTypes().ToArrayAsync();
        types.Should().ContainSingle(t => t.Id == complexFormType.Id);
    }

    [Fact]
    public async Task UpdateComplexFormType_Works()
    {
        var complexFormType = new ComplexFormType() { Id = Guid.NewGuid(), Name = new() { { "en", "test" } } };
        await Api.CreateComplexFormType(complexFormType);
        var updatedComplexFormType = await Api.UpdateComplexFormType(complexFormType.Id, new UpdateObjectInput<ComplexFormType>().Set(c => c.Name["en"], "updated"));
        updatedComplexFormType.Name["en"].Should().Be("updated");
    }

    [Fact]
    public async Task UpdateComplexFormTypeSync_Works()
    {
        var complexFormType = new ComplexFormType() { Id = Guid.NewGuid(), Name = new() { { "en", "test" } } };
        await Api.CreateComplexFormType(complexFormType);
        var afterFormType = complexFormType with { Name = new() { { "en", "updated" } } };
        var actualFormType = await Api.UpdateComplexFormType(complexFormType, afterFormType);
        actualFormType.Should().BeEquivalentTo(afterFormType, options => options.Excluding(c => c.Id));
    }

    [Fact]
    public async Task AddComplexFormType_Works()
    {
        var complexFormType = new ComplexFormType() { Id = Guid.NewGuid(), Name = new() { { "en", "test" } } };
        await Api.CreateComplexFormType(complexFormType);
        await Api.AddComplexFormType(_complexFormEntryId, complexFormType.Id);
        var entry = await Api.GetEntry(_complexFormEntryId);
        entry.Should().NotBeNull();
        entry!.ComplexFormTypes.Should().ContainSingle(c => c.Id == complexFormType.Id);
    }

    [Fact]
    public async Task RemoveComplexFormType_Works()
    {
        await AddComplexFormType_Works();
        var entry = await Api.GetEntry(_complexFormEntryId);
        await Api.RemoveComplexFormType(_complexFormEntryId, entry!.ComplexFormTypes[0].Id);
        entry = await Api.GetEntry(_complexFormEntryId);
        entry.Should().NotBeNull();
        entry!.ComplexFormTypes.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveComplexFormType_WorksWhenTypeDoesNotExist()
    {
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        await Api.RemoveComplexFormType(_complexFormEntryId, Guid.NewGuid());
    }

    [Fact]
    public async Task RemoveComplexFormType_WorksWhenTypeIsNotOnEntry()
    {
        //FW projects react differently if an entry has complex forms or not
        await Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(_complexFormEntry, _componentEntry));
        var complexFormType = new ComplexFormType() { Id = Guid.NewGuid(), Name = new() { { "en", "test" } } };
        await Api.CreateComplexFormType(complexFormType);
        await Api.RemoveComplexFormType(_complexFormEntryId, Guid.NewGuid());
    }
}
