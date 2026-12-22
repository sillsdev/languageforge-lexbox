using FluentAssertions.Equivalency;
using FwDataMiniLcmBridge.Media;
using FwLiteProjectSync.Tests.Fixtures;
using LcmCrdt;
using LcmCrdt.Changes;
using LcmCrdt.Harmony;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniLcm;
using MiniLcm.Media;
using MiniLcm.Models;
using MiniLcm.SyncHelpers;
using SIL.LCModel;
using SIL.LCModel.Infrastructure;

namespace FwLiteProjectSync.Tests;

public class SyncTests : IClassFixture<SyncFixture>, IAsyncLifetime
{
    private readonly SyncFixture _fixture;
    private readonly CrdtFwdataProjectSyncService _syncService;

    private readonly Guid _complexEntryId = Guid.NewGuid();
    private readonly Entry _testEntry = new()
    {
        Id = Guid.NewGuid(),
        LexemeForm = { { "en", "Apple" } },
        Note = { { "en", new RichString("this is a test note") } },
        Senses =
        [
            new Sense
            {
                Gloss = { { "en", "Apple" } },
                Definition = { { "en", new RichString("a round fruit with a hard, crisp skin") } },
                ExampleSentences =
                [
                    new ExampleSentence { Sentence = { { "en", new RichString("I went to the store to buy an apple.") } } }
                ]
            }
        ]
    };

    public async Task InitializeAsync()
    {
        _fixture.DeleteSyncSnapshot();
        await _fixture.FwDataApi.CreateEntry(_testEntry);
        await _fixture.FwDataApi.CreateEntry(new Entry()
        {
            Id = _complexEntryId,
            LexemeForm = { { "en", "Pineapple" } },
            Components =
            [
                new ComplexFormComponent()
                {
                    Id = Guid.NewGuid(),
                    ComplexFormEntryId = _complexEntryId,
                    ComplexFormHeadword = "Pineapple",
                    ComponentEntryId = _testEntry.Id,
                    ComponentHeadword = "Apple"
                }
            ]
        });
    }

    public async Task DisposeAsync()
    {
        await foreach (var entry in _fixture.FwDataApi.GetAllEntries())
        {
            await _fixture.FwDataApi.DeleteEntry(entry.Id);
        }
        // GetAllEntries needs a vernacular WS, which the shared CRDT only gets once a test syncs into it
        if ((await _fixture.CrdtApi.GetWritingSystems()).Vernacular.Length > 0)
        {
            foreach (var entry in await _fixture.CrdtApi.GetAllEntries().ToArrayAsync())
            {
                await _fixture.CrdtApi.DeleteEntry(entry.Id);
            }
        }
        await foreach (var pos in _fixture.FwDataApi.GetPartsOfSpeech())
        {
            await _fixture.FwDataApi.DeletePartOfSpeech(pos.Id);
        }
        foreach (var pos in await _fixture.CrdtApi.GetPartsOfSpeech().ToArrayAsync())
        {
            await _fixture.CrdtApi.DeletePartOfSpeech(pos.Id);
        }
        _fixture.DeleteSyncSnapshot();
    }

    public SyncTests(SyncFixture fixture)
    {
        _fixture = fixture;
        _syncService = _fixture.SyncService;
    }

    internal static EquivalencyOptions<Entry> SyncExclusions(EquivalencyOptions<Entry> options)
    {
        options = options
            .For(e => e.Senses).Exclude(s => s.Order)
            .For(e => e.Senses).For(s => s.ExampleSentences).Exclude(s => s.Order)
            .For(e => e.Senses).For(s => s.Pictures).Exclude(s => s.Order)
            .For(e => e.Components).Exclude(c => c.Id)
            .For(e => e.Components).Exclude(c => c.Order)
            .For(e => e.ComplexForms).Exclude(c => c.Id)
            .For(e => e.ComplexForms).Exclude(c => c.Order);
        return options;
    }

