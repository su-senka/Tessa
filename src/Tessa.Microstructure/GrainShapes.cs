using MathNet.Numerics.LinearAlgebra;
using Tessa.Voronoi;

namespace Tessa.Microstructure;

// Shape of a grain from its second-moment (inertia) tensor
//   M = ∫_C (x − x̄)(x − x̄)ᵀ dx,  eigenvalues λ₁ ≥ λ₂ ≥ λ₃:
//   Aspect      √(λ₁/λ₃), 1 for a ball or a cube
//   MajorAxis   eigenvector of λ₁ (unit)
//   Elongation  √(dᵀMd / (½ tr((I − d dᵀ) M))) for a direction d: 1 when the grain is as
//               long along d as across it on average; a stretch by a along d multiplies it by a^(3/2)
public sealed record GrainShape(int Cell, double Volume, double Aspect, double[] MajorAxis, double Elongation);

public sealed record GrainShapeSummary(int Grains, double MeanAspect, double MeanAbsCosMajorAxis, double MedianElongation, double[] Direction)
{
    // For directions uniform on the sphere E|cos| = 1/2.
    public const double IsotropicMeanAbsCos = 0.5;
}

public static class GrainShapes
{
    // Cells lying entirely inside the unit cube (the clipped cells of CellPolyhedra with no
    // face on a cube wall); Elongation along `direction`.
    public static List<GrainShape> Compute(GrainStructure grains, IReadOnlyList<double> direction)
    {
        var d = Unit(direction);
        var polyhedra = CellPolyhedra.Compute(grains.Generators, grains.Radii, PglParameters.DomainPadding);
        var shapes = new List<GrainShape>();
        for (int cell = 0; cell < polyhedra.Count; cell++)
        {
            if (polyhedra.IsEmpty(cell) || polyhedra.FacesOf(cell).Any(f => f.Neighbor < 0)) continue;
            var (volume, m) = Moments(polyhedra.VerticesOf(cell).ToArray(), polyhedra.FacesOf(cell).Select(f => f.Vertices));
            if (!(volume > 0)) continue;
            var evd = Matrix<double>.Build.DenseOfArray(m).Evd(Symmetricity.Symmetric);
            var values = evd.EigenValues.Select(v => v.Real).ToArray(); // ascending
            var major = evd.EigenVectors.Column(2).ToArray();
            double along = 0, trace = m[0, 0] + m[1, 1] + m[2, 2];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    along += d[i] * m[i, j] * d[j];
            shapes.Add(new GrainShape(cell, volume, Math.Sqrt(values[2] / values[0]), major,
                Math.Sqrt(along / ((trace - along) / 2))));
        }
        return shapes;
    }

    public static GrainShapeSummary Summarize(IReadOnlyList<GrainShape> shapes, IReadOnlyList<double> direction)
    {
        var d = Unit(direction);
        if (shapes.Count == 0) return new GrainShapeSummary(0, double.NaN, double.NaN, double.NaN, d);
        var elongation = shapes.Select(s => s.Elongation).Order().ToArray();
        double median = elongation.Length % 2 == 1
            ? elongation[elongation.Length / 2]
            : (elongation[elongation.Length / 2 - 1] + elongation[elongation.Length / 2]) / 2;
        return new GrainShapeSummary(shapes.Count, shapes.Average(s => s.Aspect),
            shapes.Average(s => Math.Abs(s.MajorAxis[0] * d[0] + s.MajorAxis[1] * d[1] + s.MajorAxis[2] * d[2])),
            median, d);
    }

    // Volume and central second moment of a convex polyhedron: tetrahedra from the vertex mean
    // c to fan triangles of each face; for a tetrahedron (0, a, b, c) of volume V,
    // ∫ x dx = V s / 4 and ∫ x xᵀ dx = V/20 (a aᵀ + b bᵀ + c cᵀ + s sᵀ) with s = a + b + c.
    internal static (double Volume, double[,] Moment) Moments(double[] xyz, IEnumerable<int[]> faces)
    {
        int nv = xyz.Length / 3;
        var c = new double[3];
        for (int v = 0; v < nv; v++)
            for (int k = 0; k < 3; k++) c[k] += xyz[3 * v + k] / nv;
        double volume = 0;
        var first = new double[3];
        var second = new double[3, 3];
        double[] P(int v) => [xyz[3 * v] - c[0], xyz[3 * v + 1] - c[1], xyz[3 * v + 2] - c[2]];
        foreach (var face in faces)
        {
            var a = P(face[0]);
            for (int t = 1; t + 1 < face.Length; t++)
            {
                var b = P(face[t]);
                var e = P(face[t + 1]);
                double det = a[0] * (b[1] * e[2] - b[2] * e[1]) - a[1] * (b[0] * e[2] - b[2] * e[0]) + a[2] * (b[0] * e[1] - b[1] * e[0]);
                double vol = det / 6;
                var s = new[] { a[0] + b[0] + e[0], a[1] + b[1] + e[1], a[2] + b[2] + e[2] };
                volume += vol;
                for (int i = 0; i < 3; i++)
                {
                    first[i] += vol * s[i] / 4;
                    for (int j = 0; j < 3; j++)
                        second[i, j] += vol / 20 * (a[i] * a[j] + b[i] * b[j] + e[i] * e[j] + s[i] * s[j]);
                }
            }
        }
        // Faces may be oriented either way consistently; normalise the sign.
        if (volume < 0)
        {
            volume = -volume;
            for (int i = 0; i < 3; i++)
            {
                first[i] = -first[i];
                for (int j = 0; j < 3; j++) second[i, j] = -second[i, j];
            }
        }
        var m = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                m[i, j] = second[i, j] - first[i] * first[j] / volume;
        return (volume, m);
    }

    private static double[] Unit(IReadOnlyList<double> v)
    {
        double n = Math.Sqrt(v.Sum(x => x * x));
        return v.Select(x => x / n).ToArray();
    }
}
