using FwDataMiniLcmBridge.Api;
using MiniLcm.Models;
using MiniLcm.Models.FieldWorks;
using SIL.LCModel;
using SIL.LCModel.Core.KernelInterfaces;
using SIL.LCModel.Core.Text;

namespace FwLiteRoundTrip.Tests;

/// <summary>The part of <see cref="IFieldWorksReadApi"/> that entries refer to by id only, or not at all.</summary>
public sealed partial class FieldWorksWriter
{
    private sealed record Details(
        List<FwPossibilityList> Lists,
        List<FwPossibilityDetails> Items,
        List<FwPartOfSpeechMorphology> Morphology,
        List<FwFeature> Features,
        List<FwFeatureType> FeatureTypes,
        List<FwEnvironment> Environments,
        List<FwReversalIndex> ReversalIndexes,
        Dictionary<Guid, List<FwPossibility>> ReversalPartsOfSpeech,
        List<FwReversalEntry> ReversalEntries,
        List<FwMediaFolder> Folders,
        List<FwMediaFile> Files,
        FwLexicon Lexicon)
    {
        public static async Task<Details> Read(IFieldWorksReadApi source)
        {
            var indexes = await source.GetReversalIndexes().ToListAsync();
            var partsOfSpeech = new Dictionary<Guid, List<FwPossibility>>();
            foreach (var index in indexes)
            {
                if (index.PartsOfSpeechListId is { } listId) partsOfSpeech[index.Id] = await source.GetPossibilities(listId) ?? [];
            }
            return new Details(
                await source.GetPossibilityLists().ToListAsync(),
                await source.GetPossibilityDetails().ToListAsync(),
                await source.GetPartOfSpeechMorphology().ToListAsync(),
                await source.GetFeatures().ToListAsync(),
                await source.GetFeatureTypes().ToListAsync(),
                await source.GetEnvironments().ToListAsync(),
                indexes,
                partsOfSpeech,
                await source.GetReversalEntries().ToListAsync(),
                await source.GetMediaFolders().ToListAsync(),
                await source.GetMediaFiles().ToListAsync(),
                await source.GetLexicon() ?? throw new InvalidOperationException("The source has no lexicon"));
        }
    }

    /// <summary>
    /// Deletes what the template has and the source replaces. Some of it has the same guids in every project, and
    /// liblcm can't roll back a unit of work that deletes an object and makes another with its guid.
    /// </summary>
    private void ClearTemplate()
    {
        var langProject = target.Cache.LangProject;
        var lexDb = langProject.LexDbOA;
        langProject.MsFeatureSystemOA ??= Services.GetInstance<IFsFeatureSystemFactory>().Create();
        langProject.MsFeatureSystemOA.FeaturesOC.Clear();
        langProject.MsFeatureSystemOA.TypesOC.Clear();
        langProject.PhonologicalDataOA.EnvironmentsOS.Clear();
        lexDb.ReversalIndexesOC.Clear();
        lexDb.ResourcesOC.Clear();
        lexDb.IntroductionOA?.Delete();
        foreach (var item in Services.GetInstance<ICmPossibilityRepository>().AllInstances().ToList())
        {
            // An item always has a discussion: another has to take its place.
            if (item.DiscussionOA is not null) item.DiscussionOA = Services.GetInstance<IStTextFactory>().Create();
            if (item is ICmSemanticDomain domain) domain.QuestionsOS.Clear();
            if (item is not IPartOfSpeech pos) continue;
            pos.InflectionClassesOC.Clear();
            pos.StemNamesOC.Clear();
            pos.ReferenceFormsOC.Clear();
            pos.AffixTemplatesOS.Clear();
            pos.AffixSlotsOC.Clear();
        }
    }

