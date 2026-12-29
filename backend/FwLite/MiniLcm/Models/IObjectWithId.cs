using System.Text.Json.Serialization;

namespace MiniLcm.Models;

// The FLEx API returns subclasses (FwEntry, ...), which are written as the type they extend.
[JsonPolymorphic(UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FallBackToNearestAncestor)]
[JsonDerivedType(typeof(Entry), nameof(Entry))]
[JsonDerivedType(typeof(Sense), nameof(Sense))]
[JsonDerivedType(typeof(ExampleSentence), nameof(ExampleSentence))]
[JsonDerivedType(typeof(WritingSystem), nameof(WritingSystem))]
[JsonDerivedType(typeof(PartOfSpeech), nameof(PartOfSpeech))]
[JsonDerivedType(typeof(Publication), nameof(Publication))]
[JsonDerivedType(typeof(SemanticDomain), nameof(SemanticDomain))]
[JsonDerivedType(typeof(ComplexFormType), nameof(ComplexFormType))]
[JsonDerivedType(typeof(ComplexFormComponent), nameof(ComplexFormComponent))]
[JsonDerivedType(typeof(CustomView), nameof(CustomView))]
[JsonDerivedType(typeof(Plugin), nameof(Plugin))]
[JsonDerivedType(typeof(CommentThread), nameof(CommentThread))]
[JsonDerivedType(typeof(UserComment), nameof(UserComment))]
[JsonDerivedType(typeof(FieldWorks.FieldWorksData), nameof(FieldWorks.FieldWorksData))]
[JsonDerivedType(typeof(Lcm.LcmObject), nameof(Lcm.LcmObject))]
[JsonDerivedType(typeof(Lcm.LcmProjectInfo), nameof(Lcm.LcmProjectInfo))]
[JsonDerivedType(typeof(Lcm.GrammaticalInfo), nameof(Lcm.GrammaticalInfo))]
[JsonDerivedType(typeof(Lcm.Allomorph), nameof(Lcm.Allomorph))]
[JsonDerivedType(typeof(Lcm.EntryReference), nameof(Lcm.EntryReference))]
[JsonDerivedType(typeof(Lcm.Etymology), nameof(Lcm.Etymology))]
[JsonDerivedType(typeof(Lcm.Pronunciation), nameof(Lcm.Pronunciation))]
[JsonDerivedType(typeof(Lcm.PronunciationMedia), nameof(Lcm.PronunciationMedia))]
[JsonDerivedType(typeof(Lcm.ExtendedNote), nameof(Lcm.ExtendedNote))]
[JsonDerivedType(typeof(Lcm.ExtendedNoteExample), nameof(Lcm.ExtendedNoteExample))]
[JsonDerivedType(typeof(Lcm.ListItem), nameof(Lcm.ListItem))]
[JsonDerivedType(typeof(Lcm.ItemList), nameof(Lcm.ItemList))]
[JsonDerivedType(typeof(Lcm.LexicalRelation), nameof(Lcm.LexicalRelation))]
[JsonDerivedType(typeof(Lcm.ReversalIndex), nameof(Lcm.ReversalIndex))]
[JsonDerivedType(typeof(Lcm.ReversalEntry), nameof(Lcm.ReversalEntry))]
[JsonDerivedType(typeof(Lcm.LinkedFile), nameof(Lcm.LinkedFile))]
[JsonDerivedType(typeof(Lcm.LinkedFileFolder), nameof(Lcm.LinkedFileFolder))]
[JsonDerivedType(typeof(Lcm.NotebookRecord), nameof(Lcm.NotebookRecord))]
[JsonDerivedType(typeof(Lcm.NotebookParticipants), nameof(Lcm.NotebookParticipants))]
[JsonDerivedType(typeof(MorphType), nameof(MorphType))]
public interface IObjectWithId
{
    public Guid Id { get; }
    public DateTimeOffset? DeletedAt { get; set; }

    public Guid[] GetReferences();

    public void RemoveReference(Guid id, DateTimeOffset time);

    public IObjectWithId Copy();
}

public interface IObjectWithId<TSelf> : IObjectWithId where TSelf : IObjectWithId
{
    IObjectWithId IObjectWithId.Copy() => Copy();
    new TSelf Copy();
}
