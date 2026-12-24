namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The SemanticDomain that FwDataMiniLcmApi returns: SemanticDomain plus its place in FLEx's list. The code usually says
/// where a domain belongs, but not for the ones people added themselves.
/// Read as a plain SemanticDomain by everything except the renderer. See README.md in this folder.
/// </summary>
public class FwSemanticDomain : SemanticDomain
{
    /// <summary>The domain this one is nested under. Null at the top of the list.</summary>
    public Guid? ParentId { get; set; }
    /// <summary>Its place among the domains with the same parent, from 0. GetSemanticDomains sorts by code.</summary>
    public int Index { get; set; }
}
