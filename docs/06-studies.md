# Studies

A study runs one base config over a grid of parameter values, several realizations per grid
point, and summarizes the results per grid point:

```
tessa study path/to/study.json --jobs 4
tessa mesh path/to/runs/*          # optional, afterwards
```

## study.json

```json
{
  "base_config": "../config.json",
  "realizations": 10,
  "seed": 2026,
  "grid": {
    "kappa": [0, 10, 20],
    "macroscopic_strain": [0.15, 0.2, 0.25]
  }
}
```

| Key | Meaning |
| --- | --- |
| `base_config` | The config every run starts from (relative to study.json). Its input paths resolve against its own folder. |
| `realizations` | Runs per grid point. |
| `grid` | Config keys and the values to cross, in order (the last key varies fastest). Any top-level config key except `seed`, `target_path`, `run_id`, `run_workdir_policy` and `orientation_sample_path`, or `model.<option>`; and the study's own input keys below. Without a grid the study only repeats the base config. |
| `seed` | Study seed (optional). Without it a random seed is drawn, recorded in `study_manifest.json` and reused when the study continues. |
| `geometry` | `"fixed"` (default): every run uses the base config's tessellation. `"regenerate"`: each realization generates its own (as `tessa generate-inputs`). |
| `generation` | With `"regenerate"`: `intensity`, `mu`, `sigma`, `tolerance` of the Poisson–Gaussian Laguerre tessellation (defaults 100, 5.1, 1.3, 0.01), and `aspect`, `axis` of its stretch (default 1, `[0, 0, 1]`; see [generating inputs](02-generating-inputs.md#morphological-texture)). |
| `neper` | `true` runs Neper's two-scale tessellation in every run (default `false`; `tessa mesh` doesn't need it). |
| `description` | Free text, kept in the manifest. |

Two grid keys change the study's inputs instead of the run config ([morphological
texture](02-generating-inputs.md#morphological-texture)):

| Grid key | Label | Meaning |
| --- | --- | --- |
| `generation.aspect` | `aspect` | Stretch of the tessellation along `generation.axis`; with `"regenerate"` only. Each realization generates one tessellation per value (`inputs/r<k>/geometry-aspect-<a>`). |
| `size_correlation` | `rho` | ρ in [−1, 1]: each texture's orientation sample is reassigned among the inner cells so that grain size and alignment are correlated. Fixed or regenerated geometry, not with the moving average. The sample's `.json` record gives the realized Spearman correlation. |

At ρ = 0 the sample is the plain one (the same file as without the key), so runs are paired
across ρ: the same orientations, assigned differently.

## Realizations and seeds

A realization is one draw of everything random: the grain orientations, the solver's seed
and, with `"regenerate"`, the tessellation. All grid points of a realization share these
draws, so grid points are compared on the same microstructures (a paired design, as in the
paper's simulation set): two runs of realization 3 differ only in the grid values. Runs with
different textures (`kappa`, `us`, `vs`, `use_moving_average`) get different orientation
samples, drawn with the same seed.

The seeds come from the study seed (SplitMix64 per realization and purpose), so a study
with the same seed gives the same runs on any machine. Each run's `run.json` records its
seed and config as usual.

## Folder

```
study.json
study_manifest.json   Tessa version, seed, plan and the status of every run (and its error)
runs/<id>/            one run per grid point × realization, e.g. kappa-20_eps-0p15_r03
inputs/r<k>/          orientation samples (and, regenerated, geometry/) of realization k
study.csv             one row per run: grid values, realization, seed, status, quantities
summary.csv           per grid point and quantity: n, mean, sd, ci_low, ci_high
summary.md            the same as tables, the last grid key across
```

Folder names shorten the common keys (`eps`, `zeta1`, `zeta2`, `lmax`) and write values
without dots or minus signs (`0.15` → `0p15`, `-1` → `m1`).

## Continuing and changing a study

A run is finished when its `run.json` exists. `tessa study` again keeps finished runs,
deletes unfinished run folders and runs them again (with the same seeds, so with the same
results); failed runs are retried. Ctrl+C stops the study; the runs in progress stop at their
next step and count as unfinished.

Adding realizations or grid values extends the study; run folders that no longer belong to
the plan (a removed grid value) are left alone and left out of the tables. A finished run
whose seed or config differs from what the study now plans (the study seed changed, or the
base config was edited) stops the study with an error instead of mixing runs: move `runs/`
away or restore study.json and the base config. `--plan` lists the runs and their state without running anything;
`--summary` only rewrites the tables.

## Quantities

Over the inner grains, as in the thesis tables:

| Column | Quantity |
| --- | --- |
| `vl` | Twinned volume fraction V_L: lamella volume over grain volume (`VL_from_results`) |
| `twinned_share` | Share of grains with lamellae |
| `lamellae_per_twinned` | Mean number of lamellae in a twinned grain |
| `cube_fraction` | Twinned volume fraction of the unit cube in the exact geometry (run.json `fraction_check.cube`) |

Each summary cell is `mean (SD)` over the realizations with the 95% confidence interval for
the mean, mean ± t(0.975, n − 1)·SD/√n, as in the paper. NaN values (e.g. no twinned grain)
are left out of n.

### Outliers

`study.csv` has a `<quantity>_outlier` column (1 or 0) for every quantity, and summary.md
lists the flagged runs. The rule: a run is an outlier in a quantity when its value lies
outside Tukey's fences of its grid point, [Q1 − 1.5·IQR, Q3 + 1.5·IQR], with R's default
quartiles (type 7); grid points with fewer than 4 finished runs have no fences. (A z-score
rule doesn't work with 10 realizations: the sample's own SD bounds |z| by (n − 1)/√n ≈ 2.85.)

`study.csv` loads directly into `tessa fit`:

```
tessa fit --data study.csv --formula "vl ~ kappa * macroscopic_strain"
```

`model.<option>` columns are written as `model_<option>`.

## Packaging for FEM

```
tessa mesh path/to/runs/*
tessa study path/to/study.json --package study-fem.zip
```

packs every run's `2scale.inp`, mesh `subcells.csv` and `mesh_quality.json`, the exact
geometry (`nested.tess`, `subcells.csv`), `results.json`, `fraction_check.csv` and
`run.json`, with study.json, the manifest and the tables and a README describing the files.
Gmsh's intermediate files are left out. Every run must be done and meshed;
`--finished-only` packs just those that are.

## Figures

`tessa plot` draws the thesis figures from a study's finished runs, pooling the
realizations of each panel:

```
tessa plot distributions --study S --where eps=0.1 --by kappa --out fig      # Figs. 5 and 6
tessa plot lamella-counts --study S --by kappa --x eps --out fig            # Fig. 7
tessa plot lamellae --study S --where kappa=0 --where eps=0.2 --out fig     # Fig. 8
tessa plot disorientations --study S --where eps=0.1 --by kappa --out fig   # orientation statistics
tessa plot boundaries --study S --where eps=0.2 --by kappa --out fig        # lamellae across boundaries
tessa plot tsed-lin --study S --by kappa --grid 64 --out fig                # linear-elastic energy
tessa plot marking-tests --study S --where eps=0.1 --groups 1,10 --out fig  # Pawlas et al. (2020) tests
```

`--where key=value` keeps runs with that grid value (repeatable; grid keys or their short
names), `--by key` makes one panel per value, `--labels` renames the panels.
`lamella-counts` plots the share of inner grains with 1, 2, … lamellae against `--x`, the
mean over the realizations with its 95% t interval. Each figure also gets
`<prefix>-<figure>-provenance.json`: the command, the Tessa version, the SHA-256 of
study.json and study_manifest.json, and of every used run's run.json and results.json.

### What each figure writes

- **`disorientations`**: neighbour disorientations against random pairs of the same grains and
  against Mackenzie's distribution, and per run `<prefix>-orientation-tests.csv` with a
  random-labelling test of independent marking (`--permutations`, default 999).
- **`boundaries`**: per pair of grains sharing a boundary, the overlap ratio of their lamellae
  (1 = independent, above 1 = lamellae continue across) and the angle between the twin traces.
  `<prefix>-boundaries.csv` adds the eigenstrain mismatch per run (`mismatch_mean_square`,
  `mismatch_uniform`, `mismatch_fluctuation`): geometric measures, not energies.
  `--contacts` also writes `<prefix>-boundary-contacts.csv`, one row per touching pair.
- **`tsed-lin`**: a linear-elastic energy estimate on an n³ voxel grid (`--grid`, default 64;
  FFT solver, periodic). `<prefix>-tsed-lin.csv` gives per run the mean energy density in
  MJ/m³ over the cube, its lamellae and its matrix, also over the core [1/8, 7/8]³.
  - `--laminate-voxels`: voxels cut by lamella interfaces become exact laminates, so thin
    lamellae count with their volume (recommended).
  - `--rotated`: Willot's rotated scheme, which converges faster with laminate voxels.
  - `--grains`: `<prefix>-tsed-lin-grains.csv`, one row per grain.
  - `--blocks k`: `<prefix>-tsed-lin-blocks.csv`, the energy of each of the k³ sub-cubes.
  - Elastic constants with `--c11`, `--c12`, `--c44` (default 162, 129, 34 GPa).

  It has no plasticity, no load and periodic boundary conditions, so its values only compare
  runs with each other, not with the FEM TSED.
- **`marking-tests`**: the tests of Pawlas, Karafiátová & Heller (Spatial Statistics 39, 2020)
  on the inner grains: the mean disorientation (`avg`) and the disorientation distribution
  function (`erl`, global envelope), each with binary, volume and face-area weights.
  `--groups 1` tests independent marking, `--groups k` random labelling within k volume groups
  (`--permutations`, default 1999). `<prefix>-marking-tests.csv` has the p-values and
  `<prefix>-marking-tests.png` the centred envelope plot.

### Sections

`tessa plot sections --run <run>... [--planes n] [--seed s]` cuts each run's exact nested
geometry with n random planes (the same planes for every run) and writes what an EBSD map
would show:

| File | One row per |
| --- | --- |
| `<prefix>-sections-grains.csv` | grain section: area, equivalent diameter, twinned fraction, lamellae, whether it touches the cube |
| `<prefix>-sections-lamellae.csv` | lamella section: area, apparent and true thickness, inclination |
| `<prefix>-sections-summary.csv` | run: the trace statistics below, over sections away from the cube's faces |
| `<prefix>-sections-boundaries.csv` | pair of touching section polygons: kind, shared length, disorientation, trace angle |
| `<prefix>-sections-traces.csv` | plane: twin traces, how many meet a lamella of another grain (aligned below `--align-cutoff`, default 10°) |
| `<prefix>-sections-chains.csv` | chain of twin traces connected across grain boundaries |

The summary's statistics tell the [lamella model options](03-model-options.md#lamella-model-options-modellamellae) apart:

| Column | Meaning | Separates |
| --- | --- | --- |
| `traces_ending_inside` | Share of traces that end inside their grain section (0 in the paper's model) | terminations |
| `sections_with_internal_end` | Share of twinned sections with such an end | terminations |
| `median_gap_cv` | Median coefficient of variation of the gaps between parallel traces | spacing, bands |
| `count_size_slope` | Slope of ln(traces) on ln(equivalent diameter) over twinned sections | count law |
| `two_family_share` | Share of twinned sections with traces of two twin families | second family |
