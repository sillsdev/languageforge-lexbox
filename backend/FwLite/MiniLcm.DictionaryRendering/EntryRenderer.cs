using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MiniLcm.Models;

namespace MiniLcm.DictionaryRendering;

/// <summary>
/// Renders one entry's HTML from the raw lexicon and a <see cref="RenderBundle"/>, with no liblcm and no open
/// project. A port of FLEx's ConfiguredLcmGenerator and its XHTML writer: the aim is the same HTML, element for
/// element, so that FLEx's stylesheet applies unchanged.
/// </summary>
public sealed partial class EntryRenderer
{
    private const string UnspecifiedVariantType = "b0000000-c40e-433e-80b5-31da08771344";
    private const string UnspecifiedComplexFormType = "a0000000-dd15-4a03-9032-b40faaa9a754";
    private const string UnspecifiedExtendedNoteType = "c0000000-dd15-4a03-9032-b40faaa9a754";
    private const char LineSeparator = '\u2028';
    private const string LoudSpeaker = "\U0001F50A";
    private const string MovieCamera = "\U0001F3A5";
    private static readonly Regex UsfmTableStart = new(@"\A(\\d|\\tr)\s");

    private readonly RenderBundle _bundle;
    private readonly Lexicon _lex;
    private readonly ProjectFacts _p;
    private readonly ConfigurationFacts _config;
    private readonly LexObject? _publication;
    private readonly HashSet<Guid> _excluded = [];
    private readonly HashSet<Guid> _excludeAsMain = [];
    private readonly Dictionary<Guid, int> _homographs = [];
    private readonly Dictionary<Guid, string> _headwordText = [];
    private readonly Dictionary<string, WritingSystemFacts> _ws;
    private readonly IComparer<string> _collator;

    /// <summary>What a render asked for that this port does not do yet, with how often. Empty when everything was covered.</summary>
    public SortedDictionary<string, int> UnsupportedUses { get; } = [];

    public EntryRenderer(RenderBundle bundle, Lexicon lexicon)
    {
        _bundle = bundle;
        _lex = lexicon;
        _p = bundle.Project;
        _config = bundle.Configuration;
        _ws = bundle.Project.WritingSystems.ToDictionary(ws => ws.Id);
        _publication = bundle.Project.Publication is { } publication ? lexicon.Get(publication) : null;
        _collator = new RankComparer(bundle.SortRanks, this);
        BuildPublication();
    }

    /// <summary>
    /// The vernacular writing system's sort order, from the ranks Publish worked out. A string Publish did not rank is
    /// compared by the invariant culture and counted, since FLEx may have put it elsewhere.
    /// </summary>
    private sealed class RankComparer(Dictionary<string, int> ranks, EntryRenderer renderer) : IComparer<string>
    {
        private static readonly StringComparer Fallback = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.None);

