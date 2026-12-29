using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using FwDataMiniLcmBridge.Api.UpdateProxy;
using FwDataMiniLcmBridge.Collation;
using FwDataMiniLcmBridge.DictionaryConfigurations;
using FwDataMiniLcmBridge.LcmUtils;
using FwDataMiniLcmBridge.Media;
using Gridify;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MiniLcm;
using MiniLcm.Exceptions;
using MiniLcm.Filtering;
using MiniLcm.Media;
using MiniLcm.Models;
using MiniLcm.Models.FieldWorks;
using MiniLcm.SyncHelpers;
using MiniLcm.Validators;
using SIL.LCModel;
using SIL.LCModel.Core.KernelInterfaces;
using SIL.LCModel.Core.Text;
using SIL.LCModel.Core.WritingSystems;
using SIL.LCModel.DomainServices;
using SIL.LCModel.Infrastructure;
using SIL.WritingSystems;
using CollectionExtensions = SIL.Extensions.CollectionExtensions;

namespace FwDataMiniLcmBridge.Api;

public class FwDataMiniLcmApi(
    Lazy<LcmCache> cacheLazy,
    bool onCloseSave,
    ILogger<FwDataMiniLcmApi> logger,
    FwDataProject project,
    IMediaAdapter mediaAdapter,
    IOptions<FwDataBridgeConfig> config,
    Action? onDispose = null) : IMiniLcmApi, IMiniLcmSaveApi, IFieldWorksReadApi
{
    private Action? _onDispose = onDispose;
    private FwDataBridgeConfig Config => config.Value;
    public const string AudioVisualFolder = "AudioVisual";
    public const string PicturesFolder = "Pictures";
    public LcmCache Cache
    {
        get
        {
            var cache = cacheLazy.Value;
            // Guard against use-after-dispose (e.g. "Open in FieldWorks" closed the cache mid-request).
            if (cache.IsDisposed)
                throw new ObjectDisposedException(nameof(LcmCache),
                    $"FwData project '{Project.FileName}' was closed during this request (likely opened in FieldWorks or evicted from cache).");
            return cache;
        }
    }
    public FwDataProject Project { get; } = project;
    public Guid ProjectId => Cache.LangProject.Guid;

    /// <summary>
    /// Whether objects MiniLcm has no id for get one made from the entry's id. For a project that liblcm opens on more than
    /// one device (LcmStore): each device makes the objects for a change from FW Lite, and they have to be the same ones.
    /// There, a new part of speech also doesn't change the other senses with the same grammatical info.
    /// </summary>
    internal bool PredictableIds { get; init; }

    private IWritingSystemContainer WritingSystemContainer => Cache.ServiceLocator.WritingSystems;
    internal ILexEntryRepository EntriesRepository => Cache.ServiceLocator.GetInstance<ILexEntryRepository>();
    internal ILexSenseRepository SenseRepository => Cache.ServiceLocator.GetInstance<ILexSenseRepository>();
    private ILexExampleSentenceRepository ExampleSentenceRepository => Cache.ServiceLocator.GetInstance<ILexExampleSentenceRepository>();
    private ICmPictureRepository PictureRepository => Cache.ServiceLocator.GetInstance<ICmPictureRepository>();
    private ILexEntryFactory LexEntryFactory => Cache.ServiceLocator.GetInstance<ILexEntryFactory>();
    private ILexSenseFactory LexSenseFactory => Cache.ServiceLocator.GetInstance<ILexSenseFactory>();
    private ILexExampleSentenceFactory LexExampleSentenceFactory => Cache.ServiceLocator.GetInstance<ILexExampleSentenceFactory>();
    private ICmPictureFactory LcmPictureFactory => Cache.ServiceLocator.GetInstance<ICmPictureFactory>();
    private IMoMorphTypeRepository MorphTypeRepository => Cache.ServiceLocator.GetInstance<IMoMorphTypeRepository>();
    private IPartOfSpeechRepository PartOfSpeechRepository => Cache.ServiceLocator.GetInstance<IPartOfSpeechRepository>();
    private ILexEntryTypeRepository LexEntryTypeRepository => Cache.ServiceLocator.GetInstance<ILexEntryTypeRepository>();
    private ICmSemanticDomainRepository SemanticDomainRepository => Cache.ServiceLocator.GetInstance<ICmSemanticDomainRepository>();
    private ICmTranslationFactory CmTranslationFactory => Cache.ServiceLocator.GetInstance<ICmTranslationFactory>();
    private ICmPossibilityRepository CmPossibilityRepository => Cache.ServiceLocator.GetInstance<ICmPossibilityRepository>();
    private ICmPossibilityList ComplexFormTypes => Cache.LangProject.LexDbOA.ComplexEntryTypesOA;
    internal IEnumerable<ILexEntryType> ComplexFormTypesFlattened => ComplexFormTypes.PossibilitiesOS.Cast<ILexEntryType>().Flatten();

    private ICmPossibilityList VariantTypes => Cache.LangProject.LexDbOA.VariantEntryTypesOA;
    private ICmPossibilityList Publications => Cache.LangProject.LexDbOA.PublicationTypesOA;

    public void Dispose()
    {
        try
        {
            if (onCloseSave && cacheLazy.IsValueCreated)
            {
                Save();
            }
        }
        finally
        {
            Interlocked.Exchange(ref _onDispose, null)?.Invoke();
        }
    }

    public void Save()
    {
        if (cacheLazy.Value.IsDisposed) return;
        logger.LogInformation("Saving FW data file {Name}", Cache.ProjectId.Name);
        Cache.ActionHandlerAccessor.Commit();
    }

    public int EntryCount => EntriesRepository.Count;

    internal WritingSystemId GetWritingSystemId(int ws)
    {
        return Cache.GetWritingSystemId(ws);
    }

    internal int GetWritingSystemHandle(WritingSystemId ws, WritingSystemType? type = null)
    {
        return Cache.GetWritingSystemHandle(ws, type);
    }

    public IAsyncEnumerable<DictionaryConfiguration> GetDictionaryConfigurations()
    {
        return DictionaryConfigurationStore.ReadAll(Cache.ProjectId.ProjectFolder).ToAsyncEnumerable();
    }

    public Task<DictionaryConfiguration?> GetDictionaryConfiguration(string id)
    {
        return Task.FromResult(DictionaryConfigurationStore.Read(Cache.ProjectId.ProjectFolder, id));
    }

    public Task<WritingSystems> GetWritingSystems()
    {
        var writingSystems = new WritingSystems
        {
            Vernacular = WritingSystemContainer.CurrentVernacularWritingSystems.Select((definition, index) =>
                FromLcmWritingSystem(definition, WritingSystemType.Vernacular, index)).ToArray(),
            Analysis = WritingSystemContainer.CurrentAnalysisWritingSystems.Select((definition, index) =>
                FromLcmWritingSystem(definition, WritingSystemType.Analysis, index)).ToArray(),
        };
        // Not used and not implemented in CRDT (also not done in GetWritingSystem())
        // CompleteExemplars(writingSystems);
        return Task.FromResult(writingSystems);
    }

    public Task<FwWritingSystems?> GetFwWritingSystems()
    {
        return Task.FromResult<FwWritingSystems?>(new FwWritingSystems
        {
            AllVernacular = Read(WritingSystemContainer.VernacularWritingSystems, WritingSystemType.Vernacular),
            AllAnalysis = Read(WritingSystemContainer.AnalysisWritingSystems, WritingSystemType.Analysis),
            CurrentPronunciation = Read(WritingSystemContainer.CurrentPronunciationWritingSystems, WritingSystemType.Vernacular),
        });

        WritingSystem[] Read(IEnumerable<CoreWritingSystemDefinition?> list, WritingSystemType type) =>
            [.. list.OfType<CoreWritingSystemDefinition>().Select((definition, index) => FromLcmWritingSystem(definition, type, index))];
    }

    private WritingSystem FromLcmWritingSystem(CoreWritingSystemDefinition ws, WritingSystemType type, int index = default)
    {
        var (icuCollationRules, systemCollationLocale) = WritingSystemCollationExtractor.Extract(ws);
        return new FwWritingSystem
        {
            Id = Guid.Empty,
            // todo: Order probably shouldn't be relied on in fwdata, because it's implicit,
            // so it probably shouldn't be used or set at all
            Order = index,
            Type = type,
            //todo determine current and create a property for that.
            WsId = ws.Id,
            Name = ws.LanguageName,
            Abbreviation = ws.Abbreviation,
            Font = ws.DefaultFontName,
            Exemplars = ws.CharacterSets.FirstOrDefault(s => s.Type == "index")?.Characters.ToArray() ?? [],
            IcuCollationRules = icuCollationRules,
            SystemCollationLocale = systemCollationLocale,
            RightToLeft = ws.RightToLeftScript,
        };
    }

    public Task<WritingSystem?> GetWritingSystem(WritingSystemId id, WritingSystemType type)
    {
        var lcmWs = Cache.TryGetCoreWritingSystem(id, type);
        if (lcmWs is null) return Task.FromResult<WritingSystem?>(null);
        var ws = FromLcmWritingSystem(lcmWs, type);
        return Task.FromResult<WritingSystem?>(ws);
    }

    internal void CompleteExemplars(WritingSystems writingSystems)
    {
        var wsExemplars = writingSystems.Vernacular.Concat(writingSystems.Analysis)
            .DistinctBy(ws => ws.WsId)
            .ToDictionary(ws => ws, ws => ws.Exemplars.Select(s => s[0]).ToHashSet());
        var wsExemplarsByHandle = wsExemplars.ToFrozenDictionary(kv => GetWritingSystemHandle(kv.Key.WsId), kv => kv.Value);

        foreach (var entry in EntriesRepository.AllInstances())
        {
            if (entry.CitationForm is not null)
                LcmHelpers.ContributeExemplars(entry.CitationForm, wsExemplarsByHandle);
            if (entry.LexemeFormOA is { Form: not null })
                LcmHelpers.ContributeExemplars(entry.LexemeFormOA.Form, wsExemplarsByHandle);
        }

        foreach (var ws in wsExemplars.Keys)
        {
            ws.Exemplars = [.. wsExemplars[ws].Order().Select(s => s.ToString())];
        }
    }

    public async Task<WritingSystem> CreateWritingSystem(WritingSystem writingSystem, BetweenPosition<WritingSystemId?>? between = null)
    {
        var type = writingSystem.Type;
        var exitingWs = type == WritingSystemType.Analysis ? Cache.ServiceLocator.WritingSystems.AnalysisWritingSystems : Cache.ServiceLocator.WritingSystems.VernacularWritingSystems;
        if (exitingWs.Any(ws => ws.Id == writingSystem.WsId))
        {
            throw new DuplicateObjectException($"Writing system '{writingSystem.WsId.Code}' already exists");
        }
        CoreWritingSystemDefinition? ws = null;
        await Cache.DoUsingNewOrCurrentUOW("Create Writing System",
            "Remove writing system",
            async () =>
            {
                Cache.ServiceLocator.WritingSystemManager.GetOrSet(writingSystem.WsId.Code, out ws);
                ws.Abbreviation = writingSystem.Abbreviation;
                // writingSystem.Font is intentionally not applied: we want to default to liblcm's per-language default.
                // If FwLite ever lets users pick fonts, revisit this and UpdateWritingSystemProxy.Font (which already applies changes)
                switch (type)
                {
                    case WritingSystemType.Analysis:
                        Cache.ServiceLocator.WritingSystems.AddToCurrentAnalysisWritingSystems(ws);
                        break;
                    case WritingSystemType.Vernacular:
                        Cache.ServiceLocator.WritingSystems.AddToCurrentVernacularWritingSystems(ws);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(type), type, null);
                }

                if (between is not null && (between.Previous is not null || between.Next is not null))
                    await MoveWritingSystem(writingSystem.WsId, type, between);
            });
        if (ws is null) throw new InvalidOperationException("Writing system not found");
        var index = type switch
        {
            WritingSystemType.Analysis => WritingSystemContainer.CurrentAnalysisWritingSystems.Count,
            WritingSystemType.Vernacular => WritingSystemContainer.CurrentVernacularWritingSystems.Count,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
        } - 1;
        return FromLcmWritingSystem(ws, type, index);
    }

    public async Task<WritingSystem> UpdateWritingSystem(WritingSystemId id, WritingSystemType type, UpdateObjectInput<WritingSystem> update)
    {
        if (!Cache.ServiceLocator.WritingSystemManager.TryGet(id.Code, out var lcmWritingSystem))
        {
            throw new InvalidOperationException($"Writing system '{id.Code}' not found");
        }
        await Cache.DoUsingNewOrCurrentUOW("Update WritingSystem",
            "Revert WritingSystem",
            () =>
            {
                var updateProxy = new UpdateWritingSystemProxy(lcmWritingSystem)
                {
                    Id = Guid.Empty,
                    Type = type,
                };
                update.Apply(updateProxy);
                return ValueTask.CompletedTask;
            });
        return await GetWritingSystem(id, type) ?? throw new NullReferenceException($"unable to find writing system with id {id}");
    }

    public async Task<WritingSystem> UpdateWritingSystem(WritingSystem before,
        WritingSystem after,
        IMiniLcmApi? api)
    {
        await Cache.DoUsingNewOrCurrentUOW("Update WritingSystem",
            "Revert WritingSystem",
            async () =>
            {
                await WritingSystemSync.Sync(before, after, api ?? this);
            });
        return await GetWritingSystem(after.WsId, after.Type) ?? throw new NullReferenceException($"unable to find {after.Type} writing system with id {after.WsId}");
    }

    public async Task MoveWritingSystem(WritingSystemId id, WritingSystemType type, BetweenPosition<WritingSystemId?> between)
    {
        var wsToUpdate = GetNonDefaultLexWritingSystem(id, type);
        if (wsToUpdate is null) throw new NullReferenceException($"unable to find writing system with id {id}");
        var previousWs = between.Previous is null ? null : GetNonDefaultLexWritingSystem(between.Previous.Value, type);
        var nextWs = between.Next is null ? null : GetNonDefaultLexWritingSystem(between.Next.Value, type);
        if (nextWs is null && previousWs is null) throw new NullReferenceException($"unable to find writing system with id {between.Previous} or {between.Next}");
        await Cache.DoUsingNewOrCurrentUOW("Move WritingSystem",
            "Revert Move WritingSystem",
            () =>
            {
                var exitingWs = type == WritingSystemType.Analysis
                    ? WritingSystemContainer.AnalysisWritingSystems
                    : WritingSystemContainer.VernacularWritingSystems;
                var currentExistingWs = type == WritingSystemType.Analysis
                    ? WritingSystemContainer.CurrentAnalysisWritingSystems
                    : WritingSystemContainer.CurrentVernacularWritingSystems;
                MoveWs(wsToUpdate, previousWs, nextWs, exitingWs);
                MoveWs(wsToUpdate, previousWs, nextWs, currentExistingWs);

                void MoveWs(CoreWritingSystemDefinition ws,
                    CoreWritingSystemDefinition? previous,
                    CoreWritingSystemDefinition? next,
                    ICollection<CoreWritingSystemDefinition> list)
                {
                    var index = -1;
                    if (previous is not null)
                    {
                        index = CollectionExtensions.IndexOf(list, previous);
                        if (index >= 0) index++;
                    }

                    if (index < 0 && next is not null)
                    {
                        index = CollectionExtensions.IndexOf(list, next);
                    }

                    if (index < 0)
                        throw new InvalidOperationException("unable to find writing system with id " + between.Previous + " or " + between.Next);

                    LcmHelpers.AddOrMoveInList(list, index, ws);
                }

                return ValueTask.CompletedTask;
            });
    }

    private CoreWritingSystemDefinition? GetNonDefaultLexWritingSystem(WritingSystemId id, WritingSystemType type)
    {
        if (id == default) throw new ArgumentException("Cannot use default writing system ID", nameof(id));
        return Cache.TryGetCoreWritingSystem(id, type);
    }

    public IAsyncEnumerable<PartOfSpeech> GetPartsOfSpeech()
    {
        return Cache.LangProject.AllPartsOfSpeech
            .OrderBy(p => p.Name.BestAnalysisAlternative.Text)
            .ToAsyncEnumerable()
            .Select(FromLcmPartOfSpeech);
    }

    public Task<PartOfSpeech?> GetPartOfSpeech(Guid id)
    {
        return Task.FromResult(
            PartOfSpeechRepository
            .TryGetObject(id, out var partOfSpeech)
            ? FromLcmPartOfSpeech(partOfSpeech) : null);
    }

    public Task<PartOfSpeech> CreatePartOfSpeech(PartOfSpeech partOfSpeech)
    {
        IPartOfSpeech? lcmPartOfSpeech = null;
        if (partOfSpeech.Id == default) partOfSpeech.Id = Guid.NewGuid();
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Create Part of Speech",
            "Remove part of speech",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                lcmPartOfSpeech = Cache.ServiceLocator.GetInstance<IPartOfSpeechFactory>()
                    .Create(partOfSpeech.Id, Cache.LangProject.PartsOfSpeechOA);
                UpdateLcmMultiString(lcmPartOfSpeech.Name, partOfSpeech.Name);
            });
        return Task.FromResult(FromLcmPartOfSpeech(
            lcmPartOfSpeech ?? throw new InvalidOperationException("Part of speech was not created")));
    }

    public Task<PartOfSpeech> UpdatePartOfSpeech(Guid id, UpdateObjectInput<PartOfSpeech> update)
    {
        var lcmPartOfSpeech = PartOfSpeechRepository.GetObject(id);
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Update Part of Speech",
            "Revert Part of Speech",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var updateProxy = new UpdatePartOfSpeechProxy(lcmPartOfSpeech, this);
                update.Apply(updateProxy);
            });
        return Task.FromResult(FromLcmPartOfSpeech(lcmPartOfSpeech));
    }

    public async Task<PartOfSpeech> UpdatePartOfSpeech(PartOfSpeech before, PartOfSpeech after, IMiniLcmApi? api = null)
    {
        await PartOfSpeechSync.Sync(before, after, api ?? this);
        return await GetPartOfSpeech(after.Id) ?? throw new NullReferenceException($"unable to find part of speech with id {after.Id}");
    }

    public Task DeletePartOfSpeech(Guid id)
    {
        if (!PartOfSpeechRepository.TryGetObject(id, out var lcmPartOfSpeech)) return Task.CompletedTask;
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Delete Part of Speech",
            "Revert delete",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                PromoteSubPossibilities(lcmPartOfSpeech);
                lcmPartOfSpeech.Delete();
            });
        return Task.CompletedTask;
    }

    /// <summary>
    /// LCM's Delete() also deletes a possibility's sub-possibilities, but MiniLcm models possibilities as a flat list,
    /// so deleting one must not delete the others. Move them up into the possibility's place, in order.
    /// </summary>
    private static void PromoteSubPossibilities(ICmPossibility possibility)
    {
        var subPossibilities = possibility.SubPossibilitiesOS.ToArray();
        if (subPossibilities.Length == 0) return;
        var siblings = possibility.Owner switch
        {
            ICmPossibility parent => parent.SubPossibilitiesOS,
            ICmPossibilityList list => list.PossibilitiesOS,
            _ => throw new InvalidOperationException($"Unexpected owner of possibility {possibility.Guid}: {possibility.Owner?.ClassName}")
        };
        var index = possibility.IndexInOwner;
        for (var i = 0; i < subPossibilities.Length; i++)
        {
            siblings.Insert(index + 1 + i, subPossibilities[i]);
        }
    }

    public async Task<Publication> CreatePublication(Publication pub)
    {
        if (pub.Id == default) pub.Id = Guid.NewGuid();
        ICmPossibility? lcmPublication = null;
        NonUndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW(Cache.ServiceLocator.ActionHandler, () =>
            {
                lcmPublication = Cache.ServiceLocator.GetInstance<ICmPossibilityFactory>().Create(pub.Id, Cache.LangProject.LexDbOA.PublicationTypesOA);
                UpdateLcmMultiString(lcmPublication.Name, pub.Name);
            }
        );
        return await Task.FromResult(FromLcmPossibility(
            lcmPublication ?? throw new InvalidOperationException("Failed to create publication")));
    }

    private Publication FromLcmPossibility(ICmPossibility lcmPossibility)
    {
        var possibility = new Publication
        {
            Id = lcmPossibility.Guid,
            Name = FromLcmMultiString(lcmPossibility.Name),
            IsMain = lcmPossibility.IsProtected
        };

        return possibility;
    }

    // The Main Dictionary is the publication FieldWorks protects from deletion (IsProtected). LibLCM treats anything
    // other than exactly one protected publication as an error; we mirror that for >1 but tolerate 0 so a project
    // without a Main Dictionary can still create entries (it just won't auto-add one).
    private ICmPossibility? FindMainPublication()
    {
        var protectedPublications = Publications.PossibilitiesOS.Where(pub => pub.IsProtected).ToArray();
        if (protectedPublications.Length > 1)
            throw new InvalidOperationException(
                $"Expected at most one protected (main) publication but found {protectedPublications.Length}.");
        return protectedPublications.FirstOrDefault();
    }

    public Task<Publication> UpdatePublication(Guid id, UpdateObjectInput<Publication> update)
    {
        var lcmPublication = GetLcmPublication(id);
        if (lcmPublication is null) throw new InvalidOperationException("Tried to update a non-existent publication");
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Update publication",
            "Revert publication",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var updateProxy = new UpdatePublicationProxy(lcmPublication, this);
                update.Apply(updateProxy);
            });
        return Task.FromResult(FromLcmPossibility(lcmPublication));
    }

    public async Task<Publication> UpdatePublication(Publication before, Publication after, IMiniLcmApi? api = null)
    {
        await PublicationSync.Sync(before, after, api ?? this);
        return await GetPublication(after.Id) ?? throw new NullReferenceException($"Unable to find publication with id {after.Id}");
    }

    public Task DeletePublication(Guid id)
    {
        var lcmPublication = GetLcmPublication(id);
        if (lcmPublication is null) return Task.CompletedTask;
        NonUndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW(Cache.ServiceLocator.ActionHandler, () =>
            {
                lcmPublication.Delete();
            }
        );
        return Task.CompletedTask;
    }

    internal SemanticDomain FromLcmSemanticDomain(ICmSemanticDomain semanticDomain)
    {
        return new FwSemanticDomain
        {
            Id = semanticDomain.Guid,
            ParentId = ParentPossibilityId(semanticDomain),
            Index = semanticDomain.IndexInOwner,
            Name = FromLcmMultiString(semanticDomain.Name),
            Abbreviation = FromLcmMultiString(semanticDomain.Abbreviation),
            Code = LcmHelpers.GetSemanticDomainCode(semanticDomain),
            Description = FromLcmMultiString(semanticDomain.Description),
            OcmCodes = semanticDomain.OcmCodes,
            LouwNidaCodes = semanticDomain.LouwNidaCodes,
            Predefined = CanonicalGuidsSemanticDomain.CanonicalSemDomGuids.Contains(semanticDomain.Guid),
        };
    }

    public IAsyncEnumerable<SemanticDomain> GetSemanticDomains()
    {
        return
            SemanticDomainRepository
            .AllInstances()
            .OrderBy(LcmHelpers.GetSemanticDomainCode)
            .ToAsyncEnumerable()
            .Select(FromLcmSemanticDomain);
    }

    public Task<SemanticDomain?> GetSemanticDomain(Guid id)
    {
        var semDom = GetLcmSemanticDomain(id);
        return Task.FromResult(semDom is null ? null : FromLcmSemanticDomain(semDom));
    }

    public async Task<SemanticDomain> CreateSemanticDomain(SemanticDomain semanticDomain)
    {
        if (semanticDomain.Id == Guid.Empty) semanticDomain.Id = Guid.NewGuid();
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Create Semantic Domain",
            "Remove semantic domain",
            Cache.ActionHandlerAccessor,
            () =>
            {
                var lcmSemanticDomain = Cache.ServiceLocator.GetInstance<ICmSemanticDomainFactory>()
                    .Create(semanticDomain.Id, Cache.LangProject.SemanticDomainListOA);
                UpdateLcmMultiString(lcmSemanticDomain.Name, semanticDomain.Name);
                UpdateLcmMultiString(lcmSemanticDomain.Abbreviation, semanticDomain.Abbreviation);
                UpdateLcmMultiString(lcmSemanticDomain.Description, semanticDomain.Description);
                lcmSemanticDomain.OcmCodes = semanticDomain.OcmCodes;
                lcmSemanticDomain.LouwNidaCodes = semanticDomain.LouwNidaCodes;
            });
        return await GetSemanticDomain(semanticDomain.Id) ?? throw new InvalidOperationException("Semantic domain was not created");
    }

    public Task<SemanticDomain> UpdateSemanticDomain(Guid id, UpdateObjectInput<SemanticDomain> update)
    {
        var lcmSemanticDomain = SemanticDomainRepository.GetObject(id);
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Update Semantic Domain",
            "Revert Semantic Domain",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var updateProxy = new UpdateSemanticDomainProxy(lcmSemanticDomain, this);
                update.Apply(updateProxy);
            });
        return Task.FromResult(FromLcmSemanticDomain(lcmSemanticDomain));
    }

    public async Task<SemanticDomain> UpdateSemanticDomain(SemanticDomain before, SemanticDomain after, IMiniLcmApi? api = null)
    {
        await SemanticDomainSync.Sync(before, after, api ?? this);
        return await GetSemanticDomain(after.Id) ?? throw new NullReferenceException($"unable to find semantic domain with id {after.Id}");
    }

    public Task DeleteSemanticDomain(Guid id)
    {
        if (!SemanticDomainRepository.TryGetObject(id, out var semanticDomain)) return Task.CompletedTask;
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Delete Semantic Domain",
            "Revert delete",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                semanticDomain.Delete();
            });
        return Task.CompletedTask;
    }

    internal ICmSemanticDomain? GetLcmSemanticDomain(Guid semanticDomainId)
    {
        SemanticDomainRepository.TryGetObject(semanticDomainId, out var semanticDomain);
        return semanticDomain;
    }

    public IAsyncEnumerable<ComplexFormType> GetComplexFormTypes()
    {
        return ComplexFormTypesFlattened.Select(ToComplexFormType).ToAsyncEnumerable();
    }

    public Task<ComplexFormType?> GetComplexFormType(Guid id)
    {
        var lexEntryType = ComplexFormTypesFlattened.SingleOrDefault(c => c.Guid == id);
        if (lexEntryType is null) return Task.FromResult<ComplexFormType?>(null);
        return Task.FromResult<ComplexFormType?>(ToComplexFormType(lexEntryType));
    }

    private ComplexFormType ToComplexFormType(ILexEntryType t)
    {
        return new FwComplexFormType
        {
            Id = t.Guid,
            ParentId = ParentPossibilityId(t),
            Name = FromLcmMultiString(t.Name),
            Abbreviation = FromLcmMultiString(t.Abbreviation),
            ReverseName = FromLcmMultiString(t.ReverseName),
            ReverseAbbr = FromLcmMultiString(t.ReverseAbbr),
        };
    }

    public Task<ComplexFormType> CreateComplexFormType(ComplexFormType complexFormType)
    {
        if (complexFormType.Id == default) complexFormType.Id = Guid.NewGuid();
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Create complex form type",
            "Remove complex form type",
            Cache.ActionHandlerAccessor,
            () =>
            {
                var lexComplexFormType = Cache.ServiceLocator
                    .GetInstance<ILexEntryTypeFactory>()
                    .Create(complexFormType.Id);
                ComplexFormTypes.PossibilitiesOS.Add(lexComplexFormType);
                UpdateLcmMultiString(lexComplexFormType.Name, complexFormType.Name);
            });
        return Task.FromResult(ToComplexFormType(ComplexFormTypesFlattened.Single(c => c.Guid == complexFormType.Id)));
    }

    public Task<ComplexFormType> UpdateComplexFormType(Guid id, UpdateObjectInput<ComplexFormType> update)
    {
        var type = ComplexFormTypesFlattened.SingleOrDefault(c => c.Guid == id);
        if (type is null) throw new NullReferenceException($"unable to find complex form type with id {id}");
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Update Complex Form Type",
            "Revert Complex Form Type",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var updateProxy = new UpdateComplexFormTypeProxy(type, this);
                update.Apply(updateProxy);
            });
        return Task.FromResult(ToComplexFormType(type));
    }

    public async Task<ComplexFormType> UpdateComplexFormType(ComplexFormType before, ComplexFormType after, IMiniLcmApi? api = null)
    {
        await ComplexFormTypeSync.Sync(before, after, api ?? this);
        return ToComplexFormType(ComplexFormTypesFlattened.Single(c => c.Guid == after.Id));
    }

    public async Task DeleteComplexFormType(Guid id)
    {
        var type = ComplexFormTypesFlattened.SingleOrDefault(c => c.Guid == id);
        if (type is null) return;
        await Cache.DoUsingNewOrCurrentUOW("Delete Complex Form Type",
            "Revert delete",
            () =>
            {
                type.Delete();
                return ValueTask.CompletedTask;
            });
    }

    public IAsyncEnumerable<MorphType> GetMorphTypes()
    {
        return
            MorphTypeRepository
            .AllInstances()
            .ToAsyncEnumerable()
            .Select(FromLcmMorphType);
    }

    public Task<MorphType?> GetMorphType(Guid id)
    {
        MorphTypeRepository.TryGetObject(id, out var lcmMorphType);
        if (lcmMorphType is null) return Task.FromResult<MorphType?>(null);
        return Task.FromResult<MorphType?>(FromLcmMorphType(lcmMorphType));
    }

    public Task<MorphType?> GetMorphType(MorphTypeKind kind)
    {
        var guid = LcmHelpers.ToLcmMorphTypeId(kind);
        if (guid is null) return Task.FromResult<MorphType?>(null);
        MorphTypeRepository.TryGetObject(guid.Value, out var lcmMorphType);
        if (lcmMorphType is null) return Task.FromResult<MorphType?>(null);
        return Task.FromResult<MorphType?>(FromLcmMorphType(lcmMorphType));
    }

    internal MorphType FromLcmMorphType(IMoMorphType morphType)
    {
        return new MorphType
        {
            Id = morphType.Guid,
            Kind = LcmHelpers.FromLcmMorphType(morphType),
            Name = FromLcmMultiString(morphType.Name),
            Abbreviation = FromLcmMultiString(morphType.Abbreviation),
            Description = FromLcmMultiString(morphType.Description),
            Prefix = morphType.Prefix,
            Postfix = morphType.Postfix,
            SecondaryOrder = morphType.SecondaryOrder,
        };
    }

    public Task<MorphType> CreateMorphType(MorphType morphType)
    {
        throw new NotSupportedException("Morph types cannot be created in fwdata; they are predefined");
    }

    public Task<MorphType> UpdateMorphType(Guid id, UpdateObjectInput<MorphType> update)
    {
        var lcmMorphType = MorphTypeRepository.GetObject(id);
        if (lcmMorphType is null) throw new NullReferenceException($"unable to find morph type with id {id}");
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Update Morph Type",
            "Revert Morph Type",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var updateProxy = new UpdateMorphTypeProxy(lcmMorphType, this);
                update.Apply(updateProxy);
            });
        return Task.FromResult(FromLcmMorphType(lcmMorphType));
    }

    public async Task<MorphType> UpdateMorphType(MorphType before, MorphType after, IMiniLcmApi? api = null)
    {
        await MorphTypeSync.Sync(before, after, api ?? this);
        return await GetMorphType(after.Id) ?? throw new NullReferenceException("unable to find morph type with id " + after.Id);
    }

    public IAsyncEnumerable<VariantType> GetVariantTypes()
    {
        return VariantTypes.PossibilitiesOS
            .Select(t => new VariantType() { Id = t.Guid, Name = FromLcmMultiString(t.Name) })
            .ToAsyncEnumerable();
    }

    public IAsyncEnumerable<FwVariantType> GetFwVariantTypes()
    {
        return VariantTypes.PossibilitiesOS.Cast<ILexEntryType>().Flatten()
            .Select(t => new FwVariantType
            {
                Id = t.Guid,
                ParentId = ParentPossibilityId(t),
                Name = FromLcmMultiString(t.Name),
                Abbreviation = FromLcmMultiString(t.Abbreviation),
                ReverseName = FromLcmMultiString(t.ReverseName),
                ReverseAbbr = FromLcmMultiString(t.ReverseAbbr),
                Inflectional = t is ILexEntryInflType infl
                    ? new() { GlossPrepend = FromLcmMultiString(infl.GlossPrepend), GlossAppend = FromLcmMultiString(infl.GlossAppend), Features = DetailsReader.Read(infl.InflFeatsOA), SlotIds = [.. infl.SlotsRC.Select(slot => slot.Guid).Order()] }
                    : null,
            })
            .ToAsyncEnumerable();
    }

    public IAsyncEnumerable<FwLexicalRelationType> GetLexicalRelationTypes()
    {
        return ((IEnumerable<ICmPossibility>?)Cache.LangProject.LexDbOA.ReferencesOA?.PossibilitiesOS ?? []).Cast<ILexRefType>().Flatten()
            .Select(t => new FwLexicalRelationType
            {
                Id = t.Guid,
                ParentId = ParentPossibilityId(t),
                Name = FromLcmMultiString(t.Name),
                Abbreviation = FromLcmMultiString(t.Abbreviation),
                ReverseName = FromLcmMultiString(t.ReverseName),
                ReverseAbbreviation = FromLcmMultiString(t.ReverseAbbreviation),
                MappingType = t.MappingType,
                Relations = [.. t.MembersOC.OrderBy(relation => relation.Guid).Select(relation => new FwLexicalRelation
                {
                    Id = relation.Guid,
                    Name = FromLcmMultiString(relation.Name),
                    Comment = FromLcmMultiString(relation.Comment),
                    TargetIds = [.. relation.TargetsRS.Select(target => target.Guid)],
                    LiftResidue = relation.LiftResidue,
                })],
            })
            .ToAsyncEnumerable();
    }

    public Task<List<FwPossibility>?> GetPossibilities(FwPossibilityListKind list)
    {
        return Task.FromResult(GetLcmPossibilityList(list)?.PossibilitiesOS.Flatten().Select(FromLcmFwPossibility).ToList());
    }

    public Task<List<FwPossibility>?> GetPossibilities(Guid listId)
    {
        return Task.FromResult(Cache.ServiceLocator.GetInstance<ICmPossibilityListRepository>().TryGetObject(listId, out var list)
            ? list.PossibilitiesOS.Flatten().Select(FromLcmFwPossibility).ToList()
            : null);
    }

    public IAsyncEnumerable<CustomFieldDefinition> GetCustomFieldDefinitions() => CustomFieldReader.Definitions.ToAsyncEnumerable();

    private CustomFieldReader? _customFieldReader;
    private CustomFieldReader CustomFieldReader => _customFieldReader ??= new CustomFieldReader(this);

    /// <summary>To be called after <see cref="Cache"/> was used to add, change or delete a custom field.</summary>
    internal void ForgetCustomFields() => _customFieldReader = null;

    internal ICmPossibilityList? GetLcmPossibilityList(FwPossibilityListKind list)
    {
        var lexDb = Cache.LangProject.LexDbOA;
        return list switch
        {
            FwPossibilityListKind.UsageTypes => lexDb.UsageTypesOA,
            FwPossibilityListKind.DialectLabels => lexDb.DialectLabelsOA,
            FwPossibilityListKind.DomainTypes => lexDb.DomainTypesOA,
            FwPossibilityListKind.SenseTypes => lexDb.SenseTypesOA,
            FwPossibilityListKind.ExtendedNoteTypes => lexDb.ExtendedNoteTypesOA,
            FwPossibilityListKind.Languages => lexDb.LanguagesOA,
            FwPossibilityListKind.Status => Cache.LangProject.StatusOA,
            FwPossibilityListKind.AnthropologyCodes => Cache.LangProject.AnthroListOA,
            FwPossibilityListKind.Thesaurus => Cache.LangProject.ThesaurusRA,
            FwPossibilityListKind.TranslationTypes => Cache.LangProject.TranslationTagsOA,
            _ => throw new ArgumentOutOfRangeException(nameof(list), list, null)
        };
    }

    internal ICmPossibilityList? GetLcmPossibilityList(FwTypedListKind list)
    {
        var lexDb = Cache.LangProject.LexDbOA;
        return list switch
        {
            FwTypedListKind.PartsOfSpeech => Cache.LangProject.PartsOfSpeechOA,
            FwTypedListKind.SemanticDomains => Cache.LangProject.SemanticDomainListOA,
            FwTypedListKind.MorphTypes => lexDb.MorphTypesOA,
            FwTypedListKind.Publications => lexDb.PublicationTypesOA,
            FwTypedListKind.ComplexFormTypes => lexDb.ComplexEntryTypesOA,
            FwTypedListKind.VariantTypes => lexDb.VariantEntryTypesOA,
            FwTypedListKind.LexicalRelationTypes => lexDb.ReferencesOA,
            _ => throw new ArgumentOutOfRangeException(nameof(list), list, null)
        };
    }

    /// <summary>The lists that custom fields pick from.</summary>
    internal IEnumerable<ICmPossibilityList> CustomFieldLists()
    {
        var lists = Cache.ServiceLocator.GetInstance<ICmPossibilityListRepository>();
        foreach (var listId in CustomFieldReader.Definitions.Select(definition => definition.ListId).OfType<Guid>().Distinct())
        {
            if (lists.TryGetObject(listId, out var list)) yield return list;
        }
    }

    public IAsyncEnumerable<FwPossibilityList> GetPossibilityLists() => DetailsReader.PossibilityLists().ToAsyncEnumerable();
    public IAsyncEnumerable<FwPossibilityDetails> GetPossibilityDetails() => DetailsReader.PossibilityDetails().ToAsyncEnumerable();
    public IAsyncEnumerable<FwPartOfSpeechMorphology> GetPartOfSpeechMorphology() => DetailsReader.PartOfSpeechMorphology().ToAsyncEnumerable();
    public IAsyncEnumerable<FwFeature> GetFeatures() => DetailsReader.Features().ToAsyncEnumerable();
    public IAsyncEnumerable<FwFeatureType> GetFeatureTypes() => DetailsReader.FeatureTypes().ToAsyncEnumerable();
    public IAsyncEnumerable<FwEnvironment> GetEnvironments() => DetailsReader.Environments().ToAsyncEnumerable();
    public IAsyncEnumerable<FwReversalIndex> GetReversalIndexes() => DetailsReader.ReversalIndexes().ToAsyncEnumerable();
    public IAsyncEnumerable<FwReversalEntry> GetReversalEntries() => DetailsReader.ReversalEntries().ToAsyncEnumerable();
    public IAsyncEnumerable<FwMediaFolder> GetMediaFolders() => DetailsReader.MediaFolders().ToAsyncEnumerable();
    public IAsyncEnumerable<FwMediaFile> GetMediaFiles() => DetailsReader.MediaFiles().ToAsyncEnumerable();
    public Task<FwLexicon?> GetLexicon() => Task.FromResult<FwLexicon?>(DetailsReader.Lexicon());

    private FieldWorksDetailsReader DetailsReader => field ??= new FieldWorksDetailsReader(this);

    private static Guid? ParentPossibilityId(ICmPossibility possibility) => (possibility.Owner as ICmPossibility)?.Guid;

    public IAsyncEnumerable<Publication> GetPublications()
    {
        return Publications.PossibilitiesOS
            .Select(FromLcmPossibility)
            .ToAsyncEnumerable();
    }
    public Task<Publication?> GetPublication(Guid id)
    {
        var publication = GetLcmPublication(id);
        return Task.FromResult(publication is null ? null : FromLcmPossibility(publication));
    }

    internal ICmPossibility? GetLcmPublication(Guid id)
    {
        return Publications.PossibilitiesOS.FirstOrDefault(p => p.Guid == id);
    }

    private PartOfSpeech FromLcmPartOfSpeech(IPartOfSpeech lcmPos)
    {
        return new FwPartOfSpeech
        {
            Id = lcmPos.Guid,
            Name = FromLcmMultiString(lcmPos.Name),
            Abbreviation = FromLcmMultiString(lcmPos.Abbreviation),
            ParentId = ParentPossibilityId(lcmPos),
            Index = lcmPos.IndexInOwner,
            AffixSlots = [.. lcmPos.AffixSlotsOC.OrderBy(slot => slot.Guid).Select(FromLcmAffixSlot)],
            Predefined = CanonicalGuidsPartOfSpeech.CanonicalPosGuids.Contains(lcmPos.Guid),
        };
    }

    private Entry FromLexEntry(ILexEntry entry)
    {
        try
        {
            var result = new FwEntry
            {
                Id = entry.Guid,
                Note = FromLcmMultiString(entry.Comment),
                LexemeForm = FromLcmMultiString(entry.LexemeFormOA?.Form),
                CitationForm = FromLcmMultiString(entry.CitationForm),
                LiteralMeaning = FromLcmMultiString(entry.LiteralMeaning),
                MorphType = LcmHelpers.FromLcmMorphType(entry.PrimaryMorphType), // TODO: Decide what to do about entries with *mixed* morph types
                HomographNumber = entry.HomographNumber,
                Senses = [.. entry.AllSenses.Select(FromLexSense)],
                ComplexFormTypes = ToComplexFormTypes(entry),
                Components = [.. ToComplexFormComponents(entry)],
                ComplexForms = [
                    ..entry.ComplexFormEntries.Select(complexEntry => ToEntryReference(entry, complexEntry)),
                    ..entry.AllSenses.SelectMany(sense => sense.ComplexFormEntries.Select(complexEntry => ToSenseReference(sense, complexEntry)))
                ],
                // ILexEntry.PublishIn is a virtual property that inverts DoNotPublishInRC against all publications
                PublishIn = entry.PublishIn.Select(FromLcmPossibility).ToList(),
                CustomFields = CustomFieldReader.Read(CustomFieldEntityType.Entry, entry),
                LexemeFormAllomorph = entry.LexemeFormOA is { } lexemeForm ? FromLcmAllomorph(lexemeForm) : null,
                EntryRefs = [.. entry.EntryRefsOS.Select(FromLcmEntryRef)],
                GrammaticalInfos = [.. entry.MorphoSyntaxAnalysesOC.OrderBy(msa => msa.Guid).Select(msa => FromLcmMsa(msa)!)],
                Pronunciations = [.. entry.PronunciationsOS.Select(pronunciation => new FwPronunciation
                {
                    Id = pronunciation.Guid,
                    Form = FromLcmMultiString(pronunciation.Form),
                    CvPattern = ToRichString(pronunciation.CVPattern),
                    Tone = ToRichString(pronunciation.Tone),
                    DoNotPublishIn = [.. pronunciation.DoNotPublishInRC.OrderBy(p => p.Guid).Select(FromLcmPossibility)],
                    LiftResidue = pronunciation.LiftResidue,
                })],
                Restrictions = FromLcmMultiString(entry.Restrictions),
                Bibliography = FromLcmMultiString(entry.Bibliography),
                Etymology = [.. entry.EtymologyOS.Select(FromLcmEtymology)],
                AlternateForms = [.. entry.AlternateFormsOS.Select(FromLcmAllomorph)],
                DialectLabels = [.. entry.DialectLabelsRS.Select(FromLcmFwPossibility)],
                SummaryDefinition = FromLcmMultiString(entry.SummaryDefinition),
                DoNotShowMainEntryIn = [.. entry.DoNotShowMainEntryInRC.OrderBy(p => p.Guid).Select(FromLcmPossibility)],
                DoNotUseForParsing = entry.DoNotUseForParsing,
                ImportResidue = ToRichString(entry.ImportResidue),
                LiftResidue = entry.LiftResidue,
            };
            result.SortComplexForms(ComplexFormHeadwordComparer());
            return result;
        }
        catch (Exception e)
        {
            var headword = entry.LexEntryHeadwordOrUnknown();
            throw new InvalidOperationException($"Failed to map FW entry to MiniLCM entry '{headword}' ({entry.Guid})", e);
        }
    }

    private FwAllomorph FromLcmAllomorph(IMoForm form) => new()
    {
        Id = form.Guid,
        Form = FromLcmMultiString(form.Form),
        CustomFields = CustomFieldReader.Read(CustomFieldEntityType.Allomorph, form),
        MorphTypeId = form.MorphTypeRA?.Guid,
        IsAffix = form is IMoAffixForm,
        IsAbstract = form.IsAbstract,
        EnvironmentIds = form switch
        {
            IMoStemAllomorph stem => [.. stem.PhoneEnvRC.Select(environment => environment.Guid).Order()],
            IMoAffixAllomorph affix => [.. affix.PhoneEnvRC.Select(environment => environment.Guid).Order()],
            _ => [],
        },
        InfixPositionIds = form is IMoAffixAllomorph { PositionRS: var positions } ? [.. positions.Select(environment => environment.Guid)] : [],
        InflectionClassIds = form is IMoAffixForm { InflectionClassesRC: var classes } ? [.. classes.Select(c => c.Guid).Order()] : [],
        RequiredPartOfSpeechId = (form as IMoAffixAllomorph)?.MsEnvPartOfSpeechRA?.Guid,
        RequiredFeatures = DetailsReader.Read((form as IMoAffixAllomorph)?.MsEnvFeaturesOA),
        StemNameId = (form as IMoStemAllomorph)?.StemNameRA?.Guid,
        LiftResidue = form.LiftResidue,
    };

    private FwEntryRef FromLcmEntryRef(ILexEntryRef entryRef) => new()
    {
        Id = entryRef.Guid,
        Kind = (FwEntryRefKind)entryRef.RefType,
        HideMinorEntry = entryRef.HideMinorEntry != 0,
        Summary = FromLcmMultiString(entryRef.Summary),
        ComponentIds = [.. entryRef.ComponentLexemesRS.Select(o => o.Guid)],
        PrimaryComponentIds = [.. entryRef.PrimaryLexemesRS.Select(o => o.Guid)],
        ShowComplexFormInIds = [.. entryRef.ShowComplexFormsInRS.Select(o => o.Guid)],
        ComplexFormTypeIds = [.. entryRef.ComplexEntryTypesRS.Select(t => t.Guid)],
        VariantTypeIds = [.. entryRef.VariantEntryTypesRS.Select(t => t.Guid)],
        LiftResidue = entryRef.LiftResidue,
    };

    private List<ComplexFormType> ToComplexFormTypes(ILexEntry entry)
    {
        return entry.ComplexFormEntryRefs
            .SelectMany(r => r.ComplexEntryTypesRS, (_, type) => ToComplexFormType(type))
            .DistinctBy(c => c.Id)
            .ToList();
    }
    private IEnumerable<ComplexFormComponent> ToComplexFormComponents(ILexEntry entry)
    {
        return entry.ComplexFormEntryRefs.SelectMany(r => r.ComponentLexemesRS,
            (_, o) => o switch
            {
                ILexEntry component => ToEntryReference(component, entry),
                ILexSense s => ToSenseReference(s, entry),
                _ => throw new NotSupportedException($"object type {o.ClassName} not supported")
            }).DistinctBy(c => (c.ComponentEntryId, c.ComplexFormEntryId, c.ComponentSenseId));
    }

    private Variants? ToVariants(ILexEntry entry)
    {
        var variantEntryRef = entry.VariantEntryRefs.SingleOrDefault();
        if (variantEntryRef is null) return null;
        return new Variants
        {
            Id = variantEntryRef.Guid,
            VariantsOf =
            [
                ..variantEntryRef.ComponentLexemesRS.Select(o => o switch
                {
                    ILexEntry component => ToEntryReference(component, entry),
                    ILexSense s => ToSenseReference(s, entry),
                    _ => throw new NotSupportedException($"object type {o.ClassName} not supported")
                })
            ],
            Types =
            [
                ..variantEntryRef.VariantEntryTypesRS.Select(t =>
                    new VariantType() { Id = t.Guid, Name = FromLcmMultiString(t.Name), })
            ]
        };
    }

    private ComplexFormComponent ToEntryReference(ILexEntry component, ILexEntry complexEntry)
    {
        return new ComplexFormComponent
        {
            ComponentEntryId = component.Guid,
            ComponentHeadword = component.LexEntryHeadwordOrUnknown(),
            ComplexFormEntryId = complexEntry.Guid,
            ComplexFormHeadword = complexEntry.LexEntryHeadwordOrUnknown(),
            Order = Order(component, complexEntry)
        };
    }

    private ComplexFormComponent ToSenseReference(ILexSense componentSense, ILexEntry complexEntry)
    {
        return new ComplexFormComponent
        {
            ComponentEntryId = componentSense.Entry.Guid,
            ComponentSenseId = componentSense.Guid,
            ComponentHeadword = componentSense.Entry.LexEntryHeadwordOrUnknown(),
            ComplexFormEntryId = complexEntry.Guid,
            ComplexFormHeadword = complexEntry.LexEntryHeadwordOrUnknown(),
            Order = Order(componentSense, complexEntry)
        };
    }

    private static int Order(ICmObject component, ILexEntry complexEntry)
    {
        var order = 0;
        foreach (var entryRef in complexEntry.ComplexFormEntryRefs)
        {
            var foundIndex = entryRef.ComponentLexemesRS.IndexOf(component);
            if (foundIndex == -1)
            {
                order += entryRef.ComponentLexemesRS.Count;
            }
            else
            {
                order += foundIndex + 1;
                break;
            }
        }

        return order;
    }

    private Sense FromLexSense(ILexSense sense)
    {
        var pos = sense.MorphoSyntaxAnalysisRA?.GetPartOfSpeech();
        var s = new FwSense
        {
            Id = sense.Guid,
            EntryId = sense.Entry.Guid,
            Gloss = FromLcmMultiString(sense.Gloss),
            Definition = FromLcmMultiString(sense.Definition),
            PartOfSpeech = pos is null ? null : FromLcmPartOfSpeech(pos),
            PartOfSpeechId = pos?.Guid,
            Pictures = [.. sense.PicturesOS.Select(picture => FromLcmPicture(sense.Guid, picture))],
            SemanticDomains = [.. sense.SemanticDomainsRC.Select(FromLcmSemanticDomain)],
            ExampleSentences = [.. sense.ExamplesOS.Select(sentence => FromLexExampleSentence(sense.Guid, sentence))],
            CustomFields = CustomFieldReader.Read(CustomFieldEntityType.Sense, sense),
            ParentSenseId = (sense.Owner as ILexSense)?.Guid,
            GrammaticalInfo = FromLcmMsa(sense.MorphoSyntaxAnalysisRA),
            Exemplar = FromLcmMultiString(sense.Exemplar),
            ScientificName = ToRichString(sense.ScientificName),
            Restrictions = FromLcmMultiString(sense.Restrictions),
            EncyclopedicInfo = FromLcmMultiString(sense.EncyclopedicInfo),
            UsageTypes = [.. sense.UsageTypesRC.OrderBy(p => p.Guid).Select(FromLcmFwPossibility)],
            DialectLabels = [.. sense.DialectLabelsRS.Select(FromLcmFwPossibility)],
            DomainTypes = [.. sense.DomainTypesRC.OrderBy(p => p.Guid).Select(FromLcmFwPossibility)],
            SenseType = sense.SenseTypeRA is { } senseType ? FromLcmFwPossibility(senseType) : null,
            Status = sense.StatusRA is { } status ? FromLcmFwPossibility(status) : null,
            ExtendedNotes = [.. sense.ExtendedNoteOS.Select(note => new FwExtendedNote
            {
                Id = note.Guid,
                Type = note.ExtendedNoteTypeRA is { } noteType ? FromLcmFwPossibility(noteType) : null,
                Discussion = FromLcmMultiString(note.Discussion),
                Examples = [.. note.ExamplesOS.Select(example => FromLexExampleSentence(sense.Guid, example))],
            })],
            GeneralNote = FromLcmMultiString(sense.GeneralNote),
            AnthropologyNote = FromLcmMultiString(sense.AnthroNote),
            DiscourseNote = FromLcmMultiString(sense.DiscourseNote),
            GrammarNote = FromLcmMultiString(sense.GrammarNote),
            PhonologyNote = FromLcmMultiString(sense.PhonologyNote),
            SemanticsNote = FromLcmMultiString(sense.SemanticsNote),
            SociolinguisticsNote = FromLcmMultiString(sense.SocioLinguisticsNote),
            Bibliography = FromLcmMultiString(sense.Bibliography),
            Source = ToRichString(sense.Source),
            DoNotPublishIn = [.. sense.DoNotPublishInRC.OrderBy(p => p.Guid).Select(FromLcmPossibility)],
            AnthropologyCodeIds = [.. sense.AnthroCodesRC.Select(code => code.Guid).Order()],
            ThesaurusItemIds = [.. sense.ThesaurusItemsRC.Select(item => item.Guid).Order()],
            ImportResidue = ToRichString(sense.ImportResidue),
            LiftResidue = sense.LiftResidue,
        };
        return s;
    }

    private FwPossibility FromLcmFwPossibility(ICmPossibility possibility) => new()
    {
        Id = possibility.Guid,
        ParentId = ParentPossibilityId(possibility),
        Name = FromLcmMultiString(possibility.Name),
        Abbreviation = FromLcmMultiString(possibility.Abbreviation),
    };

    private FwPossibility FromLcmAffixSlot(IMoInflAffixSlot slot) => new() { Id = slot.Guid, Name = FromLcmMultiString(slot.Name) };

    private FwEtymology FromLcmEtymology(ILexEtymology etymology) => new()
    {
        Id = etymology.Guid,
        Form = FromLcmMultiString(etymology.Form),
        Gloss = FromLcmMultiString(etymology.Gloss),
        Comment = FromLcmMultiString(etymology.Comment),
        LanguageNotes = FromLcmMultiString(etymology.LanguageNotes),
        Note = FromLcmMultiString(etymology.Note),
        PrecComment = FromLcmMultiString(etymology.PrecComment),
        Bibliography = FromLcmMultiString(etymology.Bibliography),
        Language = [.. etymology.LanguageRS.Select(FromLcmFwPossibility)],
        LiftResidue = etymology.LiftResidue,
    };

    private FwGrammaticalInfo? FromLcmMsa(IMoMorphSynAnalysis? msa) => msa switch
    {
        null => null,
        IMoStemMsa stem => new()
        {
            Id = msa.Guid,
            Kind = FwGrammaticalInfoKind.Stem,
            PartOfSpeechId = stem.PartOfSpeechRA?.Guid,
            Features = DetailsReader.Read(stem.MsFeaturesOA),
            InflectionClassId = stem.InflectionClassRA?.Guid,
            LiftResidue = msa.LiftResidue,
        },
        IMoInflAffMsa infl => new()
        {
            Id = msa.Guid,
            Kind = FwGrammaticalInfoKind.InflectionalAffix,
            PartOfSpeechId = infl.PartOfSpeechRA?.Guid,
            Slots = [.. infl.SlotsRC.OrderBy(slot => slot.Guid).Select(FromLcmAffixSlot)],
            Features = DetailsReader.Read(infl.InflFeatsOA),
            LiftResidue = msa.LiftResidue,
        },
        IMoDerivAffMsa deriv => new()
        {
            Id = msa.Guid,
            Kind = FwGrammaticalInfoKind.DerivationalAffix,
            FromPartOfSpeechId = deriv.FromPartOfSpeechRA?.Guid,
            ToPartOfSpeechId = deriv.ToPartOfSpeechRA?.Guid,
            FromFeatures = DetailsReader.Read(deriv.FromMsFeaturesOA),
            ToFeatures = DetailsReader.Read(deriv.ToMsFeaturesOA),
            FromInflectionClassId = deriv.FromInflectionClassRA?.Guid,
            ToInflectionClassId = deriv.ToInflectionClassRA?.Guid,
            LiftResidue = msa.LiftResidue,
        },
        IMoUnclassifiedAffixMsa unclassified => new()
        {
            Id = msa.Guid,
            Kind = FwGrammaticalInfoKind.UnclassifiedAffix,
            PartOfSpeechId = unclassified.PartOfSpeechRA?.Guid,
            LiftResidue = msa.LiftResidue,
        },
        IMoDerivStepMsa step => new()
        {
            Id = msa.Guid,
            Kind = FwGrammaticalInfoKind.DerivationalStep,
            PartOfSpeechId = step.PartOfSpeechRA?.Guid,
            Features = DetailsReader.Read(step.MsFeaturesOA),
            InflectionClassId = step.InflectionClassRA?.Guid,
            LiftResidue = msa.LiftResidue,
        },
        _ => throw new NotSupportedException($"grammatical info type {msa.ClassName} not supported"),
    };

    private FwExampleSentence FromLexExampleSentence(Guid senseGuid, ILexExampleSentence sentence)
    {
        return new FwExampleSentence
        {
            Id = sentence.Guid,
            SenseId = senseGuid,
            Sentence = FromLcmMultiString(sentence.Example),
            Reference = ToRichString(sentence.Reference),
            Translations = sentence.TranslationsOC.Select(t => new Translation
            {
                Id = t.Guid,
                Text = t.Translation is null ? [] : FromLcmMultiString(t.Translation),
            }).ToList(),
            CustomFields = CustomFieldReader.Read(CustomFieldEntityType.ExampleSentence, sentence),
            DoNotPublishIn = [.. sentence.DoNotPublishInRC.OrderBy(p => p.Guid).Select(FromLcmPossibility)],
            TranslationTypes = [.. sentence.TranslationsOC.OrderBy(t => t.Guid)
                .Where(t => t.TypeRA?.Guid != CmPossibilityTags.kguidTranFreeTranslation)
                .Select(t => new FwTranslationType { TranslationId = t.Guid, TypeId = t.TypeRA?.Guid })],
            LiftResidue = sentence.LiftResidue,
        };
    }

    internal MediaUri MediaUriFromLcmPicture(ICmPicture picture)
    {
        var mediaFilePath = picture.PictureFileRA?.AbsoluteInternalPath;
        if (!string.IsNullOrEmpty(mediaFilePath))
        {
            return mediaAdapter.MediaUriFromPath(mediaFilePath, Cache);
        }
        return MediaUri.NotFound;
    }

    private Picture FromLcmPicture(Guid senseGuid, ICmPicture picture)
    {
        return new FwPicture
        {
            Id = picture.Guid,
            Caption = FromLcmMultiString(picture.Caption),
            MediaUri = MediaUriFromLcmPicture(picture),
            Order = picture.IndexInOwner + 1, // Order property in CRDT indexes from 1
            FilePath = picture.PictureFileRA?.InternalPath,
            FileId = picture.PictureFileRA?.Guid,
            DoNotPublishIn = [.. picture.DoNotPublishInRC.OrderBy(p => p.Guid).Select(FromLcmPossibility)],
        };
    }

    internal MultiString FromLcmMultiString(ITsMultiString? multiString)
    {
        if (multiString is null) return [];
        var result = new MultiString(multiString.StringCount);
        for (var i = 0; i < multiString.StringCount; i++)
        {
            var tsString = multiString.GetStringFromIndex(i, out var ws);
            // Text is null if TsStringUtils.MakeString was called with an empty string. Empty means absent
            // everywhere else in MiniLcm (the json converter drops empties, the validators reject them), so
            // don't surface one here.
            if (string.IsNullOrEmpty(tsString.Text)) continue;
            var wsId = GetWritingSystemId(ws);
            if (!wsId.IsAudio)
            {
                result.Values.Add(wsId, tsString.Text);
            }
            else
            {
                result.Values.Add(wsId, ToMediaUri(tsString.Text));
            }
        }

        return result;
    }

    private RichMultiString FromLcmMultiString(IMultiString multiString) => FromLcmRichMultiString(multiString);

    internal RichMultiString FromLcmRichMultiString(ITsMultiString multiString)
    {
        var result = new RichMultiString(multiString.StringCount);
        for (var i = 0; i < multiString.StringCount; i++)
        {
            var tsString = multiString.GetStringFromIndex(i, out var ws);

            var richString = ToRichString(tsString);
            if (richString is null) continue;
            var wsId = GetWritingSystemId(ws);
            if (wsId.IsAudio && richString.Spans.Count == 1)
            {
                var span = richString.Spans[0];
                richString.Spans[0] = span with { Text = ToMediaUri(span.Text) };
            }
            result.Add(wsId, richString);
        }

        return result;
    }

    private string ToMediaUri(string tsString)
    {
        var audioVisualRoot = Path.Join(Cache.LangProject.LinkedFilesRootDir, AudioVisualFolder);
        string fullFilePath;
        if (Path.IsPathRooted(tsString))
        {
            // Normalize-then-classify (ticket 13): a rooted path under AudioVisual is a managed file
            // expressed absolutely — resolve it normally. A genuinely out-of-tree path can't be resolved
            // to a managed media file, so it becomes the not-found sentinel (never crash on read).
            // GetRelativePath is case-insensitive on Windows and separator-aware, so it won't misclassify a
            // managed file (which would turn a real reference into the sentinel = data loss). The path escapes
            // AudioVisual only when the relative result begins with a parent-directory (..) SEGMENT or is rooted
            // (a different drive). Match the segment, not a raw ".." prefix, so a filename that merely starts
            // with ".." (e.g. "..foo.wav") stays resolvable.
            var relative = Path.GetRelativePath(audioVisualRoot, tsString);
            if (relative == ".."
                || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal)
                || Path.IsPathRooted(relative))
                return MediaUri.NotFound.ToString();
            fullFilePath = tsString;
        }
        else
        {
            fullFilePath = Path.Join(audioVisualRoot, tsString);
        }
        return mediaAdapter.MediaUriFromPath(fullFilePath, Cache).ToString();
    }

    internal string? FromMediaUri(string mediaUriString)
    {
        //path includes `AudioVisual` currently
        var mediaUri = new MediaUri(mediaUriString);
        // not found, return null
        if (mediaUri == MediaUri.NotFound) return null;
        var path = mediaAdapter.PathFromMediaUri(mediaUri, Cache);
        // An unresolvable reference (no Files row / not on disk) is skipped on write, not a crash
        // the entry otherwise syncs and the field heals on a later sync once the binary is resolvable.
        if (path is null) return null;
        return Path.GetRelativePath(Path.Join(Cache.LangProject.LinkedFilesRootDir, AudioVisualFolder), path);
    }

    internal RichString? ToRichString(ITsString? tsString)
    {
        /// Same null mapping logic as <see cref="RichStringConverter"/>
        if (tsString is null or { Length: 0 }) return null;
        return RichTextMapping.FromTsString(tsString,
            h =>
            {
                if (h is null) return null;
                return GetWritingSystemId(h.Value);
            });
    }

    public Task<int> CountEntries(string? query = null, FilterQueryOptions? options = null)
    {
        if (options?.HasFilter == true || query?.Length is > 0)
            return Task.FromResult(GetLexEntries(EntrySearchPredicate(query, options), options).Count());
        return Task.FromResult(EntriesRepository.Count);
    }

    public IAsyncEnumerable<Entry> GetEntries(QueryOptions? options = null)
    {
        return GetEntries(null, options);
    }

    public IEnumerable<ILexEntry> GetLexEntries(
        Func<ILexEntry, bool>? predicate, FilterQueryOptions? options = null)
    {
        var entries = EntriesRepository.AllInstances();

        options ??= FilterQueryOptions.Default;
        if (predicate is not null) entries = entries.Where(predicate);
        if (!string.IsNullOrEmpty(options.Filter?.GridifyFilter))
        {
            EntryFilter.ThrowIfInvalid(options.Filter.GridifyFilter, config.Value.Mapper);
            var query = new GridifyQuery() { Filter = options.Filter.GridifyFilter };
            var filter = query.GetFilteringExpression(config.Value.Mapper).Compile();
            entries = entries.Where(filter);
        }

        if (options.Exemplar is not null)
        {
            var ws = GetWritingSystemHandle(options.Exemplar.WritingSystem, WritingSystemType.Vernacular);
            var exemplar = options.Exemplar.Value.Normalize(NormalizationForm.FormD);//LCM data is NFD so the should be as well
            entries = entries.Where(e =>
            {
                var value = (e.CitationForm.get_String(ws).Text ?? e.LexemeFormOA.Form.get_String(ws).Text)?
                    .Trim(LcmHelpers.WhitespaceAndFormattingChars);
                if (value is null || value.Length < exemplar.Length) return false;
                //exemplar is normalized, so we can use StartsWith
                //there may still be cases where value.StartsWith(value[0].ToString()) == false (e.g. "آبراهام")
                //another example is "เพือ" does not start with "เ"
                //but I don't have the data to test that
                return CultureInfo.InvariantCulture.CompareInfo.IsPrefix(value, exemplar, CompareOptions.IgnoreCase);
            });
        }
        return entries;
    }

    public IAsyncEnumerable<Entry> GetEntries(
        Func<ILexEntry, bool>? predicate, QueryOptions? options = null, string? query = null)
    {
        options ??= QueryOptions.Default;
        var entries = GetFilteredAndSortedEntries(predicate, options, options.Order, query);
        entries = options.ApplyPaging(entries);

        return entries.ToAsyncEnumerable().Select(FromLexEntry);
    }

    private IEnumerable<ILexEntry> GetFilteredAndSortedEntries(Func<ILexEntry, bool>? predicate, FilterQueryOptions? filterOptions, SortOptions order, string? query)
    {
        var entries = GetLexEntries(predicate, filterOptions);
        return ApplySorting(order, entries, query, filterOptions?.MatchDiacritics ?? false);
    }

    private IEnumerable<ILexEntry> ApplySorting(SortOptions order, IEnumerable<ILexEntry> entries, string? query, bool matchDiacritics)
    {
        var sortWs = GetWritingSystemHandle(order.WritingSystem, WritingSystemType.Vernacular);
        var headwordComparer = GetHeadwordComparer(sortWs);
        var stemSecondaryOrder = MorphTypeRepository.GetObject(MoMorphTypeTags.kguidMorphStem).SecondaryOrder;
        if (order.Field == SortField.SearchRelevance)
        {
            return entries.ApplyRoughBestMatchOrder(order, sortWs, headwordComparer, stemSecondaryOrder, query, matchDiacritics);
        }

        return entries.ApplyHeadwordOrder(order, sortWs, headwordComparer, stemSecondaryOrder);
    }

    /// <summary>
    /// Sorts with the writing system's own collation, like FLEx's RecordSorter, so fwdata and CRDT order match.
    /// FLEx swaps in a system collation when the rules are empty or invalid; we do the same without modifying the project.
    /// https://github.com/sillsdev/FieldWorks/blob/32068b620/Src/Common/Filters/RecordSorter.cs#L2213-L2217
    /// </summary>
    private IComparer<string?> GetHeadwordComparer(int wsHandle)
    {
        var ws = Cache.ServiceLocator.WritingSystemManager.Get(wsHandle);
        IComparer<string> collator;
        try
        {
            var collation = ws.DefaultCollation;
            collator = collation is RulesCollationDefinition rules && (!rules.Validate(out _) || string.IsNullOrEmpty(rules.CollationRules))
                ? new SystemCollationDefinition { LanguageTag = ws.LanguageTag }.Collator
                : collation.Collator;
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Failed to create collator for writing system {WsId}; using culture sort", ws.Id);
            collator = StringComparer.CurrentCulture;
        }

        return Comparer<string?>.Create((x, y) => collator.Compare(x ?? string.Empty, y ?? string.Empty));
    }

    private sealed record CachedHeadwordComparer(CoreWritingSystemDefinition Ws, CollationDefinition? Collation, IComparer<string?> Comparer);
    private CachedHeadwordComparer? _complexFormHeadwordComparer;

    // Cached because every entry read needs it and building a collator is slow
    private IComparer<string?> ComplexFormHeadwordComparer()
    {
        var ws = Cache.LangProject.DefaultVernacularWritingSystem;
        var cached = _complexFormHeadwordComparer;
        if (cached is null || cached.Ws != ws || cached.Collation != ws.DefaultCollation)
            _complexFormHeadwordComparer = cached = new(ws, ws.DefaultCollation, GetHeadwordComparer(ws.Handle));
        return cached.Comparer;
    }

    public IAsyncEnumerable<Entry> SearchEntries(string query, QueryOptions? options = null)
    {
        var entries = GetEntries(EntrySearchPredicate(query, options), options, query);
        return entries;
    }

    private Func<ILexEntry, bool>? EntrySearchPredicate(string? query, FilterQueryOptions? options)
    {
        if (string.IsNullOrEmpty(query)) return null;
        var matchDiacritics = options?.MatchDiacritics ?? false;
        return entry => entry.SearchHeadWord(query, matchDiacritics) || // CitationForm.SearchValue would be redundant
                        entry.LexemeFormOA?.Form.SearchValue(entry.Cache, query, matchDiacritics) is true ||
                        entry.AllSenses.Any(s => s.Gloss.SearchValue(entry.Cache, query, matchDiacritics));
    }

    public Task<Entry?> GetEntry(Guid id)
    {
        EntriesRepository.TryGetObject(id, out var lexEntry);
        return Task.FromResult(lexEntry is null ? null : FromLexEntry(lexEntry));
    }

    public Task<int> GetEntryIndex(Guid entryId, string? query = null, IndexQueryOptions? options = null)
    {
        var predicate = EntrySearchPredicate(query, options);
        var entries = GetFilteredAndSortedEntries(predicate, options, options?.Order ?? SortOptions.Default, query);

        var rowIndex = 0;
        foreach (var entry in entries)
        {
            if (entry.Guid == entryId)
            {
                return Task.FromResult(rowIndex);
            }
            rowIndex++;
        }

        return Task.FromResult(-1);
    }

    public async Task<Entry> CreateEntry(Entry entry, CreateEntryOptions? options = null)
    {
        options ??= CreateEntryOptions.WithMainPublication;
        entry.Id = entry.Id == default ? Guid.NewGuid() : entry.Id;
        if (options.AutoAddMainPublication)
        {
            var mainPublication = FindMainPublication();
            if (mainPublication is not null && entry.PublishIn.All(pub => pub.Id != mainPublication.Guid))
            {
                entry.PublishIn.Add(FromLcmPossibility(mainPublication));
            }
        }
        try
        {
            UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Create Entry",
                "Remove entry",
                Cache.ServiceLocator.ActionHandler,
                () =>
                {
                    var lexEntry = Cache.CreateEntry(entry.Id, entry.MorphType, PredictableIds);
                    UpdateLcmMultiString(lexEntry.LexemeFormOA.Form, entry.LexemeForm);
                    UpdateLcmMultiString(lexEntry.CitationForm, entry.CitationForm);
                    UpdateLcmMultiString(lexEntry.LiteralMeaning, entry.LiteralMeaning);
                    UpdateLcmMultiString(lexEntry.Comment, entry.Note);
                    lexEntry.HomographNumber = entry.HomographNumber;
                    EntriesRepository.CorrectHomographNumbers(lexEntry);

                    foreach (var sense in entry.Senses)
                    {
                        CreateSense(lexEntry, sense);
                    }

                    //form types should be created before components, otherwise the form type "unspecified" will be added
                    foreach (var complexFormType in entry.ComplexFormTypes)
                    {
                        AddComplexFormType(lexEntry, complexFormType.Id);
                    }

                    if (options.IncludeComplexFormsAndComponents)
                    {
                        foreach (var component in entry.Components)
                        {
                            AddComplexFormComponent(lexEntry, component);
                        }

                        foreach (var complexForm in entry.ComplexForms)
                        {
                            var complexLexEntry = EntriesRepository.GetObject(complexForm.ComplexFormEntryId);
                            AddComplexFormComponent(complexLexEntry, complexForm);
                        }
                    }
                    // Remove publications not in entry.PublishIn from lexEntry.PublishIn
                    foreach (var lcmPub in Publications.PossibilitiesOS.Where(p => entry.PublishIn.All(ep => ep.Id != p.Guid)))
                    {
                        lexEntry.PublishIn.Remove(lcmPub);
                    }
                });
        }
        catch (Exception e)
        {
            throw new CreateObjectException($"Failed to create entry {entry}", e);
        }

        return await GetEntry(entry.Id) ?? throw new InvalidOperationException("Entry was not created");
    }

    public Task<ComplexFormComponent> CreateComplexFormComponent(ComplexFormComponent complexFormComponent, BetweenPosition<ComplexFormComponent>? position = null)
    {
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Create Complex Form Component",
            "Remove Complex Form Component",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var lexEntry = EntriesRepository.GetObject(complexFormComponent.ComplexFormEntryId);
                AddComplexFormComponent(lexEntry, complexFormComponent, position);
            });
        return Task.FromResult(ToComplexFormComponents(EntriesRepository.GetObject(complexFormComponent.ComplexFormEntryId))
            .Single(c => c.ComponentEntryId == complexFormComponent.ComponentEntryId && c.ComponentSenseId == complexFormComponent.ComponentSenseId));
    }

    public Task MoveComplexFormComponent(ComplexFormComponent component, BetweenPosition<ComplexFormComponent> between)
    {
        if (!EntriesRepository.TryGetObject(component.ComplexFormEntryId, out var lexComplexFormEntry))
            throw new InvalidOperationException("Entry not found");

        var lexComponent = FindSenseOrEntryComponent(component);

        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Move Complex Form Component",
            "Move Complex Form Component back",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                InsertComplexFormComponent(lexComplexFormEntry, lexComponent, between);
            });
        return Task.CompletedTask;
    }

    private ICmObject FindSenseOrEntryComponent(ComplexFormComponent component)
    {
        return component.ComponentSenseId is not null
            ? SenseRepository.GetObject(component.ComponentSenseId.Value)
            : EntriesRepository.GetObject(component.ComponentEntryId);
    }

    public Task DeleteComplexFormComponent(ComplexFormComponent complexFormComponent)
    {
        //complex form entry has been deleted, so this component relationship is gone already
        if (!EntriesRepository.TryGetObject(complexFormComponent.ComplexFormEntryId, out var lexEntry))
            return Task.CompletedTask;

        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Delete Complex Form Component",
            "Add Complex Form Component",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                RemoveComplexFormComponent(lexEntry, complexFormComponent);
            });
        return Task.CompletedTask;
    }

    public Task AddComplexFormType(Guid entryId, Guid complexFormTypeId)
    {
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Add Complex Form Type",
            "Remove Complex Form Type",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                AddComplexFormType(EntriesRepository.GetObject(entryId), complexFormTypeId);
            });
        return Task.CompletedTask;
    }

    public Task RemoveComplexFormType(Guid entryId, Guid complexFormTypeId)
    {
        if (!EntriesRepository.TryGetObject(entryId, out var lexEntry)) return Task.CompletedTask;
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Remove Complex Form Type",
            "Add Complex Form Type",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                RemoveComplexFormType(lexEntry, complexFormTypeId);
            });
        return Task.CompletedTask;
    }

    /// <summary>
    /// must be called as part of an lcm action
    /// </summary>
    internal void AddComplexFormComponent(ILexEntry lexComplexForm, ComplexFormComponent component, BetweenPosition<ComplexFormComponent>? between = null)
    {
        var lexComponent = FindSenseOrEntryComponent(component);
        InsertComplexFormComponent(lexComplexForm, lexComponent, between);
        //match the behavior of Crdt to satisfy tests
        component.Order = Order(lexComponent, lexComplexForm);
    }

    internal void InsertComplexFormComponent(ILexEntry lexComplexForm, ICmObject lexComponent, BetweenPosition<ComplexFormComponent>? between = null)
    {
        var previousComponentId = between?.Previous?.ComponentSenseId ?? between?.Previous?.ComponentEntryId;
        var nextComponentId = between?.Next?.ComponentSenseId ?? between?.Next?.ComponentEntryId;
        //there could be multiple valid refs, but we have no way of selecting which one to use so just use the first as that's what LCM does
        //we want to prefer the component which has the same guid as the previous or next component, if it exists
        var entryRef = lexComplexForm.ComplexFormEntryRefs
            .FirstOrDefault(entryRef => entryRef.ComponentLexemesRS.Any(o => o.Guid == previousComponentId || o.Guid == nextComponentId))
            ?? lexComplexForm.ComplexFormEntryRefs.FirstOrDefault();
        if (entryRef is null || entryRef.ComponentLexemesRS.Count == 0)
        {
            if (entryRef is null && PredictableIds)
            {
                // What AddComponent does, but it would make one with a random id
                entryRef = AddComplexFormLexEntryRef(lexComplexForm);
                entryRef.ComplexEntryTypesRS.Add((ILexEntryType)Cache.LangProject.LexDbOA.ComplexEntryTypesOA.PossibilitiesOS[0]);
                lexComplexForm.ChangeRootToStem();
            }
            lexComplexForm.AddComponent(lexComponent);
            return;
        }


        // Prevents adding duplicates (which ComponentLexemesRS.Insert is susceptible to)
        if (entryRef.ComponentLexemesRS.Contains(lexComponent))
        {
            if (previousComponentId is null && nextComponentId is null) return;
            entryRef.ComponentLexemesRS.Remove(lexComponent);
        }

        var previousComponent = entryRef.ComponentLexemesRS.FirstOrDefault(s => s.Guid == previousComponentId);
        if (previousComponent is not null)
        {
            var insertI = entryRef.ComponentLexemesRS.IndexOf(previousComponent) + 1;
            if (insertI >= entryRef.ComponentLexemesRS.Count)
            {
                // Prefer AddComponent as it does some extra magical stuff 🤷
                lexComplexForm.AddComponent(lexComponent);
            }
            else
            {
                entryRef.ComponentLexemesRS.Insert(insertI, lexComponent);
            }
            return;
        }

        var nextComponent = entryRef.ComponentLexemesRS.FirstOrDefault(s => s.Guid == nextComponentId);
        if (nextComponent is not null)
        {
            var insertI = entryRef.ComponentLexemesRS.IndexOf(nextComponent);
            entryRef.ComponentLexemesRS.Insert(insertI, lexComponent);
            return;
        }

        lexComplexForm.AddComponent(lexComponent);
    }

    internal void RemoveComplexFormComponent(ILexEntry lexEntry, ComplexFormComponent component)
    {
        ICmObject lexComponent;
        if (component.ComponentSenseId is not null)
        {
            //sense has been deleted, so this complex form has been deleted already
            if (!SenseRepository.TryGetObject(component.ComponentSenseId.Value, out var sense)) return;
            lexComponent = sense;
        }
        else
        {
            //entry has been deleted, so this complex form has been deleted already
            if (!EntriesRepository.TryGetObject(component.ComponentEntryId, out var entry)) return;
            lexComponent = entry;
        }

        foreach (var entryRef in lexEntry.ComplexFormEntryRefs)
        {
            entryRef.ComponentLexemesRS.Remove(lexComponent);
        }
        //not throwing to match CRDT behavior
    }

    internal void AddComplexFormType(ILexEntry lexEntry, Guid complexFormTypeId)
    {
        //do the same thing as LCM, use the first when adding if there's more than one
        var entryRef = lexEntry.ComplexFormEntryRefs.FirstOrDefault()
            ?? AddComplexFormLexEntryRef(lexEntry);

        var lexEntryType = ComplexFormTypesFlattened.Single(c => c.Guid == complexFormTypeId);
        entryRef.ComplexEntryTypesRS.Add(lexEntryType);
    }

    internal ILexEntryRef AddComplexFormLexEntryRef(ILexEntry lexEntry)
    {
        var entryRef = Cache.CreateObject<ILexEntryRef, ILexEntryRefFactory>(PredictableIds ? lexEntry.Guid : null);
        lexEntry.EntryRefsOS.Add(entryRef);
        entryRef.RefType = LexEntryRefTags.krtComplexForm;
        entryRef.HideMinorEntry = 0;
        return entryRef;
    }

    internal void RemoveComplexFormType(ILexEntry lexEntry, Guid complexFormTypeId)
    {
        foreach (var entryRef in lexEntry.ComplexFormEntryRefs)
        {
            var lexEntryType = entryRef.ComplexEntryTypesRS.SingleOrDefault(c => c.Guid == complexFormTypeId);
            if (lexEntryType is null) continue;
            entryRef.ComplexEntryTypesRS.Remove(lexEntryType);
        }
    }

    private IList<ITsString> MultiStringToTsStrings(MultiString? multiString)
    {
        if (multiString is null) return [];
        var result = new List<ITsString>(multiString.Values.Count);
        foreach (var (ws, value) in multiString.Values)
        {
            result.Add(TsStringUtils.MakeString(value, GetWritingSystemHandle(ws)));
        }

        return result;
    }

    public Task AddPublication(Guid entryId, Guid publicationId)
    {
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Add Publication",
            "Remove Publication",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                AddPublication(EntriesRepository.GetObject(entryId), publicationId);
            });
        return Task.CompletedTask;
    }

    internal void AddPublication(ILexEntry entry, Guid publicationId)
    {
        var lcmPublication = GetLcmPublication(publicationId);
        NotFoundException.ThrowIfNull<Publication>(lcmPublication, publicationId);
        entry.PublishIn.Add(lcmPublication);
    }

    public Task RemovePublication(Guid entryId, Guid publicationId)
    {
        if (!EntriesRepository.TryGetObject(entryId, out var lexEntry)) return Task.CompletedTask;
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Remove Publication",
            "Add Publication",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                RemovePublication(lexEntry, publicationId);
            });
        return Task.CompletedTask;
    }

    internal void RemovePublication(ILexEntry entry, Guid publicationId)
    {
        var lcmPublication = GetLcmPublication(publicationId);
        // a deleted publication no longer has the entry in it
        if (lcmPublication is null) return;
        entry.PublishIn.Remove(lcmPublication);
    }

    private void UpdateLcmMultiString(ITsMultiString multiString, MultiString newMultiString)
    {
        foreach (var (ws, value) in newMultiString.Values)
        {
            multiString.SetString(this, ws, value);
        }
    }

    private void UpdateLcmMultiString(ITsMultiString multiString, RichMultiString newMultiString)
    {
        foreach (var (ws, value) in newMultiString)
        {
            multiString.SetString(this, ws, value);
        }
    }

    public Task<Entry> UpdateEntry(Guid id, UpdateObjectInput<Entry> update)
    {
        var lexEntry = EntriesRepository.GetObject(id);
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Update Entry",
            "Revert entry",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var updateProxy = new UpdateEntryProxy(lexEntry, this);
                update.Apply(updateProxy);
            });
        return Task.FromResult(FromLexEntry(lexEntry));
    }

    public async Task<Entry> UpdateEntry(Entry before, Entry after, IMiniLcmApi? api = null)
    {
        await Cache.DoUsingNewOrCurrentUOW("Update Entry",
            "Revert entry",
            async () =>
            {
                await EntrySync.SyncFull(before, after, api ?? this);
            });
        return await GetEntry(after.Id) ?? throw new NullReferenceException("unable to find entry with id " + after.Id);
    }

    public Task DeleteEntry(Guid id)
    {
        if (!EntriesRepository.TryGetObject(id, out var lexEntry)) return Task.CompletedTask;
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Delete Entry",
            "Revert delete",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                lexEntry.Delete();
            });
        return Task.CompletedTask;
    }

    internal void CreateSense(ILexEntry lexEntry, Sense sense, BetweenPosition? between = null)
    {
        if (sense.Id == default) sense.Id = Guid.NewGuid();
        var lexSense = LexSenseFactory.Create(sense.Id);
        InsertSense(lexEntry, lexSense, between);
        ApplySenseToLexSense(sense, lexSense);
    }

    internal void InsertSense(ILexEntry lexEntry, ILexSense lexSense, BetweenPosition? between = null)
    {
        var previousSenseId = between?.Previous;
        var nextSenseId = between?.Next;

        var previousSense = previousSenseId.HasValue ? lexEntry.AllSenses.Find(s => s.Guid == previousSenseId) : null;
        if (previousSense is not null)
        {
            if (previousSense.SensesOS.Count > 0)
            {
                // if the sense has sub-senses, our sense will only come directly after it if it is the first sub-sense
                // ILcmOwningSequence treats an insert as a move if the item is already in it
                previousSense.SensesOS.Insert(0, lexSense);
            }
            else
            {
                var owner = previousSense.Owner;
                // prefer flat hierarchies: if the previous sense is the last subsense of its parent, we can promote lexSense
                while (owner is ILexSense parent && previousSense == parent.SensesOS.LastOrDefault())
                {
                    owner = parent.Owner;
                    previousSense = parent;
                }
                var allSiblings = owner == lexEntry ? lexEntry.SensesOS
                    : owner is ILexSense parentSense ? parentSense.SensesOS
                    : throw new InvalidOperationException("Sense parent is not a sense or the expected entry");
                var insertI = allSiblings.IndexOf(previousSense) + 1;
                // ILcmOwningSequence treats an insert as a move if the item is already in it
                allSiblings.Insert(insertI, lexSense);
            }
            return;
        }

        var nextSense = nextSenseId.HasValue ? lexEntry.AllSenses.Find(s => s.Guid == nextSenseId) : null;
        if (nextSense is not null)
        {
            // todo the user might have wanted it to be a subsense of whatever is before nextSense
            var allSiblings = nextSense.Owner == lexEntry ? lexEntry.SensesOS
                    : nextSense.Owner is ILexSense parentSense ? parentSense.SensesOS
                    : throw new InvalidOperationException("Sense parent is not a sense or the expected entry");
            var insertI = allSiblings.IndexOf(nextSense);
            // ILcmOwningSequence treats an insert as a move if the item is already in it
            allSiblings.Insert(insertI, lexSense);
            return;
        }

        lexEntry.SensesOS.Add(lexSense);
    }

    // inserting/adding also re-parents an example currently owned by a different sense (LCM owning sequences move on insert)
    internal void InsertExampleSentence(ILexSense lexSense, ILexExampleSentence lexExample, BetweenPosition? between = null)
    {
        var previousExampleId = between?.Previous;
        var nextExampleId = between?.Next;

        var previousExample = previousExampleId.HasValue ? lexSense.ExamplesOS.FirstOrDefault(s => s.Guid == previousExampleId) : null;
        if (previousExample is not null)
        {
            var insertI = lexSense.ExamplesOS.IndexOf(previousExample) + 1;
            // ILcmOwningSequence treats an insert as a move if the item is already in it
            lexSense.ExamplesOS.Insert(insertI, lexExample);
            return;
        }

        var nextExample = nextExampleId.HasValue ? lexSense.ExamplesOS.FirstOrDefault(s => s.Guid == nextExampleId) : null;
        if (nextExample is not null)
        {
            var insertI = lexSense.ExamplesOS.IndexOf(nextExample);
            // ILcmOwningSequence treats an insert as a move if the item is already in it
            lexSense.ExamplesOS.Insert(insertI, lexExample);
            return;
        }

        lexSense.ExamplesOS.Add(lexExample);
    }

    private void ApplySenseToLexSense(Sense sense, ILexSense lexSense)
    {
        SetSensePartOfSpeech(lexSense, sense.PartOfSpeechId);
        UpdateLcmMultiString(lexSense.Gloss, sense.Gloss);
        UpdateLcmMultiString(lexSense.Definition, sense.Definition);
        foreach (var senseSemanticDomain in sense.SemanticDomains)
        {
            var lcmSemanticDomain = GetLcmSemanticDomain(senseSemanticDomain.Id);
            if (lcmSemanticDomain is not null) lexSense.SemanticDomainsRC.Add(lcmSemanticDomain);
        }

        foreach (var exampleSentence in sense.ExampleSentences)
        {
            CreateExampleSentence(lexSense, exampleSentence);
        }

        foreach (var picture in sense.Pictures)
        {
            CreatePicture(lexSense, picture);
        }
    }

    public Task<Sense?> GetSense(Guid id)
    {
        SenseRepository.TryGetObject(id, out var lcmSense);
        return Task.FromResult(lcmSense is null ? null : FromLexSense(lcmSense));
    }

    public Task<Sense?> GetSense(Guid entryId, Guid id)
    {
        SenseRepository.TryGetObject(id, out var lcmSense);
        if (lcmSense is not null) ValidateOwnership(entryId, lcmSense);
        return Task.FromResult(lcmSense is null ? null : FromLexSense(lcmSense));
    }

    private void ValidateOwnership(Guid entryId, ILexSense sense)
    {
        if (sense.Entry.Guid != entryId) throw ParentMismatchException.ForType<Sense>(sense.Guid, entryId, sense.Entry.Guid);
    }

    public Task<Sense> CreateSense(Guid entryId, Sense sense, BetweenPosition? between = null)
    {
        if (sense.Id == default) sense.Id = Guid.NewGuid();
        if (!EntriesRepository.TryGetObject(entryId, out var lexEntry))
            throw new InvalidOperationException("Entry not found");
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Create Sense",
            "Remove sense",
            Cache.ServiceLocator.ActionHandler,
            () => CreateSense(lexEntry, sense, between));
        return Task.FromResult(FromLexSense(SenseRepository.GetObject(sense.Id)));
    }

    public Task<Sense> UpdateSense(Guid entryId, Guid senseId, UpdateObjectInput<Sense> update)
    {
        var lexSense = SenseRepository.GetObject(senseId);
        ValidateOwnership(entryId, lexSense);
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Update Sense",
            "Revert sense",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var updateProxy = new UpdateSenseProxy(lexSense, this);
                update.Apply(updateProxy);
            });
        return Task.FromResult(FromLexSense(lexSense));
    }

    public async Task<Sense> UpdateSense(Guid entryId, Sense before, Sense after, IMiniLcmApi? api = null)
    {
        var lexSense = SenseRepository.GetObject(after.Id);
        ValidateOwnership(entryId, lexSense);
        await Cache.DoUsingNewOrCurrentUOW("Update Sense",
            "Revert Sense",
            async () =>
            {
                await SenseSync.Sync(entryId, before, after, api ?? this,
                    SyncContext.For(before, after, deferDeletes: false));
            });
        return await GetSense(entryId, after.Id) ?? throw NotFoundException.ForType<Sense>(after.Id);
    }

    // repositioning and re-parenting are the same operation here: inserting into an LCM owning
    // sequence moves the sense out of whatever entry currently owns it, so a plain reorder needs the ownership guard
    public Task MoveSense(Guid entryId, Guid senseId, BetweenPosition between, MoveKind kind = MoveKind.Reorder)
    {
        if (!EntriesRepository.TryGetObject(entryId, out var lexEntry))
            throw new InvalidOperationException("Entry not found");
        if (!SenseRepository.TryGetObject(senseId, out var lexSense))
            throw new InvalidOperationException("Sense not found");
        if (kind == MoveKind.Reorder) ValidateOwnership(entryId, lexSense);

        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Move Sense",
            "Move Sense back",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                InsertSense(lexEntry, lexSense, between);
            });
        return Task.CompletedTask;
    }

    public Task AddSemanticDomainToSense(Guid senseId, SemanticDomain semanticDomain)
    {
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Add Semantic Domain to Sense",
            "Remove Semantic Domain from Sense",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var lexSense = SenseRepository.GetObject(senseId);
                lexSense.SemanticDomainsRC.Add(GetLcmSemanticDomain(semanticDomain.Id));
            });
        return Task.CompletedTask;
    }

    public Task RemoveSemanticDomainFromSense(Guid senseId, Guid semanticDomainId)
    {
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Remove Semantic Domain from Sense",
            "Add Semantic Domain to Sense",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                if (!SenseRepository.TryGetObject(senseId, out var lexSense)) return;
                var semanticDomain = lexSense.SemanticDomainsRC.FirstOrDefault(sd => sd.Guid == semanticDomainId);
                if (semanticDomain is not null) lexSense.SemanticDomainsRC.Remove(semanticDomain);
            });
        return Task.CompletedTask;
    }

    public Task SetSensePartOfSpeech(Guid senseId, Guid? partOfSpeechId)
    {
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Set Sense Part Of Speech",
            "Revert Sense Part Of Speech",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var lexSense = SenseRepository.GetObject(senseId);
                SetSensePartOfSpeech(lexSense, partOfSpeechId);
            });
        return Task.CompletedTask;
    }

    private void SetSensePartOfSpeech(ILexSense lexSense, Guid? partOfSpeechId)
    {
        if (partOfSpeechId.HasValue)
        {
            if (!PartOfSpeechRepository.TryGetObject(partOfSpeechId.Value, out var partOfSpeech))
                throw new InvalidOperationException($"Part of speech not found ({partOfSpeechId.Value})");
            if (PredictableIds)
            {
                lexSense.SetOwnPartOfSpeech(partOfSpeech);
            }
            else if (lexSense.MorphoSyntaxAnalysisRA == null)
            {
                lexSense.SandboxMSA = SandboxGenericMSA.Create(lexSense.GetDesiredMsaType(), partOfSpeech);
            }
            else
            {
                lexSense.MorphoSyntaxAnalysisRA.SetMsaPartOfSpeech(partOfSpeech);
            }
        }
        else if (PredictableIds)
        {
            lexSense.SetOwnPartOfSpeech(null);
        }
        else
        {
            // if it's null already (?.), do nothing
            lexSense.MorphoSyntaxAnalysisRA?.SetMsaPartOfSpeech(null);
        }
    }

    public Task DeleteSense(Guid entryId, Guid senseId)
    {
        if (!SenseRepository.TryGetObject(senseId, out var lexSense)) return Task.CompletedTask;
        ValidateOwnership(entryId, lexSense);
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Delete Sense",
            "Revert delete",
            Cache.ServiceLocator.ActionHandler,
            () => lexSense.Delete());
        return Task.CompletedTask;
    }

    public Task<ExampleSentence?> GetExampleSentence(Guid entryId, Guid senseId, Guid id)
    {
        if (!ExampleSentenceRepository.TryGetObject(id, out var lcmExampleSentence))
            return Task.FromResult<ExampleSentence?>(null);
        ValidateOwnership(entryId, senseId, lcmExampleSentence);
        return Task.FromResult<ExampleSentence?>(FromLexExampleSentence(senseId, lcmExampleSentence));
    }

    private void ValidateOwnership(Guid entryId, Guid senseId, ILexExampleSentence exampleSentence)
    {
        if (exampleSentence.Owner is not ILexSense sense || sense.Guid != senseId)
            throw ParentMismatchException.ForType<ExampleSentence>(exampleSentence.Guid, senseId, exampleSentence.Owner.Guid);
        ValidateOwnership(entryId, sense);
    }

    internal void CreateExampleSentence(ILexSense lexSense, ExampleSentence exampleSentence, BetweenPosition? between = null)
    {
        if (exampleSentence.Id == default) exampleSentence.Id = Guid.NewGuid();
        var lexExampleSentence = LexExampleSentenceFactory.Create(exampleSentence.Id);
        InsertExampleSentence(lexSense, lexExampleSentence, between);
        UpdateLcmMultiString(lexExampleSentence.Example, exampleSentence.Sentence);
        foreach (var translation in exampleSentence.Translations)
        {
            CreateExampleSentenceTranslation(lexExampleSentence, translation);
        }
        lexExampleSentence.Reference = exampleSentence.Reference is null
            ? null
            : RichTextMapping.ToTsString(exampleSentence.Reference, id => GetWritingSystemHandle(id));
    }

    internal ICmTranslation CreateExampleSentenceTranslation(ILexExampleSentence parent, Translation translation)
    {
        if (translation.Id == default) translation.Id = Guid.NewGuid();
        var freeTranslationType = CmPossibilityRepository.GetObject(CmPossibilityTags.kguidTranFreeTranslation);
        var cmTranslation = CmTranslationFactory.Create(parent, freeTranslationType, translation.Id);
        UpdateLcmMultiString(cmTranslation.Translation, translation.Text);
        return cmTranslation;
    }

    public Task<ExampleSentence> CreateExampleSentence(Guid entryId, Guid senseId, ExampleSentence exampleSentence, BetweenPosition? between = null)
    {
        if (exampleSentence.Id == default) exampleSentence.Id = Guid.NewGuid();
        if (!SenseRepository.TryGetObject(senseId, out var lexSense))
            throw new InvalidOperationException("Sense not found");
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Create Example Sentence",
            "Remove example sentence",
            Cache.ServiceLocator.ActionHandler,
            () => CreateExampleSentence(lexSense, exampleSentence, between));
        return Task.FromResult<ExampleSentence>(
            FromLexExampleSentence(senseId, ExampleSentenceRepository.GetObject(exampleSentence.Id)));
    }

    public Task<ExampleSentence> UpdateExampleSentence(Guid entryId,
        Guid senseId,
        Guid exampleSentenceId,
        UpdateObjectInput<ExampleSentence> update)
    {
        var lexExampleSentence = ExampleSentenceRepository.GetObject(exampleSentenceId);
        ValidateOwnership(lexExampleSentence, entryId, senseId);
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Update Example Sentence",
            "Revert example sentence",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var updateProxy = new UpdateExampleSentenceProxy(lexExampleSentence, this);
                update.Apply(updateProxy);
            });
        return Task.FromResult<ExampleSentence>(FromLexExampleSentence(senseId, lexExampleSentence));
    }

    public async Task<ExampleSentence> UpdateExampleSentence(Guid entryId,
        Guid senseId,
        ExampleSentence before,
        ExampleSentence after,
        IMiniLcmApi? api = null)
    {
        await Cache.DoUsingNewOrCurrentUOW("Update Example Sentence",
            "Revert Example Sentence",
            async () =>
            {
                await ExampleSentenceSync.Sync(entryId, senseId, before, after, api ?? this);
            });
        return await GetExampleSentence(entryId, senseId, after.Id) ?? throw new NullReferenceException("unable to find example sentence with id " + after.Id);
    }

    // see MoveSense: the insert re-parents
    public Task MoveExampleSentence(Guid entryId, Guid senseId, Guid exampleSentenceId, BetweenPosition between, MoveKind kind = MoveKind.Reorder)
    {
        if (!SenseRepository.TryGetObject(senseId, out var lexSense))
            throw new InvalidOperationException("Sense not found");
        if (!ExampleSentenceRepository.TryGetObject(exampleSentenceId, out var lexExample))
            throw new InvalidOperationException("Example sentence not found");
        ValidateOwnership(entryId, lexSense);
        if (kind == MoveKind.Reorder) ValidateOwnership(entryId, senseId, lexExample);

        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Move Example sentence",
            "Move Example sentence back",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                InsertExampleSentence(lexSense, lexExample, between);
            });
        return Task.CompletedTask;
    }

    public Task DeleteExampleSentence(Guid entryId, Guid senseId, Guid exampleSentenceId)
    {
        if (!ExampleSentenceRepository.TryGetObject(exampleSentenceId, out var lexExampleSentence)) return Task.CompletedTask;
        ValidateOwnership(lexExampleSentence, entryId, senseId);
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Delete Example Sentence",
            "Revert delete",
            Cache.ServiceLocator.ActionHandler,
            () => lexExampleSentence.Delete());
        return Task.CompletedTask;
    }

    public Task AddTranslation(Guid entryId, Guid senseId, Guid exampleSentenceId, Translation translation)
    {
        var lexExampleSentence = ExampleSentenceRepository.GetObject(exampleSentenceId);
        ValidateOwnership(lexExampleSentence, entryId, senseId);
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Add Translation",
            "Revert add",
            Cache.ServiceLocator.ActionHandler,
            () => CreateExampleSentenceTranslation(lexExampleSentence, translation));
        return Task.CompletedTask;
    }

    public Task RemoveTranslation(Guid entryId, Guid senseId, Guid exampleSentenceId, Guid translationId)
    {
        if (!ExampleSentenceRepository.TryGetObject(exampleSentenceId, out var lexExampleSentence)) return Task.CompletedTask;
        ValidateOwnership(lexExampleSentence, entryId, senseId);
        var translation = lexExampleSentence.TranslationsOC.FirstOrDefault(t => t.Guid == translationId);
        if (translation is null) return Task.CompletedTask;
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Remove Translation",
            "Revert remove",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                translation.Delete();
            });
        return Task.CompletedTask;
    }

    public Task UpdateTranslation(Guid entryId,
        Guid senseId,
        Guid exampleSentenceId,
        Guid translationId,
        UpdateObjectInput<Translation> update)
    {
        var lexExampleSentence = ExampleSentenceRepository.GetObject(exampleSentenceId);
        ValidateOwnership(lexExampleSentence, entryId, senseId);
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Update Translation",
            "Revert update",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var translation = lexExampleSentence.TranslationsOC.First(t => t.Guid == translationId);
                var translationProxy = new UpdateTranslationProxy(translation, this);
                update.Apply(translationProxy);
            });
        return Task.CompletedTask;
    }

    private static void ValidateOwnership(ILexExampleSentence lexExampleSentence, Guid entryId, Guid senseId)
    {
        //todo the owner many not be a sense, but could be something owned by the sense.
        if (lexExampleSentence.Owner is ILexSense sense)
        {
            if (sense.Guid != senseId) throw ParentMismatchException.ForType<ExampleSentence>(lexExampleSentence.Guid, senseId, sense.Guid);
            if (sense.Entry.Guid != entryId) throw ParentMismatchException.ForType<Sense>(sense.Guid, entryId, sense.Entry.Guid);
        }
        else
        {
            throw new InvalidOperationException("Example sentence does not belong to sense, it belongs to a " +
                                                lexExampleSentence.Owner.ClassName);
        }
    }

    private static void ValidateOwnership(ICmPicture lcmPicture, Guid entryId, Guid senseId)
    {
        if (lcmPicture.Owner is ILexSense sense)
        {
            if (sense.Guid != senseId) throw ParentMismatchException.ForType<Picture>(lcmPicture.Guid, senseId, sense.Guid);
            if (sense.Entry.Guid != entryId) throw ParentMismatchException.ForType<Sense>(sense.Guid, entryId, sense.Entry.Guid);
        }
        else
        {
            throw new InvalidOperationException("Picture does not belong to sense, it belongs to a " +
                                                lcmPicture.Owner.ClassName);
        }
    }

    internal void InsertPicture(ILexSense lexSense, ICmPicture lcmPicture, BetweenPosition? between = null)
    {
        var previousPictureId = between?.Previous;
        var nextPictureId = between?.Next;

        var previousPicture = previousPictureId.HasValue ? lexSense.PicturesOS.FirstOrDefault(s => s.Guid == previousPictureId) : null;
        if (previousPicture is not null)
        {
            var insertI = lexSense.PicturesOS.IndexOf(previousPicture) + 1;
            // ILcmOwningSequence treats an insert as a move if the item is already in it
            lexSense.PicturesOS.Insert(insertI, lcmPicture);
            return;
        }

        var nextPicture = nextPictureId.HasValue ? lexSense.PicturesOS.FirstOrDefault(s => s.Guid == nextPictureId) : null;
        if (nextPicture is not null)
        {
            var insertI = lexSense.PicturesOS.IndexOf(nextPicture);
            // ILcmOwningSequence treats an insert as a move if the item is already in it
            lexSense.PicturesOS.Insert(insertI, lcmPicture);
            return;
        }

        lexSense.PicturesOS.Add(lcmPicture);
    }

    public Task<Picture?> GetPicture(Guid entryId, Guid senseId, Guid id)
    {
        PictureRepository.TryGetObject(id, out var lcmPicture);
        if (lcmPicture is not null) ValidateOwnership(lcmPicture, entryId, senseId);
        return Task.FromResult(lcmPicture is null ? null : FromLcmPicture(senseId, lcmPicture));
    }

    internal void CreatePicture(ILexSense lexSense, Picture picture, BetweenPosition? between = null)
    {
        if (picture.Id == default) picture.Id = Guid.NewGuid();
        var lcmPicture = LcmPictureFactory.Create(picture.Id);
        UpdateLcmMultiString(lcmPicture.Caption, picture.Caption);
        SetLcmPictureFile(lcmPicture, picture.MediaUri);
        InsertPicture(lexSense, lcmPicture, between);
    }

    internal void SetLcmPictureFile(ICmPicture lcmPicture, MediaUri mediaUri)
    {
        if (mediaUri == MediaUri.NotFound) return;
        var fullPath = mediaAdapter.PathFromMediaUri(mediaUri, Cache);
        if (fullPath is null) return;
        // Passing 0 as writing system to UpdatePicture means "don't update caption, only file"
        lcmPicture.UpdatePicture(fullPath, null, CmFolderTags.LocalPictures, 0);
    }

    public Task<Picture> CreatePicture(Guid entryId, Guid senseId, Picture picture, BetweenPosition? between = null)
    {
        if (picture.Id == default) picture.Id = Guid.NewGuid();
        if (!SenseRepository.TryGetObject(senseId, out var lexSense))
            throw new InvalidOperationException("Sense not found");
        ValidateOwnership(entryId, lexSense);
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Create picture",
            "Remove picture",
            Cache.ServiceLocator.ActionHandler,
            () => CreatePicture(lexSense, picture, between));
        return Task.FromResult(
            FromLcmPicture(senseId, PictureRepository.GetObject(picture.Id)));
    }

    public Task<Picture> UpdatePicture(Guid entryId,
        Guid senseId,
        Guid pictureId,
        UpdateObjectInput<Picture> update)
    {
        var lcmPicture = PictureRepository.GetObject(pictureId);
        ValidateOwnership(lcmPicture, entryId, senseId);
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Update picture",
            "Revert picture",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                var updateProxy = new UpdatePictureProxy(lcmPicture, this);
                update.Apply(updateProxy);
            });
        return Task.FromResult(FromLcmPicture(senseId, lcmPicture));
    }

    public async Task<Picture> UpdatePicture(Guid entryId,
        Guid senseId,
        Picture before,
        Picture after,
        IMiniLcmApi? api = null)
    {
        await Cache.DoUsingNewOrCurrentUOW("Update picture",
            "Revert picture",
            async () =>
            {
                await PictureSync.Sync(entryId, senseId, before, after, api ?? this);
            });
        return await GetPicture(entryId, senseId, after.Id) ?? throw new NullReferenceException("unable to find picture with id " + after.Id);
    }

    // see MoveSense: the insert re-parents
    public Task MovePicture(Guid entryId, Guid senseId, Guid pictureId, BetweenPosition between, MoveKind kind = MoveKind.Reorder)
    {
        if (!EntriesRepository.TryGetObject(entryId, out var lexEntry))
            throw new InvalidOperationException("Entry not found");
        if (!SenseRepository.TryGetObject(senseId, out var lexSense))
            throw new InvalidOperationException("Sense not found");
        if (!PictureRepository.TryGetObject(pictureId, out var lcmPicture))
            throw new InvalidOperationException("Picture not found");

        ValidateOwnership(entryId, lexSense);
        if (kind == MoveKind.Reorder) ValidateOwnership(lcmPicture, entryId, senseId);

        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Move picture",
            "Move picture back",
            Cache.ServiceLocator.ActionHandler,
            () =>
            {
                InsertPicture(lexSense, lcmPicture, between);
            });
        return Task.CompletedTask;
    }

    public Task DeletePicture(Guid entryId, Guid senseId, Guid pictureId)
    {
        if (!PictureRepository.TryGetObject(pictureId, out var lcmPicture)) return Task.CompletedTask;
        ValidateOwnership(lcmPicture, entryId, senseId);
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Delete picture",
            "Revert delete",
            Cache.ServiceLocator.ActionHandler,
            () => lcmPicture.Delete());
        return Task.CompletedTask;
    }

    public Task<ReadFileResponse> GetFileStream(MediaUri mediaUri, bool downloadIfMissing = true)
    {
        if (mediaUri == MediaUri.NotFound) return Task.FromResult(new ReadFileResponse(ReadFileResult.NotFound));
        var pathFromMediaUri = mediaAdapter.PathFromMediaUri(mediaUri, Cache);
        if (pathFromMediaUri is not {Length: > 0}) return Task.FromResult(new ReadFileResponse(ReadFileResult.NotFound));
        var fullPath = Path.Combine(Cache.LangProject.LinkedFilesRootDir, pathFromMediaUri);
        if (!File.Exists(fullPath)) return Task.FromResult(new ReadFileResponse(ReadFileResult.NotFound));
        return Task.FromResult(new ReadFileResponse(File.OpenRead(fullPath), Path.GetFileName(fullPath)));
    }

    public async Task<UploadFileResponse> SaveFile(Stream stream, LcmFileMetadata metadata)
    {
        if (stream.SafeLength() > MediaFile.MaxFileSize) return new UploadFileResponse(UploadFileResult.TooBig);
        // NFC like FLEx names recordings; LCM still stores the reference as NFD, which LocalMediaAdapter resolves like FLEx.
        // https://github.com/sillsdev/FieldWorks/blob/aa84a72144ba/Src/Common/Controls/Widgets/LabeledMultiStringView.cs#L431-L432
        var fileName = Path.GetFileName(metadata.Filename).Normalize(NormalizationForm.FormC);
        var fullPath = Path.Combine(Cache.LangProject.LinkedFilesRootDir, TypeToLinkedFolder(metadata.MimeType), fileName);
        var directory = Path.GetDirectoryName(fullPath);
        if (directory is not null)
        {
            try
            {
                Directory.CreateDirectory(directory);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to create directory {Directory} for file {Filename}", directory, metadata.Filename);
                return new UploadFileResponse($"Failed to create directory: {ex.Message}");
            }
        }

        string? tempPath = null;
        try
        {
            // A file with the same name is only the same file if the bytes match; otherwise (two phones'
            // IMG_0001.jpg) save this one under a free name.
            tempPath = await LocalMediaFiles.CopyToTempFile(stream);
            var copy = LocalMediaFiles.ExistingCopies(tempPath, fullPath).FirstOrDefault();
            if (copy is not null)
                return new UploadFileResponse(mediaAdapter.MediaUriFromPath(copy, Cache), savedToLexbox: false, newResource: false);
            var savedPath = LocalMediaFiles.MoveToFreePath(tempPath, fullPath);
            return new UploadFileResponse(mediaAdapter.MediaUriFromPath(savedPath, Cache), savedToLexbox: false, newResource: true);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to save file {Filename} to {Path}", metadata.Filename, fullPath);
            return new UploadFileResponse($"Failed to save file: {ex.Message}");
        }
        finally
        {
            if (tempPath is not null) LocalMediaFiles.DeleteIfExists(tempPath);
        }
    }

    #region Submit (result-less write variants)
    // Nothing to skip here: liblcm holds the object already, and a genuinely missing one should still throw.
    public async Task SubmitUpdateEntry(Guid id, UpdateObjectInput<Entry> update) => await UpdateEntry(id, update);
    public async Task SubmitCreateComplexFormComponent(ComplexFormComponent complexFormComponent, BetweenPosition<ComplexFormComponent>? position = null) => await CreateComplexFormComponent(complexFormComponent, position);
    public async Task SubmitMoveComplexFormComponent(ComplexFormComponent complexFormComponent, BetweenPosition<ComplexFormComponent> between) => await MoveComplexFormComponent(complexFormComponent, between);
    public async Task SubmitCreateSense(Guid entryId, Sense sense, BetweenPosition? position = null) => await CreateSense(entryId, sense, position);
    public async Task SubmitMoveSense(Guid entryId, Guid senseId, BetweenPosition position, MoveKind kind = MoveKind.Reorder) => await MoveSense(entryId, senseId, position, kind);
    public async Task SubmitUpdateSense(Guid entryId, Guid senseId, UpdateObjectInput<Sense> update) => await UpdateSense(entryId, senseId, update);
    public async Task SubmitCreateExampleSentence(Guid entryId, Guid senseId, ExampleSentence exampleSentence, BetweenPosition? position = null) => await CreateExampleSentence(entryId, senseId, exampleSentence, position);
    public async Task SubmitMoveExampleSentence(Guid entryId, Guid senseId, Guid exampleSentenceId, BetweenPosition position, MoveKind kind = MoveKind.Reorder) => await MoveExampleSentence(entryId, senseId, exampleSentenceId, position, kind);
    public async Task SubmitUpdateExampleSentence(Guid entryId, Guid senseId, Guid exampleSentenceId, UpdateObjectInput<ExampleSentence> update) => await UpdateExampleSentence(entryId, senseId, exampleSentenceId, update);
    public async Task SubmitUpdatePartOfSpeech(Guid id, UpdateObjectInput<PartOfSpeech> update) => await UpdatePartOfSpeech(id, update);
    public async Task SubmitUpdatePicture(Guid entryId, Guid senseId, Guid pictureId, UpdateObjectInput<Picture> update) => await UpdatePicture(entryId, senseId, pictureId, update);
    public async Task SubmitCreatePicture(Guid entryId, Guid senseId, Picture picture, BetweenPosition? position = null) => await CreatePicture(entryId, senseId, picture, position);
    public async Task SubmitMovePicture(Guid entryId, Guid senseId, Guid pictureId, BetweenPosition position, MoveKind kind = MoveKind.Reorder) => await MovePicture(entryId, senseId, pictureId, position, kind);
    public async Task SubmitUpdatePublication(Guid id, UpdateObjectInput<Publication> update) => await UpdatePublication(id, update);
    public async Task SubmitUpdateSemanticDomain(Guid id, UpdateObjectInput<SemanticDomain> update) => await UpdateSemanticDomain(id, update);
    public async Task SubmitUpdateComplexFormType(Guid id, UpdateObjectInput<ComplexFormType> update) => await UpdateComplexFormType(id, update);
    #endregion

    private string TypeToLinkedFolder(string mimeType)
    {
        return mimeType switch
        {
            { } s when s.StartsWith("audio/") => AudioVisualFolder,
            { } s when s.StartsWith("video/") => AudioVisualFolder,
            { } s when s.StartsWith("image/") => PicturesFolder,
            _ => "Others"
        };
    }
}
