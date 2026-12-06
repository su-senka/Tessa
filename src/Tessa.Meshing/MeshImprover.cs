using Tessa.Geometry;

namespace Tessa.Meshing;

public sealed record ImproveOptions
{
    // Tetrahedra with a dihedral angle below this (or above 180° minus it) are improved.
    public double TargetDegrees { get; init; } = 15;
    public int MaxPasses { get; init; } = 30;

    // Stop after this many passes without a better mesh (see MeshImprover); the best mesh
    // seen is returned.
    public int Patience { get; init; } = 3;

    // The operations used (all on by default; switches for comparisons).
    public bool Smoothing { get; init; } = true;
    public bool Flips { get; init; } = true;
    public bool Insertion { get; init; } = true;
}

// The mesh after a pass (pass 0: before any).
public sealed record ImprovePass(int Pass, int Changes, double MinDihedralDegrees, int Below5, int Below10, int Elements);

public sealed record ImproveReport(
    int Passes, int BestPass, int VertexMoves, int EdgeRemovals, int FaceFlips, int Insertions,
    double MinDihedralBefore, double MinDihedralAfter, int Below5Before, int Below5After,
    IReadOnlyList<ImprovePass> History);

// Improves a linear tetrahedral mesh of a nested tessellation, after Freitag &
// Ollivier-Gooch (1997) and Klingner & Shewchuk (2007): in passes over the poor tetrahedra,
//   - smoothing: a vertex moves to raise the worst quality of the tetrahedra around it;
//   - edge removal: an edge is removed and its ring of tetrahedra retriangulated optimally
//     (this includes the 3-2 flip), and the 2-3 flip replaces two tetrahedra sharing a face
//     by three around a new edge;
//   - insertion: a vertex is inserted inside a poor tetrahedron, its cavity grown greedily
//     over neighbouring tetrahedra while that helps, and the vertex placed optimally.
// An operation is kept only if it raises the smallest quality of the tetrahedra it replaces.
// The quality is the smallest sine of the six dihedral angles: near-0° and near-180° angles
// are both poor.
//
// Local operations keep finding gains on tetrahedra near the target long after the worst
// ones stop improving, adding elements between 5° and 10°. So every pass is scored, best
// first by fewer elements below 5°, then a larger smallest dihedral, then fewer below 10°;
// the passes stop when Patience passes in a row bring no better score, and the best mesh
// seen is returned.
//
// The geometry never changes: a geometry vertex doesn't move, a node on a geometry edge moves
// along its line and one on a face within its plane (the faces are planar), and topological
// changes and insertions stay inside one sub-cell, never touching a face of the geometry. So
// every sub-cell keeps its exact shape and volume, and the mesh stays conforming.
public static class MeshImprover
{
    private const double Gain = 1e-9;

    public static (LinearMesh Mesh, ImproveReport Report) Improve(
        LinearMesh input, NestedGeometry geometry, IReadOnlyList<(int A, int B)> edges, ImproveOptions? options = null)
    {
        options ??= new ImproveOptions();
        var w = new Work(input, geometry, edges);
        double target = Math.Sin(options.TargetDegrees * Math.PI / 180);
        var (minBefore, below5Before) = w.Stats();

        var history = new List<ImprovePass> { w.Pass(0, 0) };
        var bestMesh = input;
        var best = history[0];
        int bestPass = 0;

        int moves = 0, removals = 0, flips = 0, insertions = 0, passes = 0;
        while (passes < options.MaxPasses && passes - bestPass < options.Patience)
        {
            int changes = 0;
            if (options.Smoothing)
            {
                int n = w.SmoothPass(target);
                moves += n;
                changes += n;
            }
            if (options.Flips)
            {
                var (r, f) = w.TopologicalPass(target);
                removals += r;
                flips += f;
                changes += r + f;
            }
            if (options.Insertion)
            {
                int n = w.InsertionPass(target);
                insertions += n;
                changes += n;
            }
            passes++;
            var pass = w.Pass(passes, changes);
            history.Add(pass);
            if (Better(pass, best))
            {
                best = pass;
                bestPass = passes;
                bestMesh = w.ToMesh();
            }
            if (changes == 0) break;
        }

        return (bestMesh, new ImproveReport(passes, bestPass, moves, removals, flips, insertions,
            minBefore, best.MinDihedralDegrees, below5Before, best.Below5, history));
    }

