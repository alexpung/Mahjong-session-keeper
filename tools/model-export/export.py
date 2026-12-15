"""Export the Mahjong-YOLO tile detector to ONNX for the web app.

Source: https://github.com/nikmomo/Mahjong-YOLO (MIT licence), YOLOv11 nano weights.

Usage (Python 3.10+):
    python -m venv .venv
    .venv/bin/pip install torch --index-url https://download.pytorch.org/whl/cpu
    .venv/bin/pip install -r tools/model-export/requirements.txt
    .venv/bin/python tools/model-export/export.py

Writes src/MahjongSessionKeeper.App/wwwroot/models/mahjong-yolo11n.onnx and models.json.
The input size is dynamic (any multiple of 32 each way): the app reads each photo at 640 and
again at 960 pixels and merges the two, which finds tiles either size alone misses. The ONNX
output is the raw head, shape [1, 4 + classes, anchors]: box centre x, y, width, height in
input pixels, then one score per class. NMS runs in the browser (wwwroot/js/detector.js).
"""

import hashlib
import json
import pathlib
import shutil
import urllib.request

from ultralytics import YOLO

WEIGHTS_URL = "https://raw.githubusercontent.com/nikmomo/Mahjong-YOLO/main/trained_models_v2/yolo11n_best.pt"
WEIGHTS_SHA256 = "ea35d50b9568fc67277538038e7c456b3f29ebd65e1de7bd141e5a1d3a9d0ff1"
IMGSZ = 640
INPUT_SIZES = [640, 960]  # the passes the app runs, longest photo edge in input pixels

ROOT = pathlib.Path(__file__).resolve().parents[2]
OUT_DIR = ROOT / "src" / "MahjongSessionKeeper.App" / "wwwroot" / "models"
WORK = ROOT / "tools" / "model-export" / ".work"


def main() -> None:
    WORK.mkdir(parents=True, exist_ok=True)
    weights = WORK / "yolo11n_best.pt"
    if not weights.exists():
        urllib.request.urlretrieve(WEIGHTS_URL, weights)
    digest = hashlib.sha256(weights.read_bytes()).hexdigest()
    if digest != WEIGHTS_SHA256:
        raise SystemExit(f"Weights changed upstream (sha256 {digest}); review before updating WEIGHTS_SHA256.")

    model = YOLO(str(weights))
    exported = pathlib.Path(model.export(format="onnx", imgsz=IMGSZ, opset=17, simplify=True, nms=False, dynamic=True))

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    onnx_path = OUT_DIR / "mahjong-yolo11n.onnx"
    shutil.move(exported, onnx_path)

    manifest = {
        "model": onnx_path.name,
        "source": "https://github.com/nikmomo/Mahjong-YOLO (MIT)",
        "weightsSha256": WEIGHTS_SHA256,
        "onnxSha256": hashlib.sha256(onnx_path.read_bytes()).hexdigest(),
        "inputName": "images",
        "inputSizes": INPUT_SIZES,
        # Class index order as stored in the weights; never hard-code it elsewhere.
        "classes": [model.names[i] for i in range(len(model.names))],
    }
    (OUT_DIR / "models.json").write_text(json.dumps(manifest, indent=2) + "\n")
    print(json.dumps(manifest, indent=2))


if __name__ == "__main__":
    main()
