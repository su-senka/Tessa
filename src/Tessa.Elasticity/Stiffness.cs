namespace Tessa.Elasticity;

// Symmetric second-order tensors as Mandel 6-vectors [11, 22, 33, √2·23, √2·13, √2·12] and
// stiffnesses as 6 × 6 Mandel matrices (row-major), so that σ = C ε is a matrix product and
// σ : ε a dot product.
public static class Mandel
{
    public static readonly double Sqrt2 = Math.Sqrt(2);

    // From the components xx, yy, zz, yz, zx, xy.
    public static double[] FromTensor(double xx, double yy, double zz, double yz, double zx, double xy) =>
        [xx, yy, zz, Sqrt2 * yz, Sqrt2 * zx, Sqrt2 * xy];

    // Index pairs of the six Mandel components.
    internal static readonly (int I, int J)[] Pairs = [(0, 0), (1, 1), (2, 2), (1, 2), (0, 2), (0, 1)];

    internal static double Weight(int a) => a < 3 ? 1 : Sqrt2;
}

public static class Stiffness
{
    // A cubic crystal's stiffness (C11, C12, C44 in the crystal frame) in the sample frame,
    // for the orientation matrix g that maps sample to crystal coordinates (x_c = g x_s):
    // C_ijkl = g_ai g_bj g_ck g_dl C°_abcd.
    public static double[] Cubic(double c11, double c12, double c44, double[,] g)
    {
        double Crystal(int a, int b, int c, int d)
        {
            double v = 0;
            if (a == b && c == d) v += a == c ? c11 : c12;
            if ((a == c && b == d) || (a == d && b == c)) v += a == b ? 0 : c44;
            return v;
        }

        var rotated = new double[3, 3, 3, 3];
        for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
        for (int k = 0; k < 3; k++)
        for (int l = 0; l < 3; l++)
        {
            double s = 0;
            for (int a = 0; a < 3; a++)
            for (int b = 0; b < 3; b++)
            for (int c = 0; c < 3; c++)
            for (int d = 0; d < 3; d++)
            {
                double cr = Crystal(a, b, c, d);
                if (cr != 0) s += g[a, i] * g[b, j] * g[c, k] * g[d, l] * cr;
            }
            rotated[i, j, k, l] = s;
        }

        var m = new double[36];
        for (int p = 0; p < 6; p++)
        for (int q = 0; q < 6; q++)
        {
            var (i, j) = Mandel.Pairs[p];
            var (k, l) = Mandel.Pairs[q];
            m[6 * p + q] = Mandel.Weight(p) * Mandel.Weight(q) * rotated[i, j, k, l];
        }
        return m;
    }

    // Isotropic stiffness from the bulk and shear moduli.
    public static double[] Isotropic(double bulk, double shear)
    {
        double lambda = bulk - 2 * shear / 3;
        var m = new double[36];
        for (int p = 0; p < 3; p++)
        {
            for (int q = 0; q < 3; q++) m[6 * p + q] = lambda;
            m[6 * p + p] += 2 * shear;
        }
        for (int p = 3; p < 6; p++) m[6 * p + p] = 2 * shear;
        return m;
    }

    // Bunge Euler angles (radians) to the matrix mapping sample to crystal coordinates.
    public static double[,] Orientation(double phi1, double phi, double phi2)
    {
        double c1 = Math.Cos(phi1), s1 = Math.Sin(phi1), c = Math.Cos(phi), s = Math.Sin(phi), c2 = Math.Cos(phi2), s2 = Math.Sin(phi2);
        return new[,]
        {
            { c1 * c2 - s1 * s2 * c, s1 * c2 + c1 * s2 * c, s2 * s },
            { -c1 * s2 - s1 * c2 * c, -s1 * s2 + c1 * c2 * c, c2 * s },
            { s1 * s, -c1 * s, c },
        };
    }
}
