using Tessa.Voronoi;

namespace Tessa.Microstructure;

// Parameters of a Poisson–Gaussian Laguerre (PGL) tessellation (thesis, Section 1.2.2,
// Definition 42). The defaults are those of the tessellation used in Chapter 2
// (Section 2.2.1): λ0 = 100, µ0 = 5.1, σ0 = 1.3, ∆ = 0.5, radii fitted to precision 0.01.
public sealed record PglParameters
{
    // λ0: intensity of the homogeneous Poisson process of generators (expected number of
    // generators per unit volume). Q has volume (1 + 2∆)³ = 8, so λ0 = 100 gives ~800 cells.
    public double Intensity { get; init; } = 100;

    // µ0 and σ0 of the left-truncated Gaussian N0(µ0, σ0) whose cubes give the relative cell
    // volumes (Equation 1.8).
    public double Mu { get; init; } = 5.1;
    public double Sigma { get; init; } = 1.3;

    // The radii fit stops when every cell volume is within this relative error of its
    // prescribed volume.
    public double VolumeTolerance { get; init; } = 0.01;

    public int MaxIterations { get; init; } = 100;

    // Morphological texture (AffineStretch): grains elongated by Aspect along Axis by a
    // volume-preserving stretch of the PGL tessellation. 1 is the isotropic thesis model.
    public double Aspect { get; init; } = 1;
    public IReadOnlyList<double> Axis { get; init; } = [0, 0, 1];

    // ∆: the tessellation fills Q = [−∆, 1 + ∆]³. Fixed to the box the simulation builds
    // its Laguerre tessellation in, so the generated inputs reproduce these cells there.
    public static double DomainPadding => FeretGeometry.DefaultDomainPadding;

    public static double DomainVolume => Math.Pow(1 + 2 * DomainPadding, 3);

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!(Intensity > 0) || double.IsInfinity(Intensity)) errors.Add("intensity must be positive");
        if (!double.IsFinite(Mu)) errors.Add("mu must be a number");
        if (!(Sigma > 0) || double.IsInfinity(Sigma)) errors.Add("sigma must be positive");
        if (!(VolumeTolerance > 0 && VolumeTolerance < 1)) errors.Add("volume tolerance must be in (0, 1)");
        if (MaxIterations < 1) errors.Add("max iterations must be at least 1");
        if (!(Aspect > 0) || double.IsInfinity(Aspect)) errors.Add("aspect must be positive");
        if (Axis.Count != 3 || Axis.Any(v => !double.IsFinite(v)) || Axis.All(v => v == 0))
            errors.Add("axis must be three numbers, not all zero");
        return errors;
    }
}
