namespace Tessa.Solver;

// Mirrors tessa/solver/models.py::Cell.
// Mutable: the solver writes to Lamellae after computing placement.
public sealed class Cell
{
    public int Cid { get; set; }
    public IReadOnlyList<double> Generator { get; set; }
    public double Radius { get; set; }
    public double A { get; set; }
    public double B { get; set; }
    public double VolumeFraction { get; set; }
    public IReadOnlyList<double> TwinningNormal { get; set; }
    public double TwinningPropensity { get; set; }
    public IReadOnlyList<double> VolumeFunction { get; set; }
    public IReadOnlyDictionary<string, double> TwinningStrain { get; set; }
    public double Volume { get; set; }
    public bool IsInner { get; set; }
    public double TwinningThreshold { get; set; }
    public double MinDistanceAmongLamellae { get; set; }
    public double MinDistanceFromEndpoints { get; set; }
    public double MinLamellaWidth { get; set; }
    public double MaxLamellaWidth { get; set; }
    public IReadOnlyList<double> GrowthRates { get; set; } = [];
    public IReadOnlyList<double> Orientation { get; set; } = [];
    public IReadOnlyList<double> LamellaOrientation { get; set; } = [];
    public List<Lamella> Lamellae { get; set; } = [];

    // LamellaOptions.SecondFamilyProbability: the grain's second twin family, or null.
    public SecondTwinFamily? SecondFamily { get; set; }

    // LamellaOptions.Nucleation: the cumulative distribution of nucleation sites over equal
    // bins of [A, B] (last entry 1), or null for uniform positions.
    public IReadOnlyList<double>? NucleationCdf { get; set; }

    // A position t in [A, B] drawn from NucleationCdf with one uniform number.
    public double SampleNucleationSite(double u)
    {
        var cdf = NucleationCdf!;
        int lo = 0, hi = cdf.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (cdf[mid] > u) hi = mid;
            else lo = mid + 1;
        }
        double below = lo == 0 ? 0 : cdf[lo - 1];
        double width = cdf[lo] - below;
        double fraction = width > 0 ? (u - below) / width : 0.5;
        return A + (lo + fraction) * (B - A) / cdf.Count;
    }

    public Cell(
        int cid,
        IReadOnlyList<double> generator,
        double radius,
        double a,
        double b,
        double volumeFraction,
        IReadOnlyList<double> twinningNormal,
        double twinningPropensity,
        IReadOnlyList<double> volumeFunction,
        IReadOnlyDictionary<string, double>? twinningStrain = null,
        double volume = 0.0)
    {
        Cid = cid;
        Generator = generator;
        Radius = radius;
        A = a;
        B = b;
        VolumeFraction = volumeFraction;
        TwinningNormal = twinningNormal;
        TwinningPropensity = twinningPropensity;
        VolumeFunction = volumeFunction;
        TwinningStrain = twinningStrain ?? new Dictionary<string, double>();
        // Mirror __post_init__: if volume is 0 and there is a VolumeFunction, use its last value.
        Volume = volume == 0.0 && volumeFunction.Count > 0 ? volumeFunction[^1] : volume;
    }

    public int NumberOfLamellae() => Lamellae.Count;

    // The volume of the slab centre ± halfWidth as the solver measures it (the interpolated
    // volume function).
    public double SlabVolume(double centre, double halfWidth) =>
        DeterministicHelpers.FeretLinearInterpolation(this, centre + halfWidth) -
        DeterministicHelpers.FeretLinearInterpolation(this, centre - halfWidth);
}
