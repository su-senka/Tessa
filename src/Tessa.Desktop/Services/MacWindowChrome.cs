using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Tessa.Desktop.Services;

// The window buttons (close, minimise, zoom) inside the floating sidebar panel. macOS puts them
// 9 pt from the left and 6 pt from the top of the window, on the rounded corner of the panel
// (inset 8 pt); here they are centred on the 52-pt toolbar row and as far from the panel's
// left edge as from its top, like Electron's trafficLightPosition. AppKit lays the title bar
// out again on resizing, activation and full screen, so the window calls Place after those.
// (An empty unified NSToolbar, the usual way to move them, has no effect on Avalonia's window.)
public static class MacWindowChrome
{
    // Left edge of the close button and the centre line of the buttons, in points from the
    // window's top-left corner.
    public const double Left = 19;
    public const double CentreY = 26;

    [StructLayout(LayoutKind.Sequential)]
    private struct NSRect { public double X, Y, Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NSPoint { public double X, Y; }

    private const string Lib = "/usr/lib/libobjc.A.dylib";
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern NSRect SendRect(IntPtr receiver, IntPtr selector);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr SendIndex(IntPtr receiver, IntPtr selector, long index);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern void SendPoint(IntPtr receiver, IntPtr selector, NSPoint point);
    [DllImport(Lib, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SendFlipped(IntPtr receiver, IntPtr selector);

    private static IntPtr NSWindow(Window window) =>
        OperatingSystem.IsMacOS() && window.TryGetPlatformHandle() is IMacOSTopLevelPlatformHandle { NSWindow: var w } ? w : IntPtr.Zero;

    public static void Place(Window window)
    {
        // In full screen the buttons live in the menu-bar overlay: leave them to AppKit.
        if (window.WindowState == WindowState.FullScreen || NSWindow(window) is var w && w == IntPtr.Zero) return;
        var pool = ObjC.PoolPush();
        try
        {
            // NSWindowCloseButton, NSWindowMiniaturizeButton, NSWindowZoomButton.
            var close = SendIndex(w, ObjC.Selector("standardWindowButton:"), 0);
            if (close == IntPtr.Zero) return;
            var first = SendRect(close, ObjC.Selector("frame"));
            for (long i = 0; i < 3; i++)
            {
                var button = SendIndex(w, ObjC.Selector("standardWindowButton:"), i);
                if (button == IntPtr.Zero) continue;
                var frame = SendRect(button, ObjC.Selector("frame"));
                var parent = ObjC.Send(button, "superview");
                var parentFrame = SendRect(parent, ObjC.Selector("frame"));
                // The title bar view starts at the window's top edge.
                double top = CentreY - frame.Height / 2;
                double y = SendFlipped(parent, ObjC.Selector("isFlipped")) ? top : parentFrame.Height - top - frame.Height;
                SendPoint(button, ObjC.Selector("setFrameOrigin:"), new NSPoint { X = Left + (frame.X - first.X), Y = y });
            }
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }
}
