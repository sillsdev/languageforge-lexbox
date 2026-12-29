using SIL.LCModel;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Core.KernelInterfaces;
using SIL.LCModel.DomainServices;
using SIL.LCModel.Infrastructure;
using UUIDNext;

namespace FwDataMiniLcmBridge.Api;

/// <summary>
/// Changes the grammatical info (MSA) of one sense, when other senses of the entry can have the same one. An MSA this has to
/// make gets the same id wherever that happens, so two devices that do it at the same time make one object.
/// </summary>
internal static class SharedMsaExtensions
{
    private static readonly Guid MsaIdNamespace = new("0f3f1b52-6a51-4a0c-8a43-5d6f2f4d9a57");

    /// <summary>Other senses keep their part of speech, and the sense keeps what else its MSA says as far as it still fits.</summary>
    public static void SetOwnPartOfSpeech(this ILexSense sense, IPartOfSpeech? partOfSpeech)
    {
        var old = sense.MorphoSyntaxAnalysisRA;
        if (old is null)
        {
            if (partOfSpeech is not null) sense.MorphoSyntaxAnalysisRA = FindOrCreate(sense, partOfSpeech);
            return;
        }
        if (old.GetPartOfSpeech() == partOfSpeech) return;
        if (old.Owner == sense.Entry && !OtherSensesWith(old, sense).Any())
        {
            old.SetMsaPartOfSpeech(partOfSpeech);
            return;
        }
        UseCopy(sense, old, copy => copy.SetMsaPartOfSpeech(partOfSpeech), partOfSpeech?.Guid);
    }

    /// <summary>
    /// liblcm expects that a sense's MSA is owned by the same entry, but someone can have moved the sense in FW Lite, which
    /// doesn't know about MSAs.
    /// </summary>
    public static void EnsureOwnEntryHasMsa(this ILexSense sense)
    {
        if (sense.MorphoSyntaxAnalysisRA is { } old && old.Owner != sense.Entry) UseCopy(sense, old, _ => { }, old.GetPartOfSpeechId());
    }

    public static void DeleteIfUnused(this IMoMorphSynAnalysis msa)
    {
        // CanDelete only knows about the senses of the entry that owns it
        if (msa is { IsValidObject: true, CanDelete: true, Owner: ILexEntry entry } && !OtherSensesWith(msa, null).Any()) entry.MorphoSyntaxAnalysesOC.Remove(msa);
    }

    /// <summary>Also those in other entries. That happens in real projects, although liblcm doesn't expect it.</summary>
    private static IEnumerable<ILexSense> OtherSensesWith(IMoMorphSynAnalysis msa, ILexSense? sense) =>
        msa.ReferringObjects.OfType<ILexSense>().Where(other => other != sense && other.MorphoSyntaxAnalysisRA == msa);

    private static void UseCopy(ILexSense sense, IMoMorphSynAnalysis old, Action<IMoMorphSynAnalysis> change, Guid? partOfSpeechId)
    {
        var entry = sense.Entry;
        var copy = Create(entry, old.ClassID, $"{old.Guid}/{entry.Guid}/{partOfSpeechId}");
        CopyFields(old, copy);
        change(copy);
        if (entry.MorphoSyntaxAnalysesOC.FirstOrDefault(msa => msa != copy && msa != old && HasSameContent(msa, copy)) is { } existing)
        {
            entry.MorphoSyntaxAnalysesOC.Remove(copy);
            copy = existing;
        }
        // This also changes the analyses of texts that use the sense, and deletes the old one if no sense of its owner uses it. For that
        // liblcm takes it out of the sense's entry. So for a moment it has to be in an entry with a sense that uses it, or else in
        // the sense's own.
        var owner = (ILexEntry)old.Owner;
        var users = OtherSensesWith(old, sense).Select(other => other.Entry).ToList();
        var host = users.Count == 0 ? entry : users.Contains(owner) ? owner : users[0];
        if (host != owner) host.MorphoSyntaxAnalysesOC.Add(old);
        sense.MorphoSyntaxAnalysisRA = copy;
        if (host != owner && old.IsValidObject) owner.MorphoSyntaxAnalysesOC.Add(old);
    }

