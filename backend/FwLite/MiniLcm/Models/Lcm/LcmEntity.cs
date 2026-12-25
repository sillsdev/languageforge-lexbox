using UUIDNext;

namespace MiniLcm.Models.Lcm;

/// <summary>
/// An object of a FLEx project that FW Lite has no entity for. FW Lite only passes it on. The fields are in
/// <see cref="Details"/>. Only used in a project that liblcm opens straight from CRDT, see backend/FwLite/LcmStore/README.md.
/// </summary>
public interface ILcmEntity : IObjectWithId
{
    new Guid Id { get; set; }
    /// <summary>The id of the FLEx object, which <see cref="IObjectWithId.Id"/> can't be if another entity can have it.</summary>
    Guid ObjectId { get; }
    /// <summary>The class in the LCM model. It never changes.</summary>
    string ClassName { get; set; }
    /// <summary>The FLEx object this one is in. Only a list can be in none.</summary>
    Guid? OwnerId { get; set; }
    string? OwnerField { get; set; }
    LcmFieldKind OwnerKind { get; set; }
    /// <summary>The place among the others in the same field, if that has an order.</summary>
    double OwnerOrder { get; set; }
    LcmDetails Details { get; set; }
}

public abstract class LcmEntity<TSelf, TDetails> : IObjectWithId<TSelf>, ILcmEntity
    where TSelf : LcmEntity<TSelf, TDetails>, new()
    where TDetails : LcmDetails, new()
{
    public Guid Id { get; set; }
    Guid ILcmEntity.ObjectId => Id;
    public string ClassName { get; set; } = "";
    public Guid? OwnerId { get; set; }
    public string? OwnerField { get; set; }
    public LcmFieldKind OwnerKind { get; set; }
    public double OwnerOrder { get; set; }
    public TDetails Details { get; set; } = new();
    LcmDetails ILcmEntity.Details { get => Details; set => Details = (TDetails)value; }
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>
    /// None, on purpose. References to something that isn't there any more are left out when liblcm reads the project. When
    /// entries are merged in FLEx, this moves and its old entry is deleted, which must not delete this too.
    /// </summary>
    public Guid[] GetReferences() => [];

    public void RemoveReference(Guid id, DateTimeOffset time)
    {
    }

    public virtual TSelf Copy()
    {
        return new TSelf
        {
            Id = Id,
            ClassName = ClassName,
            OwnerId = OwnerId,
            OwnerField = OwnerField,
            OwnerKind = OwnerKind,
            OwnerOrder = OwnerOrder,
            Details = (TDetails)Details.DeepCopy(),
            DeletedAt = DeletedAt,
        };
    }
}

/// <summary>For a FLEx object that another entity can have the id of, so this one needs an id of its own.</summary>
public abstract class LcmEntityWithOwnId<TSelf, TDetails> : LcmEntity<TSelf, TDetails>, ILcmEntity
    where TSelf : LcmEntityWithOwnId<TSelf, TDetails>, new()
    where TDetails : LcmDetails, new()
{
    private static readonly Guid Namespace = new("5d1c0c0e-3f0a-4c55-8a0c-7b7f2f1a9e42");

    public Guid ObjectId { get; set; }

    public static Guid IdFor(Guid objectId) => Uuid.NewNameBased(Namespace, objectId.ToString());

    public override TSelf Copy()
    {
        var copy = base.Copy();
        copy.ObjectId = ObjectId;
        return copy;
    }
}

/// <summary>
/// The grammatical info of one or more senses of an entry, which FLEx calls an MSA.
/// FW Lite only knows <see cref="Sense.PartOfSpeechId"/>. That one counts when the two don't agree, because released versions
/// of FW Lite change it without knowing about this. liblcm then finds or makes a GrammaticalInfo that does agree.
/// </summary>
public class GrammaticalInfo : LcmEntity<GrammaticalInfo, GrammaticalInfoDetails>
{
    public const string DerivationalAffix = "MoDerivAffMsa";

    /// <summary>The one a sense has in FW Lite.</summary>
    public Guid? GetPartOfSpeechId() => ClassName == DerivationalAffix ? Details.FromPartOfSpeechId : Details.PartOfSpeechId;
}

/// <summary>
/// The lexeme form or one of the other forms of an entry. The text of the lexeme form is only in <see cref="Entry.LexemeForm"/>.
/// </summary>
public class Allomorph : LcmEntity<Allomorph, AllomorphDetails>;

/// <summary>
/// What an entry is a complex form or a variant of. <see cref="Entry.Components"/> repeats what FW Lite knows of it.
/// </summary>
public class EntryReference : LcmEntity<EntryReference, EntryReferenceDetails>;

public class Etymology : LcmEntity<Etymology, EtymologyDetails>;

public class Pronunciation : LcmEntity<Pronunciation, PronunciationDetails>;

/// <summary>A recording of a pronunciation. The file itself is a <see cref="LinkedFile"/>.</summary>
public class PronunciationMedia : LcmEntity<PronunciationMedia, PronunciationMediaDetails>;

public class ExtendedNote : LcmEntity<ExtendedNote, ExtendedNoteDetails>;

/// <summary>An example in an <see cref="ExtendedNote"/>. FLEx can move it to the examples of the sense, where it is an <see cref="ExampleSentence"/>.</summary>
public class ExtendedNoteExample : LcmEntityWithOwnId<ExtendedNoteExample, ExtendedNoteExampleDetails>;

/// <summary>
/// An item of any of the project's lists, such as a semantic domain, a publication or a usage type. FW Lite's own entity, if
/// there is one, has the name and what else FW Lite knows. That isn't repeated here.
/// </summary>
public class ListItem : LcmEntityWithOwnId<ListItem, ListItemDetails>;

/// <summary>One of the project's lists.</summary>
public class ItemList : LcmEntity<ItemList, ItemListDetails>;

/// <summary>A lexical relation between entries or senses, such as a set of synonyms. Its type is the <see cref="ListItem"/> that owns it.</summary>
public class LexicalRelation : LcmEntity<LexicalRelation, LexicalRelationDetails>;

public class ReversalIndex : LcmEntity<ReversalIndex, ReversalIndexDetails>;

public class ReversalEntry : LcmEntity<ReversalEntry, ReversalEntryDetails>;

/// <summary>A picture or recording in the project's linked files.</summary>
public class LinkedFile : LcmEntity<LinkedFile, LinkedFileDetails>;

public class LinkedFileFolder : LcmEntity<LinkedFileFolder, LinkedFileFolderDetails>;

/// <summary>A record in the project's notebook. Its texts aren't here.</summary>
public class NotebookRecord : LcmEntity<NotebookRecord, NotebookRecordDetails>;

/// <summary>Who took part in what a <see cref="NotebookRecord"/> is about.</summary>
public class NotebookParticipants : LcmEntity<NotebookParticipants, NotebookParticipantsDetails>;
