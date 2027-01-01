namespace Tessa.Config;

// Opt-in corrections and variants of the simulation model. The defaults reproduce the
// reference behaviour of Tessa exactly (pinned by the regression snapshots); every
// non-default choice is recorded in the run manifest (run.json).
//
// Config: an optional "model" object, e.g.
//   "model": { "exact_cell_volume": false, "canonical_normal_sign": true }
public sealed record ModelOptions
{
    public static ModelOptions Default { get; } = new();

    // S1. By default all 101 volume-function samples are used and the cell volume is the exact
    // voro++ volume. Off reproduces the original code, which read 100 of the 101 samples,
    // treated them as spanning the whole Feret interval (lamella volumes about 1 % small) and
    // took the sample at 99 % of the interval as the cell volume.
    public bool ExactCellVolume { get; init; } = true;

    // Which grains give V_min and V_max of the Hall–Petch twinning threshold. Inner (default):
    // the inner grains, the ones that may twin, as in the paper (V_min = 0.0005 there). All:
    // every grain of the window, as the original code did, so V_min comes from a grain cut by
    // the window boundary.
    public ThresholdCells ThresholdCells { get; init; } = ThresholdCells.Inner;

    // S2. By default Feret intervals, volumes and volume functions are rounded to 6
    // significant digits, as the former Feret tool's text files were. When set, the
    // full-precision voro++ values are used.
    public bool FullPrecisionGeometry { get; init; }

    // S4. By default the sign of a grain's twinning-plane normal depends on the order of
    // the B2 symmetry operations used to enumerate the variants (K1 and −K1 describe the same
    // plane). The sign mirrors the grain's Feret interval and so changes its volume-function
    // sampling. When set, the normal is flipped so its first non-zero component is positive.
    public bool CanonicalNormalSign { get; init; }

    // Order of the B2 symmetry operations that enumerate the twin variants, and so the sign
    // of each grain's twinning normal (see CanonicalNormalSign). Tessa lists them in the CIF
    // order; Lamella22 uses the order of the Python `crystals` package, as the original code
    // did, and reproduces its normals, Feret intervals and volume functions. With
    // CanonicalNormalSign set, the order no longer matters for the normals.
    public TwinVariantOrder TwinVariantOrder { get; init; } = TwinVariantOrder.Tessa;

    // D1–D3. Lamella placement rules of the deterministic solver.
    public PlacementRules PlacementRules { get; init; } = PlacementRules.Tessa;

    // How lamella placement draws its random numbers. The reference draws every grain's
    // numbers from one stream, grain after grain, which forces the grains to be placed one
    // at a time. PerGrain gives each grain its own stream (the seed's generator jumped
    // 2^128 draws per grain index), so grains are placed in parallel and the result depends
    // only on the seed, not on the thread count. A seed therefore gives a different (equally
    // valid) realisation than with Shared.
    public RandomStreams RandomStreams { get; init; } = RandomStreams.Shared;

    // Neper export. The original code skips segments narrower than 0.001 in lam_wid but keeps
    // their orientation in cell<i> (and a trailing ':' when the last segment is skipped);
    // Neper 4.10 crashes on such grains. When set, a skipped segment is dropped from both
    // files. Only the Neper input files change, not the simulation results.
    public bool ConsistentNeperExport { get; init; }

    // Neper export. The original code ran the lamellar Neper pass with "-regularization 1",
    // which removes small edges by merging vertices. That distorts or removes thin lamellar
    // cells, so the lamella volume fraction of 2scale.tess differs from the one placed. Set it
    // to reproduce older runs (a run.json without a neper_regularization entry used it).
    // Only 2scale.tess changes, not the simulation results.
    public bool NeperRegularization { get; init; }

    // Min-TSED search. After the solver has placed every grain's lamellae independently,
    // simulated annealing re-places single grains' lamellae (with the solver's own per-grain
    // model) to lower the eigenstrain mismatch on the grain boundaries, a geometric proxy for
    // the stored elastic energy (see docs/03-model-options.md). The value is the number of
    // sweeps: moves per twinning grain. 0 (default) leaves the lamellae as placed.
    public int MismatchSearchSweeps { get; init; }

    // The energy the min-TSED search lowers. 0 (default): the mean square of the eigenstrain
    // jump, Σ_F ∫|J|² dA. ℓ > 0 (in cube lengths): Σ_F (uniform_F + fluctuation_F · h_F / ℓ),
    // the uniform part of each boundary's jump plus its fluctuation weighted by the thickness
    // h_F of the lamellae meeting there (MismatchEnergy). Fitted to the linear-elastic energy
    // (tessa plot tsed-lin): ℓ ≈ 0.039 (docs/03-model-options.md).
    public double MismatchFluctuationScale { get; init; }

