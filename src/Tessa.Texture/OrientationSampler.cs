namespace Tessa.Texture;

// One texture component of the preferential sampling: orientations g are favoured when the
// crystal direction u is mapped onto the sample direction v, with concentration Kappa.
public sealed record TextureComponent(double Kappa, double[] U, double[] V);

// Port of utils/osamp.py (orientation sampling of the original code). Functions mirror the
// Python ones one-to-one and keep their operation order, so results match NumPy.
public static class OrientationSampler
{
    private const double TwoPi = 2 * Math.PI;

    // preferential_sample(): rejection sampling of n orientations (Bunge Euler angles, radians).
    // A candidate drawn uniformly from SO(3) is accepted with probability
    // exp(Σ κ·tilt(g, v, u)) / exp(Σ |κ|). With κ = 0 the sample is uniform.
    public static List<double[]> PreferentialSample(
        IReadOnlyList<TextureComponent> components, int n, NumpyRandom random)
    {
        double constant = Math.Exp(components.Sum(c => Math.Abs(c.Kappa)));
        var sample = new List<double[]>(n);

        for (int time = 0; time < n; time++)
        {
            while (true)
            {
                double x1 = random.Uniform(0, 1), x2 = random.Uniform(0, 1), x3 = random.Uniform(0, 1);
                double phi1 = TwoPi * x1;
                double phi2 = TwoPi * x2;
                double Phi = Math.Acos(2 * x3 - 1);
                double[] tryOri = [phi1, Phi, phi2];

                double U = random.NextDouble();

                double exponent = 0;
                foreach (var c in components)
                    exponent += c.Kappa * Tilt(EulerToMatrix(tryOri), c.V, c.U);
                double fStar = Math.Exp(exponent);

                if (U <= fStar / constant)
                {
                    sample.Add(tryOri);
                    break;
                }
            }
        }
        return sample;
    }

