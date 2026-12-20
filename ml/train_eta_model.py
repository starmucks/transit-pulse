"""Fit the first LightGBM ETA model and report strictly paired holdout errors."""

import argparse
import json
import math
import platform
from collections import defaultdict
from pathlib import Path

from build_hsl_pilot import rows
from evaluate_hsl_baselines import horizon, load_json, sha256


VERSION = "eta-lgbm-v1"
CITY_VERSION = "eta-lgbm-v2"
METHODS = ("model", "schedule_plus_delay", "official")
CANDIDATES = ((15, 100), (15, 250), (31, 100), (31, 250))
PARAMETERS = {
    "objective": "regression_l1", "learning_rate": 0.06, "min_data_in_leaf": 35,
    "num_threads": 2, "deterministic": True, "force_col_wise": True, "seed": 20261128, "verbosity": -1,
}


def experiment_version(plan):
    cities = plan.get("train_cities")
    if cities is None:
        return VERSION, None
    if tuple(cities) != ("hsl", "mbta", "entur-sky") or plan.get("version") != CITY_VERSION:
        raise ValueError("City training must name eta-lgbm-v2 and all three feeds")
    return CITY_VERSION, frozenset(cities)


def load_experiment(plan, datasets, fields):
    partitions = defaultdict(list)
    manifests = {}
    trip_roles = {}
    _, train_cities = experiment_version(plan)
    for window, inputs in plan["windows"].items():
        root = datasets / window
        summary = load_json(root / "data-summary.json")
        dataset = root / "rows.jsonl"
        if summary["window"] != inputs or sha256(dataset) != summary["dataset_sha256"]:
            raise ValueError(f"{window} differs from its manifest")
        manifests[window] = summary
        for row in rows(dataset):
            feed, role = row["feedId"], row["role"]
            held_out = train_cities is None and feed == "entur-sky" and role != "holdout"
            unknown_city = train_cities is not None and feed not in train_cities
            if feed != inputs["feed"] or held_out or unknown_city:
                raise ValueError("Held-out city leakage or inconsistent feed")
            if role not in ("fit", "tune", "holdout") or row["features"].keys() != fields.keys():
                raise ValueError("Incompatible experiment role or feature schema")
            identity = feed, row["tripId"], row["serviceDate"]
            if trip_roles.setdefault(identity, role) != role:
                raise ValueError(f"Trip crosses experiment partitions: {identity}")
            partitions[role].append(row)
    if not all(partitions[name] for name in ("fit", "tune", "holdout")):
        raise ValueError("Fit, tune and holdout rows are required")
    if {row["feedId"] for row in partitions["holdout"]} != {"hsl", "mbta", "entur-sky"}:
        raise ValueError("Holdout must include all three cities")
    return partitions, manifests


def model_input(records, fields, np):
    matrix = [[row["features"][name] for name in fields] for row in records]
    return np.asarray(matrix, dtype=np.float64), np.asarray([row["label"]["etaSeconds"] for row in records])


def fit_and_select(fit, tune, holdout, features):
    import lightgbm as lgb
    import numpy as np

    x_fit, y_fit = model_input(fit, features, np)
    x_tune, y_tune = model_input(tune, features, np)
    x_holdout, _ = model_input(holdout, features, np)
    training = lgb.Dataset(x_fit, label=y_fit, feature_name=list(features))
    tuning = []
    for leaves, rounds in CANDIDATES:
        model = lgb.train({**PARAMETERS, "num_leaves": leaves}, training, num_boost_round=rounds)
        estimate = np.maximum(0, model.predict(x_tune, num_threads=PARAMETERS["num_threads"]))
        tuning.append({"num_leaves": leaves, "rounds": rounds, "tune_mae_seconds": float(np.mean(np.abs(y_tune - estimate)))})
    chosen = min(tuning, key=lambda trial: trial["tune_mae_seconds"])
    combined = lgb.Dataset(
        np.concatenate((x_fit, x_tune)), label=np.concatenate((y_fit, y_tune)), feature_name=list(features),
    )
    model = lgb.train({**PARAMETERS, "num_leaves": chosen["num_leaves"]}, combined, num_boost_round=chosen["rounds"])
    estimates = np.maximum(0, model.predict(x_holdout, num_threads=PARAMETERS["num_threads"]))
    if not np.all(np.isfinite(estimates)):
        raise ValueError("LightGBM returned a nonfinite ETA")
    versions = {"python": platform.python_version(), "lightgbm": lgb.__version__, "numpy": np.__version__}
    return model, estimates, tuning, chosen, versions


