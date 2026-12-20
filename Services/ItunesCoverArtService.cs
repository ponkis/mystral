using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Mystral.Configuration;
using Mystral.Models;

namespace Mystral.Services;

/// <summary>
/// Resolves album cover art through the public iTunes Search API as part of
/// Mystral's online artwork pipeline (used both by the player when online cover
/// art is preferred and by Discord Rich Presence).
/// </summary>
public sealed partial class ItunesCoverArtService : IDisposable
{
    private const int MaxAttempts = 3;
    private const int MaxSearchPayloadBytes = 2 * 1024 * 1024;
    private const int MaxArtworkBytes = 20 * 1024 * 1024;
    private const int MaxThumbnailBytes = 2 * 1024 * 1024;
    private const int MaxArtworkRedirects = 4;
    private const int MaxCacheEntries = 64;
    private const int MaxArtistCatalogCacheEntries = 32;
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(5);
    private static readonly string[] ArtistListSeparators = [", ", " & ", "; ", " / ", " x "];

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly bool _enforceTrustedHosts;
    private readonly AssetCacheService? _assetCache;
    private readonly object _cacheSync = new();
    private readonly Dictionary<string, string?> _urlCache = new(StringComparer.Ordinal);
    private readonly Queue<string> _urlCacheOrder = new();
    private readonly Dictionary<string, ArtistCatalogInfo?> _artistCatalogCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _artistCatalogCacheOrder = new();

    public ItunesCoverArtService(AssetCacheService? assetCache = null)
        : this(CreateHttpClient(), ownsHttpClient: true, enforceTrustedHosts: true, assetCache: assetCache)
    {
    }

    internal ItunesCoverArtService(
        HttpClient httpClient,
        bool ownsHttpClient = false,
        bool enforceTrustedHosts = false,
        AssetCacheService? assetCache = null)
    {
        _httpClient = httpClient;
        _ownsHttpClient = ownsHttpClient;
        _enforceTrustedHosts = ownsHttpClient || enforceTrustedHosts;
        _assetCache = assetCache;
        if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(AppMetadata.UserAgent);
        }

