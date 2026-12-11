using FwLiteShared.Events;
using FwLiteShared.Services;
using Microsoft.Extensions.Logging.Abstractions;
using MiniLcm.Models;

namespace LcmCrdt.Tests.Events;

public class MiniLcmApiNotifyWrapperTests : IAsyncLifetime
{
    private record Project(string Name, ProjectDataFormat DataFormat) : IProjectIdentifier;

    private readonly MiniLcmApiFixture _fixture = MiniLcmApiFixture.Create();
    private readonly GlobalEventBus _globalBus = new(NullLogger<GlobalEventBus>.Instance);
    private ProjectEventBus _bus = null!;
    private IMiniLcmApi _api = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _bus = new ProjectEventBus(_globalBus, NullLogger<ProjectEventBus>.Instance);
        _api = new MiniLcmApiNotifyWrapperFactory(_bus)
            .Create(_fixture.Api, new Project("sena-3", ProjectDataFormat.Harmony));
    }

    public async Task DisposeAsync()
    {
        _globalBus.Dispose();
        await _fixture.DisposeAsync();
    }

    private async Task<List<ProjectEntriesChanged>> PublishedBy(Func<Task> write)
    {
        using var subscription = _bus.SubscribeToEntriesChanged();
        await write();
        subscription.Dispose();
        var changes = new List<ProjectEntriesChanged>();
        await foreach (var change in subscription.ReadAllAsync(CancellationToken.None)) changes.Add(change);
        return changes;
    }

    private async Task<(Entry ComplexForm, Entry Component, Entry Other)> CreateLinkedEntries(bool toSense = false)
    {
        var component = await _fixture.Api.CreateEntry(new()
        {
            LexemeForm = { { "en", "coat" } },
            Senses = [new() { Gloss = { { "en", "outer garment" } } }],
        });
        var other = await _fixture.Api.CreateEntry(new() { LexemeForm = { { "en", "rack" } } });
        var complexForm = await _fixture.Api.CreateEntry(new() { LexemeForm = { { "en", "coat rack" } } });
        await _fixture.Api.CreateComplexFormComponent(
            ComplexFormComponent.FromEntries(complexForm, component, toSense ? component.Senses[0].Id : null));
        await _fixture.Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(complexForm, other));
        return (complexForm, component, other);
    }

    [Fact]
    public async Task UpdateEntry_AddingAComponent_ReportsBothEntries()
    {
        var (complexForm, _, _) = await CreateLinkedEntries();
        var newComponent = await _fixture.Api.CreateEntry(new() { LexemeForm = { { "en", "hat" } } });
        var before = (await _fixture.Api.GetEntry(complexForm.Id))!;
        var after = before.Copy();
        after.Components.Add(ComplexFormComponent.FromEntries(complexForm, newComponent));

        var changes = await PublishedBy(() => _api.UpdateEntry(before, after));

        var change = changes.Should().ContainSingle().Subject;
        change.ChangedEntryIds.Should().BeEquivalentTo([complexForm.Id, newComponent.Id]);
        change.DeletedEntryIds.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateEntry_AddingAComplexForm_ReportsBothEntries()
    {
        var (_, component, _) = await CreateLinkedEntries();
        var newComplexForm = await _fixture.Api.CreateEntry(new() { LexemeForm = { { "en", "coat hook" } } });
        var before = (await _fixture.Api.GetEntry(component.Id))!;
        var after = before.Copy();
        after.ComplexForms.Add(ComplexFormComponent.FromEntries(newComplexForm, component));

        var changes = await PublishedBy(() => _api.UpdateEntry(before, after));

        var change = changes.Should().ContainSingle().Subject;
        change.ChangedEntryIds.Should().BeEquivalentTo([component.Id, newComplexForm.Id]);
        change.DeletedEntryIds.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteEntry_ReportsTheEntriesItWasLinkedTo()
    {
        var (complexForm, component, other) = await CreateLinkedEntries();

        var changes = await PublishedBy(() => _api.DeleteEntry(complexForm.Id));

        var change = changes.Should().ContainSingle().Subject;
        change.DeletedEntryIds.Should().Equal(complexForm.Id);
        change.ChangedEntryIds.Should().BeEquivalentTo([component.Id, other.Id]);
        (await _fixture.Api.GetEntry(component.Id))!.ComplexForms.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteEntry_ReportsTheComplexFormsItWasAComponentOf()
    {
        var (complexForm, component, _) = await CreateLinkedEntries();

        var changes = await PublishedBy(() => _api.DeleteEntry(component.Id));

        var change = changes.Should().ContainSingle().Subject;
        change.DeletedEntryIds.Should().Equal(component.Id);
        change.ChangedEntryIds.Should().Equal(complexForm.Id);
        (await _fixture.Api.GetEntry(complexForm.Id))!.Components.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteSense_ReportsTheComplexFormsLinkedToThatSense()
    {
        var (complexForm, component, _) = await CreateLinkedEntries(toSense: true);

        var changes = await PublishedBy(() => _api.DeleteSense(component.Id, component.Senses[0].Id));

        var change = changes.Should().ContainSingle().Subject;
        change.DeletedEntryIds.Should().BeEmpty();
        change.ChangedEntryIds.Should().BeEquivalentTo([component.Id, complexForm.Id]);
        (await _fixture.Api.GetEntry(complexForm.Id))!.Components.Should().ContainSingle();
    }
}
