using System.Xml;
using System.Xml.Linq;

namespace FwLiteRoundTrip.Tests.Compare;

public sealed record RtInfo(string Class, Guid Guid, Guid? Owner);

/// <summary>
/// Lightweight index of a .fwdata file: every object's class and owner, plus which owning field holds
/// each owned object. Built in one streaming pass so a 250 MB project doesn't sit in memory as XML.
/// </summary>
public sealed class FwDataIndex
{
    public Dictionary<Guid, RtInfo> Objects { get; } = new();
    /// <summary>owner → owning field name → owned guids, in file order.</summary>
    public Dictionary<Guid, Dictionary<string, List<Guid>>> Owned { get; } = new();
    /// <summary>owned guid → owning field name.</summary>
    public Dictionary<Guid, string> OwningField { get; } = new();
    /// <summary>Every guid some object refers to without owning it.</summary>
    public HashSet<Guid> Referenced { get; } = [];
    public Guid LangProject { get; set; }

    public IReadOnlyList<Guid> OwnedIn(Guid owner, string field) =>
        Owned.TryGetValue(owner, out var fields) && fields.TryGetValue(field, out var kids) ? kids : [];
}

public static class FwDataFile
{
    public static FwDataIndex Index(Func<XmlReader> open)
    {
        var index = new FwDataIndex();
        foreach (var rt in ReadRts(open))
        {
            var info = new RtInfo(
                (string)rt.Attribute("class")!,
                Guid.Parse((string)rt.Attribute("guid")!),
                rt.Attribute("ownerguid") is { } owner ? Guid.Parse(owner.Value) : null);
            index.Objects[info.Guid] = info;
            if (info.Class == "LangProject") index.LangProject = info.Guid;
            foreach (var field in rt.Elements())
            {
                List<Guid>? kids = null;
                foreach (var objsur in field.Elements("objsur"))
                {
                    var kid = Guid.Parse((string)objsur.Attribute("guid")!);
                    if ((string?)objsur.Attribute("t") != "o")
                    {
                        index.Referenced.Add(kid);
                        continue;
                    }
                    kids ??= [];
                    kids.Add(kid);
                    index.OwningField[kid] = FieldName(field);
                }
                if (kids is null) continue;
                if (!index.Owned.TryGetValue(info.Guid, out var fields)) index.Owned[info.Guid] = fields = new();
                fields[FieldName(field)] = kids;
            }
        }
        if (index.LangProject == Guid.Empty) throw new InvalidOperationException("No LangProject object found in fwdata");
        return index;
    }

    public static Dictionary<Guid, XElement> LoadElements(Func<XmlReader> open, IReadOnlySet<Guid> guids)
    {
        var result = new Dictionary<Guid, XElement>(guids.Count);
        foreach (var rt in ReadRts(open))
        {
            var guid = Guid.Parse((string)rt.Attribute("guid")!);
            if (guids.Contains(guid)) result[guid] = rt;
        }
        return result;
    }

    /// <summary>Every writing system that the file has an <c>AUni</c> text in.</summary>
    public static HashSet<string> UnicodeWritingSystems(Func<XmlReader> open)
    {
        using var reader = open();
        var result = new HashSet<string>();
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "AUni" && reader.GetAttribute("ws") is { Length: > 0 } ws)
                result.Add(ws);
        }
        return result;
    }

    /// <summary>The project's custom field definitions, of every class.</summary>
    public static List<XElement> CustomFields(Func<XmlReader> open)
    {
        using var reader = open();
        reader.MoveToContent();
        return reader.ReadToDescendant("AdditionalFields") ? ((XElement)XNode.ReadFrom(reader)).Elements("CustomField").ToList() : [];
    }

    /// <summary>Field key for an element under an rt: its name, or <c>custom:Name</c> for custom fields.</summary>
    public static string FieldName(XElement field) =>
        field.Name.LocalName == "Custom" ? LcmModelInfo.CustomPrefix + (string?)field.Attribute("name") : field.Name.LocalName;

    public static Func<XmlReader> OpenFile(string path) =>
        () => XmlReader.Create(path, new XmlReaderSettings { IgnoreWhitespace = false, DtdProcessing = DtdProcessing.Prohibit });

    public static Func<XmlReader> OpenString(string xml) =>
        () => XmlReader.Create(new StringReader(xml));

    private static IEnumerable<XElement> ReadRts(Func<XmlReader> open)
    {
        using var reader = open();
        reader.MoveToContent();
        reader.Read();
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "rt")
            {
                yield return (XElement)XNode.ReadFrom(reader);
            }
            else if (reader.NodeType == XmlNodeType.Element)
            {
                reader.Skip(); // e.g. <AdditionalFields>
            }
            else
            {
                reader.Read();
            }
        }
    }
}
