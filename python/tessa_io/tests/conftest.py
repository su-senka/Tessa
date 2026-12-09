import json
import os
import shutil
import subprocess
import sys
from pathlib import Path

import pytest

PACKAGE = Path(__file__).resolve().parents[1]
REPO = PACKAGE.parents[1]
sys.path.insert(0, str(PACKAGE))


@pytest.fixture(scope="session")
def tiny_run(tmp_path_factory) -> Path:
    """A run of examples/tiny (seed 42) with a virtual EBSD map of z = 0.5.

    Made with the Tessa CLI (``dotnet run``); set TESSA_TEST_RUN to use an existing run of the
    same config instead (it then needs artifacts/ebsd/section-z-0.5-truth.csv).
    """
    if "TESSA_TEST_RUN" in os.environ:
        return Path(os.environ["TESSA_TEST_RUN"])
    # The SDK the shell uses: DOTNET_ROOT's when set (PATH may list another one first).
    root = os.environ.get("DOTNET_ROOT")
    dotnet = str(Path(root) / "dotnet") if root and (Path(root) / "dotnet").is_file() else shutil.which("dotnet")
    if dotnet is None:
        pytest.skip("needs the .NET SDK (dotnet) to make a run, or TESSA_TEST_RUN")

    target = tmp_path_factory.mktemp("tessa")
    example = REPO / "examples" / "tiny"
    config = json.loads((example / "config.json").read_text(encoding="utf-8"))
    for key, value in list(config.items()):
        if key.endswith("_path") and isinstance(value, str):
            config[key] = str((example / value).resolve())
    config["target_path"] = str(target)
    (target / "config.json").write_text(json.dumps(config), encoding="utf-8")

    def tessa(*args: str) -> None:
        subprocess.run(
            [dotnet, "run", "--project", str(REPO / "src" / "Tessa.Cli"), "--", *args],
            check=True, cwd=REPO, stdout=subprocess.DEVNULL,
        )

    tessa("run", "--config", str(target / "config.json"), "--seed", "42", "--run-id", "tiny",
          "--run-workdir-policy", "target_subdir", "--no-neper")
    run = target / "tiny"
    tessa("ebsd", str(run), "--plane", "z", "--offset", "0.5", "--step", "0.02", "--format", "both")
    return run
