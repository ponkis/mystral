# Mystral Smoke Test

Use this checklist before a release or after changes to the Windows UI, media
controls, lyrics, settings, Last.fm, burning, updates, startup, or packaging.

## Build

~~~powershell
dotnet build .\Mystral.csproj -c Debug /p:AppEnvironment=Development
dotnet run --project .\tests\Mystral.Tests\Mystral.Tests.csproj -c Debug
dotnet build .\Mystral.csproj -c Release /p:AppEnvironment=Production
~~~

For a packaged development build:

~~~powershell
.\scripts\Build-Dev.ps1 -Clean
~~~

## Launch

- Launch from Visual Studio, dotnet run, or a packaged Mystral.exe.
- Confirm the player opens without an error and its icon appears correctly.
- Launch Mystral again and confirm the existing instance is activated instead
  of opening a duplicate process.
- Close and reopen once to verify saved settings and window placement.

## Window and tray

- Move the player, restart, and confirm it returns to a visible screen position.
- Toggle always-on-top, open Settings and the burn editor, and confirm the player
  retains its setting.
- Minimize and restore the app.
- Enter and leave fullscreen with both the control and Escape.
- With close-to-tray enabled, close the window, restore it from the tray, and
  then use the tray Exit command to end the process.
- Confirm custom title-bar controls remain visible, aligned, and clickable in
  every player mode.

## Media controls

- Start playback in Spotify, Apple Music, a browser, or another Windows media
  session source.
- Confirm title, artist, artwork, progress, duration, play state, and supported
  actions update.
- Test play/pause, next, previous, mute, volume, and seeking.
- Click and drag progress and volume bars from both the track and thumb.
- Confirm each tooltip remains centered over its slider handle before, during,
  and after dragging, including after switching player layouts.
- Hover over truncated track text and confirm it scrolls after a delay, returns
  to the ellipsis on pointer leave, and does not interfere with dragging the window.
- Switch tracks across albums and confirm the outgoing cover remains visible
  while the incoming cover loads; same-album changes should not show a loading
  wheel. Confirm tracks without artwork use the bundled no-artwork image.
- Seek forward and backward and confirm stale Windows timeline updates do not
  snap the selected time back.
- Switch tracks quickly and confirm metadata and artwork never settle on values
  from the previous track.
- Pause playback, then stop playback or close the source and confirm Mystral
  returns to a valid idle state.

## Artwork and themes

- In automatic theme mode, switch between covers with different colors and
  confirm the player tint follows the artwork.
- Choose and save a custom theme. Confirm it applies immediately while foreground
  cover art remains visible and cover-derived backgrounds are hidden.
- Return to automatic mode and confirm artwork tint and backgrounds return.
- Play an album with supported animated Apple Music artwork and confirm it loops
  in compact, expanded, lyrics-header, and fullscreen artwork views.
- Switch rapidly between animated and static covers and confirm no blank, black,
  or stale frame remains.

## Music information

- While a track is playing, open More and select Track information, Artist
  information, and Album information.
- Confirm the player unfolds in the same window, opens the requested tab, and
  keeps playback controls and the timeline usable.
- Switch tabs and confirm the cover, tab outline, content, and player tint remain
  aligned without duplicated compact metadata.
- Confirm Track shows the matched recording details without blank-field clutter.
- Confirm Artist supports credited-artist selection and uses a validated artist
  image when available, otherwise an initials tile.
- Confirm Album keeps the active player cover, presents multi-disc tracks
  clearly, and highlights only the currently playing recording.
- Open a track with punctuation, accent, featured-credit, edition, or renamed
  artist differences and confirm a confident known match still resolves.
- Try incomplete metadata and a song with no confident match; confirm a readable
  empty state appears.
- Disconnect the network, retry, reconnect, and confirm the information lookup
  reports a readable failure and recovers.
- Change tracks or close information during a lookup and confirm stale results
  do not replace the current track.
