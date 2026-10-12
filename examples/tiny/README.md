# tiny example

Minimal 5-grain simulation, used as the canonical first run.

## Usage

From the repository root:

```bash
dotnet run --project src/Tessa.Cli -- validate-config --config ./examples/tiny/config.json
dotnet run --project src/Tessa.Cli -- run --config ./examples/tiny/config.json --seed 7 --run-id first-release --run-workdir-policy target_subdir
```

## Inputs

All paths in `config.json` are relative to this directory.

| Config key | File |
|---|---|
| `orientation_sample_path` | `inputs/orientations` (Bunge Euler angles in radians, one grain per line) |
| `tessellation_path` | `inputs/tessellation` (`id x y z r` per line) |
| `inner_cells_path` | `inputs/inner_cells` (1-based grain ids) |
| `neighbor_matrix_path` | `inputs/M` (grain adjacency; not used by the pipeline yet) |
| `param_path` | `../../assets/NiTi/` (CIF files; not used by the pipeline yet) |

## Outputs

Written to `examples/tiny/result/first-release/`:

- `artifacts/results.json` — per-grain simulation results (twinning analysis and lamellae)
- `artifacts/data/` — intermediate files (normals, volume fractions, Feret intervals and volume functions)
- `artifacts/small.tess` — Neper tessellation of the grains (clipped to the unit cube)
- `artifacts/2scale.tess` — the same grains split into lamellar layers (matrix and twin orientations)
- `artifacts/neper/` — Neper input files (`seed`, `weight`, `ori`, `lam_wid`, `cell<i>`, …)
- `logs/run.log` — run log
- `run.json` — run manifest (version, seed, model options, input checksums, timings); its
  `config` section can be loaded as a config file to repeat the run

## Notes

- The same `--seed` always reproduces the same results.
- Seed 42 with this config is the end-to-end regression case in `tests/Tessa.RegressionTests`.
