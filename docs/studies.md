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
| `generation` | With `"regenerate"`: `intensity`, `mu`, `sigma`, `tolerance` of the Poisson–Gaussian Laguerre tessellation (defaults 100, 5.1, 1.3, 0.01), and `aspect`, `axis` of its stretch (default 1, `[0, 0, 1]`; see [generating inputs](generating-inputs.md#morphological-texture)). |
| `neper` | `true` runs Neper's two-scale tessellation in every run (default `false`; `tessa mesh` doesn't need it). |
| `description` | Free text, kept in the manifest. |

Two grid keys change the study's inputs instead of the run config ([morphological
texture](generating-inputs.md#morphological-texture)):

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

### Orientation statistics

`disorientations` compares the disorientation angles between neighbouring inner grains
(sharing a face in the run's neighbour matrix) with random pairs of the same grains — the
misorientation distribution the texture alone gives — and with Mackenzie's distribution
for uniform orientations (Monte Carlo, 200 000 pairs). The disorientation is the smallest
rotation angle over the 24 rotations of the cube (`CubicDisorientation`; at most 62.8°).

Per run, `<prefix>-orientation-tests.csv` holds a random-labelling test of independent
marking: the mean neighbour disorientation, and the mean of the inner product
inn(g₁, g₂) = Σᵢⱼ (G₁ᵢ·G₂ⱼ)⁴ − 9/5 of Karafiátová et al. (Spatial Statistics 55, 2023),
compared with their values after random permutations of the orientations among the inner
grains (`--permutations`, default 999); two-sided p = 2 (1 + smaller tail count) / (1 + n).
On the paper's tessellation, 200 samples of i.i.d. orientations (κ = 0 and 20) gave
p < 0.05 in 2.5 % and 1 % of the samples (the test is slightly conservative), and
moving-average marking was detected in every sample.

### Lamellae across grain boundaries

`boundaries` rebuilds each run's exact geometry, where every grain-boundary face is split
along both grains' layers (`Tessa.Geometry.BoundaryLamellae`). For each pair of grains
sharing a boundary inside the cube it measures the shared area |F|, the area that is lamella
on each side (A, B) and on both sides (A∩B), and

- the overlap ratio (A∩B)·|F| / (A·B): 1 when the two grains' lamellae cover the face
  independently of each other, above 1 when lamellae continue across the boundary more
  often, below 1 when they avoid each other;
- the angle between the two twin planes' traces on the face (0–90°); for independent
  isotropic planes it is uniform.

The figure shows the trace angles (pairs of twinned grains, weighted by face area) and the
overlap ratios per panel; `<prefix>-boundaries.csv` gives per run the number of pairs, the
pooled (area-weighted) overlap Σ A∩B / Σ (A·B/|F|) and the mean trace angle. Tessa places
lamellae independently per grain, so these statistics are the baseline for a
neighbour-aware lamella model.

The CSV also gives the **eigenstrain mismatch** on the boundaries
(`Tessa.Geometry.BoundaryMismatch`). A lamella's eigenstrain, the paper's
E_L = ½(FᵀF − I) with F = I + s a₁⊗n₁ (Eq. 3.4) rotated to the sample frame, is
sym(b ⊗ n₁): compatible across its own twinning plane, so a lamella stores elastic energy
where it ends. On a grain-boundary piece with normal m the eigenstrain jumps by
Δε = χ_A ε_A − χ_B ε_B (χ = 1 on a lamella), and it is compatible exactly when its in-plane
part J = P Δε P (P = I − m⊗m) vanishes (Hadamard's jump condition). Per run, area-weighted
over all boundaries:

- `mismatch_mean_square`: the mean of |J|² (Frobenius norm, strain²);
- `mismatch_uniform`: the part a homogeneous twinned fraction on each side would give,
  |mean J|² per boundary;
- `mismatch_fluctuation`: the rest, from where lamellae end on the boundary, which the
  neighbour's lamellae can match or not.

These are geometric measures, not energies: turning them into one needs a stiffness and a
length scale.

### Linear-elastic energy (TSED-lin)

`tsed-lin` solves linear elasticity on an n³ voxel grid of the unit cube (`--grid`, a power
of two, default 64). It uses an FFT solver: Moulinec & Suquet's basic scheme, periodic, with
zero mean stress (`Tessa.Elasticity`).

- **Grains:** each voxel belongs to the Laguerre cell nearest in power distance. Its lamellae
  are the intervals of (x − g)·n.
- **Matrix voxels:** cubic B2 stiffness in the grain's orientation.
- **Lamella voxels:** the same stiffness in the twin orientation, plus the eigenstrain E_L
  (Eq. 3.4).
- **Elastic constants:** C11 = 162, C12 = 129, C44 = 34 GPa (Mercier et al. 1980); change
  them with `--c11`, `--c12`, `--c44`.
- **`--laminate-voxels`:** a voxel that a grain's lamella interfaces cut becomes the exact
  rank-one laminate of matrix and lamella with the voxel's exact lamella volume share (all of
  a grain's lamellae are parallel, so this is exact inside a grain; `Tessa.Elasticity.Laminate`).
  Lamellae thinner than a voxel then count with their volume. Grain boundaries are still
  voxelised by the centre.

`<prefix>-tsed-lin.csv` gives per run, in MJ/m³:

- the mean energy density ½ (ε − ε*) : C : (ε − ε*) over the cube, its lamellae and its
  matrix;
- the same over the core [1/8, 7/8]³, away from the periodic boundaries;
- the boundary mismatch of `boundaries` next to it.

With `--grains`, `<prefix>-tsed-lin-grains.csv` has one row per grain with voxels: whether it lies
inside the cube (`in_cube`; in the paper's setup `inner` means meeting the cube) and inside the
core [1/8, 7/8]³ (`in_core`, least affected by the periodic faces), its mean energy density,
that of its matrix and lamella parts, its largest voxel value (this one grows with the grid at
sharp lamella ends, so compare it only at one grid), and attributes: volume, target and actual
twin fraction, lamella count, propensity, neighbours, the share of its boundary covered by its
own lamellae (`termination_share`) and where they meet a neighbour's (`meeting_share`), the
eigenstrain mismatch on its faces, and the area-weighted mean and the largest disorientation to
its neighbours (degrees).

With `--blocks k` (the grid a multiple of k), `<prefix>-tsed-lin-blocks.csv` has the mean energy
density and lamella share of each of the k³ equal sub-cubes, and how many of its indices lie on
the cube's faces (`boundary`: 0 interior … 3 corner) — a stationarity check.

`--rotated` uses the Green operator of Willot's rotated finite-difference scheme instead of
Moulinec–Suquet's. On Tessa's runs with laminate voxels it converges at about second order
(64³ within about 1 % of the extrapolated limit, against 3–4 % without); for a single inclined
layer that laminate voxels already resolve exactly it is less accurate (first order). Off by
default.

`tessa plot boundaries --contacts` also writes `<prefix>-boundary-contacts.csv`: one row per
pair of touching grains with the face area, each side's lamella coverage, the area covered on
both sides, the trace angle and the pair's disorientation (degrees).

`tessa plot sections --run <run>... [--planes n] [--seed s]` cuts each run's exact nested
geometry with n random planes (uniform direction through a uniform point of [¼, ¾]³, the same
planes for every run) and writes what an EBSD map would show: `<prefix>-sections-grains.csv`
(per grain section: area, equivalent circle diameter, twinned area fraction, lamellae, whether
it touches the cube's faces) and `<prefix>-sections-lamellae.csv` (per lamella section: area,
apparent thickness across its trace, true thickness, inclination to the plane).

Both also carry the trace statistics that tell the lamella model options apart
([model-options.md](model-options.md#lamella-model-options-modellamellae)), and
`<prefix>-sections-summary.csv` sums them up per run over the grain sections away from the
cube's faces:

| Column | Meaning | Separates |
| --- | --- | --- |
| `traces_ending_inside` | Share of traces with an end inside their grain section: not on the section's boundary and not on a trace of another twin family (those are `ends_at_twin` in the grain rows). Slabs always cross a convex section, so the paper's model gives exactly 0. | terminations |
| `sections_with_internal_end` | Share of twinned sections with such an end. | terminations |
| `median_gap_cv` (`sections_with_gap_cv`) | Median over sections with three or more parallel traces of the coefficient of variation of the gaps between neighbouring trace centres (`gap_cv` per grain section). All traces of one family are stretched by the same 1 / sin of their inclination, so the ratios of the gaps are those in 3D. | spacing, bands |
| `count_size_slope` | Least-squares slope of ln(traces) on ln(equivalent diameter) over twinned sections. Non-zero even when the 3D count doesn't depend on grain size (small sections miss lamellae), but ordered in the count exponent. | count law |
| `two_family_share` | Share of twinned sections with traces of two twin families (`families` per grain section). | second family |

The same command reports which section polygons touch (exact: where each plane crosses a face
of the nested geometry). Cells are 0-based grain indices (`cid − 1`), as in the other section
tables; sub-cells are 1-based, as in `subcells.csv`.

- `<prefix>-sections-boundaries.csv`: one row per pair of touching section polygons: the two
  grains and sub-cells, `kind` (`grain-grain`, `grain-lamella` and `lamella-lamella` across a
  grain boundary; `twin` between a lamella and its grain's matrix), the shared `length` (units of
  the cube's edge), the cubic disorientation across it (degrees; a lamella has its twin
  orientation), for `lamella-lamella` the angle between the two twin traces in the plane
  (`trace_angle_deg`, 0–90°), and whether the segment reaches the cube's faces.
- `<prefix>-sections-traces.csv`: per plane, the twin traces (lamella sections), how many meet
  a lamella of another grain across a boundary (`meeting`) and how many meet one aligned
  (`meeting_aligned`: trace angle below `--align-cutoff`, default 10°), the number of such
  contacts, and the chains of aligned contacts (count, mean and longest length in traces; an
  isolated trace is a chain of 1). Shared segments shorter than `--min-segment` (default 0.001)
  don't count as meeting.
- `<prefix>-sections-chains.csv`: one row per chain of twin traces connected across grain
  boundaries, by any contact (`aligned` False) and by aligned contacts only (True): its length
  in traces, distinct grains, total area and whether it touches the cube's faces.

It is a validator for the mismatch measure, not the paper's TSED. It has no plasticity, no
load and periodic instead of the FEM boundary conditions. Its values are therefore much larger
than an elastoplastic FEM's and only comparable between runs.

- **Grid:** with voxels by their centre the energy converges from above, roughly linearly with
  the voxel size (about 11 % above the 128³ value at 64³). Differences between runs are stable
  already at 64³ (2 s per run; 10 s at 128³). Laminate voxels converge from below to the same
  limit, several times closer at the same grid (about 1.5× the time).
- **Nyquist frequency:** the solver leaves it out of the strain field, so a layering whose
  pattern has a Nyquist component isn't solved exactly even with laminate voxels (0.5 % in the
  test below).
- **Solver tests:**
  - a laminate matches the exact solution to 10⁻⁶, and so does the `Laminate` phase;
  - an off-grid layer with laminate voxels is within 1 %, at least 3× closer than centre voxels;
  - a compatible twin lamella stores no energy;
  - a spherical inclusion is within 10 % of Eshelby's energy.

### Independence of orientations (Pawlas et al. 2020)

`marking-tests` applies the tests of Pawlas, Karafiátová & Heller (Spatial Statistics 39,
2020, 100469) to each run's inner grains. Each test is run on two statistics:

- the weighted mean disorientation Δ̄ of neighbouring grains (`avg`: two-sided Monte Carlo
  rank test);
- the weighted disorientation distribution function F̄(β) on 51 points of [0°, 62.8°] (`erl`:
  global envelope test with the extreme rank length ordering, ties at maximum rank).

Each statistic comes with three weights: binary `b`, volume ratio `v` and √(face area) `a`.
Neighbours, face areas and volumes come from the exact Laguerre cells clipped to the cube.

The null model keeps the tessellation and permutes the orientations, `--permutations`
times (default 1999):

- `--groups 1`: among all inner grains (independent marking);
- `--groups k`: within k groups of almost equal size ordered by grain volume (random
  labelling restricted to k groups).

`<prefix>-marking-tests.csv` has one row per run, k and weight: Δ̄, its null mean and SD, and
the two p-values.

`<prefix>-marking-tests.png` is the paper's Fig. 8 for the first run of each panel (binary
weights, the first k): F̄(β) minus the mean of the permuted functions, against the 95 %
global envelope of the permuted functions for the ERL measure. Centring makes small departures
visible; the test rejects at 5 % where the curve leaves the band.

On a lattice test case:

- independent marking kept the 5 % level;
- spatially smooth orientations were rejected;
- volume-dependent orientations were seen by the `v` weights only, as in the paper;
- the restricted test with the right k didn't reject them.
