using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tessa.Crystallography;
using Tessa.Geometry;
using Tessa.Infra;
using Tessa.Meshing;
using Tessa.Neper;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.Runner;

// The exact nested tessellation of the unit cube (Tessa.Geometry): every grain of the
// two-scale layout split into the same gap and lamella segments as the Neper export, in the
// same order, so sub-cell k is the cell Neper numbers k in 2scale.tess (and the element set
// poly<k> of its mesh).
//
// Files, in <artifacts>/geometry/:
//   nested.tess           Neper tessellation file (format 3.5, like 2scale.tess)
//   nested.vtu            the same as VTK polyhedra, for ParaView
//   subcells.csv          one row per sub-cell (see WriteSubCells)
//   geometry_check.json   the checks (also in run.json as "geometry")
internal static class GeometryStage
{
    public const string DirectoryName = "geometry";
    public const string TessFile = "nested.tess";
    public const string VtuFile = "nested.vtu";
    public const string SubCellsFile = "subcells.csv";
    public const string CheckFile = "geometry_check.json";

    // Stand-ins for "no bound" when measuring the first and last layers with voro++.
    private const double Unbounded = 1e100;

    internal sealed record Result(
        NestedGeometry Geometry, TwoScaleLayout Layout,
        IReadOnlyList<double> ExactSubCellVolumes, IReadOnlyList<double> ExactGrainVolumes);

    public static Result Build(SimulationInputs inputs, TwinningParameters twinning, TwoScaleLayout layout)
    {
        var polyhedra = CellPolyhedra.Compute(inputs.Generators, inputs.Radii);

        var grains = new List<GrainLayers>(layout.Cells.Count);
        var slabs = new IReadOnlyList<Slab>[inputs.Radii.Count];
        for (int i = 0; i < slabs.Length; i++) slabs[i] = [];
        for (int p = 0; p < layout.Cells.Count; p++)
        {
            int cell = layout.CellIndices[p];
            var bounds = layout.Bounds[p];
            grains.Add(new GrainLayers(
                cell,
                Vec3.From(twinning.Normals[cell]).Normalized(),
                Vec3.From(inputs.Generators[cell]),
                bounds.Select(b => b.Lower).ToList(),
                bounds.Select(b => b.Upper).ToList(),
                bounds.Select(b => b.IsLamella).ToList()));
            slabs[cell] = bounds
                .Select((b, k) => new Slab(k == 0 ? -Unbounded : b.Lower, k == bounds.Count - 1 ? Unbounded : b.Upper))
                .ToList();
        }

        var exact = FeretGeometry.ComputeSlabVolumes(inputs.Generators, inputs.Radii, twinning.Normals, slabs, clipToUnitCube: true);
        var subCellVolumes = layout.CellIndices.SelectMany(c => exact.Slabs[c]).ToList();
        var grainVolumes = layout.CellIndices.Select(c => exact.CellVolumes[c]).ToList();
        var geometry = NestedGeometryBuilder.Build(polyhedra, grains, subCellVolumes, grainVolumes);
        return new Result(geometry, layout, subCellVolumes, grainVolumes);
    }

