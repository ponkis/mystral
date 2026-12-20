using System.IO;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Mystral.Configuration;
using Mystral.Models;

namespace Mystral.Services;

public sealed class MusicBrainzService : IDisposable
{
    private const int MaxMusicBrainzAttempts = 3;
    private const int MaxMusicBrainzPayloadBytes = 8 * 1024 * 1024;
    private const int MaxArtworkRedirects = 8;
    private const int MaxArtworkAttempts = 3;
    private const int MaxArtworkBytes = 20 * 1024 * 1024;
    private static readonly TimeSpan MusicBrainzRequestSpacing = TimeSpan.FromSeconds(1.05);
    private static readonly TimeSpan MusicBrainzAttemptTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan MaxMusicBrainzRetryDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxArtworkRetryDelay = TimeSpan.FromSeconds(5);
    private static readonly SemaphoreSlim MusicBrainzRateGate = new(1, 1);
    private static DateTimeOffset _nextMusicBrainzRequestAt = DateTimeOffset.MinValue;
    private static readonly object MusicBrainzBackoffSync = new();
    private static DateTimeOffset _musicBrainzRetryNotBefore = DateTimeOffset.MinValue;
    private static HttpStatusCode _musicBrainzBackoffStatus = HttpStatusCode.ServiceUnavailable;
    private static readonly object ArtworkBackoffSync = new();
    private static DateTimeOffset _artworkRetryNotBefore = DateTimeOffset.MinValue;
    private const string ArtworkOriginHost = "coverartarchive.org";

    // Trailing edition labels that store and MusicBrainz release titles add or
    // omit independently: "(Deluxe)", "[Expanded Edition]", "- Single", "- 2011 Remaster".
    private static readonly Regex AlbumEditionSuffix = new(
        @"(?:\s*[\(\[][^\(\)\[\]]*\b(?:deluxe|edition|expanded|remaster(?:ed)?|anniversary|bonus|special|single|ep)\b[^\(\)\[\]]*[\)\]]"
        + @"|\s+[-–—]\s+(?:[^-–—]*\b(?:deluxe|edition|expanded|remaster(?:ed)?|anniversary|bonus|special)\b[^-–—]*|single|ep))\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Words that mark a different take of a song: a remix or cover has its own art.
    private static readonly Regex AlternateVersionWord = new(
        @"\b(?:remix|remixed|remake|cover|karaoke|instrumental|acoustic|live|sped\s+up|slowed)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly bool _enforceTrustedArtworkHosts;
    private readonly IArtworkDiagnostics _diagnostics;
    private readonly AssetCacheService? _assetCache;

    public MusicBrainzService(AssetCacheService? assetCache = null)
        : this(
            CreateHttpClient(),
            ownsHttpClient: true,
            diagnostics: new FileArtworkDiagnostics(),
            assetCache: assetCache)
    {
    }

    internal MusicBrainzService(
        HttpClient httpClient,
        bool ownsHttpClient = false,
        IArtworkDiagnostics? diagnostics = null,
        bool enforceTrustedArtworkHosts = false,
        AssetCacheService? assetCache = null)
    {
        _httpClient = httpClient;
        _ownsHttpClient = ownsHttpClient;
        // App-created clients only follow artwork redirects to Cover Art Archive or
        // Internet Archive; isolated boundary tests can opt into the same policy.
        _enforceTrustedArtworkHosts = ownsHttpClient || enforceTrustedArtworkHosts;
        _diagnostics = diagnostics ?? NullArtworkDiagnostics.Instance;
        _assetCache = assetCache;
        if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(AppMetadata.UserAgent);
        }
    }

    private readonly record struct ArtworkFetch(byte[]? Data, ArtworkFetchOutcome Outcome, string ResolvedUrl = "")
    {
        public static ArtworkFetch Retrieved(byte[] data, string resolvedUrl = "") =>
            new(data, ArtworkFetchOutcome.Retrieved, resolvedUrl);
        public static readonly ArtworkFetch NotAvailable = new(null, ArtworkFetchOutcome.NotAvailable);
        public static readonly ArtworkFetch Failed = new(null, ArtworkFetchOutcome.Failed);
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            // Cover Art Archive can return an HTTP redirect target even when the
            // original request used HTTPS. .NET correctly refuses that downgrade,
            // so redirects are handled below and upgraded after host validation.
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip
                                     | DecompressionMethods.Deflate
                                     | DecompressionMethods.Brotli
        };
        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public Task<MusicBrainzTrackData?> FetchTrackDataAsync(
        string title,
        string artist,
        string album,
        string isrc,
        TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        return FetchTrackDataAsync(
            new MusicBrainzTrackQuery(
                Title: title,
                Artist: artist,
                Album: album,
                Isrc: isrc,
                Duration: duration),
            cancellationToken);
    }

    public Task<MusicBrainzTrackData?> FetchTrackDataAsync(
        MusicBrainzTrackQuery query,
        CancellationToken cancellationToken = default) =>
        FetchTrackDataAsync(query, false, cancellationToken);

    internal async Task<MusicBrainzTrackData?> FetchTrackDataAsync(
        MusicBrainzTrackQuery query, bool requireMatchingRelease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var normalized = NormalizeTrackQuery(query);
        var match = await FindRecordingAsync(normalized, cancellationToken, forCoverArt: requireMatchingRelease);
        if (match is null)
        {
            return null;
        }

        var recording = match.Recording;
        var release = match.Release;
        var artistName = JoinArtistCredit(recording.ArtistCredit);
        var genre = MapGenres(recording.Genres, recording.Tags).FirstOrDefault()
            ?? (release is null
                ? string.Empty
                : MapGenres(
                    release.ReleaseGroup?.Genres ?? [],
                    release.ReleaseGroup?.Tags ?? [],
                    release.Genres,
                    release.Tags).FirstOrDefault() ?? string.Empty);
        var trackLocation = FindRecordingTrack(release, recording.Id, normalized);
        var trackNumber = trackLocation.Track?.Number?.Trim() ?? string.Empty;
        var trackTotal = trackLocation.Medium?.TrackCount is > 0
            ? trackLocation.Medium.TrackCount.Value.ToString(CultureInfo.InvariantCulture)
            : string.Empty;
        var year = ExtractYear(release?.Date);
        if (year.Length == 0)
        {
            year = ExtractYear(release?.ReleaseGroup?.FirstReleaseDate);
        }
        if (year.Length == 0)
        {
            year = ExtractYear(recording.FirstReleaseDate);
        }

        byte[]? coverArtwork = null;
        byte[]? discArtwork = null;
        var coverOutcome = ArtworkFetchOutcome.NotAvailable;
        var discOutcome = ArtworkFetchOutcome.NotAvailable;
        if (release is not null)
        {
            var art = await FetchReleaseArtworkAsync(release, cancellationToken);
            coverArtwork = art.Cover.Data;
            discArtwork = art.Disc.Data;
            coverOutcome = art.Cover.Outcome;
            discOutcome = art.Disc.Outcome;
        }

        return new MusicBrainzTrackData(
            recording.Title?.Trim() ?? string.Empty,
            artistName,
            genre,
            year,
            release?.Title?.Trim() ?? string.Empty,
            trackNumber,
            trackTotal,
            coverArtwork,
            discArtwork,
            coverOutcome,
            discOutcome);
    }

    internal static bool HasSufficientLookupCriteria(MusicBrainzTrackQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return NormalizeTrackQuery(query).HasSufficientCriteria;
    }

    /// <summary>
    /// Resolves the now-playing recording and downloads only its release front
    /// cover. Returns null when no confident match or cover exists. The cover
    /// replaces artwork the media app already shows, so it needs a stricter
    /// match than track information: the recording's artist must match, it must
    /// not be a remix/cover/live take the title does not ask for, and the
    /// release must be the playing album (allowing for edition suffixes such as
    /// "(Deluxe)") by the same artist. Without an album, only the artist's own
    /// non-compilation releases qualify.
    /// </summary>
    public async Task<byte[]?> FetchTrackCoverArtworkAsync(
        string title,
        string artist,
        string album,
        TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        var result = await FetchTrackCoverArtworkWithUrlAsync(
            title, artist, album, duration, cancellationToken);
        return result?.Data;
    }

    /// <summary>
    /// Resolves the now-playing recording, downloads its release front cover,
    /// and returns both the encoded image bytes and the final resolved HTTPS URL.
    /// </summary>
    public async Task<OnlineCoverArtLookupResult?> FetchTrackCoverArtworkWithUrlAsync(
        string title,
        string artist,
        string album,
        TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        var trackCoverIndexKey = BuildTrackCoverCacheKey(title, artist, album);
        if (_assetCache is { IsEnabled: true } && trackCoverIndexKey.Length > 0)
        {
            var cachedRef = _assetCache.TryGetIndexJson<CachedTrackCoverRef>(
                AssetCacheCategory.AlbumCovers,
                trackCoverIndexKey);
            if (cachedRef is not null)
            {
                var cachedBytes = TryReadCachedReleaseCoverBytes(cachedRef.ReleaseId, cachedRef.ImageUrl);
                if (cachedBytes is { Length: > 0 })
                {
                    return new OnlineCoverArtLookupResult(
                        cachedBytes,
                        cachedRef.ImageUrl ?? string.Empty,
                        "MusicBrainz");
                }
            }
        }

        var match = await FindRecordingAsync(
            title, artist, album, string.Empty, duration, cancellationToken, forCoverArt: true);
        if (match?.Release is null)
        {
            return null;
        }

        var artwork = await FetchReleaseArtworkAsync(match.Release, cancellationToken, includeDisc: false);
        if (artwork.Cover.Outcome != ArtworkFetchOutcome.Retrieved || artwork.Cover.Data is not { Length: > 0 })
        {
            return null;
        }

        if (_assetCache is { IsEnabled: true } && trackCoverIndexKey.Length > 0)
        {
            _assetCache.SetIndexJson(
                AssetCacheCategory.AlbumCovers,
                trackCoverIndexKey,
                new CachedTrackCoverRef(match.Release.Id ?? string.Empty, artwork.Cover.ResolvedUrl),
                AssetCacheService.AlbumCoverTtl);
        }

        return new OnlineCoverArtLookupResult(
            artwork.Cover.Data,
            artwork.Cover.ResolvedUrl,
            "MusicBrainz");
    }

    /// <summary>
    /// Resolves only the final HTTPS image URL of the now-playing recording's
    /// release front cover without downloading the image body. Used when only a
    /// remote URL is needed (for example Discord Rich Presence when in-app online
    /// cover art is turned off).
    /// </summary>
    public async Task<string?> FetchTrackCoverArtworkUrlAsync(
        string title,
        string artist,
        string album,
        TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        var trackCoverIndexKey = BuildTrackCoverCacheKey(title, artist, album);
        if (_assetCache is { IsEnabled: true } && trackCoverIndexKey.Length > 0)
        {
            var cachedRef = _assetCache.TryGetIndexJson<CachedTrackCoverRef>(
                AssetCacheCategory.AlbumCovers,
                trackCoverIndexKey);
            if (cachedRef is not null && IsValidCachedCoverUrl(cachedRef.ImageUrl))
            {
                return cachedRef.ImageUrl;
            }
        }

        var match = await FindRecordingAsync(
            title, artist, album, string.Empty, duration, cancellationToken, forCoverArt: true);
        if (match?.Release is null)
        {
            return null;
        }

        var resolvedUrl = await ResolveReleaseCoverArtworkUrlAsync(match.Release, cancellationToken);
        if (_assetCache is { IsEnabled: true }
            && trackCoverIndexKey.Length > 0
            && !string.IsNullOrWhiteSpace(resolvedUrl))
        {
            _assetCache.SetIndexJson(
                AssetCacheCategory.AlbumCovers,
                trackCoverIndexKey,
                new CachedTrackCoverRef(match.Release.Id ?? string.Empty, resolvedUrl),
                AssetCacheService.AlbumCoverTtl);
        }

        return resolvedUrl;
    }

    public static string BuildRecordingUrl(string? recordingId) =>
        BuildEntityUrl("recording", recordingId);

    public static string BuildArtistUrl(string? artistId) =>
        BuildEntityUrl("artist", artistId);

    public static string BuildReleaseUrl(string? releaseId) =>
        BuildEntityUrl("release", releaseId);

    public static string BuildReleaseGroupUrl(string? releaseGroupId) =>
        BuildEntityUrl("release-group", releaseGroupId);

    public static string BuildLabelUrl(string? labelId) =>
        BuildEntityUrl("label", labelId);

    public static string BuildWorkUrl(string? workId) =>
        BuildEntityUrl("work", workId);

    private static string BuildEntityUrl(string entityType, string? id)
    {
        var cleaned = Clean(id);
        return cleaned.Length > 0
            ? $"https://musicbrainz.org/{entityType}/{Uri.EscapeDataString(cleaned)}"
            : string.Empty;
    }

    public async Task<MusicBrainzTrackInfo?> FetchTrackInfoAsync(
        string title,
        string artist,
        string album,
        TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = BuildTrackInfoCacheKey(title, artist, album, duration);
        if (_assetCache is { IsEnabled: true } && cacheKey.Length > 0)
        {
            var cached = _assetCache.TryGetJson<MusicBrainzTrackInfo>(AssetCacheCategory.MusicInfo, cacheKey);
            if (cached is not null && !string.IsNullOrWhiteSpace(cached.RecordingId))
            {
                return cached;
            }
        }

        var match = await FindRecordingAsync(title, artist, album, string.Empty, duration, cancellationToken);
        if (match is null)
        {
            return null;
        }

        var recording = match.Recording;
        var release = match.Release;
        var trackLocation = FindRecordingTrack(release, recording.Id);
        var result = new MusicBrainzTrackInfo(
            Clean(recording.Id),
            Clean(recording.Title),
            JoinArtistCredit(recording.ArtistCredit),
            MapArtistCredits(recording.ArtistCredit),
            ToDuration(recording.Length),
            Clean(recording.FirstReleaseDate),
            NormalizeStrings(recording.Isrcs.Select(ReadIsrc)),
            MapGenres(recording.Genres, recording.Tags),
            Clean(recording.Disambiguation),
            Clean(release?.Id),
            Clean(release?.ReleaseGroup?.Id),
            Clean(release?.Title),
            Clean(trackLocation.Track?.Number),
            trackLocation.Medium?.TrackCount is > 0
                ? trackLocation.Medium.TrackCount.Value.ToString(CultureInfo.InvariantCulture)
                : string.Empty,
            MapReleaseReferences(recording.Releases));

        if (_assetCache is { IsEnabled: true }
            && cacheKey.Length > 0
            && !string.IsNullOrWhiteSpace(result.RecordingId))
        {
            _assetCache.SetJson(AssetCacheCategory.MusicInfo, cacheKey, result, AssetCacheService.MusicInfoTtl);
        }

        return result;
    }

    public async Task<MusicBrainzTrackDetails> FetchTrackDetailsAsync(
        string recordingId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(recordingId))
        {
            throw new ArgumentException("A MusicBrainz recording ID is required.", nameof(recordingId));
        }

        var normalizedId = recordingId.Trim();
        var cacheKey = $"mb-track-details:{normalizedId.ToLowerInvariant()}";
        if (_assetCache is { IsEnabled: true })
        {
            var cached = _assetCache.TryGetJson<MusicBrainzTrackDetails>(AssetCacheCategory.MusicInfo, cacheKey);
            if (cached is not null && !string.IsNullOrWhiteSpace(cached.RecordingId))
            {
                return cached;
            }
        }

        var uri = new Uri(
            $"https://musicbrainz.org/ws/2/recording/{Uri.EscapeDataString(normalizedId)}?inc=artist-credits+releases+isrcs+annotation+genres+tags+ratings+artist-rels+url-rels+work-rels+work-level-rels&fmt=json");
        using var response = await SendMusicBrainzAsync(uri, cancellationToken);
        response.EnsureSuccessStatusCode();
        var payload = await ReadMusicBrainzPayloadAsync<RecordingResult>(response, cancellationToken);
        if (string.IsNullOrWhiteSpace(payload.Id))
        {
            throw new InvalidDataException("MusicBrainz returned an invalid recording response.");
        }

        var works = MapWorks(payload.Relations);
        var recordingWikipedia = FindWikipediaUrl(payload.Relations);
        var recordingWikidata = FindWikidataUrl(payload.Relations);
        var wikipediaUrl = recordingWikipedia.Length > 0
            ? recordingWikipedia
            : works.Select(work => work.WikipediaUrl).FirstOrDefault(url => url.Length > 0) ?? string.Empty;
        var wikidataUrl = recordingWikidata.Length > 0
            ? recordingWikidata
            : works.Select(work => work.WikidataUrl).FirstOrDefault(url => url.Length > 0) ?? string.Empty;
        var allUrlRelations = payload.Relations
            .Concat(payload.Relations
                .Where(relation => relation.Work is not null)
                .SelectMany(relation => relation.Work!.Relations));

        var result = new MusicBrainzTrackDetails(
            Clean(payload.Id),
            Clean(payload.Annotation),
            MapRating(payload.Rating),
            MapCredits(payload.Relations),
            works,
            MapReleaseReferences(payload.Releases),
            MapExternalLinks(allUrlRelations),
            wikipediaUrl,
            wikidataUrl);

        _assetCache?.SetJson(AssetCacheCategory.MusicInfo, cacheKey, result, AssetCacheService.MusicInfoTtl);
        return result;
    }