    // The moving-average branch of main(): maps every orientation into the cubic
    // fundamental zone, converts to quaternions, averages over each grain's neighbours
    // (Q_new = M·Q, normalised) and converts back to Euler angles.
    public static List<double[]> MovingAverage(IReadOnlyList<double[]> sample, int[,] neighbors)
    {
        int n = neighbors.GetLength(0);
        var fundamental = new List<double[]>(sample.Count);
        var syms = SymmetryMatrices;
        foreach (var eu in sample)
        {
            var mat = EulerToMatrix(eu);
            foreach (var S in syms)
            {
                var euS = MatrixToEuler(Multiply(S, mat));
                if (CheckFundamentalZone(euS[0], euS[1], euS[2]))
                {
                    fundamental.Add(euS);
                    break; // only keep the first valid representation
                }
            }
        }

        if (fundamental.Count != n || neighbors.GetLength(1) != n)
            throw new InvalidOperationException(
                $"Neighbour matrix is {n}x{neighbors.GetLength(1)} but {fundamental.Count} of {sample.Count} " +
                "orientations could be mapped to the fundamental zone.");

        var qs = fundamental.Select(s => EulerToQuaternion(s[0], s[1], s[2])).ToArray();
        var result = new List<double[]>(n);
        for (int i = 0; i < n; i++)
        {
            var q = new double[4];
            for (int c = 0; c < 4; c++)
            {
                double sum = 0;
                for (int j = 0; j < n; j++)
                    sum += neighbors[i, j] * qs[j][c];
                q[c] = sum;
            }
            double norm = Math.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);
            result.Add(QuaternionToEuler([q[0] / norm, q[1] / norm, q[2] / norm, q[3] / norm]));
        }
        return result;
    }

    // ── Orientation representations (osamp.py) ──────────────────────────────

    public static double[] EulerToQuaternion(double phi1, double phi, double phi2)
    {
        double q0 = Math.Cos(phi / 2) * Math.Cos((phi1 + phi2) / 2);
        double q1 = -Math.Sin(phi / 2) * Math.Cos((phi1 - phi2) / 2);
        double q2 = -Math.Sin(phi / 2) * Math.Sin((phi1 - phi2) / 2);
        double q3 = -Math.Cos(phi / 2) * Math.Sin((phi1 + phi2) / 2);
        return [q0, q1, q2, q3];
    }

    public static double[] QuaternionToEuler(double[] q)
    {
        double q0 = q[0], q1 = q[1], q2 = q[2], q3 = q[3];
        double chi = Math.Sqrt((q0 * q0 + q3 * q3) * (q1 * q1 + q2 * q2));

        if (chi > 0)
        {
            double phi1 = Math.Atan2(-q0 * q2 + q1 * q3, -q0 * q1 - q2 * q3);
            double phi = Math.Acos(q0 * q0 + q3 * q3 - q1 * q1 - q2 * q2);
            double phi2 = Math.Atan2(q0 * q2 + q1 * q3, -q0 * q1 + q2 * q3);
            return [phi1, phi, phi2];
        }
        if (q0 * q0 + q3 * q3 == 0)
            return [Math.Atan2(2 * q1 * q2, q1 * q1 - q2 * q2), Math.PI, 0];
        return [Math.Atan2(-2 * q0 * q3, q0 * q0 - q3 * q3), 0, 0];
    }

    public static double[] MatrixToEuler(double[,] m)
    {
        double C = m[2, 2];
        double Phi = Math.Acos(Math.Clamp(C, -1, 1));
        if (C == 1)
            return [Math.Acos(Math.Clamp(m[0, 0], -1, 1)), Phi, 0];
        if (C == -1)
            return [Math.Acos(Math.Clamp(m[0, 0], -1, 1)), Phi, Math.PI];
        return [Math.Atan2(m[2, 0], -m[2, 1]), Phi, Math.Atan2(m[0, 2], m[1, 2])];
    }

    public static double[,] EulerToMatrix(double[] eus)
    {
        double phi1 = eus[0], Phi = eus[1], phi2 = eus[2];
        return new double[,]
        {
            {
                Math.Cos(phi1) * Math.Cos(phi2) - Math.Sin(phi1) * Math.Sin(phi2) * Math.Cos(Phi),
                Math.Sin(phi1) * Math.Cos(phi2) + Math.Cos(phi1) * Math.Sin(phi2) * Math.Cos(Phi),
                Math.Sin(phi2) * Math.Sin(Phi),
            },
            {
                -Math.Cos(phi1) * Math.Sin(phi2) - Math.Sin(phi1) * Math.Cos(phi2) * Math.Cos(Phi),
                -Math.Sin(phi1) * Math.Sin(phi2) + Math.Cos(phi1) * Math.Cos(phi2) * Math.Cos(Phi),
                Math.Cos(phi2) * Math.Sin(Phi),
            },
            {
                Math.Sin(phi1) * Math.Sin(Phi),
                -Math.Cos(phi1) * Math.Sin(Phi),
                Math.Cos(Phi),
            },
        };
    }

    // tilt(): max over the cubic rotations S of v·(S g)·u / (|u| |v|).
    public static double Tilt(double[,] g, double[] v, double[] u)
    {
        double c = double.NegativeInfinity;
        double norms = Norm(u) * Norm(v);
        foreach (var S in SymmetryMatrices)
        {
            var sg = Multiply(S, g);
            double val = 0;
            for (int j = 0; j < 3; j++)
            {
                double vsg = 0;
                for (int i = 0; i < 3; i++) vsg += v[i] * sg[i, j];
                val += vsg * u[j];
            }
            c = Math.Max(c, val / norms);
        }
        return c;
    }

    // check_fundamental_zone() — angles reduced with NumPy's floored modulo.
    public static bool CheckFundamentalZone(double phi1, double phi, double phi2)
    {
        phi1 = NumpyRemainder(phi1, TwoPi);
        phi2 = NumpyRemainder(phi2, TwoPi);
        double cos2 = Math.Cos(phi2), sin2 = Math.Sin(phi2);
        double phiL = Math.Acos(Math.Min(cos2 / Math.Sqrt(1 + cos2 * cos2), sin2 / Math.Sqrt(1 + sin2 * sin2)));
        return phi1 >= 0 && phi1 <= TwoPi && phiL <= phi && phi <= Math.PI / 2 && phi2 >= 0 && phi2 <= Math.PI / 2;
    }

    // np.remainder for floats: fmod, then shifted into the sign of the divisor.
    internal static double NumpyRemainder(double a, double b)
    {
        double mod = a % b; // C# % on doubles is fmod
        if (mod != 0)
        {
            if ((b < 0) != (mod < 0)) mod += b;
        }
        else
        {
            mod = Math.CopySign(0, b);
        }
        return mod;
    }

    // symmetries_matrix(): the 24 rotations of the octahedral group, in osamp.py's order.
    public static IReadOnlyList<double[,]> SymmetryMatrices { get; } =
    [
        new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } },
        new double[,] { { 1, 0, 0 }, { 0, -1, 0 }, { 0, 0, -1 } },
        new double[,] { { -1, 0, 0 }, { 0, 1, 0 }, { 0, 0, -1 } },
        new double[,] { { -1, 0, 0 }, { 0, -1, 0 }, { 0, 0, 1 } },
        new double[,] { { 0, 0, 1 }, { 1, 0, 0 }, { 0, 1, 0 } },
        new double[,] { { 0, 1, 0 }, { 0, 0, 1 }, { 1, 0, 0 } },
        new double[,] { { 0, -1, 0 }, { 0, 0, -1 }, { 1, 0, 0 } },
        new double[,] { { 0, 0, 1 }, { -1, 0, 0 }, { 0, -1, 0 } },
        new double[,] { { 0, -1, 0 }, { 0, 0, 1 }, { -1, 0, 0 } },
        new double[,] { { 0, 0, -1 }, { -1, 0, 0 }, { 0, 1, 0 } },
        new double[,] { { 0, 0, -1 }, { 1, 0, 0 }, { 0, -1, 0 } },
        new double[,] { { 0, 1, 0 }, { 0, 0, -1 }, { -1, 0, 0 } },
        new double[,] { { 1, 0, 0 }, { 0, 0, -1 }, { 0, 1, 0 } },
        new double[,] { { 0, 0, 1 }, { 0, 1, 0 }, { -1, 0, 0 } },
        new double[,] { { 0, -1, 0 }, { 1, 0, 0 }, { 0, 0, 1 } },
        new double[,] { { 1, 0, 0 }, { 0, 0, 1 }, { 0, -1, 0 } },
        new double[,] { { 0, 0, -1 }, { 0, 1, 0 }, { 1, 0, 0 } },
        new double[,] { { 0, 1, 0 }, { -1, 0, 0 }, { 0, 0, 1 } },
        new double[,] { { 0, 1, 0 }, { 1, 0, 0 }, { 0, 0, -1 } },
        new double[,] { { 0, -1, 0 }, { -1, 0, 0 }, { 0, 0, -1 } },
        new double[,] { { -1, 0, 0 }, { 0, 0, 1 }, { 0, 1, 0 } },
        new double[,] { { -1, 0, 0 }, { 0, 0, -1 }, { 0, -1, 0 } },
        new double[,] { { 0, 0, 1 }, { 0, -1, 0 }, { 1, 0, 0 } },
        new double[,] { { 0, 0, -1 }, { 0, -1, 0 }, { -1, 0, 0 } },
    ];

    private static double Norm(double[] x) => Math.Sqrt(x[0] * x[0] + x[1] * x[1] + x[2] * x[2]);

    private static double[,] Multiply(double[,] a, double[,] b)
    {
        var r = new double[3, 3];
        for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
            r[i, j] = a[i, 0] * b[0, j] + a[i, 1] * b[1, j] + a[i, 2] * b[2, j];
        return r;
    }
}
