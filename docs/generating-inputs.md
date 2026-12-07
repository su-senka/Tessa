# Generating inputs

A simulation needs four input files: the grain tessellation, the inner cells, the
neighbour matrix `M` and one orientation per grain. `tessa generate-inputs` (or the
**Grain Structure** tool in the desktop app) generates all four from the model of the thesis
(*Stochastic modeling of phenomena in polycrystalline materials*, Sections 1.2.2, 1.2.3 and
2.2.1). The code is in `src/Tessa.Microstructure`.

```bash
# Into a folder (thesis parameters, uniformly random orientations):
tessa generate-inputs --out inputs --seed 1

# Into the input paths of a config, with its texture (kappa, us, vs, use_moving_average):
tessa generate-inputs --config config.json --seed 1
tessa run --config config.json
```

Existing files are only replaced with `--force`. The defaults are the parameters of the
thesis (Section 2.2.1).

## The model

**Tessellation (Poisson–Gaussian Laguerre, Definition 42).** The domain is
Q = [−∆, 1 + ∆]³ with ∆ = 0.5, the same box the simulation builds its tessellation in.

1. Generators: a homogeneous Poisson process of intensity λ0 (`--intensity`, default 100)
   in Q, conditioned on having at least one point. Q has volume 8, so λ0 = 100 gives about
   800 grains.
2. Prescribed volumes (Equation 1.8): Vᵢ = λ³(Q) Xᵢ³ / Σⱼ Xⱼ³ with Xᵢ drawn independently
   from the Gaussian N(µ0, σ0) truncated at 0 (`--mu` 5.1, `--sigma` 1.3), sampled by
   inversion.
3. Radii (Theorem 7): the Laguerre cells of Q get exactly these volumes. See below.

**Inner cells (Definition 14).** The cells that do not touch the boundary of Q. Only
these twin in the simulation.

**Neighbour matrix (Definition 15).** Mᵢⱼ = 1 when cells i and j share a face, and Mᵢᵢ = 1;
otherwise 0. The moving-average orientation sampling uses it.

**Orientations (Section 1.2.3).** Sampled by the port of `osamp.py`: preferential unimodal
texture components (κ, u, v), optionally followed by the moving average over `M`. The
sampler's seed is `--orientation-seed`, by default the same as `--seed`.

## Morphological texture

Two options shape the microstructure beyond the thesis model. Both are off by default, and
the default output is unchanged.

```bash
# Grains elongated twice along z, and larger grains better aligned with the texture:
tessa generate-inputs --out inputs --seed 1 --aspect 2 --axis "0 0 1" --kappa 20 --size-correlation 0.6
```

**Elongated grains (`--aspect a`, `--axis d`).** The tessellation is the image of a PGL
tessellation under the volume-preserving stretch

  y = m + A (x − m),  A = a d dᵀ + a^(−1/2) (I − d dᵀ),

about the cube centre m, so grains are a times longer along d and √a times thinner across
it. Each grain keeps its volume, so the grain-size distribution is the PGL one. The image
of a Laguerre tessellation under an affine map is again a Laguerre tessellation: with
cᵢ = |gᵢ|² − rᵢ², cell i is argmin (−2 x·gᵢ + cᵢ), and in the stretched coordinates its
generator is A⁻¹gᵢ with the same cᵢ. Tessa generates the PGL tessellation in a cube
containing A⁻¹(Q), with the same intensity. It maps the tessellation and drops the cells
that miss Q. A homothety about m (gᵢ → λgᵢ, cᵢ → λcᵢ, the same cells) brings the new
generators into Q. A generator may then lie outside its own cell, which the Laguerre
tessellation allows. `microstructure.json` records the largest relative volume change of an
inner cell (rounding, ~10⁻¹²).

**Orientation correlated with grain size (`--size-correlation ρ`).** Orientations are
sampled from the texture as usual. Those of the inner cells are then reassigned among the
inner cells, so their orientation distribution and their (exact) volumes are both unchanged;
cells cut by the box keep theirs. The assignment gives log grain volume and the alignment t(g) = tilt(g; v, u) of the first texture component (crystal
direction v along sample direction u, the quantity in the texture density) a Gaussian
copula with correlation ρ:

  zᵢ = Φ⁻¹(rank(Vᵢ)/(n + 1)),  wᵢ = ρzᵢ + √(1 − ρ²) εᵢ,

and the grain with the k-th smallest w gets the orientation with the k-th smallest t. With
ρ > 0 larger grains are better aligned. The rank correlation is about (6/π) asin(ρ/2).
`microstructure.json` gives the realized Spearman correlation over the inner cells. With
κ = 0 the texture is uniform, but the correlation still applies. It can't be combined with
the moving average.

**Diagnostics.** `microstructure.json` → `grain_shape`, always written (a baseline for the
isotropic model):

- the grains lying entirely inside the unit cube;
- their mean aspect √(λ₁/λ₃) of the second-moment tensor;
- the mean |cos| between the major axis and the stretch axis (½ for isotropic directions);
- the median elongation √(dᵀMd / (½ tr((I − ddᵀ)M))), 1 for isotropic shapes and about
  a^(3/2) times that after a stretch by a.

Only about 30 grains of the default tessellation lie entirely inside the unit cube, so these
summaries are noisy for a single realization.

## Interaction model

