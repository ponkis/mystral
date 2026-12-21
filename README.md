# Mystral

Mystral is a Windows desktop music companion built with WPF. It reads the active Windows media session, shows playback controls, lyrics, MusicBrainz track, artist, and album information, Last.fm links, optional Last.fm / ListenBrainz scrobbling, Discord Rich Presence, customizable player themes, and a tray menu for quick actions.

## Requirements

- Windows 10 1809 or newer.
- .NET SDK 8.0 or newer for development.
- Inno Setup 6 for creating the Windows installer.
- A Last.fm API account for Last.fm links and scrobbling (optional)

## First Setup

1. Restore and build the project:

   ```powershell
   dotnet restore .\Mystral.csproj
   dotnet build .\Mystral.csproj
   ```

2. Run the app from Visual Studio, Rider, or:

   ```powershell
   dotnet run --project .\Mystral.csproj
   ```

3. Open `Settings` from the app menu or tray menu.

4. Turn on and configure Last.fm under the `Last.fm` category:

   - API key and Username — enough for track links and the tray profile link
   - `Scrobble playback to Last.fm`, if wanted
   - API secret and Password — required only when scrobbling is enabled

The app validates Last.fm credentials when settings are saved: the API key and
username alone unlock the viewer features, while enabling scrobbling also
requires the API secret and account password (the tray toggle enforces the same
rule and stays in sync with an open Settings window). Scrobbling uses Last.fm
`auth.getMobileSession`, `track.updateNowPlaying`, and `track.scrobble`.

If Last.fm rejects the API key, Mystral stops using Last.fm and says so in the
tray menu and in the `Last.fm` settings; everything else keeps working. It tries
the key again after settings are saved or the app restarts.

5. Optionally, scrobble to one or more ListenBrainz-compatible servers under
   `Scrobbling`: [ListenBrainz](https://listenbrainz.org) itself, or any server
   that speaks its API (a personal website, Maloja, Koito and others). Type the
   server's address (`listenbrainz.org`, or the address the server's settings
   show) and paste the token it gave you, then `Connect` — and use `Add another
   server` to connect additional servers simultaneously. Mystral checks each
   server's token (`1/validate-token`) on connect, on startup, and periodically
   in the background (refreshing profile details and any updated avatar
   picture). Each connected server has its own `Send what I play` toggle,
   offline queue, and `disconnect` action; if one server goes offline or refuses
   its token, other servers keep scrobbling normally. The system tray menu shows
   a shared `Now Playing` line alongside per-service toggles, offline/error
   warnings, and profile links for Last.fm, globe, and connected ListenBrainz
   servers.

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

Under `Sources`, Mystral follows any active Windows media app by default
(`All apps (default)`), or can be locked to one or more specific apps
(`Only selected apps`). The list combines active media sessions (playing or
paused), active audio-playing apps, and any previously selected apps, and lets
you add a desktop player by choosing its `.exe` file. While locked, other apps
are ignored across playback controls, lyrics, artwork, notifications, per-app
volume, and scrobbling, and a selected app continues to be followed even if
another app starts playing a video or clip.

`Prefer online cover art` (under `Behavior`, on by default) shows the
track's cover from MusicBrainz and the Cover Art Archive (with iTunes Search as
a fallback when Cover Art Archive has no match) instead of the one the media app
provides. The cover is used only when it belongs to the same artist and album,
allowing for edition names such as "(Deluxe)"; when the track only turns up on a
compilation, a remix, or another artist's song with the same name, the media
app's cover stays. Under `Behavior`, enabling `Start Mystral with Windows`
defaults to `Start in tray` (launching silently into the system tray with
`--start-in-tray` without opening the window at Windows login; uncheck `Start in
tray` to open the window on login). Development and production builds have
separate Windows startup entries, so you can enable either one independently.

When the track changes, the player keeps the previous cover, grayed and dimmed
under a busy wheel, until the new cover is ready, then fades to it. This covers
the compact, expanded, lyrics, fullscreen, and information views and their
blurred backgrounds. A cover the media app replaces within a moment (some
browsers briefly send their own icon) or the previous track's thumbnail repeated
under the new title is not shown, and the next track of the same album keeps
its cover without the wheel. A track with no cover shows the regular
no-artwork image.

Under `Behavior`, configure player lyrics and burn-editor lyrics:

