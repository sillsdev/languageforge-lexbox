using MiniLcm.Media;
using MiniLcm.Models;

namespace LcmStore;

/// <summary>
/// liblcm only has the path of a picture or recording, from which it can't always tell the uri: not when this device doesn't have
/// the file. That must not replace the uri in FW Lite, with which other devices do find it.
/// </summary>
internal static class StoredMedia
{
    /// <summary>Puts the uris that <paramref name="fromLcm"/> doesn't know back in it.</summary>
    public static void Keep(IEnumerable<Entry> stored, IEnumerable<Entry> fromLcm)
    {
        // By id and not by entry, because something can have moved
        var entries = new Dictionary<Guid, Entry>();
        var senses = new Dictionary<Guid, Sense>();
        var pictures = new Dictionary<Guid, Picture>();
        var examples = new Dictionary<Guid, ExampleSentence>();
        var translations = new Dictionary<Guid, Translation>();
        foreach (var entry in stored)
        {
            entries[entry.Id] = entry;
            foreach (var sense in entry.Senses)
            {
                senses[sense.Id] = sense;
                foreach (var picture in sense.Pictures) pictures[picture.Id] = picture;
                foreach (var example in sense.ExampleSentences)
                {
                    examples[example.Id] = example;
                    foreach (var translation in example.Translations) translations[translation.Id] = translation;
                }
            }
        }

        foreach (var entry in fromLcm)
        {
            if (entries.TryGetValue(entry.Id, out var storedEntry))
            {
                Keep(storedEntry.LexemeForm, entry.LexemeForm);
                Keep(storedEntry.CitationForm, entry.CitationForm);
                Keep(storedEntry.LiteralMeaning, entry.LiteralMeaning);
                Keep(storedEntry.Note, entry.Note);
            }
            foreach (var sense in entry.Senses)
            {
                if (senses.TryGetValue(sense.Id, out var storedSense))
                {
                    Keep(storedSense.Gloss, sense.Gloss);
                    Keep(storedSense.Definition, sense.Definition);
                }
                foreach (var picture in sense.Pictures)
                {
                    if (!pictures.TryGetValue(picture.Id, out var storedPicture)) continue;
                    Keep(storedPicture.Caption, picture.Caption);
                    if (IsSameFile(storedPicture.MediaUri, picture.MediaUri)) picture.MediaUri = storedPicture.MediaUri;
                }
                foreach (var example in sense.ExampleSentences)
                {
                    if (examples.TryGetValue(example.Id, out var storedExample)) Keep(storedExample.Sentence, example.Sentence);
                    foreach (var translation in example.Translations)
                    {
                        if (translations.TryGetValue(translation.Id, out var storedTranslation)) Keep(storedTranslation.Text, translation.Text);
                    }
                }
            }
        }
    }

    private static void Keep(MultiString stored, MultiString fromLcm)
    {
        foreach (var (ws, uri) in stored.Values.Where(value => value.Key.IsAudio))
        {
            if (fromLcm.Values.TryGetValue(ws, out var other) && IsSameFile(uri, other)) fromLcm.Values[ws] = uri;
        }
    }

    private static void Keep(RichMultiString stored, RichMultiString fromLcm)
    {
        foreach (var (ws, uri) in stored.Where(value => value.Key.IsAudio).ToList())
        {
            if (fromLcm.TryGetValue(ws, out var other) && IsSameFile(uri.GetPlainText(), other.GetPlainText())) fromLcm[ws] = uri;
        }
    }

    private static bool IsSameFile(string stored, string fromLcm) =>
        TryParse(stored) is { } storedUri && TryParse(fromLcm) is { } uri && IsSameFile(storedUri, uri);

    // The server that the uri names can have changed since then
    private static bool IsSameFile(MediaUri stored, MediaUri fromLcm) => fromLcm == MediaUri.NotFound || fromLcm.FileId == stored.FileId;

    private static MediaUri? TryParse(string text) =>
        text.StartsWith(MediaUri.Scheme + "://", StringComparison.Ordinal) ? new MediaUri(text) : null;
}
