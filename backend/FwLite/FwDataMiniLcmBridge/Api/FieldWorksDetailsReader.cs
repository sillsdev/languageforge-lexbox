using MiniLcm.Models;
using MiniLcm.Models.FieldWorks;
using SIL.LCModel;
using SIL.LCModel.Core.KernelInterfaces;

namespace FwDataMiniLcmBridge.Api;

/// <summary>
/// Reads the FLEx data that no entry refers to by value: list settings, morphology, features, reversal indexes and files.
/// </summary>
internal sealed class FieldWorksDetailsReader(FwDataMiniLcmApi api)
{
    private ILangProject LangProject => api.Cache.LangProject;
    private ILexDb LexDb => LangProject.LexDbOA;

    public IEnumerable<FwPossibilityList> PossibilityLists() => Lists().Select(l => new FwPossibilityList
    {
        Id = l.List.Guid,
        Kind = l.Kind,
        TypedKind = l.TypedKind,
        Name = Text(l.List.Name),
        Abbreviation = Text(l.List.Abbreviation),
        Description = Rich(l.List.Description),
        IsSorted = l.List.IsSorted,
        IsClosed = l.List.IsClosed,
        IsVernacular = l.List.IsVernacular,
        PreventDuplicates = l.List.PreventDuplicates,
        PreventNodeChoices = l.List.PreventNodeChoices,
        UseExtendedFields = l.List.UseExtendedFields,
        PreventChoiceAboveLevel = l.List.PreventChoiceAboveLevel,
        Depth = l.List.Depth,
        DisplayOption = l.List.DisplayOption,
        ItemClass = l.List.ItemClsid,
        WritingSystemSelector = l.List.WsSelector,
        WritingSystem = l.List.WritingSystem,
        HelpFile = l.List.HelpFile,
        ListVersion = l.List.ListVersion,
    });

    public IEnumerable<FwPossibilityDetails> PossibilityDetails() => Lists()
        .SelectMany(l => l.List.PossibilitiesOS.Flatten())
        .Select(item => new FwPossibilityDetails
        {
            Id = item.Guid,
            Description = item is ICmSemanticDomain or IMoMorphType ? new() : Rich(item.Description),
            Discussion = Read(item.DiscussionOA),
            HelpId = item.HelpId,
            SortSpec = item.SortSpec,
            ForeColor = item.ForeColor,
            BackColor = item.BackColor,
            UnderColor = item.UnderColor,
            UnderStyle = item.UnderStyle,
            IsHidden = item.Hidden,
            IsProtected = item.IsProtected,
            Questions = item is not ICmSemanticDomain domain ? [] : [.. domain.QuestionsOS.Select(question => new FwDomainQuestion
            {
                Id = question.Guid,
                Question = Text(question.Question),
                ExampleWords = Text(question.ExampleWords),
                ExampleSentences = Rich(question.ExampleSentences),
            })],
        });

    private IEnumerable<(ICmPossibilityList List, FwPossibilityListKind? Kind, FwTypedListKind? TypedKind)> Lists()
    {
        var typed = Enum.GetValues<FwTypedListKind>()
            .Select(kind => (List: api.GetLcmPossibilityList(kind), Kind: default(FwPossibilityListKind?), TypedKind: (FwTypedListKind?)kind));
        var plain = Enum.GetValues<FwPossibilityListKind>()
            .Select(kind => (List: api.GetLcmPossibilityList(kind), Kind: (FwPossibilityListKind?)kind, TypedKind: default(FwTypedListKind?)));
        var other = LexDb.ReversalIndexesOC.Select(index => index.PartsOfSpeechOA)
            .Concat(api.CustomFieldLists())
            .Select(list => (List: (ICmPossibilityList?)list, Kind: default(FwPossibilityListKind?), TypedKind: default(FwTypedListKind?)));
        // A custom field can pick from one of FLEx's own lists.
        return typed.Concat(plain).Concat(other).Where(l => l.List is not null).DistinctBy(l => l.List!.Guid).Select(l => (l.List!, l.Kind, l.TypedKind));
    }

