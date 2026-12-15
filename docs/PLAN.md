# Mahjong Session Keeper: implementation plan

A mobile-first web app (installable PWA). It is built with **Blazor WebAssembly (C#)** and runs the pretrained **[nikmomo/Mahjong-YOLO](https://github.com/nikmomo/Mahjong-YOLO)** tile detector in the browser with **ONNX Runtime Web**. The user photographs a winning hand. The app recognises the tiles, the user confirms them, and the app scores the hand and updates the session's point totals.

---

## 1. The model: nikmomo/Mahjong-YOLO

| Item | Value (from the repo README, as of Sep 2025) |
|------|-----------------------------------------------|
| Framework | Ultralytics **YOLOv11**, object detection (boxes and class), one stage |
| Weights | `trained_models_v2/yolo11n_best.pt` (5.2 MB), `yolo11s_best.pt` (18.3 MB), `yolo11m_best.pt` (38.7 MB); large and x-large are not released |
| Classes | 38: `1m–9m`, `0m` (red 5), `1p–9p`, `0p`, `1s–9s`, `0s`, `1z–7z` (E S W N White Green Red), `UNKNOWN` |
| Input | 640×640 RGB, /255, NCHW, input name `images` |
| Accuracy (val) | n: mAP50 0.880 / P 0.943 / R 0.748 · s: 0.881 / 0.929 / 0.765 · m: 0.865 / 0.822 / 0.772 |
| Training data | Kaggle "Mahjong hand photos taken with mobile camera" |
| Licence | **MIT** (keep the copyright notice in the app's About / third-party notices) |
| ONNX | The README mentions an ONNX export script (`scripts/convert_yolo_to_onnx.py`), but no `.onnx` file is committed; we export it ourselves |

**Implications for the app**
- One model call per photo. No region model, no classifier, no perspective warp. This keeps the JS side small.
- **Default to the nano model** (5.2 MB). It has the best precision and the same mAP50 as the small model. Offer **small** as an "accurate mode" setting. Medium is not worth the size.
- **Recall is the weak point** (about 75% of tiles found), so the app must make it easy to **add missing tiles**, not only fix wrong ones (see §5.3).
- The model does **not** know table regions. It can't tell hand, melds and dora apart, so grouping comes from layout heuristics plus user taps (see §4, step 5).
- **The class index order isn't documented**, and the README's sample `data.yaml` (nc: 34) contradicts the 38 count. Read the real order from `model.names` at export time and ship it in a manifest. Never hard-code it.

## 2. Architecture

```
┌──────────────────────── Browser (phone) ────────────────────────┐
│  Blazor WASM (C#)                                               │
│   ├─ UI: Session, Players, Round, Capture, Confirm-Hand, Score  │
│   ├─ Domain: Tile, Hand, Meld, Yaku, Fu/Han, Payments           │
│   ├─ Session state + history (IndexedDB via JS interop)         │
│   └─ ITileDetector ──[JSImport / IJSRuntime]──┐                 │
│                                               ▼                 │
│  JS module  detector.js                                         │
│   ├─ camera (file input / getUserMedia) → ImageBitmap           │
│   ├─ letterbox 640 + NCHW float32 (OffscreenCanvas)             │
│   ├─ onnxruntime-web session (WebGPU → WASM fallback)           │
│   ├─ decode [1, 4+nc, 8400] → conf filter → class-wise NMS      │
│   └─ returns [{cls, conf, x, y, w, h}] in original-image pixels │
│                                                                 │
│  Service worker: app shell + model in Cache Storage (offline)   │
└─────────────────────────────────────────────────────────────────┘
```

**Design rule:** pixels and tensors stay in JavaScript and ONNX Runtime Web. C# receives only the small detection list (at most about 20 items) and owns all game logic. This avoids slow marshalling of image buffers across the .NET↔JS boundary.

### Tech choices
- **.NET 10 (LTS)**, `blazorwasm` standalone template with the PWA option.
- **onnxruntime-web** (npm, pinned version). Use the WebGPU bundle with execution providers `['webgpu', 'wasm']`.
- **Interop:** `[JSImport]`/`[JSExport]` for the detector calls; `IJSRuntime` for incidental UI calls. No third-party Blazor ONNX wrapper is needed for one model.
- **No OpenCV.js.** Letterboxing and NMS are about 100 lines of JS.
- **Hosting:** multithreaded WASM needs cross-origin isolation (COOP/COEP headers). Cloudflare Pages, Azure Static Web Apps and Netlify can set those headers. GitHub Pages can't, so it would need `coi-serviceworker`. Without isolation the WASM backend still works on a single thread, just slower.

## 3. Model preparation (offline, Python)

`tools/model-export/export.py` is reproducible and pins its ultralytics version:

1. Fetch `yolo11n_best.pt` and `yolo11s_best.pt` from the repo at a **pinned commit SHA**.
2. Dump `model.names` → `models.json` (`{ name, version, sha256, imgsz, classes[] }`). Map each class name to the app's `Tile` enum once, in C#.
3. Export twice and compare the two:
   - **A:** `model.export(format="onnx", imgsz=640, opset=17, simplify=True)` produces raw output `[1, 42, 8400]`, so NMS happens in JS.
   - **B:** `nms=True` (if the pinned ultralytics supports it for ONNX) produces `[1, 300, 6]`, already filtered, and the JS gets simpler. Use B if ORT Web runs it correctly on both WebGPU and WASM; otherwise use A.
4. Optionally make FP16 versions (nano drops to about 2.6 MB). Measure that mAP doesn't regress.
5. **Golden outputs:** run `model.predict` on about 30 photos (Kaggle test split plus our own) and save the boxes as JSON. These become the regression fixtures for the browser decoder.
6. Copy the `.onnx` files and the manifest to `src/App/wwwroot/models/`. MIT allows committing them, but with Git LFS or a CDN if the repo should stay small.

## 4. Detection pipeline (JS) and hand assembly (C#)

1. **Capture:** use `<input type="file" accept="image/*" capture="environment">` as the default, because it's the most reliable on iOS and Android. A `getUserMedia` live preview comes in Phase 5; nano is fast enough for a few frames per second on WebGPU.
2. **Preprocess:** letterbox to 640, keeping the ratio and the padding offsets for un-mapping boxes later.
3. **Infer and decode:** keep detections above a confidence threshold, starting at 0.25 and lower than usual because recall is the weak point. Apply NMS at IoU 0.5, and map boxes back to the original image's pixels.
4. **Return to C#:** a `Detection[] { TileKind, IsRed, Confidence, Box }` list. `UNKNOWN` and low-confidence detections are flagged for review.
5. **Hand assembly (C#, pure and testable):**
   - Cluster detections into **rows** by the box's vertical centre, and sort each row left to right.
   - A **sideways box** (wider than tall) suggests a called tile in an open meld. Group runs of 3 or 4 around it as a suggested chi/pon/kan.
   - Check tile counts: 14 tiles plus one per kan, and no kind more than 4 times. Highlight any mismatch.
   - Dora indicators: either a second photo ("Capture dora") or a tap to assign tiles to the dora row.

## 5. C# domain and features

### 5.1 Solution layout
```
src/
  MahjongSessionKeeper.App/          Blazor WASM PWA (UI, interop, wwwroot/js/detector.js, wwwroot/models)
  MahjongSessionKeeper.Domain/       pure C#: tiles, hand assembly, decomposition, yaku, fu/han, payments, session
tests/
  MahjongSessionKeeper.Domain.Tests/ xUnit: scoring tables, yaku cases, hand assembly from fixture detections
  MahjongSessionKeeper.E2E/          Playwright: capture → confirm → score with fixture photos
tools/model-export/                  Python: export, manifest, golden outputs, (later) fine-tuning
```

### 5.2 Domain (no UI and no JS dependencies, fully unit-tested)
- `Tile` (34 kinds plus a red-five flag), `Meld` (chi, pon, open/closed kan), `Hand`, and `WinContext` (tsumo/ron, seat and round wind, riichi, ippatsu, haitei, rinshan, chankan, dora and ura-dora, honba, riichi sticks).
- **Decomposition:** 4 sets plus a pair, chiitoitsu, and kokushi. Pick the highest-scoring reading.
- **Yaku catalogue** plus rule-preset flags (kuitan, aka count, kiriage mangan, kazoe yakuman, double-wind fu, and so on).
- **Fu/han → base points → payments**, including mangan and above.
- **Session:** players and seats, dealer rotation, honba and the riichi-stick pot, exhaustive draws (tenpai/noten), chombo, final uma/oka, and an undo stack.
- Write the scoring engine in C#. Use the Python `mahjong` package only as a **test oracle**: generate thousands of random winning hands and compare scores in CI.

### 5.3 Screens (mobile-first, one-handed)
1. **Home:** new session, resume, or history.
2. **Session setup:** players, starting points, rule preset.
3. **Scoreboard:** round (e.g. East 2, 1 honba), points, riichi toggles, and buttons for Win / Draw / Chombo.
4. **Capture:** take a photo, then "Detecting…". The first use downloads the model with a progress bar.
5. **Confirm hand:** shows the photo with box overlays, and the tile strip below it in assembled order.
   - Tap a tile to change its kind from a 34-tile palette (red five is a toggle).
   - **Tap "+" to add a tile the model missed**, and long-press to delete a false positive.
   - Drag to group melds, pick the winning tile, and fill the dora row.
   - Tiles that are low-confidence or `UNKNOWN` get a highlight, and the tile-count status is always visible.
6. **Result:** yaku, han/fu, and a payment preview, then **Apply** to update the scoreboard.
7. **Manual entry:** the same confirm screen with no photo, used as the fallback for every flow.

**Persistence:** sessions live in IndexedDB. The model and app shell live in Cache Storage, so the app works fully offline after the first load.

## 6. Milestones

| Phase | Deliverable | Exit criteria |
|-------|-------------|---------------|
| **0. Spike** (1–2 days) | Export script, `models.json`, and a bare HTML page running nano with ORT Web | Boxes match the PyTorch golden JSON (IoU > 0.95, same class). Works on WebGPU and WASM on one Android phone and one iPhone. Latency is measured. |
| **1. Skeleton** | Solution, Blazor PWA shell, CI (build and tests), deploy to a COOP/COEP host | The app installs on phones and works offline |
| **2. Domain** | Tiles, decomposition, yaku, fu/han, payments, session, with tests | Oracle comparison passes on at least 10k random hands |
| **3. Manual flow** | Scoreboard, manual hand entry, result, history | A full hanchan can be played and scored with no camera |
| **4. Detection** | `detector.js`, interop, capture and confirm screens, hand assembly, model caching | Fixture photos need 2 or fewer corrections on average. Under 1.5 s per photo on a mid-range phone with WebGPU, under 4 s with WASM. |
| **5. Polish** | Live preview mode, an accurate-mode setting (small model), dora photo, i18n (EN/JA), About page with the MIT notice | Lighthouse PWA checks pass; first-load download under 15 MB |
| **6. Optional** | Fine-tune on photos of our own tile sets (the Kaggle data plus corrected crops users choose to share) | Recall above 0.85 on our test set |

## 7. Risks and mitigations

| Risk | Mitigation |
|------|------------|
| Recall of about 75%: tiles get missed | Lower confidence threshold, a prominent "+ add tile" control, and a tile-count check; fine-tuning in Phase 6 |
| The model doesn't separate hand, melds and dora | Layout heuristics (rows, sideways tiles) plus tap-to-group; a separate dora photo |
| Class order undocumented, and the README's nc 34 vs 38 discrepancy | Read `model.names` at export, ship it in the manifest, and test the mapping with golden outputs |
| Upstream repo changes or disappears | Pin the commit SHA and keep our exported ONNX and the manifest (MIT permits this) |
| Accuracy on other tile sets, lighting or angles | The confirm screen is always shown; fine-tuning path in Phase 6 |
| WebGPU missing or buggy on some devices | Automatic fallback to WASM; show the active backend in Settings |
| iOS Safari quirks (camera, storage eviction) | File-input capture as the default; `navigator.storage.persist()`; test on real devices each phase |
| Blazor WASM startup size | Trimming, Brotli, lazy-loaded assemblies; the model loads only on first capture |

## 8. Open questions for the owner
1. Which rule presets matter (e.g. M-League, Tenhou, EMA, house rules)?
2. Is one photo of hand, melds and dora together acceptable, or do you prefer separate shots?
3. Is there a hosting preference? This affects how the COOP/COEP headers are set.
4. Should corrected photos be collected (opt-in) for later fine-tuning?