    private void WriteFeatures(Details details)
    {
        var system = target.Cache.LangProject.MsFeatureSystemOA;
        foreach (var type in details.FeatureTypes) system.TypesOC.Add(Create<IFsFeatStrucType>(type.Id));
        foreach (var feature in details.Features)
        {
            IFsFeatDefn lcm = feature.Kind switch
            {
                FwFeatureKind.Closed => Create<IFsClosedFeature>(feature.Id),
                FwFeatureKind.Complex => Create<IFsComplexFeature>(feature.Id),
                FwFeatureKind.Open => Create<IFsOpenFeature>(feature.Id),
                _ => throw new ArgumentOutOfRangeException(nameof(details), feature.Kind, null),
            };
            system.FeaturesOC.Add(lcm);
            Set(lcm.Name, feature.Name);
            Set(lcm.Abbreviation, feature.Abbreviation);
            Set(lcm.Description, feature.Description);
            Set(lcm.GlossAbbreviation, feature.GlossAbbreviation);
            Set(lcm.RightGlossSep, feature.RightGlossSeparator);
            lcm.ShowInGloss = feature.ShowInGloss;
            lcm.DisplayToRightOfValues = feature.DisplayToRightOfValues;
            lcm.CatalogSourceId = feature.CatalogSourceId;
            if (lcm is IFsComplexFeature complex) complex.TypeRA = GetOrNull<IFsFeatStrucType>(feature.TypeId);
            if (lcm is IFsOpenFeature open)
            {
                open.WritingSystem = feature.WritingSystem;
                open.WsSelector = feature.WritingSystemSelector;
            }
            foreach (var symbol in feature.Symbols)
            {
                var lcmSymbol = Create<IFsSymFeatVal>(symbol.Id);
                ((IFsClosedFeature)lcm).ValuesOC.Add(lcmSymbol);
                Set(lcmSymbol.Name, symbol.Name);
                Set(lcmSymbol.Abbreviation, symbol.Abbreviation);
                Set(lcmSymbol.Description, symbol.Description);
                Set(lcmSymbol.GlossAbbreviation, symbol.GlossAbbreviation);
                Set(lcmSymbol.RightGlossSep, symbol.RightGlossSeparator);
                lcmSymbol.ShowInGloss = symbol.ShowInGloss;
                lcmSymbol.CatalogSourceId = symbol.CatalogSourceId;
            }
        }
        // These refer to features, and a default value to symbols and types.
        foreach (var type in details.FeatureTypes)
        {
            var lcm = Get<IFsFeatStrucType>(type.Id);
            Set(lcm.Name, type.Name);
            Set(lcm.Abbreviation, type.Abbreviation);
            Set(lcm.Description, type.Description);
            lcm.CatalogSourceId = type.CatalogSourceId;
            Refer(lcm.FeaturesRS, type.FeatureIds);
        }
        foreach (var feature in details.Features)
        {
            if (feature.Default is { } value) Write(value, lcm => Get<IFsFeatDefn>(feature.Id).DefaultOA = lcm);
        }
    }

    /// <summary>liblcm can only fill an object in once it has an owner, so every Write here starts by giving it one.</summary>
    private void Write(FwFeatureStructure? structure, Action<IFsFeatStruc?> setOwner)
    {
        if (structure is null)
        {
            setOwner(null);
            return;
        }
        var lcm = Create<IFsFeatStruc>(structure.Id);
        setOwner(lcm);
        lcm.TypeRA = GetOrNull<IFsFeatStrucType>(structure.TypeId);
        foreach (var value in structure.Values) Write(value, lcm.FeatureSpecsOC.Add);
        foreach (var alternatives in structure.Alternatives) Write(alternatives, lcm.FeatureDisjunctionsOC.Add);
    }

    private void Write(FwFeatureAlternatives alternatives, Action<IFsFeatStrucDisj> setOwner)
    {
        var lcm = Create<IFsFeatStrucDisj>(alternatives.Id);
        setOwner(lcm);
        WriteAll(alternatives.Structures, lcm.ContentsOC);
    }

    private void WriteAll(List<FwFeatureStructure> structures, ILcmOwningCollection<IFsFeatStruc> collection)
    {
        foreach (var structure in structures) Write(structure, lcm => collection.Add(lcm!));
    }

    private void Write(FwFeatureValue value, Action<IFsFeatureSpecification> setOwner)
    {
        IFsFeatureSpecification lcm = value.Kind switch
        {
            FwFeatureValueKind.Closed => Create<IFsClosedValue>(value.Id),
            FwFeatureValueKind.Complex => Create<IFsComplexValue>(value.Id),
            FwFeatureValueKind.Open => Create<IFsOpenValue>(value.Id),
            FwFeatureValueKind.Negated => Create<IFsNegatedValue>(value.Id),
            FwFeatureValueKind.AnyOf => Create<IFsDisjunctiveValue>(value.Id),
            FwFeatureValueKind.Shared => throw new NotSupportedException("Writing a shared feature value needs the other value to be there first"),
            _ => throw new ArgumentOutOfRangeException(nameof(value), value.Kind, null),
        };
        setOwner(lcm);
        lcm.FeatureRA = GetOrNull<IFsFeatDefn>(value.FeatureId);
        lcm.RefNumber = value.RefNumber;
        lcm.ValueState = value.ValueState;
        var symbolId = value.SymbolIds.Select(id => (Guid?)id).FirstOrDefault();
        switch (lcm)
        {
            case IFsClosedValue closed: closed.ValueRA = GetOrNull<IFsSymFeatVal>(symbolId); break;
            case IFsNegatedValue negated: negated.ValueRA = GetOrNull<IFsSymFeatVal>(symbolId); break;
            case IFsDisjunctiveValue any: Refer(any.ValueRC, value.SymbolIds); break;
            case IFsOpenValue open: Set(open.Value, value.Text); break;
            case IFsComplexValue complex when value.Alternatives is { } alternatives: Write(alternatives, a => complex.ValueOA = a); break;
            case IFsComplexValue complex: Write(value.Structure, structure => complex.ValueOA = structure); break;
        }
    }