    public async Task<MusicBrainzArtistInfo> FetchArtistInfoAsync(
        string artistId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(artistId))
        {
            throw new ArgumentException("A MusicBrainz artist ID is required.", nameof(artistId));
        }

        var normalizedId = artistId.Trim();
        var cacheKey = $"mb-artist:{normalizedId.ToLowerInvariant()}";
        if (_assetCache is { IsEnabled: true })
        {
            var cached = _assetCache.TryGetJson<MusicBrainzArtistInfo>(AssetCacheCategory.MusicInfo, cacheKey);
            if (cached is not null && !string.IsNullOrWhiteSpace(cached.ArtistId))
            {
                return cached;
            }
        }

        var uri = new Uri(
            $"https://musicbrainz.org/ws/2/artist/{Uri.EscapeDataString(normalizedId)}?inc=aliases+annotation+genres+tags+url-rels+artist-rels+release-groups+ratings&fmt=json");
        using var response = await SendMusicBrainzAsync(uri, cancellationToken);
        response.EnsureSuccessStatusCode();
        var payload = await ReadMusicBrainzPayloadAsync<ArtistResult>(response, cancellationToken);
        if (string.IsNullOrWhiteSpace(payload.Id))
        {
            throw new InvalidDataException("MusicBrainz returned an invalid artist response.");
        }

        var imagePageUrls = FindArtistImagePageUrls(payload.Relations);
        var result = new MusicBrainzArtistInfo(
            Clean(payload.Id),
            Clean(payload.Name),
            Clean(payload.SortName),
            Clean(payload.Type),
            Clean(payload.Gender),
            Clean(payload.Country),
            Clean(payload.Area?.Name),
            Clean(payload.BeginArea?.Name),
            Clean(payload.EndArea?.Name),
            Clean(payload.LifeSpan?.Begin),
            Clean(payload.LifeSpan?.End),
            payload.LifeSpan?.Ended ?? false,
            Clean(payload.Disambiguation),
            Clean(payload.Annotation),
            imagePageUrls.FirstOrDefault() ?? string.Empty,
            FindWikidataUrl(payload.Relations),
            NormalizeStrings(payload.Aliases.Select(alias => alias.Name)),
            MapGenres(payload.Genres, payload.Tags),
            imagePageUrls.Skip(1).ToArray(),
            FindWikipediaUrl(payload.Relations),
            MapRating(payload.Rating),
            MapArtistRelations(payload.Relations),
            MapReleaseGroups(payload.ReleaseGroups),
            MapExternalLinks(payload.Relations));

