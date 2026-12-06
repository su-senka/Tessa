namespace Tessa.Crystallography;

// Inverse pole figure colouring for cubic crystals (point group m-3m, as B2 NiTi): the
// sample direction d is expressed in the crystal frame, h = g d (g the Bunge orientation
// matrix, passive), reduced to the standard triangle [001]–[101]–[111] by the 48 symmetry
// operations (absolute values, sorted), and coloured red at [001], green at [101] and blue
// at [111], mixing linearly in between (the usual EBSD colour key).
public static class IpfColoring
{
    // RGB in [0, 1] for an orientation (Bunge Euler angles, radians) and a sample direction.
    public static (double R, double G, double B) Cubic(IReadOnlyList<double> eulerBunge, IReadOnlyList<double> direction)
    {
        var g = CrystalOrientation.Eu2Mat(eulerBunge[0], eulerBunge[1], eulerBunge[2]);
        double norm = Math.Sqrt(direction[0] * direction[0] + direction[1] * direction[1] + direction[2] * direction[2]);
        var h = new double[3];
        for (int r = 0; r < 3; r++)
            h[r] = Math.Abs(g[r, 0] * direction[0] + g[r, 1] * direction[1] + g[r, 2] * direction[2]) / norm;
        return Reduced(h[0], h[1], h[2]);
    }

    // Colour of a crystal direction (any of its symmetric equivalents).
    public static (double R, double G, double B) Reduced(double x, double y, double z)
    {
        Span<double> s = [Math.Abs(x), Math.Abs(y), Math.Abs(z)];
        s.Sort();
        double a = s[0], b = s[1], c = s[2]; // a ≤ b ≤ c: [001] = (0, 0, 1), [101] = (0, 1, 1), [111] = (1, 1, 1)
        double red = c - b, green = b - a, blue = a;
        double max = Math.Max(red, Math.Max(green, blue));
        return max == 0 ? (0, 0, 0) : (red / max, green / max, blue / max);
    }
}