    private void WriteEnvironments(Details details)
    {
        var environments = target.Cache.LangProject.PhonologicalDataOA.EnvironmentsOS;
        foreach (var environment in details.Environments)
        {
            var lcm = Create<IPhEnvironment>(environment.Id);
            environments.Add(lcm);
            Set(lcm.Name, environment.Name);
            Set(lcm.Description, environment.Description);
            lcm.StringRepresentation = ToTsString(environment.Representation);
        }
    }

    private void WriteMorphology(Details details)
    {
        // Inflection classes and stem names first: the rest refers to them.
        foreach (var morphology in details.Morphology)
        {
            var pos = Get<IPartOfSpeech>(morphology.Id);
            pos.CatalogSourceId = morphology.CatalogSourceId;
            foreach (var inflectionClass in morphology.InflectionClasses) Write(inflectionClass, pos.InflectionClassesOC);
            foreach (var stemName in morphology.StemNames) Write(stemName, pos.StemNamesOC);
            foreach (var slot in morphology.AffixSlots)
            {
                var lcmSlot = Get<IMoInflAffixSlot>(slot.Id);
                Set(lcmSlot.Description, slot.Description);
                lcmSlot.Optional = slot.IsOptional;
            }
        }
        foreach (var morphology in details.Morphology)
        {
            var pos = Get<IPartOfSpeech>(morphology.Id);
            pos.DefaultInflectionClassRA = GetOrNull<IMoInflClass>(morphology.DefaultInflectionClassId);
            Refer(pos.InflectableFeatsRC, morphology.InflectableFeatureIds);
            Refer(pos.BearableFeaturesRC, morphology.BearableFeatureIds);
            Write(morphology.DefaultFeatures, features => pos.DefaultFeaturesOA = features);
            Write(morphology.InherentFeatures, features => pos.InherFeatValOA = features);
            WriteAll(morphology.ReferenceForms, pos.ReferenceFormsOC);
            foreach (var template in morphology.AffixTemplates)
            {
                var lcm = Create<IMoInflAffixTemplate>(template.Id);
                pos.AffixTemplatesOS.Add(lcm);
                Set(lcm.Name, template.Name);
                Set(lcm.Description, template.Description);
                Refer(lcm.SlotsRS, template.SlotIds);
                Refer(lcm.PrefixSlotsRS, template.PrefixSlotIds);
                Refer(lcm.SuffixSlotsRS, template.SuffixSlotIds);
                Refer(lcm.ProcliticSlotsRS, template.ProcliticSlotIds);
                Refer(lcm.EncliticSlotsRS, template.EncliticSlotIds);
                Write(template.Region, region => lcm.RegionOA = region);
                lcm.Final = template.IsFinal;
                lcm.Disabled = template.IsDisabled;
            }
        }
    }

    private void Write(FwInflectionClass inflectionClass, ILcmOwningCollection<IMoInflClass> owner)
    {
        var lcm = Create<IMoInflClass>(inflectionClass.Id);
        owner.Add(lcm);
        Set(lcm.Name, inflectionClass.Name);
        Set(lcm.Abbreviation, inflectionClass.Abbreviation);
        Set(lcm.Description, inflectionClass.Description);
        foreach (var subclass in inflectionClass.Subclasses) Write(subclass, lcm.SubclassesOC);
        foreach (var stemName in inflectionClass.StemNames) Write(stemName, lcm.StemNamesOC);
        WriteAll(inflectionClass.ReferenceForms, lcm.ReferenceFormsOC);
    }

    private void Write(FwStemName stemName, ILcmOwningCollection<IMoStemName> owner)
    {
        var lcm = Create<IMoStemName>(stemName.Id);
        owner.Add(lcm);
        Set(lcm.Name, stemName.Name);
        Set(lcm.Abbreviation, stemName.Abbreviation);
        Set(lcm.Description, stemName.Description);
        WriteAll(stemName.Regions, lcm.RegionsOC);
    }

