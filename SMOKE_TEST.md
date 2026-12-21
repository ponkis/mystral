# Mystral Smoke Test

Use this checklist before a release or after changes that touch WPF, media controls, settings, Last.fm, installer packaging, tray behavior, or startup behavior.

## Build

```powershell
dotnet build .\mystral.csproj -c Debug /p:AppEnvironment=Development
dotnet run --project .\tests\Mystral.Tests\Mystral.Tests.csproj -c Debug --no-restore
dotnet build .\mystral.csproj -c Release /p:AppEnvironment=Production --no-restore
dotnet run --project .\tests\Mystral.Tests\Mystral.Tests.csproj -c Release --no-restore
```

For packaged development builds:

```powershell
.\scripts\Build-Dev.ps1 -Clean
```

## App Launch

- Launch Mystral from Visual Studio, `dotnet run`, or the packaged `Mystral.exe`.
- Confirm the main window appears without startup errors.
- Confirm the app icon appears in the taskbar or tray as expected.
- Close and relaunch once to catch settings or placement load errors.

## Window And Tray

- Confirm the regular compact player shows only its rounded glass media card (album art, track details, and timeline) at rest: the floating window buttons (Close, Minimize, Always on top, Fullscreen) and the floating playback pill stay hidden until the pointer hovers over the player (even when Always on top is on and the window is unfocused). On hover, confirm the bare window icons fade in subtly with high base transparency and brighten smoothly when hovered individually (with no hover background box), while the playback pill slides down smoothly from behind the media card's bottom edge without bleeding through the translucent glass. Confirm leaving the player hides the buttons and slides the pill back up behind the card (while staying open while dragging a slider or using the `More` menu), and moving between card, buttons, and pill does not flicker.
- In `Settings → Appearance → Experimental`, enable `Side window controls` (default off) and save: confirm the regular player stays anchored on screen while moving `Close`/`Minimize` vertically onto the left side of the media card and `Always on top`/`Fullscreen` vertically onto the right side. Enter and leave Expanded, Lyrics, Fullscreen, and Music Information modes (plus hover/drag the idle CD burn slot when nothing is playing) in both layouts to confirm borders, rounded corners, chrome button styles, and window alignment stay clean.
- Confirm each custom title bar places its available Close and Minimize controls on the left, while main-window actions such as Always on top and Fullscreen remain on the right.
- Confirm the Mystral icon and name are visually centered in custom title bars where they are shown, including the burn editor and track notification.
- Move the window, close it, relaunch, and confirm placement is restored safely on-screen.
- Toggle always-on-top and confirm the setting sticks after restart.
- With always-on-top enabled, expand music information, then open the artist photo preview, burn editor, and settings window; confirm the player stays above other apps the whole time (the tool/child windows themselves are not topmost, and the artist photo preview and burn editor appear as normal taskbar windows) and remains topmost after closing them.
- Minimize the app and confirm restore works.
- Expand and collapse the cover in both compact layouts, including a collapse before expansion finishes. Check that the cover travels from the thumbnail to the full square and back with no full-size glass flash, clipped artwork, or jump at either end. Confirm the thumbnail and controls still respond afterward.
- Enter fullscreen from compact, expanded, and regular lyrics, then exit with Escape both during entry and at rest. The artwork should travel between the two positions without a second window opening animation. Check that each original layout and its controls return. Return from Music Information with fullscreen lyrics both on and off and check that the previous setting returns. Toggle fullscreen lyrics repeatedly during motion and confirm the cover and controls travel together, the text stays at its reading width, and the active line is aligned after settling.
- With a high-contrast cover, collapse Expanded and watch the glass, upper reflection, and edges as the thumbnail lands. Their brightness and shape should stay steady. Repeat mid-expansion, with the pointer inside and outside the returning card, and with side controls enabled. Check that the playback pill appears only on hover and that clicks below the pill reach the app underneath. Reopen Expanded, enter regular lyrics, Fullscreen, and Music Information, and verify the cover stays anchored on return.
- At 100% and 150% display scaling, try both window control layouts. Watch the first frame when expanding, entering fullscreen, or opening Music Information from compact and expanded. The cover should start at its current size and position without a stretched frame, flash at the destination, or jump toward a screen corner. Try the same sequence near the right and bottom edges.
- Enter fullscreen before expansion finishes, then return to Expanded with the pointer outside the player. Check that the cover lands at full size and the controls stay hidden until hover. Repeat with the pointer over the returning player and check that the controls fade in once. Repeat both returns from Music Information.
- Enter fullscreen and confirm Close is hidden, then exit with Escape or the fullscreen control and confirm Close returns.
- Close with `Close to tray` enabled and confirm the tray icon remains.
- Restore from the tray icon.
- Exit from the tray menu and confirm the process closes.

