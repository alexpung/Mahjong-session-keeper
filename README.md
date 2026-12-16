# Mahjong-session-keeper

A mobile web app for keeping score in mahjong sessions. It's built with Blazor WebAssembly (C#) and hosted on GitHub Pages. See [docs/PLAN.md](docs/PLAN.md) for the full plan.

**What it does now (Zung Jung):**
1. **Settings:** choose the ruleset (Japanese is listed as coming soon), then set the discard payout (everyone pays the same, or everyone pays up to a cap, default 25, and the discarder pays the rest), the Chicken Hand value (1, 0 or not allowed), the session length (1–4 rounds of 4 hands, or a custom number up to 16, or a time limit), the starting chips, and whether play continues below zero.
2. **Players:** enter four names; seats are drawn at random.
3. **Scoreboard:** shows the hand in play as 東一局 (East 1), 東二局 … 南一局 and so on, with the seat winds, the dealer, scores and the hand history, with undo. The deal passes after every hand, as in Zung Jung. An **Adjust session** button at the top of the scoreboard opens a menu that changes the length while the session runs: the number of rounds (not below the round in play, and up to 16), or a timed session's end, moved by 5 or 15 minutes either way or set to a clock time (not before now, and at most 10 hours after the start). The display and guests follow the new end.
4. **Declare winner:** pick the winner and self-draw or discard (and the discarder when the cap rule is on), then choose how to enter the hand: take a photo, choose one already on the phone, enter the tiles by hand or pick the patterns (the camera, and its permission prompt, only comes up for the first). A photo is taken on a full-screen camera (hold the phone sideways for a row of tiles: they come out about twice the size). The Mahjong-YOLO model finds the tiles in the browser, reading each photo at two sizes (640 and 960 pixels) and merging the two, since each finds tiles the other misses; a photo taken sideways with the screen locked upright is turned the right way first. Plain White Dragons, which the model often misses, are found by the app itself: tile-sized patches of flat, blank ivory, each boxed to its own shape so one lying sideways still reads as sideways. Only the hand counts: the longest straight line of tiles, plus melds set beside it or stacked above or below it (a line in a heap that would grow past 18 tiles is passed over for the next one). Discards and the walls elsewhere in the photo are left out and shown dashed. Declared melds are found automatically: a group of 3 or 4 tiles with a tile turned sideways becomes an exposed chow (chi), pung (pong) or kong, three identical tiles in a row of their own, above or below the hand, become an exposed pung even when the turned tile isn't seen (concealed tiles stay in the hand's row), a separate set of four identical upright tiles becomes a concealed kong, and so does a pair between two face-down tiles (a concealed kong laid with its ends face down: the model reads a tile back as a White Dragon, so plain boxes whose middle is strongly coloured, like a yellow or green back, are taken as backs, not White Dragons). Backs the model misses altogether the app looks for itself: beside two identical tiles side by side, a patch of one colour each side the size and shape of those tiles. The colour is read from the photo, so any set's backs count (yellow, green, blue, red, black), and the size from the tiles beside it, so small and large tiles, near or far, do too; both backs must be there and of one colour. If the backs still aren't seen (say, backs the colour of the table), a lone pair with a tile's space each side counts as such a kong when the hand is two tiles short without it. You fix anything it got wrong (each found meld has Undo) and mark the winning tile: a tile laid a little apart from the hand is marked for you, and when a discard win was photographed without the discard, the app lists the tiles that complete the hand, with their points, to tap the one they won on. The app then scores the hand with the Zung Jung v3.3 patterns and applies the payments. Tiles can also be entered by hand. Or skip the tiles and **pick the patterns** from the Zung Jung list: the picker drops patterns that can't go together, greys out bonuses that don't fit a self-draw or a discard, counts Value Honor sets with −/+, and applies the 320 limit. The scores tally as usual; the display's win screen then shows the patterns and points without the hand.
5. **Saving, sharing and the big-screen display:** there is no sign-in. Every game is saved on the phone, and, when the site has a score server, also on a small API on Azure (stored in Azure Cosmos DB) for 60 days after its last change, under a random **keeper key** the phone makes for itself; type the key into another phone to see the same games there. **Past games** lists them. At the end of a game the phone offers the photos taken of each winning hand, grouped by winner, to share through the phone's share menu (WhatsApp, Photos, Files) or download as a ZIP with a folder per winner, and a button to take the game out of the cloud. Each saved game gets a table code. Enter it at `/display` on a computer to show the table full screen: a clock (or the time left) in the corner, the seats and the last hand, with everything else in a **Table info** menu. When a hand is won, the display shows an arcade-style win screen for 20 seconds (preview: `/display?demo=win`). Guests enter the same code at `/watch` to follow the table on their phones; on a computer or TV (a screen at least 1100×600) that page switches to the big-screen layout, and the home page offers both ("on your phone" / "on a TV or monitor"). Only the key that saved a game can change it; the display and guests only look. The API limits requests and new games per address and in all, so scripts can't flood it, and the code is protected against guessing. After a reload, the phone can carry on a saved game. Setup: [docs/BIG-SCREEN-SETUP.md](docs/BIG-SCREEN-SETUP.md).
6. **Language:** English, 中文 (Traditional Chinese), both at once (中文 + English) or 日本語 (Japanese, with the usual riichi terms: ツモ, ロン, 親, 副露), picked at the top of the home page or on the display. The first visit follows the browser's language; the choice is remembered on each device. Pattern names are the official Chinese names of Zung Jung v3.3 ([zj-mahjong.info](http://www.zj-mahjong.info/zj33_patterns_eng.html)), in Japanese too, since Zung Jung has no Japanese names. Text is written in English in the code, with its Chinese and Japanese beside it or in `Services/Translations.cs`. The round label only shows progress: Zung Jung has no prevailing-wind pattern, so it doesn't change the score.