    // Writes the files and returns the summary for run.json.
    public static JsonObject Write(Result result, string artifactsDir)
    {
        var dir = Path.Combine(artifactsDir, DirectoryName);
        Directory.CreateDirectory(dir);
        var geometry = result.Geometry;
        var cells = result.Layout.Cells;

        var orientations = geometry.SubCells
            .Select(s => s.IsLamella ? cells[s.Grain].LamellaOrientation : cells[s.Grain].Orientation)
            .ToList();
        TessWriter.Write(geometry, orientations, Path.Combine(dir, TessFile));
        VtuWriter.Write(geometry, Path.Combine(dir, VtuFile));
        WriteSubCells(result, Path.Combine(dir, SubCellsFile));

        var summary = Summary(result);
        Filesystem.WriteText(Path.Combine(dir, CheckFile),
            summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        return summary;
    }

    internal static JsonObject Summary(Result result)
    {
        var geometry = result.Geometry;
        var r = geometry.Report;

        // Twin fraction of every grain in the cube: from the faces vs from voro++.
        double maxFractionError = 0;
        var lamellaFaces = new double[geometry.Grains.Count];
        var lamellaExact = new double[geometry.Grains.Count];
        var grainFaces = new double[geometry.Grains.Count];
        foreach (var s in geometry.SubCells)
        {
            double v = geometry.Volume(s.Id);
            grainFaces[s.Grain] += v;
            if (!s.IsLamella) continue;
            lamellaFaces[s.Grain] += v;
            lamellaExact[s.Grain] += result.ExactSubCellVolumes[s.Id];
        }
        for (int g = 0; g < grainFaces.Length; g++)
        {
            if (result.ExactGrainVolumes[g] <= 0) continue;
            maxFractionError = Math.Max(maxFractionError,
                Math.Abs(lamellaFaces[g] / grainFaces[g] - lamellaExact[g] / result.ExactGrainVolumes[g]));
        }

        return new JsonObject
        {
            ["watertight"] = r.IsWatertight,
            ["grains"] = geometry.Grains.Count,
            ["subcells"] = r.SubCells,
            ["lamellar_subcells"] = geometry.SubCells.Count(s => s.IsLamella),
            ["faces"] = r.Faces,
            ["vertices"] = r.Vertices,
            ["empty_subcells"] = r.EmptySubCells,
            ["open_subcells"] = r.OpenSubCells,
            ["unpaired_grain_faces"] = r.UnpairedGrainFaces,
            ["max_subcell_volume_error"] = r.MaxSubCellVolumeError,
            ["max_grain_volume_error"] = r.MaxGrainVolumeError,
            ["max_twin_fraction_error"] = maxFractionError,
            ["cube_volume"] = grainFaces.Sum(),
            ["weld_tolerance"] = r.WeldTolerance,
            ["max_weld_distance"] = r.MaxWeldDistance,
            ["min_vertex_separation"] = r.MinVertexSeparation,
            ["smallest_features"] = new JsonObject
            {
                ["thinnest_layer"] = r.ThinnestLayer,
                ["shortest_edge"] = r.ShortestEdge,
                ["smallest_face_area"] = r.SmallestFaceArea,
                ["smallest_dihedral_degrees"] = r.SmallestDihedralDegrees,
            },
        };
    }

    // subcells.csv, one row per sub-cell in Neper's numbering:
    //   subcell        1-based id: the cell of nested.tess / 2scale.tess and the poly<N> set
    //   grain, cid     the grain's Neper number (1-based, layout order) and cell id
    //   layer, phase   1-based layer along the normal; "lamella" (twin) or "matrix"
    //   t_lower, t_upper   layer bounds along the normal, t = (p − g) · n
    //   volume         exact volume (voro++), volume_faces  the same from the polyhedron
    //   phi1, Phi, phi2    orientation, Bunge Euler angles (passive, radians)
    //   eps_xx … eps_zx    twinning eigenstrain of a lamella (0 in the matrix)
    // and, for a mesh (mesh/subcells.csv), elements, volume_mesh and min_dihedral_degrees.
    internal static void WriteSubCells(Result result, string path, IReadOnlyList<SubCellMeshStats>? mesh = null)
    {
        var inv = CultureInfo.InvariantCulture;
        string R(double v) => v.ToString("R", inv);
        var geometry = result.Geometry;
        var cells = result.Layout.Cells;
        string[] strainKeys = ["xx", "yy", "zz", "xy", "yz", "zx"];

        var sb = new StringBuilder();
        sb.Append("subcell,grain,cid,layer,phase,t_lower,t_upper,volume,volume_faces,phi1,Phi,phi2,")
          .AppendJoin(',', strainKeys.Select(k => "eps_" + k))
          .Append(mesh is null ? "" : ",elements,volume_mesh,min_dihedral_degrees").Append('\n');
        foreach (var s in geometry.SubCells)
        {
            Cell cell = cells[s.Grain];
            var o = s.IsLamella ? cell.LamellaOrientation : cell.Orientation;
            sb.Append(inv, $"{s.Id + 1},{s.Grain + 1},{cell.Cid},{s.Layer + 1},{(s.IsLamella ? "lamella" : "matrix")},")
              .Append(inv, $"{R(s.Lower)},{R(s.Upper)},{R(result.ExactSubCellVolumes[s.Id])},{R(geometry.Volume(s.Id))},")
              .Append(inv, $"{R(o[0])},{R(o[1])},{R(o[2])},")
              .AppendJoin(',', strainKeys.Select(k => s.IsLamella ? R(cell.TwinningStrain.GetValueOrDefault(k)) : "0"));
            if (mesh is not null)
                sb.Append(inv, $",{mesh[s.Id].Elements},{R(mesh[s.Id].Volume)},{R(mesh[s.Id].MinDihedralDegrees)}");
            sb.Append('\n');
        }
        Filesystem.WriteText(path, sb.ToString());
    }
}
