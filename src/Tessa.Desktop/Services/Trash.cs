using System.Runtime.InteropServices;

namespace Tessa.Desktop.Services;

// Moves a file or folder to the Trash (macOS), the Recycle Bin (Windows) or the freedesktop
// trash (Linux), so it can be put back. Throws IOException when that isn't possible; nothing
// is ever deleted outright.
public static class Trash
{
    public static void Move(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException(path);
        if (OperatingSystem.IsMacOS()) MoveMac(path);
        else if (OperatingSystem.IsWindows()) MoveWindows(path);
        else MoveFreedesktop(path);
    }

    // ── macOS: -[NSFileManager trashItemAtURL:resultingItemURL:error:] ─────────

    private static void MoveMac(string path)
    {
        var pool = ObjC.PoolPush();
        var utf8 = Marshal.StringToCoTaskMemUTF8(path);
        try
        {
            var text = ObjC.Send(ObjC.Class("NSString"), ObjC.Selector("stringWithUTF8String:"), utf8);
            var url = ObjC.Send(ObjC.Class("NSURL"), ObjC.Selector("fileURLWithPath:"), text);
            var manager = ObjC.Send("NSFileManager", "defaultManager");
            if (ObjC.SendTrash(manager, ObjC.Selector("trashItemAtURL:resultingItemURL:error:"), url, IntPtr.Zero, out var error))
                return;
            var message = "the system refused";
            if (error != IntPtr.Zero)
            {
                var description = ObjC.Send(error, "localizedDescription");
                var chars = ObjC.Send(description, "UTF8String");
                message = Marshal.PtrToStringUTF8(chars) ?? message;
            }
            throw new IOException(message);
        }
        finally
        {
            Marshal.FreeCoTaskMem(utf8);
            ObjC.PoolPop(pool);
        }
    }

    // ── Windows: the Recycle Bin, through the shell (as Explorer does) ─────────

    private static void MoveWindows(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (OperationCanceledException ex)
        {
            throw new IOException(ex.Message, ex);
        }
    }

    // ── Linux: the freedesktop.org trash in the home folder ────────────────────

    private static void MoveFreedesktop(string path) => MoveFreedesktop(path,
        Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share"));

    // data: the XDG data folder holding Trash/files and Trash/info.
    internal static void MoveFreedesktop(string path, string data)
    {
        var files = Path.Combine(data, "Trash", "files");
        var info = Path.Combine(data, "Trash", "info");
        Directory.CreateDirectory(files);
        Directory.CreateDirectory(info);

        // A name not taken in the trash: run, run.2, run.3, …
        var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
        var candidate = name;
        for (int i = 2; File.Exists(Path.Combine(info, candidate + ".trashinfo")) ||
                        Path.Exists(Path.Combine(files, candidate)); i++)
            candidate = $"{name}.{i}";

        var infoFile = Path.Combine(info, candidate + ".trashinfo");
        File.WriteAllText(infoFile,
            "[Trash Info]\n" +
            $"Path={Uri.EscapeDataString(path).Replace("%2F", "/")}\n" +
            $"DeletionDate={DateTime.Now:yyyy-MM-ddTHH:mm:ss}\n");
        try
        {
            // Within one file system only (a move across devices would be a copy and delete).
            if (Directory.Exists(path)) Directory.Move(path, Path.Combine(files, candidate));
            else File.Move(path, Path.Combine(files, candidate));
        }
        catch
        {
            File.Delete(infoFile);
            throw;
        }
    }
}
