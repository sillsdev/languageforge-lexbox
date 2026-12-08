using System.Text.RegularExpressions;
using FwLiteShared.Auth;
using FwLiteShared.Events;
using LcmCrdt;
using LexCore.Analytics;

namespace FwLiteShared.Analytics;

/// <summary>
/// FwLite-specific Mixpanel helpers (identity from lexbox.org auth, app_launched, host names).
/// The product-agnostic transport, tokens and CI detection live in <see cref="LexCore.Analytics"/>
/// and are re-exposed here for FwLite callers and tests.
/// </summary>
public static partial class MixpanelAnalytics
{
    /// <summary>Mixpanel debug/test project token. Decoded at runtime; not a secret.</summary>
    public static string DebugProjectToken => MixpanelTokens.DebugProjectToken;

    /// <summary>Mixpanel release/production project token. Decoded at runtime; not a secret.</summary>
    public static string ProductionProjectToken => MixpanelTokens.ProductionProjectToken;

    public const string TrackUrl = MixpanelClient.TrackUrl;
    public const string HttpClientName = MixpanelClient.HttpClientName;
    public const string ProductionLexboxHost = "lexbox.org";
    public const string AppLaunchedEvent = "app_launched";
    public const string ProjectOpenedEvent = "project_opened";
    /// <summary>Matches lexbox's <c>ILexboxAnalyticsService.ProjectIdProperty</c> so events can be joined on it.</summary>
    public const string ProjectIdProperty = "project_id";
    public const string MauiHost = "maui";
    public const string WebHost = "web";

    /// <summary>
    /// Fire <see cref="AppLaunchedEvent"/> once per process start. Does not throw.
    /// </summary>
    public static void RecordProcessStart(IAnalyticsService analytics)
    {
        analytics.Track(AppLaunchedEvent);
    }

    /// <summary>
    /// Fire <see cref="ProjectOpenedEvent"/> for a CRDT project synced with lexbox.org. <paramref name="server"/> is
    /// resolved from <see cref="ProjectData.OriginDomain"/>, so local-only projects (whose <see cref="ProjectData.Id"/>
    /// is not a lexbox project id) have none and are skipped, as are projects from other servers (e.g. staging).
    /// </summary>
    public static void RecordProjectOpened(IAnalyticsService analytics, ProjectData projectData, LexboxServer? server)
    {
        if (server is null || !IsProductionLexbox(server))
            return;
        analytics.Track(ProjectOpenedEvent,
            new Dictionary<string, object?> { [ProjectIdProperty] = projectData.Id.ToString() });
    }

    /// <summary>
    /// Development, and any build whose version isn't a release tag (a locally built Release build is "dev" or
    /// "0.0.0-..."), uses <see cref="AnalyticsConfig.DebugProjectToken"/>.
    /// Release uses <see cref="AnalyticsConfig.ProductionToken"/>; empty means do not send.
    /// </summary>
    public static string? SelectToken(bool isDevelopment, string appVersion, AnalyticsConfig config) =>
        MixpanelTokens.SelectToken(isDevelopment || !IsReleaseVersion(appVersion),
            config.DebugProjectToken,
            config.ProductionToken);

    /// <summary>The version CI stamps on a build: vYYYY-MM-DD-commitSha (fw-lite.yaml, release-pipeline.yaml).</summary>
    public static bool IsReleaseVersion(string appVersion) => ReleaseVersionRegex().IsMatch(appVersion);

    [GeneratedRegex(@"^v\d{4}-\d{2}-\d{2}-[0-9a-f]{7,40}$")]
    private static partial Regex ReleaseVersionRegex();

    public static bool IsProductionLexbox(LexboxServer server) =>
        string.Equals(server.Authority.Host, ProductionLexboxHost, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when the process is running under CI. GitHub Actions sets <c>CI</c> and <c>GITHUB_ACTIONS</c>.
    /// </summary>
    public static bool IsCiEnvironment(IReadOnlyDictionary<string, string?>? environmentVariables = null) =>
        AnalyticsCiEnvironment.IsCiEnvironment(environmentVariables);

    public static bool IsTruthyEnv(string? value) => AnalyticsCiEnvironment.IsTruthyEnv(value);

    /// <summary>
    /// Identify on lexbox.org login (persisted <c>$user_id</c>; a different user rotates <c>$device_id</c>).
    /// Reset only on explicit logout. Refresh and session expiry leave identity unchanged.
    /// Empty <see cref="LexboxUser.Id"/> stays anonymous. Non-lexbox.org servers are ignored.
    /// </summary>
    public static void ApplyAuthChange(
        IAnalyticsService analytics,
        LexboxServer server,
        AuthenticationChangeCause cause,
        LexboxUser? user)
    {
        if (!IsProductionLexbox(server))
            return;
        switch (cause)
        {
            case AuthenticationChangeCause.Login when !string.IsNullOrWhiteSpace(user?.Id):
                analytics.Identify(user.Id);
                break;
            case AuthenticationChangeCause.Logout:
                analytics.Reset();
                break;
            case AuthenticationChangeCause.Refresh:
            case AuthenticationChangeCause.SessionExpired:
            case AuthenticationChangeCause.Login:
                break;
        }
    }
}
