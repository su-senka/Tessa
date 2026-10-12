# Tessa

`tessa` is a NiTi shape-memory alloy simulation CLI built in C# (.NET 10).

## Quick start

Build the CLI:

```bash
dotnet build src/Tessa.Cli/Tessa.Cli.csproj -c Release
```

Run with the included tiny example:

```bash
dotnet run --project src/Tessa.Cli -- validate-config --config ./examples/tiny/config.json
dotnet run --project src/Tessa.Cli -- run --config ./examples/tiny/config.json --seed 7 --run-id first-release --run-workdir-policy target_subdir
dotnet run --project src/Tessa.Cli -- doctor
```

Expected outputs under `examples/tiny/result/first-release/artifacts/`:

- `results.json`
- `result.tess`
- `auxiliary.tess`
- `logs/run.log`

See `examples/tiny/README.md` for input/output details.

## Commands

```
tessa run --config <path> [--seed <n>] [--run-id <id>] [--solver-backend deterministic|annealing]
tessa validate-config --config <path>
tessa doctor [--build]
```

- `validate-config` — checks config keys, types, and paths.
- `run` — validates config, applies optional CLI overrides, executes the simulation pipeline.
- `doctor` — reports local environment readiness (Neper, voro++, Feret binaries). Pass `--build` to compile Feret from source.

Each run creates a workspace under `target_path`:

- `runs_subdir` (default): `target_path/runs/<run_id>/`
- `target_subdir`: `target_path/<run_id>/`

## Tests

```bash
dotnet test
```

## External dependencies

- [Neper](https://neper.info/) — polycrystal tessellation (optional; placeholder `.tess` files emitted if absent)
- [voro++](https://math.lbl.gov/voro++/) — used by the bundled Feret binaries
- Feret — bundled pre-built binaries in `native/cpp/bin/`; rebuild with `tessa doctor --build`

## Third-party components

`native/cpp/third_party/voro` (Voro++) is vendored for C++ tessellation support.
Upstream attribution: Chris H. Rycroft / Lawrence Berkeley National Laboratory.
License: BSD-3-Clause style, preserved at `native/cpp/third_party/voro/src/README`.

## Prior version

The original Python implementation is preserved on the [`python-legacy`](../../tree/python-legacy) branch.
