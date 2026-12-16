# Training a tile detector

`train_yolox.ipynb` trains YOLOX (Apache-2.0) on the CC BY 4.0 Roboflow Universe mahjong datasets plus our
own labelled photos, on a free Colab GPU, and exports a model the app reads without code changes
(`export_onnx.py` folds YOLOX's input and output conventions into the model). The notebook carries the
scripts in this folder; rebuild it with `python make_notebook.py` after changing them.

- `prepare_data.py`: merges Roboflow COCO exports, maps their tile labels to the app's (`1m`…`7z`,
  `0m/0p/0s` red fives, `back`), adds each training photo turned a quarter or half round. Never mirrors.
- `exp_mahjong.py`: the YOLOX experiment (Tiny by default, 640 pixels, no mirroring, no mixup).
- `export_onnx.py`: ONNX with dynamic input size, checked against PyTorch at 640 and 960, and `models.json`.

Checked on a CPU without a GPU (2026-12-16): the data preparation (boxes stay on their tiles when a photo
is turned), loading the COCO weights (456 of 462 tensors; the class layers are new), training steps on the
prepared data, the export (identical to YOLOX's own decoding, ONNX equal to PyTorch at both sizes), and
the exported model loading and running in the app's detector. A full run on a GPU has not been done here.

To try a trained model: put its `.onnx` and `models.json` in `src/MahjongSessionKeeper.App/wwwroot/models/`
and score it with `tools/model-eval` against the current one.

Credit for the app's About page once a trained model ships: the datasets' authors on Roboflow Universe
(CC BY 4.0) and YOLOX (Apache-2.0).
