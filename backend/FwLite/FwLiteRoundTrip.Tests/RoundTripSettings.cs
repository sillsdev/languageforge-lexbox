using System.Text.RegularExpressions;
using FwDataMiniLcmBridge;

namespace FwLiteRoundTrip.Tests;

/// <summary>Read from environment variables so the same settings work from the IDE and the CLI. See README.md.</summary>
public sealed record RoundTripSettings(bool Enabled, string SourceFolder, string WorkFolder, string[] ProjectFilters, bool KeepWorkFiles, bool ReuseImport)
{
    public const string EnabledVar = "LCM_ROUNDTRIP";

    public static RoundTripSettings FromEnvironment()
    {
        static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;
        return new RoundTripSettings(
            Enabled: Env(EnabledVar) is "1" or "true",
            SourceFolder: Env("LCM_ROUNDTRIP_SOURCE") ?? new FwDataBridgeConfig().ProjectsFolder,
            WorkFolder: Env("LCM_ROUNDTRIP_WORKDIR") ?? Path.Combine(Path.GetTempPath(), "lcm-roundtrip"),
            ProjectFilters: (Env("LCM_ROUNDTRIP_PROJECTS") ?? "*").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
            KeepWorkFiles: Env("LCM_ROUNDTRIP_KEEP") is "1" or "true",
            ReuseImport: Env("LCM_ROUNDTRIP_REUSE") is "1" or "true");
    }

    /// <summary>Project folders under <see cref="SourceFolder"/> that hold a matching .fwdata and pass the filters.</summary>
    public IEnumerable<string> FindProjects()
    {
        if (!Directory.Exists(SourceFolder)) return [];
        var filters = ProjectFilters.Select(f => new Regex(
            "^" + string.Join(".*", f.Split('*').Select(Regex.Escape)) + "$", RegexOptions.IgnoreCase)).ToList();
        return Directory.EnumerateDirectories(SourceFolder)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(name => File.Exists(Path.Combine(SourceFolder, name, name + ".fwdata")))
            .Where(name => filters.Any(f => f.IsMatch(name)))
            .Order(StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>Skips unless <c>LCM_ROUNDTRIP=1</c>: the theory reads real local FLEx projects and takes minutes per project.</summary>
public sealed class RoundTripTheoryAttribute : TheoryAttribute
{
    public RoundTripTheoryAttribute()
    {
        if (!RoundTripSettings.FromEnvironment().Enabled)
            Skip = $"Local round-trip harness: set {RoundTripSettings.EnabledVar}=1 to run against the FLEx projects on this machine.";
    }
}
