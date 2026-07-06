using System.Diagnostics;
using MiniLcm.Attributes;

namespace MiniLcm.Models;

public record WritingSystem: IObjectWithId<WritingSystem>, IOrderableNoId
{
    private Guid _id;

    /// <summary>
    /// this ID is always empty when working with FW data, it is only used when working with CRDTs
    /// </summary>
    [MiniLcmInternal]
    public required Guid Id
    {
        get
        {
            Debug.Assert(_id != Guid.Empty, "Id is not set and should not be used");
            return _id;
        }
        set => _id = value;
    }

    [MiniLcmInternal]
    public Guid? MaybeId => _id == Guid.Empty ? null : _id;

    public virtual required WritingSystemId WsId { get; set; }
    public bool IsAudio => WsId.IsAudio;
    public virtual required string Name { get; set; }
    public virtual required string Abbreviation { get; set; }
    public virtual required string Font { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }
    public required WritingSystemType Type { get; set; }

    /// <summary>
    /// A disabled writing system is unchecked in FLEx's writing-system setup (in the full analysis/vernacular
    /// list, but not the "current" list). Its data is retained, but it is hidden from normal editing.
    /// </summary>
    public virtual bool IsDisabled { get; set; }

    public string[] Exemplars { get; set; } = [];
    //todo probably need more stuff here, see wesay for ideas

    /// <summary>
    /// Compiled ICU tailoring rules imported from FLEx (Custom Simple / Custom ICU).
    /// Null uses legacy collation fallback at runtime. Not persisted as empty on import.
    /// </summary>
    public virtual string? IcuCollationRules { get; set; }

    /// <summary>
    /// .NET locale tag for FLEx "same as another language" collation.
    /// </summary>
    public virtual string? SystemCollationLocale { get; set; }

    public static string[] LatinExemplars => Enumerable.Range('A', 'Z' - 'A' + 1).Select(c => ((char)c).ToString()).ToArray();

    [MiniLcmInternal]
    public double Order { get; set; }

    public Guid[] GetReferences()
    {
        return [];
    }

    public void RemoveReference(Guid id, DateTimeOffset time)
    {
    }

    public WritingSystem Copy()
    {
        return new WritingSystem
        {
            Id = _id,
            WsId = WsId,
            Name = Name,
            Abbreviation = Abbreviation,
            Font = Font,
            Exemplars = [..Exemplars],
            IcuCollationRules = IcuCollationRules,
            SystemCollationLocale = SystemCollationLocale,
            DeletedAt = DeletedAt,
            Type = Type,
            IsDisabled = IsDisabled,
            Order = Order
        };
    }
}

public record WritingSystems
{
    public WritingSystem[] Analysis { get; set; } = [];
    public WritingSystem[] Vernacular { get; set; } = [];
}

public enum WritingSystemType
{
    Vernacular = 0,
    Analysis = 1
}
