using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using LcmCrdt.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Scaffolding;
using Microsoft.EntityFrameworkCore.Sqlite.Design.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SIL.Harmony.Config;

namespace LcmCrdt.Tests;

/// <summary>
/// Guards the EF Core compiled model in LcmCrdt/CompiledModel.
/// When <see cref="CompiledModelIsUpToDate"/> fails, regenerate it by running that test with
/// <c>REGENERATE_COMPILED_MODEL=true</c> and commit the result.
/// </summary>
public partial class CompiledModelTests : IAsyncLifetime
{
    private const string ModelNamespace = "LcmCrdt.CompiledModel";
    private ServiceProvider _compiledServices = null!;
    private ServiceProvider _runtimeServices = null!;
    private AsyncServiceScope _compiledScope;
    private AsyncServiceScope _runtimeScope;

    public async Task InitializeAsync()
    {
        (_compiledServices, _compiledScope) = await CreateScope(useCompiledModel: true);
        (_runtimeServices, _runtimeScope) = await CreateScope(useCompiledModel: false);
    }

    private static async Task<(ServiceProvider, AsyncServiceScope)> CreateScope(bool useCompiledModel)
    {
        var services = new ServiceCollection()
            .AddTestLcmCrdtClient()
            .Configure<LcmCrdtConfig>(c => c.UseCompiledModel = useCompiledModel)
            .BuildServiceProvider();
        var scope = services.CreateAsyncScope();
        // the db is never opened, a project context is just required to create a DbContext
        scope.ServiceProvider.GetRequiredService<CurrentProjectService>()
            .SetupProjectContextForNewDb(new("CompiledModelTest", $"compiled-model-{Guid.NewGuid():N}.sqlite"));
        await Task.CompletedTask;
        return (services, scope);
    }

    public async Task DisposeAsync()
    {
        await _compiledScope.DisposeAsync();
        await _runtimeScope.DisposeAsync();
        await _compiledServices.DisposeAsync();
        await _runtimeServices.DisposeAsync();
    }

