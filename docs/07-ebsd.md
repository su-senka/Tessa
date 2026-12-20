# Virtual EBSD maps

`tessa ebsd` writes an exact planar section of a finished run as an EBSD map: the section of
the run's nested geometry (see [geometry.md](04-geometry.md)) sampled on a regular grid, in the
EDAX/TSL `.ang` and Oxford `.ctf` formats, with a CSV of the ground truth at every point. The
maps load in MTEX and orix like measured ones, so EBSD analysis (grain reconstruction, twin
detection, boundary statistics) can be checked against what the microstructure really is.

```bash
tessa ebsd <run dir> [--plane x|y|z] [--offset <d>] [--normal "a b c"] [--step <s>]
                     [--grid square|hex] [--format ang|ctf|both] [--noise <deg>] [--non-indexed <f>]
                     [--seed <n>] [--scale <µm per cube edge>] [--out <path prefix>]
```

| Option | Meaning |
|---|---|
| `--plane`, `--offset` | Axis plane at a coordinate, default `z = 0.5`. |
| `--normal "a b c"` | Oblique plane `n̂ · p = offset` instead (default offset: through the cube's centre). |
| `--step` | Grid step in units of the cube's edge (default 0.005: 200 × 200 points on an axis plane). |
| `--grid hex` | Hexagonal grid (`.ang` only; `.ctf` has square grids only). |
| `--format` | `ang` (default), `ctf` or `both`. |
| `--noise` | Orientation noise: each point's orientation is turned by a random rotation whose rotation vector has independent normal components with this standard deviation (degrees). The mean misorientation is then about 1.6 × the value. |
| `--non-indexed` | Share of points, chosen at random, written as not indexed. |
| `--seed` | Seed of the noise and the non-indexed points (default 1). |
| `--scale` | Micrometres per cube edge in the files' positions and steps (default 1). |
| `--out` | Path prefix; default `<run>/artifacts/ebsd/section-<axis>-<offset>`. |

It writes `<prefix>.ang` and/or `<prefix>.ctf`, and `<prefix>-truth.csv`. The run's geometry is
rebuilt from `run.json` and `results.json` (as `tessa geometry` does), so the run's input files
must still be where its config points.

On the desktop the Section page's share menu has **Export EBSD Map…** (see
[desktop.md](01-desktop.md)): the plane on screen, square grid, step 0.0025, no noise.

## The grid

The map covers the bounding rectangle of the cube's section. Points are pixel centres: column
*i*, row *j* samples the plane at `u = u_min + (i + ½)·step`, `v = v_max − (j + ½)·row step`;
the files give positions from 0 (`x = i·step`, `y = j·row step`, times `--scale`). On a
hexagonal grid the row step is `step·√3/2` and every second row (the 2nd, 4th, …) has one point
fewer and starts half a step to the right (`NCOLS_ODD`, `NCOLS_EVEN` in the `.ang` header).
Points of an oblique map that fall outside the cube's section are written as not indexed and
have phase `outside` in the ground truth.

## Frames and Euler angles

The section plane has the basis (U, V, N) of the Section page (U to the right, V up, N towards
the viewer; for axis planes x → (y, z), y → (z, x), z → (x, y)). The map is laid out as the page
shows it, in the EBSD convention of x to the right and y down:

- **map frame**: x = U, y = −V, z = x × y = −N (into the map).

Both formats use Bunge (ZXZ) Euler angles of the passive orientation (sample → crystal), as
everywhere in Tessa, but each refers them to its vendor's Euler frame, which differs from the
map frame:

| File | Units | Euler frame | Map frame from the Euler frame |
|---|---|---|---|
| `.ang` (EDAX/TSL, "setting 2") | radians | A1 = V (up), A2 = −U (left), A3 = N | 180° about x − y |
| `.ctf` (Oxford CS0) | degrees | X0 = U (right), Y0 = V (up), Z0 = N | 180° about x |

For a z section (U, V, N) = (x, y, z): the `.ctf` angles are the run's own (`subcells.csv`), and
the `.ang` φ1 is 90° less. φ1 and φ2 are in [0, 2π) (`.ctf`: [0°, 360°)), Φ in [0, π].

The ground truth gives each point's exact orientation both in the cube frame and in the map
frame, so the files can be checked either way.

