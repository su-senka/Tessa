# Exact nested geometry

Every run computes the nested tessellation of the unit cube exactly, before (and
independently of) Neper: each grain inside the cube is split into the same gap and lamella
layers the Neper export describes, as convex polyhedra that share their faces. The result is
written to `<run>/artifacts/geometry/` and summarised in `run.json` under `geometry`.

| File | Contents |
| --- | --- |
| `nested.tess` | Neper tessellation file (format 3.5) with the structure of Neper's `2scale.tess`: one cell per sub-cell and a `**scale` section giving each cell's grain and layer. `neper -T -loadtess` reads it (statistics, visualisation; Neper 7 reads format 3.5 too, and the seed weights are 0 in both conventions); `neper -M` can mesh it. |
| `nested.vtu` | The same as VTK polyhedra, for ParaView. Cell data: `subcell`, `grain`, `layer`, `lamella`. |
| `subcells.csv` | One row per sub-cell: id, grain, cell id, layer, phase, layer bounds, exact volume, volume from the polyhedron, orientation and twinning eigenstrain. |
| `geometry_check.json` | The checks below. |

`tessa geometry <run>...` rebuilds these files for a finished run (for example one made
before Tessa computed them), from its `run.json` and `results.json`.

## Numbering

Sub-cells are numbered like Neper numbers the cells of `2scale.tess`: grain by grain in the
order of the Neper export (`seed`, `cell<i>`, `lam_wid`), then the grain's segments in
increasing position along its twinning normal. Sub-cell *k* of `subcells.csv` is therefore
the cell Neper would call *k*, and the element set `poly<k>` of a mesh of it, which is how
the Mentat scripts assign orientations.

Unlike the Neper export, no segment is dropped: a layer thinner than 0.001 is kept and
reported as the thinnest layer.

## How it is built

1. voro++ (`tessa_cell_polyhedra`, native ABI 5) gives every Laguerre cell clipped to the
   cube as a polyhedron, with the neighbouring cell or cube wall across each face.
2. Faces between two layers of a grain are the grain's cross-sections at the layer
   boundaries. Faces on a grain boundary are the two grains' common face split along the
   layers of both grains, so the pieces match on both sides. Faces on a cube wall are split
   along the grain's layers.
3. Vertices are identified symbolically, not by distance: an original cell vertex, the point
   where an original edge crosses a layer plane, or the point where two layer planes cross
   on a grain face. Each is computed once, so every face containing it uses the same
   coordinates. The only tolerance-based step merges the copies of an original vertex that
   neighbouring voro++ cells report (`weld_tolerance`, 1e-9; the largest distance merged is
   reported, typically 1e-14).
4. Every vertex lying on another face's edge is inserted into that edge, so faces meet edge
   to edge with no hanging vertices: the boundary of every sub-cell is closed.

## Checks (`geometry_check.json`, `run.json` → `geometry`)

| Key | Meaning |
| --- | --- |
| `watertight` | Every sub-cell is closed (each edge is shared by exactly two of its faces, in opposite directions) and every grain face voro++ reports has a partner. |
| `open_subcells`, `unpaired_grain_faces`, `empty_subcells` | The counts behind `watertight`; empty sub-cells are layers the grain doesn't reach (possible only when the rounded cube interval exceeds the grain). |
| `max_subcell_volume_error` | Largest difference between a sub-cell's volume from its faces and voro++'s exact volume of the same layer. |
| `max_grain_volume_error` | The same for whole grains (sum of their layers). |
| `max_twin_fraction_error` | Largest difference between a grain's twin fraction in the cube from the polyhedra and from voro++ (`cube_fraction` in `fraction_check.csv`). |
| `cube_volume` | Total volume of the sub-cells (1). |
| `min_vertex_separation`, `smallest_features` | The thinnest layer, shortest edge, smallest face and smallest dihedral angle: what a mesher has to resolve. |

On a specimen of 200 grains in the cube (ε = 0.05 and 0.2, κ = 0, the default model) the
geometry is watertight with about 600 and 750 sub-cells, volume errors of about 1e-16 and
twin fractions within 1e-12 of voro++'s, in about 0.2 s. Neper loads `nested.tess` and
reports the same volumes. The smallest features there are a layer 0.0004 thick, edges of
5e-6 and dihedral angles of 5°: the hard part for meshing.
