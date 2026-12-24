using System.Text.Json;
using System.Text.RegularExpressions;

namespace FwLiteRoundTrip.Tests.Compare;

/// <summary>
/// Fields and classes the round-trip doesn't support yet. Keys:
/// <list type="bullet">
/// <item><c>Class.Field</c>: diffs on that field are reported as ignored. Class matches subclasses too
/// (<c>CmPossibility.Description</c> covers PartOfSpeech). Ignoring an owning field also stops the
/// comparer from walking into the objects it owns.</item>
/// <item><c>Class</c> (no dot): objects of that class (and subclasses) aren't compared at all.</item>
/// <item><c>*</c> globs in either part: <c>*.DateModified</c>, <c>LexEntry.custom:*</c>.</item>
/// <item>Pseudo fields: <c>Class.(missing)</c>, <c>Class.(extra)</c>, <c>Class.(owner)</c>, <c>Class.(class)</c>.</item>
/// </list>
/// </summary>
public sealed class Blacklist
{
    public sealed record Entry(string Key, string Reason)
    {
        internal Regex ClassPattern { get; init; } = null!;
        internal Regex? FieldPattern { get; init; }
        public bool IsClassEntry => FieldPattern is null;
    }

    private sealed record FileModel(List<Entry> Ignore);

    public IReadOnlyList<Entry> Entries { get; }

    public Blacklist(IEnumerable<Entry> entries)
    {
        Entries = entries.Select(Compile).ToList();
    }

    public static Blacklist Empty { get; } = new([]);

    public static Blacklist Parse(params (string Key, string Reason)[] entries) =>
        new(entries.Select(e => new Entry(e.Key, e.Reason)));

    public static Blacklist Load(string path)
    {
        using var stream = File.OpenRead(path);
        var model = JsonSerializer.Deserialize<FileModel>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        }) ?? throw new InvalidOperationException($"Blacklist '{path}' is empty");
        return new Blacklist(model.Ignore);
    }

    private static Entry Compile(Entry entry)
    {
        var dot = entry.Key.IndexOf('.');
        var classPart = dot < 0 ? entry.Key : entry.Key[..dot];
        var fieldPart = dot < 0 ? null : entry.Key[(dot + 1)..];
        return entry with { ClassPattern = Glob(classPart), FieldPattern = fieldPart is null ? null : Glob(fieldPart) };
    }

    private static Regex Glob(string pattern) =>
        new("^" + string.Join(".*", pattern.Split('*').Select(Regex.Escape)) + "$", RegexOptions.CultureInvariant);

    public bool IgnoresClass(string className, LcmModelInfo model) =>
        Entries.Any(e => e.IsClassEntry && model.Ancestry(className).Any(c => e.ClassPattern.IsMatch(c)));

    public Entry? Match(string className, string fieldName, LcmModelInfo model) =>
        Entries.FirstOrDefault(e => !e.IsClassEntry
                                    && e.FieldPattern!.IsMatch(fieldName)
                                    && model.Ancestry(className).Any(c => e.ClassPattern.IsMatch(c)));
}