## Media Controls

- Start playback in Spotify, a browser, or another Windows media-session app.
- Confirm title, artist/description, progress, duration, play state, and artwork update.
- Play a track with a long title and artist/album description so the text ends in `…`. Hover over the truncated text in the compact, expanded, lyrics header, fullscreen, music information header, album track list, artist initials tile, burn editor preview, and track notification views: after ~1.5 s the text should smoothly scroll in a continuous loop with soft edge fades, pause briefly back at the start, and ease smoothly back to the ellipsis when the pointer leaves. Hovering non-truncated text must do nothing, and clicking/dragging the window from the title area must still move the window cleanly.
- Skip between tracks from different albums and confirm the previous cover stays visible, grayed and dimmed under the spinning busy wheel, until the new cover fades in, in the compact, expanded, lyrics header and background, fullscreen, and information views. The previous track's cover, a media app or browser icon, or a blank tile must never flash in between.
- Skip to the next track of the same album and confirm the cover stays in full color without the busy wheel.
- Play a track without artwork (for example a local file without embedded art) and confirm the views end on the regular no-artwork music-note image, never a blank or generated tile. Starting Mystral on such a track shows the same image.
- With `Prefer online cover art` on, play a track from a deluxe edition that also appears on compilations (for example David Guetta & OneRepublic — I Don't Wanna Wait from Artificial Paradise (Deluxe)) and a song that shares its title with other artists' songs (for example The Chainsmokers — Closer). Confirm the cover never changes to a compilation, remix, or other artist's cover after the first few seconds; it either stays on the media app's cover or switches to the same album's cover.
- Test play/pause, next, previous, and seek controls.
- While a media session is active, hover Mystral's taskbar icon to confirm the thumbnail preview shows clean native Previous, Play/Pause, and Next glyphs matching the Windows Light or Dark taskbar theme: confirm they control playback without bringing the window forward, update between Play and Pause and disabled states, adapt live when switching Windows Light/Dark mode, hide when no media is active, and reappear cleanly after starting in tray or hiding to and restoring from the tray.
- At 100% and 150% scaling, check the playback pill in compact (both window control layouts), expanded, lyrics, Music Information, and fullscreen with and without lyrics. Play/Pause should stay centered in the round bezel with no clipping. Hover and press each transport button and check that only that button changes. With `Settings → Appearance → Tint playback controls` off (default), switch albums and try a custom theme. Confirm the glass changes tint while the buttons, seek bar, and volume slider stay blue.
- On a track with lyrics, use the speech bubble to open and close lyrics. Check that the three-bar icon beside it opens More. Both icons should have a light rim like Stop. When Lyrics and Download are unavailable, More should center in the space before the divider and Play/Pause should stay centered in the pill.
- Hover and press Lyrics in compact and fullscreen views. Its left highlight should follow the rounded end of the pill with an even inset. Hover More with and without Lyrics present and check that its highlight stays the same small square.
- Enable `Tint playback controls` and check the live preview. Close Settings without saving and check the controls return to blue. Enable it again, save, and restart to check persistence.
- With tinting enabled, switch between covers with distinct colors, then preview a custom theme and cancel. Check that the Play/Pause orb, arrows, Stop, Lyrics, More, speaker, volume and seek fills and handles change color smoothly together in all player modes. Hover and press the controls, drag each slider, and change tracks during a transition. Watch for flashes of the original blue, loss of gloss, or a jump in color. The white highlights and red mute mark should stay intact.
- Check dark blue, bright yellow, and gray themes. The white play symbol should remain distinct, dark buttons should stay readable, and a gray theme should restore the original blue controls. With a custom theme active, switch Music Information tabs and verify the pill and footer timeline keep that color even when the sheet follows an artist portrait.
- Try Stop with a source that supports it. Switch to a source without Stop and check that the button dims and ignores clicks.
- When app volume is available, check that the speaker and round slider thumb stay visible on the right whenever the pill is visible. Check mute, unmute, and volume changes in all views.
- In compact, expanded, lyrics, and fullscreen modes, click an empty point on the progress bar and drag from the track (not only the thumb); confirm every progress bar follows the same target.
- Confirm the hand cursor covers the full progress and volume bar surfaces, not only their draggable thumbs.
- Hover a progress bar and confirm its tooltip says `Seek`; click or drag and confirm it shows the target time, stays visible briefly after release, and then returns to `Seek`.
- Confirm the seek and volume tooltips appear centered above the slider handle (pill) and follow it while dragging rather than sitting over the middle of the bar. Enter and leave information mode, then hover the compact seek bar without dragging; the tooltip must still open above the handle instead of retaining the information footer's wider position.
- While dragging a progress bar, switch away from Mystral before releasing; return and confirm the timeline is not stuck in seek-preview mode.
- Seek forward and backward in Spotify and Chrome and confirm the chosen timestamp does not snap back while Windows delivers the old position.
- Let Spotify and Chrome play across several polling intervals and confirm the elapsed time remains monotonic instead of jumping backward or resetting to zero.
- Play a track from an album with Apple Music animated cover art (for example The Weeknd — Dawn FM) and confirm the cover fades into a looping animation in the compact, expanded, lyrics-header, and fullscreen art views.
- Let the animated cover reach its end and confirm it loops without freezing; switch tracks and confirm the next track returns to its own static or animated art without leftovers.
- Switch between two albums whose animated covers are both already cached and confirm no outgoing static, blank, or black frame flashes during the swap.
- Switch from animated art to an album without animation and confirm the new track's real static cover replaces the held frame immediately when available — the old frame must not linger beside the new title and must not fade out seconds later. Repeat with quick Next/Previous presses while metadata is still changing and confirm no provisional cover breaks through or remains behind. Use a 60 fps recording and frame-by-frame inspection for the one-frame case.
- Pause playback and confirm the UI state updates.
- Stop playback or close the media app and confirm Mystral returns to idle without crashing.

## Music Information

- Play a known track, open `More`, and confirm `Track information`, `Artist information`, and `Album information` unfold the player onto the matching tab instead of opening another taskbar window.
- Open information from the expanded player, close it before the cover settles, and repeat with the lyrics pane open. Check that the glass grows from the player and folds back with the cover. Text and tabs should keep their size, the title strip and timeline should fade in place, and reversing should continue from the current shape. Repeat from compact near the right monitor edge and reverse the lyrics slide halfway through.
- Confirm the existing playback-controls pill stays in its upper-right position while the elapsed time, seek slider, and remaining time sit beneath the information content. The timeline must appear only once, with matching 12-DIP spacing from the information box above and rounded window edge below, and no enclosing fill, separate divider, or large empty footer. The compact cover, title, and artist must not remain duplicated.
- On each of the Track, Artist, and Album tabs, click Lyrics and confirm a narrow glass pane slides out from beneath the information sheet's right side. The selected tab and its content must remain unchanged, with no switch to the regular lyrics player or compact-player flash.
- Toggle the attached lyrics pane repeatedly and confirm its full slide under the sheet and any monitor-edge repositioning reverse smoothly without a resize snap, clipped shadow, stale frame, doubled border, or jump in the main information sheet. Its reveal edge must stay fixed at the sheet seam, with no wallpaper gap, rounded inner edge, or shadow halo. The moving pane must never paint above the sheet on a normally fitting display. Press Escape once to retract the pane and again to close information.
- In the attached pane, verify lyrics begin near the top with the same compact inset as regular lyrics. The active synchronized line must retain the shared stretched `cd_thing.png` fill plus crisp top and bottom edges; at the last line, the preceding line fades away and the song-details footer remains fully readable beneath it. Also verify automatic following, manual wheel scrolling, seekable line clicks, wait dots during long gaps, and readable plain lyrics. Switch tracks while it is open and confirm the loading state replaces the old lines; if the new track has no lyrics, the pane retracts cleanly.
- Confirm working window controls remain visible even when the pointer leaves or the window loses focus. They stay in a squared-bottom tab whose bottom edge sits exactly on the sheet's top border instead of overlapping inside it. The tab shows the attached sheet's same animated blur, gloss, tint, and border rather than appearing as a separate solid block, and button hover fills stay square at shared and bottom edges with rounding only at the strip's outer top corners.
- Confirm the cover animates into the larger artwork tile without a blank flash, then retraces the same path without clipping, jumping, or exposing a hard window edge when information mode closes. As it lands, the compact title, glass, media details, and controls must dissolve back around it without a final resize snap, blank flash, doubled/darkened glass, or stale cover. Its image, border, and highlight must follow the same rounded corners with no square gaps throughout both transitions, including when the compact player began near any monitor edge.
- Confirm the Track, Artist, and Album tabs begin at the content's left edge below the lifted artwork, and that the selected tab opens into the content while its top outline remains a continuous single-width line everywhere else, with no stepped joins or doubled separators; tab headers use the Hand cursor while the information body uses the normal cursor.
- Confirm the Track tab presents the matched title, full artist credit, and album prominently in aligned rows with clickable MusicBrainz links, followed by organized sections (About with inline clickable entity links, Credits, Also appears on, Genres & tags chips, optional Last.fm listening stats when configured, Identifiers, and external Links) while hiding empty sections cleanly.
- Confirm the Artist tab promotes the selected artist's name into the main header and its first available alias into the subtitle, then shows organized sections (Artist profile with glossy country flag and name, life span/origin, About biography with inline clickable links, Photos gallery, Members / Member of, Top songs showing up to 10 popular tracks in a clean numbered list, Albums cover-art gallery showing up to 10 albums with cover, title, and year with a working `Most popular` / `Most recent` / `Oldest` sort switcher that updates in place without jumping scroll position, optional Last.fm similar artists and stats when configured, Genres & tags chips, and external Links) without clipping long text. With Automatic and `Tint playback controls` enabled, when a portrait changes the Artist page tint, confirm the playback pill and timeline follow the portrait; switch tabs and close information mode to confirm the normal track tint returns.
- Play a multi-artist recording and confirm the Artist tab lets you switch between credited artists without changing the track or album match.
- Open an artist with Wikimedia Commons photos (MusicBrainz image relations, Wikidata P18, or a linked Commons category) and confirm the primary portrait replaces the initials tile without a text band over the image and never displays the album cover as an artist portrait. Click the artist hero portrait or any thumbnail in the Artist tab's Photos gallery and confirm the larger Aero glass photo preview opens as an independent taskbar window with burn-style open/close animations, smooth glass tint transitions when switching photos, Previous/Next navigation (buttons and Left/Right arrow keys), thumbnail filmstrip, Escape-to-close, attribution/license info, and a clickable Wikimedia Commons link. Confirm clicking another photo reuses and activates the open window instead of spawning a second one, collapsing Music Information or hiding to tray keeps it open, and exiting Mystral closes it cleanly. Confirm an artist without photos keeps the initials tile with the artist name, tinted to the cover.
- On the Artist tab, skip to a song by a different artist and confirm the previous artist photo stays, grayed and dimmed under the spinning busy wheel, until the new photo fades in; skip to another song by the same artist and confirm the photo stays in color without the wheel.
- Confirm the Album tab promotes the album name into the main header and the current track into the subtitle, then shows organized sections (Album overview, About summary, Release details with clickable labels/formats/packaging, Genres & tags chips, optional Last.fm stats, Track list with clickable track titles, and external Links) while keeping the current lifted cover unchanged; opening the tab must not trigger a replacement-artwork fetch or flash.
- Confirm album tracks use compact number/title/artist/duration rows. Only the row whose MusicBrainz recording ID matches the playing recording uses `cd_thing.png`: one copy stretched vertically as a soft background plus crisp, original-height copies along that row's top and bottom, all beginning after the number gutter and continuing through the title/duration area. Every other row must remain plain, with no image, separator, or gradient. Album and Track list headings remain white.
- Open a multi-disc release and confirm disc headings keep repeated track numbers unambiguous.
- Confirm the content ends above the bare playback-timeline row while the playback-controls pill remains above.
- Try known metadata variants such as a featured artist in the title, an `Explicit` album suffix, missing accents, punctuation differences, or a renamed artist such as Kanye West / Ye; confirm the known recording still resolves without selecting a different song.
- Open information for similarly named recordings or releases and confirm the current artist, album, and duration guide the match.
- Play a track with missing optional fields and confirm the available details remain readable with no blank-field clutter or layout clipping.
- Try incomplete metadata or a track with no confident MusicBrainz match and confirm a clear empty state appears.
- Disconnect the network, retry a lookup, and confirm the information surface reports a readable availability or timeout state with the yellow warning icon (`WarningIcon.png`) and `Try again` (and shows the red error icon `ErrorIcon.png` on hard HTTP/server/parse errors across Music Info tabs, Artist Catalog sections, and Globe ratings); reconnect and confirm the same track recovers after retrying instead of retaining the failure.
- Confirm artwork, artist photo, album gallery, and avatar loading veils dissolve cleanly on normal loads and coverless tracks, and swap the spinning wheel for the warning or error icon briefly (~1.35 s) before dissolving to the fallback placeholder when a download times out or errors.
- If the information lookup receives a temporary busy or server response, confirm the message does not blame the network and the lookup tries again after a short pause.
- Change tracks rapidly while a lookup is running, then collapse the information surface during another lookup; confirm stale details never replace the current track and the app does not crash.
- Open information from compact, expanded, lyrics, and fullscreen modes; with and without its attached lyrics pane open, collapse it, minimize, and restore, confirming the player returns to a valid mode with working controls and no stale sidecar.
- Move the compact player near each monitor edge before opening information, then toggle its lyrics pane and confirm the combined surface stays usable and collapses back to the visible compact-player position.
- At 100% and 150% display scaling, confirm the desktop remains visible through the attached glass surfaces and that every tab selection, lyrics-pane animation and scrolling, the lifted artwork, window controls, and playback pill remain aligned.

## Lyrics

- Play a well-tagged song with the correct album and duration and confirm synced or plain lyrics load.
- In Apple Music for Windows, play a known track and confirm lyrics load when its media session combines `Artist — Album` instead of publishing a separate album.
- Play a track with incomplete or imperfect metadata and confirm lyrics still load through the fallback search when available.
- Open regular lyrics with `Side window controls` both on and off. Check that a narrower glass drawer slides out from behind the media card, centered with equal shoulders on both sides. The cover, details, and seek bar should stay in place while the pill travels with the drawer. Reverse the animation and switch to fullscreen or Music Information mid-slide to check the pill returns to the right position. On hover, the window buttons should appear around the media card and the playback pill should slide out beneath the lyrics. Move between the media card, drawer, and pill, drag a slider, and open More. Check that controls stay visible during interaction and hide on pointer leave.
- Open lyrics near the bottom of the screen. The pill should remain reachable. Close with the cover, Lyrics, or Escape and verify the previous position returns. Drag the lyrics window and close again to verify the new position sticks. Switch side controls while lyrics are open, visit fullscreen and Music Information, then return and check alignment in each layout.
- Enter regular lyrics and confirm the prepared surface appears immediately without a blank program frame. In regular lyrics, the information-side pane, and fullscreen lyrics, confirm the active synchronized line uses one stretched `cd_thing.png` fill with crisp top and bottom edges. Check an active line that wraps to three or more rows: its container must stay fully below the regular lyrics header instead of clipping at the viewport top. Seek between lines, switch tracks, and reopen fullscreen lyrics at the same playback position; the glow must follow the active row every time, while inactive and plain lines stay unframed.
- In regular lyrics, the information-side pane, and fullscreen lyrics, confirm a line-timed active line lights fully with a soft glow when it becomes active, and fades without a doubled or shifted copy of the text when the next line takes over.
- With lyrics that carry word timing (from LyricsPlus or enhanced-LRC word tags), confirm the active line fills word by word from left to right with a soft leading edge in time with the vocals without cutting off the end of the line on handoff, and that seeking backward or forward redraws the fill at the new position.
- Play a multi-singer duet (for example *Die With A Smile*, *Shallow*, *APT.*, or *luther*) and check regular lyrics, the information-side pane, and fullscreen lyrics: confirm primary and group/shared vocals align on the left, secondary/opposing singers align on the right (with normal left-to-right reading order and karaoke sweep), background sub-lines and preceding wait dots follow their singer's side, and solo tracks remain left-aligned with no extra side inset.
- Play a track whose lyrics put background vocals in parentheses (for example `... salte (Luny, medio millón ...)`) or mark background syllables and confirm the background text appears as a smaller sub-line beneath the lead line, without parentheses, and lights with it while active. A line that is entirely parenthetical stays a normal lead line.
- During a long gap, confirm the three dots fill alongside the preceding highlighted lyric without recentering or advancing lyric synchronization early.
- Pause playback in regular lyrics, the information-side pane, and fullscreen lyrics: the active line's white glow, karaoke fill, and `cd_thing.png` band fade to gray and the other lines dim. While still paused, scroll in each view and confirm synced and plain lyrics light back up to play-mode brightness, then ease back to dimmed after you stop scrolling while staying where you scrolled instead of snapping back to the highlighted line. Resume and confirm everything eases back. While paused, a line click still seeks and the view still follows a seek; plain lyrics gray out and return the same way.
- At 100% and 150% scaling, check regular lyrics, the Music Information side pane, and fullscreen. Watch a held word at the start of a left-aligned line and at the end of a right-aligned duet line. The glow and both highlight edges should fade past the text margins without a vertical cutoff. Check that the words stay aligned with the rest of the column and that the glow stays clear of the artwork and information sheet.
- In regular lyrics, let several synchronized lines advance without scrolling and confirm every completed line disappears instead of peeking through above the active row. Scroll upward and confirm those previous lines return immediately for browsing.
- With a seekable source and synchronized lyrics, click a line in regular lyrics, the information-side pane, and fullscreen lyrics; confirm playback seeks to that line and recenters it. Confirm plain lyrics and synchronized lyrics from a non-seekable source keep the normal cursor and do nothing when clicked.
- Scroll regular lyrics, the information-side pane, and fullscreen lyrics away from the active line, then let the same track loop from near its end to the beginning; confirm all views clear browsing state and return to the top. Confirm a one-off zero/near-zero provider reading or small backward jitter does not reset the lyric view.
- With the automatic artwork theme, check that the header and lyrics drawer each show one blurred cover backdrop. Look for a clean shadow under the header with no gap, doubled border, or moving text showing through it. With a fixed custom theme, confirm both backdrops stay hidden while the header thumbnail remains.
- Confirm lyrics mode keeps the player's translucent glass look (the desktop shows through slightly) instead of a fully solid panel.
- Leave lyrics mode back to the regular and expanded views and confirm the background artwork appears in its final position without shifting sideways during the transition.
- Switch tracks and confirm old lyrics do not remain stuck.
- Test lyrics mode, back navigation, scrolling, and fullscreen lyrics if artwork is present.
- Play a track with no lyrics and confirm the empty/not-found state shows the yellow warning icon (`WarningIcon.png`) and stays readable. If a lyrics lookup times out or loses network connectivity, confirm the banner shows the yellow warning icon; if the lyrics provider returns a hard error, confirm it shows the red error icon (`ErrorIcon.png`) in regular, Music Information sidecar, and fullscreen lyrics views.
- In Apple Music for Windows, play a synced song, pause for 10–15 seconds, resume, and skip to the next track; confirm playback progress and lyrics do not jump ahead by the paused duration, drift progressively faster than the audio, or inherit the previous song's timestamp.
- Under `Settings → Behavior`, switch the Player lyrics provider between `Auto (default)`, `LyricsPlus (Apple Music)`, and `LRCLIB`, save, and confirm the playing track's lyrics refresh immediately from the chosen provider and persist across restart.
- Set a non-zero `Default lyric timing offset` under `Settings → Behavior` (with `−` / `+`, typed value, and `Reset`), save, and confirm synced lyrics shift immediately across tracks even when `Show lyric timing offset on hover` is off, and stack cleanly with per-track hover offsets when enabled.
- With `Settings → Behavior → Show lyric timing offset on hover` off (default), hover synced lyrics in all three lyric views and confirm no offset control appears and any previously saved per-track offsets are ignored (while the default offset still applies). Turn the setting on, hover the regular lyrics viewport, the Music Information sidecar lyrics, and fullscreen lyrics: confirm the floating offset control fades in on hover and hides on leave. Adjust the offset via the side arrows, arrow keys while hovering, and manual text input (`Enter` to apply, `Escape` to cancel) while both playing and paused, and confirm lyrics highlight/scroll immediately, line-click seeks account for the offset, and switching away and back to the same track restores its saved offset.

## Volume

- Open the Windows volume mixer. Adjust volume using Mystral and confirm only the playing app's own level changes; the system output volume must stay where it was.
- Play in Chrome (or another browser) and in Apple Music or Spotify, and confirm Mystral's slider shows and adjusts the app currently playing, switching to the other app's level when its media session takes over.
- Change the playing app's level or mute it in the Windows volume mixer and confirm Mystral's slider and icon follow within a moment.
- Toggle mute and confirm the icon/state updates and only the playing app goes quiet.
- With a media session from an app that has no sound session yet (for example a browser tab that has not played audio), confirm the volume button is shown disabled with a tooltip and no slider opens; once the app plays sound it enables on its own.
- Click an empty point on each volume bar, then drag from both the track and thumb; confirm volume follows continuously in every player mode.
- Confirm the volume tooltip appears immediately, stays visible briefly after release, and a lost mouse capture does not leave the slider in its dragging state.

## Notifications

- Enable notifications in settings.
- Change tracks and confirm one track notification appears.
- Disable notifications and confirm no new notification appears.
- With both notification options on, simulate a Last.fm request outage, a Discord health check outage and a connected scrobbling server outage. Confirm one frameless Back online icon for each recovery and none on initial connection, rejected credentials or repeated successful checks.
- Turn off only recovery alerts, repeat a disconnect and reconnect, then confirm track notifications still work.
- With a custom player theme selected, confirm track notifications still derive their tint from the track artwork rather than the custom player color.

## Settings

- Open settings from the app and tray menu.
- With fresh settings, check that **Behavior → Language** defaults to English. Choose Spanish, French, Brazilian Portuguese and Simplified Chinese in turn. Save, exit from the tray and relaunch. Check that the choice persists and that the tray, playback tooltips, Music Information, burn editor and dialogs show the chosen language without clipping. Confirm that song titles and lyrics stay unchanged.
- Use **Open translations folder** to create a temporary `test.json` with `{"Name":"Test","Strings":{"Save":"Test save"}}`. Restart, select Test, save and restart again. Verify the new Save caption and English fallback elsewhere. Switch back to English and remove the temporary file.
- Toggle behavior settings, save, restart, and confirm persistence.
- Under Behavior, enable `Start Mystral with Windows` and confirm `Start in tray` is checked by default; save and confirm `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Mystral` (or the `Mystral Development` value for development builds) includes `--start-in-tray` (or omits it when `Start in tray` is unchecked). Launch Mystral with `--start-in-tray` and confirm it starts silently in the system tray without flashing the window, media tracking/scrobbling/Discord Rich Presence work immediately in the background, clicking the tray icon or launching Mystral again opens the window cleanly, and exiting directly from the tray menu shuts down cleanly without corrupting saved window placement.
- Export playback history and confirm the successful `Export complete` dialog uses the CSV icon.
- Under Behavior, switch the Burn lyrics provider across `Auto (MusicBrainz + best lyrics)`, `MusicBrainz + LyricsPlus (Apple Music)`, `MusicBrainz + LRCLIB`, `LyricsPlus (Apple Music)`, and `LRCLIB`, save, restart, and confirm the selected provider persists and is honored when fetching song data in the burn editor.
- Open Appearance at 100% and 150% scaling. Check the appearance icon, the two rows of labeled glass swatches and the selection highlight. Try the keyboard and mouse. Confirm `Automatic` follows artwork and `Default` previews pale blue.
- Select Blue and expand `Show color mixer`. Confirm the color stays blue until you edit it. Drag hue, saturation and brightness, including gray and black. Check that the Custom tile, color sample and player update together.
- Close Settings without saving to check that the saved theme returns. Reopen, save a preset and then a custom color, checking that each selection survives a restart. Confirm custom colors saved with the previous picker still load unchanged.
- Clear `Enable transparency` with the slider at 73%. Confirm glass goes solid, the slider grays out and the reset link is disabled. Save and restart. Check that the slider remains disabled at 73%, then re-enable transparency and confirm the previous level returns.
- Choose a custom theme color and save; confirm the main player changes to that color immediately without switching tracks or restarting.
- Check the compact, expanded-artwork, lyrics, and fullscreen player modes; confirm cover-derived blurred background artwork is hidden in each mode while foreground cover artwork (including the expanded view's cover) remains visible.
- Enable Windows startup in the installed copy. Start a development build with startup off, toggle always on top and save settings. Confirm the installed startup entry is unchanged. Enable and disable development startup and verify only its own entry changes.
- Refresh History, Cache, Sources and Library. Check the same centered wheel and message as Downloads, including quick refreshes and switching sections mid-load. Confirm fresh results replace the wheel and old refreshes cannot hide a newer one.
- Check History matches the Burn and Library headers, scrolling titles and selection colors. Sort by Time and verify newest and oldest first. Check several plays, right-click one and confirm the `Remove` entry shows the delete icon. Cancel and then remove disposable records. Verify full CSV export, clear confirmation, and live updates after a new play.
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

## Download library

- Use disposable MP3 and WAV copies. Open Settings → Library with an empty save folder, add files and refresh. Check direct mode lists only the root, and artist mode includes one level of folders. Verify damaged files are skipped and the list stays responsive when switching categories mid-scan.
- With no selection, check only the blue center Refresh button works on the Library action bar. Select a track and try all four actions with mouse and keyboard. Check the labels, tooltips, focus and hover states including the red Delete highlight. Confirm the player's transport still responds to hover and clicks.
- Sort and search by artist, album and filename. Check long titles scroll on hover, the selected path is correct and Open folder selects the file in Explorer. Double-click to edit tags and lyrics, save and verify playback and tags after reopening. Confirm Cancel leaves the file alone.
- Check Edit tags has aligned fields, a square cover, and the Downloads Autodetect style of status icon and wheel. Click the cover and try Upload cover with a wide image. Confirm the square crop persists after saving. Test cancel, an invalid image and Delete artwork.
- Ctrl-click and Shift-click several tracks. Check the count, single-file Open folder availability and filtering out selected rows. Save a shared album and cover. Verify blank fields, song titles, lyrics and track numbers stay intact. Try Clear before saving a shared cover. Re-fetch several, save one, skip one and cancel. Verify only saved tracks changed. Check multi-file deletion with disposable copies.
- Re-fetch an untagged artist — title file. Check the proposed details, artwork and lyrics before saving. Try a missing artist, a partial match and closing during a lookup. Modify a file externally before saving or deleting and confirm Mystral asks you to refresh.
- Cancel a deletion and verify the file remains. Confirm removal of one disposable copy on a local drive with the Recycle Bin enabled. Check the list updates, other files remain and the deleted copy can be restored.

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
- With background downloads on, confirm one Update available alert per version per session before download and one ready alert after verification. Check the version and next-launch message. Both icons should appear without the album border, background or gloss. Track notifications should retain their frame.
- Check the blue arrows for availability and the green shield for readiness. Test offline checks, a timeout, denied file access, low disk space and invalid release data. Verify a single alert for each repeated problem and a useful explanation. Confirm a canceled Windows approval shows an amber postponed alert, a corrupted installer shows a red verification error, and Mystral stays usable.
- Disable notifications and verify both alerts stay hidden while download progress still appears. Click the ready label or use About → Install update to confirm immediate installation without a second download.
- Exit fully, restart offline and allow elevation. Verify the new version opens once in the requested player or tray mode. Decline elevation on another run and verify the player still starts with manual installation available.
- With a verified update ready, Windows startup and tray mode enabled, sign out and back in. Approve setup and check Mystral returns once in the tray with its sign-in command intact.
- Turn off installation on launch and check the staged update remains manual across restarts. Disable background downloads and verify an availability alert only. Disable checks and verify there is no scheduled transfer. Check that portable copies never start setup automatically.
- Interrupt a background transfer and confirm no partial file runs on restart. Change a byte of a completed test installer and verify it is rejected.
- With automatic checks off and no update staged, check for an update from About while running an older version.
- Start the installer download, click Cancel, and confirm Mystral reports that the download was canceled and the installer was not launched.
- Start the download again, disconnect the network, and confirm the failure dialog includes a cause plus Retry and Cancel buttons.
- Restore the connection, click Retry, and confirm a new progress dialog completes the download and launches the installer.
- After installing a newer release, confirm the `Update installed` popup shows a green check shield and includes a `What's new?` link and opens the GitHub comparison from the previous release tag to the newly installed tag.

## Last.fm

- With Last.fm enabled, play a likely song longer than 30 seconds.
- Confirm the Last.fm link/action appears for valid track metadata.
- If scrobbling is enabled, confirm now-playing/scrobble status does not report repeated failures.
- Play an ad, podcast, very short clip, or idle state and confirm it is not treated as a scrobbleable song.
- With Last.fm enabled and an API key Last.fm rejects, play a song and confirm the tray menu shows `Last.fm rejected your API key. Check it in Settings.` instead of the now playing line, that clicking it opens Settings, that the `Last.fm` status shows the same warning, and that playback, lyrics, and music information keep working.

## globe

- Run globe locally on port 3000, open Settings → Social, and link through the browser approval page.
- Confirm the linked name, username, avatar, and CD count update without restarting Mystral.
- Burn once with automatic sharing off: the completion popup must offer `Share to globe`, and its status modal must move from progress to success.
- Confirm the post-share confirmation uses the mail icon and its `View your post on globe` link (on its own line) opens the burned-CD post via `/users/<name>?post=<id>`.
- Burn once with automatic sharing on: the same share progress modal must appear, and the completion popup must say `Successfully burned and shared to your globe profile!` only after the server accepted it.
- On globe, watch the profile's `my CD collection` sidebar while sharing and deleting a burned-CD post; confirm it updates without a page refresh.
- Stop globe or force the burn endpoint to fail, burn with automatic sharing on, and confirm the popup reports the failure and offers Retry.
- Stop globe while linked and confirm the Social profile frame transitions to its offline presence and the tray menu shows `globe is offline` (clicking it opens Settings → Social); restart globe and confirm it animates back to online on the next status change.
- Toggle `Send plays to globe` from the tray menu while Settings → Social is open and confirm the checkbox and Social profile frame (green ↔ red) update immediately.
- Restore globe, click Retry, and confirm Mystral validates immediately and resends the same burn instead of waiting for the periodic check.
- Unlink in Mystral and confirm globe rejects the old bearer token, local link state clears, auto-share turns off, and a confirmation appears.
- Link again, unlink from globe's web settings, and confirm Mystral warns once on the next status check and disables globe controls.
- Cancel a browser approval and confirm Mystral exits the waiting state and reports the cancellation.
- Open globe's Mystral connection page while unlinked, click `open Mystral to link`, and confirm Settings → Social opens and linking starts automatically.
- Open `mystral-dev://settings/social` and confirm an existing process is activated rather than starting a second instance.
- Confirm globe shows the burned-CD wall post and jewel-case collection entry with the same metadata/card styling as Last.fm music posts.

## Installer

- Build the release folder output.
- Run `installer\Build-Installer.ps1`.
- Install the generated setup executable.
- Launch Mystral from the installed shortcut or install location.
- Confirm resources load: icon, artwork placeholder, buttons, busy animation, and sounds.
- Open `mystral://settings/social` and confirm the installed production app opens Settings → Social and begins linking when no account is linked.
- Uninstall and confirm the app is removed cleanly.

## Pass Criteria

- No crashes.
- No stuck tray process after exit.
- Settings persist across restart.
- Media controls match the active Windows media session.
- Lyrics, MusicBrainz, and Last.fm failures degrade to readable UI states.
- Installer creates a launchable app with expected resources.
