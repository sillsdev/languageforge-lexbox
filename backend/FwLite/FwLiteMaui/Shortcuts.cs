using System.Text;

namespace FwLiteMaui;

public static class Shortcuts
{
    public const string Home = "home";
    public const string ShareLogOut = "share-log-out";

    private static readonly IReadOnlyDictionary<string, string> IdToUrl = new Dictionary<string, string>
    {
        [Home] = "/",
    };

    // Titles/subtitles shown in the system UI (if supported)
    public static readonly IReadOnlyList<AppAction> Declarations =
    [
        new(Home, "Home"),
        new(ShareLogOut, "Share Debug Log"),
    ];

    /// <summary>MAUI starts the app with "XE_APP_ACTIONS-" and the base64 id when a Windows jump list item is clicked.</summary>
    public static string? GetIdFromJumpListArgs(IReadOnlyList<string> args) =>
        Declarations.FirstOrDefault(action =>
            args.Contains("XE_APP_ACTIONS-" + Convert.ToBase64String(Encoding.UTF8.GetBytes(action.Id))))?.Id;

    public static bool TryGetUrl(string? id, out string url)
    {
        if (id is null)
        {
            url = string.Empty;
            return false;
        }
        if (IdToUrl.TryGetValue(id, out var found))
        {
            url = found;
            return true;
        }
        url = string.Empty;
        return false;
    }
}
