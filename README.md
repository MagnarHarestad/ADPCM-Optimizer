# ADPCM Optimizer

A WinForms utility for preparing audio and testing `adpcm-xq.exe` settings.

## What it does

- Convert a source WAV into a 16-bit PCM staging file.
- Run `adpcm-xq.exe` with your chosen block size, noise shaping and lookahead.
- Optimize by trying multiple combinations of:
  - lookahead
  - noise shaping on/off
  - lowpass cutoff
  - true peak ceiling
- Decode the produced ADPCM WAV back to PCM for analysis.
- Compare original and decoded audio with SNR, PSNR, RMSE and peak error.
- Preview original, decoded and A/B alternation from the UI.
- Stop preview or A/B playback at any time.
- Use Amiga PAL period templates for 177, 161 and 124.
- Show encoding progress as a percentage in the green progress bar.
- Write the HTML report only after Optimize & Convert.

## Notes

- The project targets `net9.0-windows` and is intended for Visual Studio on Windows.
- `adpcm-xq.exe` is expected to be next to the built app or selected manually in the UI.
- The app works with WAV input. `adpcm-xq` itself expects WAV input and output.

## Build

Open `AdpcmOptimizer.sln` in Visual Studio and build the solution.
