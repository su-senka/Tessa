namespace Tessa.Crystallography;

// Disorientation between cubic crystals (proper point group O, 24 rotations; B2 NiTi).
//
// Orientations are Bunge Euler angles (radians); g is the passive matrix of
// CrystalOrientation.Eu2Mat (sample → crystal: h = g d). Crystal symmetry acts from the
// left, g ~ S g, so the misorientation of g₁ and g₂ is Δ = g₂ g₁ᵀ up to S₂ Δ S₁ᵀ, and since
// tr(S₂ Δ S₁ᵀ) = tr(S₁ᵀ S₂ Δ) the disorientation angle is
//   dis(g₁, g₂) = min_{S ∈ O} arccos((tr(S g₂ g₁ᵀ) − 1) / 2),
// as Eq. (6) of Karafiátová et al. (Spatial Statistics 55, 2023). Its maximum is
// ≈ 62.8° and for independent uniform orientations it follows Mackenzie's (1958)
// distribution (see MackenzieSample).
public static class CubicDisorientation
{
    // The 24 rotations of the cube: signed permutation matrices with determinant +1.
    public static IReadOnlyList<double[,]> Rotations { get; } = BuildRotations();

    // Largest disorientation angle for cubic symmetry (Mackenzie 1958), in degrees.
    public const double MaxDegrees = 62.7994;

    public static double[,] Matrix(IReadOnlyList<double> euler)
    {
        var m = CrystalOrientation.Eu2Mat(euler[0], euler[1], euler[2]);
        var a = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                a[i, j] = m[i, j];
        return a;
    }

    // Disorientation angle in radians, in [0, ≈ 1.096].
    public static double Angle(double[,] g1, double[,] g2)
    {
        // Δ = g₂ g₁ᵀ
        var d = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                d[i, j] = g2[i, 0] * g1[j, 0] + g2[i, 1] * g1[j, 1] + g2[i, 2] * g1[j, 2];
        double best = -1;
        foreach (var s in Rotations)
        {
            // tr(S Δ) = Σ_ij S_ij Δ_ji; S has one ±1 per row.
            double tr = 0;
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    if (s[i, j] != 0) tr += s[i, j] * d[j, i];
            if (tr > best) best = tr;
        }
        return Math.Acos(Math.Clamp((best - 1) / 2, -1, 1));
    }

    public static double Angle(IReadOnlyList<double> euler1, IReadOnlyList<double> euler2) =>
        Angle(Matrix(euler1), Matrix(euler2));

    // inn(g₁, g₂) = Σ_i Σ_j (G₁ᵢ · G₂ⱼ)⁴ − 9/5 over the crystal axes (rows of g): Eq. (7) of
    // Karafiátová et al. (2023). Symmetric under cubic symmetry, 0 on average for independent
    // uniform orientations, 6/5 at most (equal orientations).
    public static double InnerProduct(double[,] g1, double[,] g2)
    {
        double sum = 0;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                double c = g1[i, 0] * g2[j, 0] + g1[i, 1] * g2[j, 1] + g1[i, 2] * g2[j, 2];
                double c2 = c * c;
                sum += c2 * c2;
            }
        return sum - 9.0 / 5.0;
    }

    // A uniformly distributed rotation matrix (Shoemake's quaternion method).
    public static double[,] RandomRotation(Random random)
    {
        double u1 = random.NextDouble(), u2 = random.NextDouble() * 2 * Math.PI, u3 = random.NextDouble() * 2 * Math.PI;
        double a = Math.Sqrt(1 - u1), b = Math.Sqrt(u1);
        double w = a * Math.Sin(u2), x = a * Math.Cos(u2), y = b * Math.Sin(u3), z = b * Math.Cos(u3);
        return new double[,]
        {
            { 1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w) },
            { 2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w) },
            { 2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y) },
        };
    }

    // Disorientation angles (radians) of independent uniform orientation pairs: a Monte Carlo
    // sample of Mackenzie's distribution, reproducible by seed.
    public static double[] MackenzieSample(int count, int seed)
    {
        var random = new Random(seed);
        var angles = new double[count];
        for (int i = 0; i < count; i++)
            angles[i] = Angle(RandomRotation(random), RandomRotation(random));
        return angles;
    }

    private static List<double[,]> BuildRotations()
    {
        var list = new List<double[,]>();
        int[][] perms = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        foreach (var p in perms)
            for (int signs = 0; signs < 8; signs++)
            {
                var m = new double[3, 3];
                for (int r = 0; r < 3; r++)
                    m[r, p[r]] = (signs >> r & 1) == 1 ? -1 : 1;
                if (Det(m) > 0) list.Add(m);
            }
        return list;
    }

    private static double Det(double[,] m) =>
        m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
        - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
        + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
}
