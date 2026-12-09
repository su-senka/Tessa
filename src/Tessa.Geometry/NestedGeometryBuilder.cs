using Tessa.Voronoi;

namespace Tessa.Geometry;

// Builds the nested tessellation of the unit cube from the grains clipped to the cube
// (CellPolyhedra) and each grain's layers along its twinning normal.
//
// Every face is computed once and shared by the two sub-cells on its sides:
//   * between two layers of a grain: the grain's cross-section at the layer boundary;
//   * on a grain boundary: the grains' common face, split along the layers of both grains
//     (each piece is face ∩ layer of one grain ∩ layer of the other);
//   * on a cube wall: the grain's wall face split along its layers.
//
// Vertices are identified symbolically, so a point computed for one face is the same vertex
// in every other face that contains it:
//   * an original vertex of the voro++ cells (copies from neighbouring cells merged within
//     the weld tolerance, the only tolerance-based identification);
//   * the point where an original edge crosses a layer plane;
//   * the point where two layer planes (of the two grains) cross on a grain face;
//   * the point where three planes cross inside a grain (with layer splits, below).
// Each is computed once from canonical inputs.
//
// A layer can carry a layer split (GrainLayers.Splits): more parallel planes that split it into
// pieces (a terminating lamella, a second twin family). Their planes split the layer's part of
// every face exactly like layer planes, and the faces between two pieces are the grain's
// cross-sections by the stack planes, clipped to the layer. Finally every vertex lying on another
// face's edge is inserted into that edge, so faces meet edge to edge (no T-junctions).
public static class NestedGeometryBuilder
{
    public const double DefaultWeldTolerance = 1e-9;

    // A vertex this close to a plane counts as on it (only for original vertices; points
    // constructed on a plane are on it by definition).
    private const double PlaneEpsilon = 1e-12;

    // A vertex this close to an edge's line is inserted into the edge.
    private const double OnEdgeTolerance = 1e-10;

    private readonly record struct VertexKey(int Kind, int A, int B, int C);

    // An edge of a polygon being clipped lies on an original edge of the cell (between
    // original vertices A < B), on a plane (A), or on the grain face with key A (the edges of
    // cross-sections).
    private enum SupportKind { Edge, Plane, Face }

    private readonly record struct Support(SupportKind Kind, int A, int B)
    {
        public bool OnPlane => Kind == SupportKind.Plane;
    }

    // Where the polygon being clipped lies: on a grain face (FaceKey ≥ 0) or on a plane
    // (Plane ≥ 0, an internal face).
    private readonly record struct Context(int FaceKey, int Plane);

    private sealed class Polygon(List<int> vertices, List<Support> supports)
    {
        public List<int> Vertices { get; } = vertices;
        public List<Support> Supports { get; } = supports;
    }

    private sealed record LayerPlane(Vec3 Normal, Vec3 Generator, double T);

    private sealed record RawFace(List<int> Vertices, int Front, int Back, FaceKind Kind, int Wall);

    private sealed class State
    {
        public readonly List<Vec3> Positions = [];
        public readonly Dictionary<VertexKey, int> Keys = [];
        public readonly List<LayerPlane> Planes = [];

        // The key of each vertex, by id.
        public readonly List<VertexKey> KeyOf = [];

        public int Add(VertexKey key, Vec3 position)
        {
            int id = Positions.Count;
            Positions.Add(position);
            KeyOf.Add(key);
            Keys.Add(key, id);
            return id;
        }

        public int Vertex(VertexKey key, Func<Vec3> position) =>
            Keys.TryGetValue(key, out int id) ? id : Add(key, position());

        // Signed distance of a vertex from a plane, 0 when it lies on it.
        public double Side(int vertex, int plane)
        {
            var key = KeyOf[vertex];
            if ((key.Kind == 1 && key.C == plane) || (key.Kind == 2 && (key.B == plane || key.C == plane))
                || (key.Kind == 3 && (key.A == plane || key.B == plane || key.C == plane)))
                return 0;
            var p = Planes[plane];
            double s = Vec3.Dot(Positions[vertex] - p.Generator, p.Normal) - p.T;
            return Math.Abs(s) <= PlaneEpsilon ? 0 : s;
        }

    }

