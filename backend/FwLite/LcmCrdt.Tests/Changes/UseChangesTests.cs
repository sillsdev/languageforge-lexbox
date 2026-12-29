using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Bogus;
using FluentAssertions.Execution;
using LcmCrdt.Changes;
using LcmCrdt.Changes.Comments;
using LcmCrdt.Changes.CustomJsonPatches;
using LcmCrdt.Changes.Entries;
using LcmCrdt.Changes.ExampleSentences;
using MiniLcm.Media;
using MiniLcm.Models.FieldWorks;
using MiniLcm.Models.Lcm;
using MiniLcm.SyncHelpers;
using SIL.Harmony.Changes;
using SIL.Harmony.Resource;
using SystemTextJsonPatch;

namespace LcmCrdt.Tests.Changes;

public class UseChangesTests(MiniLcmApiFixture fixture) : IClassFixture<MiniLcmApiFixture>
{

    private static readonly Randomizer random = new();
    private static readonly Lazy<JsonSerializerOptions> LazyOptions = new(() =>
    {
        var options = TestJsonOptions.Harmony();
        options.ReadCommentHandling = JsonCommentHandling.Skip;
        return options;
    });
    private static readonly JsonSerializerOptions Options = LazyOptions.Value;

    [Fact]
    public async Task CanAddAllChangeTypes()
    {
        var shuffledChangesWithDependencies = random.Shuffle(GetAllChanges())
            .ToDictionary(change => change.Change, change => change.Dependencies == null ? null : random.Shuffle(change.Dependencies).ToList());
        var pendingChanges = shuffledChangesWithDependencies.Select(c => c.Key).ToList();
        var queuedChanges = new List<IChange>(pendingChanges.Count);

        while (pendingChanges is not [])
        {
            var change = FindFirstSatisfiedChangeRecursive(pendingChanges, shuffledChangesWithDependencies, queuedChanges);
            if (!pendingChanges.Remove(change)) throw new InvalidOperationException("Change not found in pending changes");
            queuedChanges.Add(change);
        }

        try
        {
            await fixture.DataModel.AddChanges(Guid.NewGuid(), queuedChanges);
        }
        catch (Exception e)
        {
            var serializedQueuedChanges = JsonSerializer.Serialize(queuedChanges, Options);
            throw new Exception($"Failed to add changes: {e.Message}. JSON:\n\n{serializedQueuedChanges}", e);
        }
    }

    [Fact]
    public async Task CanSyncAllChangesWithDuplicates()
    {
        var shuffledChangesWithDependencies = random.Shuffle(GetAllChanges())
            .ToDictionary(change => change.Change, change => change.Dependencies == null ? null : random.Shuffle(change.Dependencies).ToList());
        var pendingChanges = shuffledChangesWithDependencies.Select(c => c.Key).ToList();
        var committedChanges = new List<IChange>(pendingChanges.Count);

        while (pendingChanges is not [])
        {
            var change = FindFirstSatisfiedChangeRecursive(pendingChanges, shuffledChangesWithDependencies, committedChanges);
            if (!pendingChanges.Remove(change)) throw new InvalidOperationException("Change not found in pending changes");

            await fixture.DataModel.AddChange(Guid.NewGuid(), change);

            // Add a duplicate change
            var duplicateChange = JsonSerializer.Deserialize(
                JsonSerializer.Serialize(change, Options),
                change.GetType()) as IChange;
            duplicateChange.Should().NotBeNull();
            duplicateChange.GetType().Should().Be(change.GetType());
            await fixture.DataModel.AddChange(Guid.NewGuid(), duplicateChange);

            if (change.SupportsNewEntity())
            {
                // The previous duplicate change is presumably a no-op, so we'll make a duplicate entity with a different ID as well.
                var duplicateCreateChange = JsonSerializer.Deserialize(
                    JsonSerializer.Serialize(change, Options),
                    change.GetType()) as IChange;
                duplicateCreateChange.Should().NotBeNull();
                duplicateCreateChange.EntityId = Guid.NewGuid();
                duplicateCreateChange.GetType().Should().Be(change.GetType());
                await fixture.DataModel.AddChange(Guid.NewGuid(), duplicateCreateChange);
            }

            var allEntries = await fixture.Api.GetEntries().ToArrayAsync();
            var result = await EntrySync.SyncFull(allEntries, allEntries, fixture.Api);
            result.Should().Be(0);

            committedChanges.Add(change);
        }
    }

