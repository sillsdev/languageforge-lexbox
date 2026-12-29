using System.Text.RegularExpressions;
using FwDataMiniLcmBridge.Media;
using LcmCrdt;
using LcmCrdt.MediaServer;
using Microsoft.Extensions.DependencyInjection;
using MiniLcm.Media;
using SIL.LCModel;

namespace LcmStore;

/// <summary>
/// Gives the pictures and recordings that were added in FW Lite a place in FLEx's linked files. The name of the file has the id, so
/// every device makes the same one, and finds the id again even when it doesn't have the file.
/// </summary>
/// <param name="fileNames">Of FW Lite's files, relative to the folder with linked files.</param>
/// <param name="authority">Of the uris that FW Lite makes for this project.</param>
internal sealed partial class FwLiteMediaAdapter(IMediaAdapter others, IReadOnlyDictionary<Guid, string> fileNames, string authority) : IMediaAdapter
{
    private const string Pictures = "Pictures";
    private const string AudioVisual = "AudioVisual";

    /// <summary>Also copies the files FW Lite has, so FLEx can show them.</summary>
    public static async Task<FwLiteMediaAdapter> Create(IServiceProvider services, IMediaAdapter others, string linkedFilesFolder)
    {
        var fileNames = new Dictionary<Guid, string>();
        foreach (var resource in await services.GetRequiredService<LcmMediaService>().AllResources())
        {
            // Without this it's the leftover file of something that was deleted
            if (resource.Metadata is not { } metadata) continue;
            var name = MediaFileNames.MakeSafe(Path.GetFileName(metadata.Filename));
            var fileName = $"{Path.GetFileNameWithoutExtension(name)}{IdPrefix}{resource.Id:N}{Path.GetExtension(name)}";
            fileName = Path.Combine(metadata.MimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ? Pictures : AudioVisual, fileName);
            fileNames.Add(resource.Id, fileName);

            var path = Path.Combine(linkedFilesFolder, fileName);
            if (!File.Exists(resource.LocalPath) || File.Exists(path)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(resource.LocalPath, path);
        }
        return new FwLiteMediaAdapter(others, fileNames, services.GetRequiredService<CurrentProjectService>().ProjectData.ServerId ?? "lexbox.org");
    }

    public MediaUri MediaUriFromPath(string path, LcmCache cache) =>
        FwLiteFile().Match(Path.GetFileNameWithoutExtension(path)) is { Success: true } match
            ? new MediaUri(Guid.Parse(match.Groups[1].ValueSpan), authority)
            : others.MediaUriFromPath(path, cache);

    public string? PathFromMediaUri(MediaUri mediaUri, LcmCache cache)
    {
        if (mediaUri.Authority == LocalMediaAdapter.LocalMediaAuthority) return others.PathFromMediaUri(mediaUri, cache);
        // Always a path. Without one the field would stay empty in FLEx, and the next save would empty it in FW Lite too.
        var fileName = fileNames.GetValueOrDefault(mediaUri.FileId) ?? Path.Combine(AudioVisual, $"file{IdPrefix}{mediaUri.FileId:N}");
        return Path.Combine(cache.LangProject.LinkedFilesRootDir, fileName);
    }

    private const string IdPrefix = "_fwlite-";

    [GeneratedRegex(IdPrefix + "([0-9a-f]{32})$", RegexOptions.IgnoreCase)]
    private static partial Regex FwLiteFile();
}
