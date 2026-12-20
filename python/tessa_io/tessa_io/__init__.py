"""Load the outputs of a Tessa run into pandas DataFrames.

A run directory (``tessa run``) looks like::

    <run>/run.json                         manifest: version, seed, config, model options, ...
    <run>/artifacts/results.json           one entry per grain, with its lamellae
    <run>/artifacts/fraction_check.csv     twin volume fraction per grain, target vs placed
    <run>/artifacts/geometry/subcells.csv  exact nested geometry, one row per sub-cell
    <run>/artifacts/mesh/subcells.csv      the same plus mesh columns (after ``tessa mesh``)
    <run>/artifacts/ebsd/*-truth.csv       ground truth of virtual EBSD maps (``tessa ebsd``)

Only numpy and pandas are needed. See README.md for the columns.
"""

from __future__ import annotations

import json
from dataclasses import dataclass
from pathlib import Path

import numpy as np
import pandas as pd

__all__ = [
    "Run",
    "load_run",
    "load_manifest",
    "load_results",
    "load_fraction_check",
    "load_subcells",
    "load_ebsd_truth",
    "load_ebsd_map",
]

__version__ = "0.1.0"


def _run_dir(path: str | Path) -> Path:
    """The run directory for a run directory, its artifacts/ or a file inside either."""
    p = Path(path)
    if p.is_file():
        p = p.parent
    for candidate in (p, *p.parents):
        if (candidate / "run.json").is_file() or (candidate / "artifacts" / "results.json").is_file():
            return candidate
    raise FileNotFoundError(f"{path} is not inside a Tessa run (no run.json or artifacts/results.json)")


def load_manifest(run: str | Path) -> dict:
    """run.json as a dict (empty if the run has none)."""
    path = _run_dir(run) / "run.json"
    return json.loads(path.read_text(encoding="utf-8")) if path.is_file() else {}


def load_results(path: str | Path) -> tuple[pd.DataFrame, pd.DataFrame]:
    """results.json as two tables: grains (one row per grain) and lamellae (one row per lamella).

    ``path`` is a run directory or the results.json file itself.
    """
    p = Path(path)
    if p.is_dir():
        p = _run_dir(p) / "artifacts" / "results.json"
    entries = json.loads(p.read_text(encoding="utf-8"))

    grains, lamellae = [], []
    for e in entries:
        row = {
            "cid": e["cid"],
            "x": e["generator"][0],
            "y": e["generator"][1],
            "z": e["generator"][2],
            "radius": e["radius"],
            "a": e["a"],
            "b": e["b"],
            "volume": e.get("volume", np.nan),
            "is_inner": bool(e.get("is_inner", False)),
            "volume_fraction": e["volume_fraction"],
            "propensity": e["twinning_propensity"],
            "threshold": e.get("twinning_threshold", np.nan),
            "n_x": e["twinning_normal"][0],
            "n_y": e["twinning_normal"][1],
            "n_z": e["twinning_normal"][2],
            "phi1": e["orientation"][0],
            "Phi": e["orientation"][1],
            "phi2": e["orientation"][2],
            "twin_phi1": e["lamella_orientation"][0],
            "twin_Phi": e["lamella_orientation"][1],
            "twin_phi2": e["lamella_orientation"][2],
            "lamellae": len(e["lamellae"]),
            "lamella_volume": sum(l["volume"] for l in e["lamellae"]),
        }
        for key, value in e.get("twinning_strain", {}).items():
            row[f"eps_{key}"] = value
        grains.append(row)
        for k, l in enumerate(e["lamellae"], start=1):
            lamellae.append(
                {
                    "cid": e["cid"],
                    "lamella": k,
                    "center": l["center"],
                    "semi_width": l["width"],
                    "t_lower": l["center"] - l["width"],
                    "t_upper": l["center"] + l["width"],
                    "volume": l["volume"],
                }
            )
    lamella_columns = ["cid", "lamella", "center", "semi_width", "t_lower", "t_upper", "volume"]
    return pd.DataFrame(grains), pd.DataFrame(lamellae, columns=lamella_columns)


