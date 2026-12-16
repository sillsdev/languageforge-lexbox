using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using SIL.LCModel;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Infrastructure;

namespace MiniLcm.DictionaryRendering.Parity.Tests;

/// <summary>
/// The renderer never loads liblcm; what it needs of liblcm's model is baked into MiniLcm.DictionaryRendering/Schema.
/// These tests make the tables from liblcm and compare. A difference rewrites the file and fails: review it and commit.
/// </summary>
[Trait("Category", "Parity")]
public class BakedSchemaTests(Sena3ParityFixture fixture) : IClassFixture<Sena3ParityFixture>
{
    /// <summary>Classes that hold texts, parses and Scripture: never part of a dictionary entry.</summary>
    private static readonly string[] SkippedClassPrefixes =
    [
        "Wfi", "Scr", "Chk", "Segment", "ConstChart", "DsChart", "DsDiscourse", "RnGenericRec", "RnResearchNbk", "CmDomainQ",
        "CmBaseAnnotation", "CmIndirectAnnotation", "PunctuationForm", "Text", "CmAgent", "UserView", "CmOverlay", "CmFilter",
        "StFootnote", "Note",
    ];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>liblcm's field list (the metadata cache): kind, destination class, computed or stored. Custom fields excluded.</summary>
    [Fact]
    public void FieldTableMatchesLiblcm()
    {
        var mdc = (IFwMetaDataCacheManaged)fixture.Api.Cache.MetaDataCacheAccessor;
        var classes = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var clid in mdc.GetClassIds().OrderBy(id => id))
        {
            var name = mdc.GetClassName(clid);
            if (SkippedClassPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal)))
                continue;
            var fields = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (var flid in mdc.GetFields(clid, false, (int)CellarPropertyTypeFilter.All))
            {
                if (mdc.IsCustom(flid))
                    continue;
                var dst = mdc.GetDstClsName(flid);
                fields[mdc.GetFieldName(flid)] = new
                {
                    kind = KindName(mdc.GetFieldType(flid)),
                    @class = string.IsNullOrEmpty(dst) ? null : dst,
                    @virtual = mdc.get_IsVirtual(flid) ? true : (bool?)null,
                };
            }
            classes[name] = new { @base = clid == 0 ? null : mdc.GetBaseClsName(clid), fields };
        }
        Check("lcm-fields.json", Serialize(classes));
    }

    /// <summary>
    /// The C# types FLEx's generator finds by reflection when it works out a configuration node's property type
    /// (ConfiguredLcmGenerator.GetTypeForConfigurationNode): every type reachable from the entry and reversal entry
    /// classes, with its properties and what it is assignable to.
    /// </summary>
    [Fact]
    public void TypeTableMatchesLiblcm()
    {
        var lcm = typeof(ILexEntry).Assembly;
        var types = new SortedDictionary<string, object>(StringComparer.Ordinal);
        var queue = new Queue<Type>();
        var seen = new HashSet<Type>();
        void Enqueue(Type? type)
        {
            if (type != null && type.Assembly == lcm && seen.Add(type))
                queue.Enqueue(type);
        }
        Enqueue(lcm.GetType("SIL.LCModel.DomainImpl.LexEntry"));
        Enqueue(lcm.GetType("SIL.LCModel.DomainImpl.ReversalIndexEntry"));
        while (queue.Count > 0)
        {
            var type = queue.Dequeue();
            var properties = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                // Explicit interface implementations; FLEx looks names up on the interfaces instead.
                if (property.Name.Contains('.') || property.GetIndexParameters().Length > 0)
                    continue;
                // Two properties of one name (a 'new' redeclaration): GetProperty would throw, so FLEx finds neither.
                if (properties.ContainsKey(property.Name))
                {
                    properties[property.Name] = new { ambiguous = true };
                    continue;
                }
                var propertyType = property.PropertyType;
                properties[property.Name] = new
                {
                    type = TypeName(propertyType),
                    nonPublic = property.GetMethod is { IsPublic: false } ? true : (bool?)null,
                };
                Enqueue(propertyType);
                if (propertyType.IsGenericType)
                    Enqueue(propertyType.GetGenericArguments()[0]);
            }
            foreach (var @interface in type.GetInterfaces())
                Enqueue(@interface);
            types[TypeName(type)] = new
            {
                interfaces = type.GetInterfaces().Where(i => i.Assembly == lcm).Select(TypeName).Order(StringComparer.Ordinal).ToArray(),
                properties,
            };
        }
        // Types a property returns that come from elsewhere (string, ITsString, IEnumerable<T>...): only what FLEx asks of them.
        var others = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var type in seen.SelectMany(t => t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                     .Select(p => p.PropertyType).Distinct())
            others.TryAdd(TypeName(type), Describe(type));
        foreach (var type in seen)
            others[TypeName(type)] = Describe(type);
        Check("lcm-types.json", Serialize(new { types, kinds = others }));
    }

    private static object Describe(Type type) => new
    {
        generic = type.IsGenericType ? TypeName(type.GetGenericArguments()[0]) : null,
        vector = typeof(ILcmVector).IsAssignableFrom(type) ? true : (bool?)null,
        stText = typeof(IStText).IsAssignableFrom(type) ? true : (bool?)null,
        picture = typeof(ICmPicture).IsAssignableFrom(type) ? true : (bool?)null,
        file = typeof(ICmFile).IsAssignableFrom(type) ? true : (bool?)null,
        moForm = typeof(IMoForm).IsAssignableFrom(type) ? true : (bool?)null,
        possibility = typeof(ICmPossibility).IsAssignableFrom(type) ? true : (bool?)null,
        cmObject = typeof(ICmObject).IsAssignableFrom(type) ? true : (bool?)null,
    };

    private static string TypeName(Type type) => type.IsGenericType
        ? $"{type.GetGenericTypeDefinition().FullName}<{string.Join(",", type.GetGenericArguments().Select(TypeName))}>"
        : type.FullName ?? type.Name;

    /// <summary>The enum has two names for some values (Boolean and Min, OwningAtomic and MinObj); use the meaningful one.</summary>
    private static string KindName(int type) => (CellarPropertyType)type switch
    {
        CellarPropertyType.Boolean => "Boolean",
        CellarPropertyType.OwningAtomic => "OwningAtomic",
        CellarPropertyType.ReferenceAtomic => "ReferenceAtomic",
        var kind => kind.ToString(),
    };

    private static string Serialize(object value) =>
        JsonSerializer.Serialize(value, new JsonSerializerOptions(Indented)
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        }).ReplaceLineEndings("\n") + "\n";

    private static void Check(string fileName, string generated, [CallerFilePath] string here = "")
    {
        var path = Path.Combine(Path.GetDirectoryName(here)!, "..", "MiniLcm.DictionaryRendering", "Schema", fileName);
        var current = File.Exists(path) ? File.ReadAllText(path).ReplaceLineEndings("\n") : null;
        if (current == generated)
            return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, generated);
        Assert.Fail($"{fileName} did not match liblcm and was rewritten. Review the change and commit it.");
    }
}
