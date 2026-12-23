# Model scorecard

How well the app reads Alex's sample photos, end to end: the detector as the app runs it
(`wwwroot/js/detector.js` with the model in `wwwroot/models`), then the app's own hand assembler.
Use it to compare a new model, or a detector change, with what the app does now.

The photos are not in the repo (they are in the project's `sample-photos` folder). `truth.json`
says what each one shows.

```sh
(cd src/MahjongSessionKeeper.App && npm ci)              # onnxruntime-web into wwwroot/lib
node tools/model-eval/detect.mjs <photos dir> /tmp/eval   # needs Playwright with Chromium
dotnet run --project tools/model-eval/Score -- /tmp/eval tools/model-eval/truth.json
```

It prints, per photo, whether the whole hand (concealed tiles and melds) came out right, how many of
its tiles did, and how many the app marks for review; then the totals.

These photos were also used to tune the detector, so they flatter it. Judge a new model on photos
it hasn't seen, too.

Scores on 2026-12-16 (17 photos):

| Detector | Hands right | Tiles right | Marked for review |
| --- | --- | --- | --- |
| Mahjong-YOLO v11n, before the White Dragon and 7m fixes | 15/17 | 97.6% | 25 |
| Mahjong-YOLO v11n, with them | 16/17 | 99.2% | 28 |
| YOLOX-Tiny, first training (2026-12-17) | 9/17 | 81.2% | 22 |
| RF-DETR Small, first Roboflow training (2026-12-17), raw at 640, no app post-processing | 6/17 | 87.6% | 6 |
| RF-DETR Small, second training on the riichi set + the Chinese set, raw at 640 | 10/17 | 91.6% | 7 |
| Same model in the app (export_rfdetr.py, int8, 32 MB), all the detector's steps | 7/17 | 89.2% | 12 |
| Same, full precision (115 MB) | 9/17 | 89.6% | — |
| RF-DETR Small, third training (same data, cleaned), raw at 640 | 8/17 | 92.4% | 7 |
| Same model in the app, int8 | 8/17 | 91.2% | 32 |
| YOLOv11 Nano trained on Roboflow on the same cleaned data, in the app (10 MB, 2.5 s a photo) | 11/17 | 92.0% | 4 |

Rescored 2026-12-17 after fixing the hand finder (tiles of the wall face down behind the hand made it
too long to be a hand, so a row of the heap was read instead: 8702 scored 0) and with the 7m rule off
for the new models (`"sevenRule": false`; it was tuned on Mahjong-YOLO's weak 6m/9m):

| Detector | Hands right | Tiles right | Marked for review |
| --- | --- | --- | --- |
| Mahjong-YOLO v11n (the app's model) | 16/17 | 99.2% | 28 |
| Alex's YOLOv11 Nano | 11/17 | 96.8% | 5 |
| RF-DETR second training, full precision (7m rule still on) | 9/17 | 94.4% | — |
| RF-DETR third training, int8 (8685 turned the wrong way: 0/16) | 8/17 | 90.0% | 9 |
| **Mahjong-YOLO, with Alex's YOLOv11 Nano filling gaps (shipped)** | **17/17** | **100%** | 28 |

Close-ups of 14 of the photos (Alex's crops, in the project files): Mahjong-YOLO 10/14, 98.6%; Alex's
YOLOv11 Nano 11/14, 98.6%; the two together 10/14, 98.6%. Together they take about 4.1 s a photo in desktop
Chromium against 2.4 s for Mahjong-YOLO alone.

The first YOLOX-Tiny found every blank White Dragon surely (0.95) and the upside-down 7m, but missed many
plain tiles (9m, 6m, 5m, 4s-6s in rows the old model reads at 0.85), above all when read at 960 pixels.
A test ruled out Roboflow's square stretch as the cause; the likeliest cause is too little, too narrow
training data.

The RF-DETR rows marked raw were read by `rfdetr_detect.py`, with each photo turned as the app read it
(an earlier run read two photos sideways and gave the first model 82%). 512 and 768 scored lower than 640.
In the app, RF-DETR needs the photo shrunk smoothly (`"smoothing": "high"` in models.json): the
browser's default shrink cost it 13 points. It takes about 11 s a photo in desktop Chromium against
2.4 s for the YOLO model, and the detector's steps tuned for YOLO (the 7m rule, kong backs) don't help it.
The first model's notes: It mixes up
neighbouring sou numbers (3s read as 4s, 2s as 3s), drops whole melds in some photos (8689: 0/14), and
is 114 MB as ONNX against 11 MB for the app's model. It did find both upside-down Red Dragons in 8702,
which the app's model misses.

## Hold-out set and YOLOv11 Small (19 Dec 2026)

`truth-holdout.json`: 84 of Alex's photos (IMG_8754-8838, in the project files), scored before they went
into the training data. Flower tiles are ignored: `flowers` gives where they lie, as fractions of the
photo. Four portrait shots with the row running up the photo are skipped. Raw (one 640 read, through
HandAssembler, flowers masked): Mahjong-YOLO 42/80, Alex's YOLOv11 Nano 61/80, YOLOv11 Small 69/80,
YOLOX-Tiny 67/80, before the layout fixes of 19 Dec. After them: YOLOv11 Small 78/80, YOLOX-Tiny 76/80.

The app now runs Alex's YOLOv11 Small alone (`alex-riichi-yolo11s.onnx`, 36 MB, flowers labelled `flower`
and dropped). In the app: full photos 13/13, close-ups 11/11, four kongs 3/3, 8736-8738 4/4, 8739-8743 6/7
(8743 is a side shot), hold-out 77/80 with flowers masked; about 3.8 s a photo in desktop Chromium. It
barely knows flower tiles yet (reads them as 1s or 5m), so with flowers left in the photo the hold-out
scores 56/80.

## Photos shot with the phone held sideways (23 Dec 2026)

YOLOv11 Small reads a tile as surely lying sideways or upside down, so the detector no longer relies on its
confidence to turn a photo upright: a line of tiles down the photo is turned by `uprightTurn` (what lies
beyond the hand, and the red ink at the foot of character tiles, 6p and 7p). 8860-8862 (hand, pung and dora
indicators) read right, 0/3 before. Checked on 117 photos: no upright photo is turned; turned a quarter each
way on purpose, 160 of 216 came back upright, 36 upside down (a plain row gives little to go by, or the
player had the tiles upside down) and 20 weren't caught.

## As riichi hands

`RiichiCheck` reads each photo as the app does, then judges the hand with the riichi scorer (on a discard,
seat South, round East, no riichi or dora; by tsumo when only that gives a yaku). It does the same with
what the photo really shows, and a photo passes when both verdicts agree: a win with its han and fu, a
complete hand with no yaku, a ready hand (13 tiles: each tile it waits on, judged the same way), or not a
win. `riichi_oracle.py` checks the real hands' verdicts with the Python `mahjong` package.

```sh
dotnet run --project tools/model-eval/RiichiCheck -- /tmp/eval tools/model-eval/truth.json /tmp/verdicts.json
python3 tools/model-eval/riichi_oracle.py /tmp/verdicts.json
```

2026-12-21, YOLOv11 Small: main set 23/23 verdicts agree; hold-out (69 photos on hand) 67/69. The two
that differ (8770, 8773) show 14 tiles that aren't a win; the app's one-tile guess turns each into a win
and marks the changed tile for review. The Python scorer agrees with every real-hand verdict.