    private bool AreSatisfied([NotNullWhen(false)] IEnumerable<IChange>? dependencies, IEnumerable<IChange> appliedChanges)
    {
        return dependencies == null || dependencies.All(appliedChanges.Contains);
    }

    private IChange FindFirstSatisfiedChangeRecursive(List<IChange> changes,
        Dictionary<IChange, List<IChange>?> allChangesWithDependencies,
        List<IChange> appliedChanges)
    {
        var change = changes.First(d => !appliedChanges.Contains(d));
        var dependencies = allChangesWithDependencies[change];
        if (AreSatisfied(dependencies, appliedChanges))
        {
            return change;
        }
        else
        {
            return FindFirstSatisfiedChangeRecursive(dependencies, allChangesWithDependencies, appliedChanges);
        }
    }

    [Fact]
    public void ChangesIncludeAllExpectedChangeTypes()
    {
        var allExpectedChangeTypes = LcmCrdtKernel.AllChangeTypes()
            .Where(type => !type.Name.StartsWith("DeleteChange`") && !type.Name.StartsWith("JsonPatchChange`")).ToArray();
        allExpectedChangeTypes.Should().NotBeEmpty();

        var testedTypes = GetAllChanges().Select(c => c.Change.GetType()).ToArray();
        using (new AssertionScope())
        {
            foreach (var allChangeType in allExpectedChangeTypes)
            {
                testedTypes.Should().Contain(allChangeType);
            }
        }
    }

    // Every change type, dependency-ordered so it can be applied in one pass. Shared with
    // ActivityChangeInfoResolverCoverageTests, which drives the whole catalogue through the activity feed.
    internal static IReadOnlyList<IChange> AllChangesInDependencyOrder()
    {
        var remaining = GetAllChanges().ToList();
        var ordered = new List<IChange>(remaining.Count);
        while (remaining.Count > 0)
        {
            var ready = remaining
                .Where(c => c.Dependencies is null || c.Dependencies.All(d => ordered.Contains(d)))
                .ToList();
            if (ready.Count == 0) throw new InvalidOperationException("Cyclic or unsatisfiable change dependencies");
            foreach (var c in ready)
            {
                ordered.Add(c.Change);
                remaining.Remove(c);
            }
        }
        return ordered;
    }

    private record ChangeWithDependencies(IChange Change, IEnumerable<IChange>? Dependencies = null);

    private static IEnumerable<ChangeWithDependencies> LcmEntityChanges<T, TDetails>(string className, string ownerField, TDetails details)
        where T : LcmEntity<T, TDetails>, new()
        where TDetails : LcmDetails, new()
    {
        var create = new CreateLcmEntityChange<T>(new T { Id = Guid.NewGuid(), ClassName = className, OwnerId = Guid.NewGuid(), OwnerField = ownerField, Details = details });
        yield return new ChangeWithDependencies(create);
        yield return new ChangeWithDependencies(new EditFieldsChange<T>(create.EntityId, new()
        {
            [nameof(ILcmEntity.Details)] = FieldEdits.Diff(details, new TDetails())!.Value,
        }), [create]);
    }

