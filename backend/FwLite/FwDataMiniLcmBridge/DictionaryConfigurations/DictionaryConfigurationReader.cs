using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using MiniLcm.Models;

namespace FwDataMiniLcmBridge.DictionaryConfigurations;

/// <summary>
/// Reads a FLEx <c>.fwdictconfig</c> file into a <see cref="DictionaryConfiguration"/>. The file is FLEx's
/// <c>DictionaryConfigurationModel</c> written by XmlSerializer; this reads the same attributes and elements
/// (FieldWorks <c>Src/xWorks/DictionaryConfigurationModel.cs</c>, <c>ConfigurableDictionaryNode.cs</c>,
/// <c>DictionaryNodeOptions.cs</c>). It is strict: an attribute or element it doesn't know throws, so nothing in a
/// project's file is silently dropped.
/// </summary>
internal static class DictionaryConfigurationReader
{
    public static DictionaryConfiguration Read(Stream stream, string id, DictionaryConfigurationType type, bool isShippedDefault)
    {
        var root = XDocument.Load(stream).Root;
        if (root is null || root.Name.LocalName != "DictionaryConfiguration")
            throw new InvalidDataException($"Dictionary configuration '{id}' has no DictionaryConfiguration root element");
        try
        {
            return ReadModel(new Element(root), id, type, isShippedDefault);
        }
        catch (Exception e) when (e is FormatException or InvalidDataException)
        {
            throw new InvalidDataException($"Dictionary configuration '{id}' could not be read: {e.Message}", e);
        }
    }

