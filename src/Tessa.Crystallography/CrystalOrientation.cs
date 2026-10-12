using MathNet.Numerics.LinearAlgebra;

namespace Tessa.Crystallography;

// Mirrors crystal_native.eu2mat and euler_angles_from_matrix.
internal static class CrystalOrientation
{
    // Euler angles (Bunge convention) → 3×3 rotation matrix.
    // Mirrors eu2mat(eus).
    internal static Matrix<double> Eu2Mat(double phi1, double phi, double phi2)
    {
        double cp1 = Math.Cos(phi1), sp1 = Math.Sin(phi1);
        double cp  = Math.Cos(phi),  sp  = Math.Sin(phi);
        double cp2 = Math.Cos(phi2), sp2 = Math.Sin(phi2);

        return MatrixHelper.Mat3(new double[,]
        {
            { cp1 * cp2 - sp1 * sp2 * cp,  sp1 * cp2 + cp1 * sp2 * cp,  sp2 * sp },
            { -cp1 * sp2 - sp1 * cp2 * cp, -sp1 * sp2 + cp1 * cp2 * cp, cp2 * sp },
            { sp1 * sp,                    -cp1 * sp,                    cp        },
        });
    }

    // 3×3 rotation matrix → Euler angles (Bunge convention).
    // Mirrors euler_angles_from_matrix(Rl) for a single matrix.
    internal static (double phi1, double phi, double phi2) EulerAnglesFromMatrix(Matrix<double> r)
    {
        double phi = Math.Acos(r[2, 2]);
        double phi1, phi2;

        if (phi == 0.0)
        {
            phi1 = Math.Atan2(-r[1, 0], r[0, 0]);
            phi2 = 0.0;
        }
        else if (Math.Abs(phi - Math.PI) < 1e-12)
        {
            phi1 = Math.Atan2(r[1, 0], r[0, 0]);
            phi2 = 0.0;
        }
        else
        {
            phi1 = Math.Atan2(r[2, 0], -r[2, 1]);
            phi2 = Math.Atan2(r[0, 2],  r[1, 2]);
        }

        return (phi1, phi, phi2);
    }
}
