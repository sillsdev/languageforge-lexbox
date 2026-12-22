using FwLiteShared.Projects;
using FwLiteShared.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Platform;

namespace FwLiteMaui;

public partial class App : Application
{
    public IServiceProvider ServiceProvider { get; }
    private readonly MainPage _mainPage;
    public static string? OverrideStartupUrl { get; set; }
    private readonly LexboxProjectChangeListener _lexboxProjectChangeListener;
    private readonly ILogger<App> _logger;

    public App(MainPage mainPage, IPreferencesService preferences, LexboxProjectChangeListener lexboxProjectChangeListener, ILogger<App> logger, IServiceProvider serviceProvider)
    {
        ServiceProvider = serviceProvider;
        _mainPage = mainPage;
        _lexboxProjectChangeListener = lexboxProjectChangeListener;
        _logger = logger;
        var lastUrl = preferences.Get(nameof(PreferenceKey.AppLastUrl));
        if (OverrideStartupUrl is not null)
        {
            mainPage.StartPath = OverrideStartupUrl;
        }
        else if (lastUrl?.StartsWith('/') == true)
        {
            mainPage.StartPath = lastUrl;
        }
        //an Android home screen shortcut sets its start page after this runs, so that launch warms up the last project instead
        serviceProvider.GetRequiredService<StartupProjectWarmup>().Start(mainPage.StartPath);
        InitializeComponent();
    }

    internal void LoadAppUrl(string url)
    {
        _mainPage.LoadAppUrl(url);
    }

    internal async Task ShareLogFile()
    {
        try
        {
            await ServiceProvider.GetRequiredService<ITroubleshootingService>().ShareLogFile();
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to share log file from app action");
        }
    }

#if WINDOWS
    /// <summary>Does what another launch of the app asked for. MAUI only handles the arguments of this process.</summary>
    internal async Task OnLaunchedAgain(nint frontWindow, string[] args)
    {
        _logger.LogInformation("Another launch was handed over to this app");
        //before that, the start page would replace the requested one
        await ServiceProvider.GetRequiredService<ViewerLoadState>().Finished;
        var actionId = Shortcuts.GetIdFromJumpListArgs(args);
        if (actionId == Shortcuts.ShareLogOut)
        {
            await ShareLogFile();
            return;
        }
        var url = Shortcuts.TryGetUrl(actionId, out var actionUrl) ? actionUrl : StartupArgs.GetStartUrl(args);
        if (url is null) return;
        //not _mainPage: its window may be behind another one, or closed
        var window = Windows.FirstOrDefault(w =>
            w.Handler?.PlatformView is Microsoft.UI.Xaml.Window platformWindow && platformWindow.GetWindowHandle() == frontWindow)
            ?? Windows.FirstOrDefault();
        (window?.Page as MainPage)?.LoadAppUrl(url);
    }
#endif

    protected override Window CreateWindow(IActivationState? activationState)
    {
        StartupTiming.Mark("Window created");
        var window = CreateWindow(_mainPage);
        // An OS-frozen app (e.g. Android Doze/Standby) can come back with its push listener down and no connectivity
        // transition to recover on; resume is when the user is watching, so recover immediately instead of
        // waiting for the periodic backstop.
        window.Resumed += (_, _) => _ = EnsureListenersAfterResume();
        return window;
    }

    private async Task EnsureListenersAfterResume()
    {
        try
        {
            _logger.LogInformation("App resumed; ensuring push listeners");
            await _lexboxProjectChangeListener.EnsureListenersForTrackedProjects(kickReconnecting: true);
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Failed to ensure push listeners after app resume");
        }
    }

    public static Window CreateWindow(MainPage mainPage, int? width = null)
    {
        var window = new Window(mainPage)
        {
            Title = "FieldWorks Lite " + AppVersion.Version,

        };
        if (width is not null) window.Width = width.Value;
        return window;
    }
}