    public IEnumerable<FwPartOfSpeechMorphology> PartOfSpeechMorphology() => api.Cache.ServiceLocator.GetInstance<IPartOfSpeechRepository>().AllInstances().Select(pos => new FwPartOfSpeechMorphology
    {
        Id = pos.Guid,
        CatalogSourceId = pos.CatalogSourceId,
        AffixTemplates = [.. pos.AffixTemplatesOS.Select(template => new FwAffixTemplate
        {
            Id = template.Guid,
            Name = Text(template.Name),
            Description = Rich(template.Description),
            SlotIds = Ids(template.SlotsRS),
            PrefixSlotIds = Ids(template.PrefixSlotsRS),
            SuffixSlotIds = Ids(template.SuffixSlotsRS),
            ProcliticSlotIds = Ids(template.ProcliticSlotsRS),
            EncliticSlotIds = Ids(template.EncliticSlotsRS),
            Region = Read(template.RegionOA),
            IsFinal = template.Final,
            IsDisabled = template.Disabled,
        })],
        AffixSlots = [.. pos.AffixSlotsOC.OrderBy(slot => slot.Guid).Select(slot => new FwAffixSlotDetails
        {
            Id = slot.Guid,
            Description = Rich(slot.Description),
            IsOptional = slot.Optional,
        })],
        InflectionClasses = [.. pos.InflectionClassesOC.OrderBy(c => c.Guid).Select(Read)],
        DefaultInflectionClassId = pos.DefaultInflectionClassRA?.Guid,
        StemNames = [.. pos.StemNamesOC.OrderBy(s => s.Guid).Select(Read)],
        InflectableFeatureIds = Ids(pos.InflectableFeatsRC),
        BearableFeatureIds = Ids(pos.BearableFeaturesRC),
        DefaultFeatures = Read(pos.DefaultFeaturesOA),
        InherentFeatures = Read(pos.InherFeatValOA),
        ReferenceForms = ReadAll(pos.ReferenceFormsOC),
    });

    private FwInflectionClass Read(IMoInflClass inflectionClass) => new()
    {
        Id = inflectionClass.Guid,
        Name = Text(inflectionClass.Name),
        Abbreviation = Text(inflectionClass.Abbreviation),
        Description = Rich(inflectionClass.Description),
        Subclasses = [.. inflectionClass.SubclassesOC.OrderBy(c => c.Guid).Select(Read)],
        StemNames = [.. inflectionClass.StemNamesOC.OrderBy(s => s.Guid).Select(Read)],
        ReferenceForms = ReadAll(inflectionClass.ReferenceFormsOC),
    };

    private FwStemName Read(IMoStemName stemName) => new()
    {
        Id = stemName.Guid,
        Name = Text(stemName.Name),
        Abbreviation = Text(stemName.Abbreviation),
        Description = Rich(stemName.Description),
        Regions = ReadAll(stemName.RegionsOC),
    };

    public IEnumerable<FwFeature> Features() => (LangProject.MsFeatureSystemOA?.FeaturesOC ?? Enumerable.Empty<IFsFeatDefn>()).Select(feature => new FwFeature
    {
        Id = feature.Guid,
        Kind = feature switch
        {
            IFsClosedFeature => FwFeatureKind.Closed,
            IFsComplexFeature => FwFeatureKind.Complex,
            IFsOpenFeature => FwFeatureKind.Open,
            _ => throw new NotSupportedException($"feature type {feature.ClassName} not supported"),
        },
        Name = Text(feature.Name),
        Abbreviation = Text(feature.Abbreviation),
        Description = Rich(feature.Description),
        GlossAbbreviation = Text(feature.GlossAbbreviation),
        RightGlossSeparator = Text(feature.RightGlossSep),
        ShowInGloss = feature.ShowInGloss,
        DisplayToRightOfValues = feature.DisplayToRightOfValues,
        CatalogSourceId = feature.CatalogSourceId,
        Default = feature.DefaultOA is { } value ? Read(value) : null,
        Symbols = feature is not IFsClosedFeature closed ? [] : [.. closed.ValuesOC.OrderBy(symbol => symbol.Guid).Select(symbol => new FwFeatureSymbol
        {
            Id = symbol.Guid,
            Name = Text(symbol.Name),
            Abbreviation = Text(symbol.Abbreviation),
            Description = Rich(symbol.Description),
            GlossAbbreviation = Text(symbol.GlossAbbreviation),
            RightGlossSeparator = Text(symbol.RightGlossSep),
            ShowInGloss = symbol.ShowInGloss,
            CatalogSourceId = symbol.CatalogSourceId,
        })],
        TypeId = (feature as IFsComplexFeature)?.TypeRA?.Guid,
        WritingSystem = (feature as IFsOpenFeature)?.WritingSystem,
        WritingSystemSelector = (feature as IFsOpenFeature)?.WsSelector ?? 0,
    });

