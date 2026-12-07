namespace MiniLcm.Tests;

/// <summary>PROTOTYPE: the properties the search design relies on (docs/dev/search-more-fields-proposal.md, decision 11).</summary>
public class BackgroundQueryGateTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly BackgroundQueryGate _gate = new();

    /// <summary>A background query that runs until it is cancelled, as an interruptible SQLite read does.</summary>
    private static Func<CancellationToken, Task<int>> UntilCancelled(TaskCompletionSource started) => cancel =>
    {
        started.TrySetResult();
        cancel.WaitHandle.WaitOne(Timeout);
        cancel.ThrowIfCancellationRequested();
        return Task.FromResult(0);
    };

    [Fact]
    public async Task ForegroundQuery_StopsARunningBackgroundQuery()
    {
        var started = new TaskCompletionSource();
        var background = _gate.RunBackground(UntilCancelled(started));
        await started.Task.WaitAsync(Timeout);

        using var foreground = _gate.EnterForeground();

        await FluentActions.Awaiting(() => background.WaitAsync(Timeout)).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task ForegroundQuery_NeverWaits()
    {
        var started = new TaskCompletionSource();
        var release = new ManualResetEventSlim();
        //a background query that ignores its token: the worst case for the foreground query
        var background = _gate.RunBackground(_ =>
        {
            started.TrySetResult();
            release.Wait(Timeout);
            return Task.FromResult(1);
        });
        await started.Task.WaitAsync(Timeout);

        var enter = Task.Run(() => _gate.EnterForeground());
        var foreground = await enter.WaitAsync(TimeSpan.FromSeconds(1));
        foreground.Dispose();

        background.IsCompleted.Should().BeFalse();
        release.Set();
        (await background.WaitAsync(Timeout)).Should().Be(1);
    }

    [Fact]
    public async Task BackgroundQuery_StartsOnlyOnceTheForegroundQueryIsDone()
    {
        var ran = false;
        var foreground = _gate.EnterForeground();
        var background = _gate.RunBackground(_ =>
        {
            ran = true;
            return Task.FromResult(1);
        });

        await Task.Delay(100);
        ran.Should().BeFalse();
        foreground.Dispose();

        (await background.WaitAsync(Timeout)).Should().Be(1);
    }

    [Fact]
    public async Task ForegroundQuery_StopsAQueuedBackgroundQuery()
    {
        var started = new TaskCompletionSource();
        var running = _gate.RunBackground(UntilCancelled(started));
        await started.Task.WaitAsync(Timeout);
        var ran = false;
        var queued = _gate.RunBackground(_ =>
        {
            ran = true;
            return Task.FromResult(1);
        });

        using var foreground = _gate.EnterForeground();

        await FluentActions.Awaiting(() => running.WaitAsync(Timeout)).Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(() => queued.WaitAsync(Timeout)).Should().ThrowAsync<OperationCanceledException>();
        ran.Should().BeFalse();
    }

    [Fact]
    public async Task BackgroundQueries_RunOneAtATime_OffTheThreadPool()
    {
        var running = 0;
        var most = 0;
        var onPool = false;
        Func<CancellationToken, Task<int>> query = _ =>
        {
            most = Math.Max(most, Interlocked.Increment(ref running));
            onPool |= Thread.CurrentThread.IsThreadPoolThread;
            Thread.Sleep(20);
            Interlocked.Decrement(ref running);
            return Task.FromResult(1);
        };

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _gate.RunBackground(query))).WaitAsync(Timeout);

        most.Should().Be(1);
        onPool.Should().BeFalse();
    }

    [Fact]
    public async Task BackgroundQuery_RunsAgainAfterBeingStopped()
    {
        var started = new TaskCompletionSource();
        var stopped = _gate.RunBackground(UntilCancelled(started));
        await started.Task.WaitAsync(Timeout);
        _gate.EnterForeground().Dispose();
        await FluentActions.Awaiting(() => stopped.WaitAsync(Timeout)).Should().ThrowAsync<OperationCanceledException>();

        (await _gate.RunBackground(_ => Task.FromResult(7)).WaitAsync(Timeout)).Should().Be(7);
    }
}
