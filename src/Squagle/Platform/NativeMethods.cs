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
    /// Many desktops and plain laptops report 0 too, so it only counts on a PC that can turn its screen.
    /// </summary>
    public static bool IsTabletPosture() =>
        GetSystemMetrics(SM_CONVERTIBLESLATEMODE) == 0
        && GetAutoRotationState(out int state) && (state & (AR_NOSENSOR | AR_NOT_SUPPORTED | AR_LAPTOP)) == 0;

    // AR_STATE values from winuser.h
    private const int AR_NOSENSOR = 0x10, AR_NOT_SUPPORTED = 0x20, AR_LAPTOP = 0x80;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetAutoRotationState(out int state);

    /// <summary>
    /// Turns off Windows' pen and touch feedback visuals (ripples, the press-and-hold ring) for this window
    /// and its child windows, so holding the pen still never shows a right-click ring over the ink.
    /// </summary>
    public static void DisablePenFeedback(IntPtr topLevel)
    {
        Apply(topLevel);
        EnumChildWindows(topLevel, (child, _) => { Apply(child); return true; }, IntPtr.Zero);
    }

    // Tablet PC pen service flags (tpcshrd.h): the system press-and-hold gesture turns a held pen into a
    // right-click and can cancel the pen contact, which ended a snapped shape before it could be sized.
    private const string TabletPenServiceProperty = "MicrosoftTabletPenServiceProperty";
    private const int TABLET_DISABLE_PRESSANDHOLD = 0x00000001;
    private const int TABLET_DISABLE_PENTAPFEEDBACK = 0x00000008;
    private const int TABLET_DISABLE_PENBARRELFEEDBACK = 0x00000010;
    private const int TABLET_DISABLE_FLICKS = 0x00010000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProp(IntPtr hwnd, string name, IntPtr data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort GlobalAddAtom(string name);

    private static void Apply(IntPtr hwnd)
    {
        GlobalAddAtom(TabletPenServiceProperty);
        SetProp(hwnd, TabletPenServiceProperty, (IntPtr)(TABLET_DISABLE_PRESSANDHOLD | TABLET_DISABLE_PENTAPFEEDBACK
            | TABLET_DISABLE_PENBARRELFEEDBACK | TABLET_DISABLE_FLICKS));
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
