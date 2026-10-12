using MathNet.Numerics.LinearAlgebra;

namespace Tessa.Crystallography;

// Mirrors crystal_native.lattice_vec.
// Returns (a1, a2, a3) column vectors of the lattice matrix.
// Caller assembles them into the 3×3 lattice matrix L where L[:,i] = ai.
internal static class LatticeVectors
{
    internal static (Vector<double> a1, Vector<double> a2, Vector<double> a3) Compute(
        LatticeParameters p)
    {
        var V = Vector<double>.Build;
        switch (p.Type.ToLowerInvariant())
        {
            case "cubic":
            {
                double a = p.A;
                return (V.Dense([a, 0, 0]), V.Dense([0, a, 0]), V.Dense([0, 0, a]));
            }
            case "tetragonal":
            {
                return (V.Dense([p.A, 0, 0]), V.Dense([0, p.B, 0]), V.Dense([0, 0, p.C]));
            }
            case "hexagonal":
            {
                double a = p.A, c = p.C;
                return (
                    V.Dense([a, 0, 0]),
                    V.Dense([-a / 2, Math.Sqrt(3) / 2 * a, 0]),
                    V.Dense([0, 0, c]));
            }
            case "monoclinic":
            {
                double a = p.A, b = p.B, c = p.C, beta = p.Beta;
                return (
                    V.Dense([a, 0, 0]),
                    V.Dense([0, b, 0]),
                    V.Dense([c * Math.Cos(beta), 0, c * Math.Sin(beta)]));
            }
            case "triclinic":
            {
                double a = p.A, b = p.B, c = p.C;
                double alpha = p.Alpha, beta = p.Beta, gamma = p.Gamma;
                double cx = c * Math.Cos(beta);
                double cy = c * (Math.Cos(alpha) - Math.Cos(beta) * Math.Cos(gamma)) / Math.Sin(gamma);
                double cz = Math.Sqrt(c * c - cx * cx - cy * cy);
                return (
                    V.Dense([a, 0, 0]),
                    V.Dense([b * Math.Cos(gamma), b * Math.Sin(gamma), 0]),
                    V.Dense([cx, cy, cz]));
            }
            case "trigonal":
            {
                double a = p.A, c = p.C;
                return (
                    V.Dense([0.5 * a, -Math.Sqrt(3) / 2.0 * a, 0]),
                    V.Dense([0.5 * a,  Math.Sqrt(3) / 2.0 * a, 0]),
                    V.Dense([0, 0, c]));
            }
            default:
                throw new ArgumentException($"Unsupported lattice type: {p.Type}");
        }
    }

    // Convenience: assemble the 3×3 lattice matrix from column vectors.
    internal static Matrix<double> AsMatrix(LatticeParameters p)
    {
        var (a1, a2, a3) = Compute(p);
        var m = Matrix<double>.Build.Dense(3, 3);
        m.SetColumn(0, a1);
        m.SetColumn(1, a2);
        m.SetColumn(2, a3);
        return m;
    }

    // Reciprocal lattice matrix: inv(L)^T
    internal static Matrix<double> ReciprocalMatrix(Matrix<double> lattice) =>
        lattice.Inverse().Transpose();
}

internal sealed record LatticeParameters(
    string Type,
    double A = 0,
    double B = 0,
    double C = 0,
    double Alpha = 0,
    double Beta = 0,
    double Gamma = 0);
