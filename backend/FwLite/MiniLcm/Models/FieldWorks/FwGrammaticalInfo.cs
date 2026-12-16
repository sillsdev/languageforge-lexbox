namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// A sense's grammatical info as FLEx stores it (an MSA): its kind and the parts of speech and slots that kind has.
/// MiniLcm's Sense keeps only the part of speech. Senses of an entry that share an MSA have the same <see cref="Id"/>.
/// </summary>
public record FwGrammaticalInfo
{
    public required Guid Id { get; init; }
    public required FwGrammaticalInfoKind Kind { get; init; }
    /// <summary>The category of a stem, an inflectional affix or an unclassified affix.</summary>
    public Guid? PartOfSpeechId { get; init; }
    /// <summary>The category a derivational affix attaches to.</summary>
    public Guid? FromPartOfSpeechId { get; init; }
    /// <summary>The category a derivational affix makes.</summary>
    public Guid? ToPartOfSpeechId { get; init; }
    /// <summary>The slots an inflectional affix fills.</summary>
    public List<FwPossibility> Slots { get; init; } = [];
}

public enum FwGrammaticalInfoKind
{
    Stem,
    InflectionalAffix,
    DerivationalAffix,
    UnclassifiedAffix,
    DerivationalStep,
}
