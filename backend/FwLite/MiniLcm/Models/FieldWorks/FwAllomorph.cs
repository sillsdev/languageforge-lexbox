namespace MiniLcm.Models.FieldWorks;

/// <summary>An entry's lexeme form or one of its other forms (allomorphs), as FLEx stores it.</summary>
public record FwAllomorph
{
    public required Guid Id { get; init; }
    public MultiString Form { get; init; } = new();
    public CustomFields CustomFields { get; init; } = [];
    public Guid? MorphTypeId { get; init; }
    /// <summary>True for an affix allomorph, false for a stem allomorph.</summary>
    public bool IsAffix { get; init; }
    /// <summary>True for a form that only stands for the others and is never written this way.</summary>
    public bool IsAbstract { get; init; }
    /// <summary>The <see cref="FwEnvironment"/>s this form is used in.</summary>
    public List<Guid> EnvironmentIds { get; init; } = [];
    /// <summary>The <see cref="FwEnvironment"/>s that say where an infix goes.</summary>
    public List<Guid> InfixPositionIds { get; init; } = [];
    /// <summary>The inflection classes an affix allomorph is used with.</summary>
    public List<Guid> InflectionClassIds { get; init; } = [];
    /// <summary>The part of speech an affix allomorph is used with.</summary>
    public Guid? RequiredPartOfSpeechId { get; init; }
    /// <summary>The features a stem must have for an affix allomorph to be used.</summary>
    public FwFeatureStructure? RequiredFeatures { get; init; }
    /// <summary>Which of the stems of the part of speech a stem allomorph is (<see cref="FwStemName"/>).</summary>
    public Guid? StemNameId { get; init; }
    /// <summary>The parts of a LIFT file that FLEx has no field for.</summary>
    public string? LiftResidue { get; init; }
}
