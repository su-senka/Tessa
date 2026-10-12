# tiny example

Minimal 5-cell simulation used as the canonical first-release run.

## Usage

From repository root:

```bash
python main.py validate-config --config ./examples/tiny/config.json
python main.py run --config ./examples/tiny/config.json --seed 7 --run-id first-release --run-workdir-policy target_subdir
```

## Inputs

Uses in-repo inputs and CIF materials:

| Config key | File |
|---|---|
| `orientation_sample_path` | `examples/tiny/inputs/orientations` |
| `tessellation_path` | `examples/tiny/inputs/tessellation` |
| `inner_cells_path` | `examples/tiny/inputs/inner_cells` |
| `neighbor_matrix_path` | `examples/tiny/inputs/M` |
| `param_path` | `assets/NiTi/` |

## Outputs

Written to `examples/tiny/result/first-release/`:

- `artifacts/results.json` — per-cell simulation output
- `artifacts/result.tess` — primary tessellation output
- `artifacts/auxiliary.tess` — auxiliary tessellation output
- `logs/run.log` — run log


## Notes

- `seed: 7` provides reproducible results for release checks.

