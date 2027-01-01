# Regression fixtures

Inputs and reference outputs for `Tessa.RegressionTests`. Treat every file here as frozen:
the tests exist to prove that refactoring leaves simulation output unchanged.

## `tiny/`

The 5-grain `examples/tiny` inputs (`tessellation`, `inner_cells`, `orientations`) plus the
Feret tool's output for them (`normals`, `feret`, `volume_function`), captured from
`tessa run` with the native binaries at commit `8bbce13`.

## `medium/`

A synthetic 125-grain Laguerre tessellation, generated once for these tests (not research
data):

- generators on a 5×5×5 lattice in [0, 1]³, each jittered by U(−0.06, 0.06) per axis;
- Laguerre radii U(0.04, 0.12);
- the 27 grains of the central 3×3×3 block are listed in `inner_cells`;
- orientations are uniformly random Bunge Euler angles
  (φ₁ ~ U(0, 2π), Φ = arccos(2U − 1), φ₂ ~ U(0, 2π)).

`normals`, `feret` and `volume_function` were captured from `tessa run` like `tiny/`.
The `*.exact` files hold the same Feret computation printed with 17 significant digits
(round-trip exact): `feret.exact` and `volume_function.exact` from the former `Feret` tool,
`feret_unit_cube.exact` from `Feret_tiny`. `NativeFeretTests` requires `libtessa_voro` to
reproduce them bit for bit on the reference platform (macOS, Apple silicon).

`<fixture>/neper/` holds the two-scale Neper input files for the base config, deterministic
solver, seed 42. They were written by the original Python functions (extracted verbatim from
`Lamella-2.2_/core/tools.py`: `process_feret_data`, `write_auxiliary_files`,
`recompute_lamellae`, `write_additional_files_for_neper`) from the same grains and lamellae;
`TwoScaleExportTests` requires the C# export to reproduce every file byte for byte.
Only `cell<i>` and `lam_wid` depend on the lamellae; after a change in the placed lamellae
they were rewritten by the same Python functions from the new lamellae.

## `texture/`

`M60` is a synthetic 60-grain neighbour matrix (symmetric 0/1, ones on the diagonal). The
`.ori` files were written by the original `Lamella-2.2_/utils/osamp.py` (`main()`, NumPy
seeded with 42 on import), one fresh Python process per file:

| File | Sampling |
| --- | --- |
| `uniform.ori` | κ = 0 |
| `k20.ori` | κ = 20, u = [0 0 1], v = [1 1 1] |
| `two.ori` | κ = 20 / 10, u = [0 0 1] / [1 0 0], v = [1 1 1] / [1 1 0] |
| `ma_k10.ori` | κ = 10 sample, then moving average |
| `ma_file.ori` | moving average of `uniform.ori` |

## `stats/`

- `synthetic.csv` — a synthetic TSED-like dataset (model, epsilon, kappa, TSED).
  `r_reference.txt` — R 4's `summary(lm(...))` and `anova(...)` for the models of
  `uni/article/linreg.R` on it, printed with 17 significant digits.
- `kde_points.csv` — 40 synthetic points; `kde_scipy.txt` — `scipy.stats.gaussian_kde`
  (SciPy 1.18) bandwidth, kernel covariance and densities for them.

## `parity/`

- `python_seed42_tiny.json` — the tiny example run through the original Python code
  (`Lamella-2.2_`, sharing the xoshiro256** RNG), seed 42.
- `csharp_seed42_tiny.json` — `results.json` from the C# pipeline for the same run with the
  current defaults.

`LegacyParityTests` documents the known differences between the Python file and the C# code
run with the original model's options; `EndToEndTests` requires the current pipeline to keep
reproducing the C# file. After an intentional change, rewrite it from that test's
`results.json`.

## Snapshots

`../Snapshots/*.json` are approved outputs written by `SimulationSnapshotTests`. To
regenerate them after an intentional, reviewed change in simulation output:

```bash
TESSA_UPDATE_SNAPSHOTS=1 dotnet test tests/Tessa.RegressionTests
```

then review the diff before committing.