    public static NestedGeometry Build(
        CellPolyhedra cells,
        IReadOnlyList<GrainLayers> grains,
        IReadOnlyList<double>? exactSubCellVolumes = null,
        IReadOnlyList<double>? exactGrainVolumes = null,
        double weldTolerance = DefaultWeldTolerance)
    {
        var state = new State();

        // ── grains, sub-cells and layer planes ──────────────────────────────────────────
        var grainOfCell = new Dictionary<int, int>();
        var subCellBase = new int[grains.Count];
        var planeBase = new int[grains.Count];
        var subCells = new List<SubCell>();
        var pieceOf = new int[grains.Count][][];
        var splitPlanes = new int[grains.Count][][];
        for (int g = 0; g < grains.Count; g++)
        {
            var grain = grains[g];
            if (grain.Lower.Count != grain.Count || grain.Upper.Count != grain.Count || grain.Count == 0
                || (grain.Splits is not null && grain.Splits.Count != grain.Count))
                throw new ArgumentException($"Grain {g}: inconsistent layers.", nameof(grains));
            if (!grainOfCell.TryAdd(grain.Cell, g))
                throw new ArgumentException($"Cell {grain.Cell} is listed twice.", nameof(grains));
            subCellBase[g] = subCells.Count;
            planeBase[g] = state.Planes.Count;
            pieceOf[g] = new int[grain.Count][];
            for (int k = 0; k < grain.Count; k++)
            {
                if (grain.SplitOf(k) is { } stack)
                {
                    if (stack.Families.Count != stack.Planes.Count + 1)
                        throw new ArgumentException($"Grain {g}, layer {k}: inconsistent layer split.", nameof(grains));
                    pieceOf[g][k] = new int[stack.Families.Count];
                    for (int piece = 0; piece < stack.Families.Count; piece++)
                    {
                        int family = stack.Families[piece];
                        pieceOf[g][k][piece] = subCells.Count;
                        subCells.Add(new SubCell(subCells.Count, g, k, family > 0, grain.Lower[k], grain.Upper[k])
                        {
                            Piece = piece,
                            Family = family,
                            Normal = family == 2 ? stack.Normal : null,
                            Thickness = stack.Thicknesses?[piece] ?? grain.Upper[k] - grain.Lower[k],
                        });
                    }
                }
                else
                {
                    pieceOf[g][k] = [subCells.Count];
                    subCells.Add(new SubCell(subCells.Count, g, k, grain.IsLamella[k], grain.Lower[k], grain.Upper[k]));
                }
                if (k + 1 < grain.Count)
                    state.Planes.Add(new LayerPlane(grain.Normal, grain.Generator, grain.Upper[k]));
            }
            // One plane per distinct (normal, position) in the grain: a plane that splits several
            // layers (a second family's slab crossing a first-family lamella) must give the
            // same vertices in all of them.
            splitPlanes[g] = new int[grain.Count][];
            var known = new Dictionary<(Vec3, double), int>();
            for (int k = 0; k < grain.Count; k++)
            {
                var stack = grain.SplitOf(k);
                splitPlanes[g][k] = stack is null ? [] : stack.Planes.Select(t =>
                {
                    if (known.TryGetValue((stack.Normal, t), out int id)) return id;
                    state.Planes.Add(new LayerPlane(stack.Normal, grain.Generator, t));
                    return known[(stack.Normal, t)] = state.Planes.Count - 1;
                }).ToArray();
            }
        }
        var splitter = new Splitter(state, grains, planeBase, splitPlanes, pieceOf);

        // ── original vertices, merged across cells ──────────────────────────────────────
        var (globalOf, maxWeld) = WeldCellVertices(cells, state, weldTolerance);

        // ── oriented faces of every grain ───────────────────────────────────────────────
        var grainFaces = new List<(int Neighbor, List<int> Vertices)>[grains.Count];
        for (int c = 0; c < cells.Count; c++)
        {
            if (cells.IsEmpty(c)) continue;
            if (!grainOfCell.TryGetValue(c, out int g))
                throw new InvalidOperationException($"Cell {c} intersects the unit cube but has no layers.");
            var local = globalOf[c];
            var centroid = Vec3.Zero;
            foreach (int v in local) centroid += state.Positions[v];
            centroid /= local.Length;

            var faces = new List<(int, List<int>)>();
            foreach (var (neighbor, indices) in cells.FacesOf(c))
            {
                var poly = DistinctCyclic(indices.Select(i => local[i]).ToList());
                if (poly.Count < 3) continue;
                var points = poly.Select(v => state.Positions[v]).ToList();
                var faceCentroid = Vec3.Zero;
                foreach (var p in points) faceCentroid += p;
                faceCentroid /= points.Count;
                if (Vec3.Dot(Vec3.Newell(points), faceCentroid - centroid) < 0) poly.Reverse();
                faces.Add((neighbor, poly));
            }
            grainFaces[g] = faces;
        }
        for (int g = 0; g < grains.Count; g++)
            grainFaces[g] ??= [];

        // The key of every grain face: one per boundary between two cells (shared by both
        // grains) or per wall face.
        var faceKeys = new int[grains.Count][];
        var boundaryKeys = new Dictionary<(int, int), int>();
        int nextKey = 0;
        for (int g = 0; g < grains.Count; g++)
        {
            int cell = grains[g].Cell;
            faceKeys[g] = grainFaces[g]
                .Select(f => f.Neighbor >= 0
                    ? (boundaryKeys.TryGetValue((Math.Min(cell, f.Neighbor), Math.Max(cell, f.Neighbor)), out int k) ? k
                        : boundaryKeys[(Math.Min(cell, f.Neighbor), Math.Max(cell, f.Neighbor))] = nextKey++)
                    : nextKey++)
                .ToArray();
        }

        // ── faces of the nested tessellation ────────────────────────────────────────────
        var raw = new List<RawFace>();
        int unpaired = 0;
        for (int g = 0; g < grains.Count; g++)
        {
            int cell = grains[g].Cell;
            for (int f = 0; f < grainFaces[g].Count; f++)
            {
                var (neighbor, vertices) = grainFaces[g][f];
                var face = new Context(faceKeys[g][f], -1);
                if (neighbor >= 0)
                {
                    if (!grainOfCell.TryGetValue(neighbor, out int h))
                        throw new InvalidOperationException($"Cell {neighbor} borders grain cell {cell} but has no layers.");
                    if (!grainFaces[h].Any(x => x.Neighbor == cell)) unpaired++;
                    if (neighbor < cell) continue; // built from the lower-numbered cell
                    foreach (var (pieceG, subG) in splitter.Split(Initial(vertices), g, face))
                        foreach (var (piece, subH) in splitter.Split(pieceG, h, face))
                            raw.Add(new RawFace(piece.Vertices, subG, subH, FaceKind.GrainBoundary, 0));
                }
                else
                {
                    foreach (var (piece, sub) in splitter.Split(Initial(vertices), g, face))
                        raw.Add(new RawFace(piece.Vertices, sub, -1, FaceKind.Wall, neighbor));
                }
            }

            // Cross-sections between consecutive layers.
            var grain = grains[g];
            for (int k = 0; k + 1 < grain.Count; k++)
            {
                int plane = planeBase[g] + k;
                var section = CrossSection(state, grainFaces[g], plane);
                if (section is null) continue;
                if (grain.SplitOf(k) is null && grain.SplitOf(k + 1) is null)
                {
                    raw.Add(new RawFace(section, pieceOf[g][k][0], pieceOf[g][k + 1][0], FaceKind.Layer, 0));
                    continue;
                }
                var inPlane = new Context(-1, plane);
                var polygon = SectionPolygon(state, section, grainFaces[g], faceKeys[g]);
                foreach (var (below, subBelow) in splitter.SplitLayer(polygon, g, k, inPlane))
                    foreach (var (piece, subAbove) in splitter.SplitLayer(below, g, k + 1, inPlane))
                        raw.Add(new RawFace(piece.Vertices, subBelow, subAbove, FaceKind.Layer, 0));
            }

            // Faces between the pieces of a layer: the grain's sections by the stack's planes,
            // clipped to the layer.
            for (int k = 0; k < grain.Count; k++)
            {
                if (grain.SplitOf(k) is not { } stack) continue;
                for (int j = 0; j < stack.Planes.Count; j++)
                {
                    int plane = splitPlanes[g][k][j];
                    var section = CrossSection(state, grainFaces[g], plane);
                    if (section is null) continue;
                    var inPlane = new Context(-1, plane);
                    Polygon? polygon = SectionPolygon(state, section, grainFaces[g], faceKeys[g]);
                    if (k > 0) polygon = Clip(state, polygon, planeBase[g] + k - 1, keepBelow: false, inPlane);
                    if (polygon is not null && k + 1 < grain.Count)
                        polygon = Clip(state, polygon, planeBase[g] + k, keepBelow: true, inPlane);
                    if (polygon is not null)
                        raw.Add(new RawFace(polygon.Vertices, pieceOf[g][k][j], pieceOf[g][k][j + 1], FaceKind.Layer, 0));
                }
            }
        }

        // ── conforming edges ────────────────────────────────────────────────────────────
        var grid = new VertexGrid(state.Positions);
        foreach (var face in raw)
        {
            var refined = InsertEdgeVertices(face.Vertices, state.Positions, grid);
            face.Vertices.Clear();
            face.Vertices.AddRange(refined);
        }

        var faceList = raw
            .Select(f => new GeometryFace(f.Vertices.ToArray(), f.Front, f.Back, f.Kind, f.Wall))
            .ToList();
        var subCellFaces = subCells.Select(_ => new List<(int, bool)>()).ToList();
        for (int f = 0; f < faceList.Count; f++)
        {
            subCellFaces[faceList[f].Front].Add((f, true));
            if (faceList[f].Back >= 0) subCellFaces[faceList[f].Back].Add((f, false));
        }

        var partial = new NestedGeometry
        {
            Vertices = state.Positions,
            Grains = grains,
            SubCells = subCells,
            Faces = faceList,
            SubCellFaces = subCellFaces,
            Report = null!,
        };
        var report = GeometryChecks.Measure(partial, grid, weldTolerance, maxWeld, unpaired,
            exactSubCellVolumes, exactGrainVolumes);
        return new NestedGeometry
        {
            Vertices = partial.Vertices,
            Grains = grains,
            SubCells = subCells,
            Faces = faceList,
            SubCellFaces = subCellFaces,
            Report = report,
        };
    }

