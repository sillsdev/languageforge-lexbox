using System.Runtime.InteropServices;
using FwLiteShared.Services;
using Microsoft.Maui.Platform;
using static FwLiteMaui.WinUI.NativeMethods;

namespace FwLiteMaui.WinUI;

/// <summary>
/// Keeps the first main window off screen until the viewer has loaded, then swaps it in for the
/// <see cref="StartupSplash"/>, so the splash is the only loading state the user sees.
/// <para>
/// Whatever fails here, the app must still open: the window comes back on screen and the splash closes.
/// </para>
/// </summary>
internal static class SplashHandOff
{
    /// <summary>If the viewer never reports in, show the window anyway so its error is visible.</summary>
    internal static readonly TimeSpan RevealTimeout = TimeSpan.FromSeconds(20);
    private static bool _started;

    public static void HoldUntilViewerLoaded(Microsoft.UI.Xaml.Window window, ViewerLoadState? viewerLoadState)
    {
        if (_started) return;
        _started = true;
        var held = false;
        try
        {
            MoveToLaunchMonitor(window.GetWindowHandle());
        }
        catch
        {
            //it opens on another monitor
        }
        try
        {
            held = viewerLoadState is not null && TryHold(window.GetWindowHandle(), viewerLoadState);
            if (held) RemoveSplashFromTaskbarOnceShown(window);
        }
        catch
        {
            //shown the normal way, without the hand-off
        }
        if (!held) StartupSplash.Close();
    }

    private static void RemoveSplashFromTaskbarOnceShown(Microsoft.UI.Xaml.Window window)
    {
        window.Activated += OnActivated;

        void OnActivated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs args)
        {
            window.Activated -= OnActivated;
            StartupSplash.RemoveFromTaskbar();
        }
    }

    private static bool TryHold(nint hwnd, ViewerLoadState viewerLoadState)
    {
        if (!StartupSplash.WaitUntilShowing() || !GetWindowRect(hwnd, out var onScreen)) return false;
        var belowScreens = GetSystemMetrics(SM_YVIRTUALSCREEN) + GetSystemMetrics(SM_CYVIRTUALSCREEN) + 100;
        //off screen, not hidden: the page loads and paints there, so the window arrives finished
        if (!MoveTo(hwnd, onScreen.Left, belowScreens)) return false;
        var parkedTop = NormalPosition(hwnd)?.rcNormalPosition.Top;
        _ = RevealWhenLoaded();
        return true;

        async Task RevealWhenLoaded()
        {
            try
            {
                await Task.WhenAny(viewerLoadState.Finished, Task.Delay(RevealTimeout));
            }
            finally
            {
                MoveBack();
                StartupSplash.Close();
            }
        }

        void MoveBack()
        {
            //only if it's still where we put it: moving a window that something else placed meanwhile could put it above the screen
            if (NormalPosition(hwnd) is { } placement && placement.rcNormalPosition.Top == parkedTop)
            {
                placement.rcNormalPosition.Top -= belowScreens - onScreen.Top;
                placement.rcNormalPosition.Bottom -= belowScreens - onScreen.Top;
                //the placement, because SetWindowPos doesn't move the restored position of a window that was minimized or maximized meanwhile
                SetWindowPlacement(hwnd, ref placement);
                //off screen it may have counted as on another monitor, and coming back from another scale changes the size
                if (!IsIconic(hwnd) && !IsZoomed(hwnd)) SetRect(hwnd, onScreen);
            }
            //whatever happened above, don't leave it where no monitor shows it
            if (!IsIconic(hwnd) && MonitorFromWindow(hwnd, MONITOR_DEFAULTTONULL) == 0) MoveTo(hwnd, onScreen.Left, onScreen.Top);
        }
    }

    private static void MoveToLaunchMonitor(nint hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == StartupSplash.LaunchMonitor
            || WorkArea(monitor) is not { } from || WorkArea(StartupSplash.LaunchMonitor) is not { } to
            || !GetWindowRect(hwnd, out var window)) return;
        int Across(int x) => to.Left + (x - from.Left) * (to.Right - to.Left) / (from.Right - from.Left);
        int Down(int y) => to.Top + (y - from.Top) * (to.Bottom - to.Top) / (from.Bottom - from.Top);
        var target = new RECT { Left = Across(window.Left), Top = Down(window.Top), Right = Across(window.Right), Bottom = Down(window.Bottom) };
        //twice: arriving on a monitor with another scale changes the size
        MoveTo(hwnd, target.Left, target.Top);
        SetRect(hwnd, target);
    }

    private static RECT? WorkArea(nint monitor)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfoW(monitor, ref info) ? info.rcWork : null;
    }

    private static void SetRect(nint hwnd, RECT rect)
    {
        SetWindowPos(hwnd, 0, rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    private static bool MoveTo(nint hwnd, int x, int y)
    {
        return SetWindowPos(hwnd, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    private static WINDOWPLACEMENT? NormalPosition(nint hwnd)
    {
        var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        return GetWindowPlacement(hwnd, ref placement) ? placement : null;
    }
}
