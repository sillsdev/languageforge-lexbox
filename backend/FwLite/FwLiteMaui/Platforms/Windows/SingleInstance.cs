using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FwLiteShared.Services;
using static FwLiteMaui.WinUI.NativeMethods;

namespace FwLiteMaui.WinUI;

/// <summary>
/// Lets one process at a time use a data folder. A second launch (e.g. a taskbar click on another virtual desktop,
/// where Windows doesn't count our window) brings the running app to the front and exits. Without this it crashes,
/// because the first process holds app.log open.
/// <para>
/// The named pipe is both the lock and the way to reach the running app: only one process can create it, and it
/// goes away with that process.
/// </para>
/// </summary>
internal static class SingleInstance
{
    private const string MainWindowClass = "WinUIDesktopWin32WindowClass";
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(5);
    /// <summary>Long enough for a closing app to stop its services.</summary>
    private static readonly TimeSpan ClaimTimeout = TimeSpan.FromSeconds(15);
    private static readonly TaskCompletionSource Loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static volatile bool _closing;

    /// <summary>Any earlier, the start page would replace the page a launch asked for.</summary>
    public static async Task PassOnLaunchesOnceLoaded(ViewerLoadState? viewerLoadState)
    {
        //a viewer that never loads mustn't block sharing the log
#pragma warning disable VSTHRD003 // completed by the viewer, which never waits for this
        if (viewerLoadState is not null) await Task.WhenAny(viewerLoadState.Finished, Task.Delay(SplashHandOff.RevealTimeout));
#pragma warning restore VSTHRD003
        Loaded.TrySetResult();
    }

    /// <summary>The last window closed. The process still holds its files, so new launches have to wait for it to exit.</summary>
    public static void MarkClosing() => _closing = true;

    /// <summary>True when a running app took over this launch, so this process should exit.</summary>
    public static bool HandOffToRunningApp(string[] args) =>
        HandOffToRunningApp(args, FwLiteMauiConfiguration.ResolveBaseDataDir());

    internal static bool HandOffToRunningApp(string[] args, string dataDir)
    {
        var name = PipeName(dataDir);
        var waiting = Stopwatch.StartNew();
        while (!TryClaim(name))
        {
            if (TryHandOff(name, args)) return true;
            //better a start that may fail than an app that can't be opened
            if (waiting.Elapsed > ClaimTimeout) return false;
            StartupSplash.Show(args);
            Thread.Sleep(100);
        }
        return false;
    }

    internal static string PipeName(string dataDir)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDir)).ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder)), 0, 8);
        //pipe names are machine-wide, but a window in another Windows session can't be brought to the front
        return $"FwLite-{Process.GetCurrentProcess().SessionId}-{hash}";
    }

    private static bool TryClaim(string name)
    {
        NamedPipeServerStream pipe;
        try
        {
            pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        _ = Task.Run(() => ListenForLaunches(pipe));
        return true;
    }

    private static bool TryHandOff(string name, string[] args)
    {
        try
        {
#pragma warning disable VSTHRD002 // Main has nothing else to do, and no synchronization context yet
            return Task.Run(() => HandOff(name, args)).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException or OperationCanceledException)
        {
            return false;
        }
    }

    private static async Task<bool> HandOff(string name, string[] args)
    {
        using var timeout = new CancellationTokenSource(ReplyTimeout);
        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(1000, timeout.Token);
        //Windows lets only the process the user just started take the foreground, so pass that right on
        if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var runningProcessId)) AllowSetForegroundWindow(runningProcessId);
        await pipe.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(args) + "\n"), timeout.Token);
        var reply = new byte[1];
        return await pipe.ReadAsync(reply, timeout.Token) == 1 && reply[0] == 1;
    }

    internal static async Task ListenForLaunches(NamedPipeServerStream pipe)
    {
        while (true)
        {
            try
            {
                await pipe.WaitForConnectionAsync();
                using var timeout = new CancellationTokenSource(ReplyTimeout);
                await AcceptLaunch(pipe, timeout.Token);
            }
            catch
            {
                //that launch gave up or died; keep listening for the next one
            }
            try
            {
                pipe.Disconnect();
            }
            catch
            {
                //.NET refuses when a launch came and went before we waited for it, but the pipe is unusable until it's reset
                DisconnectNamedPipe(pipe.SafePipeHandle);
            }
        }
    }

    private static async Task AcceptLaunch(NamedPipeServerStream pipe, CancellationToken timeout)
    {
        using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
        var args = JsonSerializer.Deserialize<string[]>(await reader.ReadLineAsync(timeout) ?? "") ?? [];
        var accepted = !_closing;
        if (accepted)
        {
            var window = BringToFront();
            _ = PassOn(window, args);
        }
        await pipe.WriteAsync(new[] { (byte)(accepted ? 1 : 0) }, timeout);
        //disconnecting drops a reply that hasn't been read yet, so wait for the other end to close
        await pipe.ReadAtLeastAsync(new byte[1], 1, throwOnEndOfStream: false, timeout);
    }

    private static async Task PassOn(nint window, string[] args)
    {
#pragma warning disable VSTHRD003 // completed by the UI thread, which never waits for this
        await Loaded.Task;
#pragma warning restore VSTHRD003
        if (Application.Current is FwLiteMaui.App app) await app.Dispatcher.DispatchAsync(() => app.OnLaunchedAgain(window, args));
    }

    /// <summary>The window used last, or 0 while the app is still starting. Plain Win32, so it works while the UI thread is busy.</summary>
    private static nint BringToFront()
    {
        nint window = 0;
        //goes from the top window to the bottom one, on all virtual desktops
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var processId);
            if (processId != Environment.ProcessId || !IsWindowVisible(hwnd) || ClassName(hwnd) != MainWindowClass) return true;
            window = hwnd;
            return false;
        }, 0);
        if (window != 0)
        {
            if (IsIconic(window)) ShowWindowAsync(window, SW_RESTORE);
            //an open dialog has to get the focus instead of the window it blocks
            SetForegroundWindow(GetLastActivePopup(window));
        }
        //during startup the main window is off screen
        StartupSplash.BringToFront();
        return window;
    }

    private static string ClassName(nint hwnd)
    {
        var name = new char[64];
        return new string(name, 0, GetClassNameW(hwnd, name, name.Length));
    }
}