    // Merges the vertices of all cells into one list: a vertex within `tolerance` of one
    // already seen is the same vertex. Returns each cell's local → global vertex map and
    // the largest distance merged.
    private static (int[][] GlobalOf, double MaxWeld) WeldCellVertices(CellPolyhedra cells, State state, double tolerance)
    {
        var buckets = new Dictionary<(long, long, long), List<int>>();
        double h = 2 * tolerance;
        (long, long, long) Bucket(Vec3 p) =>
            ((long)Math.Floor(p.X / h), (long)Math.Floor(p.Y / h), (long)Math.Floor(p.Z / h));

        double maxWeld = 0;
        var globalOf = new int[cells.Count][];
        for (int c = 0; c < cells.Count; c++)
        {
            var coords = cells.VerticesOf(c);
            var map = new int[coords.Length / 3];
            for (int i = 0; i < map.Length; i++)
            {
                var p = new Vec3(coords[3 * i], coords[3 * i + 1], coords[3 * i + 2]);
                var (bx, by, bz) = Bucket(p);
                int found = -1;
                double best = double.MaxValue;
                for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                for (long dz = -1; dz <= 1; dz++)
                {
                    if (!buckets.TryGetValue((bx + dx, by + dy, bz + dz), out var list)) continue;
                    foreach (int v in list)
                    {
                        double d = (state.Positions[v] - p).Length;
                        if (d <= tolerance && d < best) { best = d; found = v; }
                    }
                }
                if (found < 0)
                {
                    found = state.Add(new VertexKey(0, state.Positions.Count, 0, 0), p);
                    if (!buckets.TryGetValue((bx, by, bz), out var list))
                        buckets[(bx, by, bz)] = list = [];
                    list.Add(found);
                }
                else
                {
                    maxWeld = Math.Max(maxWeld, best);
                }
                map[i] = found;
            }
            globalOf[c] = map;
        }
        return (globalOf, maxWeld);
    }

