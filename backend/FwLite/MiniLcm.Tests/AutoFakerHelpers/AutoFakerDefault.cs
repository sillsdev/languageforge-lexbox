using System.Text.Json;
using MiniLcm.Media;
using MiniLcm.Models.FieldWorks;
using Soenneker.Utils.AutoBogus.Config;
using Soenneker.Utils.AutoBogus.Context;
using Soenneker.Utils.AutoBogus.Generators;
using Soenneker.Utils.AutoBogus.Override;
using SystemTextJsonPatch;

namespace MiniLcm.Tests.AutoFakerHelpers;

public static class AutoFakerDefault
{
    public static readonly AutoFakerConfig Config = MakeConfig();

    public static AutoFakerConfig MakeConfig(string[]? validWs = null, int repeatCount = 5, bool minimalRichSpans = false)
    {
        return new AutoFakerConfig()
        {
            RepeatCount = repeatCount,
            SkipPaths = [
                // I opened an issue, because I would expect this to be WritingSystem instead of string[]
                // https://github.com/soenneker/soenneker.utils.autobogus/issues/831
                $"{typeof(string[]).FullName}.{nameof(WritingSystem.LatinExemplars)}"
            ],
            Overrides =
            [
                new MultiStringOverride(validWs),
                new RichMultiStringOverride(validWs),
                new RichSpanOverride(minimalRichSpans),
                new WritingSystemIdOverride(validWs),
                new ObjectWithIdOverride(),
                new OrderableOverride(),
                new ColorOverride(),
                //these are too complicated to generate, so we'll just use null for tests
                new SimpleOverride<RichTextObjectData>(context => context.Instance = null!),
                //Harmony's Change<T>.ExtensionData keeps properties from other client versions; a new change has none
                new SimpleOverride<Dictionary<string, JsonElement>>(context => context.Instance =
                    context.GenerateName == "ExtensionData" ? null! : new Dictionary<string, JsonElement> { ["Text"] = JsonSerializer.SerializeToElement("value") }),
                new SimpleOverride<JsonElement>(context => context.Instance = JsonSerializer.SerializeToElement(new { Name = "value" })),
                new SimpleOverride<JsonElement?>(context => context.Instance = JsonSerializer.SerializeToElement(new { Name = "value" })),
                //the type in the id has to be that of the value, which can't be generated because it is a union
                new SimpleOverride<CustomFields>(context => context.Instance = new CustomFields
                {
                    [CustomFieldId.FromName(CustomFieldEntityType.Sense, "Text", CustomFieldType.SingleLineString)] = new(new RichString("text", "en")),
                    [CustomFieldId.FromName(CustomFieldEntityType.Sense, "Date", CustomFieldType.Date)] = new(new CustomFieldDate(2000, 1)),
                }),
                //these contain each other, so generating them takes minutes
                new SimpleOverride<FwFeatureStructure>(context => context.Instance = new FwFeatureStructure
                {
                    Id = Guid.NewGuid(),
                    TypeId = Guid.NewGuid(),
                    Values =
                    [
                        new() { Id = Guid.NewGuid(), Kind = FwFeatureValueKind.AnyOf, FeatureId = Guid.NewGuid(), SymbolIds = [Guid.NewGuid(), Guid.NewGuid()] },
                        new()
                        {
                            Id = Guid.NewGuid(),
                            Kind = FwFeatureValueKind.Complex,
                            Alternatives = new() { Id = Guid.NewGuid(), Structures = [new() { Id = Guid.NewGuid() }] },
                        },
                    ],
                }),
                new SimpleOverride<PartOfSpeech>(context =>
                {
                    if (context.Instance is PartOfSpeech pos)
                    {
                        pos.Predefined = false;
                    }
                }, true),
                new SimpleOverride<SemanticDomain>(context =>
                {
                    if (context.Instance is SemanticDomain domain)
                    {
                        domain.Predefined = false;
                        // LCM stores hierarchy codes in Abbreviation; keep a single "en" value aligned with Code
                        // so FwData round-trips match (GetSemanticDomainCode vs multi-WS Abbreviation).
                        var code = !string.IsNullOrEmpty(domain.Code)
                            ? domain.Code
                            : SemanticDomain.CodeFromAbbreviation(domain.Abbreviation);
                        if (string.IsNullOrEmpty(code))
                            code = "1";
                        domain.Abbreviation = new MultiString { { "en", code } };
                        domain.Code = code;
                        domain.Description ??= new RichMultiString();
                    }
                }, true),
                new SimpleOverride<Publication>(context =>
                {
                    // The main publication is a controlled singleton; faked publications must never claim to be it.
                    if (context.Instance is Publication publication)
                    {
                        publication.IsMain = false;
                    }
                }, true),
                new PredicateOverride<MorphTypeKind>(morph =>
                {
                    // Unknown values map to null and get replaced with MorphType.Stem so they're not round-tripped
                    return morph is not MorphTypeKind.Unknown;
                }, true),
                new SimpleOverride<MediaUri>(context =>
                {
                    // MediaUri values created by AutoFaker should use NotFound authority since they don't point at actual files
                    // We keep the FileId so that distinct pictures will still have distincy MediaUri values
                    context.Instance = new MediaUri(context.Instance.As<MediaUri>().FileId, MediaUri.NotFoundAuthority);
                }, false),
                new SimpleGenericOverride(typeof(JsonPatchDocument<>), context =>
                {
                    context.Instance = Activator.CreateInstance(context.GenerateType.Type!)!;
                }, false),
                new SimpleOverride<JsonSerializerOptions>(context =>
                {
                    var typeName = context.GenerateType.Type?.FullName;
                    throw new InvalidOperationException(
                        $"You should not be generating JsonSerializerOptions. You're probably didn't intend to generate an instance of the current type: {typeName}.");
                }, false)
            ]
        };
    }

    private class PredicateOverride<T>(Func<T, bool> predicate, bool preInit = false) : AutoFakerOverride<T>
    {
        public override bool Preinitialize { get; } = preInit;

        public override void Generate(AutoFakerOverrideContext context)
        {
            var value = context.Instance;
            while (value is not T instance || !predicate(instance))
            {
                value = context.AutoFaker.Generate<T>();
            }
            context.Instance = value;
        }
    }
}

public class SimpleOverride<T>(Action<AutoFakerOverrideContext> execute, bool preInit = false) : AutoFakerOverride<T>
{
    public override bool Preinitialize { get; } = preInit;

    public override void Generate(AutoFakerOverrideContext context)
    {
        execute(context);
    }
}

public class SimpleGenericOverride(Type genericTypeDefinition, Action<AutoFakerOverrideContext> execute, bool preInit = false) : AutoFakerGeneratorOverride
{
    public override bool Preinitialize { get; } = preInit;

    public override bool CanOverride(AutoFakerContext context)
    {
        return context.GenerateType.IsGenericType && context.GenerateType.GetGenericTypeDefinition() == genericTypeDefinition;
    }

    public override void Generate(AutoFakerOverrideContext context)
    {
        execute(context);
    }
}
