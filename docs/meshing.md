# Meshing (`tessa mesh`)

`tessa mesh <run>...` meshes the exact nested geometry of finished runs
([geometry.md](geometry.md)) into 10-node tetrahedra with [Gmsh](https://gmsh.info), and
writes an Abaqus input file laid out like the one Neper writes, for the Mentat import.
Gmsh is GPL, so Tessa runs it as an external program and never links it; install it
(`brew install gmsh`, or a package or binary from gmsh.info), put it on `PATH` or set
`TESSA_GMSH`. `tessa doctor` checks for it.

```
tessa mesh <run dir>... [--max-size <h>] [--edge-factor <f>] [--min-size <m>] [--gmsh <path>] [--timeout <s>]
```

## Output (`<run>/artifacts/mesh/`)

| File | Contents |
| --- | --- |
| `2scale.inp` | Part `tess`, nodes, `C3D10` elements, an element set `poly<N>` per sub-cell, node sets of the cube's faces, edges and corners (`x0` … `z1`, `x0y1` …, `x0y0z0` …) and element-face surfaces `x0` … `z1`: the same keywords, names and order as Neper's `.inp`. |
| `subcells.csv` | `geometry/subcells.csv` (grain, phase, orientation, eigenstrain, exact volume) plus `elements`, `volume_mesh` and `min_dihedral_degrees`. |
| `mesh_quality.json` | Sizes, Gmsh version, time and the quality measures below. |
| `nested.geo`, `mesh.msh`, `gmsh.log` | Gmsh's input, its raw output and its log. |

Sub-cell *N* (1-based, as in `subcells.csv` and `nested.tess`) is the element set
`poly<N>`, the numbering of Neper's `2scale.tess`.

## How it is meshed

The whole nested geometry is one Gmsh model: every vertex, edge and planar face once, every
sub-cell a volume. A face between two sub-cells is meshed once, so the mesh is conforming,
and since all faces are planar the elements fill every sub-cell exactly: mesh volumes equal
the exact volumes to rounding (about 1e-16).

Element size: each geometry vertex gets `edge-factor` × its shortest edge, clamped to
`[min-size, max-size]` (defaults 3, 0.002 and 0.1, in cube edges), and Gmsh grades the size
in between. Thin layers and short edges so get small elements where they are, and the rest
of the cube elements of about `max-size`. Gmsh's Delaunay mesher runs single-threaded, so
the same geometry and sizes give the same mesh.

## Quality (`mesh_quality.json`)

| Key | Meaning |
| --- | --- |
| `min_dihedral_degrees`, `min_dihedral_histogram` | Smallest dihedral angle of each element (70.5° for a regular tetrahedron) and its distribution. |
| `elements_with_dihedral_below` | Counts below 1°, 5° and 10°. |
| `below_5_degrees_in_lamellae`, `below_5_degrees_in_matrix` | Where the elements below 5° are. |
| `min_radius_ratio`, `elements_with_radius_ratio_below` | 3 × inradius / circumradius (1 for a regular tetrahedron). |
| `mesh_volume`, `max_subcell_volume_error`, `max_relative_subcell_volume_error` | Volume checks against the exact geometry. |
| `min_elements_per_subcell` | The smallest sub-cell's element count. |

Element shape is limited by the geometry itself: where two grains' layer planes cross a
grain boundary at a shallow angle, the boundary face contains thin wedges, and the
triangles and tetrahedra there can't be well shaped at any size.

## Compared with Neper

On the medium fixture's nested geometry (185 sub-cells), `neper -M` (Neper 4.10, Gmsh
4.15, one thread) took 1003 s for 62 000 elements: smallest dihedral 1.6°, 34 elements
below 5°. `tessa mesh` with the default sizes took 2 s for 116 000 elements: smallest
dihedral 1.5°, 36 below 5°; with `--edge-factor 4 --min-size 0.004`, 1 s for 83 000
elements and 35 below 5°. On a 200-grain specimen (600–750 sub-cells), the defaults give
300 000–390 000 elements in 7–9 s, with 0.05–0.08 % of them below 5°.

Neper 4.10 with Gmsh 4.15 fails ("Meshing of face 1 failed") unless it runs on one thread:
`OMP_NUM_THREADS=1 neper -M …`.

## Tried and rejected

On the 200-grain specimen (Gmsh defaults: 301 000 elements, 157 below 5°):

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