    private static DictionaryConfiguration ReadModel(Element e, string id, DictionaryConfigurationType type, bool isShippedDefault)
    {
        var model = new DictionaryConfiguration
        {
            Id = id,
            Type = type,
            IsShippedDefault = isShippedDefault,
            Name = e.String("name"),
            Version = e.Int("version"),
            LastModified = e.String("lastModified") is { } date
                ? DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture)
                : null,
            AllPublications = e.Bool("allPublications"),
            WritingSystem = e.String("writingSystem"),
            IsRootBased = e.Bool("isRootBased"),
        };
        foreach (var child in e.Children())
        {
            switch (child.Name)
            {
                case "ConfigurationItem":
                    model.Parts.Add(ReadNode(child));
                    break;
                case "SharedItems":
                    model.SharedItems.AddRange(child.Children("ConfigurationItem").Select(ReadNode));
                    child.Done();
                    break;
                case "Publications":
                    model.Publications.AddRange(child.Children("Publication").Select(ReadText));
                    child.Done();
                    break;
                case "HomographConfiguration":
                    model.HomographConfiguration = ReadHomographConfiguration(child);
                    break;
                case "Pictures":
                    model.Pictures = new DictionaryPictureConfiguration
                    {
                        Alignment = child.Enum("alignment", DictionaryAlignment.Right),
                        Width = child.Double("width") ?? 1.0,
                        Height = child.Double("height") ?? 1.0,
                    };
                    child.Done();
                    break;
                default:
                    throw child.Unknown();
            }
        }
        e.Done();
        return model;
    }

    private static DictionaryHomographConfiguration ReadHomographConfiguration(Element e)
    {
        var homographs = new DictionaryHomographConfiguration
        {
            ShowHwNumInReversalCrossRef = e.Bool("showHwNumInReversalCrossRef"),
            ShowHwNumInCrossRef = e.Bool("showHwNumInCrossRef"),
            ShowHwNumber = e.Bool("showHwNumber"),
            ShowSenseNumberReversal = e.Bool("showSenseNumberReversal"),
            ShowSenseNumber = e.Bool("showSenseNumber"),
            HomographNumberBefore = e.Bool("homographNumberBefore"),
            HomographWritingSystem = e.String("homographWritingSystem"),
            CustomHomographNumbers = e.String("customHomographNumbers"),
        };
        e.Done();
        return homographs;
    }

    private static DictionaryConfigurationNode ReadNode(Element e)
    {
        var node = new DictionaryConfigurationNode
        {
            Name = e.String("name"),
            NameSuffix = e.String("nameSuffix"),
            IsEnabled = e.Bool("isEnabled"),
            IsDuplicate = e.Bool("isDuplicate"),
            IsCustomField = e.Bool("isCustomField"),
            HideCustomFields = e.Bool("hideCustomFields"),
            Style = e.String("style"),
            StyleType = e.Enum("styleType", DictionaryStyleType.Default),
            Before = e.String("before"),
            Between = e.String("between"),
            After = e.String("after"),
            Field = e.String("field"),
            SubField = e.String("subField"),
            CssClassNameOverride = e.String("cssClassNameOverride"),
        };
        foreach (var child in e.Children())
        {
            if (child.Name == "ConfigurationItem")
            {
                node.Children.Add(ReadNode(child));
                continue;
            }
            if (child.Name == "ReferenceItem")
            {
                node.ReferenceItem = ReadText(child);
                continue;
            }
            if (node.Options is not null) throw new InvalidDataException($"node '{node.Name}' has more than one options element");
            node.Options = ReadOptions(child);
        }
        e.Done();
        return node;
    }

    private static DictionaryNodeOptions ReadOptions(Element e)
    {
        DictionaryNodeOptions options = e.Name switch
        {
            "WritingSystemOptions" => ReadWritingSystemOptions(e, new DictionaryWritingSystemOptions()),
            "WritingSystemAndParaOptions" => ReadWritingSystemOptions(e,
                new DictionaryWritingSystemAndParaOptions { DisplayEachInAParagraph = e.Bool("displayInParagraph") }),
            "ReferringSenseOptions" => new DictionaryReferringSenseOptions
            {
                WritingSystemOptions = e.Children("WritingSystemOptions")
                    .Select(ws => ReadWritingSystemOptions(ws, new DictionaryWritingSystemOptions()))
                    .SingleOrDefault()
            },
            "ListTypeOptions" => ReadListOptions(e, new DictionaryListOptions()),
            "ComplexFormOptions" => ReadListOptions(e,
                new DictionaryListAndParaOptions { DisplayEachInAParagraph = e.Bool("displayEachComplexFormInParagraph") }),
            "SenseOptions" => new DictionarySenseOptions
            {
                NumberStyle = e.String("numberStyle"),
                BeforeNumber = e.String("numberBefore"),
                NumberingStyle = e.String("numberingStyle"),
                ParentSenseNumberingStyle = e.String("parentSenseNumberingStyle"),
                AfterNumber = e.String("numberAfter"),
                NumberEvenASingleSense = e.Bool("numberSingleSense"),
                ShowSharedGrammarInfoFirst = e.Bool("showSingleGramInfoFirst"),
                DisplayEachSenseInAParagraph = e.Bool("displayEachSenseInParagraph"),
                DisplayFirstSenseInline = e.Bool("displayFirstSenseInline"),
            },
            "PictureOptions" => new DictionaryPictureOptions
            {
                MinimumHeight = e.Float("minimumHeight"),
                MinimumWidth = e.Float("minimumWidth"),
                MaximumHeight = e.Float("maximumHeight"),
                MaximumWidth = e.Float("maximumWidth"),
                PictureLocation = e.Enum("pictureLocation", DictionaryAlignment.Right),
                StackMultiplePictures = e.Bool("stackPictures"),
            },
            "GroupingOptions" => new DictionaryGroupingOptions
            {
                Description = e.TextOrNull(),
                DisplayEachInAParagraph = e.Bool("displayGroupInParagraph"),
            },
            _ => throw e.Unknown(),
        };
        e.Done();
        return options;
    }

    private static T ReadWritingSystemOptions<T>(Element e, T options) where T : DictionaryWritingSystemOptions
    {
        options.WritingSystemType = e.Enum("writingSystemType", DictionaryWritingSystemType.Vernacular);
        options.DisplayWritingSystemAbbreviations = e.Bool("displayWSAbreviation");
        options.Options.AddRange(e.Children("Option").Select(ReadOption));
        e.Done();
        return options;
    }

    private static T ReadListOptions<T>(Element e, T options) where T : DictionaryListOptions
    {
        options.ListId = e.Enum("list", DictionaryListId.None);
        options.Options.AddRange(e.Children("Option").Select(ReadOption));
        e.Done();
        return options;
    }

    private static string ReadText(Element e)
    {
        var text = e.Text();
        e.Done();
        return text;
    }

    private static DictionaryOption ReadOption(Element e)
    {
        var option = new DictionaryOption { Id = e.String("id") ?? "", IsEnabled = e.Bool("isEnabled") };
        e.Done();
        return option;
    }

    /// <summary>
    /// An element that remembers which attributes and child elements were read, so <see cref="Done"/> can refuse
    /// any it doesn't know.
    /// </summary>
    private sealed class Element(XElement element)
    {
        private readonly HashSet<string> _readAttributes = [];
        private readonly HashSet<XElement> _readChildren = [];
        private bool _readText;

        public string Name => element.Name.LocalName;

        public string? String(string name)
        {
            _readAttributes.Add(name);
            return element.Attribute(name)?.Value;
        }

        public bool Bool(string name) => String(name) is { } value && XmlConvert.ToBoolean(value);
        public int Int(string name) => String(name) is { } value ? XmlConvert.ToInt32(value) : 0;
        public float Float(string name) => String(name) is { } value ? XmlConvert.ToSingle(value) : 0;
        public double? Double(string name) => String(name) is { } value ? XmlConvert.ToDouble(value) : null;

        /// <summary>Reads an enum written by XmlSerializer's [XmlEnum] names, which are the member names in lower camel case.</summary>
        public TEnum Enum<TEnum>(string name, TEnum absent) where TEnum : struct, Enum
        {
            if (String(name) is not { } value) return absent;
            if (System.Enum.GetNames<TEnum>().FirstOrDefault(n => string.Equals(n, value, StringComparison.OrdinalIgnoreCase)) is { } match)
                return System.Enum.Parse<TEnum>(match);
            throw new InvalidDataException($"'{value}' is not a known {name} on {Name}");
        }

        public string Text()
        {
            _readText = true;
            return element.Value;
        }

        public string? TextOrNull()
        {
            _readText = true;
            return element.Nodes().OfType<XText>().Any() ? element.Value : null;
        }

        public IEnumerable<Element> Children(string? name = null)
        {
            foreach (var child in element.Elements())
            {
                if (name is not null && child.Name.LocalName != name) continue;
                _readChildren.Add(child);
                yield return new Element(child);
            }
        }

        public InvalidDataException Unknown() => new($"unknown element '{Name}'");

        public void Done()
        {
            var unknownAttribute = element.Attributes()
                .FirstOrDefault(a => !a.IsNamespaceDeclaration && a.Name.Namespace == XNamespace.None && !_readAttributes.Contains(a.Name.LocalName));
            if (unknownAttribute is not null)
                throw new InvalidDataException($"unknown attribute '{unknownAttribute.Name.LocalName}' on {Name}");
            var unknownChild = element.Elements().FirstOrDefault(c => !_readChildren.Contains(c));
            if (unknownChild is not null)
                throw new InvalidDataException($"unknown element '{unknownChild.Name.LocalName}' in {Name}");
            if (!_readText && element.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)))
                throw new InvalidDataException($"unexpected text in {Name}");
        }
    }
}
