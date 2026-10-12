using MathNet.Numerics.LinearAlgebra;

namespace Tessa.Crystallography;

// Mirrors crystal_native.flipvector and vector2miller.
internal static class VectorMiller
{
    // Mirrors flipvector(v, Tol=1e-9).
    // Returns (flipped_vector, sign_factor).
    internal static (Vector<double> vm, double c) FlipVector(Vector<double> v, double tol = 1e-9)
    {
        var vm = v.Map(x => Math.Round(x / tol) * tol);
        double c = 1.0;
        int negCount = vm.Count(x => x < 0);
        int nonZeroCount = vm.Count(x => x != 0);
        if (negCount == nonZeroCount)
        {
            vm = -1 * vm;
            c = -1.0;
        }
        return (vm, c);
    }

    // Mirrors vector2miller(v, MIN=True, Tol=1e-9, tol=1e5, decimals=3).
    // Converts a real-space vector to Miller index notation.
    internal static Vector<double> Vector2Miller(Vector<double> v, bool min = true,
        double tol = 1e-9, double tolScale = 1e5, int decimals = 3)
    {
        var vm = v.Map(x => Math.Round(x / tol) * tol);

        // Normalise so smallest absolute nonzero entry = 1 if all abs values <= 1
        if (vm.All(x => Math.Abs(x) <= 1 + tol))
        {
            double minNonZero = vm.Where(x => Math.Abs(x) > 1.0 / tolScale)
                                   .Select(Math.Abs)
                                   .DefaultIfEmpty(1.0)
                                   .Min();
            vm = vm.Map(x => Math.Round(x / minNonZero * tolScale) / tolScale);
            double minAbsNonZero = vm.Where(x => Math.Abs(x) > tol)
                                      .Select(Math.Abs)
                                      .DefaultIfEmpty(1.0)
                                      .Min();
            vm = vm / minAbsNonZero;
        }

        if (!AllInteger(vm))
        {
            double pivot = min
                ? vm.Where(x => Math.Abs(x) > 1.0 / tolScale).Select(Math.Abs).Min()
                : vm.Where(x => Math.Abs(x) > 1.0 / tolScale).Select(Math.Abs).Max();
            vm = vm.Map(x => Math.Round(x / pivot * tolScale) / tolScale);
            double minAbsNonZero = vm.Where(x => Math.Abs(x) > tol)
                                      .Select(Math.Abs)
                                      .DefaultIfEmpty(1.0)
                                      .Min();
            vm = vm / minAbsNonZero;
        }
        else
        {
            var ints = vm.Select(x => (int)Math.Round(x)).ToArray();
            int gcd = Gcd(Gcd(Math.Abs(ints[0]), Math.Abs(ints[1])), Math.Abs(ints[2]));
            if (gcd > 0)
                vm = vm / gcd;
        }

        return vm.Map(x => Math.Round(x, decimals));
    }

    private static bool AllInteger(Vector<double> v, double tol = 1e-7) =>
        v.All(x => Math.Abs(x - Math.Round(x)) < tol);

    private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);
}