- Open and close information near each monitor edge at 100% and 150% display
  scaling. Confirm the compact player returns to its original visible position.
- Confirm the opening and closing artwork animation has no clipping, stale frame,
  resize snap, or blank handoff.

## Attached information lyrics

- From each information tab, open Lyrics and confirm a narrow drawer slides from
  beneath the information sheet without replacing the selected tab.
- Confirm the drawer meets the sheet without a wallpaper gap, doubled border,
  shadow halo, or rounded inner edge.
- Toggle it repeatedly and confirm entrance and exit remain smooth while the
  main information sheet stays still.
- Confirm synchronized lines follow playback, can be clicked to seek, and can be
  browsed with the wheel.
- Switch tracks while the drawer is open. Confirm loading replaces the old
  lyrics, valid new lyrics appear, and a definitive no-lyrics result retracts
  the drawer cleanly.

## Lyrics

- Play songs with synchronized lyrics, plain lyrics, imperfect metadata, and no
  available lyrics; confirm each state is readable.
- Enter regular lyrics and confirm the surface appears without a blank frame.
- Confirm the active synchronized line uses the disc-style highlight in regular,
  attached information, and fullscreen lyrics.
- Use an active lyric that wraps to three or more rows and confirm its container
  remains fully below the regular lyrics header.
- Let several lines advance automatically. Completed regular lyrics should
  disappear instead of peeking above the active row; scrolling upward should
  reveal them again for browsing.
- During a long instrumental gap, confirm the wait dots animate without advancing
  synchronization early.
- With a seekable source, click synchronized lines in all three lyric views and
  confirm playback seeks and recenters. Plain or non-seekable lyrics must not
  act as links.
- Browse away from the active line and let the track loop. Confirm all lyric
  views reset to the beginning, while one-off near-zero timeline noise does not.
- Leave lyrics for compact and expanded modes and confirm no artwork or layout
  jumps during the transition.

## Settings and Last.fm

- Open Settings from both the player and tray.
- Change behavior and appearance settings, save, restart, and confirm persistence.
- Export playback history and confirm the CSV is created.
- Switch the burn lyric lookup between MusicBrainz and LRCLIB, save, restart,
  and confirm the selection persists.
- With only a Last.fm API key and username, confirm track and profile links work.
- Enable scrobbling without its additional credentials and confirm saving is
  blocked with a readable explanation.
- Enter invalid full credentials and confirm validation fails gracefully; test
  valid credentials when available.
- Toggle scrobbling from the tray while Settings is open and confirm both views
  remain synchronized.

## Notifications

- Enable notifications in settings.
- Change tracks and confirm one track notification appears.
- Disable notifications and confirm no new notification appears.
- With both notification options on, simulate a Last.fm request outage, a Discord health check outage and a connected scrobbling server outage. Confirm one Back online popup for each recovery and none on initial connection, rejected credentials or repeated successful checks.
- Turn off only recovery alerts, repeat a disconnect and reconnect, then confirm track notifications still work.
- With a custom player theme selected, confirm track notifications still derive their tint from the track artwork rather than the custom player color.

## Burn editor