Hand photos never leave the phone unless you share them; they are deleted after 60 days. An added kong (the fourth tile laid on top of the pung's sideways tile) is recognised, from either side of the table. Lay melds out in the same row as the hand or just above it, with a small gap between groups, and the winning tile a little apart.

## Project layout

- `src/MahjongSessionKeeper.App`: Blazor WebAssembly app (UI)
- `src/MahjongSessionKeeper.Api`: ASP.NET Core API on Azure App Service: games saved in Cosmos DB under keeper keys (hash only, 60-day expiry), rate limits, read-only table codes for the display and guests
- `infra/main.bicep`, `infra/cosmos.bicep`: the Azure resources for the API and its database
- `src/MahjongSessionKeeper.Domain`: rules, settings, payouts, session state and the Zung Jung hand scorer, in plain C#
- `src/MahjongSessionKeeper.App/wwwroot/js/detector.js`: tile detection with onnxruntime-web
- `src/MahjongSessionKeeper.App/wwwroot/models`: the exported tile-detection model and its licence
- `tools/model-export`: script that exports the model to ONNX
- `tests/MahjongSessionKeeper.Domain.Tests`: xUnit tests for the domain
- `tests/MahjongSessionKeeper.Api.Tests`: API integration tests (keeper keys, ownership, limits, expiry, table codes, storage; the Cosmos DB ones run when `COSMOS_TEST_CONNECTION_STRING` is set)

## Run locally

Requires the .NET 10 SDK and Node.js.

```sh
npm ci --prefix src/MahjongSessionKeeper.App   # copies onnxruntime-web and the Japanese font into wwwroot/lib
dotnet run --project src/MahjongSessionKeeper.App
```

Run the tests with `dotnet test`. Browsers allow camera access only on `https://` or `localhost`.

## Deployment (GitHub Pages)

`.github/workflows/deploy-pages.yml` runs the tests and builds the app on every push and pull request. Pushes to `main` are also deployed to `https://<owner>.github.io/<repo>/`. The workflow sets the app's `<base href>` to the repo path, adds `404.html` so in-app links survive a page reload, and adds `.nojekyll` so GitHub serves the `_framework` folder.

One-time setup: **Settings → Pages → Build and deployment → Source: GitHub Actions**.

## Credits

- Tile detection model: [Mahjong-YOLO](https://github.com/nikmomo/Mahjong-YOLO) by Shin Zhang, MIT licence (see `wwwroot/models/LICENSE-Mahjong-YOLO.txt`).
- Tile artwork: [riichi-mahjong-tiles](https://github.com/FluffyStuff/riichi-mahjong-tiles) by FluffyStuff, public domain (CC0); the White Dragon frame is drawn for this app (see `wwwroot/tiles/LICENSE.txt`).
- [ONNX Runtime Web](https://www.npmjs.com/package/onnxruntime-web), MIT licence.
- Japanese text: [Noto Sans JP](https://fonts.google.com/noto/specimen/Noto+Sans+JP) through [Fontsource](https://fontsource.org/fonts/noto-sans-jp), SIL Open Font License 1.1; served with the app, in slices that load only when Japanese is shown.
- Zung Jung rules by Alan Kwan: [zj-mahjong.info](http://www.zj-mahjong.info/). Its text is licensed CC BY-NC-SA 3.0 HK, so none of it is copied here: the pattern reference on the guest page describes each pattern in the app's own words, with sample hands checked against the scorer.
