using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tessa.Infra;
using Tessa.Texture;

namespace Tessa.Microstructure;

// Where the simulation inputs go (the config's tessellation_path, inner_cells_path,
// neighbor_matrix_path and orientation_sample_path).
public sealed record InputPaths(string Tessellation, string InnerCells, string NeighborMatrix, string Orientations)
{
    public static InputPaths In(string directory) => new(
        Path.Combine(directory, "tessellation"),
        Path.Combine(directory, "inner_cells"),
        Path.Combine(directory, "M"),
        Path.Combine(directory, "orientations"));

    // Generation record, written next to the tessellation.
    public string Manifest => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Tessellation))!, "microstructure.json");
}

// Orientation sampling for the generated grains (thesis, Section 1.2.3), done by the port
// of osamp.py: preferential unimodal texture components and optionally the moving average
// over the neighbour matrix M. SizeCorrelation ρ ≠ 0 reassigns the sample among the grains
// so that orientation and grain size are correlated (SizeOrientationCoupling, with the first
// texture component's u and v).
public sealed record OrientationSettings(IReadOnlyList<TextureComponent> Components, bool MovingAverage, uint Seed,
    double SizeCorrelation = 0);

public static class InputFiles
{
    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        // Files for people to read: keep "+" in versions and non-ASCII text unescaped.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // Writes the tessellation, inner cells, neighbour matrix, orientations and the generation
    // record. Numbers are written round-trip exact, so the simulation rebuilds these cells.
    public static void Write(
        GrainStructure grains, PglParameters parameters, int seed, OrientationSettings orientations, InputPaths paths)
    {
        var tessellation = new StringBuilder();
        for (int i = 0; i < grains.Count; i++)
        {
            var p = grains.Generators[i];
            tessellation.Append(i + 1).Append(' ')
                .Append(PythonFloat.Repr(p[0])).Append(' ')
                .Append(PythonFloat.Repr(p[1])).Append(' ')
                .Append(PythonFloat.Repr(p[2])).Append(' ')
                .Append(PythonFloat.Repr(grains.Radii[i])).Append('\n');
        }
        Filesystem.WriteText(paths.Tessellation, tessellation.ToString());

        Filesystem.WriteText(paths.InnerCells, string.Concat(grains.InnerCells.Select(i => $"{i + 1}\n")));

        var m = grains.NeighborMatrix();
        Filesystem.WriteText(paths.NeighborMatrix, FormatMatrix(m));

        var sample = OrientationSampling.Run(new SamplingRequest
        {
            Components = orientations.Components,
            Neighbors = m,
            MovingAverage = orientations.MovingAverage,
            Seed = orientations.Seed,
        });
        double? spearman = null;
        if (orientations.SizeCorrelation != 0)
        {
            if (orientations.MovingAverage)
                throw new ArgumentException("a size correlation can't be combined with the moving average");
            var component = CouplingComponent(orientations);
            sample = SizeOrientationCoupling.Couple(sample, grains.PrescribedVolumes, component,
                orientations.SizeCorrelation, unchecked((int)orientations.Seed) ^ 0x5A17);
            var inner = grains.InnerCells;
            spearman = SizeOrientationCoupling.Spearman(
                inner.Select(i => grains.Cells.Volumes[i]).ToList(),
                inner.Select(i => SizeOrientationCoupling.Alignment(sample[i], component)).ToList());
        }
        Filesystem.WriteText(paths.Orientations, OrientationSampling.Format(sample));

        var manifest = Manifest(grains, parameters, seed, orientations, paths);
        AddMorphology(manifest, grains, parameters, orientations, spearman);
        Filesystem.WriteText(paths.Manifest, JsonSerializer.Serialize(manifest, Indented) + "\n");
    }

    private static TextureComponent CouplingComponent(OrientationSettings orientations) =>
        orientations.Components.Count > 0 ? orientations.Components[0] : new TextureComponent(0, [0, 0, 1], [1, 1, 1]);

