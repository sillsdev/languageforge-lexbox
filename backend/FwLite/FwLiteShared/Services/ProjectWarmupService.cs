using System.Diagnostics;
using LcmCrdt;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MiniLcm;
using MiniLcm.Filtering;
using MiniLcm.Models;

namespace FwLiteShared.Services;

/// <summary>
/// Startup optimization: the app reopens the last URL on launch (<see cref="PreferenceKey.AppLastUrl"/>),
/// so when that is a CRDT project we can do the expensive first-use work (EF model build, migration check,
/// linq2db mapping and query compilation) while the UI is still booting, instead of after it asks for the project.
/// All of that state is process-wide, so the real request reuses it. No sync and no writes of its own
/// (opening a project can still run pending migrations or rebuild the search index, as any open does).
/// </summary>
public class ProjectWarmupService(
    IServiceProvider services,
    IPreferencesService preferences,
    CrdtProjectsService crdtProjectsService,
    IConfiguration configuration,
    ILogger<ProjectWarmupService> logger,
    // optional: MAUI has no IHostApplicationLifetime
    IHostApplicationLifetime? lifetime = null) : IHostedService
{
    // Mirrors the default entry list filter in the viewer (project/browse/SearchFilter.svelte), so the compiled
    // query is the one the UI will run. If they drift, the warm-up still helps, only a bit less.
    internal const string DefaultEntryListFilter =
        "(MorphType=Root|MorphType=BoundRoot|MorphType=Stem|MorphType=BoundStem|MorphType=Particle|MorphType=Phrase|MorphType=DiscontiguousPhrase)";

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // prototype switch for A/B measurement: FwLite__WarmupLastProject=false
        if (!configuration.GetValue("FwLite:WarmupLastProject", true)) return Task.CompletedTask;
        // Start right away on the thread pool: it runs in parallel with the rest of host startup (Kestrel etc.),
        // which is mostly single threaded, so it has idle cores to use.
        _ = Task.Run(() => Warmup(lifetime?.ApplicationStopping ?? CancellationToken.None), CancellationToken.None);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    internal static string? ProjectCodeFromUrl(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var segments = url.Split('?', '#')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length >= 3 && segments[0] == "paratext") segments = segments[1..];
        if (segments.Length >= 2 && segments[0] == "project") return Uri.UnescapeDataString(segments[1]);
        return null;
    }

    private async Task Warmup(CancellationToken stoppingToken)
    {
        try
        {
            var code = ProjectCodeFromUrl(preferences.Get(nameof(PreferenceKey.AppLastUrl)));
            if (code is null) return;
            var project = crdtProjectsService.GetProject(code);
            if (project is null) return;
            var sw = Stopwatch.StartNew();
            // Opening first builds the EF model and runs the (once per process) migration check.
            await RunInProjectScope(project, _ => Task.CompletedTask);
            var opened = sw.ElapsedMilliseconds;
            var filter = new EntryFilter { GridifyFilter = DefaultEntryListFilter };
            // The rest is independent query compilation, so run it in parallel, each in its own scope
            // (a DbContext can't be shared between threads). Slowest first.
            await Task.WhenAll(
                RunInProjectScope(project, async api => await api
                    .GetEntries(new QueryOptions(SortOptions.Default, Count: 50, Filter: filter))
                    .ToArrayAsync(stoppingToken)),
                RunInProjectScope(project, async api =>
                {
                    await api.CountEntries(null, new FilterQueryOptions(Filter: filter));
                    await api.CountEntries(null, null);
                }),
                RunInProjectScope(project, async api =>
                {
                    await api.GetWritingSystems();
                    await api.GetCustomViews().ToArrayAsync(stoppingToken);
                    await api.GetMorphTypes().ToArrayAsync(stoppingToken);
                    await api.CountUnreadComments();
                }));
            logger.LogInformation("Warmed up project {Project} in {Elapsed}ms (open {Open}ms)",
                code, sw.ElapsedMilliseconds, opened);
        }
        catch (Exception e)
        {
            // best effort only, the real request will do the work if this fails
            logger.LogWarning(e, "Project warmup failed");
        }
    }

    private async Task RunInProjectScope(CrdtProject project, Func<IMiniLcmApi, Task> work)
    {
        await using var scope = services.CreateAsyncScope();
        var api = await scope.ServiceProvider.OpenCrdtProject(project);
        await work(api);
    }
}