- **Player lyrics provider**: `Auto (default)` selects the best match (LyricsPlus / Apple Music first for word-timed and multi-singer lyrics, falling back to LRCLIB), or force `LyricsPlus (Apple Music)` or `LRCLIB`.
- **Default lyric timing offset**: a persistent global offset applied to every song to compensate for consistent player or audio latency, stacking with per-track hover offsets.
- **Burn lyrics provider**:
  - `Auto (MusicBrainz + best lyrics)` *(default)* matches official details on MusicBrainz first, then fetches from LyricsPlus with LRCLIB fallback.
  - `MusicBrainz + LyricsPlus (Apple Music)` and `MusicBrainz + LRCLIB` refine metadata on MusicBrainz first and fetch lyrics from that specific provider.
  - `LyricsPlus (Apple Music)` and `LRCLIB` search directly with the title, artist, album, and duration currently shown in the burn editor.

Neither player nor burn lyrics lookup requires an API key.

Under `Appearance → Theme`, select `Automatic` to follow each track's artwork
or choose one of eight glass swatches. `Default` is a fixed pale blue.
Select `Custom` to mix a color using hue, saturation and brightness. To start
from a preset, select it and choose `Show color mixer`. The color sample and
player update as you drag the sliders. Save to keep changes or
close without saving to restore your previous settings.

A fixed tint hides the player's blurred artwork backgrounds while keeping the
cover itself visible. The burn editor and track notifications still use their
own artwork tint. Selecting `Automatic` restores the player's artwork backgrounds.

Clear `Enable transparency` for solid glass. The disabled slider remembers
its value, even after a restart. With transparency enabled, the slider
(`0%` solid to `100%` most transparent, with `Default` resetting it to `50%`) adjusts the
glass background across the player, lyrics view, Music Information sheet and its
lyrics sidecar, artist photo preview, and burn editor while keeping album art,
text, lyrics, and controls sharp; fullscreen stays opaque and track
notifications keep their default look.
`Appearance` also includes an experimental `Side window controls` option (off by
default) that places `Close` and `Minimize` vertically on the left side of the
media card and `Always on top` and `Fullscreen` vertically on the right in
both compact and regular lyrics views.

Mystral's custom title bars place the available Close and Minimize controls on
the left, keep window-specific actions such as Always on top and Fullscreen on
the right, and center the app icon and name where that identity is shown. In
fullscreen, Close is hidden and the Fullscreen action becomes the exit control.

Click the compact cover to expand it. The artwork grows from its thumbnail
and returns there when you collapse the player. The compact glass settles
around the thumbnail before the hover controls return. The area below the
compact player stays transparent and lets clicks through to other apps.
Fullscreen carries the cover into the center of the screen. Toggle Lyrics
there to move the cover and playback controls to the left and bring the
lyrics in beside them.

The Windows Media Player–style playback pill has tinted glass and glossy blue
controls by default. Turn on `Settings → Appearance → Tint playback controls`
to match Play/Pause, transport and menu icons, hover highlights, volume controls,
and the seek bar to the artwork or custom theme in every player view. The
setting previews immediately. Save to keep it or close without saving to revert.
Colors transition smoothly while preserving the white highlights and red mute
mark. A gray theme or missing artwork in Automatic mode restores the original blue.

Hover over the compact player or regular lyrics to reveal the playback pill.
Play/Pause stays centered between
Previous and Next. On the left, use the speech bubble to show or hide lyrics
and the three bars to open More. Stop sits beside them and is enabled when
the source app supports it. The speaker and volume slider are on the right.

The playback timeline uses the media session's own update timestamp so Spotify
and browser sessions do not rewind when Windows repeats a stale position. While a
media session is active, Mystral's taskbar window preview also shows native
Previous, Play/Pause, and Next controls that follow the Windows taskbar light or
dark theme, hiding them when no media is active.
When a track title, artist, album, or description is too long to fit its
container and ends in an ellipsis, resting the pointer over it for a moment
starts a smooth continuous horizontal scroll with soft edge fades to reveal
the rest of the text across the player views, music information, burn preview,
and track notifications; moving the pointer away eases it back to the start.
Progress and volume bars use their full hand-cursor surface for click-to-jump or
dragging, with an immediate tooltip that lingers after release. Volume applies
continuously; progress previews the target and commits the seek on release. The
tooltip remains anchored to the slider handle as playback advances and when a
bar moves between player layouts.