    internal static void AssertSnapshotsAreEquivalent(ProjectSnapshot expected, ProjectSnapshot actual)
    {
        var excludeOrderTypes = new[] { typeof(Sense), typeof(ExampleSentence), typeof(Picture), typeof(ComplexFormComponent), typeof(WritingSystem) };
        var excludeIds = new[] { typeof(ComplexFormComponent), typeof(WritingSystem) };
        actual.Should().BeEquivalentTo(expected,
            options =>
                options
                    .WithStrictOrdering()
                    .WithoutStrictOrderingFor(x => x.PartsOfSpeech)
                    .WithoutStrictOrderingFor(x => x.Publications)
                    .WithoutStrictOrderingFor(x => x.SemanticDomains)
                    .WithoutStrictOrderingFor(x => x.ComplexFormTypes)
                    .WithoutStrictOrderingFor(x => x.MorphTypes)
                    //when excluding properties consider https://github.com/sillsdev/languageforge-lexbox/issues/1912
                    .Using<double>(Exclude)
                    .When(info => info.RuntimeType == typeof(double) && info.Path.EndsWith(".Order") && excludeOrderTypes.Contains(info.ParentType))
                    .Using<Guid>(Exclude)
                    .When(info => info.RuntimeType == typeof(Guid) && info.Path.EndsWith(".Id") && excludeIds.Contains(info.ParentType))
                    .Using<Guid?>(Exclude)
                    .When(info => info.RuntimeType == typeof(Guid?) && info.Path.EndsWith(".MaybeId") && excludeIds.Contains(info.ParentType))

                    //exclude exemplars since they're not updated properly and we don't really support them for now.
                    .Using<string[]>(Exclude)
                    .When(info => info.RuntimeType == typeof(string[]) && info.Path.EndsWith($".{nameof(WritingSystem.Exemplars)}") && info.ParentType == typeof(WritingSystem))
        );

        void Exclude<T>(IAssertionContext<T> context)
        {
            //don't compare
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FirstSyncJustDoesAnImport()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        await _fixture.RegenerateAndGetSnapshot();

        AssertSnapshotsAreEquivalent(await fwdataApi.TakeProjectSnapshot(), await crdtApi.TakeProjectSnapshot());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SecondSyncDoesNothing()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();
        var secondSync = await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);
        secondSync.CrdtChanges.Should().Be(0);
        secondSync.FwdataChanges.Should().Be(0);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SyncFailsWithMismatchedProjectIds()
    {
        var fixture = SyncFixture.Create();
        await fixture.InitializeAsync();
        var crdtApi = fixture.CrdtApi;
        var fwdataApi = fixture.FwDataApi;
        await fixture.SyncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await fixture.RegenerateAndGetSnapshot();

        var newFwProjectId = Guid.NewGuid();
        await using var dbContext = await fixture.Services.GetRequiredService<IDbContextFactory<LcmCrdtDbContext>>().CreateDbContextAsync();
        await dbContext.ProjectData.ExecuteUpdateAsync(updates => updates.SetProperty(p => p.FwProjectId, newFwProjectId));
        await fixture.Services.GetRequiredService<CurrentProjectService>().RefreshProjectData();

        Func<Task> syncTask = async () => await fixture.SyncService.Sync(crdtApi, fwdataApi, projectSnapshot);
        await syncTask.Should().ThrowAsync<InvalidOperationException>();
        fixture.DeleteSyncSnapshot();
        await fixture.DisposeAsync();
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CreatingAnEntryInEachProjectSyncsAcrossBoth()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        await fwdataApi.CreateEntry(new Entry()
        {
            LexemeForm = { { "en", "Pear" } },
            Senses =
            [
                new Sense() { Gloss = { { "en", "Pear" } }, }
            ]
        });
        await crdtApi.CreateEntry(new Entry()
        {
            LexemeForm = { { "en", "Banana" } },
            Senses =
            [
                new Sense() { Gloss = { { "en", "Banana" } }, }
            ]
        });
        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        AssertSnapshotsAreEquivalent(await fwdataApi.TakeProjectSnapshot(), await crdtApi.TakeProjectSnapshot());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task MovingASenseAndAnExampleSentenceInEachProjectSyncsAcrossBoth()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        var targetSense = await fwdataApi.CreateSense(_testEntry.Id, new Sense { Gloss = { { "en", "Fruit" } } });
        var targetEntry = await fwdataApi.CreateEntry(new Entry { LexemeForm = { { "en", "Pear" } } });
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();
        var sourceSense = (await fwdataApi.GetEntry(_testEntry.Id))!.Senses.Single(s => s.ExampleSentences.Count == 1);
        var example = sourceSense.ExampleSentences[0];

        // FieldWorks moves the example to the other sense while FieldWorks Lite moves its old sense to the other entry
        await fwdataApi.MoveExampleSentence(_testEntry.Id, targetSense.Id, example.Id, new BetweenPosition(null, null), MoveKind.Reparent);
        await crdtApi.MoveSense(targetEntry.Id, sourceSense.Id, new BetweenPosition(null, null), MoveKind.Reparent);

        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        AssertSnapshotsAreEquivalent(await fwdataApi.TakeProjectSnapshot(), await crdtApi.TakeProjectSnapshot());
        (await crdtApi.GetSense(_testEntry.Id, targetSense.Id))!.ExampleSentences.Select(e => e.Id).Should().Equal(example.Id);
        (await fwdataApi.GetEntry(targetEntry.Id))!.Senses.Select(s => s.Id).Should().Equal(sourceSense.Id);
        (await fwdataApi.GetSense(targetEntry.Id, sourceSense.Id))!.ExampleSentences.Should().BeEmpty();
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SyncDryRun_NoChangesAreSynced()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();
        var fwDataEntryId = Guid.NewGuid();
        var crdtEntryId = Guid.NewGuid();

        await fwdataApi.CreateEntry(new Entry()
        {
            Id = fwDataEntryId,
            LexemeForm = { { "en", "Pear" } },
            Senses =
            [
                new Sense() { Gloss = { { "en", "Pear" } }, }
            ]
        });
        await crdtApi.CreateEntry(new Entry()
        {
            Id = crdtEntryId,
            LexemeForm = { { "en", "Banana" } },
            Senses =
            [
                new Sense() { Gloss = { { "en", "Banana" } }, }
            ]
        });
        await _syncService.SyncDryRun(crdtApi, fwdataApi, projectSnapshot);

        var crdtEntries = await crdtApi.GetAllEntries().ToArrayAsync();
        var fwdataEntries = await fwdataApi.GetAllEntries().ToArrayAsync();
        crdtEntries.Select(e => e.Id).Should().NotContain(fwDataEntryId);
        fwdataEntries.Select(e => e.Id).Should().NotContain(crdtEntryId);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CreatingAComplexEntryInFwDataSyncsWithoutIssue()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        var hat = await fwdataApi.CreateEntry(new Entry()
        {
            LexemeForm = { { "en", "Hat" } },
            Senses =
            [
                new Sense() { Gloss = { { "en", "Hat" } }, }
            ]
        });
        var stand = await fwdataApi.CreateEntry(new Entry()
        {
            LexemeForm = { { "en", "Stand" } },
            Senses =
            [
                new Sense() { Gloss = { { "en", "Stand" } }, }
            ]
        });
        var hatstand = new Entry()
        {
            Id = Guid.NewGuid(),
            LexemeForm = { { "en", "Hatstand" } },
            Senses =
            [
                new Sense() { Gloss = { { "en", "Hatstand" } }, }
            ],
        };
        var component1 = ComplexFormComponent.FromEntries(hatstand, hat);
        var component2 = ComplexFormComponent.FromEntries(hatstand, stand);
        hatstand.Components = [component1, component2];
        await fwdataApi.CreateEntry(hatstand);

        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        AssertSnapshotsAreEquivalent(await fwdataApi.TakeProjectSnapshot(), await crdtApi.TakeProjectSnapshot());

        // Sync again, ensure no problems or changes
        var secondSnapshot = await _fixture.RegenerateAndGetSnapshot();
        var secondSync = await _syncService.Sync(crdtApi, fwdataApi, secondSnapshot);
        secondSync.CrdtChanges.Should().Be(0);
        secondSync.FwdataChanges.Should().Be(0);
    }


    [Fact]
    [Trait("Category", "Integration")]
    public async Task PartsOfSpeechSyncBothWays()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        var noun = new PartOfSpeech()
        {
            Id = new Guid("a8e41fd3-e343-4c7c-aa05-01ea3dd5cfb5"),
            Name = { { "en", "noun" } },
            Predefined = true,
        };
        await fwdataApi.CreatePartOfSpeech(noun);

        var verb = new PartOfSpeech()
        {
            Id = new Guid("86ff66f6-0774-407a-a0dc-3eeaf873daf7"),
            Name = { { "en", "verb" } },
            Predefined = true,
        };
        await crdtApi.CreatePartOfSpeech(verb);

        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        var crdtPartsOfSpeech = await crdtApi.GetPartsOfSpeech().ToArrayAsync();
        var fwdataPartsOfSpeech = await fwdataApi.GetPartsOfSpeech().ToArrayAsync();
        crdtPartsOfSpeech.Should().ContainEquivalentOf(noun);
        crdtPartsOfSpeech.Should().ContainEquivalentOf(verb);
        fwdataPartsOfSpeech.Should().ContainEquivalentOf(noun);
        fwdataPartsOfSpeech.Should().ContainEquivalentOf(verb);

        crdtPartsOfSpeech.Should().BeEquivalentTo(fwdataPartsOfSpeech);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PartsOfSpeechSyncInEntries()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        var noun = new PartOfSpeech()
        {
            Id = new Guid("a8e41fd3-e343-4c7c-aa05-01ea3dd5cfb5"),
            Name = { { "en", "noun" } },
            Predefined = true,
        };
        await fwdataApi.CreatePartOfSpeech(noun);
        // Note we do *not* call crdtApi.CreatePartOfSpeech(noun);

        var verb = new PartOfSpeech()
        {
            Id = new Guid("86ff66f6-0774-407a-a0dc-3eeaf873daf7"),
            Name = { { "en", "verb" } },
            Predefined = true,
        };
        await crdtApi.CreatePartOfSpeech(verb);

        await fwdataApi.CreateEntry(new Entry()
        {
            LexemeForm = { { "en", "Pear" } },
            Senses =
            [
                new Sense() { Gloss = { { "en", "Pear" } }, PartOfSpeechId = noun.Id }
            ]
        });
        await crdtApi.CreateEntry(new Entry()
        {
            LexemeForm = { { "en", "Eat" } },
            Senses =
            [
                new Sense() { Gloss = { { "en", "Eat" } }, PartOfSpeechId = verb.Id }
            ]
        });
        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        AssertSnapshotsAreEquivalent(await fwdataApi.TakeProjectSnapshot(), await crdtApi.TakeProjectSnapshot());
    }

