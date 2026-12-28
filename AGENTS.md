# AGENTS.md - ADPCM Optimizer

Repo: `%USERPROFILE%\GitHub\ADPCM-Optimizer` (public, `MagnarHarestad/ADPCM-Optimizer`, branch
`main`). C# / .NET 10, Avalonia 11.3 app for Windows, macOS and Linux that converts audio to Amiga
IMA ADPCM. Owner: Magnar Harestad.

## Layout

- `src/AdpcmOptimizer.Core` - engine, no UI (namespace `AdpcmOptimizer`): `AdpcmXqCodec` (adpcm-xq
  port), `AudioProcessing` (resampler, filters, LUFS/true peak, dither, WAV), `OptimizerEngine`,
  `Models`, `SettingsStore`/`ReportHistoryStore` (JSON in the user's AppData `AdpcmOptimizer`
  folder - never rename it, users' settings and history live there), `AppJson` (the JSON
  compatibility policy: only add fields, each with a historically correct default).
- `src/AdpcmOptimizer.App` - the app (`ADPCM-Optimizer`, namespace `AdpcmOptimizer.App`), built in
  code, no XAML: `AppTheme` (palette and styles - MagSID-Ultra's look: charcoal backdrop, accent
  `#2EA8FF`, bevelled panels, LED `.switch` toggles, `.segment` choices, `.accent`/`.active`
  buttons), `Ui` (section/row builders - use them for new UI), `Icons` (geometry glyphs),
  `MainWindow.cs/.Layout.cs/.Actions.cs`, `Windows/*`, `Views/*` (spectrum, chart),
  `Playback/*` (PortAudio output, A/B provider), `UpdateCheck` (GitHub releases/latest),
  `HelpContent` (Help/FAQ text - keep it current when a feature changes).
- `tests/AdpcmOptimizer.Tests` - xUnit; windows run on Avalonia's headless platform. Never drive real
  windows from tests. `Screenshots.cs` renders `docs/screenshots` when `ADPCM_SCREENSHOTS` is set.
- `docs/` - the website (GitHub Pages from `main` /docs). It reads version, downloads and every
  release's notes from the GitHub API at load time.

## Rules

- License: GNU GPL, version 2 or later (`LICENSE`, the same as MagPlaySID). A new dependency must be
  GPL-compatible (MIT, BSD, Apache-2.0, LGPL...) and get an entry in `THIRD-PARTY-NOTICES.md`;
  packages ship `LICENSE` and the notices beside the program.
- Build `dotnet build AdpcmOptimizer.sln`; test `dotnet test AdpcmOptimizer.sln` before every commit.
- Verify UI changes by rendering them (headless screenshot), not only by building.
- Stage explicit paths, never `git add -A`; check `git status` first.
- Version: `<Version>` in `src/AdpcmOptimizer.App/AdpcmOptimizer.App.csproj` only.
- Latest build to try: `.\tools\Publish-Latest.ps1` -> `Publish-latest\ADPCM-Optimizer.exe`
  (git-ignored). It refuses while the app runs from there; never kill the app - ask to close it.
- Release (only when Magnar asks): bump `<Version>`, add a `## vX.Y - date` section to
  `CHANGELOG.md`, commit and push, then `.\tools\Release.ps1` (`-DryRun` first to check). It
  builds Windows and Linux locally (both at once, at low priority, each with a build folder kept in
  `out/build/`), tags, publishes the release, and dispatches
  `.github/workflows/macos-release.yml` for the Mac packages (the only CI job; dispatch-only).
- Regenerate the website screenshots after visible UI changes:
  `$env:ADPCM_SCREENSHOTS = "docs/screenshots"; dotnet test --filter Screenshots`.

## Paths and VICE

- **Paths differ per computer**: the repositories are in `%USERPROFILE%\GitHub\` on every computer
  (`$env:USERPROFILE` in PowerShell). Write repo-relative or `%USERPROFILE%` paths, never a user folder.
- **VICE**: when a C64 program must be run, use Magnar's latest one, 3.11:
  `%USERPROFILE%\iCloudDrive\_C64 Programming\GTK3VICE-3.11-win64` (the C64 is `bin\x64sc.exe`).
