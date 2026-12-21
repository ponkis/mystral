# NOTICE

**Mystral** — Copyright (c) 2026 ponkis

Mystral's source code is licensed under the **MIT License**. See [`LICENSE`](LICENSE) for the full text.

The MIT grant covers Mystral's own source code. It does **not** extend to third-party or platform-owned assets bundled with, or referenced by, this project — some of which are owned by Microsoft and are included only to reproduce a period-accurate Windows look and feel.

## Microsoft-owned assets (NOT covered by the MIT grant)

Some bundled visual assets are, or appear to be derived from, Microsoft Windows user-interface artwork. Microsoft retains its rights in these images; Mystral grants no license to them. These include:

The Lyrics, More and Download icons in `PlaybackGlyphs.xaml` and the action
icons in `LibraryGlyphs.xaml` are original Mystral vector graphics covered by
the project's MIT license. The Library refresh button uses the same Windows
Media Player PNGs as the playback controls. The playback accent and
text outline shaders and their compiled effects are also covered by that license.

The update and recovery icons in `Resources/Images/` are Microsoft Windows 7
artwork. `UpdateAvailable.ico` uses shell32 resource 16739. `UpdateError.ico`,
`UpdateSuccess.ico` and `UpdateWarning.ico` use imageres resources 105, 106
and 107 respectively. Microsoft retains its
rights in this artwork. Mystral grants no license to it. Check permissions
before redistributing it.

The download and update windows use Microsoft’s Windows Media Player animation strips
45221 and 45217, bundled as `download-status.png` and `download-sync.png`
under `Resources/Images/Playback/`.

- The download windows use Microsoft’s Windows Media Player animation strips 45221 and 45217, bundled as `download-status.png` and `download-sync.png` under `Resources/Images/Playback/`.

- The Windows 7-style busy/loading animation frames (`Resources/Images/Windows 7 Busy_page_*.png`).
- The eight glass swatches under `Resources/Images/Theme/`, converted from bitmap resources to PNG.
- The playback PNG files under `Resources/Images/Playback/`, which come from Microsoft Windows Media Player, including status animation strip 45221 (`download-status.png`).
- Other Windows-style UI icons and imagery under `Resources/` that imitate or reproduce Microsoft Windows visual elements.

The Lyrics, More and Download icons in `PlaybackGlyphs.xaml` are original Mystral vector graphics covered by the project's MIT License.

### ⚠️ Warning to redistributors

If you fork, repackage, or redistribute Mystral (in source **or** executable form), **you are responsible** for ensuring you hold the rights to redistribute any Microsoft-owned or otherwise third-party assets it contains. Check permissions before redistributing. When in doubt, **replace these assets with your own**. Neither the MIT License nor the Mystral authors grant you any right to Microsoft's assets, trademarks, or branding.

## Platform and third-party components

Mystral builds on and redistributes the following components under their own licenses (refer to each project for authoritative terms):

- **.NET** and **Windows Presentation Foundation (WPF)** — © Microsoft, MIT License.
- **Windows SDK / WinRT APIs** (e.g. `Windows.Media.Control`, audio endpoint interop) — used under the terms that apply to the Windows platform SDK.
- **z440.atl.core** (atldotnet) — audio metadata library, MIT License.
- **XamlAnimatedGif** — GIF animation for WPF, Apache License 2.0.

User-installed yt-dlp, FFmpeg and Deno executables are distributed separately under their respective licenses; Mystral does not bundle them.

## Trademarks

Windows, Microsoft, Last.fm, MusicBrainz, LRCLIB, Spotify, and all other product names, logos, and brands are the property of their respective owners and are used for identification purposes only. Their use does not imply endorsement.