    // FwData can nest parts of speech; MiniLcm (and so CRDT) sees them as a flat list.
    // FwData lists parts of speech by name and sync deletes them in that order, so the parent's name sorts first.
    private async Task<(Guid parentId, Guid childId, ProjectSnapshot snapshot)> CreateNestedPartsOfSpeechInFwDataAndSync()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var parentId = Guid.NewGuid();
        var childId = Guid.NewGuid();
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Create nested POS",
            "Remove nested POS",
            fwdataApi.Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var factory = fwdataApi.Cache.ServiceLocator.GetInstance<IPartOfSpeechFactory>();
                var parent = factory.Create(parentId, fwdataApi.Cache.LangProject.PartsOfSpeechOA);
                parent.Name.set_String(fwdataApi.Cache.DefaultAnalWs, "a parent");
                var child = factory.Create(childId, parent);
                child.Name.set_String(fwdataApi.Cache.DefaultAnalWs, "b child");
            });
        await _syncService.Sync(crdtApi, fwdataApi, await _fixture.RegenerateAndGetSnapshot());
        (await crdtApi.GetPartOfSpeech(parentId)).Should().NotBeNull();
        (await crdtApi.GetPartOfSpeech(childId)).Should().NotBeNull();
        return (parentId, childId, await _fixture.RegenerateAndGetSnapshot());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task DeletingNestedPartsOfSpeechInCrdt_SyncsToFwData()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        var (parentId, childId, snapshot) = await CreateNestedPartsOfSpeechInFwDataAndSync();

        await crdtApi.DeletePartOfSpeech(parentId);
        await crdtApi.DeletePartOfSpeech(childId);
        await _syncService.Sync(crdtApi, fwdataApi, snapshot);

        (await fwdataApi.GetPartOfSpeech(parentId)).Should().BeNull();
        (await fwdataApi.GetPartOfSpeech(childId)).Should().BeNull();
        AssertSnapshotsAreEquivalent(await fwdataApi.TakeProjectSnapshot(), await crdtApi.TakeProjectSnapshot());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task DeletingParentPartOfSpeechInCrdt_KeepsSubPartOfSpeechInFwData()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        var (parentId, childId, snapshot) = await CreateNestedPartsOfSpeechInFwDataAndSync();

        await crdtApi.DeletePartOfSpeech(parentId);
        var entry = await crdtApi.CreateEntry(new Entry()
        {
            LexemeForm = { { "en", "Pronoun" } },
            Senses = [new Sense() { Gloss = { { "en", "Pronoun" } }, PartOfSpeechId = childId }]
        });
        await _syncService.Sync(crdtApi, fwdataApi, snapshot);

        (await fwdataApi.GetPartOfSpeech(parentId)).Should().BeNull();
        (await fwdataApi.GetPartOfSpeech(childId)).Should().NotBeNull();
        var fwdataEntry = await fwdataApi.GetEntry(entry.Id);
        fwdataEntry.Should().NotBeNull();
        fwdataEntry!.Senses.Single().PartOfSpeechId.Should().Be(childId);
        AssertSnapshotsAreEquivalent(await fwdataApi.TakeProjectSnapshot(), await crdtApi.TakeProjectSnapshot());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SemanticDomainsSyncBothWays()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        var semdom3 = new SemanticDomain()
        {
            Id = new Guid("f4491f9b-3c5e-42ab-afc0-f22e19d0fff5"),
            Name = new MultiString() { { "en", "Language and thought" } },
            Abbreviation = new MultiString() { { "en", "3" } },
            Code = "3",
            Predefined = true,
        };
        await fwdataApi.CreateSemanticDomain(semdom3);

        var semdom4 = new SemanticDomain()
        {
            Id = new Guid("62b4ae33-f3c2-447a-9ef7-7e41805b6a02"),
            Name = new MultiString() { { "en", "Social behavior" } },
            Abbreviation = new MultiString() { { "en", "4" } },
            Code = "4",
            Predefined = true,
        };
        await crdtApi.CreateSemanticDomain(semdom4);

        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        var crdtSemanticDomains = await crdtApi.GetSemanticDomains().ToArrayAsync();
        var fwdataSemanticDomains = await fwdataApi.GetSemanticDomains().ToArrayAsync();
        crdtSemanticDomains.Should().ContainEquivalentOf(semdom3);
        crdtSemanticDomains.Should().ContainEquivalentOf(semdom4);
        fwdataSemanticDomains.Should().ContainEquivalentOf(semdom3);
        fwdataSemanticDomains.Should().ContainEquivalentOf(semdom4);

        crdtSemanticDomains.Should().BeEquivalentTo(fwdataSemanticDomains);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SemanticDomainsSyncInEntries()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        var semdom3 = new SemanticDomain()
        {
            Id = new Guid("f4491f9b-3c5e-42ab-afc0-f22e19d0fff5"),
            Name = new MultiString() { { "en", "Language and thought" } },
            Abbreviation = new MultiString() { { "en", "3" } },
            Code = "3",
            Predefined = true,
        };
        await fwdataApi.CreateSemanticDomain(semdom3);
        // Note we do *not* call crdtApi.CreateSemanticDomain(semdom3);

        await fwdataApi.CreateEntry(new Entry()
        {
            LexemeForm = { { "en", "Pear" } },
            Senses =
            [
                new Sense() { Gloss = { { "en", "Pear" } }, SemanticDomains = [semdom3] }
            ]
        });
        await crdtApi.CreateEntry(new Entry()
        {
            LexemeForm = { { "en", "Banana" } },
            Senses =
            [
                new Sense() { Gloss = { { "en", "Banana" } }, SemanticDomains = [semdom3] }
            ]
        });
        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        AssertSnapshotsAreEquivalent(await fwdataApi.TakeProjectSnapshot(), await crdtApi.TakeProjectSnapshot());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task LegacySnapshotWithoutMorphTypesAddsThemToEmptyCrdt()
    {
        var fixture = SyncFixture.Create("legacy-snapshot", "LegacySnapshotSync");
        await fixture.InitializeAsync();
        var crdtApi = fixture.CrdtApi;
        var fwdataApi = fixture.FwDataApi;
        (await crdtApi.GetMorphTypes().ToArrayAsync()).Should().BeEmpty();
        // A snapshot JSON written before morph-type support deserializes MorphTypes as null
        var legacySnapshot = ProjectSnapshot.Empty with { MorphTypes = null! };
        await ProjectSnapshotService.SaveProjectSnapshot(fwdataApi.Project, legacySnapshot);

        var syncResult = await fixture.SyncService.Sync(crdtApi, fwdataApi, legacySnapshot);

        var fwdataMorphTypes = await fwdataApi.GetMorphTypes().ToArrayAsync();
        fwdataMorphTypes.Should().NotBeEmpty();
        (await crdtApi.GetMorphTypes().ToArrayAsync()).Should().BeEquivalentTo(fwdataMorphTypes);
        syncResult.FwdataChanges.Should().Be(0);
        fixture.DeleteSyncSnapshot();
        await fixture.DisposeAsync();
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task MorphTypesSyncFwToCrdtAtProjectImport()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var fwdataMorphTypes = await fwdataApi.GetMorphTypes().ToArrayAsync();
        var crdtMorphTypes = await crdtApi.GetMorphTypes().ToArrayAsync();
        crdtMorphTypes.Length.Should().Be(fwdataMorphTypes.Length);
        crdtMorphTypes.Should().BeEquivalentTo(fwdataMorphTypes);
        // Should be one of each kind
        var allKinds = Enum.GetValues<MorphTypeKind>().Where(kind => kind != MorphTypeKind.Unknown);
        crdtMorphTypes.Select(mt => mt.Kind).Should().BeEquivalentTo(allKinds, config => config.WithoutStrictOrdering());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task MorphTypeUpdatesSyncBothWays()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();
        var fwdataStem = await fwdataApi.GetMorphType(MorphTypeKind.Stem);
        fwdataStem.Should().NotBeNull();
        var crdtStem = await crdtApi.GetMorphType(MorphTypeKind.Stem);
        crdtStem.Should().NotBeNull();

        var newName = "new name for test";
        var newAbbr = "new abbr fr tst";
        var editedfwdataStem = SyncTestHelpers.UpdateMorphType(fwdataStem, newAbbreviation: newAbbr);
        var editedCrdtStem = SyncTestHelpers.UpdateMorphType(crdtStem, newName: newName);
        await fwdataApi.UpdateMorphType(fwdataStem, editedfwdataStem);
        await crdtApi.UpdateMorphType(crdtStem, editedCrdtStem);
        var syncResult = await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);
        syncResult.CrdtChanges.Should().Be(1);
        syncResult.FwdataChanges.Should().Be(1);

        var fwdataStemAfterSync = await fwdataApi.GetMorphType(MorphTypeKind.Stem);
        var crdtStemAfterSync = await crdtApi.GetMorphType(MorphTypeKind.Stem);
        fwdataStemAfterSync.Should().NotBeNull();
        crdtStemAfterSync.Should().NotBeNull();
        crdtStemAfterSync.Should().BeEquivalentTo(fwdataStemAfterSync);

        crdtStemAfterSync.Name["en"].Should().Be(newName);
        crdtStemAfterSync.Abbreviation["en"].Should().Be(newAbbr);
        fwdataStemAfterSync.Name["en"].Should().Be(newName);
        fwdataStemAfterSync.Abbreviation["en"].Should().Be(newAbbr);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task UpdatingAnEntryInEachProjectSyncsAcrossBoth()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await fwdataApi.CreateWritingSystem(new WritingSystem() { Id = Guid.NewGuid(), Type = WritingSystemType.Vernacular, WsId = new WritingSystemId("es"), Name = "Spanish", Abbreviation = "es", Font = "Arial" });
        await fwdataApi.CreateWritingSystem(new WritingSystem() { Id = Guid.NewGuid(), Type = WritingSystemType.Vernacular, WsId = new WritingSystemId("fr"), Name = "French", Abbreviation = "fr", Font = "Arial" });
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        await crdtApi.UpdateEntry(_testEntry.Id, new UpdateObjectInput<Entry>().Set(entry => entry.LexemeForm["es"], "Manzana"));

        await fwdataApi.UpdateEntry(_testEntry.Id, new UpdateObjectInput<Entry>().Set(entry => entry.LexemeForm["fr"], "Pomme"));
        var results = await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);
        results.CrdtChanges.Should().Be(1);
        results.FwdataChanges.Should().Be(1);

        var crdtEntries = await crdtApi.GetAllEntries().ToArrayAsync();
        var fwdataEntries = await fwdataApi.GetAllEntries().ToArrayAsync();
        crdtEntries.Should().BeEquivalentTo(fwdataEntries,
            options => SyncExclusions(options)
                //todo the headwords should be changed
                .For(e => e.Components).Exclude(c => c.ComponentHeadword)
                .For(e => e.ComplexForms).Exclude(c => c.ComponentHeadword));
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("es-419")]
    [InlineData("qaa-x-minority2")]
    public async Task ClearingValuesInFwDataSyncs_WhenWritingSystemEndsInDigit(string ws)
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        foreach (var type in new[] { WritingSystemType.Vernacular, WritingSystemType.Analysis })
        {
            await fwdataApi.CreateWritingSystem(new WritingSystem() { Id = Guid.NewGuid(), Type = type, WsId = ws, Name = ws, Abbreviation = ws, Font = "Arial" });
        }
        var before = await fwdataApi.CreateEntry(new Entry()
        {
            LexemeForm = { { "en", "Pear" }, { ws, "Pera" } },
            Senses =
            [
                new Sense()
                {
                    Gloss = { { "en", "Pear" }, { ws, "Pera" } },
                    Definition = { { "en", new RichString("a fruit", "en") }, { ws, new RichString("una fruta", ws) } },
                    ExampleSentences =
                    [
                        new ExampleSentence() { Sentence = { { "en", new RichString("I ate a pear", "en") }, { ws, new RichString("Comí una pera", ws) } } }
                    ]
                }
            ]
        });
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();
        (await crdtApi.GetEntry(before.Id))!.LexemeForm[ws].Should().Be("Pera");

        var after = before.Copy();
        after.LexemeForm.Remove(ws);
        after.Senses[0].Gloss.Remove(ws);
        after.Senses[0].Definition.Remove(ws);
        after.Senses[0].ExampleSentences[0].Sentence.Remove(ws);
        await fwdataApi.UpdateEntry(before, after);

        var results = await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        results.CrdtChanges.Should().Be(3, "the entry, sense and example sentence each changed");
        results.FwdataChanges.Should().Be(0);
        var crdtEntry = (await crdtApi.GetEntry(before.Id))!;
        crdtEntry.LexemeForm.Values.Keys.Should().Equal("en");
        crdtEntry.Senses[0].Gloss.Values.Keys.Should().Equal("en");
        crdtEntry.Senses[0].Definition.Keys.Should().Equal("en");
        crdtEntry.Senses[0].ExampleSentences[0].Sentence.Keys.Should().Equal("en");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CanSyncAnyEntryWithDeletedComplexForm()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();
        await crdtApi.DeleteEntry(_testEntry.Id);
        var newEntryId = Guid.NewGuid();
        await fwdataApi.CreateEntry(new Entry()
        {
            Id = newEntryId,
            LexemeForm = { { "en", "pineapple" } },
            Senses =
            [
                new Sense
                {
                    Gloss = { { "en", "fruit" } },
                    Definition = { { "en", new RichString("a citris fruit") } },
                }
            ],
            Components =
            [
                new ComplexFormComponent()
                {
                    ComponentEntryId = _testEntry.Id,
                    ComponentHeadword = "apple",
                    ComplexFormEntryId = newEntryId,
                    ComplexFormHeadword = "pineapple"
                }
            ]
        });

        // Regression: creating the complex-form component for the CRDT-deleted _testEntry once used to throw and wedge the sync.
        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        (await crdtApi.GetEntry(_testEntry.Id)).Should().BeNull();
        (await fwdataApi.GetEntry(_testEntry.Id)).Should().BeNull();
        var crdtComplexForm = await crdtApi.GetEntry(newEntryId);
        crdtComplexForm.Should().NotBeNull();
        crdtComplexForm.Components.Should().BeEmpty();
        (await fwdataApi.GetEntry(newEntryId)).Should().NotBeNull();
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task EntryEditedInFwDataButDeletedInCrdt_SyncDoesNotThrow()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        await fwdataApi.UpdateEntry(_testEntry.Id, new UpdateObjectInput<Entry>().Set(e => e.CitationForm["en"], "edited"));
        await crdtApi.DeleteEntry(_testEntry.Id);

        // Regression: the fwdata vs snapshot diff calls SubmitUpdateEntry on the CRDT-deleted entry, which used to throw NotFound.
        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        (await crdtApi.GetEntry(_testEntry.Id)).Should().BeNull();
        (await fwdataApi.GetEntry(_testEntry.Id)).Should().BeNull();
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AddingASenseToAnEntryInEachProjectSyncsAcrossBoth()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        await fwdataApi.CreateSense(_testEntry.Id, new Sense()
        {
            Gloss = { { "en", "Fruit" } },
            Definition = { { "en", new RichString("a round fruit, red or yellow") } },
        });
        await crdtApi.CreateSense(_testEntry.Id, new Sense()
        {
            Gloss = { { "en", "Tree" } },
            Definition = { { "en", new RichString("a tall, woody plant, which grows fruit") } },
        });

        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        AssertSnapshotsAreEquivalent(await fwdataApi.TakeProjectSnapshot(), await crdtApi.TakeProjectSnapshot());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CanCreateAComplexFormAndItsComponentInOneSync()
    {
        //ensure they are synced so a real sync will happen when we want it to
        await _fixture.SyncService.Import(_fixture.CrdtApi, _fixture.FwDataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        var complexFormEntry = await _fixture.CrdtApi.CreateEntry(new() { LexemeForm = { { "en", "complexForm" } } });
        await _fixture.CrdtApi.CreateEntry(new()
        {
            LexemeForm = { { "en", "component" } },
            ComplexForms =
            [
                new ComplexFormComponent() { ComplexFormEntryId = complexFormEntry.Id, ComponentEntryId = Guid.Empty }
            ]
        });

        //one of the entries will be created first, it will try to create the reference to the other but it won't exist yet
        await _fixture.SyncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, projectSnapshot);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CanCreateAComplexFormTypeAndSyncsIt()
    {
        //ensure they are synced so a real sync will happen when we want it to
        await _fixture.SyncService.Import(_fixture.CrdtApi, _fixture.FwDataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        var complexFormEntry = await _fixture.CrdtApi.CreateComplexFormType(new() { Name = new() { { "en", "complexFormType" } } });

        //one of the entries will be created first, it will try to create the reference to the other but it won't exist yet
        await _fixture.SyncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, projectSnapshot);

        _fixture.FwDataApi.GetComplexFormTypes().ToBlockingEnumerable().Should().ContainEquivalentOf(complexFormEntry);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task HomographNumbers_CorrectedByFwDataAfterTwoSyncs()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;

        // Import and establish sync baseline
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        // Create two entries in CRDT with the same headword. Auto-assignment gives them (1, 2).
        var entry1 = await crdtApi.CreateEntry(new Entry
        {
            LexemeForm = { { "en", "homographtest" } },
        });
        var entry2 = await crdtApi.CreateEntry(new Entry
        {
            LexemeForm = { { "en", "homographtest" } },
        });
        entry1 = await crdtApi.GetEntry(entry1.Id) ?? throw new NullReferenceException();
        entry1.HomographNumber.Should().Be(1);
        entry2.HomographNumber.Should().Be(2);

        // Delete entry1 in CRDT
        await crdtApi.DeleteEntry(entry1.Id);

        // After deleting, entry2 should still have HomographNumber 2 in CRDT
        // (we don't recalculate on delete in CRDT — that's intentional for now)
        var entry2AfterDelete = await crdtApi.GetEntry(entry2.Id) ?? throw new NullReferenceException();
        // If this assertion fails, it means CRDT now adjusts homograph numbers on delete.
        // In that case, remove this test and add a test verifying CRDT handles it correctly.
        entry2AfterDelete.HomographNumber.Should().Be(2,
            "CRDT does not yet recalculate homograph numbers on delete — that's LibLCM's job");

        // First sync: Syncs the entry with the broken homograph number to fwdata.
        // LibLCM's CorrectHomographNumbers should update entry2 from 2→0 (since it's now the only entry with that headword).
        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);
        projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        // After first sync, entry2 should still have HomographNumber 2 in CRDT
        // (just a sanity check)
        var entry2AfterFirstSync = await crdtApi.GetEntry(entry2.Id) ?? throw new NullReferenceException();
        entry2AfterFirstSync.HomographNumber.Should().Be(2,
            "A single sync is not enough to fix homograph numbers in CRDT");

        // Second sync: FwData's corrected HomographNumber (0) should sync back to CRDT
        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        var entry2Final = await crdtApi.GetEntry(entry2.Id) ?? throw new NullReferenceException();
        entry2Final.HomographNumber.Should().Be(0,
            "after 2 syncs, LibLCM should have corrected HomographNumber to 0 (sole entry with this headword)");
    }

    [Theory]
    [InlineData(EntrySyncTestsBase.ApiType.Crdt)]
    [InlineData(EntrySyncTestsBase.ApiType.FwData)]
    [Trait("Category", "Integration")]
    public async Task AddingAPictureToASenseInOneApiSyncsToTheOther(EntrySyncTestsBase.ApiType pictureOwner)
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        IMiniLcmApi owningApi = pictureOwner == EntrySyncTestsBase.ApiType.Crdt ? crdtApi : fwdataApi;
        IMiniLcmApi otherApi = pictureOwner == EntrySyncTestsBase.ApiType.Crdt ? fwdataApi : crdtApi;
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        var filename = "LinkedFiles/Pictures/apple.jpg";
        var path = Path.Join(Path.GetFullPath(fwdataApi.Project.ProjectFolder), filename);
        var mediaAdapter = _fixture.Services.GetRequiredService<IMediaAdapter>();

        var sense = _testEntry.Senses[0];
        var picture = new Picture
        {
            Id = Guid.NewGuid(),
            MediaUri = mediaAdapter.MediaUriFromPath(path, fwdataApi.Cache),
            Caption = new RichMultiString { { "en", new RichString("An apple") } },
        };
        await owningApi.CreatePicture(_testEntry.Id, sense.Id, picture);

        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        var otherApiSense = await otherApi.GetSense(_testEntry.Id, sense.Id);
        otherApiSense.Should().NotBeNull();
        otherApiSense.Pictures.Should().HaveCount(1);
        otherApiSense.Pictures[0].Id.Should().Be(picture.Id);
        otherApiSense.Pictures[0].Caption["en"].Should().BeEquivalentTo(picture.Caption["en"]);
    }

    [Fact(Skip = "Two concurrent picture moves leave the picture in both CRDT senses, and FwData then flips between them every sync. Needs harmony#48; FW Lite can't reparent a picture yet.")]
    [Trait("Category", "Integration")]
    public async Task PictureMovedConcurrentlyToTwoSenses_SyncSettles()
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        var senseA = _testEntry.Senses[0];
        var senseB = await fwdataApi.CreateSense(_testEntry.Id, new Sense { Gloss = { { "en", "b" } } });
        var senseC = await fwdataApi.CreateSense(_testEntry.Id, new Sense { Gloss = { { "en", "c" } } });
        var picture = await fwdataApi.CreatePicture(_testEntry.Id, senseA.Id,
            new Picture { Id = Guid.NewGuid(), MediaUri = new MediaUri(Guid.NewGuid(), "localhost") });
        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        // two clients moved the picture out of sense A, neither having seen the other's move
        var changeWriter = _fixture.Services.GetRequiredService<HarmonyChangeWriter>();
        foreach (var target in new[] { senseB.Id, senseC.Id })
        {
            await changeWriter.AddChanges([
                new RemoveSensePictureChange(picture.Id, senseA.Id),
                new CreateSensePictureChange(picture, target),
            ]);
        }

        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);
        projectSnapshot = await _fixture.RegenerateAndGetSnapshot();
        var secondSync = await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        secondSync.FwdataChanges.Should().Be(0);
        secondSync.CrdtChanges.Should().Be(0);
    }

    [Theory]
    [InlineData(EntrySyncTestsBase.ApiType.Crdt)]
    [InlineData(EntrySyncTestsBase.ApiType.FwData)]
    [Trait("Category", "Integration")]
    public async Task PictureCaptionUpdateSyncsFromOneApiToTheOther(EntrySyncTestsBase.ApiType pictureOwner)
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        IMiniLcmApi owningApi = pictureOwner == EntrySyncTestsBase.ApiType.Crdt ? crdtApi : fwdataApi;
        IMiniLcmApi otherApi = pictureOwner == EntrySyncTestsBase.ApiType.Crdt ? fwdataApi : crdtApi;

        var filename = "LinkedFiles/Pictures/apple.jpg";
        var path = Path.Join(Path.GetFullPath(fwdataApi.Project.ProjectFolder), filename);
        var mediaAdapter = _fixture.Services.GetRequiredService<IMediaAdapter>();

        // Arrange - create a picture in FwData before importing so both APIs see it
        var sense = _testEntry.Senses[0];
        var picture = new Picture
        {
            Id = Guid.NewGuid(),
            MediaUri = mediaAdapter.MediaUriFromPath(path, fwdataApi.Cache),
            Caption = new RichMultiString { { "en", new RichString("original caption") } },
        };
        await fwdataApi.CreatePicture(_testEntry.Id, sense.Id, picture);

        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        // Act - update caption in one API
        var pictureBefore = await owningApi.GetPicture(_testEntry.Id, sense.Id, picture.Id);
        pictureBefore.Should().NotBeNull();
        var pictureAfter = pictureBefore.Copy();
        pictureAfter.Caption = new RichMultiString { { "en", new RichString("updated caption") } };
        await owningApi.UpdatePicture(_testEntry.Id, sense.Id, pictureBefore, pictureAfter);

        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        // Assert - other API should reflect the updated caption
        var otherPicture = await otherApi.GetPicture(_testEntry.Id, sense.Id, picture.Id);
        otherPicture.Should().NotBeNull();
        otherPicture.Caption["en"].Should().BeEquivalentTo(pictureAfter.Caption["en"]);
    }

    [Theory]
    [InlineData(EntrySyncTestsBase.ApiType.Crdt)]
    [InlineData(EntrySyncTestsBase.ApiType.FwData)]
    [Trait("Category", "Integration")]
    public async Task DeletingAPictureInOneApiSyncsToTheOther(EntrySyncTestsBase.ApiType pictureOwner)
    {
        var crdtApi = _fixture.CrdtApi;
        var fwdataApi = _fixture.FwDataApi;
        IMiniLcmApi owningApi = pictureOwner == EntrySyncTestsBase.ApiType.Crdt ? crdtApi : fwdataApi;
        IMiniLcmApi otherApi = pictureOwner == EntrySyncTestsBase.ApiType.Crdt ? fwdataApi : crdtApi;

        var filename = "LinkedFiles/Pictures/apple.jpg";
        var path = Path.Join(Path.GetFullPath(fwdataApi.Project.ProjectFolder), filename);
        var mediaAdapter = _fixture.Services.GetRequiredService<IMediaAdapter>();

        // Arrange - create a picture in FwData before importing so both APIs see it
        var sense = _testEntry.Senses[0];
        var picture = new Picture
        {
            Id = Guid.NewGuid(),
            MediaUri = mediaAdapter.MediaUriFromPath(path, fwdataApi.Cache),
            Caption = new RichMultiString { { "en", new RichString("a picture to delete") } },
        };
        await fwdataApi.CreatePicture(_testEntry.Id, sense.Id, picture);

        await _syncService.Import(crdtApi, fwdataApi);
        var projectSnapshot = await _fixture.RegenerateAndGetSnapshot();

        // verify picture arrived in CRDT after import
        var crdtSense = await crdtApi.GetSense(_testEntry.Id, sense.Id);
        crdtSense.Should().NotBeNull();
        crdtSense.Pictures.Should().HaveCount(1, "picture should have been imported");

        // Act - delete picture in owning API
        await owningApi.DeletePicture(_testEntry.Id, sense.Id, picture.Id);

        await _syncService.Sync(crdtApi, fwdataApi, projectSnapshot);

        // Assert - other API should no longer have the picture
        var otherApiSense = await otherApi.GetSense(_testEntry.Id, sense.Id);
        otherApiSense.Should().NotBeNull();
        otherApiSense.Pictures.Should().BeEmpty();
    }
}
