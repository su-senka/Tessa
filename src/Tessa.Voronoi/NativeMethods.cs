using System.Reflection;
using System.Runtime.InteropServices;

namespace Tessa.Voronoi;

// P/Invoke surface of native/tessa_voro/include/tessa_voro.h.
internal static unsafe partial class NativeMethods
{
    public const string LibraryName = "tessa_voro";
    public const int ExpectedAbiVersion = 5;

    // Lets a run point at a specific build of the library (e.g. a debug build).
    public const string OverrideVariable = "TESSA_NATIVE_LIB";

    public const int Ok = 0;
    public const int BufferTooSmall = 5;

    // An explicit static constructor runs before the first P/Invoke call below.
    static NativeMethods()
    {
        NativeLibrary.SetDllImportResolver(typeof(NativeMethods).Assembly, Resolve);
    }

    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != LibraryName)
            return IntPtr.Zero;

        var overridePath = Environment.GetEnvironmentVariable(OverrideVariable);
        if (!string.IsNullOrEmpty(overridePath))
            return NativeLibrary.Load(overridePath);

        return IntPtr.Zero; // default probing: the library is copied next to the app
    }

    [LibraryImport(LibraryName)]
    public static partial int tessa_voro_abi_version();

    [LibraryImport(LibraryName)]
    public static partial IntPtr tessa_voro_last_error();

    [LibraryImport(LibraryName)]
    public static partial int tessa_feret_full(
        int n, double* xyz, double* radii, double* normals,
        double delta, int samples, int threads,
        double* a, double* b, double* cellVolume, double* volumeFunction);

    [LibraryImport(LibraryName)]
    public static partial int tessa_feret_bounded(
        int n, double* xyz, double* radii, double* normals,
        double delta,
        double* a, double* b, double* cellVolume);

    [LibraryImport(LibraryName)]
    public static partial int tessa_cell_polyhedra(
        int n, double* xyz, double* radii, double delta,
        int* capacities, int* needed,
        int* vertexOffsets, double* vertices,
        int* faceOffsets, int* faceNeighbors,
        int* indexOffsets, int* faceVertices);

    [LibraryImport(LibraryName)]
    public static partial int tessa_slab_volumes(
        int n, double* xyz, double* radii, double* normals,
        double delta, int clipToUnitCube,
        int* slabOffsets, double* slabs,
        double* cellVolume, double* slabVolume);

    [LibraryImport(LibraryName)]
    public static partial int tessa_laguerre_cells(
        int n, double* xyz, double* radii, double delta,
        double* volume, int* offsets, int capacity, int* neighbors, double* areas, int* needed);

    public static string LastError() =>
        Marshal.PtrToStringUTF8(tessa_voro_last_error()) ?? "unknown error";
}
