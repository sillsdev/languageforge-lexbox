using MiniLcm.Models;

namespace FwDataMiniLcmBridge.DictionaryConfigurations;

/// <summary>
/// Finds a FLEx project's Dictionary Configurations the way FLEx lists them: the project's own files under
/// <c>ConfigurationSettings/Dictionary</c> and <c>ConfigurationSettings/ReversalIndex</c>, plus FLEx's shipped
/// defaults (embedded from FieldWorks <c>DistFiles/Language Explorer/DefaultConfigurations</c>) for any file name
/// the project hasn't saved its own copy of.
/// </summary>
internal static class DictionaryConfigurationStore
{
    public const string FileExtension = ".fwdictconfig";
    private const string ShippedDefaultsPrefix = "ShippedDefaults/";

    private static readonly (string Folder, DictionaryConfigurationType Type)[] Folders =
    [
        ("Dictionary", DictionaryConfigurationType.Dictionary),
        ("ReversalIndex", DictionaryConfigurationType.ReversalIndex),
    ];

    public static IEnumerable<DictionaryConfiguration> ReadAll(string projectFolder)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (folder, type) in Folders)
        {
            var directory = ProjectDirectory(projectFolder, folder);
            if (!Directory.Exists(directory)) continue;
            foreach (var file in Directory.EnumerateFiles(directory, "*" + FileExtension).Order(StringComparer.OrdinalIgnoreCase))
            {
                var id = $"{folder}/{Path.GetFileNameWithoutExtension(file)}";
                ids.Add(id);
                yield return ReadProjectFile(file, id, type);
            }
        }
        foreach (var (id, type) in ShippedDefaultIds())
        {
            if (ids.Contains(id)) continue;
            yield return ReadShippedDefault(id, type);
        }
    }

    public static DictionaryConfiguration? Read(string projectFolder, string id)
    {
        var separator = id.IndexOf('/');
        if (separator <= 0 || separator == id.Length - 1) return null;
        var folder = id[..separator];
        var name = id[(separator + 1)..];
        if (name.IndexOfAny(['/', '\\']) >= 0 || name is "." or "..") return null;
        var match = Folders.FirstOrDefault(f => string.Equals(f.Folder, folder, StringComparison.OrdinalIgnoreCase));
        if (match.Folder is null) return null;

        var directory = ProjectDirectory(projectFolder, match.Folder);
        var file = Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*" + FileExtension)
                .FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase))
            : null;
        if (file is not null) return ReadProjectFile(file, $"{match.Folder}/{Path.GetFileNameWithoutExtension(file)}", match.Type);

        var shipped = ShippedDefaultIds().FirstOrDefault(d => string.Equals(d.Id, $"{match.Folder}/{name}", StringComparison.OrdinalIgnoreCase));
        return shipped.Id is null ? null : ReadShippedDefault(shipped.Id, shipped.Type);
    }

    private static string ProjectDirectory(string projectFolder, string folder) =>
        Path.Combine(projectFolder, "ConfigurationSettings", folder);

    private static DictionaryConfiguration ReadProjectFile(string file, string id, DictionaryConfigurationType type)
    {
        using var stream = File.OpenRead(file);
        return DictionaryConfigurationReader.Read(stream, id, type, isShippedDefault: false);
    }

    private static IEnumerable<(string Id, DictionaryConfigurationType Type)> ShippedDefaultIds()
    {
        foreach (var resource in typeof(DictionaryConfigurationStore).Assembly.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            if (!resource.StartsWith(ShippedDefaultsPrefix, StringComparison.Ordinal) || !resource.EndsWith(FileExtension, StringComparison.Ordinal)) continue;
            // The resource name keeps the folder with whichever separator the build machine used.
            var id = resource[ShippedDefaultsPrefix.Length..^FileExtension.Length].Replace('\\', '/');
            var folder = id[..id.IndexOf('/')];
            yield return (id, Folders.Single(f => f.Folder == folder).Type);
        }
    }

    private static DictionaryConfiguration ReadShippedDefault(string id, DictionaryConfigurationType type)
    {
        var assembly = typeof(DictionaryConfigurationStore).Assembly;
        var resource = assembly.GetManifestResourceNames()
            .FirstOrDefault(r => r.Replace('\\', '/') == ShippedDefaultsPrefix + id + FileExtension);
        using var stream = (resource is null ? null : assembly.GetManifestResourceStream(resource))
            ?? throw new InvalidOperationException($"Shipped dictionary configuration '{id}' is missing from the assembly");
        return DictionaryConfigurationReader.Read(stream, id, type, isShippedDefault: true);
    }
}