### MTEX

MTEX corrects the Euler frame to the map frame on import; give the correction explicitly, since
its defaults changed between versions:

```matlab
% MTEX 6.x
ebsd = EBSD.load('section-z-0.5.ang', 'convertEuler2SpatialReferenceFrame', 'setting 2');
ebsd = EBSD.load('section-z-0.5.ctf', 'convertEuler2SpatialReferenceFrame');

% MTEX 7.x
ebsd = EBSD.load('section-z-0.5.ang', 'setting', 2);
ebsd = EBSD.load('section-z-0.5.ctf', 'EulerCorrection', rotation.byAxisAngle(xvector, 180*degree));
```

After this, `ebsd.orientations` are in the map frame (x right, y down, z into the map; plot with
`plottingConvention.default('y↓→x')` to see the map as the Section page shows it) and agree with
`map_phi1, map_Phi, map_phi2` of the ground truth. Note: MTEX 6 without `'setting 2'` assumes
setting 1, and MTEX 7 assumes a 180° rotation about y for `.ctf` files; both would turn our
orientations by 180° about the map normal.

### orix

```python
from orix import io
xmap = io.load("section-z-0.5.ang")   # or .ctf
```

orix reads the Euler angles as they are (no frame correction), so `xmap.rotations` are in the
file's Euler frame above; positions `xmap.x`, `xmap.y` are the file's. orix reads square grids
only (no `HexGrid`). Not-indexed points get phase id −1 (from CI = −1 in `.ang`, phase 0 in
`.ctf`).

## File contents

**`.ang`**: one phase, `NiTi` (B2 austenite), `Symmetry 43` (cubic m-3m), lattice constants
3.015 Å and 90°; `GRID: SqrGrid` or `HexGrid`, `XSTEP`, `YSTEP`, `NCOLS_ODD`, `NCOLS_EVEN`,
`NROWS`. Ten columns per point: φ1 Φ φ2 (radians), x, y, IQ, CI, phase, SEM signal, fit.
Indexed points have phase 1, IQ 100, CI 1; not-indexed points have Euler angles 4π, IQ 0 and
CI −1 (EDAX's convention, which MTEX and orix use). IQ, CI, SEM (0) and fit (0) are
placeholders.

**`.ctf`**: `XCells`, `YCells`, `XStep`, `YStep`; one phase `3.015;3.015;3.015  90;90;90  NiTi
11 221` (Laue group 11 = m-3m, space group 221 = Pm-3m). Columns Phase X Y Bands Error Euler1
Euler2 Euler3 MAD BC BS. Indexed points: phase 1, 10 bands, error 0, MAD 0.5, BC and BS 200;
not indexed: phase 0, error 3 (no solution), zeros.

## Ground truth (`<prefix>-truth.csv`)

One row per grid point, in the files' order:

| Column | Meaning |
|---|---|
| `index`, `row`, `col` | Point number (0-based, the files' row order), grid row and column. |
| `x`, `y` | Position in the files (µm = cube units × `--scale`). |
| `u`, `v` | The point sampled, in the plane's (U, V) coordinates (cube units). |
| `px`, `py`, `pz` | The same point in the cube. |
| `indexed` | 1 if the files give an orientation, 0 if not indexed (or outside). |
| `subcell` | Sub-cell (1-based, as `geometry/subcells.csv` and `nested.tess`); 0 outside. |
| `grain`, `cid` | Its grain: number in the geometry (1-based, as `subcells.csv`) and cell id (as `results.json`). |
| `lamella` | Lamella number in the grain (1-based along the twin normal); 0 in the matrix. |
| `phase` | `matrix`, `twin` or `outside`. |
| `variant` | For twin points, the grain's twin variant: the 1-based index of its {114} twin system in Tessa's catalogue (in the run's symmetry order); 0 otherwise. |
| `phi1`, `Phi`, `phi2` | Exact orientation, Bunge, radians, cube frame (as `subcells.csv`). |
| `map_phi1`, `map_Phi`, `map_phi2` | The same in the map frame. |
| `misorientation_deg` | Angle between the written and the exact orientation (the noise; without symmetry). |

The Python package in `python/tessa_io` loads it as a DataFrame (`load_ebsd_truth`).
