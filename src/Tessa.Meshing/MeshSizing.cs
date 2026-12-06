namespace Tessa.Meshing;

// Element sizes for meshing a nested tessellation. Every vertex of the geometry gets the
// size EdgeFactor × its shortest edge, clamped to [MinSize, MaxSize]; Gmsh interpolates the
// sizes along edges and into faces and volumes. Thin layers and short edges so get small
// elements locally, and the rest of the cube elements of about MaxSize. Lengths are in units
// of the cube's edge.
public sealed record MeshSizing
{
    public double MaxSize { get; init; } = 0.1;
    public double EdgeFactor { get; init; } = 3;
    public double MinSize { get; init; } = 0.002;

    public double SizeAt(double shortestEdge) => Math.Clamp(EdgeFactor * shortestEdge, MinSize, MaxSize);

    public void Validate()
    {
        if (!(MaxSize > 0) || !(MinSize > 0) || !(EdgeFactor > 0))
            throw new ArgumentException("Mesh sizes must be positive.");
        if (MinSize > MaxSize)
            throw new ArgumentException($"The minimum mesh size ({MinSize}) exceeds the maximum ({MaxSize}).");
    }
}