    private static Polygon Initial(List<int> vertices)
    {
        var supports = new List<Support>(vertices.Count);
        for (int i = 0; i < vertices.Count; i++)
        {
            int a = vertices[i], b = vertices[(i + 1) % vertices.Count];
            supports.Add(new Support(SupportKind.Edge, Math.Min(a, b), Math.Max(a, b)));
        }
        return new Polygon([.. vertices], supports);
    }

    // Splits polygons along the planes of grains: their layers, then the layer splits.
    private sealed class Splitter(State state, IReadOnlyList<GrainLayers> grains, int[] planeBase, int[][][] splitPlanes, int[][][] pieceOf)
    {
        // (piece, sub-cell) for every non-empty piece of the polygon in grain g.
        public IEnumerable<(Polygon Piece, int SubCell)> Split(Polygon polygon, int g, Context where)
        {
            foreach (var (piece, layer) in SplitByPlanes(state, polygon, Enumerable.Range(planeBase[g], grains[g].Count - 1).ToArray(), where))
                foreach (var result in SplitLayer(piece, g, layer, where))
                    yield return result;
        }

        // (piece, sub-cell) for a polygon inside layer k of grain g.
        public IEnumerable<(Polygon Piece, int SubCell)> SplitLayer(Polygon polygon, int g, int k, Context where)
        {
            if (grains[g].SplitOf(k) is not { } stack)
            {
                yield return (polygon, pieceOf[g][k][0]);
                yield break;
            }
            foreach (var (piece, index) in SplitByPlanes(state, polygon, splitPlanes[g][k], where))
                yield return (piece, pieceOf[g][k][index]);
        }
    }