        _assetCache?.SetJson(AssetCacheCategory.MusicInfo, cacheKey, result, AssetCacheService.MusicInfoTtl);
        return result;
    }

    public async Task<MusicBrainzAlbumInfo> FetchAlbumInfoAsync(
        string releaseId,
        string recordingId,
        CancellationToken cancellationToken = default,
        bool includeArtwork = true)
    {
        if (string.IsNullOrWhiteSpace(releaseId))
        {
            throw new ArgumentException("A MusicBrainz release ID is required.", nameof(releaseId));
        }

        var normalizedId = releaseId.Trim();
        var cacheKey = $"mb-album:{normalizedId.ToLowerInvariant()}";
        if (_assetCache is { IsEnabled: true })
        {
            var cachedAlbum = _assetCache.TryGetJson<MusicBrainzAlbumInfo>(AssetCacheCategory.MusicInfo, cacheKey);
            if (cachedAlbum is not null && !string.IsNullOrWhiteSpace(cachedAlbum.ReleaseId))
            {
                if (!includeArtwork)
                {
                    return cachedAlbum;
                }

                var cachedCover = TryReadCachedReleaseCover(normalizedId);
                if (cachedCover.Outcome == ArtworkFetchOutcome.Retrieved)
                {
                    return cachedAlbum with
                    {
                        CoverArtwork = cachedCover.Data,
                        CoverOutcome = ArtworkFetchOutcome.Retrieved
                    };
                }
            }
        }

        var uri = new Uri(
            $"https://musicbrainz.org/ws/2/release/{Uri.EscapeDataString(normalizedId)}?inc=artist-credits+labels+recordings+release-groups+genres+tags+annotation+url-rels&fmt=json");
        using var response = await SendMusicBrainzAsync(uri, cancellationToken);
        response.EnsureSuccessStatusCode();
        var release = await ReadMusicBrainzPayloadAsync<ReleaseResult>(response, cancellationToken);
        if (string.IsNullOrWhiteSpace(release.Id))
        {
            throw new InvalidDataException("MusicBrainz returned an invalid release response.");
        }

        var artwork = includeArtwork
            ? await FetchReleaseArtworkAsync(release, cancellationToken, includeDisc: false)
            : (Cover: ArtworkFetch.NotAvailable, Disc: ArtworkFetch.NotAvailable);
        var tracks = MapAlbumTracks(release, recordingId);
        var labels = release.LabelInfo
            .Select(item => new MusicBrainzLabelInfo(
                Clean(item.Label?.Name),
                Clean(item.CatalogNumber),
                Clean(item.Label?.Id)))
            .Where(item => item.Name.Length > 0 || item.CatalogNumber.Length > 0)
            .ToArray();
        var formats = NormalizeStrings(release.Media.Select(medium => medium.Format));
        var trackTotal = release.Media.Sum(medium => medium.TrackCount is > 0
            ? medium.TrackCount.Value
            : GetMediumTracks(medium).Count);

        var result = new MusicBrainzAlbumInfo(
            Clean(release.Id),
            Clean(release.ReleaseGroup?.Id),
            Clean(release.Title),
            JoinArtistCredit(release.ArtistCredit),
            Clean(release.ReleaseGroup?.FirstReleaseDate),
            Clean(release.Date),
            Clean(release.ReleaseGroup?.PrimaryType),
            NormalizeStrings(release.ReleaseGroup?.SecondaryTypes ?? []),
            Clean(release.Status),
            Clean(release.Country),
            Clean(release.Barcode),
            Clean(release.Packaging),
            Clean(release.Disambiguation),
            labels,
            formats,
            trackTotal,
            MapGenres(
                release.ReleaseGroup?.Genres ?? [],
                release.ReleaseGroup?.Tags ?? [],
                release.Genres,
                release.Tags),
            tracks,
            artwork.Cover.Data,
            artwork.Cover.Outcome,
            Clean(release.Annotation),
            FindWikipediaUrl(release.Relations),
            FindWikidataUrl(release.Relations),
            MapArtistCredits(release.ArtistCredit),
            MapExternalLinks(release.Relations));

        if (_assetCache is { IsEnabled: true })
        {
            // Store metadata without embedded cover bytes; cover artwork lives
            // deduplicated in the AlbumCovers category.
            var metadataOnly = result with
            {
                CoverArtwork = null,
                CoverOutcome = ArtworkFetchOutcome.NotAvailable
            };
            _assetCache.SetJson(AssetCacheCategory.MusicInfo, cacheKey, metadataOnly, AssetCacheService.MusicInfoTtl);
        }

        return result;
    }

    private Task<MatchedRecording?> FindRecordingAsync(
        string title,
        string artist,
        string album,
        string isrc,
        TimeSpan duration,
        CancellationToken cancellationToken,
        bool forCoverArt = false)
    {
        var normalized = NormalizeTrackQuery(new MusicBrainzTrackQuery(
            Title: title,
            Artist: artist,
            Album: album,
            Isrc: isrc,
            Duration: duration));
        return FindRecordingAsync(normalized, cancellationToken, forCoverArt);
    }

    private async Task<MatchedRecording?> FindRecordingAsync(
        NormalizedTrackQuery query,
        CancellationToken cancellationToken,
        bool forCoverArt = false)
    {
        var queries = BuildRecordingQueries(query);
        if (queries.Count == 0)
        {
            return null;
        }

        foreach (var candidateQuery in queries)
        {
            var searchUri = new Uri(
                $"https://musicbrainz.org/ws/2/recording/?query={Uri.EscapeDataString(candidateQuery.LuceneQuery)}&fmt=json&limit=15");
            using var response = await SendMusicBrainzAsync(searchUri, cancellationToken);
            response.EnsureSuccessStatusCode();
            var payload = await ReadMusicBrainzPayloadAsync<RecordingSearchResponse>(response, cancellationToken);
            var candidates = payload.Recordings
                .OrderByDescending(item => ScoreRecording(item, query))
                .Where(item => IsConfidentRecording(item, query, candidateQuery.IsIsrcQuery));
            if (!forCoverArt)
            {
                var recording = candidates.FirstOrDefault();
                if (recording is not null)
                {
                    var release = recording.Releases
                        .OrderByDescending(item => ScoreRelease(item, recording, query))
                        .FirstOrDefault();
                    return new MatchedRecording(recording, release);
                }

                continue;
            }

            foreach (var recording in candidates)
            {
                var release = SelectCoverArtRelease(recording, query.Title, query.Artist, query.Album);
                if (release is not null)
                {
                    return new MatchedRecording(recording, release);
                }
            }
        }

        return null;
    }

    private static ReleaseResult? SelectCoverArtRelease(
        RecordingResult recording,
        string requestedTitle,
        string requestedArtist,
        string requestedAlbum)
    {
        if (!ArtistMatches(recording.ArtistCredit, requestedArtist)
            || IsUnrequestedAlternateVersion(recording, requestedTitle))
        {
            return null;
        }

        var albumProvided = !string.IsNullOrWhiteSpace(requestedAlbum);
        return recording.Releases
            .Where(release => !string.Equals(release.Status, "Bootleg", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(release.Status, "Pseudo-Release", StringComparison.OrdinalIgnoreCase))
            // Search results omit a release's artist credit when it equals the
            // recording's; a compilation carries its own (often Various Artists).
            .Where(release => ArtistMatches(
                release.ArtistCredit.Count > 0 ? release.ArtistCredit : recording.ArtistCredit,
                requestedArtist))
            .Where(release => albumProvided
                ? AlbumTitleMatches(release.Title, requestedAlbum)
                : !IsCompilationLikeRelease(release))
            .OrderByDescending(release => ScoreRelease(release, requestedAlbum))
            .FirstOrDefault();
    }

    internal static bool AlbumTitleMatches(string? candidate, string requested)
    {
        return MetadataTextEquals(candidate, requested)
            || MetadataTextEquals(
                StripAlbumEditionQualifier(candidate ?? string.Empty),
                StripAlbumEditionQualifier(requested));
    }

    internal static string StripAlbumEditionQualifier(string value)
    {
        var current = value.Trim();
        while (true)
        {
            var stripped = AlbumEditionSuffix.Replace(current, string.Empty).Trim();
            if (stripped.Length == 0 || stripped == current)
            {
                return current;
            }

            current = stripped;
        }
    }

    private static bool IsCompilationLikeRelease(ReleaseResult release)
    {
        return release.ReleaseGroup?.SecondaryTypes.Any(type =>
            type.Equals("Compilation", StringComparison.OrdinalIgnoreCase)
            || type.Equals("Remix", StringComparison.OrdinalIgnoreCase)
            || type.Equals("DJ-mix", StringComparison.OrdinalIgnoreCase)
            || type.Equals("Mixtape/Street", StringComparison.OrdinalIgnoreCase)) == true;
    }

    private static bool IsUnrequestedAlternateVersion(RecordingResult recording, string requestedTitle)
    {
        return HasUnrequestedAlternateVersion($"{recording.Title} {recording.Disambiguation}", requestedTitle);
    }

    internal static bool HasUnrequestedAlternateVersion(string? candidateText, string? requestedTitle)
    {
        var labels = AlternateVersionLabels(candidateText ?? string.Empty);
        return labels.Count > 0 && !labels.IsSubsetOf(AlternateVersionLabels(requestedTitle ?? string.Empty));
    }

    private static HashSet<string> AlternateVersionLabels(string value)
    {
        return AlternateVersionWord.Matches(value)
            .Select(match => NormalizeMetadataText(match.Value))
            .ToHashSet(StringComparer.Ordinal);
    }

    private static async Task<T> ReadMusicBrainzPayloadAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
                ?? throw new InvalidDataException("MusicBrainz returned an invalid response.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("MusicBrainz returned an invalid response.", ex);
        }
    }

    private async Task<(ArtworkFetch Cover, ArtworkFetch Disc)> FetchReleaseArtworkAsync(
        ReleaseResult release,
        CancellationToken cancellationToken,
        bool includeDisc = true)
    {
        var releaseId = Clean(release.Id);
        ArtworkFetch? cachedCover = null;
        ArtworkFetch? cachedDisc = null;
        if (_assetCache is { IsEnabled: true } && releaseId.Length > 0)
        {
            var foundCover = TryReadCachedReleaseCover(releaseId);
            if (foundCover.Outcome == ArtworkFetchOutcome.Retrieved)
            {
                cachedCover = foundCover;
                if (!includeDisc)
                {
                    return (foundCover, ArtworkFetch.NotAvailable);
                }

                var discBytes = _assetCache.TryGetBytes(
                    AssetCacheCategory.AlbumCovers,
                    BuildReleaseDiscBlobKey(releaseId),
                    MaxArtworkBytes);
                if (discBytes is { Length: > 0 })
                {
                    return (foundCover, ArtworkFetch.Retrieved(discBytes));
                }
            }
        }

        CoverArtResponse? payload = null;
        var metadataFailed = false;
        try
        {
            var (response, _) = await SendArtworkRequestAsync(
                new Uri($"https://coverartarchive.org/release/{release.Id}/"),
                "application/json",
                cancellationToken);
            using (response)
            {
                if (response.StatusCode != HttpStatusCode.NotFound)
                {
                    response.EnsureSuccessStatusCode();
                    payload = await response.Content.ReadFromJsonAsync<CoverArtResponse>(cancellationToken: cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsOptionalArtworkFailure(ex))
        {
            // The release index could not be read, so we cannot tell whether art exists;
            // treat downstream absence as a failure rather than "no artwork".
            metadataFailed = true;
            _diagnostics.RecordArtworkFailure(
                "metadata", release.Id, ArtworkOriginHost, ExtractStatusCode(ex), ex.GetType().Name);
        }

        var front = payload?.Images.FirstOrDefault(image => image.Approved && image.Front)
            ?? payload?.Images.FirstOrDefault(image => image.Approved && image.Types.Contains("Front", StringComparer.OrdinalIgnoreCase));
        var medium = payload?.Images.FirstOrDefault(image => image.Approved && image.Types.Contains("Medium", StringComparer.OrdinalIgnoreCase));

        var coverTask = cachedCover.HasValue
            ? Task.FromResult(cachedCover.Value)
            : FetchCoverArtworkAsync(release, front, metadataFailed, cancellationToken);
        var discTask = !includeDisc || medium is null
            ? Task.FromResult(metadataFailed ? ArtworkFetch.Failed : ArtworkFetch.NotAvailable)
            : DownloadArtworkAsync(medium, "disc", release.Id, cancellationToken);
        await Task.WhenAll(coverTask, discTask);
        var coverResult = await coverTask;
        var discResult = await discTask;

        if (_assetCache is { IsEnabled: true } && releaseId.Length > 0)
        {
            if (!cachedCover.HasValue
                && coverResult.Outcome == ArtworkFetchOutcome.Retrieved
                && coverResult.Data is { Length: > 0 })
            {
                WriteCachedReleaseCover(releaseId, coverResult.Data, coverResult.ResolvedUrl);
            }

            if (includeDisc
                && !cachedDisc.HasValue
                && discResult.Outcome == ArtworkFetchOutcome.Retrieved
                && discResult.Data is { Length: > 0 })
            {
                _assetCache.SetBytes(
                    AssetCacheCategory.AlbumCovers,
                    BuildReleaseDiscBlobKey(releaseId),
                    discResult.Data,
                    AssetCacheService.AlbumCoverTtl);
            }
        }

        return (coverResult, discResult);
    }

    private static HttpStatusCode? ExtractStatusCode(Exception exception)
    {
        return (exception as HttpRequestException)?.StatusCode;
    }

    private static bool IsOptionalArtworkFailure(Exception exception)
    {
        return exception is HttpRequestException
            or IOException
            or InvalidDataException
            or JsonException
            or NotSupportedException
            or TaskCanceledException
            or TimeoutException;
    }

    private async Task<ArtworkFetch> FetchCoverArtworkAsync(
        ReleaseResult release,
        CoverArtImage? front,
        bool metadataFailed,
        CancellationToken cancellationToken)
    {
        // Once we could not determine what exists (or a download errored), a later
        // absence is a failure to fetch, not proof that the artwork is missing.
        var failed = metadataFailed;

        if (front is not null)
        {
            var indexed = await DownloadArtworkAsync(front, "cover-indexed", release.Id, cancellationToken);
            if (indexed.Outcome == ArtworkFetchOutcome.Retrieved)
            {
                return indexed;
            }

            failed |= indexed.Outcome == ArtworkFetchOutcome.Failed;
        }

        var releaseFront = await TryDownloadFrontAsync(
            "release", release.Id, "cover-release-front", release.Id, cancellationToken);
        if (releaseFront.Outcome == ArtworkFetchOutcome.Retrieved)
        {
            return releaseFront;
        }

        failed |= releaseFront.Outcome == ArtworkFetchOutcome.Failed;

        var groupFront = await TryDownloadReleaseGroupFrontAsync(
            release.ReleaseGroup?.Id, release.Id, cancellationToken);
        if (groupFront.Outcome == ArtworkFetchOutcome.Retrieved)
        {
            return groupFront;
        }

        failed |= groupFront.Outcome == ArtworkFetchOutcome.Failed;

        return failed ? ArtworkFetch.Failed : ArtworkFetch.NotAvailable;
    }

    private async Task<ArtworkFetch> TryDownloadReleaseGroupFrontAsync(
        string? releaseGroupId,
        string? releaseId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(releaseGroupId))
        {
            return ArtworkFetch.NotAvailable;
        }

        return await TryDownloadFrontAsync(
            "release-group", releaseGroupId, "cover-release-group-front", releaseId, cancellationToken);
    }

    private async Task<string?> ResolveReleaseCoverArtworkUrlAsync(
        ReleaseResult release,
        CancellationToken cancellationToken)
    {
        var releaseId = Clean(release.Id);
        if (_assetCache is { IsEnabled: true } && releaseId.Length > 0)
        {
            var cachedRef = _assetCache.TryGetIndexJson<CachedReleaseCoverRef>(
                AssetCacheCategory.AlbumCovers,
                BuildReleaseCoverRefKey(releaseId));
            if (cachedRef is not null && IsValidCachedCoverUrl(cachedRef.ImageUrl))
            {
                return cachedRef.ImageUrl;
            }
        }

        CoverArtResponse? payload = null;
        try
        {
            var (response, _) = await SendArtworkRequestAsync(
                new Uri($"https://coverartarchive.org/release/{release.Id}/"),
                "application/json",
                cancellationToken);
            using (response)
            {
                if (response.StatusCode != HttpStatusCode.NotFound)
                {
                    response.EnsureSuccessStatusCode();
                    payload = await response.Content.ReadFromJsonAsync<CoverArtResponse>(cancellationToken: cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsOptionalArtworkFailure(ex))
        {
            _diagnostics.RecordArtworkFailure(
                "metadata-url", release.Id, ArtworkOriginHost, ExtractStatusCode(ex), ex.GetType().Name);
        }

        var front = payload?.Images.FirstOrDefault(image => image.Approved && image.Front)
            ?? payload?.Images.FirstOrDefault(image => image.Approved && image.Types.Contains("Front", StringComparer.OrdinalIgnoreCase));
        if (front is not null)
        {
            var candidates = new[]
            {
                front.Thumbnails.GetValueOrDefault("500"),
                front.Thumbnails.GetValueOrDefault("1200"),
                front.Image
            };
            var attempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var candidate in candidates)
            {
                if (string.IsNullOrWhiteSpace(candidate)
                    || !attempted.Add(candidate)
                    || !Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
                {
                    continue;
                }

                var resolved = await TryResolveArtworkImageUrlAsync(uri, "cover-indexed-url", release.Id, cancellationToken);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    CacheReleaseCoverUrl(releaseId, resolved);
                    return resolved;
                }
            }
        }

        var releaseFrontUrl = await TryResolveArtworkImageUrlAsync(
            new Uri($"https://coverartarchive.org/release/{release.Id}/front-500"),
            "cover-release-front-url",
            release.Id,
            cancellationToken);
        if (!string.IsNullOrWhiteSpace(releaseFrontUrl))
        {
            CacheReleaseCoverUrl(releaseId, releaseFrontUrl);
            return releaseFrontUrl;
        }

        var releaseGroupId = release.ReleaseGroup?.Id;
        if (string.IsNullOrWhiteSpace(releaseGroupId))
        {
            return null;
        }

        var groupFrontUrl = await TryResolveArtworkImageUrlAsync(
            new Uri($"https://coverartarchive.org/release-group/{releaseGroupId}/front-500"),
            "cover-release-group-front-url",
            release.Id,
            cancellationToken);
        if (!string.IsNullOrWhiteSpace(groupFrontUrl))
        {
            CacheReleaseCoverUrl(releaseId, groupFrontUrl);
        }

        return groupFrontUrl;
    }

    private ArtworkFetch TryReadCachedReleaseCover(string releaseId)
    {
        if (_assetCache is not { IsEnabled: true } || string.IsNullOrWhiteSpace(releaseId))
        {
            return ArtworkFetch.NotAvailable;
        }

        var coverRef = _assetCache.TryGetIndexJson<CachedReleaseCoverRef>(
            AssetCacheCategory.AlbumCovers,
            BuildReleaseCoverRefKey(releaseId));
        var resolvedUrl = coverRef is not null && IsValidCachedCoverUrl(coverRef.ImageUrl)
            ? coverRef.ImageUrl
            : string.Empty;
        var bytes = TryReadCachedReleaseCoverBytes(releaseId, resolvedUrl);
        return bytes is { Length: > 0 }
            ? ArtworkFetch.Retrieved(bytes, resolvedUrl)
            : ArtworkFetch.NotAvailable;
    }

    private byte[]? TryReadCachedReleaseCoverBytes(string? releaseId, string? imageUrl)
    {
        if (_assetCache is not { IsEnabled: true })
        {
            return null;
        }

        if (IsValidCachedCoverUrl(imageUrl))
        {
            var byUrl = _assetCache.TryGetBytes(
                AssetCacheCategory.AlbumCovers,
                $"cover-blob:{imageUrl}",
                MaxArtworkBytes);
            if (byUrl is { Length: > 0 })
            {
                return byUrl;
            }
        }

        if (!string.IsNullOrWhiteSpace(releaseId))
        {
            return _assetCache.TryGetBytes(
                AssetCacheCategory.AlbumCovers,
                BuildReleaseCoverFallbackBlobKey(releaseId),
                MaxArtworkBytes);
        }

        return null;
    }

    private void WriteCachedReleaseCover(string releaseId, byte[] data, string resolvedUrl)
    {
        if (_assetCache is not { IsEnabled: true } || data is not { Length: > 0 })
        {
            return;
        }

        if (IsValidCachedCoverUrl(resolvedUrl))
        {
            _assetCache.SetBytes(
                AssetCacheCategory.AlbumCovers,
                $"cover-blob:{resolvedUrl}",
                data,
                AssetCacheService.AlbumCoverTtl);
            CacheReleaseCoverUrl(releaseId, resolvedUrl);
        }
        else if (!string.IsNullOrWhiteSpace(releaseId))
        {
            _assetCache.SetBytes(
                AssetCacheCategory.AlbumCovers,
                BuildReleaseCoverFallbackBlobKey(releaseId),
                data,
                AssetCacheService.AlbumCoverTtl);
        }
    }

    private void CacheReleaseCoverUrl(string releaseId, string resolvedUrl)
    {
        if (_assetCache is not { IsEnabled: true }
            || string.IsNullOrWhiteSpace(releaseId)
            || !IsValidCachedCoverUrl(resolvedUrl))
        {
            return;
        }

        _assetCache.SetIndexJson(
            AssetCacheCategory.AlbumCovers,
            BuildReleaseCoverRefKey(releaseId),
            new CachedReleaseCoverRef(resolvedUrl),
            AssetCacheService.AlbumCoverTtl);
    }

    private bool IsValidCachedCoverUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        return !_enforceTrustedArtworkHosts || IsTrustedArtworkHost(uri.IdnHost);
    }

    private static string BuildTrackInfoCacheKey(string title, string artist, string album, TimeSpan duration)
    {
        var cleanTitle = Clean(title).ToLowerInvariant();
        var cleanArtist = Clean(artist).ToLowerInvariant();
        if (cleanTitle.Length == 0 || cleanArtist.Length == 0)
        {
            return string.Empty;
        }

        var cleanAlbum = Clean(album).ToLowerInvariant();
        var durationBucket = duration > TimeSpan.Zero
            ? (int)(Math.Round(duration.TotalSeconds / 5.0) * 5)
            : 0;
        return $"mb-track:{cleanTitle}|{cleanArtist}|{cleanAlbum}|{durationBucket}";
    }

    private static string BuildTrackCoverCacheKey(string title, string artist, string album)
    {
        var cleanTitle = Clean(title).ToLowerInvariant();
        var cleanArtist = Clean(artist).ToLowerInvariant();
        if (cleanTitle.Length == 0 || cleanArtist.Length == 0)
        {
            return string.Empty;
        }

        return $"mb-track-cover:{cleanTitle}|{cleanArtist}|{Clean(album).ToLowerInvariant()}";
    }

    private static string BuildReleaseCoverRefKey(string releaseId) =>
        $"mb-release-cover-ref:{releaseId.Trim().ToLowerInvariant()}";

    private static string BuildReleaseCoverFallbackBlobKey(string releaseId) =>
        $"mb-release-cover:{releaseId.Trim().ToLowerInvariant()}";

    private static string BuildReleaseDiscBlobKey(string releaseId) =>
        $"mb-release-disc:{releaseId.Trim().ToLowerInvariant()}";

    private sealed record CachedReleaseCoverRef(string ImageUrl);

    private sealed record CachedTrackCoverRef(string ReleaseId, string ImageUrl);

    private async Task<string?> TryResolveArtworkImageUrlAsync(
        Uri uri,
        string stage,
        string? releaseId,
        CancellationToken cancellationToken)
    {
        try
        {
            var (response, finalUri) = await SendArtworkRequestAsync(uri, "image/*", cancellationToken, HttpMethod.Head);
            using (response)
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }

                if (response.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented)
                {
                    var (getResponse, getFinalUri) = await SendArtworkRequestAsync(uri, "image/*", cancellationToken, HttpMethod.Get);
                    using (getResponse)
                    {
                        if (getResponse.StatusCode == HttpStatusCode.NotFound)
                        {
                            return null;
                        }

                        getResponse.EnsureSuccessStatusCode();
                        ValidateArtworkContentType(getResponse);
                        return getFinalUri.AbsoluteUri;
                    }
                }

                response.EnsureSuccessStatusCode();
                ValidateArtworkContentType(response);
                return finalUri.AbsoluteUri;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsOptionalArtworkFailure(ex))
        {
            _diagnostics.RecordArtworkFailure(stage, releaseId, uri.Host, ExtractStatusCode(ex), ex.GetType().Name);
            return null;
        }
    }

    private static void ValidateArtworkContentType(HttpResponseMessage response)
    {
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (!string.IsNullOrWhiteSpace(mediaType)
            && !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(mediaType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The artwork service returned an invalid image.");
        }
    }

    private async Task<ArtworkFetch> TryDownloadFrontAsync(
        string entity,
        string id,
        string stage,
        string? releaseId,
        CancellationToken cancellationToken)
    {
        var uri = new Uri($"https://coverartarchive.org/{entity}/{id}/front-500");
        try
        {
            var (response, finalUri) = await SendArtworkRequestAsync(uri, "image/*", cancellationToken);
            using (response)
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return ArtworkFetch.NotAvailable;
                }

                response.EnsureSuccessStatusCode();
                return ArtworkFetch.Retrieved(
                    await ReadArtworkBytesAsync(response, cancellationToken),
                    finalUri.AbsoluteUri);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsOptionalArtworkFailure(ex))
        {
            _diagnostics.RecordArtworkFailure(stage, releaseId, uri.Host, ExtractStatusCode(ex), ex.GetType().Name);
            return ArtworkFetch.Failed;
        }
    }

    private async Task<ArtworkFetch> DownloadArtworkAsync(
        CoverArtImage image,
        string stage,
        string? releaseId,
        CancellationToken cancellationToken)
    {
        var candidates = new[]
        {
            image.Thumbnails.GetValueOrDefault("1200"),
            image.Thumbnails.GetValueOrDefault("500"),
            image.Image
        };
        var attempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var failed = false;
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)
                || !attempted.Add(candidate)
                || !Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
            {
                continue;
            }

            try
            {
                var (response, finalUri) = await SendArtworkRequestAsync(uri, "image/*", cancellationToken);
                using (response)
                {
                    if (response.StatusCode == HttpStatusCode.NotFound)
                    {
                        continue;
                    }

                    response.EnsureSuccessStatusCode();
                    return ArtworkFetch.Retrieved(
                        await ReadArtworkBytesAsync(response, cancellationToken),
                        finalUri.AbsoluteUri);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (IsOptionalArtworkFailure(ex))
            {
                // Try the next thumbnail/original URL before giving up on this image.
                failed = true;
                _diagnostics.RecordArtworkFailure(stage, releaseId, uri.Host, ExtractStatusCode(ex), ex.GetType().Name);
            }
        }

        return failed ? ArtworkFetch.Failed : ArtworkFetch.NotAvailable;
    }

    private async Task<(HttpResponseMessage Response, Uri FinalUri)> SendArtworkRequestAsync(
        Uri uri,
        string accept,
        CancellationToken cancellationToken,
        HttpMethod? method = null)
    {
        var effectiveMethod = method ?? HttpMethod.Get;
        var target = NormalizeArtworkUri(uri);
        ThrowIfArtworkBackoffActive();
        for (var attempt = 1; ; attempt++)
        {
            HttpResponseMessage response;
            Uri finalUri;
            try
            {
                (response, finalUri) = await SendArtworkRequestOnceAsync(target, accept, effectiveMethod, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (
                attempt < MaxArtworkAttempts
                && IsTransientArtworkTransportFailure(ex))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), cancellationToken);
                continue;
            }

            if (attempt >= MaxArtworkAttempts || !IsTransientArtworkStatus(response.StatusCode))
            {
                return (response, finalUri);
            }

            // Cover Art Archive / Internet Archive can answer with a transient 429/503;
            // retry a couple of times. A long Retry-After is returned to the caller
            // instead of contacting the service again before its requested time.
            var delay = GetArtworkRetryDelay(response, attempt);
            if (delay is null)
            {
                return (response, finalUri);
            }

            response.Dispose();
            if (delay.Value > TimeSpan.Zero)
            {
                await Task.Delay(delay.Value, cancellationToken);
            }
        }
    }

    private async Task<(HttpResponseMessage Response, Uri FinalUri)> SendArtworkRequestOnceAsync(
        Uri target,
        string accept,
        HttpMethod method,
        CancellationToken cancellationToken)
    {
        var current = target;
        for (var redirectCount = 0; redirectCount <= MaxArtworkRedirects; redirectCount++)
        {
            using var request = new HttpRequestMessage(method, current);
            request.Headers.Accept.ParseAdd(accept);
            var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (!IsRedirect(response.StatusCode))
            {
                return (response, current);
            }

            var location = response.Headers.Location;
            response.Dispose();
            if (location is null)
            {
                throw new ArtworkProtocolException("The artwork service returned an invalid redirect.");
            }

            var redirected = location.IsAbsoluteUri ? location : new Uri(current, location);
            current = NormalizeArtworkUri(redirected);
        }

        throw new ArtworkProtocolException("The artwork service returned too many redirects.");
    }

    private static bool IsTransientArtworkTransportFailure(Exception exception)
    {
        return exception is HttpRequestException and not ArtworkProtocolException
            or IOException
            or TaskCanceledException
            or TimeoutException;
    }

    private static bool IsTransientArtworkStatus(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;
    }

    private static TimeSpan? GetArtworkRetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        TimeSpan? hint = null;
        if (retryAfter?.Delta is { } delta)
        {
            hint = delta;
        }
        else if (retryAfter?.Date is { } date)
        {
            hint = date - DateTimeOffset.UtcNow;
        }

        var delay = hint ?? TimeSpan.FromMilliseconds(250 * attempt);
        if (delay < TimeSpan.Zero)
        {
            delay = TimeSpan.Zero;
        }

        if (delay > MaxArtworkRetryDelay)
        {
            lock (ArtworkBackoffSync)
            {
                var now = DateTimeOffset.UtcNow;
                var retryAt = delay >= DateTimeOffset.MaxValue - now
                    ? DateTimeOffset.MaxValue
                    : now + delay;
                if (retryAt > _artworkRetryNotBefore)
                {
                    _artworkRetryNotBefore = retryAt;
                }
            }

            return null;
        }

        return delay;
    }

    private static void ThrowIfArtworkBackoffActive()
    {
        lock (ArtworkBackoffSync)
        {
            if (_artworkRetryNotBefore > DateTimeOffset.UtcNow)
            {
                throw new ArtworkProtocolException("The artwork service asked Mystral to wait before trying again.");
            }

            _artworkRetryNotBefore = DateTimeOffset.MinValue;
        }
    }

    private Uri NormalizeArtworkUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArtworkProtocolException("The artwork service returned an invalid address.");
        }

        if (_enforceTrustedArtworkHosts && !IsTrustedArtworkHost(uri.IdnHost))
        {
            throw new ArtworkProtocolException("The artwork service returned an untrusted address.");
        }

        if (uri.Scheme == Uri.UriSchemeHttp)
        {
            var builder = new UriBuilder(uri)
            {
                Scheme = Uri.UriSchemeHttps,
                Port = -1
            };
            uri = builder.Uri;
        }

        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArtworkProtocolException("The artwork service returned an unsupported address.");
        }

        return uri;
    }

    private static bool IsTrustedArtworkHost(string host)
    {
        return string.Equals(host, "coverartarchive.org", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".coverartarchive.org", StringComparison.OrdinalIgnoreCase)
               || string.Equals(host, "archive.org", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".archive.org", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRedirect(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;
    }

    private static async Task<byte[]> ReadArtworkBytesAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is > MaxArtworkBytes)
        {
            throw new InvalidDataException("The artwork response is too large.");
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (!string.IsNullOrWhiteSpace(mediaType)
            && !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(mediaType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The artwork service returned an invalid image.");
        }

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await input.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            if (output.Length + read > MaxArtworkBytes)
            {
                throw new InvalidDataException("The artwork response is too large.");
            }

            output.Write(buffer, 0, read);
        }

        if (output.Length == 0)
        {
            throw new InvalidDataException("The artwork response is empty.");
        }

        return output.ToArray();
    }

    private async Task<HttpResponseMessage> SendMusicBrainzAsync(Uri uri, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            HttpResponseMessage response;
            TimeSpan? retryDelay;
            try
            {
                var result = await SendMusicBrainzOnceAsync(uri, attempt, cancellationToken);
                response = result.Response;
                retryDelay = result.RetryDelay;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (
                attempt < MaxMusicBrainzAttempts
                && IsTransientMusicBrainzTransportFailure(ex))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), cancellationToken);
                continue;
            }

            if (!IsTransientMusicBrainzStatus(response.StatusCode)
                || attempt >= MaxMusicBrainzAttempts
                || retryDelay is null)
            {
                return response;
            }

            response.Dispose();
            if (retryDelay.Value > TimeSpan.Zero)
            {
                await Task.Delay(retryDelay.Value, cancellationToken);
            }
        }
    }

    private async Task<(HttpResponseMessage Response, TimeSpan? RetryDelay)> SendMusicBrainzOnceAsync(
        Uri uri,
        int attempt,
        CancellationToken cancellationToken)
    {
        await MusicBrainzRateGate.WaitAsync(cancellationToken);
        try
        {
            await WaitForMusicBrainzTurnAsync(cancellationToken);
            using var attemptCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCancellation.CancelAfter(MusicBrainzAttemptTimeout);
            HttpResponseMessage? response = null;
            try
            {
                response = await _httpClient.GetAsync(
                    uri,
                    HttpCompletionOption.ResponseHeadersRead,
                    attemptCancellation.Token);
                if (response.IsSuccessStatusCode)
                {
                    await BufferMusicBrainzContentAsync(response, attemptCancellation.Token);
                }
            }
            catch
            {
                response?.Dispose();
                throw;
            }
            finally
            {
                // A request may have reached the service even when the transport
                // failed, so every started attempt advances the shared rate gate.
                _nextMusicBrainzRequestAt = DateTimeOffset.UtcNow + MusicBrainzRequestSpacing;
            }

            // Publish a server-requested cooldown before releasing the gate so a
            // queued artist or album lookup cannot slip through it.
            var retryDelay = IsTransientMusicBrainzStatus(response.StatusCode)
                ? GetMusicBrainzRetryDelay(response, attempt)
                : null;
            return (response, retryDelay);
        }
        finally
        {
            MusicBrainzRateGate.Release();
        }
    }

    private static bool IsTransientMusicBrainzTransportFailure(Exception exception)
    {
        return exception is HttpRequestException { StatusCode: null }
            or IOException
            or OperationCanceledException
            or TimeoutException;
    }

    private static async Task BufferMusicBrainzContentAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var content = response.Content;
        if (content.Headers.ContentLength is > MaxMusicBrainzPayloadBytes)
        {
            throw new InvalidDataException("MusicBrainz returned too much information.");
        }

        await using var input = await content.ReadAsStreamAsync(cancellationToken);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await input.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            if (output.Length + read > MaxMusicBrainzPayloadBytes)
            {
                throw new InvalidDataException("MusicBrainz returned too much information.");
            }

            output.Write(buffer, 0, read);
        }

        var bufferedContent = new ByteArrayContent(output.ToArray());
        foreach (var header in content.Headers)
        {
            bufferedContent.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        response.Content = bufferedContent;
        content.Dispose();
    }

    internal static bool IsTransientMusicBrainzStatus(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;
    }

    private static TimeSpan? GetMusicBrainzRetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        TimeSpan? hint = null;
        if (retryAfter?.Delta is { } delta)
        {
            hint = delta;
        }
        else if (retryAfter?.Date is { } date)
        {
            hint = date - DateTimeOffset.UtcNow;
        }

        var delay = hint ?? TimeSpan.FromMilliseconds(250 * attempt);
        if (delay < TimeSpan.Zero)
        {
            delay = TimeSpan.Zero;
        }

        lock (MusicBrainzBackoffSync)
        {
            var now = DateTimeOffset.UtcNow;
            var retryAt = delay >= DateTimeOffset.MaxValue - now
                ? DateTimeOffset.MaxValue
                : now + delay;
            if (retryAt > _musicBrainzRetryNotBefore)
            {
                _musicBrainzRetryNotBefore = retryAt;
                _musicBrainzBackoffStatus = response.StatusCode;
            }
        }

        return delay <= MaxMusicBrainzRetryDelay ? delay : null;
    }

    private static async Task WaitForMusicBrainzTurnAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var now = DateTimeOffset.UtcNow;
            DateTimeOffset retryNotBefore;
            HttpStatusCode backoffStatus;
            lock (MusicBrainzBackoffSync)
            {
                if (_musicBrainzRetryNotBefore <= now)
                {
                    _musicBrainzRetryNotBefore = DateTimeOffset.MinValue;
                    _musicBrainzBackoffStatus = HttpStatusCode.ServiceUnavailable;
                }

                retryNotBefore = _musicBrainzRetryNotBefore;
                backoffStatus = _musicBrainzBackoffStatus;
            }

            var retryWait = retryNotBefore - now;
            if (retryWait > MaxMusicBrainzRetryDelay)
            {
                throw new HttpRequestException(
                    "MusicBrainz asked Mystral to wait before trying again.",
                    null,
                    backoffStatus);
            }

            var waitUntil = _nextMusicBrainzRequestAt > retryNotBefore
                ? _nextMusicBrainzRequestAt
                : retryNotBefore;
            var wait = waitUntil - now;
            if (wait <= TimeSpan.Zero)
            {
                return;
            }

            await Task.Delay(wait, cancellationToken);
            // Retry-After can be extended while this request is queued. Re-read it
            // immediately before sending rather than relying on a stale snapshot.
        }
    }

    private static (MediumResult? Medium, TrackResult? Track) FindRecordingTrack(
        ReleaseResult? release,
        string? recordingId,
        NormalizedTrackQuery? query = null)
    {
        if (release is null)
        {
            return (null, null);
        }

        if (query is not null && (query.HasTrackNumber || query.HasTrackTotal))
        {
            MediumResult? bestMedium = null;
            TrackResult? bestTrack = null;
            var bestScore = int.MinValue;
            foreach (var medium in release.Media)
            {
                var tracks = GetMediumTracks(medium);
                var candidateTrack = !string.IsNullOrWhiteSpace(recordingId)
                    ? tracks.FirstOrDefault(track => TextEquals(track.Recording?.Id, recordingId))
                        ?? tracks.FirstOrDefault(track => TrackMatchesNumber(track, query))
                        ?? tracks.FirstOrDefault(track => !string.IsNullOrWhiteSpace(track.Number))
                        ?? tracks.FirstOrDefault()
                    : tracks.FirstOrDefault(track => TrackMatchesNumber(track, query))
                        ?? tracks.FirstOrDefault(track => !string.IsNullOrWhiteSpace(track.Number))
                        ?? tracks.FirstOrDefault();

                var score = 0;
                if (!string.IsNullOrWhiteSpace(recordingId)
                    && TextEquals(candidateTrack?.Recording?.Id, recordingId))
                {
                    score += 4;
                }

                if (query.HasTrackNumber && candidateTrack is not null && TrackMatchesNumber(candidateTrack, query))
                {
                    score += 3;
                }

                if (query.HasTrackTotal && MediumMatchesTrackTotal(medium, query))
                {
                    score += 2;
                }

                if (score > bestScore && (candidateTrack is not null || medium.TrackCount is > 0))
                {
                    bestScore = score;
                    bestMedium = medium;
                    bestTrack = candidateTrack;
                }
            }

            if (bestMedium is not null && bestScore > 0)
            {
                return (bestMedium, bestTrack);
            }
        }

        if (!string.IsNullOrWhiteSpace(recordingId))
        {
            foreach (var medium in release.Media)
            {
                var matchingTrack = GetMediumTracks(medium).FirstOrDefault(track =>
                    TextEquals(track.Recording?.Id, recordingId));
                if (matchingTrack is not null)
                {
                    return (medium, matchingTrack);
                }
            }
        }

        var matchingMedium = release.Media
            .FirstOrDefault(medium => GetMediumTracks(medium).Any(track => !string.IsNullOrWhiteSpace(track.Number)))
            ?? release.Media.FirstOrDefault();
        TrackResult? track = null;
        if (matchingMedium is not null)
        {
            var mediumTracks = GetMediumTracks(matchingMedium);
            track = mediumTracks.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.Number))
                ?? mediumTracks.FirstOrDefault();
        }

        return (matchingMedium, track);
    }

    private static IReadOnlyList<TrackResult> GetMediumTracks(MediumResult medium)
    {
        return medium.LookupTracks.Count > 0 ? medium.LookupTracks : medium.Tracks;
    }

    private static IReadOnlyList<MusicBrainzArtistCredit> MapArtistCredits(
        IEnumerable<ArtistCredit> credits)
    {
        return credits
            .Select(credit => new MusicBrainzArtistCredit(
                Clean(credit.Artist?.Id),
                Clean(credit.Name ?? credit.Artist?.Name),
                credit.JoinPhrase ?? string.Empty))
            .Where(credit => credit.Name.Length > 0 || credit.ArtistId.Length > 0)
            .ToArray();
    }

    private static IReadOnlyList<MusicBrainzAlbumTrack> MapAlbumTracks(
        ReleaseResult release,
        string recordingId)
    {
        // Selection remains a presentation concern; each row carries its recording
        // identity so the active recording can be matched without title heuristics.
        _ = recordingId;
        var albumArtist = JoinArtistCredit(release.ArtistCredit);
        var tracks = new List<MusicBrainzAlbumTrack>();
        var fallbackMediumPosition = 0;
        foreach (var medium in release.Media)
        {
            fallbackMediumPosition++;
            var mediumPosition = medium.Position is > 0
                ? medium.Position.Value
                : fallbackMediumPosition;
            var fallbackTrackPosition = 0;
            foreach (var track in GetMediumTracks(medium))
            {
                fallbackTrackPosition++;
                var recording = track.Recording;
                var trackArtist = JoinArtistCredit(track.ArtistCredit);
                if (trackArtist.Length == 0)
                {
                    trackArtist = JoinArtistCredit(recording?.ArtistCredit ?? []);
                }

                if (trackArtist.Length == 0)
                {
                    trackArtist = albumArtist;
                }

                tracks.Add(new MusicBrainzAlbumTrack(
                    Clean(recording?.Id),
                    mediumPosition,
                    Clean(medium.Title),
                    Clean(medium.Format),
                    track.Position is > 0 ? track.Position.Value : fallbackTrackPosition,
                    Clean(track.Number),
                    Clean(track.Title ?? recording?.Title),
                    trackArtist,
                    ToDuration(track.Length ?? recording?.Length)));
            }
        }

        return tracks;
    }

    private static IReadOnlyList<string> MapGenres(params IEnumerable<TagResult>[] sources)
    {
        return sources
            .SelectMany(source => source)
            .Select(item => (Name: Clean(item.Name), item.Count))
            .Where(item => item.Name.Length > 0)
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Name: group.First().Name, Count: group.Max(item => item.Count)))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(item => item.Name)
            .ToArray();
    }

    private static IReadOnlyList<string> NormalizeStrings(IEnumerable<string?> values)
    {
        return values
            .Select(Clean)
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IReadOnlyList<string> FindArtistImagePageUrls(IEnumerable<RelationResult> relations)
    {
        var urls = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var relation in relations)
        {
            if (!string.Equals(relation.Type, "image", StringComparison.OrdinalIgnoreCase)
                || relation.Ended
                || !string.IsNullOrWhiteSpace(relation.End))
            {
                continue;
            }

            var value = Clean(relation.Url?.Resource);
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps
                || !uri.IsDefaultPort
                || !string.IsNullOrEmpty(uri.UserInfo)
                || !string.IsNullOrEmpty(uri.Query)
                || !string.IsNullOrEmpty(uri.Fragment)
                || !string.Equals(uri.IdnHost, "commons.wikimedia.org", StringComparison.OrdinalIgnoreCase)
                || !uri.AbsolutePath.StartsWith("/wiki/File:", StringComparison.OrdinalIgnoreCase)
                || uri.AbsolutePath.Length <= "/wiki/File:".Length)
            {
                continue;
            }

            var normalized = uri.GetLeftPart(UriPartial.Path);
            if (seen.Add(normalized))
            {
                urls.Add(normalized);
            }
        }

        return urls;
    }

    private static string FindWikidataUrl(IEnumerable<RelationResult> relations)
    {
        foreach (var relation in relations)
        {
            if (!string.Equals(relation.Type, "wikidata", StringComparison.OrdinalIgnoreCase)
                || relation.Ended
                || !string.IsNullOrWhiteSpace(relation.End))
            {
                continue;
            }

            var entityId = ArtistArtworkService.ParseWikidataEntityId(relation.Url?.Resource);
            if (entityId.Length > 0)
            {
                return $"https://www.wikidata.org/wiki/{entityId}";
            }
        }

        return string.Empty;
    }

    private static string FindWikipediaUrl(IEnumerable<RelationResult> relations)
    {
        string fallback = string.Empty;
        foreach (var relation in relations)
        {
            if (!string.Equals(relation.Type, "wikipedia", StringComparison.OrdinalIgnoreCase)
                || relation.Ended
                || !string.IsNullOrWhiteSpace(relation.End))
            {
                continue;
            }

            if (!TryNormalizeWikipediaUrl(relation.Url?.Resource, out var normalized, out var isEnglish))
            {
                continue;
            }

            if (isEnglish)
            {
                return normalized;
            }

            if (fallback.Length == 0)
            {
                fallback = normalized;
            }
        }

        return fallback;
    }

    internal static bool TryNormalizeWikipediaUrl(
        string? value,
        out string normalized,
        out bool isEnglish)
    {
        normalized = string.Empty;
        isEnglish = false;
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !uri.IdnHost.EndsWith(".wikipedia.org", StringComparison.OrdinalIgnoreCase)
            || !uri.AbsolutePath.StartsWith("/wiki/", StringComparison.Ordinal)
            || uri.AbsolutePath.Length <= "/wiki/".Length)
        {
            return false;
        }

        var subdomain = uri.IdnHost[..^".wikipedia.org".Length];
        if (subdomain.Length is < 2 or > 12
            || subdomain.Any(ch => !(char.IsAsciiLetterLower(ch) || ch == '-')))
        {
            return false;
        }

        normalized = uri.GetLeftPart(UriPartial.Path);
        isEnglish = string.Equals(subdomain, "en", StringComparison.OrdinalIgnoreCase);
        return true;
    }

    private static MusicBrainzRating? MapRating(RatingResult? rating)
    {
        if (rating is null || rating.VotesCount <= 0 || rating.Value is not > 0)
        {
            return null;
        }

        return new MusicBrainzRating(
            Math.Clamp(rating.Value.Value, 0, 5),
            rating.VotesCount);
    }

    private static IReadOnlyList<MusicBrainzCreditEntry> MapCredits(IEnumerable<RelationResult> relations)
    {
        var order = new List<(string Role, string ArtistKey)>();
        var grouped = new Dictionary<(string Role, string ArtistKey), (string ArtistId, string ArtistName, List<string> Attributes)>();

        foreach (var relation in relations)
        {
            if (relation.Artist is null)
            {
                continue;
            }

            var artistName = Clean(relation.Artist.Name);
            var artistId = Clean(relation.Artist.Id);
            if (artistName.Length == 0)
            {
                continue;
            }

            var role = FormatCreditRole(relation.Type);
            if (role.Length == 0)
            {
                continue;
            }

            var artistKey = artistId.Length > 0
                ? artistId.ToLowerInvariant()
                : artistName.ToLowerInvariant();
            var key = (role, artistKey);
            if (!grouped.TryGetValue(key, out var entry))
            {
                entry = (artistId, artistName, []);
                grouped[key] = entry;
                order.Add(key);
            }

            foreach (var attribute in relation.Attributes)
            {
                var cleanedAttr = Clean(attribute);
                if (cleanedAttr.Length > 0
                    && !entry.Attributes.Contains(cleanedAttr, StringComparer.OrdinalIgnoreCase))
                {
                    entry.Attributes.Add(cleanedAttr);
                }
            }
        }

        return order
            .Select(key =>
            {
                var entry = grouped[key];
                return new MusicBrainzCreditEntry(
                    key.Role,
                    entry.ArtistId,
                    entry.ArtistName,
                    entry.Attributes.ToArray());
            })
            .Take(24)
            .ToArray();
    }

    private static string FormatCreditRole(string? relationType)
    {
        var type = Clean(relationType).ToLowerInvariant();
        return type switch
        {
            "producer" => "Producer",
            "co-producer" => "Co-producer",
            "executive producer" => "Executive producer",
            "mix" => "Mixing",
            "mastering" => "Mastering",
            "recording" => "Recording",
            "engineer" => "Engineer",
            "audio" => "Audio",
            "sound" => "Sound",
            "composer" => "Composer",
            "lyricist" => "Lyricist",
            "writer" => "Writer",
            "arranger" or "instrument arranger" or "vocal arranger" or "orchestrator" => "Arranger",
            "vocal" => "Vocals",
            "instrument" => "Instruments",
            "performer" => "Performer",
            "programming" => "Programming",
            "remixer" => "Remixer",
            "conductor" => "Conductor",
            "chorus master" => "Chorus master",
            "publisher" => "Publisher",
            "translator" => "Translator",
            "librettist" => "Librettist",
            _ => string.Empty
        };
    }

    private static IReadOnlyList<MusicBrainzWorkSummary> MapWorks(IEnumerable<RelationResult> relations)
    {
        var works = new List<MusicBrainzWorkSummary>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var relation in relations)
        {
            var work = relation.Work;
            if (work is null)
            {
                continue;
            }

            var workId = Clean(work.Id);
            var title = Clean(work.Title);
            if (title.Length == 0 && workId.Length == 0)
            {
                continue;
            }

            var key = workId.Length > 0 ? workId : title;
            if (!seen.Add(key))
            {
                continue;
            }

            works.Add(new MusicBrainzWorkSummary(
                workId,
                title,
                Clean(work.Type),
                NormalizeStrings(work.Languages),
                NormalizeStrings(work.Iswcs),
                MapCredits(work.Relations),
                FindWikipediaUrl(work.Relations),
                FindWikidataUrl(work.Relations)));
        }

        return works;
    }

    private static IReadOnlyList<MusicBrainzArtistRelation> MapArtistRelations(IEnumerable<RelationResult> relations)
    {
        var order = new List<(string ArtistKey, string Type, bool IsMemberOfTarget)>();
        var merged = new Dictionary<(string ArtistKey, string Type, bool IsMemberOfTarget),
            (string ArtistId, string Name, List<string> Attributes, string Begin, string End, bool Ended)>();

        foreach (var relation in relations)
        {
            if (relation.Artist is null)
            {
                continue;
            }

            var rawType = Clean(relation.Type).ToLowerInvariant();
            if (rawType is not ("member of band" or "founder" or "subgroup" or "collaboration"))
            {
                continue;
            }

            var artistId = Clean(relation.Artist.Id);
            var artistName = Clean(relation.Artist.Name);
            if (artistName.Length == 0)
            {
                continue;
            }

            // On MusicBrainz: for "member of band", direction="forward" means the subject
            // is a member of the target band; direction="backward" means the target artist
            // is a member of the subject band.
            var isMemberOfTarget = string.Equals(relation.Direction, "forward", StringComparison.OrdinalIgnoreCase);
            var artistKey = artistId.Length > 0 ? artistId.ToLowerInvariant() : artistName.ToLowerInvariant();
            var key = (artistKey, rawType, isMemberOfTarget);
            var begin = Clean(relation.Begin);
            var end = Clean(relation.End);
            var ended = relation.Ended || end.Length > 0;

            if (!merged.TryGetValue(key, out var existing))
            {
                existing = (artistId, artistName, [], begin, end, ended);
                merged[key] = existing;
                order.Add(key);
            }
            else
            {
                // If any tenure for this member is still active, mark as active;
                // keep the earliest begin date and latest end date.
                var nextBegin = existing.Begin.Length == 0 || (begin.Length > 0 && string.CompareOrdinal(begin, existing.Begin) < 0)
                    ? begin
                    : existing.Begin;
                var nextEnd = !ended || !existing.Ended
                    ? string.Empty
                    : (end.Length > 0 && string.CompareOrdinal(end, existing.End) > 0 ? end : existing.End);
                existing = (existing.ArtistId, existing.Name, existing.Attributes, nextBegin, nextEnd, existing.Ended && ended);
                merged[key] = existing;
            }

            foreach (var attr in relation.Attributes)
            {
                var cleanedAttr = Clean(attr);
                if (cleanedAttr.Length > 0
                    && !existing.Attributes.Contains(cleanedAttr, StringComparer.OrdinalIgnoreCase))
                {
                    existing.Attributes.Add(cleanedAttr);
                }
            }
        }

        return order
            .Select(key =>
            {
                var item = merged[key];
                return new MusicBrainzArtistRelation(
                    item.ArtistId,
                    item.Name,
                    key.Type,
                    key.IsMemberOfTarget,
                    item.Attributes.ToArray(),
                    item.Begin,
                    item.End,
                    item.Ended);
            })
            .OrderBy(item => item.Ended)
            .ThenBy(item => item.BeginDate.Length == 0 ? 1 : 0)
            .ThenBy(item => item.BeginDate, StringComparer.Ordinal)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Take(20)
            .ToArray();
    }

    private static IReadOnlyList<MusicBrainzReleaseGroupSummary> MapReleaseGroups(
        IEnumerable<ReleaseGroupResult> groups)
    {
        return groups
            .Select(group => new MusicBrainzReleaseGroupSummary(
                Clean(group.Id),
                Clean(group.Title),
                Clean(group.FirstReleaseDate),
                Clean(group.PrimaryType),
                NormalizeStrings(group.SecondaryTypes)))
            .Where(group => group.ReleaseGroupId.Length > 0 && group.Title.Length > 0)
            .Where(group => !group.SecondaryTypes.Any(type =>
                type.Equals("Bootleg", StringComparison.OrdinalIgnoreCase)))
            .GroupBy(group => group.ReleaseGroupId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(group => GetReleaseGroupPriority(group))
            .ThenByDescending(group => group.FirstReleaseDate, StringComparer.Ordinal)
            .ThenBy(group => group.Title, StringComparer.OrdinalIgnoreCase)
            .Take(16)
            .ToArray();
    }

    private static int GetReleaseGroupPriority(MusicBrainzReleaseGroupSummary group)
    {
        var isStudio = group.SecondaryTypes.Count == 0;
        if (string.Equals(group.PrimaryType, "Album", StringComparison.OrdinalIgnoreCase))
        {
            return isStudio ? 0 : 2;
        }

        if (string.Equals(group.PrimaryType, "EP", StringComparison.OrdinalIgnoreCase))
        {
            return isStudio ? 1 : 3;
        }

        if (string.Equals(group.PrimaryType, "Single", StringComparison.OrdinalIgnoreCase))
        {
            return 4;
        }

        return 5;
    }

    private static IReadOnlyList<MusicBrainzReleaseReference> MapReleaseReferences(
        IEnumerable<ReleaseResult> releases)
    {
        return releases
            .Select(release => new MusicBrainzReleaseReference(
                Clean(release.Id),
                Clean(release.ReleaseGroup?.Id),
                Clean(release.Title),
                Clean(release.Date),
                Clean(release.ReleaseGroup?.PrimaryType),
                Clean(release.Status)))
            .Where(release => release.ReleaseId.Length > 0 && release.Title.Length > 0)
            .Where(release => !string.Equals(release.Status, "Bootleg", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(release.Status, "Pseudo-Release", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(release => string.Equals(release.Status, "Official", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(release => string.Equals(release.PrimaryType, "Album", StringComparison.OrdinalIgnoreCase))
            .ThenBy(release => release.Date.Length == 0 ? 1 : 0)
            .ThenBy(release => release.Date, StringComparer.Ordinal)
            .GroupBy(release => NormalizeMetadataText(release.Title), StringComparer.Ordinal)
            .Select(group => group.First())
            .Take(8)
            .ToArray();
    }

    private static IReadOnlyList<MusicBrainzExternalLink> MapExternalLinks(IEnumerable<RelationResult> relations)
    {
        var candidates = new List<(int Priority, MusicBrainzExternalLink Link)>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var relation in relations)
        {
            if (relation.Ended || !string.IsNullOrWhiteSpace(relation.End))
            {
                continue;
            }

            var rawUrl = Clean(relation.Url?.Resource);
            if (rawUrl.Length is 0 or > 512
                || !Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps
                || !uri.IsDefaultPort
                || !string.IsNullOrEmpty(uri.UserInfo)
                || rawUrl.Any(char.IsControl))
            {
                continue;
            }

            var classified = ClassifyExternalLink(relation.Type, uri);
            if (classified is null)
            {
                continue;
            }

            var (priority, label, category) = classified.Value;
            var absoluteUrl = uri.AbsoluteUri;
            if (!seenUrls.Add(absoluteUrl))
            {
                continue;
            }

            // Avoid flooding the links bar with multiple language Wikipedias or duplicate domains.
            if (string.Equals(label, "Wikipedia", StringComparison.Ordinal))
            {
                if (!uri.IdnHost.StartsWith("en.", StringComparison.OrdinalIgnoreCase)
                    && candidates.Any(item => item.Link.Label == "Wikipedia"))
                {
                    continue;
                }

                if (uri.IdnHost.StartsWith("en.", StringComparison.OrdinalIgnoreCase))
                {
                    candidates.RemoveAll(item => item.Link.Label == "Wikipedia");
                }
            }
            else if (!seenLabels.Add(label))
            {
                continue;
            }

            candidates.Add((priority, new MusicBrainzExternalLink(label, absoluteUrl, category)));
        }

        return candidates
            .OrderBy(item => item.Priority)
            .ThenBy(item => item.Link.Label, StringComparer.OrdinalIgnoreCase)
            .Select(item => item.Link)
            .Take(10)
            .ToArray();
    }

    private static (int Priority, string Label, string Category)? ClassifyExternalLink(
        string? relationType,
        Uri uri)
    {
        var type = Clean(relationType).ToLowerInvariant();
        var host = uri.IdnHost.ToLowerInvariant();
        if (type == "image" || host == "commons.wikimedia.org")
        {
            return null;
        }

        return type switch
        {
            "official homepage" => (1, "Official website", "Official"),
            "wikipedia" => TryNormalizeWikipediaUrl(uri.AbsoluteUri, out _, out _)
                ? (2, "Wikipedia", "Reference")
                : null,
            "wikidata" => ArtistArtworkService.ParseWikidataEntityId(uri.AbsoluteUri).Length > 0
                ? (3, "Wikidata", "Reference")
                : null,
            "discogs" => (4, "Discogs", "Reference"),
            "allmusic" => (5, "AllMusic", "Reference"),
            "last.fm" => (6, "Last.fm", "Reference"),
            "bandcamp" => (7, "Bandcamp", "Listen"),
            "soundcloud" => (10, "SoundCloud", "Listen"),
            "youtube" or "youtube music" => (11, host.Contains("music.youtube.com") ? "YouTube Music" : "YouTube", "Listen"),
            "imdb" => (12, "IMDb", "Reference"),
            "lyrics" when host is "genius.com" or "www.genius.com" => (8, "Genius", "Reference"),
            "streaming" or "free streaming" or "streaming music" or "purchase for download" or "download for free"
                => ClassifyHostLink(host),
            "social network" => ClassifySocialHostLink(host),
            _ => null
        };
    }

    private static (int Priority, string Label, string Category)? ClassifyHostLink(string host)
    {
        if (host is "open.spotify.com" or "play.spotify.com")
        {
            return (9, "Spotify", "Listen");
        }

        if (host is "music.apple.com" or "itunes.apple.com")
        {
            return (9, "Apple Music", "Listen");
        }

        if (host.EndsWith(".bandcamp.com", StringComparison.Ordinal) || host == "bandcamp.com")
        {
            return (7, "Bandcamp", "Listen");
        }

        if (host is "music.youtube.com")
        {
            return (11, "YouTube Music", "Listen");
        }

        if (host is "tidal.com" or "listen.tidal.com")
        {
            return (12, "TIDAL", "Listen");
        }

        if (host is "www.qobuz.com" or "open.qobuz.com")
        {
            return (12, "Qobuz", "Listen");
        }

        return null;
    }

    private static (int Priority, string Label, string Category)? ClassifySocialHostLink(string host)
    {
        if (host is "www.instagram.com" or "instagram.com")
        {
            return (20, "Instagram", "Social");
        }

        if (host is "x.com" or "twitter.com" or "www.twitter.com")
        {
            return (21, "X", "Social");
        }

        if (host is "bsky.app")
        {
            return (22, "Bluesky", "Social");
        }

        if (host is "www.tiktok.com" or "tiktok.com")
        {
            return (23, "TikTok", "Social");
        }

        return null;
    }

    private static string? ReadIsrc(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        return value.ValueKind == JsonValueKind.Object
            && value.TryGetProperty("id", out var id)
            && id.ValueKind == JsonValueKind.String
                ? id.GetString()
                : null;
    }

    private static TimeSpan ToDuration(double? milliseconds)
    {
        return milliseconds is > 0 && milliseconds <= TimeSpan.MaxValue.TotalMilliseconds
            ? TimeSpan.FromMilliseconds(milliseconds.Value)
            : TimeSpan.Zero;
    }

    private static string Clean(string? value)
    {
        return value?.Trim() ?? string.Empty;
    }

    private const int MaxRecordingSearchQueries = 4;
    private const double TitlelessDurationWindowMs = 15_000;

    internal static IReadOnlyList<string> BuildRecordingQueryStrings(MusicBrainzTrackQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return BuildRecordingQueries(NormalizeTrackQuery(query))
            .Select(item => item.LuceneQuery)
            .ToArray();
    }

    private static IReadOnlyList<RecordingSearchQuery> BuildRecordingQueries(NormalizedTrackQuery query)
    {
        if (!query.HasSufficientCriteria)
        {
            return [];
        }

        var queries = new List<RecordingSearchQuery>();

        static void AddDistinct(List<RecordingSearchQuery> target, string luceneQuery, bool isIsrcQuery = false)
        {
            if (luceneQuery.Length > 0
                && target.Count < MaxRecordingSearchQueries
                && !target.Any(existing => string.Equals(existing.LuceneQuery, luceneQuery, StringComparison.Ordinal)))
            {
                target.Add(new RecordingSearchQuery(luceneQuery, isIsrcQuery));
            }
        }

        if (query.HasIsrc)
        {
            AddDistinct(queries, $"isrc:{QuoteQueryValue(query.Isrc)}", isIsrcQuery: true);
            if (!query.HasSufficientMetadataCriteria)
            {
                return queries;
            }
        }

        if (query.HasTitle)
        {
            if (!query.HasExtraBurnFields)
            {
                // Preserve the proven 3-tier ladder when only title/artist/album are supplied:
                // 1) exact title + artist + album, 2) core title + artist, 3) core title.
                AddDistinct(queries, BuildLuceneQuery(
                    title: query.Title,
                    artist: query.PrimaryArtist,
                    album: query.Album));
                AddDistinct(queries, BuildLuceneQuery(
                    title: query.CoreTitle,
                    artist: query.PrimaryArtist));
                AddDistinct(queries, BuildLuceneQuery(
                    title: query.CoreTitle));
                return queries;
            }

            // Tier 1 (maximum precision): combine every supplied MusicBrainz-indexed field
            // so richer input narrows directly to the target recording and release edition.
            AddDistinct(queries, BuildLuceneQuery(
                title: query.Title,
                artist: query.PrimaryArtist,
                album: query.Album,
                year: query.Year,
                trackNumber: query.TrackNumberInt,
                trackTotal: query.TrackTotalInt,
                genre: query.Genre));

            // Tier 2 (edition & tag tolerant): drop brittle folksonomy tags, total counts,
            // featuring qualifiers, and edition suffixes while retaining core release/track clues.
            AddDistinct(queries, BuildLuceneQuery(
                title: query.CoreTitle,
                artist: query.PrimaryArtist,
                album: query.BaseAlbum,
                year: query.HasAlbum ? null : query.Year,
                trackNumber: query.TrackNumberInt));

            // Tier 3 (core identity): title + artist (or title + base album when artistless),
            // letting local multi-field scoring choose the exact recording and release.
            if (query.HasArtist)
            {
                AddDistinct(queries, BuildLuceneQuery(
                    title: query.CoreTitle,
                    artist: query.PrimaryArtist));
            }
            else if (query.HasAlbum)
            {
                AddDistinct(queries, BuildLuceneQuery(
                    title: query.CoreTitle,
                    album: query.BaseAlbum));
            }

            // Tier 4 (last resort): core title only, still guarded by confidence checks.
            AddDistinct(queries, BuildLuceneQuery(title: query.CoreTitle));
            return queries;
        }

        // Titleless precision lookup (e.g. Artist + Album + Track # or Artist + Album + Duration).
        var durationRange = query.HasDuration ? query.Duration : (TimeSpan?)null;

        // Tier 1: all supplied fields plus a bounded duration window when available.
        AddDistinct(queries, BuildLuceneQuery(
            artist: query.PrimaryArtist,
            album: query.Album,
            year: query.Year,
            trackNumber: query.TrackNumberInt,
            trackTotal: query.TrackTotalInt,
            genre: query.Genre,
            duration: durationRange));

        // Tier 2: relax tag, track total, year (when album is present), and edition suffixes.
        AddDistinct(queries, BuildLuceneQuery(
            artist: query.PrimaryArtist,
            album: query.BaseAlbum,
            year: query.HasAlbum ? null : query.Year,
            trackNumber: query.TrackNumberInt,
            duration: query.HasTrackNumber ? null : durationRange));

        // Tier 3: broaden to the strongest remaining track/release anchor so local scoring
        // can still disambiguate using duration, year, track number, and track total.
        if (query.HasArtist && query.HasAlbum)
        {
            AddDistinct(queries, BuildLuceneQuery(
                artist: query.PrimaryArtist,
                album: query.BaseAlbum));
        }
        else if (query.HasAlbum && query.HasTrackNumber)
        {
            AddDistinct(queries, BuildLuceneQuery(
                album: query.BaseAlbum,
                trackNumber: query.TrackNumberInt));
        }
        else if (query.HasArtist && query.HasTrackNumber)
        {
            AddDistinct(queries, BuildLuceneQuery(
                artist: query.PrimaryArtist,
                trackNumber: query.TrackNumberInt));
        }

        return queries;
    }

    private static string BuildLuceneQuery(
        string? title = null,
        string? artist = null,
        string? album = null,
        int? year = null,
        int? trackNumber = null,
        int? trackTotal = null,
        string? genre = null,
        TimeSpan? duration = null)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(title))
        {
            parts.Add($"recording:{QuoteQueryValue(title)}");
        }

        if (!string.IsNullOrWhiteSpace(artist))
        {
            var quotedArtist = QuoteQueryValue(artist);
            parts.Add($"(creditname:{quotedArtist} OR artistname:{quotedArtist})");
        }

        if (!string.IsNullOrWhiteSpace(album))
        {
            parts.Add($"release:{QuoteQueryValue(album)}");
        }

        if (year is >= 1 and <= 9999)
        {
            parts.Add($"date:{year.Value.ToString("0000", CultureInfo.InvariantCulture)}*");
        }

        if (trackNumber is > 0)
        {
            parts.Add($"tnum:{trackNumber.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (trackTotal is > 0)
        {
            parts.Add($"tracks:{trackTotal.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (!string.IsNullOrWhiteSpace(genre))
        {
            parts.Add($"tag:{QuoteQueryValue(genre)}");
        }

        if (duration is { } dur && dur > TimeSpan.Zero)
        {
            var minMs = Math.Max(1L, (long)Math.Round(dur.TotalMilliseconds - TitlelessDurationWindowMs));
            var maxMs = Math.Max(minMs, (long)Math.Round(dur.TotalMilliseconds + TitlelessDurationWindowMs));
            parts.Add($"dur:[{minMs.ToString(CultureInfo.InvariantCulture)} TO {maxMs.ToString(CultureInfo.InvariantCulture)}]");
        }

        return parts.Count > 0 ? string.Join(" AND ", parts) : string.Empty;
    }

    private static string QuoteQueryValue(string value)
    {
        return '"' + value.Trim().Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + '"';
    }

    private static double ScoreRecording(RecordingResult recording, NormalizedTrackQuery query)
    {
        double score = recording.Score;

        if (query.HasIsrc && RecordingMatchesIsrc(recording, query))
        {
            score += 60;
        }

        if (query.HasTitle && TitleMatches(recording.Title, query.Title))
        {
            score += 30;
        }

        if (query.HasArtist && ArtistMatches(recording.ArtistCredit, query.Artist))
        {
            score += 20;
        }

        ReleaseResult? bestRelease = null;
        if (recording.Releases.Count > 0)
        {
            bestRelease = recording.Releases
                .OrderByDescending(release => ScoreRelease(release, recording, query))
                .FirstOrDefault();
        }

        if (query.HasAlbum)
        {
            if (recording.Releases.Any(release => MetadataTextEquals(release.Title, query.Album)))
            {
                score += 18;
            }
            else if (recording.Releases.Any(release => AlbumTitleMatches(release.Title, query.Album)))
            {
                score += 12;
            }
        }

        if (query.HasYear)
        {
            var yearDelta = GetBestRecordingYearDelta(recording, bestRelease, query.Year!.Value);
            if (yearDelta == 0)
            {
                score += 14;
            }
            else if (yearDelta == 1)
            {
                score += 5;
            }
            else if (yearDelta is >= 3)
            {
                score -= 8;
            }
        }

        if (query.HasTrackNumber || query.HasTrackTotal)
        {
            var bestTrackBonus = double.MinValue;
            foreach (var release in recording.Releases)
            {
                var releaseBonus = ScoreReleaseTrackPosition(release, recording.Id, query);
                if (query.HasAlbum && AlbumTitleMatches(release.Title, query.Album) && releaseBonus > 0)
                {
                    releaseBonus += 8;
                }

                if (releaseBonus > bestTrackBonus)
                {
                    bestTrackBonus = releaseBonus;
                }
            }

            if (bestTrackBonus > double.MinValue)
            {
                score += Math.Clamp(bestTrackBonus * 0.5, -10, 28);
            }
        }

        if (query.HasGenre)
        {
            var genreScore = ScoreGenreMatch(recording, bestRelease, query);
            score += genreScore;
        }

        if (query.HasDuration)
        {
            if (recording.Length is > 0)
            {
                var difference = Math.Abs(recording.Length.Value - query.Duration.TotalMilliseconds) / 1000.0;
                score -= Math.Min(25, difference / 2.0);
                if (difference <= 3.0)
                {
                    score += 8;
                }
                else if (difference <= 6.0)
                {
                    score += 4;
                }
            }
            else
            {
                // A durationless result must not outrank a known studio recording
                // merely because MusicBrainz assigned the former a higher text score.
                score -= 25;
            }
        }

        return score;
    }

    private static bool IsConfidentRecording(
        RecordingResult recording,
        NormalizedTrackQuery query,
        bool fromIsrcQuery)
    {
        var isrcExplicitMatch = query.HasIsrc && RecordingMatchesIsrc(recording, query);
        if (recording.Score < 70 && !isrcExplicitMatch)
        {
            return false;
        }

        var titleMatches = query.HasTitle && TitleMatches(recording.Title, query.Title);
        var artistMatches = query.HasArtist && ArtistMatches(recording.ArtistCredit, query.Artist);
        var albumMatches = query.HasAlbum
            && recording.Releases.Any(release => AlbumTitleMatches(release.Title, query.Album));
        var durationMatches = query.HasDuration
            && recording.Length is > 0
            && Math.Abs(recording.Length.Value - query.Duration.TotalMilliseconds) <= 5000;
        var durationClose = query.HasDuration
            && recording.Length is > 0
            && Math.Abs(recording.Length.Value - query.Duration.TotalMilliseconds) <= 10000;
        var yearMatches = query.HasYear && RecordingMatchesYear(recording, query.Year!.Value, maxDelta: 1);
        var trackNumberMatches = query.HasTrackNumber && RecordingMatchesTrackNumber(recording, query);
        var trackTotalMatches = query.HasTrackTotal && RecordingMatchesTrackTotal(recording, query);
        var genreMatches = query.HasGenre && ScoreGenreMatch(recording, null, query) > 0;
        var albumAndTrackMatch = query.HasAlbum
            && query.HasTrackNumber
            && recording.Releases.Any(release =>
                AlbumTitleMatches(release.Title, query.Album)
                && ReleaseMatchesTrackNumber(release, recording.Id, query));

        if (fromIsrcQuery || isrcExplicitMatch)
        {
            // If the user explicitly edited both Title and Artist away from the file's
            // embedded ISRC, do not force the old ISRC recording; fall through to metadata.
            if (query.HasTitle && query.HasArtist && !titleMatches && !artistMatches)
            {
                return false;
            }

            return true;
        }

        if (query.HasTitle)
        {
            if (titleMatches)
            {
                if (query.HasArtist || query.HasAlbum)
                {
                    return artistMatches || albumMatches;
                }

                if (query.HasDuration)
                {
                    return durationMatches
                        || (durationClose && (yearMatches || trackNumberMatches || genreMatches));
                }

                if (query.HasYear || query.HasTrackNumber || query.HasTrackTotal || query.HasGenre)
                {
                    return yearMatches || trackNumberMatches || trackTotalMatches || genreMatches;
                }

                return true;
            }

            if (query.HasDuration && recording.Length is > 0)
            {
                return durationMatches
                    && (artistMatches
                        || albumMatches
                        || (trackNumberMatches && (yearMatches || trackTotalMatches)));
            }

            return (artistMatches && albumMatches)
                || ((artistMatches || albumMatches) && trackNumberMatches && (yearMatches || trackTotalMatches));
        }

        // Titleless burn lookup: require strong independent track-identifying clues
        // so unrelated tracks on the same artist/album cannot slip through.
        if (albumAndTrackMatch)
        {
            if (query.HasArtist && !artistMatches)
            {
                return false;
            }

            if (query.HasDuration && recording.Length is > 0)
            {
                var deltaMs = Math.Abs(recording.Length.Value - query.Duration.TotalMilliseconds);
                var maxAllowedMs = (yearMatches || trackTotalMatches) ? 30_000 : 12_000;
                return deltaMs <= maxAllowedMs;
            }

            return true;
        }

        if (artistMatches && albumMatches && durationMatches)
        {
            return !query.HasTrackNumber || trackNumberMatches;
        }

        if (artistMatches && trackNumberMatches && durationMatches && (yearMatches || trackTotalMatches))
        {
            return true;
        }

        if (albumMatches && durationMatches && (yearMatches || trackTotalMatches))
        {
            if (query.HasArtist && !artistMatches)
            {
                return false;
            }

            return !query.HasTrackNumber || trackNumberMatches;
        }

        return false;
    }

    private static double ScoreRelease(ReleaseResult release, string requestedAlbum)
    {
        return ScoreRelease(
            release,
            recording: null,
            NormalizeTrackQuery(new MusicBrainzTrackQuery(Album: requestedAlbum)));
    }

    private static double ScoreRelease(
        ReleaseResult release,
        RecordingResult? recording,
        NormalizedTrackQuery query)
    {
        double score = 0;
        if (query.HasAlbum)
        {
            if (MetadataTextEquals(release.Title, query.Album))
            {
                score += 100;
            }
            else if (AlbumTitleMatches(release.Title, query.Album))
            {
                score += 68;
            }
        }

        if (query.HasArtist)
        {
            var releaseCredits = release.ArtistCredit.Count > 0
                ? release.ArtistCredit
                : recording?.ArtistCredit ?? [];
            if (releaseCredits.Count > 0)
            {
                score += ArtistMatches(releaseCredits, query.Artist) ? 20 : -15;
            }
        }

        if (query.HasYear)
        {
            var releaseYear = TryExtractYearNumber(release.Date);
            if (releaseYear is { } actualYear)
            {
                var delta = Math.Abs(actualYear - query.Year!.Value);
                if (delta == 0)
                {
                    score += 40;
                }
                else if (delta == 1)
                {
                    score += 10;
                }
                else
                {
                    score -= 15;
                }
            }
            else if (TryExtractYearNumber(release.ReleaseGroup?.FirstReleaseDate) is { } groupYear
                     && groupYear == query.Year!.Value)
            {
                score += 24;
            }
        }

        if (query.HasTrackNumber || query.HasTrackTotal)
        {
            score += ScoreReleaseTrackPosition(release, recording?.Id, query);
        }

        if (query.HasGenre && ReleaseMatchesGenre(release, query) > 0)
        {
            score += 10;
        }

        if (string.Equals(release.Status, "Official", StringComparison.OrdinalIgnoreCase))
        {
            score += 14;
        }
        else if (string.Equals(release.Status, "Bootleg", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(release.Status, "Pseudo-Release", StringComparison.OrdinalIgnoreCase))
        {
            score -= 20;
        }

        if (release.Media.Any(medium => string.Equals(medium.Format, "CD", StringComparison.OrdinalIgnoreCase)))
        {
            score += 5;
        }

        if (string.Equals(release.ReleaseGroup?.PrimaryType, "Album", StringComparison.OrdinalIgnoreCase))
        {
            score += 3;
        }

        return score;
    }

    private static double ScoreReleaseTrackPosition(
        ReleaseResult release,
        string? recordingId,
        NormalizedTrackQuery query)
    {
        if (release.Media.Count == 0)
        {
            return 0;
        }

        var best = double.MinValue;
        foreach (var medium in release.Media)
        {
            double mediumScore = 0;
            var numberMatched = false;
            var totalMatched = false;

            if (query.HasTrackNumber)
            {
                var tracks = GetMediumTracks(medium);
                var relevantTracks = !string.IsNullOrWhiteSpace(recordingId)
                    && tracks.Any(track => TextEquals(track.Recording?.Id, recordingId))
                        ? tracks.Where(track => TextEquals(track.Recording?.Id, recordingId)).ToArray()
                        : tracks;
                if (relevantTracks.Count > 0)
                {
                    if (relevantTracks.Any(track => TrackMatchesNumber(track, query)))
                    {
                        mediumScore += 35;
                        numberMatched = true;
                    }
                    else if (relevantTracks.Any(track => !string.IsNullOrWhiteSpace(track.Number) || track.Position is > 0))
                    {
                        mediumScore -= 12;
                    }
                }
            }

            if (query.HasTrackTotal && medium.TrackCount is > 0)
            {
                if (MediumMatchesTrackTotal(medium, query))
                {
                    mediumScore += 25;
                    totalMatched = true;
                }
                else
                {
                    mediumScore -= 10;
                }
            }

            if (numberMatched && totalMatched)
            {
                mediumScore += 15;
            }

            if (mediumScore > best)
            {
                best = mediumScore;
            }
        }

        return best == double.MinValue ? 0 : best;
    }

    private static bool RecordingMatchesIsrc(RecordingResult recording, NormalizedTrackQuery query)
    {
        if (!query.HasIsrc || recording.Isrcs.Count == 0)
        {
            return false;
        }

        return recording.Isrcs
            .Select(ReadIsrc)
            .Any(isrc => string.Equals(NormalizeIsrc(isrc), query.NormalizedIsrc, StringComparison.Ordinal));
    }

    private static bool RecordingMatchesYear(RecordingResult recording, int requestedYear, int maxDelta)
    {
        var delta = GetBestRecordingYearDelta(recording, null, requestedYear);
        return delta is { } value && value <= maxDelta;
    }

    private static int? GetBestRecordingYearDelta(
        RecordingResult recording,
        ReleaseResult? preferredRelease,
        int requestedYear)
    {
        int? best = null;

        void Consider(string? dateValue)
        {
            if (TryExtractYearNumber(dateValue) is not { } candidateYear)
            {
                return;
            }

            var delta = Math.Abs(candidateYear - requestedYear);
            if (best is null || delta < best.Value)
            {
                best = delta;
            }
        }

        if (preferredRelease is not null)
        {
            Consider(preferredRelease.Date);
            Consider(preferredRelease.ReleaseGroup?.FirstReleaseDate);
        }

        Consider(recording.FirstReleaseDate);
        foreach (var release in recording.Releases)
        {
            Consider(release.Date);
            Consider(release.ReleaseGroup?.FirstReleaseDate);
        }

        return best;
    }

    private static bool RecordingMatchesTrackNumber(RecordingResult recording, NormalizedTrackQuery query)
    {
        return recording.Releases.Any(release => ReleaseMatchesTrackNumber(release, recording.Id, query));
    }

    private static bool ReleaseMatchesTrackNumber(
        ReleaseResult release,
        string? recordingId,
        NormalizedTrackQuery query)
    {
        foreach (var medium in release.Media)
        {
            var tracks = GetMediumTracks(medium);
            var relevantTracks = !string.IsNullOrWhiteSpace(recordingId)
                && tracks.Any(track => TextEquals(track.Recording?.Id, recordingId))
                    ? tracks.Where(track => TextEquals(track.Recording?.Id, recordingId))
                    : tracks;
            if (relevantTracks.Any(track => TrackMatchesNumber(track, query)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TrackMatchesNumber(TrackResult track, NormalizedTrackQuery query)
    {
        if (!query.HasTrackNumber)
        {
            return false;
        }

        if (query.TrackNumberInt is { } requestedNumber)
        {
            if (track.Position == requestedNumber)
            {
                return true;
            }

            if (TryParsePositiveInt(track.Number) == requestedNumber)
            {
                return true;
            }
        }

        return TextEquals(track.Number, query.TrackNumber);
    }

    private static bool RecordingMatchesTrackTotal(RecordingResult recording, NormalizedTrackQuery query)
    {
        return query.HasTrackTotal
            && recording.Releases.Any(release =>
                release.Media.Any(medium => MediumMatchesTrackTotal(medium, query)));
    }

    private static bool MediumMatchesTrackTotal(MediumResult medium, NormalizedTrackQuery query)
    {
        return query.TrackTotalInt is { } requestedTotal
            && medium.TrackCount is > 0
            && medium.TrackCount.Value == requestedTotal;
    }

    private static double ScoreGenreMatch(
        RecordingResult recording,
        ReleaseResult? preferredRelease,
        NormalizedTrackQuery query)
    {
        if (!query.HasGenre)
        {
            return 0;
        }

        var candidateTags = MapGenres(recording.Genres, recording.Tags);
        var best = ScoreTagListAgainstGenres(candidateTags, query.NormalizedGenres);
        if (best >= 12)
        {
            return best;
        }

        if (preferredRelease is not null)
        {
            best = Math.Max(best, ReleaseMatchesGenre(preferredRelease, query));
        }

        if (best < 12)
        {
            foreach (var release in recording.Releases)
            {
                best = Math.Max(best, ReleaseMatchesGenre(release, query));
                if (best >= 12)
                {
                    break;
                }
            }
        }

        return best;
    }

    private static double ReleaseMatchesGenre(ReleaseResult release, NormalizedTrackQuery query)
    {
        if (!query.HasGenre)
        {
            return 0;
        }

        var releaseTags = MapGenres(
            release.ReleaseGroup?.Genres ?? [],
            release.ReleaseGroup?.Tags ?? [],
            release.Genres,
            release.Tags);
        return ScoreTagListAgainstGenres(releaseTags, query.NormalizedGenres);
    }

    private static double ScoreTagListAgainstGenres(
        IReadOnlyList<string> candidateTags,
        IReadOnlyList<string> requestedGenres)
    {
        if (candidateTags.Count == 0 || requestedGenres.Count == 0)
        {
            return 0;
        }

        double best = 0;
        foreach (var tag in candidateTags)
        {
            var normalizedTag = NormalizeMetadataText(tag);
            if (normalizedTag.Length == 0)
            {
                continue;
            }

            foreach (var requested in requestedGenres)
            {
                if (string.Equals(normalizedTag, requested, StringComparison.Ordinal))
                {
                    return 12;
                }

                if (requested.Length >= 3
                    && normalizedTag.Length >= 3
                    && (normalizedTag.Contains(requested, StringComparison.Ordinal)
                        || requested.Contains(normalizedTag, StringComparison.Ordinal)))
                {
                    best = Math.Max(best, 6);
                }
            }
        }

        return best;
    }

    private static NormalizedTrackQuery NormalizeTrackQuery(MusicBrainzTrackQuery query)
    {
        var title = Clean(query.Title);
        var artist = Clean(query.Artist);
        var album = Clean(query.Album);
        var genre = Clean(query.Genre);
        var trackNumber = Clean(query.TrackNumber);
        var isrc = Clean(query.Isrc);
        var year = TryExtractYearNumber(query.Year);
        var trackNumberInt = TryParsePositiveInt(trackNumber);
        var trackTotalInt = TryParsePositiveInt(query.TrackTotal);
        var duration = query.Duration > TimeSpan.Zero ? query.Duration : TimeSpan.Zero;
        var normalizedGenres = genre.Length == 0
            ? []
            : genre
                .Split([',', ';', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Prepend(genre)
                .Select(NormalizeMetadataText)
                .Where(value => value.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

        return new NormalizedTrackQuery(
            Title: title,
            CoreTitle: StripFeaturingQualifier(title),
            Artist: artist,
            PrimaryArtist: StripFeaturingQualifier(artist),
            Album: album,
            BaseAlbum: StripAlbumEditionQualifier(album),
            Genre: genre,
            NormalizedGenres: normalizedGenres,
            Year: year,
            TrackNumber: trackNumber,
            TrackNumberInt: trackNumberInt,
            TrackTotalInt: trackTotalInt,
            Isrc: isrc,
            NormalizedIsrc: NormalizeIsrc(isrc),
            Duration: duration);
    }

    private static string NormalizeIsrc(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(char.ToUpperInvariant(ch));
            }
        }

        return builder.ToString();
    }

    private static int? TryExtractYearNumber(string? date)
    {
        var extracted = ExtractYear(date);
        return extracted.Length == 4
            && int.TryParse(extracted, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
                ? year
                : null;
    }

    private static int? TryParsePositiveInt(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            && parsed > 0
                ? parsed
                : null;
    }

    private static string JoinArtistCredit(IEnumerable<ArtistCredit> credits)
    {
        return string.Concat(credits.Select(credit =>
            (credit.Name ?? credit.Artist?.Name ?? string.Empty) + (credit.JoinPhrase ?? string.Empty))).Trim();
    }

    private static bool TextEquals(string? left, string? right)
    {
        return string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    internal static bool TitleMatches(string? candidate, string? requested)
    {
        return MetadataTextEquals(candidate, requested)
            || MetadataTextEquals(
                StripFeaturingQualifier(candidate ?? string.Empty),
                StripFeaturingQualifier(requested ?? string.Empty));
    }

    private static bool ArtistMatches(
        IReadOnlyList<ArtistCredit> candidateCredits,
        string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            return false;
        }

        if (MetadataTextEquals(JoinArtistCredit(candidateCredits), requested))
        {
            return true;
        }

        var requestedPrimary = StripFeaturingQualifier(requested);
        // Media apps list collaborators as "A, B" or "A & B" where MusicBrainz
        // writes "A feat. B"; any one listed artist matching a credit counts.
        var requestedNames = requestedPrimary
            .Split(ArtistListSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Prepend(requestedPrimary)
            .Prepend(requested)
            .ToArray();
        return candidateCredits.Any(credit =>
        {
            var creditedName = credit.Name ?? credit.Artist?.Name;
            return requestedNames.Any(name => MetadataTextEquals(creditedName, name));
        });
    }

    private static readonly string[] ArtistListSeparators = [", ", " & ", "; ", " / ", " x "];

    internal static bool MetadataTextEquals(string? left, string? right)
    {
        var normalizedLeft = NormalizeMetadataText(left);
        return normalizedLeft.Length > 0
            && string.Equals(normalizedLeft, NormalizeMetadataText(right), StringComparison.Ordinal);
    }

    internal static string NormalizeMetadataText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var normalized = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(character))
            {
                normalized.Append(char.ToUpperInvariant(character));
            }
        }

        return normalized.ToString();
    }

    internal static string StripFeaturingQualifier(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string[] markers =
        [
            " (feat.", " (feat ", " [feat.", " [feat ",
            " (ft.", " (ft ", " [ft.", " [ft ",
            " (featuring ", " [featuring ",
            " feat.", " feat ", " ft.", " ft ", " featuring "
        ];
        var end = value.Length;
        foreach (var marker in markers)
        {
            var index = value.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index > 0 && index < end)
            {
                end = index;
            }
        }

        return value[..end].Trim().TrimEnd('-', '\u2013', '\u2014', ':').TrimEnd();
    }

    private static string ExtractYear(string? date)
    {
        var value = date?.Trim();
        if (value is null
            || value.Length < 4
            || (value.Length > 4 && value[4] != '-')
            || !int.TryParse(
                value.AsSpan(0, 4),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var year)
            || year is < 1 or > 9999)
        {
            return string.Empty;
        }

        return year.ToString("0000", CultureInfo.InvariantCulture);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private sealed record MatchedRecording(
        RecordingResult Recording,
        ReleaseResult? Release);

    private readonly record struct RecordingSearchQuery(
        string LuceneQuery,
        bool IsIsrcQuery);

    private sealed record NormalizedTrackQuery(
        string Title,
        string CoreTitle,
        string Artist,
        string PrimaryArtist,
        string Album,
        string BaseAlbum,
        string Genre,
        IReadOnlyList<string> NormalizedGenres,
        int? Year,
        string TrackNumber,
        int? TrackNumberInt,
        int? TrackTotalInt,
        string Isrc,
        string NormalizedIsrc,
        TimeSpan Duration)
    {
        public bool HasTitle => Title.Length > 0;
        public bool HasArtist => Artist.Length > 0;
        public bool HasAlbum => Album.Length > 0;
        public bool HasGenre => Genre.Length > 0;
        public bool HasYear => Year.HasValue;
        public bool HasTrackNumber => TrackNumber.Length > 0;
        public bool HasTrackTotal => TrackTotalInt.HasValue;
        public bool HasIsrc => NormalizedIsrc.Length > 0;
        public bool HasDuration => Duration > TimeSpan.Zero;
        public bool HasExtraBurnFields => HasGenre || HasYear || HasTrackNumber || HasTrackTotal;

        public bool HasSufficientMetadataCriteria =>
            HasTitle
            || (HasAlbum && HasTrackNumber)
            || (HasArtist && HasAlbum && HasDuration)
            || (HasArtist && HasTrackNumber && (HasDuration || HasYear || HasTrackTotal))
            || (HasAlbum && HasDuration && (HasYear || HasTrackTotal));

        public bool HasSufficientCriteria => HasIsrc || HasSufficientMetadataCriteria;
    }

    private sealed class ArtworkProtocolException(string message) : HttpRequestException(message);

    private sealed class RecordingSearchResponse
    {
        [JsonPropertyName("recordings")]
        public List<RecordingResult> Recordings { get; init; } = [];
    }

    private sealed class RecordingResult
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("score")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int Score { get; init; }

        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("length")]
        public double? Length { get; init; }

        [JsonPropertyName("first-release-date")]
        public string? FirstReleaseDate { get; init; }

        [JsonPropertyName("disambiguation")]
        public string? Disambiguation { get; init; }

        [JsonPropertyName("annotation")]
        public string? Annotation { get; init; }

        [JsonPropertyName("rating")]
        public RatingResult? Rating { get; init; }

        [JsonPropertyName("isrcs")]
        public List<JsonElement> Isrcs { get; init; } = [];

        [JsonPropertyName("artist-credit")]
        public List<ArtistCredit> ArtistCredit { get; init; } = [];

        [JsonPropertyName("releases")]
        public List<ReleaseResult> Releases { get; init; } = [];

        [JsonPropertyName("tags")]
        public List<TagResult> Tags { get; init; } = [];

        [JsonPropertyName("genres")]
        public List<TagResult> Genres { get; init; } = [];

        [JsonPropertyName("relations")]
        public List<RelationResult> Relations { get; init; } = [];
    }

    private sealed class ArtistCredit
    {
        [JsonPropertyName("name")]
        public string? Name { get; init; }

        [JsonPropertyName("joinphrase")]
        public string? JoinPhrase { get; init; }

        [JsonPropertyName("artist")]
        public ArtistResult? Artist { get; init; }
    }

    private sealed class ArtistResult
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("name")]
        public string? Name { get; init; }

        [JsonPropertyName("sort-name")]
        public string? SortName { get; init; }

        [JsonPropertyName("type")]
        public string? Type { get; init; }

        [JsonPropertyName("gender")]
        public string? Gender { get; init; }

        [JsonPropertyName("country")]
        public string? Country { get; init; }

        [JsonPropertyName("area")]
        public AreaResult? Area { get; init; }

        [JsonPropertyName("begin-area")]
        public AreaResult? BeginArea { get; init; }

        [JsonPropertyName("end-area")]
        public AreaResult? EndArea { get; init; }

        [JsonPropertyName("life-span")]
        public LifeSpanResult? LifeSpan { get; init; }

        [JsonPropertyName("disambiguation")]
        public string? Disambiguation { get; init; }

        [JsonPropertyName("annotation")]
        public string? Annotation { get; init; }

        [JsonPropertyName("aliases")]
        public List<AliasResult> Aliases { get; init; } = [];

        [JsonPropertyName("tags")]
        public List<TagResult> Tags { get; init; } = [];

        [JsonPropertyName("genres")]
        public List<TagResult> Genres { get; init; } = [];

        [JsonPropertyName("rating")]
        public RatingResult? Rating { get; init; }

        [JsonPropertyName("release-groups")]
        public List<ReleaseGroupResult> ReleaseGroups { get; init; } = [];

        [JsonPropertyName("relations")]
        public List<RelationResult> Relations { get; init; } = [];
    }

    private sealed class RelationResult
    {
        [JsonPropertyName("type")]
        public string? Type { get; init; }

        [JsonPropertyName("direction")]
        public string? Direction { get; init; }

        [JsonPropertyName("ended")]
        public bool Ended { get; init; }

        [JsonPropertyName("begin")]
        public string? Begin { get; init; }

        [JsonPropertyName("end")]
        public string? End { get; init; }

        [JsonPropertyName("attributes")]
        public List<string> Attributes { get; init; } = [];

        [JsonPropertyName("url")]
        public UrlResult? Url { get; init; }

        [JsonPropertyName("artist")]
        public ArtistResult? Artist { get; init; }

        [JsonPropertyName("work")]
        public WorkResult? Work { get; init; }
    }

    private sealed class WorkResult
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("type")]
        public string? Type { get; init; }

        [JsonPropertyName("languages")]
        public List<string> Languages { get; init; } = [];

        [JsonPropertyName("iswcs")]
        public List<string> Iswcs { get; init; } = [];

        [JsonPropertyName("relations")]
        public List<RelationResult> Relations { get; init; } = [];
    }

    private sealed class RatingResult
    {
        [JsonPropertyName("value")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public double? Value { get; init; }

        [JsonPropertyName("votes-count")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int VotesCount { get; init; }
    }

    private sealed class UrlResult
    {
        [JsonPropertyName("resource")]
        public string? Resource { get; init; }
    }

    private sealed class AreaResult
    {
        [JsonPropertyName("name")]
        public string? Name { get; init; }
    }

    private sealed class LifeSpanResult
    {
        [JsonPropertyName("begin")]
        public string? Begin { get; init; }

        [JsonPropertyName("end")]
        public string? End { get; init; }

        [JsonPropertyName("ended")]
        public bool? Ended { get; init; }
    }

    private sealed class AliasResult
    {
        [JsonPropertyName("name")]
        public string? Name { get; init; }
    }

    private sealed class TagResult
    {
        [JsonPropertyName("count")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int Count { get; init; }

        [JsonPropertyName("name")]
        public string? Name { get; init; }
    }

    private sealed class ReleaseResult
    {
        [JsonPropertyName("id")]
        public string Id { get; init; } = string.Empty;

        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("status")]
        public string? Status { get; init; }

        [JsonPropertyName("date")]
        public string? Date { get; init; }

        [JsonPropertyName("country")]
        public string? Country { get; init; }

        [JsonPropertyName("barcode")]
        public string? Barcode { get; init; }

        [JsonPropertyName("packaging")]
        public string? Packaging { get; init; }

        [JsonPropertyName("disambiguation")]
        public string? Disambiguation { get; init; }

        [JsonPropertyName("annotation")]
        public string? Annotation { get; init; }

        [JsonPropertyName("artist-credit")]
        public List<ArtistCredit> ArtistCredit { get; init; } = [];

        [JsonPropertyName("label-info")]
        public List<LabelInfoResult> LabelInfo { get; init; } = [];

        [JsonPropertyName("tags")]
        public List<TagResult> Tags { get; init; } = [];

        [JsonPropertyName("genres")]
        public List<TagResult> Genres { get; init; } = [];

        [JsonPropertyName("release-group")]
        public ReleaseGroupResult? ReleaseGroup { get; init; }

        [JsonPropertyName("media")]
        public List<MediumResult> Media { get; init; } = [];

        [JsonPropertyName("relations")]
        public List<RelationResult> Relations { get; init; } = [];
    }

    private sealed class ReleaseGroupResult
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("primary-type")]
        public string? PrimaryType { get; init; }

        [JsonPropertyName("secondary-types")]
        public List<string> SecondaryTypes { get; init; } = [];

        [JsonPropertyName("first-release-date")]
        public string? FirstReleaseDate { get; init; }

        [JsonPropertyName("tags")]
        public List<TagResult> Tags { get; init; } = [];

        [JsonPropertyName("genres")]
        public List<TagResult> Genres { get; init; } = [];
    }

    private sealed class LabelInfoResult
    {
        [JsonPropertyName("catalog-number")]
        public string? CatalogNumber { get; init; }

        [JsonPropertyName("label")]
        public LabelResult? Label { get; init; }
    }

    private sealed class LabelResult
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("name")]
        public string? Name { get; init; }
    }

    private sealed class MediumResult
    {
        [JsonPropertyName("position")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int? Position { get; init; }

        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("format")]
        public string? Format { get; init; }

        [JsonPropertyName("track-count")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int? TrackCount { get; init; }

        [JsonPropertyName("track")]
        public List<TrackResult> Tracks { get; init; } = [];

        [JsonPropertyName("tracks")]
        public List<TrackResult> LookupTracks { get; init; } = [];
    }

    private sealed class TrackResult
    {
        [JsonPropertyName("position")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int? Position { get; init; }

        [JsonPropertyName("number")]
        public string? Number { get; init; }

        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("length")]
        public double? Length { get; init; }

        [JsonPropertyName("artist-credit")]
        public List<ArtistCredit> ArtistCredit { get; init; } = [];

        [JsonPropertyName("recording")]
        public RecordingResult? Recording { get; init; }
    }

    private sealed class CoverArtResponse
    {
        [JsonPropertyName("images")]
        public List<CoverArtImage> Images { get; init; } = [];
    }

    private sealed class CoverArtImage
    {
        [JsonPropertyName("image")]
        public string? Image { get; init; }

        [JsonPropertyName("thumbnails")]
        public Dictionary<string, string> Thumbnails { get; init; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonPropertyName("types")]
        public List<string> Types { get; init; } = [];

        [JsonPropertyName("front")]
        public bool Front { get; init; }

        [JsonPropertyName("approved")]
        public bool Approved { get; init; }
    }
}