    private void WriteInflectionalVariant(FwVariantType type)
    {
        if (type.Inflectional is not { } inflectional) return;
        var lcm = Get<ILexEntryInflType>(type.Id);
        Write(inflectional.Features, features => lcm.InflFeatsOA = features);
        Refer(lcm.SlotsRC, inflectional.SlotIds);
    }

    private void WriteReversalIndexes(Details details)
    {
        var indexes = target.Cache.LangProject.LexDbOA.ReversalIndexesOC;
        foreach (var index in details.ReversalIndexes)
        {
            var lcm = Create<IReversalIndex>(index.Id);
            indexes.Add(lcm);
            lcm.WritingSystem = index.WritingSystem;
            Set(lcm.Name, index.Name);
            Set(lcm.Description, index.Description);
            if (index.PartsOfSpeechListId is not { } listId)
            {
                lcm.PartsOfSpeechOA = null;
                continue;
            }
            var list = Create<ICmPossibilityList>(listId);
            lcm.PartsOfSpeechOA = list;
            PlaceItems(list, details.ReversalPartsOfSpeech[index.Id], pos => pos.Id, pos => pos.ParentId,
                pos => Services.GetInstance<IPartOfSpeechFactory>().Create(pos.Id, list),
                (pos, item) =>
                {
                    Set(item.Name, pos.Name);
                    Set(item.Abbreviation, pos.Abbreviation);
                });
        }
    }

    private void WriteReversalEntries(Details details)
    {
        var roots = details.ReversalEntries.Where(entry => entry.ParentId is null);
        var subentries = details.ReversalEntries.OrderBy(entry => entry.Index).ToLookup(entry => entry.ParentId);
        foreach (var entry in roots) Write(entry, Get<IReversalIndex>(entry.ReversalIndexId).EntriesOC.Add);

        void Write(FwReversalEntry entry, Action<IReversalIndexEntry> addToOwner)
        {
            var lcm = Create<IReversalIndexEntry>(entry.Id);
            addToOwner(lcm);
            Set(lcm.ReversalForm, entry.Form);
            lcm.PartOfSpeechRA = GetOrNull<IPartOfSpeech>(entry.PartOfSpeechId);
            Refer(lcm.SensesRS, entry.SenseIds);
            foreach (var subentry in subentries[entry.Id]) Write(subentry, lcm.SubentriesOS.Add);
        }
    }

    private void WriteLists(Details details)
    {
        foreach (var list in details.Lists)
        {
            var lcm = list.TypedKind is { } typedKind ? target.GetLcmPossibilityList(typedKind)
                : list.Kind is { } kind ? target.GetLcmPossibilityList(kind)
                : Get<ICmPossibilityList>(list.Id);
            if (lcm is null) throw new NotSupportedException($"The template project has no {list.TypedKind}{list.Kind} list");
            Set(lcm.Name, list.Name);
            Set(lcm.Abbreviation, list.Abbreviation);
            Set(lcm.Description, list.Description);
            lcm.IsSorted = list.IsSorted;
            lcm.IsClosed = list.IsClosed;
            lcm.IsVernacular = list.IsVernacular;
            lcm.PreventDuplicates = list.PreventDuplicates;
            lcm.PreventNodeChoices = list.PreventNodeChoices;
            lcm.UseExtendedFields = list.UseExtendedFields;
            lcm.PreventChoiceAboveLevel = list.PreventChoiceAboveLevel;
            lcm.Depth = list.Depth;
            lcm.DisplayOption = list.DisplayOption;
            lcm.ItemClsid = list.ItemClass;
            lcm.WsSelector = list.WritingSystemSelector;
            lcm.WritingSystem = list.WritingSystem;
            lcm.HelpFile = list.HelpFile;
            lcm.ListVersion = list.ListVersion;
        }
        foreach (var item in details.Items) WriteItem(item);
    }

    private void WriteItem(FwPossibilityDetails details)
    {
        var item = Get<ICmPossibility>(details.Id);
        if (item is not (ICmSemanticDomain or IMoMorphType)) Set(item.Description, details.Description);
        if (details.Discussion is { } discussion) Write(discussion, text => item.DiscussionOA = text);
        item.HelpId = details.HelpId;
        item.SortSpec = details.SortSpec;
        item.ForeColor = details.ForeColor;
        item.BackColor = details.BackColor;
        item.UnderColor = details.UnderColor;
        item.UnderStyle = details.UnderStyle;
        item.Hidden = details.IsHidden;
        item.IsProtected = details.IsProtected;
        if (item is not ICmSemanticDomain domain) return;
        foreach (var question in details.Questions)
        {
            var lcm = Create<ICmDomainQ>(question.Id);
            domain.QuestionsOS.Add(lcm);
            Set(lcm.Question, question.Question);
            Set(lcm.ExampleWords, question.ExampleWords);
            Set(lcm.ExampleSentences, question.ExampleSentences);
        }
    }

