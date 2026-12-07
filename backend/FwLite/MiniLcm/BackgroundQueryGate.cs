namespace MiniLcm;

/// <summary>
/// PROTOTYPE. Keeps background queries (the "other fields" search and its counts) from running beside a
/// foreground query on the same project. One gate per open project.
/// <list type="bullet">
/// <item>A foreground query never waits: entering cancels every background query that is running.</item>
/// <item>A background query starts only while no foreground query is in flight, and is handed a token that
/// is cancelled when the next foreground query arrives. It then throws <see cref="OperationCanceledException"/>;
/// the caller asks again if it still wants the answer.</item>
/// <item>Background queries run one at a time, off the thread pool.</item>
/// </list>
/// </summary>
public sealed class BackgroundQueryGate
{
    /// <summary>Benchmark switch: false measures the code without the gate.</summary>
    public static bool Enabled { get; set; } = true;

    private readonly Lock _lock = new();
    private int _foreground;
    private CancellationTokenSource _preempt = new();
    private TaskCompletionSource? _foregroundDone;

    public static bool IsBackground(FilterQueryOptions? options) =>
        Enabled && options is not null && options.SearchFields.HasFlag(ExtraSearchFields.ExcludeCoreMatches);

    public ForegroundScope EnterForeground()
    {
        if (!Enabled) return default;
        CancellationTokenSource running;
        lock (_lock)
        {
            _foreground++;
            _foregroundDone ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
            running = _preempt;
            _preempt = new();
        }
        //outside the lock: the callbacks only set flags, but nothing here should wait on them
        running.Cancel();
        return new ForegroundScope(this);
    }

    private void ExitForeground()
    {
        TaskCompletionSource? done = null;
        lock (_lock)
        {
            if (--_foreground == 0)
            {
                done = _foregroundDone;
                _foregroundDone = null;
            }
        }
        done?.SetResult();
    }

    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    /// <summary>
    /// Runs <paramref name="query"/> once no foreground query is in flight, one background query at a time, on a
    /// thread of its own, so background work never holds a thread-pool thread that a foreground query needs.
    /// Any foreground query that arrives after this call, whether the query is still queued or already running,
    /// cancels it.
    /// </summary>
    public async Task<T> RunBackground<T>(Func<CancellationToken, Task<T>> query, CancellationToken cancellationToken = default)
    {
        if (!Enabled) return await query(cancellationToken);
        Task? foregroundDone;
        CancellationToken preempt;
        lock (_lock)
        {
            foregroundDone = _foregroundDone?.Task;
            preempt = _preempt.Token;
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(preempt, cancellationToken);
        var cancel = linked.Token;
        //no thread is held while waiting
        if (foregroundDone is not null) await foregroundDone.WaitAsync(cancel);
        await _oneAtATime.WaitAsync(cancel);
        try
        {
            cancel.ThrowIfCancellationRequested();
            //Microsoft.Data.Sqlite and LCM both do their work synchronously, so the whole query runs on this thread
            return await Task.Factory.StartNew(() => query(cancel).GetAwaiter().GetResult(),
                cancel, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    public readonly struct ForegroundScope(BackgroundQueryGate? gate) : IDisposable
    {
        public void Dispose() => gate?.ExitForeground();
    }
}
