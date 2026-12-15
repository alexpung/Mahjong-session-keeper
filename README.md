# Mahjong-session-keeper

A mobile web app for keeping score in mahjong sessions. It's built with Blazor WebAssembly (C#) and hosted on GitHub Pages. See [docs/PLAN.md](docs/PLAN.md) for the full plan.

**Current state:** the app only shows the device camera (rear camera on phones).

## Run locally

Requires the .NET 10 SDK.

```sh
dotnet run --project src/MahjongSessionKeeper.App
```

Browsers allow camera access only on `https://` or `localhost`.

## Deployment (GitHub Pages)

`.github/workflows/deploy-pages.yml` builds the app on every push and pull request. Pushes to `main` are also deployed to `https://<owner>.github.io/<repo>/`. The workflow sets the app's `<base href>` to the repo path, adds `404.html` so in-app links survive a page reload, and adds `.nojekyll` so GitHub serves the `_framework` folder.

One-time setup: **Settings → Pages → Build and deployment → Source: GitHub Actions**.
