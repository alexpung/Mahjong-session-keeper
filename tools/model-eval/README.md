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
| YOLOX-Tiny, first training (2026-12-17), on a Roboflow version stretched to 640×640 | 9/17 | 81.2% | 22 |

The first YOLOX-Tiny found every blank White Dragon surely (0.95) and the upside-down 7m, but missed many
plain tiles (9m, 6m, 5m, 4s-6s in rows the old model reads at 0.85), above all when read at 960 pixels:
its training photos had been stretched square by Roboflow, so the tiles it learnt are a different shape.
