# Tessa

Tessa simulates deformation twinning in NiTi shape-memory alloy polycrystals. For each grain
of a Laguerre tessellation it determines the most likely {114} twinning system from the grain
orientation, predicts the twinned volume fraction for a given macroscopic strain, and places
twin lamellae inside the grain to match that fraction.

It is written in C# (.NET 10). Grain geometry is computed with [voro++](https://math.lbl.gov/voro++/)
through small native tools in `native/cpp`.

## Quick start

```bash
dotnet build Tessa.slnx -c Release

dotnet run --project src/Tessa.Cli -- validate-config --config ./examples/tiny/config.json
dotnet run --project src/Tessa.Cli -- run --config ./examples/tiny/config.json --seed 7 --run-id first-release --run-workdir-policy target_subdir
dotnet run --project src/Tessa.Cli -- doctor
```

Outputs go to `examples/tiny/result/first-release/`; see `examples/tiny/README.md`.

## Commands

```
tessa run --config <path> [--seed <n>] [--run-id <id>] [--run-workdir-policy runs_subdir|target_subdir]
          [--solver-backend deterministic|annealing]
tessa validate-config --config <path>
tessa doctor [--build] [--project-root <path>]
```

- `validate-config` checks config keys, types and paths without running anything.
- `run` validates the config, applies the command-line overrides and runs the pipeline.
  Runs are reproducible: the same config and `--seed` give bit-identical results.
- `doctor` reports whether Neper, a C++ toolchain and the Feret tools are available.
  `--build` compiles the Feret tools from source with CMake.

Each run creates a workspace under `target_path`:

- `runs_subdir` (default): `target_path/runs/<run_id>/`
- `target_subdir`: `target_path/<run_id>/`

## Repository layout

| Path | Contents |
| --- | --- |
| `src/Tessa.Crystallography` | NiTi lattices, B2/B19′ symmetry, twin systems, per-grain twinning analysis |
| `src/Tessa.Solver` | Lamella placement: deterministic (Matérn hard-core + width search) and simulated annealing |
| `src/Tessa.Runner` | Pipeline orchestration and file formats |
| `src/Tessa.Config` | JSON config loading and validation |
| `src/Tessa.CppIntegration`, `src/Tessa.Infra` | Native tool discovery and build, processes, logging, `.tess` I/O |
| `src/Tessa.Cli` | The `tessa` command-line tool |
| `src/Tessa.Desktop` | Avalonia desktop app (early) |
| `native/cpp` | Feret tools (C++, voro++) and the vendored voro++ sources |
| `tests/Tessa.UnitTests` | Unit tests |
| `tests/Tessa.RegressionTests` | Approved-output snapshots, end-to-end and native-tool checks, legacy parity |

## Tests

```bash
dotnet test Tessa.slnx
```

`Tessa.RegressionTests` pins the complete simulation output. If a change is meant to alter
results, regenerate the snapshots with `TESSA_UPDATE_SNAPSHOTS=1 dotnet test Tessa.slnx` and
review the diff (see `tests/Tessa.RegressionTests/Fixtures/README.md`).

## External dependencies

- **Feret tools** — pre-built macOS arm64 binaries are in `native/cpp/bin/`. On other platforms,
  build them with `tessa doctor --build` (needs CMake ≥ 3.14 and a C++17 compiler).
- **[Neper](https://neper.info/)** — must be on `PATH` (or set `TESSA_NEPER`); the run fails if
  it is missing.

> **Known gap:** the two-scale Neper export of the original code (`small.tess` / `2scale.tess`
> with lamellae) is not ported yet. `result.tess` and `auxiliary.tess` are currently plain
> Neper tessellations that do not reflect the simulated grains; `results.json` holds the
> simulation results.

## Third-party components

`native/cpp/third_party/voro` (voro++) is vendored. Upstream attribution: Chris H. Rycroft /
Lawrence Berkeley National Laboratory. Its BSD-3-Clause-style license is preserved at
`native/cpp/third_party/voro/src/README`.

## Prior version

The original Python implementation is preserved on the [`python-legacy`](../../tree/python-legacy) branch.
