using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Squagle.Platform;

/// <summary>
/// One Squagle at a time for each Windows user. Two would keep the same page open and write over each other's undo
/// history, so opening it again (a double double-click) brings the running window to the front instead.
/// </summary>
internal static class SingleInstance
{
    private static Mutex? _mutex; // held until the process ends

    /// <summary>True when this is the only one. Waits up to 10 seconds for one that is just closing or still starting.</summary>
    public static bool Claim()
    {
        try
        {
            _mutex = new Mutex(false, @"Local\Squagle.OnlyOne");
            for (int tries = 0; tries < 100; tries++)
            {
                try { if (_mutex.WaitOne(0)) return true; }
                catch (AbandonedMutexException) { return true; } // the last one was ended by force; it is ours now
                if (tries >= 5 && ShowRunning()) return false;
                Thread.Sleep(100);
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("single instance", ex);
        }
        return true; // better two windows than none
    }

    private static bool ShowRunning()
    {
        using var me = Process.GetCurrentProcess();
        bool shown = false;
        foreach (var other in Process.GetProcessesByName(me.ProcessName))
        {
            using (other)
            {
                if (shown || other.Id == me.Id || other.SessionId != me.SessionId || other.MainWindowHandle == IntPtr.Zero) continue;
                if (IsIconic(other.MainWindowHandle)) ShowWindow(other.MainWindowHandle, SW_RESTORE);
                SetForegroundWindow(other.MainWindowHandle);
                shown = true;
            }
        }
        return shown;
    }

    private const int SW_RESTORE = 9;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}
