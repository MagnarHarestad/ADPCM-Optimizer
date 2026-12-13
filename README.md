# ADPCM Optimizer

Prepares, optimizes and converts audio to 4-bit IMA ADPCM for Amiga replay routines (Hedgehog's,
and Mikael Kalms' and BriteLite's before it) - for Windows, macOS and Linux.

**Website and downloads:** https://magnarharestad.github.io/ADPCM-Optimizer/

![ADPCM Optimizer](docs/screenshots/main.png)

## What it does

- Converts a WAV to IMA ADPCM through a mastering-grade chain: Kaiser-windowed sinc resampling to an
  Amiga PAL rate (periods 177, 161, 124) or any rate, lowpass, DC-offset correction, LUFS
  normalization with an oversampled True Peak ceiling, silence padding and TPDF dither.
- **Optimize & Convert** tries lookahead levels, noise shaping on/off and lowpass cutoffs on
  excerpts of the song, scores each candidate (SNR, PSNR), and encodes the best on the whole file.
- Preview the original and the decoded ADPCM, or **A/B Compare** them sample-synced with a live
  spectrum of both and their difference.
- **Report History** of every run with Score/SNR charts; reload any run's settings.
- **Analyze Existing Files** made by other encoders, including headerless raw streams.
- **Export Resampled WAV** for plain 16-bit WAV at any rate.
- The adpcm-xq encoder is built in - nothing else to install.

## Build and run

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet build AdpcmOptimizer.sln
dotnet run --project src/AdpcmOptimizer.App
dotnet test AdpcmOptimizer.sln
```

| Path | What |
|---|---|
| `src/AdpcmOptimizer.Core` | The engine: encoder, DSP chain, optimizer, settings and report stores. No UI. |
| `src/AdpcmOptimizer.App` | The Avalonia app (`ADPCM-Optimizer`): windows, theme, PortAudio playback, update check. |
| `tests/AdpcmOptimizer.Tests` | Engine tests and headless window tests; also renders the website's screenshots. |
| `docs/` | The website (GitHub Pages). |
| `tools/` | `Publish-Latest.ps1` (the latest build to try), `Release.ps1` (a release). |
| `packaging/macos`, `.github/workflows` | The Mac app, built on GitHub's Mac for each release. |

## Latest build and releases

- `.\tools\Publish-Latest.ps1` builds the working tree into `Publish-latest\ADPCM-Optimizer.exe`
  (git-ignored), with `manifest.json` saying which version and commit it is.
- The version lives in `src/AdpcmOptimizer.App/AdpcmOptimizer.App.csproj` (`<Version>`). To release:
  bump it, add its section to [CHANGELOG.md](CHANGELOG.md), commit and push, then run
  `.\tools\Release.ps1`. It tests, packages Windows and Linux on this PC, tags `vX.Y`, publishes the
  GitHub release and starts the workflow that adds the Mac packages. The website and the app's update
  check follow the latest release.

## License

ADPCM Optimizer is free software: you can redistribute it and/or modify it under the terms of the GNU
General Public License as published by the Free Software Foundation, either version 2 of the License,
or (at your option) any later version. It is distributed in the hope that it will be useful, but
WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A
PARTICULAR PURPOSE. See [LICENSE](LICENSE) for the full text.

The third-party software it includes - the adpcm-xq encoder it is ported from (BSD 3-clause), and the
libraries in the program (MIT, Apache 2.0) - is credited in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
