namespace Tessa.Crystallography;

// Bunge Euler angles (φ1, Φ, φ2; ZXZ, radians) and the passive orientation matrix g they
// stand for (sample → crystal: a sample vector d has crystal coordinates h = g d), the
// convention of CrystalOrientation.Eu2Mat and of every orientation Tessa reads or writes.
public static class BungeEuler
{
    // g = Rz(φ2) Rx(Φ) Rz(φ1) (passive rotations).
    public static double[,] Matrix(double phi1, double phi, double phi2)
    {
        double c1 = Math.Cos(phi1), s1 = Math.Sin(phi1);
        double c = Math.Cos(phi), s = Math.Sin(phi);
        double c2 = Math.Cos(phi2), s2 = Math.Sin(phi2);
        return new double[,]
        {
            { c1 * c2 - s1 * s2 * c, s1 * c2 + c1 * s2 * c, s2 * s },
            { -c1 * s2 - s1 * c2 * c, -s1 * s2 + c1 * c2 * c, c2 * s },
            { s1 * s, -c1 * s, c },
        };
    }

    public static double[,] Matrix(IReadOnlyList<double> euler) => Matrix(euler[0], euler[1], euler[2]);

    // The angles of a rotation matrix, with φ1, φ2 in [0, 2π) and Φ in [0, π]. When Φ is 0 or π
    // only φ1 ± φ2 is defined; φ2 is then 0.
    public static (double Phi1, double Phi, double Phi2) FromMatrix(double[,] g)
    {
        double phi = Math.Acos(Math.Clamp(g[2, 2], -1, 1));
        double phi1, phi2;
        if (Math.Sqrt(g[2, 0] * g[2, 0] + g[2, 1] * g[2, 1]) < 1e-12)
        {
            phi1 = Math.Atan2(g[0, 1], g[0, 0]);
            phi2 = 0;
        }
        else
        {
            phi1 = Math.Atan2(g[2, 0], -g[2, 1]);
            phi2 = Math.Atan2(g[0, 2], g[1, 2]);
        }
        return (Wrap(phi1), phi, Wrap(phi2));
    }

    // a b for 3×3 matrices.
    public static double[,] Multiply(double[,] a, double[,] b)
    {
        var m = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                m[i, j] = a[i, 0] * b[0, j] + a[i, 1] * b[1, j] + a[i, 2] * b[2, j];
        return m;
    }

    // The rotation by |ω| about ω/|ω| (Rodrigues), as an active matrix.
    public static double[,] AxisAngle(double wx, double wy, double wz)
    {
        double angle = Math.Sqrt(wx * wx + wy * wy + wz * wz);
        if (angle == 0) return new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        double x = wx / angle, y = wy / angle, z = wz / angle;
        double c = Math.Cos(angle), s = Math.Sin(angle), t = 1 - c;
        return new double[,]
        {
            { t * x * x + c, t * x * y - s * z, t * x * z + s * y },
            { t * x * y + s * z, t * y * y + c, t * y * z - s * x },
            { t * x * z - s * y, t * y * z + s * x, t * z * z + c },
        };
    }

    // The angle (radians) of the rotation a bᵀ between two orientations, without symmetry.
    public static double AngleBetween(double[,] a, double[,] b)
    {
        double trace = 0;
        for (int i = 0; i < 3; i++)
            trace += a[i, 0] * b[i, 0] + a[i, 1] * b[i, 1] + a[i, 2] * b[i, 2];
        return Math.Acos(Math.Clamp((trace - 1) / 2, -1, 1));
    }

    private static double Wrap(double angle)
    {
        double w = angle % (2 * Math.PI);
        if (w < 0) w += 2 * Math.PI;
        return w >= 2 * Math.PI ? 0 : w;
    }
}