    public IEnumerable<FwFeatureType> FeatureTypes() => (LangProject.MsFeatureSystemOA?.TypesOC ?? Enumerable.Empty<IFsFeatStrucType>()).Select(type => new FwFeatureType
    {
        Id = type.Guid,
        Name = Text(type.Name),
        Abbreviation = Text(type.Abbreviation),
        Description = Rich(type.Description),
        CatalogSourceId = type.CatalogSourceId,
        FeatureIds = Ids(type.FeaturesRS),
    });

    public FwFeatureStructure? Read(IFsFeatStruc? structure) => structure is null ? null : new()
    {
        Id = structure.Guid,
        TypeId = structure.TypeRA?.Guid,
        Values = [.. structure.FeatureSpecsOC.OrderBy(value => value.Guid).Select(Read)],
        Alternatives = [.. structure.FeatureDisjunctionsOC.OrderBy(a => a.Guid).Select(Read)],
    };

    private List<FwFeatureStructure> ReadAll(IEnumerable<IFsFeatStruc> structures) => [.. structures.OrderBy(s => s.Guid).Select(s => Read(s)!)];

    private FwFeatureAlternatives Read(IFsFeatStrucDisj alternatives) => new()
    {
        Id = alternatives.Guid,
        Structures = ReadAll(alternatives.ContentsOC),
    };

    private FwFeatureValue Read(IFsFeatureSpecification value)
    {
        var result = new FwFeatureValue
        {
            Id = value.Guid,
            Kind = value switch
            {
                IFsClosedValue => FwFeatureValueKind.Closed,
                IFsComplexValue => FwFeatureValueKind.Complex,
                IFsOpenValue => FwFeatureValueKind.Open,
                IFsNegatedValue => FwFeatureValueKind.Negated,
                IFsDisjunctiveValue => FwFeatureValueKind.AnyOf,
                IFsSharedValue => FwFeatureValueKind.Shared,
                _ => throw new NotSupportedException($"feature value type {value.ClassName} not supported"),
            },
            FeatureId = value.FeatureRA?.Guid,
            RefNumber = value.RefNumber,
            ValueState = value.ValueState,
        };
        return value switch
        {
            IFsClosedValue { ValueRA: { } symbol } => result with { SymbolIds = [symbol.Guid] },
            IFsNegatedValue { ValueRA: { } symbol } => result with { SymbolIds = [symbol.Guid] },
            IFsDisjunctiveValue any => result with { SymbolIds = Ids(any.ValueRC) },
            IFsComplexValue { ValueOA: IFsFeatStruc structure } => result with { Structure = Read(structure) },
            IFsComplexValue { ValueOA: IFsFeatStrucDisj alternatives } => result with { Alternatives = Read(alternatives) },
            IFsOpenValue open => result with { Text = Text(open.Value) },
            IFsSharedValue shared => result with { SharedValueId = shared.ValueRA?.Guid },
            _ => result,
        };
    }

    public IEnumerable<FwEnvironment> Environments() => (LangProject.PhonologicalDataOA?.EnvironmentsOS ?? Enumerable.Empty<IPhEnvironment>()).Select(environment => new FwEnvironment
    {
        Id = environment.Guid,
        Name = Text(environment.Name),
        Description = Rich(environment.Description),
        Representation = api.ToRichString(environment.StringRepresentation),
    });

    public IEnumerable<FwReversalIndex> ReversalIndexes() => LexDb.ReversalIndexesOC.OrderBy(index => index.Guid).Select(index => new FwReversalIndex
    {
        Id = index.Guid,
        Name = Text(index.Name),
        Description = Rich(index.Description),
        WritingSystem = index.WritingSystem,
        PartsOfSpeechListId = index.PartsOfSpeechOA?.Guid,
    });

