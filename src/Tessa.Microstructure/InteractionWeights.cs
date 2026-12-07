using Tessa.Texture;
using Tessa.Voronoi;

namespace Tessa.Microstructure;

// The pair weights of Karafiátová et al. (2023), Section 5, for neighbouring cells i ~ j:
//   w0 (Unit)        1;
//   w1 (VolumeRatio) min(|C_i|₃ / |C_j|₃, |C_j|₃ / |C_i|₃);
//   w2 (SharedArea)  |C_i ∩ C_j|₂ / min(|C_i|₂, |C_j|₂): the shared face's area over the
//                    smaller surface area.
public enum InteractionWeighting { Unit, VolumeRatio, SharedArea }

public static class InteractionWeights
{
    // Tessa's reading of the paper for a specimen cut from a larger tessellation (the paper
    // doesn't say how cells at the specimen's boundary enter): every cell of the tessellation
    // clipped to the unit cube takes part, neighbours share a face inside the cube, and volumes
    // and surface areas are those of the clipped cells (surfaces include faces on the cube).
    public static IReadOnlyList<InteractionPair> Compute(CellPolyhedra cells, InteractionWeighting weighting)
    {
        int n = cells.Count;
        var volume = new double[n];
        var surface = new double[n];
        var shared = new List<(int I, int J, double Area)>();
        for (int i = 0; i < n; i++)
        {
            if (cells.IsEmpty(i)) continue;
            var xyz = cells.VerticesOf(i).ToArray();
            var faces = cells.FacesOf(i).ToList();
            volume[i] = GrainShapes.Moments(xyz, faces.Select(f => f.Vertices)).Volume;
            foreach (var (neighbor, vertices) in faces)
            {
                double area = Area(xyz, vertices);
                surface[i] += area;
                if (neighbor > i) shared.Add((i, neighbor, area));
            }
        }
        return shared.Select(p => new InteractionPair(p.I, p.J, weighting switch
        {
            InteractionWeighting.Unit => 1,
            InteractionWeighting.VolumeRatio => Math.Min(volume[p.I], volume[p.J]) / Math.Max(volume[p.I], volume[p.J]),
            _ => p.Area / Math.Min(surface[p.I], surface[p.J]),
        })).ToList();
    }

    // "w0", "w1", "w2" (the paper's names) or "unit", "volume", "area".
    public static InteractionWeighting Parse(string text) => text.Trim().ToLowerInvariant() switch
    {
        "w0" or "unit" => InteractionWeighting.Unit,
        "w1" or "volume" => InteractionWeighting.VolumeRatio,
        "w2" or "area" => InteractionWeighting.SharedArea,
        _ => throw new ArgumentException($"Unknown interaction weights '{text}' (w0, w1 or w2)."),
    };

    public static string Name(InteractionWeighting weighting) => weighting switch
    {
        InteractionWeighting.Unit => "w0",
        InteractionWeighting.VolumeRatio => "w1",
        _ => "w2",
    };

    // Newell's formula: half the length of Σ p_k × p_{k+1}.
    private static double Area(double[] xyz, int[] face)
    {
        double x = 0, y = 0, z = 0;
        for (int k = 0; k < face.Length; k++)
        {
            int a = 3 * face[k], b = 3 * face[(k + 1) % face.Length];
            x += xyz[a + 1] * xyz[b + 2] - xyz[a + 2] * xyz[b + 1];
            y += xyz[a + 2] * xyz[b] - xyz[a] * xyz[b + 2];
            z += xyz[a] * xyz[b + 1] - xyz[a + 1] * xyz[b];
        }
        return 0.5 * Math.Sqrt(x * x + y * y + z * z);
    }
}