    // Splits a polygon along parallel planes (ids in increasing t): (piece, index) for every
    // non-empty piece, index 0 … planes.Count in order.
    private static IEnumerable<(Polygon Piece, int Index)> SplitByPlanes(
        State state, Polygon polygon, IReadOnlyList<int> planes, Context where)
    {
        var rest = polygon;
        int count = planes.Count;
        for (int k = 0; k < count && rest is not null; k++)
        {
            int plane = planes[k];
            var below = Clip(state, rest, plane, keepBelow: true, where);
            var above = Clip(state, rest, plane, keepBelow: false, where);
            if (below is not null) yield return (below, k);
            rest = above!;
        }
        if (rest is not null) yield return (rest, count);
    }

    // A cross-section (vertex ids from CrossSection) as a polygon whose edges lie on the
    // grain's faces, so that clipping it gives the same vertices as clipping those faces.
    private static Polygon SectionPolygon(State state, List<int> section, List<(int Neighbor, List<int> Vertices)> faces, int[] faceKeys)
    {
        bool OnFace(int v, List<int> face)
        {
            var key = state.KeyOf[v];
            if (key.Kind == 1)
            {
                for (int i = 0; i < face.Count; i++)
                {
                    int a = face[i], b = face[(i + 1) % face.Count];
                    if (Math.Min(a, b) == key.A && Math.Max(a, b) == key.B) return true;
                }
                return false;
            }
            return face.Contains(v);
        }
        var supports = new List<Support>(section.Count);
        for (int i = 0; i < section.Count; i++)
        {
            int u = section[i], w = section[(i + 1) % section.Count];
            int key = -1;
            for (int f = 0; f < faces.Count && key < 0; f++)
                if (OnFace(u, faces[f].Vertices) && OnFace(w, faces[f].Vertices)) key = faceKeys[f];
            supports.Add(new Support(SupportKind.Face, key, 0));
        }
        return new Polygon([.. section], supports);
    }

