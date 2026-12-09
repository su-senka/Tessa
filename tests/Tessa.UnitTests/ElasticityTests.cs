using System.Numerics;
using Tessa.Elasticity;
using Xunit;

namespace Tessa.UnitTests;

public sealed class ElasticityTests
{
    [Fact]
    public void FftMatchesTheDirectTransform()
    {
        const int n = 4;
        var rng = new Random(3);
        var data = Enumerable.Range(0, n * n * n).Select(_ => new Complex(rng.NextDouble(), rng.NextDouble())).ToArray();
        var fast = data.ToArray();
        var fft = new Fft3(n);
        fft.Forward(fast);
        for (int qi = 0; qi < n; qi++)
        for (int qj = 0; qj < n; qj++)
        for (int qk = 0; qk < n; qk++)
        {
            Complex sum = 0;
            for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            for (int k = 0; k < n; k++)
                sum += data[(i * n + j) * n + k] * Complex.FromPolarCoordinates(1, -2 * Math.PI * (qi * i + qj * j + qk * k) / n);
            Assert.True((sum - fast[(qi * n + qj) * n + qk]).Magnitude < 1e-12);
        }
        fft.Inverse(fast);
        for (int v = 0; v < data.Length; v++) Assert.True((fast[v] - data[v]).Magnitude < 1e-13);
    }

    // Rotating a cubic crystal by a symmetry of the cube leaves its stiffness unchanged; the
    // identity gives C11, C12, C44 (Mandel: 2·C44 on the shear diagonal).
    [Fact]
    public void CubicStiffnessRespectsTheCubeSymmetry()
    {
        var identity = new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        var c = Stiffness.Cubic(162, 129, 34, identity);
        Assert.Equal(162, c[0], 12);
        Assert.Equal(129, c[1], 12);
        Assert.Equal(68, c[6 * 3 + 3], 12);
        var quarterTurn = new double[,] { { 0, 1, 0 }, { -1, 0, 0 }, { 0, 0, 1 } };
        var rotated = Stiffness.Cubic(162, 129, 34, quarterTurn);
        for (int a = 0; a < 36; a++) Assert.Equal(c[a], rotated[a], 10);
        var general = Stiffness.Cubic(162, 129, 34, Stiffness.Orientation(0.3, 1.1, 2.0));
        for (int a = 0; a < 6; a++)
            for (int b = 0; b < 6; b++) Assert.Equal(general[6 * a + b], general[6 * b + a], 10);
        Assert.NotEqual(c[0], general[0], 3);
    }

    private static int[] Slab(int n, Func<int, bool> inSlab) =>
        Enumerable.Range(0, n * n * n).Select(v => inSlab(v / n % n) ? 1 : 0).ToArray(); // by the j index (y)

    // An isotropic laminate (layers normal to y) with eigenstrain ε*_xx = a in a fraction f
    // of the cell and zero mean stress: in-plane strain continuity gives the exact mean energy
    // ½ E/(1 − ν²) f (1 − f) a².
    [Fact]
    public void LaminateMatchesTheExactSolution()
    {
        const int n = 16;
        double bulk = 100, shear = 40, a = 0.01;
        var c = Stiffness.Isotropic(bulk, shear);
        var phases = new[]
        {
            new SpectralSolver.Phase(c, new double[6]),
            new SpectralSolver.Phase(c, Mandel.FromTensor(a, 0, 0, 0, 0, 0)),
        };
        var phase = Slab(n, j => j < 4); // f = 1/4
        var result = SpectralSolver.Solve(n, phase, phases);
        Assert.True(result.Converged);
        double young = 9 * bulk * shear / (3 * bulk + shear), poisson = (3 * bulk - 2 * shear) / (2 * (3 * bulk + shear));
        double exact = 0.5 * young / (1 - poisson * poisson) * 0.25 * 0.75 * a * a;
        Assert.Equal(exact, result.Mean(_ => true), exact * 1e-6);
    }

    // A twin lamella's eigenstrain sym(b ⊗ n) is compatible across its plane: a lamella through
    // a single crystal (here cubic, layers normal to y) stores no energy, a pure dilatation does.
    [Fact]
    public void CompatibleLamellaStoresNoEnergy()
    {
        const int n = 16;
        var c = Stiffness.Cubic(162, 129, 34, Stiffness.Orientation(0.4, 0.7, 1.3));
        double s = 0.3;
        // b = s·x + s²/2·y, n = y: sym(b ⊗ n) has xy = s/2, yy = s²/2.
        var compatible = Mandel.FromTensor(0, s * s / 2, 0, 0, 0, s / 2);
        var phase = Slab(n, j => j is >= 3 and < 9);
        var free = SpectralSolver.Solve(n, phase, [new(c, new double[6]), new(c, compatible)]);
        Assert.True(free.Converged);
        Assert.True(free.Mean(_ => true) < 1e-12, $"{free.Mean(_ => true)}");

        var incompatible = Mandel.FromTensor(0.01, 0.01, 0.01, 0, 0, 0);
        var stressed = SpectralSolver.Solve(n, phase, [new(c, new double[6]), new(c, incompatible)]);
        Assert.True(stressed.Mean(_ => true) > 1e-4);
    }

    // A spherical inclusion with a dilatational eigenstrain θI in an isotropic matrix of the same
    // stiffness stores W = 2μ (1 + ν)/(1 − ν) θ² V_I in an infinite matrix (Eshelby). In the
    // periodic cell with zero mean stress the images and the voxelised sphere change it by a
    // few per cent.
    [Fact]
    public void SphericalInclusionApproachesEshelby()
    {
        const int n = 32;
        double bulk = 100, shear = 40, theta = 0.001;
        var c = Stiffness.Isotropic(bulk, shear);
        double radius = 0.2;
        var phase = new int[n * n * n];
        int inside = 0;
        for (int i = 0; i < n; i++)
        for (int j = 0; j < n; j++)
        for (int k = 0; k < n; k++)
        {
            double x = (i + 0.5) / n - 0.5, y = (j + 0.5) / n - 0.5, z = (k + 0.5) / n - 0.5;
            if (x * x + y * y + z * z < radius * radius) { phase[(i * n + j) * n + k] = 1; inside++; }
        }
        var result = SpectralSolver.Solve(n, phase, [new(c, new double[6]), new(c, Mandel.FromTensor(theta, theta, theta, 0, 0, 0))]);
        double nu = (3 * bulk - 2 * shear) / (2 * (3 * bulk + shear));
        double fraction = (double)inside / phase.Length;
        double infinite = 2 * shear * (1 + nu) / (1 - nu) * theta * theta * fraction;
        Assert.Equal(1, result.Mean(_ => true) / infinite, 0.1);
    }
}