    private static IMoMorphSynAnalysis FindOrCreate(ILexSense sense, IPartOfSpeech partOfSpeech)
    {
        var entry = sense.Entry;
        var type = sense.GetDesiredMsaType();
        var wanted = SandboxGenericMSA.Create(type, partOfSpeech);
        // A derivation step can't be compared
        var existing = entry.MorphoSyntaxAnalysesOC.FirstOrDefault(msa => msa is not IMoDerivStepMsa && msa.EqualsMsa(wanted));
        if (existing is not null) return existing;
        var classId = type switch
        {
            MsaType.kInfl => MoInflAffMsaTags.kClassId,
            MsaType.kDeriv => MoDerivAffMsaTags.kClassId,
            MsaType.kUnclassified => MoUnclassifiedAffixMsaTags.kClassId,
            _ => MoStemMsaTags.kClassId,
        };
        var created = Create(entry, classId, $"{entry.Guid}/{classId}/{partOfSpeech.Guid}");
        created.SetMsaPartOfSpeech(partOfSpeech);
        return created;
    }

    private static bool HasSameContent(IMoMorphSynAnalysis one, IMoMorphSynAnalysis two) =>
        one.ClassID == two.ClassID && one is not IMoDerivStepMsa && one.EqualsMsa(two);

    private static IMoMorphSynAnalysis Create(ILexEntry entry, int classId, string idSource)
    {
        var id = Uuid.NewNameBased(MsaIdNamespace, idSource);
        IMoMorphSynAnalysis msa = classId switch
        {
            MoStemMsaTags.kClassId => New<IMoStemMsa, IMoStemMsaFactory>(),
            MoInflAffMsaTags.kClassId => New<IMoInflAffMsa, IMoInflAffMsaFactory>(),
            MoDerivAffMsaTags.kClassId => New<IMoDerivAffMsa, IMoDerivAffMsaFactory>(),
            MoDerivStepMsaTags.kClassId => New<IMoDerivStepMsa, IMoDerivStepMsaFactory>(),
            MoUnclassifiedAffixMsaTags.kClassId => New<IMoUnclassifiedAffixMsa, IMoUnclassifiedAffixMsaFactory>(),
            _ => throw new NotSupportedException($"Unknown type of MSA: {classId}"),
        };
        entry.MorphoSyntaxAnalysesOC.Add(msa);
        return msa;

        T New<T, TFactory>() where T : ICmObject where TFactory : ILcmFactory<T>
        {
            var factory = entry.Cache.ServiceLocator.GetInstance<TFactory>();
            // It can have been changed since then
            return entry.Cache.ServiceLocator.ObjectRepository.IsValidObjectId(id) ? factory.Create() : factory.Create(id);
        }
    }

    private static void CopyFields(IMoMorphSynAnalysis source, IMoMorphSynAnalysis copy)
    {
        var data = source.Cache.DomainDataByFlid;
        var metadata = source.Cache.ServiceLocator.GetInstance<IFwMetaDataCacheManaged>();
        foreach (var field in metadata.GetFields(source.ClassID, true, (int)CellarPropertyTypeFilter.All))
        {
            // The first ones are those of every object, like its owner
            if (field < 200 || metadata.get_IsVirtual(field)) continue;
            var type = (CellarPropertyType)metadata.GetFieldType(field);
            switch (type)
            {
                case CellarPropertyType.ReferenceAtomic:
                    if (data.get_ObjectProp(source.Hvo, field) is var target and not 0) data.SetObjProp(copy.Hvo, field, target);
                    break;
                case CellarPropertyType.ReferenceCollection or CellarPropertyType.ReferenceSequence:
                    var targets = Enumerable.Range(0, data.get_VecSize(source.Hvo, field)).Select(i => data.get_VecItem(source.Hvo, field, i)).ToArray();
                    if (targets.Length > 0) data.Replace(copy.Hvo, field, 0, 0, targets, targets.Length);
                    break;
                case CellarPropertyType.Unicode:
                    if (data.get_UnicodeProp(source.Hvo, field) is { Length: > 0 } text) data.SetUnicode(copy.Hvo, field, text, text.Length);
                    break;
                case CellarPropertyType.OwningAtomic:
                    if (data.get_ObjectProp(source.Hvo, field) is not (var owned and not 0)) break;
                    var features = (IFsFeatStruc)source.Cache.ServiceLocator.GetObject(owned);
                    // It has to have an owner before it can be filled
                    var newId = data.MakeNewObject(FsFeatStrucTags.kClassId, copy.Hvo, field, -2);
                    features.SetCloneProperties(source.Cache.ServiceLocator.GetObject(newId));
                    break;
                default: throw new NotSupportedException($"An MSA has a field of type {type}, which can't be copied yet");
            }
        }
    }
}
