namespace Tessa.Config;

// Opt-in variants of the per-grain lamella model (config: "model": { "lamellae": { … } }),
// one per open physical question (docs/03-model-options.md, "Lamella model options"). The
// defaults are the paper's model: every option at its default leaves the output unchanged.
public sealed record LamellaOptions
{
    public static LamellaOptions Default { get; } = new();

    // How the centres of a grain's parallel lamellae are spaced along its twinning normal.
    // Rsa (reference): random sequential adsorption, uniform with a hard core. Regular: m
    // equal slots with a Gaussian jitter. Clustered: packets (a Neyman–Scott-type process),
    // the lamellae of a packet normally distributed around its centre. All keep the hard core.
    public LamellaSpacing Spacing { get; init; } = LamellaSpacing.Rsa;

    // Regular spacing: standard deviation of each centre's jitter, as a fraction of the slot
    // width (the usable interval / m).
    public double SpacingJitter { get; init; } = 0.1;

    // Clustered spacing: packets per grain, and the standard deviation of the centres in a
    // packet as a fraction of the grain's Feret length.
    public int ClusterCount { get; init; } = 1;
    public double ClusterSpread { get; init; } = 0.1;

    // How many lamellae a twinned grain gets. Reference: m = 1 + a Poisson count truncated at
    // max_lamellae_per_cell − 1 whose mean depends only on the grain's target volume fraction,
    // not on its size. SizePower: m = 1 + a Poisson count with mean CountMean · (L / L_med)^a − 1,
    // truncated the same way, with L the grain's Feret length along its twinning normal and
    // L_med the median over the inner grains: larger grains get more lamellae (a > 0), and
    // since the common width is solved for the target fraction, thinner ones.
    public LamellaCountLaw CountLaw { get; init; } = LamellaCountLaw.Reference;
    public double CountMean { get; init; } = 2;
    public double CountSizeExponent { get; init; } = 1;

    // Bands: each placed lamella becomes a band of BandCount thin parallel twins of equal
    // thickness, separated by matrix gaps of BandGapRatio × the twin thickness, with the same
    // twinned volume. 1 (reference): single lamellae.
    public int BandCount { get; init; } = 1;
    public double BandGapRatio { get; init; } = 1;

    // Terminations: each lamella ends inside its grain with probability TerminationShare. It
    // keeps the part of its slab on one side of a cutting plane perpendicular to the lamella
    // plane, in a random direction within it, at a fraction λ ~ U(TerminationMinLength,
    // TerminationMaxLength) of the lamella's extent in that direction, so every piece stays
    // convex (slab ∩ half-space). Widen (default) widens all lamellae of the grain by one
    // factor until they hold the twinned volume they had before the cut; None leaves them.
    public double TerminationShare { get; init; }
    public double TerminationMinLength { get; init; } = 0.2;
    public double TerminationMaxLength { get; init; } = 0.8;
    public TerminationCompensation TerminationCompensation { get; init; } = TerminationCompensation.Widen;

    // Where lamellae nucleate, which sets where along the twinning normal their centres are
    // drawn. Uniform (reference): anywhere in the usable interval. Boundary: with density ∝ the
    // grain-boundary area at each position t (the area of the grain's faces in a thin slab at
    // t), as for twins nucleated at grain boundaries. TripleJunction: ∝ the length of the
    // grain's edges (triple lines) at t. Rsa draws every candidate centre this way, Clustered
    // the packet centres.
    public LamellaNucleation Nucleation { get; init; } = LamellaNucleation.Uniform;

    // A second twin family: with probability SecondFamilyProbability a twinned grain also gets
    // lamellae of its second-best variant (variant rank 1), in its matrix between the first
    // family's lamellae, holding the share SecondFamilyShare of the grain's twinned volume
    // (the first family shrinks to keep the total).
    public double SecondFamilyProbability { get; init; }
    public double SecondFamilyShare { get; init; } = 0.3;

    // Continuation: lamellae that continue across grain boundaries. Each boundary between two
    // twinned grains with a cubic disorientation below ContinuationMaxDisorientation (degrees)
    // is, with probability ContinuationProbability, crossed by a lamella: the neighbour's
    // nearest lamella moves to continue one of the grain's (its widths rescaled to keep the
    // twinned volume, the hard core kept).
    public double ContinuationProbability { get; init; }
    public double ContinuationMaxDisorientation { get; init; } = 50;

    // Lamellae that aren't slabs through the grain, which the layered Neper export can't describe.
    public bool HasPieces => TerminationShare > 0 || SecondFamilyProbability > 0;

    // The options with the parameters of behaviours that are switched off set to their
    // defaults, so two option sets that place lamellae the same way compare equal.
    public LamellaOptions Effective => this with
    {
        SpacingJitter = Spacing == LamellaSpacing.Regular ? SpacingJitter : Default.SpacingJitter,
        ClusterCount = Spacing == LamellaSpacing.Clustered ? ClusterCount : Default.ClusterCount,
        ClusterSpread = Spacing == LamellaSpacing.Clustered ? ClusterSpread : Default.ClusterSpread,
        CountMean = CountLaw == LamellaCountLaw.SizePower ? CountMean : Default.CountMean,
        CountSizeExponent = CountLaw == LamellaCountLaw.SizePower ? CountSizeExponent : Default.CountSizeExponent,
        BandGapRatio = BandCount > 1 ? BandGapRatio : Default.BandGapRatio,
        TerminationMinLength = TerminationShare > 0 ? TerminationMinLength : Default.TerminationMinLength,
        TerminationMaxLength = TerminationShare > 0 ? TerminationMaxLength : Default.TerminationMaxLength,
        TerminationCompensation = TerminationShare > 0 ? TerminationCompensation : Default.TerminationCompensation,
        SecondFamilyShare = SecondFamilyProbability > 0 ? SecondFamilyShare : Default.SecondFamilyShare,
        ContinuationMaxDisorientation = ContinuationProbability > 0 ? ContinuationMaxDisorientation : Default.ContinuationMaxDisorientation,
    };

    public bool IsReference => Effective == Default;
}

public enum LamellaSpacing
{
    // Reference: random sequential adsorption (uniform centres with a hard core).
    Rsa,

    // Near-equal spacing: equal slots with a Gaussian jitter.
    Regular,

    // Packets of lamellae around random packet centres.
    Clustered,
}

public enum LamellaCountLaw
{
    // Reference: the count depends on the target volume fraction only.
    Reference,

    // Mean count ∝ (Feret length)^a.
    SizePower,
}

public enum TerminationCompensation
{
    // Widen the grain's lamellae by a common factor to keep its twinned volume.
    Widen,

    // Keep the widths; the grain loses the cut-off volume.
    None,
}

public enum LamellaNucleation
{
    Uniform,
    Boundary,
    TripleJunction,
}
