# Changelog

Each release's section is its release notes on GitHub and on the website: tools/Release.ps1 reads
the section headed with the version it releases. Newest first.

## v2.2 - 2026-12-29

**A faster encoder**, again with exactly the same results: every file and score comes out bit for bit
as in 2.1.

- **Noise shaping on**: **Convert** at lookahead 8 about 1.8x faster (a 100-second song: 8.6 s ->
  4.9 s), and **Optimize & Convert** at lookahead 7-9 about 1.9x (20 s -> 11 s). Noise-shaped blocks
  are now encoded on all CPU cores.
- **High lookahead**: the search now skips paths that cannot win. How much that gives depends on the
  music: a 49-second song at lookahead 10 without noise shaping went from 16 s to 3.9 s, while
  lookahead 8 without noise shaping is about as fast as before.

## v2.1 - 2026-12-15

**Much faster**, with exactly the same results: every file, score and report comes out bit for bit
as in 2.0.

- **Optimize & Convert** about 4x faster (a 3-minute song at typical settings: 46 s -> 11 s), and
  **Convert** with lookahead 8 and noise shaping 3.5x (71 s -> 20 s).
- **Export Resampled WAV** about 7x faster, **Analyze Existing Files** about 7x.
- The resampler, lowpass filter and true-peak meter now use all CPU cores; the true-peak meter also
  does its work in a single pass.
- With noise shaping on, the two stereo channels are encoded at the same time, so stereo takes about
  as long as mono. The encoder itself is 1.5x faster on one core.
- The original file is measured while it is being resampled, and whole-file scoring reuses audio it
  has already prepared.
- ADPCM Optimizer is now licensed under the GNU GPL, version 2 or later.
## v2.0 - 2026-12-13

ADPCM Optimizer for **Windows, macOS and Linux**: the app is rebuilt on .NET 10 and Avalonia, with a
new look shared with MagSID-Ultra and the D-50 plug-in.

- **New interface** - a charcoal window with bevelled panels and blue section headings, a blue LCD
  that shows the target format (rate, channels, Amiga template, block size, lookahead, noise
  shaping) and what the app is doing, LED switches for on/off settings, segment buttons for
  either/or choices, and one glowing accent for what is lit. The settings sit in sections on the
  left; the log - or the live A/B spectrum - on the right.
- **macOS and Linux** - the same app on every system. Preview and A/B playback go through PortAudio
  (Core Audio on a Mac, ALSA on Linux, MME/WASAPI on Windows).
- **Updates** - the first start asks whether to check for a newer version at each start; when one is
  out, the app offers the website to download it. Menu > Check for Updates Now asks at any time.
- **Website** - https://magnarharestad.github.io/ADPCM-Optimizer/ with the downloads for every
  system and every release's notes.
- **Export Resampled WAV** - any WAV to plain 16-bit PCM WAV at a new sample rate, through the same
  resampling, lowpass, DC-offset, LUFS / True Peak, silence padding and dither chain, each stage
  switchable.
- **A/B Compare with an ADPCM input** - two ADPCM files can be compared against each other.
- **Silence padding** before the song starts, kept in step during A/B Compare.
- Previews now play straight from memory, and say when they have played to the end.
- Fixed: choosing an Amiga template could fall back to "Custom" when the window opened.
- Settings and Report History carry over from 1.x unchanged.
