using System.Runtime.InteropServices;
using FwDataMiniLcmBridge;
using FwDataMiniLcmBridge.LcmUtils;
using FwLiteShared;
using FwLiteShared.Auth;
using FwLiteShared.Services;
using LcmCrdt;
using LcmCrdt.Culture;
using FwLiteWeb;
using FwLiteWeb.Components;
using FwLiteWeb.Routes;
using FwLiteWeb.Utils;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using NReco.Logging.File;
using Scalar.AspNetCore;

namespace FwLiteWeb;

public static class FwLiteWebServer
{
    public static WebApplication SetupAppServer(WebApplicationOptions options, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(options);
        if (!builder.Environment.IsDevelopment() && options.Args?.Contains("--urls") != true && string.IsNullOrEmpty(builder.Configuration["http_ports"]))
            builder.WebHost.UseUrls("http://127.0.0.1:0");
        if (builder.Environment.IsDevelopment())
        {
            //do this early so we catch bugs on startup
            ProjectLoader.Init();
        }

        builder.ConfigureDev<AuthConfig>(config =>
            config.LexboxServers = [
                ..config.LexboxServers,
                new(new("https://lexbox.org"), "Lexbox"),
                new (new("https://staging.languagedepot.org"), "Lexbox Staging"),
                new (new("https://lexbox.dev.languagetechnology.org"), "Lexbox Dev"),
                new (new("https://localhost:3050"), "Lexbox Local"),
            ]);
        builder.ConfigureProd<AuthConfig>(config =>
            config.LexboxServers = [
                ..config.LexboxServers,
                new(new("https://lexbox.org"), "Lexbox")
            ]);
        builder.Services.Configure<FwLiteConfig>(config =>
        {
            config.AppVersion = VersionHelper.DisplayVersion(typeof(FwLiteWebServer).Assembly);
            //todo os should be web, when the server is running remotely to the client, but linux runs the server locally so we will default using the OS to determine the platform (the default value)
        });
        builder.Logging.AddDebug();
        builder.Services.AddRazorComponents().AddInteractiveServerComponents(circuitOptions => circuitOptions.DetailedErrors = true);
        if (builder.Configuration.GetValue("FwLiteWeb:EnableFileLogging", true) &&
            builder.Configuration.GetValue<string>("FwLiteWeb:LogFileName") is { Length: > 0 } logFileName)
        {
            builder.Logging.AddFile(logFileName,
                fileLoggerOptions =>
                {
                    fileLoggerOptions.RollingFilesConvention = FileLoggerOptions.FileRollingConvention.Descending;
                    fileLoggerOptions.FileSizeLimitBytes = 10 * 1024 * 1024;
                    fileLoggerOptions.MaxRollingFiles = 3;
                });
        }
        builder.Services.AddCors();
        builder.Services.AddFwLiteWebServices(builder.Environment);
        builder.Services.AddOpenApi();
        builder.Services.AddHealthChecks();

        configure?.Invoke(builder);
        var app = builder.Build();
        app.Logger.LogInformation("FwLite FwLiteWeb startup, {Version}, {Runtime}, {OS}, MSAL {MsalVersion}",
            VersionHelper.DisplayVersion(typeof(FwLiteWebServer).Assembly), RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription, OAuthClient.MsalVersion);
        IcuInit.TryInitialize(app.Logger);
        // Startup: WebApplication adds UseAuthorization() on its own because SignalR registers the authorization
        // services. Its constructor builds every endpoint (~300 ms, mostly JIT) on the main thread before Kestrel
        // listens. Nothing here uses authorization; if an endpoint ever gets authorization metadata, requests to it
        // fail loudly ("contains authorization metadata, but a middleware was not found"): then call app.UseAuthorization().
        // This is the key WebApplication itself checks; if it is ever renamed, the middleware simply comes back.
        ((IApplicationBuilder)app).Properties["__AuthorizationMiddlewareSet"] = true;
        EnsureDataDirectoriesExist(app);
// Configure the HTTP request pipeline.
        if (app.Environment.IsDevelopment())
        {
            app.UseDirectoryBrowser();
        }

        if (app.Services.GetRequiredService<IOptions<FwLiteWebConfig>>().Value.CorsAllowAny)
        {
            app.UseCors(policyBuilder =>
            {
                policyBuilder.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader();
            });
        }

        app.UseAntiforgery();

        app.Use(async (context, next) =>
        {
            var projectCode = context.GetProjectCode();
            if (!string.IsNullOrWhiteSpace(projectCode))
            {
                await context.RequestServices.GetRequiredService<CurrentProjectService>().SetupProjectContext(projectCode);
            }
            var fwData = context.GetFwDataName();
            if (!string.IsNullOrWhiteSpace(fwData))
            {
                var fwDataProjectContext = context.RequestServices.GetRequiredService<FwDataProjectContext>();
                var fwProjectList = context.RequestServices.GetRequiredService<FieldWorksProjectList>();
                fwDataProjectContext.Project = fwProjectList.GetProject(fwData) ?? throw new InvalidOperationException($"FwData '{fwData}' not found");
            }

            await next(context);
        });
        app.MapHistoryRoutes();
        app.MapActivities();
        app.MapProjectRoutes();
        app.MapFwIntegrationRoutes();
        app.MapFeedbackRoutes();
        app.MapTest();
        app.MapImport();
        app.MapAuthRoutes();
        app.MapLocalMiniLcmRoutes("/api/mini-lcm");
        app.MapHealthChecks("/health");

        app.MapOpenApi();
        app.MapScalarApiReference();

        app.MapStaticAssets();
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode(endpointOptions =>
            {
                // file: lets packaged Platform.Bible (loaded from file://) frame this UI
                endpointOptions.ContentSecurityFrameAncestorsPolicy = "'self' http://localhost:* file:";
            })
            .AddAdditionalAssemblies(typeof(FwLiteShared._Imports).Assembly);
        WarmUpEndpoints(app);
        return app;
    }

