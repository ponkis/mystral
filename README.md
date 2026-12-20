<div align="center">

# Mystral

![Mystral logo](assets/screenshots/logo.png)

A Windows desktop music companion.

[![Windows 10 1809+](https://img.shields.io/badge/Windows-10%201809%2B-0078D4?logo=windows&logoColor=white)](https://www.microsoft.com/windows)
[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![CI](https://github.com/ponkis/mystral/actions/workflows/ci.yml/badge.svg)](https://github.com/ponkis/mystral/actions/workflows/ci.yml)
[![Source License: MIT](https://img.shields.io/badge/source%20license-MIT-blue.svg)](LICENSE)

</div> 

It follows the active Windows media session and provides playback controls,
lyrics, MusicBrainz information, Last.fm integration, themed artwork, and tools
for creating a retagged copy of an audio file with CD and jewel-case artwork.

![Main player](assets/screenshots/1.png?v=2)
![Burn editor](assets/screenshots/2.png?v=2)
![Lyrics](assets/screenshots/3.png?v=2)
![Fullscreen view](assets/screenshots/4.png?v=2)

## Features

- Mirrors the active Windows media session: title, artist, artwork, progress,
  duration, playback state, and supported transport controls.
- Controls play/pause, next, previous, seeking, system output volume, and mute.
- Displays synchronized or plain lyrics in regular, attached information, and
  fullscreen views. Seekable synchronized lines can be clicked to jump.
- Shows attached Track, Artist, and Album information from MusicBrainz without
  opening another window.
- Supports Last.fm track links and optional scrobbling.
- Follows album artwork colors automatically or uses a custom player theme.
- Supports animated Apple Music artwork when it is available.
- Creates a separate retagged audio copy with editable metadata, lyrics, cover
  art, disc art, and composited jewel-case artwork.
- Provides track-change notifications, update checks, playback history, and a
  tray menu with close-to-tray, always-on-top, and start-with-Windows options.
- Can optionally link to the hosted Mystral social-sharing service.

## Requirements

For released builds:

- Windows 10 version 1809 (build 17763) or newer.
- No separate .NET runtime installation is required by the self-contained
  release packages.

For contributors:

- .NET SDK 8.0 or newer.
- Inno Setup 6 only when building the Windows installer.
- A Last.fm API account only when testing Last.fm integration.

## Install

Download the installer or portable archive from the project’s
[GitHub Releases](https://github.com/ponkis/mystral/releases) page. Release builds use production settings
and keep their data separate from local development builds.

## Build from source

From the repository root:

~~~powershell
dotnet restore .\Mystral.csproj
dotnet build .\Mystral.csproj
dotnet run --project .\Mystral.csproj
~~~

Visual Studio and Rider can also open Mystral.csproj directly.

## Configuration

Open **Settings** from the player or tray menu.

   The options at the top of **Settings → Scrobbling** apply to all enabled
   services and local playback history.

   - **Clean up album name** removes trailing labels such as `- Single` and
     `- EP` by default. Turn it off to keep those labels.
   - **Only scrobble the first artist** is off by default. Turn it on to
     keep just the first credit on collaborations. Separators such as commas
     and spaced ampersands can also split a band's name.
   - **Use song duration from Apple Music** is on by default. Mystral looks
     up the song in Apple's catalog using iTunes Search. If disabled or no
     match is available, it uses Last.fm's duration, then the player's.
   - **Maximum scrobble wait** defaults to 240 seconds. Enter a positive
     whole number of seconds. A play counts after half the song or this much
     listening time, whichever comes first. Pauses and skipped time don't
     count. Tracks shorter than 30 seconds are still excluded.

6. Optionally, broadcast what you're listening to on Discord under `Discord`:
   enable `Enable Discord Rich Presence` and paste the Application ID of an app
   you created in the Discord Developer Portal. Mystral checks that the
   Application ID is valid and reachable on startup and periodically in the
   background; if the ID is invalid or Discord is unreachable, Rich Presence
   pauses automatically and warns once until the next check recovers (or
   settings are updated). Whatever name you give that
   Discord app is what Discord displays as `Listening to <App Name>` on your
   activity card, while `Member list status` chooses whether server member lists
   show the **Artist** (default), **Song title**, or **App name**. Presence
   includes online cover art (MusicBrainz / Cover Art Archive with
   iTunes fallback, always resolved online even if `Prefer online cover art` is
   off), track title, artist, album, and a live progress bar (or elapsed timer
   when duration is unknown), and clears automatically while paused. Turn
   on `Treat composer as artist for classical music` to display the MusicBrainz
   composer instead of the performer on Discord for classical pieces.

### Last.fm

Last.fm is optional. An API key and username enable track links and the profile
shortcut. Scrobbling additionally requires the API secret and account password.
Credentials are validated before scrobbling is enabled.

### Appearance

The player can derive its tint from the active artwork or use a custom color.
Automatic mode restores cover-derived backgrounds; a fixed color hides those
backgrounds while keeping foreground artwork visible.

### Lyrics

Mystral supports synchronized and plain lyrics. During automatic following,
completed synchronized lines leave the regular lyrics viewport; scrolling
restores them for browsing. Active synchronized lines use the same disc-style
highlight in regular, attached information, and fullscreen lyrics.

For Apple Music on Windows, Mystral accounts for media sessions that combine the
artist and album fields or omit the primary artist value.

Under `Appearance`, choose an automatic artwork-based theme or a custom color. The `Transparency` slider adjusts the glass background across the player, lyrics, Music Information, artist photo preview, and burn editor; fullscreen and track notifications keep their default appearance. The experimental `Side window controls` option places the window controls in vertical rails beside the player.

Under **Settings → Behavior → Language**, choose English, Spanish, French, Brazilian Portuguese or Simplified Chinese. Save and restart Mystral to apply the choice. Use **Open translations folder** to create personal UTF-8 language files or override bundled translations; omitted strings fall back to the bundled language or English. Song metadata and lyrics remain in their original language.

### Music information

Open **More** while a track is playing and choose **Track information**,
**Artist information**, or **Album information**. The player unfolds into an
attached information surface while playback controls remain available.

The views contain matched recording, artist, release, and track-list details from MusicBrainz. Artist photographs are shown only when MusicBrainz links to a supported Wikimedia Commons image. If lyrics are opened from this surface, they slide out in an attached drawer without replacing the selected information tab.

MusicBrainz lookups do not require an account or API key.

MusicBrainz lookups do not require an account or API key.

### Animated artwork

When supported Apple Music artwork is available, Mystral caches and loops it in
the player’s artwork views. Albums without an animation continue using their
regular cover. Animated artwork is resolved through artwork.m8tec.top.

## Burn editor

Regular lyrics appear in a narrower glass drawer behind the player, keeping the cover, track details, and timeline in place. Synchronized lyrics can be clicked to seek when the active media session supports seeking; plain lyrics are read-only. Mystral supports word-timed and multi-singer lyrics, background vocals, and paused-lyrics dimming. A default lyric offset can be configured under `Behavior`, with optional per-track offsets.

The burn editor always writes a separate same-format copy; it never modifies the selected source file. It can edit:

- title, artist, album, date, track, genre, and related metadata;
- cover and disc artwork;
- plain lyrics;
- synchronized LRC lyrics.

**Fetch song data** uses MusicBrainz and the Cover Art Archive for metadata and artwork, and LRCLIB for lyric text. Results remain editable before saving.

## Settings and credentials

Settings are stored per environment:

~~~text
Development: %LOCALAPPDATA%\Mystral Development\settings.json
Production:  %LOCALAPPDATA%\Mystral\settings.json
~~~

Select **Open translations folder** beside the language picker. This creates
a personal folder and an `en.json.example` reference with all the English
messages. Changes here survive app updates. For example, save this UTF-8
file as `es.json` to change just two Spanish labels.

```json
{
  "Name": "Español",
  "Strings": {
    "Settings": "Configuración",
    "Save": "Guardar cambios"
  }
}
```

Use the same filename as a bundled language to override its strings.

| Language | File |
| --- | --- |
| English | [en.json](Languages/en.json) |
| Español | [es.json](Languages/es.json) |
| Français | [fr.json](Languages/fr.json) |
| Português (Brasil) | [pt-BR.json](Languages/pt-BR.json) |
| 简体中文 | [zh-Hans.json](Languages/zh-Hans.json) |

For a new language, copy `en.json.example` to a new filename such as `it.json` and set
`Name` to the native name shown in the picker. Keep the keys on the left
and translate the values on the right. Keep placeholders such as `{0}` and
`{1:N0}` intact, in any order. Omitted, blank or incorrectly formatted
entries fall back to the bundled translation or English. Restart to reload
the files and discover new languages. No build is required.

To contribute a full translation, copy [Languages/en.json](Languages/en.json)
inside the project’s `Languages` directory and translate every entry.
The build includes new JSON files automatically. The interface setting
leaves song metadata, lyrics and provider content in their original language.

## Music Information

While a track is playing, open `More` and choose `Track information`, `Artist
information`, or `Album information`. The player unfolds into an attached Aero
information surface. The cover moves into the large artwork tile as the sheet,
window controls and timeline slide into place together. When you close the
sheet, the cover returns to the player. The existing playback pill stays in its
upper-right position, while the playback timeline moves into
the open space directly beneath the details without a surrounding panel,
divider, or a large empty footer. Equal 12-DIP spacing separates the timeline
from both the information box and the rounded lower edge. With `Tint playback
controls` enabled, Automatic follows the selected page's artwork, including
an available artist portrait. A custom theme keeps the playback controls in
the chosen color as you switch pages. While information remains open,
the Lyrics control slides a narrow glass pane out from beneath its right side without
changing the selected Track, Artist, or Album page. Its left edge stays tucked
beneath the information sheet, so the pane meets it cleanly while retaining its
own cover-tinted glass. The attached pane follows
synchronized lines, supports scrolling and seekable line clicks, and retracts
under the sheet with the reverse slide. Its lines begin at the same compact top
inset as regular lyrics, share their active-line glow, and the
last line moves up so its song details remain visible below it. The window
controls remain visible and move into a squared-bottom tab whose bottom edge sits on the top border rather than
overlapping the sheet. The tab samples the sheet's rendered, cover-derived glass
material and reuses its border instead of drawing a separate solid tint, and its button
highlights remain joined to the strip with rounding only at the two outer top
corners. The more transparent glass sheet places the Track,
Artist, and Album tabs along the content's left edge below the lifted artwork,
with the selected tab opening into the otherwise outlined content area. Track identity and matched
details use a larger, aligned presentation organized into clear sections. The Track view shows matched metadata, an About description, recording and songwriting credits, other releases the track appears on, genre/tag chips, identifiers, and external links; multi-artist recordings
also let you choose which credited artist to view. The Artist page promotes the
artist name and first available alias into the header and organizes artist profile details, biography, a photo gallery, band members / associated groups, a Top songs list (the artist's 10 most popular tracks), a sortable Albums cover-art gallery (10 albums with cover, title, and year, switchable between Most popular, Most recent, and Oldest), genre/tag chips, and external links. The Album page promotes
the album name into the header and the current track into its subtitle, presenting release details (labels, formats, packaging, country), an About summary, genre/tag chips, a compact multi-disc track list, and external links. Key metadata fields (such as title, artist credits, album, labels, members, top songs, albums, and album tracks) and recognized entity mentions inside descriptions (such as an album or artist name) open their corresponding MusicBrainz, Wikipedia, or reference page in your browser. In an album track list,
only the currently playing recording receives the vertically stretched
`cd_thing.png` highlight, framed by original-height copies of the same fade at
its top and bottom; the remaining rows stay plain.

The core details, biographies, and artist photos come from MusicBrainz, Wikidata, Wikimedia Commons, and Wikipedia, and do not require an account or API key. When Last.fm is configured in Settings, Mystral also enriches the Track, Artist, and Album views with Last.fm listener counts, play counts, your own plays, similar artists, and wiki fallbacks.
The Album view keeps the cover already supplied by the active player instead of
downloading a nearly identical replacement. Searches consider both an artist's
current name and the name credited on the recording, and tolerate common
featured-credit, punctuation, accent, and store-edition differences while still
requiring a confident match. Temporary lookup failures can be retried
immediately and are tried again automatically after a short pause while the
information surface remains open. When an artist
has Wikimedia Commons photos (from MusicBrainz image relations, Wikidata, or a linked Commons category), Mystral shows the primary portrait without overlaying a caption and lists additional photos in the Artist tab's Photos gallery. Clicking the artist portrait or any gallery thumbnail opens a larger Aero glass photo preview window with keyboard/arrow navigation, a thumbnail strip, higher-resolution sharpening, and attribution/Wikimedia Commons links. While the next artist's photo loads, the previous artist picture stays,
grayed and dimmed under a busy wheel, then fades to the new photo; the next song
by the same artist keeps its photo as it is. An artist without a photo keeps a
simple initials tile with the artist name.

## Audio downloads

Open `Settings → Downloads` to opt in. Both search and saving start off.
Background search sends the current artist and title to YouTube. Enable it
only if you have permission for automated access under
[YouTube’s terms](https://www.youtube.com/static?template=terms).
Search works without a downloader. Network restrictions or changes to
YouTube’s search page can prevent results.

When there’s a strong match, a down arrow appears beside More on the
playback pill. The window shows three videos at a time. Scroll through up to
five results by default, or set **YouTube results** from 1 to 15. Hover over a
truncated title, channel or path to read it. The list stays on the track you
opened. Live performances, covers, remixes, slowed or sped-up versions and
lyric videos rank lower unless the title calls for them.

The first time you open the results, Mystral opens its Windows HTML Help
guide. Press **F1** in the results window, progress window or Downloads
settings to reopen it. You can also click **Download guide** in Settings.

The Downloads page groups YouTube lookup and result count at the top, followed
by the save folder, format and download options. Scroll down to **Tools** to
set up saving. Review **Terms and risks**, check the acceptance box and choose
**Accept** if you agree. The tool paths scroll into view. Select your own trusted
[yt-dlp.exe](https://github.com/yt-dlp/yt-dlp#installation) manually.
Choose **Autodetect** to find **FFmpeg** and **Deno**, or browse for each
executable. You can also paste the full paths into the three tool fields
and the save folder field. All three tools must be set. Check the paths
before saving.
Mystral bundles none of these tools. Clearing acceptance and saving removes
the tool paths. Review the [U.S. Copyright Office’s fair use guidance](https://www.copyright.gov/fair-use/)
and [access control provisions](https://www.copyright.gov/title17/92chap12.html).

Select one result and choose **Download**. Mystral requests the best available
audio-only stream and converts it to **MP3 at 320 kbps** by default. Choose
**WAV** for uncompressed 16-bit PCM with larger files and no further lossy
encoding. Neither format restores detail missing from the source.

**Library** creates an artist folder inside the displayed save folder. By
default this is `Downloads\<artist>` alongside `settings.json`, outside the
asset cache. Uncheck the library option to save directly in one folder.
Existing custom folders keep their previous flat layout. You can override
the name and destination for one file. If that name is taken, Mystral offers
to save a numbered copy. The original is preserved.

Enable automatic fetching or choose **Fetch song data** after saving a
matching recording. Mystral checks the artist and album with MusicBrainz,
can use iTunes artwork for a matching known album, and looks up lyrics
using the player’s provider. It embeds available plain and timed lyrics
in the audio file. Green cycling arrows indicate that Mystral is fetching
song data. A missed lookup leaves the audio playable.

**Turbo mode** starts off. Enable it to save the top match when you click
the pill arrow. An animated icon and one line of bold, outlined text float
beside the player. The space around them stays transparent.
Right-click to cancel. Click a completed message to reveal the file in
Explorer. Turbo skips an existing filename and can reveal that file too.
**Settings → Behavior → Enable notifications** controls alerts when a
download starts and finishes, including sounds for completion, warnings
and errors. **Tint playback controls** also tints the Turbo arrow
and text.

## Burn Editor

Use **Burn** to select one or more files, or **Burn folder…** from More or
the tray to load the audio files directly inside a folder. One track opens the
single-song editor. With 2–999 tracks, the editor opens a CD with a track
list beside the editor. Drag the gap between the panes to resize them.
You can skip unreadable files after reviewing the import warning.

- Click the CD summary above the tracks to **Edit CD** and set the album,
  album artist, year, genre and artwork. Editing a
  shared field applies it to every track. Each song keeps its own artist.
- Select a row to edit that song, its lyrics or its ratings. To edit a single
  song's artwork within a CD, enable **Options → Allow individual track artwork**
  (off by default). In **Artwork**, clear **Use the CD cover and disc artwork**
  to restore the song's original art. Turning the option off preserves existing
  artwork choices, including artwork from mixed albums.
- Mystral trims transparent padding and center-crops front covers to a square
  for the preview and burned copies. Disc artwork keeps its original dimensions.
- Click a heading to sort the view. Drag headings to reorder columns or drag
  their edges to resize them. Right-click a heading to **Choose columns**
  (including album artist, genre, release year and file name) or **Restore columns**
  for the default layout. Column changes last for the current window.
- To change playback order, select a song and choose its new number under
  **Details → Track**. The list returns to playback order.
- Hover over a row's stars to preview a rating. Click to rate the song or click
  the current star again to clear it. The header and **Ratings** tab stay in sync.
- **Burn CD** creates a new album folder under the location you choose. It
  contains numbered copies, a relative `Play.m3u8` playlist, `Mystral.cd.json`
  and, when available, `Folder.png` and `Disc.png`. Existing folders are left
  intact. Reopen the folder with **Burn folder…** to edit another copy.
- In **Ratings**, select one to five stars for a track, artist or album.
  Click the current star to clear it. Native rating support varies by format.
- In **Options**, enable **Retrieve additional information from the Internet**
  to look up identifiable songs when opening or replacing files. It starts
  off. Choose **Only add missing information** (default) or **Overwrite all
  media information**. Only returned values replace existing data. Use
  **Fetch all tracks** to run a search for the current CD.

The burn editor always writes separate copies. It can
edit track details, cover and disc artwork, plain lyrics, and synchronized lyrics
in LRC format; the source audio is never modified. Synchronized lyrics use a
native synchronized tag when the file's tagging format supports one and fall
back to portable timestamped LRC text otherwise.

`Fetch song data` retrieves metadata and artwork through MusicBrainz and the
Cover Art Archive, and retrieves plain or synchronized lyrics through the
configured Burn lyrics provider (LyricsPlus / LRCLIB). Every supplied detail —
title, artist, album, genre, year, track number, and track count, alongside the
audio file's duration and embedded ISRC — narrows the search and release
selection so richer input yields more precise editions, numbering, and artwork.
When a song title is unknown, strong combinations such as artist, album, and
track number (or album and track number) can still identify the recording and
fetch matching lyrics. If a narrow tag, reissue year, or embedded ISRC misses or
contradicts edited fields, the lookup widens automatically. Fetched lyrics
remain editable before the copy is saved. The whole fetch runs under one
connection deadline, so a dropped connection surfaces a timeout message instead
of stalling. The CD artwork tile's right-click menu can also save the
transparent disc guide image for aligning artwork in an editor.

The first time you enter Burn Mode, Mystral opens a native Microsoft HTML Help
welcome guide covering all Burn features and tips. You can reopen it anytime
from the Burn Editor by pressing `F1`.

## Updates

By default, Mystral checks GitHub for updates at startup (including tray startup)
and every six hours. A small animated label near the player shows download
progress. Once the installer is verified, click the ready label or open
**About → Install update** to install it now. With notifications enabled,
Mystral also tells you when the update is ready.

Installed copies apply a ready update on the next normal or tray launch.
Windows may ask for administrator approval. Setup reopens Mystral in the
same launch mode. Closing to the tray keeps Mystral running, so use **Exit**
for a full restart. Portable and development copies require manual confirmation
to run the installer.

Under **Settings → Behavior**, turn off installation on launch to choose when
to install, turn off background downloads to receive availability alerts only,
or turn off scheduled checks altogether. **About → Check for updates** still
works manually and offers progress, Cancel and Retry. The green confirmation
after an upgrade links to the changes between the two releases.

**Enable notifications** also controls service recovery alerts. Turn off
**Notify me when services come back online** to mute just these alerts. By
default, Mystral reports recovery once after a Last.fm, Discord or connected
scrobbling server outage.

## Testing

The headless test runner lives in tests\Mystral.Tests:

~~~powershell
dotnet restore .\tests\Mystral.Tests\Mystral.Tests.csproj
dotnet run --project .\tests\Mystral.Tests\Mystral.Tests.csproj --no-restore
~~~

GitHub Actions builds the app and runs this suite for pushes and pull requests.
Before a release, also follow the Windows-only checks in
[SMOKE_TEST.md](SMOKE_TEST.md).

## Building and releasing

Debug builds use the Development environment; Release builds use Production.
Outputs are isolated under:

~~~text
bin\<Configuration>\<AppEnvironment>
~~~

- language preferences, bundled translations, formatting placeholders, playback tooltips, personal overrides and English fallback
- LRC parsing (including enhanced word timing and background vocals), word-timing handling, and lyric result handling
- Last.fm metadata cleanup, filtering, API requests, signatures, caching, scrobbling paths, and rejected API keys
- Scrobbling preferences, album and artist formatting, listening thresholds, and Apple catalog duration matching and fallback
- sending plays to a linked globe account, and keeping them for later when it can't be reached
- ListenBrainz-compatible scrobbling: server addresses, API requests and answers, multi-server connections, legacy migration, per-server queues/toggles, periodic health checks, isolated offline recovery, avatar caching/refresh, and per-server revocation handling
- LRCLIB exact lookup, Apple Music metadata normalization, fallback search ranking, parsing, and caching
- settings persistence, theme swatches, color mixing, transparency, asset-cache and burn-lyrics defaults, and corrupt JSON fallback
- unified disk asset cache (JSON and binary envelopes, TTL expiry, corrupt-file tolerance, LRU and animated-cover sub-budget pruning, locked-file resilience, selective clearing, and cross-restart caching for album covers, animated covers, artist photos, lyrics, music information, and profile avatars)
- local scrobble history add, remove, clear, corrupt file, and 10,000 item cap
- media-session timestamp projection, stale-position filtering, seek reconciliation, and loop-restart detection
- player transition geometry, resize alignment and reversal, regular lyrics placement, glow and highlights in all three lyric views, playback pill layout, optional control tinting, Lyrics and More icons and hover shapes, and media command availability
- YouTube parsing and ranking, album and artist matching, artwork fallback, permission checks, MP3 and WAV arguments, library folders, duplicate handling, embedded lyrics, result limits, Turbo text contrast and WPF controls
- playback color effects, including highlights, dark and light colors, transparency, and the original blue fallback
- model defaults and artwork tint edge cases
- when a track change's new cover replaces the previous one (stand-in, stale, missing, same-album, and pending online covers)
- matching the playing app to its audio sessions for per-app volume, locking listening to selected media apps (rule normalization, session priority, and live app discovery merging), how paused lyrics dim, per-track lyric offset persistence/parsing/timeline math, taskbar thumbnail playback button states and themed native glyphs, and hover-triggered marquee scrolling for truncated track text
- MusicBrainz recording, recording credits/works, artist relations/discography/image-relation, and multi-disc release mapping, confidence selection, online cover release matching, multi-photo artist gallery filtering and large preview bounds, Wikipedia/Wikidata summary parsing, HTTPS link/description entity linking, optional Last.fm info enrichments, artist/release artwork security bounds, outcomes, and failure handling
- CD folder export and reopening, rating and artwork round trips, pane resizing limits, column sorting and restoration, track ordering, interactive row ratings, artwork permissions and square cover cropping, automatic fetch merge rules, burn metadata validation, multi-field precision lookup (year, genre, track number/total, titleless combinations, and ISRC fallback), independent Burn and Download HTML Help extraction and first-time tracking, lyric-tag round trips, and preservation of the source audio
- update defaults, release validation, staging, interrupted downloads, tamper detection and partial-file cleanup
- service recovery alerts after outages

Before a release, also run the Windows-only checklist in `SMOKE_TEST.md`: WPF window states, tray behavior, media session controls, per-app volume controls, notifications, and installer output.

## Settings Storage

Debug builds store settings in:

```text
%LOCALAPPDATA%\Mystral Development\settings.json
```

Release builds store settings in:

```text
%LOCALAPPDATA%\Mystral\settings.json
```

Personal translations live alongside `settings.json` in `Languages\`.
Remove a personal JSON file and restart to restore the bundled translation.

Downloaded asset caches live alongside settings in `cache\` (`%LOCALAPPDATA%\Mystral Development\cache` in Debug, `%LOCALAPPDATA%\Mystral\cache` in Release).

Last.fm credentials, the globe bearer token and the scrobbling server's token
are never written to `settings.json`. They are stored in the environment-specific `credentials`
directory and encrypted for the current Windows user with DPAPI. Existing
plaintext Last.fm fields are migrated to that protected store the next time
settings are loaded successfully.

## Versioning

The project version is centralized in `Directory.Build.props`:

```xml
<VersionPrefix>4.2.0</VersionPrefix>
```

To bump the app version, edit `VersionPrefix`. Debug builds automatically use a `-dev` suffix. Release builds use the plain version.

## Development And Production

The build environment is selected through MSBuild:

- Debug defaults to `AppEnvironment=Development`.
- Release defaults to `AppEnvironment=Production`.

Build outputs are isolated by both values under
`bin\<Configuration>\<AppEnvironment>` so a Development executable cannot be
silently replaced by a Production-flavored build in the same folder.

Development builds connect to `http://localhost:3000/` and register
`mystral-dev://settings/social`. Set `MYSTRAL_GLOBE_BASE_URL` when the local
globe server uses another origin. Production builds always use
`https://chat.ponkis.xyz/` and `mystral://settings/social`.

Avatar downloads are restricted to the globe origin and globe's current
first-party R2 origin, both embedded as exact allowlist entries. If the image
CDN changes, set the GitHub Actions repository variable
`GLOBE_AVATAR_CDN_URL` to the new exact public base URL before creating a
release; the release workflow embeds that override with `GlobeAvatarCdnUrl`.
Development can override it with `MYSTRAL_GLOBE_AVATAR_CDN_URL` when testing a
different CDN.

The development packaging script registers the published executable without
opening a window. A regular Debug build also registers itself when launched,
or it can be registered explicitly without starting the UI. Run this from the
same normal Windows account as the browser (not an elevated/admin shell),
because the handler is stored in that user's `HKCU` registry hive:

```powershell
.\scripts\Register-DevProtocol.cmd
```

```powershell
dotnet build .\Mystral.csproj -c Debug /p:AppEnvironment=Development
dotnet build .\Mystral.csproj -c Release /p:AppEnvironment=Production
```

## Release Builds

Development builds are created locally from the `dev` branch. They use Release optimizations with `AppEnvironment=Development`, so you can test packaged builds without touching production settings.

Build and run a local development build:

Create a packaged development build:
.\scripts\Build-Dev.ps1 -Clean -Run
~~~

Production releases are created by GitHub Actions from v*.*.* tags on main.
The workflow verifies that the tag matches the version in
Directory.Build.props, publishes the self-contained Windows packages, builds
the installer, and generates checksums.

Maintainers can promote a tested dev branch and create the release tag with:

~~~powershell
.\scripts\Promote-DevToMain.ps1 -Release
~~~

## Project layout

~~~text
Configuration/         App metadata and environment selection
Controls/              Reusable WPF controls
Infrastructure/Audio/  Windows audio endpoint interop
Models/                Application records and DTOs
Parsing/               LRC lyric parsing
Services/              Media, lyrics, metadata, artwork, storage, and sharing
Views/                 Player, settings, burn editor, dialogs, and notifications
Resources/             Bundled icons, images, and audio
scripts/               Development build and release helpers
installer/             Inno Setup project
tests/                 Headless test runner
~~~

## Trailer

[![Watch the trailer](assets/screenshots/trailer.png)](https://mystral.ponkis.xyz)

## Contributing

- Report bugs and request features with the
  [issue templates](.github/ISSUE_TEMPLATE).
- Report security issues privately as described in
  [SECURITY.md](SECURITY.md).
- Follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## License

Mystral source code is licensed under the [MIT License](LICENSE).

Self-contained single-file build:

```powershell
dotnet publish .\Mystral.csproj -c Release -r win-x64 --self-contained true -o ".\artifacts\publish\Mystral-$version-win-x64-single" /p:AppEnvironment=Production /p:PublishSingleFile=true /p:IncludeAllContentForSelfExtract=true /p:EnableCompressionInSingleFile=true /p:UseAppHost=true /p:DebugType=None /p:DebugSymbols=false
```

Self-contained folder build:

```powershell
dotnet publish .\Mystral.csproj -c Release -r win-x64 --self-contained true -o ".\artifacts\publish\Mystral-$version-win-x64-folder" /p:AppEnvironment=Production /p:PublishSingleFile=false /p:UseAppHost=true /p:DebugType=None /p:DebugSymbols=false
```

The folder build is what the installer script packages. The updater uses the
versioned x64 setup asset and its GitHub SHA-256 digest. The installer restores
the player or tray automatically only for an update requested by Mystral.

## Installer

Install Inno Setup:

```powershell
winget install JRSoftware.InnoSetup
```

Build the folder publish first, then run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\installer\Build-Installer.ps1
```

The build script resolves the version from MSBuild and uses `C:\Program Files (x86)\Inno Setup 6\ISCC.exe` when `ISCC.exe` is not on `PATH`.

The installer is written to:

```text
artifacts\installer\Mystral-<version>-win-x64-setup.exe
```

## Runtime Assets

The compiled Burn and Download guides ship inside the app. After changing
a guide, run `./scripts/Build-BurnHelp.ps1` for Burn or
`./scripts/Build-BurnHelp.ps1 -Guide Download` for Downloads with Microsoft
HTML Help Workshop installed. Include the rebuilt CHM in the change.

Artwork and media assets live under `Resources`. Build and publish also copy
`Languages/*.json` beside the executable in a `Languages` folder. English
is embedded as a fallback.
The app embeds the playback color and Turbo text outline effects. Normal
builds need no shader compiler. If you change `PlaybackAccent.hlsl` or
`TextOutline.hlsl` in `Resources/Shaders/`, run the Windows SDK `fxc` command
at the top of that file and include its updated `.ps` alongside the source.
See [NOTICE.md](NOTICE.md) for the playback and theme artwork notices.
The license for the color mixer dependency is in
[`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).

Some bundled assets remain under their original owners’ terms and are not covered by the project’s MIT grant. Redistributors should also read
[NOTICE.md](NOTICE.md) and
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