- Open settings from the app and tray menu.
- With fresh settings, check that **Behavior → Language** defaults to English. Choose Spanish, French, Brazilian Portuguese and Simplified Chinese in turn. Save, exit from the tray and relaunch. Check that the choice persists and that the tray, playback tooltips, Music Information, burn editor and dialogs show the chosen language without clipping. Confirm that song titles and lyrics stay unchanged.
- Use **Open translations folder** to create a temporary `test.json` with `{"Name":"Test","Strings":{"Save":"Test save"}}`. Restart, select Test, save and restart again. Verify the new Save caption and English fallback elsewhere. Switch back to English and remove the temporary file.
- Toggle behavior settings, save, restart, and confirm persistence.
- Under Behavior, enable `Start Mystral with Windows` and confirm `Start in tray` is checked by default; save and confirm `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Mystral` includes `--start-in-tray` (or omits it when `Start in tray` is unchecked). Launch Mystral with `--start-in-tray` and confirm it starts silently in the system tray without flashing the window, media tracking/scrobbling/Discord Rich Presence work immediately in the background, clicking the tray icon or launching Mystral again opens the window cleanly, and exiting directly from the tray menu shuts down cleanly without corrupting saved window placement.
- Export playback history and confirm the successful `Export complete` dialog uses the CSV icon.
- Under Behavior, switch the Burn lyrics provider across `Auto (MusicBrainz + best lyrics)`, `MusicBrainz + LyricsPlus (Apple Music)`, `MusicBrainz + LRCLIB`, `LyricsPlus (Apple Music)`, and `LRCLIB`, save, restart, and confirm the selected provider persists and is honored when fetching song data in the burn editor.
- Open Appearance at 100% and 150% scaling. Check the appearance icon, the two rows of labeled glass swatches and the selection highlight. Try the keyboard and mouse. Confirm `Automatic` follows artwork and `Default` previews pale blue.
- Select Blue and expand `Show color mixer`. Confirm the color stays blue until you edit it. Drag hue, saturation and brightness, including gray and black. Check that the Custom tile, color sample and player update together.
- Close Settings without saving to check that the saved theme returns. Reopen, save a preset and then a custom color, checking that each selection survives a restart. Confirm custom colors saved with the previous picker still load unchanged.
- Clear `Enable transparency` with the slider at 73%. Confirm glass goes solid, the slider grays out and the reset link is disabled. Save and restart. Check that the slider remains disabled at 73%, then re-enable transparency and confirm the previous level returns.
- Choose a custom theme color and save; confirm the main player changes to that color immediately without switching tracks or restarting.
- Check the compact, expanded-artwork, lyrics, and fullscreen player modes; confirm cover-derived blurred background artwork is hidden in each mode while foreground cover artwork (including the expanded view's cover) remains visible.
- In the History list, right-click a track and confirm the `Remove` entry shows the delete icon.
- Return Theme to automatic and save; confirm artwork-derived tinting and all player background artwork return immediately.
- Open the burn editor with artwork and confirm its tint remains artwork-derived rather than using the custom main-player theme.
- Under Appearance, drag the `Transparency` slider from `0%` (Solid) through `50%` (Default) to `100%` (Transparent): confirm the glass background updates live on the compact player, floating playback pill, regular lyrics, Music Information sheet (including its title-bar tab and attached lyrics sidecar), artist photo preview, and an open burn editor while album art, text, lyrics, and buttons stay sharp and dragging the card remains responsive even at `100%`. Confirm fullscreen stays opaque and track notifications remain unchanged. Click `Default` to reset to `50%`, close without saving to confirm it reverts, then save a non-default value and restart to confirm persistence.
- Enter invalid Last.fm credentials and confirm validation fails gracefully.
- If available, enter valid Last.fm credentials and confirm validation succeeds.
- With only an API key and username saved, confirm Last.fm track links and the tray profile link work; confirm the API secret and password fields stay disabled until `Scrobble playback to Last.fm` is checked.
- With scrobbling checked but no API secret or password, confirm Save is blocked with a readable status and the tray's `Enable Scrobbling` toggle refuses to turn on and points to Settings.
- Fill every Last.fm field but use a wrong password or secret, then enable scrobbling from the tray; confirm Mystral checks the account first and reports the failure instead of turning scrobbling on.
- With settings open, toggle scrobbling from the tray menu and confirm the settings checkbox updates immediately without reopening the window.
- Open `Sources` in Settings and confirm the header shows the Mystral icon and defaults to `All apps (default)`.
- Switch to `Only selected apps` with no apps checked and confirm Save is blocked with `Select at least one app before saving.`
- Play music in a media player (for example Spotify or Apple Music) and open a browser video or another audio app: click `Refresh`, confirm each app appears once with its friendly name, icon, and status (`Playing`, `Paused`, `Playing audio`, or `Audio app`), check only the music player, and save. Confirm Mystral stays locked to the music player even when the browser video starts playing, and returns to idle (showing `Start playback in <app>`) when the music player closes.
- Use `Add app...` to pick an `.exe` for a closed player, confirm it appears checked with `Not running` and persists across restart, and right-click it to confirm `Remove` works. Switch back to `All apps (default)` and save to confirm global listening resumes immediately while remembering the previous selection if locked again.
- Open `Cache` in Settings: confirm caching defaults to on with a `250 MB (default)` storage limit, displays total storage used, progress bar, item count, and per-category counts and sizes (`Album covers`, `Animated covers`, `Artist photos`, `Lyrics`, `Music information`, `Profile pictures`). Play a few tracks, open Music Information (Track, Artist, Album, and artist photo preview) and Lyrics, then click `Refresh` in Settings → `Cache` and confirm counts and sizes grow; restart Mystral, revisit the same track/artist/album, and confirm covers, animated covers, lyrics, artist photos, and music details load rapidly from cache. Click `Open folder` to confirm the cache directory opens in Explorer. Uncheck one category and click `Clear selected` (then check all and click `Clear cache` while an animated cover is playing): confirm the confirmation prompt appears, the active animated cover releases cleanly without file-lock errors, storage drops back to empty, and playback history, accounts, and lyric offsets remain untouched. Turn off `Cache downloaded assets on disk` or change the storage limit, save, restart, and confirm persistence.
- Open every category, Discord, Sources, Social, Cache, and Scrobbling included, and confirm nothing is cut off: a section taller than the window scrolls, and the Save and Close buttons stay in place.

## Discord Rich Presence

- Open Settings → Discord and confirm it defaults to off with the Developer Portal hint explaining that the Discord app's name appears as `Listening to <App Name>`.
- Enable Discord Rich Presence with an empty or non-numeric Application ID and confirm Save is blocked with a clear validation warning.
- Enter your Discord Application ID, save with Discord desktop running, and confirm Settings reports `Connected to Discord as <user>`.
- Play a track with duration: confirm Discord shows `Listening to <App Name>` on the activity card, the artist name in your compact member-list status by default (and switching `Member list status` between `Artist (default)`, `Song title`, and `App name` updates it after saving), online cover art (even when `Prefer online cover art` is off in Behavior), track title, artist, album, and a live progress bar. Seek forward/backward and confirm the progress bar updates to match.
- Pause playback or stop the media app and confirm the Rich Presence disappears immediately from Discord; resume and confirm it reappears.
- Enable `Treat composer as artist for classical music`, save, play a classical recording (for example Beethoven's Symphony No. 9 performed by an orchestra), and confirm Discord displays the composer instead of the performer while a pop track still displays its regular artist.
- Close Discord while Mystral is running, then reopen Discord while a track is playing, and confirm Mystral reconnects automatically and restores Rich Presence.
- Enter a syntactically valid 18-digit Application ID that does not exist (or take the network offline), save, and confirm Mystral warns once, clears any active Rich Presence, pauses broadcasting until the next check, and recovers automatically once a valid ID is saved or connectivity returns.
- Exit Mystral while playing and confirm Discord clears Rich Presence cleanly.

## Scrobbling

- On a fresh profile, check that album cleanup and Apple Music duration are on, first artist only is off, and the maximum wait is 240 seconds. Try blank, negative, zero, and fractional waits. Confirm Save is disabled until a positive whole number is entered, then save and reopen Settings.
- Play a multi-artist song with an album ending in `- Single` or `- EP`. Check the artist and album in Now Playing and History with each formatting option on and off. The player display should keep its original metadata.
- Set a short wait on a long song. Pause, seek forward, and resume. Confirm only actual listening counts and a single play appears in History. Change the wait on the same track and check for duplicates. Restore 240 seconds and check a short song counts at halfway. Clips under 30 seconds should stay excluded.
- Compare a known Apple Music match with the duration option on and off. With no match or Apple unavailable, check that the Last.fm or player duration is used and switching songs during lookup never applies a stale result.
- Open Settings → Scrobbling, type a wrong address (`http://example.com`) and confirm Connect explains that it needs https.
- Paste a wrong token and confirm Connect says the server refused it and nothing is kept.
- Connect with a real token (listenbrainz.org's from its settings, or one a ListenBrainz-compatible server made): confirm the connecting animation, then the account name, the server's host and `0 plays sent`; a server that sends a picture shows it in the frame.
- Click `Add another server` and connect a second server: confirm both servers appear independently in the list with their own `Send what I play` toggle and `disconnect` link, and both receive playing-now and scrobbles.
- Uncheck `Send what I play` on one server while connected and confirm only its avatar frame animates to red (and the other server keeps scrobbling); check it again and confirm it animates back to green.
- Right-click the tray icon while connected to ListenBrainz (and/or globe / Last.fm): confirm the shared `Now Playing` line, per-service checkable toggles (mirroring live in an open Settings window), offline warning items when unreachable, and profile links (`View your ListenBrainz Profile` / `View your globe Profile` / `View your Last.fm Profile`).
- Play a song past half its length (or 4 minutes) with Last.fm off: confirm the server shows it playing, then has the play, and the count goes up.
- Stop one server (or go offline), confirm Mystral warns once and only that server's profile frame transitions to offline while keeping its connection and queuing plays (leaving other servers online); bring the server back and confirm it returns to online and flushes queued plays automatically.
- Change the account's picture on a server that serves one (even at the same URL), open Settings → Scrobbling (or wait for the next check), and confirm the frame updates to the new picture.
- Turn off or delete one server's token, wait for the next check or play a song, and confirm Mystral warns once and disconnects only that server (showing `Disconnected: the server refused the token.` if it was the last server).
- `disconnect` asks first and removes only that server (returning to the empty state when the last server is removed).

## Audio downloads

- On fresh settings, check that search is off and the tool pickers are disabled. For authorized testing, enable lookup alone and save. Skip tracks rapidly and go idle. Verify the arrow appears beside More only for a strong current match, with transport centered in all views.
- Open the results for the first time and check the native Download Guide. Check Contents, Index, Search and links. Reopen after restarting and verify the guide only opens on request. Try the link in Downloads settings and F1 there, in results and in progress. Confirm Burn and Download remember their first visits separately.
- Open the list without yt-dlp. Check for the centered wheel while thumbnails load, then up to three full rows with no empty strip. Check hand cursors, selection, thumbnails, titles, channels, view counts and white times on black. Hover over long titles, channels and paths. Confirm Download stays disabled. Scroll through five matches by default. Try limits of 1 and 15 and change the limit with the window open.
- Check that Downloads groups YouTube, Save folder and Tools in that order. Verify the labels and drop-downs align, then scroll to Tools. Check the acceptance box and cancel the terms dialog. The tool buttons should stay disabled. Accept and confirm all three tool paths scroll into view. Run Autodetect. Verify the wheel changes to a centered status icon of matching size. Only FFmpeg and Deno should fill in. Type and paste all four paths, save, restart and verify the paths. Choose yt-dlp manually. Remove one tool and verify that a blank or missing path prevents saving.
- Save one authorized track. Confirm the progress dialog uses the updater’s bar, shows a status icon and keeps the selected video after a track change. Check cancellation, disconnection, an unwritable folder and an unavailable converter. A second transfer should stay blocked.
- Try the default library, a custom library, direct saving and a one-off destination. Decline then accept a numbered copy and verify the original stays unchanged. Check MP3 at 320 kbps and PCM WAV. Try automatic and manual song data with plain and timed lyrics, including a release miss. For “Lady Gaga — The Fame”, verify Just Dance does not acquire an unrelated compilation cover. Check playback after clearing the cache.
- Verify Turbo starts off. Enable it, click the pill arrow and move the player. On white, dark and patterned desktops, check that Turbo shows a readable single line of bold, outlined text and an animated arrow with no background. Try 100%, 125% and 200% display scaling. Toggle playback tint and verify both the arrow and text. Check for green cycling arrows during automatic and manual song data retrieval. Right-click to cancel, retry and click the checkmarked message to reveal the file. Repeat with an existing name and verify the file is unchanged. Check the error icon and automatic dismissal after success or failure.
- Test one start alert per transfer, completion, partial metadata and failure alerts with notifications enabled, then disabled. Check that the usual notification window and status sounds follow that switch. Skipping an existing Turbo file should not show a start alert.
- Revoke acceptance, save and restart. Tool paths should clear and lookup alone should still work. Disable lookup and verify the arrow disappears.

## Burn Editor

- Choose multiple audio files with Burn, then try Burn folder… from both More and the tray. Check that subfolders and non-audio files are ignored. Decline and then accept skipping a damaged audio file. Verify a single valid track still opens the original editor.
- Compare the track list with Settings → History. Check the matching headers, white list and scrollbars. Drag the blank gap between panes all the way in both directions. Check each editor tab, the window margins and the list's horizontal scrollbar at the limits. Single-song mode should have no divider.
- Edit the CD album, album artist, year, genre and artwork. Switch from CD artwork to a track. Check that the track Artwork tab and header upload are disabled by default. Enable Options → Allow individual track artwork, customize one song and reopen to verify persistence. Turn it off again and confirm existing exceptions survive. CD artwork and single-file editing should still work.
- Import wide and tall covers, including a square image with transparent top and bottom padding. Check the centered square crop in the jewel case, saved front cover and Folder.png. Check that disc artwork and the original files stay unchanged.
- Select a song, then click the CD summary to edit shared details. Check the cover, album, artist, track count, duration, year and genre update. Narrow the pane and check long names trim cleanly.
- Sort by length and rating in both directions. Drag and resize headers. Right-click a heading to sort, choose extra columns and restore the default order, widths and visibility. Check the selected song and playback order stay unchanged.
- With the list sorted, change the selected song's number under Details → Track. Try the first and last positions. Confirm the list returns to playback order, edits stay with the song and the saved playlist matches.
- Hover over a different row's stars, then move away to cancel the preview. Click to select and rate that track, check the header and Ratings tab, and click the same star again to clear it. Scroll away and back to check that each rating stays with its song.
- In Options, test automatic retrieval off, missing information only, and overwrite. Reopen after each change. Check that unavailable fields and skipped tracks retain their data. Cancel Fetch all tracks midway and verify the editor is usable.
- Burn CD twice to the same parent. Confirm each new folder has a playable relative playlist, a metadata file, the selected art and all tracks in the chosen order. Reopen with Burn folder… and check ratings and independent art. Cancel a burn halfway through and verify no partial CD or original-file changes.

- Open Burn Mode for the first time (with `HasSeenBurnWelcomeGuide` unset/false) and confirm the native Microsoft HTML Help window (`Mystral Burn Guide`) opens automatically with working Contents, Index, Search, and topic navigation while active playback/scrobbling continues uninterrupted. Close and reopen Burn Mode (and restart Mystral) to confirm it does not auto-open a second time, then press `F1` in the Burn Editor to confirm it reopens the guide on demand.
- Open an audio file that already contains plain and synchronized lyrics; confirm both fields appear in the Lyrics tab without changing the source file.
- Test multi-field lookup precision: enter an album, year, track number, and track total for a song that has multiple releases/reissues (for example, original studio album vs. deluxe reissue) and click `Fetch song data`; confirm the matching edition's year, track numbering, and artwork are chosen. Clear the Title and search with Artist + Album + Track # (titleless lookup) to confirm Mystral still resolves the title, metadata, artwork, and lyrics.
- Add or edit plain lyrics and timestamped LRC lyrics such as `[00:12.34]First line`, save the burned copy, reopen that copy, and confirm both lyric forms round-trip.
- Clear both lyric fields, save another copy, reopen it, and confirm the lyrics were removed while unrelated metadata remains intact.
- Enter synchronized text without a valid LRC timestamp and confirm Save reports a readable validation error instead of creating the burned copy.
- With `MusicBrainz (default)` selected, click `Fetch song data` for a known track and confirm MusicBrainz metadata/artwork and LRCLIB plain or synchronized lyrics populate the editor.
- With `LRCLIB` selected, edit the lookup fields, click `Fetch song data`, and confirm lyrics are searched using the values currently in the editor.
- Disconnect the network and click `Fetch song data`; confirm the fetch ends with a readable connection/timeout message instead of hanging.
- Right-click the CD artwork tile, choose `Save artwork guide...`, and confirm the saved `cd-artwork-guide.png` matches the transparent disc mask.
- Fetch a song with lyrics, then fetch a song that has no lyrics; confirm both lyric editors clear instead of retaining the previous song's text.
- While a fetch is running, confirm the progress window uses the search icon and concise song-search wording; when cover or disc artwork is not found, confirm the notice uses the artwork icon.
- Fetch tracks that LRCLIB marks as instrumental both with and without a confident MusicBrainz match; confirm the completion or warning popup uses the instrumental icon.
- If both plain and synchronized lyrics are available from LRCLIB, confirm both remain editable and are saved to the burned copy.
- Confirm the original audio bytes and tags are unchanged after every burn.

## Updates

- Use an older installed build. Confirm all three update options default on under Behavior. Start normally and in the tray. Verify one background transfer with animated text near the player or in the work area. Move the player and run an audio transfer concurrently. Both labels should remain legible.
- Verify the ready notification describes the next launch, respects Enable notifications and appears only once. Click the ready label or use About → Install update to confirm immediate installation without a second download.
- Exit fully, restart offline and allow elevation. Verify the new version opens once in the requested player or tray mode. Decline elevation on another run and verify the player still starts with manual installation available.
- Turn off installation on launch and check the staged update remains manual across restarts. Disable background downloads and verify an availability alert only. Disable checks and verify there is no scheduled transfer. Check that portable copies never start setup automatically.
- Interrupt a background transfer and confirm no partial file runs on restart. Change a byte of a completed test installer and verify it is rejected.
- With automatic checks off and no update staged, check for an update from About while running an older version.
- Start the installer download, click Cancel, and confirm Mystral reports that the download was canceled and the installer was not launched.
- Start the download again, disconnect the network, and confirm the failure dialog includes a cause plus Retry and Cancel buttons.
- Restore the connection, click Retry, and confirm a new progress dialog completes the download and launches the installer.
- After installing a newer release, confirm the `Update installed` popup shows a green check shield and includes a `What's new?` link and opens the GitHub comparison from the previous release tag to the newly installed tag.

## Social sharing

Social sharing depends on the hosted service and is validated separately by the
maintainer. It is not required for contributor smoke testing.

## Installer

- Build the Release folder output and run installer\Build-Installer.ps1.
- Install the generated setup, launch from the installed shortcut, and confirm
  icons, artwork, animations, and sounds load.
- Open the production Mystral URL protocol and confirm it activates the installed
  app rather than starting duplicate processes.
- Uninstall and confirm the application is removed.

## Pass criteria

- No crashes or stuck process after Exit.
- Window, tray, settings, and media controls remain usable.
- Lyrics, MusicBrainz, Last.fm, and network failures degrade to readable states.
- The original audio source is never modified.
- The installer produces a launchable application with expected resources.
