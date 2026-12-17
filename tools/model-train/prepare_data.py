"""Merges Roboflow COCO exports into one YOLOX dataset with the app's tile names.

Usage: python prepare_data.py <out dir> <export dir> [<export dir>[@chinese] ...]
Each export dir is a Roboflow "COCO" download: train/, valid/ (and test/), each holding the images and
_annotations.coco.json. The first export's valid/ (and test/) becomes the validation set; every other
split is training data. Writes <out>/annotations/{train,val}.json, <out>/train2017/, <out>/val2017/.

Add @chinese after an export whose labels use the Chinese-set codes, where B is bamboo, C characters,
D dots, and F and S are flowers and seasons (dropped): there 3S is a season, elsewhere it is 3 sou.

Tile names are mapped to the app's (1m-9m, 1p-9p, 1s-9s, 1z-7z, 0m/0p/0s for red fives, back); a
label it can't map (flowers, seasons, the dataset's own name) is dropped, and listed at the end.
Every training photo is also added turned a quarter or half round (at random), with its boxes, so the
model learns sideways and upside-down tiles. Photos are never mirrored: a mirrored 7m is no tile.
"""

import json
import random
import re
import shutil
import sys
from collections import Counter
from pathlib import Path

from PIL import Image, ImageOps

# The app's classes, in the order the model's outputs come (models.json lists them the same way).
CLASSES = [f"{n}{s}" for s in "mps" for n in range(1, 10)] + [f"{n}z" for n in range(1, 8)] + ["0m", "0p", "0s", "back"]

WORDS = {
    # Winds and dragons, in English and in the 7,755-image set's codes.
    "east": "1z", "south": "2z", "west": "3z", "north": "4z", "white": "5z", "green": "6z", "red": "7z",
    "ew": "1z", "sw": "2z", "ww": "3z", "nw": "4z", "wd": "5z", "gd": "6z", "rd": "7z",
    "haku": "5z", "hatsu": "6z", "chun": "7z", "ton": "1z", "nan": "2z", "sha": "3z", "pei": "4z",
    "back": "back", "facedown": "back", "face_down": "back", "ura": "back", "cover": "back", "flipped": "back", "0z": "back",
}
SUITS = {"m": "m", "man": "m", "c": "m", "character": "m", "characters": "m", "crak": "m",
         "p": "p", "pin": "p", "d": "p", "dot": "p", "dots": "p", "circle": "p", "circles": "p",
         "s": "s", "sou": "s", "b": "s", "bamboo": "s", "bam": "s"}


def app_name(label: str, chinese: bool = False) -> str | None:
    """The app's name for a dataset label, or None for one that isn't a tile of a riichi set."""
    raw = label.strip().lower().replace("-", "").replace(" ", "")
    if chinese and re.fullmatch(r"[1-9][fs]", raw):
        return None  # flowers and seasons
    if raw in CLASSES:
        return raw
    if raw in WORDS:
        return WORDS[raw]
    if m := re.fullmatch(r"(?:r|red|aka)5([a-z]+)|5([a-z]+)(?:r|red|aka)", raw):  # red fives: r5m, 5pr, aka5s
        suit = SUITS.get(m.group(1) or m.group(2))
        return f"0{suit}" if suit else None
    if m := re.fullmatch(r"([1-9])([a-z]+)", raw):  # 1m, 3pin, 7B (bamboo), 9C (characters), 2D (dots)
        suit = SUITS.get(m.group(2))
        return f"{m.group(1)}{suit}" if suit else None
    if m := re.fullmatch(r"([a-z]+)([1-9])", raw):  # man3, pin7
        suit = SUITS.get(m.group(1))
        return f"{m.group(2)}{suit}" if suit else None
    return None


def turn_box(box, width, height, quarter):
    """A COCO box [x, y, w, h] in a photo turned `quarter` quarters clockwise."""
    x, y, w, h = box
    for _ in range(quarter):
        x, y, w, h = height - y - h, x, h, w
        width, height = height, width
    return [x, y, w, h]


def main(out: Path, exports: list[str]) -> None:
    random.seed(7)
    for sub in ("annotations", "train2017", "val2017"):
        shutil.rmtree(out / sub, ignore_errors=True)
        (out / sub).mkdir(parents=True)
    sets = {"train": {"images": [], "annotations": []}, "val": {"images": [], "annotations": []}}
    dropped, kept = Counter(), Counter()
    next_id = {"image": 1, "box": 1}

    def add(split, image: Image.Image, name: str, boxes):
        folder = out / ("train2017" if split == "train" else "val2017")
        image.save(folder / name, quality=92)
        image_id = next_id["image"]; next_id["image"] += 1
        sets[split]["images"].append({"id": image_id, "file_name": name, "width": image.width, "height": image.height})
        for cls, box in boxes:
            sets[split]["annotations"].append({"id": next_id["box"], "image_id": image_id, "category_id": CLASSES.index(cls) + 1,
                                               "bbox": [round(v, 2) for v in box], "area": round(box[2] * box[3], 2), "iscrowd": 0})
            next_id["box"] += 1

    for n, spec in enumerate(exports):
        export, _, scheme = str(spec).partition("@")
        export, chinese = Path(export), scheme == "chinese"
        for split_dir in sorted(p for p in export.iterdir() if p.is_dir()):
            annotations = split_dir / "_annotations.coco.json"
            if not annotations.exists():
                continue
            split = "val" if n == 0 and split_dir.name in ("valid", "val", "test") else "train"
            coco = json.loads(annotations.read_text())
            names = {c["id"]: c["name"] for c in coco["categories"]}
            boxes_of = {}
            for a in coco["annotations"]:
                cls = app_name(names[a["category_id"]], chinese)
                if cls is None:
                    dropped[names[a["category_id"]]] += 1
                    continue
                kept[cls] += 1
                boxes_of.setdefault(a["image_id"], []).append((cls, a["bbox"]))
            for info in coco["images"]:
                image = ImageOps.exif_transpose(Image.open(split_dir / info["file_name"])).convert("RGB")
                boxes = boxes_of.get(info["id"], [])
                stem = f"d{n}_{split_dir.name}_{info['id']}"
                add(split, image, stem + ".jpg", boxes)
                if split == "train":
                    quarter = random.choice([1, 2, 3])
                    turned = image.rotate(-90 * quarter, expand=True)  # PIL turns anticlockwise
                    add(split, turned, f"{stem}_t{quarter}.jpg",
                        [(c, turn_box(b, image.width, image.height, quarter)) for c, b in boxes])

    sizes = Counter((i["width"], i["height"]) for data in sets.values() for i in data["images"])
    (w, h), n = sizes.most_common(1)[0]
    if w == h and n > 0.5 * sum(sizes.values()):
        print(f"WARNING: {n} photos are {w}x{h}. A version resized to a square stretches the tiles, and the model then "
              "misreads photos the app reads at their own shape. Generate the Roboflow version with Resize off (or 'Fit').")
    categories = [{"id": i + 1, "name": c, "supercategory": "tile"} for i, c in enumerate(CLASSES)]
    for split, data in sets.items():
        (out / "annotations" / f"{split}.json").write_text(json.dumps({**data, "categories": categories}))
        print(f"{split}: {len(data['images'])} photos, {len(data['annotations'])} tiles")
    print("Tiles per class:", dict(sorted(kept.items())))
    missing = [c for c in CLASSES if not kept[c]]
    if missing:
        print("No examples of:", missing)
    if dropped:
        print("Labels dropped (not mapped to a tile):", dict(dropped))


if __name__ == "__main__":
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    main(Path(sys.argv[1]), sys.argv[2:])
