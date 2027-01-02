# Notice

Apart from the lyric motion described under am-lyrics below, no code, icons, fonts, names or assets were copied from any other music app. Everything else in Disctop was written
from FEATURES-SPEC, DESIGN-SPEC and PARITY-SPEC and from the project's own design.

Only generic interaction patterns were reused as ideas, with nothing fetched or read from other projects:

| Idea | Where it is used |
|---|---|
| Synced lyrics: highlight the current line, keep it centred, tap a line to seek | Lyrics tab (MainWindow.Features.cs) |
| A bottom mini-player and tabs for the library | MainWindow.xaml |
| LRC timestamp format and the OpenSubsonic lyrics API | Core/Lyrics.cs, Subsonic client (public formats) |

NAudio (MIT) and TagLibSharp (LGPL-2.1) are the existing dependencies; Concentus and Concentus.OggFile were added to play Ogg Opus files (see below).

## am-lyrics (lyric motion)

The files in `src/DiscusDesktop.Core/AmLyrics` are a C# port, with changes, of parts of [am-lyrics](https://github.com/binimum/am-lyrics)
1.11.2: the springs for lines and words, the wave and glow of held words, when the list moves on, the edge that runs through the
words, and the dots of instrumental breaks. They are under the Mozilla Public License 2.0 (https://mozilla.org/MPL/2.0/), as the
original is; whoever gets the app may have their source under that licence. The rest of Disctop, the drawing of the lyrics
included, is not. Which lyric sites there are was learned from am-lyrics; the lookups are written anew.

## Concentus (Opus decoder)

Concentus 2.2.3 - Copyright (c) Xiph.Org Foundation, Skype Limited, CSIRO, Microsoft Corp. Licence text, copied from the package:

```
Copyright (c) by various holding parties, including (but not limited to): 
Skype Limited, Xiph.Org Foundation, CSIRO, Microsoft Corporation,
Jean-Marc Valin, Gregory Maxwell, Mark Borgerding, Timothy B. Terriberry,
Logan Stromberg. All rights are reserved by their respective holders.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

* Redistributions of source code must retain the above copyright notice, this
  list of conditions and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.

* Neither the name of Internet Society, IETF or IETF Trust, nor the
   names of specific contributors, may be used to endorse or promote
   products derived from this software without specific prior written
   permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.


This repository and its redistributable packages contain independently compiled
versions of the Opus C reference library, which is maintained by Xiph.org and the
Opus open-source contributors. The source code for these libraries is freely available
at https://gitlab.xiph.org/xiph/opus/-/tags/v1.5.2, and all binaries are being
redistributed to you under the same terms of the general Opus license dictated above.
```

## Concentus.OggFile

Concentus.OggFile 1.0.7 - MIT licence. Copyright (c) Logan Stromberg, Andrew Ward. Licence text: https://licenses.nuget.org/MIT

## Butterchurn (MilkDrop visuals)

[Butterchurn](https://github.com/jberg/butterchurn) 2.6.7 and [butterchurn-presets](https://github.com/jberg/butterchurn-presets) 2.4.7,
MIT licence, Copyright (c) 2013-2018 Jordan Berg. Licence texts: `src/DiscusDesktop.App/Assets/milkdrop`, which ships with the app.

The MIT licence covers the packaging. The presets themselves are the work of many MilkDrop authors (named in each preset's title),
most of whom released them without any stated licence.

## Microsoft Edge WebView2 SDK

1.0.4443.33, Copyright (C) Microsoft Corporation, BSD-style licence: `LICENSE-webview2.txt` in the same folder.