    // Grain shapes (always, as a baseline), the stretch and the size–orientation coupling.
    private static void AddMorphology(JsonObject manifest, GrainStructure grains, PglParameters parameters,
        OrientationSettings orientations, double? spearman)
    {
        var axis = grains.Stretch?.Axis ?? [.. parameters.Axis];
        var shape = GrainShapes.Summarize(GrainShapes.Compute(grains, axis), axis);
        manifest["grain_shape"] = new JsonObject
        {
            ["grains_inside_unit_cube"] = shape.Grains,
            ["mean_aspect"] = shape.MeanAspect,
            ["direction"] = new JsonArray(shape.Direction.Select(v => (JsonNode)v).ToArray()),
            ["mean_abs_cos_major_axis"] = shape.MeanAbsCosMajorAxis,
            ["median_elongation"] = shape.MedianElongation,
        };
        if (grains.Stretch is { } stretch)
        {
            var p = (JsonObject)manifest["parameters"]!;
            p["aspect"] = stretch.Aspect;
            p["axis"] = new JsonArray(stretch.Axis.Select(v => (JsonNode)v).ToArray());
            p["stretch_max_relative_volume_error"] = grains.StretchVolumeError;
        }
        if (spearman is { } rs)
        {
            var o = (JsonObject)manifest["orientations"]!;
            o["size_correlation"] = orientations.SizeCorrelation;
            o["size_alignment_spearman_inner"] = rs;
        }
    }

    private static string FormatMatrix(int[,] m)
    {
        int n = m.GetLength(0);
        var sb = new StringBuilder(2 * n * n);
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++)
            {
                if (j > 0) sb.Append(' ');
                sb.Append(m[i, j] == 0 ? '0' : '1');
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static JsonObject Manifest(
        GrainStructure grains, PglParameters parameters, int seed, OrientationSettings orientations, InputPaths paths)
    {
        var diameters = grains.EquivalentDiameters();
        return new JsonObject
        {
            ["tessa_version"] = typeof(InputFiles).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            ["model"] = "poisson-gaussian-laguerre",
            ["seed"] = seed,
            ["parameters"] = new JsonObject
            {
                ["intensity"] = parameters.Intensity,
                ["mu"] = parameters.Mu,
                ["sigma"] = parameters.Sigma,
                ["domain_padding"] = PglParameters.DomainPadding,
                ["volume_tolerance"] = parameters.VolumeTolerance,
            },
            ["cells"] = grains.Count,
            ["inner_cells"] = grains.InnerCells.Count,
            ["fit"] = new JsonObject
            {
                ["iterations"] = grains.Fit.Iterations,
                ["max_relative_volume_error"] = grains.Fit.MaxRelativeError,
            },
            ["equivalent_diameter"] = new JsonObject
            {
                ["mean"] = diameters.Average(),
                ["min"] = diameters.Min(),
                ["max"] = diameters.Max(),
            },
            ["orientations"] = new JsonObject
            {
                ["components"] = new JsonArray(orientations.Components.Select(c => (JsonNode)new JsonObject
                {
                    ["kappa"] = c.Kappa,
                    ["u"] = new JsonArray(c.U.Select(v => (JsonNode)v).ToArray()),
                    ["v"] = new JsonArray(c.V.Select(v => (JsonNode)v).ToArray()),
                }).ToArray()),
                ["moving_average"] = orientations.MovingAverage,
                ["seed"] = orientations.Seed,
            },
            ["files"] = new JsonObject
            {
                ["tessellation"] = Path.GetFullPath(paths.Tessellation),
                ["inner_cells"] = Path.GetFullPath(paths.InnerCells),
                ["neighbor_matrix"] = Path.GetFullPath(paths.NeighborMatrix),
                ["orientations"] = Path.GetFullPath(paths.Orientations),
            },
        };
    }
}
