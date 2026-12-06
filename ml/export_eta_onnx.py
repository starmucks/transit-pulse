"""Export the fitted LightGBM ETA model and verify native and ONNX predictions."""

import argparse
import json
import math
from pathlib import Path

from build_hsl_pilot import rows
from evaluate_hsl_baselines import load_json, sha256


TOLERANCE_SECONDS = 1e-6
INPUT = "features"
OUTPUT = "eta_seconds"


def tree_attributes(dump, np, onnx):
    if dump["objective"] != "regression_l1" or dump["average_output"] or dump["num_tree_per_iteration"] != 1:
        raise ValueError("Expected a single-target numerical LightGBM regression model")
    branches = []
    leaves = []

    def visit(node):
        if "leaf_value" in node:
            leaves.append(node["leaf_value"])
            return len(leaves) - 1, 1
        threshold = node["threshold"]
        missing_type = node["missing_type"]
        if node["decision_type"] != "<=" or missing_type not in ("None", "NaN"):
            raise ValueError("The ETA exporter supports numerical splits with ordinary missing values")
        # LightGBM substitutes zero for NaN at a node with missing_type=None.
        missing_left = node["default_left"] if missing_type == "NaN" else 0 <= threshold
        left, left_leaf = visit(node["left_child"])
        right, right_leaf = visit(node["right_child"])
        branches.append((node["split_feature"], threshold, int(missing_left), left, left_leaf, right, right_leaf))
        return len(branches) - 1, 0

    roots = []
    for tree in dump["tree_info"]:
        index, leaf = visit(tree["tree_structure"])
        if leaf:
            branches.append((0, 0, 0, index, 1, index, 1))
            index = len(branches) - 1
        roots.append(index)
    if not roots:
        raise ValueError("The fitted model contains no trees")
    features, splits, missing, left, left_leaf, right, right_leaf = map(list, zip(*branches, strict=True))
    return {
        "n_targets": 1,
        "tree_roots": roots,
        "nodes_featureids": features,
        "nodes_splits": onnx.numpy_helper.from_array(np.asarray(splits, dtype=np.float64)),
        "nodes_modes": onnx.numpy_helper.from_array(np.zeros(len(branches), dtype=np.uint8)),
        "nodes_missing_value_tracks_true": missing,
        "nodes_truenodeids": left,
        "nodes_trueleafs": left_leaf,
        "nodes_falsenodeids": right,
        "nodes_falseleafs": right_leaf,
        "leaf_targetids": [0] * len(leaves),
        "leaf_weights": onnx.numpy_helper.from_array(np.asarray(leaves, dtype=np.float64)),
    }


def convert(dump, schema, version, np, onnx):
    helper = onnx.helper
    fields = list(schema["features"])
    tensor = onnx.TensorProto.DOUBLE
    graph = helper.make_graph(
        [
            helper.make_node("TreeEnsemble", [INPUT], ["raw_eta"], domain="ai.onnx.ml", **tree_attributes(dump, np, onnx)),
            helper.make_node("Max", ["raw_eta", "zero"], [OUTPUT]),
        ],
        "transit-pulse-eta",
        [helper.make_tensor_value_info(INPUT, tensor, ["batch", len(fields)])],
        [helper.make_tensor_value_info(OUTPUT, tensor, ["batch", 1])],
        [helper.make_tensor("zero", tensor, [], [0])],
    )
    model = helper.make_model(
        graph, producer_name="TransitPulse", ir_version=10,
        opset_imports=[helper.make_opsetid("", 17), helper.make_opsetid("ai.onnx.ml", 5)],
    )
    helper.set_model_props(model, {
        "model_version": version, "feature_schema_version": schema["version"],
        "feature_order": json.dumps(fields, separators=(",", ":")),
    })
    onnx.checker.check_model(model, full_check=True)
    return model


def encode(features, fields):
    if features.keys() != fields.keys():
        raise ValueError("Feature keys do not match the model schema")
    vector = []
    for name, spec in fields.items():
        value = features[name]
        if value is None:
            if spec["missing"] == "required":
                raise ValueError(f"{name} cannot be missing")
        else:
            expected = {"boolean": (bool,), "integer": (int,), "number": (int, float)}[spec["type"]]
            if type(value) not in expected or not math.isfinite(value):
                raise ValueError(f"Invalid value for {name}")
        vector.append(None if value is None else float(value))
    return vector


