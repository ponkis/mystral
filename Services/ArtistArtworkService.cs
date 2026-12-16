using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Mystral.Configuration;
using Mystral.Models;

namespace Mystral.Services;

public sealed class ArtistArtworkService : IDisposable
{
    private const int MaxAttempts = 3;
    private const int MaxRedirects = 5;
    private const int MaxMetadataBytes = 512 * 1024;
    private const int MaxArtworkBytes = 8 * 1024 * 1024;
    private const int MaxArtworkDimension = 4096;
    private const long MaxArtworkPixels = 8_000_000;
    private const int MaxCachedArtworkEntries = 24;
    private const long MaxCachedArtworkBytes = 32L * 1024 * 1024;
    private const int MaxCachedGalleryEntries = 16;
    private const long MaxCachedGalleryBytes = 32L * 1024 * 1024;
    private const int MaxCachedLargePreviewEntries = 12;
    private const long MaxCachedLargePreviewBytes = 16L * 1024 * 1024;
    private const int MaxGalleryPhotos = 6;
    private const int DefaultPreviewWidth = 512;
    private const int LargePreviewWidth = 1024;
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(2);
    private const string WikidataHost = "www.wikidata.org";
    private const string UnsafeCommonsFileNameCharacters = "#<>[]|{}/\\:";
    private static readonly string[] ExcludedCategoryPhotoTokens =
    [
        "logo", "wordmark", "signature", "autograph", "icon", "flag", "map",
        "diagram", "chart", "cover", "vinyl", "cassette", "poster", "flyer",
        "ticket", "stamp", "gravestone", "plaque", "hollywood", "screenshot",
        "sheet_music", "monogram", "coat_of_arms", "emblem", "silhouette"
    ];
    private static readonly Regex WikidataItemIdPattern = new(
        "^Q[1-9][0-9]{0,11}$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));
    private static readonly Regex HtmlTagPattern = new(
        "<[^>]*>",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly AssetCacheService? _assetCache;
    private readonly object _cacheSync = new();
    private readonly Dictionary<string, ArtistArtworkInfo> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _cacheOrder = new();
    private long _cachedArtworkBytes;
    private readonly Dictionary<string, IReadOnlyList<ArtistArtworkInfo>> _galleryCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _galleryCacheOrder = new();
    private long _cachedGalleryBytes;
    private readonly Dictionary<string, byte[]> _largePreviewCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _largePreviewCacheOrder = new();
    private long _cachedLargePreviewBytes;
    private bool _disposed;

    public ArtistArtworkService(AssetCacheService? assetCache = null)
        : this(CreateHttpClient(), ownsHttpClient: true, assetCache: assetCache)
    {
    }

    internal ArtistArtworkService(
        HttpClient httpClient,
        bool ownsHttpClient = false,
        AssetCacheService? assetCache = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _ownsHttpClient = ownsHttpClient;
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
            _cache.Clear();
            _cacheOrder.Clear();
            _cachedArtworkBytes = 0;
            _galleryCache.Clear();
            _galleryCacheOrder.Clear();
            _cachedGalleryBytes = 0;
            _largePreviewCache.Clear();
            _largePreviewCacheOrder.Clear();
            _cachedLargePreviewBytes = 0;
        }
    }

    private void AssetCache_CacheCleared(object? sender, AssetCacheClearedEventArgs e)
    {
        if (e.Contains(AssetCacheCategory.ArtistPhotos))
        {
            ClearMemoryCache();
        }
    }

    public Task<ArtistArtworkInfo?> FetchAsync(
        string artistId,
        string imagePageUrl,
        CancellationToken cancellationToken = default)
    {
        return FetchAsync(artistId, imagePageUrl, string.Empty, cancellationToken);
    }

    /// <summary>
    /// Resolves the artist photo from a MusicBrainz Commons <c>image</c> relation,
    /// or, when there is none, from the Wikidata entity's P18 (image) claim.
    /// </summary>
    public async Task<ArtistArtworkInfo?> FetchAsync(
        string artistId,
        string imagePageUrl,
        string wikidataUrl,
        CancellationToken cancellationToken = default)
    {
        return (await FetchWithOutcomeAsync(artistId, imagePageUrl, wikidataUrl, cancellationToken)).Value;
    }

    internal async Task<AssetFetchResult<ArtistArtworkInfo>> FetchWithOutcomeAsync(
        string artistId,
        string imagePageUrl,
        string wikidataUrl,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        cancellationToken.ThrowIfCancellationRequested();
        var normalizedArtistId = artistId?.Trim() ?? string.Empty;
        var hasCommonsPage = TryParseCommonsFilePage(imagePageUrl, out var sourcePage, out var fileTitle);
        var wikidataEntityId = hasCommonsPage ? string.Empty : ParseWikidataEntityId(wikidataUrl);
        if (normalizedArtistId.Length == 0
            || normalizedArtistId.Length > 128
            || (!hasCommonsPage && wikidataEntityId.Length == 0))
        {
            return AssetFetchResult<ArtistArtworkInfo>.Empty;
        }

        lock (_cacheSync)
        {
            if (_cache.TryGetValue(normalizedArtistId, out var cached))
            {
                return AssetFetchResult<ArtistArtworkInfo>.Success(cached);
            }
        }

        if (_assetCache is { IsEnabled: true })
        {
            ArtistArtworkInfo? diskPhoto = null;
            if (hasCommonsPage)
            {
                diskPhoto = TryReadCachedCommonsPhoto(
                    normalizedArtistId,
                    sourcePage.AbsoluteUri,
                    DefaultPreviewWidth,
                    cancellationToken);
            }
            else
            {
                var primaryIndex = _assetCache.TryGetIndexJson<CachedArtistPrimaryIndex>(
                    AssetCacheCategory.ArtistPhotos,
                    BuildPrimaryIndexKey(normalizedArtistId, wikidataEntityId));
                if (primaryIndex is not null && !string.IsNullOrWhiteSpace(primaryIndex.SourcePageUrl))
                {
                    diskPhoto = TryReadCachedCommonsPhoto(
                        normalizedArtistId,
                        primaryIndex.SourcePageUrl,
                        DefaultPreviewWidth,
                        cancellationToken);
                }
            }

            if (diskPhoto is not null)
            {
                CachePrimaryPhoto(normalizedArtistId, diskPhoto);
                return AssetFetchResult<ArtistArtworkInfo>.Success(diskPhoto);
            }
        }

        try
        {
            if (!hasCommonsPage)
            {
                var wikidataResolution = await ResolveWikidataImagePageWithOutcomeAsync(wikidataEntityId, cancellationToken);
                if (wikidataResolution.FailureIcon != LoadingStatusIcon.None)
                {
                    return AssetFetchResult<ArtistArtworkInfo>.Failure(wikidataResolution.FailureIcon);
                }

                if (!TryParseCommonsFilePage(wikidataResolution.Value ?? string.Empty, out sourcePage, out fileTitle))
                {
                    return AssetFetchResult<ArtistArtworkInfo>.Empty;
                }
            }

            var metadataUri = BuildMetadataUri(fileTitle);
            using var metadataResponse = await SendWithRetriesAsync(
                metadataUri,
                RequestKind.Metadata,
                "application/json",
                cancellationToken);
            if (!metadataResponse.IsSuccessStatusCode)
            {
                return AssetFetchResult<ArtistArtworkInfo>.Failure(
                    LoadingFailureClassifier.ClassifyHttpStatus(metadataResponse.StatusCode));
            }

            if (!IsJsonContentType(metadataResponse.Content.Headers.ContentType?.MediaType))
            {
                return AssetFetchResult<ArtistArtworkInfo>.Failure(LoadingStatusIcon.Error);
            }

            var metadataBytes = await ReadBoundedWithDeadlineAsync(
                metadataResponse.Content,
                MaxMetadataBytes,
                cancellationToken);
            var payload = JsonSerializer.Deserialize<CommonsResponse>(metadataBytes);
            var imageInfo = (payload?.Query?.Pages ?? [])
                .SelectMany(page => page.ImageInfo ?? [])
                .FirstOrDefault();
            if (imageInfo is null
                || imageInfo.ThumbWidth is not > 0
                || imageInfo.ThumbHeight is not > 0
                || imageInfo.ThumbWidth > MaxArtworkDimension
                || imageInfo.ThumbHeight > MaxArtworkDimension
                || (long)imageInfo.ThumbWidth.Value * imageInfo.ThumbHeight.Value > MaxArtworkPixels
                || !TryNormalizeUploadUri(imageInfo.ThumbUrl, out var artworkUri))
            {
                return AssetFetchResult<ArtistArtworkInfo>.Empty;
            }

            var expectedMime = NormalizeSupportedImageMime(imageInfo.ThumbMime ?? imageInfo.Mime);
            if (expectedMime.Length == 0)
            {
                return AssetFetchResult<ArtistArtworkInfo>.Empty;
            }

            using var artworkResponse = await SendWithRetriesAsync(
                artworkUri,
                RequestKind.Artwork,
                "image/*",
                cancellationToken);
            if (!artworkResponse.IsSuccessStatusCode)
            {
                return AssetFetchResult<ArtistArtworkInfo>.Failure(
                    LoadingFailureClassifier.ClassifyHttpStatus(artworkResponse.StatusCode));
            }

            var actualMime = NormalizeSupportedImageMime(
                artworkResponse.Content.Headers.ContentType?.MediaType);
            if (actualMime.Length == 0 || !string.Equals(actualMime, expectedMime, StringComparison.Ordinal))
            {
                return AssetFetchResult<ArtistArtworkInfo>.Failure(LoadingStatusIcon.Error);
            }

            var data = await ReadBoundedWithDeadlineAsync(
                artworkResponse.Content,
                MaxArtworkBytes,
                cancellationToken);
            var decoded = ImageArtworkLoader.Load(data, cancellationToken).Preview;
            if (decoded.PixelWidth > MaxArtworkDimension
                || decoded.PixelHeight > MaxArtworkDimension
                || (long)decoded.PixelWidth * decoded.PixelHeight > MaxArtworkPixels)
            {
                return AssetFetchResult<ArtistArtworkInfo>.Failure(LoadingStatusIcon.Error);
            }

            var result = new ArtistArtworkInfo(
                normalizedArtistId,
                data,
                sourcePage.AbsoluteUri,
                ReadMetadataText(imageInfo.ExtMetadata ?? [], "Artist", "Credit", 200),
                ReadMetadataText(imageInfo.ExtMetadata ?? [], "LicenseShortName", null, 80),
                ReadHttpsUrl(imageInfo.ExtMetadata ?? [], "LicenseUrl"),
                string.Empty,
                decoded.PixelWidth,
                decoded.PixelHeight);

            CachePrimaryPhoto(normalizedArtistId, result);
            WriteCachedCommonsPhoto(result, DefaultPreviewWidth);
            if (!hasCommonsPage && wikidataEntityId.Length > 0)
            {
                _assetCache?.SetIndexJson(
                    AssetCacheCategory.ArtistPhotos,
                    BuildPrimaryIndexKey(normalizedArtistId, wikidataEntityId),
                    new CachedArtistPrimaryIndex(result.SourcePageUrl),
                    AssetCacheService.ArtistPhotoTtl);
            }

            return AssetFetchResult<ArtistArtworkInfo>.Success(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsOptionalFailure(ex))
        {
            return AssetFetchResult<ArtistArtworkInfo>.Failure(LoadingFailureClassifier.ClassifyException(ex));
        }
    }

    /// <summary>
    /// Resolves up to <paramref name="maxPhotos"/> trusted Commons photos for an artist,
    /// combining MusicBrainz image relations, Wikidata P18 claims, and (when available)
    /// filtered raster photos from the artist's Wikimedia Commons category.
    /// </summary>
    public async Task<IReadOnlyList<ArtistArtworkInfo>> FetchGalleryAsync(
        string artistId,
        IReadOnlyList<string> imagePageUrls,
        string wikidataUrl,
        string? commonsCategory = null,
        IReadOnlyList<string>? wikidataImagePageUrls = null,
        int maxPhotos = MaxGalleryPhotos,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        var normalizedArtistId = artistId?.Trim() ?? string.Empty;
        var limit = Math.Clamp(maxPhotos, 1, MaxGalleryPhotos);
        if (normalizedArtistId.Length == 0 || normalizedArtistId.Length > 128)
        {
            return [];
        }

        lock (_cacheSync)
        {
            if (_galleryCache.TryGetValue(normalizedArtistId, out var cached))
            {
                return cached;
            }
        }

        if (_assetCache is { IsEnabled: true })
        {
            var galleryIndex = _assetCache.TryGetIndexJson<CachedArtistGalleryIndex>(
                AssetCacheCategory.ArtistPhotos,
                BuildGalleryIndexKey(normalizedArtistId, limit));
            if (galleryIndex is { SourcePageUrls.Count: > 0 })
            {
                var hydrated = new List<ArtistArtworkInfo>(galleryIndex.SourcePageUrls.Count);
                var allFound = true;
                foreach (var url in galleryIndex.SourcePageUrls)
                {
                    var photo = TryReadCachedCommonsPhoto(
                        normalizedArtistId,
                        url,
                        DefaultPreviewWidth,
                        cancellationToken);
                    if (photo is null)
                    {
                        allFound = false;
                        break;
                    }

                    hydrated.Add(photo);
                }

                if (allFound && hydrated.Count > 0)
                {
                    var frozenCached = hydrated.ToArray();
                    CacheGallery(normalizedArtistId, frozenCached);
                    return frozenCached;
                }
            }
        }

        try
        {
            var candidates = new List<(Uri SourcePage, string FileTitle)>();
            var seenFileTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddCandidatePage(string? pageUrl)
            {
                if (candidates.Count >= limit)
                {
                    return;
                }

                if (TryParseCommonsFilePage(pageUrl, out var sourcePage, out var fileTitle)
                    && seenFileTitles.Add(NormalizeFileTitleKey(fileTitle)))
                {
                    candidates.Add((sourcePage, fileTitle));
                }
            }

            foreach (var url in imagePageUrls ?? [])
            {
                AddCandidatePage(url);
            }

            if (wikidataImagePageUrls is { Count: > 0 })
            {
                foreach (var url in wikidataImagePageUrls)
                {
                    AddCandidatePage(url);
                }
            }
            else if (candidates.Count < limit)
            {
                var entityId = ParseWikidataEntityId(wikidataUrl);
                if (entityId.Length > 0)
                {
                    foreach (var url in await ResolveWikidataImagePagesAsync(entityId, cancellationToken))
                    {
                        AddCandidatePage(url);
                    }
                }
            }

            ArtistArtworkInfo? cachedPrimary = null;
            lock (_cacheSync)
            {
                _cache.TryGetValue(normalizedArtistId, out cachedPrimary);
            }

            var results = new List<ArtistArtworkInfo>();
            var seenSourcePages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (sourcePage, fileTitle) in candidates)
            {
                if (results.Count >= limit)
                {
                    break;
                }

                if (cachedPrimary is not null
                    && string.Equals(cachedPrimary.SourcePageUrl, sourcePage.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
                {
                    if (seenSourcePages.Add(cachedPrimary.SourcePageUrl))
                    {
                        results.Add(cachedPrimary);
                    }
                    continue;
                }

                var fetched = await FetchSingleCommonsFileAsync(
                    normalizedArtistId,
                    sourcePage,
                    fileTitle,
                    DefaultPreviewWidth,
                    cancellationToken);
                if (fetched is not null && seenSourcePages.Add(fetched.SourcePageUrl))
                {
                    results.Add(fetched);
                }
            }

            var trimmedCategory = commonsCategory?.Trim() ?? string.Empty;
            if (results.Count < limit && IsSafeCommonsCategoryName(trimmedCategory))
            {
                var categoryPhotos = await FetchCommonsCategoryPhotosAsync(
                    normalizedArtistId,
                    trimmedCategory,
                    seenFileTitles,
                    limit - results.Count,
                    cancellationToken);
                foreach (var photo in categoryPhotos)
                {
                    if (results.Count >= limit)
                    {
                        break;
                    }

                    if (seenSourcePages.Add(photo.SourcePageUrl))
                    {
                        results.Add(photo);
                    }
                }
            }

            var frozen = results.ToArray();
            if (frozen.Length > 0)
            {
                CacheGallery(normalizedArtistId, frozen);
                _assetCache?.SetIndexJson(
                    AssetCacheCategory.ArtistPhotos,
                    BuildGalleryIndexKey(normalizedArtistId, limit),
                    new CachedArtistGalleryIndex(frozen.Select(static p => p.SourcePageUrl).ToArray()),
                    AssetCacheService.ArtistPhotoTtl);
            }

            return frozen;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsOptionalFailure(ex))
        {
            return [];
        }
    }

    /// <summary>
    /// Downloads a larger thumbnail (e.g. 1024px) for a trusted Wikimedia Commons file page
    /// to sharpen the dedicated photo preview panel.
    /// </summary>
    public async Task<byte[]?> FetchLargePreviewAsync(
        string sourcePageUrl,
        int width = LargePreviewWidth,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryParseCommonsFilePage(sourcePageUrl, out var sourcePage, out var fileTitle))
        {
            return null;
        }

        var clampedWidth = Math.Clamp(width, 512, 1600);
        var cacheKey = $"{sourcePage.AbsoluteUri}|{clampedWidth}";
        lock (_cacheSync)
        {
            if (_largePreviewCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }
        }

        try
        {
            var fetched = await FetchSingleCommonsFileAsync(
                "preview",
                sourcePage,
                fileTitle,
                clampedWidth,
                cancellationToken);
            if (fetched is null)
            {
                return null;
            }

            lock (_cacheSync)
            {
                if (_largePreviewCache.TryGetValue(cacheKey, out var previous))
                {
                    _cachedLargePreviewBytes -= previous.LongLength;
                }
                else
                {
                    _largePreviewCacheOrder.Enqueue(cacheKey);
                }

                _largePreviewCache[cacheKey] = fetched.Data;
                _cachedLargePreviewBytes += fetched.Data.LongLength;
                while ((_largePreviewCache.Count > MaxCachedLargePreviewEntries
                        || _cachedLargePreviewBytes > MaxCachedLargePreviewBytes)
                       && _largePreviewCacheOrder.TryDequeue(out var oldest))
                {
                    if (_largePreviewCache.Remove(oldest, out var evicted))
                    {
                        _cachedLargePreviewBytes -= evicted.LongLength;
                    }
                }
            }

            return fetched.Data;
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
    /// Returns the canonical item ID (e.g. <c>Q42</c>) from an HTTPS
    /// <c>www.wikidata.org/wiki/Q…</c> or <c>/entity/Q…</c> URL, or an empty string.
    /// </summary>
    internal static string ParseWikidataEntityId(string? value)
    {
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !string.Equals(uri.IdnHost, WikidataHost, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        var path = uri.AbsolutePath;
        var id = path.StartsWith("/wiki/", StringComparison.Ordinal) ? path["/wiki/".Length..]
            : path.StartsWith("/entity/", StringComparison.Ordinal) ? path["/entity/".Length..]
            : string.Empty;
        return WikidataItemIdPattern.IsMatch(id) ? id : string.Empty;
    }

    /// <summary>
    /// Picks the Commons file named by a <c>wbgetclaims</c> P18 response, preferring
    /// preferred-rank statements and skipping deprecated ones, and returns its
    /// Commons file page URL (empty when none is usable).
    /// </summary>
    internal static string SelectWikidataImagePageUrl(byte[] claimsJson)
    {
        return SelectWikidataImagePageUrls(claimsJson).FirstOrDefault() ?? string.Empty;
    }

    internal static IReadOnlyList<string> SelectWikidataImagePageUrls(byte[] claimsJson)
    {
        var payload = JsonSerializer.Deserialize<WikidataClaimsResponse>(claimsJson);
        return SelectWikidataImagePageUrlsFromClaims(payload?.Claims);
    }

    internal static IReadOnlyList<string> SelectWikidataImagePageUrlsFromClaims(
        Dictionary<string, List<WikidataStatement?>>? claims)
    {
        var statements = claims?.GetValueOrDefault("P18") ?? [];
        return statements
            .Where(statement => statement is not null
                                && !string.Equals(statement.Rank, "deprecated", StringComparison.OrdinalIgnoreCase)
                                && string.Equals(statement.MainSnak?.SnakType, "value", StringComparison.Ordinal)
                                && statement.MainSnak?.DataValue?.Value.ValueKind == JsonValueKind.String)
            .OrderByDescending(statement => string.Equals(statement!.Rank, "preferred", StringComparison.OrdinalIgnoreCase))
            .Select(statement => statement!.MainSnak!.DataValue!.Value.GetString()?.Trim() ?? string.Empty)
            .Where(IsSafeCommonsFileName)
            .Select(fileName => "https://commons.wikimedia.org/wiki/File:" + Uri.EscapeDataString(fileName.Replace(' ', '_')))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal static bool IsSafeCommonsCategoryName(string? categoryName)
    {
        var trimmed = categoryName?.Trim() ?? string.Empty;
        return trimmed.Length is > 0 and <= 240
               && !trimmed.Any(character => char.IsControl(character) || UnsafeCommonsFileNameCharacters.Contains(character));
    }

    internal static bool IsLikelyArtistCategoryPhoto(
        string? fileTitle,
        string? mime,
        int width,
        int height)
    {
        var normalizedMime = NormalizeSupportedImageMime(mime);
        if (normalizedMime is not ("image/jpeg" or "image/png"))
        {
            return false;
        }

        if (width < 180 || height < 160
            || Math.Max(width, height) < 240
            || width > MaxArtworkDimension || height > MaxArtworkDimension
            || (long)width * height > MaxArtworkPixels)
        {
            return false;
        }

        var aspect = (double)width / height;
        if (aspect < 0.42 || aspect > 2.5)
        {
            return false;
        }

        var title = (fileTitle ?? string.Empty).Trim().ToLowerInvariant().Replace(' ', '_');
        if (title.Length == 0
            || title.EndsWith(".svg", StringComparison.Ordinal)
            || title.EndsWith(".pdf", StringComparison.Ordinal)
            || title.EndsWith(".gif", StringComparison.Ordinal)
            || title.EndsWith(".ogg", StringComparison.Ordinal)
            || title.EndsWith(".ogv", StringComparison.Ordinal)
            || title.EndsWith(".webm", StringComparison.Ordinal)
            || title.EndsWith(".djvu", StringComparison.Ordinal))
        {
            return false;
        }

        return !ExcludedCategoryPhotoTokens.Any(token => title.Contains(token, StringComparison.Ordinal));
    }

    private static bool IsSafeCommonsFileName(string fileName)
    {
        return fileName.Length is > 0 and <= 384
               && !fileName.Any(character => char.IsControl(character) || UnsafeCommonsFileNameCharacters.Contains(character));
    }

    private async Task<AssetFetchResult<string>> ResolveWikidataImagePageWithOutcomeAsync(
        string entityId,
        CancellationToken cancellationToken)
    {
        var claimsUri = new Uri(
            $"https://{WikidataHost}/w/api.php?action=wbgetclaims&format=json&property=P18&entity={entityId}");
        using var response = await SendWithRetriesAsync(
            claimsUri,
            RequestKind.Wikidata,
            "application/json",
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return AssetFetchResult<string>.Failure(
                LoadingFailureClassifier.ClassifyHttpStatus(response.StatusCode));
        }

        if (!IsJsonContentType(response.Content.Headers.ContentType?.MediaType))
        {
            return AssetFetchResult<string>.Failure(LoadingStatusIcon.Error);
        }

        var claimsBytes = await ReadBoundedWithDeadlineAsync(
            response.Content,
            MaxMetadataBytes,
            cancellationToken);
        var url = SelectWikidataImagePageUrls(claimsBytes).FirstOrDefault() ?? string.Empty;
        return url.Length > 0
            ? AssetFetchResult<string>.Success(url)
            : AssetFetchResult<string>.Empty;
    }

    private async Task<IReadOnlyList<string>> ResolveWikidataImagePagesAsync(
        string entityId,
        CancellationToken cancellationToken)
    {
        var claimsUri = new Uri(
            $"https://{WikidataHost}/w/api.php?action=wbgetclaims&format=json&property=P18&entity={entityId}");
        using var response = await SendWithRetriesAsync(
            claimsUri,
            RequestKind.Wikidata,
            "application/json",
            cancellationToken);
        if (!response.IsSuccessStatusCode
            || !IsJsonContentType(response.Content.Headers.ContentType?.MediaType))
        {
            return [];
        }

        var claimsBytes = await ReadBoundedWithDeadlineAsync(
            response.Content,
            MaxMetadataBytes,
            cancellationToken);
        return SelectWikidataImagePageUrls(claimsBytes);
    }

    private async Task<ArtistArtworkInfo?> FetchSingleCommonsFileAsync(
        string artistId,
        Uri sourcePage,
        string fileTitle,
        int width,
        CancellationToken cancellationToken)
    {
        var cached = TryReadCachedCommonsPhoto(artistId, sourcePage.AbsoluteUri, width, cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        var metadataUri = BuildMetadataUri(fileTitle, width);
        using var metadataResponse = await SendWithRetriesAsync(
            metadataUri,
            RequestKind.Metadata,
            "application/json",
            cancellationToken);
        if (!metadataResponse.IsSuccessStatusCode
            || !IsJsonContentType(metadataResponse.Content.Headers.ContentType?.MediaType))
        {
            return null;
        }

        var metadataBytes = await ReadBoundedWithDeadlineAsync(
            metadataResponse.Content,
            MaxMetadataBytes,
            cancellationToken);
        var payload = JsonSerializer.Deserialize<CommonsResponse>(metadataBytes);
        var imageInfo = (payload?.Query?.Pages ?? [])
            .SelectMany(page => page.ImageInfo ?? [])
            .FirstOrDefault();
        if (imageInfo is null)
        {
            return null;
        }

        var downloaded = await DownloadCommonsImageAsync(artistId, sourcePage, imageInfo, cancellationToken);
        if (downloaded is not null)
        {
            WriteCachedCommonsPhoto(downloaded, width);
        }

        return downloaded;
    }

    private async Task<IReadOnlyList<ArtistArtworkInfo>> FetchCommonsCategoryPhotosAsync(
        string artistId,
        string categoryName,
        HashSet<string> seenFileTitles,
        int maxCount,
        CancellationToken cancellationToken)
    {
        if (maxCount <= 0)
        {
            return [];
        }

        var categoryUri = BuildCategoryPhotosUri(categoryName);
        using var response = await SendWithRetriesAsync(
            categoryUri,
            RequestKind.Metadata,
            "application/json",
            cancellationToken);
        if (!response.IsSuccessStatusCode
            || !IsJsonContentType(response.Content.Headers.ContentType?.MediaType))
        {
            return [];
        }

        var metadataBytes = await ReadBoundedWithDeadlineAsync(
            response.Content,
            MaxMetadataBytes,
            cancellationToken);
        var payload = JsonSerializer.Deserialize<CommonsResponse>(metadataBytes);
        var pages = payload?.Query?.Pages ?? [];
        var photos = new List<ArtistArtworkInfo>();

        foreach (var page in pages)
        {
            if (photos.Count >= maxCount)
            {
                break;
            }

            var rawTitle = page.Title?.Trim() ?? string.Empty;
            if (!rawTitle.StartsWith("File:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fileName = rawTitle["File:".Length..].Trim();
            if (!IsSafeCommonsFileName(fileName)
                || !seenFileTitles.Add(NormalizeFileTitleKey(rawTitle)))
            {
                continue;
            }

            var imageInfo = page.ImageInfo?.FirstOrDefault();
            if (imageInfo is null
                || !IsLikelyArtistCategoryPhoto(
                    fileName,
                    imageInfo.Mime ?? imageInfo.ThumbMime,
                    imageInfo.ThumbWidth ?? 0,
                    imageInfo.ThumbHeight ?? 0))
            {
                continue;
            }

            var sourcePageUrl = "https://commons.wikimedia.org/wiki/File:" + Uri.EscapeDataString(fileName.Replace(' ', '_'));
            if (!TryParseCommonsFilePage(sourcePageUrl, out var sourcePage, out _))
            {
                continue;
            }

            var downloaded = TryReadCachedCommonsPhoto(artistId, sourcePage.AbsoluteUri, DefaultPreviewWidth, cancellationToken);
            if (downloaded is null)
            {
                downloaded = await DownloadCommonsImageAsync(artistId, sourcePage, imageInfo, cancellationToken);
                if (downloaded is not null)
                {
                    WriteCachedCommonsPhoto(downloaded, DefaultPreviewWidth);
                }
            }

            if (downloaded is not null)
            {
                photos.Add(downloaded);
            }
        }

        return photos;
    }

    private async Task<ArtistArtworkInfo?> DownloadCommonsImageAsync(
        string artistId,
        Uri sourcePage,
        CommonsImageInfo imageInfo,
        CancellationToken cancellationToken)
    {
        if (imageInfo.ThumbWidth is not > 0
            || imageInfo.ThumbHeight is not > 0
            || imageInfo.ThumbWidth > MaxArtworkDimension
            || imageInfo.ThumbHeight > MaxArtworkDimension
            || (long)imageInfo.ThumbWidth.Value * imageInfo.ThumbHeight.Value > MaxArtworkPixels
            || !TryNormalizeUploadUri(imageInfo.ThumbUrl, out var artworkUri))
        {
            return null;
        }

        var expectedMime = NormalizeSupportedImageMime(imageInfo.ThumbMime ?? imageInfo.Mime);
        if (expectedMime.Length == 0)
        {
            return null;
        }

        using var artworkResponse = await SendWithRetriesAsync(
            artworkUri,
            RequestKind.Artwork,
            "image/*",
            cancellationToken);
        if (!artworkResponse.IsSuccessStatusCode)
        {
            return null;
        }

        var actualMime = NormalizeSupportedImageMime(
            artworkResponse.Content.Headers.ContentType?.MediaType);
        if (actualMime.Length == 0 || !string.Equals(actualMime, expectedMime, StringComparison.Ordinal))
        {
            return null;
        }

        var data = await ReadBoundedWithDeadlineAsync(
            artworkResponse.Content,
            MaxArtworkBytes,
            cancellationToken);
        var decoded = ImageArtworkLoader.Load(data, cancellationToken).Preview;
        if (decoded.PixelWidth > MaxArtworkDimension
            || decoded.PixelHeight > MaxArtworkDimension
            || (long)decoded.PixelWidth * decoded.PixelHeight > MaxArtworkPixels)
        {
            return null;
        }

        return new ArtistArtworkInfo(
            artistId,
            data,
            sourcePage.AbsoluteUri,
            ReadMetadataText(imageInfo.ExtMetadata ?? [], "Artist", "Credit", 200),
            ReadMetadataText(imageInfo.ExtMetadata ?? [], "LicenseShortName", null, 80),
            ReadHttpsUrl(imageInfo.ExtMetadata ?? [], "LicenseUrl"),
            string.Empty,
            decoded.PixelWidth,
            decoded.PixelHeight);
    }

    private void CacheGallery(string artistId, IReadOnlyList<ArtistArtworkInfo> photos)
    {
        var bytes = photos.Sum(photo => photo.Data.LongLength);
        lock (_cacheSync)
        {
            if (_galleryCache.TryGetValue(artistId, out var previous))
            {
                _cachedGalleryBytes -= previous.Sum(photo => photo.Data.LongLength);
            }
            else
            {
                _galleryCacheOrder.Enqueue(artistId);
            }

            _galleryCache[artistId] = photos;
            _cachedGalleryBytes += bytes;
            while ((_galleryCache.Count > MaxCachedGalleryEntries
                    || _cachedGalleryBytes > MaxCachedGalleryBytes)
                   && _galleryCacheOrder.TryDequeue(out var oldest))
            {
                if (_galleryCache.Remove(oldest, out var evicted))
                {
                    _cachedGalleryBytes -= evicted.Sum(photo => photo.Data.LongLength);
                }
            }
        }
    }

    private void CachePrimaryPhoto(string artistId, ArtistArtworkInfo result)
    {
        lock (_cacheSync)
        {
            if (_cache.TryGetValue(artistId, out var previous))
            {
                _cachedArtworkBytes -= previous.Data.LongLength;
            }
            else
            {
                _cacheOrder.Enqueue(artistId);
            }

            _cache[artistId] = result;
            _cachedArtworkBytes += result.Data.LongLength;
            while ((_cache.Count > MaxCachedArtworkEntries
                    || _cachedArtworkBytes > MaxCachedArtworkBytes)
                   && _cacheOrder.TryDequeue(out var oldestArtistId))
            {
                if (_cache.Remove(oldestArtistId, out var evicted))
                {
                    _cachedArtworkBytes -= evicted.Data.LongLength;
                }
            }
        }
    }

    private ArtistArtworkInfo? TryReadCachedCommonsPhoto(
        string artistId,
        string sourcePageUrl,
        int width,
        CancellationToken cancellationToken)
    {
        if (_assetCache is not { IsEnabled: true }
            || !TryParseCommonsFilePage(sourcePageUrl, out var canonicalPage, out _))
        {
            return null;
        }

        var entry = _assetCache.TryGetBinary<CachedArtistPhotoMetadata>(
            AssetCacheCategory.ArtistPhotos,
            BuildPhotoDiskKey(canonicalPage.AbsoluteUri, width),
            MaxArtworkBytes);
        if (entry is null)
        {
            return null;
        }

        var meta = entry.Metadata;
        if (!TryParseCommonsFilePage(meta.SourcePageUrl, out var verifiedPage, out _))
        {
            return null;
        }

        var licenseUrl = !string.IsNullOrWhiteSpace(meta.LicenseUrl)
            && MusicInfoLinks.TryNormalizeExternalUri(meta.LicenseUrl, out var validLicense)
            ? validLicense.AbsoluteUri
            : string.Empty;

        try
        {
            var decoded = ImageArtworkLoader.Load(entry.Data, cancellationToken).Preview;
            if (decoded.PixelWidth > MaxArtworkDimension
                || decoded.PixelHeight > MaxArtworkDimension
                || (long)decoded.PixelWidth * decoded.PixelHeight > MaxArtworkPixels)
            {
                return null;
            }

            return new ArtistArtworkInfo(
                artistId,
                entry.Data,
                verifiedPage.AbsoluteUri,
                meta.Attribution ?? string.Empty,
                meta.LicenseName ?? string.Empty,
                licenseUrl,
                string.Empty,
                decoded.PixelWidth,
                decoded.PixelHeight);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private void WriteCachedCommonsPhoto(ArtistArtworkInfo photo, int width)
    {
        if (_assetCache is not { IsEnabled: true }
            || photo.Data is not { Length: > 0 }
            || !TryParseCommonsFilePage(photo.SourcePageUrl, out var canonicalPage, out _))
        {
            return;
        }

        var metadata = new CachedArtistPhotoMetadata(
            canonicalPage.AbsoluteUri,
            photo.Attribution,
            photo.LicenseName,
            photo.LicenseUrl,
            photo.PixelWidth,
            photo.PixelHeight);
        _assetCache.SetBinary(
            AssetCacheCategory.ArtistPhotos,
            BuildPhotoDiskKey(canonicalPage.AbsoluteUri, width),
            photo.Data,
            metadata,
            AssetCacheService.ArtistPhotoTtl);
    }

    private static string BuildPhotoDiskKey(string sourcePageUrl, int width) =>
        $"commons-photo:{sourcePageUrl}|{width}";

    private static string BuildPrimaryIndexKey(string artistId, string wikidataEntityId) =>
        $"artist-primary:{artistId.ToLowerInvariant()}|{wikidataEntityId}";

    private static string BuildGalleryIndexKey(string artistId, int limit) =>
        $"artist-gallery:{artistId.ToLowerInvariant()}|{limit}";

    private static string NormalizeFileTitleKey(string fileTitle) =>
        fileTitle.Trim().Replace('_', ' ');

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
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
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    private async Task<HttpResponseMessage> SendWithRetriesAsync(
        Uri uri,
        RequestKind kind,
        string accept,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                using var attemptCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attemptCancellation.CancelAfter(AttemptTimeout);
                response = await SendOnceAsync(uri, kind, accept, attemptCancellation.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < MaxAttempts && IsTransientTransportFailure(ex))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200 * attempt), cancellationToken);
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

    private async Task<HttpResponseMessage> SendOnceAsync(
        Uri uri,
        RequestKind kind,
        string accept,
        CancellationToken cancellationToken)
    {
        var current = NormalizeRequestUri(uri, kind);
        for (var redirectCount = 0; redirectCount <= MaxRedirects; redirectCount++)
        {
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
                throw new InvalidDataException("The artist image service returned an invalid redirect.");
            }

            var redirected = location.IsAbsoluteUri ? location : new Uri(current, location);
            current = NormalizeRequestUri(redirected, kind);
        }

        throw new InvalidDataException("The artist image service returned too many redirects.");
    }

    private static Uri NormalizeRequestUri(Uri uri, RequestKind kind)
    {
        if (!uri.IsAbsoluteUri
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidDataException("The artist image service returned an invalid address.");
        }

        var expectedHost = kind switch
        {
            RequestKind.Metadata => "commons.wikimedia.org",
            RequestKind.Wikidata => WikidataHost,
            _ => "upload.wikimedia.org"
        };
        // Commons now serves imageinfo thumbnails from thumb.wikimedia.org; older
        // responses and redirects still use upload.wikimedia.org.
        var isTrustedHost = string.Equals(uri.IdnHost, expectedHost, StringComparison.OrdinalIgnoreCase)
                            || (kind == RequestKind.Artwork
                                && string.Equals(uri.IdnHost, "thumb.wikimedia.org", StringComparison.OrdinalIgnoreCase));
        if (!isTrustedHost)
        {
            throw new InvalidDataException("The artist image service returned an untrusted address.");
        }

        return uri;
    }

    private static bool TryParseCommonsFilePage(
        string? value,
        out Uri pageUri,
        out string fileTitle)
    {
        pageUri = null!;
        fileTitle = string.Empty;
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var candidate)
            || candidate.Scheme != Uri.UriSchemeHttps
            || !candidate.IsDefaultPort
            || !string.IsNullOrEmpty(candidate.UserInfo)
            || !string.IsNullOrEmpty(candidate.Query)
            || !string.IsNullOrEmpty(candidate.Fragment)
            || !string.Equals(candidate.IdnHost, "commons.wikimedia.org", StringComparison.OrdinalIgnoreCase)
            || !candidate.AbsolutePath.StartsWith("/wiki/File:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string fileName;
        try
        {
            fileName = Uri.UnescapeDataString(candidate.AbsolutePath["/wiki/File:".Length..]).Trim();
        }
        catch (UriFormatException)
        {
            return false;
        }

        if (fileName.Length is 0 or > 384
            || fileName.Any(character => char.IsControl(character)))
        {
            return false;
        }

        pageUri = new Uri(candidate.GetLeftPart(UriPartial.Path));
        fileTitle = "File:" + fileName;
        return true;
    }

    private static bool TryNormalizeUploadUri(string? value, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var candidate))
        {
            return false;
        }

        try
        {
            uri = NormalizeRequestUri(candidate, RequestKind.Artwork);
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private static Uri BuildMetadataUri(string fileTitle, int width = DefaultPreviewWidth)
    {
        var query = string.Join(
            '&',
            "action=query",
            "format=json",
            "formatversion=2",
            "redirects=1",
            "prop=imageinfo",
            "iiprop=url%7Csize%7Cmime%7Cextmetadata",
            $"iiurlwidth={width}",
            "iiextmetadatafilter=Artist%7CCredit%7CLicenseShortName%7CLicenseUrl%7CAttributionRequired",
            "titles=" + Uri.EscapeDataString(fileTitle));
        return new Uri("https://commons.wikimedia.org/w/api.php?" + query);
    }

    private static Uri BuildCategoryPhotosUri(string categoryName)
    {
        var query = string.Join(
            '&',
            "action=query",
            "format=json",
            "formatversion=2",
            "generator=categorymembers",
            "gcmtype=file",
            "gcmlimit=24",
            "gcmtitle=" + Uri.EscapeDataString("Category:" + categoryName.Trim()),
            "prop=imageinfo",
            "iiprop=url%7Csize%7Cmime%7Cextmetadata",
            $"iiurlwidth={DefaultPreviewWidth}",
            "iiextmetadatafilter=Artist%7CCredit%7CLicenseShortName%7CLicenseUrl%7CAttributionRequired");
        return new Uri("https://commons.wikimedia.org/w/api.php?" + query);
    }

    private static async Task<byte[]> ReadBoundedAsync(
        HttpContent content,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is long contentLength && contentLength > maximumBytes)
        {
            throw new InvalidDataException("The artist image response is too large.");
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

            if (output.Length + read > maximumBytes)
            {
                throw new InvalidDataException("The artist image response is too large.");
            }

            output.Write(buffer, 0, read);
        }

        return output.ToArray();
    }

    private static async Task<byte[]> ReadBoundedWithDeadlineAsync(
        HttpContent content,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(AttemptTimeout);
        try
        {
            return await ReadBoundedAsync(content, maximumBytes, deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The artist image response took too long.");
        }
    }

    private static string ReadMetadataText(
        IReadOnlyDictionary<string, CommonsMetadataValue> metadata,
        string primaryKey,
        string? fallbackKey,
        int maximumLength)
    {
        var raw = metadata.GetValueOrDefault(primaryKey)?.Value;
        if (string.IsNullOrWhiteSpace(raw) && fallbackKey is not null)
        {
            raw = metadata.GetValueOrDefault(fallbackKey)?.Value;
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var withoutTags = HtmlTagPattern.Replace(raw, " ");
        var decoded = WebUtility.HtmlDecode(withoutTags);
        var compact = string.Join(' ', decoded.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return compact.Length <= maximumLength
            ? compact
            : compact[..maximumLength].TrimEnd() + "…";
    }

    private static string ReadHttpsUrl(
        IReadOnlyDictionary<string, CommonsMetadataValue> metadata,
        string key)
    {
        var value = metadata.GetValueOrDefault(key)?.Value?.Trim();
        return value is not null
               && value.Length <= 512
               && Uri.TryCreate(value, UriKind.Absolute, out var uri)
               && uri.Scheme == Uri.UriSchemeHttps
               && uri.IsDefaultPort
               && string.IsNullOrEmpty(uri.UserInfo)
            ? uri.AbsoluteUri
            : string.Empty;
    }

    private static string NormalizeSupportedImageMime(string? mime)
    {
        return mime?.Trim().ToLowerInvariant() switch
        {
            "image/jpeg" or "image/jpg" or "image/pjpeg" => "image/jpeg",
            "image/png" or "image/x-png" => "image/png",
            "image/gif" => "image/gif",
            "image/bmp" or "image/x-ms-bmp" => "image/bmp",
            "image/tiff" => "image/tiff",
            _ => string.Empty
        };
    }

    private static bool IsJsonContentType(string? mime)
    {
        return string.Equals(mime, "application/json", StringComparison.OrdinalIgnoreCase)
               || mime?.EndsWith("+json", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static bool IsOptionalFailure(Exception exception)
    {
        return exception is HttpRequestException
            or IOException
            or InvalidDataException
            or JsonException
            or NotSupportedException
            or RegexMatchTimeoutException
            or TaskCanceledException
            or TimeoutException;
    }

    private static bool IsTransientTransportFailure(Exception exception)
    {
        return exception is HttpRequestException
            or IOException
            or TaskCanceledException
            or TimeoutException;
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

    private static TimeSpan? GetRetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        TimeSpan? delay = retryAfter?.Delta;
        if (delay is null && retryAfter?.Date is { } date)
        {
            delay = date - DateTimeOffset.UtcNow;
        }

        delay ??= TimeSpan.FromMilliseconds(200 * attempt);
        if (delay < TimeSpan.Zero)
        {
            delay = TimeSpan.Zero;
        }

        return delay <= MaxRetryDelay ? delay : null;
    }

    private static bool IsRedirect(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;
    }

    private enum RequestKind
    {
        Metadata,
        Wikidata,
        Artwork
    }

    private sealed class WikidataClaimsResponse
    {
        [JsonPropertyName("claims")]
        public Dictionary<string, List<WikidataStatement?>>? Claims { get; init; }
    }

    internal sealed class WikidataStatement
    {
        [JsonPropertyName("rank")]
        public string? Rank { get; init; }

        [JsonPropertyName("mainsnak")]
        public WikidataSnak? MainSnak { get; init; }
    }

    internal sealed class WikidataSnak
    {
        [JsonPropertyName("snaktype")]
        public string? SnakType { get; init; }

        [JsonPropertyName("datavalue")]
        public WikidataDataValue? DataValue { get; init; }
    }

    internal sealed class WikidataDataValue
    {
        [JsonPropertyName("value")]
        public JsonElement Value { get; init; }
    }

    private sealed class CommonsResponse
    {
        [JsonPropertyName("query")]
        public CommonsQuery? Query { get; init; }
    }

    private sealed class CommonsQuery
    {
        [JsonPropertyName("pages")]
        public List<CommonsPage>? Pages { get; init; } = [];
    }

    private sealed class CommonsPage
    {
        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("imageinfo")]
        public List<CommonsImageInfo>? ImageInfo { get; init; } = [];
    }

    private sealed class CommonsImageInfo
    {
        [JsonPropertyName("thumburl")]
        public string? ThumbUrl { get; init; }

        [JsonPropertyName("thumbwidth")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int? ThumbWidth { get; init; }

        [JsonPropertyName("thumbheight")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int? ThumbHeight { get; init; }

        [JsonPropertyName("mime")]
        public string? Mime { get; init; }

        [JsonPropertyName("thumbmime")]
        public string? ThumbMime { get; init; }

        [JsonPropertyName("extmetadata")]
        public Dictionary<string, CommonsMetadataValue>? ExtMetadata { get; init; }
            = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed record CachedArtistPhotoMetadata(
        string SourcePageUrl,
        string Attribution,
        string LicenseName,
        string LicenseUrl,
        int PixelWidth,
        int PixelHeight);

    private sealed record CachedArtistPrimaryIndex(string SourcePageUrl);

    private sealed record CachedArtistGalleryIndex(IReadOnlyList<string> SourcePageUrls);

    private sealed class CommonsMetadataValue
    {
        [JsonPropertyName("value")]
        public string? Value { get; init; }
    }
}