    private static IEnumerable<ChangeWithDependencies> GetAllChanges()
    {
        var entry = new Entry { Id = Guid.NewGuid(), LexemeForm = { { "en", "test entry" } } };
        var createEntryChange = new CreateEntryChange(entry);
        yield return new ChangeWithDependencies(createEntryChange);

        var partOfSpeech = new PartOfSpeech { Id = Guid.NewGuid(), Name = { { "en", "test pos" } } };
        var createPartOfSpeechChange = new CreatePartOfSpeechChange(partOfSpeech.Id, partOfSpeech.Name);
        yield return new ChangeWithDependencies(createPartOfSpeechChange);

        var sense = new Sense { Id = Guid.NewGuid(), Gloss = { { "en", "test sense" } } };
        var createSenseChange = new CreateSenseChange(sense, entry.Id);
        yield return new ChangeWithDependencies(createSenseChange, [createEntryChange]);

        var exampleSentence = new ExampleSentence { Id = Guid.NewGuid(), Sentence = new() { { "en", new RichString("test sentence") } } };
        var createExampleSentenceChange = new CreateExampleSentenceChange(exampleSentence, sense.Id);
        yield return new ChangeWithDependencies(createExampleSentenceChange, [createSenseChange]);

        var jsonPatchExampleSentenceChange = new JsonPatchExampleSentenceChange(
            exampleSentence.Id,
            new JsonPatchDocument<ExampleSentence>()
                .Replace(sentence => sentence.Reference, new RichString("hello", "en"))
            );
        yield return new ChangeWithDependencies(jsonPatchExampleSentenceChange, [createExampleSentenceChange]);

        var translation = new Translation { Id = Guid.NewGuid(), Text = new() { { "en", new RichString("test translation") } } };
        var createTranslationChange = new AddTranslationChange(exampleSentence.Id, translation);
        yield return new ChangeWithDependencies(createTranslationChange, [createExampleSentenceChange]);

        var updateTranslationChange = new UpdateTranslationChange(exampleSentence.Id, translation.Id,
        new JsonPatchDocument<Translation>()
            .Replace(sentence => sentence.Text, new() { { "en", new RichString("test translation update") } }));
        yield return new ChangeWithDependencies(updateTranslationChange, [createTranslationChange]);

        var setFirstTranslationIdChange = new SetFirstTranslationIdChange(exampleSentence.Id, Guid.NewGuid());
        yield return new ChangeWithDependencies(setFirstTranslationIdChange, [createExampleSentenceChange]);

        var removeTranslationChange = new RemoveTranslationChange(exampleSentence.Id, translation.Id);
        yield return new ChangeWithDependencies(removeTranslationChange, [createTranslationChange]);

        var picture = new Picture { Id = Guid.NewGuid(), Caption = { { "en", new RichString("test pic") } } };
        var createSensePictureChange = new CreateSensePictureChange(picture, sense.Id, between: null);
        yield return new ChangeWithDependencies(createSensePictureChange, [createSenseChange]);

        var semanticDomain = new SemanticDomain { Id = Guid.NewGuid(), Name = { { "en", "test sd" } } };
        var createSemanticDomainChange = new CreateSemanticDomainChange(new SemanticDomain { Id = semanticDomain.Id, Name = semanticDomain.Name, Code = "1.1.1" });
        yield return new ChangeWithDependencies(createSemanticDomainChange);

        var writingSystem = new WritingSystem { Id = Guid.NewGuid(), WsId = "de", Name = "test ws", Abbreviation = "tws", Font = "Arial", Type = WritingSystemType.Vernacular };
        var createWritingSystemChange = new CreateWritingSystemChange(writingSystem, writingSystem.Id, 0);
        yield return new ChangeWithDependencies(createWritingSystemChange);

        var complexFormTypeName = new MultiString { { "en", "test cft" } };
        var complexFormType = new ComplexFormType { Id = Guid.NewGuid(), Name = complexFormTypeName };
        var createComplexFormType = new CreateComplexFormType(complexFormType.Id, complexFormTypeName);
        yield return new ChangeWithDependencies(createComplexFormType);

        var complexFormEntry = new Entry { Id = Guid.NewGuid(), LexemeForm = { { "en", "test complex form" } } };
        var createComplexFormEntryChange = new CreateEntryChange(complexFormEntry);
        yield return new ChangeWithDependencies(createComplexFormEntryChange);

        var complexFormComponent = ComplexFormComponent.FromEntries(complexFormEntry, entry, sense.Id);
        var createComplexFormComponentChange = new AddEntryComponentChange(complexFormComponent);
        yield return new ChangeWithDependencies(createComplexFormComponentChange, [createComplexFormEntryChange, createEntryChange, createSenseChange]);

        var morphType = CanonicalMorphTypes.All[MorphTypeKind.Root].Copy();
        var createMorphTypeChange = new CreateMorphTypeChange(morphType);
        yield return new ChangeWithDependencies(createMorphTypeChange);

        var setPartOfSpeechChange = new SetPartOfSpeechChange(sense.Id, partOfSpeech.Id);
        yield return new ChangeWithDependencies(setPartOfSpeechChange, [createSenseChange, createPartOfSpeechChange]);

        var senseEntryMoveTarget = new Entry { Id = Guid.NewGuid(), LexemeForm = { { "en", "sense move target" } } };
        var createSenseEntryMoveTargetChange = new CreateEntryChange(senseEntryMoveTarget);
        yield return new ChangeWithDependencies(createSenseEntryMoveTargetChange);
        var setSenseEntryChange = new MoveSenseToEntryChange(sense.Id, senseEntryMoveTarget.Id, 1);
        yield return new ChangeWithDependencies(setSenseEntryChange, [createSenseChange, createSenseEntryMoveTargetChange]);

        var addSemanticDomainChange = new AddSemanticDomainChange(semanticDomain, sense.Id);
        yield return new ChangeWithDependencies(addSemanticDomainChange, [createSenseChange, createSemanticDomainChange]);

        var semanticDomain2 = new SemanticDomain { Id = Guid.NewGuid(), Name = { { "en", "sd 2" } } };
        var addSemanticDomain2Change = new CreateSemanticDomainChange(new SemanticDomain { Id = semanticDomain2.Id, Name = semanticDomain2.Name, Code = "1.1.2" });
        yield return new ChangeWithDependencies(addSemanticDomain2Change);

        var replaceSemanticDomainChange = new ReplaceSemanticDomainChange(semanticDomain.Id, semanticDomain2, sense.Id);
        yield return new ChangeWithDependencies(replaceSemanticDomainChange, [addSemanticDomain2Change, addSemanticDomainChange]);

        var removeSemanticDomainChange = new RemoveSemanticDomainChange(semanticDomain2.Id, sense.Id);
        yield return new ChangeWithDependencies(removeSemanticDomainChange, [replaceSemanticDomainChange]);

        var addComplexFormTypeChange = new AddComplexFormTypeChange(entry.Id, complexFormType);
        yield return new ChangeWithDependencies(addComplexFormTypeChange, [createComplexFormType, createEntryChange]);

        var removeComplexFormTypeChange = new RemoveComplexFormTypeChange(entry.Id, complexFormType.Id);
        yield return new ChangeWithDependencies(removeComplexFormTypeChange, [addComplexFormTypeChange]);

        var componentEntry = new Entry { Id = Guid.NewGuid(), LexemeForm = { { "en", "test component" } } };
        var createcomponentEntryChange = new CreateEntryChange(componentEntry);
        yield return new ChangeWithDependencies(createcomponentEntryChange);

        var setSenseOrderChange = new LcmCrdt.Changes.SetOrderChange<Sense>(sense.Id, 10);
        yield return new ChangeWithDependencies(setSenseOrderChange, [createSenseChange]);

        var setExampleSentenceOrderChange = new LcmCrdt.Changes.SetOrderChange<ExampleSentence>(exampleSentence.Id, 10);
        yield return new ChangeWithDependencies(setExampleSentenceOrderChange, [createExampleSentenceChange]);

        var exampleMoveTargetSense = new Sense { Id = Guid.NewGuid(), Gloss = { { "en", "example move target" } } };
        var createExampleMoveTargetSenseChange = new CreateSenseChange(exampleMoveTargetSense, entry.Id);
        yield return new ChangeWithDependencies(createExampleMoveTargetSenseChange, [createEntryChange]);
        var moveExampleSentenceToSenseChange = new MoveExampleSentenceToSenseChange(exampleSentence.Id, exampleMoveTargetSense.Id, 1);
        yield return new ChangeWithDependencies(moveExampleSentenceToSenseChange, [createExampleSentenceChange, createExampleMoveTargetSenseChange]);

        var setPictureOrderChange = new ReorderSensePictureChange(picture.Id, sense.Id, 10);
        yield return new ChangeWithDependencies(setPictureOrderChange, [createSenseChange, createSensePictureChange]);

        var updatePictureChange = new UpdateSensePictureChange(picture.Id, sense.Id, new JsonPatchDocument<Picture>()
            .Replace(pic => pic.Caption, new() { { "en", new RichString("test caption update") } }));
        yield return new ChangeWithDependencies(updatePictureChange, [createSenseChange, createSensePictureChange]);

        var removePictureChange = new RemoveSensePictureChange(picture.Id, sense.Id);
        yield return new ChangeWithDependencies(removePictureChange, [createSenseChange, createSensePictureChange, setPictureOrderChange, updatePictureChange]);

        var setComplexFormComponentOrderChange = new LcmCrdt.Changes.SetOrderChange<ComplexFormComponent>(complexFormComponent.Id, 10);
        yield return new ChangeWithDependencies(setComplexFormComponentOrderChange, [createComplexFormComponentChange]);

        var setWritingSystemOrderChange = new LcmCrdt.Changes.SetOrderChange<WritingSystem>(writingSystem.Id, 10);
        yield return new ChangeWithDependencies(setWritingSystemOrderChange, [createWritingSystemChange]);

        var publication = new Publication { Id = Guid.NewGuid(), Name = { { "en", "Main" } } };
        var createPublicationChange = new CreatePublicationChange(publication.Id, publication.Name);
        yield return new ChangeWithDependencies(createPublicationChange);

        var publication2 = new Publication { Id = Guid.NewGuid(), Name = { { "en", "Second" } } };
        var createPublication2Change = new CreatePublicationChange(publication2.Id, publication2.Name);
        yield return new ChangeWithDependencies(createPublication2Change);

        var setMainPublicationChange = new SetMainPublicationChange(publication.Id);
        yield return new ChangeWithDependencies(setMainPublicationChange, [createPublicationChange]);

        var addPublicationChange = new AddPublicationChange(entry.Id, publication);
        yield return new ChangeWithDependencies(addPublicationChange, [createPublicationChange, createEntryChange]);

        var replacePublicationChange = new ReplacePublicationChange(entry.Id, publication2, publication.Id);
        yield return new ChangeWithDependencies(replacePublicationChange, [createPublicationChange, addPublicationChange, createPublication2Change]);

        var removePublicationChange = new RemovePublicationChange(entry.Id, publication2.Id);
        yield return new ChangeWithDependencies(removePublicationChange, [replacePublicationChange]);

        yield return new ChangeWithDependencies(new CreateRemoteResourceChange<LcmFileMetadata>(Guid.NewGuid(), "test-remote-id"));
        var createRemoteResourcePendingUploadChange = new CreateRemoteResourcePendingUploadChange<LcmFileMetadata>(Guid.NewGuid());
        yield return new ChangeWithDependencies(createRemoteResourcePendingUploadChange);
        yield return new ChangeWithDependencies(
            new RemoteResourceUploadedChange<LcmFileMetadata>(createRemoteResourcePendingUploadChange.EntityId, "test-remote-id"),
            [createRemoteResourcePendingUploadChange]);
        yield return new ChangeWithDependencies(
            new SetRemoteResourceMetadataChange<LcmFileMetadata>(createRemoteResourcePendingUploadChange.EntityId, new LcmFileMetadata("test.txt", "text/plain")),
            [createRemoteResourcePendingUploadChange]);

        var createRemoteResourceChange = new CreateRemoteResourceChange<LcmFileMetadata>(Guid.NewGuid(), "test-remote-id2");
        yield return new ChangeWithDependencies(createRemoteResourceChange);
        yield return new ChangeWithDependencies(new DeleteRemoteResourceChange<LcmFileMetadata>(createRemoteResourceChange.EntityId), [createRemoteResourceChange]);

        var customView = new CustomView
        {
            Id = Guid.NewGuid(),
            Name = "Test View",
            Base = ViewBase.FwLite,
            EntryFields = [new ViewField { FieldId = "lexemeForm" }],
            SenseFields = [],
            ExampleFields = [new ViewField { FieldId = "sentence" }],
            Vernacular = null,
            Analysis = [new ViewWritingSystem { WsId = "en" }],
        };
        var createCustomViewChange = new CreateCustomViewChange(
            customView.Id,
            customView
        );
        yield return new ChangeWithDependencies(createCustomViewChange);
        var editCustomViewChange = new EditCustomViewChange(
            customView.Id,
            customView with
            {
                Name = "Updated View",
                Base = ViewBase.FieldWorks,
                EntryFields = [new ViewField { FieldId = "citationForm" }],
                SenseFields = [new ViewField { FieldId = "definition" }],
                ExampleFields = [],
                Vernacular = [new ViewWritingSystem { WsId = "fr" }],
                Analysis = null
            });
        yield return new ChangeWithDependencies(editCustomViewChange, [createCustomViewChange]);

        var plugin = new Plugin
        {
            Id = Guid.NewGuid(),
            Name = "Test Plugin",
            MediaUri = new MediaUri(Guid.NewGuid(), "test.lexbox.org"),
            FileSize = 42,
            Permissions = ["edit"],
            Contexts = ["entry"],
            Requires = ["history"],
        };
        var createPluginChange = new CreatePluginChange(plugin.Id, plugin);
        yield return new ChangeWithDependencies(createPluginChange);
        var editPluginChange = new EditPluginChange(
            plugin.Id,
            plugin with
            {
                Name = "Updated Plugin",
                MediaUri = new MediaUri(Guid.NewGuid(), "test.lexbox.org"),
                FileSize = 43,
            });
        yield return new ChangeWithDependencies(editPluginChange, [createPluginChange]);

        var fieldWorksData = new FieldWorksData
        {
            Id = FieldWorksData.IdFor(FieldWorksDataType.Entry, entry.Id),
            Type = nameof(FieldWorksDataType.Entry),
            ObjectId = entry.Id,
            OwnerId = entry.Id,
            Data = new() { ["Restrictions"] = JsonSerializer.SerializeToElement(new { en = "Test" }) },
        };
        var createFieldWorksDataChange = new CreateFieldWorksDataChange(fieldWorksData);
        yield return new ChangeWithDependencies(createFieldWorksDataChange, [createEntryChange]);
        var updatedFieldWorksData = fieldWorksData.Copy();
        updatedFieldWorksData.Data = new() { ["Bibliography"] = JsonSerializer.SerializeToElement(new { en = "Updated" }) };
        yield return new ChangeWithDependencies(
            EditFieldWorksDataChange.Diff(fieldWorksData, updatedFieldWorksData)!, [createFieldWorksDataChange]);

        yield return new ChangeWithDependencies(new SaveLcmProjectInfoChange
        {
            ModelVersion = 7000072,
            CustomFields = new()
            {
                [LcmCustomField.Key("LexEntry", "Remark")] = new("LexEntry", "Remark", "Remark", "String", 0, -1, "help", Guid.Empty),
                [LcmCustomField.Key("LexEntry", "Old")] = null,
            },
        });
        var saveLcmEntryChange = new SaveLcmObjectChange(entry.Id, "LexEntry")
        {
            Values = new() { ["HomographNumber"] = "<HomographNumber val=\"1\" />" },
            Alternatives = new() { ["Bibliography"] = new() { ["en"] = "<AStr ws=\"en\"><Run ws=\"en\">Test</Run></AStr>" } },
        };
        yield return new ChangeWithDependencies(saveLcmEntryChange);
        yield return new ChangeWithDependencies(new SaveLcmObjectChange(sense.Id, "LexSense")
        {
            IsDeleted = false,
            Owner = new(entry.Id, "Senses", LcmFieldKind.Sequence, 1),
            Values = new() { ["Source"] = null },
            References = new()
            {
                ["SemanticDomains"] = new(LcmFieldKind.Collection, [new(semanticDomain.Id)]),
                ["Appendixes"] = new(LcmFieldKind.Sequence, [new(entry.Id, 1.5, 1)], [new(sense.Id)]),
            },
        }, [saveLcmEntryChange]);

        var grammaticalInfo = new GrammaticalInfo
        {
            Id = Guid.NewGuid(),
            OwnerId = entry.Id,
            OwnerField = "MorphoSyntaxAnalyses",
            ClassName = "MoInflAffMsa",
            Details = new() { PartOfSpeechId = partOfSpeech.Id, SlotIds = [Guid.NewGuid()], InflectionFeatures = new() { Id = Guid.NewGuid() } },
        };
        var createGrammaticalInfoChange = new CreateLcmEntityChange<GrammaticalInfo>(grammaticalInfo);
        yield return new ChangeWithDependencies(createGrammaticalInfoChange, [createEntryChange]);
        yield return new ChangeWithDependencies(new EditFieldsChange<GrammaticalInfo>(grammaticalInfo.Id, new()
        {
            [nameof(GrammaticalInfo.Details)] = FieldEdits.Diff(grammaticalInfo.Details, grammaticalInfo.Details with { SlotIds = null })!.Value,
        }), [createGrammaticalInfoChange]);
        var senseDetails = new SenseDetails
        {
            GrammaticalInfoId = grammaticalInfo.Id,
            UsageNote = new() { { "en", new RichString("polite", "en") } },
            DialectLabels = [new(Guid.NewGuid(), 1)],
        };
        yield return new ChangeWithDependencies(new EditFieldsChange<Sense>(sense.Id, new()
        {
            [nameof(Sense.Details)] = FieldEdits.Diff(null, senseDetails)!.Value,
        }), [createSenseChange]);
        yield return new ChangeWithDependencies(new EditFieldsChange<Entry>(entry.Id, new()
        {
            [nameof(Entry.Details)] = FieldEdits.Diff(null, new EntryDetails { DateCreated = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), DoNotUseForParsing = true })!.Value,
        }), [createEntryChange]);
        yield return new ChangeWithDependencies(new EditFieldsChange<ExampleSentence>(exampleSentence.Id, new()
        {
            [nameof(ExampleSentence.Details)] = FieldEdits.Diff(null, new ExampleSentenceDetails { LiftResidue = "x" })!.Value,
            [nameof(ExampleSentence.Translations)] = FieldEdits.OfItems(new Dictionary<Guid, Dictionary<string, JsonElement>>
            {
                [translation.Id] = new() { [nameof(Translation.Details)] = FieldEdits.Diff(null, new TranslationDetails { TypeId = Guid.NewGuid() })!.Value },
            })!.Value,
        }), [createTranslationChange]);
        foreach (var change in LcmEntityChanges<Allomorph, AllomorphDetails>("MoStemAllomorph", "AlternateForms", new() { IsAbstract = true })) yield return change;
        foreach (var change in LcmEntityChanges<EntryReference, EntryReferenceDetails>("LexEntryRef", "EntryRefs", new() { RefType = 1, Components = [new(Guid.NewGuid(), 1)] })) yield return change;
        foreach (var change in LcmEntityChanges<Etymology, EtymologyDetails>("LexEtymology", "Etymology", new() { LiftResidue = "x" })) yield return change;
        foreach (var change in LcmEntityChanges<Pronunciation, PronunciationDetails>("LexPronunciation", "Pronunciations", new() { LocationId = Guid.NewGuid() })) yield return change;
        foreach (var change in LcmEntityChanges<PronunciationMedia, PronunciationMediaDetails>("CmMedia", "MediaFiles", new() { FileId = Guid.NewGuid() })) yield return change;
        foreach (var change in LcmEntityChanges<ExtendedNote, ExtendedNoteDetails>("LexExtendedNote", "ExtendedNote", new() { TypeId = Guid.NewGuid() })) yield return change;
        foreach (var change in LcmEntityChanges<ExtendedNoteExample, ExtendedNoteExampleDetails>("LexExampleSentence", "Examples", new() { Translations = [new() { Id = Guid.NewGuid() }] })) yield return change;
        foreach (var change in LcmEntityChanges<ListItem, ListItemDetails>("CmSemanticDomain", "Possibilities", new() { IsProtected = true, Questions = [new() { Id = Guid.NewGuid() }] })) yield return change;
        foreach (var change in LcmEntityChanges<ItemList, ItemListDetails>("CmPossibilityList", "SemanticDomainList", new() { ListVersion = Guid.NewGuid() })) yield return change;
        foreach (var change in LcmEntityChanges<LexicalRelation, LexicalRelationDetails>("LexReference", "Members", new() { Members = [new(Guid.NewGuid(), 1)] })) yield return change;
        foreach (var change in LcmEntityChanges<ReversalIndex, ReversalIndexDetails>("ReversalIndex", "ReversalIndexes", new() { WritingSystem = "en" })) yield return change;
        foreach (var change in LcmEntityChanges<ReversalEntry, ReversalEntryDetails>("ReversalIndexEntry", "Entries", new() { Form = new() { { "en", "tree" } } })) yield return change;
        foreach (var change in LcmEntityChanges<LinkedFile, LinkedFileDetails>("CmFile", "Files", new() { InternalPath = "tree.jpg" })) yield return change;
        foreach (var change in LcmEntityChanges<LinkedFileFolder, LinkedFileFolderDetails>("CmFolder", "Pictures", new() { Name = new() { { "en", "Pictures" } } })) yield return change;
        foreach (var change in LcmEntityChanges<NotebookRecord, NotebookRecordDetails>("RnGenericRec", "Records", new() { DateOfEvent = new(2000, 1) })) yield return change;
        foreach (var change in LcmEntityChanges<NotebookParticipants, NotebookParticipantsDetails>("RnRoledPartic", "Participants", new() { PersonIds = [Guid.NewGuid()] })) yield return change;

