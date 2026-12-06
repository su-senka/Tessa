using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tessa.Infra;
using Tessa.Meshing;

namespace Tessa.Runner;

// Meshes the exact nested geometry with Gmsh (an external program) into 10-node tetrahedra.
//
// Files, in <artifacts>/mesh/:
//   2scale.inp          Abaqus input laid out like Neper's (poly<N> element sets, cube node
//                       sets and surfaces) for the Mentat import
//   subcells.csv        geometry/subcells.csv plus elements, mesh volume, worst angle
//   mesh_quality.json   sizes, timing and quality (also returned for printing)
//   nested.geo, mesh.msh, gmsh.log   Gmsh's input, raw output and log
public static class MeshStage
{
    public const string DirectoryName = "mesh";
    public const string InpFile = "2scale.inp";
    public const string QualityFile = "mesh_quality.json";

    // Meshes the geometry of a finished run (see Pipeline.RebuildGeometry for how it is
    // rebuilt) into <run>/artifacts/mesh and returns the quality summary.
    public static JsonObject MeshRun(string runDirectory, MeshSizing sizing, GmshRunner gmsh)
    {
        var geometry = Pipeline.LoadGeometry(runDirectory);
        return Mesh(geometry, sizing, gmsh, Path.Combine(runDirectory, "artifacts", DirectoryName));
    }

    internal static JsonObject Mesh(GeometryStage.Result geometry, MeshSizing sizing, GmshRunner gmsh, string dir)
    {
        if (!geometry.Geometry.Report.IsWatertight)
            throw new InvalidDataException("The nested geometry is not watertight; it can't be meshed.");
        Directory.CreateDirectory(dir);
        var geo = Path.Combine(dir, "nested.geo");
        var msh = Path.Combine(dir, "mesh.msh");
        GmshGeoWriter.Write(geometry.Geometry, sizing, geo);

        var clock = Stopwatch.StartNew();
        var log = gmsh.Mesh(geo, msh);
        double seconds = clock.Elapsed.TotalSeconds;
        Filesystem.WriteText(Path.Combine(dir, "gmsh.log"), log);

        var mesh = MshReader.Read(msh);
        var report = MeshQuality.Measure(mesh, geometry.Geometry, geometry.ExactSubCellVolumes);
        if (report.EmptySubCells > 0)
            throw new InvalidDataException($"Gmsh left {report.EmptySubCells} sub-cell(s) without elements.");
        AbaqusInpWriter.Write(mesh, Path.Combine(dir, InpFile));
        GeometryStage.WriteSubCells(geometry, Path.Combine(dir, GeometryStage.SubCellsFile), report.SubCells);

        var summary = Summary(report, sizing, gmsh.Version(), seconds);
        Filesystem.WriteText(Path.Combine(dir, QualityFile),
            summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        return summary;
    }

    internal static JsonObject Summary(MeshReport r, MeshSizing sizing, string gmshVersion, double seconds)
    {
        JsonObject Thresholds(IReadOnlyList<double> limits, IReadOnlyList<int> counts) =>
            new(limits.Select((t, k) => KeyValuePair.Create(t.ToString(CultureInfo.InvariantCulture), (JsonNode?)counts[k])));
        var histogram = new JsonArray();
        for (int k = 0; k < r.MinDihedralHistogram.Count; k++)
            histogram.Add(new JsonObject
            {
                ["from"] = MeshReport.HistogramEdges[k],
                ["to"] = k + 1 < MeshReport.HistogramEdges.Count ? MeshReport.HistogramEdges[k + 1] : 90,
                ["elements"] = r.MinDihedralHistogram[k],
            });

        return new JsonObject
        {
            ["mesher"] = "gmsh",
            ["gmsh_version"] = gmshVersion,
            ["element_type"] = "C3D10",
            ["sizing"] = new JsonObject
            {
                ["max_size"] = sizing.MaxSize,
                ["edge_factor"] = sizing.EdgeFactor,
                ["min_size"] = sizing.MinSize,
            },
            ["seconds"] = seconds,
            ["elements"] = r.Elements,
            ["nodes"] = r.Nodes,
            ["reordered_elements"] = r.ReorderedElements,
            ["min_dihedral_degrees"] = r.MinDihedralDegrees,
            ["min_radius_ratio"] = r.MinRadiusRatio,
            ["elements_with_dihedral_below"] = Thresholds(MeshReport.DihedralThresholds, r.DihedralBelow),
            ["elements_with_radius_ratio_below"] = Thresholds(MeshReport.RadiusRatioThresholds, r.RadiusRatioBelow),
            ["below_5_degrees_in_lamellae"] = r.LamellaElementsBelow5Degrees,
            ["below_5_degrees_in_matrix"] = r.MatrixElementsBelow5Degrees,
            ["min_dihedral_histogram"] = histogram,
            ["shortest_edge"] = r.ShortestEdge,
            ["longest_edge"] = r.LongestEdge,
            ["mesh_volume"] = r.MeshVolume,
            ["max_subcell_volume_error"] = r.MaxSubCellVolumeError,
            ["max_relative_subcell_volume_error"] = r.MaxRelativeSubCellVolumeError,
            ["min_elements_per_subcell"] = r.SubCells.Min(s => s.Elements),
        };
    }
}
