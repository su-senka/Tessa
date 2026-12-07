namespace Tessa.Crystallography;

// Orientations as Neper writes them (*ori in a .tess file: "descriptor[:passive|:active]"
// and one row of values per cell) → the passive orientation matrix g (sample → crystal,
// h = g d), the convention of CrystalOrientation.Eu2Mat. Angles are in degrees.
//
// Checked against Neper 4.10 on one orientation set written in every descriptor:
//   rotmat       the nine entries of g, row by row;
//   euler-bunge  (φ1, Φ, φ2): g = Eu2Mat;
//   euler-kocks  (Ψ, Θ, φ) = (φ1 − 90°, Φ, 90° − φ2);
//   euler-roe    (ψ, θ, φ) = (φ1 − 90°, Φ, φ2 + 90°);
//   axis-angle   (n, ω): g = R(n, ω)ᵀ, with R the (active) rotation by ω about n;
//   rodrigues    r = n tan(ω/2);
//   quaternion   q = (cos(ω/2), n sin(ω/2));
//   ":active"    the inverse rotation: g is the transpose.
public static class NeperOrientation
{
    public static readonly IReadOnlyList<string> Descriptors =
        ["euler-bunge", "euler-kocks", "euler-roe", "rotmat", "axis-angle", "rodrigues", "quaternion"];

    public static bool IsSupported(string? descriptor) =>
        descriptor is not null && Descriptors.Contains(Name(descriptor).Name);

    public static double[,] Matrix(string descriptor, IReadOnlyList<double> v)
    {
        var (name, active) = Name(descriptor);
        int need = name switch
        {
            "rotmat" => 9,
            "axis-angle" or "quaternion" => 4,
            "euler-bunge" or "euler-kocks" or "euler-roe" or "rodrigues" => 3,
            _ => throw new FormatException($"Unknown orientation descriptor '{descriptor}' (known: {string.Join(", ", Descriptors)})."),
        };
        if (v.Count < need) throw new FormatException($"A {name} orientation needs {need} values, got {v.Count}.");
        double[,] g = name switch
        {
            "rotmat" => new[,] { { v[0], v[1], v[2] }, { v[3], v[4], v[5] }, { v[6], v[7], v[8] } },
            "euler-bunge" => Bunge(v[0], v[1], v[2]),
            "euler-kocks" => Bunge(v[0] + 90, v[1], 90 - v[2]),
            "euler-roe" => Bunge(v[0] + 90, v[1], v[2] - 90),
            "axis-angle" => Passive([v[0], v[1], v[2]], v[3] * Math.PI / 180),
            "rodrigues" => Rodrigues(v),
            _ => Quaternion(v),
        };
        return active ? Transpose(g) : g;
    }

    // Bunge Euler angles (radians) of a passive orientation matrix.
    public static double[] EulerBunge(double[,] g)
    {
        double phi = Math.Acos(Math.Clamp(g[2, 2], -1, 1));
        if (Math.Abs(Math.Sin(phi)) < 1e-9)
            return [Math.Atan2(g[0, 1], g[0, 0]), phi, 0];
        return [Math.Atan2(g[2, 0], -g[2, 1]), phi, Math.Atan2(g[0, 2], g[1, 2])];
    }

    private static (string Name, bool Active) Name(string descriptor)
    {
        var parts = descriptor.Trim().Split(':');
        return (parts[0].ToLowerInvariant(), parts.Length > 1 && parts[1].Equals("active", StringComparison.OrdinalIgnoreCase));
    }

    private static double[,] Bunge(double phi1, double phi, double phi2)
    {
        const double r = Math.PI / 180;
        var m = CrystalOrientation.Eu2Mat(phi1 * r, phi * r, phi2 * r);
        var g = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                g[i, j] = m[i, j];
        return g;
    }

    private static double[,] Rodrigues(IReadOnlyList<double> r)
    {
        double norm = Math.Sqrt(r[0] * r[0] + r[1] * r[1] + r[2] * r[2]);
        return norm == 0 ? Identity() : Passive([r[0] / norm, r[1] / norm, r[2] / norm], 2 * Math.Atan(norm));
    }

    private static double[,] Quaternion(IReadOnlyList<double> q)
    {
        double norm = Math.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);
        double w = q[0] / norm, s = Math.Sqrt(Math.Max(0, 1 - w * w));
        return s < 1e-15 ? Identity() : Passive([q[1] / norm / s, q[2] / norm / s, q[3] / norm / s], 2 * Math.Acos(Math.Clamp(w, -1, 1)));
    }

    // R(n, ω)ᵀ: the passive matrix of a rotation by ω about the unit axis n.
    private static double[,] Passive(double[] n, double omega)
    {
        double len = Math.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]);
        if (len == 0) return Identity();
        double x = n[0] / len, y = n[1] / len, z = n[2] / len;
        double c = Math.Cos(omega), s = Math.Sin(omega), t = 1 - c;
        var r = new[,]
        {
            { c + x * x * t, x * y * t - z * s, x * z * t + y * s },
            { y * x * t + z * s, c + y * y * t, y * z * t - x * s },
            { z * x * t - y * s, z * y * t + x * s, c + z * z * t },
        };
        return Transpose(r);
    }

    private static double[,] Identity() => new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };

    private static double[,] Transpose(double[,] m)
    {
        var t = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                t[i, j] = m[j, i];
        return t;
    }
}
