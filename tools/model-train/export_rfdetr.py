"""Turns an RF-DETR checkpoint trained on Roboflow (weights.pt) into the ONNX model the app reads.

  pip install rfdetr onnx onnxruntime
  python export_rfdetr.py weights.pt <out dir> [--size 640] [--int8]

The app's detector reads YOLO-shaped output, so the RF-DETR graph is wrapped:
  in:  RGB 0-1 [1, 3, size, size] (the app pads the photo square with black, as Roboflow's "Fit (black
       edges)" did in training); ImageNet normalising is done inside.
  out: [1, 4 + C, 300] = box centre x/y, width, height in input pixels, then per-class sigmoid scores
       in the app's tile names. The riichi set's 0z and Alex's "cover" both become "back".
Writes model.onnx and models.json to <out dir>.

Roboflow sorts class names alphabetically and puts the dataset's own name first (index 0). The class
list isn't saved in the checkpoint, so it is rebuilt from the number of outputs: 44 for the first
training (flowers 1f-4f before each 1m-4m), 43 for the second (three leftover classes after 1z-3z).
These were worked out by matching the model's boxes to the app model's readings of Alex's photos.
"""

import argparse
import hashlib
import json
from pathlib import Path

import numpy as np
import onnx
from onnx import helper, numpy_helper, TensorProto

APP_CLASSES = [f"{n}{s}" for s in "mps" for n in range(1, 10)] + [f"{n}z" for n in range(1, 8)] + ["0m", "0p", "0s", "back"]


def roboflow_names(outputs: int) -> list:
    names = ["0m", "0p", "0s", "back"]  # 0z: the riichi set's back
    for d in "123456789":
        before = [None] if outputs == 44 and d <= "4" else []
        after = [None] if outputs == 43 and d <= "3" else []
        names += before + [d + s for s in "mps"] + ([d + "z"] if d <= "7" else []) + after
    names = [None] + names + ["back"]  # 0: dataset name; last: "cover"
    if len(names) != outputs:
        raise SystemExit(f"Don't know the class order of a model with {outputs} outputs")
    return names


def wrap(path: Path, out: Path, size: int) -> None:
    model = onnx.load(str(path))
    graph = model.graph
    labels_dim = graph.output[1].type.tensor_type.shape.dim[-1].dim_value
    names = roboflow_names(labels_dim)

    # Normalise inside: the original input becomes an internal value fed by (x - mean) / std.
    raw = graph.input[0]
    inner = raw.name
    raw.name = "images"
    for node in graph.node:
        node.input[:] = [inner + "_n" if i == inner else i for i in node.input]
    graph.initializer.extend([
        numpy_helper.from_array(np.array([0.485, 0.456, 0.406], np.float32).reshape(1, 3, 1, 1), "rf_mean"),
        numpy_helper.from_array(np.array([0.229, 0.224, 0.225], np.float32).reshape(1, 3, 1, 1), "rf_std"),
        numpy_helper.from_array(np.array([size] * 4, np.float32), "rf_size"),
    ])
    pre = [helper.make_node("Sub", ["images", "rf_mean"], ["rf_centred"]),
           helper.make_node("Div", ["rf_centred", "rf_std"], [inner + "_n"])]

    # Scores in app order: each app class takes the most of the model's columns with that name.
    post = [helper.make_node("Sigmoid", [graph.output[1].name], ["rf_probs"])]
    columns = []
    for c, name in enumerate(APP_CLASSES):
        idx = [i for i, n in enumerate(names) if n == name]
        if not idx:
            raise SystemExit(f"The model has no {name}")
        graph.initializer.append(numpy_helper.from_array(np.array(idx, np.int64), f"rf_idx{c}"))
        post.append(helper.make_node("Gather", ["rf_probs", f"rf_idx{c}"], [f"rf_g{c}"], axis=2))
        post.append(helper.make_node("ReduceMax", [f"rf_g{c}"], [f"rf_c{c}"], axes=[2], keepdims=1))
        columns.append(f"rf_c{c}")
    post += [
        helper.make_node("Concat", columns, ["rf_scores"], axis=2),
        helper.make_node("Mul", [graph.output[0].name, "rf_size"], ["rf_boxes"]),
        helper.make_node("Concat", ["rf_boxes", "rf_scores"], ["rf_all"], axis=2),
        helper.make_node("Transpose", ["rf_all"], ["output0"], perm=[0, 2, 1]),
    ]
    nodes = pre + list(graph.node) + post
    del graph.node[:]
    graph.node.extend(nodes)
    del graph.output[:]
    graph.output.append(helper.make_tensor_value_info("output0", TensorProto.FLOAT, [1, 4 + len(APP_CLASSES), None]))
    model.opset_import[0].version = max(model.opset_import[0].version, 13)
    onnx.checker.check_model(model)
    onnx.save(model, str(out))


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("weights")
    ap.add_argument("out")
    ap.add_argument("--size", type=int, default=640)
    ap.add_argument("--int8", action="store_true", help="quantise weights to 8 bits (about a quarter the size)")
    a = ap.parse_args()
    out = Path(a.out)
    out.mkdir(parents=True, exist_ok=True)

    import torch
    from rfdetr import RFDETRSmall
    checkpoint = torch.load(a.weights, map_location="cpu", weights_only=True)
    outputs = checkpoint["model"]["class_embed.weight"].shape[0]
    raw = out / "raw" / "rfdetr-small.onnx"
    if not raw.exists():  # the export takes minutes
        rf = RFDETRSmall(pretrain_weights=a.weights, num_classes=outputs - 1, device="cpu")
        raw = Path(rf.export(output_dir=str(out / "raw"), shape=(a.size, a.size), verbose=False))

    target = out / "model.onnx"
    wrap(raw, target, a.size)
    if a.int8:
        from onnxruntime.quantization import QuantType, quantize_dynamic
        quantize_dynamic(str(target), str(out / "model-int8.onnx"), weight_type=QuantType.QUInt8)
        target = out / "model-int8.onnx"
    name = "mahjong-rfdetr-small.onnx"
    (out / name).write_bytes(target.read_bytes())
    manifest = {
        "model": name,
        "source": "RF-DETR Small (Apache-2.0) trained on Roboflow riichi datasets (CC BY 4.0) and own photos",
        "weightsSha256": hashlib.sha256(Path(a.weights).read_bytes()).hexdigest(),
        "onnxSha256": hashlib.sha256((out / name).read_bytes()).hexdigest(),
        "inputName": "images",
        "inputSizes": [a.size],
        "square": True,
        "padColour": 0,
        "smoothing": "high",
        "sevenRule": False,
        "classes": APP_CLASSES,
    }
    (out / "models.json").write_text(json.dumps(manifest, indent=2) + "\n")
    print(f"Wrote {out / name} ({(out / name).stat().st_size / 1e6:.0f} MB) and models.json")


if __name__ == "__main__":
    main()
