# Working on this repository

## Raise the version with every change to the app

The app shows its version and build date at the bottom. Any change under `src` that ships must also raise `<Version>` in `src/MahjongSessionKeeper.App/MahjongSessionKeeper.App.csproj`, once per pull request or push to `main`:

- **Patch** (1.2.3 to 1.2.4): bug fixes, wording, looks, speed, server-only changes.
- **Minor** (1.2.3 to 1.3.0): something new people can see or do.
- **Major** (1.2.3 to 2.0.0): a big redesign, or a change that breaks saved games or keys. Ask the owner first.

If `main` already took that number, take the next one. The build fills in the date. Changes to docs, tests or tools alone don't need a new version.
