# Mahjong-session-keeper

A mobile web app for keeping score in mahjong sessions. It's built with Blazor WebAssembly (C#) and hosted on GitHub Pages. See [docs/PLAN.md](docs/PLAN.md) for the full plan.

**Current state:**
- **Front page:** choose a ruleset to start a session. Zung Jung is available; Japanese (Riichi) is listed as coming soon.
- **Zung Jung settings:** discard payout (everyone pays the same, or everyone pays up to a cap, default 25, and the discarder pays the rest), chicken hand value (1 point, 0 points or not allowed), and session length (1–4 wind rounds, or a time limit in minutes).
- **Session page:** shows the chosen settings and opens the camera. Sessions aren't saved yet, so reloading the page loses them.

## Project layout

- `src/MahjongSessionKeeper.App`: Blazor WebAssembly app (UI)
- `src/MahjongSessionKeeper.Domain`: rules, settings and payout logic in plain C#
- `tests/MahjongSessionKeeper.Domain.Tests`: xUnit tests for the domain

## Run locally

Requires the .NET 10 SDK.

```sh
dotnet run --project src/MahjongSessionKeeper.App
```

Run the tests with `dotnet test`. Browsers allow camera access only on `https://` or `localhost`.

## Deployment (GitHub Pages)

`.github/workflows/deploy-pages.yml` runs the tests and builds the app on every push and pull request. Pushes to `main` are also deployed to `https://<owner>.github.io/<repo>/`. The workflow sets the app's `<base href>` to the repo path, adds `404.html` so in-app links survive a page reload, and adds `.nojekyll` so GitHub serves the `_framework` folder.

One-time setup: **Settings → Pages → Build and deployment → Source: GitHub Actions**.