        var commentThread = new CommentThread
        {
            Id = Guid.NewGuid(),
            SubjectId = entry.Id,
            SubjectType = SubjectType.Entry,
            Status = ThreadStatus.Open,
            AuthorId = "author-id",
            AuthorName = "Author",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var createCommentThreadChange = new CreateCommentThreadChange(commentThread);
        yield return new ChangeWithDependencies(createCommentThreadChange, [createEntryChange]);

        var userComment = new UserComment
        {
            Id = Guid.NewGuid(),
            CommentThreadId = commentThread.Id,
            Text = "Test comment",
            AuthorId = "author-id",
            AuthorName = "Author",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var createUserCommentChange = new CreateUserCommentChange(userComment);
        yield return new ChangeWithDependencies(createUserCommentChange, [createCommentThreadChange]);

        var editUserCommentChange = new EditUserCommentChange(userComment.Id, "Updated comment", DateTimeOffset.UtcNow);
        yield return new ChangeWithDependencies(editUserCommentChange, [createUserCommentChange]);

        var closeCommentThreadChange = new SetCommentThreadStatusChange(commentThread.Id, ThreadStatus.Closed, DateTimeOffset.UtcNow);
        yield return new ChangeWithDependencies(closeCommentThreadChange, [createCommentThreadChange]);
    }
}
