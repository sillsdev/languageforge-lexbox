using System.Text.Json.Serialization;

namespace MiniLcm.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MorphTypeKind
{
    Unknown,
    BoundRoot,
    BoundStem,
    Circumfix,
    Clitic,
    Enclitic,
    Infix,
    Particle,
    Prefix,
    Proclitic,
    Root,
    Simulfix,
    Stem,
    Suffix,
    Suprafix,
    InfixingInterfix,
    PrefixingInterfix,
    SuffixingInterfix,
    Phrase,
    DiscontiguousPhrase,
}

public class MorphType : IPossibility, IObjectWithId<MorphType>
{
    public virtual Guid Id { get; set; }
    public virtual required MorphTypeKind Kind { get; set; }
    public virtual MultiString Name { get; set; } = [];
    public virtual MultiString Abbreviation { get; set; } = [];
    public virtual RichMultiString Description { get; set; } = [];
    public virtual string? Prefix { get; set; }
    public virtual string? Postfix { get; set; }
    public virtual int SecondaryOrder { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public Guid[] GetReferences()
    {
        return [];
    }

    public void RemoveReference(Guid id, DateTimeOffset time)
    {
    }

    public MorphType Copy()
    {
        return new MorphType
        {
            Id = Id,
            Kind = Kind,
            Name = Name.Copy(),
            Abbreviation = Abbreviation.Copy(),
            Description = Description.Copy(),
            Prefix = Prefix,
            Postfix = Postfix,
            SecondaryOrder = SecondaryOrder,
            DeletedAt = DeletedAt,
        };
    }
}

/// <summary>
/// A morph type and how many entries in the project are of that type.
/// </summary>
public record MorphTypeWithEntryCount(MorphType MorphType, int EntryCount);
