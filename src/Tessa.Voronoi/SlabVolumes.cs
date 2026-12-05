namespace Tessa.Voronoi;

// The part of a cell between two planes perpendicular to its direction u:
// Lower <= (p - g) . u <= Upper, with t = (p - g) . u measured like the Feret interval.
public readonly record struct Slab(double Lower, double Upper);

// Result of FeretGeometry.ComputeSlabVolumes: each cell's exact volume (clipped to the unit
// cube when requested) and, per cell, the exact volumes of its slabs in the order given.
public sealed record SlabVolumes(IReadOnlyList<double> CellVolumes, IReadOnlyList<IReadOnlyList<double>> Slabs);
