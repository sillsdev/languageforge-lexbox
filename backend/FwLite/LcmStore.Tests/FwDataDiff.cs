using System.Xml;
using System.Xml.Linq;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Infrastructure;

namespace LcmStore.Tests;

/// <summary>
/// Compares every object and field of two .fwdata files, and the custom fields. Only the order that has no meaning is
/// left out: that of fields, attributes, writing systems and collections. See <see cref="Device.Export"/>.
/// </summary>
internal static class FwDataDiff
{
    public static List<string> Compare(string expectedPath, string actualPath, IFwMetaDataCacheManaged metadata)
    {
        var differences = new List<string>();
        var (expected, expectedFields) = Read(expectedPath, metadata);
        var (actual, actualFields) = Read(actualPath, metadata);
        if (!expectedFields.SetEquals(actualFields)) differences.Add("Custom fields");
        foreach (var (id, xml) in expected)
        {
            if (!actual.Remove(id, out var other)) differences.Add($"Missing {Describe(xml)}");
            else if (xml != other) differences.Add($"Changed {Describe(xml)}: {FirstDifference(xml, other)}");
        }
        differences.AddRange(actual.Values.Select(xml => $"Extra {Describe(xml)}"));
        return differences;
    }

    public static int CountObjects(string path)
    {
        using var reader = XmlReader.Create(path);
        var count = 0;
        while (reader.ReadToFollowing("rt")) count++;
        return count;
    }

    /// <summary>Not affected by the notation, so it also works for a file that liblcm didn't just write.</summary>
    public static Dictionary<string, int> CountTexts(string path)
    {
        using var reader = XmlReader.Create(path);
        var counts = new Dictionary<string, int>();
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "AUni" || reader.IsEmptyElement) continue;
            var writingSystem = reader.GetAttribute("ws")!;
            if (reader.Read() && reader.NodeType == XmlNodeType.Text) counts[writingSystem] = counts.GetValueOrDefault(writingSystem) + 1;
        }
        return counts;
    }

    private static (Dictionary<string, string> Objects, HashSet<string> CustomFields) Read(string path, IFwMetaDataCacheManaged metadata)
    {
        var objects = new Dictionary<string, string>();
        var customFields = new HashSet<string>();
        using var reader = XmlReader.Create(path, new XmlReaderSettings { IgnoreWhitespace = false });
        reader.MoveToContent();
        reader.Read();
        while (!reader.EOF)
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                reader.Read();
                continue;
            }
            var element = (XElement)XNode.ReadFrom(reader);
            if (element.Name == "rt")
            {
                Normalize(element, metadata);
                objects.Add(element.Attribute("guid")!.Value, element.ToString(SaveOptions.DisableFormatting));
                continue;
            }
            foreach (var field in element.Elements())
            {
                SortAttributes(field);
                customFields.Add(field.ToString(SaveOptions.DisableFormatting));
            }
        }
        return (objects, customFields);
    }

    private static void Normalize(XElement rt, IFwMetaDataCacheManaged metadata)
    {
        var className = rt.Attribute("class")!.Value;
        foreach (var element in rt.DescendantsAndSelf().ToList())
        {
            SortAttributes(element);
            // Indentation. Text is only mixed with elements inside of a Run, which has no elements.
            if (element.HasElements) element.Nodes().OfType<XText>().Where(text => string.IsNullOrWhiteSpace(text.Value)).ToList().ForEach(text => text.Remove());
            // An element is the same with and without an end tag
            if (element.IsEmpty) element.Value = "";
        }
        // An empty field is the same as none. liblcm writes an empty custom field if it was ever used. It has its name in an
        // attribute, and one with a value that isn't text has that in another.
        rt.Elements().Where(field => !field.HasElements && field.Value.Length == 0
            && field.Attributes().All(a => field.Name == "Custom" && a.Name == "name")).Remove();
        foreach (var field in rt.Elements())
        {
            if (field.Elements().Any(e => e.Name == "AUni" || e.Name == "AStr"))
                field.ReplaceNodes(field.Elements().OrderBy(e => (string?)e.Attribute("ws"), StringComparer.Ordinal).ToList());
            if (!field.Elements("objsur").Any()) continue;
            var type = (CellarPropertyType)metadata.GetFieldType(metadata.GetFieldId(className, FieldName(field), true));
            if (type is CellarPropertyType.OwningCollection or CellarPropertyType.ReferenceCollection)
                field.ReplaceNodes(field.Elements().OrderBy(e => (string?)e.Attribute("guid"), StringComparer.Ordinal).ToList());
        }
        rt.ReplaceNodes(rt.Elements().OrderBy(FieldName, StringComparer.Ordinal).ToList());
    }

    private static string FieldName(XElement field) => (string?)field.Attribute("name") ?? field.Name.LocalName;

    private static void SortAttributes(XElement element) =>
        element.ReplaceAttributes(element.Attributes().OrderBy(a => a.Name.LocalName, StringComparer.Ordinal).ToList());

    private static string Describe(string xml) => xml[..Math.Min(xml.Length, xml.IndexOf('>') + 1)];

    private static string FirstDifference(string a, string b)
    {
        var i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        var start = Math.Max(0, i - 60);
        return $"'{a[start..Math.Min(a.Length, i + 80)]}' is now '{b[start..Math.Min(b.Length, i + 80)]}'";
    }
}