    private static bool Better(ImprovePass a, ImprovePass b) =>
        a.Below5 != b.Below5 ? a.Below5 < b.Below5
        : a.MinDihedralDegrees != b.MinDihedralDegrees ? a.MinDihedralDegrees > b.MinDihedralDegrees
        : a.Below10 < b.Below10;

    // Smallest sine of the six dihedral angles, or −1 for an inverted or flat tetrahedron.
    public static double MinSine(Vec3 a, Vec3 b, Vec3 c, Vec3 d)
    {
        double volume = TetQuality.SignedVolume(a, b, c, d);
        if (!(volume > 0)) return -1;
        Span<Vec3> n =
        [
            Vec3.Cross(c - b, d - b).Normalized(), Vec3.Cross(c - a, d - a).Normalized(),
            Vec3.Cross(b - a, d - a).Normalized(), Vec3.Cross(b - a, c - a).Normalized(),
        ];
        double min = 1;
        for (int i = 0; i < 4; i++)
            for (int j = i + 1; j < 4; j++)
                min = Math.Min(min, Vec3.Cross(n[i], n[j]).Length);
        return min;
    }

    private sealed class Work
    {
        private readonly List<Vec3> _nodes;
        private readonly List<NodeKind> _kinds;
        private readonly List<int> _entities;
        private readonly List<int[]?> _tets;
        private readonly List<int> _sub;
        private readonly List<HashSet<int>> _incident;
        private readonly Vec3[] _planeNormal, _planePoint, _lineDir, _linePoint;

        public Work(LinearMesh mesh, NestedGeometry geometry, IReadOnlyList<(int A, int B)> edges)
        {
            _nodes = [.. mesh.Nodes];
            _kinds = [.. mesh.Kinds];
            _entities = [.. mesh.Entities];
            _tets = [.. mesh.Tets.Select(t => (int[]?)t.ToArray())];
            _sub = [.. mesh.SubCells];
            _incident = [.. _nodes.Select(_ => new HashSet<int>())];
            for (int t = 0; t < _tets.Count; t++)
                foreach (int v in _tets[t]!) _incident[v].Add(t);
            _planeNormal = geometry.Faces.Select((_, f) => Vec3.Newell(geometry.Polygon(f)).Normalized()).ToArray();
            _planePoint = geometry.Faces.Select(f => geometry.Vertices[f.Vertices[0]]).ToArray();
            _lineDir = edges.Select(e => (geometry.Vertices[e.B] - geometry.Vertices[e.A]).Normalized()).ToArray();
            _linePoint = edges.Select(e => geometry.Vertices[e.A]).ToArray();
        }

        private double Q(int[] t) => MinSine(_nodes[t[0]], _nodes[t[1]], _nodes[t[2]], _nodes[t[3]]);

        private double Q(int t) => Q(_tets[t]!);

        private int AddTet(int[] t, int sub)
        {
            _tets.Add(t);
            _sub.Add(sub);
            int id = _tets.Count - 1;
            foreach (int v in t) _incident[v].Add(id);
            return id;
        }

        private void RemoveTet(int id)
        {
            foreach (int v in _tets[id]!) _incident[v].Remove(id);
            _tets[id] = null;
        }

        private List<int> Poor(double target) =>
            Enumerable.Range(0, _tets.Count).Where(t => _tets[t] is not null && Q(t) < target)
                .OrderBy(t => Q(t)).ToList();

        public ImprovePass Pass(int pass, int changes)
        {
            double min = double.PositiveInfinity;
            int below5 = 0, below10 = 0, count = 0;
            foreach (var t in _tets)
            {
                if (t is null) continue;
                count++;
                double a = TetQuality.MinDihedralDegrees(_nodes[t[0]], _nodes[t[1]], _nodes[t[2]], _nodes[t[3]]);
                min = Math.Min(min, a);
                if (a < 5) below5++;
                if (a < 10) below10++;
            }
            return new ImprovePass(pass, changes, min, below5, below10, count);
        }

        public (double MinDihedral, int Below5) Stats()
        {
            double min = double.PositiveInfinity;
            int below = 0;
            foreach (var t in _tets)
            {
                if (t is null) continue;
                double a = TetQuality.MinDihedralDegrees(_nodes[t[0]], _nodes[t[1]], _nodes[t[2]], _nodes[t[3]]);
                min = Math.Min(min, a);
                if (a < 5) below++;
            }
            return (min, below);
        }

