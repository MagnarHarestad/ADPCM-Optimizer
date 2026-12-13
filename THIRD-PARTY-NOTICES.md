# Third-party notices

ADPCM Optimizer itself is free software under the GNU General Public License, version 2 or later -
see [LICENSE](LICENSE). It contains or is derived from the following third-party software, each under
its own license, all compatible with that.

## adpcm-xq

`src/AdpcmOptimizer.Core/AdpcmXqCodec.cs` is a C# port of the 4-bit IMA-ADPCM encoder and decoder
core of adpcm-xq by David Bryant (https://github.com/dbry/adpcm-xq) - `adpcm-lib.c` and
`adpcm-dns.c`. It was changed in porting: only the 4-bit, mono-or-stereo path is ported, blocks are
encoded in parallel where the result is byte-identical, and it runs in memory instead of as a
separate program.

```
Copyright (c) David Bryant
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

    * Redistributions of source code must retain the above copyright notice,
      this list of conditions and the following disclaimer.
    * Redistributions in binary form must reproduce the above copyright notice,
      this list of conditions and the following disclaimer in the
      documentation and/or other materials provided with the distribution.
    * Neither the name of Conifer Software nor the names of its contributors
      may be used to endorse or promote products derived from this software
      without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
ARE DISCLAIMED. IN NO EVENT SHALL THE REGENTS OR CONTRIBUTORS BE LIABLE FOR
ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND
ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## Libraries included in the program

Each package below is included in the ADPCM Optimizer executable.

| Component | Version | Used for | License |
|---|---|---|---|
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) (Avalonia, Desktop, Themes.Fluent, Fonts.Inter, Skia) | 11.3.20 | Windows, controls and drawing | MIT |
| [SkiaSharp](https://github.com/mono/SkiaSharp) and HarfBuzzSharp | 2.88.9 / 8.3.1.1 | Rendering and text shaping, for Avalonia | MIT |
| [Inter](https://github.com/rsms/inter) typeface | (with Avalonia.Fonts.Inter) | The fallback UI font where Segoe UI is missing | SIL Open Font License 1.1 |
| [NAudio.Core](https://github.com/naudio/NAudio) | 2.2.1 | Sample providers and the preview resampler | MIT |
| [PortAudioSharp2](https://github.com/csukuangfj/PortAudioSharp2) | 1.0.6 | C# binding to PortAudio | MIT |
| [PortAudio](https://www.portaudio.com) native libraries (org.k2fsa.portaudio.runtime) | 1.0.6 | Sound output on Windows, macOS and Linux | PortAudio license (MIT-style); packages Apache-2.0 |
| .NET runtime | 10 | The runtime the self-contained packages carry | MIT |

The MIT license, as it applies to each MIT component above (with that component's own copyright
line - e.g. "Copyright (c) AvaloniaUI OÜ", "Copyright 2020 Mark Heath", "Copyright (c) 2015-2016
Xamarin, Inc., Copyright (c) 2017-2018 Microsoft Corporation"):

```
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute,
sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or
substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES
OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

PortAudio:

```
PortAudio Portable Real-Time Audio Library
Copyright (c) 1999-2011 Ross Bencina and Phil Burk

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute,
sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or
substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES
OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

The Apache License 2.0 of the PortAudio runtime packages: https://www.apache.org/licenses/LICENSE-2.0.
The SIL Open Font License 1.1 of Inter: https://openfontlicense.org.
