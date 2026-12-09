# Tessa

Tessa simulates deformation twinning in NiTi shape-memory alloy polycrystals. For each grain
of a Laguerre tessellation it determines the most likely {114} twinning system from the grain
orientation, predicts the twinned volume fraction for a given macroscopic strain, and places
twin lamellae inside the grain to match that fraction.

It is written in C# (.NET 10). Grain geometry is computed with [voro++](https://math.lbl.gov/voro++/)
through a small native library (`native/`, called via P/Invoke) that `dotnet build` compiles with CMake.

## Quick start

```bash
dotnet build Tessa.slnx -c Release

dotnet run --project src/Tessa.Cli -- validate-config --config ./examples/tiny/config.json
dotnet run --project src/Tessa.Cli -- run --config ./examples/tiny/config.json --seed 7 --run-id first-release --run-workdir-policy target_subdir
dotnet run --project src/Tessa.Cli -- doctor
```

Outputs go to `examples/tiny/result/first-release/`; see `examples/tiny/README.md`.

To simulate a new grain structure from the thesis model instead of the example's five grains:

```bash
dotnet run --project src/Tessa.Cli -- generate-inputs --out ./my-inputs --seed 1
```

and point a config's `tessellation_path`, `inner_cells_path`, `neighbor_matrix_path` and
`orientation_sample_path` at the files it writes.

## Desktop app

```bash
dotnet run --project src/Tessa.Desktop
```

Runs simulations from an editable configuration, lists and inspects runs (overview, grains
table, exact sections through the microstructure, charts, files, log), shows any Neper
`.tess` file in the same section and 3D views, and hosts the grain-structure (input generation),
orientation-sampling and regression tools. See
[docs/desktop.md](docs/desktop.md).

Packages (self-contained, no .NET needed): `packaging/macos/package.sh` builds `Tessa.app`,
a disk image and a standalone `tessa`; `packaging/portable/package.sh` builds the CLI and
the desktop app for Linux and Windows (see [docs/packaging.md](docs/packaging.md)). On
Windows and Linux the app shows its menu in the window and uses Ctrl for ⌘.

## Commands

```
tessa run --config <path> [--seed <n>] [--run-id <id>] [--run-workdir-policy runs_subdir|target_subdir]
          [--solver-backend deterministic|annealing] [--no-neper]
tessa validate-config --config <path>
tessa generate-inputs (--config <path> | --out <dir>) [--seed <n>] [--intensity <λ0>] [--mu <µ0>] [--sigma <σ0>]
                      [--tolerance <t>] [--kappa … --u … --v …] [--moving-average]
                      [--aspect <a> --axis "x y z"] [--size-correlation <ρ>] [--force]
tessa sample-orientations --out <path> [--neighbors <M> | --config <path>] [--kappa k1,k2 --u "x y z;…" --v "x y z;…"]
                          [--moving-average] [--input <orientation file>] [--seed <n>]
                          [--interaction <θ> --tessellation <path> [--weights w0|w1|w2] [--sweeps <n>]]
tessa export <run dir | results.json>... --out <dir> [--labels <csv>] [--all-cells]
tessa geometry <run dir>...
tessa mesh <run dir>... [--max-size <h>] [--edge-factor <f>] [--min-size <m>] [--no-improve] [--gmsh <path>]
tessa study <study.json | study dir> [--jobs <n>] [--plan | --summary | --package <zip>]
tessa fit --data <csv> --formula "y ~ terms" [--compare "y ~ terms"] [--json <path>] [--grid "x=lo:hi:n,…" --grid-out <csv>]
          [--plot <prefix> [--curve "x=lo:hi"]]
tessa plot distributions --run [label=]<run>... --out <prefix>
tessa plot lamellae --run <run> --out <prefix>
tessa plot lamella-counts --study <study> --x <key> [--by <key>] --out <prefix>
tessa plot disorientations --run <run>... [--permutations <n>] [--seed <n>] --out <prefix>
tessa plot boundaries --run <run>... --out <prefix>
tessa plot tsed-lin --run <run>... [--grid <n>] [--c11 <GPa>] [--c12 <GPa>] [--c44 <GPa>] --out <prefix>
tessa plot marking-tests --run <run>... [--groups 1,10,…] [--permutations <n>] [--seed <n>] --out <prefix>
          (distributions, lamellae, lamella-counts, disorientations, boundaries, tsed-lin, marking-tests: --study <study> [--where key=value]... [--by key]... [--labels a,b,…])
tessa plot grains --tessellation <t> --inner-cells <f> [--neighbors <M>] [--volumes <stcell>] --out <prefix>
tessa plot sections --run <run>... [--planes <n>] [--seed <s>] [--align-cutoff <deg>] [--min-segment <l>] --out <prefix>
tessa ebsd <run dir> [--plane x|y|z] [--offset <d>] [--normal "a b c"] [--step <s>] [--grid square|hex]
           [--format ang|ctf|both] [--noise <deg>] [--non-indexed <f>] [--seed <n>] [--scale <µm>] [--out <prefix>]
tessa doctor
```

