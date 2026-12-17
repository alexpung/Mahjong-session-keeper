"""Builds train_yolox.ipynb from this folder's scripts, so the notebook carries their current text.
Run it after changing prepare_data.py, exp_mahjong.py or export_onnx.py: python make_notebook.py"""

import json
from pathlib import Path

HERE = Path(__file__).parent
YOLOX_COMMIT = "6ddff48"


def md(text):
    return {"cell_type": "markdown", "metadata": {}, "source": text.strip().splitlines(keepends=True)}


def code(text):
    return {"cell_type": "code", "metadata": {}, "execution_count": None, "outputs": [],
            "source": text.strip().splitlines(keepends=True)}


def script(name):
    return code(f"%%writefile /content/work/{name}\n" + (HERE / name).read_text())


cells = [
    md("""
# Train a tile detector for Mahjong Session Keeper

Trains YOLOX (Apache-2.0) on Roboflow Universe mahjong datasets (CC BY 4.0) plus your own labelled photos,
and exports it in the form the app reads. Run the cells in order with **Runtime → Change runtime type → T4 GPU**.

1. **Settings**: your Roboflow fork, the model size, the number of epochs.
2. **Set up**: YOLOX and this project's scripts.
3. **Data**: downloads the datasets (asks for your Roboflow API key) and merges them, with the app's tile names.
4. **Train**: checkpoints go to Google Drive, so a disconnect loses nothing: run the *resume* cell to go on.
5. **Export**: downloads `models.zip` (the model and `models.json`). Send it back; it is tested against the
   sample photos before it goes anywhere near the app.
"""),
    code("""
!nvidia-smi -L
"""),
    md("## 1. Settings"),
    code("""
# Your fork of the Riichi Mahjong Detection dataset, with your own photos added: the workspace and project
# names are in its URL, app.roboflow.com/<workspace>/<project>/<version>. Its validation photos score training.
# Generate the version with Resize OFF (or "Fit within"): "Stretch to 640x640" squashes the tiles.
DATASETS = [
    {"workspace": "YOUR-WORKSPACE", "project": "riichi-mahjong-detection", "version": 1},
    # More data, labelled with Chinese-set codes (B bamboo, C characters, D dots; flowers and seasons dropped).
    # It makes training several times longer: leave it out at first.
    # {"workspace": "yolo-bhxks", "project": "mahjong-baq4s-pljib", "version": 1, "chinese": True},
]
MODEL_SIZE = "tiny"   # nano (~4 MB), tiny (~20 MB), s (~35 MB): bigger reads better but slower on phones
EPOCHS = 100          # one to two hours on a T4
BATCH = 16            # 800-pixel training: 32 may not fit in a T4's memory

import os
# Checkpoints go to Google Drive, so a disconnect loses nothing. If Drive can't be connected (for instance
# "credential propagation was unsuccessful"), they stay in this session only: download them before it ends.
try:
    from google.colab import drive
    drive.mount("/content/drive")
    OUTPUT_DIR = "/content/drive/MyDrive/mahjong-yolox"
except Exception as error:
    print("Google Drive not connected:", error)
    print("Checkpoints are kept in /content/outputs; a disconnect loses them.")
    OUTPUT_DIR = "/content/outputs"
os.makedirs(OUTPUT_DIR, exist_ok=True)
os.makedirs("/content/work", exist_ok=True)
os.environ.update(DATA_DIR="/content/data", OUTPUT_DIR=OUTPUT_DIR, EPOCHS=str(EPOCHS), MODEL_SIZE=MODEL_SIZE,
                  # YOLOX's checkpoints hold numbers PyTorch 2.6+ won't load by default: they are our own files.
                  TORCH_FORCE_NO_WEIGHTS_ONLY_LOAD="1")
"""),
    md("## 2. Set up"),
    code(f"""
%cd /content
![ -d YOLOX ] || git clone -q https://github.com/Megvii-BaseDetection/YOLOX.git
!cd YOLOX && git checkout -q {YOLOX_COMMIT}
# YOLOX's own requirements pin onnx-simplifier, which no longer installs: take the rest, and YOLOX itself without them.
!pip install -q loguru thop ninja tabulate psutil tensorboard pycocotools onnx onnxruntime roboflow
!pip install -q --no-deps --no-build-isolation -e YOLOX
![ -f yolox_{{MODEL_SIZE}}.pth ] || wget -q https://github.com/Megvii-BaseDetection/YOLOX/releases/download/0.1.1rc0/yolox_{{MODEL_SIZE}}.pth
"""),
    script("prepare_data.py"),
    script("exp_mahjong.py"),
    script("export_onnx.py"),
    md("## 3. Data"),
    code("""
from getpass import getpass
from roboflow import Roboflow

rf = Roboflow(api_key=getpass("Roboflow API key (Settings → API Keys): "))
exports = []
for d in DATASETS:
    project = rf.workspace(d["workspace"]).project(d["project"])
    folder = f"/content/exports/{d['project']}-{d['version']}"
    project.version(d["version"]).download("coco", location=folder, overwrite=True)
    exports.append(folder + ("@chinese" if d.get("chinese") else ""))

%cd /content/work
!python prepare_data.py /content/data {" ".join(exports)}
"""),
    md("""
Check the summary above: every tile should have examples (red fives may be few), and the dropped labels
should only be flowers, seasons or the dataset's own name. A tile label it didn't map means
`prepare_data.py` needs another spelling: say which.
"""),
    md("## 4. Train"),
    code("""
%cd /content/work
!python /content/YOLOX/tools/train.py -f /content/work/exp_mahjong.py -d 1 -b {BATCH} --fp16 -o -c /content/yolox_{MODEL_SIZE}.pth
"""),
    md("If the session disconnected, run sections 1 to 3 again, then this cell instead of the one above:"),
    code("""
%cd /content/work
!python /content/YOLOX/tools/train.py -f /content/work/exp_mahjong.py -d 1 -b {BATCH} --fp16 -o --resume
"""),
    md("""
Every 5 epochs the log shows the validation scores; `AP50` is the share of tiles found and named right
(at a loose box overlap), the figure to watch. The best checkpoint is kept as `best_ckpt.pth`.
"""),
    md("## 5. Export"),
    code("""
%cd /content/work
best = f"{OUTPUT_DIR}/mahjong_{MODEL_SIZE}/best_ckpt.pth"
sample = next(iter(__import__("glob").glob("/content/data/val2017/*.jpg")), "")
!python export_onnx.py {best} /content/models {sample}
!cd /content/models && zip -q -r /content/models.zip .
from google.colab import files
files.download("/content/models.zip")
"""),
]

notebook = {"cells": cells, "metadata": {"accelerator": "GPU", "colab": {"gpuType": "T4", "provenance": []},
            "kernelspec": {"display_name": "Python 3", "name": "python3"}, "language_info": {"name": "python"}},
            "nbformat": 4, "nbformat_minor": 0}
(HERE / "train_yolox.ipynb").write_text(json.dumps(notebook, indent=1, ensure_ascii=False) + "\n")
print("Wrote train_yolox.ipynb")
