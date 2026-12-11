using System.Runtime.InteropServices;

namespace Squagle.Platform;

internal static class NativeMethods
{
    private const int SM_CONVERTIBLESLATEMODE = 0x2003;

    // FEEDBACK_TYPE values from winuser.h
    private const int FEEDBACK_PEN_BARRELVISUALIZATION = 2;
    private const int FEEDBACK_PEN_TAP = 3;
    private const int FEEDBACK_PEN_DOUBLETAP = 4;
    private const int FEEDBACK_PEN_PRESSANDHOLD = 5;
    private const int FEEDBACK_PEN_RIGHTTAP = 6;
    private const int FEEDBACK_TOUCH_PRESSANDHOLD = 9;
    private const int FEEDBACK_TOUCH_RIGHTTAP = 10;
    private const int FEEDBACK_GESTURE_PRESSANDTAP = 11;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowFeedbackSetting(IntPtr hwnd, int feedback, uint flags, uint size, ref int configuration);

    private delegate bool EnumChildProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(IntPtr parent, EnumChildProc callback, IntPtr lParam);

    /// <summary>
    /// True when a 2-in-1 is folded into tablet posture. Windows reports 0 for "slate" mode.
    /// Desktops without the sensor report laptop mode.
    /// </summary>
    public static bool IsTabletPosture() => GetSystemMetrics(SM_CONVERTIBLESLATEMODE) == 0;

    /// <summary>
    /// Turns off Windows' pen and touch feedback visuals (ripples, the press-and-hold ring) for this window
    /// and its child windows, so holding the pen still never shows a right-click ring over the ink.
    /// </summary>
    public static void DisablePenFeedback(IntPtr topLevel)
    {
        Apply(topLevel);
        EnumChildWindows(topLevel, (child, _) => { Apply(child); return true; }, IntPtr.Zero);
    }

    private static void Apply(IntPtr hwnd)
    {
        int off = 0; // BOOL FALSE
        foreach (int type in new[]
                 {
                     FEEDBACK_PEN_BARRELVISUALIZATION, FEEDBACK_PEN_TAP, FEEDBACK_PEN_DOUBLETAP,
                     FEEDBACK_PEN_PRESSANDHOLD, FEEDBACK_PEN_RIGHTTAP, FEEDBACK_TOUCH_PRESSANDHOLD,
                     FEEDBACK_TOUCH_RIGHTTAP, FEEDBACK_GESTURE_PRESSANDTAP,
                 })
        {
            SetWindowFeedbackSetting(hwnd, type, 0, sizeof(int), ref off);
        }
    }
}