    // How the min-TSED search treats grains cut by the cube's faces. The energy has no terms
    // on the faces, so with Free (default) the search can lower it by moving the lamellae of
    // cut grains outside the cube (each grain still keeps its twinned volume fraction).
    // Periodic pairs opposite faces as boundaries (as the linear-elastic check does); Frozen
    // leaves cut grains as placed; KeepInCube lets a cut grain move only if its twinned
    // volume inside the cube stays within MismatchSearch.InCubeTolerance of its volume there.
    public MismatchCubeFaces MismatchCubeFaces { get; init; } = MismatchCubeFaces.Free;

    // PROTOTYPE, for discussion: neighbour-aware lamellae (the paper's future work iii), two
    // candidate Gibbs-type models sampled after the solver (NeighbourCoupling): Positions
    // favours lamellae of neighbouring grains meeting on their shared face; Variants lets a
    // grain twin on any of its best variants above its threshold and favours variants
    // compatible with the neighbours'. None (default): the paper's independent model.
    public NeighbourCouplingKind NeighbourCoupling { get; init; } = NeighbourCouplingKind.None;

    // How lamella widths scale with grain size: min/max_lamella_width are fractions of the
    // grain's Feret length L, times (L / L_med)^(α − 1) with L_med the median Feret length of the
    // inner grains. α = 1 (default): widths ∝ L, the paper's model; α = 0.5: widths ∝ √L
    // (Kittel-type balance of elastic and twin-wall energy), so larger grains get relatively
    // thinner lamellae and a median grain keeps its widths.
    public double LamellaWidthExponent { get; init; } = 1;

    // Variants of the per-grain lamella model (spacing, count law, bands, terminations, …):
    // the "lamellae" group, LamellaOptions. The defaults are the paper's model.
    public LamellaOptions Lamellae { get; init; } = LamellaOptions.Default;

    // θ of the coupled model (> 0: favour meeting / compatibility; 0: no coupling).
    public double NeighbourCouplingStrength { get; init; }

    // Metropolis sweeps of the coupled model: moves per grain with a choice.
    public int NeighbourCouplingSweeps { get; init; } = 20;

    // True when the options give the reference simulation results (results.json); the
    // Neper export options don't affect them, nor does the fluctuation scale without a search
    // (with one, MismatchSearchSweeps > 0 already makes the model differ).
    public bool IsReferenceModel =>
        this with
        {
            ConsistentNeperExport = false, NeperRegularization = false, MismatchFluctuationScale = 0,
            MismatchCubeFaces = MismatchCubeFaces.Free,
            Lamellae = Lamellae.IsReference ? LamellaOptions.Default : Lamellae,
            NeighbourCouplingStrength = NeighbourCoupling == NeighbourCouplingKind.None ? 0 : NeighbourCouplingStrength,
            NeighbourCouplingSweeps = NeighbourCoupling == NeighbourCouplingKind.None ? Default.NeighbourCouplingSweeps : NeighbourCouplingSweeps,
        } == Default;
}

public enum NeighbourCouplingKind
{
    None,
    Positions,
    Variants,
    // Variants may change, and S rewards lamellae meeting on a shared face beyond what their
    // coverage gives by chance, weighted down with the grains' disorientation.
    Continuation,
}

public enum MismatchCubeFaces
{
    // No terms on the cube's faces (the reference search).
    Free,

    // Opposite faces paired: a periodic cell.
    Periodic,

    // Grains cut by the cube are not moved.
    Frozen,

    // Cut grains keep their twinned volume inside the cube.
    KeepInCube,
}

public enum RandomStreams
{
    // Reference: one stream shared by all grains, drawn grain after grain.
    Shared,

    // One independent stream per grain; placement runs in parallel.
    PerGrain,
}

public enum TwinVariantOrder
{
    // Reference: the symmetry operations in the order of the CIF file.
    Tessa,

    // The original Lamella-2.2 code: the order of the `crystals` package.
    Lamella22,
}

public enum ThresholdCells
{
    // V_min and V_max over the inner grains (the reference).
    Inner,

    // V_min and V_max over every grain of the window (the original Lamella-2.2 code).
    All,
}

public enum PlacementRules
{
    // Reference behaviour: max-width bound (p0 − a − ξ)/θ₀ and (b − ξ − p_last)/θ_last, the
    // reachable-volume check on the half-widths θ_j·w,
    // 100 × max_lamellae_per_cell placement attempts with 100 000 point draws each, and the
    // best single-lamella fallback is kept even outside the tolerance.
    Tessa,

    // The original Lamella-2.2 code: max-width bound p0 − a − ξ and b − ξ − p_last, the
    // reachable-volume check on w alone (not θ_j·w),
    // 10 000 attempts with 10 000 point draws each, and no lamellae unless the
    // single-lamella fallback meets the tolerance.
    Lamella22,
}