    private static LcmCrdtDbContext CreateContext(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IDbContextFactory<LcmCrdtDbContext>>().CreateDbContext();

    [Fact]
    public void CompiledModelIsUsedByDefault()
    {
        using var context = CreateContext(_compiledScope);
        context.Model.Should().BeSameAs(CompiledModel.LcmCrdtDbContextModel.Instance);
    }

    [Fact]
    public void FallbackBuildsTheModelAtRuntime()
    {
        using var context = CreateContext(_runtimeScope);
        context.Model.Should().NotBeSameAs(CompiledModel.LcmCrdtDbContextModel.Instance);
    }

    [Fact]
    public void CompiledModelHasNoPendingModelChanges()
    {
        // compares the model from OnModelCreating with the migrations snapshot (MigrateAsync skips this check in release builds when the compiled model is used)
        using var context = CreateContext(_compiledScope);
        context.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact]
    public void CompiledModelMatchesRuntimeModel()
    {
        using var compiledContext = CreateContext(_compiledScope);
        using var runtimeContext = CreateContext(_runtimeScope);
        var compiled = compiledContext.Model.ToDebugString(MetadataDebugStringOptions.LongDefault);
        var runtime = runtimeContext.Model.ToDebugString(MetadataDebugStringOptions.LongDefault);
        // The only known difference: the compiled model stores the table mapping annotations of the Commit.HybridDateTime
        // complex type explicitly, the runtime model inherits them from Commit (same table).
        var complexTypeAnnotations = string.Join("\n",
            "          Annotations: ",
            "            Relational:FunctionName: ",
            "            Relational:Schema: ",
            "            Relational:SqlQuery: ",
            "            Relational:TableName: Commits",
            "            Relational:ViewName: ",
            "            Relational:ViewSchema: ",
            "");
        compiled = compiled.ReplaceLineEndings("\n");
        compiled.Should().Contain("ComplexType: Commit.HybridDateTime#HybridDateTime\n").And.Contain(complexTypeAnnotations);
        compiled.Replace(complexTypeAnnotations, "")
            .Should().Be(runtime.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void CompiledModelPropertiesMatchRuntimeModel()
    {
        using var compiledContext = CreateContext(_compiledScope);
        using var runtimeContext = CreateContext(_runtimeScope);
        var compiled = DescribeProperties(compiledContext.Model);
        var runtime = DescribeProperties(runtimeContext.Model);
        compiled.Should().Equal(runtime);
        compiled.Should().HaveCountGreaterThan(100);
    }

    private static List<string> DescribeProperties(IModel model)
    {
        IEnumerable<IReadOnlyProperty> AllProperties(ITypeBase type) =>
            type.GetDeclaredProperties()
                .Concat(type.GetDeclaredComplexProperties().SelectMany(c => AllProperties(c.ComplexType)));
        return model.GetEntityTypes()
            .SelectMany(e => AllProperties(e))
            .Select(p =>
            {
                var converter = p.GetValueConverter();
                var comparer = p.GetValueComparer();
                var keyComparer = p.GetKeyValueComparer();
                var providerComparer = p.GetProviderValueComparer();
                return string.Join(" | ",
                    p.DeclaringType.DisplayName() + "." + p.Name,
                    p.ClrType.FullName,
                    p.IsNullable,
                    p.IsShadowProperty(),
                    p.IsConcurrencyToken,
                    p.ValueGenerated,
                    p.GetColumnName(),
                    p.GetColumnType(),
                    p.GetDefaultValueSql(),
                    p.TryGetDefaultValue(out var defaultValue) ? defaultValue?.ToString() : "<no default>",
                    p.GetMaxLength(),
                    p.GetProviderClrType()?.FullName,
                    converter?.GetType().FullName,
                    converter?.ConvertToProviderExpression.ReturnType.FullName,
                    converter?.ConvertFromProviderExpression.ReturnType.FullName,
                    comparer?.GetType().FullName,
                    keyComparer?.GetType().FullName,
                    providerComparer?.GetType().FullName,
                    p.Sentinel?.ToString(),
                    p.GetTypeMapping().GetType().FullName,
                    ((Microsoft.EntityFrameworkCore.Storage.RelationalTypeMapping)p.GetTypeMapping()).StoreType);
            })
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();
    }

    [Fact]
    public void CompiledModelIsUpToDate()
    {
        var committedDir = CompiledModelSourceDir();
        var generatedDir = Directory.CreateTempSubdirectory("lcmcrdt-compiled-model-").FullName;
        try
        {
            Generate(generatedDir);
            var regenerate = Environment.GetEnvironmentVariable("REGENERATE_COMPILED_MODEL") == "true";
            if (regenerate)
            {
                foreach (var file in Directory.GetFiles(committedDir, "*.cs")) File.Delete(file);
                foreach (var file in Directory.GetFiles(generatedDir, "*.cs"))
                    File.Copy(file, Path.Combine(committedDir, Path.GetFileName(file)));
                return;
            }

            var expectedFiles = Directory.GetFiles(generatedDir, "*.cs").Select(Path.GetFileName).Order().ToArray();
            var actualFiles = Directory.GetFiles(committedDir, "*.cs").Select(Path.GetFileName).Order().ToArray();
            actualFiles.Should().Equal(expectedFiles, "LcmCrdt/CompiledModel is out of date, regenerate it by running {0} with REGENERATE_COMPILED_MODEL=true", nameof(CompiledModelIsUpToDate));
            foreach (var file in expectedFiles)
            {
                Normalize(File.ReadAllText(Path.Combine(committedDir, file!)))
                    .Should().Be(Normalize(File.ReadAllText(Path.Combine(generatedDir, file!))),
                        "LcmCrdt/CompiledModel/{0} is out of date, regenerate it by running {1} with REGENERATE_COMPILED_MODEL=true", file, nameof(CompiledModelIsUpToDate));
            }
        }
        finally
        {
            Directory.Delete(generatedDir, true);
        }
    }

    private void Generate(string outputDir)
    {
        var options = _runtimeScope.ServiceProvider.GetRequiredService<DbContextOptions<LcmCrdtDbContext>>();
        var harmonyConfig = _runtimeScope.ServiceProvider.GetRequiredService<IOptions<HarmonyConfig>>();
        using var context = new GenerationDbContext(options, harmonyConfig);
        var model = context.GetService<IDesignTimeModel>().Model;

        var designServices = new ServiceCollection();
        designServices.AddEntityFrameworkDesignTimeServices();
        designServices.AddDbContextDesignTimeServices(context);
        new SqliteDesignTimeServices().ConfigureDesignTimeServices(designServices);
        using var designProvider = designServices.BuildServiceProvider();
        designProvider.GetRequiredService<ICompiledModelScaffolder>().ScaffoldModel(model, outputDir,
            new CompiledModelCodeGenerationOptions
            {
                ContextType = typeof(LcmCrdtDbContext),
                ModelNamespace = ModelNamespace,
                Language = "C#",
                UseNullableReferenceTypes = false,
            });
        // we pass the model explicitly with UseModel (see LcmCrdtKernel.ConfigureDbOptions), so it can be turned off
        foreach (var file in Directory.GetFiles(outputDir, "*AssemblyAttributes.cs")) File.Delete(file);
        // The scaffolder stores a converted property's sentinel as its provider value and converts it back when the
        // model loads. MediaUri doesn't survive that: default(MediaUri) has a null Authority, which comes back as "".
        // So pass default(MediaUri) as the sentinel directly, like the runtime model has it.
        foreach (var file in Directory.GetFiles(outputDir, "*.cs"))
        {
            var source = File.ReadAllText(file);
            var fixedSource = MediaUriSentinelRegex().Replace(source, "");
            if (fixedSource == source) continue;
            fixedSource = MediaUriAddPropertyRegex().Replace(fixedSource, "$1,\n                sentinel: default(MediaUri));");
            File.WriteAllText(file, fixedSource);
        }
    }

    [GeneratedRegex("""^ *\w+\.SetSentinelFromProviderValue\("sil-media:[^"]*"\);\r?\n""", RegexOptions.Multiline)]
    private static partial Regex MediaUriSentinelRegex();

    // the AddProperty call of a MediaUri property, up to its closing ");"
    [GeneratedRegex("""(AddProperty\(\s*"\w+",\s*typeof\(MediaUri\),[^;]*?)\);""")]
    private static partial Regex MediaUriAddPropertyRegex();

    // The model id is a new random guid on every generation
    private static string Normalize(string source) =>
        ModelIdRegex().Replace(source, "modelId: new Guid(\"<id>\")").ReplaceLineEndings("\n");

    [GeneratedRegex("""modelId: new Guid\("[0-9a-f-]+"\)""")]
    private static partial Regex ModelIdRegex();

    private static string CompiledModelSourceDir([CallerFilePath] string sourceFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(sourceFile)!, "..", "LcmCrdt", "CompiledModel"));

    /// <summary>
    /// Harmony's Change and Snapshot converters capture a JsonSerializerOptions instance, which can't be generated as code,
    /// so they're swapped for equivalent converters that read it from <see cref="CompiledModelSupport.HarmonyJsonOptions"/>.
    /// </summary>
    private class GenerationDbContext(DbContextOptions<LcmCrdtDbContext> options, IOptions<HarmonyConfig> harmonyConfig)
        : LcmCrdtDbContext(options, harmonyConfig)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            CompiledModelSupport.ApplyGenerationOverrides(modelBuilder);
        }
    }
}