- `validate-config` checks config keys, types and paths without running anything.
- `run` validates the config, applies the command-line overrides and runs the pipeline,
  printing each stage to stderr. Ctrl+C stops it cleanly between steps.
- `generate-inputs` generates a simulation's four inputs (tessellation, inner cells,
  neighbour matrix, orientations) from the thesis model: a Poisson–Gaussian Laguerre
  tessellation whose radii are fitted to truncated-Gaussian grain volumes. See
  [docs/generating-inputs.md](docs/generating-inputs.md).
- `sample-orientations` writes one orientation per grain (port of the original `osamp.py`):
  uniformly random or textured (κ, u, v components), optionally averaged over each grain's
  neighbours. With the default seed 42 it reproduces the original's output exactly
  (moving average: to within 1e-14). Without options it uses the config's `kappa`, `us`, `vs`,
  `use_moving_average` and `neighbor_matrix_path`. `--interaction θ` samples from the pairwise
  interaction model of Karafiátová et al. (2023) instead (see
  [docs/generating-inputs.md](docs/generating-inputs.md#interaction-model)).
- `export` writes the analysis tables of one or more runs (searched recursively): `runs.csv`
  (incl. the twinned volume fraction `VL_from_results`), `cells.csv`, `lamellae.csv` (positions
  normalised by the Feret length) and `cells_local.csv`. Run metadata comes from `run.json`;
  `--labels` joins study-specific columns (e.g. realization, outlier flags).
- `fit` replaces the R regressions: least squares with R-style formulas (`0 +`, `a:b`,
  `I(expr)`, categorical columns), printed like `summary(lm(...))`, with `--compare` for
  `anova(reduced, full)`, prediction grids and figures (diagnostics, fitted curves, grid
  heatmap). Results agree with R to 1e-10.
- `plot` draws the thesis figures: propensity and volume-fraction histograms per run, the
  density of lamella positions and widths, and neighbour counts and volumes of inner grains.

See [docs/python-port.md](docs/python-port.md) for how each former Python/R script maps to
these commands.
- `geometry` rebuilds the exact nested geometry of finished runs (see below).
- `mesh` meshes finished runs with Gmsh into 10-node tetrahedra: `2scale.inp` laid out like
  Neper's (`poly<N>` element sets), per-sub-cell volumes and a quality report; Tessa
  removes Gmsh's slivers (smoothing, flips, insertion) without changing the geometry. See
  [docs/meshing.md](docs/meshing.md).
- `study` runs a parameter grid (any config keys) × realizations in parallel, continues an
  interrupted study, and writes `study.csv` (one row per run, ready for `tessa fit`) and
  per-grid-point summaries in the paper's form: mean, SD and the 95% Student-t interval. Mesh
  its runs afterwards with `tessa mesh`. See [docs/studies.md](docs/studies.md).
- `plot sections` cuts runs with random planes and reports what an EBSD map would show: grain
  and lamella sections, which section polygons touch (with disorientations), and whether twin
  traces meet and line up across grain boundaries (see
  [docs/studies.md](docs/studies.md)).
- `ebsd` writes an exact section of a run as a virtual EBSD map (EDAX `.ang`, Oxford `.ctf`) on a
  square or hexagonal grid, optionally with orientation noise and non-indexed points, and the
  ground truth of every point (grain, lamella, phase, variant, orientation) as CSV. See
  [docs/ebsd.md](docs/ebsd.md) for the Euler conventions and how to load the maps in MTEX and orix.
- `doctor` checks the .NET runtime, the native voro++ library, Neper, Gmsh and CMake.

Each run creates a workspace under `target_path`:

- `runs_subdir` (default): `target_path/runs/<run_id>/`
- `target_subdir`: `target_path/<run_id>/`

## Python

`python/tessa_io` is a small package (numpy and pandas only) that loads a run's outputs —
`results.json`, `fraction_check.csv`, `subcells.csv`, the ground truth of virtual EBSD maps —
into pandas DataFrames, with the tables documented in its
[README](python/tessa_io/README.md).

## Reproducibility

The same config and seed give bit-identical results on the same platform. Across operating
systems, results agree to the last digit or two: each system's math library rounds sin, cos,
exp, … differently in the last bit, so numbers may differ by about 1e-15 relative. Every run writes `run.json` into its
workspace with the Tessa version (including the git commit), platform, model options, input
file checksums, solver outcome, stage timings and outputs. Its `config` section is a complete
config with the effective seed filled in — load it as a config file to repeat the run exactly,
even when the original seed was random.

Each run also writes `fraction_check.csv`: per grain, the target twin volume fraction next
to the fraction the solver placed, the exact fraction of those lamellae (voro++), the exact
fraction inside the unit cube, and whether the Neper input lost any segments. See
[docs/model-options.md](docs/model-options.md#twin-volume-fraction-check).

## Exact nested geometry

Before Neper runs, every run builds the nested tessellation of the unit cube exactly: each
grain split into its gap and lamella layers, as convex polyhedra with shared faces, numbered
like Neper's `2scale.tess` cells. It is written to `artifacts/geometry/` as a Neper
tessellation (`nested.tess`), a ParaView file (`nested.vtu`) and a per-sub-cell table
(`subcells.csv`), with checks (watertight, volumes against voro++, smallest features) in
`run.json`. See [docs/geometry.md](docs/geometry.md).

## Performance

The voro++ volume functions are computed on all cores, and the results are bit-identical for
any thread count. On a synthetic 8 000-grain tessellation (Apple silicon, 10 cores, without the
Neper run), a deterministic run takes about 1.8 s and an annealing run about 3.4 s. With
`"model": { "random_streams": "per-grain" }`, lamella placement also runs in parallel (see
below).

## Model options

The optional `model` config section switches on corrections of the reference model (exact
cell volumes, full-precision geometry, canonical normal signs), restores the original
code's twinning-normal signs and lamella placement rules, gives each grain its own random stream so lamellae are
placed in parallel, or restores the original Neper export (`consistent_neper_export`,
`neper_regularization`). Without it, results match the reference model pinned by the
regression tests. See [docs/model-options.md](docs/model-options.md).

## Twinning thresholds

A grain twins when its twinning propensity exceeds a critical value that depends on its
volume V through the Hall–Petch function h(V) = (6V/π)^(−1/6), interpolated linearly in h
between the smallest and the largest grain. The two end values are the optional config keys
`critical_propensity_smallest_cell` (default 0.4) and `critical_propensity_largest_cell`
(default 0.2), the values of the original code.

## Repository layout

| Path | Contents |
| --- | --- |
| `src/Tessa.Crystallography` | NiTi lattices, B2/B19′ symmetry, twin systems, per-grain twinning analysis |
| `src/Tessa.Solver` | Lamella placement: deterministic (Matérn hard-core + width search) and simulated annealing |
| `src/Tessa.Runner` | Pipeline orchestration and file formats |
| `src/Tessa.Config` | JSON config loading and validation |
| `src/Tessa.Microstructure` | Input generation: Poisson–Gaussian Laguerre tessellations, inner cells, neighbour matrix |
| `src/Tessa.Voronoi` | Feret intervals, volume functions and cell polyhedra via the native voro++ library |
| `src/Tessa.Geometry` | Exact nested tessellation (grains split into layers, shared faces), `.tess` and `.vtu` writers |
| `src/Tessa.Meshing` | Meshing with Gmsh (external process): `.geo` writer, `.msh` reader, element quality, Abaqus `.inp` writer |
| `src/Tessa.Analysis` | Results tables, histograms, 2D KDE, linear regression |
| `src/Tessa.Studies` | Studies: parameter grid × realizations, paired seeds, resumable runs, summary tables |
| `src/Tessa.Plotting` | Thesis figures (ScottPlot) |
| `src/Tessa.Texture` | Orientation sampling (textured, moving average) with NumPy's random stream |
| `src/Tessa.Neper` | Two-scale Neper tessellation (grains split into twin lamellae) |
| `src/Tessa.Infra` | Processes, logging, `.tess` I/O |
| `src/Tessa.Cli` | The `tessa` command-line tool |
| `src/Tessa.Desktop` | Desktop app (Avalonia, macOS-first) |
| `packaging/macos/` | `package.sh` (app bundle, disk image, CLI archive), Info.plist, entitlements, icon |
| `packaging/portable/` | `package.sh` for Linux and Windows (CLI and desktop archives, smoke test) |
| `native/` | `tessa_voro` C library (CMake) and the vendored voro++ sources |
| `tests/Tessa.UnitTests` | Unit tests |
| `tests/Tessa.Desktop.Tests` | Desktop view models and headless rendering of every page |
| `tests/Tessa.RegressionTests` | Approved-output snapshots, end-to-end and native-tool checks, legacy parity |

## Tests

```bash
dotnet test Tessa.slnx
```

`Tessa.RegressionTests` pins the complete simulation output. If a change is meant to alter
results, regenerate the snapshots with `TESSA_UPDATE_SNAPSHOTS=1 dotnet test Tessa.slnx` and
review the diff (see `tests/Tessa.RegressionTests/Fixtures/README.md`).

## External dependencies

- **CMake ≥ 3.16 and a C++17 compiler** — `dotnet build` uses them to build `libtessa_voro`
  into `artifacts/native/` and copies it next to each app. Set `TESSA_NATIVE_LIB` to load a
  library from elsewhere.
- **[Neper](https://neper.info/)** — builds the two-scale tessellation (`small.tess`: grains,
  `2scale.tess`: grains split into lamellae). Must be on `PATH` (or set `TESSA_NEPER`); with
  `tessa run --no-neper` only its input files are written (`artifacts/neper/`). Neper 4.10
  through 7 work: Tessa reads the version (`neper --version`) and, for Neper 7, writes the
  seed weights as Laguerre weights w = r² and uses the new option names (`-reg`); for older
  versions, or without Neper, the input files are the original ones byte for byte. `run.json`
  records the version under `neper`, and `tessa doctor` reports it.
- **[Gmsh](https://gmsh.info/)** (optional) — `tessa mesh` runs it as an external program
  (GPL, never linked). On `PATH` or set `TESSA_GMSH`.

## Third-party components

`native/third_party/voro` (voro++) is vendored, with one guarded patch in `common.hh`
(`VOROPP_THROW_ON_FATAL`: fatal errors throw instead of exiting the host process) and the
upstream fix of the radical (Laguerre) cell checks in `rad_option.hh`, which voro++ 0.4.6
got wrong for some radii (overlapping cells). Upstream attribution: Chris H. Rycroft /
Lawrence Berkeley National Laboratory. Its BSD-3-Clause-style license is preserved at
`native/third_party/voro/src/README`.

## Prior version

Tessa is a rewrite of Lamella, the original Python research code (version 2.2), which is kept in a
separate repository for reproducing the earlier results.
