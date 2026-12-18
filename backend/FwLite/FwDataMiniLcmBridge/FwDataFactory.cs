using System.Collections.Concurrent;
using System.Diagnostics;
using FwDataMiniLcmBridge.Api;
using FwDataMiniLcmBridge.LcmUtils;
using FwDataMiniLcmBridge.Media;
using LexCore.Utils;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SIL.LCModel;

namespace FwDataMiniLcmBridge;

public class FwDataFactory(
    ILogger<FwDataMiniLcmApi> fwdataLogger,
    IMemoryCache cache,
    ILogger<FwDataFactory> logger,
    IProjectLoader projectLoader,
    IMediaAdapter mediaAdapter,
    IOptions<FwDataBridgeConfig> config) : IDisposable, IHostedService
{
    private bool _shuttingDown = false;

    // Sliding window before an idle LcmCache is evicted and disposed. PreventEviction refreshes inside this window.
    private static readonly TimeSpan CacheSlidingExpiration = TimeSpan.FromMinutes(30);

    public FwDataFactory(ILogger<FwDataMiniLcmApi> fwdataLogger,
        IMemoryCache cache,
        ILogger<FwDataFactory> logger,
        IProjectLoader projectLoader,
        IHostApplicationLifetime lifetime,
        IMediaAdapter mediaAdapter,
        IOptions<FwDataBridgeConfig> config) : this(fwdataLogger, cache, logger, projectLoader, mediaAdapter, config)
    {
        lifetime.ApplicationStopping.Register(() =>
        {
            //this gets called immediately after the shutdown is triggered, we need this so we can ignore project disconnects during shutdown.
            //and delegate those to the disposal of this class.
            _shuttingDown = true;
        });
    }

    internal static string CacheKey(FwDataProject project) => $"{nameof(FwDataFactory)}|{project.FilePath}";
    private static string FilePathFromCacheKey(string cacheKey) => cacheKey.Split('|')[1];

    // Per project: how many api instances are open, and a lock that keeps a load from racing a close.
    private sealed class ProjectUsage
    {
        public int OpenApis;
        public readonly Lock Lock = new();
    }

    private readonly ConcurrentDictionary<string, ProjectUsage> _projectUsage = new();
    private ProjectUsage Usage(FwDataProject project) => Usage(CacheKey(project));
    private ProjectUsage Usage(string cacheKey) => _projectUsage.GetOrAdd(cacheKey, _ => new ProjectUsage());

    public FwDataMiniLcmApi GetFwDataMiniLcmApi(FwDataProject project, bool saveOnDispose)
    {
        var usage = Usage(project);
        Interlocked.Increment(ref usage.OpenApis);
        return new FwDataMiniLcmApi(new(() => GetProjectServiceCached(project)), saveOnDispose, fwdataLogger, project, mediaAdapter, config,
            onDispose: () => Interlocked.Decrement(ref usage.OpenApis));
    }

    // Every loaded cache not yet disposed, by cache key. The memory cache removes an entry before its eviction
    // callback runs on another thread, so in between the evicted cache is only here, still holding the project's lock file.
    // Changed only under the project's lock; the value is checked on removal so a late callback can't untrack a reload.
    private ConcurrentDictionary<string, LcmCache> _projectCacheKeys = new();
    private LcmCache GetProjectServiceCached(FwDataProject project)
    {
        lock (Usage(project).Lock)
        {
            return GetProjectServiceCachedLocked(project);
        }
    }

    private LcmCache GetProjectServiceCachedLocked(FwDataProject project)
    {
        var key = CacheKey(project);
        var projectService = cache.GetOrCreate(key,
                entry =>
                {
                    entry.SlidingExpiration = CacheSlidingExpiration;
                    entry.RegisterPostEvictionCallback(OnLcmProjectCacheEviction);
                    DisposeEvicted(key);
                    logger.LogInformation("Loading project {ProjectFileName}", project.FileName);
                    var projectService = projectLoader.LoadCache(project);
                    logger.LogInformation("Project {ProjectFileName} loaded", project.FileName);
                    _projectCacheKeys[key] = projectService;
                    return projectService;
                });
        if (projectService is null)
        {
            throw new InvalidOperationException("Project service is null");
        }
        if (projectService.IsDisposed)
        {
            throw new InvalidOperationException("Project service is disposed");
        }

        return projectService;
    }

    private void OnLcmProjectCacheEviction(object keyObj, object? value, EvictionReason reason, object? state)
    {
        if (value is null) return;
        // todo this could trigger when the service is still referenced elsewhere, for example in a long running task.
        // disposing of the service while it's still in use would be bad.
        // one way around this would be to return a lease object, only after a timeout and no more references to the lease object would the service be disposed.
        var lcmCache = (LcmCache)value;
        if (keyObj.ToString() is not string key)
        {
            Debug.Fail($"Eviction callback called with null key {keyObj}");
            logger.LogError("Eviction callback called with null key {Key}", keyObj);
            return;
        }
        var filePath = FilePathFromCacheKey(key);
        logger.LogInformation("Evicting project {ProjectFileName} from cache", filePath);
        lock (Usage(key).Lock)
        {
            _projectCacheKeys.TryRemove(KeyValuePair.Create(key, lcmCache));
            if (lcmCache.IsDisposed) return;
            lcmCache.Dispose();
        }
        logger.LogInformation("FW Data Project {ProjectFileName} disposed", filePath);
        GC.Collect();
    }

    /// <summary>
    /// Disposes a cache that was removed from the memory cache but whose eviction callback hasn't run yet.
    /// Call under the project's lock, when the memory cache has no entry for the key.
    /// Leaves it tracked until its eviction callback or a reload replaces it, so a shutdown during the reload still waits for this project.
    /// </summary>
    private bool DisposeEvicted(string key)
    {
        if (!_projectCacheKeys.TryGetValue(key, out var evicted) || evicted.IsDisposed) return false;
        evicted.Dispose();
        logger.LogInformation("FW Data Project {ProjectFileName} disposed", FilePathFromCacheKey(key));
        return true;
    }

    public void Dispose()
    {
        logger.LogInformation("Closing all projects");
        //ensure a race condition doesn't cause us to dispose of a project that's already been disposed
        var projectCacheKeys = Interlocked.Exchange(ref _projectCacheKeys, new());
        foreach (var (key, tracked) in projectCacheKeys)
        {
            // the project's lock keeps a close that is already running from disposing it at the same time
            lock (Usage(key).Lock)
            {
                // tracked may be evicted, and a request waiting on the lock may have loaded a replacement since
                foreach (var lcmCache in new[] { tracked, cache.Get<LcmCache>(key) })
                {
                    if (lcmCache is null || lcmCache.IsDisposed) continue;
                    lcmCache.Dispose(); //need to explicitly call dispose as that blocks, just removing from the cache does not block, meaning it will not finish disposing before the program exits.
                    logger.LogInformation("FW Data Project {ProjectFileName} disposed", FilePathFromCacheKey(key));
                }
                cache.Remove(key);
            }
        }
    }

    public async Task CloseProjectAsync(FwDataProject project)
    {
        // if we are shutting down, don't do anything because we want project dispose to be called as part of the shutdown process.
        if (_shuttingDown) return;
        logger.LogInformation("Explicitly Closing project {ProjectFileName}", project.FilePath);
        await Task.Run(() =>
        {
            lock (Usage(project).Lock) CloseLocked(project);
        });
    }

    /// <summary>
    /// After <paramref name="delay"/>, closes the project if no api instance has it open,
    /// instead of keeping it loaded until it expires from the cache. Returns whether it was closed; never throws.
    /// </summary>
    /// <param name="delay">
    /// Lets a call that was still running on a just-disposed api finish before its cache is disposed,
    /// and keeps a quick reopen from reloading the project.
    /// </param>
    public async Task<bool> CloseProjectIfUnusedAsync(FwDataProject project, TimeSpan delay)
    {
        try
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay);
            return await Task.Run(() =>
            {
                if (_shuttingDown) return false;
                var usage = Usage(project);
                lock (usage.Lock)
                {
                    // A sync, a REST request or another window still has it open: leave it to the cache expiry.
                    if (Volatile.Read(ref usage.OpenApis) > 0) return false;
                    var lcmCache = cache.Get<LcmCache>(CacheKey(project));
                    if (lcmCache is null || lcmCache.IsDisposed) return false;
                    // A write is still in progress: leave it to the cache expiry.
                    if (lcmCache.ActionHandlerAccessor.CurrentDepth > 0) return false;
                    logger.LogInformation("Closing unused project {ProjectFileName}", project.FilePath);
                    return CloseLocked(project);
                }
            });
        }
        catch (Exception e)
        {
            logger.LogError(e, "Failed to close unused project {ProjectFileName}", project.FilePath);
            return false;
        }
    }

    private bool CloseLocked(FwDataProject project)
    {
        var cacheKey = CacheKey(project);
        var lcmCache = cache.Get<LcmCache>(cacheKey);
        if (lcmCache is null) return DisposeEvicted(cacheKey);
        // Dispose cache immediately so file locks are released before we return.
        // The caller assumes the project is ready to be opened somewhere else (e.g. in FieldWorks)
        // Dispose before Remove: the eviction callback then sees a disposed cache and skips its own dispose.
        if (!lcmCache.IsDisposed) lcmCache.Dispose();
        cache.Remove(cacheKey);
        return true;
    }

    public IAsyncDisposable DeferCloseAsync(FwDataProject project)
    {
        return Defer.Async(() => CloseProjectAsync(project));
    }

    /// <summary>
    /// Keeps the project's LcmCache from being evicted until disposed, by periodically resetting its sliding expiration.
    /// Use around long-running work that holds one api instance past the expiration window (e.g. a sync paused in a debugger).
    /// </summary>
    public IDisposable PreventEviction(FwDataProject project)
    {
        var key = CacheKey(project);
        // Refresh now in case little of the window remains, then every half-window so a tick can't be missed.
        var period = CacheSlidingExpiration / 2;
        return new Timer(_ =>
        {
            // Best-effort: the shared cache can be disposed during shutdown while a sync is still finishing,
            // and an unhandled throw on this timer thread would take the process down.
            try { cache.TryGetValue(key, out _); }
            catch (ObjectDisposedException) { }
        }, null, TimeSpan.Zero, period);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    //Services in MAUI apps aren't disposed when the app is shut down, we have a workaround to shutdown HostedServices on shutdown, so we made this IHostedService to close projects on shutdown
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _shuttingDown = true;
        Dispose();
        return Task.CompletedTask;
    }
}
