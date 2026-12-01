using System.Runtime.InteropServices;

namespace MusicFlyout.Services;

public static class OsdSuppressor
{
    private const int SW_HIDE = 0;
    private const int SW_SHOWNOACTIVATE = 4;

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private static IntPtr FindVolumeOsdWindow()
    {
        IntPtr host = IntPtr.Zero;
        while ((host = FindWindowEx(IntPtr.Zero, host, "NativeHWNDHost", "")) != IntPtr.Zero)
        {
            if (FindWindowEx(host, IntPtr.Zero, "DirectUIHWND", null) != IntPtr.Zero)
            {
                return host;
            }
        }
        return IntPtr.Zero;
    }

    public static void SetSystemOsdVisible(bool visible)
    {
        try
        {
            var hwnd = FindVolumeOsdWindow();
            if (hwnd != IntPtr.Zero)
            {
                ShowWindow(hwnd, visible ? SW_SHOWNOACTIVATE : SW_HIDE);
            }
        }
        catch
        {
            // Ignore Win32 errors
        }
    }

    public static void HideIfEnabled(bool suppressEnabled)
    {
        if (!suppressEnabled) return;
        SetSystemOsdVisible(false);
    }
}
