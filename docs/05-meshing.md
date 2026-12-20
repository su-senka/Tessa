# Meshing (`tessa mesh`)

`tessa mesh <run>...` meshes the exact nested geometry of finished runs
([exact nested geometry](04-geometry.md)) into 10-node tetrahedra with [Gmsh](https://gmsh.info), and
writes an Abaqus input file laid out like the one Neper writes, for the Mentat import.
Gmsh is GPL, so Tessa runs it as an external program and never links it; install it
(`brew install gmsh`, or a package or binary from gmsh.info), put it on `PATH` or set
`TESSA_GMSH`. `tessa doctor` checks for it.

```
tessa mesh <run dir>... [--max-size <h>] [--edge-factor <f>] [--min-size <m>] [--no-improve] [--gmsh <path>] [--timeout <s>]
```

## Output (`<run>/artifacts/mesh/`)

| File | Contents |
| --- | --- |
| `2scale.inp` | Part `tess`, nodes, `C3D10` elements, an element set `poly<N>` per sub-cell, node sets of the cube's faces, edges and corners (`x0` … `z1`, `x0y1` …, `x0y0z0` …) and element-face surfaces `x0` … `z1`: the same keywords, names and order as Neper's `.inp`. |
| `subcells.csv` | `geometry/subcells.csv` (grain, phase, orientation, eigenstrain, exact volume) plus `elements`, `volume_mesh` and `min_dihedral_degrees` (and `piece`, `family` when lamellae end inside grains, [model-options.md](03-model-options.md)). |
| `mesh_quality.json` | Sizes, Gmsh version, time and the quality measures below. |
| `nested.geo`, `mesh.msh`, `gmsh.log` | Gmsh's input, its raw output and its log. |

Sub-cell *N* (1-based, as in `subcells.csv` and `nested.tess`) is the element set
`poly<N>`, the numbering of Neper's `2scale.tess`.

## How it is meshed

The whole nested geometry is one Gmsh model: every vertex, edge and planar face once, every
sub-cell a volume. A face between two sub-cells is meshed once, so the mesh is conforming,
and since all faces are planar the elements fill every sub-cell exactly: mesh volumes equal
the exact volumes to rounding (about 1e-16).

Gmsh writes linear tetrahedra with every node classified on the geometry (vertex, edge,
face or interior); Tessa improves them (below) and adds the mid-edge nodes of the C3D10
elements, which are exact edge midpoints.

Element size: each geometry vertex gets `edge-factor` × its shortest edge, clamped to
`[min-size, max-size]` (defaults 3, 0.002 and 0.1, in cube edges), and Gmsh grades the size
in between. Thin layers and short edges so get small elements where they are, and the rest
of the cube elements of about `max-size`. Gmsh's Delaunay mesher runs single-threaded, so
the same geometry and sizes give the same mesh.

## Improvement (sliver removal)

Gmsh's Delaunay mesh leaves slivers (flat tetrahedra with dihedral angles near 0° or 180°),
mostly with all corners on faces, where Gmsh's own optimizer can't move nodes. Tessa improves
them by smoothing (nodes move within their face or edge), edge removal and 2-3 flips, and node
insertion, keeping only changes that raise the worst quality. The geometry never changes, so
sub-cell volumes stay exact and the mesh conforming. The best of up to 30 passes is kept;
`mesh_quality.json` → `improvement` records the operations and every pass's score.
`--no-improve` keeps Gmsh's mesh.

The narrowest wedge of the geometry (`geometry_smallest_dihedral_degrees`) bounds what any mesh
can reach. On a 200-grain specimen the improvement removes all but at most one element below
5° in 15–45 s.

## Quality (`mesh_quality.json`)

| Key | Meaning |
| --- | --- |
| `min_dihedral_degrees`, `min_dihedral_histogram` | Smallest dihedral angle of each element (70.5° for a regular tetrahedron) and its distribution. |
| `elements_with_dihedral_below` | Counts below 1°, 5° and 10°. |
| `below_5_degrees_in_lamellae`, `below_5_degrees_in_matrix` | Where the elements below 5° are. |
| `min_radius_ratio`, `elements_with_radius_ratio_below` | 3 × inradius / circumradius (1 for a regular tetrahedron). |
| `mesh_volume`, `max_subcell_volume_error`, `max_relative_subcell_volume_error` | Volume checks against the exact geometry. |
| `min_elements_per_subcell` | The smallest sub-cell's element count. |
| `geometry_smallest_dihedral_degrees` | The narrowest wedge of the geometry: a bound on the smallest dihedral of any mesh. |
| `improvement` | Operations done by the improvement, its time, the pass kept (`best_pass`) and every pass's score (`history`), and Gmsh's own smallest dihedral and count below 5°. |

Element shape is limited by the geometry itself only at its narrowest wedges (see above).

## Neper

`tessa mesh` replaces `neper -M`, which is several hundred times slower on the same geometry.
If you still use Neper 4.10 with Gmsh 4.15, run it on one thread (`OMP_NUM_THREADS=1 neper -M …`),
otherwise it fails with "Meshing of face 1 failed".
