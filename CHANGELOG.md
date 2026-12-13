# Changelog

Each release's section is its release notes on GitHub and on the website: tools/Release.ps1 reads
the section headed with the version it releases. Newest first.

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
