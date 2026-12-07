# From the Python and R code to Tessa

Everything the original research code did in Python or R now runs in C#; only voro++ (C++)
remains native. This page maps each script to its replacement and states how closely the
port was checked against the original.

"Byte-identical" and "bit-identical" below hold on macOS on Apple silicon, where the original
outputs were recorded. On Linux and Windows the operating system's math library rounds sin,
cos, exp, … differently in the last bit, so the same files can differ by one unit in their
last printed digit (1e-14 relative at full precision); the tests check exactly that
(`TextParity`).

| Original | Tessa | Verified against the original |
| --- | --- | --- |
| `Lamella-2.2_/core/runner.py` (`deform_tessellation`) | `tessa run` | `results.json` identical for the recorded parity run (see `LegacyParityTests` for the documented sign-flip differences) |
| `core/crystal.py`, `core/tools.py` (twinning parameters) | `Tessa.Crystallography` | via `results.json` |
| `cpp/Feret.cpp`, `cpp/Feret_tiny.cpp` | `libtessa_voro` (`Tessa.Voronoi`) | bit-identical doubles on both test fixtures |
| `core/solver.py`, `core/sa.py` | `Tessa.Solver` | via `results.json`; three intended differences, see [model-options.md](model-options.md) |
| `core/tools.py` `prepare_for_neper()` | pipeline stage 6 (`Tessa.Neper`): `small.tess`, `2scale.tess` | all Neper input files byte-identical to the original functions' output |
| `utils/osamp.py` | `tessa sample-orientations` (`Tessa.Texture`) | samples byte-identical (NumPy's MT19937 reproduced); moving average within 1e-15 (NumPy's BLAS norm sums in a platform-specific order) |
| `uni/data/main.py` and the scripts behind `uni/data/out/*.csv` | `tessa export` | `VL_from_results` definition confirmed on the existing tables |
| `uni/article/hist.py` | `tessa plot distributions` | same binning (NumPy rules), ranges and limits |
| `uni/article/lam_kde.py` | `tessa plot lamellae` | KDE matches `scipy.stats.gaussian_kde` to 1e-12 (drawn as a density map, not filled contours) |
| `uni/article/model.py` | `tessa plot grains` | same neighbour counts; volumes exact from voro++ or read from Neper's `.stcell` (`--volumes`) |
| `uni/article/linreg.R` | `tessa fit` (`--compare`, `--grid`, `--plot`, `--curve`) | all coefficients, standard errors, p-values, R², F and anova tests agree with R to ≤1e-14 on the thesis data |

## Regression formulas

`tessa fit` understands the part of R's formula language that `linreg.R` uses:

- `0 +` removes the intercept;
- `a:b` interactions, `I(expr)` with `+ - * / ^`, numbers and column names;
- non-numeric columns are factors (levels in sorted order), coded like R: one indicator per
  level when the term's numeric part — or for a main effect, the intercept — is absent,
  treatment contrasts otherwise.

`a*b` and terms with two factors are not supported. The hand-made columns of `linreg.R`
(`kappa_epsilon <- kappa * epsilon`) are written `I(kappa*epsilon)`.

The `linreg.R` analyses map to:

```bash
tessa fit --data tsed_samp.csv --formula "TSED ~ 0 + epsilon:model + I(epsilon^2):model" \
          --compare "TSED ~ 0 + epsilon + I(epsilon^2)" --plot samp --curve "epsilon=0.05:0.2"
tessa fit --data tsed_glob.csv --formula "TSED ~ 0 + epsilon + I(epsilon^2) + I(kappa*epsilon)" \
          --grid "epsilon=::100,kappa=::100" --grid-out glob-grid.csv --plot glob
tessa fit --data tsed_lams.csv \
          --formula "TSED_lamellae ~ epsilon + I(epsilon^2) + I(kappa*epsilon) + I(kappa*epsilon^2)" \
          --compare "TSED_lamellae ~ 0 + epsilon + I(epsilon^2)"
```

## Not covered

- TSED values come from FEM post-processing in MSC Marc (`utils/mscmarc_functions.py`), which
  is outside this pipeline; `tessa fit` works on the exported CSV files.
- The tessellation, `inner_cells` and neighbour-matrix inputs are produced outside this code
  base; no script for them was found in the repository or in `Lamella-2.2_`.
- Study-specific labels of the thesis tables (`realization`, `is_outlier`) are not stored in
  runs; supply them with `tessa export --labels`.
