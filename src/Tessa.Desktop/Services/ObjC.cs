using System.Runtime.InteropServices;

namespace Tessa.Desktop.Services;

// The few Objective-C runtime calls the app makes on macOS (the Trash, the window buttons).
// objc_msgSend is declared once per signature, as arm64 requires.
internal static class ObjC
{
    private const string Lib = "/usr/lib/libobjc.A.dylib";

    [DllImport(Lib, EntryPoint = "objc_getClass", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    public static extern IntPtr Class([MarshalAs(UnmanagedType.LPStr)] string name);

    [DllImport(Lib, EntryPoint = "sel_registerName", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    public static extern IntPtr Selector([MarshalAs(UnmanagedType.LPStr)] string name);

    [DllImport(Lib, EntryPoint = "objc_autoreleasePoolPush")] public static extern IntPtr PoolPush();
    [DllImport(Lib, EntryPoint = "objc_autoreleasePoolPop")] public static extern void PoolPop(IntPtr pool);

    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg);
    [DllImport(Lib, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool SendTrash(IntPtr receiver, IntPtr selector, IntPtr url, IntPtr resulting, out IntPtr error);

    public static IntPtr Send(IntPtr receiver, string selector) => Send(receiver, Selector(selector));
    public static IntPtr Send(string cls, string selector) => Send(Class(cls), Selector(selector));
}
