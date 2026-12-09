# Model options

The optional `model` section of a config switches on corrections and variants of the
simulation model. **Leaving it out (or setting every option to its default) gives the
reference model**: the behaviour pinned by `tests/Tessa.RegressionTests` and used for all
results so far. Every run records its options in `run.json` (`model`, with
`is_reference_model`), so results from different models can't be mixed up silently.

```json
"model": {
  "exact_cell_volume": false,
  "full_precision_geometry": false,
  "canonical_normal_sign": false,
  "twin_variant_order": "tessa",
  "placement_rules": "tessa",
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
| `exact_cell_volume` | `false` | Use the exact cell volume and all 101 volume-function samples. |
| `full_precision_geometry` | `false` | Use full-precision Feret geometry instead of 6 significant digits. |
| `canonical_normal_sign` | `false` | Give each grain's twinning normal a canonical sign. |
| `twin_variant_order` | `"tessa"` | `"lamella-2.2"` gives the twinning normals the original code's signs. |
| `placement_rules` | `"tessa"` | `"lamella-2.2"` restores the original code's lamella placement rules. |
| `consistent_neper_export` | `false` | Keep the two Neper segment files consistent; the original export can crash Neper. |
| `random_streams` | `"shared"` | `"per-grain"` gives each grain its own random stream and places grains in parallel. |
| `neper_regularization` | `false` | Run Neper's lamellar pass with `-regularization 1`, as the original code did. |
| `mismatch_search_sweeps` | `0` | Min-TSED search: re-place lamellae to lower the eigenstrain mismatch on grain boundaries. |
| `mismatch_fluctuation_scale` | `0` | The energy of the min-TSED search: 0 for the mean-square mismatch, ℓ > 0 for the calibrated proxy. |
| `mismatch_cube_faces` | `"free"` | How the min-TSED search treats grains cut by the cube: `"periodic"`, `"frozen"` or `"keep-in-cube"`. |
| `lamella_width_exponent` | `1` | Widths ∝ L^α instead of ∝ L (L = the grain's Feret length); 0.5 gives the Kittel-type √L. See below. |
| `neighbour_coupling` | `"none"` | **Prototype.** `"positions"` or `"variants"`: neighbour-aware lamellae, sampled after the solver. |
| `neighbour_coupling_strength` | `0` | θ of the coupled model (0: no coupling). |
| `neighbour_coupling_sweeps` | `20` | Metropolis moves per grain that has a choice. |
| `lamellae` | (paper's model) | The lamella model options below: spacing, count law, bands, nucleation sites, terminations, a second twin family, continuation across boundaries. |

## `exact_cell_volume` (S1)

voro++ samples each grain's volume function V(t) — the volume of the grain below a cut
perpendicular to its twinning normal — at 101 points k = 0…100 across the Feret interval
[a, b]. The original code read only the first 100 samples (`FERET_PARTITION_NUMBER = 100`).
Two consequences carry over into the reference model:

- the grain volume is taken as the last kept sample, V at 99 % of the interval, which
  underestimates it and depends on the sign of the normal
  (see [twinning-normal-sign-flip.md](twinning-normal-sign-flip.md));
- the linear interpolation treats the 100 samples as evenly spanning the whole interval,
  so sample k is used at a + (b − a)·k/99 although it was computed at a + (b − a)·k/100.

With `true`, all 101 samples are used at their true positions and the grain volume is
voro++'s exact cell volume. This changes the target lamella volume, the Hall–Petch
thresholds and the lamella volumes.

## `full_precision_geometry` (S2)

The former Feret command-line tool wrote its results as text with C++ stream defaults:
6 significant digits. The model has always used those rounded values (Feret interval ends,
cell volumes, volume functions); the reference model reproduces that rounding exactly.
With `true`, the full double-precision voro++ values are used, and the `data/feret` and
`data/volume_function` files are written with round-trip precision.

## `canonical_normal_sign` (S4)

A twinning plane K1 and −K1 are the same plane; which sign a grain's selected variant carries
depends on the order of the symmetry operations that generated the variant list. The sign does
not affect the Schmid factor, volume fraction, strain or twin orientation, but it mirrors the
grain's Feret interval and therefore changes how its volume function is sampled. With `true`,
each grain's sample-frame normal is flipped so that its first non-zero component is positive,
making results independent of the operation order. The original code did not do this, so its
normals are not canonical; to reproduce them, use `twin_variant_order` instead.

## `twin_variant_order`

The {114} twin variants are enumerated by applying the 48 B2 symmetry operations to one
reference variant, keeping the first operation that produces each one (see
[twinning-normal-sign-flip.md](twinning-normal-sign-flip.md)). Tessa lists the operations in
the order of the CIF file; the original code took them from the Python `crystals` package,
which lists the identity first, then the inversion, and so on. The set of variants is the
same, but about a quarter of the grains end up with the opposite normal.

`"lamella-2.2"` uses the `crystals` order. On the paper's simulation (807 grains, ε = 0.05,
κ = 0) it reproduces the original code's twinning normals, Schmid factors and volume fractions
to the last digit, and its Feret intervals and volume functions byte for byte; the grain
volumes and Hall–Petch thresholds then agree exactly. Lamella placement still differs: the
original runs drew from an unseeded generator, and the reference `placement_rules` differ too.

## `placement_rules` (D1–D3)

The C# solver inherited three differences from the intermediate `python-legacy` port that the
original research code (`Lamella-2.2_`) did not have. `"tessa"` (default) keeps them;
`"lamella-2.2"` restores the original:

| | `"tessa"` | `"lamella-2.2"` |
| --- | --- | --- |
| D1. Upper bound on the half-width from the interval ends | p₀ − a − ξ/θ₀ and b − ξ − p_last/θ_last | p₀ − a − ξ and b − ξ − p_last |
| D2. Placement attempts per grain × point draws per attempt | 100 × `max_lamellae_per_cell` × 100 000 | 10 000 × 10 000 |
| D3. Only the single-lamella fallback finds candidates, none within tolerance | keep the best one | place no lamellae |

ξ is the minimum distance from the interval ends, θⱼ the growth rates and pⱼ the lamella
centres. Note that in the D1 bound of `"tessa"` only ξ and p_last are divided by the growth
rate (operator precedence in the python-legacy code), and θ_last is the last *configured*
growth rate, not the rate of the last lamella. With growth rates whose first and last entries
are 1, both rule sets give the same bound.

## `random_streams`

Both solvers draw random numbers while placing lamellae. With `"shared"` (default), all grains
draw from one xoshiro256** stream seeded from the run's seed, one grain after another. Each
grain's draws therefore depend on how many numbers every earlier grain used, so grains must
be placed one at a time.

With `"per-grain"`, grain *i* (0-based, in tessellation order) draws from its own stream: the
seed's generator advanced by *i* + 1 calls of xoshiro256**'s `jump()`, i.e. 2¹²⁸ draws each,
so the streams never overlap. A grain's lamellae then depend only on the seed and that grain,
and grains are placed in parallel on all cores. The output is identical for any number of
threads (`ModelOptionsTests` checks 1, 2, 3 and all cores).

This changes no physics, but a seed gives a different realisation than with `"shared"`, so
the run is marked `is_reference_model: false`. It pays off mainly with the annealing solver:
on a synthetic 8 000-grain tessellation (10 cores), placement takes 1.9 s with `"shared"` and
0.3 s with `"per-grain"`; the deterministic solver needs well under 0.1 s either way.

## `consistent_neper_export`

The two-scale export writes, per grain, the widths of its gap and lamella segments
(`lam_wid`) and one orientation per segment (`cell<i>`). The original code skips segments
narrower than 0.001 in `lam_wid` but keeps their orientation in `cell<i>`. When the skipped
segment is the last one, it also leaves a trailing `:`. Neper 4.10 crashes on such grains
("You have discovered a bug in Neper!"). That happens regularly with realistic tessellations:
3 of 218 grains in an 842-grain generated structure, but never in the 5-grain example.

With `true`, a skipped segment is dropped from both files (a grain whose segments are all
narrower keeps all of them). Only the Neper input files and `2scale.tess` change, not
`results.json`, so the run still counts as the reference model (`is_reference_model`). The
default reproduces the original files byte for byte (`TwoScaleExportTests`).

## `neper_regularization`

The original code built `2scale.tess` with `-regularization 1` (`-reg 1` with Neper 7, which
renamed the option; 7.0.1 restored the Neper 5 regularization). Neper's regularization
removes small edges by merging vertices. In a lamellar tessellation that distorts or removes
thin lamellar cells, so the lamella volume fraction of `2scale.tess` differs from the one the
solver placed, unpredictably from grain to grain. The default leaves it out. Set `true` only
to reproduce older runs: a `run.json` without a `neper_regularization` entry was made with
regularization.

Like `consistent_neper_export`, it changes only `2scale.tess`, not `results.json`, so the run
still counts as the reference model. Without regularization a mesher may meet very short
edges; meshing the exact geometry instead of Neper's is planned.

## Twin volume fraction check

Every run writes `fraction_check.csv` and a summary under `fraction_check` in `run.json`.
For each grain it compares the target twin volume fraction with what each step delivers:

| Column | Meaning |
| --- | --- |
| `target_fraction` | The solver's target: the grain's volume fraction if it twins (inner grain, propensity above its threshold), else 0. |
| `solver_fraction` | Σ lamella volume / grain volume as the solver measures it (interpolated volume function). |
| `exact_fraction` | The same lamellae measured exactly by voro++ in the whole grain. |
| `cube_fraction` | The lamellae measured exactly in the part of the grain inside the unit cube: what an exact two-scale mesh holds. |
| `cube_volume` | The grain's volume inside the unit cube. |
| `neper_id` | The grain's number in the Neper export (`small.tess`, `cell<neper_id>`, line of `lam_wid`); empty outside the cube. |
| `segments`, `widths_written`, `orientations_written` | Gap and lamella segments in the cube, entries written to `lam_wid`, lines written to `cell<neper_id>`. |
| `skipped_lamella_width`, `skipped_gap_width` | Total width of the segments left out of `lam_wid` (narrower than 0.001). |

The summary gives the largest solver and exact errors over twinning grains, the twin
fraction of the whole cube (target and exact), and how many grains lost segments in the Neper
input. With the original export a skipped segment keeps its orientation line, so every later
layer of that grain gets its neighbour's orientation (`grains_with_misassigned_orientations`).
`consistent_neper_export` avoids that, but the written widths then fall short of the grain's
extent by the skipped width: the later layers move, and Neper fills the rest with one extra
layer. That extra sub-cell shifts the numbering of every later sub-cell in `2scale.tess`, so
any tool that maps sub-cells to grains and phases by counting them in order goes wrong. The
fraction actually in `2scale.tess` is not measured by the run.

The difference between `exact_fraction` and `solver_fraction` is the error of the sampled
volume function (up to about 0.01 on the medium test fixture); `exact_cell_volume` reduces it.

## `mismatch_search_sweeps` (min-TSED search)

The paper places every grain's lamellae independently of its neighbours. This option adds a
search for low-energy configurations of the whole microstructure, a step towards "the
realizations with the lowest TSED". The paper's conclusions name that search as future work.

The energy is a geometric proxy, the **eigenstrain mismatch** on grain boundaries (see
*Lamellae across grain boundaries* in [studies.md](studies.md)). A lamella's eigenstrain
E_L (Eq. 3.4) is sym(b ⊗ n): compatible across its own twinning plane, so a lamella stores
elastic energy where it ends, mostly on grain boundaries. On a boundary piece with normal m
the eigenstrain jumps by Δε = χ_A ε_A − χ_B ε_B (χ = 1 on a lamella). Only its in-plane
part J = P Δε P (P = I − m⊗m) violates Hadamard's compatibility condition. The search
minimises U = Σ over boundaries ∫ |J|² dA. That's evaluated from the grains' lamella slabs by
convex clipping of the boundary faces, without building the nested geometry.

After the solver has placed all lamellae, simulated annealing (`MismatchSearch`) runs
`sweeps × (twinning grains)` moves:

- **Move:** pick a twinning grain and re-place its lamellae with the solver's own per-grain
  placement. Every grain keeps the paper's model: its number of lamellae, spacing, widths and
  target volume fraction.
- **Acceptance:** with probability min(1, exp(−ΔU/T)).
- **Temperature:** falls geometrically from T₀ to T₀/1000. T₀ makes a typical uphill move
  from the start accepted with probability ½.
- **Result:** the best configuration seen.
- **Random numbers:** from the run seed's generator jumped (cells + 1) times, so a seed
  reproduces the search.

`run.json` records `mismatch_search`: moves, accepted moves and the pooled mean square of J
before and after.

**What it does and doesn't do.** On the paper's tessellation, 50 sweeps take a few seconds.
In tests on 5 realizations each of κ ∈ {0, 30} and ε ∈ {0.1, 0.2}:

- the mismatch fell by 20–50 %;
- every grain kept its twinned volume fraction;
- lamellae continued across boundaries more often;
- grains ended up with fewer, wider lamellae;
- the linear-elastic energy TSED-lin (`tessa plot tsed-lin`) fell in every run, by 15 % on
  average.

**The cube faces.** About 40 % of the twinning grains are cut by the faces of the unit cube.
The energy has no faces on the cube walls, so the search lowers it by moving these grains'
lamellae out of the cube: the twinned volume inside the cube fell by about 11 %. Most of the
TSED-lin drop comes from that: per unit of twinned volume in the cube it fell by only 2 %.
How lamellae ending on the cube faces should count depends on the FEM boundary conditions
and is still open.

The mean-square proxy is local: it doesn't reward finely alternating lamellae, whose mismatch
elastic fields cancel a short distance from the boundary. `mismatch_fluctuation_scale` (below)
accounts for that. Its relation to the TSED of the FEM simulations (with plasticity) has not
been calibrated yet. Treat the option as a research tool, not a model change.

## `mismatch_fluctuation_scale` (calibrated proxy)

The energy the search lowers. With the default 0 it is Σ_F ∫|J|² dA. With ℓ > 0 (in cube
lengths) each boundary face F counts as

  U_F + Φ_F · h_F / ℓ

- U_F = |∫_F J dA|² / |F|: the uniform part, the mismatch of a homogeneous twinned fraction on
  each side;
- Φ_F = ∫_F |J|² dA − U_F: the fluctuation, from where lamellae end on the face;
- h_F: the mean thickness of the lamellae on F (area-weighted over both sides).

A uniform jump relaxes over the grain, a fluctuating one only over about a lamella thickness,
so the fluctuation counts in proportion to h_F. `tessa plot tsed-lin` writes the terms per
run (`proxy_uniform`, `proxy_fluctuation`, `proxy_fluctuation_thickness`). A least-squares fit
of TSED-lin on 280 runs with independent placement (the paper's κ × ε design, 10 realizations each) gave
549 U + 14 240 Φh (MJ/m³), so ℓ = 549 / 14 240 ≈ 0.039.

- **Fit:** R² = 0.98 on the fitted runs. On 40 runs before and after a search with the mean
  square it kept R² = 0.96; the mean square alone dropped from 0.94 to 0.76 there.
- **Search with ℓ = 0.039** (the same 20 starting configurations, 50 sweeps): TSED-lin fell
  by 19 % on average against 15 % with the mean square, more in all 20 runs, and twice as
  much at ε = 0.2. Per unit of twinned volume in the cube it fell by 11 % against 2 %. The
  cube faces still cost twinned volume (8 %).
- The coefficients depend on the elastic constants and on TSED-lin's periodic boundary
  conditions. Without a search (`mismatch_search_sweeps` 0) the option changes nothing.

## `mismatch_cube_faces`

The boundary terms of the min-TSED search stop at the cube's faces, so for grains cut by the
cube the search can lower the energy by moving lamellae out of the cube, which lowers the
twinned volume that a simulation of the cube sees.

- `"free"` (default): no terms on the faces, as before.
- `"periodic"`: each face patch meets the opposite face's patch, with the grain there shifted
  by the cube's edge (the cube as a periodic cell). Lamellae can still leave the cube.
- `"frozen"`: grains cut by the cube keep the solver's lamellae.
- `"keep-in-cube"`: a move of a cut grain is accepted only if its twinned volume inside the
  cube stays within 1 % of the grain's volume inside the cube (exact volumes of the clipped
  slabs). `run.json` records `cut_grains` and `rejected_at_cube`.

On the paper's tessellation (175 cut grains; κ ∈ {0, 30} × ε ∈ {0.1, 0.2}, 5 realizations) the
free search lost 3–18 % of the twinned volume in the cube, periodic 2–16 %, and frozen and
keep-in-cube none. TSED-lin fell by 9–31 % (free) but 5–13 % (keep-in-cube); keep-in-cube is the
option for comparing configurations of the same twinned volume.

## `neighbour_coupling` (prototype)

Candidate models for neighbour-aware lamellae (the article's future work), for discussion: not
validated, not part of the reference model. All sample, after the solver, from

  π(k, L) ∝ Π_i 1{k_i admissible} f_{k_i}(L_i) · exp(θ S(k, L)),

where f_k is the article's per-grain model (count, spacing, widths and volume, as the solver
places lamellae) for twin variant k and S sums over the grain boundaries:

- `"positions"`: each grain keeps the article's variant; S is the boundary area where both
  neighbours' lamellae meet, in units of the mean face area. θ > 0 makes lamellae continue
  across boundaries.
- `"variants"`: a grain may twin on any of its three best variants whose propensity exceeds its
  threshold; S is minus the eigenstrain mismatch of the boundaries (as the min-TSED search's
  mean square). θ = 0 picks among the admissible variants uniformly, which differs from the
  article (always the best variant). The run writes the chosen ranks to `data/variant_ranks`;
  rebuilding the run (`tessa geometry`) reads them.
- `"continuation"`: variants as in `"variants"`; S is the meeting area beyond its value for
  independent positions, Σ_F w_F (|F ∩ L_A ∩ L_B| − |F ∩ L_A| |F ∩ L_B| / |F|) / Ā, with
  w_F = max(0, 1 − Δg_F / 50°) falling with the disorientation Δg_F of the two grains (the 50°
  is a prototype choice). Unlike `"positions"`, covering more of the boundary with lamellae
  gains nothing by itself; with the variants free, neighbours can also align their planes.

The sampler proposes a grain's variant uniformly and its lamellae from f_k, and accepts with
min(1, exp(θΔS)). `run.json` records the acceptance, the meeting share, the meeting area over
its chance value (`meeting_vs_chance`, 1 = chance) and the mismatch before and after
(`neighbour_coupling`). About 300 sweeps reach equilibrium on the paper's tessellation (20 do
not). It can't be combined with `mismatch_search_sweeps`.

## Not available as options

- **Compression loading (S3).** The original `get_twinningdata` has a `tension` flag whose two
  branches are identical (both take the maximum Schmid factor). Making compression meaningful
  needs physics decisions this code can't make for you: which variant compression activates,
  how the twinning propensity compared with the Hall–Petch threshold is defined for negative
  Schmid factors, and how the volume fraction formula ε / ε_tw changes. Only tension is
  supported.
- **Zero twinning strain along the load (S5).** If a grain's twinning strain along the loading
  direction is exactly 0, the reference model gives a volume fraction of 0; the Python code
  divided by zero (∞, clamped to 1). Zero is the physically sensible value and the case does
  not occur in practice, so there is no switch.

## `lamella_width_exponent`

`min_lamella_width` and `max_lamella_width` are fractions of each grain's Feret length L along
its twinning normal, so lamella widths are proportional to grain size. A balance of elastic
energy (∝ L³) and twin-wall energy (∝ L²) predicts widths ∝ √L instead, above a critical grain
size. With α ≠ 1 the relative widths are multiplied by (L / L_med)^(α − 1), with L_med the
median Feret length of the inner grains: a median grain keeps its widths, larger grains get
relatively thinner (α < 1) lamellae and need more of them for the same twin fraction (up to
`max_lamellae_per_cell`). Distances from the boundary and between lamellae stay ∝ L. Which
exponent the material follows is a question for measured data (a log–log slope of twin width
against grain size).

## Lamella model options (`model.lamellae`)

The paper's per-grain lamella model makes choices that the measurements haven't settled yet:
lamellae run through their grain, are single plates, sit at random with a hard core, don't
change their number with grain size, belong to one twin variant and don't continue into the
neighbours. Each question has an option in the `lamellae` group of the `model` section, so the
model that fits the answers is chosen by setting parameters. With every option at its default
the output is the paper's model to the last digit (the regression snapshots check this); the
parameters of a process that is switched off (e.g. `spacing_jitter` with `"rsa"` spacing)
don't count, so the run stays `is_reference_model`. Every run records the whole group in
`run.json` (`model.lamellae`). `tessa plot sections` reports the trace statistics that tell the
options apart in EBSD-like sections ([studies.md](studies.md)).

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

| Key | Default | Effect when changed |
| --- | --- | --- |
| `spacing` | `"rsa"` | `"regular"` or `"clustered"`: how the centres of a grain's lamellae are spaced. Deterministic solver only. |
| `spacing_jitter` | `0.1` | `"regular"`: standard deviation of each centre's shift, as a fraction of the spacing. |
| `cluster_count` | `1` | `"clustered"`: packets per grain. |
| `cluster_spread` | `0.1` | `"clustered"`: standard deviation of the centres around their packet's centre, as a fraction of the grain's Feret length. |
| `count_law` | `"reference"` | `"size-power"`: the number of lamellae grows with grain size. Deterministic solver only. |
| `count_mean` | `2` | `"size-power"`: mean count of a grain of median size. |
| `count_size_exponent` | `1` | `"size-power"`: a in mean count ∝ L^a. |
| `band_count` | `1` | k > 1: every lamella is a band of k thin parallel twins with the same volume. |
| `band_gap_ratio` | `1` | k > 1: matrix gap between the twins of a band, in twin thicknesses. |
| `nucleation` | `"uniform"` | `"boundary"` or `"triple-junction"`: lamella positions drawn where the grain has much boundary area or many triple lines. Deterministic solver, `"rsa"` or `"clustered"` spacing. |
| `termination_share` | `0` | q > 0: a share q of lamellae end inside their grain (slab ∩ half-space). No Neper export; mesh the exact geometry. |
| `termination_min_length`, `termination_max_length` | `0.2`, `0.8` | q > 0: the length kept before the end, a fraction of the lamella's extent, drawn uniformly between the two. |
| `termination_compensation` | `"widen"` | q > 0: `"widen"` restores each grain's twinned volume; `"none"` loses the cut-off part. |
| `second_family_probability` | `0` | p > 0: a twinned grain also twins on its second-best variant with probability p, in the matrix between its first lamellae. No Neper export; mesh the exact geometry. |
| `second_family_share` | `0.3` | p > 0: the second family's share of the grain's twinned volume. |
| `continuation_probability` | `0` | p > 0: a lamella continues across a grain boundary into the neighbour with probability p. |
| `continuation_max_disorientation` | `50` | p > 0: only across boundaries with a smaller cubic disorientation (degrees). |

### `spacing`

The paper places a grain's m centres by random sequential adsorption (RSA): uniform on
[a + ξL + ζ₁L, b − ξL − ζ₁L] (L the Feret length along the twinning normal), each new centre
rejected if it lies within the hard core γL + 2ζ₁L of an earlier one. That is an algorithmic
choice rather than a physical one: parallel twins repel elastically (near-periodic spacing),
and autocatalytic nucleation next to an existing twin gives packets.

- `"rsa"` (default): the paper's process.
- `"regular"`: the interval is split into m equal slots and each centre sits in the middle of
  its slot, shifted by a normal deviate with standard deviation `spacing_jitter` × slot width.
  A configuration that leaves the interval or breaks the hard core is drawn again (up to 1 000
  times).
- `"clustered"` (a Neyman–Scott-type cluster process): `cluster_count` packet centres uniform
  on the interval; each lamella joins a packet chosen uniformly and lies at its centre plus a
  normal deviate with standard deviation `cluster_spread` × L. Centres are added one at a time
  and kept when they are inside the interval and outside the hard core (RSA inside the packets),
  with the same draw budget as RSA.

All three keep the hard core, so the widths are solved for the target volume exactly as before
(one common half-width, `FindOptimalWidth`), and all fall back like RSA to evenly spaced centres
when no configuration is found. With the paper's parameters (ζ₁ = γ = 0.05 of L, at most three
lamellae) the hard core leaves little room, so the processes differ mostly in a regime of many
thin lamellae (small `min_lamella_width` and `min_distance_among_lamellae`, larger
`max_lamellae_per_cell`). The spacing is decided per grain by the solver, so the min-TSED search
and the coupling prototypes re-place lamellae with the same process. The annealing solver has
its own placement and doesn't support the option (validation error).

**Statistic.** The coefficient of variation of the gaps between neighbouring parallel traces in
a grain section (`gap_cv`): small for regular spacing, large for packets.

### `count_law`

Does grain size change the number of lamellae or their thickness? In the paper's model the
count is m = 1 + a Poisson count truncated at `max_lamellae_per_cell` − 1 whose mean depends
only on the grain's target twin fraction, and the widths scale with the grain
(`min/max_lamella_width` are fractions of L). `lamella_width_exponent` changes the thickness
law; `count_law` changes the count:

- `"reference"` (default): the paper's count.
- `"size-power"`: m = 1 + Poisson(max(0, n̄ (L / L_med)^a − 1)), truncated at
  `max_lamellae_per_cell` − 1, with n̄ = `count_mean`, a = `count_size_exponent`, L the grain's
  Feret length along its twinning normal and L_med the median over the inner grains. The mean
  count is n̄ (L / L_med)^a as long as that is at least 1 and below the cap.

The common half-width is still solved for the grain's target volume fraction, so m·w ∝ L at
a fixed fraction: with a > 0 larger grains get more and relatively thinner lamellae, and a
single exponent decides both the count and the thickness law. a = 2 makes the count ∝ the
grain's cross-section (as reported for Mg, where thickness doesn't depend on grain size),
a = ½ is Kittel-like. To let the count act, raise `max_lamellae_per_cell` (and give
`growth_rates` that many entries) and lower `min_lamella_width` and
`min_distance_among_lamellae`: with the paper's ζ₁ = γ = 0.05 the hard core and the minimum
width cap a grain at two or three lamellae whatever the count law asks. A grain whose count
doesn't fit falls back to a single lamella, as in the paper's model.

**Statistic.** The log–log slope of traces per twinned section against the section's
equivalent diameter (`count_size_slope`). It is positive even at a = 0 (small sections miss
lamellae), but ordered in a; separating a = 0 from a = ½ takes of the order of 10³ twinned
grain sections.

### `band_count`, `band_gap_ratio` (bands)

NiTi {114} twins may form bands of kinked material holding many thin twins rather than single
crystallographic plates. With `band_count` k > 1 every lamella the solver places (centre c,
half-width w, volume V) becomes a band of k twins of equal half-thickness t, centred on c,
with matrix gaps of g × 2t between them (g = `band_gap_ratio`): centres
c + (i − (k − 1)/2) · 2t(1 + g), i = 0 … k − 1. t is solved by bisection so that the twins hold
the lamella's volume V, measured like the solver measures it (the grain's volume function).
The band is wider than the lamella (by (k − 1) · g · 2t); it may spread into half of the free
space on either side, towards the neighbouring lamellae or the grain's end. A band that doesn't
fit with the requested ratio gets the largest ratio that does (with ratio 0 the band is the
lamella itself, so one always fits). The twins are ordinary lamellae from then on: they appear
in `results.json`, the Neper export, the exact geometry and the mesh like any other, and
`max_lamellae_per_cell` limits the number of bands, not twins. The split is part of the
per-grain placement, so it works with both solvers, the min-TSED search and the coupling
prototypes. To keep the twins resolvable, use it with small `min_lamella_width` only where the
mesh can afford layers of thickness 2t.

**Statistic.** In sections, a band shows as a packet of thin parallel traces: many traces per
twinned section, small gaps inside packets and large ones between them, so a large gap CV
(like `"clustered"` spacing, but with regular gaps inside a packet).

### `nucleation`

The reference model draws lamella centres uniformly along the twinning normal (between the
hard-core limits at the grain's ends). Twins that nucleate at grain boundaries or at triple
junctions would sit where the grain has many such sites. With `"boundary"` a grain's centres
are drawn with density ∝ the area of its faces per unit t (t = n · (x − g)), with
`"triple-junction"` ∝ the length of its edges per unit t, both measured on the grain's full
Laguerre cell (faces and edges on the padded domain box, which aren't boundaries, don't
count). The density is tabulated on 128 equal bins of the grain's Feret interval and sampled
by inversion with one random number per draw, so the solver's random stream advances as with
uniform draws. `"rsa"` draws every candidate centre this way (a candidate outside the usable
interval is a failed attempt; after the attempts run out the usual evenly spaced fallback
applies); `"clustered"` draws the packet centres this way. `"regular"` spacing doesn't draw
positions, so the combination is refused, as is the annealing solver. Widths, counts and the
volume are solved exactly as before, so the twinned volume is unchanged.

For a convex grain the boundary area per unit t is largest near the grain's ends along n,
where the faces turn towards the normal, so `"boundary"` moves lamellae towards the grain's
ends; triple lines concentrate where the grain has many short edges. **Statistic.** The
positions are in `results.json` (`center`, relative to [`a`, `b`]); in sections, lamellae near
a grain's ends show as short traces near its boundary.

### `termination_share` (lamellae that end inside the grain)

In the reference model every lamella is a slab through its whole grain, so every trace in a
section runs from grain boundary to grain boundary. Twins that nucleate at a boundary and stop
inside the grain show traces that end in the grain's interior. With `termination_share` q > 0
every lamella the solver placed ends inside its grain with probability q: it keeps the part of
its slab with t · (x − g) ≤ τ, where t is a random unit direction in the lamella's plane (g the
grain's generator) and τ lies at the fraction λ ~ U(`termination_min_length`,
`termination_max_length`) of the slab's extent along t in the grain. The lamella has grown from
the grain boundary at the low end of t and stopped. Slab ∩ half-space is convex, so every piece
of the geometry stays a convex polyhedron.

The step runs after the solver (and after bands, so a band's twins end independently), on
random numbers of their own: the run seed's generator jumped (cells + 2) times. The solver's
draws and the other lamellae are those of the run without terminations, and a seed reproduces
the run.

**Twinned volume.** A cut removes twinned volume; `"widen"` (the default) restores every
grain's twinned volume to the exact volume its uncut slabs had in the whole Laguerre cell,
in two stages, each solved by bisection:

1. The terminated lamellae widen: each end moves a common fraction of the way to its bound,
   the middle of the free space to the neighbouring lamella (after
   `min_distance_among_lamellae`) or the grain's end less `min_distance_from_endpoints`. The
   other lamellae keep their place and width.
2. If fully widened lamellae still hold too little (a short piece of a lamella that already
   filled most of its grain), their ends move a common fraction of the way to the far side of
   the grain. The realised length fraction then exceeds the drawn λ.

At the end of stage 2 the lamellae are whole slabs at least as wide as before, so the target
is always met. Like the reference model, the target is the whole grain's fraction: the twinned
share of the part of a grain inside the cube can differ, most in small examples whose grains
reach far outside it. `"none"` keeps the solver's widths and loses the cut-off volume.
`run.json` records what happened under `lamella_model.terminations`: lamellae and terminated
lamellae, grains widened and grains whose ends moved, grains short of volume and the largest
relative shortfall (0 with `"widen"`), the largest widening and the mean realised length
fraction. `results.json` gives a terminated lamella a `termination` entry (`direction` t,
`offset` τ) and its exact volume; `fraction_check.csv` measures it exactly by clipping the
grain's polyhedron.

**Geometry and meshing.** The exact geometry splits a terminated lamella's layer into its
lamella piece and a matrix piece beyond the cut (`subcells.csv` adds the columns `piece` and
`family`: 1 twin, 0 matrix); every face still matches its neighbour's, so `tessa mesh`, the
sections and the 3D view work unchanged. The layered Neper two-scale export can't describe a
lamella that doesn't cross its grain, so a run with terminations writes no Neper files and
doesn't run Neper (it logs this); mesh it with `tessa mesh`. Analyses that treat lamellae as
slabs (the TSED-lin estimate, the mismatch proxy) refuse such runs, and the options can't be
combined with `mismatch_search_sweeps` or `neighbour_coupling`, which re-place slabs.

**Statistic.** The share of traces that end inside a grain section
(`traces_ending_inside` in the section summary) is 0 in the reference model and grows with q.

### `second_family_probability`, `second_family_share` (two twin families)

The reference model twins every grain on one variant, the one with the largest Schmid factor.
With `second_family_probability` p > 0 each twinned grain also gets, with probability p,
lamellae of its second-best variant (variant rank 1, the variant the `neighbour_coupling`
prototypes call rank 1): slabs along that variant's normal n₂ that exist only in the grain's
matrix, between the first family's lamellae. Where a second-family slab would cross a
first-family lamella, the first family stays, so every piece is a matrix layer ∩ a slab
along n₂ and stays convex; in sections the second family's traces stop at the first
family's.

The grain's twinned volume V (the exact volume of its first family in the whole Laguerre
cell) is shared, so the twin fraction is unchanged: the first family's widths shrink by a
common factor to hold (1 − s) V (s = `second_family_share`), and the second family (as many
lamellae as the first, centred by random sequential adsorption along n₂ with the grain's hard
core, `min_distance_among_lamellae` and `min_distance_from_endpoints` scaled to the grain's
extent along n₂) gets a common half-width that holds s V, both by bisection on exact volumes.
If the second family can't hold s V between its hard-core limits, the first family takes back
the rest. A grain whose two normals are parallel keeps one family. The step runs after the
solver (with either solver, after bands) on random numbers of its own: the run seed's
generator jumped (cells + 3) times.

`results.json` gives such a grain a `second_family` entry (the variant's `normal`,
`orientation`, `twinning_strain` and its `lamellae`); `run.json` reports under
`lamella_model.second_family` the grains that got one, their lamellae, grains short of the
share and the mean realised share. In the exact geometry the second family's pieces have
`family` 2 in `subcells.csv`, with that variant's orientation and eigenstrain, and the run is
meshed with `tessa mesh`; like terminations it has no Neper two-scale export, the slab-only
analyses (TSED-lin, the mismatch proxy, boundary contacts) refuse it, and it can't be combined
with `mismatch_search_sweeps` or `neighbour_coupling`. It can't be combined with
`termination_share` yet either: a terminated lamella's matrix piece would have to be split
along a second normal.

**Statistic.** The share of twinned grain sections that show traces of two families
(`two_family_share` in the section summary) is 0 in the reference model and grows with p.

### `continuation_probability`, `continuation_max_disorientation`

In the reference model every grain places its lamellae independently, so lamellae of
neighbouring grains meet on their shared face only by chance. Twins that cross a boundary
(adjoining twin pairs, seen mostly across low-angle boundaries) continue a neighbour's
lamella. With `continuation_probability` p > 0, after the solver, the boundaries between two
twinned grains whose cubic disorientation is below `continuation_max_disorientation` (degrees,
the measure the `neighbour_coupling` prototypes use) are visited in random order; with
probability p one side (drawn at random) continues into the other: of its lamellae, the one
with the largest trace on the shared face is chosen, and the other grain's lamella nearest to
the centre of that trace moves, centre only, so that its slab passes through that point. The
moved grain's widths are then rescaled by a common factor (bisection on the solver's volume
function) to hold its twinned volume again; a move that would break the grain's hard core
(`min_distance_among_lamellae`, `min_distance_from_endpoints`, `max_lamella_width`) or can't
hold the volume is rejected. Each grain takes part in one continuation at most, so a later move
doesn't undo an earlier one. Lamellae stay slabs through their grains: the Neper export, the
exact geometry and every analysis work as before.

This is a simple sequential model next to the `neighbour_coupling` prototypes (a Gibbs model
sampled by Metropolis), so the two can't be combined, nor with `mismatch_search_sweeps`. The
step runs on random numbers of its own (the run seed's generator jumped (cells + 4) times),
before terminations and a second family. `run.json` reports under
`lamella_model.continuation` the eligible boundaries, the draws, and the continued and
rejected ones.

**Statistic.** The share of a grain's boundary area where its lamellae meet the neighbour's
(`meeting_share` of `tessa plot tsed-lin --per-grain`, and the coupling prototypes'
meeting-versus-chance ratio) grows with p for low-angle boundaries.