    private void WriteMedia(Details details)
    {
        foreach (var folder in details.Folders)
        {
            var lcm = Create<ICmFolder>(folder.Id);
            target.Cache.LangProject.PicturesOC.Add(lcm);
            Set(lcm.Name, folder.Name);
            Set(lcm.Description, folder.Description);
        }
        // Once all of them are there: adding one to another folder moves it.
        foreach (var folder in details.Folders)
        {
            if (folder.ParentId is { } parentId) Get<ICmFolder>(parentId).SubFoldersOC.Add(Get<ICmFolder>(folder.Id));
        }
        foreach (var file in details.Files)
        {
            var lcm = Create<ICmFile>(file.Id);
            Get<ICmFolder>(file.FolderId).FilesOC.Add(lcm);
            Set(lcm.Name, file.Name);
            Set(lcm.Description, file.Description);
            Set(lcm.Copyright, file.Copyright);
            if (file.Path is { } path) lcm.InternalPath = path;
            lcm.OriginalPath = file.OriginalPath;
        }
    }

    /// <summary>Deletes the template's folder with the files the sync helpers made in it, once no picture uses them.</summary>
    private void DeleteOtherMedia(Details details)
    {
        var wanted = details.Folders.Select(folder => folder.Id).ToHashSet();
        foreach (var folder in target.Cache.LangProject.PicturesOC.Where(folder => !wanted.Contains(folder.Guid)).ToList()) folder.Delete();
    }

    private void WriteLexicon(FwLexicon lexicon)
    {
        var lexDb = target.Cache.LangProject.LexDbOA;
        Set(lexDb.Name, lexicon.Name);
        Set(lexDb.Description, lexicon.Description);
        if (lexicon.Introduction is { } introduction) Write(introduction, text => lexDb.IntroductionOA = text);
        lexDb.IsHeadwordCitationForm = lexicon.IsHeadwordCitationForm;
        lexDb.IsBodyInSeparateSubentry = lexicon.IsBodyInSeparateSubentry;
        foreach (var resource in lexicon.Resources)
        {
            var lcm = Create<ICmResource>(resource.Id);
            lexDb.ResourcesOC.Add(lcm);
            lcm.Name = resource.Name;
            lcm.Version = resource.Version;
        }
    }

    private void Write(FwText text, Action<IStText> setOwner)
    {
        var lcm = Create<IStText>(text.Id);
        setOwner(lcm);
        lcm.RightToLeft = text.RightToLeft;
        foreach (var paragraph in text.Paragraphs)
        {
            var lcmParagraph = Create<IStTxtPara>(paragraph.Id);
            lcm.ParagraphsOS.Add(lcmParagraph);
            if (paragraph.Contents is { } contents) lcmParagraph.Contents = ToTsString(contents);
            // liblcm splits the text into sentences when it's set; the source has only the ones someone opened it for.
            lcmParagraph.SegmentsOS.Clear();
            foreach (var segment in paragraph.Segments)
                Services.GetInstance<ISegmentFactory>().Create(lcmParagraph, segment.BeginOffset, target.Cache, segment.Id);
            if (paragraph.Style is { } style) lcmParagraph.StyleRules = ToTextProps(style);
        }
    }

    private ITsTextProps ToTextProps(RichSpan style)
    {
        var withWritingSystem = TsStringUtils.MakePropsBldr();
        RichTextMapping.WriteToTextProps(style, withWritingSystem, ws => target.GetWritingSystemHandle(ws == default ? "en" : ws));
        if (style.Ws != default) return withWritingSystem.GetTextProps();
        // Unlike a run of text, a paragraph normally has no writing system. The builder can't remove one.
        var props = withWritingSystem.GetTextProps();
        var builder = TsStringUtils.MakePropsBldr();
        for (var i = 0; i < props.IntPropCount; i++)
        {
            var value = props.GetIntProp(i, out var type, out var variation);
            if (type != (int)FwTextPropType.ktptWs) builder.SetIntPropValues(type, variation, value);
        }
        for (var i = 0; i < props.StrPropCount; i++)
        {
            var value = props.GetStrProp(i, out var type);
            builder.SetStrPropValue(type, value);
        }
        return builder.GetTextProps();
    }
}
