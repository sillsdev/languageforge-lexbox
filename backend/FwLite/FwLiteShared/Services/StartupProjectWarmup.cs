using System.Diagnostics;
using LcmCrdt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MiniLcm;
using MiniLcm.Models;

namespace FwLiteShared.Services;

/// <summary>
/// Opens the project the app starts on while the window and viewer are still loading. The first project open and
/// the first entry queries in a process spend seconds on one-time EF Core, linq2db and JIT setup, which would
/// otherwise all happen after the viewer is up. Starting on the home page warms up any project, since most of
/// that setup is shared by all projects.
/// </summary>
/// <remarks>
/// A hosted service only so the app's shutdown stops it: the warm-up can be inside EF's MigrateAsync, which holds a
/// lock row in the project database until it finishes. A lock left behind makes every later open of that project hang.
/// </remarks>
public class StartupProjectWarmup(IServiceProvider services, CrdtProjectsService projects, ILogger<StartupProjectWarmup> logger)
    : IHostedService, IDisposable
{
    private volatile string? _projectCode;
    private Task _warmup = Task.CompletedTask;
    // Our own token: MAUI has no IHostApplicationLifetime, and its hosted service adapter only cancels the token it
    // passes to StopAsync after every StopAsync has returned.
    private readonly CancellationTokenSource _stopping = new();

    public void Start(string? startPath)
    {
        if (ProjectCodeFromUrl(startPath) is { } code)
        {
            _projectCode = code;
            _warmup = Task.Run(() => WarmUp(() => projects.GetProject(code), _stopping.Token));
        }
        else if (PathSegments(startPath) is [])
        {
            _warmup = Task.Run(() => WarmUp(() => projects.ListProjects().FirstOrDefault(), _stopping.Token));
        }
    }

    internal static string? ProjectCodeFromUrl(string? url)
    {
        var segments = PathSegments(url);
        if (segments is ["paratext", .. var rest]) segments = rest;
        return segments is ["project", var segment, ..] ? Uri.UnescapeDataString(segment) : null;
    }

    private static string[] PathSegments(string? url) =>
        url?.Split('?', '#')[0].Split('/', StringSplitOptions.RemoveEmptyEntries) ?? [];

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // Cancelling makes EF stop at its next statement and release its migration lock; wait for that before exiting.
        await _stopping.CancelAsync();
        try
        {
            await _warmup.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Startup project warm-up did not stop before the shutdown timeout");
        }
    }

    public void Dispose() => _stopping.Dispose();

    /// <summary>
    /// Run alongside the warm-up, the viewer's first queries would pay the same one-time costs at the same time,
    /// so opening the warmed-up project waits for it instead.
    /// </summary>
    public async Task WaitFor(string projectCode)
    {
        if (projectCode != _projectCode) return;
        try
        {
            await _warmup.WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (TimeoutException)
        {
            logger.LogWarning("Opening project without waiting for its warm-up to finish");
        }
    }

    private async Task WarmUp(Func<CrdtProject?> findProject, CancellationToken stoppingToken)
    {
        try
        {
            if (findProject() is not { } project) return;
            _projectCode = project.Name;
            var stopwatch = Stopwatch.StartNew();
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<CurrentProjectService>().SetupProjectContext(project, stoppingToken);
            using var api = ActivatorUtilities.CreateInstance<MiniLcmJsInvokable>(scope.ServiceProvider, project);
            //each opens its own db context
            await Task.WhenAll(
                api.GetEntries(new QueryOptions(SortOptions.Default, Count: 50)),
                api.GetEntry(Guid.Empty),
                api.CountEntries(null, null),
                api.GetWritingSystems());
            StartupTiming.Mark("Project warmed up");
            logger.LogInformation("Warmed up project in {Elapsed} ms", stopwatch.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutting down
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Failed to warm up the startup project");
        }
    }
}
