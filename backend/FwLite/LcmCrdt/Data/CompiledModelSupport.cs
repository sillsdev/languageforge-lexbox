using System.Runtime.Serialization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SIL.Harmony.Changes;
using SIL.Harmony.Core;
using SIL.Harmony.Db;

namespace LcmCrdt.Data;

/// <summary>
/// Support for the EF Core compiled model of <see cref="LcmCrdtDbContext"/> (see <c>CompiledModel/</c>).
/// <para>
/// Harmony configures the JSON converters of <c>ChangeEntities.Change</c> and <c>Snapshots.Entity</c> as lambdas that
/// capture the <see cref="SIL.Harmony.HarmonyConfig"/>'s <see cref="JsonSerializerOptions"/> instance. EF cannot emit
/// such a closure as code, so while the compiled model is generated (LcmCrdt.Tests CompiledModelTests) those two converters are swapped for equivalent
/// ones that read the options from <see cref="HarmonyJsonOptions"/>, which is set from the DI container's
/// <see cref="SIL.Harmony.HarmonyConfig"/> before the compiled model is used.
/// </para>
/// The runtime-built model (fallback: <see cref="LcmCrdtConfig.UseCompiledModel"/> = false) is not affected by this class.
/// </summary>
public static class CompiledModelSupport
{
    private static JsonSerializerOptions? _harmonyJsonOptions;

    /// <summary>
    /// Harmony's serializer options used by the compiled model's Change / Snapshot converters.
    /// The compiled model is a process-wide singleton, so the first container's options win. The runtime-built model is cached
    /// per DI container instead; the apps have a single container, and every container builds equivalent options
    /// (from <see cref="LcmCrdtKernel.ConfigureCrdt"/>), so this only matters if containers configure Harmony's JSON differently.
    /// </summary>
    public static JsonSerializerOptions HarmonyJsonOptions =>
        _harmonyJsonOptions ?? throw new InvalidOperationException("Compiled model used before Harmony's JSON options were registered");

    internal static void RegisterHarmonyJsonOptions(JsonSerializerOptions options)
    {
        Interlocked.CompareExchange(ref _harmonyJsonOptions, options, null);
    }

    // These replicate SIL.Harmony's ChangeEntityConfig / SnapshotEntityConfig converters exactly,
    // except that the options are read from HarmonyJsonOptions instead of a captured instance.
    public static string SerializeChange(IChange change) => JsonSerializer.Serialize(change, HarmonyJsonOptions);

    public static IChange DeserializeChange(string json) =>
        JsonSerializer.Deserialize<IChange>(json, HarmonyJsonOptions) ??
        throw new SerializationException("Could not deserialize Change: " + json);

    public static string SerializeObject(IObjectBase entity) => JsonSerializer.Serialize(entity, HarmonyJsonOptions);

    public static IObjectBase DeserializeObject(string json) =>
        JsonSerializer.Deserialize<IObjectBase>(json, HarmonyJsonOptions) ??
        throw new SerializationException($"Could not deserialize Entry: {json}");

    internal static void ApplyGenerationOverrides(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ChangeEntity<IChange>>().Property(c => c.Change)
            .HasConversion(new ValueConverter<IChange, string>(
                change => SerializeChange(change),
                json => DeserializeChange(json)));
        modelBuilder.Entity<ObjectSnapshot>().Property(s => s.Entity)
            .HasConversion(new ValueConverter<IObjectBase, string>(
                entity => SerializeObject(entity),
                json => DeserializeObject(json)));
    }
}