    public IEnumerable<FwReversalEntry> ReversalEntries()
    {
        return LexDb.ReversalIndexesOC.SelectMany(index => index.EntriesOC.SelectMany(entry => Read(entry, index, null, 0)));

        IEnumerable<FwReversalEntry> Read(IReversalIndexEntry entry, IReversalIndex index, Guid? parentId, int place) =>
        [
            new FwReversalEntry
            {
                Id = entry.Guid,
                ReversalIndexId = index.Guid,
                ParentId = parentId,
                Index = place,
                Form = Text(entry.ReversalForm),
                PartOfSpeechId = entry.PartOfSpeechRA?.Guid,
                SenseIds = Ids(entry.SensesRS),
            },
            .. entry.SubentriesOS.SelectMany((subentry, i) => Read(subentry, index, entry.Guid, i)),
        ];
    }

    public IEnumerable<FwMediaFolder> MediaFolders() => Folders().Select(folder => new FwMediaFolder
    {
        Id = folder.Guid,
        ParentId = (folder.Owner as ICmFolder)?.Guid,
        Name = Text(folder.Name),
        Description = Rich(folder.Description),
    });

    public IEnumerable<FwMediaFile> MediaFiles() => Folders().SelectMany(folder => folder.FilesOC.Select(file => new FwMediaFile
    {
        Id = file.Guid,
        FolderId = folder.Guid,
        Name = Text(file.Name),
        Description = Rich(file.Description),
        Copyright = Rich(file.Copyright),
        Path = file.InternalPath,
        OriginalPath = file.OriginalPath,
    }));

    private IEnumerable<ICmFolder> Folders()
    {
        return LangProject.PicturesOC.SelectMany(WithSubfolders);

        static IEnumerable<ICmFolder> WithSubfolders(ICmFolder folder) => [folder, .. folder.SubFoldersOC.SelectMany(WithSubfolders)];
    }

    public FwLexicon Lexicon() => new()
    {
        Id = LexDb.Guid,
        Name = Text(LexDb.Name),
        Description = Rich(LexDb.Description),
        Introduction = Read(LexDb.IntroductionOA),
        IsHeadwordCitationForm = LexDb.IsHeadwordCitationForm,
        IsBodyInSeparateSubentry = LexDb.IsBodyInSeparateSubentry,
        Resources = [.. LexDb.ResourcesOC.OrderBy(resource => resource.Guid).Select(resource => new FwResource
        {
            Id = resource.Guid,
            Name = resource.Name,
            Version = resource.Version,
        })],
    };

    private FwText? Read(IStText? text) => text is null ? null : new()
    {
        Id = text.Guid,
        RightToLeft = text.RightToLeft,
        Paragraphs = [.. text.ParagraphsOS.Select(paragraph => new FwParagraph
        {
            Id = paragraph.Guid,
            Contents = api.ToRichString((paragraph as IStTxtPara)?.Contents),
            Style = ReadStyle(paragraph.StyleRules),
            Segments = [.. ((paragraph as IStTxtPara)?.SegmentsOS ?? Enumerable.Empty<ISegment>())
                .Select(segment => new FwSegment { Id = segment.Guid, BeginOffset = segment.BeginOffset })],
        })],
    };

    private RichSpan? ReadStyle(ITsTextProps? style)
    {
        if (style is null or { IntPropCount: 0, StrPropCount: 0 }) return null;
        var span = new RichSpan { Text = "" };
        RichTextMapping.WriteToSpan(span, style, handle => handle is { } ws ? api.GetWritingSystemId(ws) : default(WritingSystemId?));
        return span;
    }

    private static List<Guid> Ids<T>(IEnumerable<T> objects) where T : class, ICmObject =>
        // A collection has no order, and an order that changes would look like an edit.
        objects is ILcmReferenceSequence<T> ? [.. objects.Select(o => o.Guid)] : [.. objects.Select(o => o.Guid).Order()];

    private MultiString Text(ITsMultiString text) => api.FromLcmMultiString(text);
    private RichMultiString Rich(ITsMultiString text) => api.FromLcmRichMultiString(text);
}
