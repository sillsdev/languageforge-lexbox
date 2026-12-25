using System.Globalization;
using System.Xml.Linq;
using SIL.LCModel.Infrastructure;

namespace LcmStore;

/// <summary>Helpers for the XML that liblcm uses for a field.</summary>
internal static class LcmXml
{
    public static XElement Parse(string xml)
    {
        var element = XElement.Parse(xml, LoadOptions.PreserveWhitespace);
        Normalize(element);
        return element;
    }

    /// <summary>Whether two versions of an object have the same data. What it owns isn't compared.</summary>
    /// <returns>The names of the fields that differ.</returns>
    public static List<string> Differences(StoredObject one, StoredObject two)
    {
        var differences = new List<string>();
        if (one.ClassName != two.ClassName) differences.Add("class");
        var first = GetValues(one);
        var second = GetValues(two);
        foreach (var key in first.Keys.Union(second.Keys))
        {
            var (a, b) = (first.GetValueOrDefault(key), second.GetValueOrDefault(key));
            if (a == b) continue;
            if (a is null || b is null || !XNode.DeepEquals(Parse(a), Parse(b))) differences.Add(key.Alt.Length == 0 ? key.Name : $"{key.Name} ({key.Alt})");
        }

        var references = GetReferences(one);
        var otherReferences = GetReferences(two);
        foreach (var name in references.Keys.Union(otherReferences.Keys))
        {
            if (!references.GetValueOrDefault(name, []).SequenceEqual(otherReferences.GetValueOrDefault(name, []))) differences.Add(name);
        }
        return differences;
    }

    /// <summary>Whether liblcm reads it as a field that isn't set.</summary>
    public static bool IsEmpty(XElement field) => field.Value.Length == 0 && field.Attribute("val")?.Value is null or "0" or "False" or "00000000-0000-0000-0000-000000000000"
        // A run with a link to an object has no text in the XML
        && field.Descendants("Run").Attributes().All(attribute => attribute.Name.LocalName is "ws" or "namedStyle");

    private static Dictionary<(string Name, string Alt), string> GetValues(StoredObject obj) => obj.Fields
        .Where(field => field.Kind is StoredFieldKind.Value or StoredFieldKind.MultiAlt && !IsEmpty(Parse(field.Xml)))
        .ToDictionary(field => (field.Name, field.Alt ?? ""), field => field.Xml);

    private static Dictionary<string, Guid[]> GetReferences(StoredObject obj) => obj.Fields
        .Where(field => field is { IsOwning: false, Kind: not (StoredFieldKind.Value or StoredFieldKind.MultiAlt), Targets.Count: > 0 })
        .ToDictionary(field => field.Name, field => field.Kind == StoredFieldKind.ReferenceSequence ? field.Targets.ToArray() : [.. field.Targets.Order()]);

    /// <summary>The same as liblcm writes a time.</summary>
    public static string ToString(DateTime time) => time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

    /// <summary>
    /// What liblcm does with the XML before it gives it to a store. And one notation for what files can have several of:
    /// dates before the year 1000, times and booleans.
    /// </summary>
    private static void Normalize(XElement element)
    {
        if (element.Attribute("val") is { } val)
        {
            if (int.TryParse(val.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)) val.Value = number.ToString(CultureInfo.InvariantCulture);
            else if (bool.TryParse(val.Value, out var isTrue)) val.Value = isTrue ? "True" : "False";
            else if (DateTime.TryParseExact(val.Value, "yyyy-M-d H:m:s.FFFFFFF", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) val.Value = ToString(time);
        }
        if (element.HasElements)
        {
            foreach (var space in element.Nodes().OfType<XText>().Where(text => string.IsNullOrWhiteSpace(text.Value)).ToList()) space.Remove();
            foreach (var child in element.Elements()) Normalize(child);
        }
        if (element.Attributes().Skip(1).Any())
            element.ReplaceAttributes(element.Attributes().OrderBy(attribute => attribute.Name.ToString(), StringComparer.Ordinal).ToArray<object>());
    }
}