def load_fraction_check(run: str | Path) -> pd.DataFrame:
    """artifacts/fraction_check.csv (one row per grain)."""
    p = Path(run)
    if p.is_dir():
        p = _run_dir(p) / "artifacts" / "fraction_check.csv"
    df = pd.read_csv(p)
    df["inner"] = df["inner"].astype(bool)
    df["twins"] = df["twins"].astype(bool)
    df["neper_id"] = df["neper_id"].astype("Int64")
    return df


def load_subcells(run: str | Path, mesh: bool = False) -> pd.DataFrame:
    """The sub-cells of the exact nested geometry (artifacts/geometry/subcells.csv) or, with
    ``mesh=True``, of the mesh (artifacts/mesh/subcells.csv, after ``tessa mesh``)."""
    p = Path(run)
    if p.is_dir():
        p = _run_dir(p) / "artifacts" / ("mesh" if mesh else "geometry") / "subcells.csv"
    return pd.read_csv(p)


def load_ebsd_truth(path: str | Path) -> pd.DataFrame:
    """The ground truth of a virtual EBSD map (``<prefix>-truth.csv`` from ``tessa ebsd``),
    or of the map whose .ang/.ctf file is given."""
    p = Path(path)
    if p.suffix.lower() in (".ang", ".ctf"):
        p = p.with_name(p.stem + "-truth.csv")
    df = pd.read_csv(p)
    df["indexed"] = df["indexed"].astype(bool)
    df["phase"] = pd.Categorical(df["phase"], categories=["matrix", "twin", "outside"])
    return df


def load_ebsd_map(path: str | Path) -> pd.DataFrame:
    """A .ang (EDAX/TSL) or .ctf (Oxford) file as a table, Euler angles in radians in the file's
    own Euler frame (see docs/07-ebsd.md). For reading the maps Tessa writes; real files with more
    columns load too, but use orix or MTEX for analysis."""
    p = Path(path)
    if p.suffix.lower() == ".ang":
        header = sum(1 for line in p.read_text(encoding="utf-8").splitlines() if line.startswith("#"))
        df = pd.read_csv(p, sep=r"\s+", skiprows=header, header=None, engine="python")
        names = ["phi1", "Phi", "phi2", "x", "y", "iq", "ci", "phase", "sem", "fit"]
        df = df.iloc[:, : len(names)]
        df.columns = names[: df.shape[1]]
        df["indexed"] = df["ci"] >= 0
        return df
    if p.suffix.lower() == ".ctf":
        lines = p.read_text(encoding="utf-8").splitlines()
        start = next(i for i, line in enumerate(lines) if line.startswith("Phase\tX\tY"))
        df = pd.read_csv(p, sep="\t", skiprows=start)
        df = df.rename(columns={"Phase": "phase", "X": "x", "Y": "y", "Euler1": "phi1", "Euler2": "Phi", "Euler3": "phi2"})
        for c in ("phi1", "Phi", "phi2"):
            df[c] = np.deg2rad(df[c])
        df["indexed"] = df["phase"] > 0
        return df
    raise ValueError(f"{path}: expected a .ang or .ctf file")


@dataclass
class Run:
    """A run's tables, read on demand."""

    path: Path

    @property
    def manifest(self) -> dict:
        return load_manifest(self.path)

    @property
    def grains(self) -> pd.DataFrame:
        return load_results(self.path)[0]

    @property
    def lamellae(self) -> pd.DataFrame:
        return load_results(self.path)[1]

    @property
    def fraction_check(self) -> pd.DataFrame:
        return load_fraction_check(self.path)

    @property
    def subcells(self) -> pd.DataFrame:
        return load_subcells(self.path)

    @property
    def mesh_subcells(self) -> pd.DataFrame | None:
        p = self.path / "artifacts" / "mesh" / "subcells.csv"
        return load_subcells(p) if p.is_file() else None

    def ebsd_maps(self) -> list[Path]:
        """The ground-truth files of the run's virtual EBSD maps in artifacts/ebsd."""
        return sorted((self.path / "artifacts" / "ebsd").glob("*-truth.csv"))


def load_run(path: str | Path) -> Run:
    """A run from its directory (or any file in it)."""
    return Run(_run_dir(path))