        public LinearMesh ToMesh()
        {
            var keep = Enumerable.Range(0, _tets.Count).Where(t => _tets[t] is not null)
                .OrderBy(t => _sub[t]).ThenBy(t => t).ToList();
            return new LinearMesh
            {
                Nodes = [.. _nodes],
                Kinds = [.. _kinds],
                Entities = [.. _entities],
                Tets = keep.Select(t => _tets[t]!).ToArray(),
                SubCells = keep.Select(t => _sub[t]).ToArray(),
            };
        }

        // ---- Smoothing -------------------------------------------------------------------

        public int SmoothPass(double target)
        {
            var done = new HashSet<int>();
            int moved = 0;
            foreach (int t in Poor(target))
            {
                if (_tets[t] is null) continue;
                foreach (int v in _tets[t]!)
                    if (_kinds[v] != NodeKind.Fixed && done.Add(v) && SmoothVertex(v)) moved++;
            }
            return moved;
        }

        private Vec3[] Basis(int v)
        {
            switch (_kinds[v])
            {
                case NodeKind.OnEdge:
                    return [_lineDir[_entities[v]]];
                case NodeKind.OnFace:
                    var n = _planeNormal[_entities[v]];
                    var helper = Math.Abs(n.X) < 0.9 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0);
                    var u = Vec3.Cross(n, helper).Normalized();
                    return [u, Vec3.Cross(n, u)];
                default:
                    return [new(1, 0, 0), new(0, 1, 0), new(0, 0, 1)];
            }
        }

        private Vec3 Project(int v, Vec3 p) => _kinds[v] switch
        {
            NodeKind.OnFace => p - Vec3.Dot(p - _planePoint[_entities[v]], _planeNormal[_entities[v]]) * _planeNormal[_entities[v]],
            NodeKind.OnEdge => _linePoint[_entities[v]] + Vec3.Dot(p - _linePoint[_entities[v]], _lineDir[_entities[v]]) * _lineDir[_entities[v]],
            _ => p,
        };

        private bool SmoothVertex(int v)
        {
            var tets = _incident[v].Select(t => _tets[t]!).ToList();
            var start = _nodes[v];
            double scale = ShortestEdge(v, tets.SelectMany(t => t));
            if (!(scale > 0)) return false;
            var best = Optimize(start, Basis(v), scale, p => Qualities(v, p, tets), p => Project(v, p));
            if (best == start) return false;
            _nodes[v] = best;
            return true;
        }

        private double ShortestEdge(int v, IEnumerable<int> neighbours)
        {
            double scale = double.PositiveInfinity;
            foreach (int w in neighbours)
                if (w != v) scale = Math.Min(scale, (_nodes[w] - _nodes[v]).Length);
            return scale;
        }

        private double[] Qualities(int v, Vec3 p, List<int[]> tets)
        {
            var saved = _nodes[v];
            _nodes[v] = p;
            var q = tets.Select(Q).ToArray();
            _nodes[v] = saved;
            return q;
        }

        // Maximizes the smallest of the qualities (a non-smooth function) over x0 + span(basis):
        // rounds of line searches along the gradients of the nearly worst qualities, their sum
        // and ±basis.
        private static Vec3 Optimize(Vec3 x0, Vec3[] basis, double scale, Func<Vec3, double[]> qualities, Func<Vec3, Vec3> project)
        {
            var x = x0;
            double f = qualities(x).Min();
            double h = 1e-7 * scale;
            for (int round = 0; round < 20; round++)
            {
                var q = qualities(x);
                var directions = new List<Vec3>();
                var plus = basis.Select(b => qualities(x + h * b)).ToArray();
                var minus = basis.Select(b => qualities(x - h * b)).ToArray();
                for (int k = 0; k < q.Length; k++)
                {
                    if (q[k] > f + 1e-3) continue;
                    var g = Vec3.Zero;
                    for (int i = 0; i < basis.Length; i++)
                        g += (plus[i][k] - minus[i][k]) / (2 * h) * basis[i];
                    if (g.Length > 0) directions.Add(g.Normalized());
                }
                if (directions.Count > 1)
                {
                    var sum = directions.Aggregate(Vec3.Zero, (a, b) => a + b);
                    if (sum.Length > 1e-9) directions.Add(sum.Normalized());
                }
                foreach (var b in basis) { directions.Add(b); directions.Add(-b); }

                double bestF = f;
                var bestX = x;
                foreach (var d in directions)
                    for (double step = 0.5 * scale; step > 1e-6 * scale; step /= 2)
                    {
                        var y = project(x + step * d);
                        double fy = qualities(y).Min();
                        if (fy > bestF + 1e-12)
                        {
                            bestF = fy;
                            bestX = y;
                            break;
                        }
                    }
                if (bestF <= f + Gain) break;
                x = bestX;
                f = bestF;
            }
            return x;
        }

