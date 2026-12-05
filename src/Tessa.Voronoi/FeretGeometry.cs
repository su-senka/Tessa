namespace Tessa.Voronoi;

// Feret intervals of a Laguerre tessellation along per-cell directions, computed with
// voro++ (see native/tessa_voro/include/tessa_voro.h for the exact definitions).
public static class FeretGeometry
{
    // The tessellation is built in [-padding, 1 + padding]^3 so that cells near the unit
    // cube are not clipped by the container.
    public const double DefaultDomainPadding = 0.5;

    // Number of cuts of the volume function (the function has Samples + 1 values).
    public const int DefaultSamples = 100;

    // Feret intervals, exact cell volumes and volume functions in the padded domain.
    // The volume functions are computed on `threads` threads (0: one per core); the
    // result does not depend on the thread count.
    public static FeretResult Compute(
        IReadOnlyList<IReadOnlyList<double>> generators,
        IReadOnlyList<double> radii,
        IReadOnlyList<IReadOnlyList<double>> directions,
        int samples = DefaultSamples,
        double domainPadding = DefaultDomainPadding,
        int threads = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(threads);
        var input = Pack(generators, radii, directions);
        int n = radii.Count;
        var a = new double[n];
        var b = new double[n];
        var volumes = new double[n];
        var volumeFunction = new double[n * (samples + 1)];

        unsafe
        {
            fixed (double* xyz = input.Xyz, r = input.Radii, dirs = input.Directions,
                   pa = a, pb = b, pv = volumes, pf = volumeFunction)
            {
                Check(NativeMethods.tessa_feret_full(
                    n, xyz, r, dirs, domainPadding, samples, threads, pa, pb, pv, pf));
            }
        }

        var rows = new double[n][];
        for (int i = 0; i < n; i++)
            rows[i] = volumeFunction.AsSpan(i * (samples + 1), samples + 1).ToArray();

        return new FeretResult(a, b, volumes, rows);
    }

    // Feret intervals and volumes of the cells clipped to the unit cube [0, 1]^3.
    // Cells entirely outside the cube report a = b = 0.
    public static FeretResult ComputeClippedToUnitCube(
        IReadOnlyList<IReadOnlyList<double>> generators,
        IReadOnlyList<double> radii,
        IReadOnlyList<IReadOnlyList<double>> directions,
        double domainPadding = DefaultDomainPadding)
    {
        var input = Pack(generators, radii, directions);
        int n = radii.Count;
        var a = new double[n];
        var b = new double[n];
        var volumes = new double[n];

        unsafe
        {
            fixed (double* xyz = input.Xyz, r = input.Radii, dirs = input.Directions,
                   pa = a, pb = b, pv = volumes)
            {
                Check(NativeMethods.tessa_feret_bounded(
                    n, xyz, r, dirs, domainPadding, pa, pb, pv));
            }
        }

        return new FeretResult(a, b, volumes, VolumeFunctions: null);
    }

    // Exact volumes of slabs of the cells: slabs[i][k] is the part of cell i with
    // Lower <= (p - g_i) . u_i <= Upper, t measured along directions[i] exactly as the Feret
    // interval [a, b] is. With clipToUnitCube the cells are first clipped to [0, 1]^3 (as in
    // ComputeClippedToUnitCube). Returns each cell's exact (clipped) volume and the volume of
    // each of its slabs; slabs outside the cell have volume 0.
    public static SlabVolumes ComputeSlabVolumes(
        IReadOnlyList<IReadOnlyList<double>> generators,
        IReadOnlyList<double> radii,
        IReadOnlyList<IReadOnlyList<double>> directions,
        IReadOnlyList<IReadOnlyList<Slab>> slabs,
        bool clipToUnitCube,
        double domainPadding = DefaultDomainPadding)
    {
        var input = Pack(generators, radii, directions);
        int n = radii.Count;
        if (slabs.Count != n)
            throw new ArgumentException($"{slabs.Count} slab lists for {n} generators.", nameof(slabs));

        var offsets = new int[n + 1];
        for (int i = 0; i < n; i++)
            offsets[i + 1] = offsets[i] + slabs[i].Count;
        var bounds = new double[2 * offsets[n]];
        for (int i = 0, j = 0; i < n; i++)
            foreach (var slab in slabs[i])
            {
                bounds[j++] = slab.Lower;
                bounds[j++] = slab.Upper;
            }

        var cellVolumes = new double[n];
        var slabVolumes = new double[offsets[n]];
        unsafe
        {
            fixed (double* xyz = input.Xyz, r = input.Radii, dirs = input.Directions,
                   pb = bounds, pc = cellVolumes, ps = slabVolumes)
            fixed (int* po = offsets)
            {
                Check(NativeMethods.tessa_slab_volumes(
                    n, xyz, r, dirs, domainPadding, clipToUnitCube ? 1 : 0, po, pb, pc, ps));
            }
        }

        var perCell = new double[n][];
        for (int i = 0; i < n; i++)
            perCell[i] = slabVolumes[offsets[i]..offsets[i + 1]];
        return new SlabVolumes(cellVolumes, perCell);
    }

    // Loads the native library and returns its ABI version; throws GeometryException with
    // a helpful message if it cannot be loaded or is incompatible.
    public static int EnsureNativeLibrary()
    {
        int version;
        try
        {
            version = NativeMethods.tessa_voro_abi_version();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            throw new GeometryException(
                $"The Tessa native library ({NativeMethods.LibraryName}) could not be loaded: {ex.Message} " +
                $"It is built by `dotnet build` (requires CMake); set {NativeMethods.OverrideVariable} " +
                "to use a library from another location.", ex);
        }

        if (version != NativeMethods.ExpectedAbiVersion)
            throw new GeometryException(
                $"The Tessa native library has ABI version {version}, expected {NativeMethods.ExpectedAbiVersion}. Rebuild it.");
        return version;
    }

    internal static void Check(int status)
    {
        if (status != NativeMethods.Ok)
            throw new GeometryException($"voro++ geometry failed: {NativeMethods.LastError()}", status);
    }

    internal sealed record PackedInput(double[] Xyz, double[] Radii, double[] Directions);

    internal static PackedInput Pack(
        IReadOnlyList<IReadOnlyList<double>> generators,
        IReadOnlyList<double> radii,
        IReadOnlyList<IReadOnlyList<double>> directions)
    {
        int n = radii.Count;
        if (n == 0)
            throw new ArgumentException("At least one generator is required.", nameof(radii));
        if (generators.Count != n)
            throw new ArgumentException($"{generators.Count} generators for {n} radii.", nameof(generators));
        if (directions.Count != n)
            throw new ArgumentException($"{directions.Count} directions for {n} generators.", nameof(directions));

        EnsureNativeLibrary();
        return new PackedInput(Flatten3(generators, nameof(generators)), [.. radii], Flatten3(directions, nameof(directions)));
    }

    private static double[] Flatten3(IReadOnlyList<IReadOnlyList<double>> rows, string name)
    {
        var flat = new double[rows.Count * 3];
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Count != 3)
                throw new ArgumentException($"{name}[{i}] must have 3 components.", name);
            flat[3 * i] = rows[i][0];
            flat[3 * i + 1] = rows[i][1];
            flat[3 * i + 2] = rows[i][2];
        }
        return flat;
    }
}
