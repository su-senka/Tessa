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
        var subCellVolumes = new List<double>();
        for (int p = 0; p < layout.Cells.Count; p++)
        {
            int cell = layout.CellIndices[p];
            var split = SplitLayers(polyhedra, grains[p], layout.Cells[p], layout.Bounds[p]);
            if (split is null)
            {
                subCellVolumes.AddRange(exact.Slabs[cell]);
                continue;
            }
            grains[p] = split.Value.Grain;
            subCellVolumes.AddRange(split.Value.Volumes);
        }
        var grainVolumes = layout.CellIndices.Select(c => exact.CellVolumes[c]).ToList();
        var geometry = NestedGeometryBuilder.Build(polyhedra, grains, subCellVolumes, grainVolumes);
        return new Result(geometry, layout, subCellVolumes, grainVolumes);
    }

    // Pieces of layers this thin (in cube lengths) along the splitting direction are dropped:
    // the cut is moved to the layer's end.
    private const double MinPiece = 1e-9;

    // A grain's layers split into the pieces that aren't slabs: a terminating lamella's part
    // before its end (family 1) and the matrix beyond it. Null when every layer is a slab.
    // Returns the grain with its splits (a lamella whose end lies before the layer's part of
    // the cube becomes matrix) and the exact volume of every sub-cell in order.
    private static (GrainLayers Grain, List<double> Volumes)? SplitLayers(
        CellPolyhedra polyhedra, GrainLayers grain, Cell cell, IReadOnlyList<SegmentBounds> bounds)
    {
        if (cell.SecondFamily is null && !bounds.Any(b => b.IsLamella && cell.Lamellae[b.Lamella].Termination is not null)) return null;
        var shape = ConvexPolyhedron.FromCell(polyhedra, grain.Cell);
        var splits = new LayerSplit?[grain.Count];
        var isLamella = grain.IsLamella.ToArray();
        var volumes = new List<double>();
        for (int k = 0; k < grain.Count; k++)
        {
            double lower = k == 0 ? -Unbounded : grain.Lower[k], upper = k == grain.Count - 1 ? Unbounded : grain.Upper[k];
            var layer = shape.Slab(grain.Normal, grain.Generator, lower, upper);
            var cut = bounds[k].IsLamella ? cell.Lamellae[bounds[k].Lamella].Termination : null;
            if (!bounds[k].IsLamella && cell.SecondFamily is { } family)
            {
                var (split, pieces) = SecondFamilySplit(layer, grain.Generator, family, grain.Upper[k] - grain.Lower[k]);
                splits[k] = split;
                volumes.AddRange(pieces);
                continue;
            }
            if (cut is null)
            {
                volumes.Add(layer.Volume());
                continue;
            }
            var t = Vec3.From(cut.Direction);
            var (lo, hi) = layer.Extent(t, grain.Generator);
            if (cut.Offset >= hi - MinPiece)
            {
                volumes.Add(layer.Volume());
                continue;
            }
            if (cut.Offset <= lo + MinPiece)
            {
                isLamella[k] = false;
                volumes.Add(layer.Volume());
                continue;
            }
            splits[k] = new LayerSplit(t, [cut.Offset], [1, 0]);
            var twin = layer.Below(t, grain.Generator, cut.Offset);
            volumes.Add(twin.Volume());
            volumes.Add(layer.Below(-t, grain.Generator, -cut.Offset).Volume());
        }
        return (grain with { IsLamella = isLamella, Splits = splits }, volumes);
    }

    // A matrix layer split by a second twin family's slabs along its normal: the planes where
    // they cut the layer's part of the cube, the pieces' families (0 matrix, 2 twin) and exact
    // volumes. Slabs that only touch the layer (within MinPiece) are dropped.
    private static (LayerSplit? Split, List<double> Volumes) SecondFamilySplit(
        ConvexPolyhedron layer, Vec3 generator, SecondTwinFamily family, double layerThickness)
    {
        var n2 = Vec3.From(family.Normal).Normalized();
        var (lo, hi) = layer.Extent(n2, generator);
        var planes = new List<double>();
        var families = new List<int> { 0 };
        var thickness = new List<double> { layerThickness };
        foreach (var l in family.Lamellae.OrderBy(l => l.Center))
        {
            double a = l.Center - l.Width, b = l.Center + l.Width;
            if (double.IsNaN(lo) || b <= lo + MinPiece || a >= hi - MinPiece) continue;
            if (a > lo + MinPiece)
            {
                planes.Add(a);
                families.Add(2);
                thickness.Add(2 * l.Width);
            }
            else
            {
                families[^1] = 2;
                thickness[^1] = 2 * l.Width;
            }
            if (b >= hi - MinPiece) break;
            planes.Add(b);
            families.Add(0);
            thickness.Add(layerThickness);
        }
        if (families.Count == 1 && families[0] == 0) return (null, [layer.Volume()]);
        var volumes = new List<double>(families.Count);
        for (int i = 0; i < families.Count; i++)
        {
            var piece = layer;
            if (i > 0) piece = piece.Below(-n2, generator, -planes[i - 1]);
            if (i < planes.Count) piece = piece.Below(n2, generator, planes[i]);
            volumes.Add(piece.Volume());
        }
        return (new LayerSplit(n2, planes, families) { Thicknesses = thickness }, volumes);
    }

    // The orientation of a sub-cell: the grain's, its twin's in a lamella, or its second
    // variant's twin in a second-family lamella.
    internal static IReadOnlyList<double> OrientationOf(SubCell s, Cell cell) => s.Family switch
    {
        0 => cell.Orientation,
        2 => cell.SecondFamily!.Orientation,
        _ => cell.LamellaOrientation,
    };

    // The twinning eigenstrain of a sub-cell (none in the matrix).
    internal static IReadOnlyDictionary<string, double>? StrainOf(SubCell s, Cell cell) => s.Family switch
    {
        0 => null,
        2 => cell.SecondFamily!.Strain,
        _ => cell.TwinningStrain,
    };

    // Writes the files and returns the summary for run.json.
    public static JsonObject Write(Result result, string artifactsDir)
    {
        var dir = Path.Combine(artifactsDir, DirectoryName);
        Directory.CreateDirectory(dir);
        var geometry = result.Geometry;
        var cells = result.Layout.Cells;

        var orientations = geometry.SubCells.Select(s => OrientationOf(s, cells[s.Grain])).ToList();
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

        // Grains with layers split into pieces add each sub-cell's piece and twin family (1 the
        // grain's twin variant, 2 its second variant).
        bool pieces = geometry.Grains.Any(g => g.Splits is not null);
        var sb = new StringBuilder();
        sb.Append("subcell,grain,cid,layer,phase,t_lower,t_upper,volume,volume_faces,phi1,Phi,phi2,")
          .AppendJoin(',', strainKeys.Select(k => "eps_" + k))
          .Append(mesh is null ? "" : ",elements,volume_mesh,min_dihedral_degrees")
          .Append(pieces ? ",piece,family" : "").Append('\n');
        foreach (var s in geometry.SubCells)
        {
            Cell cell = cells[s.Grain];
            var o = OrientationOf(s, cell);
            sb.Append(inv, $"{s.Id + 1},{s.Grain + 1},{cell.Cid},{s.Layer + 1},{(s.IsLamella ? "lamella" : "matrix")},")
              .Append(inv, $"{R(s.Lower)},{R(s.Upper)},{R(result.ExactSubCellVolumes[s.Id])},{R(geometry.Volume(s.Id))},")
              .Append(inv, $"{R(o[0])},{R(o[1])},{R(o[2])},")
              .AppendJoin(',', strainKeys.Select(k => StrainOf(s, cell) is { } e ? R(e.GetValueOrDefault(k)) : "0"));
            if (mesh is not null)
                sb.Append(inv, $",{mesh[s.Id].Elements},{R(mesh[s.Id].Volume)},{R(mesh[s.Id].MinDihedralDegrees)}");
            if (pieces)
                sb.Append(inv, $",{s.Piece + 1},{s.Family}");
            sb.Append('\n');
        }
        Filesystem.WriteText(path, sb.ToString());
    }
}