        // ---- Edge removal and 2-3 flips -------------------------------------------------

        public (int Removals, int Flips) TopologicalPass(double target)
        {
            int removals = 0, flips = 0;
            foreach (int t in Poor(target))
            {
                if (_tets[t] is null) continue;
                var tet = _tets[t]!;
                bool done = false;
                for (int i = 0; i < 4 && !done; i++)
                    for (int j = i + 1; j < 4 && !done; j++)
                        if (TryRemoveEdge(tet[i], tet[j])) { removals++; done = true; }
                for (int i = 0; i < 4 && !done; i++)
                    if (TryFlip23(t, i)) { flips++; done = true; }
            }
            return (removals, flips);
        }

        // Removes edge ab if its tetrahedra all lie in one sub-cell and close a ring around it
        // (so the edge isn't on a geometry face), retriangulating the ring polygon optimally.
        private bool TryRemoveEdge(int a, int b)
        {
            var around = _incident[a].Where(_incident[b].Contains).ToList();
            if (around.Count < 3 || around.Count > 10) return false;
            int sub = _sub[around[0]];
            if (around.Any(t => _sub[t] != sub)) return false;

            // Directed ring edges c → d with (a, b, c, d) positive.
            var next = new Dictionary<int, int>();
            foreach (int t in around)
            {
                var others = _tets[t]!.Where(v => v != a && v != b).ToArray();
                var (c, d) = (others[0], others[1]);
                if (TetQuality.SignedVolume(_nodes[a], _nodes[b], _nodes[c], _nodes[d]) < 0) (c, d) = (d, c);
                if (!next.TryAdd(c, d)) return false;
            }
            var ring = new List<int> { next.Keys.First() };
            while (ring.Count < next.Count)
            {
                if (!next.TryGetValue(ring[^1], out int n) || n == ring[0]) return false;
                ring.Add(n);
            }
            if (!next.TryGetValue(ring[^1], out int last) || last != ring[0]) return false;

            double old = around.Min(Q);
            int m = ring.Count;
            // best[i, j]: best smallest quality triangulating ring[i..j]; split[i, j]: its apex.
            var best = new double[m, m];
            var split = new int[m, m];
            for (int len = 2; len < m; len++)
                for (int i = 0; i + len < m; i++)
                {
                    int j = i + len;
                    best[i, j] = double.NegativeInfinity;
                    for (int k = i + 1; k < j; k++)
                    {
                        double q = Math.Min(
                            Q([a, ring[i], ring[k], ring[j]]),
                            Q([b, ring[j], ring[k], ring[i]]));
                        if (k > i + 1) q = Math.Min(q, best[i, k]);
                        if (j > k + 1) q = Math.Min(q, best[k, j]);
                        if (q > best[i, j]) { best[i, j] = q; split[i, j] = k; }
                    }
                }
            if (!(best[0, m - 1] > old + Gain)) return false;

            foreach (int t in around) RemoveTet(t);
            void Emit(int i, int j)
            {
                if (j - i < 2) return;
                int k = split[i, j];
                AddTet([a, ring[i], ring[k], ring[j]], sub);
                AddTet([b, ring[j], ring[k], ring[i]], sub);
                Emit(i, k);
                Emit(k, j);
            }
            Emit(0, m - 1);
            return true;
        }

