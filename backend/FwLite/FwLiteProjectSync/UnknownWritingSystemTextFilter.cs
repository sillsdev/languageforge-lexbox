using MiniLcm.Models;

namespace FwLiteProjectSync;

/// <summary>
/// Leaves out text in writing systems that neither side has, so it isn't written to FwData, which can't store it.
/// That happens when FLEx deletes a writing system while FW Lite has unsynced text in it.
/// The CRDT keeps the text until the next sync removes it, as FLEx removed the rest of that writing system's text.
/// Only objects with such text are copied.
/// </summary>
internal class UnknownWritingSystemTextFilter(IEnumerable<WritingSystemId> knownWritingSystems)
{
    private readonly HashSet<WritingSystemId> _known = [.. knownWritingSystems];

    public Entry Filter(Entry entry)
    {
        if (!Texts(entry).Any(HasUnknown) && Examples(entry).All(e => IsKnown(e.Reference))) return entry;
        var copy = entry.Copy();
        foreach (var text in Texts(copy)) Strip(text);
        foreach (var example in Examples(copy)) example.Reference = Strip(example.Reference);
        return copy;
    }

    public Publication Filter(Publication publication) => Filter(publication, p => p.Copy(), p => [p.Name]);
    public PartOfSpeech Filter(PartOfSpeech partOfSpeech) => Filter(partOfSpeech, p => p.Copy(), p => [p.Name]);
    public SemanticDomain Filter(SemanticDomain domain) => Filter(domain, d => d.Copy(), d => [d.Name, d.Abbreviation, d.Description]);
    public ComplexFormType Filter(ComplexFormType type) => Filter(type, t => t.Copy(), t => [t.Name]);
    public MorphType Filter(MorphType type) => Filter(type, t => t.Copy(), t => [t.Name, t.Abbreviation, t.Description]);

    private T Filter<T>(T item, Func<T, T> copy, Func<T, IEnumerable<object>> texts)
    {
        if (!texts(item).Any(HasUnknown)) return item;
        var result = copy(item);
        foreach (var text in texts(result)) Strip(text);
        return result;
    }

    private static IEnumerable<object> Texts(Entry entry)
    {
        yield return entry.LexemeForm;
        yield return entry.CitationForm;
        yield return entry.LiteralMeaning;
        yield return entry.Note;
        foreach (var sense in entry.Senses)
        {
            yield return sense.Gloss;
            yield return sense.Definition;
            foreach (var picture in sense.Pictures) yield return picture.Caption;
            foreach (var example in sense.ExampleSentences)
            {
                yield return example.Sentence;
                foreach (var translation in example.Translations) yield return translation.Text;
            }
        }
    }

    private static IEnumerable<ExampleSentence> Examples(Entry entry) => entry.Senses.SelectMany(s => s.ExampleSentences);

    private bool HasUnknown(object text) => text switch
    {
        MultiString multi => multi.Values.Keys.Any(ws => !_known.Contains(ws)),
        RichMultiString rich => rich.Any(kv => !_known.Contains(kv.Key) || !IsKnown(kv.Value)),
        _ => throw new ArgumentException($"Unexpected text type {text.GetType().Name}"),
    };

    private void Strip(object text)
    {
        switch (text)
        {
            case MultiString multi:
                foreach (var ws in multi.Values.Keys.Where(ws => !_known.Contains(ws)).ToList()) multi.Values.Remove(ws);
                break;
            case RichMultiString rich:
                foreach (var (ws, value) in rich.ToList())
                {
                    var stripped = _known.Contains(ws) ? Strip(value) : null;
                    if (stripped is null) rich.Remove(ws);
                    else rich[ws] = stripped;
                }
                break;
        }
    }

    // each span carries its own writing system, which FwData also has to resolve
    private RichString? Strip(RichString? text)
    {
        if (IsKnown(text)) return text;
        RichSpan[] spans = [.. text!.Spans.Where(span => _known.Contains(span.Ws)).Select(span => IsKnown(span) ? span : span with { WsBase = null })];
        return spans.Length == 0 ? null : new RichString(spans);
    }

    private bool IsKnown(RichString? text) => text is null || text.Spans.All(IsKnown);
    private bool IsKnown(RichSpan span) => _known.Contains(span.Ws) && (span.WsBase is null || _known.Contains(span.WsBase.Value));
}
