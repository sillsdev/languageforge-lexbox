using System.Xml.Linq;
using FwDataMiniLcmBridge.Api;
using Icu;
using MiniLcm.Models;
using SIL.LCModel.Core.Text;
using SIL.LCModel.Core.WritingSystems;

namespace LcmStore;

/// <summary>
/// Converts between liblcm's XML for texts and MiniLcm's texts, the same way as FwDataMiniLcmApi does from liblcm's objects.
/// It has writing systems of its own, because those of the project aren't there yet while liblcm loads it.
/// </summary>
internal sealed class LcmTexts
{
    private readonly WritingSystemManager _writingSystems = new();

    /// <param name="str">A Str or AStr element.</param>
    /// <returns>Null for an empty text.</returns>
    public RichString? ToRichString(XElement str)
    {
        foreach (var attribute in str.DescendantsAndSelf().Attributes().Where(a => a.Name.LocalName is "ws" or "wsBase")) GetHandle(attribute.Value);
        var text = TsStringSerializer.DeserializeTsStringFromXml(str, _writingSystems);
        return text.Length == 0 ? null : RichTextMapping.FromTsString(text, handle => handle is null ? (WritingSystemId?)null : new WritingSystemId(_writingSystems.Get(handle.Value).Id));
    }

    /// <summary>A Str element, or an AStr one with a writing system.</summary>
    public XElement ToXml(RichString text, string? ws = null)
    {
        var tsString = RichTextMapping.ToTsString(text, id => GetHandle(id.Code));
        return LcmXml.Parse(TsStringSerializer.SerializeTsStringToXml(tsString, _writingSystems, ws is null ? 0 : GetHandle(ws)));
    }

    /// <param name="uni">A Uni or AUni element.</param>
    /// <returns>Null for an empty text.</returns>
    public static string? ToText(XElement uni) => uni.Value is { Length: > 0 } text ? Normalizer.Normalize(text, Normalizer.UNormalizationMode.UNORM_NFD) : null;

    public static XElement ToXml(string text, string? ws = null)
    {
        var normalized = Normalizer.Normalize(text, Normalizer.UNormalizationMode.UNORM_NFC);
        return ws is null ? new XElement("Uni", normalized) : new XElement("AUni", new XAttribute("ws", ws), normalized);
    }

    private int GetHandle(string tag)
    {
        // Not GetOrSet, which can look for the writing system on the internet
        if (!_writingSystems.TryGet(tag, out var ws))
        {
            ws = new CoreWritingSystemDefinition(tag);
            _writingSystems.Set(ws);
        }
        return ws.Handle;
    }
}
