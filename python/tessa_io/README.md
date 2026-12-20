# tessa_io

Loads the outputs of a Tessa run into pandas DataFrames. Needs only numpy and pandas.

```bash
pip install -e python/tessa_io          # or: uv pip install -e python/tessa_io
```

```python
import tessa_io

run = tessa_io.load_run("examples/tiny/result/first-release")
run.manifest["seed"]          # run.json as a dict
run.grains                    # results.json, one row per grain
run.lamellae                  # results.json, one row per lamella
run.fraction_check            # artifacts/fraction_check.csv
run.subcells                  # artifacts/geometry/subcells.csv
run.mesh_subcells             # artifacts/mesh/subcells.csv (after tessa mesh), or None

truth = tessa_io.load_ebsd_truth(run.path / "artifacts/ebsd/section-z-0.5.ang")
ebsd = tessa_io.load_ebsd_map(run.path / "artifacts/ebsd/section-z-0.5.ang")
```

The functions take a run directory (or a file in it); `load_results`, `load_fraction_check`,
`load_subcells` and `load_ebsd_truth` also take the file itself.

## What a run writes

`tessa run` writes, under the run directory:

| File | Contents | Loader |
|---|---|---|
| `run.json` | Manifest: Tessa version, seed, platform, model options, input checksums, solver outcome, stage timings, outputs; `config` is a complete config that repeats the run. | `load_manifest` |
| `artifacts/results.json` | One entry per grain: cell id, generator, radius, Feret interval, twinning analysis, orientations and lamellae. | `load_results` |
| `artifacts/fraction_check.csv` | Per grain: target vs placed twin volume fraction (see `docs/03-model-options.md`). | `load_fraction_check` |
| `artifacts/geometry/subcells.csv` | The exact nested geometry, one row per sub-cell (see `docs/04-geometry.md`). | `load_subcells` |
| `artifacts/geometry/nested.tess`, `nested.vtu` | The same geometry for Neper and ParaView. | — |
| `artifacts/data/` | Plain-text intermediates: `normals`, `volume_fractions`, `propensities` (`<cid> <values>`), `feret` (interval per grain), `volume_function`; `variant_ranks` with neighbour coupling. | — |
| `artifacts/neper/`, `small.tess`, `2scale.tess` | Neper inputs and outputs. | — |
| `logs/run.log` | Log. | — |

Later commands add `artifacts/mesh/` (`tessa mesh`: `2scale.inp`, `subcells.csv` with mesh
columns, `mesh_quality.json`) and `artifacts/ebsd/` (`tessa ebsd`: `.ang`/`.ctf` maps and
their `-truth.csv`).

## Tables

Lengths are in units of the cube's edge, volumes in units of the cube's volume, angles in
radians (Bunge Euler angles of the passive orientation, sample → crystal) unless named `_deg`.
Positions `t` along a grain's twin normal n are `t = (p − g) · n` with g the grain's generator.

**`grains`** (`load_results(...)[0]`), one row per grain in cell-id order:

| Column | Meaning |
|---|---|
| `cid` | Cell id (1-based line of the tessellation file). |
| `x`, `y`, `z`, `radius` | Generator and Laguerre weight radius. |
| `a`, `b` | Feret interval of the grain along its twin normal (t from a to b). |
| `volume` | Grain volume as the solver used it (whole Laguerre cell, not clipped to the cube). |
| `is_inner` | An inner grain (it may twin). |
| `volume_fraction` | Twin volume fraction the strain asks for. |
| `propensity`, `threshold` | Twinning propensity (Schmid factor) and the grain's threshold. |
| `n_x`, `n_y`, `n_z` | Twin plane normal (sample frame). |
| `phi1`, `Phi`, `phi2` | Grain (matrix) orientation. |
| `twin_phi1`, `twin_Phi`, `twin_phi2` | Twin (lamella) orientation. |
| `lamellae`, `lamella_volume` | Number of lamellae and their total volume (solver's measure). |
| `eps_xx` … `eps_zx` | Twinning strain (sample frame). |

**`lamellae`** (`load_results(...)[1]`), one row per lamella:

| Column | Meaning |
|---|---|
| `cid`, `lamella` | Grain and lamella number (1-based, the order in results.json). |
| `center`, `semi_width` | Lamella centre and half width along the normal (results.json `center`, `width`). |
| `t_lower`, `t_upper` | `center ∓ semi_width`. |
| `volume` | Its volume as the solver measured it (interpolated volume function, whole cell). |

**`fraction_check`**: as `artifacts/fraction_check.csv` — `cid`, `neper_id` (nullable),
`inner`, `twins`, `lamellae`, `target_fraction`, `solver_fraction`, `exact_fraction`,
`cube_volume`, `cube_fraction`, `segments`, `widths_written`, `orientations_written`,
`skipped_lamella_width`, `skipped_gap_width`.

**`subcells`**: as `subcells.csv` — `subcell` (1-based; the cell of `nested.tess` and the
`poly<N>` element set of the mesh), `grain` (1-based number in the geometry), `cid`, `layer`
(1-based along the normal), `phase` (`matrix` or `lamella`), `t_lower`, `t_upper`, `volume`
(exact, clipped to the cube), `volume_faces`, `phi1`, `Phi`, `phi2` (the sub-cell's
orientation: the twin's for a lamella), `eps_xx` … `eps_zx` (lamella eigenstrain; 0 in the
matrix); the mesh version adds `elements`, `volume_mesh`, `min_dihedral_degrees`.

**EBSD ground truth** (`load_ebsd_truth`): one row per map point; columns in `docs/07-ebsd.md`
(`index`, `row`, `col`, `x`, `y`, `u`, `v`, `px`, `py`, `pz`, `indexed`, `subcell`, `grain`,
`cid`, `lamella`, `phase` (`matrix`, `twin`, `outside`), `variant`, `phi1`, `Phi`, `phi2`,
`map_phi1`, `map_Phi`, `map_phi2`, `misorientation_deg`). Join it to `subcells` on `subcell`
or to `grains` on `cid`.

**EBSD map** (`load_ebsd_map`): a `.ang` or `.ctf` file Tessa wrote, as a table with `phi1`,
`Phi`, `phi2` in radians in the file's own Euler frame, `x`, `y`, the format's quality columns
and `indexed`. For EBSD analysis load the files with orix (`orix.io.load`) or MTEX; see
`docs/07-ebsd.md` for the frames.

## Tests

```bash
uv run --with pandas --with pytest pytest python/
```

The tests make a run of `examples/tiny` (seed 42) and a virtual EBSD map with the Tessa CLI
(`dotnet run`, about 20 s the first time); without the .NET SDK they are skipped. Set
`TESSA_TEST_RUN` to an existing run to use it instead.
