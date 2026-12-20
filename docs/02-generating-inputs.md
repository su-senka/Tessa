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

The thesis model (Section 2.2.1), with its parameters as defaults:

- **Tessellation**: a Poisson–Gaussian Laguerre tessellation of the box [−0.5, 1.5]³. The
  generators are a Poisson process of intensity `--intensity` (default 100, about 800 grains),
  the prescribed volumes come from a Gaussian truncated at 0 (`--mu` 5.1, `--sigma` 1.3), and
  the radii are fitted so that every cell gets its volume within `--tolerance` (relative,
  default 0.01), by damped Newton in 10–25 steps.
- **Inner cells**: the cells that don't touch the box. Only these twin.
- **Neighbour matrix** `M`: 1 for cells sharing a face (and on the diagonal).
- **Orientations**: the texture components (κ, u, v), optionally followed by the moving average
  over `M`. The sampler's seed is `--orientation-seed`, by default `--seed`.

The thesis tessellation itself can't be regenerated (its scripts aren't in this repository and
the random streams differ). Seed 1 with the defaults happens to give the same counts: 807 grains,
423 inner.

## Morphological texture

Two options shape the microstructure beyond the thesis model. Both are off by default.

```bash
# Grains elongated twice along z, and larger grains better aligned with the texture:
tessa generate-inputs --out inputs --seed 1 --aspect 2 --axis "0 0 1" --kappa 20 --size-correlation 0.6
```

- **`--aspect a`, `--axis d`**: a volume-preserving stretch, so grains are a times longer along
  d and √a times thinner across it. Grain volumes are unchanged and the result is still a
  Laguerre tessellation.
- **`--size-correlation ρ`**: the inner cells' orientations are reassigned among them so that
  grain size and alignment with the first texture component are correlated (ρ > 0: larger
  grains better aligned). The orientation distribution and the volumes are unchanged.
  `microstructure.json` gives the realised Spearman correlation. Not with the moving average.

`microstructure.json` → `grain_shape` summarises the shape of the grains entirely inside the
unit cube (mean aspect, alignment with the stretch axis, median elongation). Only about 30
grains of the default tessellation qualify, so it is noisy for one realisation.

## Interaction model

`tessa sample-orientations --interaction θ` samples the orientations from the pairwise
interaction model of Karafiátová et al. (Spatial Statistics 55, 2023, Eq. 11): neighbours
interact through the inner product of their orientations, θ > 0 as written favours similar
neighbours, θ < 0 dissimilar ones, θ = 0 is independent marking.

```bash
# The paper tessellation, uniform f_s, shared-area weights:
tessa sample-orientations --out ori --interaction 1 --weights w2 --tessellation inputs/tessellation
```

- `--weights`: `w0` 1, `w1` the volume ratio, `w2` the shared face's area over the smaller
  surface area.
- Neighbours, volumes and surfaces are those of the cells clipped to the unit cube; cells outside
  it are independent draws.
- The single-grain density f_s is Tessa's texture (`--kappa`, `--u`, `--v`), not the paper's
  fitted one, so the paper's fitted θ don't carry over.
- Metropolis-within-Gibbs, `--sweeps` (the paper found 1000 enough). `<out>.json` records the
  acceptance rate and the mean inner product every 10 sweeps, to check convergence.

Not with the moving average.

## Outputs

| File | Content |
| --- | --- |
| `tessellation` | `id x y z r` per grain, numbers round-trip exact |
| `inner_cells` | 1-based ids of the inner cells |
| `M` | the n × n neighbour matrix (0/1, dense: about 2n² bytes) |
| `orientations` | Bunge Euler angles (radians) per grain |
| `microstructure.json` | parameters, seed, counts, fit result, grain-size and grain-shape summary |

## voro++ fix

Tessa carries an upstream fix to voro++ 0.4.6 (`native/third_party/voro/src/rad_option.hh`):
for some radii the original skipped cutting planes and produced overlapping Laguerre cells. It
doesn't change any regression fixture.
