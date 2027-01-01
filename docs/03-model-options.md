# Model options

The optional `model` section of a config switches on corrections and variants of the
simulation model. **Leaving it out (or setting every option to its default) gives the
reference model**: the behaviour pinned by `tests/Tessa.RegressionTests`. Every run records
its options in `run.json` (`model`, with `is_reference_model`), so results from different
models can't be mixed up silently.

```json
"model": {
  "exact_cell_volume": true,
  "full_precision_geometry": false,
  "canonical_normal_sign": false,
  "twin_variant_order": "tessa",
  "placement_rules": "tessa",
  "threshold_cells": "inner",
  "random_streams": "shared",
  "consistent_neper_export": false,
  "neper_regularization": false,
  "mismatch_search_sweeps": 0,
  "mismatch_fluctuation_scale": 0,
  "mismatch_cube_faces": "free",
  "neighbour_coupling": "none",
  "neighbour_coupling_strength": 0,
  "neighbour_coupling_sweeps": 20
}
```

| Key | Default | Effect when changed |
| --- | --- | --- |
| `exact_cell_volume` | `true` | `false` reads 100 of the 101 volume-function samples and takes the cell volume from them, as the original code did. |
| `full_precision_geometry` | `false` | Use full-precision Feret geometry instead of 6 significant digits. |
| `canonical_normal_sign` | `false` | Give each grain's twinning normal a canonical sign. |
| `twin_variant_order` | `"tessa"` | `"lamella-2.2"` gives the twinning normals the original code's signs. |
| `placement_rules` | `"tessa"` | `"lamella-2.2"` restores the original code's lamella placement rules. |
| `threshold_cells` | `"inner"` | `"all"` takes V_min and V_max of the twinning threshold over all grains, as the original code did. |
| `random_streams` | `"shared"` | `"per-grain"` gives each grain its own random stream and places grains in parallel. |
| `consistent_neper_export` | `false` | Keep the two Neper segment files consistent; the original export can crash Neper. |
| `neper_regularization` | `false` | Run Neper's lamellar pass with `-regularization 1`, as the original code did. |
| `mismatch_search_sweeps` | `0` | Min-TSED search: re-place lamellae to lower the eigenstrain mismatch on grain boundaries. |
| `mismatch_fluctuation_scale` | `0` | The energy of that search: 0 for the mean-square mismatch, ℓ > 0 for the calibrated proxy. |
| `mismatch_cube_faces` | `"free"` | How that search treats grains cut by the cube: `"periodic"`, `"frozen"` or `"keep-in-cube"`. |
| `lamella_width_exponent` | `1` | Widths ∝ L^α instead of ∝ L (L = the grain's Feret length); 0.5 gives √L. |
| `neighbour_coupling` | `"none"` | **Prototype.** `"positions"`, `"variants"` or `"continuation"`: neighbour-aware lamellae. |
| `neighbour_coupling_strength` | `0` | θ of the coupled model (0: no coupling). |
| `neighbour_coupling_sweeps` | `20` | Metropolis moves per grain that has a choice. |
| `lamellae` | (paper's model) | The lamella model options, see below. |

## Corrections of the original code

The defaults follow the paper. These options reproduce the original Lamella-2.2 code, as
`LegacyParityTests` checks against a Python run:

```json
"model": {
  "exact_cell_volume": false,
  "threshold_cells": "all",
  "placement_rules": "lamella-2.2",
  "twin_variant_order": "lamella-2.2"
}
```

- **`exact_cell_volume`.** The original code read only the first 100 of voro++'s 101
  volume-function samples and used them as if they spanned the whole Feret interval, so the
  grain volume is slightly underestimated and lamella volumes come out about 1 % small. The
  default uses all samples at their true positions and voro++'s exact cell volume; `false`
  restores the original reading. It changes the target lamella volume, the Hall–Petch
  thresholds and the lamella volumes.
- **`full_precision_geometry`.** The former Feret tool wrote 6 significant digits, and the
  reference model reproduces that rounding. `true` uses full double precision and writes
  `data/feret` and `data/volume_function` with round-trip precision.
- **`canonical_normal_sign`.** K1 and −K1 are the same twinning plane, but the sign mirrors the
  grain's Feret interval and so changes how its volume function is sampled. `true` makes the
  first non-zero component of each normal positive.
- **`twin_variant_order`.** `"lamella-2.2"` enumerates the {114} variants in the order of the
  Python `crystals` package, which reproduces the original code's normals, Schmid factors and
  volume fractions exactly.
- **`placement_rules`.** `"lamella-2.2"` restores four placement details of the original code:
  the half-width bound at the interval ends and the reachable-volume check, both without the
  growth rates θ_j (so with θ ≠ 1 end lamellae could come closer than ξ and accepted placements
  could miss the 5 % tolerance), the number of placement attempts, and what happens when only
  the single-lamella fallback finds candidates.
- **`threshold_cells`.** The Hall–Petch threshold (paper, Eq. 4.3) interpolates between V_min
  and V_max. The paper takes them over the inner grains, the ones that may twin; the original
  code took them over every grain of the window, so V_min came from a tiny grain cut by the
  window boundary and every inner grain's threshold was too high. `"all"` restores that.
  Boundary grains outside [V_min, V_max] get the nearer extreme threshold.

## Speed

- **`random_streams`.** With `"per-grain"` every grain draws from its own xoshiro256** stream,
  so grains are placed in parallel and the output doesn't depend on the number of threads. No
  physics changes, but a seed gives a different realisation, so the run is not
  `is_reference_model`. It pays off with the annealing solver.

## Neper export

- **`consistent_neper_export`.** The original export can leave a grain's two segment files
  inconsistent (a segment narrower than 0.001 skipped in one but not the other), which crashes
  Neper 4.10 on some grains. `true` drops such a segment from both. Only the Neper files
  change, so the run stays the reference model.
- **`neper_regularization`.** The original code ran Neper with `-regularization 1`, which
  distorts or removes thin lamellar cells in `2scale.tess`. The default leaves it out. Set
  `true` only to reproduce older runs; a `run.json` without this entry was made with
  regularization. Meshing the exact geometry (`tessa mesh`) avoids Neper altogether.

## Twin volume fraction check

Every run writes `fraction_check.csv` and a summary under `fraction_check` in `run.json`:
per grain, the target twin fraction against what the solver, the exact geometry and the part
inside the unit cube actually hold.

| Column | Meaning |
| --- | --- |
| `target_fraction` | The solver's target: the grain's volume fraction if it twins, else 0. |
| `solver_fraction` | Σ lamella volume / grain volume as the solver measures it. |
| `exact_fraction` | The same lamellae measured exactly in the whole grain. |
| `cube_fraction` | The same inside the unit cube: what an exact two-scale mesh holds. |
| `cube_volume` | The grain's volume inside the unit cube. |
| `neper_id` | The grain's number in the Neper export; empty outside the cube. |
| `segments`, `widths_written`, `orientations_written` | Segments in the cube, and what was written to `lam_wid` and `cell<neper_id>`. |
| `skipped_lamella_width`, `skipped_gap_width` | Total width left out of `lam_wid` (segments narrower than 0.001). |

## Min-TSED search

- **`mismatch_search_sweeps`.** After the solver, simulated annealing re-places the lamellae
  of one twinning grain at a time to lower the eigenstrain mismatch on grain boundaries. Every
  grain keeps the paper's model (count, spacing, widths, target fraction). `run.json` records
  `mismatch_search`: moves, accepted moves, and the mismatch before and after. A research tool,
  not a model change.
- **`mismatch_fluctuation_scale`.** 0 minimises the mean-square mismatch. ℓ > 0 (in cube
  lengths) uses the proxy fitted to TSED-lin, in which the part of the mismatch from where
  lamellae end counts in proportion to the lamella thickness over ℓ. The fitted value is
  ℓ ≈ 0.039.
- **`mismatch_cube_faces`.** The search can lower the energy by moving lamellae out of the
  cube. `"periodic"` pairs opposite faces, `"frozen"` keeps the lamellae of grains cut by the
  cube, and `"keep-in-cube"` only accepts moves that keep a cut grain's twinned volume inside
  the cube within 1 %. Use `"keep-in-cube"` to compare configurations with the same twinned
  volume.

## Neighbour coupling (prototype)

Candidate models for neighbour-aware lamellae, not validated. After the solver, a Metropolis
sampler re-draws a grain's lamellae (and with `"variants"` or `"continuation"` its twin
variant among the admissible ones) with weight exp(θ S):

- `"positions"`: S is the boundary area where both neighbours' lamellae meet.
- `"variants"`: S is minus the eigenstrain mismatch. The chosen ranks go to
  `data/variant_ranks`.
- `"continuation"`: S is the meeting area beyond chance, weighted down for large
  disorientations.

About 300 sweeps reach equilibrium on the paper's tessellation. `run.json` records
`neighbour_coupling`. It can't be combined with `mismatch_search_sweeps`.

## `lamella_width_exponent`

Widths are fractions of the grain's Feret length L. With α ≠ 1 they are multiplied by
(L / L_med)^(α − 1), so a median grain keeps its widths and larger grains get relatively
thinner lamellae (α < 1). Distances stay ∝ L.

## Lamella model options (`model.lamellae`)

Each choice of the paper's per-grain lamella model that measurements haven't settled has an
option here. With every option at its default the output is the paper's model to the last
digit. `run.json` records the group under `model.lamellae`. `tessa plot sections` reports the
trace statistics that tell the options apart (see [Studies](06-studies.md#sections)).

```json
"model": {
  "lamellae": {
    "spacing": "rsa",
    "spacing_jitter": 0.1,
    "cluster_count": 1,
    "cluster_spread": 0.1,
    "count_law": "reference",
    "count_mean": 2,
    "count_size_exponent": 1,
    "band_count": 1,
    "band_gap_ratio": 1,
    "nucleation": "uniform",
    "termination_share": 0,
    "termination_min_length": 0.2,
    "termination_max_length": 0.8,
    "termination_compensation": "widen",
    "second_family_probability": 0,
    "second_family_share": 0.3,
    "continuation_probability": 0,
    "continuation_max_disorientation": 50
  }
}
```

| Key | Default | Effect when changed | Statistic in sections |
| --- | --- | --- | --- |
| `spacing` | `"rsa"` | `"regular"` (equal slots, jittered by `spacing_jitter` × slot) or `"clustered"` (`cluster_count` packets, spread `cluster_spread` × L). Deterministic solver only. | `gap_cv` |
| `count_law` | `"reference"` | `"size-power"`: mean count `count_mean` × (L / L_med)^`count_size_exponent`. Raise `max_lamellae_per_cell` and lower the minimum widths so the count can act. Deterministic solver only. | `count_size_slope` |
| `band_count` | `1` | k > 1: each lamella becomes a band of k thin twins with the same volume, gaps of `band_gap_ratio` twin thicknesses. | `gap_cv` |
| `nucleation` | `"uniform"` | `"boundary"` or `"triple-junction"`: centres drawn where the grain has much boundary area or many triple lines. Not with `"regular"` spacing or the annealing solver. | lamella positions |
| `termination_share` | `0` | q > 0: a share q of lamellae end inside their grain, keeping `termination_min_length`–`termination_max_length` of their extent. `"widen"` restores the twinned volume, `"none"` loses it. | `traces_ending_inside` |
| `second_family_probability` | `0` | p > 0: a twinned grain also twins on its second-best variant with probability p, holding `second_family_share` of the twinned volume. Not with `termination_share`. | `two_family_share` |
| `continuation_probability` | `0` | p > 0: a lamella continues across a grain boundary with probability p, if the disorientation is below `continuation_max_disorientation` degrees. | `meeting_share` |

**Limits.** Terminations and a second family can't be written as a Neper two-scale export:
such runs write no Neper files, so mesh them with `tessa mesh`. TSED-lin, the mismatch proxy
and boundary contacts refuse them, and they can't be combined with `mismatch_search_sweeps` or
`neighbour_coupling`. Continuation can't be combined with those two either. Each step that
draws random numbers after the solver has its own stream, so a seed reproduces the run.

## Not available

- **Compression loading.** Only tension is supported. Compression needs physics decisions
  (which variant, how propensity and threshold compare for negative Schmid factors) that the
  code can't make for you.
- **Zero twinning strain along the load** gives a volume fraction of 0 (the Python code
  divided by zero). It doesn't occur in practice.