def schedule_baseline(features):
    scheduled, delay = features["scheduled_arrival_in_s"], features["current_delay_s"]
    return scheduled + delay if scheduled is not None and delay is not None else None


def accuracy(errors):
    count = len(errors)
    return {
        "samples": count,
        "mae_seconds": math.fsum(errors) / count if count else None,
        "share_within_one_minute": sum(error < 60 for error in errors) / count if count else None,
    }


def comparison(predictions):
    paired = [row for row in predictions if all(error is not None for error in row)]
    scheduled_pairs = [row for row in predictions if row[0] is not None and row[1] is not None]
    return {
        "eligible": len(predictions),
        "available": {
            name: sum(row[index] is not None for row in predictions)
            for index, name in enumerate(METHODS)
        },
        "paired": {name: accuracy([row[index] for row in paired]) for index, name in enumerate(METHODS)},
        "model_all": accuracy([row[0] for row in predictions if row[0] is not None]),
        "model_schedule_pair": {
            name: accuracy([row[index] for row in scheduled_pairs]) for index, name in enumerate(METHODS[:2])
        },
    }


def evaluate(records, estimates):
    buckets = defaultdict(list)
    for row, estimate in zip(records, estimates, strict=True):
        actual = row["label"]["etaSeconds"]
        row_errors = tuple(
            abs(eta - actual) if eta is not None else None
            for eta in (float(estimate), schedule_baseline(row["features"]), row["officialEtaSeconds"])
        )
        feed, mode = row["feedId"], row["mode"]
        band = horizon(actual)
        for group in ("overall", f"city/{feed}", f"mode/{mode}", f"horizon/{band}", f"city/{feed}/mode/{mode}", f"city/{feed}/horizon/{band}"):
            buckets[group].append(row_errors)
    return {key: comparison(buckets[key]) for key in sorted(buckets)}


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False, allow_nan=False) + "\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("plan", type=Path)
    parser.add_argument("datasets", type=Path)
    parser.add_argument("output", type=Path, help="directory for the fitted model and reports")
    args = parser.parse_args()
    schema_path = Path(__file__).with_name("eta_feature_schema.json")
    frozen_path = Path(__file__).with_name("hsl_evaluation_split.json")
    schema = load_json(schema_path)
    plan = load_json(args.plan)
    if plan["coverage_report_sha256"] != load_json(frozen_path)["coverage_report_sha256"]:
        raise ValueError("The plan does not match the frozen evaluation split")
    features = schema["features"]
    version, train_cities = experiment_version(plan)
    partitions, manifests = load_experiment(plan, args.datasets, features)
    model, estimates, trials, chosen, versions = fit_and_select(
        partitions["fit"], partitions["tune"], partitions["holdout"], features
    )
    holdout = evaluate(partitions["holdout"], estimates)
    if any(not holdout[f"city/{city}"]["paired"]["model"]["samples"] for city in ("hsl", "mbta", "entur-sky")):
        raise ValueError("All cities need at least one held-out example with both baselines")
    args.output.mkdir()
    model_path = args.output / "model.txt"
    model.save_model(model_path)
    (args.output / "feature-schema.json").write_bytes(schema_path.read_bytes())
    write_json(args.output / "training-manifest.json", {
        "version": version,
        "feature_schema_sha256": sha256(schema_path),
        "frozen_split_sha256": sha256(frozen_path),
        "model_sha256": sha256(model_path),
        "plan_sha256": sha256(args.plan),
        "prediction": "seconds until arrival, floored at zero",
        "versions": versions,
        "training_parameters": PARAMETERS,
        "selected_parameters": chosen,
        "window_manifests": manifests,
    })
    write_json(args.output / "evaluation.json", {
        "version": version,
        "counts": {role: len(partitions[role]) for role in ("fit", "tune", "holdout")},
        "tuning": trials,
        "selected": chosen,
        "held_out_city": None if train_cities else "entur-sky",
        "holdout": holdout,
    })


if __name__ == "__main__":
    main()