The volume controls and their mute adjust the playing app's own volume (its
entry in the Windows volume mixer), not the system output volume. Apps that play
through several processes or streams, such as Chrome or Apple Music, have all of
their sessions adjusted together. The controls follow the media session when it
moves to another app and reflect changes made in the Windows volume mixer. While
the playing app has no sound session on the default output device, the volume
button is shown disabled.

For Apple Music's Windows media session, lyric lookup separates a combined
`Artist — Album` value when the session omits its album field, and uses the
session's album artist when its primary artist field is empty.

When the playing album has an Apple Music animated cover, Mystral downloads the
animation once and fades it in over the static cover in the compact, expanded,
lyrics-header, and fullscreen art views, looping it while the album keeps
playing. When the album changes, Mystral keeps the outgoing frame only while
Windows is still returning the previous thumbnail. As soon as the new track's
regular cover is ready it replaces that frame directly; a new animation can
then take over once loaded. This keeps intermediate media-session thumbnails
from flashing without leaving the old cover behind. Animated covers are
resolved through the `artwork.m8tec.top` lookup service and stored in Mystral's
asset cache.

In **Settings → History**, click Title, Artist or Time to sort your plays.
Right-click a play and choose **Remove** to delete it. To remove several,
check their boxes and right-click one of them. **Export Full History (CSV)**
always includes all plays. **Clear History** asks for confirmation.

Library, History, Cache and Sources show the Downloads loading wheel while
refreshing.

Under `Cache`, Mystral caches downloaded album covers, animated covers, artist
photos and galleries, lyrics, music information, and profile pictures on disk
so revisiting tracks, albums, and artists loads faster across sessions. You can
turn disk caching on or off, choose a storage limit (`100 MB`, `250 MB` default,
`500 MB`, `1 GB`, or `Unlimited`), inspect total storage usage, item counts,
and per-category sizes, open the cache folder, or clear all or selected cache
categories at any time. Clearing the cache never removes playback history,
accounts, settings, or saved lyric timing offsets.

Regular lyrics slide out from behind the mini player in a narrower glass
drawer. The cover, track details, and timeline stay above it while the
playback pill follows the drawer's bottom edge. The window buttons and
playback pill fade away when the pointer leaves. Click the cover or the Lyrics button, or press
`Escape`, to return to the previous player view.

Synchronized lyric lines become seek targets when the active media session
allows seeking; plain lyrics remain read-only text. For playback, Mystral first
checks LyricsPlus for Apple Music–style word-timed and multi-singer lyrics
(validating title, artist, and duration) and falls back automatically to LRCLIB
when unmatched or unavailable. In regular lyrics, Music Information, and
fullscreen, the active line's glow and highlight fade into the margins on
both sides of the text. The highlight uses the same three-layer `cd_thing.png`
treatment as the playing row in an album track list. Inactive and plain lines
remain unframed. When the lyrics carry word timing (from LyricsPlus or enhanced LRC
`<mm:ss.xx>` tags), it
fills karaoke style instead: each word brightens from left to right, character
by character, at its own timestamp, and the glow swells on held notes.
Line-timed lyrics light the whole line at once, since they have no word timing
to follow. When a track's lyric data distinguishes multiple singers (Apple Music
agent metadata or multi-singer LRC tags such as `v1:`/`v2:`, `{1}`/`{2}`, or
`M:`/`F:`/`D:`), primary and shared/group vocals stay left-aligned while
secondary/opposing vocalists align to the right—matching Apple Music's duet
layout—along with their background vocals and leading wait dots, while solo
tracks stay untouched. Background vocals, written in parentheses, on an
enhanced-LRC `[bg:...]` line, or marked as background syllables, appear as a
smaller sub-line under the lead vocal and light
with it, or on their own word timing when they have it. Wrapped active lines stay below the
regular lyrics header instead of clipping against the top of the viewport.
During automatic following, completed lines leave the regular lyrics viewport;
scrolling restores them for browsing.
While playback is paused or stopped, lyrics in all three views gray out: the
active line loses its white glow and highlight and the other lines dim, then
everything eases back when playback resumes. Scrolling while paused lights the
lyrics back up to play-mode brightness, then dims them back once scrolling
stops while keeping your scroll position. Paused lines can still be clicked
to seek.
When a looping track restarts after
reaching its end, lyric browsing resets in all three views. Lyrics mode sits on the player's translucent glass surface and
uses one cover-derived backdrop plus its header artwork, while a fixed custom
theme continues to hide the backdrop.
Set a persistent **Default lyric timing offset** under `Behavior` to shift
synced lyrics globally across every song (compensating for consistent player or
audio-device latency). Enable `Show lyric timing offset on hover` under
`Behavior` to also reveal a compact floating offset control (`<` / value / `>`)
when hovering synced lyrics in any of the three lyric views. Use the side
arrows, arrow keys while hovering, or direct text input to adjust a per-track
offset in seconds (whether playing or paused); per-track offsets stack on top of
the default offset, are saved locally, and are ignored whenever the hover
setting is turned off.