        public int Compare(string? x, string? y)
        {
            if (x == y)
                return 0;
            if (string.IsNullOrEmpty(x) || string.IsNullOrEmpty(y))
                return string.IsNullOrEmpty(x) ? (string.IsNullOrEmpty(y) ? 0 : -1) : 1;
            if (ranks.TryGetValue(x, out var left) && ranks.TryGetValue(y, out var right))
                return left.CompareTo(right);
            renderer.Unsupported("sorted a headword that Publish gave no rank");
            return Fallback.Compare(x, y);
        }
    }

    private void Unsupported(string what) => UnsupportedUses[what] = UnsupportedUses.GetValueOrDefault(what) + 1;

    /// <summary>The configuration nodes from the entry's node down to the one being generated, as FLEx passes them along.</summary>
    private sealed class NodePath(NodePath? parent, ConfigNode node)
    {
        public NodePath? Parent { get; } = parent;
        public ConfigNode Node { get; } = node;
        public string Key { get; } = (parent?.Key ?? "") + "." + node.Class + " ";
        public ConfigNode Root => Parent?.Root ?? Node;
        public NodePath Add(ConfigNode child) => new(this, child);
    }

    private struct SenseInfo
    {
        public int SenseCounter;
        public string? SenseOutlineNumber;
        public string? ParentSenseNumberingStyle;
    }

    /// <summary>The class name FLEx's stylesheet gave this node on this path; the node's plain class when the stylesheet never met the path.</summary>
    private string ClassName(NodePath path) =>
        _bundle.ClassNames.TryGetValue(path.Key, out var name) ? name.Trim('.') : path.Node.Class;

    // ---- entries ----

    /// <summary>The entry's HTML, or nothing when the publication or the configuration does not show it as an entry of its own.</summary>
    public string Render(Guid entryGuid)
    {
        var entry = _lex.Get(entryGuid);
        if (entry == null || !_lex.IsA(entry, "LexEntry") || !IsPublished(entry))
            return "";
        if (IsMainEntry(entry))
        {
            var main = _config.PartNodes[0];
            if (main.Options != null && EntryRefs(entry, ComplexForm).Count != 0 && !IsListItemSelected(main, entry))
                return "";
            return EntryContent(entry, main);
        }
        if (!PublishAsMinorEntry(entry))
            return "";
        var minor = MinorEntryNode(entry);
        return minor == null ? "" : EntryContent(entry, minor);
    }

    private ConfigNode? MinorEntryNode(LexObject entry) =>
        _config.PartNodes.Skip(1).LastOrDefault(part => part.Options is { IsList: true } && IsListItemSelected(part, entry));

    private bool IsMainEntry(LexObject entry)
    {
        var entryRefs = _lex.Objs(entry, "EntryRefs");
        if (entryRefs.Count == 0)
            return true;
        return !_config.IsRootBased && entryRefs.Any(r => _lex.Int(r, "RefType") == ComplexForm);
    }

    private bool EntryIsDisplayed(LexObject entry, bool filtered)
    {
        if (!filtered)
            return true;
        var main = IsMainEntry(entry);
        var displayed = main ? _config.PartNodes[0].Enabled : MinorEntryNode(entry) is { Enabled: true };
        if (displayed && !main && !PublishAsMinorEntry(entry))
            displayed = false;
        if (displayed && _publication != null
            && (_lex.Objs(entry, "DoNotPublishIn").Contains(_publication) || _lex.Objs(entry, "DoNotShowMainEntryIn").Contains(_publication)))
            displayed = false;
        return displayed;
    }

    private string EntryContent(LexObject entry, ConfigNode node)
    {
        if (!node.Enabled)
            return "";
        var path = new NodePath(null, node);
        var content = new StringBuilder();
        foreach (var child in node.Kids ?? [])
            content.Append(Field(entry, path.Add(child), true));
        if (content.Length == 0)
            return "";
        var html = $"<div class=\"{Attr(ClassName(path))}\" id=\"g{entry.Guid}\">{content}</div>";
        return html.Normalize(NormalizationForm.FormC);
    }

    // ---- one configuration node against one object ----

    private string Field(object field, NodePath path, bool filtered, SenseInfo info = default, bool useReverseSubField = false)
    {
        var config = path.Node;
        if (!config.Enabled)
            return "";
        if (config.Options?.Kind == "grouping")
            return GroupingNode(field, path, filtered);
        if (config.Field == "DefinitionOrGloss" && field is LexObject definitionOwner)
        {
            if (_lex.IsA(definitionOwner, "LexSense"))
                return DefinitionOrGloss(definitionOwner, path);
            if (_lex.IsA(definitionOwner, "LexEntryRef"))
                return string.Concat(AllSenses(_lex.Owner(definitionOwner)!).Select(sense => DefinitionOrGloss(sense, path)));
        }
        if (config.Field == "CaptionOrHeadword" && field is LexObject picture && _lex.IsA(picture, "CmPicture"))
            return CaptionOrHeadword(picture, path);

        object? value;
        if (config.Custom && config.SubField == null)
        {
            if (!TryModelField(field, filtered, config.Field, out value, config.CustomOwnerClass))
                return "";
        }
        else
        {
            if (config.Field.StartsWith("@extension:", StringComparison.Ordinal))
            {
                // A function of FLEx's own in place of a property. The two there are read from the picture's file at Publish.
                var facts = field is LexObject pictureOwner ? _bundle.Pictures.GetValueOrDefault(pictureOwner.Guid) : null;
                var text = config.Field.EndsWith(".Creator", StringComparison.Ordinal) ? facts?.Creator
                    : config.Field.EndsWith(".CopyrightAndLicense", StringComparison.Ordinal) ? facts?.CopyrightAndLicense
                    : null;
                if (text == null && !config.Field.EndsWith(".Creator", StringComparison.Ordinal) && !config.Field.EndsWith(".CopyrightAndLicense", StringComparison.Ordinal))
                    Unsupported(config.Field);
                return text == null ? "" : SimpleString(path, text);
            }
            if (!TryProperty(field, config.Field, out var byName))
                return "";
            if (!TryModelField(field, filtered, PlainFieldName(config.Field), out value))
                value = byName;
            value = SortedReferences(config, value, field);
        }
        if (value == null)
            return "";
        if (!string.IsNullOrEmpty(config.SubField))
        {
            if (config.Custom)
            {
                if (!TryModelField(value, filtered, config.SubField, out value))
                    return "";
            }
            else
            {
                if (!TryProperty(value, useReverseSubField ? "Reverse" + config.SubField : config.SubField, out value))
                    return "";
                value = SortedReferences(config, value, field);
            }
            if (value == null)
                return "";
        }

        var type = config.Custom || config.PropertyType == "InvalidProperty" ? PropertyTypeOf(value) : config.PropertyType;
        switch (type)
        {
            case "CollectionType":
                var items = (value as System.Collections.IEnumerable)?.Cast<object>().ToList();
                return items is { Count: > 0 } ? Collection(value, items, path, filtered, field, info) : "";
            case "MoFormType":
                return value is LexObject form ? Strings(_lex.Multi(form, "Form"), path, form.Owner ?? Guid.Empty) : "";
            case "CmObjectType":
                return value is LexObject obj ? ObjectNode(obj, path, false) : "";
            case "CmPictureType":
                return value is LexObject file && _lex.IsA(file, "CmFile") && field is LexObject fileOwner
                    ? Picture(file, path, fileOwner)
                    : PictureCaption(value, path);
            case "CmPossibility":
                return value is LexObject possibility ? ObjectNode(possibility, path, filtered) : "";
            case "CmFileType":
                return value is LexObject media && field is LexObject mediaOwner ? MediaFile(media, path, mediaOwner) : "";
        }

        var content = new StringBuilder(Value(field, value, path, filtered));
        foreach (var child in config.Kids ?? [])
            content.Append(Field(value, path.Add(child), filtered));
        return content.ToString();
    }

    private string PropertyTypeOf(object value)
    {
        if (value is LexObject obj)
        {
            if (_lex.IsA(obj, "StText"))
                return "PrimitiveType";
            if (_lex.IsA(obj, "CmFile"))
                return "CmFileType";
            if (_lex.IsA(obj, "MoForm"))
                return "MoFormType";
            return _lex.IsA(obj, "CmPossibility") ? "CmPossibility" : "CmObjectType";
        }
        return value is System.Collections.IEnumerable and not string ? "CollectionType" : "PrimitiveType";
    }

    private string GroupingNode(object field, NodePath path, bool filtered)
    {
        var kids = path.Node.Kids;
        if (kids == null || !kids.Any(child => child.Enabled))
            return "";
        var inner = string.Concat(kids.Select(child => Field(field, path.Add(child), filtered)));
        return inner.Length == 0 ? "" : $"<span class=\"{Attr(ClassName(path))}\">{inner}</span>";
    }

    /// <summary>An object the node shows through its children. FLEx stops applying the publication's filter below a plain object.</summary>
    private string ObjectNode(LexObject value, NodePath path, bool filtered)
    {
        var kids = path.Node.Kids;
        if (kids == null || !kids.Any(child => child.Enabled))
            return "";
        var inner = string.Concat(kids.Select(child => Field(value, path.Add(child), filtered)));
        return inner.Length == 0 ? "" : $"<span class=\"{Attr(ClassName(path))}\">{inner}</span>";
    }

    private object? SortedReferences(ConfigNode config, object? value, object parent)
    {
        if (config.Options is not { IsList: true } options || value is not List<LexObject> { Count: > 0 } references
            || value is MixedList || !_lex.IsA(references[0], "LexReference"))
            return value;
        var ids = references.Select(reference =>
        {
            var id = reference.Owner?.ToString() ?? "";
            return IsAsymmetric(MappingType(reference)) ? id + LexRefDirection(reference, parent) : id;
        }).ToList();
        var sorted = new List<LexObject>();
        foreach (var option in options.Options.Where(o => o.Enabled))
        {
            for (var i = 0; i < references.Count; i++)
            {
                if (option.Id == ids[i] && !sorted.Contains(references[i]))
                    sorted.Add(references[i]);
            }
        }
        return sorted;
    }

    // ---- values ----

    private string Value(object field, object value, NodePath path, bool filtered)
    {
        var config = path.Node;
        var link = Guid.Empty;
        if (config.Headword)
        {
            LexObject? entry = null;
            if (field is SenseOrEntry senseOrEntry)
                entry = EntryOf(senseOrEntry.Item);
            else if (field is LexObject obj)
                entry = _lex.IsA(obj, "LexEntry") ? obj : _lex.IsA(obj, "LexEntryRef") ? _lex.Owner(obj) : _lex.IsA(obj, "LexSense") ? EntryOf(obj) : null;
            if (entry != null && EntryIsDisplayed(entry, filtered))
                link = entry.Guid;
        }

        switch (value)
        {
            case Text text:
                var content = text.IsEmpty ? "" : String(text, path, link, true);
                return content.Length == 0 ? "" : $"<span class=\"{Attr(ClassName(path))}\">{content}</span>";
            case MultiText multi:
                return Strings(multi, path, link);
            case int number:
                return SimpleString(path, number.ToString(CultureInfo.CurrentCulture));
            case DateTime date:
                return SimpleString(path, date.ToLongDateString());
            case ComputedMultiText computed:
                return VirtualStrings(computed, path, link);
            case string plain:
                return SimpleString(path, plain);
            case LexObject stText when _lex.IsA(stText, "StText"):
                var paragraphs = new StringBuilder();
                foreach (var paragraph in _lex.Objs(stText, "Paragraphs"))
                {
                    var paragraphContent = String(_lex.Txt(paragraph, "Contents"), path, link, true);
                    if (paragraphContent.Length != 0)
                        paragraphs.Append(paragraphContent).Append(Environment.NewLine);
                }
                return paragraphs.Length == 0 ? "" : $"<div class=\"{Attr(config.ClassAttribute)}\">{paragraphs}</div>";
            default:
                return "";
        }
    }

    private string SimpleString(NodePath path, string text)
    {
        var ws = LanguageFromFirstOption(path.Node.Options) ?? _p.DefaultAnalysis;
        return $"<span class=\"{Attr(ClassName(path))}\"><span lang=\"{Attr(ws)}\">{Escape(text)}</span></span>";
    }

    /// <summary>The first ticked writing system of the node's options; null when the node has none.</summary>
    private string? LanguageFromFirstOption(NodeOptions? options)
    {
        if (options is not { IsWritingSystem: true })
            return null;
        foreach (var option in options.Options)
        {
            if (!option.Enabled)
                continue;
            var magic = MagicFromName(option.Id);
            return magic == Magic.None ? option.Id : WritingSystemList(magic).FirstOrDefault() ?? _p.DefaultAnalysis;
        }
        return options.Options.FirstOrDefault()?.Id;
    }

    private string Strings(MultiText multi, NodePath path, Guid link)
    {
        if (path.Node.Options is not { IsWritingSystem: true } options || multi.Alternatives.Count == 0)
            return "";
        var content = new StringBuilder();
        var first = true;
        foreach (var option in options.Options)
        {
            if (!option.Enabled || option.Id == "reversal")
                continue;
            var magic = MagicFromName(option.Id);
            Text best;
            string? ws;
            if (magic == Magic.None)
            {
                if (!IsKnownWs(option.Id))
                    continue;
                ws = option.Id;
                best = multi.Get(ws);
            }
            else
            {
                (best, ws) = BestAlternative(multi, magic);
            }
            content.Append(WsPrefixAndString(path, options, ws, best, link, first));
            first = false;
        }
        return content.Length == 0 ? "" : $"<span class=\"{Attr(ClassName(path))}\">{content}</span>";
    }

    private string VirtualStrings(ComputedMultiText computed, NodePath path, Guid link)
    {
        if (path.Node.Options is not { IsWritingSystem: true } options)
            return "";
        var content = new StringBuilder();
        var first = true;
        foreach (var option in options.Options)
        {
            if (!option.Enabled)
                continue;
            var ws = MagicFromName(option.Id) == Magic.None ? option.Id : InterpretWsLabel(option.Id, computed.Get);
            content.Append(WsPrefixAndString(path, options, ws, computed.Get(ws), link, first));
            first = false;
        }
        return content.Length == 0 ? "" : $"<span class=\"{Attr(ClassName(path))}\">{content}</span>";
    }

    private string WsPrefixAndString(NodePath path, NodeOptions options, string? ws, Text text, Guid link, bool first)
    {
        if (text.IsEmpty || ws == null)
            return "";
        var content = String(text, path, link, first, ws);
        if (content.Length == 0 || !options.DisplayAbbreviations)
            return content;
        var abbreviation = _ws.TryGetValue(ws, out var facts) ? facts.Abbreviation : ws;
        return $"<span class=\"writingsystemprefix\">{Escape(abbreviation ?? "")}</span>{content}";
    }

    private string DefinitionOrGloss(LexObject sense, NodePath path)
    {
        if (path.Node.Options is not { IsWritingSystem: true } options)
            return "";
        var definition = _lex.Multi(sense, "Definition");
        var gloss = _lex.Multi(sense, "Gloss");
        var content = new StringBuilder();
        var first = true;
        foreach (var option in options.Options.Where(o => o.Enabled))
        {
            var magic = MagicFromName(option.Id);
            Text best;
            string? ws;
            if (magic == Magic.None)
            {
                if (!IsKnownWs(option.Id))
                    continue;
                ws = option.Id;
                best = definition.Get(ws);
                if (best.IsEmpty)
                    best = gloss.Get(ws);
            }
            else
            {
                (best, ws) = BestAlternative(definition, magic);
                if (best.IsEmpty)
                    (best, ws) = BestAlternative(gloss, magic);
            }
            content.Append(WsPrefixAndString(path, options, ws, best, Guid.Empty, first));
            first = false;
        }
        return content.Length == 0 ? "" : $"<span class=\"{Attr(ClassName(path))}\">{content}</span>";
    }

    private string CaptionOrHeadword(LexObject picture, NodePath path)
    {
        if (path.Node.Options is not { IsWritingSystem: true } options)
            return "";
        var caption = _lex.Multi(picture, "Caption");
        var content = new StringBuilder();
        var first = true;
        foreach (var option in options.Options.Where(o => o.Enabled))
        {
            var magic = MagicFromName(option.Id);
            var (best, ws) = magic == Magic.None ? (caption.Get(option.Id), option.Id) : BestAlternative(caption, magic);
            if (best.IsEmpty && EntryOf(_lex.Owner(picture)) is { } entry)
            {
                ws = magic == Magic.None ? option.Id : _p.DefaultVernacular;
                best = HeadWord(entry, ws, _lex.Int(entry, "HomographNumber"), "", HeadwordVariant.Main);
            }
            content.Append(WsPrefixAndString(path, options, ws, best, Guid.Empty, first));
            first = false;
        }
        return content.Length == 0 ? "" : $"<span class=\"{Attr(path.Node.ClassAttribute)}\">{content}</span>";
    }

    private static bool HasInvalidXmlCharacters(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
                continue;
            }
            if (char.IsSurrogate(c) || c is '\uFFFE' or '\uFFFF' || (c < ' ' && c is not ('\t' or '\n' or '\r')))
                return true;
        }
        return false;
    }

    /// <summary>One string: a span per run, carrying its writing system, its character style and a link when it is a headword.</summary>
    private string String(Text text, NodePath path, Guid link, bool first, string? writingSystem = null)
    {
        var config = path.Node;
        if (text.Length == 0)
            return "";
        var plain = text.Plain;
        if (writingSystem != null && writingSystem.Contains("audio", StringComparison.Ordinal))
        {
            if (!plain.Contains('.'))
                return "";
            var audioId = plain[..plain.IndexOf('.')];
            return $"<span>{AudioLink(writingSystem, audioId, MediaSource(plain), "")}</span>";
        }
        if (config.Custom && UsfmTableStart.IsMatch(plain))
        {
            Unsupported("USFM table in a custom field");
            return "";
        }
        if (text.Runs.Any(run => HasInvalidXmlCharacters(run.Text)))
        {
            var bad = new StringBuilder();
            foreach (var c in plain)
                bad.Append(char.IsSurrogate(c) ? '\u0FFF' : c);
            return $"<span>\u0FFF\u0FFF\u0FFF<!-- Error generating content for string: '{bad}' invalid surrogate pairs replaced with \\u0fff --></span>";
        }

        var html = new StringBuilder();
        var rightToLeft = false; // the direction of the entry's own paragraph style; FLEx reads it from the stylesheet
        var entryRightToLeft = rightToLeft;
        var multipleRuns = text.Runs.Count > 1;
        if (multipleRuns)
        {
            writingSystem ??= LanguageFromFirstOption(config.Options) ?? "en";
            html.Append($"<span lang=\"{Attr(writingSystem)}\">");
            if (rightToLeft != IsRightToLeft(writingSystem))
            {
                rightToLeft = IsRightToLeft(writingSystem);
                html.Append($"<span dir=\"{(rightToLeft ? "rtl" : "ltr")}\">");
            }
        }
        for (var i = 0; i < text.Runs.Count; i++)
        {
            var run = text.Runs[i];
            var runText = run.Text == "<Not Sure>" ? "" : run.Text;
            var externalLink = run.Style == "Hyperlink" ? run.ObjData?.TrimStart((char)(int)RichTextObjectDataType.ExternalPathName) : null;
            html.Append(RunWithPossibleLink(run.Ws, run.Style, runText, link, rightToLeft, externalLink));
        }
        if (multipleRuns)
        {
            if (rightToLeft != entryRightToLeft)
                html.Append("</span>");
            html.Append("</span>");
        }
        return html.ToString();
    }

    private string RunWithPossibleLink(string ws, string? style, string text, Guid link, bool rightToLeft, string? externalLink)
    {
        var html = new StringBuilder();
        var bidi = rightToLeft != IsRightToLeft(ws);
        html.Append($"<span lang=\"{Attr(ws)}\"");
        if (bidi)
            html.Append($"><span dir=\"{(IsRightToLeft(ws) ? "rtl" : "ltr")}\"");
        // FLEx writes the style after it has opened the direction wrapper, so the wrapper is what carries it.
        if (!string.IsNullOrEmpty(style) && _bundle.RunStyles.TryGetValue(style, out var byWs) && byWs.TryGetValue(ws, out var css) && css.Length != 0)
            html.Append($" style=\"{Attr(css)}\"");
        html.Append('>');
        var inner = new StringBuilder();
        var parts = text.Split(LineSeparator);
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0)
                inner.Append("<br />");
            inner.Append(Escape(parts[i]));
        }
        var hasLink = link != Guid.Empty;
        var hasExternal = !string.IsNullOrEmpty(externalLink);
        if (hasLink || hasExternal)
        {
            if (hasLink)
                html.Append($"<a href=\"#g{link}\">");
            if (hasExternal)
                html.Append($"<a href=\"{Attr(externalLink!)}\" target=\"_blank\">");
            html.Append(inner);
            html.Append("</a>");
            if (hasLink && hasExternal)
                html.Append("</a>");
        }
        else
        {
            html.Append(inner);
        }
        // An element FLEx's writer opened and wrote nothing into closes itself.
        if (inner.Length == 0 && !hasLink && !hasExternal)
        {
            html.Length -= 1;
            html.Append(" />");
            if (bidi)
                html.Append("</span>");
            return html.ToString();
        }
        if (bidi)
            html.Append("</span>");
        html.Append("</span>");
        return html.ToString();
    }

    // ---- media ----

    /// <summary>
    /// Where FLEx says a sound or video file is: a file URI into the project's linked files. Whoever places the media
    /// for the Dictionary Site rewrites it, as with the HTML FLEx itself makes.
    /// </summary>
    private string MediaSource(string internalPath)
    {
        var file = Path.GetDirectoryName(internalPath) == "AudioVisual"
            ? Path.Combine(_p.LinkedFilesRoot, internalPath)
            : Path.Combine(_p.LinkedFilesRoot, "AudioVisual", internalPath);
        return new Uri(SafeFilePath(file)).ToString();
    }

    /// <summary>liblcm's full path of a linked file, as FLEx writes it for a picture.</summary>
    private string AbsolutePath(string internalPath)
    {
        var colon = internalPath.IndexOf(':');
        if (internalPath.IndexOfAny(['<', '>', '"', '|', '?', '*']) >= 0 || (colon != -1 && colon != 1))
            return Path.Combine(_p.LinkedFilesRoot, "__ILLEGALCHARS__");
        var full = Path.IsPathRooted(internalPath) ? internalPath : Path.Combine(_p.LinkedFilesRoot, internalPath);
        return full.Replace('/', '\\');
    }

    private static string SafeFilePath(string path) => path.IsNormalized(NormalizationForm.FormC) ? path : path.Normalize(NormalizationForm.FormC);

    private static string AudioLink(string className, string audioId, string source, string caption)
    {
        var id = "g" + audioId.Replace(" ", "_").Replace("'", "_");
        return $"<audio id=\"{Attr(id)}\"><source src=\"{Attr(source)}\"></source></audio>"
            + $"<a class=\"{Attr(className)}\" href=\"#{Attr(id)}\" onclick=\"document.getElementById('{Attr(id)}').play()\">{Escape(caption)}</a>";
    }

    private string MediaFile(LexObject file, NodePath path, LexObject owner)
    {
        var internalPath = _lex.Str(file, "InternalPath");
        if (string.IsNullOrEmpty(internalPath))
            return "";
        var source = MediaSource(internalPath);
        var extension = Path.GetExtension(internalPath).ToLowerInvariant();
        if (extension is ".mp4" or ".avi" or ".swf" or ".mov" or ".flv" or ".ogv" or ".3gp")
        {
            var id = "g" + owner.Guid.ToString().Replace(" ", "_").Replace("'", "_");
            return $"<a id=\"{Attr(id)}\" class=\"{Attr(file.Class)}\" href=\"{Attr(source)}\">{MovieCamera}</a>";
        }
        return AudioLink(file.Class, owner.Guid.ToString(), source, LoudSpeaker);
    }

    private string Picture(LexObject file, NodePath path, LexObject owner)
    {
        var internalPath = _lex.Str(file, "InternalPath");
        if (string.IsNullOrEmpty(internalPath))
        {
            Unsupported("picture with no file name");
            return "";
        }
        var source = SafeFilePath(AbsolutePath(internalPath));
        return $"<img class=\"{Attr(ClassName(path))}\" src=\"{Attr(source)}\" id=\"g{owner.Guid}\" title=\"{Attr(PictureLicense(owner, path))}\" />";
    }

    /// <summary>The licence FLEx puts in the picture's tooltip: whenever the Pictures node has a "Copyright &amp; License" child, shown or not.</summary>
    private string PictureLicense(LexObject picture, NodePath path)
    {
        for (var at = path; at != null; at = at.Parent)
        {
            if (at.Node.Label == "Pictures" && (at.Node.Kids ?? []).Any(child => child.Label == "Copyright & License"))
                return _bundle.Pictures.GetValueOrDefault(picture.Guid)?.CopyrightAndLicense ?? "";
        }
        return "";
    }

    private string PictureCaption(object value, NodePath path)
    {
        var content = value switch
        {
            MultiText multi when path.Node.Options != null => Strings(multi, path, Guid.Empty),
            Text text => String(text, path, Guid.Empty, true),
            _ => "",
        };
        return content.Length == 0 ? "" : $"<div class=\"{Attr(ClassName(path))}\">{content}</div>";
    }

    private string PictureContent(NodePath path, bool filtered, object item)
    {
        if (item is LexObject picture && _lex.IsA(picture, "CmPicture")
            && (_lex.Obj(picture, "PictureFile") == null || _bundle.Pictures.GetValueOrDefault(picture.Guid) is { Missing: true }))
            return "";
        var html = new StringBuilder();
        var kids = path.Node.Kids ?? [];
        if (kids.FirstOrDefault(child => child.Field == "PictureFileRA") is { } fileNode)
            html.Append(Field(item, path.Add(fileNode), filtered));
        var caption = string.Concat(kids.Where(child => child.Field != "PictureFileRA").Select(child => Field(item, path.Add(child), filtered)));
        if (caption.Length != 0)
            html.Append($"<div class=\"captionContent\">{caption}</div>");
        return html.ToString();
    }

    // ---- collections ----

    private string Collection(object value, List<object> items, NodePath path, bool filtered, object collectionOwner, SenseInfo info)
    {
        var config = path.Node;
        var owner = collectionOwner as LexObject ?? ((SenseOrEntry)collectionOwner).Item;
        var shared = "";
        var content = new StringBuilder();
        if (config.Options is { IsSense: true })
        {
            content.Append(Senses(path, filtered, items, info, ref shared));
        }
        else
        {
            items = FilterAndSort(value, items, filtered, config.SubField ?? config.Field);
            if (IsVariantEntryType(config, out var typeNode))
            {
                content.Append(EntryRefCollection(path, items, owner, filtered, typeNode!, false));
            }
            else if (IsComplexEntryType(config, out typeNode))
            {
                content.Append(EntryRefCollection(path, items, owner, filtered, typeNode!, true));
            }
            else if (IsPrimaryEntryReference(config, out typeNode))
            {
                var refs = items.Cast<LexObject>().OrderBy(r => r.Guid).ToList();
                if (typeNode!.Enabled && typeNode.Kids != null && typeNode.Kids.Any(child => child.Enabled))
                {
                    var first = true;
                    foreach (var typeless in refs.Where(r => _lex.Objs(r, "ComplexEntryTypes").Count == 0 && _lex.Objs(r, "VariantEntryTypes").Count == 0))
                    {
                        content.Append(CollectionItem(path, filtered, typeless, collectionOwner, first, typeNode));
                        first = false;
                    }
                    LexEntryRefsByType(path, refs, collectionOwner, filtered, content, typeNode, true);
                    LexEntryRefsByType(path, refs, collectionOwner, filtered, content, typeNode, false);
                }
                else
                {
                    AppendItems(content, path, filtered, refs, collectionOwner);
                }
            }
            else if (config.Field.StartsWith("Subentries", StringComparison.Ordinal))
            {
                Subentries(path, items, owner, filtered, content);
            }
            else if (IsLexReferenceCollection(config))
            {
                var references = items.Cast<LexObject>().Where(r => !filtered || IsPublishableLexRef(r)).ToList();
                foreach (var group in SortAndFilterLexRefsAndTargets(references, owner, config))
                    content.Append(CrossReferenceChildren(path, filtered, group, owner));
            }
            else
            {
                AppendItems(content, path, filtered, items, collectionOwner);
            }
        }
        if (content.Length == 0 && shared.Length == 0)
            return "";
        return $"<span class=\"{Attr(ClassName(path))}\">{shared}{content}</span>";
    }

    private void AppendItems(StringBuilder content, NodePath path, bool filtered, IEnumerable<object> items, object collectionOwner)
    {
        var first = true;
        foreach (var item in items)
        {
            content.Append(CollectionItem(path, filtered, item, collectionOwner, first));
            first = false;
        }
    }

    private List<object> FilterAndSort(object value, List<object> items, bool filtered, string field)
    {
        if (value is MixedList)
            return items;
        IEnumerable<object> result = items;
        var needsSorting = field.EndsWith("RC", StringComparison.Ordinal) || field.EndsWith("OC", StringComparison.Ordinal);
        if (items.All(item => item is LexObject))
        {
            if (filtered)
                result = result.Where(item => !IsExcluded((LexObject)item));
            if (needsSorting)
                result = result.OrderBy(item => SortKey2((LexObject)item));
        }
        else if (items.All(item => item is SenseOrEntry))
        {
            if (filtered)
                result = result.Where(item => !IsExcluded(((SenseOrEntry)item).Item));
            if (needsSorting)
                result = result.OrderBy(item => SortKey2(((SenseOrEntry)item).Item));
        }
        return result.ToList();
    }

    private static bool IsLexReferenceCollection(ConfigNode config) =>
        config.Options is { IsList: true, ListId: "Entry" or "Sense" };

    private static bool IsComplexEntryType(ConfigNode config, out ConfigNode? typeNode)
    {
        typeNode = config.Field is "VisibleComplexFormBackRefs" or "ComplexFormsNotSubentries"
            ? config.Kids?.FirstOrDefault(child => child.Field == "ComplexEntryTypesRS")
            : null;
        return typeNode != null;
    }

    private static bool IsVariantEntryType(ConfigNode config, out ConfigNode? typeNode)
    {
        typeNode = config.Options is { IsList: true, ListId: "Variant" }
            ? config.Kids?.FirstOrDefault(child => child.Field == "VariantEntryTypesRS")
            : null;
        return typeNode != null;
    }

    private static bool IsPrimaryEntryReference(ConfigNode config, out ConfigNode? typeNode)
    {
        typeNode = config.Field is "MainEntryRefs" or "EntryRefsWithThisMainSense"
            ? config.Kids?.FirstOrDefault(child => child.Field == "EntryTypes")
            : null;
        return typeNode != null;
    }

    private static bool IsTypeBeforeForm(ConfigNode config) =>
        config.Options is not { IsList: true, ListId: "Variant" }
        || config.Kids?.FirstOrDefault(child => child.Field is "VariantEntryTypesRS" or "OwningEntry")?.Field != "OwningEntry";

    private string EntryRefCollection(NodePath path, List<object> items, LexObject owner, bool filtered, ConfigNode typeNode, bool isComplex)
    {
        var content = new StringBuilder();
        var refs = items.Cast<LexObject>().ToList();
        // Alphabetical, unless a person set the order by hand. ComplexFormsNotSubentries is cut from VisibleComplexFormBackRefs and shares its order.
        var orderedField = path.Node.Field == "ComplexFormsNotSubentries" ? "VisibleComplexFormBackRefs" : path.Node.Field;
        if (refs.Count > 1 && VirtualOrdering(owner, orderedField) == null)
            refs = refs.OrderBy(r => _lex.Owner(r) is { } entry ? HomographForm(entry) : "", _collator).ToList();
        if (typeNode.Enabled && typeNode.Kids != null && typeNode.Kids.Any(child => child.Enabled))
        {
            var first = true;
            foreach (var typeless in refs.Where(r => _lex.Objs(r, "ComplexEntryTypes").Count == 0 && _lex.Objs(r, "VariantEntryTypes").Count == 0))
            {
                content.Append(CollectionItem(path, filtered, typeless, owner, first, typeNode));
                first = false;
            }
            LexEntryRefsByType(path, refs, owner, filtered, content, typeNode, isComplex);
        }
        else
        {
            AppendItems(content, path, filtered, refs, owner);
        }
        return content.ToString();
    }

    private List<LexObject> AllPossibilities(LexObject? owner)
    {
        var all = new List<LexObject>();
        foreach (var possibility in _lex.Objs(owner, _lex.IsA(owner, "CmPossibilityList") ? "Possibilities" : "SubPossibilities"))
        {
            all.Add(possibility);
            all.AddRange(AllPossibilities(possibility));
        }
        return all;
    }

    private void LexEntryRefsByType(NodePath path, List<LexObject> refs, object collectionOwner, bool filtered, StringBuilder content,
        ConfigNode? typeNode, bool isComplex)
    {
        var config = path.Node;
        var typeField = isComplex ? "ComplexEntryTypes" : "VariantEntryTypes";
        var types = AllPossibilities(_lex.Obj(_lex.Get(_p.LexDb), typeField));
        var typeGuids = config.Options is { IsList: true } listOptions
            ? listOptions.Options.Where(o => o.Enabled).Select(o => Guid.Parse(o.Id)).ToList()
            : types.Select(t => t.Guid).ToList();
        if (config.Options is { Kind: "list", Paragraph: true })
            typeNode = null;
        foreach (var typeGuid in typeGuids)
        {
            var combined = new StringBuilder();
            var firstRef = true;
            foreach (var entryRef in refs.Where(r => _lex.Objs(r, typeField).Any(t => t.Guid == typeGuid)))
            {
                var item = CollectionItem(path, filtered, entryRef, collectionOwner, firstRef, typeNode);
                if (item.Length != 0)
                {
                    combined.Append(item);
                    firstRef = false;
                }
            }
            if (combined.Length == 0)
                continue;
            var typeContent = "";
            if (typeNode != null && types.FirstOrDefault(t => t.Guid == typeGuid) is { } type)
            {
                var typePath = path.Add(typeNode);
                var inner = CollectionItem(typePath, filtered, type, _lex.Owner(type)!, true);
                if (inner.Length != 0)
                    typeContent = $"<span class=\"{Attr(ClassName(typePath))}\">{inner}</span>";
            }
            content.Append(IsTypeBeforeForm(config) ? typeContent + combined : combined + typeContent);
        }
    }

    private void Subentries(NodePath path, List<object> items, LexObject owner, bool filtered, StringBuilder content)
    {
        var config = path.Node;
        var typeNode = config.Kids?.FirstOrDefault(child => child.Field == "LookupComplexEntryType");
        if (config.Options is not { IsList: true } listOptions || typeNode is not { Enabled: true } || typeNode.Kids == null || !typeNode.Kids.Any(child => child.Enabled))
        {
            AppendItems(content, path, filtered, items, owner);
            return;
        }
        var subentries = items.Cast<LexObject>().Select(entry => (Ref: EntryRefForSubentry(entry, owner), Entry: entry)).ToList();
        var first = true;
        for (var i = 0; i < subentries.Count; i++)
        {
            if (subentries[i].Ref == null || _lex.Objs(subentries[i].Ref, "ComplexEntryTypes").Count == 0)
            {
                content.Append(CollectionItem(path, filtered, subentries[i].Entry, owner, first));
                first = false;
                subentries.RemoveAt(i--);
            }
        }
        foreach (var typeGuid in listOptions.Options.Where(o => o.Enabled).Select(o => Guid.Parse(o.Id)))
        {
            for (var i = 0; i < subentries.Count; i++)
            {
                if (_lex.Objs(subentries[i].Ref, "ComplexEntryTypes").Any(t => t.Guid == typeGuid))
                {
                    content.Append(CollectionItem(path, filtered, subentries[i].Entry, owner, first));
                    first = false;
                    subentries.RemoveAt(i--);
                }
            }
        }
    }

    private LexObject? EntryRefForSubentry(LexObject subentry, object mainEntryOrSense)
    {
        var item = mainEntryOrSense as LexObject ?? ((SenseOrEntry)mainEntryOrSense).Item;
        var main = EntryOf(item);
        return main == null ? null : EntryRefs(subentry, ComplexForm)
            .FirstOrDefault(r => _lex.Objs(r, "PrimaryLexemes").Contains(main) || PrimaryEntryRoots(r).Contains(main));
    }

    private string CollectionItem(NodePath path, bool filtered, object item, object collectionOwner, bool first, ConfigNode? factoredTypeField = null)
    {
        var config = path.Node;
        if (item is MultiText multi)
            return Strings(multi, path, Guid.Empty);
        if ((config.Options is { IsList: true } && !IsListItemSelected(config, item, collectionOwner)) || config.Kids == null)
            return "";
        var content = new StringBuilder();
        var kids = config.Kids.Where(child => child != factoredTypeField);
        if (config.Options is { IsList: true, ListAndPara: true })
        {
            foreach (var child in kids)
            {
                content.Append(child.Field == "LookupComplexEntryType"
                    ? SubentryTypeChild(path.Add(child), filtered, (LexObject)item, collectionOwner)
                    : Field(item, path.Add(child), filtered));
            }
        }
        else if (config.Options is { Kind: "picture" })
        {
            content.Append(PictureContent(path, filtered, item));
        }
        else
        {
            var obj = item as LexObject ?? (item as SenseOrEntry)?.Item;
            foreach (var child in kids)
            {
                if (obj != null && filtered && IsExcluded(obj))
                    continue;
                content.Append(Field(item, path.Add(child), filtered));
            }
        }
        if (content.Length == 0)
            return "";
        var tag = config.Block ? "div" : "span";
        return $"<{tag} class=\"{Attr(config.ItemClassAttribute ?? "")}\">{content}</{tag}>";
    }

    private string SubentryTypeChild(NodePath path, bool filtered, LexObject subentry, object mainEntryOrSense)
    {
        if (!path.Node.Enabled || EntryRefForSubentry(subentry, mainEntryOrSense) is not { } entryRef)
            return "";
        var types = _lex.Objs(entryRef, "ComplexEntryTypes");
        return types.Count == 0 ? "" : Collection(types, types.Cast<object>().ToList(), path, filtered, subentry, default);
    }

    private bool IsListItemSelected(ConfigNode config, object listItem, object? parent = null)
    {
        var options = config.Options!;
        var selected = new HashSet<Guid>();
        var directed = new HashSet<(Guid, string)>();
        foreach (var option in options.Options.Where(o => o.Enabled))
        {
            var colon = option.Id.IndexOf(':');
            if (colon > 0)
                directed.Add((Guid.Parse(option.Id[..colon]), option.Id[colon..]));
            else
                selected.Add(Guid.Parse(option.Id));
        }
        switch (options.ListId)
        {
            case "Variant":
            case "Complex":
            case "Minor":
            case "Note":
                var types = new HashSet<Guid>();
                var variants = options.ListId is "Variant" or "Minor";
                var complex = options.ListId is "Complex" or "Minor";
                var item = listItem as LexObject;
                if (_lex.IsA(item, "LexEntryRef"))
                {
                    if (variants)
                        AddTypes(types, item!, "VariantEntryTypes", UnspecifiedVariantType);
                    if (complex)
                        AddTypes(types, item!, "ComplexEntryTypes", UnspecifiedComplexFormType);
                }
                else if (_lex.IsA(item, "LexEntry"))
                {
                    if (variants)
                        EntryRefs(item!, Variant).ForEach(r => AddTypes(types, r, "VariantEntryTypes", UnspecifiedVariantType));
                    if (complex)
                        EntryRefs(item!, ComplexForm).ForEach(r => AddTypes(types, r, "ComplexEntryTypes", UnspecifiedComplexFormType));
                }
                else if (_lex.IsA(item, "LexEntryType"))
                {
                    types.Add(item!.Guid);
                }
                else if (_lex.IsA(item, "LexExtendedNote") && options.ListId == "Note")
                {
                    types.Add(_lex.Obj(item, "ExtendedNoteType")?.Guid ?? Guid.Parse(UnspecifiedExtendedNoteType));
                }
                return types.Overlaps(selected);
            case "Entry":
            case "Sense":
                var reference = (LexObject)listItem;
                var typeGuid = reference.Owner ?? Guid.Empty;
                return selected.Contains(typeGuid) || directed.Contains((typeGuid, LexRefDirection(reference, parent)));
            default:
                return true;
        }
    }

    private void AddTypes(HashSet<Guid> types, LexObject entryRef, string field, string unspecified)
    {
        var own = _lex.Objs(entryRef, field);
        if (own.Count == 0)
            types.Add(Guid.Parse(unspecified));
        else
            types.UnionWith(own.Select(t => t.Guid));
    }

    /// <summary>":f" when the parent is the head of the relation (its first target), ":r" otherwise.</summary>
    private string LexRefDirection(LexObject reference, object? parent) =>
        parent is LexObject owner && _lex.Objs(reference, "Targets").FirstOrDefault() == owner ? ":f" : ":r";

    // ---- lexical relations ----

    private List<List<(SenseOrEntry Target, LexObject Reference)>> SortAndFilterLexRefsAndTargets(List<LexObject> references, LexObject owner, ConfigNode config)
    {
        var ordered = new List<List<(SenseOrEntry, LexObject)>>();
        (LexObject? Type, string? Direction) current = (null, null);
        var bucket = new List<(SenseOrEntry Target, LexObject Reference)>();
        foreach (var reference in references)
        {
            var type = _lex.Owner(reference);
            var direction = LexRefDirection(reference, owner);
            var asymmetric = IsAsymmetric(_lex.Int(type, "MappingType"));
            if (type != current.Type || (asymmetric && direction != current.Direction))
                MoveTargets(owner, current.Type, config, bucket, ordered);
            current = (type, direction);
            var targets = ConfigTargets(reference);
            if (asymmetric && direction == ":r" && targets.Count != 0)
            {
                if (targets.FirstOrDefault(t => t.Item != owner) is { } head)
                    bucket.Add((head, reference));
            }
            else
            {
                bucket.AddRange(targets.Select(target => (target, reference)));
            }
        }
        MoveTargets(owner, current.Type, config, bucket, ordered);
        return ordered;
    }

    private void MoveTargets(LexObject owner, LexObject? type, ConfigNode config, List<(SenseOrEntry Target, LexObject Reference)> bucket,
        List<List<(SenseOrEntry, LexObject)>> ordered)
    {
        if (bucket.Count == 0)
            return;
        if (!IsListItemSelected(config, bucket[0].Reference, owner))
        {
            bucket.Clear();
            return;
        }
        var mappingType = _lex.Int(type, "MappingType");
        var result = bucket.ToList();
        if (!IsSequence(mappingType))
        {
            result.RemoveAll(t => t.Target.Item == owner);
            if (!IsUnidirectional(mappingType))
                result = result.OrderBy(t => TargetHeadWord(t.Target), _collator).ToList();
        }
        ordered.Add(result);
        bucket.Clear();
    }

    private string TargetHeadWord(SenseOrEntry target) =>
        _lex.IsA(target.Item, "LexEntry") ? HeadWordText(target.Item) : OwnerOutlineName(target.Item, _p.DefaultVernacular).Plain;

    private string CrossReferenceChildren(NodePath path, bool filtered, List<(SenseOrEntry Target, LexObject Reference)> group, LexObject owner)
    {
        var config = path.Node;
        if (config.Kids == null || group.Count == 0)
            return "";
        var reference = group[0].Reference;
        if (filtered && !IsPublishableLexRef(reference))
            return "";
        var mappingType = MappingType(reference);
        var reverse = LexRefDirection(reference, owner) == ":r";
        if (IsUnidirectional(mappingType) && reverse)
            return "";
        var content = new StringBuilder();
        var wroteAnything = false;
        var first = true;
        foreach (var child in config.Kids.Where(c => c.Enabled))
        {
            var childPath = path.Add(child);
            switch (child.Field)
            {
                case "ConfigTargets":
                    var targets = new StringBuilder();
                    foreach (var (target, targetReference) in group)
                    {
                        targets.Append(CollectionItem(childPath, filtered, target, targetReference, first));
                        first = false;
                    }
                    if (targets.Length != 0)
                    {
                        var tag = child.Block ? "div" : "span";
                        content.Append($"<{tag} class=\"{Attr(ClassName(childPath))}\">{targets}</{tag}>");
                        wroteAnything = true;
                    }
                    break;
                case "OwnerType":
                    content.Append(Field(reference, childPath, filtered, default, IsAsymmetric(mappingType) && reverse));
                    wroteAnything = true;
                    break;
                default:
                    Unsupported("lexical relation child " + child.Field);
                    break;
            }
        }
        var itemTag = config.Block ? "div" : "span";
        return wroteAnything
            ? $"<{itemTag} class=\"{Attr(config.ItemClassAttribute ?? "")}\">{content}</{itemTag}>"
            : $"<{itemTag} class=\"{Attr(config.ItemClassAttribute ?? "")}\" />";
    }

    // ---- senses ----

    private string Senses(NodePath path, bool filtered, List<object> collection, SenseInfo info, ref string sharedGramInfo)
    {
        var config = path.Node;
        var senses = collection.Cast<LexObject>().Where(sense => !filtered || !IsExcluded(sense)).ToList();
        if (senses.Count == 0)
            return "";
        var isSubsense = config.ParentNode != null && config.Field == config.ParentNode.Field;
        var sameGramInfo = IsAllGramInfoTheSame(config, senses, isSubsense);
        if (sameGramInfo && !isSubsense && config.Kids?.FirstOrDefault(child => child.Field == "MorphoSyntaxAnalysisRA" && child.Enabled) is { } gramNode)
        {
            var gramInfo = Field(senses[0], path.Add(gramNode), filtered);
            if (gramInfo.Length != 0)
                sharedGramInfo = $"<span class=\"sharedgrammaticalinfo\">{gramInfo}</span>";
        }
        info.SenseCounter = 0;
        info.ParentSenseNumberingStyle = config.Options!.ParentSenseNumberingStyle;
        var numbered = ShouldThisSenseBeNumbered(senses[0], config, senses);
        var content = new StringBuilder();
        foreach (var sense in senses)
        {
            info.SenseCounter++;
            content.Append(SenseContent(path, filtered, sense, numbered, sameGramInfo, info));
        }
        return content.ToString();
    }

    private bool ShouldThisSenseBeNumbered(LexObject sense, ConfigNode config, List<LexObject> siblings)
    {
        var options = config.Options!;
        if (string.IsNullOrEmpty(options.NumberingStyle))
            return false;
        if (siblings.Count > 1 || options.NumberEvenASingleSense)
            return true;
        if (_lex.Objs(sense, "Senses").Count == 0)
            return false;
        return (config.ChildNodes ?? []).Any(child => child.Enabled && child.Options is { IsSense: true } && !string.IsNullOrEmpty(child.Options.NumberingStyle));
    }

    private bool IsAllGramInfoTheSame(ConfigNode config, List<LexObject> senses, bool isSubsense)
    {
        if (config.Field is not ("SensesOS" or "SensesRS") || config.Options is not { ShowSharedGrammarInfoFirst: true })
            return false;
        var toCheck = senses.ToList();
        if (isSubsense)
        {
            if (_lex.Owner(senses[0]) is not { } owner || !_lex.IsA(owner, "LexSense"))
                return false;
            toCheck.Add(owner);
        }
        var gramNode = config.Kids?.FirstOrDefault(child => child.Field == "MorphoSyntaxAnalysisRA" && child.Enabled);
        var same = false;
        var last = "";
        foreach (var sense in toCheck)
        {
            if (gramNode == null || _lex.Obj(sense, "MorphoSyntaxAnalysis") is not { } msa)
                return false;
            var child = gramNode.Kids?.FirstOrDefault(c => c.Enabled && (c.Kids == null || c.Kids.Count == 0));
            if (child == null || !TryProperty(msa, child.Field, out var value))
                return false;
            var requested = "";
            if (value is Text text)
            {
                requested = text.Plain;
            }
            else
            {
                Func<string, Text>? get = value is MultiText multi ? multi.Get : value is ComputedMultiText computed ? computed.Get : null;
                if (get == null)
                    return false;
                var best = BestOrNotFound(get, Magic.FirstAnalysis).Plain;
                if (best != "***")
                    requested = best;
            }
            if (string.IsNullOrEmpty(last))
            {
                last = requested;
                same = true;
            }
            else if (requested != last)
            {
                return false;
            }
        }
        return same && !string.IsNullOrEmpty(last);
    }

    private string SenseContent(NodePath path, bool filtered, LexObject sense, bool numbered, bool sameGramInfo, SenseInfo info)
    {
        var config = path.Node;
        var numberSpan = numbered ? SenseNumberSpan(config, sense, filtered, ref info) : "";
        var content = new StringBuilder();
        foreach (var child in config.Kids ?? [])
        {
            if (child.Field == "MorphoSyntaxAnalysisRA" && sameGramInfo)
                continue;
            content.Append(Field(sense, path.Add(child), filtered, info));
            if (child.CssClassNameOverride == "headword-classified")
            {
                content.Append(numberSpan);
                numberSpan = "";
            }
        }
        if (content.Length == 0)
            return "";
        var tag = config.Block ? "div" : "span";
        return $"<span class=\"sensecontent\">{numberSpan}<{tag} class=\"{Attr(config.ItemClassAttribute ?? "")}\" entryguid=\"g{sense.Owner}\">{content}</{tag}></span>";
    }

    private string SenseNumberSpan(ConfigNode config, LexObject sense, bool filtered, ref SenseInfo info)
    {
        var count = info.SenseCounter;
        if (filtered && sense.OwnerField == "Senses" && _lex.Owner(sense) is { } owner)
        {
            var outline = OutlineNumber(sense);
            if (outline.Length != 0)
                count = int.Parse(outline.Split('.')[^1], CultureInfo.InvariantCulture);
            _ = owner;
        }
        string next;
        switch (config.Options!.NumberingStyle)
        {
            case "%a":
                next = ((char)(64 + count)).ToString().ToLowerInvariant();
                break;
            case "%A":
                next = ((char)(64 + count)).ToString();
                break;
            case "%i":
                next = Roman(count).ToLowerInvariant();
                break;
            case "%I":
                next = Roman(count);
                break;
            default:
                next = count.ToString(CultureInfo.CurrentCulture);
                if (_p.Homographs.WritingSystem is { } numberWs && _ws.TryGetValue(numberWs, out var facts) && facts.Digits is { Count: 10 } digits)
                {
                    for (var digit = 0; digit < 10; digit++)
                        next = next.Replace(digit.ToString(CultureInfo.InvariantCulture), digits[digit]);
                }
                break;
        }
        info.SenseOutlineNumber = info.ParentSenseNumberingStyle switch
        {
            "%j" => info.SenseOutlineNumber + next,
            "%." => info.SenseOutlineNumber + "." + next,
            _ => next,
        };
        if (string.IsNullOrEmpty(info.SenseOutlineNumber))
            return "";
        var ws = string.IsNullOrEmpty(_p.Homographs.WritingSystem) ? "en" : _p.Homographs.WritingSystem;
        return $"<span class=\"sensenumber\" lang=\"{Attr(ws)}\">{Escape(info.SenseOutlineNumber)}</span>";
    }

    private static string Roman(int number)
    {
        (int Value, string Numeral)[] numerals =
        [
            (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I"),
        ];
        var roman = new StringBuilder();
        foreach (var (value, numeral) in numerals)
        {
            while (number >= value)
            {
                roman.Append(numeral);
                number -= value;
            }
        }
        return roman.ToString();
    }

    // ---- escaping, as .NET's XmlWriter does it ----

    private static string Escape(string text)
    {
        if (text.AsSpan().IndexOfAny("&<>\r\n") < 0)
            return text;
        var escaped = new StringBuilder(text.Length + 16);
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '&':
                    escaped.Append("&amp;");
                    break;
                case '<':
                    escaped.Append("&lt;");
                    break;
                case '>':
                    escaped.Append("&gt;");
                    break;
                case '\r':
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                        i++;
                    escaped.Append("\r\n");
                    break;
                case '\n':
                    escaped.Append("\r\n");
                    break;
                default:
                    escaped.Append(text[i]);
                    break;
            }
        }
        return escaped.ToString();
    }

    private static string Attr(string text)
    {
        if (text.AsSpan().IndexOfAny("&<>\"\r\n\t") < 0)
            return text;
        return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;")
            .Replace("\r", "&#xD;").Replace("\n", "&#xA;").Replace("\t", "&#x9;");
    }
}
