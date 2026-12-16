"""Exports a trained checkpoint to ONNX in the shape the app's detector already reads, with models.json.

Usage: python export_onnx.py <checkpoint.pth> <out dir> [sample photo]

The app (wwwroot/js/detector.js) feeds RGB pixels scaled 0-1, at any size that is a multiple of 32 each
way, and reads one output [1, 4 + classes, anchors]: box centre x, y, width, height in input pixels,
then one score per class (as Ultralytics models give). YOLOX wants BGR pixels 0-255 and gives
[1, anchors, 5 + classes] with box offsets from a grid and a separate objectness. The wrapper below
does both conversions inside the model, so the app needs only the new files.
"""

import hashlib
import json
import sys
from pathlib import Path

import numpy as np
import onnxruntime as ort
import torch
from torch import nn

from exp_mahjong import Exp
from prepare_data import CLASSES

INPUT_SIZES = [640, 960]  # the passes the app runs


class AppHead(nn.Module):
    def __init__(self, model):
        super().__init__()
        self.backbone, self.head = model.backbone, model.head

    def forward(self, images):
        x = images[:, [2, 1, 0]] * 255.0  # RGB 0-1 -> BGR 0-255
        levels = []
        for k, (feature, stride) in enumerate(zip(self.backbone(x), self.head.strides)):
            f = self.head.stems[k](feature)
            cls = self.head.cls_preds[k](self.head.cls_convs[k](f))
            reg_feat = self.head.reg_convs[k](f)
            reg, obj = self.head.reg_preds[k](reg_feat), self.head.obj_preds[k](reg_feat)
            h, w = reg.shape[-2:]
            ys = torch.arange(h, dtype=reg.dtype, device=reg.device).view(1, 1, h, 1).expand(1, 1, h, w)
            xs = torch.arange(w, dtype=reg.dtype, device=reg.device).view(1, 1, 1, w).expand(1, 1, h, w)
            cx, cy = (reg[:, 0:1] + xs) * stride, (reg[:, 1:2] + ys) * stride
            wh = torch.exp(reg[:, 2:4]) * stride
            scores = obj.sigmoid() * cls.sigmoid()
            levels.append(torch.cat([cx, cy, wh, scores], 1).flatten(start_dim=2))
        return torch.cat(levels, 2)


def letterbox(photo: Path, size: int) -> np.ndarray:
    """As the app does: longest edge to `size`, padded grey to multiples of 32, centred."""
    from PIL import Image, ImageOps
    image = ImageOps.exif_transpose(Image.open(photo)).convert("RGB")
    scale = size / max(image.size)
    w, h = round(image.width * scale), round(image.height * scale)
    W, H = -(-w // 32) * 32, -(-h // 32) * 32
    canvas = Image.new("RGB", (W, H), (114, 114, 114))
    canvas.paste(image.resize((w, h)), ((W - w) // 2, (H - h) // 2))
    return (np.asarray(canvas, dtype=np.float32) / 255.0).transpose(2, 0, 1)[None]


def main(checkpoint: Path, out: Path, sample: Path | None) -> None:
    exp = Exp()
    model = exp.get_model()
    model.load_state_dict(torch.load(checkpoint, map_location="cpu", weights_only=False)["model"])
    app = AppHead(model.eval()).eval()

    out.mkdir(parents=True, exist_ok=True)
    name = f"mahjong-yolox-{exp.exp_name.split('_')[-1]}.onnx"
    dummy = torch.rand(1, 3, 480, 640)
    export = dict(input_names=["images"], output_names=["output"], opset_version=17,
                  dynamic_axes={"images": {2: "height", 3: "width"}, "output": {2: "anchors"}})
    with torch.no_grad():
        try:
            torch.onnx.export(app, dummy, out / name, dynamo=False, **export)
        except TypeError:  # torch before 2.5 has no dynamo argument
            torch.onnx.export(app, dummy, out / name, **export)

    # The ONNX model must agree with PyTorch, at both of the app's sizes.
    session = ort.InferenceSession(str(out / name), providers=["CPUExecutionProvider"])
    for size in INPUT_SIZES:
        x = letterbox(sample, size) if sample else np.random.rand(1, 3, size * 3 // 4 // 32 * 32, size).astype(np.float32)
        got = session.run(None, {"images": x})[0]
        with torch.no_grad():
            want = app(torch.from_numpy(x)).numpy()
        assert got.shape == want.shape == (1, 4 + len(CLASSES), got.shape[2]), got.shape
        assert np.allclose(got, want, atol=1e-2), float(np.abs(got - want).max())
        best = got[0, 4:].max(axis=0)
        print(f"{size}: input {x.shape[3]}x{x.shape[2]}, {got.shape[2]} anchors, {int((best > 0.3).sum())} above 0.3")

    manifest = {
        "model": name,
        "source": "YOLOX (Apache-2.0) trained on CC BY 4.0 Roboflow Universe mahjong datasets and our own photos",
        "onnxSha256": hashlib.sha256((out / name).read_bytes()).hexdigest(),
        "inputName": "images",
        "inputSizes": INPUT_SIZES,
        "classes": CLASSES,
    }
    (out / "models.json").write_text(json.dumps(manifest, indent=2) + "\n")
    print(f"Wrote {out / name} ({(out / name).stat().st_size / 1e6:.1f} MB) and models.json")


if __name__ == "__main__":
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    main(Path(sys.argv[1]), Path(sys.argv[2]), Path(sys.argv[3]) if len(sys.argv) > 3 else None)
