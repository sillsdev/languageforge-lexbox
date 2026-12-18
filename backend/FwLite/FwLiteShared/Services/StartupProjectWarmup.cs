using System.Diagnostics;
using System.Globalization;
using LcmCrdt;
using Microsoft.Extensions.DependencyInjection;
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
public class StartupProjectWarmup(IServiceProvider services, CrdtProjectsService projects, ILogger<StartupProjectWarmup> logger)
{
    private volatile string? _projectCode;
    private Task _warmup = Task.CompletedTask;
    private Task _searchWarmup = Task.CompletedTask;

    public void Start(string? startPath)
    {
        var segments = startPath?.Split('?')[0].Split('/', StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (segments is ["project", var segment, ..])
        {
            var code = Uri.UnescapeDataString(segment);
            _projectCode = code;
            _warmup = Task.Run(() => WarmUp(() => projects.GetProject(code)));
        }
        else if (segments is [])
        {
            _warmup = Task.Run(() => WarmUp(() => projects.ListProjects().FirstOrDefault()));
        }
    }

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

    /// <summary>
    /// Opening a deleted project's database creates an empty one in its place, so deleting a project waits until the warm-up is done.
    /// </summary>
    public async Task WaitUntilDone()
    {
        await _warmup;
        // set by _warmup, so read only after it finishes
        await _searchWarmup;
    }

    private async Task WarmUp(Func<CrdtProject?> findProject)
    {
        try
        {
            if (findProject() is not { } project) return;
            _projectCode = project.Name;
            var stopwatch = Stopwatch.StartNew();
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<CurrentProjectService>().SetupProjectContext(project);
            using var api = ActivatorUtilities.CreateInstance<MiniLcmJsInvokable>(scope.ServiceProvider, project);
            //each opens its own db context
            var entries = api.GetEntries(new QueryOptions(SortOptions.Default, Count: 50));
            await Task.WhenAll(
                entries,
                api.GetEntry(Guid.Empty),
                api.CountEntries(null, null),
                api.GetWritingSystems());
            StartupTiming.Mark("Project warmed up");
            logger.LogInformation("Warmed up project in {Elapsed} ms", stopwatch.ElapsedMilliseconds);

            // Not awaited: WaitFor holds back opening the project for _warmup, and shouldn't also wait for search.
            var sample = (await entries).FirstOrDefault(e => e.Headword() is { } h && h != Entry.UnknownHeadword && new StringInfo(h).LengthInTextElements >= 3);
            _searchWarmup = Task.Run(() => WarmUpSearch(project, sample));
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Failed to warm up the startup project");
        }
    }

    /// <summary>
    /// Each search query shape has about a quarter second of one-time setup per project, which otherwise lands on the user's first search.
    /// A 3+ character term goes through full-text search; a shorter one through a plain filter.
    /// The index lookup returns early unless the entry matches, so warming its sort needs a real entry and a term from its headword.
    /// Only the default relevance sort with no filter is warmed: another sort or filter is a separate query shape.
    /// </summary>
    private async Task WarmUpSearch(CrdtProject project, Entry? sample)
    {
        try
        {
            var stopwatch = Stopwatch.StartNew();
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<CurrentProjectService>().SetupProjectContext(project);
            using var api = ActivatorUtilities.CreateInstance<MiniLcmJsInvokable>(scope.ServiceProvider, project);
            var searchOrder = new SortOptions(SortField.SearchRelevance, SortOptions.DefaultWritingSystem);
            // cut by text elements: a surrogate pair cut in half makes normalizing the term throw
            var headword = sample is null ? null : new StringInfo(sample.Headword());
            (string term, Guid id)[] searches = headword is null
                ? [("qqqx", Guid.Empty), ("qx", Guid.Empty)]
                : [(headword.SubstringByTextElements(0, 3), sample!.Id), (headword.SubstringByTextElements(0, 2), sample.Id)];
            foreach (var (term, id) in searches)
            {
                await Task.WhenAll(
                    api.CountEntries(term, null),
                    api.SearchEntries(term, new QueryOptions(searchOrder, Count: 50)),
                    api.GetEntryIndex(id, term, new IndexQueryOptions(searchOrder)));
            }
            logger.LogInformation("Warmed up search in {Elapsed} ms", stopwatch.ElapsedMilliseconds);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Failed to warm up search for the startup project");
        }
    }
}
