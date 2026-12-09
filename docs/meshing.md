# Meshing (`tessa mesh`)

`tessa mesh <run>...` meshes the exact nested geometry of finished runs
([geometry.md](geometry.md)) into 10-node tetrahedra with [Gmsh](https://gmsh.info), and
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
| `subcells.csv` | `geometry/subcells.csv` (grain, phase, orientation, eigenstrain, exact volume) plus `elements`, `volume_mesh` and `min_dihedral_degrees` (and `piece`, `family` when lamellae end inside grains, [model-options.md](model-options.md)). |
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

Delaunay meshers leave *slivers*: flat tetrahedra whose four corners are nearly coplanar,
with dihedral angles near 0° and 180°. Gmsh's own optimizer never moves nodes on faces, and
most of its slivers here have all four corners on faces of their sub-cell. Tessa improves
the mesh with the standard tools for this (Freitag & Ollivier-Gooch 1997, *Tetrahedral
mesh improvement using swapping and smoothing*; Klingner & Shewchuk 2007, *Aggressive
tetrahedral mesh improvement*), in passes over the tetrahedra with a dihedral angle below
15° (or above 165°):

- **Smoothing**: a node moves to raise the worst quality of the tetrahedra around it.
  Interior nodes move freely, nodes on a face within its plane, nodes on an edge along its
  line; geometry vertices don't move.
- **Edge removal and 2-3 flips**: an edge inside a sub-cell is removed and its ring of
  tetrahedra retriangulated optimally (dynamic programming), or two tetrahedra sharing a
  face become three around a new edge.
- **Insertion**: a node is inserted inside a sliver, its cavity grown over neighbouring
  tetrahedra while that helps, and the node placed optimally.

The quality is the smallest sine of the six dihedral angles, so near-0° and near-180°
angles are both poor. An operation is kept only if it raises the smallest quality of the
tetrahedra it replaces.

Local operations keep finding gains on tetrahedra near the 15° target long after the worst
ones stop improving, adding elements between 5° and 10°. Every pass is therefore scored —
fewer elements below 5°, then a larger smallest dihedral, then fewer below 10° — and the
passes stop after three in a row without a better score (at most 30); the best mesh seen is
kept. `improvement.history` in `mesh_quality.json` lists the score of every pass. Faces are planar and topological changes stay inside one sub-cell,
so the geometry never changes: sub-cell volumes stay exact and the mesh conforming.
`--no-improve` keeps Gmsh's mesh; `mesh_quality.json` → `improvement` records the
operations and Gmsh's own worst angle.

A wedge of the geometry with dihedral angle θ (`geometry_smallest_dihedral_degrees`) bounds
what any mesh can reach: the tetrahedron at its edge has a dihedral angle of at most θ.

On a 200-grain specimen with the default sizes:

| | Elements | Smallest dihedral | Below 5° | Below 10° | Improvement |
| --- | --- | --- | --- | --- | --- |
| ε = 0.05, Gmsh only | 301 000 | 0.56° | 157 | 694 | — |
| ε = 0.05, improved | 306 000 | 5.4° (largest 174.6°) | 0 | 54 | 14 s |
| ε = 0.2, Gmsh only | 386 000 | 0.11° | 324 | 1 327 | — |
| ε = 0.2, improved | 404 000 | 4.5° (geometry's wedge 5.3°) | 1 | 501 | 45 s |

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

## Compared with Neper

On the medium fixture's nested geometry (185 sub-cells), `neper -M` (Neper 4.10, Gmsh
4.15, one thread) took 1003 s for 62 000 elements: smallest dihedral 1.6°, 34 elements
below 5°. `tessa mesh` with the default sizes took 2 s for 116 000 elements: smallest
dihedral 1.5°, 36 below 5°; with `--edge-factor 4 --min-size 0.004`, 1 s for 83 000
elements and 35 below 5° (these figures are without Tessa's improvement). On a 200-grain
specimen, see the table above.

Neper 4.10 with Gmsh 4.15 fails ("Meshing of face 1 failed") unless it runs on one thread:
`OMP_NUM_THREADS=1 neper -M …`.

## Tried and rejected

Before Tessa's improvement, on the 200-grain specimen (Gmsh defaults: 301 000 elements,
157 below 5°):

| Variant | Elements | Below 5° |
| --- | --- | --- |
| [Mmg](https://www.mmgtools.org) 5.8 `-optim -nosurf` on Gmsh's linear mesh (faces kept) | 562 000 | 253 |
| Mmg `-nosurf -noinsert` (swaps and moves only) | 296 000 | 574 |
| Mmg `-nosurf -optimLES` | 411 000 | 413 |
| Mmg remeshing with faces allowed to move (`-hausd 1e-6`) | 52 000–1 045 000 | 1 317–2 180 |
| Gmsh with Netgen's optimizer (`Mesh.OptimizeNetgen`) | 393 000 | 119 |
| Gmsh frontal 3D / HXT | 357 000 / 288 000 | 199 / 141 |
| Smaller `--min-size` (0.001 … 0.0003) | 315 000–320 000 | 166–178 |
| `--edge-factor 2 --min-size 0.0003` | 603 000 | 91 |
| Smaller sizes at sub-cell edges with a narrow wedge (< 60–90°) | 465 000–851 000 | 147–204 |

Mmg keeps the volumes exact but leaves more poor elements than Gmsh alone. Of Gmsh's
elements below 5°, about three quarters have all four corners on two faces of their
sub-cell meeting at an ordinary angle (mostly 15–90°): flat elements along a sub-cell edge.