## Interface language

Open **Settings → Behavior → Language** and choose English (default), Español,
Français, Português (Brasil), or 简体中文 (Mandarin, Simplified Chinese).
Save, choose **Exit** from the tray menu, and reopen Mystral. Closing the
window can leave Mystral running in the tray.

### Edit a translation or add a language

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
information`, or `Album information`. The player's glass expands into the
information sheet as the cover moves into the large artwork tile. The
details appear inside the growing glass while the title strip and timeline
fade in at their final positions. On the Artist page, the cover blends into
the portrait or initials as it settles. Closing the sheet folds the glass
back around the returning cover. You can also move directly between fullscreen
and Music Information while keeping your fullscreen lyrics setting.
The existing playback pill stays in its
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
**Settings → Notifications → Enable notifications** controls alerts when a
download starts and finishes, including sounds for completion, warnings
and errors. **Tint playback controls** also tints the Turbo arrow
and text.

### Manage downloaded music

Open **Settings → Library** to browse MP3 and WAV files in the folder saved
under **Downloads**. With artist folders enabled, the list also includes files
one level below it. This includes music you put there yourself. The action bar
below the list puts **Edit tags** and **Re-fetch** on the left and **Open folder**
and **Delete** on the right. Click the blue **Refresh** button in the center
to pick up new files, even when the list is empty.

- Search by title, artist, album or filename. Click a column to sort, or
  select a track and choose **Open folder** to find it in Explorer.
- Double-click a track or choose **Edit tags** to change its details and
  plain or timed lyrics. **Re-fetch** looks up details, cover art and lyrics
  using the title and artist. Check both tabs, then **Save** to update the
  file in place or **Cancel** to discard the draft. The filename stays the same.
- Click the cover or **Upload cover** to choose a picture. Mystral crops it to
  a square. **Delete artwork** removes the cover when you save.
- Use **Ctrl+click** or **Shift+click** to select several tracks. **Edit tags**
  applies only the shared fields you fill in and any cover you choose. **Clear**
  discards a proposed shared cover. Titles, track numbers and lyrics stay
  separate. Stopping a batch keeps changes already saved.
- With several tracks selected, **Re-fetch** opens each result in table order.
  Save or skip each track, or cancel to stop.
- **Delete** asks you to confirm the selected files and requests the Windows
  Recycle Bin where available.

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
and every six hours. With notifications enabled, Mystral announces each new
version once per session, even when background downloads are on. A small
animated label near the player shows download progress. A second notification
appears when the installer is verified. Blue arrows indicate an available
update and a green shield indicates a verified installer. Click the ready
label or open **About → Install update** to install it now.

Installed copies apply a ready update on the next normal or tray launch.
Shutting down Windows leaves the installer ready. If **Start Mystral with
Windows** is enabled, the next sign-in can start setup automatically.
Windows may ask for administrator approval. Setup reopens Mystral in the
same launch mode. Closing to the tray keeps Mystral running, so use **Exit**
for a full restart. Portable and development copies require manual confirmation
to run the installer.

Under **Settings → Updates**, turn off installation on launch to choose when
to install, turn off background downloads to receive availability alerts only,
or turn off scheduled checks altogether. **About → Check for updates** still
works manually and offers progress, Cancel and Retry. The green confirmation
after an upgrade links to the changes between the two releases.

If an automatic check, download or installation attempt fails, the alert
identifies the problem and suggests a next step. An amber shield indicates
a temporary issue or postponed installation. A red shield indicates a failure
such as an invalid installer or insufficient disk space. If you decline
Windows approval, retry with **About → Install update**.

Update and service icons appear without the album artwork frame.
**Enable notifications** also controls service recovery alerts. Turn off
**Notify me when services come back online** to mute just these alerts. By
default, Mystral reports recovery once after a Last.fm, Discord or connected
scrobbling server outage.

## Testing

The automated tests live in `tests\Mystral.Tests`. They use a small console runner instead of a test framework, so there are no extra test packages to restore.

Run the core test suite:

```powershell
dotnet restore .\tests\Mystral.Tests\Mystral.Tests.csproj
dotnet run --project .\tests\Mystral.Tests\Mystral.Tests.csproj --no-restore
```

GitHub Actions runs the same core checks on pushes and pull requests in `.github\workflows\ci.yml`.

If NuGet is unavailable but the SDK packs are already cached locally, restore from the local package cache:

```powershell
dotnet restore .\tests\Mystral.Tests\Mystral.Tests.csproj --source "$env:USERPROFILE\.nuget\packages"
```

The test suite covers the vital headless app logic:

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
- YouTube parsing and ranking, album and artist matching, artwork fallback, permission checks, MP3 and WAV arguments, library scanning, action bar layout and availability, loading indicators, multi-selection, shared tags and cover round trips, duplicate handling, embedded lyrics, result limits, Turbo text contrast and WPF controls
- playback color effects, including highlights, dark and light colors, transparency, and the original blue fallback
- model defaults and artwork tint edge cases
- when a track change's new cover replaces the previous one (stand-in, stale, missing, same-album, and pending online covers)
- matching the playing app to its audio sessions for per-app volume, locking listening to selected media apps (rule normalization, session priority, and live app discovery merging), how paused lyrics dim, per-track lyric offset persistence/parsing/timeline math, taskbar thumbnail playback button states and themed native glyphs, and hover-triggered marquee scrolling for truncated track text
- MusicBrainz recording, recording credits/works, artist relations/discography/image-relation, and multi-disc release mapping, confidence selection, online cover release matching, multi-photo artist gallery filtering and large preview bounds, Wikipedia/Wikidata summary parsing, HTTPS link/description entity linking, optional Last.fm info enrichments, artist/release artwork security bounds, outcomes, and failure handling
- CD folder export and reopening, rating and artwork round trips, pane resizing limits, column sorting and restoration, track ordering, interactive row ratings, artwork permissions and square cover cropping, automatic fetch merge rules, burn metadata validation, multi-field precision lookup (year, genre, track number/total, titleless combinations, and ISRC fallback), independent Burn and Download HTML Help extraction and first-time tracking, lyric-tag round trips, and preservation of the source audio
- separate Windows startup entries, tray launch commands, update defaults, release validation, staging, interrupted downloads, failure alerts, tamper detection and partial-file cleanup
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
<VersionPrefix>4.2.7</VersionPrefix>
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

```powershell
.\scripts\Build-Dev.ps1 -Clean -Run
```

The dev build is written to:

```text
artifacts\dev\Mystral-<version>-dev-win-x64-folder\Mystral.exe
```

Production releases are built by GitHub Actions from version tags on `main`:

```powershell
$version = dotnet msbuild .\Mystral.csproj -nologo -getProperty:Version -p:Configuration=Release
git tag "v$version"
git push origin "v$version"
```

The production release workflow validates that the tag matches the MSBuild Release version, publishes self-contained `win-x64` builds, creates the Inno Setup installer, generates SHA-256 checksums, and attaches the assets to a GitHub Release.

The workflow can also be started manually from GitHub Actions if you need to rebuild a release from the current commit.

Recommended branch flow:

```text
work on dev -> build locally -> commit and push dev -> merge dev into main -> vX.Y.Z tag -> GitHub Release
```

After testing locally, you can merge `dev` into `main` and push with:

```powershell
.\scripts\Promote-DevToMain.ps1
```

To merge, push `main`, and create the production release tag in one step:

```powershell
.\scripts\Promote-DevToMain.ps1 -Release
```

`main` keeps contributor-facing versions of `README.md` and `SMOKE_TEST.md`.
The promotion script preserves those two files from `main`, including when they
are the only merge conflicts, so development notes cannot replace the public
documentation. Update the public copies on `main` before promoting a release.

For local release builds, run these commands from the repository root.

Load the project version:

```powershell
$version = dotnet msbuild .\Mystral.csproj -nologo -getProperty:Version -p:Configuration=Release
```

Clean old release artifacts:

```powershell
Remove-Item .\artifacts -Recurse -Force -ErrorAction SilentlyContinue
```

Debug verification build:

```powershell
dotnet build .\Mystral.csproj -c Debug /p:AppEnvironment=Development
```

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