        // Replaces tetrahedron t and its neighbour across the face opposite corner i (in the
        // same sub-cell) by three tetrahedra around the edge joining their far corners.
        private bool TryFlip23(int t, int i)
        {
            var tet = _tets[t]!;
            int d = tet[i];
            var face = tet.Where((_, k) => k != i).ToArray();
            var other = _incident[face[0]].Where(o => o != t && _incident[face[1]].Contains(o) && _incident[face[2]].Contains(o)).ToList();
            if (other.Count != 1 || _sub[other[0]] != _sub[t]) return false;
            int u = other[0];
            int e = _tets[u]!.First(v => !face.Contains(v));

            // Orient the face so that (x, y, z, d) is positive.
            var (x, y, z) = (face[0], face[1], face[2]);
            if (TetQuality.SignedVolume(_nodes[x], _nodes[y], _nodes[z], _nodes[d]) < 0) (y, z) = (z, y);
            int[][] candidate = [[x, y, e, d], [y, z, e, d], [z, x, e, d]];
            double q = candidate.Min(Q);
            if (!(q > Math.Min(Q(t), Q(u)) + Gain)) return false;
            int sub = _sub[t];
            RemoveTet(t);
            RemoveTet(u);
            foreach (var c in candidate) AddTet(c, sub);
            return true;
        }

        // ---- Insertion ------------------------------------------------------------------

        public int InsertionPass(double target)
        {
            int inserted = 0;
            foreach (int t in Poor(target))
                if (_tets[t] is not null && TryInsert(t)) inserted++;
            return inserted;
        }

        // The star of point p over the boundary faces of a cavity: each cavity tetrahedron's
        // faces not shared within the cavity, with p in place of the opposite corner.
        private List<int[]> Star(HashSet<int> cavity, int p)
        {
            var count = new Dictionary<(int, int, int), int>();
            static (int, int, int) Key(int[] t, int i)
            {
                var f = t.Where((_, k) => k != i).Order().ToArray();
                return (f[0], f[1], f[2]);
            }
            foreach (int c in cavity)
                for (int i = 0; i < 4; i++)
                {
                    var k = Key(_tets[c]!, i);
                    count[k] = count.GetValueOrDefault(k) + 1;
                }
            var star = new List<int[]>();
            foreach (int c in cavity)
                for (int i = 0; i < 4; i++)
                    if (count[Key(_tets[c]!, i)] == 1)
                    {
                        var s = _tets[c]!.ToArray();
                        s[i] = p;
                        star.Add(s);
                    }
            return star;
        }

        private bool TryInsert(int t)
        {
            var tet = _tets[t]!;
            int sub = _sub[t];
            var centre = (_nodes[tet[0]] + _nodes[tet[1]] + _nodes[tet[2]] + _nodes[tet[3]]) / 4;

            // A tentative interior vertex (removed again if the insertion doesn't help).
            int p = _nodes.Count;
            _nodes.Add(centre);
            _kinds.Add(NodeKind.Interior);
            _entities.Add(-1);
            _incident.Add([]);

            var cavity = new HashSet<int> { t };
            double StarQuality(HashSet<int> c) => Star(c, p).Min(Q);
            double current = StarQuality(cavity);
            while (cavity.Count < 30)
            {
                // Grow over a neighbour (same sub-cell) when that raises the star's quality.
                int bestAdd = -1;
                double bestQ = current;
                foreach (int c in cavity.ToList())
                {
                    var ct = _tets[c]!;
                    for (int i = 0; i < 4; i++)
                    {
                        var f = ct.Where((_, k) => k != i).ToArray();
                        foreach (int n in _incident[f[0]])
                        {
                            if (cavity.Contains(n) || _sub[n] != sub || !_incident[f[1]].Contains(n) || !_incident[f[2]].Contains(n)) continue;
                            cavity.Add(n);
                            double q = StarQuality(cavity);
                            cavity.Remove(n);
                            if (q > bestQ + Gain) { bestQ = q; bestAdd = n; }
                        }
                    }
                }
                if (bestAdd < 0) break;
                cavity.Add(bestAdd);
                current = bestQ;
            }

            var star = Star(cavity, p);
            double scale = double.PositiveInfinity;
            foreach (var s in star)
                foreach (int v in s)
                    if (v != p) scale = Math.Min(scale, (_nodes[v] - centre).Length);
            var position = Optimize(centre, [new(1, 0, 0), new(0, 1, 0), new(0, 0, 1)], scale,
                x => Qualities(p, x, star), x => x);
            _nodes[p] = position;

            double old = cavity.Min(Q);
            if (!(star.Min(Q) > old + Gain))
            {
                _nodes.RemoveAt(p);
                _kinds.RemoveAt(p);
                _entities.RemoveAt(p);
                _incident.RemoveAt(p);
                return false;
            }
            foreach (int c in cavity) RemoveTet(c);
            foreach (var s in star) AddTet(s, sub);
            return true;
        }
    }
}