    /// <summary>
    /// Startup: building the endpoints (minimal API request delegates with their System.Text.Json metadata, the
    /// Blazor and SignalR endpoints) costs ~200-300 ms, mostly JIT. Routing does it on the first request, so it would
    /// sit on the critical path of the first page load. Start it now on a pool thread instead, in parallel with the
    /// rest of startup. Endpoint data sources are thread safe and the work (JIT, JSON metadata, the Blazor endpoint
    /// list) is cached process wide, so the real request reuses it. Failures surface again on the real request.
    /// Must run after all endpoints and their conventions are added (the Blazor endpoint list is cached on first build).
    /// One thread only: more finished sooner but competed with the main thread and the project warm-up.
    /// </summary>
    private static void WarmUpEndpoints(WebApplication app)
    {
        // reversed: the Blazor endpoints are mapped last and are the biggest single item
        var dataSources = ((IEndpointRouteBuilder)app).DataSources.Reverse().ToArray();
        _ = Task.Run(() =>
        {
            foreach (var dataSource in dataSources)
            {
                try
                {
                    _ = dataSource.Endpoints;
                }
                catch (Exception e)
                {
                    app.Logger.LogWarning(e, "Endpoint warm-up failed for {DataSource}", dataSource.GetType().Name);
                }
            }
        });
    }

    /// <summary>
    /// Creates the project and auth-cache directories up front, the way the MAUI host already does
    /// (see <c>FwLiteMauiKernel</c>). FwLiteWeb never did, which was harmless while the paths defaulted
    /// to the working directory (always present), but a host can point <c>LcmCrdt:ProjectPath</c> /
    /// <c>Auth:CacheFileName</c> at a per-user location that doesn't exist yet — the Platform.Bible
    /// extension does, and it can't create the directory itself. Without this, a missing directory makes
    /// project listing (<see cref="Directory.EnumerateFiles(string, string)"/>), project creation
    /// (SQLite can't open a file under a missing directory), and MSAL cache init all fail.
    /// </summary>
    private static void EnsureDataDirectoriesExist(WebApplication app)
    {
        var projectPath = app.Services.GetRequiredService<IOptions<LcmCrdtConfig>>().Value.ProjectPath;
        Directory.CreateDirectory(projectPath);

        var cacheFileName = app.Services.GetRequiredService<IOptions<AuthConfig>>().Value.CacheFileName;
        var cacheDir = Path.GetDirectoryName(cacheFileName);
        if (!string.IsNullOrEmpty(cacheDir)) Directory.CreateDirectory(cacheDir);
    }
}