    // The part of the polygon on one side of a plane (below: t <= plane's t), or null when
    // nothing of positive area is left.
    private static Polygon? Clip(State state, Polygon polygon, int plane, bool keepBelow, Context where)
    {
        var v = polygon.Vertices;
        int n = v.Count;
        var side = new double[n];
        bool any = false;
        for (int i = 0; i < n; i++)
        {
            side[i] = state.Side(v[i], plane);
            any |= side[i] != 0;
        }
        // A polygon lying in the plane goes above it (an arbitrary but consistent choice).
        if (!any) return keepBelow ? null : polygon;

        bool Outside(double s) => keepBelow ? s > 0 : s < 0;
        bool StrictlyInside(double s) => keepBelow ? s < 0 : s > 0;

        var outV = new List<int>();
        var outS = new List<Support>();
        var cut = new Support(SupportKind.Plane, plane, 0);
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            double sc = side[i], sn = side[j];
            var support = polygon.Supports[i];
            if (!Outside(sc))
            {
                outV.Add(v[i]);
                if (!Outside(sn)) outS.Add(support);
                else if (sc == 0) outS.Add(cut);
                else
                {
                    outS.Add(support);
                    outV.Add(Crossing(state, support, v[i], v[j], sc, sn, plane, where));
                    outS.Add(cut);
                }
            }
            else if (StrictlyInside(sn))
            {
                outV.Add(Crossing(state, support, v[i], v[j], sc, sn, plane, where));
                outS.Add(support);
            }
        }