`tessa sample-orientations --interaction θ` samples the orientations from the pairwise
interaction model of Karafiátová et al. (*Fitting the grain orientation distribution of a
polycrystalline material conditioned on a Laguerre tessellation*, Spatial Statistics 55,
2023, 100747; arXiv 2211.11536), Eq. (11):

  f(g₁, …, gₙ | C) ∝ Πᵢ f_s(gᵢ) · exp{θ Σ_{i~j} wᵢⱼ inn(gᵢ, gⱼ)},

over the pairs of cells sharing a face. inn is the inner product of their Eq. (7),
Σₖₗ (Gₖ · Hₗ)⁴ − 9/5 over the crystal axes of the two orientations: 0 on average for
independent uniform orientations, 6/5 for equal ones. As written, θ > 0 favours similar
neighbours, θ < 0 dissimilar ones and θ = 0 is independent marking.

```bash
# The paper tessellation, uniform f_s, shared-area weights:
tessa sample-orientations --out ori --interaction 1 --weights w2 --tessellation inputs/tessellation
```

- **Weights** (`--weights`): `w0` 1; `w1` the volume ratio min(|Cᵢ|/|Cⱼ|, |Cⱼ|/|Cᵢ|); `w2`
  the shared face's area over the smaller surface area.
- **Cells at the boundary.** The paper doesn't say how cells cut by the specimen enter the
  model. Tessa takes every cell of the tessellation clipped to the unit cube: neighbours share
  a face inside the cube, and volumes and surfaces are those of the clipped cells (surfaces
  include the faces on the cube). Cells outside the cube have no pairs, so their orientations
  are independent draws from f_s.
- **f_s** is Tessa's independent marking of the texture (`--kappa`, `--u`, `--v`, or the
  config's): ∝ exp Σ κ tilt(g; v, u), uniform for κ = 0. This is Tessa's choice. The paper
  fits its own f_s to its data (a NiTi wire), and its fitted θ belong to that f_s, so they are
  not meaningful with another one.
- **Sampling** as in the paper: Metropolis-within-Gibbs, starting from an independent sample.
  Each sweep visits the cells in order, proposes a new orientation from f_s and accepts it
  with probability min{1, exp(θ Σ_{j~i} wᵢⱼ [inn(g′, gⱼ) − inn(gᵢ, gⱼ)])}. The paper found 1000
  sweeps (`--sweeps`) sufficient. `<out>.json` records the model, the acceptance rate and the
  mean inn over the pairs every 10 sweeps, to check convergence.

It can't be combined with the moving average.

## Fitting the radii

With weights wᵢ = rᵢ², the volume of each cell is a function of the weights whose Jacobian
is the graph Laplacian of the cell adjacency, with entries
−area(Fᵢⱼ) / (2 |pᵢ − pⱼ|) for neighbouring cells. Tessa solves vol(w) = V with the damped
Newton method of Kitagawa, Mérigot and Thibert (*J. Eur. Math. Soc.* 21, 2019):

- each step solves the Laplacian system by preconditioned conjugate gradients, with w₀ fixed
  (weights are unique only up to a constant);
- the step is halved until every cell keeps at least half of the smallest initial volume
  and the residual has shrunk enough.

It typically converges in 10–25 iterations (about 0.5 s for 800 grains). The fit stops when
every cell's volume is within `--tolerance` (relative, default 0.01, the thesis's
"numerical precision 0.01") of its prescribed volume. Cells smaller than 10⁻⁹ of the domain
are measured against 10⁻⁹ · λ³(Q) instead. Double precision can't fit them relatively, and
the truncated Gaussian prescribes them only with probability of order 10⁻⁸ per grain.

Theorem 7 normalises the radii by r₁ = 0. A Laguerre tessellation only depends on the
differences of the squared radii, but the radii must stay real, so Tessa shifts the weights
so that the *smallest* radius is 0 instead. The cells are the same.

## Differences from the thesis code

The thesis tessellation was generated by the scripts in its electronic attachment
(`TessModel`), which are not in this repository. The radii algorithm of the bachelor thesis it
cites (Kornijčuk, 2022) was not available either, so the fit above is a reimplementation
of Theorem 7, not a port. All randomness comes from one xoshiro256** stream, so seeds don't
reproduce the thesis tessellation. Seed 1 with the default parameters happens to give the
same counts as the thesis tessellation (807 grains, 423 inner).

## Outputs

| File | Content |
| --- | --- |
| `tessellation` | `id x y z r` per grain, numbers round-trip exact |
| `inner_cells` | 1-based ids of the inner cells |
| `M` | the n × n neighbour matrix (0/1, dense: about 2n² bytes) |
| `orientations` | Bunge Euler angles (radians) per grain |
| `microstructure.json` | parameters, seed, counts, fit result, grain-size and grain-shape summary |

## voro++ fix

Testing the fit exposed a bug in voro++ 0.4.6: for some radii, its checks of which
neighbours can cut a Laguerre cell took square roots of negative numbers and skipped
cutting planes. The resulting cells were too large and overlapped. For example, 121
generators with equal radii 0.01 gave cell volumes summing to 135 instead of 8. Tessa now
carries the upstream fix (`native/third_party/voro/src/rad_option.hh`).

The fix does not change any regression fixture. The bit-exact Feret goldens of the former
tools are reproduced unchanged, so results computed with the old tools on those inputs were
not affected. On a synthetic 8 000-grain tessellation with random radii, it changed one
cell. Laguerre tessellations whose cell volumes did not add up to the box volume were
affected.
