# Mahjong Session Keeper: implementation plan

A mobile-first web app (installable PWA). It is built with **Blazor WebAssembly (C#)** and runs the **mahjong YOLO models** in the browser with **ONNX Runtime Web**. The user photographs a winning hand. The app recognises the tiles, the user confirms them, and the app scores the hand and updates the session's point totals.

---

## 1. Assumptions to confirm

| # | Assumption | Why it matters |
|---|------------|----------------|
| A1 | "mahjong-YOLO" means **HaseLab/mahjong-models** on Hugging Face. It has three models: a region YOLO, a tile YOLO and a ResNet-50 classifier. | It is the only public pretrained set found that covers riichi tiles end to end. If a different model is meant, §3 and §5 change. |
| A2 | Ruleset is **Japanese riichi**. | The classifier's 39 classes (including red fives and `back`) are riichi tiles. |
| A3 | The model **licence is checked before release**. | The model card shows no licence. Ask the authors before redistributing the weights. |
| A4 | Recognition works on a **still photo**, not a live video stream. | Three models in a row (region, tile, then up to about 20 ResNet-50 crops) are too heavy for real-time video on phones. |

## 2. Architecture

```
┌──────────────────────── Browser (phone) ────────────────────────┐
│  Blazor WASM (C#)                                               │
│   ├─ UI: Session, Players, Round, Capture, Confirm-Hand, Score  │
│   ├─ Domain: Tile, Hand, Meld, Yaku, Fu/Han, Payments           │
│   ├─ Session state + history (IndexedDB via JS interop)         │
│   └─ IRecognitionService ──[JSImport / IJSRuntime]──┐           │
│                                                     ▼           │
│  JS module  recognition.js                                      │
│   ├─ camera (getUserMedia) / file input → ImageBitmap           │
│   ├─ preprocess (letterbox, NCHW float32) on canvas/OffscreenCanvas │
│   ├─ onnxruntime-web InferenceSession ×3 (WebGPU → WASM fallback) │
│   ├─ YOLO-seg decode + mask→polygon + 4-point perspective warp  │
│   └─ returns compact JSON: [{region, tileClass, conf, box}]     │
│                                                                 │
│  Service worker: app shell + model files in Cache Storage       │
└─────────────────────────────────────────────────────────────────┘
```

**Design rule:** pixel-heavy work stays in JavaScript and ONNX Runtime Web. Large tensors never cross the .NET↔JS boundary. C# receives only the small result list and owns all game logic. Interop marshalling of image buffers in Blazor WASM is slow, and ORT Web runs pre- and post-processing in JS anyway.

### Tech choices
- **.NET 10 (LTS)**, `blazorwasm` standalone template with the PWA option. AOT compilation is optional, enabled later if the scoring code needs it.
- **onnxruntime-web** (npm, pinned version). Load the `ort.webgpu.min.mjs` bundle and use execution providers `['webgpu', 'wasm']`.
- **Interop:** `[JSImport]`/`[JSExport]` (`System.Runtime.InteropServices.JavaScript`) for typed, low-overhead calls; `IJSRuntime` is fine for UI-only calls. The third-party wrapper `SpawnDev.BlazorJS.OnnxRuntimeWeb` is an alternative. Keep a hand-written JS module so the dependency surface stays small.
- **No OpenCV.js** (it is about 8 MB). The perspective warp is a small homography solve plus a WebGL or canvas resample, written in house.
- **Hosting:** multithreaded WASM in ORT needs cross-origin isolation (COOP/COEP headers). Host on Cloudflare Pages, Azure Static Web Apps or Netlify, which can set headers. GitHub Pages can't, so it would need `coi-serviceworker`.

## 3. Model preparation (offline, Python)

`tools/model-export/` holds a reproducible script that is not shipped:

1. Download `regions-yolo-26n.pt`, `tile-yolo-26n.pt` and `classifier-resnet50.pt` with `huggingface_hub`.
2. **YOLO → ONNX:** `YOLO(pt).export(format="onnx", imgsz=640, opset=17, simplify=True, dynamic=False)`. Then inspect the output shapes with `onnx` or Netron. The `26n` suffix suggests YOLO26, which is NMS-free end to end; confirm whether the output is already post-NMS (`[1, N, 6+32]` plus mask protos) or raw. The JS decoder depends on this.
3. **ResNet-50 → ONNX:** `torch.onnx.export` with input `[B,3,224,224]` and a dynamic batch axis. Confirm how the checkpoint is saved (whole model or state_dict) and its **normalisation** (assume ImageNet mean/std, and verify it against the reference pipeline in step 5).
4. **Shrink for mobile:** the ResNet is 94.7 MB, so convert it to FP16 (about 47 MB) or dynamic INT8 with `onnxruntime.quantization` (about 24 MB). Measure the accuracy drop. If it is too large or slow, consider distilling to MobileNetV3 or EfficientNet-B0 on the same 39 classes (about 5–10 MB) in a later phase.
5. **Golden outputs:** run the original PyTorch pipeline on 20–30 test photos and save the JSON. These photos become the regression fixtures for the browser implementation.
6. Publish the `.onnx` files and a `models.json` manifest (name, version, sha256, input size, class list) to `wwwroot/models/` or to a CDN.

## 4. Recognition pipeline (JS module)

1. **Input:** capture through `<input type="file" accept="image/*" capture="environment">`, which is the most reliable choice on iOS and Android, or through a `getUserMedia` preview with a shutter button. Downscale to a 1280 px long edge.
2. **Region model:** letterbox to 640, run, and decode. Keep `self_hand`, `meld_0`, `dora` and, optionally, the `riichi_*` classes.
3. **Tile model:** crop each kept region, letterbox, run, and decode masks to polygons. Approximate each polygon to 4 corners with a min-area rectangle or quad fit.
4. **Warp:** warp each tile quad to 224×224 RGB, and batch all crops into one tensor.
5. **Classifier:** run once with batch N, then softmax. Return the top-3 classes and their confidences for each tile.
6. **Output to C#:** `RecognitionResult { regions[], tiles[{ region, order(x-sorted), top3[], conf, quad }] }` plus a debug overlay image (optional).
7. **Lifecycle:** create sessions lazily on first use and reuse them. Warm up with a dummy run. Show download progress while models load the first time, then serve them from Cache Storage.

## 5. C# domain and features

### 5.1 Projects
```
src/
  MahjongSessionKeeper.App/          Blazor WASM PWA (UI, interop, wwwroot/js, wwwroot/models)
  MahjongSessionKeeper.Domain/       pure C#: tiles, hand parsing, yaku, fu/han, payments, session
tests/
  MahjongSessionKeeper.Domain.Tests/ xUnit: scoring tables, yaku cases, session math
  MahjongSessionKeeper.E2E/          Playwright: capture→confirm→score flow with fixture images
tools/model-export/                  Python export, quantise and golden-output scripts
```

### 5.2 Domain (no UI and no JS dependencies, fully unit-tested)
- `Tile` (34 kinds + red-five flag), `Meld` (chi/pon/kan open/closed), `Hand`, `WinContext` (tsumo/ron, seat wind, round wind, riichi, ippatsu, haitei, rinshan, chankan, dora indicators, ura-dora, honba, riichi sticks).
- **Hand decomposition** into 4 sets + pair, chiitoitsu and kokushi; pick the decomposition with the highest score.
- **Yaku** catalogue (start with the standard WRC/EMA/Tenhou list, with flags for local rules such as kuitan and aka count).
- **Fu/han → base points → payments**, including mangan and above, kiriage-mangan as an option, and kazoe-yakuman as an option.
- **Session:** players, seats, dealer rotation, round/honba/riichi-stick pots, draws (tenpai/noten payments), chombo, uma/oka final settlement, and an undo stack.
- Write the scoring engine in house, because the rules are well specified and need tests. Use the Python `mahjong` package as a **test oracle** (generate thousands of random hands → compare scores), not as a runtime dependency.

### 5.3 Screens (mobile-first, one-handed)
1. **Home:** new session or resume. Shows a list of past sessions.
2. **Session setup:** 4 player names, starting points, ruleset preset.
3. **Scoreboard:** current round (e.g. East 2, 1 honba), points, riichi toggles, and Win / Draw / Chombo buttons.
4. **Capture:** camera, then "Recognising…" with a progress bar.
5. **Confirm hand:** recognised tiles in hand order. Tap a tile to swap it from its top-3 or a full tile palette. Drag to mark melds. Win tile selector. Dora indicator row. A low-confidence tile gets a highlight.
6. **Result:** yaku list, han/fu, payment preview, then *Apply* to update the scoreboard.
7. **Manual entry:** the same confirm-hand screen with no photo, used as the fallback when recognition fails.

Persistence: IndexedDB (through a small JS wrapper) for sessions; Cache Storage for models and the app shell, which makes the app fully offline after the first load.

## 6. Milestones

| Phase | Deliverable | Exit criteria |
|-------|-------------|---------------|
| **0. Spike** (days) | Python export script; a bare HTML page with ORT Web running all 3 ONNX models on one photo | Outputs match the PyTorch golden JSON within tolerance; WebGPU and WASM both work on one Android and one iPhone |
| **1. Skeleton** | Solution layout, Blazor PWA shell, CI (build + tests), deploy to a COOP/COEP host | The app installs on phones and works offline |
| **2. Domain** | Tile/hand model, decomposition, yaku, fu/han, payments, session state + tests | Oracle comparison passes on ≥10k random winning hands |
| **3. Manual flow** | Session, scoreboard, manual hand entry, result, history | A full hanchan can be played and scored with no camera |
| **4. Recognition** | JS recognition module, interop, capture and confirm screens, model caching | ≥90% of fixture photos need ≤1 manual correction; recognition takes under 3 s on a mid-range phone (WebGPU) and under 8 s (WASM) |
| **5. Polish** | Smaller classifier (quantised or distilled), debug overlay, settings, i18n (EN/JA) | First-load download ≤30 MB; Lighthouse PWA checks pass |

## 7. Risks and mitigations

| Risk | Mitigation |
|------|------------|
| Model licence unknown | Contact HaseLab before public release; keep the model files out of the repo (download them at build or first run) until it is clear. |
| Classifier size (95 MB) and memory on low-end phones | Quantise to FP16/INT8, batch classification, release sessions when idle, distil later. |
| Accuracy drops on users' own tile sets, lighting or angles | Confirm screen with top-3 swaps; optionally opt-in collection of corrected crops for fine-tuning. |
| Export differences (YOLO26 end-to-end head, mask protos) | Phase 0 spike validates the exported shapes against golden outputs before any app work. |
| WebGPU missing or buggy on some devices | Automatic WASM fallback; capability detection at startup; show the backend used in settings. |
| iOS Safari quirks (camera, storage eviction, memory caps) | File-input capture as the default; `navigator.storage.persist()`; test on real devices each phase. |
| Blazor WASM startup size | Trimming, Brotli, lazy-loaded assemblies; the models load only when Capture is first used. |

## 8. Open questions for the owner
1. Is HaseLab/mahjong-models the intended model, or a different "mahjong-YOLO"?
2. Which rule presets matter (e.g. M-League, Tenhou, EMA, house rules)?
3. Should recognition also read the **discard rivers** (for example to check furiten or record the game), or only the winning hand, melds and dora?
4. Is there a hosting preference? This affects how the COOP/COEP headers are set.