        // Drop repeated vertices (each keeps the support of the edge leaving its last copy).
        for (int i = outV.Count - 1; i >= 0 && outV.Count > 1; i--)
        {
            int next = (i + 1) % outV.Count;
            if (outV[i] == outV[next] && i != next)
            {
                outV.RemoveAt(i);
                outS.RemoveAt(i);
            }
        }
        if (outV.Count < 3) return null;
        var points = outV.Select(x => state.Positions[x]).ToList();
        if (Vec3.Newell(points).Length == 0) return null;
        return new Polygon(outV, outS);
    }

    // The point where the edge (a, b) of a polygon crosses a plane.
    private static int Crossing(State state, Support support, int a, int b, double sa, double sb, int plane, Context where)
    {
        Vec3 Along()
        {
            var pa = state.Positions[a];
            return pa + sa / (sa - sb) * (state.Positions[b] - pa);
        }
        if (support.Kind == SupportKind.Face)
            // On a grain face, in the polygon's plane: the face's point of the two planes.
            return state.Vertex(new VertexKey(2, support.A, Math.Min(where.Plane, plane), Math.Max(where.Plane, plane)), Along);
        if (support.Kind == SupportKind.Plane && where.Plane >= 0)
        {
            // Inside the grain: the point of three planes.
            int[] t = [where.Plane, support.A, plane];
            Array.Sort(t);
            return state.Vertex(new VertexKey(3, t[0], t[1], t[2]), Along);
        }
        if (support.Kind == SupportKind.Edge)
        {
            // On an original edge: computed from the edge's own endpoints in canonical order
            // (the polygon's edge may be only part of it, after earlier cuts).
            int lo = support.A, hi = support.B;
            var key = new VertexKey(1, lo, hi, plane);
            return state.Vertex(key, () =>
            {
                double sLo = state.Side(lo, plane), sHi = state.Side(hi, plane);
                if (sLo * sHi >= 0) // degenerate: fall back to the polygon's edge
                {
                    var pa = state.Positions[a];
                    return pa + sa / (sa - sb) * (state.Positions[b] - pa);
                }
                var pLo = state.Positions[lo];
                return pLo + sLo / (sLo - sHi) * (state.Positions[hi] - pLo);
            });
        }
        int p = Math.Min(support.A, plane), q = Math.Max(support.A, plane);
        return state.Vertex(new VertexKey(2, where.FaceKey, p, q), Along);
    }

    // The cross-section of a grain by a plane, ordered counter-clockwise around the plane's
    // normal, or null when the plane misses the grain.
    private static List<int>? CrossSection(State state, List<(int Neighbor, List<int> Vertices)> faces, int plane)
    {
        var points = new HashSet<int>();
        foreach (var (_, poly) in faces)
        {
            for (int i = 0; i < poly.Count; i++)
            {
                int a = poly[i], b = poly[(i + 1) % poly.Count];
                double sa = state.Side(a, plane);
                double sb = state.Side(b, plane);
                if (sa == 0) points.Add(a);
                else if (sa * sb < 0)
                    points.Add(Crossing(state, new Support(SupportKind.Edge, Math.Min(a, b), Math.Max(a, b)), a, b, sa, sb, plane, new Context(-1, -1)));
            }
        }
        if (points.Count < 3) return null;

        var n = state.Planes[plane].Normal;
        var e1 = Math.Abs(n.X) < 0.9 ? Vec3.Cross(n, new Vec3(1, 0, 0)).Normalized() : Vec3.Cross(n, new Vec3(0, 1, 0)).Normalized();
        var e2 = Vec3.Cross(n, e1);
        var centre = Vec3.Zero;
        foreach (int v in points) centre += state.Positions[v];
        centre /= points.Count;
        var ordered = points
            .OrderBy(v =>
            {
                var d = state.Positions[v] - centre;
                return Math.Atan2(Vec3.Dot(d, e2), Vec3.Dot(d, e1));
            })
            .ThenBy(v => v)
            .ToList();
        if (Vec3.Newell(ordered.Select(v => state.Positions[v]).ToList()).Length == 0) return null;
        return ordered;
    }

    // Inserts into each edge of the polygon the vertices lying on it, in order.
    private static List<int> InsertEdgeVertices(List<int> polygon, IReadOnlyList<Vec3> positions, VertexGrid grid)
    {
        var result = new List<int>(polygon.Count);
        var on = new List<(double T, int V)>();
        for (int i = 0; i < polygon.Count; i++)
        {
            int a = polygon[i], b = polygon[(i + 1) % polygon.Count];
            result.Add(a);
            var pa = positions[a];
            var d = positions[b] - pa;
            double len2 = Vec3.Dot(d, d);
            if (len2 == 0) continue;
            on.Clear();
            foreach (int v in grid.Near(pa, positions[b], OnEdgeTolerance))
            {
                if (v == a || v == b) continue;
                var w = positions[v] - pa;
                double t = Vec3.Dot(w, d) / len2;
                if (t <= 0 || t >= 1) continue;
                if ((w - t * d).Length <= OnEdgeTolerance) on.Add((t, v));
            }
            on.Sort();
            foreach (var (_, v) in on) result.Add(v);
        }
        return DistinctCyclic(result);
    }

    private static List<int> DistinctCyclic(List<int> polygon)
    {
        var result = new List<int>(polygon.Count);
        foreach (int v in polygon)
            if (result.Count == 0 || result[^1] != v) result.Add(v);
        while (result.Count > 1 && result[0] == result[^1]) result.RemoveAt(result.Count - 1);
        return result;
    }
}
