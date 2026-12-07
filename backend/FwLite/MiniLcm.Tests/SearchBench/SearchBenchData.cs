using Bogus;

namespace MiniLcm.Tests.SearchBench;

/// <summary>
/// PROTOTYPE. Deterministic synthetic dictionary for search measurements (no real project data).
/// Word frequencies in running text (definitions, examples, translations) follow Zipf's law, so common
/// words recur across many entries the way they do in a real dictionary's sentences.
/// </summary>
public class SearchBenchData
{
    //"fr" only because the fwdata test fixture needs a writing system liblcm knows; the words are made up
    public const string Vern = "fr";
    public const string VernIpa = "fr-fonipa";
    public const string En = "en";
    public const string Pt = "pt";

    public List<Entry> Entries { get; } = [];
    public List<Sense> Senses { get; } = [];
    public List<ExampleSentence> Examples { get; } = [];
    public string[] VernWords { get; }
    /// <summary>vernacular words ordered by how often they are used in example sentences (most used first)</summary>
    public string[] VernByFrequency { get; }
    public string[] EnWords { get; }

    private static readonly string[] Onsets = ["k", "t", "m", "n", "p", "s", "l", "r", "b", "d", "g", "w", "y", "ch", "nd", "mb", "ng", "ts", "z", "f", "v", "h", "kw", "ny"];
    private static readonly string[] Nuclei = ["a", "e", "i", "o", "u", "a", "i", "u", "á", "é", "í", "ó", "ú", "ã", "ê", "ô"];
    private static readonly string[] FunctionWords =
    [
        "the", "of", "a", "to", "is", "in", "and", "that", "it", "for", "with", "on", "as", "by", "at", "from", "or", "an",
        "be", "this", "which", "one", "used", "when", "not", "are", "his", "her", "they", "he", "she", "has", "was", "who",
        "its", "into", "very", "kind", "type", "thing", "person", "something", "someone", "after", "before", "their", "can", "will", "went", "there"
    ];

    private readonly Randomizer _random;
    private readonly double[] _zipfCumulative;

    public SearchBenchData(int entryCount, int seed = 8675309)
    {
        _random = new Randomizer(seed);
        var faker = new Faker { Random = _random };

        var vern = new HashSet<string>();
        while (vern.Count < entryCount)
        {
            var syllables = _random.WeightedRandom([1, 2, 3, 4], [0.05f, 0.45f, 0.35f, 0.15f]);
            vern.Add(string.Concat(Enumerable.Range(0, syllables).Select(_ => _random.ArrayElement(Onsets) + _random.ArrayElement(Nuclei))));
        }
        VernWords = [.. vern];
        VernByFrequency = [.. _random.Shuffle(VernWords)];

        var en = new List<string>(FunctionWords);
        var seen = new HashSet<string>(FunctionWords);
        for (var i = 0; i < 60_000 && en.Count < 6000; i++)
        {
            var word = faker.Random.Word().ToLowerInvariant();
            if (word.Length < 3 || word.Any(c => c is < 'a' or > 'z') || !seen.Add(word)) continue;
            en.Add(word);
        }
        //pad the tail with pronounceable made-up words so the vocabulary has a realistic size
        while (en.Count < 6000)
        {
            var word = string.Concat(Enumerable.Range(0, _random.Int(2, 3)).Select(_ => _random.ArrayElement(Onsets) + _random.ArrayElement(Nuclei[..5]))) + _random.ArrayElement(["er", "ing", "ed", "ly", "ness", "tion"]);
            if (seen.Add(word)) en.Add(word);
        }
        EnWords = [.. en];

        var maxRank = Math.Max(VernWords.Length, EnWords.Length);
        _zipfCumulative = new double[maxRank];
        var sum = 0d;
        for (var i = 0; i < maxRank; i++) _zipfCumulative[i] = sum += 1d / (i + 1);

        Generate(entryCount);
    }

    private int ZipfRank(int vocabularySize)
    {
        var target = _random.Double() * _zipfCumulative[vocabularySize - 1];
        var index = Array.BinarySearch(_zipfCumulative, 0, vocabularySize, target);
        return index < 0 ? ~index : index;
    }

    private string EnText(int minWords, int maxWords) =>
        string.Join(" ", Enumerable.Range(0, _random.Int(minWords, maxWords)).Select(_ => EnWords[ZipfRank(EnWords.Length)]));

    //a stand-in second analysis language: same word frequencies, different spelling
    private string PtText(string enText) => string.Join(" ", enText.Split(' ').Select(w => new string([.. w.Reverse()]) + "o"));

    private string ContentWord() => EnWords[FunctionWords.Length + ZipfRank(EnWords.Length - FunctionWords.Length)];

    private void Generate(int entryCount)
    {
        for (var i = 0; i < entryCount; i++)
        {
            var headword = VernWords[i];
            var kind = _random.WeightedRandom([MorphTypeKind.Stem, MorphTypeKind.Root, MorphTypeKind.Suffix, MorphTypeKind.Prefix], [0.8f, 0.1f, 0.06f, 0.04f]);
            var entry = new Entry { Id = Guid.NewGuid(), MorphType = kind, LexemeForm = { [Vern] = headword } };
            if (_random.Bool(0.6f)) entry.LexemeForm[VernIpa] = "ˈ" + headword.Replace("ch", "tʃ").Replace("ny", "ɲ").Replace("ng", "ŋ");
            if (_random.Bool(0.1f)) entry.CitationForm[Vern] = headword + _random.ArrayElement(["ra", "ka", "tu"]);
            Entries.Add(entry);

            var senseCount = _random.WeightedRandom([1, 2, 3, 4, 5], [0.6f, 0.25f, 0.1f, 0.03f, 0.02f]);
            for (var s = 0; s < senseCount; s++)
            {
                var gloss = _random.Bool(0.75f) ? ContentWord() : ContentWord() + " " + ContentWord();
                var sense = new Sense { Id = Guid.NewGuid(), EntryId = entry.Id, Order = s + 1, Gloss = { [En] = gloss } };
                if (_random.Bool(0.7f)) sense.Gloss[Pt] = PtText(gloss);
                if (_random.Bool(0.8f))
                {
                    var definition = gloss + " " + EnText(4, 13);
                    sense.Definition[En] = new RichString(definition, En);
                    if (_random.Bool(0.5f)) sense.Definition[Pt] = new RichString(PtText(definition), Pt);
                }
                Senses.Add(sense);

                var exampleCount = _random.WeightedRandom([0, 1, 2, 3], [0.25f, 0.4f, 0.25f, 0.1f]);
                for (var x = 0; x < exampleCount; x++)
                {
                    var words = Enumerable.Range(0, _random.Int(4, 10)).Select(_ => VernByFrequency[ZipfRank(VernByFrequency.Length)]).ToList();
                    //an example sentence uses the word it illustrates
                    words.Insert(_random.Int(0, words.Count), headword);
                    var example = new ExampleSentence
                    {
                        Id = Guid.NewGuid(), SenseId = sense.Id, Order = x + 1,
                        Sentence = { [Vern] = new RichString(string.Join(" ", words), Vern) }
                    };
                    if (_random.Bool(0.9f))
                    {
                        var translation = EnText(5, 12);
                        var text = new RichMultiString { [En] = new RichString(translation, En) };
                        if (_random.Bool(0.5f)) text[Pt] = new RichString(PtText(translation), Pt);
                        example.Translations = [new Translation { Id = Guid.NewGuid(), Text = text }];
                    }
                    Examples.Add(example);
                }
            }
        }
    }
}
