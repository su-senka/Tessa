import numpy as np

import tessa_io


def test_results_and_fraction_check_agree(tiny_run):
    grains, lamellae = tessa_io.load_results(tiny_run)
    check = tessa_io.load_fraction_check(tiny_run)
    assert list(grains["cid"]) == [1, 2, 3, 4, 5]
    assert list(check["cid"]) == list(grains["cid"])
    # Lamellae per grain: results.json and fraction_check.csv.
    assert (grains["lamellae"].to_numpy() == check["lamellae"].to_numpy()).all()
    assert len(lamellae) == grains["lamellae"].sum() == tessa_io.load_manifest(tiny_run)["counts"]["lamellae"]
    assert (lamellae["t_upper"] > lamellae["t_lower"]).all()
    # The solver's twin fraction is Σ lamella volume / grain volume.
    twinned = check["lamellae"] > 0
    assert np.allclose(check.loc[twinned, "target_fraction"], grains.loc[twinned, "volume_fraction"])


def test_subcells_follow_the_layers(tiny_run):
    sub = tessa_io.load_subcells(tiny_run)
    check = tessa_io.load_fraction_check(tiny_run)
    assert list(sub["subcell"]) == list(range(1, len(sub) + 1))
    assert len(sub) == check["segments"].sum()
    assert set(sub["phase"]) == {"matrix", "lamella"}
    assert np.isclose(sub["volume"].sum(), 1.0)
    # The lamella sub-cells of a grain carry its twin orientation (results.json).
    grains, _ = tessa_io.load_results(tiny_run)
    merged = sub[sub["phase"] == "lamella"].merge(grains, on="cid", suffixes=("", "_grain"))
    assert np.allclose(merged["phi1"], merged["twin_phi1"])


def test_ebsd_truth_matches_the_map_and_the_geometry(tiny_run):
    truth = tessa_io.load_ebsd_truth(tiny_run / "artifacts" / "ebsd" / "section-z-0.5.ang")
    assert len(truth) == 50 * 50
    assert truth["indexed"].all()
    twin = truth["phase"] == "twin"
    assert twin.any() and (~twin).any()
    assert (truth.loc[twin, "lamella"] > 0).all() and (truth.loc[twin, "variant"] > 0).all()
    assert (truth.loc[~twin, ["lamella", "variant"]] == 0).all().all()

    # Each point's sub-cell: same grain and phase as subcells.csv, the same orientation.
    sub = tessa_io.load_subcells(tiny_run).set_index("subcell")
    rows = sub.loc[truth["subcell"]]
    assert (rows["cid"].to_numpy() == truth["cid"].to_numpy()).all()
    assert ((rows["phase"] == "lamella").to_numpy() == twin.to_numpy()).all()
    assert np.allclose(np.cos(rows["Phi"].to_numpy()), np.cos(truth["Phi"].to_numpy()))

    # A z section: the .ctf angles are the cube-frame ones (radians after loading).
    ctf = tessa_io.load_ebsd_map(tiny_run / "artifacts" / "ebsd" / "section-z-0.5.ctf")
    assert np.allclose(ctf["Phi"], truth["Phi"], atol=1e-6)
    ang = tessa_io.load_ebsd_map(tiny_run / "artifacts" / "ebsd" / "section-z-0.5.ang")
    assert np.allclose(ang["x"], truth["x"]) and np.allclose(ang["y"], truth["y"])
    assert np.allclose(np.cos(ang["phi1"] + np.pi / 2), np.cos(truth["phi1"]), atol=1e-5)


def test_run_object(tiny_run):
    run = tessa_io.load_run(tiny_run / "artifacts" / "results.json")
    assert run.path == tiny_run
    assert run.manifest["seed"] == 42
    assert len(run.grains) == 5
    assert run.mesh_subcells is None
    assert [p.name for p in run.ebsd_maps()] == ["section-z-0.5-truth.csv"]
