using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wpf = System.Windows.Controls;
using Mystral.Controls;
using Mystral.Models;
using Mystral.Parsing;
using Mystral.Services;
using Mystral.Views;
using static Mystral.Tests.Samples;

namespace Mystral.Tests;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var tests = new (string Name, Action Test)[]
        {
            ("language packs cover English, preserve arguments, and fall back safely", LanguageTests.CheckPacks),
            ("YouTube results require a strong match and rank explicit versions", DownloadTests.Matches),
            ("downloads preserve combined artist and album and reject unrelated releases", DownloadTests.Album),
            ("downloads gate tools, restrict audio and preserve existing files", DownloadTests.Audio),
            ("downloads keep lyrics on release misses and skip Turbo duplicates", DownloadTests.Fetch),
            ("download windows and pill support lookup without a downloader", DownloadTests.Windows),
            ("LRC parser handles empty, invalid, repeated, and ordered lines", LrcParserTests.ParseCoversImportantCases),
            ("LRC parser splits background vocals and reads enhanced word timing", LrcParserTests.ParseSplitsBackgroundVocalsAndWordTiming),
            ("LRC parser and vocal resolver classify multi-singer alignment safely", LrcParserTests.ParseDetectsMultiSingerVocalAlignment),
            ("LyricsPlus parser reads multi-singer agents, syllables, and background vocals", LrcParserTests.LyricsPlusParsesMultiSingerWordTimingAndBackgroundVocals),
            ("karaoke timing fills word by word only from real word timing", LrcParserTests.KaraokeTimingUsesOnlyRealWordTiming),
            ("karaoke lyric rows align primary vocals left and secondary vocals right", LrcParserTests.KaraokeRowAlignsPrimaryLeftAndSecondaryRight),
            ("metadata cleaner normalizes media snapshots and rejects non-songs", LastFmMetadataCleanerTests.CleansAndClassifiesTracks),
            ("scrobbling preferences persist and control credits, albums and wait time", ScrobblingTests.Preferences),
            ("Apple scrobble duration requires a matching song and falls back on errors", ScrobblingTests.Duration),
            ("settings service protects and migrates Last.fm credentials", AppSettingsServiceTests.ProtectsMigratesNormalizesAndFallsBack),
            ("DPAPI store protects current-user credentials at rest", DpapiCredentialStoreTests.ProtectsRoundTripsAndDeletes),
            ("desktop activation accepts only the environment-specific Social route", DesktopActivationServiceTests.ValidatesProtocolRoute),
            ("Globe service links, refreshes profiles, shares idempotently, and unlinks", GlobeConnectionServiceTests.LinksSharesAndUnlinks),
            ("Globe service detects revoked tokens once and disables sharing", GlobeConnectionServiceTests.DetectsRevocationOnce),
            ("Globe service caches profiles, survives outages, and recovers", GlobeConnectionServiceTests.CachesProfileAndSurvivesOutages),
            ("Globe duplicate burn retries reconcile the live CD total", GlobeConnectionServiceTests.ReconcilesDuplicateBurnCount),
            ("Globe linking distinguishes browser cancellation", GlobeConnectionServiceTests.DetectsBrowserCancellation),
            ("Globe linking retains protected tokens until acknowledgement recovers", GlobeConnectionServiceTests.RecoversPendingAcknowledgement),
            ("Globe missing claim and revoke endpoints fail safely", GlobeConnectionServiceTests.TreatsMissingEndpointsAsFailures),
            ("Globe avatar dimensions reject oversized and extreme inputs", GlobeConnectionServiceTests.ValidatesAvatarDimensions),
            ("Globe song posts send track metadata, privacy, and preserve links on restrictions", GlobeConnectionServiceTests.PostsSongsWithPrivacyAndHandlesRestrictions),
            ("Globe track info and ratings fetch charts, submit or clear stars, and honor restrictions", GlobeConnectionServiceTests.FetchesTrackInfoRatesAndHandlesRestrictions),
            ("Globe music info and ratings support artist, album, and track with per-entity restrictions", GlobeConnectionServiceTests.FetchesMusicInfoAndRatesArtistAlbumAndTrack),
            ("player resize preserves the outgoing layout and cover position across intermediate frames", PlayerMotionTests.HoldsLayoutDuringResize),
            ("player motion starts at the rendered cover and reverses without resizing layout", PlayerMotionTests.ReversesInPlace),
            ("resize bitmap preserves artwork on screen when growing or cropping a window", PlayerMotionTests.ResizesWithArtwork),
            ("information leaves the thumbnail and compact glass aligned at either rail width", PlayerMotionTests.AlignsInformationCard),
            ("regular lyrics layout anchors the shared card and fits the work area", PlaybackPillTests.RegularLyricsLayout),
            ("lyrics glow and highlight extend past both text edges in every player view", PlaybackPillTests.LyricsGlow),
            ("playback pill centers transport and reflects available media commands", PlaybackPillTests.RendersSessionStateAndCentersTransport),
            ("playback accent recolors blue while preserving gloss, transparency and mute red", PlaybackPillTests.TintsBlueControls),
            ("WMP star sprites slice frames, quantize averages, and drive interactive rating charts", WmpStarRatingTests.MapsSpritesQuantizesAveragesAndHandlesInteraction),
            ("local scrobble cache adds, removes, caps, and tolerates corrupt files", LocalScrobbleCacheServiceTests.ManagesHistory),
            ("media timeline projects source anchors and reconciles stale seeks", PlaybackTimelineStabilizerTests.StabilizesSourceUpdatesAndSeeks),
            ("media timeline prevents pause-resume leaps, stale-timestamp drift, and track carryover", PlaybackTimelineStabilizerTests.PreventsDriftOnPauseResumeStaleTimestampsAndTrackChanges),
            ("lyrics service exact-matches, searches, ranks, parses, and caches results", LyricsServiceTests.FetchesExactOrBestLyricsAndCaches),
            ("lyrics service normalizes Apple Music media-session metadata", LyricsServiceTests.NormalizesAppleMusicMetadata),
            ("lyrics service prefers confident multi-singer LyricsPlus results and falls back to LRCLIB", LyricsServiceTests.PrefersMultiSingerLyricsPlusAndFallsBackToLrclib),
            ("lyrics service honors explicit player/burn provider selections and Auto duration bounds", LyricsServiceTests.HonorsPlayerAndBurnProviderSelections),
            ("animated artwork parses playlists, prefers H.264, and keys by album", AnimatedArtworkServiceTests.ParsesPlaylistsAndKeys),
            ("Last.fm service validates, fetches, scrobbles, signs, and caches", LastFmServiceTests.UsesLastFmApiSafely),
            ("Last.fm service stops asking once Last.fm rejects the API key", LastFmServiceTests.StopsWhenKeyIsRefused),
            ("globe client sends plays and now playing", GlobeListeningTests.SendsPlaysAndNowPlaying),
            ("globe listen queue keeps plays until globe takes them", GlobeListeningTests.QueueKeepsPlaysUntilGlobeTakesThem),
            ("ListenBrainz client reads server addresses and speaks the API", ListenBrainzTests.ClientSpeaksListenBrainz),
            ("ListenBrainz queue keeps plays until the server takes them", ListenBrainzTests.QueueKeepsPlaysUntilTheServerTakesThem),
            ("ListenBrainz connection connects, sends, and disconnects on a refused token", ListenBrainzTests.ConnectsSendsAndDisconnects),
            ("ListenBrainz connection validates periodically, survives outages, refreshes profile/avatar, and detects revocation", ListenBrainzTests.ValidatesSurvivesOutagesRefreshesProfileAndCachesAvatar),
            ("ListenBrainz connection supports multiple independent servers, per-server toggles, outages, and legacy migration", ListenBrainzTests.SupportsMultipleIndependentServersAndLegacyMigration),
            ("globe API client includes device metadata on link claim, ack, and status requests", GlobeListeningTests.IncludesClientDeviceMetadataOnLinkRequests),
            ("models expose expected defaults and computed properties", ModelTests.DefaultsAndComputedPropertiesAreStable),
            ("artwork tint clamps colors and extracts usable dominant tints", ArtworkTintTests.ColorHelpersAreStable),
            ("theme swatches, color mixer and transparency preserve the selected settings", GlassTransparencyTests.ThemeEditorSelections),
            ("glass transparency scales backing, scrims, overlays, and MusicInfoPanel brushes safely", GlassTransparencyTests.ScalesLayersAndUpdatesPanelBrushes),
            ("track-change artwork waits for a settled cover before replacing the outgoing one", ArtworkLoadingPolicyTests.WaitsForSettledCover),
            ("app volume matches every audio session of the media session's app", AppAudioSessionMatcherTests.MatchesSessionsOfTheSameApp),
            ("media source lock persists, normalizes, and compares selected apps cleanly", MediaSourceFilterTests.PersistsNormalizesAndComparesSettings),
            ("media source lock matches app rules and selects the best open session", MediaSourceFilterTests.MatchesRulesAndSelectsBestSession),
            ("media app discovery merges media sessions, audio apps, and saved rules", MediaSourceFilterTests.MergesAndRanksDiscoveredApps),
            ("paused lyrics gray the active row and dim the rest", LyricPlaybackDimmingTests.GraysOnlyWhilePaused),
            ("lyric offset store persists offsets, parses inputs, and applies timeline math", LyricOffsetStoreTests.PersistsOffsetsParsesInputsAndAppliesTimelineMath),
            ("marquee scroll policy plans continuous loop motion, edge fades, and smooth returns", MarqueeScrollPolicyTests.PlansLoopMotionFadeAndReturns),
            ("marquee text measures truncation, inherits typography, loops, returns, and resets cleanly", MarqueeScrollPolicyTests.ControlTracksTruncationLoopAndReset),
            ("CD artwork compositor masks and blends the Photoshop layer stack", CdArtworkComposerTests.ComposesMaskedLayerStack),
            ("artwork loader validates decoded image content instead of extensions", ImageArtworkLoaderTests.ValidatesDecodedImageContent),
            ("MusicBrainz maps the best recording, release, cover, and medium artwork", MusicBrainzServiceTests.MapsRecordingAndArtworkResponses),
            ("MusicBrainz maps fast track information with stable entity IDs", MusicBrainzServiceTests.MapsTrackInformation),
            ("online cover art needs the playing album and artist, not a compilation, remake, or namesake", MusicBrainzServiceTests.OnlineCoverArtRequiresMatchingRelease),
            ("MusicBrainz recovers featured-credit and punctuation metadata variants", MusicBrainzServiceTests.RecoversCommonMetadataVariants),
            ("MusicBrainz finds historical credits after an artist rename", MusicBrainzServiceTests.FindsHistoricalCreditAfterArtistRename),
            ("MusicBrainz rejects mismatched titles and checks lower-ranked candidates", MusicBrainzServiceTests.ChoosesConfidentRecordingCandidate),
            ("MusicBrainz maps artist details by MBID", MusicBrainzServiceTests.MapsArtistInformation),
            ("MusicBrainz maps recording credits, works, artist relations, discography, and curated links", MusicBrainzServiceTests.MapsRecordingDetailsAndArtistRelations),
            ("artist artwork resolves trusted Commons photos and caches them", ArtistArtworkServiceTests.ResolvesTrustedCommonsArtwork),
            ("artist artwork rejects unsafe URLs and invalid responses", ArtistArtworkServiceTests.RejectsUnsafeAndInvalidResponses),
            ("artist artwork falls back to the Wikidata P18 image", ArtistArtworkServiceTests.FallsBackToWikidataImage),
            ("artist artwork parses Wikidata IDs and P18 claims safely", ArtistArtworkServiceTests.ParsesWikidataInputsSafely),
            ("artist artwork resolves photo galleries, filters category noise, and fetches large previews", ArtistArtworkServiceTests.ResolvesGalleryAndFiltersCategoryPhotos),
            ("Wikimedia summary service fetches Wikipedia and Wikidata metadata safely", WikimediaSummaryServiceTests.FetchesWikipediaAndWikidataSummariesSafely),
            ("music info links validate HTTPS addresses and link descriptions safely", MusicInfoLinksTests.ValidatesUrlsAndLinksDescriptionEntitiesSafely),
            ("Last.fm optional enrichments parse stats, bios, similar artists, and honor configuration", LastFmEnrichmentTests.FetchesOptionalEnrichmentsSafely),
            ("MusicBrainz maps release details, tracks, labels, genres, and cover art", MusicBrainzServiceTests.MapsAlbumInformation),
            ("MusicBrainz retries transient API and transport failures", MusicBrainzServiceTests.RetriesTransientApiFailures),
            ("music information failures keep accurate retry states", MusicBrainzServiceTests.ClassifiesLookupFailures),
            ("MusicBrainz retries transient artwork responses and gives up gracefully", MusicBrainzServiceTests.RetriesTransientArtworkResponses),
            ("MusicBrainz enforces artwork hosts, redirect limits, and size bounds", MusicBrainzServiceTests.EnforcesArtworkBoundaries),
            ("MusicBrainz reports artwork outcomes and records failure diagnostics", MusicBrainzServiceTests.ReportsArtworkOutcomesAndDiagnostics),
            ("artwork diagnostics write a bounded, rotating, failure-tolerant log", ArtworkDiagnosticsTests.WritesAndRotatesBoundedLog),
            ("GitHub update links compare valid release tags safely", GitHubReleaseLinksTests.BuildsSafeCompareUris),
            ("update failures distinguish stages, temporary errors and canceled elevation", UpdateDownloadTests.FailureStates),
            ("automatic updates persist only verified releases and honor opt-outs", UpdateDownloadTests.AutomaticUpdates),
            ("Last.fm recovery fires once per outage", UpdateDownloadTests.LastFmRecovery),
            ("update downloads reject interrupted files and preserve useful failure causes", UpdateDownloadTests.ValidatesInterruptedDownloadsAndFailureMessages),
            ("burn lyric fetches replace definitive results and preserve service failures", BurnLyricsFetchTests.ReplacesDefinitiveResultsAndPreservesFailures),
            ("burn metadata validates bounded fields and creates safe title filenames", BurnMetadataValidationTests.ValidatesFieldsAndSuggestedFileNames),
            ("CD burn preserves track order, artwork exceptions, ratings and sources", AudioTagServiceTests.BurnsDisc),
            ("CD editor customizes columns, bounds panes, orders tracks, rates rows and gates artwork editing", AudioTagServiceTests.EditsDisc),
            ("burn covers crop to the visible square and save to the copy only", AudioTagServiceTests.CropsCovers),
            ("automatic burn fetch respects missing fields and disc numbering", AudioTagServiceTests.MergesLookup),
            ("audio burning reads headers and saves metadata to a separate WAV copy", AudioTagServiceTests.ReadsAndSavesMetadataWithoutTouchingSource),
            ("Discord Rich Presence settings validate application IDs and persist cleanly", DiscordRichPresenceTests.PersistsAndValidatesSettings),
            ("MusicBrainz online cover art captures final redirected HTTPS URLs", DiscordRichPresenceTests.ResolvesMusicBrainzFinalOnlineCoverUrls),
            ("iTunes cover art matches strictly, upgrades URLs, downloads bytes, and caches", ItunesCoverArtServiceTests.MatchesUpgradesDownloadsAndCaches),
            ("iTunes artist catalog resolves top 10 songs, deduplicates albums, and sorts by popularity or date", ItunesCoverArtServiceTests.ResolvesArtistCatalogTopSongsAndSortableAlbums),
            ("classical composer resolver substitutes composer only for classical tracks", ClassicalComposerResolverTests.ResolvesComposerOnlyForClassicalTracks),
            ("Discord IPC client handles handshake, pings, SET_ACTIVITY, clear, and errors", DiscordRichPresenceTests.IpcClientHandlesHandshakeActivityPingAndErrors),
            ("Discord Rich Presence broadcasts, resolves enrichments, handles seeks, and clears on pause", DiscordRichPresenceTests.ServiceBroadcastsClearsOnPauseAndResolvesEnrichments),
            ("Discord Application ID HTTP validation classifies valid, invalid, and unavailable responses", DiscordRichPresenceTests.HttpApplicationValidatorClassifiesValidInvalidAndUnavailable),
            ("Discord Rich Presence pauses when Discord is down or App ID is invalid and recovers on recheck", DiscordRichPresenceTests.ServicePausesOnInvalidOrUnavailableAppIdAndRecoversOnRecheck),
            ("taskbar playback buttons hide when idle, track capabilities, and render native themed glyphs", TaskbarPlaybackPolicyTests.MapsStatesAndRendersNativeGlyphs),
            ("glass tool windows enforce non-topmost taskbar defaults, transparency sync, and gallery identity", GlassToolWindowTests.EnforcesSharedToolWindowDefaultsAndSync),
            ("scrobbling server rows render separators only between multiple servers", ScrobblingRowSeparatorTests.SeparatorsAppearOnlyBetweenMultipleServers),
            ("burn lookup builds progressive multi-field queries and validates identifying criteria", BurnPrecisionLookupTests.BuildsProgressiveMultiFieldQueriesAndCriteria),
            ("burn lookup uses year, genre, track number/total, titleless clues, and ISRC fallback", BurnPrecisionLookupTests.UsesAllFieldsForEditionPrecisionTitlelessAndIsrcFallback),
            ("Burn and Download help extract independent CHM guides and track first-time launch silently", HtmlHelpServiceTests.ExtractsBundledChmAndTracksFirstTimeSilently),
            ("asset cache persists envelopes, expires entries, tolerates corruption, and normalizes settings", AssetCacheServiceTests.PersistsExpiresPrunesAndToleratesCorruption),
            ("asset cache enforces LRU storage caps, animated sub-budget, locked-file resilience, and clear hooks", AssetCacheServiceTests.EnforcesStorageLimitsLruAnimatedSubBudgetAndClearHooks),
            ("asset cache persists lyrics, Wikimedia summaries, iTunes assets, and Globe avatars across restarts", AssetCacheServiceTests.PersistsLyricsWikimediaItunesAndGlobeAvatarsAcrossRestarts),
            ("asset cache persists artist photos, MusicBrainz info, animated covers, and deduplicates album covers", AssetCacheServiceTests.PersistsArtistPhotosMusicBrainzAndDeduplicatesAlbumCovers),
            ("loading failures classify warning vs error icons across banners, artwork policy, veils, and asset fetchers", LoadingStatusIconTests.ClassifiesAndAppliesWarningAndErrorIcons)
        };

        var failures = new List<string>();
        foreach (var (name, test) in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception ex)
            {
                failures.Add($"{name}{Environment.NewLine}{ex}");
                Console.WriteLine($"FAIL {name}: {ex.Message}");
            }
        }

        if (failures.Count == 0)
        {
            Console.WriteLine($"{tests.Length} tests passed.");
            return 0;
        }

        Console.Error.WriteLine(string.Join(Environment.NewLine + Environment.NewLine, failures));
        return 1;
    }
}

static class LanguageTests
{
    public static void CheckPacks()
    {
        using var temp = TempDir.Create();
        var path = Path.Combine(temp.Path, "settings.json");
        var credentials = new MemorySecureCredentialStore();
        var service = new AppSettingsService(path, credentials);
        Check.Equal("en", service.Settings.Language);
        service.Save(service.Settings with { Language = "pt-BR" });
        Check.Equal("pt-BR", new AppSettingsService(path, credentials).Settings.Language);

        var folder = Path.Combine(AppContext.BaseDirectory, "Languages");
        Dictionary<string, string> Read(string code)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, code + ".json")));
            return doc.RootElement.GetProperty("Strings").EnumerateObject()
                .ToDictionary(p => p.Name, p => p.Value.GetString()!);
        }

        try
        {
            var english = Read("en");
            foreach (var code in new[] { "en", "es", "fr", "pt-BR", "zh-Hans" })
            {
                Loc.Initialize(code);
                Check.Equal(code, Loc.Resolve(code));
                var strings = Read(code);
                Check.Equal(english.Count, strings.Count);
                foreach (var (key, original) in english)
                {
                    var value = strings[key];
                    Check.True(!string.IsNullOrWhiteSpace(value) && Loc.HasMatchingPlaceholders(original, value),
                        $"Invalid translation in {code} for {key}");
                    Check.Equal(value, Loc.Get(key));
                    System.Text.CompositeFormat.Parse(value);
                }
                var pill = new PlaybackPill();
                Check.Equal(strings["Lyrics"], pill.LyricsButton.ToolTip);
                pill.SetPlaybackState(MediaSnapshot.Empty with { IsPlaying = true });
                Check.Equal(strings["Pause"], pill.PlayPauseButton.ToolTip);
                Check.NotNull(pill.PlayPauseIcon.Source);
            }

            var custom = Path.Combine(temp.Path, "languages");
            Directory.CreateDirectory(custom);
            File.WriteAllText(Path.Combine(custom, "bad.json"), "{");
            File.WriteAllText(Path.Combine(custom, "test.json"), """
                {"Name":"Test","Strings":{"Save":"Keep","Close":" ","SeekPosition":"{9}","TrackPosition":"{1}/{0}"}}
                """);
            Loc.Initialize("TEST", custom);
            Check.Equal("Keep", Loc.Get("Save"));
            Check.Equal("Close", Loc.Get("Close"));
            Check.Equal("Seek: 0:32", Loc.Get("SeekPosition", "0:32"));
            Check.Equal("8/3", Loc.Get("TrackPosition", 3, 8));
            Check.Equal("en", Loc.Resolve("bad"));
            File.WriteAllText(Path.Combine(custom, "es.json"), """
                {"Name":"Español","Strings":{"Save":"Aplicar","SeekPosition":"{0:bad}"}}
                """);
            Loc.Initialize("es", folder, custom);
            Check.Equal("Aplicar", Loc.Get("Save"));
            Check.Equal(Read("es")["Close"], Loc.Get("Close"));
            Check.Equal(Read("es")["SeekPosition"], Loc.Get("SeekPosition"));
            Loc.Initialize("missing", Path.Combine(temp.Path, "missing"));
            Check.Equal("Save", Loc.Get("Save"));
        }
        finally
        {
            Loc.Initialize("en");
        }
    }
}

static class AnimatedArtworkServiceTests
{
    public static void ParsesPlaylistsAndKeys()
    {
        var snapshot = MediaSnapshot.Empty with
        {
            HasSession = true,
            Title = "Sacrifice",
            Artist = " The Weeknd ",
            Album = "Dawn FM"
        };
        Check.Equal("the weeknd|dawn fm", AnimatedArtworkService.CreateArtworkKey(snapshot));
        Check.Equal(string.Empty, AnimatedArtworkService.CreateArtworkKey(snapshot with { Album = " " }));
        Check.Equal(string.Empty, AnimatedArtworkService.CreateArtworkKey(MediaSnapshot.Empty));

        var masterUri = new Uri("https://example.com/artwork/master.m3u8");
        var master = """
            #EXTM3U
            #EXT-X-STREAM-INF:BANDWIDTH=1,CODECS="hvc1.2.20000000.L123.B0",RESOLUTION=768x768
            hevc_768.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=2,CODECS="avc1.640020",RESOLUTION=1080x1080
            avc_1080.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=3,CODECS="avc1.64001f",RESOLUTION=768x768
            avc_768.m3u8
            """;
        var variant = AnimatedArtworkService.SelectStreamVariantUri(master, masterUri);
        Check.Equal("https://example.com/artwork/avc_768.m3u8", variant!.ToString());

        var hevcOnly = """
            #EXTM3U
            #EXT-X-STREAM-INF:BANDWIDTH=1,CODECS="hvc1.2.20000000.L123.B0",RESOLUTION=486x486
            hevc_486.m3u8
            """;
        Check.Equal(
            "https://example.com/artwork/hevc_486.m3u8",
            AnimatedArtworkService.SelectStreamVariantUri(hevcOnly, masterUri)!.ToString());
        Check.True(AnimatedArtworkService.SelectStreamVariantUri("#EXTM3U", masterUri) is null);

        var mediaUri = new Uri("https://example.com/artwork/avc_768.m3u8");
        var media = """
            #EXTM3U
            #EXT-X-TARGETDURATION:3
            #EXT-X-MAP:URI="segment-.mp4",BYTERANGE="897@0"
            #EXTINF:3.00000,
            #EXT-X-BYTERANGE:100@897
            segment-.mp4
            #EXTINF:3.00000,
            #EXT-X-BYTERANGE:100@997
            segment-.mp4
            """;
        var file = AnimatedArtworkService.ResolveSegmentFileUri(media, mediaUri);
        Check.Equal("https://example.com/artwork/segment-.mp4", file!.ToString());

        var multiFile = """
            #EXTM3U
            #EXT-X-MAP:URI="init.mp4"
            #EXTINF:3.00000,
            other-segment.mp4
            """;
        Check.True(AnimatedArtworkService.ResolveSegmentFileUri(multiFile, mediaUri) is null);

        var noMap = """
            #EXTM3U
            #EXTINF:3.00000,
            segment0.ts
            """;
        Check.True(AnimatedArtworkService.ResolveSegmentFileUri(noMap, mediaUri) is null);
    }
}

static class DesktopActivationServiceTests
{
    public static void ValidatesProtocolRoute()
    {
        var scheme = DesktopActivationService.ProtocolScheme;
#if APP_ENVIRONMENT_DEVELOPMENT
        Check.Equal("Development", Mystral.Configuration.AppMetadata.EnvironmentName);
        Check.Equal("mystral-dev", scheme);
        Check.True(DesktopActivationService.CanSelfRegisterProtocol);
#else
        Check.Equal("Production", Mystral.Configuration.AppMetadata.EnvironmentName);
        Check.Equal("mystral", scheme);
        Check.False(DesktopActivationService.CanSelfRegisterProtocol);
#endif
        Check.Equal(
            "\"C:\\Program Files\\Mystral\\Mystral.exe\" \"%1\"",
            DesktopActivationService.BuildProtocolOpenCommand(
                "C:\\Program Files\\Mystral\\Mystral.exe",
                null));
        Check.Equal(
            "\"C:\\Program Files\\dotnet\\dotnet.exe\" exec \"C:\\Dev Builds\\Mystral.dll\" \"%1\"",
            DesktopActivationService.BuildProtocolOpenCommand(
                "C:\\Program Files\\dotnet\\dotnet.exe",
                "C:\\Dev Builds\\Mystral.dll"));
        Check.Null(DesktopActivationService.BuildProtocolOpenCommand(
            "C:\\Program Files\\dotnet\\dotnet.exe",
            null));
        Check.True(DesktopActivationService.IsProtocolRegistrationRequest(
            new[] { DesktopActivationService.RegisterProtocolArgument }));
        Check.True(DesktopActivationService.IsProtocolRegistrationRequest(
            new[] { "--REGISTER-PROTOCOL" }));
        Check.False(DesktopActivationService.IsProtocolRegistrationRequest(Array.Empty<string>()));
        Check.False(DesktopActivationService.IsProtocolRegistrationRequest(
            new[] { DesktopActivationService.RegisterProtocolArgument, "unexpected" }));
        Check.True(DesktopActivationService.IsStartInTrayRequest(
            new[] { DesktopActivationService.StartInTrayArgument }));
        Check.True(DesktopActivationService.IsStartInTrayRequest(
            new[] { "--START-IN-TRAY" }));
        Check.False(DesktopActivationService.IsStartInTrayRequest(Array.Empty<string>()));
        Check.False(DesktopActivationService.IsStartInTrayRequest(
            new[] { DesktopActivationService.StartInTrayArgument, "extra" }));
        Check.Equal(
            "\"C:\\Program Files\\Mystral\\Mystral.exe\" --start-in-tray",
            DesktopActivationService.BuildStartupCommand(
                "C:\\Program Files\\Mystral\\Mystral.exe",
                null,
                startInTray: true));
        Check.Equal(
            "\"C:\\Program Files\\Mystral\\Mystral.exe\"",
            DesktopActivationService.BuildStartupCommand(
                "C:\\Program Files\\Mystral\\Mystral.exe",
                null,
                startInTray: false));
        Check.Equal(
            "\"C:\\Program Files\\dotnet\\dotnet.exe\" exec \"C:\\Dev Builds\\Mystral.dll\" --start-in-tray",
            DesktopActivationService.BuildStartupCommand(
                "C:\\Program Files\\dotnet\\dotnet.exe",
                "C:\\Dev Builds\\Mystral.dll",
                startInTray: true));
        Check.Null(DesktopActivationService.BuildStartupCommand(
            "C:\\Program Files\\dotnet\\dotnet.exe",
            null,
            startInTray: true));
        Check.True(DesktopActivationService.IsSocialSettingsActivation($"{scheme}://settings/social"));
        Check.True(DesktopActivationService.IsSocialSettingsActivation($"{scheme}:///settings/social"));
        Check.False(DesktopActivationService.IsSocialSettingsActivation("activate"));
        Check.False(DesktopActivationService.IsSocialSettingsActivation("https://chat.ponkis.xyz/settings/social"));
        Check.False(DesktopActivationService.IsSocialSettingsActivation($"{scheme}://settings/social?token=never-accept-secrets"));
        Check.False(DesktopActivationService.IsSocialSettingsActivation($"{scheme}://settings/social/extra"));
        Check.False(DesktopActivationService.IsSocialSettingsActivation(
            scheme == "mystral" ? "mystral-dev://settings/social" : "mystral://settings/social"));
        var localGlobe = new Uri("http://localhost:3000/");
        Check.True(Mystral.Configuration.AppMetadata.IsTrustedGlobeAvatarUri(
            new Uri("http://localhost:3000/avatars/user.png"),
            localGlobe));
        Check.False(Mystral.Configuration.AppMetadata.IsTrustedGlobeAvatarUri(
            new Uri("https://untrusted.example/avatar.png"),
            localGlobe));
        Check.False(Mystral.Configuration.AppMetadata.IsTrustedGlobeAvatarUri(
            new Uri("http://user:password@localhost:3000/avatar.png"),
            localGlobe));

        var avatarCdn = Mystral.Configuration.AppMetadata.GlobeAvatarCdnBaseUri;
        Check.NotNull(avatarCdn);
        var cdnAvatar = new Uri(avatarCdn!, "profiles/342_avatar.jpg");
        Check.True(Mystral.Configuration.AppMetadata.IsTrustedGlobeAvatarUri(
            cdnAvatar,
            localGlobe));
        var freshAvatar = Mystral.Views.SettingsWindow.CreateFreshAvatarRequestUri(cdnAvatar);
        Check.Equal(cdnAvatar.GetLeftPart(UriPartial.Path), freshAvatar.GetLeftPart(UriPartial.Path));
        Check.Contains("mystral_refresh=", freshAvatar.Query);
        var signedAvatar = new Uri(cdnAvatar.AbsoluteUri + "?signature=keep-me");
        Check.Equal(
            signedAvatar,
            Mystral.Views.SettingsWindow.CreateFreshAvatarRequestUri(signedAvatar));

        var socialActivation = $"{scheme}://settings/social";
        Check.Equal(
            socialActivation,
            DesktopActivationService.PreferActivation(null, socialActivation));
        Check.Equal(
            socialActivation,
            DesktopActivationService.PreferActivation(socialActivation, DesktopActivationService.ActivateMessage));
        Check.Equal(
            socialActivation,
            DesktopActivationService.PreferActivation(DesktopActivationService.ActivateMessage, socialActivation));
    }
}

static class LrcParserTests
{
    public static void ParseCoversImportantCases()
    {
        Check.Empty(LrcParser.Parse(null));
        Check.Empty(LrcParser.Parse(" \r\n "));

        var lines = LrcParser.Parse("""
            [00:10.50]Second
            [ar:metadata]
            [00:01.00][00:02.25] First 
            [bad]ignored
            [00:02.25]
            [00:02.25]Alpha
            [01:00]Minute
            """);

        Check.Equal(5, lines.Count);
        Check.Equal(TimeSpan.FromSeconds(1), lines[0].Time);
        Check.Equal("First", lines[0].Text);
        Check.Equal(TimeSpan.FromSeconds(2.25), lines[1].Time);
        Check.Equal("Alpha", lines[1].Text);
        Check.Equal(TimeSpan.FromSeconds(2.25), lines[2].Time);
        Check.Equal("First", lines[2].Text);
        Check.Equal(TimeSpan.FromSeconds(10.5), lines[3].Time);
        Check.Equal(TimeSpan.FromMinutes(1), lines[4].Time);
        Check.Equal("First", lines[0].MainText);
        Check.False(lines[0].HasBackground);
        Check.Equal(0, lines[0].Words.Count);
    }

    public static void ParseSplitsBackgroundVocalsAndWordTiming()
    {
        var lines = LrcParser.Parse("""
            [00:05.00]Si no estás perreando con ella, salte (Luny, medio millón de copias obligao)
            [00:06.00]I (oh) want you (yeah)
            [00:07.00](Ooh, ooh)
            [00:10.00]<00:10.00>Hello <00:10.50>big <00:11.00>world<00:12.00>
            [00:20.00]<00:20.00>Lead <00:21.00>line
            [bg: <00:20.50>(echo)<00:21.50>]
            [00:30.00]<00:30.00>Per<00:30.20>rean<00:30.50>do <00:31.00>con
            """);

        Check.Equal(6, lines.Count);
        Check.Equal("Si no estás perreando con ella, salte (Luny, medio millón de copias obligao)", lines[0].Text);
        Check.Equal("Si no estás perreando con ella, salte", lines[0].MainText);
        Check.Equal("Luny, medio millón de copias obligao", lines[0].BackgroundText);

        Check.Equal("I want you", lines[1].MainText);
        Check.Equal("oh yeah", lines[1].BackgroundText);

        Check.Equal("(Ooh, ooh)", lines[2].MainText);
        Check.False(lines[2].HasBackground);

        var hello = lines[3];
        Check.Equal("Hello big world", hello.Text);
        Check.Equal(TimeSpan.FromSeconds(12), hello.End);
        Check.Equal(3, hello.Words.Count);
        Check.Equal("Hello big world", string.Concat(hello.Words.Select(word => word.Text)));
        Check.Equal(TimeSpan.FromSeconds(10.5), hello.Words[1].Start);
        Check.Equal(TimeSpan.FromSeconds(11), hello.Words[1].End);
        Check.Equal(TimeSpan.FromSeconds(12), hello.Words[2].End);

        var lead = lines[4];
        Check.Equal("Lead line", lead.MainText);
        Check.Equal("echo", lead.BackgroundText);
        Check.Equal(1, lead.BackgroundWords.Count);
        Check.Equal(TimeSpan.FromSeconds(20.5), lead.BackgroundWords[0].Start);
        Check.Equal(TimeSpan.FromSeconds(21.5), lead.BackgroundWords[0].End);

        var syllables = lines[5];
        Check.Equal("Perreando con", syllables.MainText);
        Check.Equal(4, syllables.Words.Count);
        Check.Equal("Per", syllables.Words[0].Text);
        Check.Equal("do ", syllables.Words[2].Text);
        Check.True(syllables.Words[3].End > syllables.Words[3].Start, "final word gets an estimated end");
    }

    public static void KaraokeTimingUsesOnlyRealWordTiming()
    {
        var lineTimed = new LyricLine(TimeSpan.FromSeconds(10), "aa bbbb (x)") { MainText = "aa bbbb", BackgroundText = "x" };
        Check.Equal(0, LyricKaraokeTiming.BuildMain(lineTimed).Count);
        Check.Equal(0, LyricKaraokeTiming.BuildBackground(lineTimed).Count);

        var untimed = LyricKaraokeTiming.SplitUntimed("aa  bbbb");
        Check.Equal(2, untimed.Count);
        Check.Equal("aa ", untimed[0].Text);
        Check.Equal("bbbb", untimed[1].Text);

        var phraseTimed = new LyricLine(TimeSpan.FromSeconds(1), "go now")
        {
            Words = [new LyricWord("go now", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2))]
        };
        var split = LyricKaraokeTiming.BuildMain(phraseTimed);
        Check.Equal(2, split.Count);
        Check.Equal("go ", split[0].Text);
        Check.Equal(TimeSpan.FromSeconds(1), split[0].Start);
        Check.Equal(split[0].End, split[1].Start);
        Check.Equal(TimeSpan.FromSeconds(2), split[1].End);

        var word = new LyricWord("go", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        Check.Equal(0.0, LyricKaraokeTiming.GetProgress(word, TimeSpan.FromSeconds(0.5)));
        Check.Equal(0.5, LyricKaraokeTiming.GetProgress(word, TimeSpan.FromSeconds(1.5)));
        Check.Equal(1.0, LyricKaraokeTiming.GetProgress(word, TimeSpan.FromSeconds(3)));
    }

    public static void ParseDetectsMultiSingerVocalAlignment()
    {
        var voiceTagged = LrcParser.Parse("""
            [00:05.00]v2: <00:05.00>Bruno <00:05.50>starts
            [bg: <00:05.80>(ooh)<00:06.20>]
            [00:10.00][v1:] Lady sings
            [00:15.00] [v1000:] Together now
            [00:20.00] [v2000:] Sample line
            [00:25.00] v1 & v2: Both voices
            """);

        Check.Equal(5, voiceTagged.Count);
        Check.Equal("Bruno starts", voiceTagged[0].MainText);
        Check.Equal("ooh", voiceTagged[0].BackgroundText);
        Check.Equal(LyricVocalAlignment.Secondary, voiceTagged[0].Alignment);
        Check.True(voiceTagged[0].IsSecondaryVocal);
        Check.Equal(2, voiceTagged[0].Words.Count);
        Check.Equal(1, voiceTagged[0].BackgroundWords.Count);

        Check.Equal("Lady sings", voiceTagged[1].Text);
        Check.Equal(LyricVocalAlignment.Primary, voiceTagged[1].Alignment);
        Check.Equal("Together now", voiceTagged[2].Text);
        Check.Equal(LyricVocalAlignment.Primary, voiceTagged[2].Alignment);
        Check.Equal("Sample line", voiceTagged[3].Text);
        Check.Equal(LyricVocalAlignment.Secondary, voiceTagged[3].Alignment);
        Check.Equal("Both voices", voiceTagged[4].Text);
        Check.Equal(LyricVocalAlignment.Primary, voiceTagged[4].Alignment);

        // Duet LRC {1} / {2} / {B}
        var braceDuet = LrcParser.Parse("""
            [00:01.00]{1} Left verse
            [00:02.00]{2} Right verse
            [00:03.00]{B} Shared chorus
            """);
        Check.Sequence(
            [LyricVocalAlignment.Primary, LyricVocalAlignment.Secondary, LyricVocalAlignment.Primary],
            braceDuet.Select(line => line.Alignment));
        Check.Sequence(["Left verse", "Right verse", "Shared chorus"], braceDuet.Select(line => line.Text));

        // Guarded M: / F: / D: triggers when multiple distinct markers appear.
        var genderDuet = LrcParser.Parse("""
            [00:01.00]F: First singer
            [00:02.00]M: Second singer
            [00:03.00]D: Both together
            """);
        Check.Sequence(
            [LyricVocalAlignment.Primary, LyricVocalAlignment.Secondary, LyricVocalAlignment.Primary],
            genderDuet.Select(line => line.Alignment));
        Check.Sequence(["First singer", "Second singer", "Both together"], genderDuet.Select(line => line.Text));

        // Single stray single-letter colon or ordinary colon must never be stripped or right-aligned.
        var nonDuet = LrcParser.Parse("""
            [00:01.00]F: single accidental line
            [00:02.00]Time: 2:00 AM
            """);
        Check.Equal("F: single accidental line", nonDuet[0].Text);
        Check.Equal("Time: 2:00 AM", nonDuet[1].Text);
        Check.True(nonDuet.All(line => !line.IsSecondaryVocal));

        // Lone mislabeled v2-only song stays left-aligned rather than right-aligning the whole track.
        var loneSecondary = LrcParser.Parse("""
            [00:01.00]v2: Only singer line one
            [00:02.00]v2: Only singer line two
            """);
        Check.True(loneSecondary.All(line => line.Alignment == LyricVocalAlignment.Primary));

        // Real Apple Music agent layouts via LyricVocalAlignmentResolver.
        var shallowTypes = new Dictionary<string, string?>
        {
            ["v1"] = "person",
            ["v2"] = "person",
            ["v3"] = "group"
        };
        Check.Sequence(
            [LyricVocalAlignment.Primary, LyricVocalAlignment.Secondary, LyricVocalAlignment.Primary],
            LyricVocalAlignmentResolver.Resolve(["v1", "v2", "v3"], shallowTypes));

        var lutherTypes = new Dictionary<string, string?>
        {
            ["v1"] = "person",
            ["v2"] = "person",
            ["v1000"] = "group",
            ["v2000"] = "other"
        };
        Check.Sequence(
            [LyricVocalAlignment.Secondary, LyricVocalAlignment.Primary, LyricVocalAlignment.Secondary, LyricVocalAlignment.Primary],
            LyricVocalAlignmentResolver.Resolve(["v2000", "v1", "v2", "v1000"], lutherTypes));

        var bangBangTypes = new Dictionary<string, string?>
        {
            ["v2"] = "person",
            ["v3"] = "person",
            ["v4"] = "group"
        };
        Check.Sequence(
            [LyricVocalAlignment.Primary, LyricVocalAlignment.Secondary, LyricVocalAlignment.Secondary],
            LyricVocalAlignmentResolver.Resolve(["v4", "v2", "v3"], bangBangTypes));

        // Unanchored v2 + v3 person duet promotes first singer to Primary and second to Secondary.
        var noV1Types = new Dictionary<string, string?>
        {
            ["v2"] = "person",
            ["v3"] = "person"
        };
        Check.Sequence(
            [LyricVocalAlignment.Primary, LyricVocalAlignment.Secondary],
            LyricVocalAlignmentResolver.Resolve(["v2", "v3"], noV1Types));
    }

    public static void LyricsPlusParsesMultiSingerWordTimingAndBackgroundVocals()
    {
        var json = """
            {
              "type": "Word",
              "metadata": {
                "source": "Apple",
                "title": "APT.",
                "artist": "ROSÉ, Bruno Mars",
                "album": "rosie",
                "totalDuration": "2:49.917",
                "agents": {
                  "v1": { "type": "person", "name": "", "alias": "v1" },
                  "v2": { "type": "person", "name": "", "alias": "v2" },
                  "v1000": { "type": "group", "name": "", "alias": "v1000" }
                }
              },
              "lyrics": [
                {
                  "time": 22929,
                  "duration": 2957,
                  "text": "I'm tryna kiss your lips for real (Uh-huh, uh-huh)",
                  "syllabus": [
                    { "time": 22929, "duration": 248, "text": "I'm " },
                    { "time": 23177, "duration": 344, "text": "tryna " },
                    { "time": 23521, "duration": 208, "text": "ro" },
                    { "time": 23729, "duration": 232, "text": "mance " },
                    { "time": 24955, "duration": 230, "text": "(Uh-", "isBackground": true },
                    { "time": 25185, "duration": 217, "text": "huh)", "isBackground": true }
                  ],
                  "element": { "key": "L1", "singer": "v1" }
                },
                {
                  "time": 57787,
                  "duration": 3000,
                  "text": "Turn this party into a club (yeah)",
                  "syllabus": [
                    { "time": 57787, "duration": 500, "text": "Turn " },
                    { "time": 58287, "duration": 500, "text": "up " },
                    { "time": 58787, "duration": 500, "text": "(yeah)" }
                  ],
                  "element": { "key": "L2", "singer": "v2" }
                },
                {
                  "time": 62000,
                  "duration": 2000,
                  "text": "Hold on, hold on",
                  "syllabus": [],
                  "element": { "key": "L3", "singer": "v1000" }
                }
              ]
            }
            """;

        var parsed = LyricsPlusParser.Parse(json);
        Check.NotNull(parsed);
        Check.Equal("LyricsPlus (Apple Music)", parsed!.SourceName);
        Check.Equal("APT.", parsed.Title);
        Check.Equal("ROSÉ, Bruno Mars", parsed.Artist);
        Check.True(Math.Abs(parsed.DurationSeconds - 169.917) < 0.01);
        Check.Equal(3, parsed.Lines.Count);

        var lead = parsed.Lines[0];
        Check.Equal(LyricVocalAlignment.Primary, lead.Alignment);
        Check.Equal("I'm tryna romance", lead.MainText);
        Check.Equal("Uh-huh", lead.BackgroundText);
        Check.Equal(4, lead.Words.Count);
        Check.Equal("ro", lead.Words[2].Text);
        Check.Equal("mance", lead.Words[3].Text);
        Check.Equal(2, lead.BackgroundWords.Count);
        Check.Equal("Uh-", lead.BackgroundWords[0].Text);
        Check.Equal("huh", lead.BackgroundWords[1].Text);

        var secondary = parsed.Lines[1];
        Check.Equal(LyricVocalAlignment.Secondary, secondary.Alignment);
        Check.Equal("Turn up", secondary.MainText);
        Check.Equal("yeah", secondary.BackgroundText);
        Check.Equal(2, secondary.Words.Count);
        Check.Equal(1, secondary.BackgroundWords.Count);

        var group = parsed.Lines[2];
        Check.Equal(LyricVocalAlignment.Primary, group.Alignment);
        Check.Equal("Hold on, hold on", group.MainText);
        Check.Equal(0, group.Words.Count);

        Check.True(parsed.SyncedLrcText.Contains("[00:22.93]", StringComparison.Ordinal));
        Check.True(parsed.PlainText.Contains("Hold on, hold on", StringComparison.Ordinal));

        // Static / invalid / unsynced payloads are rejected cleanly.
        Check.Null(LyricsPlusParser.Parse("not json"));
        Check.Null(LyricsPlusParser.Parse("""{"type":"Static","lyrics":[{"time":0,"text":"Plain"}]}"""));
        Check.Null(LyricsPlusParser.Parse("""{"type":"Line","lyrics":[{"time":0,"text":"A"},{"time":0,"text":"B"}]}"""));
    }

    public static void KaraokeRowAlignsPrimaryLeftAndSecondaryRight()
    {
        var primaryLine = new LyricLine(TimeSpan.FromSeconds(1), "Hello world (ooh)")
        {
            MainText = "Hello world",
            BackgroundText = "ooh",
            Alignment = LyricVocalAlignment.Primary
        };
        var secondaryLine = new LyricLine(TimeSpan.FromSeconds(4), "Right side (yeah)")
        {
            MainText = "Right side",
            BackgroundText = "yeah",
            Alignment = LyricVocalAlignment.Secondary
        };

        var baseMargin = new System.Windows.Thickness(6, 13, 4, 13);
        var (soloContent, _, soloKaraoke) = MainWindow.CreateKaraokeLyricContent(
            primaryLine, 22, 0.3, baseMargin, Colors.White, duetOppositeInset: 0);
        Check.Equal(System.Windows.TextAlignment.Left, soloKaraoke.Main.Base.TextAlignment);
        Check.Equal(System.Windows.TextAlignment.Left, soloKaraoke.Main.Overlay.TextAlignment);
        Check.Equal(System.Windows.TextAlignment.Left, soloKaraoke.Background!.Base.TextAlignment);
        Check.Equal(baseMargin, soloContent.Margin);

        var (duetPrimaryContent, _, duetPrimaryKaraoke) = MainWindow.CreateKaraokeLyricContent(
            primaryLine, 22, 0.3, baseMargin, Colors.White, duetOppositeInset: 28);
        Check.Equal(System.Windows.TextAlignment.Left, duetPrimaryKaraoke.Main.Base.TextAlignment);
        Check.Equal(System.Windows.TextAlignment.Left, duetPrimaryKaraoke.Main.Overlay.TextAlignment);
        Check.Equal(6.0, duetPrimaryContent.Margin.Left);
        Check.Equal(32.0, duetPrimaryContent.Margin.Right);

        var (duetSecondaryContent, _, duetSecondaryKaraoke) = MainWindow.CreateKaraokeLyricContent(
            secondaryLine, 22, 0.3, baseMargin, Colors.White, duetOppositeInset: 28);
        Check.Equal(System.Windows.TextAlignment.Right, duetSecondaryKaraoke.Main.Base.TextAlignment);
        Check.Equal(System.Windows.TextAlignment.Right, duetSecondaryKaraoke.Main.Overlay.TextAlignment);
        Check.Equal(System.Windows.TextAlignment.Right, duetSecondaryKaraoke.Background!.Base.TextAlignment);
        Check.Equal(System.Windows.TextAlignment.Right, duetSecondaryKaraoke.Background.Overlay.TextAlignment);
        Check.Equal(34.0, duetSecondaryContent.Margin.Left);
        Check.Equal(4.0, duetSecondaryContent.Margin.Right);
    }
}

static class LastFmMetadataCleanerTests
{
    public static void CleansAndClassifiesTracks()
    {
        Check.Equal("Song", LastFmMetadataCleaner.CleanTrackName("  Song   (Official Music Video) - YouTube "));
        Check.Equal("Album", LastFmMetadataCleaner.CleanAlbumName(" Album [HD] "));
        Check.Equal("Artist", LastFmMetadataCleaner.CleanArtistName("Artist - Album", "Album"));
        Check.Equal("Artist", LastFmMetadataCleaner.CleanArtistName("Artist -- Album"));

        var split = LastFmMetadataCleaner.CreateQuery(Snapshot(title: "Artist - Song (Official Audio)", artist: "", album: " Album "));
        Check.Equal("Artist", split.ArtistName);
        Check.Equal("Song", split.TrackName);
        Check.Equal("Album", split.AlbumName);

        Check.False(LastFmMetadataCleaner.IsLikelySong(MediaSnapshot.Empty, split, out var reason));
        Check.Equal("idle", reason);

        Check.False(LastFmMetadataCleaner.IsLikelySong(Snapshot(title: "Song", artist: "", duration: TimeSpan.FromMinutes(3)), new("", "", ""), out reason));
        Check.Equal("missing artist or title", reason);

        Check.False(LastFmMetadataCleaner.IsLikelySong(Snapshot(duration: TimeSpan.FromSeconds(29)), new("Song", "Artist", ""), out reason));
        Check.Equal("too short", reason);

        Check.False(LastFmMetadataCleaner.IsLikelySong(Snapshot(title: "Advertisement"), new("Advertisement", "Station", ""), out reason));
        Check.Equal("not a song", reason);

        Check.True(LastFmMetadataCleaner.IsLikelySong(Snapshot(), new("Song", "Artist", "Album"), out reason));
        Check.Equal("", reason);
    }
}

static class ScrobblingTests
{
    public static void Preferences()
    {
        using var temp = TempDir.Create();
        var path = Path.Combine(temp.Path, "settings.json");
        var store = new MemorySecureCredentialStore();
        File.WriteAllText(path, "{}");
        var service = new AppSettingsService(path, store);
        var defaults = service.Settings.Scrobbling;
        Check.True(defaults.CleanAlbumName);
        Check.True(defaults.UseAppleMusicDuration);
        Check.False(defaults.FirstArtistOnly);
        Check.Equal(240, defaults.MaximumWaitSeconds);
        var custom = new ScrobblingSettings
        {
            CleanAlbumName = false,
            FirstArtistOnly = true,
            UseAppleMusicDuration = false,
            MaximumWaitSeconds = 90
        };
        service.Save(service.Settings with { Scrobbling = custom });
        Check.Equal(custom, new AppSettingsService(path, store).Settings.Scrobbling);
        Check.False((custom with { MaximumWaitSeconds = -1 }).IsValid);
        File.WriteAllText(path, """{"Scrobbling":{"MaximumWaitSeconds":0,"FirstArtistOnly":true}}""");
        var repaired = new AppSettingsService(path, store).Settings.Scrobbling;
        Check.True(repaired.FirstArtistOnly);
        Check.Equal(240, repaired.MaximumWaitSeconds);

        var track = Track() with { ArtistName = "Lead, Guest feat. Another", AlbumName = "First - Single" };
        var clean = ScrobblingPolicy.PrepareTrack(track, defaults, default, null);
        Check.Equal("First", clean.AlbumName);
        Check.Equal(track.ArtistName, clean.ArtistName);
        var lead = ScrobblingPolicy.PrepareTrack(track, custom, default, null);
        Check.Equal("Lead", lead.ArtistName);
        Check.Equal(track.AlbumName, lead.AlbumName);
        foreach (var album in new[] { "First – EP", "First (single)", "First [EP]" })
            Check.Equal("First", ScrobblingPolicy.PrepareTrack(track with { AlbumName = album }, defaults, default, null).AlbumName);
        foreach (var album in new[] { "The Single", "First (Deluxe)", "EP", "Single - Live" })
            Check.Equal(album, ScrobblingPolicy.PrepareTrack(track with { AlbumName = album }, defaults, default, null).AlbumName);
        foreach (var credits in new[] { "Lead & Guest", "Lead (feat. Guest)", "Lead;Guest", "Lead x Guest", "Lead / Guest" })
            Check.Equal("Lead", ScrobblingPolicy.FirstArtist(credits));
        Check.Equal("AC/DC", ScrobblingPolicy.FirstArtist("AC/DC"));
        Check.Equal(TimeSpan.FromSeconds(240), ScrobblingPolicy.Threshold(TimeSpan.FromMinutes(10), defaults));
        Check.Equal(TimeSpan.FromSeconds(90), ScrobblingPolicy.Threshold(TimeSpan.FromMinutes(10), custom));
        Check.Equal(TimeSpan.FromSeconds(61.5), ScrobblingPolicy.Threshold(track.Duration, custom));
    }

    public static void Duration()
    {
        using var client = new HttpClient(new FakeHttpMessageHandler(request =>
        {
            Check.Equal("itunes.apple.com", request.RequestUri!.Host);
            return Json(new { results = new[]
            {
                new { wrapperType = "track", kind = "song", trackName = "Song", artistName = "Other", trackTimeMillis = 190000 },
                new { wrapperType = "track", kind = "song", trackName = "Song (Live)", artistName = "Artist", trackTimeMillis = 175000 },
                new { wrapperType = "track", kind = "song", trackName = "Song", artistName = "Artist", trackTimeMillis = 0 },
                new { wrapperType = "track", kind = "song", trackName = "Song", artistName = "Artist", trackTimeMillis = 174500 }
            } });
        }));
        using var service = new ItunesCoverArtService(client);
        var query = new LastFmTrackQuery("Song", "Artist", "");
        var player = TimeSpan.FromSeconds(175);
        var apple = service.FetchTrackDurationAsync(query, player, default).GetAwaiter().GetResult();
        Check.Equal(TimeSpan.FromMilliseconds(174500), apple);
        Check.True(service.FetchTrackDurationAsync(query with { TrackName = "Missing" }, player, default).GetAwaiter().GetResult() is null);
        using var brokenClient = new HttpClient(new FakeHttpMessageHandler(_ => JsonText("{")));
        using var brokenService = new ItunesCoverArtService(brokenClient);
        Check.True(brokenService.FetchTrackDurationAsync(query, player, default).GetAwaiter().GetResult() is null);

        var defaults = new ScrobblingSettings();
        var track = Track();
        Check.Equal(apple, ScrobblingPolicy.PrepareTrack(track, defaults, player, apple).Duration);
        Check.Equal(track.Duration, ScrobblingPolicy.PrepareTrack(track, defaults, player, null).Duration);
        Check.Equal(track.Duration, ScrobblingPolicy.PrepareTrack(track, defaults with { UseAppleMusicDuration = false }, player, apple).Duration);
        Check.Equal(player, ScrobblingPolicy.PrepareTrack(track with { Duration = default }, defaults, player, null).Duration);
    }
}

static class AppSettingsServiceTests
{
    public static void ProtectsMigratesNormalizesAndFallsBack()
    {
        using var temp = TempDir.Create();
        var path = Path.Combine(temp.Path, "settings.json");
        var credentialStore = new MemorySecureCredentialStore();
        var service = new AppSettingsService(path, credentialStore);
        var changed = 0;
        service.SettingsChanged += (_, _) => changed++;

        service.Save(new AppSettings
        {
            LastFm = new LastFmCredentials
            {
                Enabled = true,
                ApiKey = " key ",
                ApiSecret = " secret ",
                Username = " user ",
                Password = " pass ",
                ScrobblingEnabled = true
            },
            Behavior = new BehaviorSettings
            {
                AlwaysOnTop = false,
                ShowLyricOffsetOverlay = true,
                BurnLyricsProvider = BurnLyricsProvider.Lrclib
            },
            Appearance = new AppearanceSettings
            {
                PlayerThemeColor = "  #a1b2c3  ",
                EnableTransparency = false,
                GlassTransparency = 78,
                TintPlaybackControls = true,
                CompactSideActionButtons = true
            },
            Social = new SocialSettings
            {
                IsAccountLinked = true,
                AutomaticallyShareBurns = true
            }
        });

        Check.Equal(1, changed);
        Check.Equal("key", service.Settings.LastFm.ApiKey);
        Check.Equal("secret", service.Settings.LastFm.ApiSecret);
        Check.Equal("user", service.Settings.LastFm.Username);
        Check.Equal(" pass ", service.Settings.LastFm.Password);
        Check.False(service.Settings.Behavior.AlwaysOnTop);
        Check.True(service.Settings.Behavior.ShowLyricOffsetOverlay);
        Check.Equal(BurnLyricsProvider.Lrclib, service.Settings.Behavior.BurnLyricsProvider);
        Check.Equal("#A1B2C3", service.Settings.Appearance.PlayerThemeColor);
        Check.Equal(78, service.Settings.Appearance.GlassTransparency);
        Check.True(service.Settings.Appearance.TintPlaybackControls);
        Check.True(service.Settings.Appearance.CompactSideActionButtons);
        Check.True(service.Settings.Social.IsAccountLinked);
        Check.True(service.Settings.Social.AutomaticallyShareBurns);

        var persistedJson = File.ReadAllText(path);
        Check.False(persistedJson.Contains("ApiKey", StringComparison.Ordinal));
        Check.False(persistedJson.Contains("ApiSecret", StringComparison.Ordinal));
        Check.False(persistedJson.Contains("Username", StringComparison.Ordinal));
        Check.False(persistedJson.Contains("Password", StringComparison.Ordinal));
        Check.False(persistedJson.Contains("secret", StringComparison.Ordinal));
        Check.False(persistedJson.Contains(" pass ", StringComparison.Ordinal));

        var reloaded = new AppSettingsService(path, credentialStore);
        Check.True(reloaded.Settings.LastFm.IsConfigured);
        Check.False(reloaded.Settings.Behavior.AlwaysOnTop);
        Check.True(reloaded.Settings.Behavior.ShowLyricOffsetOverlay);
        Check.Equal(BurnLyricsProvider.Lrclib, reloaded.Settings.Behavior.BurnLyricsProvider);
        Check.Equal("#A1B2C3", reloaded.Settings.Appearance.PlayerThemeColor);
        Check.Equal(78, reloaded.Settings.Appearance.GlassTransparency);
        Check.False(reloaded.Settings.Appearance.EnableTransparency);
        Check.Equal(0, reloaded.Settings.Appearance.EffectiveGlassTransparency);
        Check.True(reloaded.Settings.Appearance.TintPlaybackControls);
        Check.True(reloaded.Settings.Appearance.CompactSideActionButtons);
        Check.False(reloaded.Settings.Social.IsAccountLinked);
        Check.True(reloaded.Settings.Social.AutomaticallyShareBurns);

        reloaded.SetGlobeConnectionState(isLinked: false);
        Check.False(reloaded.Settings.Social.AutomaticallyShareBurns);

        var nullPath = Path.Combine(temp.Path, "null-settings.json");
        File.WriteAllText(
            nullPath,
            """{"LastFm":null,"Behavior":null,"Appearance":null,"Social":null}""");
        var nullNested = new AppSettingsService(nullPath, new MemorySecureCredentialStore());
        Check.NotNull(nullNested.Settings.LastFm);
        Check.NotNull(nullNested.Settings.Behavior);
        Check.NotNull(nullNested.Settings.Appearance);
        Check.Equal(string.Empty, nullNested.Settings.Appearance.PlayerThemeColor);
        Check.Equal(AppearanceSettings.DefaultGlassTransparency, nullNested.Settings.Appearance.GlassTransparency);
        Check.False(nullNested.Settings.Appearance.TintPlaybackControls);
        Check.False(nullNested.Settings.Appearance.CompactSideActionButtons);
        Check.NotNull(nullNested.Settings.Social);
        Check.Equal(
            BurnLyricsProvider.MusicBrainzAssisted,
            nullNested.Settings.Behavior.BurnLyricsProvider);

        var invalidProviderPath = Path.Combine(temp.Path, "invalid-provider-settings.json");
        File.WriteAllText(
            invalidProviderPath,
            """{"Behavior":{"PlayerLyricsProvider":999,"BurnLyricsProvider":999,"DefaultLyricOffsetSeconds":120.5},"Appearance":{"PlayerThemeColor":"#12345678","GlassTransparency":250}}""");
        var invalidProvider = new AppSettingsService(
            invalidProviderPath,
            new MemorySecureCredentialStore());
        Check.Equal(
            PlayerLyricsProvider.Auto,
            invalidProvider.Settings.Behavior.PlayerLyricsProvider);
        Check.Equal(
            BurnLyricsProvider.MusicBrainzAssisted,
            invalidProvider.Settings.Behavior.BurnLyricsProvider);
        Check.Equal(
            LyricOffsetStore.MaxOffsetSeconds,
            invalidProvider.Settings.Behavior.DefaultLyricOffsetSeconds);

        var customLyricsSettingsPath = Path.Combine(temp.Path, "custom-lyrics-settings.json");
        var customLyricsService = new AppSettingsService(customLyricsSettingsPath, new MemorySecureCredentialStore());
        customLyricsService.Save(new AppSettings
        {
            Behavior = new BehaviorSettings
            {
                PlayerLyricsProvider = PlayerLyricsProvider.LyricsPlus,
                BurnLyricsProvider = BurnLyricsProvider.MusicBrainzLyricsPlus,
                DefaultLyricOffsetSeconds = -0.75
            }
        });
        var reloadedLyrics = new AppSettingsService(customLyricsSettingsPath, new MemorySecureCredentialStore());
        Check.Equal(PlayerLyricsProvider.LyricsPlus, reloadedLyrics.Settings.Behavior.PlayerLyricsProvider);
        Check.Equal(BurnLyricsProvider.MusicBrainzLyricsPlus, reloadedLyrics.Settings.Behavior.BurnLyricsProvider);
        Check.Equal(-0.75, reloadedLyrics.Settings.Behavior.DefaultLyricOffsetSeconds);
        // Settings saved before the option existed keep the online-cover default.
        Check.True(invalidProvider.Settings.Behavior.PreferOnlineCoverArt);
        Check.Equal(string.Empty, invalidProvider.Settings.Appearance.PlayerThemeColor);
        Check.Equal(AppearanceSettings.MaximumGlassTransparency, invalidProvider.Settings.Appearance.GlassTransparency);
        Check.False(invalidProvider.Settings.Appearance.TintPlaybackControls);
        Check.False(invalidProvider.Settings.Appearance.CompactSideActionButtons);

        var negativeTransparencyPath = Path.Combine(temp.Path, "negative-transparency-settings.json");
        File.WriteAllText(
            negativeTransparencyPath,
            """{"Appearance":{"GlassTransparency":-40}}""");
        var negativeTransparency = new AppSettingsService(
            negativeTransparencyPath,
            new MemorySecureCredentialStore());
        Check.Equal(
            AppearanceSettings.MinimumGlassTransparency,
            negativeTransparency.Settings.Appearance.GlassTransparency);

        var missingTransparencyPath = Path.Combine(temp.Path, "missing-transparency-settings.json");
        File.WriteAllText(
            missingTransparencyPath,
            """{"Appearance":{"PlayerThemeColor":"#112233"}}""");
        var missingTransparency = new AppSettingsService(
            missingTransparencyPath,
            new MemorySecureCredentialStore());
        Check.Equal(
            AppearanceSettings.DefaultGlassTransparency,
            missingTransparency.Settings.Appearance.GlassTransparency);
        Check.True(missingTransparency.Settings.Appearance.EnableTransparency);
        Check.Equal(50, missingTransparency.Settings.Appearance.EffectiveGlassTransparency);

        var legacyPath = Path.Combine(temp.Path, "legacy-settings.json");
        var legacyStore = new MemorySecureCredentialStore();
        File.WriteAllText(
            legacyPath,
            """
            {
              "LastFm": {
                "Enabled": true,
                "ApiKey": "legacy-key",
                "ApiSecret": "legacy-secret",
                "Username": "legacy-user",
                "Password": "legacy-password",
                "ScrobblingEnabled": true
              },
              "Social": { "AutomaticallyShareBurns": false }
            }
            """);
        var migrated = new AppSettingsService(legacyPath, legacyStore);
        Check.Equal("legacy-key", migrated.Settings.LastFm.ApiKey);
        Check.Equal("legacy-secret", migrated.Settings.LastFm.ApiSecret);
        Check.Equal("legacy-user", migrated.Settings.LastFm.Username);
        Check.Equal("legacy-password", migrated.Settings.LastFm.Password);
        var migratedJson = File.ReadAllText(legacyPath);
        Check.False(migratedJson.Contains("legacy-key", StringComparison.Ordinal));
        Check.False(migratedJson.Contains("legacy-secret", StringComparison.Ordinal));
        Check.False(migratedJson.Contains("legacy-user", StringComparison.Ordinal));
        Check.False(migratedJson.Contains("legacy-password", StringComparison.Ordinal));
        Check.False(migratedJson.Contains("ApiSecret", StringComparison.Ordinal));
        var migratedReload = new AppSettingsService(legacyPath, legacyStore);
        Check.True(migratedReload.Settings.LastFm.IsConfigured);

        var partialMigrationPath = Path.Combine(temp.Path, "partial-migration-settings.json");
        var partialMigrationStore = new MemorySecureCredentialStore();
        File.WriteAllText(
            partialMigrationPath,
            """
            {
              "LastFm": {
                "Enabled": true,
                "ApiKey": "stale-plaintext-key",
                "ApiSecret": "stale-plaintext-secret",
                "Username": "stale-plaintext-user",
                "Password": "stale-plaintext-password",
                "ScrobblingEnabled": true
              }
            }
            """);
        partialMigrationStore.Write(
            "lastfm.credentials.v1",
            """{"ApiKey":"protected-key","ApiSecret":"protected-secret","Username":"protected-user","Password":"protected-password"}""");
        var partialMigration = new AppSettingsService(partialMigrationPath, partialMigrationStore);
        Check.Equal("protected-key", partialMigration.Settings.LastFm.ApiKey);
        Check.Equal("protected-secret", partialMigration.Settings.LastFm.ApiSecret);
        Check.Equal("protected-user", partialMigration.Settings.LastFm.Username);
        Check.Equal("protected-password", partialMigration.Settings.LastFm.Password);
        var sanitizedPartialMigrationJson = File.ReadAllText(partialMigrationPath);
        Check.False(sanitizedPartialMigrationJson.Contains("stale-plaintext", StringComparison.Ordinal));
        Check.False(sanitizedPartialMigrationJson.Contains("ApiSecret", StringComparison.Ordinal));

        var corruptPath = Path.Combine(temp.Path, "corrupt-settings.json");
        File.WriteAllText(corruptPath, "{ nope");
        var corrupt = new AppSettingsService(corruptPath, new MemorySecureCredentialStore());
        Check.False(corrupt.Settings.LastFm.IsConfigured);
        Check.True(corrupt.Settings.Behavior.AlwaysOnTop);
        Check.False(corrupt.Settings.Social.IsAccountLinked);
    }
}

static class DpapiCredentialStoreTests
{
    public static void ProtectsRoundTripsAndDeletes()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = TempDir.Create();
        var directory = Path.Combine(temp.Path, "credentials");
        const string key = "test-token";
        const string secret = "never-write-this-token-in-plaintext";
        var store = new DpapiCredentialStore(directory);
        store.Write(key, secret);

        var files = Directory.GetFiles(directory, "*.credential");
        Check.Equal(1, files.Length);
        var bytesAtRest = File.ReadAllBytes(files[0]);
        Check.False(Encoding.UTF8.GetString(bytesAtRest).Contains(secret, StringComparison.Ordinal));
        Check.Equal(secret, store.Read(key));
        Check.Equal(secret, new DpapiCredentialStore(directory).Read(key));

        store.Delete(key);
        Check.Null(store.Read(key));
    }
}

static class GlobeConnectionServiceTests
{
    public static void LinksSharesAndUnlinks()
    {
        using var temp = TempDir.Create();
        var secureStore = new MemorySecureCredentialStore();
        var settings = new AppSettingsService(Path.Combine(temp.Path, "settings.json"), secureStore);
        settings.Save(new AppSettings
        {
            Social = new SocialSettings
            {
                IsAccountLinked = true,
                AutomaticallyShareBurns = true
            }
        });

        var claimCalls = 0;
        var acknowledgeCalls = 0;
        var revokeCalls = 0;
        var burnCalls = 0;
        var serverCdCount = 0;
        var burnIds = new List<string>();
        string? codeChallenge = null;
        string? codeVerifier = null;
        var handler = new FakeHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/mystral/link/claim")
            {
                Check.Equal(HttpMethod.Post, request.Method);
                claimCalls++;
                using var claimBody = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                var claimRoot = claimBody.RootElement;
                var linkCode = claimRoot.GetProperty("link_code").GetString();
                Check.True(!string.IsNullOrWhiteSpace(linkCode));
                if (claimCalls == 1)
                {
                    codeChallenge = claimRoot.GetProperty("code_challenge").GetString();
                    Check.True(!string.IsNullOrWhiteSpace(codeChallenge));
                    Check.Equal(43, codeChallenge!.Length);
                    Check.False(codeChallenge.Contains('='));
                    Check.False(claimRoot.TryGetProperty("code_verifier", out _));
                    return new HttpResponseMessage(HttpStatusCode.Accepted)
                    {
                        Content = new StringContent("{\"pending\":true}", Encoding.UTF8, "application/json")
                    };
                }

                codeVerifier = claimRoot.GetProperty("code_verifier").GetString();
                Check.True(!string.IsNullOrWhiteSpace(codeVerifier));
                Check.Equal(43, codeVerifier!.Length);
                Check.False(codeVerifier.Contains('='));
                Check.False(claimRoot.TryGetProperty("code_challenge", out _));
                var expectedChallenge = Convert.ToBase64String(
                        System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)))
                    .TrimEnd('=')
                    .Replace('+', '-')
                    .Replace('/', '_');
                Check.Equal(expectedChallenge, codeChallenge);

                return Json(new
                {
                    linked = true,
                    token = "globe-secret-token",
                    username = "listener",
                    name = "",
                    avatar_url = "/avatars/listener.png"
                });
            }

            Check.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Check.Equal("globe-secret-token", request.Headers.Authorization?.Parameter);
            if (path == "/api/mystral/link/ack")
            {
                Check.Equal(HttpMethod.Post, request.Method);
                acknowledgeCalls++;
                Check.Equal(
                    "globe-secret-token",
                    secureStore.Read(GlobeConnectionService.TokenCredentialKey));
                return Json(new { linked = true, acknowledged = true });
            }

            if (path == "/api/mystral/link/status")
            {
                Check.Equal(HttpMethod.Get, request.Method);
                Check.True(request.Headers.CacheControl?.NoCache == true);
                Check.True(request.Headers.CacheControl?.NoStore == true);
                Check.True(request.Headers.Pragma.Any(value =>
                    string.Equals(value.Name, "no-cache", StringComparison.OrdinalIgnoreCase)));
                return Json(new
                {
                    linked = true,
                    username = "listener",
                    name = "Changed Name",
                    avatar_url = "/avatars/updated.png",
                    cd_count = serverCdCount
                });
            }

            if (path == "/api/mystral/burns")
            {
                Check.Equal(HttpMethod.Post, request.Method);
                burnCalls++;
                var idempotencyKey = request.Headers.GetValues("Idempotency-Key").Single();
                burnIds.Add(idempotencyKey);
                using var burnBody = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                var root = burnBody.RootElement;
                Check.Equal(idempotencyKey, root.GetProperty("client_burn_id").GetString());
                Check.Equal("Album", root.GetProperty("album").GetString());
                Check.Equal("Artist", root.GetProperty("artist").GetString());
                Check.Equal(12, root.GetProperty("track_count").GetInt32());
                if (burnCalls <= 3)
                {
                    Check.Contains("data:image/png;base64,", root.GetProperty("cover").GetString()!);
                }
                else
                {
                    Check.False(root.TryGetProperty("cover", out _));
                }

                if (burnCalls == 1)
                {
                    var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                    {
                        Content = new StringContent(
                            "{\"error\":\"too_many_requests\",\"message\":\"internal limiter bucket 7 overflowed\"}",
                            Encoding.UTF8,
                            "application/json")
                    };
                    limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
                    return limited;
                }

                var created = burnCalls is not 3 and not 7;
                if (created)
                {
                    serverCdCount++;
                }

                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(
                        burnCalls == 3
                            ? "{\"shared\":true,\"created\":false,\"burn\":{\"id\":41,\"postId\":82},\"post\":{\"id\":82}}"
                            : burnCalls == 7
                                ? "{\"shared\":true,\"burn\":{\"id\":41,\"postId\":82},\"post\":{\"id\":82}}"
                                : "{\"shared\":true,\"created\":true,\"message\":\"inserted database row 42\",\"burn\":{\"id\":41,\"postId\":82},\"post\":{\"id\":82}}",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            if (path == "/api/mystral/link/revoke")
            {
                Check.Equal(HttpMethod.Post, request.Method);
                revokeCalls++;
                if (revokeCalls == 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound)
                    {
                        Content = new StringContent(
                            "{\"error\":\"route_not_found\"}",
                            Encoding.UTF8,
                            "application/json")
                    };
                }
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            throw new InvalidOperationException("Unexpected Globe request: " + request.RequestUri);
        });

        using var httpClient = new HttpClient(handler);
        using var apiClient = new GlobeApiClient(httpClient, new Uri("http://localhost:3000/"));
        using var connection = new GlobeConnectionService(
            apiClient,
            secureStore,
            settings,
            new GlobeConnectionOptions
            {
                LinkPollInterval = TimeSpan.FromMilliseconds(1),
                LinkTimeout = TimeSpan.FromSeconds(1),
                StatusPollInterval = TimeSpan.FromHours(1)
            });

        Uri? approvalUri = null;
        var linkedProfile = connection.LinkAsync(uri =>
        {
            Check.Equal(1, claimCalls);
            approvalUri = uri;
        }).GetAwaiter().GetResult();
        Check.NotNull(approvalUri);
        Check.Equal("/settings/connections/mystral/approve", approvalUri!.AbsolutePath);
        Check.Contains("code=", approvalUri.Query);
        Check.Equal(2, claimCalls);
        Check.Equal(1, acknowledgeCalls);
        Check.NotNull(codeVerifier);
        Check.Equal("listener", linkedProfile.DisplayName);
        Check.Equal("@listener", linkedProfile.DisplayUsername);
        Check.True(connection.State.IsLinked);
        Check.Equal("globe-secret-token", secureStore.Read(GlobeConnectionService.TokenCredentialKey));
        Check.Null(secureStore.Read(GlobeConnectionService.LinkAckPendingCredentialKey));

        var secondApprovalOpened = false;
        InvalidOperationException? alreadyLinked = null;
        try
        {
            connection.LinkAsync(_ => secondApprovalOpened = true).GetAwaiter().GetResult();
        }
        catch (InvalidOperationException ex)
        {
            alreadyLinked = ex;
        }
        Check.NotNull(alreadyLinked);
        Check.Equal(
            "Unlink your current globe account before linking another one.",
            alreadyLinked!.Message);
        Check.False(secondApprovalOpened);
        Check.Equal(2, claimCalls);
        Check.True(connection.State.IsLinked);

        Check.True(connection.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal("Changed Name", connection.State.Profile!.DisplayName);
        Check.Equal("http://localhost:3000/avatars/updated.png", connection.State.Profile.AvatarUrl);

        var request = new GlobeBurnShareRequest(
            " Album ",
            " Artist ",
            new DateTimeOffset(2026, 7, 13, 12, 0, 0, TimeSpan.FromHours(-6)),
            12,
            [0x89, 0x50, 0x4E, 0x47, 1, 2, 3],
            "stable-burn-id");
        GlobeApiException? rateLimit = null;
        try
        {
            _ = connection.ShareBurnAsync(request).GetAwaiter().GetResult();
        }
        catch (GlobeApiException ex)
        {
            rateLimit = ex;
        }

        Check.NotNull(rateLimit);
        Check.Equal(HttpStatusCode.TooManyRequests, rateLimit!.StatusCode);
        Check.Equal("too_many_requests", rateLimit.ErrorCode);
        Check.Equal(
            "globe is receiving too many requests. Please wait a moment and try again.",
            rateLimit.Message);
        Check.Equal(TimeSpan.FromSeconds(7), rateLimit.RetryAfter!.Value);
        Check.True(connection.State.IsLinked);

        var shared = connection.ShareBurnAsync(request).GetAwaiter().GetResult();
        Check.Equal("82", shared.PostId);
        Check.Equal("41", shared.CollectionEntryId);
        Check.Equal("The burned CD was shared to globe.", shared.Message);
        Check.Equal(2, burnIds.Count);
        Check.Equal(burnIds[0], burnIds[1]);
        Check.Equal(1, connection.State.Profile!.CdCount);

        var duplicate = connection.ShareBurnAsync(request).GetAwaiter().GetResult();
        Check.False(duplicate.Created);
        Check.Equal(1, connection.State.Profile!.CdCount);
        Check.Equal(3, burnIds.Count);
        Check.Equal(burnIds[0], burnIds[2]);

        var oversizedCover = new byte[(5 * 1024 * 1024) + 1];
        oversizedCover[0] = 0x89;
        oversizedCover[1] = 0x50;
        oversizedCover[2] = 0x4E;
        oversizedCover[3] = 0x47;
        _ = connection.ShareBurnAsync(new GlobeBurnShareRequest(
            "Album",
            "Artist",
            DateTimeOffset.UtcNow,
            12,
            oversizedCover,
            "oversized-cover-burn")).GetAwaiter().GetResult();

        Task.WhenAll(
            connection.ShareBurnAsync(new GlobeBurnShareRequest(
                "Album",
                "Artist",
                DateTimeOffset.UtcNow,
                12,
                burnId: "concurrent-burn-a")),
            connection.ShareBurnAsync(new GlobeBurnShareRequest(
                "Album",
                "Artist",
                DateTimeOffset.UtcNow,
                12,
                burnId: "concurrent-burn-b"))).GetAwaiter().GetResult();
        Check.Equal(4, connection.State.Profile!.CdCount);

        var unspecifiedCreation = connection.ShareBurnAsync(new GlobeBurnShareRequest(
            "Album",
            "Artist",
            DateTimeOffset.UtcNow,
            12,
            burnId: "unspecified-created-burn")).GetAwaiter().GetResult();
        Check.False(unspecifiedCreation.Created);
        Check.Equal(4, connection.State.Profile!.CdCount);

        Check.Throws<GlobeApiException>(() => connection.UnlinkAsync().GetAwaiter().GetResult());
        Check.True(connection.State.IsLinked);
        Check.True(connection.HasStoredToken);
        Check.Equal("globe-secret-token", secureStore.Read(GlobeConnectionService.TokenCredentialKey));

        connection.UnlinkAsync().GetAwaiter().GetResult();
        Check.Equal(2, revokeCalls);
        Check.False(connection.State.IsLinked);
        Check.False(connection.HasStoredToken);
        Check.Null(secureStore.Read(GlobeConnectionService.TokenCredentialKey));
        Check.False(settings.Settings.Social.AutomaticallyShareBurns);
    }

    public static void DetectsRevocationOnce()
    {
        using var temp = TempDir.Create();
        var secureStore = new MemorySecureCredentialStore();
        var settings = new AppSettingsService(Path.Combine(temp.Path, "settings.json"), secureStore);
        settings.Save(new AppSettings
        {
            Social = new SocialSettings
            {
                IsAccountLinked = true,
                AutomaticallyShareBurns = true
            }
        });
        secureStore.Write(GlobeConnectionService.TokenCredentialKey, "revoked-token");
        var statusCalls = 0;
        var handler = new FakeHttpMessageHandler(request =>
        {
            Check.Equal("/api/mystral/link/status", request.RequestUri!.AbsolutePath);
            statusCalls++;
            return new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent(
                    "{\"linked\":false,\"error\":\"mystral_link_invalid\",\"message\":\"token hash 123 was deleted from mystral_connections\"}",
                    Encoding.UTF8,
                    "application/json")
            };
        });

        using var httpClient = new HttpClient(handler);
        using var apiClient = new GlobeApiClient(httpClient, new Uri("http://localhost:3000/"));
        using var connection = new GlobeConnectionService(apiClient, secureStore, settings);
        var revocations = 0;
        GlobeLinkRevokedEventArgs? revocation = null;
        connection.LinkRevoked += (_, args) =>
        {
            revocations++;
            revocation = args;
        };

        Check.False(connection.ValidateAsync().GetAwaiter().GetResult());
        Check.False(connection.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal(1, statusCalls);
        Check.Equal(1, revocations);
        Check.Equal(GlobeLinkRevocationSource.StatusCheck, revocation!.Source);
        Check.Equal("Your globe account is no longer linked.", revocation.Message);
        Check.Null(secureStore.Read(GlobeConnectionService.TokenCredentialKey));
        Check.False(settings.Settings.Social.AutomaticallyShareBurns);
        Check.Equal(GlobeConnectionStatus.Unlinked, connection.State.Status);
    }

    public static void CachesProfileAndSurvivesOutages()
    {
        using var temp = TempDir.Create();
        var secureStore = new MemorySecureCredentialStore();
        var settings = new AppSettingsService(Path.Combine(temp.Path, "settings.json"), secureStore);
        settings.Save(new AppSettings
        {
            Social = new SocialSettings { AutomaticallyShareBurns = true }
        });
        secureStore.Write(GlobeConnectionService.TokenCredentialKey, "cached-token");

        var mode = 0;
        var statusCalls = 0;
        var burnCalls = 0;
        var retryBurnIds = new List<string>();
        var handler = new FakeHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            Check.Equal("cached-token", request.Headers.Authorization?.Parameter);
            if (path == "/api/mystral/burns")
            {
                Check.Equal(HttpMethod.Post, request.Method);
                Check.Equal(2, mode);
                burnCalls++;
                retryBurnIds.Add(request.Headers.GetValues("Idempotency-Key").Single());
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(
                        "{\"shared\":true,\"created\":true,\"burn\":{\"id\":91},\"post\":{\"id\":92}}",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            Check.Equal("/api/mystral/link/status", path);
            statusCalls++;
            if (mode == 1)
            {
                throw new HttpRequestException("server offline");
            }

            return Json(new
            {
                linked = true,
                username = "listener",
                name = mode == 2 ? "Updated Listener" : "Cached Listener",
                avatar_url = mode == 2 ? "/avatars/new.png" : "/avatars/cached.png",
                cd_count = mode == 2 ? 8 : 7
            });
        });

        using var httpClient = new HttpClient(handler);
        using var apiClient = new GlobeApiClient(httpClient, new Uri("http://localhost:3000/"));
        using (var first = new GlobeConnectionService(apiClient, secureStore, settings))
        {
            Check.True(first.ValidateAsync().GetAwaiter().GetResult());
            first.CacheAvatar(first.State.Profile!, [1, 2, 3, 4]);
        }

        using var connection = new GlobeConnectionService(apiClient, secureStore, settings);
        Check.True(connection.State.IsLinked);
        Check.False(connection.State.CanShare);
        Check.Equal("Cached Listener", connection.State.Profile!.DisplayName);
        Check.Sequence(new byte[] { 1, 2, 3, 4 }, connection.GetCachedAvatar(connection.State.Profile.AvatarUrl)!);

        var recovered = 0;
        connection.BackOnline += (_, _) => recovered++;
        var outageWarnings = 0;
        connection.ServerUnavailable += (_, _) => outageWarnings++;
        mode = 1;
        Check.False(connection.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal(GlobeConnectionStatus.Offline, connection.State.Status);
        Check.True(connection.State.IsLinked);
        Check.False(connection.State.CanShare);
        Check.True(connection.HasStoredToken);
        Check.True(settings.Settings.Social.AutomaticallyShareBurns);
        Check.Equal(1, outageWarnings);
        Check.False(connection.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal(1, outageWarnings);

        mode = 2;
        var statusCallsBeforeRetry = statusCalls;
        var offlineRetry = new GlobeBurnShareRequest(
            "Recovered Album",
            "Recovered Artist",
            DateTimeOffset.UtcNow,
            9,
            burnId: "offline-retry-burn-id");
        var retryResult = connection.ShareBurnAsync(offlineRetry).GetAwaiter().GetResult();
        Check.True(retryResult.Created);
        Check.Equal(statusCallsBeforeRetry + 1, statusCalls);
        Check.Equal(1, burnCalls);
        Check.Sequence(new[] { offlineRetry.BurnId }, retryBurnIds);
        Check.Equal(GlobeConnectionStatus.Linked, connection.State.Status);
        Check.True(connection.State.CanShare);
        Check.Equal("Updated Listener", connection.State.Profile!.DisplayName);
        Check.Equal(9, connection.State.Profile.CdCount);
        Check.Null(connection.GetCachedAvatar(connection.State.Profile.AvatarUrl));

        mode = 1;
        Check.False(connection.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal(2, outageWarnings);
        Check.Equal(1, recovered);

        var noCacheStore = new MemorySecureCredentialStore();
        noCacheStore.Write(GlobeConnectionService.TokenCredentialKey, "cached-token");
        var noCacheSettings = new AppSettingsService(
            Path.Combine(temp.Path, "no-cache-settings.json"),
            noCacheStore);
        noCacheSettings.Save(new AppSettings
        {
            Social = new SocialSettings { AutomaticallyShareBurns = true }
        });
        using var noCacheConnection = new GlobeConnectionService(
            apiClient,
            noCacheStore,
            noCacheSettings);
        Check.False(noCacheConnection.State.IsLinked);
        Check.False(noCacheConnection.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal(GlobeConnectionStatus.Offline, noCacheConnection.State.Status);
        Check.True(noCacheConnection.State.IsLinked);
        Check.True(noCacheConnection.HasStoredToken);
        Check.True(noCacheSettings.Settings.Social.AutomaticallyShareBurns);
    }

    public static void DetectsBrowserCancellation()
    {
        using var temp = TempDir.Create();
        var secureStore = new MemorySecureCredentialStore();
        var settings = new AppSettingsService(Path.Combine(temp.Path, "settings.json"), secureStore);
        var claimCalls = 0;
        var handler = new FakeHttpMessageHandler(request =>
        {
            Check.Equal("/api/mystral/link/claim", request.RequestUri!.AbsolutePath);
            claimCalls++;
            if (claimCalls == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.Accepted);
            }

            return new HttpResponseMessage(HttpStatusCode.Gone)
            {
                Content = new StringContent(
                    "{\"error\":\"link_code_cancelled\",\"message\":\"this Mystral link request was cancelled\"}",
                    Encoding.UTF8,
                    "application/json")
            };
        });

        using var httpClient = new HttpClient(handler);
        using var apiClient = new GlobeApiClient(httpClient, new Uri("http://localhost:3000/"));
        using var connection = new GlobeConnectionService(
            apiClient,
            secureStore,
            settings,
            new GlobeConnectionOptions
            {
                LinkPollInterval = TimeSpan.FromMilliseconds(1),
                LinkTimeout = TimeSpan.FromSeconds(1)
            });
        Uri? opened = null;
        GlobeLinkCancelledException? cancellation = null;
        try
        {
            connection.LinkAsync(uri => opened = uri).GetAwaiter().GetResult();
        }
        catch (GlobeLinkCancelledException ex)
        {
            cancellation = ex;
        }
        Check.NotNull(cancellation);
        Check.Equal("The globe account link was canceled.", cancellation!.Message);
        Check.NotNull(opened);
        Check.Equal(2, claimCalls);
        Check.Equal(GlobeConnectionStatus.Unlinked, connection.State.Status);
        Check.False(connection.HasStoredToken);
    }

    public static void ReconcilesDuplicateBurnCount()
    {
        using var temp = TempDir.Create();
        var secureStore = new MemorySecureCredentialStore();
        secureStore.Write(GlobeConnectionService.TokenCredentialKey, "duplicate-token");
        var settings = new AppSettingsService(Path.Combine(temp.Path, "settings.json"), secureStore);
        var burnReachedServer = false;
        var statusCalls = 0;
        var handler = new FakeHttpMessageHandler(request =>
        {
            Check.Equal("duplicate-token", request.Headers.Authorization?.Parameter);
            if (request.RequestUri!.AbsolutePath == "/api/mystral/burns")
            {
                burnReachedServer = true;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"shared\":true,\"created\":false,\"burn\":{\"id\":51,\"postId\":52},\"post\":{\"id\":52}}",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            Check.Equal("/api/mystral/link/status", request.RequestUri.AbsolutePath);
            statusCalls++;
            return Json(new
            {
                linked = true,
                username = "duplicate-listener",
                name = "Duplicate Listener",
                avatar_url = "/avatars/duplicate.png",
                cd_count = burnReachedServer ? 1 : 0
            });
        });

        using var httpClient = new HttpClient(handler);
        using var apiClient = new GlobeApiClient(httpClient, new Uri("http://localhost:3000/"));
        using var connection = new GlobeConnectionService(apiClient, secureStore, settings);
        Check.True(connection.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal(0, connection.State.Profile!.CdCount);

        var retryRequest = new GlobeBurnShareRequest(
            "Recovered Album",
            "Recovered Artist",
            DateTimeOffset.UtcNow,
            10,
            burnId: "lost-response-burn");
        var duplicate = connection.ShareBurnAsync(retryRequest).GetAwaiter().GetResult();
        Check.False(duplicate.Created);
        Check.Equal(2, statusCalls);
        Check.Equal(1, connection.State.Profile!.CdCount);

        using var falseSuccessHttpClient = new HttpClient(new FakeHttpMessageHandler(_ => Json(new
        {
            shared = false,
            created = false
        })));
        using var falseSuccessApiClient = new GlobeApiClient(
            falseSuccessHttpClient,
            new Uri("http://localhost:3000/"));
        Check.Throws<GlobeApiException>(() =>
            falseSuccessApiClient.ShareBurnAsync("token", retryRequest).GetAwaiter().GetResult());
    }

    public static void RecoversPendingAcknowledgement()
    {
        RunScenario(cancelDuringAcknowledgement: false, statusCanRecoverLostAcknowledgement: false);
        RunScenario(cancelDuringAcknowledgement: true, statusCanRecoverLostAcknowledgement: false);
        RunScenario(cancelDuringAcknowledgement: false, statusCanRecoverLostAcknowledgement: true);

        static void RunScenario(
            bool cancelDuringAcknowledgement,
            bool statusCanRecoverLostAcknowledgement)
        {
            using var temp = TempDir.Create();
            var secureStore = new MemorySecureCredentialStore();
            var settings = new AppSettingsService(Path.Combine(temp.Path, "settings.json"), secureStore);
            using var cancellation = new CancellationTokenSource();
            var claimCalls = 0;
            var acknowledgeCalls = 0;
            var statusCalls = 0;
            var acknowledgementAvailable = false;
            var handler = new FakeHttpMessageHandler(request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path == "/api/mystral/link/claim")
                {
                    claimCalls++;
                    return claimCalls == 1
                        ? new HttpResponseMessage(HttpStatusCode.Accepted)
                        : Json(new
                        {
                            linked = true,
                            token = "pending-ack-token",
                            username = "pending-listener",
                            name = "Pending Listener",
                            avatar_url = "/avatars/pending.png",
                            cd_count = 3
                        });
                }

                Check.Equal("pending-ack-token", request.Headers.Authorization?.Parameter);
                if (path == "/api/mystral/link/ack")
                {
                    acknowledgeCalls++;
                    Check.Equal(
                        "pending-ack-token",
                        secureStore.Read(GlobeConnectionService.TokenCredentialKey));
                    if (!acknowledgementAvailable)
                    {
                        if (cancelDuringAcknowledgement)
                        {
                            cancellation.Cancel();
                            throw new OperationCanceledException(cancellation.Token);
                        }

                        throw new HttpRequestException("ack response was lost");
                    }

                    return Json(new { linked = true, acknowledged = true });
                }

                Check.Equal("/api/mystral/link/status", path);
                statusCalls++;
                if (!acknowledgementAvailable && !statusCanRecoverLostAcknowledgement)
                {
                    throw new HttpRequestException("status response was also lost");
                }

                return Json(new
                {
                    linked = true,
                    username = "pending-listener",
                    name = "Recovered Listener",
                    avatar_url = "/avatars/recovered.png",
                    cd_count = 4
                });
            });

            using var httpClient = new HttpClient(handler);
            using var apiClient = new GlobeApiClient(httpClient, new Uri("http://localhost:3000/"));
            using var connection = new GlobeConnectionService(
                apiClient,
                secureStore,
                settings,
                new GlobeConnectionOptions
                {
                    LinkPollInterval = TimeSpan.FromMilliseconds(1),
                    LinkTimeout = TimeSpan.FromSeconds(1),
                    StatusPollInterval = TimeSpan.FromHours(1)
                });

            if (statusCanRecoverLostAcknowledgement)
            {
                var recoveredDuringLink = connection.LinkAsync(_ => { }).GetAwaiter().GetResult();
                Check.Equal("Recovered Listener", recoveredDuringLink.DisplayName);
                Check.Equal(3, acknowledgeCalls);
                Check.Equal(1, statusCalls);
                Check.True(connection.HasStoredToken);
                Check.Equal(GlobeConnectionStatus.Linked, connection.State.Status);
                Check.True(connection.State.CanShare);
                Check.Null(secureStore.Read(GlobeConnectionService.LinkAckPendingCredentialKey));
                return;
            }

            if (cancelDuringAcknowledgement)
            {
                Check.Throws<OperationCanceledException>(() =>
                    connection.LinkAsync(_ => { }, cancellation.Token).GetAwaiter().GetResult());
                Check.Equal(1, acknowledgeCalls);
                Check.Equal(0, statusCalls);
            }
            else
            {
                Check.Throws<GlobeUnavailableException>(() =>
                    connection.LinkAsync(_ => { }).GetAwaiter().GetResult());
                Check.Equal(3, acknowledgeCalls);
                Check.Equal(1, statusCalls);
            }

            Check.True(connection.HasStoredToken);
            Check.Equal("pending-ack-token", secureStore.Read(GlobeConnectionService.TokenCredentialKey));
            Check.Equal("pending", secureStore.Read(GlobeConnectionService.LinkAckPendingCredentialKey));
            Check.Equal(GlobeConnectionStatus.Offline, connection.State.Status);
            Check.True(connection.State.IsLinked);
            Check.False(connection.State.CanShare);

            acknowledgementAvailable = true;
            Check.True(connection.ValidateAsync().GetAwaiter().GetResult());
            Check.Equal(GlobeConnectionStatus.Linked, connection.State.Status);
            Check.Equal("Recovered Listener", connection.State.Profile!.DisplayName);
            Check.Null(secureStore.Read(GlobeConnectionService.LinkAckPendingCredentialKey));
        }
    }

    public static void TreatsMissingEndpointsAsFailures()
    {
        using var temp = TempDir.Create();

        var claimStore = new MemorySecureCredentialStore();
        var claimSettings = new AppSettingsService(
            Path.Combine(temp.Path, "claim-settings.json"),
            claimStore);
        using (var claimHttpClient = new HttpClient(new FakeHttpMessageHandler(_ =>
                   new HttpResponseMessage(HttpStatusCode.NotFound)
                   {
                       Content = new StringContent(
                           "{\"error\":\"route_not_found\"}",
                           Encoding.UTF8,
                           "application/json")
                   })))
        using (var claimApiClient = new GlobeApiClient(
                   claimHttpClient,
                   new Uri("http://localhost:3000/")))
        using (var claimConnection = new GlobeConnectionService(
                   claimApiClient,
                   claimStore,
                   claimSettings))
        {
            var browserOpened = false;
            Check.Throws<GlobeApiException>(() =>
                claimConnection.LinkAsync(_ => browserOpened = true).GetAwaiter().GetResult());
            Check.False(browserOpened);
            Check.False(claimConnection.HasStoredToken);
            Check.Equal(GlobeConnectionStatus.Unlinked, claimConnection.State.Status);
        }

        var revokeStore = new MemorySecureCredentialStore();
        revokeStore.Write(GlobeConnectionService.TokenCredentialKey, "live-revoke-token");
        var revokeSettings = new AppSettingsService(
            Path.Combine(temp.Path, "revoke-settings.json"),
            revokeStore);
        using var revokeHttpClient = new HttpClient(new FakeHttpMessageHandler(request =>
        {
            Check.Equal("/api/mystral/link/revoke", request.RequestUri!.AbsolutePath);
            Check.Equal("live-revoke-token", request.Headers.Authorization?.Parameter);
            return new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent(
                    "{\"error\":\"route_not_found\"}",
                    Encoding.UTF8,
                    "application/json")
            };
        }));
        using var revokeApiClient = new GlobeApiClient(
            revokeHttpClient,
            new Uri("http://localhost:3000/"));
        using var revokeConnection = new GlobeConnectionService(
            revokeApiClient,
            revokeStore,
            revokeSettings);
        Check.Throws<GlobeApiException>(() =>
            revokeConnection.UnlinkAsync().GetAwaiter().GetResult());
        Check.True(revokeConnection.HasStoredToken);
        Check.Equal("live-revoke-token", revokeStore.Read(GlobeConnectionService.TokenCredentialKey));
    }

    public static void ValidatesAvatarDimensions()
    {
        Check.True(Mystral.Views.SettingsWindow.AreSocialAvatarDimensionsSafe(256, 256));
        Check.True(Mystral.Views.SettingsWindow.AreSocialAvatarDimensionsSafe(8192, 4096));
        Check.True(Mystral.Views.SettingsWindow.AreSocialAvatarDimensionsSafe(20, 1));
        Check.False(Mystral.Views.SettingsWindow.AreSocialAvatarDimensionsSafe(0, 256));
        Check.False(Mystral.Views.SettingsWindow.AreSocialAvatarDimensionsSafe(8193, 1));
        Check.False(Mystral.Views.SettingsWindow.AreSocialAvatarDimensionsSafe(8192, 4097));
        Check.False(Mystral.Views.SettingsWindow.AreSocialAvatarDimensionsSafe(21, 1));
        Check.False(Mystral.Views.SettingsWindow.AreSocialAvatarDimensionsSafe(int.MaxValue, int.MaxValue));

        using var httpClient = new HttpClient(new FakeHttpMessageHandler(_ => Json(new
        {
            linked = true,
            username = "safe-user",
            name = "Safe User",
            avatar_url = "https://untrusted.example/private-resource",
            cd_count = 0
        })));
        using var apiClient = new GlobeApiClient(httpClient, new Uri("http://localhost:3000/"));
        var profile = apiClient.GetStatusAsync("safe-token").GetAwaiter().GetResult();
        Check.Equal(string.Empty, profile.AvatarUrl);
        Check.Null(profile.SongPostConfig);
    }

    public static void PostsSongsWithPrivacyAndHandlesRestrictions()
    {
        using var temp = TempDir.Create();
        var secureStore = new MemorySecureCredentialStore();
        secureStore.Write(GlobeConnectionService.TokenCredentialKey, "post-token");
        var settings = new AppSettingsService(Path.Combine(temp.Path, "settings.json"), secureStore);

        var postAttempt = 0;
        string? capturedPayloadJson = null;
        string? capturedEmptyCaptionJson = null;
        using var httpClient = new HttpClient(new FakeHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/mystral/link/status")
            {
                return Json(new
                {
                    linked = true,
                    acknowledged = true,
                    username = "ponkis",
                    name = "Ponkis",
                    avatar_url = "http://localhost:3000/assets/img/global/default-pfp.png",
                    cd_count = 2,
                    song_post = new
                    {
                        max_length = 500,
                        default_visibility = "public",
                        can_post = true,
                        visibilities = new[]
                        {
                            new { value = "public", label = "Public" },
                            new { value = "friends", label = "Friends" },
                            new { value = "private", label = "Only me" }
                        }
                    }
                });
            }

            if (request.RequestUri.AbsolutePath == "/api/mystral/song-posts/config")
            {
                Check.Equal("post-token", request.Headers.Authorization?.Parameter);
                return Json(new
                {
                    max_length = 250,
                    default_visibility = "friends",
                    can_post = true,
                    visibilities = new[]
                    {
                        new { value = "public", label = "Everyone" },
                        new { value = "friends", label = "Friends only" },
                        new { value = "private", label = "Only me" }
                    }
                });
            }

            if (request.RequestUri.AbsolutePath == "/api/mystral/song-posts")
            {
                Check.Equal("post-token", request.Headers.Authorization?.Parameter);
                var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                postAttempt++;
                if (postAttempt == 1)
                {
                    capturedPayloadJson = body;
                    return new HttpResponseMessage(HttpStatusCode.Created)
                    {
                        Content = new StringContent(
                            "{\"posted\":true,\"post\":{\"id\":77}}",
                            Encoding.UTF8,
                            "application/json")
                    };
                }

                if (postAttempt == 2)
                {
                    capturedEmptyCaptionJson = body;
                    return new HttpResponseMessage(HttpStatusCode.Created)
                    {
                        Content = new StringContent(
                            "{\"posted\":true,\"post\":{\"id\":78}}",
                            Encoding.UTF8,
                            "application/json")
                    };
                }

                if (postAttempt == 3)
                {
                    return new HttpResponseMessage(HttpStatusCode.Forbidden)
                    {
                        Content = new StringContent(
                            "{\"error\":\"standing_restricted\",\"code\":\"standing_restricted\",\"message\":\"restricted\"}",
                            Encoding.UTF8,
                            "application/json")
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent(
                        "{\"linked\":false,\"error\":\"mystral_link_invalid\"}",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            throw new InvalidOperationException($"Unexpected path: {request.RequestUri.AbsolutePath}");
        }));

        using var apiClient = new GlobeApiClient(httpClient, new Uri("http://localhost:3000/"));
        using var connection = new GlobeConnectionService(apiClient, secureStore, settings);
        GlobeLinkRevokedEventArgs? revokedArgs = null;
        connection.LinkRevoked += (_, args) => revokedArgs = args;

        Check.True(connection.ValidateAsync().GetAwaiter().GetResult());
        Check.NotNull(connection.State.Profile!.SongPostConfig);
        Check.Equal(500, connection.State.Profile!.SongPostConfig!.MaxLength);
        Check.Equal(3, connection.State.Profile!.SongPostConfig!.Visibilities.Count);

        // Live server config refresh updates limit & visibility options and caches them.
        var liveConfig = connection.GetSongPostConfigAsync().GetAwaiter().GetResult();
        Check.Equal(250, liveConfig.MaxLength);
        Check.Equal("friends", liveConfig.DefaultVisibility);
        Check.Equal("Everyone", liveConfig.Visibilities[0].Label);
        Check.Equal(250, connection.State.Profile!.SongPostConfig!.MaxLength);

        var pngCover = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var posted = connection.CreateSongPostAsync(new GlobeSongPostRequest(
            track: "Digital Love",
            artist: "Daft Punk",
            visibility: "friends",
            album: "Discovery",
            text: "**late night**\r\nsecond line",
            trackUrl: "https://musicbrainz.org/recording/1234",
            cover: pngCover)).GetAwaiter().GetResult();
        Check.Equal("77", posted.PostId);
        Check.NotNull(capturedPayloadJson);
        using (var doc = JsonDocument.Parse(capturedPayloadJson!))
        {
            var root = doc.RootElement;
            Check.Equal("Digital Love", root.GetProperty("track").GetString());
            Check.Equal("Daft Punk", root.GetProperty("artist").GetString());
            Check.Equal("Discovery", root.GetProperty("album").GetString());
            Check.Equal("**late night**\nsecond line", root.GetProperty("text").GetString());
            Check.Equal("friends", root.GetProperty("visibility").GetString());
            Check.Equal("https://musicbrainz.org/recording/1234", root.GetProperty("url").GetString());
            Check.True(root.GetProperty("cover").GetString()!.StartsWith("data:image/png;base64,", StringComparison.Ordinal));
        }

        var emptyCaptionPosted = connection.CreateSongPostAsync(new GlobeSongPostRequest(
            track: "Aerodynamic",
            artist: "Daft Punk",
            visibility: "private")).GetAwaiter().GetResult();
        Check.Equal("78", emptyCaptionPosted.PostId);
        Check.NotNull(capturedEmptyCaptionJson);
        using (var doc = JsonDocument.Parse(capturedEmptyCaptionJson!))
        {
            var root = doc.RootElement;
            Check.Equal("private", root.GetProperty("visibility").GetString());
            Check.False(root.TryGetProperty("text", out _));
            Check.False(root.TryGetProperty("url", out _));
        }

        // Standing restrictions return 403 but must NOT unlink the account.
        GlobeApiException? restrictedError = null;
        try
        {
            _ = connection.CreateSongPostAsync(new GlobeSongPostRequest("One More Time", "Daft Punk", "public"))
                .GetAwaiter().GetResult();
        }
        catch (GlobeApiException ex)
        {
            restrictedError = ex;
        }
        Check.NotNull(restrictedError);
        Check.Equal("standing_restricted", restrictedError!.ErrorCode);
        Check.True(connection.HasStoredToken);
        Check.Equal(GlobeConnectionStatus.Linked, connection.State.Status);
        Check.Null(revokedArgs);

        // Unauthorized (401) revokes the link with PostRequest source.
        Check.Throws<GlobeAuthenticationException>(() =>
            connection.CreateSongPostAsync(new GlobeSongPostRequest("One More Time", "Daft Punk", "public"))
                .GetAwaiter().GetResult());
        Check.False(connection.HasStoredToken);
        Check.Equal(GlobeConnectionStatus.Unlinked, connection.State.Status);
        Check.NotNull(revokedArgs);
        Check.Equal(GlobeLinkRevocationSource.PostRequest, revokedArgs!.Source);
    }

    public static void FetchesTrackInfoRatesAndHandlesRestrictions()
    {
        using var temp = TempDir.Create();
        var secureStore = new MemorySecureCredentialStore();
        secureStore.Write(GlobeConnectionService.TokenCredentialKey, "rating-token");
        var settings = new AppSettingsService(Path.Combine(temp.Path, "settings.json"), secureStore);

        string? capturedQuery = null;
        var capturedRatingBodies = new List<string>();
        var rateAttempt = 0;

        using var httpClient = new HttpClient(new FakeHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/mystral/link/status")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"linked\":true,\"username\":\"listener\",\"name\":\"Listener\",\"cd_count\":0}",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            if (request.RequestUri.AbsolutePath == "/api/mystral/track-info")
            {
                Check.Equal(HttpMethod.Get, request.Method);
                Check.Equal("rating-token", request.Headers.Authorization?.Parameter);
                Check.True(request.Headers.CacheControl?.NoCache == true);
                Check.True(request.Headers.CacheControl?.NoStore == true);
                capturedQuery = request.RequestUri.Query;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"artist\":\"AC/DC\",\"track\":\"T.N.T.\",\"rating_key\":\"AC/DC\\tT.N.T.\",\"can_rate\":true,\"restriction_code\":null,"
                        + "\"rating\":{\"average\":4.25,\"count\":4,\"mine\":5,\"distribution\":[0,0,1,1,2]},"
                        + "\"stats\":{\"plays\":128,\"listeners\":14,\"user_plays\":9},"
                        + "\"fans\":["
                        + "{\"username\":\"@alice\",\"name\":\"Alice\",\"avatar_url\":\"http://localhost:3000/assets/img/pfp/alice.png\",\"plays\":42},"
                        + "{\"username\":\"bob\",\"name\":\"\",\"avatar_url\":\"https://evil.example/avatar.png\",\"plays\":7}"
                        + "],"
                        + "\"posts\":[{\"id\":91,\"username\":\"alice\",\"name\":\"T.N.T.\",\"created_at\":\"2026-12-01T00:00:00Z\"}]}",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            if (request.RequestUri.AbsolutePath == "/api/mystral/track-rating")
            {
                Check.Equal(HttpMethod.Put, request.Method);
                Check.Equal("rating-token", request.Headers.Authorization?.Parameter);
                var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                capturedRatingBodies.Add(body);
                rateAttempt++;

                if (rateAttempt == 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            "{\"rated\":true,\"artist\":\"AC/DC\",\"track\":\"T.N.T.\",\"rating_key\":\"AC/DC\\tT.N.T.\","
                            + "\"rating\":{\"average\":4.0,\"count\":4,\"mine\":4,\"distribution\":[0,0,1,2,1]}}",
                            Encoding.UTF8,
                            "application/json")
                    };
                }

                if (rateAttempt == 2)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            "{\"rated\":true,\"artist\":\"AC/DC\",\"track\":\"T.N.T.\",\"rating_key\":\"AC/DC\\tT.N.T.\","
                            + "\"rating\":{\"average\":4.0,\"count\":3,\"mine\":0,\"distribution\":[0,0,1,1,1]}}",
                            Encoding.UTF8,
                            "application/json")
                    };
                }

                if (rateAttempt == 3)
                {
                    return new HttpResponseMessage(HttpStatusCode.Forbidden)
                    {
                        Content = new StringContent(
                            "{\"error\":\"standing_restricted\",\"code\":\"standing_restricted\",\"message\":\"limited\"}",
                            Encoding.UTF8,
                            "application/json")
                    };
                }

                if (rateAttempt == 4)
                {
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                }

                return new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent(
                        "{\"linked\":false,\"error\":\"mystral_link_invalid\"}",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            throw new InvalidOperationException($"Unexpected path: {request.RequestUri.AbsolutePath}");
        }));

        using var apiClient = new GlobeApiClient(httpClient, new Uri("http://localhost:3000/"));
        using var connection = new GlobeConnectionService(apiClient, secureStore, settings);
        GlobeLinkRevokedEventArgs? revokedArgs = null;
        connection.LinkRevoked += (_, args) => revokedArgs = args;

        Check.True(connection.ValidateAsync().GetAwaiter().GetResult());

        var trackInfo = connection.GetTrackInfoAsync("AC/DC", "T.N.T.").GetAwaiter().GetResult();
        Check.Equal("?artist=AC%2FDC&track=T.N.T.", capturedQuery);
        Check.Equal("AC/DC", trackInfo.Artist);
        Check.Equal("T.N.T.", trackInfo.Track);
        Check.True(trackInfo.CanRate);
        Check.Equal(4.25, trackInfo.Rating.Average);
        Check.Equal(4, trackInfo.Rating.Count);
        Check.Equal(5, trackInfo.Rating.Mine);
        Check.Sequence([0, 0, 1, 1, 2], trackInfo.Rating.Distribution);
        Check.Equal(2, trackInfo.Rating.CountForStars(5));
        Check.Equal(128L, trackInfo.Stats.Plays);
        Check.Equal(14L, trackInfo.Stats.Listeners);
        Check.Equal(9L, trackInfo.Stats.UserPlays);
        Check.Equal(2, trackInfo.Fans.Count);
        Check.Equal("alice", trackInfo.Fans[0].UsernameWithoutAt);
        Check.Equal("http://localhost:3000/assets/img/pfp/alice.png", trackInfo.Fans[0].AvatarUrl);
        Check.Equal(string.Empty, trackInfo.Fans[1].AvatarUrl);
        Check.Equal("bob", trackInfo.Fans[1].DisplayName);
        Check.Equal(1, trackInfo.Posts.Count);
        Check.Equal("91", trackInfo.Posts[0].PostId);

        Check.Throws<ArgumentOutOfRangeException>(() =>
            connection.RateTrackAsync("AC/DC", "T.N.T.", 6).GetAwaiter().GetResult());

        var rated = connection.RateTrackAsync("AC/DC", "T.N.T.", 4).GetAwaiter().GetResult();
        Check.Equal(4, rated.Rating.Mine);
        Check.Sequence([0, 0, 1, 2, 1], rated.Rating.Distribution);
        using (var doc = JsonDocument.Parse(capturedRatingBodies[0]))
        {
            Check.Equal("AC/DC", doc.RootElement.GetProperty("artist").GetString());
            Check.Equal("T.N.T.", doc.RootElement.GetProperty("track").GetString());
            Check.Equal(4, doc.RootElement.GetProperty("stars").GetInt32());
        }

        var cleared = connection.RateTrackAsync("AC/DC", "T.N.T.", 0).GetAwaiter().GetResult();
        Check.Equal(0, cleared.Rating.Mine);
        Check.Equal(3, cleared.Rating.Count);

        // Standing restriction must NOT unlink the account and must use the rating-specific message.
        GlobeApiException? restrictedError = null;
        try
        {
            _ = connection.RateTrackAsync("AC/DC", "T.N.T.", 3).GetAwaiter().GetResult();
        }
        catch (GlobeApiException ex)
        {
            restrictedError = ex;
        }
        Check.NotNull(restrictedError);
        Check.Equal("standing_restricted", restrictedError!.ErrorCode);
        Check.Equal("Your globe account can't rate tracks right now.", restrictedError.Message);
        Check.True(connection.HasStoredToken);
        Check.Equal(GlobeConnectionStatus.Linked, connection.State.Status);
        Check.Null(revokedArgs);

        // Transient outage marks Offline without dropping the token.
        Check.Throws<GlobeUnavailableException>(() =>
            connection.RateTrackAsync("AC/DC", "T.N.T.", 3).GetAwaiter().GetResult());
        Check.Equal(GlobeConnectionStatus.Offline, connection.State.Status);
        Check.True(connection.HasStoredToken);

        // Next rating attempt validates online recovery, then 401 revokes with RatingRequest source.
        Check.Throws<GlobeAuthenticationException>(() =>
            connection.RateTrackAsync("AC/DC", "T.N.T.", 3).GetAwaiter().GetResult());
        Check.False(connection.HasStoredToken);
        Check.Equal(GlobeConnectionStatus.Unlinked, connection.State.Status);
        Check.NotNull(revokedArgs);
        Check.Equal(GlobeLinkRevocationSource.RatingRequest, revokedArgs!.Source);
    }

    public static void FetchesMusicInfoAndRatesArtistAlbumAndTrack()
    {
        using var temp = TempDir.Create();
        var secureStore = new MemorySecureCredentialStore();
        secureStore.Write(GlobeConnectionService.TokenCredentialKey, "music-token");
        var settings = new AppSettingsService(Path.Combine(temp.Path, "settings.json"), secureStore);

        var capturedGetQueries = new List<string>();
        var capturedPutBodies = new List<string>();
        var rateAttempt = 0;

        using var httpClient = new HttpClient(new FakeHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/mystral/link/status")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"linked\":true,\"username\":\"listener\",\"name\":\"Listener\",\"cd_count\":0}",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            if (request.RequestUri.AbsolutePath == "/api/mystral/music-info")
            {
                Check.Equal(HttpMethod.Get, request.Method);
                Check.Equal("music-token", request.Headers.Authorization?.Parameter);
                capturedGetQueries.Add(request.RequestUri.Query);

                if (request.RequestUri.Query.Contains("type=artist", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            "{\"type\":\"artist\",\"artist\":\"Avril Lavigne\",\"name\":\"Avril Lavigne\",\"rating_key\":\"Avril Lavigne\",\"can_rate\":true,"
                            + "\"rating\":{\"average\":4.5,\"count\":2,\"mine\":5,\"distribution\":[0,0,0,1,1]},"
                            + "\"stats\":{\"plays\":55,\"listeners\":3,\"user_plays\":12},"
                            + "\"fans\":["
                            + "{\"username\":\"alice\",\"name\":\"Alice\",\"avatar_url\":\"/uploads/alice.png\",\"plays\":18,\"is_online\":true,\"status\":\"dnd\"},"
                            + "{\"username\":\"bob\",\"name\":\"Bob\",\"avatar_url\":\"https://evil.example/bad.png\",\"plays\":9,\"is_online\":false,\"status\":\"offline\"},"
                            + "{\"username\":\"carol\",\"name\":\"Carol\",\"avatar_url\":\"http://localhost:3000/uploads/carol.png\",\"plays\":4,\"is_online\":true,\"status\":\"idle\"}"
                            + "],\"posts\":[]}",
                            Encoding.UTF8,
                            "application/json")
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"type\":\"album\",\"artist\":\"Avril Lavigne\",\"name\":\"Let Go\",\"rating_key\":\"Avril Lavigne\\tLet Go\",\"can_rate\":true,"
                        + "\"rating\":{\"average\":4.0,\"count\":1,\"mine\":4,\"distribution\":[0,0,0,1,0]},"
                        + "\"stats\":{\"plays\":20,\"listeners\":2,\"user_plays\":5},\"fans\":[],\"posts\":[]}",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            if (request.RequestUri.AbsolutePath == "/api/mystral/music-rating")
            {
                Check.Equal(HttpMethod.Put, request.Method);
                capturedPutBodies.Add(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                rateAttempt++;

                if (rateAttempt == 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            "{\"rated\":true,\"type\":\"artist\",\"artist\":\"Avril Lavigne\",\"name\":\"Avril Lavigne\",\"rating_key\":\"Avril Lavigne\","
                            + "\"rating\":{\"average\":5.0,\"count\":1,\"mine\":5,\"distribution\":[0,0,0,0,1]}}",
                            Encoding.UTF8,
                            "application/json")
                    };
                }

                if (rateAttempt == 2)
                {
                    return new HttpResponseMessage(HttpStatusCode.Forbidden)
                    {
                        Content = new StringContent(
                            "{\"error\":\"standing_restricted\",\"code\":\"standing_restricted\"}",
                            Encoding.UTF8,
                            "application/json")
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            if (request.RequestUri.AbsolutePath == "/uploads/alice.png")
            {
                Check.Equal(HttpMethod.Get, request.Method);
                Check.Null(request.Headers.Authorization);
                var bytes = Png(2, 2, new byte[16]);
                var content = new ByteArrayContent(bytes);
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            }

            throw new InvalidOperationException($"Unexpected path: {request.RequestUri.AbsolutePath}");
        }));

        using var apiClient = new GlobeApiClient(httpClient, new Uri("http://localhost:3000/"));
        using var connection = new GlobeConnectionService(apiClient, secureStore, settings);
        GlobeLinkRevokedEventArgs? revokedArgs = null;
        connection.LinkRevoked += (_, args) => revokedArgs = args;

        Check.True(connection.ValidateAsync().GetAwaiter().GetResult());

        var artistInfo = connection.GetMusicInfoAsync(GlobeMusicEntityType.Artist, "Avril Lavigne", "Avril Lavigne").GetAwaiter().GetResult();
        Check.Equal("?type=artist&name=Avril%20Lavigne", capturedGetQueries[0]);
        Check.Equal(GlobeMusicEntityType.Artist, artistInfo.EntityType);
        Check.Equal(4.5, artistInfo.Rating.Average);
        Check.Equal(5, artistInfo.Rating.Mine);
        Check.Equal(55L, artistInfo.Stats.Plays);
        Check.Equal(3, artistInfo.Fans.Count);
        Check.True(artistInfo.Fans[0].IsOnline);
        Check.Equal("dnd", artistInfo.Fans[0].Status);
        Check.Equal("http://localhost:3000/uploads/alice.png", artistInfo.Fans[0].AvatarUrl);
        Check.False(artistInfo.Fans[1].IsOnline);
        Check.Equal("offline", artistInfo.Fans[1].Status);
        Check.Equal(string.Empty, artistInfo.Fans[1].AvatarUrl);
        Check.True(artistInfo.Fans[2].IsOnline);
        Check.Equal("idle", artistInfo.Fans[2].Status);

        var downloadedAvatar = connection.DownloadAvatarBytesAsync(artistInfo.Fans[0].AvatarUrl).GetAwaiter().GetResult();
        Check.NotNull(downloadedAvatar);
        Check.True(downloadedAvatar!.Length > 0);
        var rejectedAvatar = connection.DownloadAvatarBytesAsync("https://evil.example/bad.png").GetAwaiter().GetResult();
        Check.Null(rejectedAvatar);

        var albumInfo = connection.GetMusicInfoAsync(GlobeMusicEntityType.Album, "Avril Lavigne", "Let Go").GetAwaiter().GetResult();
        Check.Equal("?type=album&artist=Avril%20Lavigne&name=Let%20Go", capturedGetQueries[1]);
        Check.Equal(GlobeMusicEntityType.Album, albumInfo.EntityType);
        Check.Equal(4, albumInfo.Rating.Mine);

        var ratedArtist = connection.RateMusicAsync(GlobeMusicEntityType.Artist, "Avril Lavigne", "Avril Lavigne", 5).GetAwaiter().GetResult();
        Check.Equal(5, ratedArtist.Rating.Mine);
        using (var doc = JsonDocument.Parse(capturedPutBodies[0]))
        {
            Check.Equal("artist", doc.RootElement.GetProperty("type").GetString());
            Check.Equal("Avril Lavigne", doc.RootElement.GetProperty("name").GetString());
            Check.False(doc.RootElement.TryGetProperty("artist", out _));
            Check.Equal(5, doc.RootElement.GetProperty("stars").GetInt32());
        }

        GlobeApiException? restrictedAlbum = null;
        try
        {
            _ = connection.RateMusicAsync(GlobeMusicEntityType.Album, "Avril Lavigne", "Let Go", 3).GetAwaiter().GetResult();
        }
        catch (GlobeApiException ex)
        {
            restrictedAlbum = ex;
        }
        Check.NotNull(restrictedAlbum);
        Check.Equal("standing_restricted", restrictedAlbum!.ErrorCode);
        Check.Equal("Your globe account can't rate albums right now.", restrictedAlbum.Message);
        Check.True(connection.HasStoredToken);
        Check.Null(revokedArgs);

        Check.Throws<GlobeAuthenticationException>(() =>
            connection.RateMusicAsync(GlobeMusicEntityType.Album, "Avril Lavigne", "Let Go", 3).GetAwaiter().GetResult());
        Check.False(connection.HasStoredToken);
        Check.Equal(GlobeLinkRevocationSource.RatingRequest, revokedArgs!.Source);
    }
}

static class PlayerMotionTests
{
    public static void HoldsLayoutDuringResize()
    {
        var host = new Wpf.Grid();
        var slide = new TranslateTransform();
        var surface = new Wpf.Grid { RenderTransform = slide };
        var cover = new Wpf.Border
        {
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            Width = 64,
            Height = 64
        };
        host.Children.Add(surface);
        surface.Children.Add(cover);
        void Arrange(double width, double height)
        {
            var size = new System.Windows.Size(width, height);
            host.Measure(size);
            host.Arrange(new System.Windows.Rect(size));
        }

        Arrange(420, 147);
        var original = PlayerMotion.Bounds(cover, host);
        var offset = new TranslateTransform();
        PlayerMotion.HoldLayout(surface, offset, () =>
        {
            foreach (var (width, height, x, y) in new[]
            {
                (352, 147, 0, 0), (352, 352, 34, 0),
                (980, 520, -150, -10), (1920, 1080, -152, -138)
            })
            {
                offset.X = -x;
                offset.Y = -y;
                Arrange(width, height);
                Check.Equal(new System.Windows.Size(420, 147), surface.RenderSize);
                var displayed = PlayerMotion.Bounds(cover, host);
                displayed.Offset(x, y);
                Check.Equal(original, displayed);
            }
        });
        Arrange(352, 352);
        Check.Equal(new System.Windows.Size(352, 352), surface.RenderSize);
        Check.True(ReferenceEquals(slide, surface.RenderTransform));
        Check.Equal(new System.Windows.Rect(144, 144, 64, 64), PlayerMotion.Bounds(cover, host));
    }

    public static void ResizesWithArtwork()
    {
        // Offset the cover within a card and place the window on a monitor
        // left of the primary. Verify the pixels supplied for the native
        // resize, independently of where WPF arranges the following frame.
        var window = new Wpf.Canvas();
        var cover = new Wpf.Border { Background = Brushes.Red, Width = 64, Height = 64 };
        window.Children.Add(cover);
        var compact = new System.Windows.Rect(-480, 300, 352, 172);
        var fullscreen = new System.Windows.Rect(-1920, 0, 1920, 1080);
        foreach (var scale in new[] { 1.0, 1.5 })
        foreach (var (from, to) in new[] { (compact, fullscreen), (fullscreen, compact) })
        {
            Wpf.Canvas.SetLeft(cover, compact.Left - from.Left + 16);
            Wpf.Canvas.SetTop(cover, compact.Top - from.Top + 38);
            window.Measure(from.Size);
            window.Arrange(new System.Windows.Rect(from.Size));
            var origin = new System.Windows.Point(from.Left * scale, from.Top * scale);
            var frame = PlayerWindowFrame.Capture(window, origin, to, new System.Windows.DpiScale(scale, scale), [cover])!;
            var stride = frame.Pixels.PixelWidth * 4;
            var pixels = new byte[stride * frame.Pixels.PixelHeight];
            frame.Pixels.CopyPixels(pixels, stride, 0);
            var x = (int)((compact.Left + 16 - to.Left) * scale) - frame.Offset.X;
            var y = (int)((compact.Top + 38 - to.Top) * scale) - frame.Offset.Y;
            var side = (int)(64 * scale);
            byte Alpha(int dx, int dy) => pixels[(y + dy) * stride + (x + dx) * 4 + 3];
            Check.Equal((byte)255, Alpha(0, 0));
            Check.Equal((byte)255, Alpha(side - 1, side - 1));
            Check.Equal((byte)0, Alpha(-1, 0));
            Check.Equal((byte)0, Alpha(0, side));
        }
    }

    public static void AlignsInformationCard()
    {
        foreach (var side in new[] { false, true })
        foreach (var scale in new[] { 1.0, 0.75, 0.6 })
        {
            var card = new System.Windows.Rect(side ? 34 : 0, side ? 0 : 25, 352, 90);
            var thumbnail = new System.Windows.Rect(card.X + 15, card.Y + 13, 66, 66);
            var target = new System.Windows.Rect(371, 48, 66, 66);
            target.Scale(1 / scale, 1 / scale);
            var transform = PlayerMotion.AlignFrame(thumbnail, target);
            var frame = transform.TransformBounds(thumbnail);
            var glass = transform.TransformBounds(card);
            frame.Scale(scale, scale);
            glass.Scale(scale, scale);
            Check.True((frame.TopLeft - new System.Windows.Point(371, 48)).Length < 0.001);
            Check.True((frame.BottomRight - new System.Windows.Point(437, 114)).Length < 0.001);
            Check.True((glass.TopLeft - new System.Windows.Point(356, 35)).Length < 0.001);
            Check.True((glass.BottomRight - new System.Windows.Point(708, 125)).Length < 0.001);
        }
    }

    public static void ReversesInPlace()
    {
        var host = new Wpf.Canvas();
        var art = new Wpf.Border { Width = 350, Height = 350 };
        Wpf.Canvas.SetLeft(art, 25);
        Wpf.Canvas.SetTop(art, 10);
        host.Children.Add(art);
        var size = new System.Windows.Size(800, 600);
        void Layout()
        {
            host.Measure(size);
            host.Arrange(new System.Windows.Rect(size));
            // A disconnected Canvas has no presentation source to flush
            // child-only arrange invalidations between frames.
            art.Arrange(new System.Windows.Rect(25, 10, 350, 350));
        }

        Layout();
        var cover = new System.Windows.Rect(41, 48, 64, 64);
        PlayerMotion.Move(art, host, 340, from: cover);
        Layout();
        Check.Equal(cover, PlayerMotion.Bounds(art, host));
        Check.Equal(new System.Windows.Size(350, 350), art.RenderSize);

        // Simulate a partially completed entrance, then reverse from that
        // exact frame. The new endpoint must use the original layout offset.
        art.RenderTransform = new MatrixTransform(0.5, 0, 0, 0.5, 8, 18);
        Layout();
        var current = PlayerMotion.Bounds(art, host);
        Check.Equal(new System.Windows.Rect(33, 28, 175, 175), current);
        PlayerMotion.Move(art, host, 280, to: cover);
        Layout();
        Check.Equal(current, PlayerMotion.Bounds(art, host));
        Check.Equal(new System.Windows.Size(350, 350), art.RenderSize);
    }
}

static class PlaybackPillTests
{
    public static void RegularLyricsLayout()
    {
        var origin = new System.Windows.Point(150, 100);
        var desktop = new System.Windows.Rect(0, 0, 1200, 800);
        Check.Equal(new System.Windows.Rect(150, 75, 352, 620), MainWindow.GetLyricsBounds(origin, false, desktop));
        Check.Equal(new System.Windows.Rect(116, 100, 420, 595), MainWindow.GetLyricsBounds(origin, true, desktop));

        var shortDisplay = new System.Windows.Rect(-1200, 0, 1200, 500);
        Check.Equal(new System.Windows.Rect(-420, 0, 420, 500),
            MainWindow.GetLyricsBounds(new System.Windows.Point(-60, 480), true, shortDisplay));
    }

    public static void LyricsGlow()
    {
        foreach (var secondary in new[] { false, true })
        {
            CheckLyricsGlow(310, 22, 22, 22, 13, secondary);
            CheckLyricsGlow(251, 16, 14, 15.5, 8, secondary);
            CheckLyricsGlow(944, 40, 40, 38, 22, secondary);
        }
    }

    private static void CheckLyricsGlow(int width, int left, int right, double fontSize, int padding, bool secondary)
    {
        const int height = 200;
        var stack = new System.Windows.Controls.StackPanel
        {
            Margin = new System.Windows.Thickness(left, 16, right, 132)
        };
        var viewer = new System.Windows.Controls.ScrollViewer
        {
            Content = stack,
            HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Hidden
        };
        var visuals = new List<MainWindow.LyricVisual>();
        var line = new LyricLine(TimeSpan.Zero, "Holding a note over two lines")
        {
            Alignment = secondary ? LyricVocalAlignment.Secondary : LyricVocalAlignment.Primary
        };
        MainWindow.AddHighlightedLyricBlock(stack, new List<System.Windows.Controls.TextBlock>(), visuals,
            line.Text, fontSize, 0.3, new System.Windows.Thickness(0, padding, 0, padding), Colors.White, line);
        var visual = visuals.Single();
        var text = visual.Karaoke!.Main;
        text.Overlay.Visibility = System.Windows.Visibility.Visible;
        text.Overlay.Opacity = 1;
        text.Glow.BlurRadius = text.GlowRadius * 1.6;
        text.Glow.Opacity = 0.74;
        viewer.Measure(new System.Windows.Size(width, height));
        viewer.Arrange(new System.Windows.Rect(0, 0, width, height));
        viewer.UpdateLayout();
        Check.True(Math.Abs(visual.Row.ActualWidth - width) < 0.01);
        Check.True(Math.Abs(text.Base.TranslatePoint(new System.Windows.Point(), viewer).X - left) < 0.01);
        Check.True(Math.Abs(text.Base.ActualWidth - (width - left - right)) < 0.01);

        // With the band still hidden, only the karaoke glow can light the gutter.
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(viewer);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        var sampleX = secondary ? width - right + 3 : left - 4;
        Check.True(Enumerable.Range(0, height).Any(y => pixels[(y * width + sampleX) * 4 + 3] > 0),
            $"Missing glow outside the {line.Alignment} text at font size {fontSize}.");
        foreach (var layer in new[] { visual.FillLayer, visual.TopEdgeLayer, visual.BottomEdgeLayer })
        {
            Check.True(Math.Abs(layer.ActualWidth - width) < 0.01);
            Check.True(layer.OpacityMask is LinearGradientBrush fade
                && fade.GradientStops.First().Color.A == 0 && fade.GradientStops.Last().Color.A == 0);
        }
    }

    public static void TintsBlueControls()
    {
        var effect = new PlaybackAccentEffect();
        var surface = new System.Windows.Controls.Border { Effect = effect };
        surface.Measure(new System.Windows.Size(12, 12));
        surface.Arrange(new System.Windows.Rect(0, 0, 12, 12));

        Color Render(Color input)
        {
            surface.Background = new SolidColorBrush(input);
            surface.UpdateLayout();
            var bitmap = new RenderTargetBitmap(12, 12, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var pixel = new byte[4];
            bitmap.CopyPixels(new System.Windows.Int32Rect(6, 6, 1, 1), pixel, 4, 0);
            return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
        }

        var blue = Color.FromRgb(13, 115, 217);
        var original = Render(blue);
        effect.SetTint(Color.FromRgb(0, 24, 4), immediate: true);
        var enamel = Render(blue);
        Check.True(enamel.G > 180 && enamel.R < 70 && enamel.B < 100);
        Check.True(Render(Color.FromRgb(85, 181, 255)).G > enamel.G);
        Check.True(Render(Color.FromRgb(5, 35, 82)).G < enamel.G);
        Check.Equal((byte)128, Render(Color.FromArgb(128, 13, 115, 217)).A);
        Check.Equal(Colors.Red, Render(Colors.Red));
        Check.Equal(Colors.White, Render(Colors.White));
        Check.Equal(Colors.Gray, Render(Colors.Gray));

        effect.SetTint(Colors.Blue, immediate: true);
        Check.True(Render(blue).G > 50);
        effect.SetTint(Colors.Yellow, immediate: true);
        Check.True(Render(blue).R < 205);
        effect.SetTint(Colors.HotPink, immediate: false);
        Check.True(effect.HasAnimatedProperties);
        effect.SetTint(null, immediate: true);
        Check.False(effect.HasAnimatedProperties);
        Check.Equal(original, Render(blue));
        effect.SetTint(Colors.Black, immediate: true);
        Check.Equal(original, Render(blue));
    }

    public static void RendersSessionStateAndCentersTransport()
    {
        var pill = new PlaybackPill();
        Check.False(pill.StopButton.IsEnabled);
        var play = pill.PlayPauseIcon.Source;
        Check.NotNull(play);
        var active = MediaSnapshot.Empty with
        {
            HasSession = true, IsPlaying = true, CanPause = true, CanPrevious = true, CanNext = true,
            CanStop = true
        };
        pill.SetPlaybackState(active);
        Check.True(pill.StopButton.IsEnabled);
        Check.False(ReferenceEquals(play, pill.PlayPauseIcon.Source));
        Check.Equal("Pause", pill.PlayPauseButton.ToolTip);
        foreach (var button in new[] { pill.LyricsButton, pill.InfoButton })
        {
            var icon = (System.Windows.Controls.Image)button.Content;
            Check.True(icon.Source is DrawingImage { Width: 25, Height: 25 });
        }
        pill.LyricsButton.Visibility = pill.VolumeButton.Visibility = pill.VolumeSlider.Visibility = System.Windows.Visibility.Visible;
        pill.VolumeSlider.Value = 70;
        pill.SetVolumeIcon(70, false);
        foreach (var width in new[] { 328, 402 })
        {
            pill.Measure(new System.Windows.Size(width, 51));
            pill.Arrange(new System.Windows.Rect(0, 0, width, 51));
            pill.UpdateLayout();
            var center = pill.PlayPauseButton.TranslatePoint(new System.Windows.Point(22, 25), pill);
            Check.Equal(width / 2d, center.X);
            Check.True(pill.VolumeSlider.ActualWidth >= 59);
            double Left(System.Windows.FrameworkElement item) => item.TranslatePoint(new System.Windows.Point(), pill).X;
            Check.True(Left(pill.LyricsButton) < Left(pill.InfoButton) && Left(pill.InfoButton) < Left(pill.StopButton));
            Check.True(Left(pill.VolumeSlider) > Left(pill.VolumeButton) && Left(pill.VolumeButton) > center.X);
            Check.True(pill.Shell.Data.FillContains(center));
            Check.False(pill.Shell.Data.FillContains(new System.Windows.Point(1, 1)));
            Check.True(((BitmapSource)pill.PlayPauseIcon.Source).PixelWidth > 0);
            Check.False(pill.Rim.IsFrozen || pill.TopStop.IsFrozen);
            pill.TopStop.Color = Colors.RoyalBlue;
            pill.Rim.Color = Colors.SlateBlue;
            var track = (System.Windows.Controls.Primitives.Track)pill.VolumeSlider.Template.FindName("PART_Track", pill.VolumeSlider);
            Check.Equal(12d, track.Thumb.ActualWidth);

            var cap = (System.Windows.Controls.Border)VisualTreeHelper.GetChild(pill.LyricsButton, 0);
            Check.Equal(3d, Left(cap));
            Check.Equal(new System.Windows.CornerRadius(12.5, 4, 4, 12.5), cap.CornerRadius);
            Check.Equal(25d, pill.InfoButton.ActualWidth);
            var moreLeft = Left(pill.InfoButton);
            pill.LyricsButton.Visibility = System.Windows.Visibility.Collapsed;
            pill.UpdateLayout();
            Check.True(Left(pill.InfoButton) < moreLeft);
            Check.Equal(25d, pill.InfoButton.ActualWidth);
            Check.Equal(pill.InfoButton.ActualWidth, pill.InfoButton.ActualHeight);
            pill.LyricsButton.Visibility = System.Windows.Visibility.Visible;
        }

        pill.SetPlaybackState(MediaSnapshot.Empty);
        Check.False(pill.StopButton.IsEnabled);
        Check.False(pill.PlayPauseButton.IsEnabled);
    }
}

static class WmpStarRatingTests
{
    public static void MapsSpritesQuantizesAveragesAndHandlesInteraction()
    {
        // Verify WMP12 33-frame 429x16 sprite geometry and loaded frozen slices.
        Check.Equal(new System.Windows.Int32Rect(0, 0, 13, 16), WmpStarSprites.GetFrameRect(WmpStarSpriteState.Empty));
        Check.Equal(new System.Windows.Int32Rect(65, 0, 13, 16), WmpStarSprites.GetFrameRect(WmpStarSpriteState.UserFilled));
        Check.Equal(new System.Windows.Int32Rect(130, 0, 13, 16), WmpStarSprites.GetFrameRect(WmpStarSpriteState.HoverOutline));
        Check.Equal(new System.Windows.Int32Rect(195, 0, 13, 16), WmpStarSprites.GetFrameRect(WmpStarSpriteState.HoverFilled));
        Check.Equal(new System.Windows.Int32Rect(260, 0, 13, 16), WmpStarSprites.GetFrameRect(WmpStarSpriteState.Disabled));
        Check.Equal(new System.Windows.Int32Rect(325, 0, 13, 16), WmpStarSprites.GetFrameRect(WmpStarSpriteState.AverageFilled));
        Check.Equal(new System.Windows.Int32Rect(390, 0, 13, 16), WmpStarSprites.GetFrameRect(WmpStarSpriteState.AverageQuarter));
        Check.Equal(new System.Windows.Int32Rect(403, 0, 13, 16), WmpStarSprites.GetFrameRect(WmpStarSpriteState.AverageHalf));
        Check.Equal(new System.Windows.Int32Rect(416, 0, 13, 16), WmpStarSprites.GetFrameRect(WmpStarSpriteState.AverageThreeQuarter));

        foreach (var state in Enum.GetValues<WmpStarSpriteState>())
        {
            var sprite = WmpStarSprites.GetStarSprite(state);
            Check.NotNull(sprite);
            Check.Equal(13, sprite!.PixelWidth);
            Check.Equal(16, sprite.PixelHeight);
            Check.True(sprite.IsFrozen);
        }

        var blueBar = WmpStarSprites.GetGlossyBlueBarSprite();
        Check.NotNull(blueBar);
        Check.Equal(40, blueBar!.PixelWidth);
        Check.Equal(6, blueBar.PixelHeight);
        Check.True(blueBar.IsFrozen);

        // Quarter-precision average quantization.
        Check.Equal(WmpStarSpriteState.AverageFilled, WmpStarSprites.GetAverageStarState(1, 3.25));
        Check.Equal(WmpStarSpriteState.AverageFilled, WmpStarSprites.GetAverageStarState(3, 3.25));
        Check.Equal(WmpStarSpriteState.AverageQuarter, WmpStarSprites.GetAverageStarState(4, 3.25));
        Check.Equal(WmpStarSpriteState.Empty, WmpStarSprites.GetAverageStarState(5, 3.25));
        Check.Equal(WmpStarSpriteState.AverageHalf, WmpStarSprites.GetAverageStarState(4, 3.5));
        Check.Equal(WmpStarSpriteState.AverageThreeQuarter, WmpStarSprites.GetAverageStarState(4, 3.75));
        Check.Equal(WmpStarSpriteState.AverageFilled, WmpStarSprites.GetAverageStarState(4, 3.9));

        // Distribution math.
        Check.Equal(0d, WmpStarSprites.GetDistributionBarFraction(0, 0));
        Check.Equal(0, WmpStarSprites.GetDistributionPercent(0, 0));
        Check.Equal(0.5d, WmpStarSprites.GetDistributionBarFraction(2, 4));
        Check.Equal(50, WmpStarSprites.GetDistributionPercent(2, 4));
        Check.Equal(100, WmpStarSprites.GetDistributionPercent(5, 5));

        // Interactive WmpStarRating transitions.
        var ratingControl = new WmpStarRating();
        var selectedEvents = new List<int>();
        var hoverEvents = new List<int>();
        ratingControl.RatingSelected += stars => selectedEvents.Add(stars);
        ratingControl.HoveredStarsChanged += stars => hoverEvents.Add(stars);

        ratingControl.SetRating(average: 3.5, userRating: 0);
        Check.Equal(WmpStarSpriteState.AverageFilled, ratingControl.GetDisplayedState(3));
        Check.Equal(WmpStarSpriteState.AverageHalf, ratingControl.GetDisplayedState(4));
        Check.Equal(WmpStarSpriteState.Empty, ratingControl.GetDisplayedState(5));

        ratingControl.SimulateHover(4);
        Check.Sequence([4], hoverEvents);
        Check.Equal(WmpStarSpriteState.HoverFilled, ratingControl.GetDisplayedState(4));
        Check.Equal(WmpStarSpriteState.HoverOutline, ratingControl.GetDisplayedState(5));

        ratingControl.SimulateClick(4);
        Check.Sequence([4], selectedEvents);

        // User rating switches display to gold stars; clicking the same star emits 0 (clear).
        ratingControl.SimulateHover(0);
        ratingControl.SetRating(average: 4.0, userRating: 4);
        Check.Equal(WmpStarSpriteState.UserFilled, ratingControl.GetDisplayedState(4));
        Check.Equal(WmpStarSpriteState.Empty, ratingControl.GetDisplayedState(5));
        ratingControl.SimulateClick(4);
        Check.Sequence([4, 0], selectedEvents);

        // Busy and disabled modes block clicks.
        ratingControl.IsBusy = true;
        ratingControl.SimulateClick(2);
        Check.Sequence([4, 0], selectedEvents);
        ratingControl.IsBusy = false;
        ratingControl.IsRatingEnabled = false;
        Check.Equal(WmpStarSpriteState.Disabled, ratingControl.GetDisplayedState(5));
        ratingControl.SimulateClick(2);
        Check.Sequence([4, 0], selectedEvents);

        // GlobeTrackRatingCard handles live updates and forwards submissions.
        var card = new GlobeTrackRatingCard();
        var cardSubmissions = new List<int>();
        card.RatingSubmitted += stars => cardSubmissions.Add(stars);
        card.Update(
            new GlobeRatingSummary(4.25, 4, 0, [0, 0, 1, 1, 2]),
            canRate: true,
            isBusy: false,
            animateBars: false);
        card.StarRatingControl.SimulateClick(5);
        Check.Sequence([5], cardSubmissions);
        card.Update(
            new GlobeRatingSummary(4.4, 5, 5, [0, 0, 1, 1, 3]),
            canRate: true,
            isBusy: true,
            animateBars: false);
        card.Update(
            new GlobeRatingSummary(4.4, 5, 5, [0, 0, 1, 1, 3]),
            canRate: false,
            isBusy: false,
            restrictionMessage: "Your globe account can't rate tracks right now.",
            animateBars: false);
        card.StarRatingControl.SimulateClick(2);
        Check.Sequence([5], cardSubmissions);

        // Shared animated busy wheel, lyrics-style loading card, and image loading veil reuse LoadingVeilAssets frames.
        Check.True(LoadingVeilAssets.BusyWheelFrames.Count > 0);
        var busyWheel = new BusyWheelImage();
        Check.NotNull(busyWheel.Source);
        Check.Equal(0, BusyWheelImage.ActiveWheelCountFor(busyWheel.Dispatcher));
        var loadingCard = BusyWheelImage.CreateLoadingCard("Loading globe ratings...");
        Check.NotNull(loadingCard.Child);

        var grayscale = LoadingVeilAssets.CreateGrayscale(LoadingVeilAssets.BusyWheelFrames[0]);
        Check.NotNull(grayscale);
        var imageVeil = new ImageLoadingVeil(grayscale, spinnerSize: 26);
        Check.True(imageVeil.IsLoading);
        Check.Equal(4, imageVeil.Children.Count);
        imageVeil.Reveal(animate: false);
        Check.False(imageVeil.IsLoading);
        Check.Equal(System.Windows.Visibility.Collapsed, imageVeil.Visibility);

        // Safe globe URL builder enforces exact origin match and rejects userinfo / cross-host paths.
        var prodBase = new Uri("https://chat.ponkis.xyz/");
        Check.True(MusicInfoPanel.TryBuildSafeGlobeUri(prodBase, "users/alice?post=42", out var validUri));
        Check.Equal("https://chat.ponkis.xyz/users/alice?post=42", validUri.AbsoluteUri);
        Check.False(MusicInfoPanel.TryBuildSafeGlobeUri(prodBase, "https://evil.example/users/alice", out _));
        Check.False(MusicInfoPanel.TryBuildSafeGlobeUri(new Uri("https://user:pass@chat.ponkis.xyz/"), "users/alice", out _));
    }
}

static class LocalScrobbleCacheServiceTests
{
    public static void ManagesHistory()
    {
        using var temp = TempDir.Create();
        var path = Path.Combine(temp.Path, "scrobbles.json");
        var service = new LocalScrobbleCacheService(path);
        ScrobbleRecord? raised = null;
        service.ScrobbleAdded += (_, record) => raised = record;

        var older = Record("Old", timestamp: 1);
        var newer = Record("New", timestamp: 2);
        service.AddRecord(older);
        service.AddRecord(newer);

        Check.Same(newer, raised);
        var records = service.LoadAllRecords();
        Check.Sequence(["New", "Old"], records.Select(r => r.Title));

        service.RemoveRecord(older);
        Check.Sequence(["New"], service.LoadAllRecords().Select(r => r.Title));

        service.RemoveRecords([newer, Record("Missing", timestamp: 99)]);
        Check.Empty(service.LoadAllRecords());

        var many = Enumerable.Range(0, 10000).Select(i => Record($"Track {i}", i)).ToList();
        File.WriteAllText(path, JsonSerializer.Serialize(many));
        service.AddRecord(Record("Newest", 10001));
        var capped = service.LoadAllRecords();
        Check.Equal(10000, capped.Count);
        Check.Equal("Newest", capped[0].Title);
        Check.Equal("Track 9998", capped[^1].Title);

        File.WriteAllText(path, "not json");
        Check.Empty(service.LoadAllRecords());
        Check.True(service.ClearHistory());
        Check.False(File.Exists(path));
    }
}

static class PlaybackTimelineStabilizerTests
{
    public static void StabilizesSourceUpdatesAndSeeks()
    {
        var start = new DateTimeOffset(2026, 7, 17, 12, 0, 0, TimeSpan.Zero);
        var duration = TimeSpan.FromMinutes(3);

        var validAnchor = PlaybackTimelineStabilizer.ResolveSourceAnchorTimestamp(
            start,
            start + TimeSpan.FromSeconds(5),
            duration,
            out var validAnchorIsReliable);
        Check.Equal(start, validAnchor);
        Check.True(validAnchorIsReliable);
        Check.Equal(
            TimeSpan.FromSeconds(45),
            PlaybackTimelineStabilizer.ProjectSourcePosition(
                TimeSpan.FromSeconds(40),
                duration,
                isPlaying: true,
                sourceUpdatedAt: validAnchor,
                observedAt: start + TimeSpan.FromSeconds(5)));

        var fallbackAnchor = PlaybackTimelineStabilizer.ResolveSourceAnchorTimestamp(
            default,
            start,
            duration,
            out var fallbackAnchorIsReliable);
        Check.Equal(start, fallbackAnchor);
        Check.False(fallbackAnchorIsReliable);
        Check.Equal(
            TimeSpan.FromSeconds(40),
            PlaybackTimelineStabilizer.ProjectSourcePosition(
                TimeSpan.FromSeconds(40),
                duration,
                isPlaying: false,
                sourceUpdatedAt: validAnchor,
                observedAt: start + TimeSpan.FromSeconds(5)));

        var stabilizer = new PlaybackTimelineStabilizer();
        Check.Equal(
            TimeSpan.FromSeconds(40),
            stabilizer.Observe(
                "spotify|song",
                hasSession: true,
                TimeSpan.FromSeconds(40),
                duration,
                isPlaying: true,
                timelineUpdatedAt: start,
                hasReliableTimelineUpdatedAt: true,
                observedAt: start));
        Check.Equal(TimeSpan.FromSeconds(42), stabilizer.GetPosition(start + TimeSpan.FromSeconds(2)));

        // Re-reading the same source anchor projects forward instead of resetting
        // the display to the old raw position on every GSMTC poll.
        Check.Equal(
            TimeSpan.FromSeconds(42),
            stabilizer.Observe(
                "spotify|song",
                hasSession: true,
                TimeSpan.FromSeconds(40),
                duration,
                isPlaying: true,
                timelineUpdatedAt: start,
                hasReliableTimelineUpdatedAt: true,
                observedAt: start + TimeSpan.FromSeconds(2)));

        // A malformed same-track snapshot with no duration must preserve the
        // established timeline instead of resetting the player to 0:00.
        Check.Equal(
            TimeSpan.FromMilliseconds(42500),
            stabilizer.Observe(
                "spotify|song",
                hasSession: true,
                TimeSpan.Zero,
                TimeSpan.Zero,
                isPlaying: true,
                timelineUpdatedAt: default,
                hasReliableTimelineUpdatedAt: false,
                observedAt: start + TimeSpan.FromMilliseconds(2500)));
        Check.Equal(duration, stabilizer.Duration);

        // Chrome can publish a default timestamp and a one-off 0 position. Two
        // frozen observations must not rewind a timeline that is still playing.
        Check.Equal(
            TimeSpan.FromSeconds(43),
            stabilizer.Observe(
                "spotify|song",
                hasSession: true,
                TimeSpan.Zero,
                duration,
                isPlaying: true,
                timelineUpdatedAt: start + TimeSpan.FromSeconds(3),
                hasReliableTimelineUpdatedAt: false,
                observedAt: start + TimeSpan.FromSeconds(3)));
        Check.Equal(
            TimeSpan.FromSeconds(45),
            stabilizer.Observe(
                "spotify|song",
                hasSession: true,
                TimeSpan.Zero,
                duration,
                isPlaying: true,
                timelineUpdatedAt: start + TimeSpan.FromSeconds(5),
                hasReliableTimelineUpdatedAt: false,
                observedAt: start + TimeSpan.FromSeconds(5)));

        // Even an advancing reset stays filtered when Chrome supplied no reliable
        // anchor timestamp.
        Check.Equal(
            TimeSpan.FromMilliseconds(46500),
            stabilizer.Observe(
                "spotify|song",
                hasSession: true,
                TimeSpan.FromMilliseconds(1500),
                duration,
                isPlaying: true,
                timelineUpdatedAt: start + TimeSpan.FromMilliseconds(6500),
                hasReliableTimelineUpdatedAt: false,
                observedAt: start + TimeSpan.FromMilliseconds(6500)));

        // A deliberate external backwards seek is accepted only after two
        // coherent observations backed by a credible source anchor.
        Check.Equal(
            TimeSpan.FromSeconds(47),
            stabilizer.Observe(
                "spotify|song",
                hasSession: true,
                TimeSpan.FromSeconds(2),
                duration,
                isPlaying: true,
                timelineUpdatedAt: start + TimeSpan.FromSeconds(7),
                hasReliableTimelineUpdatedAt: true,
                observedAt: start + TimeSpan.FromSeconds(7)));
        Check.Equal(
            TimeSpan.FromSeconds(3),
            stabilizer.Observe(
                "spotify|song",
                hasSession: true,
                TimeSpan.FromSeconds(2),
                duration,
                isPlaying: true,
                timelineUpdatedAt: start + TimeSpan.FromSeconds(7),
                hasReliableTimelineUpdatedAt: true,
                observedAt: start + TimeSpan.FromSeconds(8)));

        // Mystral's own seek is immediate, while the stale response emitted by
        // the source right after the command remains fenced out.
        Check.Equal(
            TimeSpan.FromSeconds(80),
            stabilizer.BeginSeek(
                "spotify|song",
                TimeSpan.FromSeconds(80),
                duration,
                isPlaying: true,
                startedAt: start + TimeSpan.FromSeconds(9)));
        Check.Equal(
            TimeSpan.FromMilliseconds(80100),
            stabilizer.Observe(
                "spotify|song",
                hasSession: true,
                TimeSpan.FromSeconds(2),
                duration,
                isPlaying: true,
                timelineUpdatedAt: start + TimeSpan.FromMilliseconds(9100),
                hasReliableTimelineUpdatedAt: false,
                observedAt: start + TimeSpan.FromMilliseconds(9100)));
        Check.Equal(
            TimeSpan.FromSeconds(81),
            stabilizer.Observe(
                "spotify|song",
                hasSession: true,
                TimeSpan.FromSeconds(81),
                duration,
                isPlaying: true,
                timelineUpdatedAt: start + TimeSpan.FromSeconds(10),
                hasReliableTimelineUpdatedAt: false,
                observedAt: start + TimeSpan.FromSeconds(10)));

        // A track change is an explicit discontinuity and resets immediately.
        Check.Equal(
            TimeSpan.Zero,
            stabilizer.Observe(
                "chrome|next-song",
                hasSession: true,
                TimeSpan.Zero,
                duration,
                isPlaying: true,
                timelineUpdatedAt: start + TimeSpan.FromSeconds(11),
                hasReliableTimelineUpdatedAt: false,
                observedAt: start + TimeSpan.FromSeconds(11)));

        Check.True(PlaybackTimelineStabilizer.IsPlaybackRestart(
            TimeSpan.FromSeconds(178),
            TimeSpan.FromSeconds(2),
            duration));
        Check.False(PlaybackTimelineStabilizer.IsPlaybackRestart(
            TimeSpan.FromSeconds(90),
            TimeSpan.FromSeconds(2),
            duration));
        Check.False(PlaybackTimelineStabilizer.IsPlaybackRestart(
            TimeSpan.FromSeconds(178),
            TimeSpan.FromSeconds(172),
            duration));
        Check.False(PlaybackTimelineStabilizer.IsPlaybackRestart(
            TimeSpan.FromSeconds(13),
            TimeSpan.Zero,
            TimeSpan.FromSeconds(14)));

        // A same-track loop is accepted after a second coherent near-start
        // observation. The first zero remains fenced as possible provider jitter.
        var reliableRestart = new PlaybackTimelineStabilizer();
        Check.Equal(
            TimeSpan.FromSeconds(178),
            reliableRestart.Observe(
                "spotify|looping-song",
                hasSession: true,
                TimeSpan.FromSeconds(178),
                duration,
                isPlaying: true,
                timelineUpdatedAt: start,
                hasReliableTimelineUpdatedAt: true,
                observedAt: start));
        Check.Equal(
            TimeSpan.FromSeconds(179),
            reliableRestart.Observe(
                "spotify|looping-song",
                hasSession: true,
                TimeSpan.Zero,
                duration,
                isPlaying: true,
                timelineUpdatedAt: start + TimeSpan.FromSeconds(1),
                hasReliableTimelineUpdatedAt: true,
                observedAt: start + TimeSpan.FromSeconds(1)));
        Check.False(reliableRestart.LastObservationWasPlaybackRestart);
        Check.Equal(
            TimeSpan.FromSeconds(1),
            reliableRestart.Observe(
                "spotify|looping-song",
                hasSession: true,
                TimeSpan.FromSeconds(1),
                duration,
                isPlaying: true,
                timelineUpdatedAt: start + TimeSpan.FromSeconds(2),
                hasReliableTimelineUpdatedAt: true,
                observedAt: start + TimeSpan.FromSeconds(2)));
        Check.True(reliableRestart.LastObservationWasPlaybackRestart);

        // Providers with no usable timeline timestamp can report a paused zero
        // before playback resumes. Two coherent samples still identify the restart.
        var unreliableRestart = new PlaybackTimelineStabilizer();
        Check.Equal(
            TimeSpan.FromSeconds(178),
            unreliableRestart.Observe(
                "browser|looping-song",
                hasSession: true,
                TimeSpan.FromSeconds(178),
                duration,
                isPlaying: false,
                timelineUpdatedAt: default,
                hasReliableTimelineUpdatedAt: false,
                observedAt: start));
        Check.Equal(
            TimeSpan.FromSeconds(178),
            unreliableRestart.Observe(
                "browser|looping-song",
                hasSession: true,
                TimeSpan.Zero,
                duration,
                isPlaying: false,
                timelineUpdatedAt: default,
                hasReliableTimelineUpdatedAt: false,
                observedAt: start + TimeSpan.FromSeconds(1)));
        Check.False(unreliableRestart.LastObservationWasPlaybackRestart);
        Check.Equal(
            TimeSpan.Zero,
            unreliableRestart.Observe(
                "browser|looping-song",
                hasSession: true,
                TimeSpan.Zero,
                duration,
                isPlaying: true,
                timelineUpdatedAt: default,
                hasReliableTimelineUpdatedAt: false,
                observedAt: start + TimeSpan.FromSeconds(2)));
        Check.True(unreliableRestart.LastObservationWasPlaybackRestart);

        // A single bad zero that recovers to the end is never classified as a loop.
        var staleEndReading = new PlaybackTimelineStabilizer();
        staleEndReading.Observe(
            "chrome|stale-end",
            hasSession: true,
            TimeSpan.FromSeconds(178),
            duration,
            isPlaying: false,
            timelineUpdatedAt: default,
            hasReliableTimelineUpdatedAt: false,
            observedAt: start);
        Check.Equal(
            TimeSpan.FromSeconds(178),
            staleEndReading.Observe(
                "chrome|stale-end",
                hasSession: true,
                TimeSpan.Zero,
                duration,
                isPlaying: false,
                timelineUpdatedAt: default,
                hasReliableTimelineUpdatedAt: false,
                observedAt: start + TimeSpan.FromSeconds(1)));
        Check.False(staleEndReading.LastObservationWasPlaybackRestart);
        Check.Equal(
            TimeSpan.FromSeconds(178),
            staleEndReading.Observe(
                "chrome|stale-end",
                hasSession: true,
                TimeSpan.FromSeconds(178),
                duration,
                isPlaying: false,
                timelineUpdatedAt: default,
                hasReliableTimelineUpdatedAt: false,
                observedAt: start + TimeSpan.FromSeconds(2)));
        Check.False(staleEndReading.LastObservationWasPlaybackRestart);
    }

    public static void PreventsDriftOnPauseResumeStaleTimestampsAndTrackChanges()
    {
        var start = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        var duration = TimeSpan.FromMinutes(4);

        // 1. Pause + resume while GSMTC keeps the original track-start packet must
        // stay frozen during pause (never snapping back to 0:00) and never inject
        // the paused gap when playback resumes.
        var pauseResume = new PlaybackTimelineStabilizer();
        Check.Equal(
            TimeSpan.Zero,
            pauseResume.Observe("apple|song", true, TimeSpan.Zero, duration, true, start, true, start));
        Check.Equal(
            TimeSpan.FromSeconds(20),
            pauseResume.Observe("apple|song", true, TimeSpan.Zero, duration, false, start, true, start + TimeSpan.FromSeconds(20)));
        Check.Equal(
            TimeSpan.FromSeconds(20),
            pauseResume.Observe("apple|song", true, TimeSpan.Zero, duration, false, start, true, start + TimeSpan.FromSeconds(24)));
        Check.Equal(
            TimeSpan.FromSeconds(20),
            pauseResume.Observe("apple|song", true, TimeSpan.Zero, duration, true, start, true, start + TimeSpan.FromSeconds(35)));
        Check.Equal(
            TimeSpan.FromSeconds(22),
            pauseResume.Observe("apple|song", true, TimeSpan.Zero, duration, true, start, true, start + TimeSpan.FromSeconds(37)));

        // 2. Provider advancing Position while leaving LastUpdatedTime frozen must
        // never double-count elapsed time (2x runaway drift), and mid-song startup
        // reconciles backward immediately once stale LastUpdatedTime is detected.
        var staleTimestamp = new PlaybackTimelineStabilizer();
        Check.Equal(
            TimeSpan.Zero,
            staleTimestamp.Observe("apple|drift-song", true, TimeSpan.Zero, duration, true, start, true, start));
        Check.Equal(
            TimeSpan.FromSeconds(2),
            staleTimestamp.Observe("apple|drift-song", true, TimeSpan.FromSeconds(2), duration, true, start, true, start + TimeSpan.FromSeconds(2)));
        Check.Equal(
            TimeSpan.FromSeconds(10),
            staleTimestamp.Observe("apple|drift-song", true, TimeSpan.FromSeconds(10), duration, true, start, true, start + TimeSpan.FromSeconds(10)));

        var midSongStale = new PlaybackTimelineStabilizer();
        // First observation projects 10s + 10s = 20s; second proves LastUpdatedTime is frozen and snaps back to 12s.
        Check.Equal(
            TimeSpan.FromSeconds(20),
            midSongStale.Observe("apple|mid-song", true, TimeSpan.FromSeconds(10), duration, true, start, true, start + TimeSpan.FromSeconds(10)));
        Check.Equal(
            TimeSpan.FromSeconds(12),
            midSongStale.Observe("apple|mid-song", true, TimeSpan.FromSeconds(12), duration, true, start, true, start + TimeSpan.FromSeconds(12)));
        Check.True(midSongStale.LastObservationCorrectedBackward);

        // 3. Stale outgoing-track timeline carryover on track change must not anchor
        // the incoming track at the previous song's timestamp.
        var carryover = new PlaybackTimelineStabilizer();
        var t165 = start + TimeSpan.FromSeconds(165);
        Check.Equal(
            TimeSpan.FromSeconds(165),
            carryover.Observe("apple|song-a", true, TimeSpan.FromSeconds(165), duration, true, t165, true, t165));
        Check.Equal(
            TimeSpan.Zero,
            carryover.Observe("apple|song-b", true, TimeSpan.FromSeconds(165), duration, true, t165, true, t165 + TimeSpan.FromSeconds(1)));
        Check.Equal(
            TimeSpan.FromSeconds(1),
            carryover.Observe("apple|song-b", true, TimeSpan.FromSeconds(165), duration, true, t165, true, t165 + TimeSpan.FromSeconds(2)));
        Check.Equal(
            TimeSpan.FromSeconds(2),
            carryover.Observe("apple|song-b", true, TimeSpan.FromSeconds(2), duration, true, t165 + TimeSpan.FromSeconds(3), true, t165 + TimeSpan.FromSeconds(3)));

        // 4. PlaybackRate scales projected elapsed time cleanly.
        var rated = new PlaybackTimelineStabilizer();
        Check.Equal(
            TimeSpan.FromSeconds(10),
            rated.Observe("chrome|speed", true, TimeSpan.FromSeconds(10), duration, true, start, true, start, playbackRate: 1.5));
        Check.Equal(
            TimeSpan.FromSeconds(25),
            rated.GetPosition(start + TimeSpan.FromSeconds(10)));

        // 5. Sub-second future clock skew stays reliable and clamps to observedAt.
        var slightlyAhead = start + TimeSpan.FromMilliseconds(250);
        var resolved = PlaybackTimelineStabilizer.ResolveSourceAnchorTimestamp(
            slightlyAhead,
            start,
            duration,
            out var aheadReliable);
        Check.True(aheadReliable);
        Check.Equal(start, resolved);
    }
}

static class LyricsServiceTests
{
    public static void FetchesExactOrBestLyricsAndCaches()
    {
        Check.Equal("", LyricsService.CreateTrackKey(MediaSnapshot.Empty));
        Check.Equal("song|artist|album", LyricsService.CreateTrackKey(Snapshot(" Song ", " Artist ", " Album ")));

        var exactGetCount = 0;
        var exactSearchCount = 0;
        var exactHandler = new FakeHttpMessageHandler(request =>
        {
            Check.Equal(HttpMethod.Get, request.Method);
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/api/get":
                    exactGetCount++;
                    var exactQuery = ParseQuery(request.RequestUri);
                    Check.Equal("Song", exactQuery["track_name"]);
                    Check.Equal("Artist", exactQuery["artist_name"]);
                    Check.Equal("Album", exactQuery["album_name"]);
                    Check.Equal("121", exactQuery["duration"]);
                    return Json(new
                    {
                        id = 1,
                        trackName = "Song",
                        artistName = "Artist",
                        albumName = "Album",
                        duration = 121d,
                        instrumental = false,
                        plainLyrics = "Exact plain line",
                        syncedLyrics = (string?)"[00:01.00]Exact line"
                    });
                case "/api/search":
                    exactSearchCount++;
                    throw new InvalidOperationException("search should not follow an exact hit");
                default:
                    throw new InvalidOperationException($"unexpected LRCLIB endpoint: {request.RequestUri.AbsolutePath}");
            }
        });

        using var service = new LyricsService(new HttpClient(exactHandler));
        var snapshot = Snapshot("Song - Official Video", "Artist", "Album", TimeSpan.FromSeconds(121));
        var result = service.GetLyricsAsync(snapshot, CancellationToken.None).GetAwaiter().GetResult();
        var cached = service.GetLyricsAsync(snapshot, CancellationToken.None).GetAwaiter().GetResult();

        Check.Same(result, cached);
        Check.Equal(1, exactHandler.Count);
        Check.Equal(1, exactGetCount);
        Check.Equal(0, exactSearchCount);
        Check.Equal(LyricsStatus.Synced, result.Status);
        Check.Equal("Exact line", result.SyncedLines.Single().Text);
        Check.Equal("[00:01.00]Exact line", result.SyncedText);
        Check.Equal("Exact plain line", result.PlainText);
        Check.Equal("LRCLIB", result.TrackInfo!.SourceName);

        var fallbackGetCount = 0;
        var fallbackSearchCount = 0;
        var fallbackHandler = new FakeHttpMessageHandler(request =>
        {
            Check.Equal(HttpMethod.Get, request.Method);
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/api/get":
                    fallbackGetCount++;
                    return new HttpResponseMessage(HttpStatusCode.NotFound)
                    {
                        Content = new StringContent("{\"name\":\"TrackNotFound\"}", Encoding.UTF8, "application/json")
                    };
                case "/api/search":
                    fallbackSearchCount++;
                    var searchQuery = ParseQuery(request.RequestUri);
                    Check.Equal("Song", searchQuery["track_name"]);
                    Check.Equal("Artist", searchQuery["artist_name"]);
                    return Json(new[]
                    {
                        new { id = 2, trackName = "Song", artistName = "Artist", albumName = "Album", duration = 120d, instrumental = false, plainLyrics = "plain", syncedLyrics = (string?)null },
                        new { id = 3, trackName = "Song", artistName = "Artist", albumName = "Album", duration = 121d, instrumental = false, plainLyrics = "", syncedLyrics = (string?)"[00:01.00]Line" },
                        new { id = 4, trackName = "Song", artistName = "Artist", albumName = "Album", duration = 119d, instrumental = false, plainLyrics = "", syncedLyrics = (string?)"" }
                    });
                default:
                    throw new InvalidOperationException($"unexpected LRCLIB endpoint: {request.RequestUri.AbsolutePath}");
            }
        });

        using var fallbackService = new LyricsService(new HttpClient(fallbackHandler));
        var fallbackResult = fallbackService.GetLyricsAsync(snapshot, CancellationToken.None).GetAwaiter().GetResult();
        var fallbackCached = fallbackService.GetLyricsAsync(snapshot, CancellationToken.None).GetAwaiter().GetResult();

        Check.Same(fallbackResult, fallbackCached);
        Check.Equal(2, fallbackHandler.Count);
        Check.Equal(1, fallbackGetCount);
        Check.Equal(1, fallbackSearchCount);
        Check.Equal(LyricsStatus.Synced, fallbackResult.Status);
        Check.Equal("Line", fallbackResult.SyncedLines.Single().Text);

        using var emptyService = new LyricsService(new HttpClient(new FakeHttpMessageHandler(_ => throw new InvalidOperationException("should not call"))));
        Check.Equal(LyricsStatus.Empty, emptyService.GetLyricsAsync(MediaSnapshot.Empty, CancellationToken.None).GetAwaiter().GetResult().Status);

        var plainSearchCount = 0;
        using var plainService = new LyricsService(new HttpClient(new FakeHttpMessageHandler(request =>
        {
            Check.Equal("/api/search", request.RequestUri!.AbsolutePath);
            plainSearchCount++;
            return Json(new[]
            {
                new { id = 5, trackName = "Song", artistName = "Artist", albumName = "", duration = 0d, instrumental = false, plainLyrics = "\r\n one \n\n two ", syncedLyrics = (string?)null }
            });
        })));
        var plain = plainService.GetLyricsAsync(Snapshot("Song", "Artist", "", TimeSpan.FromSeconds(121)), CancellationToken.None).GetAwaiter().GetResult();
        Check.Equal(1, plainSearchCount);
        Check.Equal(LyricsStatus.Plain, plain.Status);
        Check.Sequence(["one", "two"], plain.PlainLines);

        var instrumentalSearchCount = 0;
        using var instrumentalService = new LyricsService(new HttpClient(new FakeHttpMessageHandler(request =>
        {
            Check.Equal("/api/search", request.RequestUri!.AbsolutePath);
            instrumentalSearchCount++;
            return Json(new[]
            {
                new { id = 6, trackName = "Song", artistName = "Artist", albumName = "", duration = 0d, instrumental = true, plainLyrics = "", syncedLyrics = "" }
            });
        })));
        Check.Equal(LyricsStatus.Instrumental, instrumentalService.GetLyricsAsync(Snapshot("Song", "Artist", "Album", TimeSpan.Zero), CancellationToken.None).GetAwaiter().GetResult().Status);
        Check.Equal(1, instrumentalSearchCount);

        var missingArtistSearchCount = 0;
        using var missingArtistService = new LyricsService(new HttpClient(new FakeHttpMessageHandler(request =>
        {
            Check.Equal("/api/search", request.RequestUri!.AbsolutePath);
            missingArtistSearchCount++;
            return Json(Array.Empty<object>());
        })));
        var missingArtist = missingArtistService.GetLyricsAsync(
            Snapshot("Song", "", "Album", TimeSpan.FromSeconds(121)),
            CancellationToken.None).GetAwaiter().GetResult();
        Check.Equal(LyricsStatus.NotFound, missingArtist.Status);
        Check.Equal(1, missingArtistSearchCount);
    }

    public static void NormalizesAppleMusicMetadata()
    {
        const string appleMusicSource = "AppleInc.AppleMusicWin_nzyj5cx40ttqa!App";
        var appleSnapshot = Snapshot(
                "Potholderz (feat. Count Bass D)",
                "MF DOOM \u2014 MM..FOOD (Deluxe Edition)",
                "",
                TimeSpan.FromSeconds(200)) with
            {
                SourceApp = appleMusicSource
            };

        var handler = new FakeHttpMessageHandler(request =>
        {
            Check.Equal("/api/get", request.RequestUri!.AbsolutePath);
            var query = ParseQuery(request.RequestUri);
            Check.Equal("Potholderz (feat. Count Bass D)", query["track_name"]);
            Check.Equal("MF DOOM", query["artist_name"]);
            Check.Equal("MM..FOOD (Deluxe Edition)", query["album_name"]);
            Check.Equal("200", query["duration"]);
            return Json(new
            {
                id = 7,
                trackName = "Potholderz (feat. Count Bass D)",
                artistName = "MF DOOM",
                albumName = "MM..FOOD (Deluxe Edition)",
                duration = 200d,
                instrumental = false,
                plainLyrics = "Apple plain line",
                syncedLyrics = (string?)"[00:01.00]Apple line"
            });
        });

        using var service = new LyricsService(new HttpClient(handler));
        var result = service.GetLyricsAsync(appleSnapshot, CancellationToken.None).GetAwaiter().GetResult();
        Check.Equal(1, handler.Count);
        Check.Equal(LyricsStatus.Synced, result.Status);
        Check.Equal("Apple line", result.SyncedLines.Single().Text);

        var normalized = AppleMusicMediaMetadata.NormalizeLyricsLookup(appleSnapshot);
        Check.Equal("MF DOOM", normalized.Artist);
        Check.Equal("MM..FOOD (Deluxe Edition)", normalized.Album);
        Check.Equal(
            "potholderz (feat. count bass d)|mf doom|mm..food (deluxe edition)",
            LyricsService.CreateTrackKey(appleSnapshot));

        var appleWithAlbum = AppleMusicMediaMetadata.NormalizeLyricsLookup(appleSnapshot with
        {
            Artist = "MF DOOM \u2014 Should remain artist text",
            Album = "Published Album"
        });
        Check.Equal("MF DOOM \u2014 Should remain artist text", appleWithAlbum.Artist);
        Check.Equal("Published Album", appleWithAlbum.Album);

        var enDash = AppleMusicMediaMetadata.NormalizeLyricsLookup(appleSnapshot with
        {
            Artist = "MF DOOM \u2013 MM..FOOD (Deluxe Edition)"
        });
        Check.Equal("MF DOOM", enDash.Artist);
        Check.Equal("MM..FOOD (Deluxe Edition)", enDash.Album);

        var nonAppleSnapshot = appleSnapshot with { SourceApp = "chrome.exe" };
        var nonAppleNormalized = AppleMusicMediaMetadata.NormalizeLyricsLookup(nonAppleSnapshot);
        Check.Equal("MF DOOM \u2014 MM..FOOD (Deluxe Edition)", nonAppleNormalized.Artist);
        Check.Equal("", nonAppleNormalized.Album);
        Check.Equal(
            "potholderz (feat. count bass d)|mf doom \u2014 mm..food (deluxe edition)|",
            LyricsService.CreateTrackKey(nonAppleSnapshot));

        Check.Equal(
            "Album Artist",
            AppleMusicMediaMetadata.ResolveArtist("", " Album Artist ", appleMusicSource));
        Check.Equal(
            "Primary Artist",
            AppleMusicMediaMetadata.ResolveArtist(" Primary Artist ", "Album Artist", appleMusicSource));
        Check.Equal(
            "",
            AppleMusicMediaMetadata.ResolveArtist("", "Album Artist", "chrome.exe"));
    }

    public static void PrefersMultiSingerLyricsPlusAndFallsBackToLrclib()
    {
        var lrclibCalls = 0;
        var lyricsPlusCalls = 0;
        var lrclibHandler = new FakeHttpMessageHandler(_ =>
        {
            lrclibCalls++;
            return Json(new
            {
                id = 10,
                trackName = "APT.",
                artistName = "ROSÉ & Bruno Mars",
                albumName = "rosie",
                duration = 170d,
                instrumental = false,
                plainLyrics = "LRCLIB plain",
                syncedLyrics = "[00:01.00]LRCLIB fallback line"
            });
        });
        var lyricsPlusHandler = new FakeHttpMessageHandler(request =>
        {
            lyricsPlusCalls++;
            Check.Equal("/v2/lyrics/get", request.RequestUri!.AbsolutePath);
            var query = ParseQuery(request.RequestUri);
            Check.Equal("apple,lyricsplus", query["source"]);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {
                      "type": "Word",
                      "metadata": {
                        "source": "Apple",
                        "title": "APT. (Bonus Track)",
                        "artist": "ROSÉ, Bruno Mars",
                        "album": "rosie",
                        "totalDuration": "2:50.000",
                        "agents": {
                          "v1": { "type": "person", "alias": "v1" },
                          "v2": { "type": "person", "alias": "v2" }
                        }
                      },
                      "lyrics": [
                        {
                          "time": 1000,
                          "duration": 1500,
                          "text": "Kissy face",
                          "syllabus": [
                            { "time": 1000, "duration": 700, "text": "Kissy " },
                            { "time": 1700, "duration": 800, "text": "face" }
                          ],
                          "element": { "singer": "v1" }
                        },
                        {
                          "time": 3000,
                          "duration": 1500,
                          "text": "Whatever you like",
                          "syllabus": [
                            { "time": 3000, "duration": 1500, "text": "Whatever" }
                          ],
                          "element": { "singer": "v2" }
                        }
                      ]
                    }
                    """, Encoding.UTF8, "application/json")
            };
        });

        using var richService = new LyricsService(new HttpClient(lrclibHandler), new HttpClient(lyricsPlusHandler));
        var duetSnapshot = Snapshot("APT.", "ROSE", "rosie", TimeSpan.FromSeconds(170));
        var richResult = richService.GetLyricsAsync(duetSnapshot, CancellationToken.None).GetAwaiter().GetResult();
        var cachedResult = richService.GetLyricsAsync(duetSnapshot, CancellationToken.None).GetAwaiter().GetResult();

        Check.Same(richResult, cachedResult);
        Check.Equal(1, lyricsPlusCalls);
        Check.Equal(0, lrclibCalls);
        Check.Equal(LyricsStatus.Synced, richResult.Status);
        Check.True(richResult.HasSecondaryVocals);
        Check.True(richResult.HasWordTiming);
        Check.Equal("LyricsPlus (Apple Music)", richResult.TrackInfo!.SourceName);
        Check.Equal(LyricVocalAlignment.Primary, richResult.SyncedLines[0].Alignment);
        Check.Equal(LyricVocalAlignment.Secondary, richResult.SyncedLines[1].Alignment);

        // Live/wrong-duration LyricsPlus mismatch is rejected and falls back cleanly to LRCLIB.
        var fallbackLrclibCalls = 0;
        var mismatchPlusHandler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {
                  "type": "Word",
                  "metadata": {
                    "source": "Apple",
                    "title": "Die With A Smile (Live)",
                    "artist": "Lady Gaga",
                    "totalDuration": "1:42.000"
                  },
                  "lyrics": [
                    { "time": 1000, "duration": 1000, "text": "Wrong live track" }
                  ]
                }
                """, Encoding.UTF8, "application/json")
        });
        var fallbackLrclibHandler = new FakeHttpMessageHandler(_ =>
        {
            fallbackLrclibCalls++;
            return Json(new
            {
                id = 11,
                trackName = "Die With A Smile",
                artistName = "Lady Gaga",
                albumName = "Mayhem",
                duration = 252d,
                instrumental = false,
                plainLyrics = "Studio plain",
                syncedLyrics = "[00:09.16]Studio LRCLIB line"
            });
        });

        using var mismatchService = new LyricsService(new HttpClient(fallbackLrclibHandler), new HttpClient(mismatchPlusHandler));
        var mismatchResult = mismatchService.GetLyricsAsync(
            Snapshot("Die With A Smile", "Lady Gaga", "Mayhem", TimeSpan.FromSeconds(252)),
            CancellationToken.None).GetAwaiter().GetResult();
        Check.Equal(1, fallbackLrclibCalls);
        Check.Equal("LRCLIB", mismatchResult.TrackInfo!.SourceName);
        Check.Equal("Studio LRCLIB line", mismatchResult.SyncedLines.Single().Text);

        // Transport errors / timeouts from LyricsPlus also fall back cleanly to LRCLIB.
        var errorLrclibCalls = 0;
        var throwingPlusHandler = new FakeHttpMessageHandler(_ => throw new HttpRequestException("offline"));
        var recoveringLrclibHandler = new FakeHttpMessageHandler(_ =>
        {
            errorLrclibCalls++;
            return Json(new
            {
                id = 12,
                trackName = "Shallow",
                artistName = "Lady Gaga",
                albumName = "A Star Is Born",
                duration = 216d,
                instrumental = false,
                plainLyrics = "",
                syncedLyrics = "[00:15.52]Recovered via LRCLIB"
            });
        });

        using var recoveryService = new LyricsService(new HttpClient(recoveringLrclibHandler), new HttpClient(throwingPlusHandler));
        var recoveryResult = recoveryService.GetLyricsAsync(
            Snapshot("Shallow", "Lady Gaga", "A Star Is Born", TimeSpan.FromSeconds(216)),
            CancellationToken.None).GetAwaiter().GetResult();
        Check.Equal(1, errorLrclibCalls);
        Check.Equal("Recovered via LRCLIB", recoveryResult.SyncedLines.Single().Text);

        // Caller cancellation must still propagate rather than swallowing into fallback.
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelLrclibCalls = 0;
        using var cancelService = new LyricsService(
            new HttpClient(new FakeHttpMessageHandler(_ => { cancelLrclibCalls++; return new HttpResponseMessage(HttpStatusCode.NotFound); })),
            new HttpClient(new FakeHttpMessageHandler(_ => throw new TaskCanceledException("canceled"))));
        Check.Throws<OperationCanceledException>(() =>
            cancelService.GetLyricsAsync(Snapshot("Shallow", "Lady Gaga", "A Star Is Born", TimeSpan.FromSeconds(216)), cts.Token)
                .GetAwaiter()
                .GetResult());
        Check.Equal(0, cancelLrclibCalls);
    }

    public static void HonorsPlayerAndBurnProviderSelections()
    {
        var lrclibCalls = 0;
        var lyricsPlusCalls = 0;
        var lrclibHandler = new FakeHttpMessageHandler(_ =>
        {
            lrclibCalls++;
            return Json(new
            {
                id = 20,
                trackName = "Song",
                artistName = "Artist",
                albumName = "Album",
                duration = 200d,
                instrumental = false,
                plainLyrics = "LRCLIB plain",
                syncedLyrics = "[00:05.00]From LRCLIB"
            });
        });
        var lyricsPlusHandler = new FakeHttpMessageHandler(_ =>
        {
            lyricsPlusCalls++;
            // Duration is 208s (8s off from 200s): rejected in Auto (<=5s) so Auto falls back to LRCLIB,
            // but accepted when LyricsPlus is explicitly selected (<=12s).
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {
                      "type": "Word",
                      "metadata": {
                        "source": "Apple",
                        "title": "Song",
                        "artist": "Artist",
                        "album": "Album",
                        "totalDuration": "3:28.000",
                        "agents": { "v1": { "type": "person", "alias": "v1" } }
                      },
                      "lyrics": [
                        { "time": 5000, "duration": 1200, "text": "From LyricsPlus", "element": { "singer": "v1" } }
                      ]
                    }
                    """, Encoding.UTF8, "application/json")
            };
        });

        using var service = new LyricsService(new HttpClient(lrclibHandler), new HttpClient(lyricsPlusHandler));
        var track = Snapshot("Song", "Artist", "Album", TimeSpan.FromSeconds(200));

        // Explicit LRCLIB skips LyricsPlus completely.
        var lrclibOnly = service.GetLyricsAsync(track, PlayerLyricsProvider.Lrclib, CancellationToken.None).GetAwaiter().GetResult();
        Check.Equal(0, lyricsPlusCalls);
        Check.Equal(1, lrclibCalls);
        Check.Equal("LRCLIB", lrclibOnly.TrackInfo!.SourceName);

        // Auto rejects the 8s-mismatched LyricsPlus master and falls back cleanly to LRCLIB.
        var autoResult = service.GetLyricsAsync(track, PlayerLyricsProvider.Auto, CancellationToken.None).GetAwaiter().GetResult();
        Check.Equal(1, lyricsPlusCalls);
        Check.Equal(2, lrclibCalls);
        Check.Equal("LRCLIB", autoResult.TrackInfo!.SourceName);

        // Explicit LyricsPlus uses LyricsPlus without falling back to LRCLIB and caches separately.
        var explicitPlus = service.GetLyricsAsync(track, PlayerLyricsProvider.LyricsPlus, CancellationToken.None).GetAwaiter().GetResult();
        Check.Equal(2, lyricsPlusCalls);
        Check.Equal(2, lrclibCalls);
        Check.Equal("LyricsPlus (Apple Music)", explicitPlus.TrackInfo!.SourceName);
        Check.Equal("From LyricsPlus", explicitPlus.SyncedLines.Single().Text);

        // Explicit LyricsPlus returns NotFound on 404 without querying LRCLIB.
        var noFallbackLrclibCalls = 0;
        using var plusOnlyMissing = new LyricsService(
            new HttpClient(new FakeHttpMessageHandler(_ => { noFallbackLrclibCalls++; return new HttpResponseMessage(HttpStatusCode.NotFound); })),
            new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound))));
        var notFound = plusOnlyMissing.GetLyricsAsync(track, PlayerLyricsProvider.LyricsPlus, CancellationToken.None).GetAwaiter().GetResult();
        Check.Equal(LyricsStatus.NotFound, notFound.Status);
        Check.Equal(0, noFallbackLrclibCalls);

        // Burn lyrics strategy maps all five BurnLyricsProvider options cleanly.
        Check.Equal((true, PlayerLyricsProvider.Auto, "LyricsPlus / LRCLIB"), BurningWindow.ResolveBurnLyricsStrategy(BurnLyricsProvider.MusicBrainzAssisted));
        Check.Equal((true, PlayerLyricsProvider.LyricsPlus, "LyricsPlus"), BurningWindow.ResolveBurnLyricsStrategy(BurnLyricsProvider.MusicBrainzLyricsPlus));
        Check.Equal((true, PlayerLyricsProvider.Lrclib, "LRCLIB"), BurningWindow.ResolveBurnLyricsStrategy(BurnLyricsProvider.MusicBrainzLrclib));
        Check.Equal((false, PlayerLyricsProvider.LyricsPlus, "LyricsPlus"), BurningWindow.ResolveBurnLyricsStrategy(BurnLyricsProvider.LyricsPlus));
        Check.Equal((false, PlayerLyricsProvider.Lrclib, "LRCLIB"), BurningWindow.ResolveBurnLyricsStrategy(BurnLyricsProvider.Lrclib));
    }

    private static Dictionary<string, string> ParseQuery(Uri uri)
    {
        return uri.Query
            .TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(
                pair => Uri.UnescapeDataString(pair[0]),
                pair => Uri.UnescapeDataString(pair[1]),
                StringComparer.Ordinal);
    }
}

static class LastFmServiceTests
{
    public static void UsesLastFmApiSafely()
    {
        using var temp = TempDir.Create();
        var settings = new AppSettingsService(Path.Combine(temp.Path, "settings.json"));
        using var unconfigured = new LastFmService(settings, new HttpClient(new FakeHttpMessageHandler(_ => throw new InvalidOperationException("should not call"))));
        Check.False(unconfigured.IsConfigured);
        Check.Equal("Fill in the Last.fm API key and username.", unconfigured.ValidateCredentialsAsync(new LastFmCredentials()).GetAwaiter().GetResult().Message);
        Check.Equal(
            "Scrobbling also needs the API secret and password.",
            unconfigured.ValidateCredentialsAsync(new LastFmCredentials
            {
                Enabled = true,
                ApiKey = "api",
                Username = "user",
                ScrobblingEnabled = true
            }).GetAwaiter().GetResult().Message);
        Check.Equal("Scrobbling is disabled.", unconfigured.ScrobbleAsync(Track(), DateTimeOffset.UnixEpoch).GetAwaiter().GetResult().Message);

        settings.Save(new AppSettings
        {
            LastFm = new LastFmCredentials
            {
                Enabled = true,
                ApiKey = "api",
                ApiSecret = "secret",
                Username = "user",
                Password = "pass",
                ScrobblingEnabled = true
            }
        });

        var handler = new FakeHttpMessageHandler(request =>
        {
            var body = request.Content is null ? "" : request.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (request.Method == HttpMethod.Post && body.Contains("method=auth.getMobileSession", StringComparison.Ordinal))
            {
                Check.Contains("api_sig=", body);
                return Json(new { session = new { key = "session-key" } });
            }

            if (request.Method == HttpMethod.Post && body.Contains("method=track.scrobble", StringComparison.Ordinal))
            {
                Check.Contains("timestamp=42", body);
                Check.Contains("duration=123", body);
                Check.Contains("sk=session-key", body);
                Check.Contains("api_sig=", body);
                return Json(new { scrobbles = new { } });
            }

            if (request.Method == HttpMethod.Get && request.RequestUri!.Query.Contains("method=track.getInfo", StringComparison.Ordinal))
            {
                Check.Contains("artist=Artist", request.RequestUri.Query);
                Check.Contains("track=Song", request.RequestUri.Query);
                return Json(new
                {
                    track = new
                    {
                        name = "Song (Official Video)",
                        url = "https://last.fm/track",
                        duration = "123000",
                        artist = new { name = "Artist - Album" },
                        album = new { title = "Album [HD]" }
                    }
                });
            }

            if (request.Method == HttpMethod.Get && request.RequestUri!.Query.Contains("method=user.getInfo", StringComparison.Ordinal))
            {
                return Json(new { user = new { name = "user" } });
            }

            throw new InvalidOperationException("Unexpected request: " + request);
        });

        using var service = new LastFmService(settings, new HttpClient(handler));
        Check.True(service.IsConfigured);
        Check.True(service.IsScrobblingEnabled);

        var validation = service.ValidateCredentialsAsync(settings.Settings.LastFm).GetAwaiter().GetResult();
        Check.True(validation.IsSuccess);
        Check.Equal("Last.fm account and scrobbling verified.", validation.Message);

        var scrobble = service.ScrobbleAsync(Track(), DateTimeOffset.FromUnixTimeSeconds(42)).GetAwaiter().GetResult();
        Check.True(scrobble.IsSuccess);
        Check.Equal("Scrobbled Artist - Song.", scrobble.Message);

        var info = service.GetTrackInfoAsync(new LastFmTrackQuery(" Song ", " Artist ", "Album")).GetAwaiter().GetResult();
        var cached = service.GetTrackInfoAsync(new LastFmTrackQuery("song", "artist", "ignored")).GetAwaiter().GetResult();
        Check.Same(info, cached);
        Check.Equal("Song", info!.TrackName);
        Check.Equal("Artist", info.ArtistName);
        Check.Equal("Album", info.AlbumName);
        Check.Equal(TimeSpan.FromSeconds(123), info.Duration);
        Check.Equal(3, handler.Count);

        settings.Save(new AppSettings { LastFm = new LastFmCredentials { Enabled = true, ApiKey = "api2", ApiSecret = "secret", Username = "user", Password = "pass" } });
        Check.False(service.IsScrobblingEnabled);
        Check.Null(service.GetTrackInfoAsync(new LastFmTrackQuery("", "Artist", "")).GetAwaiter().GetResult());
    }

    public static void StopsWhenKeyIsRefused()
    {
        using var temp = TempDir.Create();
        var settings = new AppSettingsService(Path.Combine(temp.Path, "settings.json"));
        settings.Save(new AppSettings
        {
            LastFm = new LastFmCredentials
            {
                Enabled = true,
                ApiKey = "dead",
                ApiSecret = "secret",
                Username = "user",
                Password = "pass",
                ScrobblingEnabled = true
            }
        });

        var handler = new FakeHttpMessageHandler(request =>
        {
            var body = request.Content is null ? "" : request.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            var asked = request.RequestUri!.Query + body;
            if (asked.Contains("api_key=dead", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    Content = new StringContent("{\"error\":10,\"message\":\"Invalid API key\"}", Encoding.UTF8, "application/json")
                };
            }

            return Json(new { track = new { name = "Song", url = "https://last.fm/track", artist = new { name = "Artist" } } });
        });

        using var service = new LastFmService(settings, new HttpClient(handler));
        Check.False(service.IsKeyRefused);
        Check.Null(service.GetTrackInfoAsync(new LastFmTrackQuery("Song", "Artist", "")).GetAwaiter().GetResult());
        Check.True(service.IsKeyRefused);
        Check.False(service.IsKeyRefusedFor("other"));
        Check.Equal(1, handler.Count);

        // No more lookups while the key stays refused.
        Check.Null(service.GetTrackInfoAsync(new LastFmTrackQuery("Other Song", "Artist", "")).GetAwaiter().GetResult());
        Check.Equal(1, handler.Count);

        var scrobble = service.ScrobbleAsync(Track(), DateTimeOffset.FromUnixTimeSeconds(42)).GetAwaiter().GetResult();
        Check.False(scrobble.IsSuccess);
        Check.Equal(LastFmService.KeyRefusedMessage, scrobble.Message);

        var validation = service.ValidateCredentialsAsync(new LastFmCredentials { Enabled = true, ApiKey = "dead", Username = "user" }).GetAwaiter().GetResult();
        Check.False(validation.IsSuccess);
        Check.Equal(LastFmService.KeyRefusedMessage, validation.Message);

        // A new key is asked again, and the refused track was not remembered.
        settings.Save(new AppSettings { LastFm = new LastFmCredentials { Enabled = true, ApiKey = "live", Username = "user" } });
        Check.False(service.IsKeyRefused);
        Check.NotNull(service.GetTrackInfoAsync(new LastFmTrackQuery("Song", "Artist", "")).GetAwaiter().GetResult());
    }
}

static class GlobeListeningTests
{
    private const string Token = "glb_mystral_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    public static void SendsPlaysAndNowPlaying()
    {
        var bodies = new List<(string Path, string Body)>();
        var handler = new FakeHttpMessageHandler(request =>
        {
            var body = request.Content is null ? "" : request.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            bodies.Add((request.RequestUri!.AbsolutePath, body));
            Check.Equal("Bearer", request.Headers.Authorization?.Scheme);
            if (request.RequestUri.AbsolutePath == "/api/mystral/listens")
            {
                return Json(new { sent = 2, accepted = 2, added = 1 });
            }

            if (request.RequestUri.AbsolutePath == "/api/mystral/now-playing")
            {
                return Json(new { playing = !body.Contains("\"playing\":false", StringComparison.Ordinal) });
            }

            throw new InvalidOperationException("Unexpected request: " + request);
        });
        using var httpClient = new HttpClient(handler);
        using var apiClient = new GlobeApiClient(httpClient, new Uri("http://localhost:3000/"));

        var added = apiClient.SubmitListensAsync(Token, new[]
        {
            new GlobeListen("Artist", "Song", "Album", 1706704440, 210),
            new GlobeListen("Artist", "Other", "", 1706704740, 0)
        }).GetAwaiter().GetResult();
        Check.Equal(1, added);
        using (var document = JsonDocument.Parse(bodies[0].Body))
        {
            var listens = document.RootElement.GetProperty("listens");
            Check.Equal(2, listens.GetArrayLength());
            Check.Equal("Song", listens[0].GetProperty("track").GetString());
            Check.Equal(1706704440L, listens[0].GetProperty("listened_at").GetInt64());
            Check.Equal(210000L, listens[0].GetProperty("duration_ms").GetInt64());
            Check.False(listens[1].TryGetProperty("album", out _));
            Check.False(listens[1].TryGetProperty("duration_ms", out _));
        }

        apiClient.SetNowPlayingAsync(Token, new GlobeNowPlaying("Artist", "Live", "Album", 180)).GetAwaiter().GetResult();
        Check.Contains("\"track\":\"Live\"", bodies[1].Body);
        Check.Contains("\"duration_ms\":180000", bodies[1].Body);
        apiClient.SetNowPlayingAsync(Token, null).GetAwaiter().GetResult();
        Check.Equal("{\"playing\":false}", bodies[2].Body);

        // A refusal that is not about the link (history turned off) is not an authentication failure.
        var refusing = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent("{\"error\":\"listening_off\",\"message\":\"listening history is turned off\"}", Encoding.UTF8, "application/json")
        });
        using var refusingClient = new HttpClient(refusing);
        using var refusingApi = new GlobeApiClient(refusingClient, new Uri("http://localhost:3000/"));
        try
        {
            refusingApi.SubmitListensAsync(Token, new[] { new GlobeListen("a", "b", "", 1, 0) }).GetAwaiter().GetResult();
            throw new InvalidOperationException("expected a refusal");
        }
        catch (GlobeAuthenticationException)
        {
            throw new InvalidOperationException("listening off must not read as a revoked link");
        }
        catch (GlobeApiException)
        {
        }
    }

    public static void QueueKeepsPlaysUntilGlobeTakesThem()
    {
        using var temp = TempDir.Create();
        var path = Path.Combine(temp.Path, "globe-listens.json");
        var queue = new GlobeListenQueueService(path);
        for (var i = 0; i < 150; i++)
        {
            queue.Enqueue(new GlobeListen("Artist", $"Song {i}", "", 1706704440 + i, 200));
        }

        Check.Equal(150, queue.Count);

        // globe unreachable: nothing is lost.
        var sent = queue.FlushAsync((_, _) => throw new GlobeUnavailableException("offline")).GetAwaiter().GetResult();
        Check.Equal(0, sent);
        Check.Equal(150, new GlobeListenQueueService(path).Count);

        // Back online: everything goes, oldest first, in batches.
        var batches = new List<IReadOnlyList<GlobeListen>>();
        sent = queue.FlushAsync((batch, _) =>
        {
            batches.Add(batch);
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();
        Check.Equal(150, sent);
        Check.Equal(2, batches.Count);
        Check.Equal("Song 0", batches[0][0].Track);
        Check.Equal(0, queue.Count);

        // A play globe refuses outright is dropped rather than retried forever.
        queue.Enqueue(new GlobeListen("Artist", "Refused", "", 1706704440, 0));
        queue.FlushAsync((_, _) => throw new GlobeApiException("refused")).GetAwaiter().GetResult();
        Check.Equal(0, queue.Count);

        // The file keeps the newest when it is full.
        for (var i = 0; i < GlobeListenQueueService.MaximumQueued + 5; i++)
        {
            queue.Enqueue(new GlobeListen("Artist", $"Many {i}", "", 1706704440 + i, 0));
        }

        Check.Equal(GlobeListenQueueService.MaximumQueued, queue.Count);
    }

    public static void IncludesClientDeviceMetadataOnLinkRequests()
    {
        string? claimBody = null;
        string? ackVersionHeader = null;
        string? statusVersionHeader = null;
        string? statusDeviceHeader = null;
        var handler = new FakeHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/api/mystral/link/claim", StringComparison.Ordinal))
            {
                claimBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return new HttpResponseMessage(HttpStatusCode.Accepted)
                {
                    Content = new StringContent("{\"pending\":true}", Encoding.UTF8, "application/json")
                };
            }

            if (path.EndsWith("/api/mystral/link/ack", StringComparison.Ordinal))
            {
                if (request.Headers.TryGetValues("X-Mystral-Version", out var values))
                {
                    ackVersionHeader = values.FirstOrDefault();
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"linked\":true,\"acknowledged\":true}", Encoding.UTF8, "application/json")
                };
            }

            if (path.EndsWith("/api/mystral/link/status", StringComparison.Ordinal))
            {
                if (request.Headers.TryGetValues("X-Mystral-Version", out var vValues))
                {
                    statusVersionHeader = vValues.FirstOrDefault();
                }

                if (request.Headers.TryGetValues("X-Mystral-Device", out var dValues))
                {
                    statusDeviceHeader = dValues.FirstOrDefault();
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"linked\":true,\"username\":\"ponkis\",\"name\":\"Ponkis\",\"avatar_url\":\"\"}",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        using var client = new GlobeApiClient(http, new Uri("https://globe.test/"));
        var validCode = new string('a', 43);
        var validChallenge = new string('b', 43);
        var token = "glb_mystral_" + new string('c', 43);

        client.RegisterLinkAsync(validCode, validChallenge).GetAwaiter().GetResult();
        Check.NotNull(claimBody);
        using (var doc = JsonDocument.Parse(claimBody!))
        {
            Check.Equal(Mystral.Configuration.AppMetadata.Version, doc.RootElement.GetProperty("client_version").GetString());
            if (GlobeApiClient.ResolveDeviceName() is { } expectedDevice)
            {
                Check.Equal(expectedDevice, doc.RootElement.GetProperty("device_name").GetString());
            }
        }

        client.AcknowledgeLinkAsync(token).GetAwaiter().GetResult();
        Check.Equal(Mystral.Configuration.AppMetadata.Version, ackVersionHeader);

        var profile = client.GetStatusAsync(token).GetAwaiter().GetResult();
        Check.Equal("ponkis", profile.Username);
        Check.Equal(Mystral.Configuration.AppMetadata.Version, statusVersionHeader);
        if (GlobeApiClient.ResolveDeviceName() is { } expectedHeaderDevice)
        {
            var asciiExpected = new string(expectedHeaderDevice.Where(static ch => ch is >= (char)0x20 and <= (char)0x7E).ToArray()).Trim();
            if (asciiExpected.Length > 0)
            {
                Check.Equal(asciiExpected, statusDeviceHeader);
            }
        }
    }
}

static class ListenBrainzTests
{
    private const string Token = "ps_0123456789ab_00000000000000000000000000000000000000000000000000000000000000aa";

    private static HttpResponseMessage Status(HttpStatusCode status, string json = "{}")
    {
        return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    public static void ClientSpeaksListenBrainz()
    {
        // What people type or paste becomes the API root.
        Uri server;
        string error;
        Check.True(ListenBrainzClient.TryNormalizeServer("https://example.com/listenbrainz/", out server, out _));
        Check.Equal("https://example.com/listenbrainz/", server.ToString());
        Check.True(ListenBrainzClient.TryNormalizeServer("https://example.com/listenbrainz/1/submit-listens", out server, out _));
        Check.Equal("https://example.com/listenbrainz/", server.ToString());
        Check.True(ListenBrainzClient.TryNormalizeServer("listenbrainz.org", out server, out _));
        Check.Equal("https://api.listenbrainz.org/", server.ToString());
        Check.True(ListenBrainzClient.TryNormalizeServer("http://localhost:3007/listenbrainz", out server, out _));
        Check.Equal("http://localhost:3007/listenbrainz/", server.ToString());
        Check.False(ListenBrainzClient.TryNormalizeServer("http://example.com/", out _, out error));
        Check.Contains("https://", error);
        Check.False(ListenBrainzClient.TryNormalizeServer("https://user:pass@example.com/", out _, out _));
        Check.False(ListenBrainzClient.TryNormalizeServer("https://example.com/?token=x", out _, out _));
        Check.False(ListenBrainzClient.TryNormalizeServer("ftp://example.com/", out _, out _));
        Check.False(ListenBrainzClient.TryNormalizeServer("  ", out _, out _));

        var root = new Uri("https://example.com/listenbrainz/");
        var requests = new List<(string Path, string Auth, string Body)>();
        var handler = new FakeHttpMessageHandler(request =>
        {
            var body = request.Content is null ? "" : request.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            requests.Add((request.RequestUri!.AbsolutePath, request.Headers.Authorization?.ToString() ?? "", body));
            return request.RequestUri.AbsolutePath switch
            {
                "/listenbrainz/1/validate-token" => JsonText("{\"code\":200,\"valid\":true,\"user_name\":\"ponkis\",\"site_name\":\"example.com\",\"avatar_url\":\"https://example.com/avatar\"}"),
                "/listenbrainz/1/submit-listens" => JsonText("{\"status\":\"ok\"}"),
                _ => throw new InvalidOperationException("Unexpected request: " + request.RequestUri)
            };
        });
        using var httpClient = new HttpClient(handler);
        using var client = new ListenBrainzClient(httpClient);

        var account = client.ValidateTokenAsync(root, Token).GetAwaiter().GetResult();
        Check.Equal("ponkis", account.UserName);
        Check.Equal("example.com", account.SiteName);
        Check.Equal("https://example.com/avatar", account.AvatarUri?.ToString());
        Check.Equal("Token " + Token, requests[0].Auth);

        client.SubmitListensAsync(root, Token, new[] { new ListenBrainzListen("Burial", "Archangel", "Untrue", 1706704440, 240) }).GetAwaiter().GetResult();
        using (var document = JsonDocument.Parse(requests[1].Body))
        {
            Check.Equal("single", document.RootElement.GetProperty("listen_type").GetString());
            var listen = document.RootElement.GetProperty("payload")[0];
            Check.Equal(1706704440L, listen.GetProperty("listened_at").GetInt64());
            var metadata = listen.GetProperty("track_metadata");
            Check.Equal("Burial", metadata.GetProperty("artist_name").GetString());
            Check.Equal("Archangel", metadata.GetProperty("track_name").GetString());
            Check.Equal("Untrue", metadata.GetProperty("release_name").GetString());
            Check.Equal(240000L, metadata.GetProperty("additional_info").GetProperty("duration_ms").GetInt64());
            Check.Equal("Mystral", metadata.GetProperty("additional_info").GetProperty("submission_client").GetString());
        }

        client.SubmitListensAsync(root, Token, new[]
        {
            new ListenBrainzListen("A", "One", "", 1706704440, 0),
            new ListenBrainzListen("A", "Two", "", 1706704740, 0)
        }).GetAwaiter().GetResult();
        Check.Contains("\"listen_type\":\"import\"", requests[2].Body);
        Check.False(requests[2].Body.Contains("release_name", StringComparison.Ordinal));
        Check.False(requests[2].Body.Contains("duration_ms", StringComparison.Ordinal));

        client.SetPlayingNowAsync(root, Token, new ListenBrainzNowPlaying("Burial", "Near Dark", "", 200)).GetAwaiter().GetResult();
        Check.Contains("\"listen_type\":\"playing_now\"", requests[3].Body);
        Check.False(requests[3].Body.Contains("listened_at", StringComparison.Ordinal));

        // The picture comes from the same server, with the token (globe serves
        // an uploaded picture only to its owner).
        var pictureRequests = new List<string>();
        var pictureHandler = new FakeHttpMessageHandler(request =>
        {
            pictureRequests.Add(request.Headers.Authorization?.ToString() ?? "");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1, 2, 3 }) { Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png") } } };
        });
        using (var pictureHttp = new HttpClient(pictureHandler))
        using (var pictureClient = new ListenBrainzClient(pictureHttp))
        {
            var bytes = pictureClient.DownloadAvatarAsync(new Uri("https://example.com/api/listenbrainz/1/picture"), root, Token).GetAwaiter().GetResult();
            Check.Equal(3, bytes?.Length ?? 0);
            Check.Equal("Token " + Token, pictureRequests[0]);
            Check.Equal(null, pictureClient.DownloadAvatarAsync(new Uri("https://elsewhere.example/a.png"), root, Token).GetAwaiter().GetResult());
            Check.Equal(1, pictureRequests.Count);
        }

        // A picture from another host is never loaded.
        var foreign = new FakeHttpMessageHandler(_ => JsonText("{\"code\":200,\"valid\":true,\"user_name\":\"x\",\"avatar_url\":\"https://elsewhere.example/a.png\"}"));
        using (var foreignHttp = new HttpClient(foreign))
        using (var foreignClient = new ListenBrainzClient(foreignHttp))
        {
            Check.Equal(null, foreignClient.ValidateTokenAsync(root, Token).GetAwaiter().GetResult().AvatarUri);
        }

        // Each answer means something different to the caller.
        void Expect<TException>(HttpResponseMessage response) where TException : Exception
        {
            using var http = new HttpClient(new FakeHttpMessageHandler(_ => response));
            using var answering = new ListenBrainzClient(http);
            Check.Throws<TException>(() => answering.SubmitListensAsync(root, Token, new[] { new ListenBrainzListen("a", "b", "", 1706704440, 0) }).GetAwaiter().GetResult());
        }

        Expect<ListenBrainzUnauthorizedException>(Status(HttpStatusCode.Unauthorized, "{\"code\":401,\"error\":\"Invalid authorization token.\"}"));
        Expect<ListenBrainzUnavailableException>(Status(HttpStatusCode.InternalServerError));
        Expect<ListenBrainzUnavailableException>(Status((HttpStatusCode)429));
        Expect<ListenBrainzRefusedException>(Status(HttpStatusCode.BadRequest, "{\"code\":400,\"error\":\"bad listen\"}"));
        Expect<ListenBrainzRefusedException>(Status(HttpStatusCode.Found));

        using (var invalidHttp = new HttpClient(new FakeHttpMessageHandler(_ => JsonText("{\"code\":200,\"valid\":false,\"message\":\"Token invalid.\"}"))))
        using (var invalidClient = new ListenBrainzClient(invalidHttp))
        {
            Check.Throws<ListenBrainzUnauthorizedException>(() => invalidClient.ValidateTokenAsync(root, Token).GetAwaiter().GetResult());
        }
    }

    public static void QueueKeepsPlaysUntilTheServerTakesThem()
    {
        using var temp = TempDir.Create();
        var path = Path.Combine(temp.Path, "listenbrainz-listens.json");
        var queue = new ListenBrainzQueueService(path);
        for (var i = 0; i < 150; i++)
        {
            queue.Enqueue(new ListenBrainzListen("Artist", $"Song {i}", "", 1706704440 + i, 200));
        }

        // The server unreachable, or the token refused: nothing is lost.
        Check.Equal(0, queue.FlushAsync((_, _) => throw new ListenBrainzUnavailableException("offline")).GetAwaiter().GetResult());
        Check.Equal(0, queue.FlushAsync((_, _) => throw new ListenBrainzUnauthorizedException("refused")).GetAwaiter().GetResult());
        Check.Equal(150, new ListenBrainzQueueService(path).Count);

        // Back: everything goes, oldest first, in batches.
        var batches = new List<IReadOnlyList<ListenBrainzListen>>();
        Check.Equal(150, queue.FlushAsync((batch, _) =>
        {
            batches.Add(batch);
            return Task.CompletedTask;
        }).GetAwaiter().GetResult());
        Check.Equal(2, batches.Count);
        Check.Equal("Song 0", batches[0][0].Track);
        Check.Equal(0, queue.Count);

        // A play the server refuses outright is dropped rather than retried forever.
        queue.Enqueue(new ListenBrainzListen("Artist", "Refused", "", 1706704440, 0));
        queue.FlushAsync((_, _) => throw new ListenBrainzRefusedException("bad")).GetAwaiter().GetResult();
        Check.Equal(0, queue.Count);

        for (var i = 0; i < ListenBrainzQueueService.MaximumQueued + 5; i++)
        {
            queue.Enqueue(new ListenBrainzListen("Artist", $"Many {i}", "", 1706704440 + i, 0));
        }

        Check.Equal(ListenBrainzQueueService.MaximumQueued, queue.Count);
        queue.Clear();
        Check.Equal(0, queue.Count);
    }

    public static void ConnectsSendsAndDisconnects()
    {
        using var temp = TempDir.Create();
        var store = new MemorySecureCredentialStore();
        var connectionPath = Path.Combine(temp.Path, "listenbrainz-connection.json");
        var queuePath = Path.Combine(temp.Path, "listenbrainz-listens.json");
        var refuse = false;
        var submitted = 0;
        var handler = new FakeHttpMessageHandler(request =>
        {
            if (refuse)
            {
                return Status(HttpStatusCode.Unauthorized, "{\"code\":401,\"error\":\"Invalid authorization token.\"}");
            }

            if (request.RequestUri!.AbsolutePath.EndsWith("/1/validate-token", StringComparison.Ordinal))
            {
                return request.Headers.Authorization?.Parameter == Token
                    ? JsonText("{\"code\":200,\"valid\":true,\"user_name\":\"ponkis\"}")
                    : JsonText("{\"code\":200,\"valid\":false}");
            }

            var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            using var document = JsonDocument.Parse(body);
            submitted += document.RootElement.GetProperty("listen_type").GetString() == "playing_now"
                ? 0
                : document.RootElement.GetProperty("payload").GetArrayLength();
            return JsonText("{\"status\":\"ok\"}");
        });

        ListenBrainzConnectionService Create(HttpClient http) =>
            new(store, new ListenBrainzClient(http), new ListenBrainzQueueService(queuePath), connectionPath);

        using var httpClient = new HttpClient(handler);
        var service = Create(httpClient);
        Check.False(service.IsConnected);

        // A wrong token is refused and nothing is kept.
        Check.Throws<ListenBrainzUnauthorizedException>(() => service.ConnectAsync("https://example.com/listenbrainz/", "ps_wrong").GetAwaiter().GetResult());
        Check.False(service.IsConnected);
        Check.Equal(null, store.Read(ListenBrainzConnectionService.TokenCredentialKey));

        var states = new List<ListenBrainzConnectionStatus>();
        service.StateChanged += (_, _) => states.Add(service.State.Status);
        service.ConnectAsync("https://example.com/listenbrainz/1/submit-listens", Token).GetAwaiter().GetResult();
        Check.True(service.IsConnected);
        Check.Equal("ponkis", service.State.UserName);
        Check.Equal("example.com", service.State.Host);
        Check.Equal(ListenBrainzConnectionStatus.Connecting, states[0]);
        Check.Equal(Token, store.Read(ListenBrainzConnectionService.TokenCredentialKey));
        Check.False(File.ReadAllText(connectionPath).Contains(Token, StringComparison.Ordinal));

        // Plays wait in the queue until the server has them.
        service.Enqueue(new ListenBrainzListen("Burial", "Archangel", "Untrue", 1706704440, 240));
        service.Enqueue(new ListenBrainzListen("Burial", "Near Dark", "Untrue", 1706704740, 240));
        Check.Equal(2, service.FlushAsync().GetAwaiter().GetResult());
        Check.Equal(2, submitted);
        Check.Equal(2, service.PlaysSent);
        service.SetPlayingNowAsync(new ListenBrainzNowPlaying("Burial", "Ghost Hardware", "", 300)).GetAwaiter().GetResult();

        // Restarting Mystral keeps the connection without asking the server.
        var requestsBefore = handler.Count;
        var restarted = Create(httpClient);
        Check.True(restarted.IsConnected);
        Check.Equal("ponkis", restarted.State.UserName);
        Check.Equal(2, restarted.PlaysSent);
        Check.Equal(requestsBefore, handler.Count);

        // A token the server stops taking disconnects, says so, and forgets the token.
        refuse = true;
        restarted.Enqueue(new ListenBrainzListen("Burial", "Shell of Light", "", 1706705040, 240));
        Check.Equal(0, restarted.FlushAsync().GetAwaiter().GetResult());
        Check.False(restarted.IsConnected);
        Check.Equal(ListenBrainzConnectionService.RefusedTokenMessage, restarted.State.Message);
        Check.Equal(null, store.Read(ListenBrainzConnectionService.TokenCredentialKey));
        Check.Equal(0, restarted.WaitingCount);
        Check.Equal("https://example.com/listenbrainz/", restarted.LastServerText);

        // Disconnecting by hand does the same, quietly.
        refuse = false;
        restarted.ConnectAsync("https://example.com/listenbrainz/", Token).GetAwaiter().GetResult();
        restarted.Disconnect();
        Check.False(restarted.IsConnected);
        Check.Equal(string.Empty, restarted.State.Message);
        Check.Equal(null, store.Read(ListenBrainzConnectionService.TokenCredentialKey));
        Check.False(Create(httpClient).IsConnected);
    }

    public static void ValidatesSurvivesOutagesRefreshesProfileAndCachesAvatar()
    {
        using var temp = TempDir.Create();
        var store = new MemorySecureCredentialStore();
        var connectionPath = Path.Combine(temp.Path, "listenbrainz-connection.json");
        var queuePath = Path.Combine(temp.Path, "listenbrainz-listens.json");

        var mode = "ok";
        var userName = "ponkis";
        var siteName = "example.com";
        var avatarUrl = "https://example.com/api/listenbrainz/1/picture";
        var avatarPayload = new byte[] { 10, 20, 30, 40 };
        var submitted = 0;
        var validateNoCacheSeen = false;
        var avatarNoCacheSeen = false;

        var handler = new FakeHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/1/validate-token", StringComparison.Ordinal))
            {
                if (request.Headers.CacheControl is { NoCache: true, NoStore: true })
                {
                    validateNoCacheSeen = true;
                }

                return mode switch
                {
                    "offline" => Status(HttpStatusCode.ServiceUnavailable, "{\"error\":\"down\"}"),
                    "network" => throw new HttpRequestException("No network"),
                    "revoked" => Status(HttpStatusCode.Forbidden, "{\"error\":\"revoked\"}"),
                    _ => JsonText(JsonSerializer.Serialize(new
                    {
                        code = 200,
                        valid = true,
                        user_name = userName,
                        site_name = siteName,
                        avatar_url = avatarUrl
                    }))
                };
            }

            if (request.RequestUri.AbsolutePath.Contains("/picture", StringComparison.Ordinal))
            {
                if (request.Headers.CacheControl is { NoCache: true, NoStore: true })
                {
                    avatarNoCacheSeen = true;
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(avatarPayload)
                    {
                        Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png") }
                    }
                };
            }

            if (mode is "offline" or "network")
            {
                return Status(HttpStatusCode.ServiceUnavailable);
            }

            if (mode == "revoked")
            {
                return Status(HttpStatusCode.Unauthorized);
            }

            var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.GetProperty("listen_type").GetString() != "playing_now")
            {
                submitted += doc.RootElement.GetProperty("payload").GetArrayLength();
            }

            return JsonText("{\"status\":\"ok\"}");
        });

        using var httpClient = new HttpClient(handler);
        using var service = new ListenBrainzConnectionService(
            store,
            new ListenBrainzClient(httpClient),
            new ListenBrainzQueueService(queuePath),
            connectionPath,
            ownsClient: false,
            options: new ListenBrainzConnectionOptions { StatusPollInterval = TimeSpan.FromMilliseconds(40) });

        var unavailableEvents = 0;
        var revokedEvents = 0;
        var recoveredHosts = new List<string>();
        service.BackOnline += recoveredHosts.Add;
        service.ServerUnavailable += (_, _) => Interlocked.Increment(ref unavailableEvents);
        service.TokenRevoked += (_, _) => Interlocked.Increment(ref revokedEvents);

        service.ConnectAsync("https://example.com/listenbrainz/", Token).GetAwaiter().GetResult();
        Check.True(validateNoCacheSeen);
        Check.Equal(ListenBrainzConnectionStatus.Connected, service.State.Status);
        Check.True(service.State.CanSend);

        // Download and cache avatar bytes; cache survives restart.
        var downloaded = service.DownloadAvatarAsync().GetAwaiter().GetResult();
        Check.NotNull(downloaded);
        Check.True(avatarNoCacheSeen);
        service.CacheAvatar(service.State.AvatarUri!, downloaded!);
        Check.Equal(4, service.GetCachedAvatar(service.State.AvatarUri)?.Length ?? 0);

        using (var restarted = new ListenBrainzConnectionService(
            store,
            new ListenBrainzClient(httpClient),
            new ListenBrainzQueueService(queuePath),
            connectionPath))
        {
            Check.Equal(ListenBrainzConnectionStatus.Validating, restarted.State.Status);
            Check.True(restarted.IsConnected);
            Check.Equal(4, restarted.GetCachedAvatar(restarted.State.AvatarUri)?.Length ?? 0);
        }

        // Server outage: switches to Offline, raises ServerUnavailable once, keeps token/avatar/queue,
        // and skips network calls on Flush/SetPlayingNow until recheck succeeds.
        mode = "network";
        Check.False(service.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal(ListenBrainzConnectionStatus.Offline, service.State.Status);
        Check.True(service.State.IsOffline);
        Check.True(service.IsConnected);
        Check.False(service.State.CanSend);
        Check.Equal(1, unavailableEvents);
        Check.Equal(Token, store.Read(ListenBrainzConnectionService.TokenCredentialKey));
        Check.Equal(4, service.GetCachedAvatar(service.State.AvatarUri)?.Length ?? 0);

        // Repeat failed checks during the same outage must not raise a second popup event.
        Check.False(service.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal(1, unavailableEvents);

        service.Enqueue(new ListenBrainzListen("Burial", "Untrue", "Untrue", 1706704440, 240));
        var requestsWhileOffline = handler.Count;
        Check.Equal(0, service.FlushAsync().GetAwaiter().GetResult());
        service.SetPlayingNowAsync(new ListenBrainzNowPlaying("Burial", "Untrue", "", 240)).GetAwaiter().GetResult();
        Check.Equal(null, service.DownloadAvatarAsync().GetAwaiter().GetResult());
        Check.Equal(requestsWhileOffline, handler.Count);
        Check.Equal(1, service.WaitingCount);

        // Server returns with updated user name and new avatar URL: old avatar cache clears,
        // state returns to Connected, and queued plays flush cleanly.
        mode = "ok";
        userName = "ponkis-updated";
        avatarUrl = "https://example.com/api/listenbrainz/1/picture-v2";
        avatarPayload = new byte[] { 99, 98, 97, 96, 95 };
        Check.True(service.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal(ListenBrainzConnectionStatus.Connected, service.State.Status);
        Check.Equal("ponkis-updated", service.State.UserName);
        Check.Equal("https://example.com/api/listenbrainz/1/picture-v2", service.State.AvatarUri?.ToString());
        Check.Equal(null, service.GetCachedAvatar(new Uri("https://example.com/api/listenbrainz/1/picture")));
        Check.Equal(1, service.FlushAsync().GetAwaiter().GetResult());
        Check.Equal(1, submitted);
        Check.Equal(0, service.WaitingCount);

        Check.Sequence(new[] { service.State.Host }, recoveredHosts);
        // A later distinct outage raises ServerUnavailable again.
        mode = "offline";
        Check.False(service.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal(2, unavailableEvents);

        // Periodic monitor detects a revoked token, disconnects, clears queue/cache, and alerts once.
        mode = "ok";
        Check.True(service.ValidateAsync().GetAwaiter().GetResult());
        service.StartAsync().GetAwaiter().GetResult();
        mode = "revoked";
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && service.IsConnected)
        {
            Thread.Sleep(20);
        }

        service.StopAsync().GetAwaiter().GetResult();
        Check.False(service.IsConnected);
        Check.Equal(ListenBrainzConnectionStatus.Disconnected, service.State.Status);
        Check.Equal(ListenBrainzConnectionService.RefusedTokenMessage, service.State.Message);
        Check.Equal(1, revokedEvents);
        Check.Equal(null, store.Read(ListenBrainzConnectionService.TokenCredentialKey));
        Check.Equal(null, store.Read(ListenBrainzConnectionService.AvatarCacheCredentialKey));
    }

    public static void SupportsMultipleIndependentServersAndLegacyMigration()
    {
        using var temp = TempDir.Create();
        var store = new MemorySecureCredentialStore();
        var connectionPath = Path.Combine(temp.Path, "listenbrainz-connection.json");
        var queuePath = Path.Combine(temp.Path, "listenbrainz-listens.json");

        // Legacy v1 single-connection file migrates cleanly and preserves legacyInitialSendPlays.
        File.WriteAllText(connectionPath, JsonSerializer.Serialize(new
        {
            ServerUrl = "https://api.listenbrainz.org/",
            UserName = "legacy_user",
            SiteName = "",
            AvatarUrl = "",
            PlaysSent = 7
        }));
        store.Write(ListenBrainzConnectionService.TokenCredentialKey, Token);

        var server2Token = "lb_second_server_token_0123456789abcdef";
        var server2Mode = "ok";
        var server1Submitted = 0;
        var server2Submitted = 0;
        var server1NowPlaying = 0;
        var server2NowPlaying = 0;

        var handler = new FakeHttpMessageHandler(request =>
        {
            var host = request.RequestUri!.Host;
            var path = request.RequestUri.AbsolutePath;
            var isServer1 = host.Equals("api.listenbrainz.org", StringComparison.OrdinalIgnoreCase);

            if (!isServer1 && server2Mode == "offline")
            {
                return Status(HttpStatusCode.ServiceUnavailable, "{\"error\":\"down\"}");
            }

            if (!isServer1 && server2Mode == "revoked")
            {
                return Status(HttpStatusCode.Unauthorized, "{\"code\":401,\"error\":\"revoked\"}");
            }

            if (path.EndsWith("/1/validate-token", StringComparison.Ordinal))
            {
                if (isServer1 && request.Headers.Authorization?.Parameter == Token)
                {
                    return JsonText("{\"code\":200,\"valid\":true,\"user_name\":\"legacy_user\"}");
                }

                if (!isServer1 && request.Headers.Authorization?.Parameter == server2Token)
                {
                    return JsonText("{\"code\":200,\"valid\":true,\"user_name\":\"ponkis\",\"site_name\":\"custom.fm\"}");
                }

                return JsonText("{\"code\":200,\"valid\":false}");
            }

            var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(body);
            var type = doc.RootElement.GetProperty("listen_type").GetString();
            var count = doc.RootElement.GetProperty("payload").GetArrayLength();
            if (isServer1)
            {
                if (type == "playing_now") server1NowPlaying++;
                else server1Submitted += count;
            }
            else
            {
                if (type == "playing_now") server2NowPlaying++;
                else server2Submitted += count;
            }

            return JsonText("{\"status\":\"ok\"}");
        });

        using var httpClient = new HttpClient(handler);
        using var service = new ListenBrainzConnectionService(
            store,
            new ListenBrainzClient(httpClient),
            new ListenBrainzQueueService(queuePath),
            connectionPath,
            legacyInitialSendPlays: false);

        Check.True(service.IsConnected);
        Check.Equal(1, service.Connections.Count);
        Check.Equal("legacy_user", service.Connections[0].UserName);
        Check.Equal(7, service.Connections[0].PlaysSent);
        Check.False(service.Connections[0].SendPlays);
        Check.False(service.HasSendingConnection);
        Check.Equal("https://listenbrainz.org/user/legacy_user/", service.Connections[0].ProfileUri?.AbsoluteUri);

        // Enable migrated server and add a second independent server.
        var firstId = service.Connections[0].ConnectionId;
        service.SetSendPlays(firstId, true);
        Check.True(service.HasSendingConnection);
        Check.True(service.ValidateAsync().GetAwaiter().GetResult());

        var secondAccount = service.ConnectAsync("https://example.com/listenbrainz/", server2Token).GetAwaiter().GetResult();
        Check.Equal("ponkis", secondAccount.UserName);
        Check.Equal(2, service.Connections.Count);
        var secondId = service.Connections.Single(c => c.ConnectionId != firstId).ConnectionId;
        Check.Equal("custom.fm", service.GetConnection(secondId)?.Host);
        Check.Equal(null, service.GetConnection(secondId)?.ProfileUri);

        // Tokens stay strictly in DPAPI and never touch listenbrainz-connection.json.
        var persistedJson = File.ReadAllText(connectionPath);
        Check.False(persistedJson.Contains(Token, StringComparison.Ordinal));
        Check.False(persistedJson.Contains(server2Token, StringComparison.Ordinal));
        Check.Equal(Token, store.Read(ListenBrainzConnectionService.GetTokenCredentialKey(firstId)));
        Check.Equal(server2Token, store.Read(ListenBrainzConnectionService.GetTokenCredentialKey(secondId)));

        // Reconnecting the same (server, user) updates in place without duplicating.
        service.ConnectAsync("https://example.com/listenbrainz/", server2Token).GetAwaiter().GetResult();
        Check.Equal(2, service.Connections.Count);

        // Both servers receive plays and now-playing independently.
        service.SetPlayingNowAsync(new ListenBrainzNowPlaying("Burial", "Archangel", "Untrue", 240)).GetAwaiter().GetResult();
        Check.Equal(1, server1NowPlaying);
        Check.Equal(1, server2NowPlaying);

        service.Enqueue(new ListenBrainzListen("Burial", "Archangel", "Untrue", 1706704440, 240));
        Check.Equal(2, service.FlushAsync().GetAwaiter().GetResult());
        Check.Equal(1, server1Submitted);
        Check.Equal(1, server2Submitted);
        Check.Equal(8, service.GetConnection(firstId)?.PlaysSent);
        Check.Equal(1, service.GetConnection(secondId)?.PlaysSent);

        // Pausing Server 1 stops sending to Server 1 while Server 2 continues normally.
        service.SetSendPlays(firstId, false);
        service.Enqueue(new ListenBrainzListen("Burial", "Near Dark", "Untrue", 1706704740, 240));
        Check.Equal(1, service.FlushAsync().GetAwaiter().GetResult());
        Check.Equal(1, server1Submitted);
        Check.Equal(2, server2Submitted);

        // Server 2 outage leaves Server 1 healthy and queues Server 2's play until recovery.
        service.SetSendPlays(firstId, true);
        server2Mode = "offline";
        Check.False(service.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal(ListenBrainzConnectionStatus.Connected, service.GetConnection(firstId)?.Status);
        Check.Equal(ListenBrainzConnectionStatus.Offline, service.GetConnection(secondId)?.Status);

        service.Enqueue(new ListenBrainzListen("Burial", "Ghost Hardware", "Untrue", 1706705040, 240));
        Check.Equal(1, service.FlushAsync().GetAwaiter().GetResult());
        Check.Equal(2, server1Submitted);
        Check.Equal(2, server2Submitted);
        Check.Equal(1, service.GetConnection(secondId)?.WaitingCount);

        // Restart reloads both connections and preserves queued play for Server 2.
        using (var restarted = new ListenBrainzConnectionService(
            store,
            new ListenBrainzClient(httpClient),
            new ListenBrainzQueueService(queuePath),
            connectionPath))
        {
            Check.Equal(2, restarted.Connections.Count);
            Check.Equal(8 + 1, restarted.GetConnection(firstId)?.PlaysSent);
            Check.Equal(2, restarted.GetConnection(secondId)?.PlaysSent);
            Check.Equal(1, restarted.GetConnection(secondId)?.WaitingCount);
        }

        // Server 2 recovers and flushes only its queued play.
        server2Mode = "ok";
        Check.True(service.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal(1, service.FlushAsync().GetAwaiter().GetResult());
        Check.Equal(2, server1Submitted);
        Check.Equal(3, server2Submitted);
        Check.Equal(0, service.GetConnection(secondId)?.WaitingCount);

        // Revoking Server 2 disconnects only Server 2; Server 1 stays connected.
        string? revokedHost = null;
        string? revokedId = null;
        service.TokenRevoked += (_, args) =>
        {
            revokedHost = args.Host;
            revokedId = args.ConnectionId;
        };
        server2Mode = "revoked";
        Check.False(service.ValidateAsync().GetAwaiter().GetResult());
        Check.Equal("custom.fm", revokedHost);
        Check.Equal(secondId, revokedId);
        Check.Equal(1, service.Connections.Count);
        Check.Equal(firstId, service.Connections[0].ConnectionId);
        Check.Equal(null, store.Read(ListenBrainzConnectionService.GetTokenCredentialKey(secondId)));
        Check.Equal(Token, store.Read(ListenBrainzConnectionService.GetTokenCredentialKey(firstId)));
    }
}

static class ModelTests
{
    public static void DefaultsAndComputedPropertiesAreStable()
    {
        // Viewer features need only key + username; scrobbling adds secret + password.
        Check.False(new LastFmCredentials { ApiKey = "a", Username = "u" }.HasViewerCredentials);
        Check.False(new LastFmCredentials { Enabled = true, ApiKey = "a" }.HasViewerCredentials);
        Check.True(new LastFmCredentials { Enabled = true, ApiKey = "a", Username = "u" }.HasViewerCredentials);
        Check.True(new LastFmCredentials { Enabled = true, ApiKey = "a", Username = "u" }.IsConfigured);
        Check.False(new LastFmCredentials { Enabled = true, ApiKey = "a", Username = "u" }.HasScrobblingCredentials);
        Check.False(new LastFmCredentials { Enabled = true, ApiKey = "a", ApiSecret = "s", Username = "u", ScrobblingEnabled = true }.IsConfigured);
        Check.True(new LastFmCredentials { Enabled = true, ApiKey = "a", ApiSecret = "s", Username = "u", Password = "p", ScrobblingEnabled = true }.IsConfigured);
        Check.True(new LastFmCredentials { Enabled = true, ApiKey = "a", ApiSecret = "s", Username = "u", Password = "p" }.HasScrobblingCredentials);
        Check.True(new BehaviorSettings().CloseToTray);
        Check.True(new BehaviorSettings().PreferOnlineCoverArt);
        Check.Equal(
            BurnLyricsProvider.MusicBrainzAssisted,
            new BehaviorSettings().BurnLyricsProvider);
        Check.Equal("#4A5258", AppearanceSettings.DefaultPlayerThemeColor);
        Check.Equal(string.Empty, new AppearanceSettings().PlayerThemeColor);
        Check.Equal(0, AppearanceSettings.MinimumGlassTransparency);
        Check.Equal(50, AppearanceSettings.DefaultGlassTransparency);
        Check.Equal(100, AppearanceSettings.MaximumGlassTransparency);
        Check.Equal(50, new AppearanceSettings().GlassTransparency);
        Check.Equal(0, AppearanceSettings.NormalizeGlassTransparency(-15));
        Check.Equal(65, AppearanceSettings.NormalizeGlassTransparency(65));
        Check.Equal(100, AppearanceSettings.NormalizeGlassTransparency(150));
        Check.False(new AppearanceSettings().TintPlaybackControls);
        Check.False(new AppearanceSettings().CompactSideActionButtons);
        Check.Equal(
            "#0A7FFF",
            AppearanceSettings.FormatPlayerThemeColor(0x0A, 0x7F, 0xFF));
        Check.Equal(
            "#A1B2C3",
            AppearanceSettings.NormalizePlayerThemeColor("  #a1b2c3 "));
        Check.Equal(
            string.Empty,
            AppearanceSettings.NormalizePlayerThemeColor("#A1B2C3FF"));
        Check.True(AppearanceSettings.TryParsePlayerThemeColor(
            "#0A7FFF",
            out var themeRed,
            out var themeGreen,
            out var themeBlue));
        Check.Equal((byte)0x0A, themeRed);
        Check.Equal((byte)0x7F, themeGreen);
        Check.Equal((byte)0xFF, themeBlue);
        Check.False(AppearanceSettings.TryParsePlayerThemeColor(
            "not-a-color",
            out _,
            out _,
            out _));
        Check.Equal("No active track", MediaSnapshot.Empty.Title);
        Check.False(MediaSnapshot.Empty.HasSession);
        Check.Equal(DateTimeOffset.FromUnixTimeSeconds(0).LocalDateTime.ToString("yyyy-MM-dd"), new ScrobbleRecord { Timestamp = 0 }.FormattedTime[..10]);
        Check.False(new ScrobbleRecord().IsSelected);

        var globeBurn = GlobeBurnShareRequest.FromDraft(new BurnTrackDraft
        {
            SourcePath = "song.wav",
            Album = " ",
            Artist = "",
            TrackTotal = "9999"
        });
        Check.Equal("Unknown album", globeBurn.Album);
        Check.Equal("Unknown artist", globeBurn.Artist);
        Check.Equal(GlobeBurnShareRequest.MaximumTrackCount, globeBurn.TrackCount);

        var lines = new[] { new LyricLine(TimeSpan.Zero, "line") };
        Check.Equal(LyricsStatus.Synced, LyricsResult.Synced(lines).Status);
        Check.Same(lines, LyricsResult.Synced(lines).SyncedLines);
        Check.Equal(LyricsStatus.Error, LyricsResult.Error("bad").Status);
    }
}

static class ArtworkLoadingPolicyTests
{
    public static void WaitsForSettledCover()
    {
        static bool Accept(
            double elapsedMs,
            bool hasArt = true,
            string fingerprint = "NEW",
            bool online = false,
            double stableMs = 1000,
            bool pending = false,
            bool sameAlbum = false) =>
            ArtworkLoadingPolicy.ShouldAccept(
                TimeSpan.FromMilliseconds(elapsedMs),
                hasArt,
                hasArt ? fingerprint : string.Empty,
                online,
                TimeSpan.FromMilliseconds(stableMs),
                pending,
                outgoingFingerprint: "OLD-ONLINE",
                outgoingSessionFingerprint: "OLD",
                isSameAlbum: sameAlbum);

        // A distinct thumbnail shows once it has stayed unchanged; a stand-in that is
        // replaced within the stable time (Chrome's app icon) never shows.
        Check.True(Accept(500, stableMs: 450));
        Check.False(Accept(300, stableMs: 300));
        Check.True(Accept(100, online: true, stableMs: 0));

        // The outgoing thumbnail (session or online) under the new title is stale.
        Check.False(Accept(1000, fingerprint: "OLD"));
        Check.False(Accept(1000, fingerprint: "OLD-ONLINE"));
        Check.True(Accept(1600, fingerprint: "OLD"));
        Check.True(Accept(100, fingerprint: "OLD", sameAlbum: true));

        // A pending online lookup holds back the session thumbnail, but not forever.
        Check.False(Accept(3000, pending: true));
        Check.False(Accept(3000, fingerprint: "OLD", pending: true, sameAlbum: true));
        Check.True(Accept(4100, pending: true));

        // No cover settles on the placeholder after the delayed artwork refreshes.
        Check.False(Accept(1000, hasArt: false));
        Check.True(Accept(1600, hasArt: false));
        Check.False(Accept(3000, hasArt: false, pending: true));
        Check.True(Accept(6000, hasArt: false, pending: true));
        Check.True(Accept(6000, fingerprint: "OLD", pending: true));

        // Evaluate distinguishes clean settles from timeouts (Warning) and online errors (Error).
        var cleanCover = ArtworkLoadingPolicy.Evaluate(
            TimeSpan.FromMilliseconds(500),
            hasIncomingArtwork: true,
            incomingFingerprint: "NEW",
            isOnlineCover: false,
            incomingStableFor: TimeSpan.FromMilliseconds(450),
            isOnlineLookupPending: false,
            outgoingFingerprint: "OLD-ONLINE",
            outgoingSessionFingerprint: "OLD",
            isSameAlbum: false);
        Check.True(cleanCover.ShouldAccept);
        Check.Equal(LoadingStatusIcon.None, cleanCover.FailureIcon);

        var coverlessTrack = ArtworkLoadingPolicy.Evaluate(
            TimeSpan.FromMilliseconds(1600),
            hasIncomingArtwork: false,
            incomingFingerprint: string.Empty,
            isOnlineCover: false,
            incomingStableFor: TimeSpan.Zero,
            isOnlineLookupPending: false,
            outgoingFingerprint: "OLD-ONLINE",
            outgoingSessionFingerprint: "OLD",
            isSameAlbum: false);
        Check.True(coverlessTrack.ShouldAccept);
        Check.Equal(LoadingStatusIcon.None, coverlessTrack.FailureIcon);

        var onlineTimeout = ArtworkLoadingPolicy.Evaluate(
            TimeSpan.FromMilliseconds(4100),
            hasIncomingArtwork: true,
            incomingFingerprint: "NEW",
            isOnlineCover: false,
            incomingStableFor: TimeSpan.FromMilliseconds(1000),
            isOnlineLookupPending: true,
            outgoingFingerprint: "OLD-ONLINE",
            outgoingSessionFingerprint: "OLD",
            isSameAlbum: false);
        Check.True(onlineTimeout.ShouldAccept);
        Check.Equal(LoadingStatusIcon.Warning, onlineTimeout.FailureIcon);

        var onlineError = ArtworkLoadingPolicy.Evaluate(
            TimeSpan.FromMilliseconds(500),
            hasIncomingArtwork: true,
            incomingFingerprint: "NEW",
            isOnlineCover: false,
            incomingStableFor: TimeSpan.FromMilliseconds(450),
            isOnlineLookupPending: false,
            outgoingFingerprint: "OLD-ONLINE",
            outgoingSessionFingerprint: "OLD",
            isSameAlbum: false,
            onlineFailureIcon: LoadingStatusIcon.Error);
        Check.True(onlineError.ShouldAccept);
        Check.Equal(LoadingStatusIcon.Error, onlineError.FailureIcon);

        var staleMaxWait = ArtworkLoadingPolicy.Evaluate(
            TimeSpan.FromSeconds(6),
            hasIncomingArtwork: true,
            incomingFingerprint: "OLD",
            isOnlineCover: false,
            incomingStableFor: TimeSpan.FromSeconds(6),
            isOnlineLookupPending: false,
            outgoingFingerprint: "OLD-ONLINE",
            outgoingSessionFingerprint: "OLD",
            isSameAlbum: false);
        Check.True(staleMaxWait.ShouldAccept);
        Check.Equal(LoadingStatusIcon.Warning, staleMaxWait.FailureIcon);
    }
}

static class AppAudioSessionMatcherTests
{
    public static void MatchesSessionsOfTheSameApp()
    {
        static AudioSessionOwner Desktop(string path) => new(path, string.Empty);

        // A packaged app matches every process of its package, including helpers.
        var appleMusic = AppAudioSessionMatcher.Describe("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App");
        Check.Equal("AppleInc.AppleMusicWin_nzyj5cx40ttqa", appleMusic.PackageFamilyName);
        Check.True(AppAudioSessionMatcher.Matches(appleMusic, new AudioSessionOwner(
            @"C:\Program Files\WindowsApps\AppleInc.AppleMusicWin_1.0_x64__nzyj5cx40ttqa\AMPLibraryAgent.exe",
            "appleinc.applemusicwin_nzyj5cx40ttqa")));
        Check.False(AppAudioSessionMatcher.Matches(appleMusic, new AudioSessionOwner(
            @"C:\Program Files\WindowsApps\AppleInc.iCloud_1.0_x64__nzyj5cx40ttqa\iCloudPhotos.exe",
            "AppleInc.iCloud_nzyj5cx40ttqa")));
        Check.False(AppAudioSessionMatcher.Matches(appleMusic, Desktop(@"C:\Apps\AMPLibraryAgent.exe")));

        // Desktop IDs name the executable directly or by its base name.
        var spotify = AppAudioSessionMatcher.Describe("Spotify.exe");
        Check.True(AppAudioSessionMatcher.Matches(spotify, Desktop(@"C:\Users\me\AppData\Roaming\Spotify\Spotify.exe")));
        Check.False(AppAudioSessionMatcher.Matches(spotify, Desktop(@"C:\Program Files\Google\Chrome\Application\chrome.exe")));

        var chrome = AppAudioSessionMatcher.Describe("Chrome");
        Check.True(AppAudioSessionMatcher.Matches(chrome, Desktop(@"C:\Program Files\Google\Chrome\Application\chrome.exe")));
        Check.True(AppAudioSessionMatcher.Matches(
            AppAudioSessionMatcher.Describe("Chrome.UserData.Profile1"),
            Desktop(@"C:\Program Files\Google\Chrome\Application\chrome.exe")));
        Check.False(AppAudioSessionMatcher.Matches(chrome, Desktop(@"C:\Program Files\Microsoft\Edge\msedge.exe")));

        // A packaged process never matches a desktop ID with the same executable name.
        Check.False(AppAudioSessionMatcher.Matches(spotify, new AudioSessionOwner(
            @"C:\Program Files\WindowsApps\SpotifyAB.SpotifyMusic_1.0_x86__zpdnekdrzrea0\Spotify.exe",
            "SpotifyAB.SpotifyMusic_zpdnekdrzrea0")));

        // A hashed ID (Firefox) needs the Start menu entry's executable.
        var firefoxUnresolved = AppAudioSessionMatcher.Describe("308046B0AF4A39CB");
        Check.False(AppAudioSessionMatcher.Matches(firefoxUnresolved, Desktop(@"C:\Program Files\Mozilla Firefox\firefox.exe")));
        var firefox = AppAudioSessionMatcher.Describe("308046B0AF4A39CB", @"C:\Program Files\Mozilla Firefox\firefox.exe");
        Check.True(AppAudioSessionMatcher.Matches(firefox, Desktop(@"C:\Program Files\Mozilla Firefox\firefox.exe")));

        // No app, no match; an owner whose process could not be read never matches.
        Check.True(AppAudioSessionMatcher.Describe("  ").IsEmpty);
        Check.False(AppAudioSessionMatcher.Matches(AppAudioSessionMatcher.Describe(null), Desktop(@"C:\x\chrome.exe")));
        Check.False(AppAudioSessionMatcher.Matches(chrome, Desktop(string.Empty)));

        // Several sessions show the loudest audible level; all muted reads as muted.
        Check.Equal((0f, false), AppAudioSessionMatcher.Combine([]));
        Check.Equal((0.8f, false), AppAudioSessionMatcher.Combine([(0.3f, false), (0.8f, false)]));
        Check.Equal((0.3f, false), AppAudioSessionMatcher.Combine([(0.3f, false), (0.9f, true)]));
        Check.Equal((0.9f, true), AppAudioSessionMatcher.Combine([(0.3f, true), (0.9f, true)]));
    }
}

static class MediaSourceFilterTests
{
    public static void PersistsNormalizesAndComparesSettings()
    {
        using var temp = TempDir.Create();
        var path = Path.Combine(temp.Path, "settings.json");
        var service = new AppSettingsService(path, new MemorySecureCredentialStore());

        // Global by default.
        Check.False(service.Settings.MediaSource.LockToSelectedApps);
        Check.Equal(0, service.Settings.MediaSource.AllowedApps.Count);
        Check.True(service.Settings.MediaSource.IsValid);

        service.Save(new AppSettings
        {
            MediaSource = new MediaSourceSettings
            {
                LockToSelectedApps = true,
                AllowedApps =
                [
                    new MediaAppRule
                    {
                        Kind = MediaAppMatchKind.Executable,
                        Value = @" C:\Users\me\AppData\Roaming\Spotify\Spotify.exe ",
                        DisplayName = " Spotify "
                    },
                    new MediaAppRule
                    {
                        Kind = MediaAppMatchKind.Executable,
                        Value = "SPOTIFY.EXE",
                        DisplayName = "Duplicate Spotify"
                    },
                    new MediaAppRule
                    {
                        Kind = MediaAppMatchKind.PackageFamily,
                        Value = " AppleInc.AppleMusicWin_nzyj5cx40ttqa ",
                        DisplayName = "Apple Music"
                    },
                    new MediaAppRule
                    {
                        Kind = MediaAppMatchKind.Executable,
                        Value = "   ",
                        DisplayName = "Blank"
                    }
                ]
            }
        });

        Check.True(service.Settings.MediaSource.LockToSelectedApps);
        Check.Equal(2, service.Settings.MediaSource.AllowedApps.Count);
        Check.Equal("Spotify.exe", service.Settings.MediaSource.AllowedApps[0].Value);
        Check.Equal("Spotify", service.Settings.MediaSource.AllowedApps[0].DisplayName);
        Check.Equal("AppleInc.AppleMusicWin_nzyj5cx40ttqa", service.Settings.MediaSource.AllowedApps[1].Value);

        var reloaded = new AppSettingsService(path, new MemorySecureCredentialStore());
        Check.True(reloaded.Settings.MediaSource.LockToSelectedApps);
        Check.Equal(2, reloaded.Settings.MediaSource.AllowedApps.Count);

        // Order-insensitive and display-name-tolerant equality keeps Settings dirty checks accurate.
        var reordered = new MediaSourceSettings
        {
            LockToSelectedApps = true,
            AllowedApps =
            [
                new MediaAppRule
                {
                    Kind = MediaAppMatchKind.PackageFamily,
                    Value = "appleinc.applemusicwin_nzyj5cx40ttqa",
                    DisplayName = "Apple Music (Updated)"
                },
                new MediaAppRule
                {
                    Kind = MediaAppMatchKind.Executable,
                    Value = "spotify.exe",
                    DisplayName = "Spotify"
                }
            ]
        };
        Check.Equal(reloaded.Settings.MediaSource, reordered);
        Check.Equal(reloaded.Settings.MediaSource.GetHashCode(), reordered.GetHashCode());

        // Locked mode with zero apps is invalid for UI Save and falls back to unlocked on corrupt load.
        var emptyLocked = new MediaSourceSettings { LockToSelectedApps = true };
        Check.False(emptyLocked.IsValid);
        var invalidJsonPath = Path.Combine(temp.Path, "empty-locked.json");
        File.WriteAllText(
            invalidJsonPath,
            """{"MediaSource":{"LockToSelectedApps":true,"AllowedApps":[]}}""");
        var recovered = new AppSettingsService(invalidJsonPath, new MemorySecureCredentialStore());
        Check.False(recovered.Settings.MediaSource.LockToSelectedApps);
        Check.Equal(0, recovered.Settings.MediaSource.AllowedApps.Count);

        // Switching back to global keeps previously chosen apps saved for later.
        service.Save(new AppSettings
        {
            MediaSource = new MediaSourceSettings
            {
                LockToSelectedApps = false,
                AllowedApps = reloaded.Settings.MediaSource.AllowedApps
            }
        });
        var unlockedReload = new AppSettingsService(path, new MemorySecureCredentialStore());
        Check.False(unlockedReload.Settings.MediaSource.LockToSelectedApps);
        Check.Equal(2, unlockedReload.Settings.MediaSource.AllowedApps.Count);
    }

    public static void MatchesRulesAndSelectsBestSession()
    {
        var spotifyRule = MediaSourceFilter.CreateRuleFromExecutablePath(@"C:\Apps\Spotify.exe", "Spotify")!;
        var appleRule = MediaSourceFilter.CreateRuleFromMediaSession(
            "AppleInc.AppleMusicWin_nzyj5cx40ttqa!App",
            displayName: "Apple Music")!;
        var firefoxRule = MediaSourceFilter.CreateRuleFromMediaSession(
            "308046B0AF4A39CB",
            @"C:\Program Files\Mozilla Firefox\firefox.exe",
            "Firefox")!;
        var chromeRule = MediaSourceFilter.CreateRuleFromExecutablePath(@"C:\Chrome\chrome.exe", "Google Chrome")!;
        var customRule = MediaSourceFilter.CreateRuleFromMediaSession(
            "com.github.th-ch.youtube-music",
            displayName: "YouTube Music")!;

        Check.Equal(MediaAppMatchKind.PackageFamily, appleRule.Kind);
        Check.Equal("AppleInc.AppleMusicWin_nzyj5cx40ttqa", appleRule.Value);
        Check.Equal(MediaAppMatchKind.Executable, firefoxRule.Kind);
        Check.Equal("firefox.exe", firefoxRule.Value);
        Check.Equal(MediaAppMatchKind.AppUserModelId, customRule.Kind);

        // Rule matching covers Store packages, desktop exes, browser profiles, Start-menu hashes, and custom IDs.
        Check.True(MediaSourceFilter.MatchesRule(appleRule, "appleinc.applemusicwin_nzyj5cx40ttqa!App"));
        Check.False(MediaSourceFilter.MatchesRule(spotifyRule, "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify"));
        Check.True(MediaSourceFilter.MatchesRule(spotifyRule, "Spotify.exe"));
        Check.True(MediaSourceFilter.MatchesRule(chromeRule, "Chrome"));
        Check.True(MediaSourceFilter.MatchesRule(chromeRule, "Chrome.UserData.Profile1"));
        Check.False(MediaSourceFilter.MatchesRule(chromeRule, "MSEdge"));
        Check.True(MediaSourceFilter.MatchesRule(firefoxRule, "308046B0AF4A39CB", @"C:\Program Files\Mozilla Firefox\firefox.exe"));
        Check.False(MediaSourceFilter.MatchesRule(firefoxRule, "308046B0AF4A39CB"));
        Check.True(MediaSourceFilter.MatchesRule(customRule, "com.github.th-ch.youtube-music"));

        // Global mode always follows Windows' current session.
        var globalSettings = new MediaSourceSettings
        {
            LockToSelectedApps = false,
            AllowedApps = [spotifyRule]
        };
        var candidates = new MediaSessionCandidate<string>[]
        {
            new("chrome-session", "Chrome", null, MediaSessionPlaybackKind.Playing, IsCurrentWindowsSession: true, IsCurrentlyAttached: false),
            new("spotify-session", "Spotify.exe", null, MediaSessionPlaybackKind.Playing, IsCurrentWindowsSession: false, IsCurrentlyAttached: true)
        };
        Check.Equal("chrome-session", MediaSourceFilter.SelectSession(globalSettings, candidates));

        // Locked to Spotify: keeps background Spotify even when Chrome takes Windows' current session.
        var spotifyOnly = new MediaSourceSettings
        {
            LockToSelectedApps = true,
            AllowedApps = [spotifyRule]
        };
        Check.Equal("spotify-session", MediaSourceFilter.SelectSession(spotifyOnly, candidates));

        // Locked to Spotify while Spotify is paused and Chrome plays: still stays on Spotify.
        var spotifyPausedCandidates = new MediaSessionCandidate<string>[]
        {
            new("chrome-session", "Chrome", null, MediaSessionPlaybackKind.Playing, IsCurrentWindowsSession: true, IsCurrentlyAttached: false),
            new("spotify-session", "Spotify.exe", null, MediaSessionPlaybackKind.Paused, IsCurrentWindowsSession: false, IsCurrentlyAttached: true)
        };
        Check.Equal("spotify-session", MediaSourceFilter.SelectSession(spotifyOnly, spotifyPausedCandidates));

        // Locked to Spotify when only Chrome is open: drops to idle (null).
        var chromeOnly = new MediaSessionCandidate<string>[]
        {
            new("chrome-session", "Chrome", null, MediaSessionPlaybackKind.Playing, IsCurrentWindowsSession: true, IsCurrentlyAttached: false)
        };
        Check.Equal(null, MediaSourceFilter.SelectSession(spotifyOnly, chromeOnly));

        // Locked to multiple apps: prefers playing current, then playing attached (no flapping), then paused.
        var spotifyAndApple = new MediaSourceSettings
        {
            LockToSelectedApps = true,
            AllowedApps = [spotifyRule, appleRule]
        };
        var switchToPlayingCurrent = new MediaSessionCandidate<string>[]
        {
            new("spotify-session", "Spotify.exe", null, MediaSessionPlaybackKind.Playing, IsCurrentWindowsSession: true, IsCurrentlyAttached: false),
            new("apple-session", "AppleInc.AppleMusicWin_nzyj5cx40ttqa!App", null, MediaSessionPlaybackKind.Paused, IsCurrentWindowsSession: false, IsCurrentlyAttached: true)
        };
        Check.Equal("spotify-session", MediaSourceFilter.SelectSession(spotifyAndApple, switchToPlayingCurrent));

        var bothPlayingChromeCurrent = new MediaSessionCandidate<string>[]
        {
            new("chrome-session", "Chrome", null, MediaSessionPlaybackKind.Playing, IsCurrentWindowsSession: true, IsCurrentlyAttached: false),
            new("spotify-session", "Spotify.exe", null, MediaSessionPlaybackKind.Playing, IsCurrentWindowsSession: false, IsCurrentlyAttached: false),
            new("apple-session", "AppleInc.AppleMusicWin_nzyj5cx40ttqa!App", null, MediaSessionPlaybackKind.Playing, IsCurrentWindowsSession: false, IsCurrentlyAttached: true)
        };
        Check.Equal("apple-session", MediaSourceFilter.SelectSession(spotifyAndApple, bothPlayingChromeCurrent));

        var nonePlayingPreferPaused = new MediaSessionCandidate<string>[]
        {
            new("apple-session", "AppleInc.AppleMusicWin_nzyj5cx40ttqa!App", null, MediaSessionPlaybackKind.Stopped, IsCurrentWindowsSession: false, IsCurrentlyAttached: false),
            new("spotify-session", "Spotify.exe", null, MediaSessionPlaybackKind.Paused, IsCurrentWindowsSession: false, IsCurrentlyAttached: false)
        };
        Check.Equal("spotify-session", MediaSourceFilter.SelectSession(spotifyAndApple, nonePlayingPreferPaused));

        // Locked with no allowed apps fails closed (allows nothing).
        var emptyLocked = new MediaSourceSettings { LockToSelectedApps = true };
        Check.False(MediaSourceFilter.IsAllowed(emptyLocked, "Spotify.exe"));
        Check.Equal(null, MediaSourceFilter.SelectSession(emptyLocked, candidates));

        // Idle descriptions guide the user clearly in every lock state.
        Check.Equal("Start playback in any media app", MediaSourceFilter.CreateIdleDescription(globalSettings));
        Check.Equal("Start playback in Spotify", MediaSourceFilter.CreateIdleDescription(spotifyOnly));
        Check.Equal("Start playback in Spotify or Apple Music", MediaSourceFilter.CreateIdleDescription(spotifyAndApple));
        Check.Equal(
            "Start playback in one of 3 selected apps",
            MediaSourceFilter.CreateIdleDescription(new MediaSourceSettings
            {
                LockToSelectedApps = true,
                AllowedApps = [spotifyRule, appleRule, firefoxRule]
            }));
        Check.Equal("Select an app in Settings to start listening", MediaSourceFilter.CreateIdleDescription(emptyLocked));
    }

    public static void MergesAndRanksDiscoveredApps()
    {
        var savedChrome = MediaSourceFilter.CreateRuleFromExecutablePath(@"C:\Chrome\chrome.exe", "Google Chrome")!;
        var savedClosedSpotify = MediaSourceFilter.CreateRuleFromExecutablePath(@"C:\Spotify\Spotify.exe", "Spotify")!;

        var mediaSessions = new ActiveMediaSessionInfo[]
        {
            new(
                "AppleInc.AppleMusicWin_nzyj5cx40ttqa!App",
                string.Empty,
                "Apple Music",
                MediaSessionPlaybackKind.Playing),
            new(
                "Chrome.UserData.Profile1",
                string.Empty,
                string.Empty,
                MediaSessionPlaybackKind.Paused)
        };

        var audioApps = new ActiveAudioAppInfo[]
        {
            // Apple Music's helper process must merge into the Apple Music media session.
            new(
                new AudioSessionOwner(
                    @"C:\Program Files\WindowsApps\AppleInc.AppleMusicWin_1.0_x64__nzyj5cx40ttqa\AMPLibraryAgent.exe",
                    "AppleInc.AppleMusicWin_nzyj5cx40ttqa"),
                "Apple Music",
                "AppleInc.AppleMusicWin_nzyj5cx40ttqa!App",
                IsActiveAudio: true),
            // Chrome audio merges with Chrome.UserData.Profile1 media session and resolves chrome.exe.
            new(
                new AudioSessionOwner(@"C:\Program Files\Google\Chrome\Application\chrome.exe", string.Empty),
                "Google Chrome",
                string.Empty,
                IsActiveAudio: true),
            // Duplicate VLC audio streams collapse into one active audio entry.
            new(
                new AudioSessionOwner(@"C:\Program Files\VideoLAN\VLC\vlc.exe", string.Empty),
                "VLC media player",
                string.Empty,
                IsActiveAudio: false),
            new(
                new AudioSessionOwner(@"C:\Program Files\VideoLAN\VLC\vlc.exe", string.Empty),
                "VLC media player",
                string.Empty,
                IsActiveAudio: true),
            // Inactive audio-only app ranks after active audio.
            new(
                new AudioSessionOwner(@"C:\Apps\Discord.exe", string.Empty),
                "Discord",
                string.Empty,
                IsActiveAudio: false)
        };

        var discovered = MediaAppDiscoveryService.MergeCandidates(
            mediaSessions,
            audioApps,
            selectedRules: [savedChrome, savedClosedSpotify]);

        Check.Equal(5, discovered.Count);
        Check.Equal("Apple Music", discovered[0].DisplayName);
        Check.Equal("Playing", discovered[0].StatusText);
        Check.Equal(MediaAppMatchKind.PackageFamily, discovered[0].Rule.Kind);
        Check.False(discovered[0].IsSelected);

        Check.Equal("Google Chrome", discovered[1].DisplayName);
        Check.Equal("Paused", discovered[1].StatusText);
        Check.Equal(MediaAppMatchKind.Executable, discovered[1].Rule.Kind);
        Check.Equal("chrome.exe", discovered[1].Rule.Value);
        Check.True(discovered[1].IsSelected);

        Check.Equal("VLC media player", discovered[2].DisplayName);
        Check.Equal("Playing audio", discovered[2].StatusText);
        Check.False(discovered[2].IsSelected);

        Check.Equal("Discord", discovered[3].DisplayName);
        Check.Equal("Audio app", discovered[3].StatusText);
        Check.False(discovered[3].IsSelected);

        Check.Equal("Spotify", discovered[4].DisplayName);
        Check.Equal("Not running", discovered[4].StatusText);
        Check.True(discovered[4].IsSelected);

        // A saved executable rule also matches an unresolved profile media session without Audio sessions.
        var unresolvedProfileOnly = MediaAppDiscoveryService.MergeCandidates(
            [new ActiveMediaSessionInfo("Chrome.UserData.Profile1", string.Empty, "Chrome", MediaSessionPlaybackKind.Playing)],
            [],
            selectedRules: [savedChrome]);
        Check.Equal(1, unresolvedProfileOnly.Count);
        Check.True(unresolvedProfileOnly[0].IsSelected);
        Check.Equal(savedChrome.CanonicalKey, unresolvedProfileOnly[0].Rule.CanonicalKey);
        Check.Equal("Playing", unresolvedProfileOnly[0].StatusText);

        // Package family names split cleanly for targeted single-family WinRT lookups.
        Check.True(MediaAppDiscoveryService.TrySplitPackageFamilyName(
            "AppleInc.AppleMusicWin_nzyj5cx40ttqa",
            out var pkgName,
            out var pubId));
        Check.Equal("AppleInc.AppleMusicWin", pkgName);
        Check.Equal("nzyj5cx40ttqa", pubId);
        Check.True(MediaAppDiscoveryService.TrySplitPackageFamilyName(
            "Vendor.App_Name_1234567890abc",
            out var underscorePkg,
            out var underscorePub));
        Check.Equal("Vendor.App_Name", underscorePkg);
        Check.Equal("1234567890abc", underscorePub);
        Check.False(MediaAppDiscoveryService.TrySplitPackageFamilyName("NoPublisher", out _, out _));
        Check.False(MediaAppDiscoveryService.TrySplitPackageFamilyName("_onlypub", out _, out _));
        Check.False(MediaAppDiscoveryService.TrySplitPackageFamilyName("onlyname_", out _, out _));
    }
}

static class LyricPlaybackDimmingTests
{
    public static void GraysOnlyWhilePaused()
    {
        var playing = Samples.Snapshot();
        Check.False(LyricPlaybackDimming.IsPaused(playing));
        Check.True(LyricPlaybackDimming.IsPaused(playing with { IsPlaying = false }));
        Check.False(LyricPlaybackDimming.IsPaused(MediaSnapshot.Empty));
        Check.False(LyricPlaybackDimming.ShouldDim(isPlaybackPaused: false, isScrollLit: false));
        Check.False(LyricPlaybackDimming.ShouldDim(isPlaybackPaused: false, isScrollLit: true));
        Check.True(LyricPlaybackDimming.ShouldDim(isPlaybackPaused: true, isScrollLit: false));
        Check.False(LyricPlaybackDimming.ShouldDim(isPlaybackPaused: true, isScrollLit: true));
        Check.True(LyricPlaybackDimming.ScrollLitDurationMilliseconds > 0);

        var white = Color.FromRgb(246, 249, 244);
        var gray = Color.FromRgb(150, 158, 158);
        var scrollLitDimmed = LyricPlaybackDimming.ShouldDim(isPlaybackPaused: true, isScrollLit: true);
        Check.Equal((1.0, white), LyricPlaybackDimming.ApplyToSyncedRow(scrollLitDimmed, true, 1.0, white));
        Check.Equal((0.48, gray), LyricPlaybackDimming.ApplyToSyncedRow(scrollLitDimmed, false, 0.48, gray));
        Check.Equal(1.0, LyricPlaybackDimming.ScaleLitOverlay(scrollLitDimmed, 1.0));
        Check.Equal(0.42, LyricPlaybackDimming.ScaleHighlight(scrollLitDimmed, 0.42));
        Check.Equal((1.0, white), LyricPlaybackDimming.ApplyToSyncedRow(false, true, 1.0, white));
        Check.Equal((0.48, gray), LyricPlaybackDimming.ApplyToSyncedRow(false, false, 0.48, gray));

        var (activeOpacity, activeColor) = LyricPlaybackDimming.ApplyToSyncedRow(true, true, 1.0, white);
        Check.Equal(LyricPlaybackDimming.PausedActiveColor, activeColor);
        Check.True(activeOpacity < 1.0);
        var (inactiveOpacity, inactiveColor) = LyricPlaybackDimming.ApplyToSyncedRow(true, false, 0.48, gray);
        Check.Equal(gray, inactiveColor);
        Check.True(inactiveOpacity < 0.48 && inactiveOpacity > 0.2);

        // Rows hidden while following playback stay hidden.
        Check.Equal(0.0, LyricPlaybackDimming.ApplyToSyncedRow(true, false, 0.0, gray).Opacity);

        Check.Equal(1.0, LyricPlaybackDimming.ScaleLitOverlay(false, 1.0));
        Check.True(LyricPlaybackDimming.ScaleLitOverlay(true, 1.0) < 0.5);
        Check.Equal(0.42, LyricPlaybackDimming.ScaleHighlight(false, 0.42));
        Check.True(LyricPlaybackDimming.ScaleHighlight(true, 0.42) < 0.2);

        var plainColor = Color.FromRgb(221, 226, 226);
        Check.Equal((0.72, plainColor), LyricPlaybackDimming.ApplyToPlainLyrics(false, 0.72, plainColor));
        Check.Equal((0.72, plainColor), LyricPlaybackDimming.ApplyToPlainLyrics(scrollLitDimmed, 0.72, plainColor));
        var (plainOpacity, pausedPlainColor) = LyricPlaybackDimming.ApplyToPlainLyrics(true, 0.72, plainColor);
        Check.Equal(LyricPlaybackDimming.PausedPlainColor, pausedPlainColor);
        Check.True(plainOpacity < 0.72);
    }
}

static class LyricOffsetStoreTests
{
    public static void PersistsOffsetsParsesInputsAndAppliesTimelineMath()
    {
        using var temp = TempDir.Create();
        var path = Path.Combine(temp.Path, "lyric-offsets.json");

        var store = new LyricOffsetStore(path);
        Check.Equal(TimeSpan.Zero, store.GetOffset(string.Empty));
        Check.Equal(TimeSpan.Zero, store.GetOffset("song|artist|album"));

        store.SetOffset("song|artist|album", TimeSpan.FromSeconds(1.25));
        store.SetOffset("other|artist|album", TimeSpan.FromSeconds(-0.5));
        Check.Equal(TimeSpan.FromSeconds(1.25), store.GetOffset("song|artist|album"));
        Check.Equal(TimeSpan.FromSeconds(-0.5), store.GetOffset("other|artist|album"));

        var reloaded = new LyricOffsetStore(path);
        Check.Equal(TimeSpan.FromSeconds(1.25), reloaded.GetOffset("song|artist|album"));
        Check.Equal(TimeSpan.FromSeconds(-0.5), reloaded.GetOffset("other|artist|album"));

        reloaded.SetOffset("song|artist|album", TimeSpan.Zero);
        Check.Equal(TimeSpan.Zero, new LyricOffsetStore(path).GetOffset("song|artist|album"));
        Check.Equal(TimeSpan.FromSeconds(-0.5), new LyricOffsetStore(path).GetOffset("other|artist|album"));

        var corruptPath = Path.Combine(temp.Path, "corrupt-offsets.json");
        File.WriteAllText(corruptPath, "{not valid json");
        Check.Equal(TimeSpan.Zero, new LyricOffsetStore(corruptPath).GetOffset("song|artist|album"));

        // Verify MaxEntries eviction drops the oldest entry while retaining newer ones.
        var cappedPath = Path.Combine(temp.Path, "capped-offsets.json");
        var baseTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var seed = Enumerable.Range(0, LyricOffsetStore.MaxEntries)
            .Select(i => new
            {
                Key = $"track-{i}",
                OffsetSeconds = 0.25,
                UpdatedUtc = baseTime.AddSeconds(i)
            })
            .ToList();
        File.WriteAllText(cappedPath, JsonSerializer.Serialize(seed));
        var cappedStore = new LyricOffsetStore(cappedPath);
        cappedStore.SetOffset("track-newest", TimeSpan.FromSeconds(2.0));
        var cappedReloaded = new LyricOffsetStore(cappedPath);
        Check.Equal(TimeSpan.Zero, cappedReloaded.GetOffset("track-0"));
        Check.Equal(TimeSpan.FromSeconds(0.25), cappedReloaded.GetOffset("track-1"));
        Check.Equal(TimeSpan.FromSeconds(2.0), cappedReloaded.GetOffset("track-newest"));

        // Stepping, clamping, parsing, and formatting.
        Check.Equal(TimeSpan.FromSeconds(0.25), LyricOffsetStore.StepOffset(TimeSpan.Zero, 1));
        Check.Equal(TimeSpan.FromSeconds(-0.25), LyricOffsetStore.StepOffset(TimeSpan.Zero, -1));
        Check.Equal(TimeSpan.FromSeconds(LyricOffsetStore.MaxOffsetSeconds), LyricOffsetStore.NormalizeOffset(TimeSpan.FromSeconds(120)));
        Check.Equal(TimeSpan.FromSeconds(LyricOffsetStore.MinOffsetSeconds), LyricOffsetStore.NormalizeOffset(TimeSpan.FromSeconds(-120)));

        Check.True(LyricOffsetStore.TryParseOffsetText(" +1.5s ", out var parsedPos) && parsedPos == TimeSpan.FromSeconds(1.5));
        Check.True(LyricOffsetStore.TryParseOffsetText("-0.75", out var parsedNeg) && parsedNeg == TimeSpan.FromSeconds(-0.75));
        Check.True(LyricOffsetStore.TryParseOffsetText("0,25", out var parsedComma) && parsedComma == TimeSpan.FromSeconds(0.25));
        Check.False(LyricOffsetStore.TryParseOffsetText("abc", out _));
        Check.False(LyricOffsetStore.TryParseOffsetText("NaN", out _));
        Check.Equal("+1.25s", LyricOffsetStore.FormatOffsetText(TimeSpan.FromSeconds(1.25)));
        Check.Equal("-0.50s", LyricOffsetStore.FormatOffsetText(TimeSpan.FromSeconds(-0.5)));
        Check.Equal("0.00s", LyricOffsetStore.FormatOffsetText(TimeSpan.Zero));
        Check.Equal("+0.25", LyricOffsetStore.FormatOffsetText(TimeSpan.FromSeconds(0.25), includeUnitSuffix: false));

        // Timeline math: positive offset delays lyrics (effective lookup time is earlier; seek target is later).
        Check.Equal(TimeSpan.FromSeconds(-2), LyricOffsetStore.ApplyOffsetToPlaybackPosition(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)));
        Check.Equal(TimeSpan.FromSeconds(8), LyricOffsetStore.ApplyOffsetToPlaybackPosition(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(2)));
        Check.Equal(TimeSpan.FromSeconds(12), LyricOffsetStore.GetSeekTarget(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(2)));
    }
}

static class ArtworkTintTests
{
    public static void ColorHelpersAreStable()
    {
        Check.Equal(Colors.Black, ArtworkTint.Blend(Colors.Black, Colors.White, -1));
        Check.Equal(Colors.White, ArtworkTint.Blend(Colors.Black, Colors.White, 2));
        Check.Equal(Color.FromRgb(128, 128, 128), ArtworkTint.Blend(Colors.Black, Colors.White, 0.5));
        Check.Equal(Color.FromArgb(64, 10, 20, 30), ArtworkTint.WithAlpha(Color.FromRgb(10, 20, 30), 64));
        Check.Null(ArtworkTint.ExtractDominantTint(null));

        var bitmap = new WriteableBitmap(2, 2, 96, 96, PixelFormats.Bgra32, null);
        bitmap.WritePixels(new System.Windows.Int32Rect(0, 0, 2, 2), new byte[]
        {
            30, 90, 210, 255,
            30, 90, 210, 255,
            255, 255, 255, 255,
            0, 0, 0, 0
        }, 8, 0);
        var tint = ArtworkTint.ExtractDominantTint(bitmap);
        Check.NotNull(tint);
        Check.True(tint!.Value.R > tint.Value.G);
        Check.True(tint.Value.G > tint.Value.B);

        var defaultTint = Color.FromRgb(74, 82, 88);
        Check.Equal(
            Color.FromRgb(0x12, 0x34, 0x56),
            MainWindow.ResolvePlayerTint("#123456", Colors.Red, defaultTint));
        Check.Equal(
            Colors.Red,
            MainWindow.ResolvePlayerTint(string.Empty, Colors.Red, defaultTint));
        Check.Equal(
            defaultTint,
            MainWindow.ResolvePlayerTint("not-a-color", null, defaultTint));
        Check.False(MainWindow.ShouldShowPlayerArtworkBackdrops("#123456"));
        Check.True(MainWindow.ShouldShowPlayerArtworkBackdrops(string.Empty));
        Check.True(MainWindow.ShouldShowPlayerArtworkBackdrops("not-a-color"));
    }
}

static class GlassTransparencyTests
{
    public static void ThemeEditorSelections()
    {
        var editor = new ThemeEditor();
        var previews = new List<Color?>();
        editor.ThemeChanged += previews.Add;
        editor.LoadSettings(new AppearanceSettings { GlassTransparency = 73, EnableTransparency = false });
        editor.Mixer.IsExpanded = true;
        editor.Measure(new System.Windows.Size(420, double.PositiveInfinity));
        editor.Arrange(new System.Windows.Rect(editor.DesiredSize));
        Check.Equal(0, previews.Count);
        Check.Equal(string.Empty, editor.PlayerThemeColor);
        Check.False(editor.Transparency.IsEnabled);
        Check.Equal(73, editor.GlassTransparency);
        var glass = -1;
        editor.GlassChanged += value => glass = value;
        editor.EnableTransparency.IsChecked = true;
        editor.EnableTransparency.RaiseEvent(new System.Windows.RoutedEventArgs(Wpf.Button.ClickEvent));
        Check.True(editor.Transparency.IsEnabled);
        Check.Equal(73, glass);
        editor.EnableTransparency.IsChecked = false;
        editor.EnableTransparency.RaiseEvent(new System.Windows.RoutedEventArgs(Wpf.Button.ClickEvent));
        Check.Equal(0, glass);
        Check.Equal(73, editor.GlassTransparency);

        var tiles = editor.Palette.Children.OfType<Wpf.RadioButton>().ToArray();
        Check.Equal(10, tiles.Length);
        foreach (var tile in tiles[1..^1])
        {
            tile.IsChecked = true;
            var hex = editor.PlayerThemeColor;
            Check.Equal((string)tile.Tag, hex);
            Check.Equal(previews[^1], (Color?)((SolidColorBrush)editor.ColorSample.Background).Color);
            editor.LoadSettings(new AppearanceSettings { PlayerThemeColor = hex });
            Check.True(tile.IsChecked == true);
        }

        editor.Hue.Value = 0;
        editor.Saturation.Value = 100;
        editor.Brightness.Value = 100;
        Check.Equal("#FF0000", editor.PlayerThemeColor);
        Check.True(editor.Custom.IsChecked == true);
        editor.Hue.Value = 120;
        Check.Equal("#00FF00", editor.PlayerThemeColor);
        editor.Saturation.Value = 0;
        Check.Equal("#FFFFFF", editor.PlayerThemeColor);
        editor.Brightness.Value = 0;
        Check.Equal("#000000", editor.PlayerThemeColor);
        editor.Hue.Value = 240;
        editor.Saturation.Value = 100;
        editor.Brightness.Value = 100;
        Check.Equal("#0000FF", editor.PlayerThemeColor);
        Check.Equal(Colors.Blue, ((SolidColorBrush)editor.ColorSample.Background).Color);
        editor.Automatic.IsChecked = true;
        Check.True(previews[^1] == null);
        Check.Equal(string.Empty, editor.PlayerThemeColor);
        editor.LoadSettings(new AppearanceSettings { PlayerThemeColor = "#987ABC" });
        Check.True(editor.Custom.IsChecked == true);
        Check.Equal("#987ABC", editor.PlayerThemeColor);
    }

    public static void ScalesLayersAndUpdatesPanelBrushes()
    {
        // Default (50%) preserves every existing alpha and opacity exactly.
        Check.Equal((byte)0x90, GlassTransparency.ScaleBackingAlpha(0x90, 50));
        Check.Equal((byte)0x82, GlassTransparency.ScaleBackingAlpha(0x82, 50));
        Check.Equal((byte)0xA8, GlassTransparency.ScalePillBackingAlpha(0xA8, 50));
        Check.Equal((byte)0x30, GlassTransparency.ScaleOverlayScrimAlpha(0x30, 50));
        Check.Equal((byte)0xC6, GlassTransparency.ScaleOverlayScrimAlpha(0xC6, 50));
        Check.Equal((byte)0x58, GlassTransparency.ScaleContentWellAlpha(0x58, 50));
        Check.Equal((byte)0x76, GlassTransparency.ScaleGlowAlpha(0x76, 50));
        Check.Equal((byte)0xA5, GlassTransparency.ScaleBorderAlpha(0xA5, 50));
        Check.True(Math.Abs(GlassTransparency.ScaleBackdropOpacity(0.24, 50) - 0.24) < 0.0001);
        Check.True(Math.Abs(GlassTransparency.ScaleGlowOpacity(0.20, 50) - 0.20) < 0.0001);
        Check.True(Math.Abs(GlassTransparency.ScaleGlossOpacity(0.55, 50) - 0.55) < 0.0001);

        // 0% (solid) reaches opaque backing while keeping internal contrast layers intact.
        Check.Equal((byte)0xFF, GlassTransparency.ScaleBackingAlpha(0x90, 0));
        Check.Equal((byte)0xFF, GlassTransparency.ScaleBackingAlpha(0x76, 0));
        Check.Equal((byte)0xFF, GlassTransparency.ScalePillBackingAlpha(0x7A, 0));
        Check.Equal((byte)0x30, GlassTransparency.ScaleOverlayScrimAlpha(0x30, 0));
        Check.Equal((byte)0x58, GlassTransparency.ScaleContentWellAlpha(0x58, 0));
        Check.Equal((byte)0x76, GlassTransparency.ScaleGlowAlpha(0x76, 0));
        Check.True(GlassTransparency.ScaleBorderAlpha(0xA5, 0) > 0xA5);
        Check.True(Math.Abs(GlassTransparency.ScaleBackdropOpacity(0.24, 0) - 0.24) < 0.0001);
        Check.True(Math.Abs(GlassTransparency.ScaleGlossOpacity(0.55, 0) - 0.55) < 0.0001);

        // 100% (most transparent) clears backing and overlays while keeping non-zero hit-test floors.
        var clearBacking = GlassTransparency.ScaleBackingAlpha(0x90, 100);
        var clearPill = GlassTransparency.ScalePillBackingAlpha(0xA8, 100);
        var clearScrim = GlassTransparency.ScaleOverlayScrimAlpha(0x30, 100);
        var clearWell = GlassTransparency.ScaleContentWellAlpha(0x58, 100);
        var clearBorder = GlassTransparency.ScaleBorderAlpha(0xA5, 100);
        Check.True(clearBacking >= 8 && clearBacking < 0x20);
        Check.True(clearPill >= 12 && clearPill < 0x24);
        Check.True(clearScrim >= 3 && clearScrim < 0x10);
        Check.True(clearWell >= 10 && clearWell < 0x24);
        Check.True(clearBorder >= 0x50 && clearBorder < 0xA5);
        Check.True(GlassTransparency.ScaleBackdropOpacity(0.24, 100) < 0.05);
        Check.True(GlassTransparency.ScaleGlowOpacity(0.20, 100) < 0.06);
        Check.True(GlassTransparency.ScaleGlossOpacity(0.55, 100) < 0.20);

        // Out-of-range inputs clamp to [0, 100].
        Check.Equal(GlassTransparency.ScaleBackingAlpha(0x90, 0), GlassTransparency.ScaleBackingAlpha(0x90, -25));
        Check.Equal(GlassTransparency.ScaleBackingAlpha(0x90, 100), GlassTransparency.ScaleBackingAlpha(0x90, 250));

        // Backing alpha decreases monotonically from 0% (solid) to 100% (most transparent).
        var previous = GlassTransparency.ScaleBackingAlpha(0x90, 0);
        for (var level = 1; level <= 100; level++)
        {
            var current = GlassTransparency.ScaleBackingAlpha(0x90, level);
            Check.True(current <= previous);
            previous = current;
        }

        // MusicInfoPanel updates DynamicResource tab/content-well brushes without frozen-brush errors.
        _ = System.Windows.Application.Current;
        using var panel = new MusicInfoPanel();
        panel.SetGlassTransparency(0, immediate: true);
        var solidWell = (SolidColorBrush)panel.Resources["InfoContentWellBrush"];
        Check.Equal((byte)0x58, solidWell.Color.A);

        panel.SetGlassTransparency(50, immediate: true);
        var defaultWell = (SolidColorBrush)panel.Resources["InfoContentWellBrush"];
        Check.Equal((byte)0x58, defaultWell.Color.A);

        panel.SetGlassTransparency(100, immediate: true);
        var clearPanelWell = (SolidColorBrush)panel.Resources["InfoContentWellBrush"];
        Check.True(clearPanelWell.Color.A < 0x24 && clearPanelWell.Color.A >= 10);
    }
}

static class CdArtworkComposerTests
{
    public static void ComposesMaskedLayerStack()
    {
        var transparent = Pixel(0, 0, 0, 0);
        var composed = CdArtworkComposer.Compose(
            Pixel(100, 150, 200, 255),
            Pixel(255, 255, 255, 255),
            Pixel(128, 255, 64, 255),
            Pixel(0, 128, 255, 255),
            transparent);

        Check.True(composed.IsFrozen);
        Check.Equal(1, composed.PixelWidth);
        Check.Equal(1, composed.PixelHeight);
        Check.Sequence(new byte[] { 50, 203, 255, 255 }, ReadPixel(composed));

        var halfMasked = CdArtworkComposer.Compose(
            Pixel(30, 60, 90, 200),
            Pixel(128, 128, 128, 255),
            transparent,
            transparent,
            transparent);
        Check.Sequence(new byte[] { 30, 60, 90, 100 }, ReadPixel(halfMasked));

        var fullyMasked = CdArtworkComposer.Compose(
            Pixel(30, 60, 90, 255),
            Pixel(0, 0, 0, 255),
            transparent,
            transparent,
            transparent);
        Check.Equal((byte)0, ReadPixel(fullyMasked)[3]);

        var partialAlpha = CdArtworkComposer.Compose(
            Pixel(0, 0, 255, 128),
            Pixel(255, 255, 255, 255),
            transparent,
            transparent,
            Pixel(255, 0, 0, 128));
        Check.Sequence(new byte[] { 170, 0, 85, 192 }, ReadPixel(partialAlpha));

        var centerCrop = CdArtworkComposer.Compose(
            Bitmap(2, 1,
            [
                0, 0, 0, 255,
                255, 255, 255, 255
            ]),
            Pixel(255, 255, 255, 255),
            transparent,
            transparent,
            transparent);
        Check.Sequence(new byte[] { 128, 128, 128, 255 }, ReadPixel(centerCrop));
    }

    private static BitmapSource Pixel(byte blue, byte green, byte red, byte alpha)
    {
        return Bitmap(1, 1, [blue, green, red, alpha]);
    }

    private static BitmapSource Bitmap(int width, int height, byte[] pixels)
    {
        var bitmap = BitmapSource.Create(
            width,
            height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            pixels,
            width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static byte[] ReadPixel(BitmapSource bitmap)
    {
        var pixel = new byte[4];
        bitmap.CopyPixels(pixel, 4, 0);
        return pixel;
    }
}

static class ImageArtworkLoaderTests
{
    public static void ValidatesDecodedImageContent()
    {
        using var temp = TempDir.Create();
        var loader = new ImageArtworkLoader();
        var png = Png(
            width: 2,
            height: 1,
            pixels:
            [
                20, 40, 220, 255,
                180, 80, 10, 255
            ]);
        var validPath = Path.Combine(temp.Path, "cover.not-an-image-extension");
        File.WriteAllBytes(validPath, png);

        var artwork = loader.LoadFileAsync(validPath).GetAwaiter().GetResult();

        Check.Sequence(png, artwork.Data);
        Check.True(artwork.Preview.IsFrozen);
        Check.Equal(2, artwork.Preview.PixelWidth);
        Check.Equal(1, artwork.Preview.PixelHeight);

        var fakeImagePath = Path.Combine(temp.Path, "fake.png");
        File.WriteAllText(fakeImagePath, "this is not an image");
        Check.Throws<InvalidDataException>(() =>
            loader.LoadFileAsync(fakeImagePath).GetAwaiter().GetResult());
        Check.Throws<InvalidDataException>(() =>
            loader.LoadAsync([]).GetAwaiter().GetResult());
    }
}

static class MusicBrainzServiceTests
{
    private const string MatchedRecordingJson = """
        {
          "recordings": [{
            "id": "recording-recovered",
            "score": 100,
            "title": "Recovered title",
            "artist-credit": [{
              "name": "Recovered artist",
              "artist": { "id": "artist-recovered", "name": "Recovered artist" }
            }],
            "releases": []
          }]
        }
        """;

    public static void MapsTrackInformation()
    {
        var handler = new FakeHttpMessageHandler(request =>
        {
            Check.Equal(HttpMethod.Get, request.Method);
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            Check.Equal("musicbrainz.org", uri.Host);
            Check.Contains("Mystral/", request.Headers.UserAgent.ToString());
            var query = Uri.UnescapeDataString(uri.Query);
            if (query.Contains("Uncertain title", StringComparison.Ordinal))
            {
                return JsonText("""
                    {
                      "recordings": [{
                        "id": "recording-low",
                        "score": 69,
                        "title": "Uncertain title",
                        "artist-credit": [{ "name": "Artist" }]
                      }]
                    }
                    """);
            }

            Check.Contains("recording:\"Requested title\"", query);
            Check.Contains("(creditname:\"Lead credit\" OR artistname:\"Lead credit\")", query);
            Check.Contains("release:\"Selected album\"", query);
            return JsonText("""
                {
                  "recordings": [
                    {
                      "id": "recording-other",
                      "score": 100,
                      "title": "Another song",
                      "artist-credit": [{ "artist": { "id": "artist-other", "name": "Other" } }]
                    },
                    {
                      "id": "recording-good",
                      "score": "92",
                      "title": "Requested title",
                      "length": 211234,
                      "first-release-date": "1998-04-01",
                      "disambiguation": "studio master",
                      "isrcs": [
                        { "id": " USAAA0100001 " },
                        "USAAA0100002",
                        { "id": "usaaa0100001" }
                      ],
                      "artist-credit": [
                        {
                          "name": "Lead credit",
                          "joinphrase": " feat. ",
                          "artist": { "id": "artist-lead", "name": "Lead legal" }
                        },
                        {
                          "artist": { "id": "artist-guest", "name": "Guest" }
                        }
                      ],
                      "genres": [{ "count": 4, "name": "art pop" }],
                      "tags": [
                        { "count": 9, "name": "alternative rock" },
                        { "count": 1, "name": "Art Pop" }
                      ],
                      "releases": [
                        {
                          "id": "release-other",
                          "title": "Other album",
                          "media": []
                        },
                        {
                          "id": "release-selected",
                          "title": "Selected album",
                          "status": "Official",
                          "release-group": { "id": "group-selected", "primary-type": "Album" },
                          "media": [{
                            "format": "CD",
                            "track-count": "13",
                            "track": [
                              { "number": "01", "recording": { "id": "some-other-recording" } },
                              { "number": "07", "recording": { "id": "recording-good" } }
                            ]
                          }]
                        }
                      ]
                    }
                  ]
                }
                """);
        });

        using var client = new HttpClient(handler);
        using var service = new MusicBrainzService(client);
        var result = service.FetchTrackInfoAsync(
                "Requested title",
                "Lead credit feat. Guest",
                "Selected album",
                TimeSpan.FromMilliseconds(211234))
            .GetAwaiter()
            .GetResult();

        Check.NotNull(result);
        Check.Equal("recording-good", result!.RecordingId);
        Check.Equal("Requested title", result.Title);
        Check.Equal("Lead credit feat. Guest", result.Artist);
        Check.Equal(2, result.ArtistCredits.Count);
        Check.Equal("artist-lead", result.ArtistCredits[0].ArtistId);
        Check.Equal("Lead credit", result.ArtistCredits[0].Name);
        Check.Equal(" feat. ", result.ArtistCredits[0].JoinPhrase);
        Check.Equal("artist-guest", result.ArtistCredits[1].ArtistId);
        Check.Equal(TimeSpan.FromMilliseconds(211234), result.Duration);
        Check.Equal("1998-04-01", result.FirstReleaseDate);
        Check.Sequence(new[] { "USAAA0100001", "USAAA0100002" }, result.Isrcs);
        Check.Sequence(new[] { "alternative rock", "art pop" }, result.Genres);
        Check.Equal("studio master", result.Disambiguation);
        Check.Equal("release-selected", result.ReleaseId);
        Check.Equal("group-selected", result.ReleaseGroupId);
        Check.Equal("Selected album", result.Album);
        Check.Equal("07", result.TrackNumber);
        Check.Equal("13", result.TrackTotal);

        var uncertain = service.FetchTrackInfoAsync(
                "Uncertain title", "Artist", string.Empty, TimeSpan.Zero)
            .GetAwaiter()
            .GetResult();
        Check.Null(uncertain);

        var empty = service.FetchTrackInfoAsync(
                string.Empty, "Artist", "Album", TimeSpan.Zero)
            .GetAwaiter()
            .GetResult();
        Check.Null(empty);
        Check.Equal(3, handler.Count);
    }

    public static void RecoversCommonMetadataVariants()
    {
        var featuredQueryCount = 0;
        var handler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            var query = Uri.UnescapeDataString(uri.Query);
            Check.Contains("limit=15", uri.Query);

            if (query.Contains("RUNITUP", StringComparison.Ordinal))
            {
                featuredQueryCount++;
                Check.Contains("(creditname:\"Tyler, The Creator\" OR artistname:\"Tyler, The Creator\")", query);
                if (query.Contains("(feat. Teezo Touchdown)", StringComparison.Ordinal))
                {
                    Check.Contains("release:\"CALL ME IF YOU GET LOST (Explicit)\"", query);
                    return JsonText("""
                        {
                          "recordings": [{
                            "id": "unrelated-strict-candidate",
                            "score": 100,
                            "title": "Run It Back",
                            "length": 100000,
                            "artist-credit": [{ "name": "Someone Else" }],
                            "releases": [{ "title": "Different Album" }]
                          }]
                        }
                        """);
                }

                Check.Contains("recording:\"RUNITUP\"", query);
                Check.False(query.Contains("release:", StringComparison.Ordinal));
                return JsonText("""
                    {
                      "recordings": [{
                        "id": "recording-runitup",
                        "score": 100,
                        "title": "RUNITUP",
                        "length": 229573,
                        "artist-credit": [
                          {
                            "name": "Tyler, The Creator",
                            "joinphrase": " feat. ",
                            "artist": { "id": "artist-tyler", "name": "Tyler, The Creator" }
                          },
                          {
                            "name": "Teezo Touchdown",
                            "artist": { "id": "artist-teezo", "name": "Teezo Touchdown" }
                          }
                        ],
                        "releases": [{
                          "id": "release-cmiygl",
                          "title": "CALL ME IF YOU GET LOST",
                          "release-group": { "id": "group-cmiygl", "primary-type": "Album" },
                          "media": []
                        }]
                      }]
                    }
                    """);
            }

            Check.Contains("recording:\"TITI ME PREGUNTO\"", query);
            Check.Contains("(creditname:\"Bad Bunny\" OR artistname:\"Bad Bunny\")", query);
            return JsonText("""
                {
                  "recordings": [{
                    "id": "recording-titi",
                    "score": 96,
                    "title": "Tití Me Preguntó",
                    "length": 243717,
                    "artist-credit": [{
                      "name": "Bad Bunny",
                      "artist": { "id": "artist-bad-bunny", "name": "Bad Bunny" }
                    }],
                    "releases": [{
                      "id": "release-verano",
                      "title": "Un Verano Sin Ti",
                      "media": []
                    }]
                  }]
                }
                """);
        });

        using var client = new HttpClient(handler);
        using var service = new MusicBrainzService(client);
        var featured = service.FetchTrackInfoAsync(
                "RUNITUP (feat. Teezo Touchdown)",
                "Tyler, The Creator",
                "CALL ME IF YOU GET LOST (Explicit)",
                TimeSpan.FromMilliseconds(229573))
            .GetAwaiter()
            .GetResult();

        Check.NotNull(featured);
        Check.Equal("recording-runitup", featured!.RecordingId);
        Check.Equal("Tyler, The Creator feat. Teezo Touchdown", featured.Artist);
        Check.Equal("release-cmiygl", featured.ReleaseId);
        Check.Equal(2, featuredQueryCount);

        var punctuation = service.FetchTrackInfoAsync(
                "TITI ME PREGUNTO",
                "Bad Bunny",
                "Un Verano Sin Ti",
                TimeSpan.FromMilliseconds(243717))
            .GetAwaiter()
            .GetResult();

        Check.NotNull(punctuation);
        Check.Equal("recording-titi", punctuation!.RecordingId);
        Check.Equal("Tití Me Preguntó", punctuation.Title);
        Check.Equal(3, handler.Count);
    }

    public static void FindsHistoricalCreditAfterArtistRename()
    {
        var handler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            var query = Uri.UnescapeDataString(uri.Query);
            Check.Contains("limit=15", uri.Query);
            Check.Contains("recording:\"Good Life\"", query);
            Check.Contains("(creditname:\"Kanye West\" OR artistname:\"Kanye West\")", query);
            Check.False(query.Contains("release:", StringComparison.Ordinal));
            return JsonText("""
                {
                  "recordings": [
                    {
                      "id": "recording-live-without-duration",
                      "score": 100,
                      "title": "Good Life",
                      "disambiguation": "live",
                      "artist-credit": [{
                        "name": "Kanye West",
                        "artist": { "id": "artist-ye", "name": "Ye" }
                      }],
                      "releases": [{ "id": "release-live", "title": "Live" }]
                    },
                    {
                      "id": "recording-good-life-studio",
                      "score": 85,
                      "title": "Good Life",
                      "length": 207026,
                      "disambiguation": "explicit",
                      "artist-credit": [
                        {
                          "name": "Kanye West",
                          "joinphrase": " feat. ",
                          "artist": { "id": "artist-ye", "name": "Ye" }
                        },
                        {
                          "name": "T-Pain",
                          "artist": { "id": "artist-t-pain", "name": "T-Pain" }
                        }
                      ],
                      "releases": [{
                        "id": "release-graduation",
                        "title": "Graduation",
                        "release-group": { "id": "group-graduation", "primary-type": "Album" },
                        "media": []
                      }]
                    }
                  ]
                }
                """);
        });

        using var client = new HttpClient(handler);
        using var service = new MusicBrainzService(client);
        var result = service.FetchTrackInfoAsync(
                "Good Life",
                "Kanye West",
                string.Empty,
                TimeSpan.FromMilliseconds(207026))
            .GetAwaiter()
            .GetResult();

        Check.NotNull(result);
        Check.Equal("recording-good-life-studio", result!.RecordingId);
        Check.Equal("Kanye West feat. T-Pain", result.Artist);
        Check.Equal("artist-ye", result.ArtistCredits[0].ArtistId);
        Check.Equal("Kanye West", result.ArtistCredits[0].Name);
        Check.Equal("release-graduation", result.ReleaseId);
        Check.Equal(1, handler.Count);
    }

    public static void RetriesTransientApiFailures()
    {
        var responseAttempt = 0;
        var transientHandler = new FakeHttpMessageHandler(_ =>
        {
            responseAttempt++;
            if (responseAttempt == 1)
            {
                var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
                return response;
            }

            return responseAttempt == 2
                ? new HttpResponseMessage(HttpStatusCode.BadGateway)
                : JsonText(MatchedRecordingJson);
        });
        using (var client = new HttpClient(transientHandler))
        using (var service = new MusicBrainzService(client))
        {
            var result = service.FetchTrackInfoAsync(
                    "Recovered title",
                    "Recovered artist",
                    string.Empty,
                    TimeSpan.Zero)
                .GetAwaiter()
                .GetResult();

            Check.NotNull(result);
            Check.Equal("recording-recovered", result!.RecordingId);
            Check.Equal(3, transientHandler.Count);
        }

        var transportAttempt = 0;
        var transportHandler = new FakeHttpMessageHandler(_ =>
        {
            transportAttempt++;
            return transportAttempt == 1
                ? throw new HttpRequestException("The connection was reset.")
                : JsonText(MatchedRecordingJson);
        });
        using (var client = new HttpClient(transportHandler))
        using (var service = new MusicBrainzService(client))
        {
            var result = service.FetchTrackInfoAsync(
                    "Recovered title",
                    "Recovered artist",
                    string.Empty,
                    TimeSpan.Zero)
                .GetAwaiter()
                .GetResult();

            Check.NotNull(result);
            Check.Equal(2, transportHandler.Count);
        }

        var exhaustedHandler = new FakeHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
            return response;
        });
        using (var client = new HttpClient(exhaustedHandler))
        using (var service = new MusicBrainzService(client))
        {
            Check.Throws<HttpRequestException>(() =>
                service.FetchTrackInfoAsync(
                        "Unavailable title",
                        "Artist",
                        string.Empty,
                        TimeSpan.Zero)
                    .GetAwaiter()
                    .GetResult());
            Check.Equal(3, exhaustedHandler.Count);
        }

        var permanentHandler = new FakeHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.BadRequest));
        using var permanentClient = new HttpClient(permanentHandler);
        using var permanentService = new MusicBrainzService(permanentClient);
        Check.Throws<HttpRequestException>(() =>
            permanentService.FetchTrackInfoAsync(
                    "Rejected title",
                    "Artist",
                    string.Empty,
                    TimeSpan.Zero)
                .GetAwaiter()
                .GetResult());
        Check.Equal(1, permanentHandler.Count);

        var oversizedHandler = new FakeHttpMessageHandler(_ =>
        {
            var response = JsonText(MatchedRecordingJson);
            response.Content.Headers.ContentLength = 9L * 1024 * 1024;
            return response;
        });
        using var oversizedClient = new HttpClient(oversizedHandler);
        using var oversizedService = new MusicBrainzService(oversizedClient);
        Check.Throws<InvalidDataException>(() =>
            oversizedService.FetchTrackInfoAsync(
                    "Oversized title",
                    "Artist",
                    string.Empty,
                    TimeSpan.Zero)
                .GetAwaiter()
                .GetResult());
        Check.Equal(1, oversizedHandler.Count);
    }

    public static void ClassifiesLookupFailures()
    {
        foreach (var status in new[]
                 {
                     HttpStatusCode.RequestTimeout,
                     HttpStatusCode.TooManyRequests,
                     HttpStatusCode.InternalServerError,
                     HttpStatusCode.BadGateway,
                     HttpStatusCode.ServiceUnavailable,
                     HttpStatusCode.GatewayTimeout
                 })
        {
            Check.True(MusicBrainzService.IsTransientMusicBrainzStatus(status));
            var failure = MusicInfoPanel.ClassifyLookupFailure(
                new HttpRequestException("Transient failure.", null, status));
            Check.Equal("These details aren't available right now. Try again.", failure.Message);
            Check.True(failure.CanRetry);
            Check.True(failure.IsTransient);
            var expectedIcon = status is HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway
                ? LoadingStatusIcon.Error
                : LoadingStatusIcon.Warning;
            Check.Equal(expectedIcon, failure.StatusIcon);
        }

        foreach (var status in new[]
                 {
                     HttpStatusCode.BadRequest,
                     HttpStatusCode.Unauthorized,
                     HttpStatusCode.Forbidden,
                     HttpStatusCode.NotFound
                 })
        {
            Check.False(MusicBrainzService.IsTransientMusicBrainzStatus(status));
        }

        var missing = MusicInfoPanel.ClassifyLookupFailure(
            new HttpRequestException("Missing.", null, HttpStatusCode.NotFound));
        Check.Equal("These details are no longer available.", missing.Message);
        Check.False(missing.CanRetry);
        Check.False(missing.IsTransient);
        Check.Equal(LoadingStatusIcon.Warning, missing.StatusIcon);

        var missingSearch = MusicInfoPanel.ClassifyLookupFailure(
            new HttpRequestException("Missing search route.", null, HttpStatusCode.NotFound),
            isEntityLookup: false);
        Check.Equal("These details aren't available right now. Try again.", missingSearch.Message);
        Check.True(missingSearch.CanRetry);
        Check.True(missingSearch.IsTransient);
        Check.Equal(LoadingStatusIcon.Warning, missingSearch.StatusIcon);

        var blocked = MusicInfoPanel.ClassifyLookupFailure(
            new HttpRequestException("Blocked.", null, HttpStatusCode.Forbidden));
        Check.Equal("These details aren't available right now. Try again.", blocked.Message);
        Check.True(blocked.CanRetry);
        Check.True(blocked.IsTransient);
        Check.Equal(LoadingStatusIcon.Error, blocked.StatusIcon);

        var connection = MusicInfoPanel.ClassifyLookupFailure(
            new HttpRequestException("Connection reset."));
        Check.Equal("These details aren't available right now. Try again.", connection.Message);
        Check.True(connection.CanRetry);
        Check.True(connection.IsTransient);
        Check.Equal(LoadingStatusIcon.Warning, connection.StatusIcon);

        var timeout = MusicInfoPanel.ClassifyLookupFailure(new TaskCanceledException());
        Check.Equal("These details took too long to load. Try again.", timeout.Message);
        Check.True(timeout.CanRetry);
        Check.True(timeout.IsTransient);
        Check.Equal(LoadingStatusIcon.Warning, timeout.StatusIcon);

        var interrupted = MusicInfoPanel.ClassifyLookupFailure(new IOException("The response ended early."));
        Check.Equal("These details aren't available right now. Try again.", interrupted.Message);
        Check.True(interrupted.CanRetry);
        Check.True(interrupted.IsTransient);
        Check.Equal(LoadingStatusIcon.Warning, interrupted.StatusIcon);

        var invalid = MusicInfoPanel.ClassifyLookupFailure(new InvalidDataException());
        Check.Equal("These details couldn't be read. Try again.", invalid.Message);
        Check.True(invalid.CanRetry);
        Check.True(invalid.IsTransient);
        Check.Equal(LoadingStatusIcon.Error, invalid.StatusIcon);

        var rejected = MusicInfoPanel.ClassifyLookupFailure(
            new HttpRequestException("Rejected.", null, HttpStatusCode.BadRequest));
        Check.Equal("These details couldn't be loaded.", rejected.Message);
        Check.False(rejected.CanRetry);
        Check.False(rejected.IsTransient);
        Check.Equal(LoadingStatusIcon.Error, rejected.StatusIcon);

        var retryAt = DateTimeOffset.UtcNow.AddSeconds(10);
        var cachedTransient = new CachedMusicInfoLookupFailure(connection, retryAt);
        Check.False(MusicInfoPanel.IsLookupRetryDue(cachedTransient, retryAt.AddTicks(-1)));
        Check.True(MusicInfoPanel.IsLookupRetryDue(cachedTransient, retryAt));
        var cachedPermanent = new CachedMusicInfoLookupFailure(rejected, DateTimeOffset.MinValue);
        Check.False(MusicInfoPanel.IsLookupRetryDue(cachedPermanent, retryAt));
    }

    public static void ChoosesConfidentRecordingCandidate()
    {
        var handler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            var query = Uri.UnescapeDataString(uri.Query);
            if (query.Contains("Common title", StringComparison.Ordinal))
            {
                return JsonText("""
                    {
                      "recordings": [
                        {
                          "id": "wrong-high-score",
                          "score": 100,
                          "title": "Common title",
                          "artist-credit": [{ "name": "Wrong artist" }]
                        },
                        {
                          "id": "right-lower-score",
                          "score": 75,
                          "title": "Common title",
                          "artist-credit": [{ "artist": { "id": "right-artist", "name": "Right artist" } }]
                        }
                      ]
                    }
                    """);
            }

            if (query.Contains("Wrong-only title", StringComparison.Ordinal))
            {
                return JsonText("""
                    {
                      "recordings": [{
                        "id": "wrong-only",
                        "score": 100,
                        "title": "Wrong-only title",
                        "artist-credit": [{ "name": "Someone else" }]
                      }]
                    }
                    """);
            }

            if (query.Contains("Exact collision", StringComparison.Ordinal))
            {
                return JsonText("""
                    {
                      "recordings": [{
                        "id": "wrong-exact-duration",
                        "score": 100,
                        "title": "Exact collision",
                        "length": 180000,
                        "artist-credit": [{ "name": "Wrong artist" }],
                        "releases": [{ "title": "Wrong album" }]
                      }]
                    }
                    """);
            }

            if (query.Contains("Fuzzy collision", StringComparison.Ordinal))
            {
                return JsonText("""
                    {
                      "recordings": [{
                        "id": "wrong-fuzzy-duration",
                        "score": 100,
                        "title": "Fuzzy collisian",
                        "length": 60000,
                        "artist-credit": [{ "name": "Right artist" }],
                        "releases": [{ "title": "Target album" }]
                      }]
                    }
                    """);
            }

            throw new InvalidOperationException("Unexpected request: " + uri);
        });

        using var client = new HttpClient(handler);
        using var service = new MusicBrainzService(client);
        var selected = service.FetchTrackInfoAsync(
                "Common title", "Right artist", string.Empty, TimeSpan.Zero)
            .GetAwaiter()
            .GetResult();
        Check.NotNull(selected);
        Check.Equal("right-lower-score", selected!.RecordingId);

        var rejected = service.FetchTrackInfoAsync(
                "Wrong-only title", "Expected artist", string.Empty, TimeSpan.Zero)
            .GetAwaiter()
            .GetResult();
        Check.Null(rejected);

        var exactDurationCollision = service.FetchTrackInfoAsync(
                "Exact collision", "Expected artist", "Expected album", TimeSpan.FromMinutes(3))
            .GetAwaiter()
            .GetResult();
        Check.Null(exactDurationCollision);

        var fuzzyDurationCollision = service.FetchTrackInfoAsync(
                "Fuzzy collision", "Right artist", "Target album", TimeSpan.FromMinutes(3))
            .GetAwaiter()
            .GetResult();
        Check.Null(fuzzyDurationCollision);
        Check.Equal(9, handler.Count);
    }

    public static void MapsArtistInformation()
    {
        var handler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            Check.Equal("/ws/2/artist/artist-123", uri.AbsolutePath);
            Check.Contains("aliases+annotation+genres+tags", uri.Query);
            Check.Contains("url-rels", uri.Query);
            return JsonText("""
                {
                  "id": "artist-123",
                  "name": "The Artist",
                  "sort-name": "Artist, The",
                  "type": "Person",
                  "gender": "Female",
                  "country": "GB",
                  "area": { "name": "United Kingdom" },
                  "begin-area": { "name": "London" },
                  "end-area": { "name": "Paris" },
                  "life-span": { "begin": "1980-04-03", "end": "2020", "ended": true },
                  "disambiguation": "English songwriter",
                  "annotation": " Long-form artist note. ",
                  "relations": [
                    {
                      "type": "wikidata",
                      "ended": false,
                      "url": { "resource": "https://www.wikidata.org.example/wiki/Q999" }
                    },
                    {
                      "type": "wikidata",
                      "ended": false,
                      "url": { "resource": "https://www.wikidata.org/wiki/Q12345" }
                    },
                    {
                      "type": "image",
                      "ended": true,
                      "url": { "resource": "https://commons.wikimedia.org/wiki/File:Old_photo.jpg" }
                    },
                    {
                      "type": "image",
                      "ended": false,
                      "url": { "resource": "http://commons.wikimedia.org/wiki/File:Insecure_photo.jpg" }
                    },
                    {
                      "type": "image",
                      "ended": false,
                      "url": { "resource": "https://commons.wikimedia.org.example/wiki/File:Lookalike.jpg" }
                    },
                    {
                      "type": "official homepage",
                      "ended": false,
                      "url": { "resource": "https://commons.wikimedia.org/wiki/File:Wrong_relation.jpg" }
                    },
                    {
                      "type": "image",
                      "ended": false,
                      "url": { "resource": "https://commons.wikimedia.org/wiki/File:The_Artist_live.jpg" }
                    }
                  ],
                  "aliases": [
                    { "name": "Stage Name" },
                    { "name": "stage name" },
                    { "name": "Real Name" }
                  ],
                  "genres": [
                    { "count": "7", "name": "art pop" },
                    { "count": 3, "name": "electronic" }
                  ],
                  "tags": [{ "count": 1, "name": "singer-songwriter" }]
                }
                """);
        });

        using var client = new HttpClient(handler);
        using var service = new MusicBrainzService(client);
        var result = service.FetchArtistInfoAsync(" artist-123 ")
            .GetAwaiter()
            .GetResult();

        Check.Equal("artist-123", result.ArtistId);
        Check.Equal("The Artist", result.Name);
        Check.Equal("Artist, The", result.SortName);
        Check.Equal("Person", result.Type);
        Check.Equal("Female", result.Gender);
        Check.Equal("GB", result.Country);
        Check.Equal("United Kingdom", result.Area);
        Check.Equal("London", result.BeginArea);
        Check.Equal("Paris", result.EndArea);
        Check.Equal("1980-04-03", result.BeginDate);
        Check.Equal("2020", result.EndDate);
        Check.True(result.Ended);
        Check.Equal("English songwriter", result.Disambiguation);
        Check.Equal("Long-form artist note.", result.Annotation);
        Check.Equal(
            "https://commons.wikimedia.org/wiki/File:The_Artist_live.jpg",
            result.ImagePageUrl);
        Check.Equal("https://www.wikidata.org/wiki/Q12345", result.WikidataUrl);
        Check.Sequence(new[] { "Stage Name", "Real Name" }, result.Aliases);
        Check.Sequence(new[] { "art pop", "electronic", "singer-songwriter" }, result.Genres);
        Check.Equal(1, handler.Count);
        Check.Throws<ArgumentException>(() =>
            service.FetchArtistInfoAsync(" ").GetAwaiter().GetResult());
        Check.Equal(1, handler.Count);
    }

    public static void MapsRecordingDetailsAndArtistRelations()
    {
        var handler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.AbsolutePath.Equals("/ws/2/recording/rec-1", StringComparison.Ordinal))
            {
                Check.Contains("artist-rels", uri.Query);
                Check.Contains("work-rels+work-level-rels", uri.Query);
                Check.Contains("ratings", uri.Query);
                return JsonText("""
                    {
                      "id": "rec-1",
                      "title": "Digital Love",
                      "annotation": "Recorded in Paris. [https://musicbrainz.org/release/rel-1|Discovery]",
                      "rating": { "value": 4.6, "votes-count": 32 },
                      "releases": [
                        { "id": "rel-1", "title": "Discovery", "status": "Official", "date": "2001-03-12", "release-group": { "id": "rg-1", "primary-type": "Album" } },
                        { "id": "rel-2", "title": "Discovery", "status": "Official", "date": "2001-03-13", "release-group": { "id": "rg-1", "primary-type": "Album" } },
                        { "id": "rel-3", "title": "Alive 2007", "status": "Official", "date": "2007-11-19", "release-group": { "id": "rg-2", "primary-type": "Album" } },
                        { "id": "rel-boot", "title": "Unofficial Tape", "status": "Bootleg", "date": "2002" }
                      ],
                      "relations": [
                        {
                          "type": "producer",
                          "artist": { "id": "artist-tb", "name": "Thomas Bangalter" },
                          "attributes": ["co-producer"]
                        },
                        {
                          "type": "instrument",
                          "artist": { "id": "artist-tb", "name": "Thomas Bangalter" },
                          "attributes": ["synthesizer"]
                        },
                        {
                          "type": "instrument",
                          "artist": { "id": "artist-tb", "name": "Thomas Bangalter" },
                          "attributes": ["keyboard"]
                        },
                        {
                          "type": "work",
                          "work": {
                            "id": "work-1",
                            "title": "Digital Love",
                            "type": "Song",
                            "languages": ["eng"],
                            "iswcs": ["T-000.000.001-0"],
                            "relations": [
                              { "type": "composer", "artist": { "id": "artist-gm", "name": "Guy-Manuel de Homem-Christo" } },
                              { "type": "wikipedia", "ended": false, "url": { "resource": "https://en.wikipedia.org/wiki/Digital_Love_(Daft_Punk_song)" } },
                              { "type": "wikidata", "ended": false, "url": { "resource": "https://www.wikidata.org/wiki/Q23456" } }
                            ]
                          }
                        },
                        {
                          "type": "discogs",
                          "ended": false,
                          "url": { "resource": "https://www.discogs.com/release/123" }
                        },
                        {
                          "type": "official homepage",
                          "ended": false,
                          "url": { "resource": "http://insecure.example/" }
                        }
                      ]
                    }
                    """);
            }

            if (uri.AbsolutePath.Equals("/ws/2/artist/artist-dp", StringComparison.Ordinal))
            {
                Check.Contains("artist-rels+release-groups+ratings", uri.Query);
                return JsonText("""
                    {
                      "id": "artist-dp",
                      "name": "Daft Punk",
                      "type": "Group",
                      "country": "FR",
                      "rating": { "value": 4.8, "votes-count": 120 },
                      "relations": [
                        { "type": "image", "ended": false, "url": { "resource": "https://commons.wikimedia.org/wiki/File:Daft_1.jpg" } },
                        { "type": "image", "ended": false, "url": { "resource": "https://commons.wikimedia.org/wiki/File:Daft_2.jpg" } },
                        { "type": "wikipedia", "ended": false, "url": { "resource": "https://fr.wikipedia.org/wiki/Daft_Punk" } },
                        { "type": "wikipedia", "ended": false, "url": { "resource": "https://en.wikipedia.org/wiki/Daft_Punk" } },
                        { "type": "official homepage", "ended": false, "url": { "resource": "https://daftpunk.com/" } },
                        { "type": "streaming", "ended": false, "url": { "resource": "https://open.spotify.com/artist/4tZwfgrHOc3mvqYlEYSvVi" } },
                        {
                          "type": "member of band",
                          "direction": "backward",
                          "begin": "1993",
                          "end": "2021",
                          "ended": true,
                          "attributes": ["synthesizer"],
                          "artist": { "id": "artist-tb", "name": "Thomas Bangalter" }
                        },
                        {
                          "type": "member of band",
                          "direction": "backward",
                          "begin": "1993",
                          "end": "2021",
                          "ended": true,
                          "attributes": ["vocals"],
                          "artist": { "id": "artist-tb", "name": "Thomas Bangalter" }
                        }
                      ],
                      "release-groups": [
                        { "id": "rg-single", "title": "Get Lucky", "primary-type": "Single", "first-release-date": "2013-04-19" },
                        { "id": "rg-ram", "title": "Random Access Memories", "primary-type": "Album", "first-release-date": "2013-05-17" },
                        { "id": "rg-disc", "title": "Discovery", "primary-type": "Album", "first-release-date": "2001-03-12" }
                      ]
                    }
                    """);
            }

            throw new InvalidOperationException("Unexpected URI: " + uri);
        });

        using var client = new HttpClient(handler);
        using var service = new MusicBrainzService(client);

        var trackDetails = service.FetchTrackDetailsAsync("rec-1").GetAwaiter().GetResult();
        Check.Equal("rec-1", trackDetails.RecordingId);
        Check.NotNull(trackDetails.Rating);
        Check.Equal(32, trackDetails.Rating!.VotesCount);
        Check.Equal(2, trackDetails.Credits.Count);
        Check.Equal("Producer", trackDetails.Credits[0].Role);
        Check.Equal("Instruments", trackDetails.Credits[1].Role);
        Check.Sequence(new[] { "synthesizer", "keyboard" }, trackDetails.Credits[1].Attributes);
        Check.Equal(1, trackDetails.Works.Count);
        Check.Equal("Composer", trackDetails.Works[0].Credits[0].Role);
        Check.Equal("https://en.wikipedia.org/wiki/Digital_Love_(Daft_Punk_song)", trackDetails.WikipediaUrl);
        Check.Equal("https://www.wikidata.org/wiki/Q23456", trackDetails.WikidataUrl);
        Check.Equal(2, trackDetails.Releases.Count);
        Check.Equal("Discovery", trackDetails.Releases[0].Title);
        Check.Equal("Alive 2007", trackDetails.Releases[1].Title);
        Check.True(trackDetails.ExternalLinks.Any(link => link.Label == "Discogs"));
        Check.False(trackDetails.ExternalLinks.Any(link => link.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)));

        var artist = service.FetchArtistInfoAsync("artist-dp").GetAwaiter().GetResult();
        Check.Equal("https://commons.wikimedia.org/wiki/File:Daft_1.jpg", artist.ImagePageUrl);
        Check.Sequence(new[] { "https://commons.wikimedia.org/wiki/File:Daft_2.jpg" }, artist.AdditionalImagePageUrls!);
        Check.Equal("https://en.wikipedia.org/wiki/Daft_Punk", artist.WikipediaUrl);
        Check.NotNull(artist.Rating);
        Check.Equal(1, artist.ArtistRelations!.Count);
        Check.False(artist.ArtistRelations[0].IsMemberOfTarget);
        Check.Sequence(new[] { "synthesizer", "vocals" }, artist.ArtistRelations[0].Attributes);
        Check.Equal(3, artist.ReleaseGroups!.Count);
        Check.Equal("Random Access Memories", artist.ReleaseGroups[0].Title);
        Check.Equal("Discovery", artist.ReleaseGroups[1].Title);
        Check.Equal("Get Lucky", artist.ReleaseGroups[2].Title);
        Check.True(artist.ExternalLinks!.Any(link => link.Label == "Official website"));
        Check.True(artist.ExternalLinks!.Any(link => link.Label == "Spotify"));
        Check.Equal(1, artist.ExternalLinks!.Count(link => link.Label == "Wikipedia"));

        Check.Equal("https://musicbrainz.org/recording/rec-1", MusicBrainzService.BuildRecordingUrl("rec-1"));
        Check.Equal("https://musicbrainz.org/artist/artist-dp", MusicBrainzService.BuildArtistUrl("artist-dp"));
        Check.Equal("https://musicbrainz.org/release/rel-1", MusicBrainzService.BuildReleaseUrl("rel-1"));
        Check.Equal("https://musicbrainz.org/release-group/rg-ram", MusicBrainzService.BuildReleaseGroupUrl("rg-ram"));
        Check.Equal("https://musicbrainz.org/label/lbl-1", MusicBrainzService.BuildLabelUrl("lbl-1"));
    }

    public static void MapsAlbumInformation()
    {
        var coverBytes = new byte[] { 8, 6, 7, 5, 3, 0, 9 };
        var handler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                Check.Equal("/ws/2/release/release-123", uri.AbsolutePath);
                Check.Contains("artist-credits+labels+recordings+release-groups+genres+tags", uri.Query);
                return JsonText("""
                    {
                      "id": "release-123",
                      "title": "Album Title",
                      "status": "Official",
                      "date": "2004-05-06",
                      "country": "US",
                      "barcode": "0123456789012",
                      "packaging": "Jewel Case",
                      "disambiguation": "deluxe edition",
                      "artist-credit": [
                        { "name": "Lead", "joinphrase": " & ", "artist": { "id": "artist-lead", "name": "Lead" } },
                        { "artist": { "id": "artist-guest", "name": "Guest" } }
                      ],
                      "label-info": [
                        { "catalog-number": "CAT-42", "label": { "name": "Example Records" } },
                        { "catalog-number": "SELF-1", "label": null }
                      ],
                      "release-group": {
                        "id": "group-123",
                        "primary-type": "Album",
                        "secondary-types": ["Compilation", "Live"],
                        "first-release-date": "2003-11",
                        "genres": [{ "count": 10, "name": "indie rock" }],
                        "tags": [{ "count": 2, "name": "live" }]
                      },
                      "genres": [{ "count": 5, "name": "alternative rock" }],
                      "media": [
                        {
                          "position": 1,
                          "title": "Main program",
                          "format": "CD",
                          "track-count": "2",
                          "tracks": [
                            {
                              "position": "1",
                              "number": "1",
                              "title": "Opening Song",
                              "length": 180000,
                              "recording": {
                                "id": "recording-current",
                                "title": "Opening Song",
                                "artist-credit": [{ "name": "Lead" }]
                              }
                            },
                            {
                              "position": 2,
                              "number": "2",
                              "recording": {
                                "id": "recording-two",
                                "title": "Guest Song",
                                "length": 201234,
                                "artist-credit": [{ "name": "Guest" }]
                              }
                            }
                          ]
                        },
                        {
                          "position": 2,
                          "title": "Bonus disc",
                          "format": "Digital Media",
                          "track-count": 1,
                          "tracks": [{ "position": 1, "number": "B1", "title": "Bonus Track" }]
                        }
                      ]
                    }
                    """);
            }

            if (uri.Host.Equals("coverartarchive.org", StringComparison.OrdinalIgnoreCase)
                && uri.AbsolutePath.Equals("/release/release-123/", StringComparison.Ordinal))
            {
                return JsonText("""
                    {
                      "images": [
                        {
                          "approved": true,
                          "front": true,
                          "types": ["Front"],
                          "image": "https://assets.test/album-cover-original",
                          "thumbnails": { "500": "https://assets.test/album-cover-500" }
                        },
                        {
                          "approved": true,
                          "front": false,
                          "types": ["Medium"],
                          "image": "https://assets.test/disc-that-must-not-download",
                          "thumbnails": {}
                        }
                      ]
                    }
                    """);
            }

            if (uri.Equals(new Uri("https://assets.test/album-cover-500")))
            {
                return Bytes(coverBytes);
            }

            throw new InvalidOperationException("Unexpected request: " + uri);
        });

        using var client = new HttpClient(handler);
        using var service = new MusicBrainzService(client);
        var result = service.FetchAlbumInfoAsync("release-123", "recording-current")
            .GetAwaiter()
            .GetResult();

        Check.Equal("release-123", result.ReleaseId);
        Check.Equal("group-123", result.ReleaseGroupId);
        Check.Equal("Album Title", result.Title);
        Check.Equal("Lead & Guest", result.Artist);
        Check.Equal("2003-11", result.FirstReleaseDate);
        Check.Equal("2004-05-06", result.ReleaseDate);
        Check.Equal("Album", result.PrimaryType);
        Check.Sequence(new[] { "Compilation", "Live" }, result.SecondaryTypes);
        Check.Equal("Official", result.Status);
        Check.Equal("US", result.Country);
        Check.Equal("0123456789012", result.Barcode);
        Check.Equal("Jewel Case", result.Packaging);
        Check.Equal("deluxe edition", result.Disambiguation);
        Check.Equal(2, result.Labels.Count);
        Check.Equal("Example Records", result.Labels[0].Name);
        Check.Equal("CAT-42", result.Labels[0].CatalogNumber);
        Check.Equal(string.Empty, result.Labels[1].Name);
        Check.Equal("SELF-1", result.Labels[1].CatalogNumber);
        Check.Sequence(new[] { "CD", "Digital Media" }, result.Formats);
        Check.Equal(3, result.TrackTotal);
        Check.Sequence(new[] { "indie rock", "alternative rock", "live" }, result.Genres);
        Check.Equal(3, result.Tracks.Count);
        Check.Equal("recording-current", result.Tracks[0].RecordingId);
        Check.Equal("Opening Song", result.Tracks[0].Title);
        Check.Equal(1, result.Tracks[0].MediumPosition);
        Check.Equal("Main program", result.Tracks[0].MediumTitle);
        Check.Equal("CD", result.Tracks[0].MediumFormat);
        Check.Equal("Lead", result.Tracks[0].Artist);
        Check.Equal(TimeSpan.FromMinutes(3), result.Tracks[0].Duration);
        Check.Equal("recording-two", result.Tracks[1].RecordingId);
        Check.Equal("Guest Song", result.Tracks[1].Title);
        Check.Equal("Guest", result.Tracks[1].Artist);
        Check.Equal(TimeSpan.FromMilliseconds(201234), result.Tracks[1].Duration);
        Check.Equal(string.Empty, result.Tracks[2].RecordingId);
        Check.Equal("B1", result.Tracks[2].Number);
        Check.Equal(2, result.Tracks[2].MediumPosition);
        Check.Equal("Bonus disc", result.Tracks[2].MediumTitle);
        Check.Equal("Digital Media", result.Tracks[2].MediumFormat);
        Check.Equal("Lead & Guest", result.Tracks[2].Artist);
        Check.Sequence(coverBytes, result.CoverArtwork!);
        Check.Equal(ArtworkFetchOutcome.Retrieved, result.CoverOutcome);
        Check.Equal(3, handler.Count);

        var withoutArtwork = service.FetchAlbumInfoAsync(
                "release-123",
                "recording-current",
                includeArtwork: false)
            .GetAwaiter()
            .GetResult();
        Check.Null(withoutArtwork.CoverArtwork);
        Check.Equal(ArtworkFetchOutcome.NotAvailable, withoutArtwork.CoverOutcome);
        Check.Equal(4, handler.Count);
    }

    public static void OnlineCoverArtRequiresMatchingRelease()
    {
        var coverBytes = new byte[] { 9, 8, 7, 6 };
        var requestedReleases = new List<string>();
        var handler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("coverartarchive.org", StringComparison.OrdinalIgnoreCase))
            {
                requestedReleases.Add(uri.AbsolutePath);
                return JsonText("""
                    {
                      "images": [{
                        "approved": true,
                        "front": true,
                        "types": ["Front"],
                        "image": "http://assets.test/cover-original",
                        "thumbnails": { "1200": "http://assets.test/cover-1200" }
                      }]
                    }
                    """);
            }

            if (uri.Equals(new Uri("https://assets.test/cover-1200")))
            {
                return Bytes(coverBytes);
            }

            var query = Uri.UnescapeDataString(uri.Query);
            if (query.Contains("I Don't Wanna Wait", StringComparison.Ordinal))
            {
                // The compilation outscores the album on format and status, and the
                // store's "(Deluxe)" album title matches no MusicBrainz release exactly.
                return JsonText("""
                    {
                      "recordings": [{
                        "id": "recording-wait",
                        "score": 100,
                        "title": "I Don't Wanna Wait",
                        "length": 155000,
                        "artist-credit": [
                          { "name": "David Guetta", "joinphrase": " & " },
                          { "name": "OneRepublic" }
                        ],
                        "releases": [
                          {
                            "id": "release-now-118",
                            "title": "Now That's What I Call Music! 118",
                            "status": "Official",
                            "artist-credit": [{ "name": "Various Artists" }],
                            "release-group": { "id": "group-now", "primary-type": "Album", "secondary-types": ["Compilation"] },
                            "media": [{ "format": "CD" }]
                          },
                          {
                            "id": "release-paradise",
                            "title": "Artificial Paradise",
                            "status": "Official",
                            "artist-credit": [{ "name": "David Guetta" }],
                            "release-group": { "id": "group-paradise", "primary-type": "Album" },
                            "media": [{ "format": "Digital Media" }]
                          }
                        ]
                      }]
                    }
                    """);
            }

            if (query.Contains("Without album", StringComparison.Ordinal))
            {
                return JsonText("""
                    {
                      "recordings": [{
                        "id": "recording-hits-only",
                        "score": 100,
                        "title": "Without album",
                        "length": 200000,
                        "artist-credit": [{ "name": "Solo Artist" }],
                        "releases": [{
                          "id": "release-hits",
                          "title": "Greatest Hits",
                          "status": "Official",
                          "release-group": { "id": "group-hits", "primary-type": "Album", "secondary-types": ["Compilation"] },
                          "media": [{ "format": "CD" }]
                        }]
                      }]
                    }
                    """);
            }

            // A namesake's single passes the general confidence check on its
            // matching release title, and the right artist's only hit is a remake.
            Check.Contains("Closer", query);
            return JsonText("""
                {
                  "recordings": [
                    {
                      "id": "recording-namesake",
                      "score": 100,
                      "title": "Closer",
                      "length": 244000,
                      "artist-credit": [{ "name": "Streex" }],
                      "releases": [{ "id": "release-namesake", "title": "Closer", "status": "Official" }]
                    },
                    {
                      "id": "recording-remake",
                      "score": 95,
                      "title": "Closer",
                      "length": 244000,
                      "disambiguation": "Streex remake",
                      "artist-credit": [
                        { "name": "The Chainsmokers", "joinphrase": " feat. " },
                        { "name": "Halsey" }
                      ],
                      "releases": [{ "id": "release-remake", "title": "Closer", "status": "Official" }]
                    }
                  ]
                }
                """);
        });

        using var client = new HttpClient(handler);
        using var service = new MusicBrainzService(client);

        var deluxe = service.FetchTrackCoverArtworkAsync(
                "I Don't Wanna Wait",
                "David Guetta, OneRepublic",
                "Artificial Paradise (Deluxe)",
                TimeSpan.FromSeconds(155))
            .GetAwaiter()
            .GetResult();
        Check.NotNull(deluxe);
        Check.True(coverBytes.SequenceEqual(deluxe!));
        Check.Equal(1, requestedReleases.Count);
        Check.Equal("/release/release-paradise/", requestedReleases[0]);

        var namesake = service.FetchTrackCoverArtworkAsync(
                "Closer",
                "The Chainsmokers, Halsey",
                "Closer",
                TimeSpan.FromSeconds(244))
            .GetAwaiter()
            .GetResult();
        Check.Null(namesake);

        var compilationOnly = service.FetchTrackCoverArtworkAsync(
                "Without album",
                "Solo Artist",
                string.Empty,
                TimeSpan.FromSeconds(200))
            .GetAwaiter()
            .GetResult();
        Check.Null(compilationOnly);
        Check.Equal(1, requestedReleases.Count);

        // Track information still identifies the recording and its best release.
        var info = service.FetchTrackInfoAsync(
                "I Don't Wanna Wait",
                "David Guetta, OneRepublic",
                "Artificial Paradise (Deluxe)",
                TimeSpan.FromSeconds(155))
            .GetAwaiter()
            .GetResult();
        Check.NotNull(info);
        Check.Equal("recording-wait", info!.RecordingId);
    }

    public static void MapsRecordingAndArtworkResponses()
    {
        var coverBytes = new byte[] { 1, 3, 5, 7 };
        var discBytes = new byte[] { 2, 4, 6, 8 };
        var handler = new FakeHttpMessageHandler(request =>
        {
            Check.Equal(HttpMethod.Get, request.Method);
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");

            if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                Check.Contains("Mystral/", request.Headers.UserAgent.ToString());
                var query = Uri.UnescapeDataString(uri.Query);
                Check.Contains("recording:\"Requested title\"", query);
                Check.Contains("(creditname:\"Lead & Guest\" OR artistname:\"Lead & Guest\")", query);
                Check.Contains("release:\"Wanted album\"", query);
                return JsonText("""
                    {
                      "recordings": [
                        {
                          "score": "100",
                          "title": "Wrong result",
                          "length": 180000,
                          "artist-credit": [{ "name": "Someone else" }],
                          "releases": []
                        },
                        {
                          "score": "85",
                          "title": "Mapped title",
                          "length": 211000,
                          "first-release-date": "1998",
                          "artist-credit": [
                            { "name": "Lead", "joinphrase": " & " },
                            { "artist": { "name": "Guest" } }
                          ],
                          "tags": [
                            { "count": 2, "name": "ambient" },
                            { "count": 12, "name": "rock" }
                          ],
                          "releases": [
                            {
                              "id": "release-other",
                              "title": "Other album",
                              "status": "Official",
                              "media": [{ "format": "CD", "track-count": 9, "track": [{ "number": "1" }] }]
                            },
                            {
                              "id": "release-good",
                              "title": "Wanted album",
                              "status": "Official",
                              "date": "2001-02-03",
                              "release-group": { "id": "group-good", "primary-type": "Album" },
                              "media": [{ "format": "CD", "track-count": "12", "track": [{ "number": "07" }] }]
                            }
                          ]
                        }
                      ]
                    }
                    """);
            }

            if (uri.Host.Equals("coverartarchive.org", StringComparison.OrdinalIgnoreCase)
                && uri.AbsolutePath.Equals("/release/release-good/", StringComparison.Ordinal))
            {
                return JsonText("""
                    {
                      "images": [
                        {
                          "approved": true,
                          "front": true,
                          "types": ["Front"],
                          "image": "http://assets.test/cover-original",
                          "thumbnails": { "1200": "http://assets.test/cover-1200" }
                        },
                        {
                          "approved": true,
                          "front": false,
                          "types": ["Medium"],
                          "image": "http://assets.test/disc-original",
                          "thumbnails": { "500": "http://assets.test/disc-500" }
                        }
                      ]
                    }
                    """);
            }

            if (uri.Equals(new Uri("https://assets.test/cover-1200")))
            {
                return Bytes(coverBytes);
            }

            if (uri.Equals(new Uri("https://assets.test/disc-500")))
            {
                return Bytes(discBytes);
            }

            throw new InvalidOperationException("Unexpected request: " + uri);
        });

        using var client = new HttpClient(handler);
        using var service = new MusicBrainzService(client);
        var result = service.FetchTrackDataAsync(
                "Requested title",
                "Lead & Guest",
                "Wanted album",
                "",
                TimeSpan.FromSeconds(211))
            .GetAwaiter()
            .GetResult();

        Check.NotNull(result);
        Check.Equal("Mapped title", result!.Title);
        Check.Equal("Lead & Guest", result.Artist);
        Check.Equal("rock", result.Genre);
        Check.Equal("2001", result.Year);
        Check.Equal("Wanted album", result.Album);
        Check.Equal("07", result.TrackNumber);
        Check.Equal("12", result.TrackTotal);
        Check.Sequence(coverBytes, result.CoverArtwork!);
        Check.Sequence(discBytes, result.DiscArtwork!);
        Check.Equal(4, handler.Count);

        var empty = service.FetchTrackDataAsync("", "Artist", "Album", "", TimeSpan.Zero)
            .GetAwaiter()
            .GetResult();
        Check.Null(empty);
        Check.Equal(4, handler.Count);

        var survivingDiscBytes = new byte[] { 9, 8, 7, 6 };
        var coverFallbackBytes = new byte[] { 5, 5, 5, 5 };
        var partialArtworkHandler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                return JsonText("""
                    {
                      "recordings": [{
                        "score": 100,
                        "title": "Resilient title",
                        "artist-credit": [{ "name": "Resilient artist" }],
                        "releases": [{ "id": "resilient-release", "title": "Resilient album", "media": [] }]
                      }]
                    }
                    """);
            }

            if (uri.AbsolutePath.Equals("/release/resilient-release/", StringComparison.Ordinal))
            {
                return JsonText("""
                    {
                      "images": [
                        { "approved": true, "front": true, "types": ["Front"], "image": "https://assets.test/failing-cover", "thumbnails": {} },
                        { "approved": true, "front": false, "types": ["Medium"], "image": "https://assets.test/working-disc", "thumbnails": {} }
                      ]
                    }
                    """);
            }

            if (uri.Equals(new Uri("https://assets.test/failing-cover")))
            {
                // A permanent failure keeps this a fallback test; transient status
                // retries are covered by RetriesTransientArtworkResponses.
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            }

            // When the indexed front thumbnail fails, the release/front-500 endpoint
            // is the next fallback and can still recover the cover.
            if (uri.AbsolutePath.Equals("/release/resilient-release/front-500", StringComparison.Ordinal))
            {
                return Bytes(coverFallbackBytes);
            }

            if (uri.Equals(new Uri("https://assets.test/working-disc")))
            {
                return Bytes(survivingDiscBytes);
            }

            throw new InvalidOperationException("Unexpected request: " + uri);
        });
        using var partialArtworkClient = new HttpClient(partialArtworkHandler);
        using var partialArtworkService = new MusicBrainzService(partialArtworkClient);
        var partialArtworkResult = partialArtworkService.FetchTrackDataAsync(
                "Resilient title",
                "Resilient artist",
                "Resilient album",
                "",
                TimeSpan.Zero)
            .GetAwaiter()
            .GetResult();
        Check.NotNull(partialArtworkResult);
        Check.Sequence(coverFallbackBytes, partialArtworkResult!.CoverArtwork!);
        Check.Sequence(survivingDiscBytes, partialArtworkResult.DiscArtwork!);
        Check.Equal(5, partialArtworkHandler.Count);

        using var malformedClient = new HttpClient(new FakeHttpMessageHandler(_ => JsonText("{")));
        using var malformedService = new MusicBrainzService(malformedClient);
        Check.Throws<InvalidDataException>(() =>
            malformedService.FetchTrackDataAsync(
                    "Song",
                    "Artist",
                    "",
                    "",
                    TimeSpan.Zero)
                .GetAwaiter()
                .GetResult());
    }

    public static void RetriesTransientArtworkResponses()
    {
        var coverBytes = new byte[] { 4, 4, 2, 2 };
        var coverHits = 0;
        var handler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                return JsonText("""
                    {
                      "recordings": [{
                        "score": 100,
                        "title": "Retry title",
                        "artist-credit": [{ "name": "Retry artist" }],
                        "releases": [{ "id": "retry-release", "title": "Retry album", "media": [] }]
                      }]
                    }
                    """);
            }

            if (uri.AbsolutePath.Equals("/release/retry-release/", StringComparison.Ordinal))
            {
                return JsonText("""
                    {
                      "images": [
                        { "approved": true, "front": true, "types": ["Front"], "image": "https://assets.test/retry-cover", "thumbnails": {} }
                      ]
                    }
                    """);
            }

            if (uri.Equals(new Uri("https://assets.test/retry-cover")))
            {
                coverHits++;
                // Standard transient failures are retried before falling back.
                return coverHits switch
                {
                    1 => new HttpResponseMessage(HttpStatusCode.RequestTimeout),
                    2 => new HttpResponseMessage(HttpStatusCode.InternalServerError),
                    _ => Bytes(coverBytes)
                };
            }

            throw new InvalidOperationException("Unexpected request: " + uri);
        });

        using var client = new HttpClient(handler);
        using var service = new MusicBrainzService(client);
        var result = service.FetchTrackDataAsync("Retry title", "Retry artist", "Retry album", "", TimeSpan.Zero)
            .GetAwaiter()
            .GetResult();

        Check.NotNull(result);
        Check.Sequence(coverBytes, result!.CoverArtwork!);
        Check.Equal(3, coverHits);

        var transportHits = 0;
        var transportBytes = new byte[] { 7, 7, 7 };
        var transportHandler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                return RecordingReleaseResponse("Transport title", "Transport artist", "transport-release");
            }

            if (uri.AbsolutePath.Equals("/release/transport-release/", StringComparison.Ordinal))
            {
                return FrontArtworkResponse("https://assets.test/transport-cover");
            }

            if (uri.Equals(new Uri("https://assets.test/transport-cover")))
            {
                transportHits++;
                if (transportHits == 1)
                {
                    throw new HttpRequestException("Simulated connection reset.");
                }

                return Bytes(transportBytes);
            }

            throw new InvalidOperationException("Unexpected request: " + uri);
        });

        using (var transportClient = new HttpClient(transportHandler))
        using (var transportService = new MusicBrainzService(transportClient))
        {
            var transportResult = transportService.FetchTrackDataAsync(
                    "Transport title", "Transport artist", string.Empty, string.Empty, TimeSpan.Zero)
                .GetAwaiter()
                .GetResult();
            Check.NotNull(transportResult);
            Check.Sequence(transportBytes, transportResult!.CoverArtwork!);
            Check.Equal(2, transportHits);
        }

        // A cover URL that stays transiently unavailable is retried up to the cap, then gives up
        // gracefully (null cover) without throwing.
        var exhaustedHits = 0;
        var exhaustedHandler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                return JsonText("""
                    {
                      "recordings": [{
                        "score": 100,
                        "title": "Exhausted title",
                        "artist-credit": [{ "name": "Exhausted artist" }],
                        "releases": [{ "id": "exhausted-release", "title": "Exhausted album", "media": [] }]
                      }]
                    }
                    """);
            }

            if (uri.AbsolutePath.Equals("/release/exhausted-release/", StringComparison.Ordinal))
            {
                return JsonText("""
                    {
                      "images": [
                        { "approved": true, "front": true, "types": ["Front"], "image": "https://assets.test/exhausted-cover", "thumbnails": {} }
                      ]
                    }
                    """);
            }

            if (uri.Equals(new Uri("https://assets.test/exhausted-cover")))
            {
                exhaustedHits++;
                return new HttpResponseMessage(HttpStatusCode.GatewayTimeout);
            }

            // release/front-500 and release-group fallbacks are also unavailable.
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var exhaustedClient = new HttpClient(exhaustedHandler);
        using var exhaustedService = new MusicBrainzService(exhaustedClient);
        var exhaustedResult = exhaustedService.FetchTrackDataAsync(
                "Exhausted title", "Exhausted artist", "Exhausted album", "", TimeSpan.Zero)
            .GetAwaiter()
            .GetResult();

        Check.NotNull(exhaustedResult);
        Check.Null(exhaustedResult!.CoverArtwork);
        // The indexed cover URL was attempted the full number of times before falling back.
        Check.Equal(3, exhaustedHits);
    }

    public static void EnforcesArtworkBoundaries()
    {
        var upgradedBytes = new byte[] { 2, 0, 2, 6 };
        var upgradeHandler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                return RecordingReleaseResponse("Upgrade title", "Boundary artist", "upgrade-release");
            }

            if (uri.AbsolutePath.Equals("/release/upgrade-release/", StringComparison.Ordinal))
            {
                return FrontArtworkResponse("http://coverartarchive.org/release/upgrade-release/front-custom");
            }

            if (uri.AbsolutePath.Equals("/release/upgrade-release/front-custom", StringComparison.Ordinal))
            {
                Check.Equal(Uri.UriSchemeHttps, uri.Scheme);
                return Bytes(upgradedBytes);
            }

            throw new InvalidOperationException("Unexpected request: " + uri);
        });

        using (var client = new HttpClient(upgradeHandler))
        using (var service = new MusicBrainzService(client, enforceTrustedArtworkHosts: true))
        {
            var result = service.FetchTrackDataAsync(
                    "Upgrade title", "Boundary artist", string.Empty, string.Empty, TimeSpan.Zero)
                .GetAwaiter()
                .GetResult();
            Check.NotNull(result);
            Check.Sequence(upgradedBytes, result!.CoverArtwork!);
            Check.Equal(ArtworkFetchOutcome.Retrieved, result.CoverOutcome);
        }

        var untrustedHandler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                return RecordingReleaseResponse("Untrusted title", "Boundary artist", "untrusted-release");
            }

            if (uri.AbsolutePath.Equals("/release/untrusted-release/", StringComparison.Ordinal))
            {
                return FrontArtworkResponse("https://untrusted.example/cover");
            }

            if (uri.AbsolutePath.Equals("/release/untrusted-release/front-500", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            throw new InvalidOperationException("An untrusted artwork host was contacted: " + uri);
        });

        using (var client = new HttpClient(untrustedHandler))
        using (var service = new MusicBrainzService(client, enforceTrustedArtworkHosts: true))
        {
            var result = service.FetchTrackDataAsync(
                    "Untrusted title", "Boundary artist", string.Empty, string.Empty, TimeSpan.Zero)
                .GetAwaiter()
                .GetResult();
            Check.NotNull(result);
            Check.Null(result!.CoverArtwork);
            Check.Equal(ArtworkFetchOutcome.Failed, result.CoverOutcome);
        }

        var redirectHits = 0;
        var redirectHandler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                return RecordingReleaseResponse("Redirect title", "Boundary artist", "redirect-release");
            }

            if (uri.AbsolutePath.Equals("/release/redirect-release/", StringComparison.Ordinal))
            {
                return FrontArtworkResponse("https://coverartarchive.org/release/redirect-release/loop");
            }

            if (uri.AbsolutePath.Equals("/release/redirect-release/loop", StringComparison.Ordinal))
            {
                redirectHits++;
                var response = new HttpResponseMessage(HttpStatusCode.Found);
                response.Headers.Location = new Uri("/release/redirect-release/loop", UriKind.Relative);
                return response;
            }

            if (uri.AbsolutePath.Equals("/release/redirect-release/front-500", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            throw new InvalidOperationException("Unexpected request: " + uri);
        });

        using (var client = new HttpClient(redirectHandler))
        using (var service = new MusicBrainzService(client, enforceTrustedArtworkHosts: true))
        {
            var result = service.FetchTrackDataAsync(
                    "Redirect title", "Boundary artist", string.Empty, string.Empty, TimeSpan.Zero)
                .GetAwaiter()
                .GetResult();
            Check.NotNull(result);
            Check.Equal(ArtworkFetchOutcome.Failed, result!.CoverOutcome);
            Check.Equal(9, redirectHits);
        }

        var oversizedHandler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                return RecordingReleaseResponse("Oversized title", "Boundary artist", "oversized-release");
            }

            if (uri.AbsolutePath.Equals("/release/oversized-release/", StringComparison.Ordinal))
            {
                return FrontArtworkResponse("https://coverartarchive.org/release/oversized-release/front-custom");
            }

            if (uri.AbsolutePath.Equals("/release/oversized-release/front-custom", StringComparison.Ordinal))
            {
                var response = Bytes([1]);
                response.Content.Headers.ContentLength = 21L * 1024 * 1024;
                response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                return response;
            }

            if (uri.AbsolutePath.Equals("/release/oversized-release/front-500", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            throw new InvalidOperationException("Unexpected request: " + uri);
        });

        using (var client = new HttpClient(oversizedHandler))
        using (var service = new MusicBrainzService(client, enforceTrustedArtworkHosts: true))
        {
            var result = service.FetchTrackDataAsync(
                    "Oversized title", "Boundary artist", string.Empty, string.Empty, TimeSpan.Zero)
                .GetAwaiter()
                .GetResult();
            Check.NotNull(result);
            Check.Null(result!.CoverArtwork);
            Check.Equal(ArtworkFetchOutcome.Failed, result.CoverOutcome);
        }
    }

    private static HttpResponseMessage RecordingReleaseResponse(string title, string artist, string releaseId)
    {
        return Json(new Dictionary<string, object?>
        {
            ["recordings"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["score"] = 100,
                    ["title"] = title,
                    ["artist-credit"] = new object[]
                    {
                        new Dictionary<string, object?> { ["name"] = artist }
                    },
                    ["releases"] = new object[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["id"] = releaseId,
                            ["title"] = title,
                            ["media"] = Array.Empty<object>()
                        }
                    }
                }
            }
        });
    }

    private static HttpResponseMessage FrontArtworkResponse(string imageUri)
    {
        return Json(new Dictionary<string, object?>
        {
            ["images"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["approved"] = true,
                    ["front"] = true,
                    ["types"] = new[] { "Front" },
                    ["image"] = imageUri,
                    ["thumbnails"] = new Dictionary<string, string>()
                }
            }
        });
    }

    public static void ReportsArtworkOutcomesAndDiagnostics()
    {
        // A release is found, but every cover endpoint errors -> Failed + diagnostics.
        var diagnostics = new CapturingArtworkDiagnostics();
        var failingHandler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                return JsonText("""
                    {
                      "recordings": [{
                        "score": 100,
                        "title": "Outcome title",
                        "artist-credit": [{ "name": "Outcome artist" }],
                        "releases": [{ "id": "outcome-release", "title": "Outcome album", "release-group": { "id": "outcome-group" }, "media": [] }]
                      }]
                    }
                    """);
            }

            if (uri.AbsolutePath.Equals("/release/outcome-release/", StringComparison.Ordinal))
            {
                return JsonText("""
                    { "images": [ { "approved": true, "front": true, "types": ["Front"], "image": "https://assets.test/broken-cover", "thumbnails": {} } ] }
                    """);
            }

            // The indexed cover and every front-500 fallback fail with a server error.
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });

        using var failingClient = new HttpClient(failingHandler);
        using var failingService = new MusicBrainzService(failingClient, diagnostics: diagnostics);
        var failed = failingService.FetchTrackDataAsync(
                "Outcome title", "Outcome artist", "Outcome album", "", TimeSpan.Zero)
            .GetAwaiter()
            .GetResult();

        Check.NotNull(failed);
        Check.Null(failed!.CoverArtwork);
        Check.Equal(ArtworkFetchOutcome.Failed, failed.CoverOutcome);
        Check.True(diagnostics.Entries.Count > 0);
        Check.True(diagnostics.Entries.Any(entry =>
            entry.Contains("cover-indexed", StringComparison.Ordinal)
            && entry.Contains("500", StringComparison.Ordinal)
            && entry.Contains("outcome-release", StringComparison.Ordinal)));

        // Cover Art Archive genuinely has no artwork -> NotAvailable, no failure logged.
        var absentDiagnostics = new CapturingArtworkDiagnostics();
        var absentHandler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                return JsonText("""
                    {
                      "recordings": [{
                        "score": 100,
                        "title": "Absent title",
                        "artist-credit": [{ "name": "Absent artist" }],
                        "releases": [{ "id": "absent-release", "title": "Absent album", "media": [] }]
                      }]
                    }
                    """);
            }

            // Release index and every front-500 endpoint report a genuine 404.
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var absentClient = new HttpClient(absentHandler);
        using var absentService = new MusicBrainzService(absentClient, diagnostics: absentDiagnostics);
        var absent = absentService.FetchTrackDataAsync(
                "Absent title", "Absent artist", "Absent album", "", TimeSpan.Zero)
            .GetAwaiter()
            .GetResult();

        Check.NotNull(absent);
        Check.Null(absent!.CoverArtwork);
        Check.Equal(ArtworkFetchOutcome.NotAvailable, absent.CoverOutcome);
        Check.Equal(0, absentDiagnostics.Entries.Count);
    }
}

static class ArtistArtworkServiceTests
{
    public static void ResolvesTrustedCommonsArtwork()
    {
        var png = Png(
            2,
            1,
            [
                10, 20, 30, 255,
                40, 50, 60, 255
            ]);
        var handler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            Check.Contains("Mystral/", request.Headers.UserAgent.ToString());
            if (uri.Host.Equals("commons.wikimedia.org", StringComparison.OrdinalIgnoreCase))
            {
                Check.Equal("/w/api.php", uri.AbsolutePath);
                var query = Uri.UnescapeDataString(uri.Query);
                Check.Contains("prop=imageinfo", query);
                Check.Contains("iiurlwidth=512", query);
                Check.Contains("titles=File:Artist Photo.png", query);
                return CommonsMetadata("https://upload.wikimedia.org/wikipedia/commons/thumb/a/a1/Artist_Photo.png/512px-Artist_Photo.png");
            }

            Check.Equal("upload.wikimedia.org", uri.Host);
            Check.Contains("image/*", request.Headers.Accept.ToString());
            var response = Bytes(png);
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            return response;
        });

        using var client = new HttpClient(handler);
        using var service = new ArtistArtworkService(client);
        const string sourcePage = "https://commons.wikimedia.org/wiki/File:Artist%20Photo.png";
        var result = service.FetchAsync(" artist-123 ", sourcePage)
            .GetAwaiter()
            .GetResult();

        Check.NotNull(result);
        Check.Equal("artist-123", result!.ArtistId);
        Check.Sequence(png, result.Data);
        Check.Equal(sourcePage, result.SourcePageUrl);
        Check.Equal("Jane & Doe", result.Attribution);
        Check.Equal("CC BY-SA 4.0", result.LicenseName);
        Check.Equal("https://creativecommons.org/licenses/by-sa/4.0/", result.LicenseUrl);

        var cached = service.FetchAsync("ARTIST-123", sourcePage)
            .GetAwaiter()
            .GetResult();
        Check.Same(result, cached);
        Check.Equal(2, handler.Count);
    }

    public static void RejectsUnsafeAndInvalidResponses()
    {
        var untouchedHandler = new FakeHttpMessageHandler(_ =>
            throw new InvalidOperationException("Unsafe input must not start a request."));
        using (var untouchedClient = new HttpClient(untouchedHandler))
        using (var service = new ArtistArtworkService(untouchedClient))
        {
            Check.Null(service.FetchAsync("artist", "http://commons.wikimedia.org/wiki/File:Photo.png")
                .GetAwaiter().GetResult());
            Check.Null(service.FetchAsync("artist", "https://commons.wikimedia.org.example/wiki/File:Photo.png")
                .GetAwaiter().GetResult());
            Check.Null(service.FetchAsync("artist", "https://commons.wikimedia.org/wiki/File:Photo.png?download=1")
                .GetAwaiter().GetResult());
            Check.Null(service.FetchAsync("artist", "https://commons.wikimedia.org/wiki/Category:Photo.png")
                .GetAwaiter().GetResult());
            Check.Null(service.FetchAsync(" ", "https://commons.wikimedia.org/wiki/File:Photo.png")
                .GetAwaiter().GetResult());
            Check.Equal(0, untouchedHandler.Count);
        }

        var untrustedThumbHandler = new FakeHttpMessageHandler(_ =>
            CommonsMetadata("https://evil.example/artist.png"));
        using (var untrustedThumbClient = new HttpClient(untrustedThumbHandler))
        using (var service = new ArtistArtworkService(untrustedThumbClient))
        {
            Check.Null(service.FetchAsync("artist-untrusted", "https://commons.wikimedia.org/wiki/File:Photo.png")
                .GetAwaiter().GetResult());
            Check.Equal(1, untrustedThumbHandler.Count);
        }

        var lookalikeThumbHandler = new FakeHttpMessageHandler(_ =>
            CommonsMetadata("https://thumb.wikimedia.org.example/artist.png"));
        using (var lookalikeThumbClient = new HttpClient(lookalikeThumbHandler))
        using (var service = new ArtistArtworkService(lookalikeThumbClient))
        {
            Check.Null(service.FetchAsync("artist-lookalike", "https://commons.wikimedia.org/wiki/File:Photo.png")
                .GetAwaiter().GetResult());
            Check.Equal(1, lookalikeThumbHandler.Count);
        }

        var redirectHandler = new FakeHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri("https://evil.example/w/api.php");
            return response;
        });
        using (var redirectClient = new HttpClient(redirectHandler))
        using (var service = new ArtistArtworkService(redirectClient))
        {
            Check.Null(service.FetchAsync("artist-redirect", "https://commons.wikimedia.org/wiki/File:Photo.png")
                .GetAwaiter().GetResult());
            Check.Equal(1, redirectHandler.Count);
        }

        var invalidImageHandler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("commons.wikimedia.org", StringComparison.OrdinalIgnoreCase))
            {
                return CommonsMetadata("https://upload.wikimedia.org/wikipedia/commons/thumb/f/f1/Photo.png/512px-Photo.png");
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("not really an image", Encoding.UTF8, "image/png")
            };
        });
        using (var invalidImageClient = new HttpClient(invalidImageHandler))
        using (var service = new ArtistArtworkService(invalidImageClient))
        {
            Check.Null(service.FetchAsync("artist-invalid", "https://commons.wikimedia.org/wiki/File:Photo.png")
                .GetAwaiter().GetResult());
            Check.Equal(2, invalidImageHandler.Count);
        }

        var oversizedHandler = new FakeHttpMessageHandler(_ =>
        {
            var response = CommonsMetadata("https://upload.wikimedia.org/wikipedia/commons/photo.png");
            response.Content.Headers.ContentLength = 600_000;
            return response;
        });
        using (var oversizedClient = new HttpClient(oversizedHandler))
        using (var service = new ArtistArtworkService(oversizedClient))
        {
            Check.Null(service.FetchAsync("artist-oversized", "https://commons.wikimedia.org/wiki/File:Photo.png")
                .GetAwaiter().GetResult());
            Check.Equal(1, oversizedHandler.Count);
        }

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        using var cancellationClient = new HttpClient(new FakeHttpMessageHandler(_ =>
            throw new InvalidOperationException("Cancelled input must not start a request.")));
        using var cancellationService = new ArtistArtworkService(cancellationClient);
        Check.Throws<OperationCanceledException>(() =>
            cancellationService.FetchAsync(
                    "artist-cancelled",
                    "https://commons.wikimedia.org/wiki/File:Photo.png",
                    cancelled.Token)
                .GetAwaiter()
                .GetResult());
    }

    public static void FallsBackToWikidataImage()
    {
        var png = Png(1, 1, [10, 20, 30, 255]);
        var handler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("www.wikidata.org", StringComparison.OrdinalIgnoreCase))
            {
                Check.Equal("/w/api.php", uri.AbsolutePath);
                Check.Contains("action=wbgetclaims", uri.Query);
                Check.Contains("property=P18", uri.Query);
                Check.Contains("entity=Q42", uri.Query);
                return JsonText("""
                    {
                      "claims": {
                        "P18": [
                          { "rank": "deprecated", "mainsnak": { "snaktype": "value", "datavalue": { "value": "Old Photo.jpg" } } },
                          { "rank": "normal", "mainsnak": { "snaktype": "value", "datavalue": { "value": "Normal Photo.jpg" } } },
                          { "rank": "preferred", "mainsnak": { "snaktype": "value", "datavalue": { "value": "Best Photo.png" } } }
                        ]
                      }
                    }
                    """);
            }

            if (uri.Host.Equals("commons.wikimedia.org", StringComparison.OrdinalIgnoreCase))
            {
                Check.Contains("titles=File:Best_Photo.png", Uri.UnescapeDataString(uri.Query));
                return CommonsMetadata("https://thumb.wikimedia.org/wikipedia/commons/thumb/b/b1/Best_Photo.png/960px-Best_Photo.png?utm_source=commons.wikimedia.org");
            }

            Check.Equal("thumb.wikimedia.org", uri.Host);
            var response = Bytes(png);
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            return response;
        });

        using var client = new HttpClient(handler);
        using var service = new ArtistArtworkService(client);
        var result = service.FetchAsync("artist-wd", string.Empty, "https://www.wikidata.org/wiki/Q42")
            .GetAwaiter()
            .GetResult();

        Check.NotNull(result);
        Check.Sequence(png, result!.Data);
        Check.Equal("https://commons.wikimedia.org/wiki/File:Best_Photo.png", result.SourcePageUrl);
        Check.Equal("CC BY-SA 4.0", result.LicenseName);
        Check.Equal(3, handler.Count);

        // A direct Commons relation wins without touching Wikidata.
        var commonsOnlyHandler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            Check.False(uri.Host.Equals("www.wikidata.org", StringComparison.OrdinalIgnoreCase));
            return CommonsMetadata("https://evil.example/stop.png");
        });
        using (var commonsOnlyClient = new HttpClient(commonsOnlyHandler))
        using (var commonsOnlyService = new ArtistArtworkService(commonsOnlyClient))
        {
            Check.Null(commonsOnlyService.FetchAsync(
                    "artist-direct",
                    "https://commons.wikimedia.org/wiki/File:Photo.png",
                    "https://www.wikidata.org/wiki/Q42")
                .GetAwaiter().GetResult());
            Check.Equal(1, commonsOnlyHandler.Count);
        }

        // Unsafe Wikidata input never starts a request.
        var untouchedHandler = new FakeHttpMessageHandler(_ =>
            throw new InvalidOperationException("Unsafe input must not start a request."));
        using (var untouchedClient = new HttpClient(untouchedHandler))
        using (var untouchedService = new ArtistArtworkService(untouchedClient))
        {
            foreach (var unsafeUrl in new[]
                     {
                         "http://www.wikidata.org/wiki/Q42",
                         "https://www.wikidata.org.example/wiki/Q42",
                         "https://www.wikidata.org/wiki/Q42?action=raw",
                         "https://www.wikidata.org/wiki/P18",
                         "https://www.wikidata.org/wiki/Q42#P18",
                         "https://www.wikidata.org/wiki/Special:EntityData/Q42.json"
                     })
            {
                Check.Null(untouchedService.FetchAsync("artist", string.Empty, unsafeUrl)
                    .GetAwaiter().GetResult());
            }

            Check.Equal(0, untouchedHandler.Count);
        }

        // Claims without a usable file, or a redirect off Wikidata, yield no photo.
        var noFileHandler = new FakeHttpMessageHandler(_ => JsonText("""
            {
              "claims": {
                "P18": [
                  { "rank": "normal", "mainsnak": { "snaktype": "somevalue" } },
                  { "rank": "normal", "mainsnak": { "snaktype": "value", "datavalue": { "value": "../evil/Photo.png" } } },
                  { "rank": "normal", "mainsnak": { "snaktype": "value", "datavalue": { "value": { "id": "Q1" } } } }
                ]
              }
            }
            """));
        using (var noFileClient = new HttpClient(noFileHandler))
        using (var noFileService = new ArtistArtworkService(noFileClient))
        {
            Check.Null(noFileService.FetchAsync("artist-nofile", string.Empty, "https://www.wikidata.org/wiki/Q42")
                .GetAwaiter().GetResult());
            Check.Equal(1, noFileHandler.Count);
        }

        var redirectHandler = new FakeHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri("https://evil.example/w/api.php");
            return response;
        });
        using (var redirectClient = new HttpClient(redirectHandler))
        using (var redirectService = new ArtistArtworkService(redirectClient))
        {
            Check.Null(redirectService.FetchAsync("artist-redirect", string.Empty, "https://www.wikidata.org/wiki/Q42")
                .GetAwaiter().GetResult());
            Check.Equal(1, redirectHandler.Count);
        }
    }

    public static void ParsesWikidataInputsSafely()
    {
        Check.Equal("Q42", ArtistArtworkService.ParseWikidataEntityId(" https://www.wikidata.org/wiki/Q42 "));
        Check.Equal("Q42", ArtistArtworkService.ParseWikidataEntityId("https://www.wikidata.org/entity/Q42"));
        Check.Equal(string.Empty, ArtistArtworkService.ParseWikidataEntityId("https://www.wikidata.org/wiki/Q0"));
        Check.Equal(string.Empty, ArtistArtworkService.ParseWikidataEntityId("https://www.wikidata.org/wiki/q42"));
        Check.Equal(string.Empty, ArtistArtworkService.ParseWikidataEntityId("https://www.wikidata.org:8443/wiki/Q42"));
        Check.Equal(string.Empty, ArtistArtworkService.ParseWikidataEntityId("https://user@www.wikidata.org/wiki/Q42"));
        Check.Equal(string.Empty, ArtistArtworkService.ParseWikidataEntityId(null));

        Check.Equal(
            "https://commons.wikimedia.org/wiki/File:A_%26_B_%28live%29.jpg",
            ArtistArtworkService.SelectWikidataImagePageUrl(Encoding.UTF8.GetBytes("""
                {"claims":{"P18":[{"rank":"normal","mainsnak":{"snaktype":"value","datavalue":{"value":" A & B (live).jpg "}}}]}}
                """)));
        Check.Equal(string.Empty, ArtistArtworkService.SelectWikidataImagePageUrl(Encoding.UTF8.GetBytes("{}")));
        Check.Equal(string.Empty, ArtistArtworkService.SelectWikidataImagePageUrl(Encoding.UTF8.GetBytes("""
            {"claims":{"P18":[null,{"rank":"deprecated","mainsnak":{"snaktype":"value","datavalue":{"value":"Old.jpg"}}}]}}
            """)));
        Check.Equal(string.Empty, ArtistArtworkService.SelectWikidataImagePageUrl(Encoding.UTF8.GetBytes("""
            {"claims":{"P18":[{"rank":"normal","mainsnak":{"snaktype":"value","datavalue":{"value":"Photo.jpg#frag"}}}]}}
            """)));
        Check.Throws<System.Text.Json.JsonException>(() =>
            ArtistArtworkService.SelectWikidataImagePageUrl(Encoding.UTF8.GetBytes("not json")));
    }

    private static HttpResponseMessage CommonsMetadata(string thumbnailUrl)
    {
        return Json(new
        {
            query = new
            {
                pages = new[]
                {
                    new
                    {
                        imageinfo = new[]
                        {
                            new
                            {
                                thumburl = thumbnailUrl,
                                thumbwidth = 2,
                                thumbheight = 1,
                                mime = "image/png",
                                thumbmime = "image/png",
                                extmetadata = new Dictionary<string, object>
                                {
                                    ["Artist"] = new { value = "<b>Jane &amp; Doe</b>" },
                                    ["Credit"] = new { value = "Alternate credit" },
                                    ["LicenseShortName"] = new { value = "CC BY-SA 4.0" },
                                    ["LicenseUrl"] = new { value = "https://creativecommons.org/licenses/by-sa/4.0/" }
                                }
                            }
                        }
                    }
                }
            }
        });
    }

    public static void ResolvesGalleryAndFiltersCategoryPhotos()
    {
        Check.True(ArtistArtworkService.IsLikelyArtistCategoryPhoto("Artist_live_2023.jpg", "image/jpeg", 512, 340));
        Check.True(ArtistArtworkService.IsLikelyArtistCategoryPhoto("Concert_wide.jpg", "image/jpeg", 512, 224));
        Check.False(ArtistArtworkService.IsLikelyArtistCategoryPhoto("Artist_logo.svg", "image/svg+xml", 512, 512));
        Check.False(ArtistArtworkService.IsLikelyArtistCategoryPhoto("Artist_logo.png", "image/png", 512, 512));
        Check.False(ArtistArtworkService.IsLikelyArtistCategoryPhoto("Signature.jpg", "image/jpeg", 512, 300));
        Check.False(ArtistArtworkService.IsLikelyArtistCategoryPhoto("Tiny_icon.png", "image/png", 64, 64));
        Check.False(ArtistArtworkService.IsLikelyArtistCategoryPhoto("Wide_banner.jpg", "image/jpeg", 512, 120));

        var png1 = Png(2, 2, [10, 20, 30, 255, 10, 20, 30, 255, 10, 20, 30, 255, 10, 20, 30, 255]);
        var png2 = Png(2, 2, [40, 50, 60, 255, 40, 50, 60, 255, 40, 50, 60, 255, 40, 50, 60, 255]);
        var pngLarge = Png(3, 2, [90, 90, 90, 255, 90, 90, 90, 255, 90, 90, 90, 255, 90, 90, 90, 255, 90, 90, 90, 255, 90, 90, 90, 255]);
        var handler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            var query = Uri.UnescapeDataString(uri.Query);
            if (uri.Host.Equals("commons.wikimedia.org", StringComparison.OrdinalIgnoreCase))
            {
                if (query.Contains("generator=categorymembers", StringComparison.Ordinal))
                {
                    return Json(new
                    {
                        query = new
                        {
                            pages = new object[]
                            {
                                new
                                {
                                    title = "File:Band_Logo.svg",
                                    imageinfo = new[]
                                    {
                                        new
                                        {
                                            thumburl = "https://upload.wikimedia.org/logo.png",
                                            thumbwidth = 512,
                                            thumbheight = 512,
                                            mime = "image/svg+xml",
                                            thumbmime = "image/png"
                                        }
                                    }
                                },
                                new
                                {
                                    title = "File:Artist_Concert_2022.png",
                                    imageinfo = new[]
                                    {
                                        new
                                        {
                                            thumburl = "https://upload.wikimedia.org/concert.png",
                                            thumbwidth = 512,
                                            thumbheight = 384,
                                            mime = "image/png",
                                            thumbmime = "image/png",
                                            extmetadata = new Dictionary<string, object>
                                            {
                                                ["Artist"] = new { value = "Photographer B" },
                                                ["LicenseShortName"] = new { value = "CC BY 4.0" }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    });
                }

                if (query.Contains("iiurlwidth=1024", StringComparison.Ordinal))
                {
                    return CommonsMetadata("https://thumb.wikimedia.org/large.png");
                }

                return CommonsMetadata("https://upload.wikimedia.org/primary.png");
            }

            byte[] bytes = uri.AbsolutePath switch
            {
                "/primary.png" => png1,
                "/concert.png" => png2,
                "/large.png" => pngLarge,
                _ => throw new InvalidOperationException("Unexpected image URI: " + uri)
            };
            var response = Bytes(bytes);
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            return response;
        });

        using var client = new HttpClient(handler);
        using var service = new ArtistArtworkService(client);

        var gallery = service.FetchGalleryAsync(
                "artist-gal",
                ["https://commons.wikimedia.org/wiki/File:Primary.png"],
                string.Empty,
                commonsCategory: "Example Band",
                maxPhotos: 4)
            .GetAwaiter()
            .GetResult();

        Check.Equal(2, gallery.Count);
        Check.Equal("https://commons.wikimedia.org/wiki/File:Primary.png", gallery[0].SourcePageUrl);
        Check.Equal("https://commons.wikimedia.org/wiki/File:Artist_Concert_2022.png", gallery[1].SourcePageUrl);
        Check.Equal("Photographer B", gallery[1].Attribution);

        // Cached gallery returns without extra HTTP requests.
        var countBefore = handler.Count;
        var cachedGallery = service.FetchGalleryAsync(
                "artist-gal",
                ["https://commons.wikimedia.org/wiki/File:Primary.png"],
                string.Empty,
                commonsCategory: "Example Band",
                maxPhotos: 4)
            .GetAwaiter()
            .GetResult();
        Check.Equal(2, cachedGallery.Count);
        Check.Equal(countBefore, handler.Count);

        var large = service.FetchLargePreviewAsync("https://commons.wikimedia.org/wiki/File:Primary.png")
            .GetAwaiter()
            .GetResult();
        Check.NotNull(large);
        Check.Sequence(pngLarge, large!);
        Check.Null(service.FetchLargePreviewAsync("https://evil.example/wiki/File:Primary.png").GetAwaiter().GetResult());
    }
}

static class WikimediaSummaryServiceTests
{
    public static void FetchesWikipediaAndWikidataSummariesSafely()
    {
        var handler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("www.wikidata.org", StringComparison.OrdinalIgnoreCase))
            {
                Check.Contains("action=wbgetentities", uri.Query);
                return JsonText("""
                    {
                      "entities": {
                        "Q185828": {
                          "labels": { "en": { "value": "Daft Punk" } },
                          "descriptions": { "en": { "value": "French electronic music duo" } },
                          "sitelinks": { "enwiki": { "title": "Daft Punk" } },
                          "claims": {
                            "P18": [
                              { "rank": "preferred", "mainsnak": { "snaktype": "value", "datavalue": { "value": "Daft Punk.jpg" } } }
                            ],
                            "P373": [
                              { "rank": "normal", "mainsnak": { "snaktype": "value", "datavalue": { "value": "Daft Punk" } } }
                            ]
                          }
                        }
                      }
                    }
                    """);
            }

            if (uri.Host.Equals("en.wikipedia.org", StringComparison.OrdinalIgnoreCase))
            {
                Check.Equal("/api/rest_v1/page/summary/Daft_Punk", uri.AbsolutePath);
                return JsonText("""
                    {
                      "type": "standard",
                      "title": "Daft Punk",
                      "description": "French electronic music duo",
                      "extract": "Daft Punk were a French electronic music duo formed in 1993 in Paris.",
                      "content_urls": {
                        "desktop": { "page": "https://en.wikipedia.org/wiki/Daft_Punk" }
                      }
                    }
                    """);
            }

            throw new InvalidOperationException("Unexpected URI: " + uri);
        });

        using var client = new HttpClient(handler);
        using var service = new WikimediaSummaryService(client);
        var summary = service.FetchSummaryAsync(string.Empty, "https://www.wikidata.org/wiki/Q185828")
            .GetAwaiter()
            .GetResult();

        Check.NotNull(summary);
        Check.Equal("Daft Punk", summary!.Title);
        Check.Equal("Wikipedia", summary.SourceName);
        Check.Contains("French electronic music duo", summary.Extract);
        Check.Equal("https://en.wikipedia.org/wiki/Daft_Punk", summary.PageUrl);
        Check.Equal("Daft Punk", summary.CommonsCategory);
        Check.Sequence(new[] { "https://commons.wikimedia.org/wiki/File:Daft_Punk.jpg" }, summary.WikidataImagePageUrls!);
        Check.Equal(2, handler.Count);

        // Cached on repeat calls.
        var cached = service.FetchSummaryAsync(string.Empty, "https://www.wikidata.org/wiki/Q185828")
            .GetAwaiter()
            .GetResult();
        Check.Same(summary, cached);
        Check.Equal(2, handler.Count);

        // Disambiguation pages are skipped, and untrusted hosts never issue requests.
        var disambigHandler = new FakeHttpMessageHandler(_ => JsonText("""
            { "type": "disambiguation", "title": "Closer", "extract": "Closer may refer to:" }
            """));
        using var disambigClient = new HttpClient(disambigHandler);
        using var disambigService = new WikimediaSummaryService(disambigClient);
        Check.Null(disambigService.FetchSummaryAsync("https://en.wikipedia.org/wiki/Closer", string.Empty).GetAwaiter().GetResult());
        Check.Null(disambigService.FetchSummaryAsync("https://evil.example/wiki/Closer", "http://www.wikidata.org/wiki/Q1").GetAwaiter().GetResult());
        Check.Equal(1, disambigHandler.Count);
    }
}

static class MusicInfoLinksTests
{
    public static void ValidatesUrlsAndLinksDescriptionEntitiesSafely()
    {
        Check.True(MusicInfoLinks.TryNormalizeExternalUri("https://musicbrainz.org/release/abc", out var valid));
        Check.Equal("https://musicbrainz.org/release/abc", valid.AbsoluteUri);
        Check.False(MusicInfoLinks.TryNormalizeExternalUri("http://musicbrainz.org/release/abc", out _));
        Check.False(MusicInfoLinks.TryNormalizeExternalUri("javascript:alert(1)", out _));
        Check.False(MusicInfoLinks.TryNormalizeExternalUri("file:///C:/Windows/win.ini", out _));
        Check.False(MusicInfoLinks.TryNormalizeExternalUri("https://user@musicbrainz.org/release/abc", out _));
        Check.False(MusicInfoLinks.TryNormalizeExternalUri("https://musicbrainz.org:8443/release/abc", out _));

        // Explicit MusicBrainz markup and bare HTTPS URLs.
        var markupSegments = MusicInfoLinks.ParseDescriptionSegments(
            "From [https://musicbrainz.org/release/rel-1|Discovery], see https://daftpunk.com/news.");
        Check.Equal(5, markupSegments.Count);
        Check.Equal("From ", markupSegments[0].Text);
        Check.Equal("Discovery", markupSegments[1].Text);
        Check.Equal("https://musicbrainz.org/release/rel-1", markupSegments[1].Url);
        Check.Equal(", see ", markupSegments[2].Text);
        Check.Equal("daftpunk.com", markupSegments[3].Text);
        Check.Equal("https://daftpunk.com/news", markupSegments[3].Url);
        Check.Equal(".", markupSegments[4].Text);

        // Known entity linking (album mention in bio, whole-word guard, once per URL, short/common word guard).
        var entities = new[]
        {
            new MusicInfoLinkedEntity("Random Access Memories", "https://musicbrainz.org/release/ram", "Open album"),
            new MusicInfoLinkedEntity("Live", "https://musicbrainz.org/release/live", "Ambiguous common word"),
            new MusicInfoLinkedEntity("In", "https://musicbrainz.org/release/in", "Too short")
        };
        var bioSegments = MusicInfoLinks.ParseDescriptionSegments(
            "Their fourth album Random Access Memories won Album of the Year. Random Access Memories was recorded live in Paris, and \"Live\" was also released.",
            entities);
        var linked = bioSegments.Where(segment => !string.IsNullOrEmpty(segment.Url)).ToArray();
        Check.Equal(2, linked.Length);
        Check.Equal("Random Access Memories", linked[0].Text);
        Check.Equal("https://musicbrainz.org/release/ram", linked[0].Url);
        // Unquoted "live" is skipped; quoted "Live" is safely linked.
        Check.Equal("Live", linked[1].Text);
        Check.Equal("https://musicbrainz.org/release/live", linked[1].Url);
    }
}

static class LastFmEnrichmentTests
{
    public static void FetchesOptionalEnrichmentsSafely()
    {
        using var temp = TempDir.Create();
        var settingsPath = Path.Combine(temp.Path, "settings.json");
        var settingsService = new AppSettingsService(settingsPath);

        // Unconfigured Last.fm must issue zero network requests.
        var untouchedHandler = new FakeHttpMessageHandler(_ =>
            throw new InvalidOperationException("Unconfigured Last.fm must not send requests."));
        using (var unconfiguredClient = new HttpClient(untouchedHandler))
        using (var unconfiguredService = new LastFmService(settingsService, unconfiguredClient))
        {
            Check.Null(unconfiguredService.GetTrackEnrichmentAsync("Daft Punk", "Digital Love").GetAwaiter().GetResult());
            Check.Null(unconfiguredService.GetArtistEnrichmentAsync("Daft Punk").GetAwaiter().GetResult());
            Check.Null(unconfiguredService.GetAlbumEnrichmentAsync("Daft Punk", "Discovery").GetAwaiter().GetResult());
            Check.Equal(0, untouchedHandler.Count);
        }

        settingsService.Save(new AppSettings
        {
            LastFm = new LastFmCredentials
            {
                Enabled = true,
                ApiKey = "valid-key",
                Username = "listener"
            }
        });

        var handler = new FakeHttpMessageHandler(request =>
        {
            var query = Uri.UnescapeDataString(request.RequestUri!.Query);
            if (query.Contains("method=track.getInfo", StringComparison.Ordinal))
            {
                return JsonText("""
                    {
                      "track": {
                        "name": "Digital Love",
                        "url": "https://www.last.fm/music/Daft+Punk/_/Digital+Love",
                        "listeners": "950000",
                        "playcount": "8200000",
                        "userplaycount": "42",
                        "artist": { "name": "Daft Punk" },
                        "toptags": { "tag": [{ "name": "electronic" }, { "name": "french house" }] },
                        "wiki": { "summary": "A track from Discovery. <a href=\"https://www.last.fm/music/Daft+Punk/_/Digital+Love\">Read more on Last.fm</a>." }
                      }
                    }
                    """);
            }

            if (query.Contains("method=artist.getInfo", StringComparison.Ordinal))
            {
                return JsonText("""
                    {
                      "artist": {
                        "name": "Daft Punk",
                        "url": "https://www.last.fm/music/Daft+Punk",
                        "stats": { "listeners": "4100000", "playcount": "250000000", "userplaycount": "300" },
                        "similar": {
                          "artist": [
                            { "name": "Justice", "url": "https://www.last.fm/music/Justice" }
                          ]
                        },
                        "tags": { "tag": [{ "name": "electronic" }] },
                        "bio": { "summary": "French duo. <a href=\"https://www.last.fm/music/Daft+Punk\">Read more on Last.fm</a>" }
                      }
                    }
                    """);
            }

            return JsonText("""
                {
                  "album": {
                    "name": "Discovery",
                    "artist": "Daft Punk",
                    "url": "https://www.last.fm/music/Daft+Punk/Discovery",
                    "listeners": "2100000",
                    "playcount": "65000000",
                    "userplaycount": "120",
                    "tags": { "tag": [{ "name": "house" }] },
                    "wiki": { "summary": "Second studio album." }
                  }
                }
                """);
        });

        using var client = new HttpClient(handler);
        using var service = new LastFmService(settingsService, client);

        var track = service.GetTrackEnrichmentAsync("Daft Punk", "Digital Love").GetAwaiter().GetResult();
        Check.NotNull(track);
        Check.Equal(950000L, track!.Listeners);
        Check.Equal(8200000L, track.PlayCount);
        Check.Equal(42L, track.UserPlayCount!.Value);
        Check.Equal("A track from Discovery.", track.Summary);
        Check.Sequence(new[] { "electronic", "french house" }, track.Tags);

        var artist = service.GetArtistEnrichmentAsync("Daft Punk").GetAwaiter().GetResult();
        Check.NotNull(artist);
        Check.Equal(4100000L, artist!.Listeners);
        Check.Equal("French duo.", artist.Summary);
        Check.Equal(1, artist.SimilarArtists.Count);
        Check.Equal("Justice", artist.SimilarArtists[0].Name);

        var album = service.GetAlbumEnrichmentAsync("Daft Punk", "Discovery").GetAwaiter().GetResult();
        Check.NotNull(album);
        Check.Equal(2100000L, album!.Listeners);
        Check.Equal("Second studio album.", album.Summary);
        Check.Equal(3, handler.Count);
    }
}

static class ArtworkDiagnosticsTests
{
    public static void WritesAndRotatesBoundedLog()
    {
        using var temp = TempDir.Create();
        var logPath = Path.Combine(temp.Path, "logs", "artwork.log");
        var diagnostics = new Mystral.Services.FileArtworkDiagnostics(logPath);

        diagnostics.RecordArtworkFailure(
            "cover-indexed", "rel-1", "coverartarchive.org", System.Net.HttpStatusCode.ServiceUnavailable, "HttpRequestException");
        Check.True(File.Exists(logPath));
        var contents = File.ReadAllText(logPath);
        Check.Contains("stage=cover-indexed", contents);
        Check.Contains("release=rel-1", contents);
        Check.Contains("host=coverartarchive.org", contents);
        Check.Contains("status=503", contents);
        Check.Contains("error=HttpRequestException", contents);

        // Pre-fill beyond the 1 MB cap so the next write rotates into artwork.log.1.
        File.WriteAllText(logPath, new string('x', (1024 * 1024) + 16));
        diagnostics.RecordArtworkFailure("disc", null, null, null, "IOException");
        Check.True(File.Exists(logPath + ".1"));
        Check.True(new FileInfo(logPath).Length < 1024 * 1024);
        Check.Contains("stage=disc", File.ReadAllText(logPath));

        // A directory that cannot be created (a file sits where the folder should be)
        // must be swallowed, never thrown into the fetch path.
        var blocker = Path.Combine(temp.Path, "blocker");
        File.WriteAllText(blocker, "x");
        var badDiagnostics = new Mystral.Services.FileArtworkDiagnostics(Path.Combine(blocker, "artwork.log"));
        badDiagnostics.RecordArtworkFailure("cover-indexed", null, null, null, "Exception");
    }
}

static class GitHubReleaseLinksTests
{
    public static void BuildsSafeCompareUris()
    {
        var stableCompare = GitHubReleaseLinks.CreateCompareUri(
            " v2.1.0 ",
            "2.1.1");
        Check.NotNull(stableCompare);
        Check.Equal(
            "https://github.com/ponkis/mystral/compare/v2.1.0...v2.1.1",
            stableCompare!.AbsoluteUri);

        var prereleaseCompare = GitHubReleaseLinks.CreateCompareUri(
            "2.2.0-beta.2",
            "v2.2.0-beta.10");
        Check.NotNull(prereleaseCompare);
        Check.Equal(
            "https://github.com/ponkis/mystral/compare/v2.2.0-beta.2...v2.2.0-beta.10",
            prereleaseCompare!.AbsoluteUri);

        var stablePromotionCompare = GitHubReleaseLinks.CreateCompareUri(
            "2.2.0-rc.1",
            "2.2.0");
        Check.NotNull(stablePromotionCompare);
        Check.Equal(
            "https://github.com/ponkis/mystral/compare/v2.2.0-rc.1...v2.2.0",
            stablePromotionCompare!.AbsoluteUri);

        Check.Null(GitHubReleaseLinks.CreateCompareUri("2.1.0-dev", "2.1.1"));
        Check.Null(GitHubReleaseLinks.CreateCompareUri("2.1.0", "2.1.1-dev"));
        Check.Null(GitHubReleaseLinks.CreateCompareUri("2.1.0", "not a version"));
        Check.Null(GitHubReleaseLinks.CreateCompareUri("2.1.0", "2.1.0/../../main"));
        Check.Null(GitHubReleaseLinks.CreateCompareUri("v2.1.0", "2.1.0"));
        Check.Null(GitHubReleaseLinks.CreateCompareUri("2.1.1", "2.1.0"));
        Check.Null(GitHubReleaseLinks.CreateCompareUri("2.2.0", "2.2.0-rc.1"));
    }
}

static class UpdateDownloadTests
{
    public static void FailureStates()
    {
        var offline = UpdateFailure.Describe(UpdateStage.Check, new HttpRequestException("private URL"));
        Check.Equal("UpdateCheckFailed", offline.TitleKey);
        Check.Equal("UpdateCheckConnection", offline.DetailKey);
        Check.True(offline.Warning);
        var timeout = UpdateFailure.Describe(UpdateStage.Download, new TaskCanceledException());
        Check.Equal("UpdateDownloadFailed", timeout.TitleKey);
        Check.Equal("UpdateTimeout", timeout.DetailKey);
        Check.Equal("UpdateDiskFull", UpdateFailure.Describe(UpdateStage.Download,
            new IOException("no space", unchecked((int)0x80070070))).DetailKey);
        Check.Equal("UpdateAccessDenied", UpdateFailure.Describe(UpdateStage.Download, new UnauthorizedAccessException()).DetailKey);
        Check.Equal("UpdateInvalidRelease", UpdateFailure.Describe(UpdateStage.Check, new JsonException()).DetailKey);
        var invalid = UpdateFailure.Describe(UpdateStage.Install, new InvalidDataException());
        Check.Equal("UpdateRejected", invalid.TitleKey);
        Check.False(invalid.Warning);
        var canceled = UpdateFailure.Describe(UpdateStage.Install, new System.ComponentModel.Win32Exception(1223));
        Check.Equal("UpdatePostponed", canceled.TitleKey);
        Check.Equal("InstallFromAbout", canceled.DetailKey);
        Check.Equal("UpdateInstallFailed", UpdateFailure.Describe(UpdateStage.Install, new IOException()).TitleKey);
        foreach (var icon in new[] { invalid.IconPath, canceled.IconPath, "Resources/Images/UpdateAvailable.ico" })
            Check.NotNull(IconImageSource.LoadBestFrame(icon));
    }

    public static void AutomaticUpdates()
    {
        var settings = JsonSerializer.Deserialize<BehaviorSettings>("{}")!;
        Check.True(settings.NotifyServiceRecovery && AppUpdateService.AutoInstall(settings));
        Check.False(AppUpdateService.AutoInstall(settings with { CheckForUpdatesOnStartup = false }));
        Check.False(AppUpdateService.AutoInstall(settings with { AutoDownloadUpdates = false }));
        Check.False(AppUpdateService.AutoInstall(settings with { InstallUpdatesOnLaunch = false }));
        Check.Contains("/MYSTRALRESTART=tray", AppUpdateService.InstallerArguments(installed: true, tray: true));
        Check.Contains("/MYSTRALRESTART=player", AppUpdateService.InstallerArguments(installed: true, tray: false));
        Check.Equal("", AppUpdateService.InstallerArguments(installed: false, tray: true));
        Check.False(AppUpdateService.IsNewerRelease("v4.2.0", "4.2.0"));
        Check.True(AppUpdateService.IsNewerRelease("v4.2.0", "4.2.0-dev"));

        using var temp = TempDir.Create();
        var service = new AppUpdateService(temp.Path);
        var data = new byte[] { 1, 2, 3 };
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
        const string name = "Mystral-99.0.0-win-x64-setup.exe";
        const string url = "https://github.com/ponkis/mystral/releases/download/v99.0.0/" + name;
        UpdateRelease Parse(string link, string digest) => AppUpdateService.ParseRelease(JsonSerializer.SerializeToElement(new
        {
            tag_name = "v99.0.0",
            assets = new[] { new { name, browser_download_url = link, size = data.Length, digest } }
        }))!;
        Check.Throws<InvalidDataException>(() => Parse("https://example.test/" + name, "sha256:" + hash));
        Check.Throws<InvalidDataException>(() => Parse(url, ""));
        var update = Parse(url, "sha256:" + hash);
        using var client = new HttpClient(new FakeHttpMessageHandler(_ => Samples.Bytes(data)));
        using var cancel = new CancellationTokenSource();
        Check.Throws<OperationCanceledException>(() => service.StageAsync(client, update,
            (_, _) => cancel.Cancel(), cancel.Token).GetAwaiter().GetResult());
        Check.Throws<InvalidDataException>(() => service.StageAsync(client, update with { Sha256 = new string('0', 64) },
            (_, _) => { }, CancellationToken.None).GetAwaiter().GetResult());
        Check.False(Directory.EnumerateFiles(temp.Path).Any());
        service.StageAsync(client, update, (_, _) => { }, CancellationToken.None).GetAwaiter().GetResult();
        var restarted = new AppUpdateService(temp.Path);
        Check.Equal(update, restarted.Pending());
        File.WriteAllBytes(Path.Combine(temp.Path, "MystralSetup.exe"), [1]);
        Check.Null(restarted.Pending(out var failure));
        Check.True(failure is InvalidDataException);
        Check.Null(restarted.Pending(out failure));
        Check.Null(failure);
        service.StageAsync(client, update, (_, _) => { }, CancellationToken.None).GetAwaiter().GetResult();
        File.WriteAllBytes(Path.Combine(temp.Path, "MystralSetup.exe"), [3, 2, 1]);
        Check.Throws<InvalidDataException>(() => restarted.Launch(update, tray: true));
        Check.True(restarted.Pending() is null);
    }

    public static void LastFmRecovery()
    {
        using var temp = TempDir.Create();
        var settings = new AppSettingsService(Path.Combine(temp.Path, "settings.json"), new MemorySecureCredentialStore());
        var offline = false;
        using var client = new HttpClient(new FakeHttpMessageHandler(_ => offline
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"user":{}}""") }));
        using var service = new LastFmService(settings, client);
        var recovered = 0;
        service.BackOnline += (_, _) => recovered++;
        void Probe() => service.ValidateCredentialsAsync(new LastFmCredentials
            { Enabled = true, ApiKey = "key", Username = "user" }).GetAwaiter().GetResult();
        Probe();
        offline = true;
        Probe();
        Probe();
        Check.Equal(0, recovered);
        offline = false;
        Probe();
        Probe();
        Check.Equal(1, recovered);
    }

    public static void ValidatesInterruptedDownloadsAndFailureMessages()
    {
        using var temp = TempDir.Create();
        var updates = new AppUpdateService(temp.Path);
        var expectedPath = Path.Combine(temp.Path, "MystralSetup.partial");
        var response = Samples.Bytes([1, 2, 3]);
        response.Content.Headers.ContentLength = 10;
        using var client = new HttpClient(new FakeHttpMessageHandler(_ => response));

        IOException? interrupted = null;
        try
        {
            updates.StageAsync(
                    client,
                    new UpdateRelease("99.0.0", "https://example.test/update.exe", 10, ""),
                    (_, _) => { },
                    CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        }
        catch (IOException ex)
        {
            interrupted = ex;
        }

        Check.NotNull(interrupted);
        Check.Contains("connection closed", interrupted!.Message);
        Check.False(File.Exists(expectedPath));
        Check.Equal(
            "The download timed out.",
            AppUpdateService.DescribeUpdateDownloadFailure(new TaskCanceledException()));
        Check.Equal(
            "connection reset by peer",
            AppUpdateService.DescribeUpdateDownloadFailure(
                new HttpRequestException("Request failed.", new IOException("connection reset by peer"))));
    }
}

static class BurnLyricsFetchTests
{
    public static void ReplacesDefinitiveResultsAndPreservesFailures()
    {
        var plain = BurningWindow.CreateFetchedLyricsReplacement(
            LyricsResult.Plain(["New plain line"], sourceText: "New plain line"));
        Check.True(plain.ShouldReplace);
        Check.Equal("New plain line", plain.Unsynchronized);
        Check.Equal(string.Empty, plain.Synchronized);

        var synced = BurningWindow.CreateFetchedLyricsReplacement(
            LyricsResult.Synced([new LyricLine(TimeSpan.FromSeconds(1.25), "New synced line")]));
        Check.True(synced.ShouldReplace);
        Check.Equal(string.Empty, synced.Unsynchronized);
        Check.Equal("[00:01.25]New synced line", synced.Synchronized);

        var notFound = BurningWindow.CreateFetchedLyricsReplacement(LyricsResult.NotFound);
        Check.True(notFound.ShouldReplace);
        Check.Equal(string.Empty, notFound.Unsynchronized);
        Check.Equal(string.Empty, notFound.Synchronized);

        var instrumental = BurningWindow.CreateFetchedLyricsReplacement(LyricsResult.Instrumental);
        Check.True(instrumental.ShouldReplace);
        Check.Equal(string.Empty, instrumental.Unsynchronized);
        Check.Equal(string.Empty, instrumental.Synchronized);

        var failed = BurningWindow.CreateFetchedLyricsReplacement(LyricsResult.Error("Unavailable"));
        Check.False(failed.ShouldReplace);
    }
}

static class BurnMetadataValidationTests
{
    public static void ValidatesFieldsAndSuggestedFileNames()
    {
        var draft = new BurnTrackDraft
        {
            SourcePath = @"C:\Music\original.flac",
            Title = new string('T', BurnTrackDraft.MaxTitleLength),
            Artist = new string('A', BurnTrackDraft.MaxArtistLength),
            Album = new string('L', BurnTrackDraft.MaxAlbumLength),
            Genre = new string('G', BurnTrackDraft.MaxGenreLength),
            Year = "2026",
            TrackNumber = "9998",
            TrackTotal = "9999"
        };

        AudioTagService.ValidateDraft(draft);

        draft.Title += "x";
        Check.Throws<InvalidDataException>(() => AudioTagService.ValidateDraft(draft));
        draft.Title = "AC/DC: Live?";

        draft.Artist += "x";
        Check.Throws<InvalidDataException>(() => AudioTagService.ValidateDraft(draft));
        draft.Artist = "Artist";

        draft.Album += "x";
        Check.Throws<InvalidDataException>(() => AudioTagService.ValidateDraft(draft));
        draft.Album = "Album";

        draft.Genre += "x";
        Check.Throws<InvalidDataException>(() => AudioTagService.ValidateDraft(draft));
        draft.Genre = "Genre";

        draft.Year = "20A6";
        Check.Throws<InvalidDataException>(() => AudioTagService.ValidateDraft(draft));
        draft.Year = "2026";

        draft.TrackNumber = "seven";
        Check.Throws<InvalidDataException>(() => AudioTagService.ValidateDraft(draft));
        draft.TrackNumber = "0";
        Check.Throws<InvalidDataException>(() => AudioTagService.ValidateDraft(draft));
        draft.TrackNumber = "12";
        draft.TrackTotal = "11";
        Check.Throws<InvalidDataException>(() => AudioTagService.ValidateDraft(draft));

        draft.TrackNumber = "7";
        draft.TrackTotal = "12";
        AudioTagService.ValidateDraft(draft);

        draft.SynchronizedLyrics = "A line without an LRC timestamp";
        Check.Throws<InvalidDataException>(() => AudioTagService.ValidateDraft(draft));
        draft.SynchronizedLyrics = "[00:01.25]A timestamped line";
        AudioTagService.ValidateDraft(draft);
        draft.SynchronizedLyrics = string.Empty;

        draft.UnsynchronizedLyrics = new string('L', BurnTrackDraft.MaxLyricsLength + 1);
        Check.Throws<InvalidDataException>(() => AudioTagService.ValidateDraft(draft));
        draft.UnsynchronizedLyrics = string.Empty;

        Check.Equal("AC_DC_ Live_.flac", AudioTagService.CreateSuggestedOutputFileName(draft));

        draft.Title = "CON";
        Check.Equal("_CON.flac", AudioTagService.CreateSuggestedOutputFileName(draft));
        draft.Title = "  ...  ";
        Check.Equal("Untitled.flac", AudioTagService.CreateSuggestedOutputFileName(draft));
        draft.Title = new string('x', 300);
        var boundedName = AudioTagService.CreateSuggestedOutputFileName(draft);
        Check.Equal(255, boundedName.Length);
        Check.True(boundedName.EndsWith(".flac", StringComparison.OrdinalIgnoreCase));
    }
}

static class AudioTagServiceTests
{
    public static void MergesLookup()
    {
        var track = new BurnTrackDraft { SourcePath = "a.wav", Title = "My title", UnsynchronizedLyrics = "Keep", TrackNumber = "2" };
        var data = new MusicBrainzTrackData("New title", "Artist", "", "", "Album", "5", "9", null, null);
        BurningWindow.MergeLookup(track, data, LyricsResult.NotFound, null, null, false, true);
        Check.Equal("My title", track.Title);
        Check.Equal("Artist", track.Artist);
        Check.Equal("Keep", track.UnsynchronizedLyrics);
        BurningWindow.MergeLookup(track, data, LyricsResult.NotFound, null, null, true, true);
        Check.Equal("New title", track.Title);
        Check.Equal("Keep", track.UnsynchronizedLyrics);
        Check.Equal("2", track.TrackNumber);
        Check.False(new BehaviorSettings().AutomaticallyFetchBurnData);
        Check.False(new BehaviorSettings().OverwriteBurnData);
    }

    public static void CropsCovers()
    {
        var pixels = new byte[4 * 4 * 4];
        for (int i = 4; i < 12; i++)
        {
            pixels[4 * i] = (byte)i;
            pixels[4 * i + 3] = 255;
        }
        var padded = Png(4, 4, pixels);
        var input = ImageArtworkLoader.Load(padded, default);
        var cropped = Task.Run(() => ImageArtworkLoader.CropCover(input)).GetAwaiter().GetResult();
        Check.True(cropped.Preview.IsFrozen);
        Check.Equal(2, cropped.Preview.PixelWidth);
        Check.Equal(2, cropped.Preview.PixelHeight);
        var output = new byte[16];
        cropped.Preview.CopyPixels(output, 8, 0);
        Check.Sequence(new byte[] { 5, 6, 9, 10 }, new[] { output[0], output[4], output[8], output[12] });
        Check.True(ReferenceEquals(cropped, ImageArtworkLoader.CropCover(cropped)));
        var portrait = ImageArtworkLoader.Load(Png(2, 4, Enumerable.Repeat((byte)255, 32).ToArray()), default);
        Check.Equal(2, ImageArtworkLoader.CropCover(portrait).Preview.PixelHeight);

        using var temp = TempDir.Create();
        var source = Path.Combine(temp.Path, "padded.wav");
        var copy = Path.Combine(temp.Path, "square.wav");
        File.WriteAllBytes(source, PcmWave(TimeSpan.FromSeconds(1)));
        var native = new ATL.Track(source);
        native.EmbeddedPictures.Add(ATL.PictureInfo.fromBinaryData(padded, ATL.PictureInfo.PIC_TYPE.Front));
        Check.True(native.Save());
        var tags = new AudioTagService();
        var draft = tags.ReadAsync(source).GetAwaiter().GetResult();
        Check.True(draft.CoverArtworkWasCropped);
        tags.SaveCopyAsync(draft, copy).GetAwaiter().GetResult();
        Check.Sequence(padded, new ATL.Track(source).EmbeddedPictures[0].PictureData);
        var saved = ImageArtworkLoader.Load(new ATL.Track(copy).EmbeddedPictures[0].PictureData, default);
        Check.Equal(2, saved.Preview.PixelWidth);
        Check.Equal(2, saved.Preview.PixelHeight);
    }

    public static void EditsDisc()
    {
        using var temp = TempDir.Create();
        var settings = new AppSettingsService(Path.Combine(temp.Path, "settings.json"), new MemorySecureCredentialStore());
        using var globe = new GlobeConnectionService(settings);
        var tracks = Enumerable.Range(1, 12).Select(n => new BurnTrackDraft
        {
            SourcePath = $"track{n}.wav", Title = $"Moonlit road {n}", TrackNumber = n.ToString(),
            Artist = "Eileen", Album = "Silver skies", Rating = n % 6, Duration = TimeSpan.FromSeconds(175 + n)
        }).ToArray();
        var window = new BurningWindow(tracks[0], new BurnDisc(tracks), new AudioTagService(), new ImageArtworkLoader(), settings, globe);
        var list = (Wpf.DataGrid)window.FindName("TrackList");
        var album = (System.Windows.Controls.TextBox)window.FindName("AlbumBox");
        album.Text = "September";
        Check.True(tracks.All(t => t.Album == "September"));
        Check.Equal("September", ((MarqueeText)window.FindName("DiscName")).Text);
        Check.Equal("Eileen", ((MarqueeText)window.FindName("DiscArtist")).Text);
        list.SelectedIndex = 1;
        var title = (System.Windows.Controls.TextBox)window.FindName("TitleBox");
        title.Text = "New title";
        list.SelectedIndex = 2;
        Check.Equal("New title", tracks[1].Title);
        var artwork = (System.Windows.Controls.TabItem)window.FindName("ArtworkTab");
        var jewel = (JewelCasePreview)window.FindName("JewelPreview");
        Check.False(artwork.IsEnabled);
        Check.False(jewel.IsEnabled);
        var allow = (System.Windows.Controls.CheckBox)window.FindName("IndividualArtwork");
        allow.IsChecked = true;
        allow.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check.True(artwork.IsEnabled);
        Check.True(jewel.IsEnabled);
        Check.True(new AppSettingsService(Path.Combine(temp.Path, "settings.json"),
            new MemorySecureCredentialStore()).Settings.Behavior.AllowIndividualBurnArtwork);
        allow.IsChecked = false;
        allow.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        var editCd = (System.Windows.Controls.Button)window.FindName("DiscButton");
        editCd.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check.True(artwork.IsEnabled);
        artwork.IsSelected = true;
        list.SelectedIndex = 1;
        Check.False(artwork.IsSelected);
        Check.False(artwork.IsEnabled);
        Check.Equal("New title", title.Text);
        Check.False(list.AllowDrop);
        var position = (Wpf.ComboBox)window.FindName("TrackPosition");
        var root = (System.Windows.FrameworkElement)window.Content;
        var splitter = (Wpf.GridSplitter)window.FindName("PaneSplitter");
        var size = new System.Windows.Size(window.Width, window.Height);
        root.Measure(size);
        root.Arrange(new System.Windows.Rect(size));
        root.UpdateLayout();
        static T? FindVisual<T>(System.Windows.DependencyObject element, Predicate<T>? match = null)
            where T : System.Windows.DependencyObject
        {
            if (element is T target && (match == null || match(target))) return target;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                if (FindVisual(VisualTreeHelper.GetChild(element, i), match) is { } child) return child;
            }
            return null;
        }

        var number = FindVisual<Wpf.Primitives.DataGridColumnHeader>(list, h => h.Column == list.Columns[0])!;
        var menu = number.ContextMenu;
        menu.PlacementTarget = number;
        menu.RaiseEvent(new System.Windows.RoutedEventArgs(Wpf.ContextMenu.OpenedEvent));
        static void ClickItem(Wpf.MenuItem item) =>
            item.RaiseEvent(new System.Windows.RoutedEventArgs(Wpf.MenuItem.ClickEvent));
        var commands = menu.Items.OfType<Wpf.MenuItem>().ToArray();
        Check.Equal("Sort by '#'", commands[0].Header);
        ClickItem(commands[0]);
        Check.Equal("2", tracks[1].TrackNumber);
        Check.Equal(10, list.SelectedIndex);
        var genre = list.Columns.Single(c => Equals(c.Header, "Genre"));
        var showGenre = commands[1].Items.OfType<Wpf.MenuItem>()
            .Single(item => Equals(item.Header, genre.Header));
        Check.False(showGenre.IsChecked);
        showGenre.IsChecked = true;
        ClickItem(showGenre);
        Check.Equal(System.Windows.Visibility.Visible, genre.Visibility);
        genre.DisplayIndex = 0;
        genre.Width = 220;
        ClickItem(commands[2]);
        Check.Equal(System.Windows.Visibility.Collapsed, genre.Visibility);
        Check.Equal(list.Columns.IndexOf(genre), genre.DisplayIndex);
        Check.Equal(100d, genre.Width.Value);
        Check.Equal(10, list.SelectedIndex);
        position.SelectedIndex = 0;
        Check.Equal("1", tracks[1].TrackNumber);
        Check.Equal("2", tracks[0].TrackNumber);
        Check.Equal("New title", title.Text);
        Check.Equal(0, list.SelectedIndex);
        position.SelectedIndex = 1;
        Check.Equal("2", tracks[1].TrackNumber);
        Check.Equal(1, list.SelectedIndex);
        root.UpdateLayout();

        var stars = (WmpStarRating)window.FindName("PreviewStars");
        var rowStars = FindVisual<WmpStarRating>(list.ItemContainerGenerator.ContainerFromIndex(0))!;
        Check.Equal(1, rowStars.UserRating);
        rowStars.SimulateHover(4);
        Check.Equal(WmpStarSpriteState.HoverFilled, rowStars.GetDisplayedState(4));
        Check.Equal(WmpStarSpriteState.HoverOutline, rowStars.GetDisplayedState(5));
        rowStars.SimulateClick(4);
        Check.Equal(4, tracks[0].Rating);
        Check.Equal(2, tracks[1].Rating);
        Check.Equal(4, stars.UserRating);
        Check.Equal(4, ((WmpStarRating)window.FindName("TrackStars")).UserRating);
        rowStars.SimulateClick(4);
        Check.Equal(0, tracks[0].Rating);
        stars.SimulateClick(5);
        Check.Equal(5, rowStars.UserRating);

        var tabs = (System.Windows.Controls.TabControl)window.FindName("EditorTabs");
        var panes = (System.Windows.Controls.Grid)splitter.Parent;
        var initialWidth = list.ActualWidth;
        void Drag(double distance)
        {
            splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0, 0));
            splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(distance, 0));
            splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(distance, 0, false));
            root.UpdateLayout();
            var right = tabs.TranslatePoint(new System.Windows.Point(tabs.ActualWidth, 0), panes).X;
            Check.True(right <= panes.ActualWidth - tabs.Margin.Right + 1, "Editor must stay inside the right margin.");
            Check.True(panes.ActualWidth <= size.Width, "Split panes must fit the window.");
        }
        Drag(-2000);
        Check.True(list.ActualWidth < initialWidth && list.ActualWidth > 0);
        Drag(2000);
        Check.True(list.ActualWidth > initialWidth && tabs.ActualWidth > 0);
        Drag(-2000);
        Check.True(list.ActualWidth < initialWidth);
        var option = (System.Windows.Controls.CheckBox)window.FindName("AutoFetch");
        option.IsChecked = true;
        option.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check.True(new AppSettingsService(Path.Combine(temp.Path, "settings.json"),
            new MemorySecureCredentialStore()).Settings.Behavior.AutomaticallyFetchBurnData);
    }

    public static void BurnsDisc()
    {
        using var temp = TempDir.Create();
        var tags = new AudioTagService();
        // Simulate a WAV encoder that has already written a native RIFF INFO
        // chunk. A native-only update cannot store the full CD metadata.
        var fixture = Path.Combine(temp.Path, "fixture.wav");
        File.WriteAllBytes(fixture, PcmWave(TimeSpan.FromSeconds(1)));
        var native = new ATL.Track(fixture) { Title = "Original" };
        Check.True(native.Save(ATL.AudioData.MetaDataIOFactory.TagType.NATIVE));
        var wave = File.ReadAllBytes(fixture);
        File.Delete(fixture);
        foreach (var file in new[] { "a.wav", "b.wav", "ignore.txt" })
            File.WriteAllBytes(Path.Combine(temp.Path, file), wave);
        var files = BurnDiscService.FindTracks(temp.Path);
        Check.Equal(2, files.Length);
        var disc = new BurnDisc(files.Select(p => tags.ReadAsync(p).GetAwaiter().GetResult()));
        var first = disc.Tracks[0];
        var second = disc.Tracks[1];
        Check.Equal("", disc.ImportQuery(first).TrackNumber);
        Check.Equal("1", first.TrackNumber);
        first.Title = second.Title = "Song";
        first.Rating = 4;
        first.ArtistRating = 3;
        disc.SetSharedArtwork(second, false);
        var cd = disc.Details;
        var old = cd.Copy();
        cd.Album = "Set";
        cd.AlbumRating = 5;
        cd.Artist = "Artist";
        cd.CoverArtwork = cd.DiscArtwork = ImageArtworkLoader.Load(Png(1, 1, [40, 50, 60, 255]), default);
        disc.ApplyChanges(old);
        Check.True(disc.MoveTo(second, 0));
        Directory.CreateDirectory(Path.Combine(temp.Path, "Set"));
        var folder = BurnDiscService.SaveAsync(disc, tags, temp.Path).GetAwaiter().GetResult();
        Check.Equal("Set (2)", Path.GetFileName(folder));
        Check.Sequence(new[] { "01 - Song.wav", "02 - Song.wav" }, File.ReadAllLines(Path.Combine(folder, "Play.m3u8")));
        Check.True(File.Exists(Path.Combine(folder, "Folder.png")));
        Check.True(File.Exists(Path.Combine(folder, "Disc.png")));
        Check.False(File.ReadAllText(Path.Combine(folder, "Mystral.cd.json")).Contains(temp.Path));
        var saved = tags.ReadAsync(Path.Combine(folder, "02 - Song.wav")).GetAwaiter().GetResult();
        Check.Equal("2", saved.TrackNumber);
        Check.Equal("2", saved.TrackTotal);
        Check.Equal("Artist", saved.AlbumArtist);
        Check.Equal(4, saved.Rating);
        Check.Equal(3, saved.ArtistRating);
        Check.Equal(5, saved.AlbumRating);
        Check.NotNull(saved.CoverArtwork);
        Check.NotNull(saved.DiscArtwork);
        Check.Null(tags.ReadAsync(Path.Combine(folder, "01 - Song.wav")).GetAwaiter().GetResult().CoverArtwork);
        var reopened = new BurnDisc(BurnDiscService.FindTracks(folder).Select(p => tags.ReadAsync(p).GetAwaiter().GetResult()));
        BurnDiscService.RestoreFolder(reopened, folder);
        Check.Equal(5, reopened.Details.AlbumRating);
        Check.False(reopened.SharesArtwork(reopened.Tracks[0]));
        Check.True(reopened.SharesArtwork(reopened.Tracks[1]));
        Check.Null(reopened.Tracks[0].CoverArtwork);
        Check.NotNull(reopened.Tracks[1].CoverArtwork);
        Check.Equal(2, GlobeBurnShareRequest.FromDraft(cd).TrackCount);
        saved.Rating = saved.AlbumRating = saved.ArtistRating = 0;
        var cleared = Path.Combine(temp.Path, "cleared.wav");
        tags.SaveCopyAsync(saved, cleared).GetAwaiter().GetResult();
        var reread = tags.ReadAsync(cleared).GetAwaiter().GetResult();
        Check.Equal(0, reread.Rating);
        Check.Equal(0, reread.ArtistRating);
        Check.Equal(0, reread.AlbumRating);
        foreach (var file in files) Check.Sequence(wave, File.ReadAllBytes(file));
        Check.Throws<OperationCanceledException>(() => BurnDiscService.SaveAsync(disc, tags, temp.Path,
            token: new CancellationToken(true)).GetAwaiter().GetResult());
        File.Delete(first.SourcePath);
        Check.Throws<IOException>(() => BurnDiscService.SaveAsync(disc, tags, temp.Path).GetAwaiter().GetResult());
        Check.Equal(2, Directory.GetDirectories(temp.Path).Length);
    }

    public static void ReadsAndSavesMetadataWithoutTouchingSource()
    {
        using var temp = TempDir.Create();
        var sourcePath = Path.Combine(temp.Path, "original.wav");
        var sourceBytes = PcmWave(duration: TimeSpan.FromSeconds(1));
        File.WriteAllBytes(sourcePath, sourceBytes);

        var service = new AudioTagService();
        var draft = service.ReadAsync(sourcePath).GetAwaiter().GetResult();

        Check.Equal(Path.GetFullPath(sourcePath), draft.SourcePath);
        Check.True(draft.Duration >= TimeSpan.FromMilliseconds(990));
        Check.True(draft.Duration <= TimeSpan.FromMilliseconds(1010));
        Check.Equal("", draft.Title);
        Check.Equal("", draft.Artist);

        draft.Title = "Burned title";
        draft.Artist = "Burned artist";
        draft.Genre = "Rock";
        draft.Year = "1995";
        draft.Album = "Burned album";
        draft.TrackNumber = "7";
        draft.TrackTotal = "12";
        draft.UnsynchronizedLyrics = "Plain line one\nPlain line two";
        draft.SynchronizedLyrics = "[00:00.25]Synced line one\n[00:00.75]Synced line two";
        var artworkLoader = new ImageArtworkLoader();
        var coverPng = Png(1, 1, [10, 20, 30, 255]);
        var discPng = Png(1, 1, [40, 50, 60, 255]);
        draft.CoverArtwork = artworkLoader.LoadAsync(coverPng).GetAwaiter().GetResult();
        draft.DiscArtwork = artworkLoader.LoadAsync(discPng).GetAwaiter().GetResult();
        draft.CoverArtworkChanged = true;
        draft.DiscArtworkChanged = true;
        draft.LyricsChanged = true;
        var destinationPath = Path.Combine(temp.Path, "burned.wav");

        service.SaveCopyAsync(draft, destinationPath).GetAwaiter().GetResult();

        Check.Sequence(sourceBytes, File.ReadAllBytes(sourcePath));
        Check.True(File.Exists(destinationPath));
        var saved = service.ReadAsync(destinationPath).GetAwaiter().GetResult();
        Check.Equal("Burned title", saved.Title);
        Check.Equal("Burned artist", saved.Artist);
        Check.Equal("Rock", saved.Genre);
        Check.Equal("1995", saved.Year);
        Check.Equal("Burned album", saved.Album);
        Check.Equal("7", saved.TrackNumber);
        Check.Equal("12", saved.TrackTotal);
        Check.Equal("Plain line one\nPlain line two", saved.UnsynchronizedLyrics);
        Check.Contains("[00:00.25]Synced line one", saved.SynchronizedLyrics);
        Check.Contains("[00:00.75]Synced line two", saved.SynchronizedLyrics);
        Check.NotNull(saved.CoverArtwork);
        Check.NotNull(saved.DiscArtwork);

        // The cover is the only embedded picture and it is a front cover. The disc art
        // must NOT be an embedded picture (players would render it as the cover);
        // it lives in a private tag field instead.
        var savedTrack = new ATL.Track(destinationPath);
        Check.Equal(1, savedTrack.EmbeddedPictures.Count);
        Check.Equal(ATL.PictureInfo.PIC_TYPE.Front, savedTrack.EmbeddedPictures[0].PicType);
        Check.False(savedTrack.EmbeddedPictures.Any(picture =>
            picture.PicType == ATL.PictureInfo.PIC_TYPE.CD));
        Check.True(savedTrack.Lyrics.Any(lyrics =>
            lyrics.UnsynchronizedLyrics.Contains("Plain line one", StringComparison.Ordinal)));
        Check.True(savedTrack.Lyrics.Any(lyrics => lyrics.SynchronizedLyrics.Count >= 2));
        var transcriptionEntry = new ATL.LyricsInfo
        {
            ContentType = ATL.LyricsInfo.LyricsType.TRANSCRIPTION,
            LanguageCode = "und",
            Description = "Preserve this entry",
            Format = ATL.LyricsInfo.LyricsFormat.SYNCHRONIZED
        };
        transcriptionEntry.SynchronizedLyrics.Add(
            new ATL.LyricsInfo.LyricsPhrase(500, "Non-lyrical timed metadata"));
        savedTrack.Lyrics.Add(transcriptionEntry);
        Check.True(savedTrack.Save());
        var discField = savedTrack.AdditionalFields
            .FirstOrDefault(field => field.Key.Contains("MYSTRAL_DISC_ART", StringComparison.OrdinalIgnoreCase))
            .Value;
        Check.NotNull(discField);
        Check.Sequence(discPng, Convert.FromBase64String(discField!));

        // Replacing only the cover must keep exactly one front-cover picture and leave
        // the disc art field untouched (no CD picture is ever introduced).
        var replacedCoverBytes = Png(1, 1, [11, 22, 33, 255]);
        saved.CoverArtwork = artworkLoader.LoadAsync(replacedCoverBytes).GetAwaiter().GetResult();
        saved.CoverArtworkChanged = true;
        saved.DiscArtworkChanged = false;
        var coverReplacedPath = Path.Combine(temp.Path, "cover-replaced.wav");
        service.SaveCopyAsync(saved, coverReplacedPath).GetAwaiter().GetResult();
        var coverReplacedTrack = new ATL.Track(coverReplacedPath);
        Check.Equal(1, coverReplacedTrack.EmbeddedPictures.Count);
        Check.Equal(ATL.PictureInfo.PIC_TYPE.Front, coverReplacedTrack.EmbeddedPictures[0].PicType);
        Check.True(coverReplacedTrack.EmbeddedPictures[0].PictureData.AsSpan().SequenceEqual(replacedCoverBytes));
        Check.False(coverReplacedTrack.EmbeddedPictures.Any(picture =>
            picture.PicType == ATL.PictureInfo.PIC_TYPE.CD));
        var coverReplacedReadback = service.ReadAsync(coverReplacedPath).GetAwaiter().GetResult();
        Check.NotNull(coverReplacedReadback.DiscArtwork);
        Check.Equal("Plain line one\nPlain line two", coverReplacedReadback.UnsynchronizedLyrics);
        Check.Contains("Synced line one", coverReplacedReadback.SynchronizedLyrics);

        // Clearing both editors explicitly removes lyrical entries, while an
        // unchanged draft leaves the source file's original lyric frames alone.
        saved.UnsynchronizedLyrics = string.Empty;
        saved.SynchronizedLyrics = string.Empty;
        saved.LyricsChanged = true;
        var lyricsRemovedPath = Path.Combine(temp.Path, "lyrics-removed.wav");
        service.SaveCopyAsync(saved, lyricsRemovedPath).GetAwaiter().GetResult();
        var lyricsRemoved = service.ReadAsync(lyricsRemovedPath).GetAwaiter().GetResult();
        Check.Equal(string.Empty, lyricsRemoved.UnsynchronizedLyrics);
        Check.Equal(string.Empty, lyricsRemoved.SynchronizedLyrics);
        var lyricsRemovedTrack = new ATL.Track(lyricsRemovedPath);
        Check.False(lyricsRemovedTrack.Lyrics.Any(lyrics =>
            lyrics.ContentType == ATL.LyricsInfo.LyricsType.LYRICS
            && (!string.IsNullOrEmpty(lyrics.UnsynchronizedLyrics)
                || lyrics.SynchronizedLyrics.Count > 0)));
        Check.True(lyricsRemovedTrack.Lyrics.Any(lyrics =>
            lyrics.ContentType == ATL.LyricsInfo.LyricsType.TRANSCRIPTION
            && lyrics.SynchronizedLyrics.Any(phrase => phrase.Text.Contains(
                "Non-lyrical timed metadata",
                StringComparison.Ordinal))));

        // Backward compatibility: a legacy file that stored the disc art as a CD
        // picture must still be read as disc art (not as the cover).
        var legacyPath = Path.Combine(temp.Path, "legacy-disc.wav");
        File.WriteAllBytes(legacyPath, PcmWave(duration: TimeSpan.FromSeconds(1)));
        var legacyCoverPng = Png(1, 1, [1, 2, 3, 255]);
        var legacyDiscPng = Png(1, 1, [4, 5, 6, 255]);
        var legacyTrack = new ATL.Track(legacyPath);
        legacyTrack.EmbeddedPictures.Add(ATL.PictureInfo.fromBinaryData(legacyCoverPng, ATL.PictureInfo.PIC_TYPE.Front));
        legacyTrack.EmbeddedPictures.Add(ATL.PictureInfo.fromBinaryData(legacyDiscPng, ATL.PictureInfo.PIC_TYPE.CD));
        Check.True(legacyTrack.Save());
        var legacyRead = service.ReadAsync(legacyPath).GetAwaiter().GetResult();
        Check.NotNull(legacyRead.CoverArtwork);
        Check.Sequence(legacyCoverPng, legacyRead.CoverArtwork!.Data);
        Check.NotNull(legacyRead.DiscArtwork);
        Check.Sequence(legacyDiscPng, legacyRead.DiscArtwork!.Data);
        // Re-saving a legacy file migrates the disc art out of the CD picture.
        legacyRead.DiscArtworkChanged = true;
        var legacyMigratedPath = Path.Combine(temp.Path, "legacy-migrated.wav");
        service.SaveCopyAsync(legacyRead, legacyMigratedPath).GetAwaiter().GetResult();
        var legacyMigratedTrack = new ATL.Track(legacyMigratedPath);
        Check.False(legacyMigratedTrack.EmbeddedPictures.Any(picture =>
            picture.PicType == ATL.PictureInfo.PIC_TYPE.CD));

        saved.CoverArtwork = null;
        saved.DiscArtwork = null;
        saved.CoverArtworkChanged = true;
        saved.DiscArtworkChanged = true;
        var artworkRemovedPath = Path.Combine(temp.Path, "artwork-removed.wav");
        service.SaveCopyAsync(saved, artworkRemovedPath).GetAwaiter().GetResult();
        var artworkRemoved = service.ReadAsync(artworkRemovedPath).GetAwaiter().GetResult();
        Check.Null(artworkRemoved.CoverArtwork);
        Check.Null(artworkRemoved.DiscArtwork);

        var fallbackPath = Path.Combine(temp.Path, "fallback-artwork.wav");
        File.WriteAllBytes(fallbackPath, PcmWave(duration: TimeSpan.FromSeconds(1)));
        var displayedFallback = Png(1, 1, [70, 80, 90, 255]);
        var unrelatedArtwork = Png(1, 1, [100, 110, 120, 255]);
        var fallbackTrack = new ATL.Track(fallbackPath);
        fallbackTrack.EmbeddedPictures.Add(ATL.PictureInfo.fromBinaryData(displayedFallback, ATL.PictureInfo.PIC_TYPE.Back));
        fallbackTrack.EmbeddedPictures.Add(ATL.PictureInfo.fromBinaryData(unrelatedArtwork, ATL.PictureInfo.PIC_TYPE.Leaflet));
        Check.True(fallbackTrack.Save());

        var fallbackDraft = service.ReadAsync(fallbackPath).GetAwaiter().GetResult();
        Check.True(fallbackDraft.CoverArtworkOriginalType == ATL.PictureInfo.PIC_TYPE.Back);
        fallbackDraft.CoverArtwork = null;
        fallbackDraft.CoverArtworkChanged = true;
        var fallbackRemovedPath = Path.Combine(temp.Path, "fallback-artwork-removed.wav");
        service.SaveCopyAsync(fallbackDraft, fallbackRemovedPath).GetAwaiter().GetResult();

        var fallbackRemovedTrack = new ATL.Track(fallbackRemovedPath);
        Check.False(fallbackRemovedTrack.EmbeddedPictures.Any(picture => picture.PicType == ATL.PictureInfo.PIC_TYPE.Back));
        Check.True(fallbackRemovedTrack.EmbeddedPictures.Any(picture =>
            picture.PicType == ATL.PictureInfo.PIC_TYPE.Leaflet
            && picture.PictureData.AsSpan().SequenceEqual(unrelatedArtwork)));

        var replacementArtwork = Png(1, 1, [130, 140, 150, 255]);
        var replacementDraft = service.ReadAsync(fallbackPath).GetAwaiter().GetResult();
        replacementDraft.CoverArtwork = new ImageArtworkLoader()
            .LoadAsync(replacementArtwork)
            .GetAwaiter()
            .GetResult();
        replacementDraft.CoverArtworkChanged = true;
        var fallbackReplacedPath = Path.Combine(temp.Path, "fallback-artwork-replaced.wav");
        service.SaveCopyAsync(replacementDraft, fallbackReplacedPath).GetAwaiter().GetResult();

        var fallbackReplacedTrack = new ATL.Track(fallbackReplacedPath);
        Check.True(fallbackReplacedTrack.EmbeddedPictures.Any(picture =>
            picture.PicType == ATL.PictureInfo.PIC_TYPE.Back
            && picture.PictureData.AsSpan().SequenceEqual(displayedFallback)));
        Check.True(fallbackReplacedTrack.EmbeddedPictures.Any(picture =>
            picture.PicType == ATL.PictureInfo.PIC_TYPE.Leaflet
            && picture.PictureData.AsSpan().SequenceEqual(unrelatedArtwork)));
        Check.True(fallbackReplacedTrack.EmbeddedPictures.Any(picture =>
            picture.PicType == ATL.PictureInfo.PIC_TYPE.Front
            && picture.PictureData.AsSpan().SequenceEqual(replacementArtwork)));

        draft.Year = "2001-04";
        var invalidDatePath = Path.Combine(temp.Path, "invalid-year.wav");
        Check.Throws<InvalidDataException>(() =>
            service.SaveCopyAsync(draft, invalidDatePath).GetAwaiter().GetResult());
        Check.False(File.Exists(invalidDatePath));

        draft.Year = "2001";
        draft.TrackTotal = "6";
        var invalidTrackTotalPath = Path.Combine(temp.Path, "invalid-track-total.wav");
        Check.Throws<InvalidDataException>(() =>
            service.SaveCopyAsync(draft, invalidTrackTotalPath).GetAwaiter().GetResult());
        Check.False(File.Exists(invalidTrackTotalPath));

        draft.TrackTotal = "twelve";
        var malformedTrackTotalPath = Path.Combine(temp.Path, "malformed-track-total.wav");
        Check.Throws<InvalidDataException>(() =>
            service.SaveCopyAsync(draft, malformedTrackTotalPath).GetAwaiter().GetResult());
        Check.False(File.Exists(malformedTrackTotalPath));
        Check.False(Directory.EnumerateFiles(temp.Path, "*.mystral*", SearchOption.TopDirectoryOnly).Any());

        var disguisedText = Path.Combine(temp.Path, "not-audio.wav");
        File.WriteAllText(disguisedText, "RIFF is not enough to make this audio");
        Check.Throws<InvalidDataException>(() =>
            service.ReadAsync(disguisedText).GetAwaiter().GetResult());
    }
}

static class MarqueeScrollPolicyTests
{
    public static void PlansLoopMotionFadeAndReturns()
    {
        Check.False(MarqueeScrollPolicy.IsTruncated(0, 200));
        Check.False(MarqueeScrollPolicy.IsTruncated(200, 0));
        Check.False(MarqueeScrollPolicy.IsTruncated(double.NaN, 200));
        Check.False(MarqueeScrollPolicy.IsTruncated(200.4, 200));
        Check.True(MarqueeScrollPolicy.IsTruncated(201.0, 200));

        var notTruncatedPlan = MarqueeScrollPolicy.CreatePlan(180, 200, 16);
        Check.False(notTruncatedPlan.IsScrollable);
        Check.Equal(0.0, MarqueeScrollPolicy.EvaluateLoopOffset(notTruncatedPlan, 2.0));

        var plan = MarqueeScrollPolicy.CreatePlan(340, 220, 16);
        Check.True(plan.IsScrollable);
        Check.Equal(40.0, plan.LoopGap);
        Check.Equal(380.0, plan.CycleDistance);
        Check.True(plan.ScrollDurationSeconds > 5.0);
        Check.True(plan.FadeFraction is > 0.0 and <= MarqueeScrollPolicy.MaxSingleEdgeFadeRatio);

        // Monotonic loop progression from 0 to CycleDistance with smooth ramp ends.
        Check.Equal(0.0, MarqueeScrollPolicy.EvaluateLoopOffset(plan, 0));
        Check.Equal(plan.CycleDistance, MarqueeScrollPolicy.EvaluateLoopOffset(plan, plan.ScrollDurationSeconds));
        var previous = -1.0;
        for (var i = 0; i <= 40; i++)
        {
            var elapsed = plan.ScrollDurationSeconds * i / 40.0;
            var offset = MarqueeScrollPolicy.EvaluateLoopOffset(plan, elapsed);
            Check.True(offset >= previous, $"Offset moved backward at step {i}.");
            previous = offset;
        }

        // Edge fade: left edge is opaque at start and end, transparent once scrolled past fade width.
        var atStart = MarqueeScrollPolicy.EvaluateEdgeFade(plan, 0);
        Check.Equal(1.0, atStart.LeftEdgeAlpha);
        Check.Equal(0.0, atStart.RightEdgeAlpha);

        var midScroll = MarqueeScrollPolicy.EvaluateEdgeFade(plan, plan.FadeWidth + 10);
        Check.Equal(0.0, midScroll.LeftEdgeAlpha);
        Check.Equal(0.0, midScroll.RightEdgeAlpha);

        var atEnd = MarqueeScrollPolicy.EvaluateEdgeFade(plan, plan.CycleDistance);
        Check.Equal(1.0, atEnd.LeftEdgeAlpha);

        // Narrow viewport still clamps edge fade fraction cleanly.
        var narrowPlan = MarqueeScrollPolicy.CreatePlan(120, 30, 12);
        Check.True(narrowPlan.FadeFraction <= MarqueeScrollPolicy.MaxSingleEdgeFadeRatio + 0.0001);

        // Return plan eases back when near start, wraps forward when closer to cycle completion, and snaps if settled.
        var settledReturn = MarqueeScrollPolicy.CreateReturnPlan(plan, 0.2);
        Check.Equal(0.0, settledReturn.DurationSeconds);

        var rewindReturn = MarqueeScrollPolicy.CreateReturnPlan(plan, 80);
        Check.Equal(0.0, rewindReturn.TargetOffset);
        Check.True(rewindReturn.DurationSeconds >= MarqueeScrollPolicy.MinReturnDurationSeconds);
        Check.True(MarqueeScrollPolicy.EvaluateReturnOffset(rewindReturn, rewindReturn.DurationSeconds * 0.5) < 40);
        Check.Equal(0.0, MarqueeScrollPolicy.EvaluateReturnOffset(rewindReturn, rewindReturn.DurationSeconds));

        var forwardReturn = MarqueeScrollPolicy.CreateReturnPlan(plan, 320);
        Check.Equal(plan.CycleDistance, forwardReturn.TargetOffset);
        Check.True(MarqueeScrollPolicy.EvaluateReturnOffset(forwardReturn, forwardReturn.DurationSeconds * 0.5) > 350);
        Check.Equal(plan.CycleDistance, MarqueeScrollPolicy.EvaluateReturnOffset(forwardReturn, forwardReturn.DurationSeconds));
    }

    public static void ControlTracksTruncationLoopAndReset()
    {
        var foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0xFC, 0xF7));
        var control = new MarqueeText
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 16,
            FontWeight = System.Windows.FontWeights.Bold,
            Foreground = foreground,
            TextAlignment = System.Windows.TextAlignment.Center,
            Text = "Short"
        };

        // Short text fits inside 180 DIPs and cannot start scrolling.
        control.Measure(new System.Windows.Size(180, 40));
        control.Arrange(new System.Windows.Rect(0, 0, control.DesiredSize.Width, control.DesiredSize.Height));
        Check.False(control.IsTruncated);
        Check.True(control.DesiredSize.Width < 180);
        Check.False(control.StartScrollForTest());
        Check.False(control.IsScrollingActive);

        // Typography and alignment flow to internal TextBlocks.
        Check.Same(foreground, control.RestingTextBlockForTest.Foreground);
        Check.Same(foreground, control.PrimaryScrollTextBlockForTest.Foreground);
        Check.Equal(16.0, control.RestingTextBlockForTest.FontSize);
        Check.Equal(System.Windows.FontWeights.Bold, control.PrimaryScrollTextBlockForTest.FontWeight);
        Check.Equal(System.Windows.TextAlignment.Center, control.RestingTextBlockForTest.TextAlignment);

        // Long text truncates, claims the full constrained width, and scrolls smoothly.
        const string longTitle = "A Very Long Track Title That Definitely Exceeds One Hundred Eighty Pixels";
        control.Text = longTitle;
        control.Measure(new System.Windows.Size(180, 40));
        control.Arrange(new System.Windows.Rect(0, 0, 180, control.DesiredSize.Height));
        Check.True(control.IsTruncated);
        Check.Equal(180.0, control.DesiredSize.Width);
        Check.True(control.StartScrollForTest());
        Check.True(control.IsScrollingActive);

        control.AdvanceFrameForTest(1.0, simulateHovered: true);
        var offsetAfterOneSecond = control.CurrentScrollOffset;
        Check.True(offsetAfterOneSecond > 10.0, $"Expected positive scroll offset, got {offsetAfterOneSecond}.");

        // Reassigning identical text (as media polling does) must not interrupt active scrolling.
        control.Text = longTitle;
        Check.True(control.IsScrollingActive);
        Check.Equal(offsetAfterOneSecond, control.CurrentScrollOffset);

        // Advancing through the full cycle while hovered settles at offset 0 in LoopPause.
        control.AdvanceFrameForTest(30.0, simulateHovered: true);
        Check.True(control.IsInLoopPause);
        Check.Equal(0.0, control.CurrentScrollOffset);

        // Returning on pointer leave eases smoothly back to idle.
        Check.True(control.StartScrollForTest());
        control.AdvanceFrameForTest(1.2, simulateHovered: true);
        Check.True(control.CurrentScrollOffset > 0);
        control.BeginReturnForTest();
        Check.True(control.IsScrollingActive);
        control.AdvanceFrameForTest(1.0, simulateHovered: false);
        Check.False(control.IsScrollingActive);
        Check.Equal(0.0, control.CurrentScrollOffset);

        // Switching to short or empty text resets truncation and scroll state.
        Check.True(control.StartScrollForTest());
        control.Text = "Ok";
        control.Measure(new System.Windows.Size(180, 40));
        control.Arrange(new System.Windows.Rect(0, 0, control.DesiredSize.Width, control.DesiredSize.Height));
        Check.False(control.IsTruncated);
        Check.False(control.IsScrollingActive);

        control.SetValue(MarqueeText.TextProperty, null);
        Check.Equal(string.Empty, control.Text);
    }
}

static class Samples
{
    public static MediaSnapshot Snapshot(
        string title = "Song",
        string artist = "Artist",
        string album = "Album",
        TimeSpan? duration = null)
    {
        return new MediaSnapshot(
            HasSession: true,
            Title: title,
            Artist: artist,
            Album: album,
            SourceApp: "App",
            Description: "Description",
            StatusText: "Playing",
            Position: TimeSpan.Zero,
            Duration: duration ?? TimeSpan.FromMinutes(3),
            IsPlaying: true,
            CanPlay: true,
            CanPause: true,
            CanNext: true,
            CanPrevious: true,
            CanSeek: true,
            CoverArt: null);
    }

    public static LastFmTrackInfo Track()
    {
        return new LastFmTrackInfo("Song", "Artist", "https://last.fm/track", "Album", TimeSpan.FromSeconds(123));
    }

    public static ScrobbleRecord Record(string title, long timestamp)
    {
        return new ScrobbleRecord
        {
            Title = title,
            Artist = "Artist",
            Album = "Album",
            Timestamp = timestamp,
            Duration = 180
        };
    }

    public static HttpResponseMessage Json(object value)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
        };
    }

    public static HttpResponseMessage JsonText(string value)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(value, Encoding.UTF8, "application/json")
        };
    }

    public static HttpResponseMessage Bytes(byte[] value)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(value)
        };
    }

    public static byte[] Png(int width, int height, byte[] pixels)
    {
        var bitmap = BitmapSource.Create(
            width,
            height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            pixels,
            width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public static byte[] PcmWave(TimeSpan duration, int sampleRate = 8000)
    {
        const short channelCount = 1;
        const short bitsPerSample = 16;
        var sampleCount = checked((int)Math.Round(duration.TotalSeconds * sampleRate));
        var dataLength = checked(sampleCount * channelCount * (bitsPerSample / 8));
        using var stream = new MemoryStream(capacity: 44 + dataLength);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataLength);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channelCount);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channelCount * (bitsPerSample / 8));
        writer.Write((short)(channelCount * (bitsPerSample / 8)));
        writer.Write(bitsPerSample);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataLength);
        writer.Write(new byte[dataLength]);
        writer.Flush();
        return stream.ToArray();
    }
}

sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public int Count { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Count++;
        return Task.FromResult(respond(request));
    }
}

sealed class CapturingArtworkDiagnostics : Mystral.Services.IArtworkDiagnostics
{
    public List<string> Entries { get; } = [];

    public void RecordArtworkFailure(
        string stage,
        string? releaseId,
        string? host,
        System.Net.HttpStatusCode? statusCode,
        string exceptionType)
    {
        Entries.Add(string.Join(
            '|',
            stage,
            releaseId ?? "-",
            host ?? "-",
            statusCode is { } code ? ((int)code).ToString() : "-",
            exceptionType));
    }
}

sealed class MemorySecureCredentialStore : ISecureCredentialStore
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public string? Read(string key)
    {
        lock (_values)
        {
            return _values.GetValueOrDefault(key);
        }
    }

    public void Write(string key, string value)
    {
        lock (_values)
        {
            _values[key] = value;
        }
    }

    public void Delete(string key)
    {
        lock (_values)
        {
            _values.Remove(key);
        }
    }
}

static class ItunesCoverArtServiceTests
{
    public static void MatchesUpgradesDownloadsAndCaches()
    {
        Check.True(ItunesCoverArtService.TryBuildHighResArtworkUrl(
            "https://is1-ssl.mzstatic.com/image/thumb/Music124/v4/aa/bb/cc/source/100x100bb.jpg",
            enforceTrustedHosts: true,
            out var upgraded));
        Check.Equal(
            "https://is1-ssl.mzstatic.com/image/thumb/Music124/v4/aa/bb/cc/source/600x600bb.jpg",
            upgraded);

        Check.False(ItunesCoverArtService.TryBuildHighResArtworkUrl(
            "https://untrusted.example/cover/100x100bb.jpg",
            enforceTrustedHosts: true,
            out _));
        Check.False(ItunesCoverArtService.TryBuildHighResArtworkUrl(
            "https://user:pass@is1-ssl.mzstatic.com/cover/100x100bb.jpg",
            enforceTrustedHosts: true,
            out _));

        var searchCalls = 0;
        var imageCalls = 0;
        var coverPng = Png(2, 2, new byte[16]);
        using var handler = new FakeHttpMessageHandler(request =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            if (url.StartsWith("https://itunes.apple.com/search", StringComparison.OrdinalIgnoreCase))
            {
                searchCalls++;
                var json = """
                    {
                      "resultCount": 4,
                      "results": [
                        {
                          "wrapperType": "audiobook",
                          "kind": "song",
                          "artistName": "Katy Perry",
                          "collectionName": "Teenage Dream (Deluxe Edition)",
                          "trackName": "Last Friday Night (T.G.I.F.)",
                          "trackTimeMillis": 230700,
                          "artworkUrl100": "https://is1-ssl.mzstatic.com/image/thumb/bad/100x100bb.jpg"
                        },
                        {
                          "wrapperType": "track",
                          "kind": "song",
                          "artistName": "Katy Perry",
                          "collectionName": "Teenage Dream (Deluxe Edition)",
                          "trackName": "Last Friday Night (T.G.I.F.) (Remix)",
                          "trackTimeMillis": 230700,
                          "artworkUrl100": "https://is1-ssl.mzstatic.com/image/thumb/remix/100x100bb.jpg"
                        },
                        {
                          "wrapperType": "track",
                          "kind": "song",
                          "artistName": "Various Artists",
                          "collectionName": "Now That's What I Call Music",
                          "trackName": "Last Friday Night (T.G.I.F.)",
                          "trackTimeMillis": 230700,
                          "artworkUrl100": "https://is1-ssl.mzstatic.com/image/thumb/comp/100x100bb.jpg"
                        },
                        {
                          "wrapperType": "track",
                          "kind": "song",
                          "artistName": "Katy Perry",
                          "collectionName": "Teenage Dream: The Complete Confection",
                          "trackName": "Last Friday Night (T.G.I.F.)",
                          "trackTimeMillis": 230700,
                          "artworkUrl100": "https://is1-ssl.mzstatic.com/image/thumb/good/100x100bb.jpg"
                        },
                        {
                          "wrapperType": "track",
                          "kind": "song",
                          "artistName": "Katy Perry",
                          "collectionName": "Teenage Dream",
                          "trackName": "Last Friday Night (T.G.I.F.)",
                          "trackTimeMillis": 230700,
                          "artworkUrl100": "https://is1-ssl.mzstatic.com/image/thumb/exact/100x100bb.jpg"
                        }
                      ]
                    }
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            if (url == "https://is1-ssl.mzstatic.com/image/thumb/exact/600x600bb.jpg")
            {
                imageCalls++;
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(coverPng)
                };
                response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                return response;
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        using var service = new ItunesCoverArtService(httpClient, ownsHttpClient: false, enforceTrustedHosts: true);

        // Edition suffix on requested album matches the base album and rejects remix/audiobook/compilation.
        var url1 = service.FetchTrackCoverArtworkUrlAsync(
            "Last Friday Night (T.G.I.F.)",
            "Katy Perry",
            "Teenage Dream (Deluxe Edition)",
            TimeSpan.FromSeconds(231)).GetAwaiter().GetResult();
        Check.Equal("https://is1-ssl.mzstatic.com/image/thumb/exact/600x600bb.jpg", url1);
        Check.Equal(1, searchCalls);

        // Cached URL avoids repeating the iTunes search while downloading bytes on demand.
        var withBytes = service.FetchTrackCoverArtworkWithUrlAsync(
            "Last Friday Night (T.G.I.F.)",
            "Katy Perry",
            "Teenage Dream (Deluxe Edition)",
            TimeSpan.FromSeconds(231)).GetAwaiter().GetResult();
        Check.NotNull(withBytes);
        Check.Equal(1, searchCalls);
        Check.Equal(1, imageCalls);
        Check.Equal("https://is1-ssl.mzstatic.com/image/thumb/exact/600x600bb.jpg", withBytes!.ImageUrl);
        Check.Equal("iTunes", withBytes.Source);
        Check.True(withBytes.HasImageBytes);
    }

    public static void ResolvesArtistCatalogTopSongsAndSortableAlbums()
    {
        var thumbPng = Png(2, 2, new byte[16]);
        var searchCalls = 0;
        var songLookupCalls = 0;
        var albumLookupCalls = 0;

        var handler = new FakeHttpMessageHandler(request =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            if (url.StartsWith("https://itunes.apple.com/search?", StringComparison.Ordinal)
                && url.Contains("entity=musicArtist", StringComparison.Ordinal))
            {
                searchCalls++;
                const string json = """
                    {
                      "resultCount": 2,
                      "results": [
                        { "wrapperType": "artist", "artistId": 999, "artistName": "Avril Tribute" },
                        { "wrapperType": "artist", "artistId": 459885, "artistName": "Avril Lavigne" }
                      ]
                    }
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            if (url.StartsWith("https://itunes.apple.com/lookup?id=459885&entity=song", StringComparison.Ordinal))
            {
                songLookupCalls++;
                const string json = """
                    {
                      "resultCount": 14,
                      "results": [
                        { "wrapperType": "artist", "artistId": 459885, "artistName": "Avril Lavigne" },
                        { "wrapperType": "track", "kind": "song", "artistName": "Avril Lavigne", "trackName": "Complicated", "collectionName": "Let Go", "trackTimeMillis": 244000, "trackViewUrl": "https://music.apple.com/us/album/complicated/1" },
                        { "wrapperType": "track", "kind": "song", "artistName": "Avril Lavigne", "trackName": "Complicated (Remastered)", "collectionName": "Let Go (20th Anniversary)", "trackTimeMillis": 244000 },
                        { "wrapperType": "track", "kind": "song", "artistName": "Avril Lavigne", "trackName": "Sk8er Boi", "collectionName": "Let Go", "trackTimeMillis": 204000 },
                        { "wrapperType": "track", "kind": "song", "artistName": "Avril Lavigne", "trackName": "Girlfriend", "collectionName": "The Best Damn Thing", "trackTimeMillis": 217000 },
                        { "wrapperType": "track", "kind": "song", "artistName": "Avril Lavigne", "trackName": "My Happy Ending", "collectionName": "Under My Skin", "trackTimeMillis": 242000 },
                        { "wrapperType": "track", "kind": "song", "artistName": "Avril Lavigne", "trackName": "I'm With You", "collectionName": "Let Go", "trackTimeMillis": 223000 },
                        { "wrapperType": "track", "kind": "song", "artistName": "Avril Lavigne", "trackName": "When You're Gone", "collectionName": "The Best Damn Thing", "trackTimeMillis": 240000 },
                        { "wrapperType": "track", "kind": "song", "artistName": "Avril Lavigne", "trackName": "What the Hell", "collectionName": "Goodbye Lullaby", "trackTimeMillis": 220000 },
                        { "wrapperType": "track", "kind": "song", "artistName": "Avril Lavigne", "trackName": "Here's to Never Growing Up", "collectionName": "Avril Lavigne", "trackTimeMillis": 214000 },
                        { "wrapperType": "track", "kind": "song", "artistName": "Avril Lavigne", "trackName": "Keep Holding On", "collectionName": "The Best Damn Thing", "trackTimeMillis": 240000 },
                        { "wrapperType": "track", "kind": "song", "artistName": "Avril Lavigne", "trackName": "Smile", "collectionName": "Goodbye Lullaby", "trackTimeMillis": 209000 },
                        { "wrapperType": "track", "kind": "song", "artistName": "Avril Lavigne", "trackName": "Eleventh Song", "collectionName": "Love Sux", "trackTimeMillis": 180000 },
                        { "wrapperType": "track", "kind": "song", "artistName": "Various Artists", "trackName": "Compilation Song", "collectionName": "Now Hits", "trackTimeMillis": 200000 }
                      ]
                    }
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            if (url.StartsWith("https://itunes.apple.com/lookup?id=459885&entity=album", StringComparison.Ordinal))
            {
                albumLookupCalls++;
                const string json = """
                    {
                      "resultCount": 7,
                      "results": [
                        { "wrapperType": "artist", "artistId": 459885, "artistName": "Avril Lavigne" },
                        { "wrapperType": "collection", "artistName": "Avril Lavigne", "collectionName": "Let Go (20th Anniversary Edition)", "trackCount": 19, "releaseDate": "2022-06-03T07:00:00Z", "artworkUrl100": "https://is1-ssl.mzstatic.com/image/thumb/letgo20/100x100bb.jpg", "collectionViewUrl": "https://music.apple.com/us/album/let-go-20/1" },
                        { "wrapperType": "collection", "artistName": "Avril Lavigne", "collectionName": "Let Go", "trackCount": 13, "releaseDate": "2002-06-04T07:00:00Z", "artworkUrl100": "https://is1-ssl.mzstatic.com/image/thumb/letgo/100x100bb.jpg", "collectionViewUrl": "https://music.apple.com/us/album/let-go/2" },
                        { "wrapperType": "collection", "artistName": "Avril Lavigne", "collectionName": "Here's to Never Growing Up - Single", "trackCount": 1, "releaseDate": "2013-04-09T07:00:00Z", "artworkUrl100": "https://is1-ssl.mzstatic.com/image/thumb/single/100x100bb.jpg" },
                        { "wrapperType": "collection", "artistName": "Avril Lavigne", "collectionName": "Love Sux", "trackCount": 12, "releaseDate": "2022-02-25T08:00:00Z", "artworkUrl100": "https://is1-ssl.mzstatic.com/image/thumb/lovesux/100x100bb.jpg", "collectionViewUrl": "https://music.apple.com/us/album/love-sux/3" },
                        { "wrapperType": "collection", "artistName": "Avril Lavigne", "collectionName": "Under My Skin", "trackCount": 12, "releaseDate": "2004-05-25T07:00:00Z", "artworkUrl100": "https://is1-ssl.mzstatic.com/image/thumb/ums/100x100bb.jpg" },
                        { "wrapperType": "collection", "artistName": "Various Artists", "collectionName": "Pop Hits", "trackCount": 20, "releaseDate": "2010-01-01T00:00:00Z", "artworkUrl100": "https://is1-ssl.mzstatic.com/image/thumb/va/100x100bb.jpg" }
                      ]
                    }
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            if (url == "https://is1-ssl.mzstatic.com/image/thumb/letgo/300x300bb.jpg")
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(thumbPng)
                };
                response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                return response;
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        using var service = new ItunesCoverArtService(httpClient, ownsHttpClient: false, enforceTrustedHosts: true);

        var catalog = service.FetchArtistCatalogAsync("Avril Lavigne").GetAwaiter().GetResult();
        Check.NotNull(catalog);
        Check.Equal(10, catalog!.TopSongs.Count);
        Check.Equal("Complicated", catalog.TopSongs[0].Title);
        Check.Equal("Sk8er Boi", catalog.TopSongs[1].Title);
        Check.Equal("Smile", catalog.TopSongs[9].Title);

        // Deduplicated Let Go keeps its highest popularity rank (0), clean title, 300px art, and earliest release year (2002).
        Check.Equal(3, catalog.Albums.Count);
        Check.Equal("Let Go", catalog.Albums[0].Title);
        Check.Equal("2002", catalog.Albums[0].Year);
        Check.Equal("https://is1-ssl.mzstatic.com/image/thumb/letgo/300x300bb.jpg", catalog.Albums[0].ArtworkUrl);

        // Cached second call makes zero additional network requests.
        var cached = service.FetchArtistCatalogAsync("Avril Lavigne").GetAwaiter().GetResult();
        Check.Same(catalog, cached);
        Check.Equal(1, searchCalls);
        Check.Equal(1, songLookupCalls);
        Check.Equal(1, albumLookupCalls);

        // Merging with MusicBrainz release groups supplies MusicBrainz links + missing studio albums, and sorts cleanly.
        var mbGroups = new[]
        {
            new MusicBrainzReleaseGroupSummary("rg-letgo", "Let Go", "2002-06-04", "Album", []),
            new MusicBrainzReleaseGroupSummary("rg-head", "Head Above Water", "2019-02-15", "Album", [])
        };
        var popular = ItunesCoverArtService.MergeAndSortArtistAlbums(catalog.Albums, mbGroups, ArtistAlbumSortOrder.Popular, 10);
        Check.Sequence(["Let Go", "Love Sux", "Under My Skin", "Head Above Water"], popular.Select(a => a.Title));
        Check.Equal("https://musicbrainz.org/release-group/rg-letgo", popular[0].Url);

        var recent = ItunesCoverArtService.MergeAndSortArtistAlbums(catalog.Albums, mbGroups, ArtistAlbumSortOrder.Recent, 10);
        Check.Sequence(["Love Sux", "Head Above Water", "Under My Skin", "Let Go"], recent.Select(a => a.Title));

        var oldest = ItunesCoverArtService.MergeAndSortArtistAlbums(catalog.Albums, mbGroups, ArtistAlbumSortOrder.Oldest, 10);
        Check.Sequence(["Let Go", "Under My Skin", "Head Above Water", "Love Sux"], oldest.Select(a => a.Title));

        // Thumbnail download validates trusted host and rejects untrusted hosts.
        var downloaded = service.DownloadThumbnailBytesAsync("https://is1-ssl.mzstatic.com/image/thumb/letgo/300x300bb.jpg")
            .GetAwaiter().GetResult();
        Check.NotNull(downloaded);
        Check.True(downloaded!.Length > 0);
        Check.Null(service.DownloadThumbnailBytesAsync("https://evil.example/300x300bb.jpg").GetAwaiter().GetResult());
    }
}

static class ClassicalComposerResolverTests
{
    public static void ResolvesComposerOnlyForClassicalTracks()
    {
        Check.True(ClassicalComposerResolver.IsClassicalGenre("Classical"));
        Check.True(ClassicalComposerResolver.IsClassicalGenre("Baroque"));
        Check.True(ClassicalComposerResolver.IsClassicalGenre("Contemporary Classical"));
        Check.False(ClassicalComposerResolver.IsClassicalGenre("Classic Rock"));
        Check.False(ClassicalComposerResolver.IsClassicalGenre("Classic Pop"));
        Check.False(ClassicalComposerResolver.IsClassicalGenre("Pop"));
        Check.True(ClassicalComposerResolver.IsClassicalWorkType("Symphony"));
        Check.False(ClassicalComposerResolver.IsClassicalWorkType("Song"));

        var detailsCalls = 0;
        var resolver = new ClassicalComposerResolver(
            fetchTrackInfo: (title, artist, album, duration, ct) =>
            {
                if (title.Contains("Symphony No. 9", StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult<MusicBrainzTrackInfo?>(new MusicBrainzTrackInfo(
                        RecordingId: "rec-beethoven-9",
                        Title: title,
                        Artist: artist,
                        ArtistCredits: [],
                        Duration: duration,
                        FirstReleaseDate: "1963",
                        Isrcs: [],
                        Genres: [],
                        Disambiguation: string.Empty,
                        ReleaseId: string.Empty,
                        ReleaseGroupId: string.Empty,
                        Album: album,
                        TrackNumber: string.Empty,
                        TrackTotal: string.Empty));
                }

                if (title.Contains("Last Friday Night", StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult<MusicBrainzTrackInfo?>(new MusicBrainzTrackInfo(
                        RecordingId: "rec-pop",
                        Title: title,
                        Artist: "Katy Perry",
                        ArtistCredits: [],
                        Duration: duration,
                        FirstReleaseDate: "2010",
                        Isrcs: [],
                        Genres: ["pop"],
                        Disambiguation: string.Empty,
                        ReleaseId: string.Empty,
                        ReleaseGroupId: string.Empty,
                        Album: album,
                        TrackNumber: string.Empty,
                        TrackTotal: string.Empty));
                }

                return Task.FromResult<MusicBrainzTrackInfo?>(new MusicBrainzTrackInfo(
                    RecordingId: "rec-duet",
                    Title: title,
                    Artist: artist,
                    ArtistCredits: [],
                    Duration: duration,
                    FirstReleaseDate: "1800",
                    Isrcs: [],
                    Genres: ["Classical"],
                    Disambiguation: string.Empty,
                    ReleaseId: string.Empty,
                    ReleaseGroupId: string.Empty,
                    Album: album,
                    TrackNumber: string.Empty,
                    TrackTotal: string.Empty));
            },
            fetchTrackDetails: (recordingId, ct) =>
            {
                detailsCalls++;
                if (recordingId == "rec-beethoven-9")
                {
                    return Task.FromResult<MusicBrainzTrackDetails?>(new MusicBrainzTrackDetails(
                        RecordingId: recordingId,
                        Annotation: string.Empty,
                        Rating: null,
                        Credits: [new MusicBrainzCreditEntry("Conductor", "art-k", "Herbert von Karajan", [])],
                        Works:
                        [
                            new MusicBrainzWorkSummary(
                                WorkId: "work-9",
                                Title: "Symphony No. 9 in D minor, Op. 125",
                                Type: "Symphony",
                                Languages: [],
                                Iswcs: [],
                                Credits: [new MusicBrainzCreditEntry("Composer", "art-b", "Ludwig van Beethoven", [])])
                        ],
                        Releases: [],
                        ExternalLinks: [],
                        WikipediaUrl: string.Empty,
                        WikidataUrl: string.Empty));
                }

                if (recordingId == "rec-duet")
                {
                    return Task.FromResult<MusicBrainzTrackDetails?>(new MusicBrainzTrackDetails(
                        RecordingId: recordingId,
                        Annotation: string.Empty,
                        Rating: null,
                        Credits: [],
                        Works:
                        [
                            new MusicBrainzWorkSummary(
                                WorkId: "work-d",
                                Title: "Requiem",
                                Type: "Mass",
                                Languages: [],
                                Iswcs: [],
                                Credits:
                                [
                                    new MusicBrainzCreditEntry("Composer", "art-m", "Wolfgang Amadeus Mozart", []),
                                    new MusicBrainzCreditEntry("Composer", "art-s", "Franz Xaver Süssmayr", [])
                                ])
                        ],
                        Releases: [],
                        ExternalLinks: [],
                        WikipediaUrl: string.Empty,
                        WikidataUrl: string.Empty));
                }

                return Task.FromResult<MusicBrainzTrackDetails?>(new MusicBrainzTrackDetails(
                    RecordingId: recordingId,
                    Annotation: string.Empty,
                    Rating: null,
                    Credits: [],
                    Works:
                    [
                        new MusicBrainzWorkSummary(
                            WorkId: "work-pop",
                            Title: "Last Friday Night",
                            Type: "Song",
                            Languages: [],
                            Iswcs: [],
                            Credits: [new MusicBrainzCreditEntry("Composer", "art-mm", "Max Martin", [])])
                    ],
                    Releases: [],
                    ExternalLinks: [],
                    WikipediaUrl: string.Empty,
                    WikidataUrl: string.Empty));
            });

        // 1. Pop song never triggers FetchTrackDetailsAsync and never replaces Katy Perry with Max Martin.
        var popSnapshot = MediaSnapshot.Empty with
        {
            HasSession = true,
            IsPlaying = true,
            Title = "Last Friday Night (T.G.I.F.)",
            Artist = "Katy Perry",
            Album = "Teenage Dream",
            Genres = ["Pop"]
        };
        Check.Null(resolver.ResolveComposerAsync(popSnapshot).GetAwaiter().GetResult());
        Check.Equal(0, detailsCalls);

        // 2. Classical work detected via catalog/form cues + Symphony work type even without genres.
        var classicalSnapshot = MediaSnapshot.Empty with
        {
            HasSession = true,
            IsPlaying = true,
            Title = "Symphony No. 9 in D minor, Op. 125: IV. Presto",
            Artist = "Berliner Philharmoniker & Herbert von Karajan",
            Album = "Beethoven: 9 Symphonien"
        };
        var composer = resolver.ResolveComposerAsync(classicalSnapshot).GetAwaiter().GetResult();
        Check.Equal("Ludwig van Beethoven", composer);
        Check.Equal(1, detailsCalls);

        // Second lookup is served from cache.
        var cachedComposer = resolver.ResolveComposerAsync(classicalSnapshot).GetAwaiter().GetResult();
        Check.Equal("Ludwig van Beethoven", cachedComposer);
        Check.Equal(1, detailsCalls);

        // 3. Multiple composers are joined cleanly.
        var requiemSnapshot = MediaSnapshot.Empty with
        {
            HasSession = true,
            IsPlaying = true,
            Title = "Lacrimosa",
            Artist = "Wiener Philharmoniker",
            Album = "Mozart: Requiem",
            Genres = ["Classical"]
        };
        var duetComposers = resolver.ResolveComposerAsync(requiemSnapshot).GetAwaiter().GetResult();
        Check.Equal("Wolfgang Amadeus Mozart, Franz Xaver Süssmayr", duetComposers);
    }
}

static class DiscordRichPresenceTests
{
    private const string SyntheticAppId = "123456789012345678";
    private const string AlternateSyntheticAppId = "987654321098765432";

    public static void PersistsAndValidatesSettings()
    {
        var defaults = new DiscordRichPresenceSettings();
        Check.False(defaults.Enabled);
        Check.Equal(string.Empty, defaults.ApplicationId);
        Check.Equal(DiscordStatusDisplayMode.Artist, defaults.StatusDisplayMode);
        Check.False(defaults.TreatComposerAsArtist);
        Check.False(defaults.HasValidApplicationId);
        Check.True(defaults.IsValid);

        var behaviorDefaults = new BehaviorSettings();
        Check.False(behaviorDefaults.StartWithWindows);
        Check.True(behaviorDefaults.StartWithWindowsInTray);

        Check.True(DiscordRichPresenceSettings.IsValidApplicationId(SyntheticAppId));
        Check.True(DiscordRichPresenceSettings.IsValidApplicationId($"  {SyntheticAppId}  "));
        Check.False(DiscordRichPresenceSettings.IsValidApplicationId(""));
        Check.False(DiscordRichPresenceSettings.IsValidApplicationId("12345"));
        Check.False(DiscordRichPresenceSettings.IsValidApplicationId("12345678901234567a"));
        Check.False(DiscordRichPresenceSettings.IsValidApplicationId("123456789012345678901"));

        var enabledInvalid = new DiscordRichPresenceSettings
        {
            Enabled = true,
            ApplicationId = "not-an-id"
        };
        Check.False(enabledInvalid.IsValid);

        using var temp = TempDir.Create();
        var settingsPath = Path.Combine(temp.Path, "settings.json");
        var store = new MemorySecureCredentialStore();
        var service = new AppSettingsService(settingsPath, store);
        service.Save(new AppSettings
        {
            Behavior = new BehaviorSettings
            {
                StartWithWindows = true,
                StartWithWindowsInTray = false
            },
            DiscordRichPresence = new DiscordRichPresenceSettings
            {
                Enabled = true,
                ApplicationId = $"  {SyntheticAppId}  ",
                StatusDisplayMode = DiscordStatusDisplayMode.TrackTitle,
                TreatComposerAsArtist = true
            }
        });

        var reloaded = new AppSettingsService(settingsPath, store);
        Check.True(reloaded.Settings.Behavior.StartWithWindows);
        Check.False(reloaded.Settings.Behavior.StartWithWindowsInTray);
        Check.True(reloaded.Settings.DiscordRichPresence.Enabled);
        Check.Equal(SyntheticAppId, reloaded.Settings.DiscordRichPresence.ApplicationId);
        Check.Equal(DiscordStatusDisplayMode.TrackTitle, reloaded.Settings.DiscordRichPresence.StatusDisplayMode);
        Check.True(reloaded.Settings.DiscordRichPresence.TreatComposerAsArtist);
        Check.True(reloaded.Settings.DiscordRichPresence.IsValid);

        // Invalid enum value normalizes safely back to Artist.
        File.WriteAllText(settingsPath, """{"DiscordRichPresence":{"Enabled":false,"StatusDisplayMode":99}}""");
        var normalized = new AppSettingsService(settingsPath, store);
        Check.Equal(DiscordStatusDisplayMode.Artist, normalized.Settings.DiscordRichPresence.StatusDisplayMode);
    }

    public static void ResolvesMusicBrainzFinalOnlineCoverUrls()
    {
        var coverPng = Png(2, 2, new byte[16]);
        var headCalls = 0;
        var getImageCalls = 0;
        var finalArchiveUrl = "https://ia801503.us.archive.org/23/items/mbid-rel-url-1/mbid-rel-url-1-500.jpg";

        using var handler = new FakeHttpMessageHandler(request =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            if (url.StartsWith("https://musicbrainz.org/ws/2/recording/", StringComparison.OrdinalIgnoreCase))
            {
                var json = """
                    {
                      "recordings": [
                        {
                          "id": "rec-url-1",
                          "score": 100,
                          "title": "Teenage Dream",
                          "length": 227000,
                          "artist-credit": [{ "name": "Katy Perry", "artist": { "id": "art-kp", "name": "Katy Perry" } }],
                          "releases": [
                            {
                              "id": "rel-url-1",
                              "title": "Teenage Dream",
                              "status": "Official",
                              "release-group": { "id": "rg-url-1", "primary-type": "Album" }
                            }
                          ]
                        }
                      ]
                    }
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            if (url == "https://coverartarchive.org/release/rel-url-1/")
            {
                var json = """
                    {
                      "images": [
                        {
                          "approved": true,
                          "front": true,
                          "types": ["Front"],
                          "image": "http://coverartarchive.org/release/rel-url-1/original.jpg",
                          "thumbnails": {
                            "500": "http://coverartarchive.org/release/rel-url-1/thumb-500.jpg"
                          }
                        }
                      ]
                    }
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            if (url == "https://coverartarchive.org/release/rel-url-1/thumb-500.jpg")
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
                redirect.Headers.Location = new Uri(finalArchiveUrl);
                return redirect;
            }

            if (url == finalArchiveUrl)
            {
                if (request.Method == HttpMethod.Head)
                {
                    headCalls++;
                    var headResponse = new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent([])
                    };
                    headResponse.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
                    return headResponse;
                }

                getImageCalls++;
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(coverPng)
                };
                response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                return response;
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        using var service = new MusicBrainzService(httpClient, ownsHttpClient: false, enforceTrustedArtworkHosts: true);

        var urlOnly = service.FetchTrackCoverArtworkUrlAsync(
            "Teenage Dream",
            "Katy Perry",
            "Teenage Dream",
            TimeSpan.FromSeconds(227)).GetAwaiter().GetResult();
        Check.Equal(finalArchiveUrl, urlOnly);
        Check.Equal(1, headCalls);
        Check.Equal(0, getImageCalls);

        var withBytes = service.FetchTrackCoverArtworkWithUrlAsync(
            "Teenage Dream",
            "Katy Perry",
            "Teenage Dream",
            TimeSpan.FromSeconds(227)).GetAwaiter().GetResult();
        Check.NotNull(withBytes);
        Check.Equal(finalArchiveUrl, withBytes!.ImageUrl);
        Check.Equal("MusicBrainz", withBytes.Source);
        Check.True(withBytes.HasImageBytes);
        Check.Equal(1, getImageCalls);
    }

    public static void IpcClientHandlesHandshakeActivityPingAndErrors()
    {
        var transport = new FakeDiscordIpcTransport(readyUsername: "ListenerUser", sendPingBeforeReady: true);
        using var client = new DiscordIpcClient(() => transport, processId: 4242);

        var username = client.ConnectAsync(SyntheticAppId).GetAwaiter().GetResult();
        Check.Equal("ListenerUser", username);
        Check.True(client.IsConnected);
        Check.True(transport.PongCount >= 1, "Expected PONG reply to interleaved PING.");

        var handshake = transport.SentFrames.First(f => f.Opcode == DiscordIpcClient.OpcodeHandshake);
        using (var doc = JsonDocument.Parse(handshake.Json))
        {
            Check.Equal(1, doc.RootElement.GetProperty("v").GetInt32());
            Check.Equal(SyntheticAppId, doc.RootElement.GetProperty("client_id").GetString());
        }

        var activity = new DiscordActivity(
            Type: DiscordRichPresenceService.ActivityTypeListening,
            StatusDisplayType: DiscordRichPresenceService.StatusDisplayTypeState,
            Details: "Last Friday Night (T.G.I.F.)",
            State: "Katy Perry",
            Timestamps: new DiscordActivityTimestamps(1700000000, 1700000231),
            Assets: new DiscordActivityAssets(
                "https://is1-ssl.mzstatic.com/image/thumb/exact/600x600bb.jpg",
                "Teenage Dream (Deluxe Edition)"));
        client.SetActivityAsync(activity).GetAwaiter().GetResult();

        var setFrame = transport.SentFrames.Last(f => f.Opcode == DiscordIpcClient.OpcodeFrame);
        using (var doc = JsonDocument.Parse(setFrame.Json))
        {
            Check.Equal("SET_ACTIVITY", doc.RootElement.GetProperty("cmd").GetString());
            var args = doc.RootElement.GetProperty("args");
            Check.Equal(4242, args.GetProperty("pid").GetInt32());
            var act = args.GetProperty("activity");
            Check.Equal(2, act.GetProperty("type").GetInt32());
            Check.Equal(1, act.GetProperty("status_display_type").GetInt32());
            Check.Equal("Last Friday Night (T.G.I.F.)", act.GetProperty("details").GetString());
            Check.Equal("Katy Perry", act.GetProperty("state").GetString());
            Check.Equal(1700000000L, act.GetProperty("timestamps").GetProperty("start").GetInt64());
            Check.Equal(1700000231L, act.GetProperty("timestamps").GetProperty("end").GetInt64());
            Check.Equal("https://is1-ssl.mzstatic.com/image/thumb/exact/600x600bb.jpg", act.GetProperty("assets").GetProperty("large_image").GetString());
            Check.Equal("Teenage Dream (Deluxe Edition)", act.GetProperty("assets").GetProperty("large_text").GetString());
        }

        // Clearing presence writes explicit null activity.
        client.SetActivityAsync(null).GetAwaiter().GetResult();
        var clearFrame = transport.SentFrames.Last(f => f.Opcode == DiscordIpcClient.OpcodeFrame);
        using (var doc = JsonDocument.Parse(clearFrame.Json))
        {
            Check.Equal("SET_ACTIVITY", doc.RootElement.GetProperty("cmd").GetString());
            Check.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("args").GetProperty("activity").ValueKind);
        }

        client.DisconnectAsync().GetAwaiter().GetResult();
        Check.False(client.IsConnected);

        // Close frame on handshake surfaces DiscordIpcException.
        var rejectedTransport = new FakeDiscordIpcTransport(rejectHandshakeWithCloseMessage: "Invalid Client ID");
        using var rejectedClient = new DiscordIpcClient(() => rejectedTransport, processId: 4242);
        Check.Throws<DiscordIpcException>(() => rejectedClient.ConnectAsync(SyntheticAppId).GetAwaiter().GetResult());
    }

    public static void ServiceBroadcastsClearsOnPauseAndResolvesEnrichments()
    {
        // Text clamping & filtering helpers.
        Check.Equal("X ", DiscordRichPresenceService.FormatDiscordText("X"));
        var longText = new string('a', 150);
        var clamped = DiscordRichPresenceService.FormatDiscordText(longText)!;
        Check.Equal(128, clamped.Length);
        Check.True(clamped.EndsWith('\u2026'));
        Check.Null(DiscordRichPresenceService.NormalizeDiscordImageUrl("http://insecure.example/cover.jpg"));
        Check.NotNull(DiscordRichPresenceService.NormalizeDiscordImageUrl("https://is1-ssl.mzstatic.com/cover.jpg"));

        // Short tracks (<30s, e.g., classical preludes) broadcast, while ads do not.
        var shortPrelude = MediaSnapshot.Empty with
        {
            HasSession = true,
            IsPlaying = true,
            Title = "Prelude in A major, Op. 28 No. 7",
            Artist = "Maurizio Pollini",
            Album = "Chopin: Préludes",
            Duration = TimeSpan.FromSeconds(22)
        };
        Check.True(DiscordRichPresenceService.IsBroadcastableTrack(shortPrelude, out _));
        var adSnapshot = shortPrelude with { Title = "Advertisement" };
        Check.False(DiscordRichPresenceService.IsBroadcastableTrack(adSnapshot, out _));

        // Durationless tracks omit end timestamp (elapsed timer fallback).
        var liveNow = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var durationless = DiscordRichPresenceService.BuildActivity(
            new DiscordRichPresenceService.BroadcastTrackMetadata("Live Set", "Artist", ""),
            composerOverride: null,
            onlineCoverArtUrl: null,
            position: TimeSpan.FromSeconds(141),
            duration: TimeSpan.Zero,
            now: liveNow);
        Check.Equal((liveNow - TimeSpan.FromSeconds(141)).ToUnixTimeSeconds(), durationless.Timestamps!.StartUnixSeconds);
        Check.Null(durationless.Timestamps.EndUnixSeconds);
        Check.Equal(DiscordRichPresenceService.StatusDisplayTypeState, durationless.StatusDisplayType);

        // Without an artist, Artist mode falls back to Name (0).
        var artistless = DiscordRichPresenceService.BuildActivity(
            new DiscordRichPresenceService.BroadcastTrackMetadata("Solo Track", "", ""),
            composerOverride: null,
            onlineCoverArtUrl: null,
            position: TimeSpan.Zero,
            duration: TimeSpan.FromSeconds(60),
            now: liveNow,
            statusDisplayMode: DiscordStatusDisplayMode.Artist);
        Check.Equal(DiscordRichPresenceService.StatusDisplayTypeName, artistless.StatusDisplayType);

        // TrackTitle and AppName display modes map directly to Details (2) and Name (0).
        var titleMode = DiscordRichPresenceService.BuildActivity(
            new DiscordRichPresenceService.BroadcastTrackMetadata("Live Set", "Artist", ""),
            composerOverride: null,
            onlineCoverArtUrl: null,
            position: TimeSpan.Zero,
            duration: TimeSpan.FromSeconds(60),
            now: liveNow,
            statusDisplayMode: DiscordStatusDisplayMode.TrackTitle);
        Check.Equal(DiscordRichPresenceService.StatusDisplayTypeDetails, titleMode.StatusDisplayType);

        var appNameMode = DiscordRichPresenceService.BuildActivity(
            new DiscordRichPresenceService.BroadcastTrackMetadata("Live Set", "Artist", ""),
            composerOverride: null,
            onlineCoverArtUrl: null,
            position: TimeSpan.Zero,
            duration: TimeSpan.FromSeconds(60),
            now: liveNow,
            statusDisplayMode: DiscordStatusDisplayMode.AppName);
        Check.Equal(DiscordRichPresenceService.StatusDisplayTypeName, appNameMode.StatusDisplayType);

        // Full service lifecycle with mock transport, online cover URL fallback, composer override, seek, pause clear, and App ID swap.
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var transports = new List<FakeDiscordIpcTransport>();
        var coverLookups = 0;
        var composerLookups = 0;

        using var service = new DiscordRichPresenceService(
            new DiscordRichPresenceSettings
            {
                Enabled = true,
                ApplicationId = SyntheticAppId,
                TreatComposerAsArtist = true
            },
            onlineCoverArtUrlProvider: (snapshot, ct) =>
            {
                Interlocked.Increment(ref coverLookups);
                return Task.FromResult<string?>("https://is1-ssl.mzstatic.com/image/thumb/classical/600x600bb.jpg");
            },
            classicalComposerResolver: (snapshot, ct) =>
            {
                Interlocked.Increment(ref composerLookups);
                return Task.FromResult<string?>("Ludwig van Beethoven");
            },
            transportFactory: () =>
            {
                var t = new FakeDiscordIpcTransport(readyUsername: "TestUser");
                lock (transports)
                {
                    transports.Add(t);
                }
                return t;
            },
            clock: () => now,
            enrichmentSettleDelay: TimeSpan.Zero,
            reconnectInitialDelay: TimeSpan.FromMilliseconds(50),
            processId: 9001,
            applicationIdValidator: (_, _) => Task.FromResult(DiscordApplicationValidationResult.Valid("Test App")));

        var classicalTrack = MediaSnapshot.Empty with
        {
            HasSession = true,
            IsPlaying = true,
            Title = "Symphony No. 9 in D minor, Op. 125",
            Artist = "Berliner Philharmoniker",
            Album = "Beethoven: 9 Symphonien",
            Duration = TimeSpan.FromSeconds(240),
            Genres = ["Classical"],
            OnlineCoverArtResolved = false
        };

        service.UpdatePlayback(classicalTrack, TimeSpan.FromSeconds(30), now);

        WaitUntil(() =>
        {
            lock (transports)
            {
                return transports.Count > 0
                    && transports[0].GetSetActivities().Any(a =>
                        a is not null
                        && a.State == "Ludwig van Beethoven"
                        && a.Assets?.LargeImage == "https://is1-ssl.mzstatic.com/image/thumb/classical/600x600bb.jpg");
            }
        });

        var firstTransport = transports[0];
        var enrichedActivity = firstTransport.GetSetActivities().Last(a => a is not null)!;
        Check.Equal(2, enrichedActivity.Type);
        Check.Equal(DiscordRichPresenceService.StatusDisplayTypeState, enrichedActivity.StatusDisplayType);
        Check.Equal("Symphony No. 9 in D minor, Op. 125", enrichedActivity.Details);
        Check.Equal("Ludwig van Beethoven", enrichedActivity.State);
        Check.Equal("Beethoven: 9 Symphonien", enrichedActivity.Assets!.LargeText);
        Check.Equal("https://is1-ssl.mzstatic.com/image/thumb/classical/600x600bb.jpg", enrichedActivity.Assets.LargeImage);
        Check.Equal((now - TimeSpan.FromSeconds(30)).ToUnixTimeSeconds(), enrichedActivity.Timestamps!.StartUnixSeconds);
        Check.Equal((now + TimeSpan.FromSeconds(210)).ToUnixTimeSeconds(), enrichedActivity.Timestamps.EndUnixSeconds);
        Check.Equal(1, coverLookups);
        Check.Equal(1, composerLookups);

        // Minor 1-second polling jitter must not trigger a redundant SET_ACTIVITY.
        var countBeforeJitter = firstTransport.SetActivityCount;
        now = now.AddSeconds(2);
        service.UpdatePlayback(classicalTrack, TimeSpan.FromSeconds(32.5), now);
        Thread.Sleep(80);
        Check.Equal(countBeforeJitter, firstTransport.SetActivityCount);

        // Seeking by 40 seconds pushes updated timestamps immediately.
        service.UpdatePlayback(classicalTrack, TimeSpan.FromSeconds(72), now);
        WaitUntil(() => firstTransport.SetActivityCount > countBeforeJitter);
        var seekedActivity = firstTransport.GetSetActivities().Last(a => a is not null)!;
        Check.Equal((now - TimeSpan.FromSeconds(72)).ToUnixTimeSeconds(), seekedActivity.Timestamps!.StartUnixSeconds);

        // Pausing immediately sends SET_ACTIVITY with null activity so Rich Presence disappears.
        var countBeforePause = firstTransport.SetActivityCount;
        service.UpdatePlayback(classicalTrack with { IsPlaying = false }, TimeSpan.FromSeconds(72), now);
        WaitUntil(() => firstTransport.SetActivityCount > countBeforePause
            && firstTransport.GetSetActivities().Last() is null);
        Check.False(service.State.IsActivityActive);

        // Resuming with a track whose online cover was already resolved by MediaSessionService does NOT call cover provider again.
        var resolvedTrack = MediaSnapshot.Empty with
        {
            HasSession = true,
            IsPlaying = true,
            Title = "Last Friday Night (T.G.I.F.)",
            Artist = "Katy Perry",
            Album = "Teenage Dream (Deluxe Edition)",
            Duration = TimeSpan.FromSeconds(231),
            OnlineCoverArtUrl = "https://ia801503.us.archive.org/23/items/mbid-1/cover.jpg",
            OnlineCoverArtResolved = true
        };
        service.UpdateSettings(new DiscordRichPresenceSettings
        {
            Enabled = true,
            ApplicationId = AlternateSyntheticAppId,
            TreatComposerAsArtist = false
        });
        service.UpdatePlayback(resolvedTrack, TimeSpan.FromSeconds(10), now);

        WaitUntil(() =>
        {
            lock (transports)
            {
                return transports.Count >= 2
                    && transports[1].GetSetActivities().Any(a =>
                        a is not null
                        && a.Details == "Last Friday Night (T.G.I.F.)"
                        && a.Assets?.LargeImage == "https://ia801503.us.archive.org/23/items/mbid-1/cover.jpg");
            }
        });

        Check.Equal(1, coverLookups);
        var secondHandshake = transports[1].SentFrames.First(f => f.Opcode == DiscordIpcClient.OpcodeHandshake);
        Check.Contains(AlternateSyntheticAppId, secondHandshake.Json);
    }

    public static void HttpApplicationValidatorClassifiesValidInvalidAndUnavailable()
    {
        var noCacheSeen = false;
        var seenUrl = string.Empty;
        using var okHttp = new HttpClient(new FakeHttpMessageHandler(request =>
        {
            seenUrl = request.RequestUri!.AbsoluteUri;
            noCacheSeen = request.Headers.CacheControl is { NoCache: true, NoStore: true };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    $$"""{"id":"{{SyntheticAppId}}","name":"Mystral Music"}""",
                    Encoding.UTF8,
                    "application/json")
            };
        }));

        var valid = DiscordRichPresenceService.ValidateApplicationIdWithHttpAsync(okHttp, SyntheticAppId).GetAwaiter().GetResult();
        Check.Equal(DiscordApplicationValidationStatus.Valid, valid.Status);
        Check.Equal("Mystral Music", valid.ApplicationName);
        Check.Equal($"https://discord.com/api/v10/applications/{SyntheticAppId}/rpc", seenUrl);
        Check.True(noCacheSeen);

        using var notFoundHttp = new HttpClient(new FakeHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.NotFound)));
        var invalid404 = DiscordRichPresenceService.ValidateApplicationIdWithHttpAsync(notFoundHttp, SyntheticAppId).GetAwaiter().GetResult();
        Check.Equal(DiscordApplicationValidationStatus.Invalid, invalid404.Status);

        using var badReqHttp = new HttpClient(new FakeHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.BadRequest)));
        var invalid400 = DiscordRichPresenceService.ValidateApplicationIdWithHttpAsync(badReqHttp, SyntheticAppId).GetAwaiter().GetResult();
        Check.Equal(DiscordApplicationValidationStatus.Invalid, invalid400.Status);

        using var serverErrHttp = new HttpClient(new FakeHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var unavailable503 = DiscordRichPresenceService.ValidateApplicationIdWithHttpAsync(serverErrHttp, SyntheticAppId).GetAwaiter().GetResult();
        Check.Equal(DiscordApplicationValidationStatus.Unavailable, unavailable503.Status);

        using var rateLimitedHttp = new HttpClient(new FakeHttpMessageHandler(_ =>
            new HttpResponseMessage((HttpStatusCode)429)));
        var unavailable429 = DiscordRichPresenceService.ValidateApplicationIdWithHttpAsync(rateLimitedHttp, SyntheticAppId).GetAwaiter().GetResult();
        Check.Equal(DiscordApplicationValidationStatus.Unavailable, unavailable429.Status);

        using var networkErrHttp = new HttpClient(new FakeHttpMessageHandler(_ =>
            throw new HttpRequestException("Discord unreachable")));
        var unavailableNet = DiscordRichPresenceService.ValidateApplicationIdWithHttpAsync(networkErrHttp, SyntheticAppId).GetAwaiter().GetResult();
        Check.Equal(DiscordApplicationValidationStatus.Unavailable, unavailableNet.Status);

        using var mismatchedIdHttp = new HttpClient(new FakeHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"999999999999999999","name":"Other"}""", Encoding.UTF8, "application/json")
            }));
        var mismatched = DiscordRichPresenceService.ValidateApplicationIdWithHttpAsync(mismatchedIdHttp, SyntheticAppId).GetAwaiter().GetResult();
        Check.Equal(DiscordApplicationValidationStatus.Unavailable, mismatched.Status);
    }

    public static void ServicePausesOnInvalidOrUnavailableAppIdAndRecoversOnRecheck()
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var validationMode = "unavailable";
        var validationCalls = 0;
        var enrichmentCalls = 0;
        var transports = new List<FakeDiscordIpcTransport>();
        var warnings = new List<DiscordPresenceUnavailableEventArgs>();

        using var service = new DiscordRichPresenceService(
            new DiscordRichPresenceSettings
            {
                Enabled = true,
                ApplicationId = SyntheticAppId
            },
            onlineCoverArtUrlProvider: (_, _) =>
            {
                Interlocked.Increment(ref enrichmentCalls);
                return Task.FromResult<string?>("https://is1-ssl.mzstatic.com/image/thumb/x/600x600bb.jpg");
            },
            transportFactory: () =>
            {
                var t = new FakeDiscordIpcTransport(readyUsername: "Listener");
                lock (transports)
                {
                    transports.Add(t);
                }

                return t;
            },
            clock: () => now,
            enrichmentSettleDelay: TimeSpan.Zero,
            reconnectInitialDelay: TimeSpan.FromMilliseconds(40),
            processId: 4242,
            applicationIdValidator: (_, _) =>
            {
                Interlocked.Increment(ref validationCalls);
                return Task.FromResult(validationMode switch
                {
                    "valid" => DiscordApplicationValidationResult.Valid("Mystral"),
                    "invalid" => DiscordApplicationValidationResult.Invalid(DiscordRichPresenceService.InvalidApplicationIdMessage),
                    _ => DiscordApplicationValidationResult.Unavailable(DiscordRichPresenceService.DiscordUnavailableMessage)
                });
            },
            healthCheckInterval: TimeSpan.FromMilliseconds(120),
            deferStart: true);

        var recoveries = 0;
        service.BackOnline += (_, _) => Interlocked.Increment(ref recoveries);
        service.PresenceUnavailable += (_, args) =>
        {
            lock (warnings)
            {
                warnings.Add(args);
            }
        };

        // Deferred start performs no validation until Start() is called.
        Thread.Sleep(50);
        Check.Equal(0, validationCalls);

        var track = MediaSnapshot.Empty with
        {
            HasSession = true,
            IsPlaying = true,
            Title = "Archangel",
            Artist = "Burial",
            Album = "Untrue",
            Duration = TimeSpan.FromSeconds(240)
        };
        service.UpdatePlayback(track, TimeSpan.FromSeconds(10), now);
        service.Start();

        WaitUntil(() => service.State.Status == DiscordPresenceConnectionStatus.Unavailable);
        Check.True(service.State.IsPausedByHealthCheck);
        Check.Equal(0, transports.Count);
        Check.Equal(0, enrichmentCalls);
        lock (warnings)
        {
            Check.Equal(1, warnings.Count);
            Check.False(warnings[0].IsInvalidApplicationId);
        }

        // Subsequent playback updates while paused must not touch IPC or re-warn.
        service.UpdatePlayback(track, TimeSpan.FromSeconds(20), now);
        Thread.Sleep(160);
        Check.Equal(0, transports.Count);
        lock (warnings)
        {
            Check.Equal(1, warnings.Count);
        }

        // When Discord recovers, the next periodic recheck automatically connects and broadcasts.
        validationMode = "valid";
        WaitUntil(() => service.State.Status == DiscordPresenceConnectionStatus.Connected
            && service.State.IsActivityActive);
        Check.Equal("Mystral", service.State.ApplicationName);
        Check.True(transports.Count >= 1);
        Check.True(enrichmentCalls >= 1);

        Check.Equal(1, recoveries);
        // If the App ID later becomes invalid, the next periodic recheck clears presence,
        // disconnects IPC, pauses broadcasting, and warns once.
        validationMode = "invalid";
        WaitUntil(() => service.State.Status == DiscordPresenceConnectionStatus.InvalidApplicationId);
        Check.False(service.State.IsActivityActive);
        Check.False(transports[0].IsConnected);
        Check.True(transports[0].GetSetActivities().Last() is null);
        lock (warnings)
        {
            Check.Equal(2, warnings.Count);
            Check.True(warnings[1].IsInvalidApplicationId);
        }

        // IPC handshake rejection (e.g., invalid Client ID) also pauses until next check
        // instead of fast-polling IPC every 40ms.
        var rejectedTransports = 0;
        var ipcWarnings = 0;
        using var ipcRejected = new DiscordRichPresenceService(
            new DiscordRichPresenceSettings
            {
                Enabled = true,
                ApplicationId = SyntheticAppId
            },
            transportFactory: () =>
            {
                Interlocked.Increment(ref rejectedTransports);
                return new FakeDiscordIpcTransport(rejectHandshakeWithCloseMessage: "Invalid Client ID");
            },
            clock: () => now,
            reconnectInitialDelay: TimeSpan.FromMilliseconds(30),
            processId: 4242,
            applicationIdValidator: (_, _) => Task.FromResult(DiscordApplicationValidationResult.Valid("Mystral")),
            healthCheckInterval: TimeSpan.FromSeconds(30),
            deferStart: true);
        ipcRejected.PresenceUnavailable += (_, _) => Interlocked.Increment(ref ipcWarnings);
        ipcRejected.Start();

        WaitUntil(() => ipcRejected.State.Status == DiscordPresenceConnectionStatus.InvalidApplicationId);
        Thread.Sleep(150);
        Check.Equal(1, rejectedTransports);
        Check.Equal(1, ipcWarnings);
    }

    private static void WaitUntil(Func<bool> condition, int timeoutMilliseconds = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            Thread.Sleep(15);
        }

        throw new TimeoutException("Timed out waiting for Discord Rich Presence assertion.");
    }

    private sealed class FakeDiscordIpcTransport : IDiscordIpcTransport
    {
        private readonly string _readyUsername;
        private readonly bool _sendPingBeforeReady;
        private readonly string? _rejectHandshakeWithCloseMessage;
        private readonly object _sync = new();
        private readonly Queue<byte[]> _incomingChunks = new();
        private readonly List<(uint Opcode, string Json)> _sentFrames = [];
        private readonly List<DiscordActivity?> _setActivities = [];
        private byte[] _currentChunk = [];
        private int _currentOffset;
        private bool _connected;

        public FakeDiscordIpcTransport(
            string readyUsername = "User",
            bool sendPingBeforeReady = false,
            string? rejectHandshakeWithCloseMessage = null)
        {
            _readyUsername = readyUsername;
            _sendPingBeforeReady = sendPingBeforeReady;
            _rejectHandshakeWithCloseMessage = rejectHandshakeWithCloseMessage;
        }

        public bool IsConnected => _connected;
        public int PongCount { get; private set; }
        public int SetActivityCount { get { lock (_sync) { return _setActivities.Count; } } }
        public IReadOnlyList<(uint Opcode, string Json)> SentFrames { get { lock (_sync) { return _sentFrames.ToArray(); } } }

        public IReadOnlyList<DiscordActivity?> GetSetActivities()
        {
            lock (_sync)
            {
                return _setActivities.ToArray();
            }
        }

        public Task ConnectAsync(CancellationToken cancellationToken)
        {
            _connected = true;
            return Task.CompletedTask;
        }

        public Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        {
            var span = buffer.Span;
            var opcode = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(span[..4]);
            var length = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(4, 4));
            var json = Encoding.UTF8.GetString(span.Slice(8, length));

            lock (_sync)
            {
                _sentFrames.Add((opcode, json));
                if (opcode == DiscordIpcClient.OpcodePong)
                {
                    PongCount++;
                    return Task.CompletedTask;
                }

                if (opcode == DiscordIpcClient.OpcodeHandshake)
                {
                    if (_sendPingBeforeReady)
                    {
                        EnqueueResponse(DiscordIpcClient.OpcodePing, "{}");
                    }

                    if (!string.IsNullOrEmpty(_rejectHandshakeWithCloseMessage))
                    {
                        EnqueueResponse(
                            DiscordIpcClient.OpcodeClose,
                            JsonSerializer.Serialize(new { code = 4000, message = _rejectHandshakeWithCloseMessage }));
                    }
                    else
                    {
                        EnqueueResponse(
                            DiscordIpcClient.OpcodeFrame,
                            JsonSerializer.Serialize(new
                            {
                                cmd = "DISPATCH",
                                evt = "READY",
                                data = new
                                {
                                    v = 1,
                                    user = new { id = "1", username = _readyUsername, global_name = _readyUsername }
                                }
                            }));
                    }
                }
                else if (opcode == DiscordIpcClient.OpcodeFrame)
                {
                    using var doc = JsonDocument.Parse(json);
                    var cmd = doc.RootElement.GetProperty("cmd").GetString();
                    var nonce = doc.RootElement.GetProperty("nonce").GetString();
                    if (cmd == "SET_ACTIVITY")
                    {
                        var actEl = doc.RootElement.GetProperty("args").GetProperty("activity");
                        _setActivities.Add(ParseActivity(actEl));
                    }

                    EnqueueResponse(
                        DiscordIpcClient.OpcodeFrame,
                        JsonSerializer.Serialize(new { cmd, data = new { }, evt = (string?)null, nonce }));
                }
            }

            return Task.CompletedTask;
        }

        public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                while (_currentOffset >= _currentChunk.Length)
                {
                    if (_incomingChunks.Count == 0)
                    {
                        return Task.FromResult(0);
                    }

                    _currentChunk = _incomingChunks.Dequeue();
                    _currentOffset = 0;
                }

                var toCopy = Math.Min(buffer.Length, _currentChunk.Length - _currentOffset);
                _currentChunk.AsSpan(_currentOffset, toCopy).CopyTo(buffer.Span);
                _currentOffset += toCopy;
                return Task.FromResult(toCopy);
            }
        }

        public void Close()
        {
            _connected = false;
        }

        public void Dispose()
        {
            Close();
        }

        private void EnqueueResponse(uint opcode, string json)
        {
            var payload = Encoding.UTF8.GetBytes(json);
            _incomingChunks.Enqueue(DiscordIpcClient.EncodeFrame(opcode, payload));
        }

        private static DiscordActivity? ParseActivity(JsonElement el)
        {
            if (el.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            var type = el.GetProperty("type").GetInt32();
            var statusDisplayType = el.TryGetProperty("status_display_type", out var sdt) ? sdt.GetInt32() : 0;
            var details = el.GetProperty("details").GetString() ?? string.Empty;
            var state = el.TryGetProperty("state", out var st) ? st.GetString() : null;
            DiscordActivityTimestamps? timestamps = null;
            if (el.TryGetProperty("timestamps", out var ts) && ts.ValueKind == JsonValueKind.Object)
            {
                var start = ts.GetProperty("start").GetInt64();
                long? end = ts.TryGetProperty("end", out var endEl) ? endEl.GetInt64() : null;
                timestamps = new DiscordActivityTimestamps(start, end);
            }

            DiscordActivityAssets? assets = null;
            if (el.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Object)
            {
                var largeImage = assetsEl.TryGetProperty("large_image", out var li) ? li.GetString() : null;
                var largeText = assetsEl.TryGetProperty("large_text", out var lt) ? lt.GetString() : null;
                assets = new DiscordActivityAssets(largeImage, largeText);
            }

            return new DiscordActivity(type, statusDisplayType, details, state, timestamps, assets);
        }
    }
}

static class TaskbarPlaybackPolicyTests
{
    public static void MapsStatesAndRendersNativeGlyphs()
    {
        // Null and empty snapshots hide all three taskbar buttons.
        foreach (var emptyState in new[]
        {
            TaskbarPlaybackPolicy.FromSnapshot(null),
            TaskbarPlaybackPolicy.FromSnapshot(MediaSnapshot.Empty)
        })
        {
            Check.False(emptyState.Previous.IsVisible);
            Check.False(emptyState.PlayPause.IsVisible);
            Check.False(emptyState.Next.IsVisible);
            Check.False(emptyState.Previous.IsEnabled);
            Check.False(emptyState.PlayPause.IsEnabled);
            Check.False(emptyState.Next.IsEnabled);
        }

        // Playing session enables supported transport buttons and shows Pause.
        var playingSnapshot = Samples.Snapshot() with
        {
            HasSession = true,
            IsPlaying = true,
            CanPrevious = true,
            CanPause = true,
            CanPlay = false,
            CanNext = true
        };
        var playingState = TaskbarPlaybackPolicy.FromSnapshot(playingSnapshot);
        Check.True(playingState.Previous.IsVisible);
        Check.True(playingState.Previous.IsEnabled);
        Check.Equal("Previous", playingState.Previous.Description);
        Check.Equal(TaskbarPlaybackGlyph.Previous, playingState.Previous.Glyph);

        Check.True(playingState.PlayPause.IsVisible);
        Check.True(playingState.PlayPause.IsEnabled);
        Check.Equal("Pause", playingState.PlayPause.Description);
        Check.Equal(TaskbarPlaybackGlyph.Pause, playingState.PlayPause.Glyph);

        Check.True(playingState.Next.IsVisible);
        Check.True(playingState.Next.IsEnabled);
        Check.Equal("Next", playingState.Next.Description);
        Check.Equal(TaskbarPlaybackGlyph.Next, playingState.Next.Glyph);

        // Paused session with partial capabilities keeps all three visible and flips Play/Pause to Play.
        var pausedPartial = playingSnapshot with
        {
            IsPlaying = false,
            CanPrevious = false,
            CanNext = false,
            CanPause = false,
            CanPlay = true
        };
        var pausedPartialState = TaskbarPlaybackPolicy.FromSnapshot(pausedPartial);
        Check.True(pausedPartialState.Previous.IsVisible);
        Check.False(pausedPartialState.Previous.IsEnabled);
        Check.True(pausedPartialState.PlayPause.IsEnabled);
        Check.Equal("Play", pausedPartialState.PlayPause.Description);
        Check.Equal(TaskbarPlaybackGlyph.Play, pausedPartialState.PlayPause.Glyph);
        Check.True(pausedPartialState.Next.IsVisible);
        Check.False(pausedPartialState.Next.IsEnabled);

        // Uncontrollable play/pause disables the button while keeping the matching glyph.
        var lockedPlaying = TaskbarPlaybackPolicy.FromSnapshot(playingSnapshot with { IsPlaying = true, CanPlay = false, CanPause = false });
        Check.False(lockedPlaying.PlayPause.IsEnabled);
        Check.Equal(TaskbarPlaybackGlyph.Pause, lockedPlaying.PlayPause.Glyph);

        var lockedPaused = TaskbarPlaybackPolicy.FromSnapshot(playingSnapshot with { IsPlaying = false, CanPlay = false, CanPause = false });
        Check.False(lockedPaused.PlayPause.IsEnabled);
        Check.Equal(TaskbarPlaybackGlyph.Play, lockedPaused.PlayPause.Glyph);

        // Theme resolution prioritizes High Contrast, then Light taskbar, defaulting to Dark.
        Check.Equal(TaskbarPlaybackTheme.HighContrast, TaskbarPlaybackPolicy.ResolveTheme(highContrast: true, systemUsesLightTheme: true));
        Check.Equal(TaskbarPlaybackTheme.HighContrast, TaskbarPlaybackPolicy.ResolveTheme(highContrast: true, systemUsesLightTheme: false));
        Check.Equal(TaskbarPlaybackTheme.Light, TaskbarPlaybackPolicy.ResolveTheme(highContrast: false, systemUsesLightTheme: true));
        Check.Equal(TaskbarPlaybackTheme.Dark, TaskbarPlaybackPolicy.ResolveTheme(highContrast: false, systemUsesLightTheme: false));
        Check.Equal(TaskbarPlaybackTheme.Dark, TaskbarPlaybackPolicy.ResolveTheme(highContrast: false, systemUsesLightTheme: null));

        // Native vector glyphs are frozen, square 16x16 DrawingImages, theme-distinct, and cached.
        var lightPlay = IconImageSource.CreateTaskbarPlaybackIcon(TaskbarPlaybackGlyph.Play, isEnabled: true, TaskbarPlaybackTheme.Light);
        var lightPlayDisabled = IconImageSource.CreateTaskbarPlaybackIcon(TaskbarPlaybackGlyph.Play, isEnabled: false, TaskbarPlaybackTheme.Light);
        var darkPlay = IconImageSource.CreateTaskbarPlaybackIcon(TaskbarPlaybackGlyph.Play, isEnabled: true, TaskbarPlaybackTheme.Dark);
        var darkPause = IconImageSource.CreateTaskbarPlaybackIcon(TaskbarPlaybackGlyph.Pause, isEnabled: true, TaskbarPlaybackTheme.Dark);
        var lightPrev = IconImageSource.CreateTaskbarPlaybackIcon(TaskbarPlaybackGlyph.Previous, isEnabled: true, TaskbarPlaybackTheme.Light);
        var darkNext = IconImageSource.CreateTaskbarPlaybackIcon(TaskbarPlaybackGlyph.Next, isEnabled: true, TaskbarPlaybackTheme.Dark);

        foreach (var icon in new[] { lightPlay, lightPlayDisabled, darkPlay, darkPause, lightPrev, darkNext })
        {
            Check.True(icon.IsFrozen);
            Check.Equal(16.0, icon.Width);
            Check.Equal(16.0, icon.Height);
        }

        Check.Same(lightPlay, IconImageSource.CreateTaskbarPlaybackIcon(TaskbarPlaybackGlyph.Play, isEnabled: true, TaskbarPlaybackTheme.Light));
        Check.True(!ReferenceEquals(lightPlay, darkPlay));
        Check.True(!ReferenceEquals(lightPlay, lightPlayDisabled));
    }
}

static class GlassToolWindowTests
{
    private sealed class ProbeGlassToolWindow : GlassToolWindow
    {
        public readonly System.Windows.Controls.Border Surface = new();
        public readonly ScaleTransform Scale = new(1, 1);
        public readonly List<(bool Immediate, int Transparency)> AppearanceChanges = [];
        public bool ClosedHookCalled;

        public ProbeGlassToolWindow(AppSettingsService settingsService)
            : base(settingsService)
        {
            InitializeGlassPresentation(Surface, Scale);
        }

        public int CurrentEffectiveTransparency => EffectiveGlassTransparency;

        public void RunAnimateColor(GradientStop stop, Color color, bool immediate = false) =>
            AnimateColor(stop, color, immediate);

        public void RunAnimateBrushColor(Brush brush, Color color, bool immediate = false) =>
            AnimateBrushColor(brush, color, immediate);

        protected override void OnGlassAppearanceChanged(bool immediate)
        {
            AppearanceChanges.Add((immediate, EffectiveGlassTransparency));
        }

        protected override void OnGlassWindowClosed()
        {
            ClosedHookCalled = true;
        }
    }

    public static void EnforcesSharedToolWindowDefaultsAndSync()
    {
        Check.True(typeof(GlassToolWindow).IsAssignableFrom(typeof(BurningWindow)));
        Check.True(typeof(GlassToolWindow).IsAssignableFrom(typeof(ArtistPhotoPreviewWindow)));

        using var temp = TempDir.Create();
        var settingsPath = Path.Combine(temp.Path, "settings.json");
        var settingsService = new AppSettingsService(settingsPath, new MemorySecureCredentialStore());
        var window = new ProbeGlassToolWindow(settingsService);

        Check.True(window.ShowInTaskbar);
        Check.False(window.Topmost);
        Check.Null(window.Owner);
        Check.Equal(System.Windows.WindowStartupLocation.CenterScreen, window.WindowStartupLocation);
        Check.Equal(System.Windows.ResizeMode.NoResize, window.ResizeMode);
        Check.Equal(System.Windows.WindowStyle.None, window.WindowStyle);
        Check.True(window.AllowsTransparency);
        Check.Equal(0.0, window.Surface.Opacity);
        Check.Equal(0.96, window.Scale.ScaleX);
        Check.Equal(0.96, window.Scale.ScaleY);
        Check.Equal(AppearanceSettings.DefaultGlassTransparency, window.CurrentEffectiveTransparency);

        // Live slider preview applies immediately, clamps out-of-range values, and reverts on null.
        window.PreviewGlassTransparency(80);
        Check.Equal(80, window.CurrentEffectiveTransparency);
        Check.Equal(1, window.AppearanceChanges.Count);
        Check.True(window.AppearanceChanges[0].Immediate);
        Check.Equal(80, window.AppearanceChanges[0].Transparency);

        window.PreviewGlassTransparency(999);
        Check.Equal(AppearanceSettings.MaximumGlassTransparency, window.CurrentEffectiveTransparency);

        window.PreviewGlassTransparency(null);
        Check.Equal(AppearanceSettings.DefaultGlassTransparency, window.CurrentEffectiveTransparency);
        Check.True(window.AppearanceChanges[^1].Immediate);

        // Saving settings triggers non-immediate (animated) glass refresh.
        settingsService.Save(new AppSettings
        {
            Appearance = new AppearanceSettings { GlassTransparency = 25 }
        });
        Check.Equal(25, window.CurrentEffectiveTransparency);
        Check.False(window.AppearanceChanges[^1].Immediate);
        Check.Equal(25, window.AppearanceChanges[^1].Transparency);

        // Unloaded color helpers apply immediately and safely ignore frozen brushes.
        var stop = new GradientStop(Colors.Black, 0);
        var borderBrush = new SolidColorBrush(Colors.Black);
        var frozenBrush = new SolidColorBrush(Colors.Black);
        frozenBrush.Freeze();
        window.RunAnimateColor(stop, Colors.CornflowerBlue);
        window.RunAnimateBrushColor(borderBrush, Colors.SeaGreen);
        window.RunAnimateBrushColor(frozenBrush, Colors.Coral);
        Check.Equal(Colors.CornflowerBlue, stop.Color);
        Check.Equal(Colors.SeaGreen, borderBrush.Color);
        Check.Equal(Colors.Black, frozenBrush.Color);

        // Immediate close tears down without playing an animation and unsubscribes settings updates.
        var changesBeforeClose = window.AppearanceChanges.Count;
        window.CloseImmediately();
        Check.True(window.IsClosed);
        Check.True(window.IsClosingOrClosed);
        Check.True(window.ClosedHookCalled);

        settingsService.Save(new AppSettings
        {
            Appearance = new AppearanceSettings { GlassTransparency = 70 }
        });
        window.PreviewGlassTransparency(90);
        Check.Equal(changesBeforeClose, window.AppearanceChanges.Count);

        // Gallery identity recognizes matching galleries and detects changed URLs, order, or bitmaps.
        var imageA = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 10, 20, 30, 255 }, 4);
        imageA.Freeze();
        var imageB = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 40, 50, 60, 255 }, 4);
        imageB.Freeze();
        var itemA = new ArtistPreviewPhotoItem(imageA, "https://commons.wikimedia.org/wiki/File:A.jpg", "Author A", "CC BY 4.0", "");
        var itemB = new ArtistPreviewPhotoItem(imageB, "https://commons.wikimedia.org/wiki/File:B.jpg", "Author B", "CC BY 4.0", "");
        var itemAUpper = new ArtistPreviewPhotoItem(imageA, "https://COMMONS.WIKIMEDIA.ORG/wiki/File:A.jpg", "Author A", "CC BY 4.0", "");

        Check.True(ArtistPhotoPreviewWindow.AreSameGallery([itemA, itemB], [itemAUpper, itemB]));
        Check.False(ArtistPhotoPreviewWindow.AreSameGallery([itemA, itemB], [itemB, itemA]));
        Check.False(ArtistPhotoPreviewWindow.AreSameGallery([itemA], [itemA, itemB]));
        Check.False(ArtistPhotoPreviewWindow.AreSameGallery([itemA], [itemA with { Preview = imageB }]));
    }
}

sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mystral-tests-" + Guid.NewGuid().ToString("N"));

    private TempDir()
    {
        Directory.CreateDirectory(Path);
    }

    public static TempDir Create()
    {
        return new TempDir();
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch
        {
        }
    }
}

static class ScrobblingRowSeparatorTests
{
    public static void SeparatorsAppearOnlyBetweenMultipleServers()
    {
        Check.False(SettingsWindow.ShouldShowScrobblingRowSeparator(0, 0));
        Check.False(SettingsWindow.ShouldShowScrobblingRowSeparator(0, 1));
        Check.True(SettingsWindow.ShouldShowScrobblingRowSeparator(0, 2));
        Check.False(SettingsWindow.ShouldShowScrobblingRowSeparator(1, 2));
        Check.True(SettingsWindow.ShouldShowScrobblingRowSeparator(0, 3));
        Check.True(SettingsWindow.ShouldShowScrobblingRowSeparator(1, 3));
        Check.False(SettingsWindow.ShouldShowScrobblingRowSeparator(2, 3));
        Check.False(SettingsWindow.ShouldShowScrobblingRowSeparator(-1, 2));
    }
}

static class BurnPrecisionLookupTests
{
    public static void BuildsProgressiveMultiFieldQueriesAndCriteria()
    {
        // Reject empty or non-track-identifying inputs.
        Check.False(MusicBrainzService.HasSufficientLookupCriteria(new MusicBrainzTrackQuery()));
        Check.False(MusicBrainzService.HasSufficientLookupCriteria(new MusicBrainzTrackQuery(Genre: "Rock")));
        Check.False(MusicBrainzService.HasSufficientLookupCriteria(new MusicBrainzTrackQuery(Year: "1997")));
        Check.False(MusicBrainzService.HasSufficientLookupCriteria(new MusicBrainzTrackQuery(Artist: "Daft Punk")));
        Check.False(MusicBrainzService.HasSufficientLookupCriteria(new MusicBrainzTrackQuery(Duration: TimeSpan.FromMinutes(3))));
        Check.False(MusicBrainzService.HasSufficientLookupCriteria(new MusicBrainzTrackQuery(Artist: "Daft Punk", Album: "Discovery")));

        // Accept title, ISRC, or strong titleless combinations.
        Check.True(MusicBrainzService.HasSufficientLookupCriteria(new MusicBrainzTrackQuery(Title: "Time")));
        Check.True(MusicBrainzService.HasSufficientLookupCriteria(new MusicBrainzTrackQuery(Isrc: "GBAYE0601498")));
        Check.True(MusicBrainzService.HasSufficientLookupCriteria(new MusicBrainzTrackQuery(Album: "Discovery", TrackNumber: "4")));
        Check.True(MusicBrainzService.HasSufficientLookupCriteria(new MusicBrainzTrackQuery(Artist: "Daft Punk", Album: "Discovery", Duration: TimeSpan.FromSeconds(224))));
        Check.True(MusicBrainzService.HasSufficientLookupCriteria(new MusicBrainzTrackQuery(Artist: "Daft Punk", TrackNumber: "4", Year: "2001")));
        Check.True(MusicBrainzService.HasSufficientLookupCriteria(new MusicBrainzTrackQuery(Album: "Discovery", TrackTotal: "14", Duration: TimeSpan.FromSeconds(224))));

        var fullQueries = MusicBrainzService.BuildRecordingQueryStrings(new MusicBrainzTrackQuery(
            Title: "Time",
            Artist: "Pink Floyd",
            Album: "The Dark Side of the Moon (2011 Remaster)",
            Genre: "progressive rock",
            Year: "1973",
            TrackNumber: "04",
            TrackTotal: "10"));
        Check.True(fullQueries.Count is >= 2 and <= 4, $"Expected 2-4 queries, got {fullQueries.Count}.");
        Check.Contains("recording:\"Time\"", fullQueries[0]);
        Check.Contains("(creditname:\"Pink Floyd\" OR artistname:\"Pink Floyd\")", fullQueries[0]);
        Check.Contains("release:\"The Dark Side of the Moon (2011 Remaster)\"", fullQueries[0]);
        Check.Contains("date:1973*", fullQueries[0]);
        Check.Contains("tnum:4", fullQueries[0]);
        Check.Contains("tracks:10", fullQueries[0]);
        Check.Contains("tag:\"progressive rock\"", fullQueries[0]);
        // Tier 2 drops tag/tracks/edition suffix while preserving core identity.
        Check.Contains("release:\"The Dark Side of the Moon\"", fullQueries[1]);
        Check.False(fullQueries[1].Contains("tag:", StringComparison.Ordinal));
        Check.False(fullQueries[1].Contains("tracks:", StringComparison.Ordinal));

        var titlelessQueries = MusicBrainzService.BuildRecordingQueryStrings(new MusicBrainzTrackQuery(
            Artist: "Daft Punk",
            Album: "Discovery",
            TrackNumber: "4",
            TrackTotal: "14",
            Year: "2001",
            Duration: TimeSpan.FromSeconds(224)));
        Check.True(titlelessQueries.Count >= 2);
        Check.Contains("release:\"Discovery\"", titlelessQueries[0]);
        Check.Contains("tnum:4", titlelessQueries[0]);
        Check.Contains("tracks:14", titlelessQueries[0]);
        Check.Contains("date:2001*", titlelessQueries[0]);
        Check.Contains("dur:[209000 TO 239000]", titlelessQueries[0]);
        Check.False(titlelessQueries[0].Contains("recording:", StringComparison.Ordinal));

        var isrcWithMetadata = MusicBrainzService.BuildRecordingQueryStrings(new MusicBrainzTrackQuery(
            Title: "Time",
            Artist: "Pink Floyd",
            Isrc: "GBAYE0601498"));
        Check.True(isrcWithMetadata.Count >= 2);
        Check.Equal("isrc:\"GBAYE0601498\"", isrcWithMetadata[0]);
        Check.Contains("recording:\"Time\"", isrcWithMetadata[1]);
    }

    public static void UsesAllFieldsForEditionPrecisionTitlelessAndIsrcFallback()
    {
        var originalCover = new byte[] { 10, 20, 30, 40 };
        var deluxeCover = new byte[] { 99, 98, 97, 96 };
        var seenQueries = new List<string>();

        var handler = new FakeHttpMessageHandler(request =>
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI was missing.");
            if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                var query = Uri.UnescapeDataString(uri.Query);
                seenQueries.Add(query);

                // Scenario 1: strict tag misses in Tier 1, succeeds in Tier 2, and
                // Year + TrackNumber + TrackTotal select the 1973 10-track edition over the 2011 16-track deluxe.
                if (query.Contains("recording:\"Time\"", StringComparison.Ordinal))
                {
                    if (query.Contains("tag:\"Prog Rock\"", StringComparison.Ordinal))
                    {
                        return new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new StringContent("""{"recordings":[]}""", Encoding.UTF8, "application/json")
                        };
                    }

                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""
                            {
                              "recordings": [{
                                "id": "rec-time",
                                "score": 100,
                                "title": "Time",
                                "length": 413000,
                                "first-release-date": "1973-03-01",
                                "artist-credit": [{ "name": "Pink Floyd" }],
                                "tags": [{ "count": 20, "name": "progressive rock" }],
                                "releases": [
                                  {
                                    "id": "rel-2011-deluxe",
                                    "title": "The Dark Side of the Moon",
                                    "status": "Official",
                                    "date": "2011-09-26",
                                    "release-group": { "id": "rg-dsotm", "primary-type": "Album" },
                                    "media": [{ "format": "CD", "track-count": 16, "track": [{ "number": "6", "position": 6 }] }]
                                  },
                                  {
                                    "id": "rel-1973-orig",
                                    "title": "The Dark Side of the Moon",
                                    "status": "Official",
                                    "date": "1973-03-01",
                                    "release-group": { "id": "rg-dsotm", "primary-type": "Album" },
                                    "media": [{ "format": "CD", "track-count": 10, "track": [{ "number": "4", "position": 4 }] }]
                                  }
                                ]
                              }]
                            }
                            """, Encoding.UTF8, "application/json")
                    };
                }

                // Scenario 2: titleless lookup via Artist + Album + Track # + Duration.
                if (query.Contains("release:\"Discovery\"", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""
                            {
                              "recordings": [
                                {
                                  "id": "rec-one-more-time",
                                  "score": 100,
                                  "title": "One More Time",
                                  "length": 320000,
                                  "artist-credit": [{ "name": "Daft Punk" }],
                                  "releases": [{
                                    "id": "rel-discovery",
                                    "title": "Discovery",
                                    "status": "Official",
                                    "date": "2001-03-12",
                                    "media": [{ "format": "CD", "track-count": 14, "track": [{ "number": "1", "position": 1 }] }]
                                  }]
                                },
                                {
                                  "id": "rec-hbfs",
                                  "score": 92,
                                  "title": "Harder, Better, Faster, Stronger",
                                  "length": 224500,
                                  "artist-credit": [{ "name": "Daft Punk" }],
                                  "tags": [{ "count": 15, "name": "french house" }],
                                  "releases": [{
                                    "id": "rel-discovery",
                                    "title": "Discovery",
                                    "status": "Official",
                                    "date": "2001-03-12",
                                    "media": [{ "format": "CD", "track-count": 14, "track": [{ "number": "4", "position": 4 }] }]
                                  }]
                                }
                              ]
                            }
                            """, Encoding.UTF8, "application/json")
                    };
                }

                // Scenario 3: ISRC returns a recording that contradicts user-edited Title + Artist -> falls back!
                if (query.Contains("isrc:\"OLDISRC00001\"", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""
                            {
                              "recordings": [{
                                "id": "rec-old-file",
                                "score": 100,
                                "title": "Completely Different Song",
                                "artist-credit": [{ "name": "Original File Artist" }],
                                "releases": [{ "id": "rel-old", "title": "Old Album", "media": [] }]
                              }]
                            }
                            """, Encoding.UTF8, "application/json")
                    };
                }

                if (query.Contains("recording:\"Edited Song\"", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""
                            {
                              "recordings": [{
                                "id": "rec-edited",
                                "score": 98,
                                "title": "Edited Song",
                                "artist-credit": [{ "name": "Edited Artist" }],
                                "releases": [{ "id": "rel-edited", "title": "Edited Album", "date": "2024", "media": [] }]
                              }]
                            }
                            """, Encoding.UTF8, "application/json")
                    };
                }

                throw new InvalidOperationException("Unexpected MusicBrainz query: " + query);
            }

            if (uri.Host.Equals("coverartarchive.org", StringComparison.OrdinalIgnoreCase))
            {
                if (uri.AbsolutePath.Equals("/release/rel-1973-orig/", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""
                            {"images":[{"approved":true,"front":true,"types":["Front"],"image":"https://assets.test/orig-1973","thumbnails":{}}]}
                            """, Encoding.UTF8, "application/json")
                    };
                }

                if (uri.AbsolutePath.Equals("/release/rel-2011-deluxe/", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""
                            {"images":[{"approved":true,"front":true,"types":["Front"],"image":"https://assets.test/deluxe-2011","thumbnails":{}}]}
                            """, Encoding.UTF8, "application/json")
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            if (uri.Equals(new Uri("https://assets.test/orig-1973")))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(originalCover) };
            }

            if (uri.Equals(new Uri("https://assets.test/deluxe-2011")))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(deluxeCover) };
            }

            throw new InvalidOperationException("Unexpected request: " + uri);
        });

        using var client = new HttpClient(handler);
        using var service = new MusicBrainzService(client);

        // 1. Edition disambiguation + genre fallback
        var editionMatch = service.FetchTrackDataAsync(new MusicBrainzTrackQuery(
                Title: "Time",
                Artist: "Pink Floyd",
                Album: "The Dark Side of the Moon",
                Genre: "Prog Rock",
                Year: "1973",
                TrackNumber: "4",
                TrackTotal: "10",
                Duration: TimeSpan.FromSeconds(413)))
            .GetAwaiter()
            .GetResult();
        Check.NotNull(editionMatch);
        Check.Equal("1973", editionMatch!.Year);
        Check.Equal("4", editionMatch.TrackNumber);
        Check.Equal("10", editionMatch.TrackTotal);
        Check.Equal("progressive rock", editionMatch.Genre);
        Check.Sequence(originalCover, editionMatch.CoverArtwork!);

        // 2. Titleless lookup via Artist + Album + Track # + Duration
        var titlelessMatch = service.FetchTrackDataAsync(new MusicBrainzTrackQuery(
                Artist: "Daft Punk",
                Album: "Discovery",
                TrackNumber: "4",
                Duration: TimeSpan.FromSeconds(224)))
            .GetAwaiter()
            .GetResult();
        Check.NotNull(titlelessMatch);
        Check.Equal("Harder, Better, Faster, Stronger", titlelessMatch!.Title);
        Check.Equal("Daft Punk", titlelessMatch.Artist);
        Check.Equal("Discovery", titlelessMatch.Album);
        Check.Equal("2001", titlelessMatch.Year);
        Check.Equal("4", titlelessMatch.TrackNumber);
        Check.Equal("14", titlelessMatch.TrackTotal);

        // 3. Stale/contradicted ISRC falls through to user-edited Title + Artist
        var overriddenMatch = service.FetchTrackDataAsync(new MusicBrainzTrackQuery(
                Title: "Edited Song",
                Artist: "Edited Artist",
                Isrc: "OLDISRC00001"))
            .GetAwaiter()
            .GetResult();
        Check.NotNull(overriddenMatch);
        Check.Equal("Edited Song", overriddenMatch!.Title);
        Check.Equal("Edited Artist", overriddenMatch.Artist);
        Check.Equal("2024", overriddenMatch.Year);
    }
}

static class HtmlHelpServiceTests
{
    public static void ExtractsBundledChmAndTracksFirstTimeSilently()
    {
        using var temp = TempDir.Create();
        var cacheDir = Path.Combine(temp.Path, "help");
        Directory.CreateDirectory(cacheDir);
        var stalePath = Path.Combine(cacheDir, "MystralBurnGuide-stale0000000.chm");
        File.WriteAllBytes(stalePath, "stale"u8.ToArray());

        var launchedPaths = new List<string>();
        var failingService = new HtmlHelpService(HelpGuide.Burn, cacheDir,
            launchHelpViewer: _ => false);

        var settingsPath = Path.Combine(temp.Path, "settings.json");
        var settingsService = new AppSettingsService(settingsPath, new MemorySecureCredentialStore());
        var settingsChangedCount = 0;
        settingsService.SettingsChanged += (_, _) => settingsChangedCount++;

        Check.False(settingsService.Settings.Behavior.HasSeenBurnWelcomeGuide);

        // A failed viewer launch must not consume the first-time welcome state.
        Check.False(failingService.TryShowFirstTimeWelcome(settingsService));
        Check.False(settingsService.Settings.Behavior.HasSeenBurnWelcomeGuide);
        Check.Equal(0, settingsChangedCount);

        var service = new HtmlHelpService(HelpGuide.Burn, cacheDir,
            launchHelpViewer: path =>
            {
                launchedPaths.Add(path);
                return true;
            });

        // First open extracts the bundled CHM, launches once, removes stale cache files,
        // and persists HasSeenBurnWelcomeGuide without raising SettingsChanged.
        Check.True(service.TryShowFirstTimeWelcome(settingsService));
        Check.Equal(1, launchedPaths.Count);
        Check.True(File.Exists(launchedPaths[0]), "Extracted CHM file should exist.");
        var chmBytes = File.ReadAllBytes(launchedPaths[0]);
        Check.True(chmBytes.Length > 10_000, "Bundled CHM guide should contain compiled help topics.");
        Check.Equal((byte)'I', chmBytes[0]);
        Check.Equal((byte)'T', chmBytes[1]);
        Check.Equal((byte)'S', chmBytes[2]);
        Check.Equal((byte)'F', chmBytes[3]);
        Check.False(File.Exists(stalePath));
        Check.True(settingsService.Settings.Behavior.HasSeenBurnWelcomeGuide);
        Check.Equal(0, settingsChangedCount);

        // Persisted across restarts.
        var reloaded = new AppSettingsService(settingsPath, new MemorySecureCredentialStore());
        Check.True(reloaded.Settings.Behavior.HasSeenBurnWelcomeGuide);

        // Second entry does not auto-open again, while explicit Help button / F1 still opens.
        Check.False(service.TryShowFirstTimeWelcome(reloaded));
        Check.Equal(1, launchedPaths.Count);
        Check.True(service.TryOpenGuide());
        Check.Equal(2, launchedPaths.Count);
        Check.Equal(launchedPaths[0], launchedPaths[1]);

        Check.False(reloaded.Settings.Behavior.HasSeenDownloadWelcomeGuide);
        reloaded.SettingsChanged += (_, _) => settingsChangedCount++;
        var download = new HtmlHelpService(HelpGuide.Download, cacheDir, launchHelpViewer: path =>
        {
            launchedPaths.Add(path);
            return true;
        });
        Check.True(download.TryShowFirstTimeWelcome(reloaded));
        Check.Equal(3, launchedPaths.Count);
        Check.True(Path.GetFileName(launchedPaths[2]).StartsWith("MystralDownloadGuide-"));
        Check.True(File.Exists(launchedPaths[0]));
        var guide = File.ReadAllBytes(launchedPaths[2]);
        Check.True(guide.AsSpan().StartsWith("ITSF"u8));
        foreach (var topic in new[] { "welcome", "setup", "results", "tags", "turbo", "trouble" })
            Check.Contains($"/{topic}.htm", Encoding.ASCII.GetString(guide));
        var restarted = new AppSettingsService(settingsPath, new MemorySecureCredentialStore());
        Check.True(restarted.Settings.Behavior.HasSeenBurnWelcomeGuide);
        Check.True(restarted.Settings.Behavior.HasSeenDownloadWelcomeGuide);
        Check.False(download.TryShowFirstTimeWelcome(restarted));
        Check.Equal(0, settingsChangedCount);
        Check.True(download.TryOpenGuide());
        Check.Equal(launchedPaths[2], launchedPaths[3]);
    }
}

static class AssetCacheServiceTests
{
    private sealed record SamplePayload(string Title, int Count);
    private sealed record SampleMeta(string Source, int Width);
    private sealed record SampleIndex(string BlobKey);

    public static void PersistsExpiresPrunesAndToleratesCorruption()
    {
        var tempRoot = CreateTempDir();
        try
        {
            var now = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
            var cacheDir = Path.Combine(tempRoot, "cache");
            using var cache = new AssetCacheService(
                cacheDir,
                enabled: true,
                maxBytes: 10 * 1024 * 1024,
                clock: () => now);

            // JSON round-trip, schema version mismatch, and TTL expiration.
            cache.SetJson(AssetCacheCategory.MusicInfo, "track-1", new SamplePayload("Around the World", 42), TimeSpan.FromHours(2), schemaVersion: 1);
            var hit = cache.TryGetJson<SamplePayload>(AssetCacheCategory.MusicInfo, "track-1", schemaVersion: 1);
            Check.NotNull(hit);
            Check.Equal("Around the World", hit!.Title);
            Check.Equal(42, hit.Count);
            Check.Equal(1L, cache.SessionHitCount);

            // Schema mismatch deletes stale entry and returns miss.
            Check.Null(cache.TryGetJson<SamplePayload>(AssetCacheCategory.MusicInfo, "track-1", schemaVersion: 2));
            Check.Null(cache.TryGetJson<SamplePayload>(AssetCacheCategory.MusicInfo, "track-1", schemaVersion: 1));

            // TTL expiry via deterministic clock.
            cache.SetJson(AssetCacheCategory.Lyrics, "lyric-1", new SamplePayload("Synced", 1), TimeSpan.FromMinutes(30));
            now = now.AddMinutes(31);
            Check.Null(cache.TryGetJson<SamplePayload>(AssetCacheCategory.Lyrics, "lyric-1"));

            // Binary envelope with metadata & raw bytes.
            var rawImage = Png(2, 2, new byte[16]);
            cache.SetBinary(AssetCacheCategory.ArtistPhotos, "artist-photo-1", rawImage, new SampleMeta("https://commons.wikimedia.org/wiki/File:Test.png", 512), TimeSpan.FromDays(5));
            var binaryHit = cache.TryGetBinary<SampleMeta>(AssetCacheCategory.ArtistPhotos, "artist-photo-1");
            Check.NotNull(binaryHit);
            Check.Sequence(rawImage, binaryHit!.Data);
            Check.Equal(512, binaryHit.Metadata.Width);

            // Max payload bound rejects oversized cached entries and removes them.
            Check.Null(cache.TryGetBinary<SampleMeta>(AssetCacheCategory.ArtistPhotos, "artist-photo-1", maxPayloadBytes: 4));
            Check.Null(cache.TryGetBinary<SampleMeta>(AssetCacheCategory.ArtistPhotos, "artist-photo-1"));

            // Raw bytes + index entry: index counts toward bytes but does not inflate ItemCount.
            cache.SetBytes(AssetCacheCategory.AlbumCovers, "cover-blob:https://example.test/a.jpg", rawImage, TimeSpan.FromDays(5));
            cache.SetIndexJson(AssetCacheCategory.AlbumCovers, "online-cover:song-1", new SampleIndex("cover-blob:https://example.test/a.jpg"), TimeSpan.FromDays(5));
            cache.SetIndexJson(AssetCacheCategory.AlbumCovers, "online-cover:song-2", new SampleIndex("cover-blob:https://example.test/a.jpg"), TimeSpan.FromDays(5));
            var stats = cache.GetStats();
            var coversStats = stats.Categories.Single(c => c.Category == AssetCacheCategory.AlbumCovers);
            Check.Equal(1, coversStats.ItemCount);
            Check.True(coversStats.TotalBytes > rawImage.Length);

            // Corrupt binary and JSON files are tolerated, deleted, and treated as misses.
            var corruptCachePath = Path.Combine(cache.GetCategoryDirectory(AssetCacheCategory.ProfileAvatars), AssetCacheService.HashKey("corrupt-bin") + ".cache");
            Directory.CreateDirectory(Path.GetDirectoryName(corruptCachePath)!);
            File.WriteAllBytes(corruptCachePath, [1, 2, 3, 4, 5]);
            Check.Null(cache.TryGetBytes(AssetCacheCategory.ProfileAvatars, "corrupt-bin"));
            Check.False(File.Exists(corruptCachePath));

            var corruptJsonPath = Path.Combine(cache.GetCategoryDirectory(AssetCacheCategory.MusicInfo), AssetCacheService.HashKey("corrupt-json") + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(corruptJsonPath)!);
            File.WriteAllText(corruptJsonPath, "{not valid json");
            Check.Null(cache.TryGetJson<SamplePayload>(AssetCacheCategory.MusicInfo, "corrupt-json"));
            Check.False(File.Exists(corruptJsonPath));

            // Byte size formatting.
            Check.Equal("0 B", AssetCacheService.FormatByteSize(0));
            Check.Equal("512 B", AssetCacheService.FormatByteSize(512));
            Check.Contains("KB", AssetCacheService.FormatByteSize(2048));
            Check.Contains("MB", AssetCacheService.FormatByteSize(5 * 1024 * 1024));
            Check.Contains("GB", AssetCacheService.FormatByteSize(2L * 1024 * 1024 * 1024));

            // Settings persistence and normalization for AssetCacheSettings.
            var settingsPath = Path.Combine(tempRoot, "settings.json");
            var settingsService = new AppSettingsService(settingsPath);
            Check.True(settingsService.Settings.Cache.Enabled);
            Check.Equal(AssetCacheSettings.DefaultMaxSizeMegabytes, settingsService.Settings.Cache.MaxSizeMegabytes);

            settingsService.Save(settingsService.Settings with
            {
                Cache = new AssetCacheSettings { Enabled = false, MaxSizeMegabytes = 0 }
            });
            var reloaded = new AppSettingsService(settingsPath);
            Check.False(reloaded.Settings.Cache.Enabled);
            Check.Equal(0, reloaded.Settings.Cache.MaxSizeMegabytes);
            Check.Equal(0L, reloaded.Settings.Cache.MaxBytes);

            Check.Equal(AssetCacheSettings.DefaultMaxSizeMegabytes, AssetCacheSettings.NormalizeMaxSizeMegabytes(-5));
            Check.Equal(AssetCacheSettings.MinimumMaxSizeMegabytes, AssetCacheSettings.NormalizeMaxSizeMegabytes(1));
            Check.Equal(AssetCacheSettings.MaximumMaxSizeMegabytes, AssetCacheSettings.NormalizeMaxSizeMegabytes(99999));
            Check.Equal(0, AssetCacheSettings.NormalizeMaxSizeMegabytes(0));
        }
        finally
        {
            TryDeleteTempDir(tempRoot);
        }
    }

    public static void EnforcesStorageLimitsLruAnimatedSubBudgetAndClearHooks()
    {
        var tempRoot = CreateTempDir();
        try
        {
            var now = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
            var cacheDir = Path.Combine(tempRoot, "cache");
            var legacyDir = Path.Combine(tempRoot, "legacy-animated-artwork");
            Directory.CreateDirectory(legacyDir);
            File.WriteAllBytes(Path.Combine(legacyDir, "old.mp4"), new byte[128]);

            using var cache = new AssetCacheService(
                cacheDir,
                enabled: true,
                maxBytes: 2600,
                clock: () => now,
                legacyAnimatedArtworkDirectories: [legacyDir]);

            // Write 3 ~900-byte binary entries at t=0, t+2h, t+4h.
            var chunk = new byte[900];
            Array.Fill(chunk, (byte)0x41);
            cache.SetBytes(AssetCacheCategory.AlbumCovers, "old-cover", chunk, TimeSpan.FromDays(10));
            now = now.AddHours(2);
            cache.SetBytes(AssetCacheCategory.AlbumCovers, "mid-cover", chunk, TimeSpan.FromDays(10));
            now = now.AddHours(2);
            cache.SetBytes(AssetCacheCategory.AlbumCovers, "new-cover", chunk, TimeSpan.FromDays(10));

            // Touch "old-cover" at t+6h (>1h throttle) so "mid-cover" becomes least recently used.
            now = now.AddHours(2);
            Check.NotNull(cache.TryGetBytes(AssetCacheCategory.AlbumCovers, "old-cover"));

            cache.PruneAsync().GetAwaiter().GetResult();
            Check.NotNull(cache.TryGetBytes(AssetCacheCategory.AlbumCovers, "old-cover"));
            Check.Null(cache.TryGetBytes(AssetCacheCategory.AlbumCovers, "mid-cover"));
            Check.NotNull(cache.TryGetBytes(AssetCacheCategory.AlbumCovers, "new-cover"));

            // Animated covers fairness sub-budget (50% of 4000 = 2000 bytes) evicts oldest videos without wiping lyrics.
            cache.Configure(enabled: true, maxBytes: 4000);
            cache.SetJson(AssetCacheCategory.Lyrics, "keep-lyric", new SamplePayload("Keep me", 1), TimeSpan.FromDays(10));
            var animDir = cache.GetCategoryDirectory(AssetCacheCategory.AnimatedCovers);
            Directory.CreateDirectory(animDir);

            var anim1 = cache.GetAnimatedCoverFilePath("artist|album1");
            File.WriteAllBytes(anim1, new byte[1200]);
            cache.RecordExternalFileWritten(AssetCacheCategory.AnimatedCovers, anim1);

            now = now.AddHours(2);
            var anim2 = cache.GetAnimatedCoverFilePath("artist|album2");
            File.WriteAllBytes(anim2, new byte[1200]);
            cache.RecordExternalFileWritten(AssetCacheCategory.AnimatedCovers, anim2);

            cache.PruneAsync().GetAwaiter().GetResult();
            Check.False(File.Exists(anim1));
            Check.True(File.Exists(anim2));
            Check.NotNull(cache.TryGetJson<SamplePayload>(AssetCacheCategory.Lyrics, "keep-lyric"));

            // Selective clear invokes PrepareForClearAsync BEFORE deletion and CacheCleared AFTER deletion.
            var eventsOrder = new List<string>();
            cache.PrepareForClearAsync = categories =>
            {
                eventsOrder.Add("prepare:" + string.Join(',', categories.OrderBy(c => c)));
                return Task.CompletedTask;
            };
            cache.CacheCleared += (_, args) =>
            {
                eventsOrder.Add("cleared:" + args.ClearedAll + ":" + string.Join(',', args.Categories.OrderBy(c => c)));
            };

            var selective = cache.ClearAsync([AssetCacheCategory.Lyrics]).GetAwaiter().GetResult();
            Check.Equal(1, selective.DeletedItemCount);
            Check.Equal(0, selective.SkippedLockedCount);
            Check.Equal(2, eventsOrder.Count);
            Check.Equal("prepare:Lyrics", eventsOrder[0]);
            Check.Equal("cleared:False:Lyrics", eventsOrder[1]);
            Check.Null(cache.TryGetJson<SamplePayload>(AssetCacheCategory.Lyrics, "keep-lyric"));
            Check.NotNull(cache.TryGetBytes(AssetCacheCategory.AlbumCovers, "old-cover"));

            // Locked-file resilience during ClearAsync: skips locked file and still clears unlocked files.
            using (new FileStream(anim2, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var lockedResult = cache.ClearAsync([AssetCacheCategory.AnimatedCovers, AssetCacheCategory.AlbumCovers])
                    .GetAwaiter()
                    .GetResult();
                Check.Equal(1, lockedResult.SkippedLockedCount);
                Check.True(lockedResult.DeletedItemCount >= 2);
                Check.True(File.Exists(anim2));
            }

            // Once unlocked, clearing removes it completely.
            var finalClear = cache.ClearAsync().GetAwaiter().GetResult();
            Check.Equal(0, finalClear.SkippedLockedCount);
            Check.False(File.Exists(anim2));
            Check.Equal(0, cache.GetStats().TotalItemCount);

            // Disabled cache does not read or write disk files.
            cache.Configure(enabled: false, maxBytes: 4000);
            cache.SetJson(AssetCacheCategory.Lyrics, "disabled-key", new SamplePayload("Nope", 0), TimeSpan.FromDays(1));
            Check.Null(cache.TryGetJson<SamplePayload>(AssetCacheCategory.Lyrics, "disabled-key"));
            Check.Equal(0, cache.GetStats().TotalItemCount);

            // Background maintenance cleans legacy animated-artwork directory.
            cache.StartBackgroundMaintenance(TimeSpan.Zero);
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (Directory.Exists(legacyDir) && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(25);
            }
            Check.False(Directory.Exists(legacyDir));
        }
        finally
        {
            TryDeleteTempDir(tempRoot);
        }
    }

    public static void PersistsLyricsWikimediaItunesAndGlobeAvatarsAcrossRestarts()
    {
        var tempRoot = CreateTempDir();
        try
        {
            using var cache = new AssetCacheService(Path.Combine(tempRoot, "cache"));

            // 1. LyricsService: positive word-timed multi-singer hits persist across restarts; NotFound does not.
            var lyricsCalls = 0;
            var lrclibHandler = new FakeHttpMessageHandler(request =>
            {
                lyricsCalls++;
                var query = request.RequestUri?.Query ?? string.Empty;
                if (query.Contains("Missing", StringComparison.OrdinalIgnoreCase))
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                return Json(new
                {
                    id = 77,
                    trackName = "Duet Song",
                    artistName = "Artist A & Artist B",
                    albumName = "Album",
                    duration = 200.0,
                    instrumental = false,
                    plainLyrics = "Hello world\nReply line",
                    syncedLyrics = "[00:01.00]v1:<00:01.00>Hello <00:01.50>world\n[00:03.00]v2:Reply line (echo)"
                });
            });

            using (var client1 = new HttpClient(lrclibHandler) { BaseAddress = new Uri("https://lrclib.net") })
            using (var lyrics1 = new LyricsService(client1, lyricsPlusHttpClient: null, assetCache: cache))
            {
                var found = lyrics1.GetLyricsAsync("Duet Song", "Artist A & Artist B", "Album", TimeSpan.FromSeconds(200), PlayerLyricsProvider.Lrclib, CancellationToken.None)
                    .GetAwaiter().GetResult();
                Check.Equal(LyricsStatus.Synced, found.Status);
                Check.True(found.HasWordTiming);
                Check.True(found.HasSecondaryVocals);
                Check.Equal("echo", found.SyncedLines[1].BackgroundText);
                Check.Equal(1, lyricsCalls);

                var missing = lyrics1.GetLyricsAsync("Missing Track", "Nobody", "", TimeSpan.FromSeconds(180), PlayerLyricsProvider.Lrclib, CancellationToken.None)
                    .GetAwaiter().GetResult();
                Check.Equal(LyricsStatus.NotFound, missing.Status);
            }

            var callsBeforeRestart = lyricsCalls;
            using (var client2 = new HttpClient(lrclibHandler) { BaseAddress = new Uri("https://lrclib.net") })
            using (var lyrics2 = new LyricsService(client2, lyricsPlusHttpClient: null, assetCache: cache))
            {
                var fromDisk = lyrics2.GetLyricsAsync("Duet Song", "Artist A & Artist B", "Album", TimeSpan.FromSeconds(200), PlayerLyricsProvider.Lrclib, CancellationToken.None)
                    .GetAwaiter().GetResult();
                Check.Equal(LyricsStatus.Synced, fromDisk.Status);
                Check.True(fromDisk.HasWordTiming);
                Check.True(fromDisk.HasSecondaryVocals);
                Check.Equal("echo", fromDisk.SyncedLines[1].BackgroundText);
                Check.Equal(callsBeforeRestart, lyricsCalls);

                // NotFound was not persisted on disk, so the new instance tries the network again.
                var missingAgain = lyrics2.GetLyricsAsync("Missing Track", "Nobody", "", TimeSpan.FromSeconds(180), PlayerLyricsProvider.Lrclib, CancellationToken.None)
                    .GetAwaiter().GetResult();
                Check.Equal(LyricsStatus.NotFound, missingAgain.Status);
                Check.True(lyricsCalls > callsBeforeRestart);

                // Clearing Lyrics flushes disk + memory so next lookup hits network again.
                var beforeClear = lyricsCalls;
                cache.ClearAsync([AssetCacheCategory.Lyrics]).GetAwaiter().GetResult();
                var refetched = lyrics2.GetLyricsAsync("Duet Song", "Artist A & Artist B", "Album", TimeSpan.FromSeconds(200), PlayerLyricsProvider.Lrclib, CancellationToken.None)
                    .GetAwaiter().GetResult();
                Check.Equal(LyricsStatus.Synced, refetched.Status);
                Check.Equal(beforeClear + 1, lyricsCalls);
            }

            // 2. WikimediaSummaryService: persists summary across restarts and clears on MusicInfo clear.
            var wikiCalls = 0;
            var wikiHandler = new FakeHttpMessageHandler(request =>
            {
                wikiCalls++;
                return JsonText("""
                    {
                      "type": "standard",
                      "title": "Daft Punk",
                      "description": "French electronic music duo",
                      "extract": "Daft Punk were a French electronic music duo.",
                      "content_urls": { "desktop": { "page": "https://en.wikipedia.org/wiki/Daft_Punk" } }
                    }
                    """);
            });

            using (var wikiClient1 = new HttpClient(wikiHandler))
            using (var wiki1 = new WikimediaSummaryService(wikiClient1, assetCache: cache))
            {
                var s1 = wiki1.FetchSummaryAsync("https://en.wikipedia.org/wiki/Daft_Punk", null).GetAwaiter().GetResult();
                Check.NotNull(s1);
                Check.Equal("Daft Punk", s1!.Title);
                Check.Equal(1, wikiCalls);
            }

            using (var wikiClient2 = new HttpClient(wikiHandler))
            using (var wiki2 = new WikimediaSummaryService(wikiClient2, assetCache: cache))
            {
                var s2 = wiki2.FetchSummaryAsync("https://en.wikipedia.org/wiki/Daft_Punk", null).GetAwaiter().GetResult();
                Check.NotNull(s2);
                Check.Equal("Daft Punk", s2!.Title);
                Check.Equal(1, wikiCalls);

                cache.ClearAsync([AssetCacheCategory.MusicInfo]).GetAwaiter().GetResult();
                var s3 = wiki2.FetchSummaryAsync("https://en.wikipedia.org/wiki/Daft_Punk", null).GetAwaiter().GetResult();
                Check.NotNull(s3);
                Check.Equal(2, wikiCalls);
            }

            // 3. ItunesCoverArtService: persists 300px discography thumbnails & enforces host allowlist before cache.
            var itunesCalls = 0;
            var thumbPng = Png(2, 2, new byte[16]);
            var itunesHandler = new FakeHttpMessageHandler(request =>
            {
                itunesCalls++;
                var resp = Bytes(thumbPng);
                resp.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                return resp;
            });
            const string trustedThumbUrl = "https://is1-ssl.mzstatic.com/image/thumb/Music124/v4/aa/bb/cc/source/300x300bb.jpg";

            using (var itunesClient1 = new HttpClient(itunesHandler))
            using (var itunes1 = new ItunesCoverArtService(itunesClient1, enforceTrustedHosts: true, assetCache: cache))
            {
                var t1 = itunes1.DownloadThumbnailBytesAsync(trustedThumbUrl).GetAwaiter().GetResult();
                Check.NotNull(t1);
                Check.Sequence(thumbPng, t1!);
                Check.Equal(1, itunesCalls);

                // Untrusted host must be rejected before cache or HTTP.
                Check.Null(itunes1.DownloadThumbnailBytesAsync("https://evil.example/300x300bb.jpg").GetAwaiter().GetResult());
                Check.Equal(1, itunesCalls);
            }

            using (var itunesClient2 = new HttpClient(itunesHandler))
            using (var itunes2 = new ItunesCoverArtService(itunesClient2, enforceTrustedHosts: true, assetCache: cache))
            {
                var t2 = itunes2.DownloadThumbnailBytesAsync(trustedThumbUrl).GetAwaiter().GetResult();
                Check.NotNull(t2);
                Check.Sequence(thumbPng, t2!);
                Check.Equal(1, itunesCalls);
            }

            // 4. GlobeConnectionService: caches trusted peer avatars & blocks untrusted URLs before cache.
            var avatarCalls = 0;
            var avatarPng = Png(2, 2, new byte[16]);
            var globeBaseUri = new Uri("https://globe.example/");
            var avatarHandler = new FakeHttpMessageHandler(_ =>
            {
                avatarCalls++;
                var resp = Bytes(avatarPng);
                resp.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                return resp;
            });
            var settingsForGlobe = new AppSettingsService(Path.Combine(tempRoot, "globe-settings.json"));
            using var apiHttp1 = new HttpClient(avatarHandler) { BaseAddress = globeBaseUri };
            using var apiClient1 = new GlobeApiClient(apiHttp1, globeBaseUri);
            using var globe1 = new GlobeConnectionService(apiClient1, settingsForGlobe, assetCache: cache);

            var a1 = globe1.DownloadAvatarBytesAsync("https://globe.example/avatars/friend.png").GetAwaiter().GetResult();
            Check.NotNull(a1);
            Check.Sequence(avatarPng, a1!);
            Check.Equal(1, avatarCalls);

            // Second call hits disk cache (0 HTTP calls), while untrusted URL stays blocked.
            var a2 = globe1.DownloadAvatarBytesAsync("https://globe.example/avatars/friend.png").GetAwaiter().GetResult();
            Check.NotNull(a2);
            Check.Sequence(avatarPng, a2!);
            Check.Equal(1, avatarCalls);
            Check.Null(globe1.DownloadAvatarBytesAsync("https://untrusted.example/avatars/evil.png").GetAwaiter().GetResult());
            Check.Equal(1, avatarCalls);
        }
        finally
        {
            TryDeleteTempDir(tempRoot);
        }
    }

    public static void PersistsArtistPhotosMusicBrainzAndDeduplicatesAlbumCovers()
    {
        var tempRoot = CreateTempDir();
        try
        {
            using var cache = new AssetCacheService(Path.Combine(tempRoot, "cache"));

            // 1. ArtistArtworkService: primary photo, gallery, and 1024px preview persist across restarts.
            var artistPng = Png(2, 1, [10, 20, 30, 255, 40, 50, 60, 255]);
            var artistHttpCalls = 0;
            var artistHandler = new FakeHttpMessageHandler(request =>
            {
                artistHttpCalls++;
                var uri = request.RequestUri!;
                if (uri.Host.Equals("commons.wikimedia.org", StringComparison.OrdinalIgnoreCase))
                {
                    var isLarge = uri.Query.Contains("iiurlwidth=1024", StringComparison.OrdinalIgnoreCase);
                    var thumbUrl = isLarge
                        ? "https://upload.wikimedia.org/wikipedia/commons/thumb/a/a1/Artist_Cache.png/1024px-Artist_Cache.png"
                        : "https://upload.wikimedia.org/wikipedia/commons/thumb/a/a1/Artist_Cache.png/512px-Artist_Cache.png";
                    return JsonText($$"""
                        {
                          "query": {
                            "pages": [
                              {
                                "title": "File:Artist Cache.png",
                                "imageinfo": [
                                  {
                                    "thumburl": "{{thumbUrl}}",
                                    "thumbwidth": 2,
                                    "thumbheight": 1,
                                    "mime": "image/png",
                                    "thumbmime": "image/png",
                                    "extmetadata": {
                                      "Artist": { "value": "Photographer" },
                                      "LicenseShortName": { "value": "CC BY-SA 4.0" },
                                      "LicenseUrl": { "value": "https://creativecommons.org/licenses/by-sa/4.0/" }
                                    }
                                  }
                                ]
                              }
                            ]
                          }
                        }
                        """);
                }

                var resp = Bytes(artistPng);
                resp.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                return resp;
            });

            const string commonsPage = "https://commons.wikimedia.org/wiki/File:Artist%20Cache.png";
            using (var c1 = new HttpClient(artistHandler))
            using (var s1 = new ArtistArtworkService(c1, assetCache: cache))
            {
                var primary = s1.FetchAsync("artist-cache-1", commonsPage).GetAwaiter().GetResult();
                Check.NotNull(primary);
                Check.Equal("Photographer", primary!.Attribution);

                var gallery = s1.FetchGalleryAsync("artist-cache-1", [commonsPage], string.Empty).GetAwaiter().GetResult();
                Check.Equal(1, gallery.Count);

                var large = s1.FetchLargePreviewAsync(commonsPage, 1024).GetAwaiter().GetResult();
                Check.NotNull(large);
                Check.Sequence(artistPng, large!);
            }

            var artistCallsAfterWarm = artistHttpCalls;
            Check.True(artistCallsAfterWarm >= 4);

            using (var c2 = new HttpClient(artistHandler))
            using (var s2 = new ArtistArtworkService(c2, assetCache: cache))
            {
                var primaryCached = s2.FetchAsync("artist-cache-1", commonsPage).GetAwaiter().GetResult();
                Check.NotNull(primaryCached);
                Check.Equal("Photographer", primaryCached!.Attribution);
                Check.Equal("CC BY-SA 4.0", primaryCached.LicenseName);

                var galleryCached = s2.FetchGalleryAsync("artist-cache-1", [commonsPage], string.Empty).GetAwaiter().GetResult();
                Check.Equal(1, galleryCached.Count);

                var largeCached = s2.FetchLargePreviewAsync(commonsPage, 1024).GetAwaiter().GetResult();
                Check.NotNull(largeCached);
                Check.Sequence(artistPng, largeCached!);

                Check.Equal(artistCallsAfterWarm, artistHttpCalls);

                // Clearing ArtistPhotos forces next fetch to hit network again.
                cache.ClearAsync([AssetCacheCategory.ArtistPhotos]).GetAwaiter().GetResult();
                var refetched = s2.FetchAsync("artist-cache-1", commonsPage).GetAwaiter().GetResult();
                Check.NotNull(refetched);
                Check.True(artistHttpCalls > artistCallsAfterWarm);
            }

            // 2. MusicBrainzService: persists artist/album/track-details/cover and deduplicates album cover blobs across tracks.
            var coverPng = Png(2, 2, new byte[16]);
            var mbCalls = 0;
            var caaCoverCalls = 0;
            var mbHandler = new FakeHttpMessageHandler(request =>
            {
                var uri = request.RequestUri!;
                if (uri.Host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase))
                {
                    mbCalls++;
                    if (uri.AbsolutePath.StartsWith("/ws/2/recording/", StringComparison.Ordinal)
                        && uri.AbsolutePath.Length > "/ws/2/recording/".Length)
                    {
                        return JsonText("""
                            {
                              "id": "rec-cache-1",
                              "title": "Track One",
                              "annotation": "Cached annotation",
                              "relations": [],
                              "releases": []
                            }
                            """);
                    }

                    if (uri.AbsolutePath.StartsWith("/ws/2/artist/", StringComparison.Ordinal))
                    {
                        return JsonText("""
                            {
                              "id": "art-cache-1",
                              "name": "Cache Artist",
                              "sort-name": "Artist, Cache",
                              "type": "Group",
                              "country": "FR",
                              "relations": [],
                              "aliases": [],
                              "genres": [],
                              "tags": [],
                              "release-groups": []
                            }
                            """);
                    }

                    if (uri.AbsolutePath.StartsWith("/ws/2/release/", StringComparison.Ordinal))
                    {
                        return JsonText("""
                            {
                              "id": "rel-cache-1",
                              "title": "Cache Album",
                              "status": "Official",
                              "date": "2020-01-01",
                              "artist-credit": [{ "name": "Cache Artist", "artist": { "id": "art-cache-1", "name": "Cache Artist" } }],
                              "release-group": { "id": "rg-cache-1", "primary-type": "Album", "first-release-date": "2020-01-01" },
                              "media": [
                                {
                                  "position": 1,
                                  "track-count": 2,
                                  "tracks": [
                                    { "position": 1, "number": "1", "title": "Track One", "length": 180000, "recording": { "id": "rec-cache-1", "title": "Track One" } },
                                    { "position": 2, "number": "2", "title": "Track Two", "length": 190000, "recording": { "id": "rec-cache-2", "title": "Track Two" } }
                                  ]
                                }
                              ]
                            }
                            """);
                    }

                    // Recording search for both tracks on the same album release.
                    var isTrackTwo = Uri.UnescapeDataString(uri.Query).Contains("Track Two", StringComparison.OrdinalIgnoreCase);
                    var recId = isTrackTwo ? "rec-cache-2" : "rec-cache-1";
                    var recTitle = isTrackTwo ? "Track Two" : "Track One";
                    return JsonText($$"""
                        {
                          "recordings": [
                            {
                              "id": "{{recId}}",
                              "score": 100,
                              "title": "{{recTitle}}",
                              "length": 180000,
                              "artist-credit": [{ "name": "Cache Artist", "artist": { "id": "art-cache-1", "name": "Cache Artist" } }],
                              "releases": [
                                {
                                  "id": "rel-cache-1",
                                  "title": "Cache Album",
                                  "status": "Official",
                                  "date": "2020-01-01",
                                  "artist-credit": [{ "name": "Cache Artist", "artist": { "id": "art-cache-1", "name": "Cache Artist" } }],
                                  "release-group": { "id": "rg-cache-1", "primary-type": "Album" }
                                }
                              ]
                            }
                          ]
                        }
                        """);
                }

                if (uri.Host.Equals("coverartarchive.org", StringComparison.OrdinalIgnoreCase))
                {
                    caaCoverCalls++;
                    return JsonText("""
                        {
                          "images": [
                            {
                              "approved": true,
                              "front": true,
                              "types": ["Front"],
                              "image": "https://archive.org/download/mbid-rel-cache-1/front.png",
                              "thumbnails": { "500": "https://archive.org/download/mbid-rel-cache-1/front-500.png" }
                            }
                          ]
                        }
                        """);
                }

                caaCoverCalls++;
                var imgResponse = Bytes(coverPng);
                imgResponse.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                return imgResponse;
            });

            using (var mbClient1 = new HttpClient(mbHandler))
            using (var mb1 = new MusicBrainzService(mbClient1, enforceTrustedArtworkHosts: true, assetCache: cache))
            {
                var details = mb1.FetchTrackDetailsAsync("rec-cache-1").GetAwaiter().GetResult();
                Check.Equal("Cached annotation", details.Annotation);

                var artist = mb1.FetchArtistInfoAsync("art-cache-1").GetAwaiter().GetResult();
                Check.Equal("Cache Artist", artist.Name);

                var album = mb1.FetchAlbumInfoAsync("rel-cache-1", "rec-cache-1", includeArtwork: false).GetAwaiter().GetResult();
                Check.Equal(2, album.Tracks.Count);

                var cover1 = mb1.FetchTrackCoverArtworkWithUrlAsync("Track One", "Cache Artist", "Cache Album", TimeSpan.FromSeconds(180))
                    .GetAwaiter().GetResult();
                Check.NotNull(cover1);
                Check.Equal("https://archive.org/download/mbid-rel-cache-1/front-500.png", cover1!.ImageUrl);

                // Second track on the same album resolves the same release and reuses the single cached cover blob.
                var caaCallsBeforeTrack2 = caaCoverCalls;
                var cover2 = mb1.FetchTrackCoverArtworkWithUrlAsync("Track Two", "Cache Artist", "Cache Album", TimeSpan.FromSeconds(190))
                    .GetAwaiter().GetResult();
                Check.NotNull(cover2);
                Check.Equal(caaCallsBeforeTrack2, caaCoverCalls);
            }

            // Confirm AlbumCovers holds only ONE deduplicated cover image item (index pointers don't inflate count).
            var coverCategoryStats = cache.GetStats().Categories.Single(c => c.Category == AssetCacheCategory.AlbumCovers);
            Check.Equal(1, coverCategoryStats.ItemCount);

            // Second MusicBrainzService instance serves details, artist, album, and covers with ZERO HTTP requests.
            var mbCallsAfterWarm = mbCalls;
            var caaCallsAfterWarm = caaCoverCalls;
            using (var mbClient2 = new HttpClient(mbHandler))
            using (var mb2 = new MusicBrainzService(mbClient2, enforceTrustedArtworkHosts: true, assetCache: cache))
            {
                var details2 = mb2.FetchTrackDetailsAsync("rec-cache-1").GetAwaiter().GetResult();
                var artist2 = mb2.FetchArtistInfoAsync("art-cache-1").GetAwaiter().GetResult();
                var album2 = mb2.FetchAlbumInfoAsync("rel-cache-1", "rec-cache-1", includeArtwork: false).GetAwaiter().GetResult();
                var coverCached = mb2.FetchTrackCoverArtworkWithUrlAsync("Track One", "Cache Artist", "Cache Album", TimeSpan.FromSeconds(180))
                    .GetAwaiter().GetResult();
                var urlCached = mb2.FetchTrackCoverArtworkUrlAsync("Track Two", "Cache Artist", "Cache Album", TimeSpan.FromSeconds(190))
                    .GetAwaiter().GetResult();

                Check.Equal("Cached annotation", details2.Annotation);
                Check.Equal("Cache Artist", artist2.Name);
                Check.Equal(2, album2.Tracks.Count);
                Check.NotNull(coverCached);
                Check.Equal("https://archive.org/download/mbid-rel-cache-1/front-500.png", urlCached);
                Check.Equal(mbCallsAfterWarm, mbCalls);
                Check.Equal(caaCallsAfterWarm, caaCoverCalls);
            }

            // 3. AnimatedArtworkService: reads cached MP4 from AssetCacheService with zero HTTP calls.
            var animHttpCalls = 0;
            var animHandler = new FakeHttpMessageHandler(_ =>
            {
                animHttpCalls++;
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });
            var animSnapshot = Snapshot(title: "Sacrifice", artist: "The Weeknd", album: "Dawn FM");
            var animKey = AnimatedArtworkService.CreateArtworkKey(animSnapshot);
            var animFile = cache.GetAnimatedCoverFilePath(animKey);
            Directory.CreateDirectory(Path.GetDirectoryName(animFile)!);
            File.WriteAllBytes(animFile, new byte[256]);
            cache.RecordExternalFileWritten(AssetCacheCategory.AnimatedCovers, animFile);

            using (var animClient = new HttpClient(animHandler))
            using (var animService = new AnimatedArtworkService(animClient, assetCache: cache))
            {
                var resolvedPath = animService.GetAnimatedArtworkAsync(animSnapshot, CancellationToken.None)
                    .GetAwaiter().GetResult();
                Check.Equal(animFile, resolvedPath);
                Check.Equal(0, animHttpCalls);
            }
        }
        finally
        {
            TryDeleteTempDir(tempRoot);
        }
    }

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "MystralAssetCacheTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDeleteTempDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }
}

static class LoadingStatusIconTests
{
    public static void ClassifiesAndAppliesWarningAndErrorIcons()
    {
        // 1. Bundled WarningIcon.png and ErrorIcon.png both load as 16x16 bitmaps.
        var warningIcon = LoadingVeilAssets.WarningIcon;
        var errorIcon = LoadingVeilAssets.ErrorIcon;
        Check.NotNull(warningIcon);
        Check.NotNull(errorIcon);
        Check.Equal(16, warningIcon!.PixelWidth);
        Check.Equal(16, warningIcon.PixelHeight);
        Check.Equal(16, errorIcon!.PixelWidth);
        Check.Equal(16, errorIcon.PixelHeight);
        Check.Null(LoadingVeilAssets.GetStatusIcon(LoadingStatusIcon.None));
        Check.Same(warningIcon, LoadingVeilAssets.GetStatusIcon(LoadingStatusIcon.Warning));
        Check.Same(errorIcon, LoadingVeilAssets.GetStatusIcon(LoadingStatusIcon.Error));

        // 2. LoadingFailureClassifier maps timeouts/offline/rate-limit/not-found to Warning and hard errors to Error.
        Check.Equal(LoadingStatusIcon.Warning, LoadingFailureClassifier.ClassifyException(new TimeoutException("slow")));
        Check.Equal(LoadingStatusIcon.Warning, LoadingFailureClassifier.ClassifyException(new TaskCanceledException()));
        Check.Equal(LoadingStatusIcon.Warning, LoadingFailureClassifier.ClassifyException(new InvalidOperationException("wrapped", new TimeoutException())));
        Check.Equal(LoadingStatusIcon.Warning, LoadingFailureClassifier.ClassifyException(new IOException("reset")));
        Check.Equal(LoadingStatusIcon.Warning, LoadingFailureClassifier.ClassifyException(new HttpRequestException("offline")));
        Check.Equal(LoadingStatusIcon.Warning, LoadingFailureClassifier.ClassifyException(new GlobeUnavailableException("offline")));
        Check.Equal(LoadingStatusIcon.Warning, LoadingFailureClassifier.ClassifyHttpStatus(HttpStatusCode.NotFound));
        Check.Equal(LoadingStatusIcon.Warning, LoadingFailureClassifier.ClassifyHttpStatus(HttpStatusCode.RequestTimeout));
        Check.Equal(LoadingStatusIcon.Warning, LoadingFailureClassifier.ClassifyHttpStatus(HttpStatusCode.TooManyRequests));
        Check.Equal(LoadingStatusIcon.Warning, LoadingFailureClassifier.ClassifyHttpStatus(HttpStatusCode.ServiceUnavailable));
        Check.Equal(LoadingStatusIcon.Warning, LoadingFailureClassifier.ClassifyHttpStatus(HttpStatusCode.GatewayTimeout));
        Check.Equal(LoadingStatusIcon.Warning, LoadingFailureClassifier.ClassifyException(new GlobeApiException("busy", HttpStatusCode.ServiceUnavailable)));

        Check.Equal(LoadingStatusIcon.Error, LoadingFailureClassifier.ClassifyHttpStatus(HttpStatusCode.BadRequest));
        Check.Equal(LoadingStatusIcon.Error, LoadingFailureClassifier.ClassifyHttpStatus(HttpStatusCode.Unauthorized));
        Check.Equal(LoadingStatusIcon.Error, LoadingFailureClassifier.ClassifyHttpStatus(HttpStatusCode.Forbidden));
        Check.Equal(LoadingStatusIcon.Error, LoadingFailureClassifier.ClassifyHttpStatus(HttpStatusCode.InternalServerError));
        Check.Equal(LoadingStatusIcon.Error, LoadingFailureClassifier.ClassifyHttpStatus(HttpStatusCode.BadGateway));
        Check.Equal(LoadingStatusIcon.Error, LoadingFailureClassifier.ClassifyException(new InvalidDataException("corrupt")));
        Check.Equal(LoadingStatusIcon.Error, LoadingFailureClassifier.ClassifyException(new JsonException("bad json")));
        Check.Equal(LoadingStatusIcon.Error, LoadingFailureClassifier.ClassifyException(new NotSupportedException("bad image")));
        Check.Equal(LoadingStatusIcon.Error, LoadingFailureClassifier.ClassifyException(new GlobeApiException("server error", HttpStatusCode.InternalServerError)));
        Check.Equal(LoadingStatusIcon.Error, LoadingFailureClassifier.ClassifyException(new InvalidOperationException("boom")));

        // 3. LyricsResult exposes distinct Warning (NotFound/TimedOut/offline) vs Error icons.
        Check.Equal(LoadingStatusIcon.None, LyricsResult.Empty.EffectiveStatusIcon);
        Check.Equal(LoadingStatusIcon.None, LyricsResult.Loading.EffectiveStatusIcon);
        Check.Equal(LoadingStatusIcon.None, LyricsResult.Instrumental.EffectiveStatusIcon);
        Check.Equal(LoadingStatusIcon.Warning, LyricsResult.NotFound.EffectiveStatusIcon);
        var timedOutLyrics = LyricsResult.TimedOut();
        Check.Equal(LyricsStatus.Error, timedOutLyrics.Status);
        Check.Equal("Lyrics timed out", timedOutLyrics.Message);
        Check.Equal(LoadingStatusIcon.Warning, timedOutLyrics.EffectiveStatusIcon);
        Check.Equal(LoadingStatusIcon.Error, LyricsResult.Error("Lyrics unavailable").EffectiveStatusIcon);
        Check.Equal(LoadingStatusIcon.Warning, LyricsResult.Error("Lyrics unavailable", LoadingStatusIcon.Warning).EffectiveStatusIcon);

        // 4. ImageLoadingVeil swaps the wheel for warning/error icons and clears cleanly on Reveal.
        var veil = new ImageLoadingVeil(null, spinnerSize: 26);
        Check.True(veil.IsLoading);
        Check.Equal(LoadingStatusIcon.None, veil.DisplayedFailureIcon);
        veil.RevealWithFailure(LoadingStatusIcon.Warning, animate: true);
        Check.False(veil.IsLoading);
        Check.Equal(LoadingStatusIcon.Warning, veil.DisplayedFailureIcon);
        veil.RevealWithFailure(LoadingStatusIcon.Error, animate: true);
        Check.Equal(LoadingStatusIcon.Error, veil.DisplayedFailureIcon);
        veil.Reveal(animate: false);
        Check.Equal(LoadingStatusIcon.None, veil.DisplayedFailureIcon);
        Check.Equal(System.Windows.Visibility.Collapsed, veil.Visibility);

        // 5. GlobeTrackRatingCard handles both warning and error icons for submission failures.
        var ratingCard = new GlobeTrackRatingCard();
        ratingCard.Update(
            GlobeRatingSummary.Empty,
            canRate: true,
            isBusy: false,
            errorMessage: "globe is offline right now.",
            animateBars: false,
            errorIcon: LoadingStatusIcon.Warning);
        ratingCard.Update(
            GlobeRatingSummary.Empty,
            canRate: true,
            isBusy: false,
            errorMessage: "Couldn't save your rating right now.",
            animateBars: false,
            errorIcon: LoadingStatusIcon.Error);

        // 6. Outcome-preserving optional asset fetchers distinguish miss vs warning vs error.
        using (var itunesTimeout = new ItunesCoverArtService(
            new HttpClient(new FakeHttpMessageHandler(_ => throw new TaskCanceledException())),
            ownsHttpClient: true,
            enforceTrustedHosts: false))
        {
            var catalogTimeout = itunesTimeout.FetchArtistCatalogWithOutcomeAsync("Test Artist").GetAwaiter().GetResult();
            Check.Null(catalogTimeout.Value);
            Check.Equal(LoadingStatusIcon.Warning, catalogTimeout.FailureIcon);

            var thumbTimeout = itunesTimeout.DownloadThumbnailWithOutcomeAsync("https://is1-ssl.mzstatic.com/image/thumb/a.jpg").GetAwaiter().GetResult();
            Check.Null(thumbTimeout.Value);
            Check.Equal(LoadingStatusIcon.Warning, thumbTimeout.FailureIcon);
        }

        using (var itunesError = new ItunesCoverArtService(
            new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))),
            ownsHttpClient: true,
            enforceTrustedHosts: false))
        {
            var catalogError = itunesError.FetchArtistCatalogWithOutcomeAsync("Test Artist").GetAwaiter().GetResult();
            Check.Null(catalogError.Value);
            Check.Equal(LoadingStatusIcon.Error, catalogError.FailureIcon);

            var thumbError = itunesError.DownloadThumbnailWithOutcomeAsync("https://is1-ssl.mzstatic.com/image/thumb/a.jpg").GetAwaiter().GetResult();
            Check.Null(thumbError.Value);
            Check.Equal(LoadingStatusIcon.Error, thumbError.FailureIcon);
        }

        using (var itunesMiss = new ItunesCoverArtService(
            new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"resultCount":0,"results":[]}""", Encoding.UTF8, "application/json")
            })),
            ownsHttpClient: true,
            enforceTrustedHosts: false))
        {
            var catalogMiss = itunesMiss.FetchArtistCatalogWithOutcomeAsync("Nobody").GetAwaiter().GetResult();
            Check.Null(catalogMiss.Value);
            Check.Equal(LoadingStatusIcon.None, catalogMiss.FailureIcon);
        }

        using (var artistTimeout = new ArtistArtworkService(
            new HttpClient(new FakeHttpMessageHandler(_ => throw new TimeoutException("slow"))),
            ownsHttpClient: true))
        {
            var photoTimeout = artistTimeout.FetchWithOutcomeAsync(
                "artist-1",
                "https://commons.wikimedia.org/wiki/File:Example.jpg",
                string.Empty).GetAwaiter().GetResult();
            Check.Null(photoTimeout.Value);
            Check.Equal(LoadingStatusIcon.Warning, photoTimeout.FailureIcon);
        }

        using (var artistError = new ArtistArtworkService(
            new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))),
            ownsHttpClient: true))
        {
            var photoError = artistError.FetchWithOutcomeAsync(
                "artist-1",
                "https://commons.wikimedia.org/wiki/File:Example.jpg",
                string.Empty).GetAwaiter().GetResult();
            Check.Null(photoError.Value);
            Check.Equal(LoadingStatusIcon.Error, photoError.FailureIcon);
        }

        using var globeWarnHttp = new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        using var globeClientTimeout = new GlobeApiClient(globeWarnHttp, new Uri("https://globe.example/"));
        var avatarWarn = globeClientTimeout.DownloadAvatarWithOutcomeAsync("https://globe.example/avatars/u.png").GetAwaiter().GetResult();
        Check.Null(avatarWarn.Value);
        Check.Equal(LoadingStatusIcon.Warning, avatarWarn.FailureIcon);

        using var globeErrHttp = new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        using var globeClientError = new GlobeApiClient(globeErrHttp, new Uri("https://globe.example/"));
        var avatarErr = globeClientError.DownloadAvatarWithOutcomeAsync("https://globe.example/avatars/u.png").GetAwaiter().GetResult();
        Check.Null(avatarErr.Value);
        Check.Equal(LoadingStatusIcon.Error, avatarErr.FailureIcon);
    }
}

static class Check
{
    public static void Equal<T>(T expected, T actual, string? message = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(message ?? $"Expected {expected}, got {actual}.");
        }
    }

    public static void Equal<T>(IReadOnlyList<T> expected, IReadOnlyList<T> actual)
    {
        if (expected.Count != actual.Count || expected.Where((item, index) => !EqualityComparer<T>.Default.Equals(item, actual[index])).Any())
        {
            throw new InvalidOperationException($"Expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}].");
        }
    }

    public static void True(bool value, string? message = null)
    {
        if (!value)
        {
            throw new InvalidOperationException(message ?? "Expected true.");
        }
    }

    public static void False(bool value)
    {
        if (value)
        {
            throw new InvalidOperationException("Expected false.");
        }
    }

    public static void Null(object? value)
    {
        if (value is not null)
        {
            throw new InvalidOperationException($"Expected null, got {value}.");
        }
    }

    public static void NotNull(object? value)
    {
        if (value is null)
        {
            throw new InvalidOperationException("Expected a value.");
        }
    }

    public static void Same(object? expected, object? actual)
    {
        if (!ReferenceEquals(expected, actual))
        {
            throw new InvalidOperationException("Expected same instance.");
        }
    }

    public static void Empty<T>(IEnumerable<T> values)
    {
        if (values.Any())
        {
            throw new InvalidOperationException("Expected empty sequence.");
        }
    }

    public static void Sequence<T>(IEnumerable<T> expected, IEnumerable<T> actual)
    {
        var expectedArray = expected.ToArray();
        var actualArray = actual.ToArray();
        if (expectedArray.Length != actualArray.Length
            || expectedArray.Where((item, index) => !EqualityComparer<T>.Default.Equals(item, actualArray[index])).Any())
        {
            throw new InvalidOperationException($"Expected [{string.Join(", ", expectedArray)}], got [{string.Join(", ", actualArray)}].");
        }
    }

    public static void Contains(string expected, string actual)
    {
        if (!actual.Contains(expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Expected '{actual}' to contain '{expected}'.");
        }
    }

    public static void Throws<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
    }
}