def shared_rows(training, datasets, fields, dump, np):
    fixtures = []
    for name, window in training["window_manifests"].items():
        if not window["roles"].get("holdout"):
            continue
        path = datasets / name / "rows.jsonl"
        if sha256(path) != window["dataset_sha256"]:
            raise ValueError(f"Holdout rows changed for {name}")
        for index, row in enumerate(rows(path)):
            if row["role"] == "holdout":
                fixtures.append((f"{name}/{index + 1}", row["features"]))
    if not fixtures:
        raise ValueError("Expected shared holdout fixtures")

    base = fixtures[0][1]
    fixtures.append(("synthetic/missing-optional", {
        name: base[name] if spec["missing"] == "required" else None for name, spec in fields.items()
    }))
    fixtures.append(("synthetic/complete", {
        name: base[name] if base[name] is not None else (False if spec["type"] == "boolean" else 0)
        for name, spec in fields.items()
    }))
    for value in (False, True):
        overrides = {name: value for name, spec in fields.items() if spec["type"] == "boolean"}
        fixtures.append((f"synthetic/flag-{value}", {**base, **overrides}))

    for tree in dump["tree_info"]:
        node = tree["tree_structure"]
        if "split_feature" in node and fields[dump["feature_names"][node["split_feature"]]]["type"] == "number":
            name, threshold = dump["feature_names"][node["split_feature"]], node["threshold"]
            for label, amount in (("below", np.nextafter(threshold, -np.inf)), ("equal", threshold),
                                  ("above", np.nextafter(threshold, np.inf))):
                fixtures.append((f"synthetic/threshold-{label}", {**base, name: float(amount)}))
            break
    return fixtures


def export(source, datasets, output):
    import lightgbm as lgb
    import numpy as np
    import onnx
    import onnxruntime as ort

    schema_file, training_file, native_file = (source / name for name in ("feature-schema.json", "training-manifest.json", "model.txt"))
    training = load_json(training_file)
    schema = load_json(schema_file)
    if sha256(native_file) != training["model_sha256"] or sha256(schema_file) != training["feature_schema_sha256"]:
        raise ValueError("Native model or schema differs from its training manifest")
    native = lgb.Booster(model_file=str(native_file))
    fields = schema["features"]
    if native.feature_name() != list(fields):
        raise ValueError("Native feature order differs from the schema")
    dump = native.dump_model()
    model = convert(dump, schema, training["version"], np, onnx)
    onnx_bytes = model.SerializeToString(deterministic=True)
    fixtures = shared_rows(training, datasets, fields, dump, np)
    vectors = [encode(features, fields) for _, features in fixtures]
    data = np.asarray(vectors, dtype=np.float64)
    expected = np.maximum(0, native.predict(data, num_threads=2))
    session = ort.InferenceSession(onnx_bytes, providers=["CPUExecutionProvider"])
    actual, = session.run([OUTPUT], {INPUT: data})
    if actual.shape != (len(fixtures), 1):
        raise ValueError("ONNX did not produce one ETA per fixture")
    error = np.abs(actual[:, 0] - expected)
    if not np.all(np.isfinite(error)) or np.max(error) > TOLERANCE_SECONDS:
        worst = int(np.argmax(error))
        raise ValueError(f"ONNX parity exceeded tolerance at {fixtures[worst][0]}: {error[worst]} s")

    output.mkdir()
    (output / "model.onnx").write_bytes(onnx_bytes)
    (output / schema_file.name).write_bytes(schema_file.read_bytes())
    (output / training_file.name).write_bytes(training_file.read_bytes())
    with (output / "parity-fixtures.jsonl").open("x", encoding="utf-8", newline="\n") as sink:
        for (case, features), vector, prediction in zip(fixtures, vectors, expected, strict=True):
            sink.write(json.dumps({
                "id": case,
                "features": dict(reversed(list(features.items()))),
                "encoded": vector,
                "expected_eta_seconds": float(prediction),
            }, separators=(",", ":"), allow_nan=False) + "\n")
    manifest = {
        "model_version": training["version"],
        "feature_schema_version": schema["version"],
        "input": INPUT,
        "output": OUTPUT,
        "tolerance_seconds": TOLERANCE_SECONDS,
        "fixtures": len(fixtures),
        "python_maximum_absolute_error_seconds": float(np.max(error)),
        "versions": {"onnx": onnx.__version__, "onnxruntime": ort.__version__},
        "sha256": {name: sha256(output / name) for name in ("model.onnx", schema_file.name, training_file.name, "parity-fixtures.jsonl")},
    }
    (output / "onnx-manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"Python ONNX parity: {len(fixtures)} rows, maximum error {np.max(error):.9g} s")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="directory produced by train_eta_model.py")
    parser.add_argument("datasets", type=Path, help="per-window dataset directories from the experiment")
    parser.add_argument("output", type=Path, help="new directory for the ONNX bundle")
    args = parser.parse_args()
    export(args.source, args.datasets, args.output)
