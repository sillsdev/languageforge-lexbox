using MiniLcm.Models;

namespace FwLiteProjectSync;

/// <summary>
/// Leaves out text in writing systems that neither side has, so it isn't written to FwData, which can't store it.
/// That happens when FLEx deletes a writing system while FW Lite has unsynced text in it.
/// The CRDT keeps the text until the next sync removes it, as FLEx removed the rest of that writing system's text.
/// </summary>
internal class UnknownWritingSystemTextFilter(IEnumerable<WritingSystemId> knownWritingSystems)
{
    private readonly HashSet<WritingSystemId> _known = [.. knownWritingSystems];

    public Entry Filter(Entry entry)
    {
        var copy = entry.Copy();
        Strip(copy.LexemeForm);
        Strip(copy.CitationForm);
        Strip(copy.LiteralMeaning);
        Strip(copy.Note);
        foreach (var sense in copy.Senses)
        {
            Strip(sense.Gloss);
            Strip(sense.Definition);
            foreach (var picture in sense.Pictures) Strip(picture.Caption);
            foreach (var example in sense.ExampleSentences)
            {
                Strip(example.Sentence);
                example.Reference = Strip(example.Reference);
                foreach (var translation in example.Translations) Strip(translation.Text);
            }
        }
        return copy;
    }

    public Publication Filter(Publication publication)
    {
        var copy = publication.Copy();
        Strip(copy.Name);
        return copy;
    }

    public PartOfSpeech Filter(PartOfSpeech partOfSpeech)
    {
        var copy = partOfSpeech.Copy();
        Strip(copy.Name);
        return copy;
    }

    public SemanticDomain Filter(SemanticDomain semanticDomain)
    {
        var copy = semanticDomain.Copy();
        Strip(copy.Name);
        Strip(copy.Abbreviation);
        Strip(copy.Description);
        return copy;
    }

    public ComplexFormType Filter(ComplexFormType complexFormType)
    {
        var copy = complexFormType.Copy();
        Strip(copy.Name);
        return copy;
    }

    public MorphType Filter(MorphType morphType)
    {
        var copy = morphType.Copy();
        Strip(copy.Name);
        Strip(copy.Abbreviation);
        Strip(copy.Description);
        return copy;
    }

    private void Strip(MultiString text)
    {
        foreach (var ws in text.Values.Keys.Where(ws => !_known.Contains(ws)).ToList()) text.Values.Remove(ws);
    }

    private void Strip(RichMultiString text)
    {
        foreach (var (ws, value) in text.ToList())
        {
            var stripped = _known.Contains(ws) ? Strip(value) : null;
            if (stripped is null) text.Remove(ws);
            else text[ws] = stripped;
        }
    }

    // each span carries its own writing system, which FwData also has to resolve
    private RichString? Strip(RichString? text)
    {
        if (text is null || text.Spans.All(IsKnown)) return text;
        RichSpan[] spans = [.. text.Spans.Where(span => _known.Contains(span.Ws)).Select(span => IsKnown(span) ? span : span with { WsBase = null })];
        return spans.Length == 0 ? null : new RichString(spans);
    }

    private bool IsKnown(RichSpan span) => _known.Contains(span.Ws) && (span.WsBase is null || _known.Contains(span.WsBase.Value));
}