        if (_assetCache is not null)
        {
            _assetCache.CacheCleared += AssetCache_CacheCleared;
        }
    }

    public void ClearMemoryCache()
    {
        lock (_cacheSync)
        {
            _urlCache.Clear();
            _urlCacheOrder.Clear();
            _artistCatalogCache.Clear();
            _artistCatalogCacheOrder.Clear();
        }
    }

    private void AssetCache_CacheCleared(object? sender, AssetCacheClearedEventArgs e)
    {
        lock (_cacheSync)
        {
            if (e.Contains(AssetCacheCategory.AlbumCovers))
            {
                _urlCache.Clear();
                _urlCacheOrder.Clear();
            }

            if (e.Contains(AssetCacheCategory.MusicInfo))
            {
                _artistCatalogCache.Clear();
                _artistCatalogCacheOrder.Clear();
            }
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip
                                     | DecompressionMethods.Deflate
                                     | DecompressionMethods.Brotli
        };
        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
    }

    /// <summary>
    /// Resolves only the direct HTTPS artwork URL (600x600) without downloading
    /// the image body.
    /// </summary>
    public async Task<string?> FetchTrackCoverArtworkUrlAsync(
        string title,
        string artist,
        string album,
        TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        var cleanTitle = title?.Trim() ?? string.Empty;
        var cleanArtist = artist?.Trim() ?? string.Empty;
        var cleanAlbum = album?.Trim() ?? string.Empty;
        if (cleanTitle.Length == 0 || cleanArtist.Length == 0)
        {
            return null;
        }

        var cacheKey = $"{cleanTitle}|{cleanArtist}|{cleanAlbum}".ToUpperInvariant();
        lock (_cacheSync)
        {
            if (_urlCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }
        }

        var diskUrlKey = $"itunes-url:{cacheKey}";
        var diskCached = _assetCache?.TryGetIndexJson<CachedItunesUrl>(AssetCacheCategory.AlbumCovers, diskUrlKey);
        if (diskCached is not null
            && TryBuildArtworkUrl(diskCached.Url, 600, _enforceTrustedHosts, out var validatedDiskUrl))
        {
            CacheUrl(cacheKey, validatedDiskUrl);
            return validatedDiskUrl;
        }

        string? resolvedUrl = null;
        try
        {
            var match = await SearchTrackAsync(
                cleanTitle,
                cleanArtist,
                cleanAlbum,
                duration,
                forDuration: false,
                cancellationToken);
            resolvedUrl = match?.ArtworkUrl;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsOptionalFailure(ex))
        {
            // Transient failures should not permanently poison the cache.
            return null;
        }

        CacheUrl(cacheKey, resolvedUrl);
        if (!string.IsNullOrWhiteSpace(resolvedUrl))
        {
            _assetCache?.SetIndexJson(
                AssetCacheCategory.AlbumCovers,
                diskUrlKey,
                new CachedItunesUrl(resolvedUrl),
                AssetCacheService.AlbumCoverTtl);
        }

        return resolvedUrl;
    }

    /// <summary>
    /// Resolves the track's direct HTTPS artwork URL and downloads the image bytes.
    /// </summary>
    public async Task<OnlineCoverArtLookupResult?> FetchTrackCoverArtworkWithUrlAsync(
        string title,
        string artist,
        string album,
        TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        var imageUrl = await FetchTrackCoverArtworkUrlAsync(
            title,
            artist,
            album,
            duration,
            cancellationToken);
        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            return null;
        }

        try
        {
            var bytes = await DownloadArtworkBytesAsync(new Uri(imageUrl), cancellationToken);
            if (bytes is not { Length: > 0 })
            {
                return null;
            }

            return new OnlineCoverArtLookupResult(bytes, imageUrl, "iTunes");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsOptionalFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Resolves an artist's top popular songs (up to 10) and deduplicated albums
    /// with popularity rank, release dates, and allowlisted 300px artwork URLs.
    /// </summary>
    public async Task<ArtistCatalogInfo?> FetchArtistCatalogAsync(
        string artistName,
        CancellationToken cancellationToken = default)
    {
        return (await FetchArtistCatalogWithOutcomeAsync(artistName, cancellationToken)).Value;
    }

    internal async Task<AssetFetchResult<ArtistCatalogInfo>> FetchArtistCatalogWithOutcomeAsync(
        string artistName,
        CancellationToken cancellationToken = default)
    {
        var cleanArtist = artistName?.Trim() ?? string.Empty;
        if (cleanArtist.Length == 0)
        {
            return AssetFetchResult<ArtistCatalogInfo>.Empty;
        }

        lock (_cacheSync)
        {
            if (_artistCatalogCache.TryGetValue(cleanArtist, out var cached))
            {
                return cached is not null
                    ? AssetFetchResult<ArtistCatalogInfo>.Success(cached)
                    : AssetFetchResult<ArtistCatalogInfo>.Empty;
            }
        }

        var diskCatalogKey = $"itunes-catalog:{cleanArtist.ToUpperInvariant()}";
        var diskCatalog = _assetCache?.TryGetJson<ArtistCatalogInfo>(AssetCacheCategory.MusicInfo, diskCatalogKey);
        if (diskCatalog is not null && IsValidCachedArtistCatalog(diskCatalog))
        {
            CacheArtistCatalog(cleanArtist, diskCatalog);
            return AssetFetchResult<ArtistCatalogInfo>.Success(diskCatalog);
        }

        ArtistCatalogInfo? resolved;
        try
        {
            var artistId = await SearchArtistIdAsync(cleanArtist, cancellationToken);
            if (artistId is null)
            {
                CacheArtistCatalog(cleanArtist, null);
                return AssetFetchResult<ArtistCatalogInfo>.Empty;
            }

            var songsTask = LookupArtistItemsAsync(artistId.Value, "song", 40, cancellationToken);
            var albumsTask = LookupArtistItemsAsync(artistId.Value, "album", 100, cancellationToken);
            await Task.WhenAll(songsTask, albumsTask);

            var catalog = BuildArtistCatalog(
                await songsTask,
                await albumsTask,
                cleanArtist,
                _enforceTrustedHosts);
            resolved = catalog.TopSongs.Count > 0 || catalog.Albums.Count > 0 ? catalog : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsOptionalFailure(ex))
        {
            // Transient failures must not poison the artist catalog cache.
            return AssetFetchResult<ArtistCatalogInfo>.Failure(LoadingFailureClassifier.ClassifyException(ex));
        }

        CacheArtistCatalog(cleanArtist, resolved);
        if (resolved is not null)
        {
            _assetCache?.SetJson(
                AssetCacheCategory.MusicInfo,
                diskCatalogKey,
                resolved,
                AssetCacheService.ArtistCatalogTtl);
            return AssetFetchResult<ArtistCatalogInfo>.Success(resolved);
        }

        return AssetFetchResult<ArtistCatalogInfo>.Empty;
    }

    /// <summary>
    /// Downloads bounded thumbnail bytes from an allowlisted iTunes artwork URL.
    /// </summary>
    public async Task<byte[]?> DownloadThumbnailBytesAsync(
        string imageUrl,
        CancellationToken cancellationToken = default)
    {
        return (await DownloadThumbnailWithOutcomeAsync(imageUrl, cancellationToken)).Value;
    }

    internal async Task<AssetFetchResult<byte[]>> DownloadThumbnailWithOutcomeAsync(
        string imageUrl,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imageUrl)
            || !Uri.TryCreate(imageUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return AssetFetchResult<byte[]>.Empty;
        }

        if (_enforceTrustedHosts && !IsTrustedArtworkUri(uri))
        {
            return AssetFetchResult<byte[]>.Empty;
        }

        var diskThumbKey = $"itunes-thumb:{uri.AbsoluteUri}";
        var diskBytes = _assetCache?.TryGetBytes(AssetCacheCategory.AlbumCovers, diskThumbKey, MaxThumbnailBytes);
        if (diskBytes is { Length: > 0 })
        {
            return AssetFetchResult<byte[]>.Success(diskBytes);
        }

        try
        {
            using var response = await SendWithRetryAsync(uri, "image/*", isArtworkDownload: true, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return AssetFetchResult<byte[]>.Failure(
                    LoadingFailureClassifier.ClassifyHttpStatus(response.StatusCode));
            }

            var bytes = await ReadBoundedBytesAsync(
                response,
                MaxThumbnailBytes,
                requireImageContentType: true,
                cancellationToken);
            if (bytes.Length > 0)
            {
                _assetCache?.SetBytes(
                    AssetCacheCategory.AlbumCovers,
                    diskThumbKey,
                    bytes,
                    AssetCacheService.AlbumCoverTtl);
                return AssetFetchResult<byte[]>.Success(bytes);
            }

            return AssetFetchResult<byte[]>.Failure(LoadingStatusIcon.Error);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsOptionalFailure(ex))
        {
            return AssetFetchResult<byte[]>.Failure(LoadingFailureClassifier.ClassifyException(ex));
        }
    }

    private async Task<long?> SearchArtistIdAsync(string artistName, CancellationToken cancellationToken)
    {
        var uri = new Uri(
            $"https://itunes.apple.com/search?term={Uri.EscapeDataString(artistName)}&media=music&entity=musicArtist&limit=8");
        using var response = await SendWithRetryAsync(uri, "application/json", isArtworkDownload: false, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"iTunes artist search failed with {(int)response.StatusCode}.",
                null,
                response.StatusCode);
        }

        var payloadBytes = await ReadBoundedBytesAsync(response, MaxSearchPayloadBytes, requireImageContentType: false, cancellationToken);
        var payload = JsonSerializer.Deserialize<ItunesSearchResponse>(payloadBytes);
        if (payload?.Results is not { Count: > 0 })
        {
            return null;
        }

        return SelectBestArtistId(payload.Results, artistName);
    }

    private async Task<IReadOnlyList<ItunesTrackItem>> LookupArtistItemsAsync(
        long artistId,
        string entity,
        int limit,
        CancellationToken cancellationToken)
    {
        var uri = new Uri($"https://itunes.apple.com/lookup?id={artistId}&entity={entity}&limit={limit}");
        using var response = await SendWithRetryAsync(uri, "application/json", isArtworkDownload: false, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return [];
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"iTunes catalog lookup failed with {(int)response.StatusCode}.",
                null,
                response.StatusCode);
        }

        var payloadBytes = await ReadBoundedBytesAsync(response, MaxSearchPayloadBytes, requireImageContentType: false, cancellationToken);
        var payload = JsonSerializer.Deserialize<ItunesSearchResponse>(payloadBytes);
        return payload?.Results ?? [];
    }

    internal static long? SelectBestArtistId(IReadOnlyList<ItunesTrackItem> candidates, string requestedArtist)
    {
        long? bestId = null;
        var bestScore = int.MinValue;
        for (var i = 0; i < candidates.Count; i++)
        {
            var item = candidates[i];
            if (!string.Equals(item.WrapperType, "artist", StringComparison.OrdinalIgnoreCase)
                || item.ArtistId is not > 0
                || string.IsNullOrWhiteSpace(item.ArtistName))
            {
                continue;
            }

            int score;
            if (string.Equals(item.ArtistName.Trim(), requestedArtist.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                score = 100 - i;
            }
            else if (MusicBrainzService.MetadataTextEquals(item.ArtistName, requestedArtist))
            {
                score = 80 - i;
            }
            else
            {
                continue;
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestId = item.ArtistId;
            }
        }

        return bestId;
    }

    internal static ArtistCatalogInfo BuildArtistCatalog(
        IReadOnlyList<ItunesTrackItem> songItems,
        IReadOnlyList<ItunesTrackItem> albumItems,
        string artistName,
        bool enforceTrustedHosts = true)
    {
        var topSongs = new List<ArtistTopSongItem>(10);
        var seenSongs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in songItems)
        {
            if (topSongs.Count >= 10)
            {
                break;
            }

            if (!string.Equals(item.WrapperType, "track", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(item.Kind, "song", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(item.TrackName)
                || !ArtistMatches(item.ArtistName, artistName))
            {
                continue;
            }

            var cleanTitle = item.TrackName.Trim();
            var dedupKey = CreateCatalogTitleKey(cleanTitle);
            if (dedupKey.Length == 0 || !seenSongs.Add(dedupKey))
            {
                continue;
            }

            var duration = item.TrackTimeMillis is > 0
                ? TimeSpan.FromMilliseconds(item.TrackTimeMillis.Value)
                : TimeSpan.Zero;
            var url = MusicInfoLinks.TryNormalizeExternalUri(item.TrackViewUrl, out var trackUri)
                ? trackUri.AbsoluteUri
                : string.Empty;
            topSongs.Add(new ArtistTopSongItem(
                cleanTitle,
                item.CollectionName?.Trim() ?? string.Empty,
                duration,
                url));
        }

        var albumMap = new Dictionary<string, MutableAlbumCandidate>(StringComparer.OrdinalIgnoreCase);
        var rankCounter = 0;

        foreach (var item in albumItems)
        {
            if (!string.Equals(item.WrapperType, "collection", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(item.CollectionName)
                || !ArtistMatches(item.ArtistName, artistName))
            {
                continue;
            }

            var rawTitle = item.CollectionName.Trim();
            if (IsSingleRelease(rawTitle, item.TrackCount))
            {
                continue;
            }

            var displayTitle = CleanAlbumDisplayTitle(rawTitle);
            var dedupKey = CreateCatalogTitleKey(displayTitle);
            if (dedupKey.Length == 0)
            {
                continue;
            }

            var releaseDate = ExtractIsoDatePrefix(item.ReleaseDate);
            var artworkUrl = TryBuildArtworkUrl(item.ArtworkUrl100, 300, enforceTrustedHosts, out var resolvedArt)
                ? resolvedArt
                : string.Empty;
            var url = MusicInfoLinks.TryNormalizeExternalUri(item.CollectionViewUrl, out var albumUri)
                ? albumUri.AbsoluteUri
                : string.Empty;
            var isEdition = !string.Equals(displayTitle, rawTitle, StringComparison.OrdinalIgnoreCase);
            var currentRank = rankCounter++;

            if (!albumMap.TryGetValue(dedupKey, out var existing))
            {
                albumMap[dedupKey] = new MutableAlbumCandidate
                {
                    Title = displayTitle,
                    ReleaseDate = releaseDate,
                    ArtworkUrl = artworkUrl,
                    Url = url,
                    PopularityRank = currentRank,
                    IsCleanEdition = !isEdition
                };
                continue;
            }

            existing.PopularityRank = Math.Min(existing.PopularityRank, currentRank);
            if (!isEdition && !existing.IsCleanEdition)
            {
                existing.Title = displayTitle;
                existing.IsCleanEdition = true;
                if (!string.IsNullOrWhiteSpace(artworkUrl))
                {
                    existing.ArtworkUrl = artworkUrl;
                }

                if (!string.IsNullOrWhiteSpace(url))
                {
                    existing.Url = url;
                }
            }
            else
            {
                if (string.IsNullOrWhiteSpace(existing.ArtworkUrl) && !string.IsNullOrWhiteSpace(artworkUrl))
                {
                    existing.ArtworkUrl = artworkUrl;
                }

                if (string.IsNullOrWhiteSpace(existing.Url) && !string.IsNullOrWhiteSpace(url))
                {
                    existing.Url = url;
                }
            }

            if (IsEarlierDate(releaseDate, existing.ReleaseDate))
            {
                existing.ReleaseDate = releaseDate;
            }
        }

        var albums = albumMap.Values
            .OrderBy(candidate => candidate.PopularityRank)
            .Select((candidate, index) => new ArtistAlbumGalleryItem(
                candidate.Title,
                candidate.ReleaseDate,
                ExtractYear(candidate.ReleaseDate),
                candidate.ArtworkUrl,
                candidate.Url,
                index))
            .ToArray();

        return new ArtistCatalogInfo(topSongs, albums);
    }

    internal static IReadOnlyList<ArtistAlbumGalleryItem> MergeAndSortArtistAlbums(
        IReadOnlyList<ArtistAlbumGalleryItem>? catalogAlbums,
        IReadOnlyList<MusicBrainzReleaseGroupSummary>? releaseGroups,
        ArtistAlbumSortOrder sortOrder,
        int maxCount = 10)
    {
        var merged = new Dictionary<string, ArtistAlbumGalleryItem>(StringComparer.OrdinalIgnoreCase);

        if (catalogAlbums is not null)
        {
            foreach (var album in catalogAlbums)
            {
                var key = CreateCatalogTitleKey(album.Title);
                if (key.Length > 0 && !merged.ContainsKey(key))
                {
                    merged[key] = album;
                }
            }
        }

        if (releaseGroups is not null)
        {
            var fallbackRank = 10_000;
            foreach (var group in releaseGroups)
            {
                if (string.IsNullOrWhiteSpace(group.Title))
                {
                    continue;
                }

                var isAlbumOrEp = string.Equals(group.PrimaryType, "Album", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(group.PrimaryType, "EP", StringComparison.OrdinalIgnoreCase);
                var isStudioAlbum = string.Equals(group.PrimaryType, "Album", StringComparison.OrdinalIgnoreCase)
                    && (group.SecondaryTypes is null || group.SecondaryTypes.Count == 0);
                var cleanTitle = CleanAlbumDisplayTitle(group.Title.Trim());
                var key = CreateCatalogTitleKey(cleanTitle);
                if (key.Length == 0)
                {
                    continue;
                }

                var mbDate = ExtractIsoDatePrefix(group.FirstReleaseDate);
                var mbUrl = !string.IsNullOrWhiteSpace(group.ReleaseGroupId)
                    ? MusicBrainzService.BuildReleaseGroupUrl(group.ReleaseGroupId)
                    : string.Empty;

                if (merged.TryGetValue(key, out var existing))
                {
                    var betterDate = IsEarlierDate(mbDate, existing.ReleaseDate) ? mbDate : existing.ReleaseDate;
                    merged[key] = existing with
                    {
                        ReleaseDate = betterDate,
                        Year = ExtractYear(betterDate),
                        ReleaseGroupId = string.IsNullOrWhiteSpace(existing.ReleaseGroupId) ? group.ReleaseGroupId : existing.ReleaseGroupId,
                        Url = !string.IsNullOrWhiteSpace(mbUrl) ? mbUrl : existing.Url
                    };
                    continue;
                }

                if (isStudioAlbum || (isAlbumOrEp && merged.Count < maxCount))
                {
                    merged[key] = new ArtistAlbumGalleryItem(
                        cleanTitle,
                        mbDate,
                        ExtractYear(mbDate),
                        string.Empty,
                        mbUrl,
                        fallbackRank++,
                        group.ReleaseGroupId);
                }
            }
        }

        IEnumerable<ArtistAlbumGalleryItem> ordered = sortOrder switch
        {
            ArtistAlbumSortOrder.Recent => merged.Values
                .OrderByDescending(album => !string.IsNullOrEmpty(album.ReleaseDate))
                .ThenByDescending(album => album.ReleaseDate, StringComparer.Ordinal)
                .ThenBy(album => album.PopularityRank),
            ArtistAlbumSortOrder.Oldest => merged.Values
                .OrderByDescending(album => !string.IsNullOrEmpty(album.ReleaseDate))
                .ThenBy(album => album.ReleaseDate, StringComparer.Ordinal)
                .ThenBy(album => album.PopularityRank),
            _ => merged.Values
                .OrderBy(album => album.PopularityRank)
                .ThenByDescending(album => album.ReleaseDate, StringComparer.Ordinal)
        };

        return ordered.Take(Math.Max(1, maxCount)).ToArray();
    }

    internal async Task<TimeSpan?> FetchTrackDurationAsync(
        LastFmTrackQuery query, TimeSpan playerDuration, CancellationToken cancellationToken)
    {
        // Keep now-playing responsive even when the catalog is unavailable.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var match = await SearchTrackAsync(query.TrackName, query.ArtistName, query.AlbumName,
                playerDuration, forDuration: true, timeout.Token);
            return match?.Duration;
        }
        catch (Exception ex) when (IsOptionalFailure(ex) || ex is UriFormatException or ArgumentException)
        {
            return null;
        }
    }

    private sealed record TrackMatch(string? ArtworkUrl, TimeSpan? Duration);

    private async Task<TrackMatch?> SearchTrackAsync(
        string title,
        string artist,
        string album,
        TimeSpan duration,
        bool forDuration,
        CancellationToken cancellationToken)
    {
        var primaryArtist = MusicBrainzService.StripFeaturingQualifier(artist);
        var coreTitle = MusicBrainzService.StripFeaturingQualifier(title);
        var queries = new List<(string Term, int Limit)>
        {
            ($"{primaryArtist} {coreTitle}".Trim(), 15)
        };

        if (!string.IsNullOrWhiteSpace(album))
        {
            var coreAlbum = MusicBrainzService.StripAlbumEditionQualifier(album);
            var albumTerm = $"{primaryArtist} {coreAlbum}".Trim();
            if (!queries.Any(q => string.Equals(q.Term, albumTerm, StringComparison.OrdinalIgnoreCase)))
            {
                queries.Add((albumTerm, 25));
            }
        }

        foreach (var (term, limit) in queries)
        {
            if (term.Length == 0)
            {
                continue;
            }

            var uri = new Uri(
                $"https://itunes.apple.com/search?term={Uri.EscapeDataString(term)}&media=music&entity=song&limit={limit}");
            using var response = await SendWithRetryAsync(uri, "application/json", isArtworkDownload: false, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                continue;
            }

            var payloadBytes = await ReadBoundedBytesAsync(response, MaxSearchPayloadBytes, requireImageContentType: false, cancellationToken);
            var payload = JsonSerializer.Deserialize<ItunesSearchResponse>(payloadBytes);
            if (payload?.Results is not { Count: > 0 })
            {
                continue;
            }

            var match = SelectBestMatch(payload.Results, title, artist, album, duration, forDuration);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private TrackMatch? SelectBestMatch(
        IReadOnlyList<ItunesTrackItem> candidates,
        string requestedTitle,
        string requestedArtist,
        string requestedAlbum,
        TimeSpan requestedDuration,
        bool forDuration)
    {
        var albumProvided = !string.IsNullOrWhiteSpace(requestedAlbum);
        TrackMatch? bestMatch = null;
        var bestScore = double.NegativeInfinity;

        foreach (var item in candidates)
        {
            if (item is null || !string.Equals(item.WrapperType, "track", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(item.Kind, "song", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!MusicBrainzService.TitleMatches(item.TrackName, requestedTitle))
            {
                continue;
            }

            if (MusicBrainzService.HasUnrequestedAlternateVersion(item.TrackName, requestedTitle))
            {
                continue;
            }

            if (!ArtistMatches(item.ArtistName, requestedArtist))
            {
                continue;
            }

            if (albumProvided)
            {
                if (!MusicBrainzService.AlbumTitleMatches(item.CollectionName, requestedAlbum))
                {
                    continue;
                }
            }
            else if (IsLikelyCompilation(item.ArtistName, item.CollectionName, requestedTitle))
            {
                continue;
            }

            string? highResUrl = null;
            TimeSpan? songDuration = null;
            if (forDuration)
            {
                if (item.TrackTimeMillis is not (> 0 and <= int.MaxValue))
                {
                    continue;
                }
                songDuration = TimeSpan.FromMilliseconds(item.TrackTimeMillis.Value);
            }
            else if (!TryBuildHighResArtworkUrl(item.ArtworkUrl100, _enforceTrustedHosts, out highResUrl))
            {
                continue;
            }

            double score = 0;
            if (MusicBrainzService.MetadataTextEquals(item.TrackName, requestedTitle))
            {
                score += 30;
            }

            if (MusicBrainzService.MetadataTextEquals(item.ArtistName, requestedArtist))
            {
                score += 20;
            }

            if (albumProvided && MusicBrainzService.MetadataTextEquals(item.CollectionName, requestedAlbum))
            {
                score += 25;
            }

            if (requestedDuration > TimeSpan.Zero && item.TrackTimeMillis is > 0)
            {
                var diffSeconds = Math.Abs(item.TrackTimeMillis.Value - requestedDuration.TotalMilliseconds) / 1000.0;
                if (diffSeconds <= 5)
                {
                    score += 15;
                }
                else if (diffSeconds <= 15)
                {
                    score += 5;
                }
                else if (diffSeconds > 25)
                {
                    score -= 25;
                }
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestMatch = new TrackMatch(highResUrl, songDuration);
            }
        }

        return bestMatch;
    }

    internal static bool TryBuildHighResArtworkUrl(
        string? rawUrl,
        bool enforceTrustedHosts,
        out string normalizedUrl)
    {
        return TryBuildArtworkUrl(rawUrl, 600, enforceTrustedHosts, out normalizedUrl);
    }

    internal static bool TryBuildArtworkUrl(
        string? rawUrl,
        int targetSize,
        bool enforceTrustedHosts,
        out string normalizedUrl)
    {
        normalizedUrl = string.Empty;
        var trimmed = rawUrl?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttp)
        {
            uri = new UriBuilder(uri)
            {
                Scheme = Uri.UriSchemeHttps,
                Port = -1
            }.Uri;
        }

        if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort)
        {
            return false;
        }

        if (enforceTrustedHosts && !IsTrustedArtworkHost(uri.IdnHost))
        {
            return false;
        }

        var absolute = uri.GetLeftPart(UriPartial.Path);
        var upgraded = ArtworkSizeSegmentPattern().Replace(absolute, $"/{targetSize}x{targetSize}bb.jpg");
        if (upgraded.Length > 256)
        {
            return false;
        }

        normalizedUrl = upgraded;
        return true;
    }

    internal static bool IsTrustedArtworkHost(string host)
    {
        return host.EndsWith(".mzstatic.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "mzstatic.com", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ArtistMatches(string? candidateArtist, string requestedArtist)
    {
        if (string.IsNullOrWhiteSpace(candidateArtist) || string.IsNullOrWhiteSpace(requestedArtist))
        {
            return false;
        }

        if (string.Equals(candidateArtist.Trim(), "Various Artists", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(requestedArtist.Trim(), "Various Artists", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (MusicBrainzService.MetadataTextEquals(candidateArtist, requestedArtist))
        {
            return true;
        }

        var requestedParts = ExpandArtistNames(requestedArtist);
        var candidateParts = ExpandArtistNames(candidateArtist);
        foreach (var req in requestedParts)
        {
            foreach (var cand in candidateParts)
            {
                if (MusicBrainzService.MetadataTextEquals(cand, req))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string[] ExpandArtistNames(string value)
    {
        var primary = MusicBrainzService.StripFeaturingQualifier(value);
        return primary
            .Split(ArtistListSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Prepend(primary)
            .Prepend(value)
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IsLikelyCompilation(string? artistName, string? collectionName, string requestedTitle)
    {
        if (string.Equals(artistName?.Trim(), "Various Artists", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(collectionName))
        {
            return false;
        }

        return CompilationNamePattern().IsMatch(collectionName)
            && !CompilationNamePattern().IsMatch(requestedTitle);
    }

    private async Task<byte[]?> DownloadArtworkBytesAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (_enforceTrustedHosts && !IsTrustedArtworkUri(uri))
        {
            return null;
        }

        var blobKey = $"cover-blob:{uri.AbsoluteUri}";
        var cachedBytes = _assetCache?.TryGetBytes(AssetCacheCategory.AlbumCovers, blobKey, MaxArtworkBytes);
        if (cachedBytes is { Length: > 0 })
        {
            return cachedBytes;
        }

        using var response = await SendWithRetryAsync(uri, "image/*", isArtworkDownload: true, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var bytes = await ReadBoundedBytesAsync(response, MaxArtworkBytes, requireImageContentType: true, cancellationToken);
        if (bytes.Length > 0)
        {
            _assetCache?.SetBytes(AssetCacheCategory.AlbumCovers, blobKey, bytes, AssetCacheService.AlbumCoverTtl);
        }

        return bytes;
    }

    private static bool IsTrustedArtworkUri(Uri uri)
    {
        return uri.IsAbsoluteUri
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.IsDefaultPort
            && string.IsNullOrEmpty(uri.UserInfo)
            && string.IsNullOrEmpty(uri.Query)
            && string.IsNullOrEmpty(uri.Fragment)
            && IsTrustedArtworkHost(uri.IdnHost);
    }

    private bool IsValidCachedArtistCatalog(ArtistCatalogInfo catalog)
    {
        if (catalog.TopSongs is null || catalog.Albums is null)
        {
            return false;
        }

        if (catalog.TopSongs.Count == 0 && catalog.Albums.Count == 0)
        {
            return false;
        }

        foreach (var album in catalog.Albums)
        {
            if (!string.IsNullOrWhiteSpace(album.ArtworkUrl)
                && _enforceTrustedHosts
                && (!Uri.TryCreate(album.ArtworkUrl, UriKind.Absolute, out var uri) || !IsTrustedArtworkUri(uri)))
            {
                return false;
            }
        }

        return true;
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(
        Uri uri,
        string accept,
        bool isArtworkDownload,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attemptCts.CancelAfter(AttemptTimeout);
                response = await SendFollowingRedirectsAsync(uri, accept, isArtworkDownload, attemptCts.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < MaxAttempts && IsTransientTransportFailure(ex))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), cancellationToken);
                continue;
            }

            if (attempt >= MaxAttempts || !IsTransientStatus(response.StatusCode))
            {
                return response;
            }

            var delay = GetRetryDelay(response, attempt);
            if (delay is null)
            {
                return response;
            }

            response.Dispose();
            if (delay.Value > TimeSpan.Zero)
            {
                await Task.Delay(delay.Value, cancellationToken);
            }
        }
    }

    private async Task<HttpResponseMessage> SendFollowingRedirectsAsync(
        Uri startUri,
        string accept,
        bool isArtworkDownload,
        CancellationToken cancellationToken)
    {
        var current = startUri;
        for (var hop = 0; hop <= MaxArtworkRedirects; hop++)
        {
            ValidateRequestUri(current, isArtworkDownload);
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.Accept.ParseAdd(accept);
            var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (!IsRedirect(response.StatusCode))
            {
                return response;
            }

            var location = response.Headers.Location;
            response.Dispose();
            if (location is null)
            {
                throw new InvalidDataException("iTunes returned an invalid redirect.");
            }

            current = location.IsAbsoluteUri ? location : new Uri(current, location);
        }

        throw new InvalidDataException("iTunes returned too many redirects.");
    }

    private void ValidateRequestUri(Uri uri, bool isArtworkDownload)
    {
        if (!uri.IsAbsoluteUri
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidDataException("iTunes returned an invalid URI.");
        }

        if (!_enforceTrustedHosts)
        {
            return;
        }

        var trusted = isArtworkDownload
            ? IsTrustedArtworkHost(uri.IdnHost)
            : string.Equals(uri.IdnHost, "itunes.apple.com", StringComparison.OrdinalIgnoreCase);
        if (!trusted)
        {
            throw new InvalidDataException("iTunes returned an untrusted host.");
        }
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(
        HttpResponseMessage response,
        int maxBytes,
        bool requireImageContentType,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is > 0 && response.Content.Headers.ContentLength > maxBytes)
        {
            throw new InvalidDataException("Response exceeds size limit.");
        }

        if (requireImageContentType)
        {
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (!string.IsNullOrWhiteSpace(mediaType)
                && !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(mediaType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("iTunes artwork returned a non-image content type.");
            }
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

            if (output.Length + read > maxBytes)
            {
                throw new InvalidDataException("Response exceeds size limit.");
            }

            output.Write(buffer, 0, read);
        }

        return output.ToArray();
    }

    private void CacheUrl(string key, string? url)
    {
        lock (_cacheSync)
        {
            if (_urlCache.TryAdd(key, url))
            {
                _urlCacheOrder.Enqueue(key);
                while (_urlCacheOrder.Count > MaxCacheEntries)
                {
                    _urlCache.Remove(_urlCacheOrder.Dequeue());
                }
            }
            else
            {
                _urlCache[key] = url;
            }
        }
    }

    private void CacheArtistCatalog(string key, ArtistCatalogInfo? catalog)
    {
        lock (_cacheSync)
        {
            if (_artistCatalogCache.TryAdd(key, catalog))
            {
                _artistCatalogCacheOrder.Enqueue(key);
                while (_artistCatalogCacheOrder.Count > MaxArtistCatalogCacheEntries)
                {
                    _artistCatalogCache.Remove(_artistCatalogCacheOrder.Dequeue());
                }
            }
            else
            {
                _artistCatalogCache[key] = catalog;
            }
        }
    }

    private static bool IsSingleRelease(string collectionName, int? trackCount)
    {
        if (SingleSuffixPattern().IsMatch(collectionName))
        {
            return true;
        }

        return trackCount is > 0 and <= 2 && !EpSuffixPattern().IsMatch(collectionName);
    }

    private static string CleanAlbumDisplayTitle(string rawTitle)
    {
        var stripped = MusicBrainzService.StripAlbumEditionQualifier(rawTitle).Trim();
        return stripped.Length > 0 ? stripped : rawTitle;
    }

    private static string CreateCatalogTitleKey(string title)
    {
        var core = MusicBrainzService.StripAlbumEditionQualifier(
            MusicBrainzService.StripFeaturingQualifier(title));
        if (string.IsNullOrWhiteSpace(core))
        {
            core = title;
        }

        var builder = new System.Text.StringBuilder(core.Length);
        foreach (var ch in core.Normalize(System.Text.NormalizationForm.FormKD))
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch)
                == System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(char.ToLowerInvariant(ch));
            }
        }

        return builder.ToString();
    }

    private static string ExtractIsoDatePrefix(string? rawDate)
    {
        var trimmed = rawDate?.Trim() ?? string.Empty;
        if (trimmed.Length < 4 || !trimmed[..4].All(char.IsAsciiDigit))
        {
            return string.Empty;
        }

        var datePart = trimmed.Length >= 10 && trimmed[4] == '-' && trimmed[7] == '-'
            ? trimmed[..10]
            : trimmed.Length >= 7 && trimmed[4] == '-'
                ? trimmed[..7]
                : trimmed[..4];
        return datePart;
    }

    private static string ExtractYear(string? isoDate)
    {
        var trimmed = isoDate?.Trim() ?? string.Empty;
        return trimmed.Length >= 4 && trimmed[..4].All(char.IsAsciiDigit)
            ? trimmed[..4]
            : string.Empty;
    }

    private static bool IsEarlierDate(string candidate, string existing)
    {
        if (string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        if (string.IsNullOrEmpty(existing))
        {
            return true;
        }

        return string.CompareOrdinal(candidate, existing) < 0;
    }

    private static bool IsRedirect(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;
    }

    private static bool IsTransientStatus(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;
    }

    private static bool IsTransientTransportFailure(Exception exception)
    {
        return exception is HttpRequestException
            or IOException
            or OperationCanceledException
            or TimeoutException;
    }

    private static bool IsOptionalFailure(Exception exception)
    {
        return exception is HttpRequestException
            or IOException
            or InvalidDataException
            or JsonException
            or NotSupportedException
            or OperationCanceledException
            or TimeoutException;
    }

    private static TimeSpan? GetRetryDelay(HttpResponseMessage response, int attempt)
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

        return delay <= MaxRetryDelay ? delay : null;
    }

    public void Dispose()
    {
        if (_assetCache is not null)
        {
            _assetCache.CacheCleared -= AssetCache_CacheCleared;
        }

        ClearMemoryCache();
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private sealed record CachedItunesUrl(string Url);

    [GeneratedRegex(@"/\d+x\d+bb\.(?:jpg|jpeg|png|webp)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtworkSizeSegmentPattern();

    [GeneratedRegex(@"\b(?:greatest\s+hits|best\s+of|now\s+that'?s\s+what\s+i\s+call|anthology|compilation|top\s+\d+\s+hits|ultimate\s+collection)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CompilationNamePattern();

    [GeneratedRegex(@"\s+[-–—]\s+single\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SingleSuffixPattern();

    [GeneratedRegex(@"(?:\s+[-–—]\s+ep\b|\(\s*ep\s*\)|\[\s*ep\s*\])\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EpSuffixPattern();

    private sealed class MutableAlbumCandidate
    {
        public string Title { get; set; } = string.Empty;
        public string ReleaseDate { get; set; } = string.Empty;
        public string ArtworkUrl { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public int PopularityRank { get; set; }
        public bool IsCleanEdition { get; set; }
    }

    internal sealed class ItunesSearchResponse
    {
        [JsonPropertyName("resultCount")]
        public int ResultCount { get; init; }

        [JsonPropertyName("results")]
        public List<ItunesTrackItem> Results { get; init; } = [];
    }

    internal sealed class ItunesTrackItem
    {
        [JsonPropertyName("wrapperType")]
        public string? WrapperType { get; init; }

        [JsonPropertyName("kind")]
        public string? Kind { get; init; }

        [JsonPropertyName("artistId")]
        public long? ArtistId { get; init; }

        [JsonPropertyName("collectionId")]
        public long? CollectionId { get; init; }

        [JsonPropertyName("collectionType")]
        public string? CollectionType { get; init; }

        [JsonPropertyName("artistName")]
        public string? ArtistName { get; init; }

        [JsonPropertyName("collectionName")]
        public string? CollectionName { get; init; }

        [JsonPropertyName("trackName")]
        public string? TrackName { get; init; }

        [JsonPropertyName("trackCount")]
        public int? TrackCount { get; init; }

        [JsonPropertyName("trackTimeMillis")]
        public double? TrackTimeMillis { get; init; }

        [JsonPropertyName("releaseDate")]
        public string? ReleaseDate { get; init; }

        [JsonPropertyName("artworkUrl100")]
        public string? ArtworkUrl100 { get; init; }

        [JsonPropertyName("trackViewUrl")]
        public string? TrackViewUrl { get; init; }

        [JsonPropertyName("collectionViewUrl")]
        public string? CollectionViewUrl { get; init; }

        [JsonPropertyName("primaryGenreName")]
        public string? PrimaryGenreName { get; init; }
    }
}
