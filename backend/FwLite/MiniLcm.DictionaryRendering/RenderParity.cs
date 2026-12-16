using System.Text.Json;

namespace MiniLcm.DictionaryRendering;

/// <summary>One entry whose HTML differs from FLEx's, and where.</summary>
public sealed record ParityMismatch(Guid Entry, string Where, string Expected, string Actual, int Offset);

/// <summary>How closely <see cref="EntryRenderer"/> reproduces the HTML FLEx generated for the same Publish.</summary>
public sealed class ParityReport
{
    public int Entries { get; init; }
    public int Identical { get; init; }
    /// <summary>Entries FLEx left out of the publication for which the renderer still produced HTML.</summary>
    public int ShouldBeEmpty { get; init; }
    public required List<ParityMismatch> Mismatches { get; init; }
    public required SortedDictionary<string, int> UnsupportedUses { get; init; }
    public double Seconds { get; init; }
    public double Share => Entries == 0 ? 0 : (double)Identical / Entries;
}

/// <summary>
/// Renders every entry of a render-export folder (bundle.json, lexicon.jsonl) and compares it, character for
/// character, with the HTML FLEx wrote for it (reference.jsonl).
/// </summary>
public static class RenderParity
{
    public static ParityReport Measure(string folder)
    {
        var bundle = RenderBundle.Load(Path.Combine(folder, "bundle.json"));
        var lexicon = Lexicon.Load(Path.Combine(folder, "lexicon.jsonl"), bundle.Schema);
        var renderer = new EntryRenderer(bundle, lexicon);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var mismatches = new List<ParityMismatch>();
        var seen = new HashSet<Guid>();
        var identical = 0;
        foreach (var line in File.ReadLines(Path.Combine(folder, "reference.jsonl")))
        {
            if (line.Length == 0)
                continue;
            using var document = JsonDocument.Parse(line);
            var guid = document.RootElement.GetProperty("guid").GetGuid();
            var expected = document.RootElement.GetProperty("html").GetString() ?? "";
            seen.Add(guid);
            string actual;
            try
            {
                actual = renderer.Render(guid);
            }
            catch (Exception e)
            {
                actual = $"[{e.GetType().Name}: {e.Message}]";
            }
            if (actual == expected)
                identical++;
            else
                mismatches.Add(Describe(guid, expected, actual));
        }
        var shouldBeEmpty = 0;
        foreach (var entry in lexicon.All("LexEntry"))
        {
            if (seen.Contains(entry.Guid))
                continue;
            string html;
            try
            {
                html = renderer.Render(entry.Guid);
            }
            catch (Exception e)
            {
                html = e.Message;
            }
            if (html.Length != 0)
            {
                shouldBeEmpty++;
                mismatches.Add(new ParityMismatch(entry.Guid, "(not in the publication)", "", Clip(html, 0), 0));
            }
        }
        return new ParityReport
        {
            Entries = seen.Count,
            Identical = identical,
            ShouldBeEmpty = shouldBeEmpty,
            Mismatches = mismatches,
            UnsupportedUses = renderer.UnsupportedUses,
            Seconds = watch.Elapsed.TotalSeconds,
        };
    }

    private static ParityMismatch Describe(Guid guid, string expected, string actual)
    {
        var offset = 0;
        var shared = Math.Min(expected.Length, actual.Length);
        while (offset < shared && expected[offset] == actual[offset])
            offset++;
        return new ParityMismatch(guid, ClassPath(expected, offset), Clip(expected, offset), Clip(actual, offset), offset);
    }

    private static string Clip(string html, int offset)
    {
        var start = Math.Max(0, offset - 60);
        var end = Math.Min(html.Length, offset + 100);
        return (start > 0 ? "…" : "") + html[start..offset] + "⟦" + html[offset..end] + (end < html.Length ? "…" : "");
    }

    /// <summary>The classes of the elements open at an offset of the HTML, outermost first: where in the entry the difference is.</summary>
    private static string ClassPath(string html, int offset)
    {
        var open = new List<string>();
        var i = 0;
        while (i < html.Length)
        {
            var tagStart = html.IndexOf('<', i);
            if (tagStart < 0 || tagStart >= offset)
                break;
            var tagEnd = html.IndexOf('>', tagStart);
            if (tagEnd < 0)
                break;
            var tag = html[(tagStart + 1)..tagEnd];
            // A difference inside a tag belongs to that tag, so it counts as open.
            var inside = tagEnd >= offset;
            if (tag.StartsWith('/'))
            {
                if (open.Count != 0 && !inside)
                    open.RemoveAt(open.Count - 1);
            }
            else if (!tag.StartsWith('!') && (inside || !tag.EndsWith('/')))
            {
                var name = tag.Split(' ', 2)[0];
                var classAt = tag.IndexOf("class=\"", StringComparison.Ordinal);
                var lang = tag.IndexOf("lang=\"", StringComparison.Ordinal);
                string label;
                if (classAt >= 0)
                {
                    var from = classAt + 7;
                    var to = tag.IndexOf('"', from);
                    label = to < 0 ? tag[from..] : tag[from..to];
                }
                else
                {
                    label = lang >= 0 ? name + "[lang]" : name;
                }
                open.Add(label);
            }
            i = tagEnd + 1;
        }
        return string.Join(" > ", open.Where(label => label is not ("span[lang]" or "a" or "span")));
    }
}
