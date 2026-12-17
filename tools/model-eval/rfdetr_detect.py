"""Read the photos with an RF-DETR ONNX model (no app post-processing) and write detections the
Score tool reads. Class order is Roboflow's alphabetical list with a superclass at 0:
0m 0p 0s 0z, then 1f 1m 1p 1s 1z ... 4f 4m 4p 4s 4z, 5m ... 9s, cover.

  python rfdetr_detect.py model.onnx 640 <photos dir> <out dir> [threshold]
Export first: RFDETRSmall(pretrain_weights=..., num_classes=43).export(shape=(640, 640))
"""
import glob, json, os, sys
import numpy as np, onnxruntime as ort
from PIL import Image

model, res, photos, outdir = sys.argv[1], int(sys.argv[2]), sys.argv[3], sys.argv[4]
threshold = float(sys.argv[5]) if len(sys.argv) > 5 else 0.5
names = ['0m', '0p', '0s', 'back']
for d in '123456789':
    names += ([None] if d <= '4' else []) + [d + s for s in 'mps'] + ([d + 'z'] if d <= '7' else [])
names = [None] + names + ['back']          # 0 = superclass, last = cover
os.makedirs(outdir, exist_ok=True)
session = ort.InferenceSession(model)
mean, std = np.array([0.485, 0.456, 0.406]), np.array([0.229, 0.224, 0.225])
for path in sorted(glob.glob(os.path.join(photos, '*.jpg'))):
    im = Image.open(path).convert('RGB')    # as the browser test reads it: no EXIF turn
    scale = 1600 / max(im.size)
    im = im.resize((round(im.width * scale), round(im.height * scale)))
    W, H = im.size; side = max(W, H); ox, oy = (side - W) // 2, (side - H) // 2
    square = Image.new('RGB', (side, side)); square.paste(im, (ox, oy))   # Fit (black edges)
    x = np.asarray(square.resize((res, res), Image.BILINEAR), dtype=np.float32) / 255
    x = ((x - mean) / std).transpose(2, 0, 1)[None].astype(np.float32)
    boxes, logits = session.run(None, {'input': x})
    probs = 1 / (1 + np.exp(-logits[0]))
    found = []
    for box, p in zip(boxes[0], probs):
        c = int(p.argmax())
        if p[c] < threshold or c >= len(names) or names[c] is None: continue
        cx, cy, w, h = box * side
        found.append(dict(label=names[c], confidence=round(float(p[c]), 3),
                          x=float(cx - w / 2 - ox), y=float(cy - h / 2 - oy), width=float(w), height=float(h)))
    name = os.path.basename(path).rsplit('.', 1)[0].replace('IMG_', '')
    json.dump(dict(width=W, height=H, detections=found), open(os.path.join(outdir, name + '.json'), 'w'))
