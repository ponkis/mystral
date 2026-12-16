using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mystral.Configuration;
using Mystral.Models;

namespace Mystral.Services;

/// <summary>
/// Fetches free, read-only Wikipedia summaries and Wikidata entity metadata
/// (short descriptions, English sitelink, P18 images, and P373 Commons category)
/// strictly from Wikimedia hosts with bounded payload and redirect checks.
/// </summary>
public sealed class WikimediaSummaryService : IDisposable
{
    private const int MaxAttempts = 3;
    private const int MaxRedirects = 5;
    private const int MaxResponseBytes = 512 * 1024;
    private const int MaxCachedEntries = 48;
    private const int MaxExtractLength = 1600;
    private const string WikidataHost = "www.wikidata.org";
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(2);

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly AssetCacheService? _assetCache;
    private readonly object _cacheSync = new();
    private readonly Dictionary<string, WikimediaSummaryInfo?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _cacheOrder = new();
    private bool _disposed;

    public WikimediaSummaryService(AssetCacheService? assetCache = null)
        : this(CreateHttpClient(), ownsHttpClient: true, assetCache: assetCache)
    {
    }

    internal WikimediaSummaryService(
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
        }
    }

    private void AssetCache_CacheCleared(object? sender, AssetCacheClearedEventArgs e)
    {
        if (e.Contains(AssetCacheCategory.MusicInfo))
        {
            ClearMemoryCache();
        }
    }

    public async Task<WikimediaSummaryInfo?> FetchSummaryAsync(
        string? wikipediaUrl,
        string? wikidataUrl,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        var hasDirectWikipedia = MusicBrainzService.TryNormalizeWikipediaUrl(
            wikipediaUrl,
            out var normalizedWikipediaUrl,
            out var isDirectEnglish);
        var wikidataEntityId = ArtistArtworkService.ParseWikidataEntityId(wikidataUrl);
        if (!hasDirectWikipedia && wikidataEntityId.Length == 0)
        {
            return null;
        }

        var cacheKey = $"{normalizedWikipediaUrl}|{wikidataEntityId}";
        lock (_cacheSync)
        {
            if (_cache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }
        }

        var diskKey = $"wikimedia:{cacheKey}";
        var diskCached = _assetCache?.TryGetJson<WikimediaSummaryInfo>(AssetCacheCategory.MusicInfo, diskKey);
        if (diskCached is not null && IsValidCachedSummary(diskCached))
        {
            CacheResult(cacheKey, diskCached);
            return diskCached;
        }

        try
        {
            WikidataEntitySnapshot? wikidata = null;
            if (wikidataEntityId.Length > 0)
            {
                wikidata = await FetchWikidataEntityAsync(wikidataEntityId, cancellationToken);
            }

            var targetWikipediaUrl = isDirectEnglish
                ? normalizedWikipediaUrl
                : !string.IsNullOrWhiteSpace(wikidata?.EnglishWikipediaUrl)
                    ? wikidata!.EnglishWikipediaUrl
                    : normalizedWikipediaUrl;

            WikimediaSummaryInfo? result = null;
            if (targetWikipediaUrl.Length > 0)
            {
                result = await FetchWikipediaSummaryAsync(
                    targetWikipediaUrl,
                    wikidata?.CommonsCategory ?? string.Empty,
                    wikidata?.ImagePageUrls ?? [],
                    cancellationToken);
            }

            if (result is null && wikidata is not null
                && (wikidata.Description.Length > 0
                    || wikidata.CommonsCategory.Length > 0
                    || wikidata.ImagePageUrls.Count > 0))
            {
                result = new WikimediaSummaryInfo(
                    wikidata.Label,
                    wikidata.Description,
                    string.Empty,
                    $"https://{WikidataHost}/wiki/{wikidataEntityId}",
                    "Wikidata",
                    wikidata.CommonsCategory,
                    wikidata.ImagePageUrls);
            }

            CacheResult(cacheKey, result);
            if (result is not null)
            {
                _assetCache?.SetJson(
                    AssetCacheCategory.MusicInfo,
                    diskKey,
                    result,
                    AssetCacheService.MusicInfoTtl);
            }

            return result;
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

    internal static WikidataEntitySnapshot? ParseWikidataEntity(string entityId, byte[] jsonBytes)
    {
        var payload = JsonSerializer.Deserialize<WikidataEntitiesResponse>(jsonBytes);
        if (payload?.Entities is null
            || !payload.Entities.TryGetValue(entityId, out var entity)
            || entity is null)
        {
            return null;
        }

        var label = Clean(entity.Labels?.GetValueOrDefault("en")?.Value);
        var description = Clean(entity.Descriptions?.GetValueOrDefault("en")?.Value);
        var enWikiTitle = Clean(entity.Sitelinks?.GetValueOrDefault("enwiki")?.Title);
        var enWikiUrl = enWikiTitle.Length > 0 && !enWikiTitle.Any(char.IsControl)
            ? "https://en.wikipedia.org/wiki/" + Uri.EscapeDataString(enWikiTitle.Replace(' ', '_'))
            : string.Empty;
        if (enWikiUrl.Length > 0 && !MusicBrainzService.TryNormalizeWikipediaUrl(enWikiUrl, out enWikiUrl, out _))
        {
            enWikiUrl = string.Empty;
        }

        var imageUrls = ArtistArtworkService.SelectWikidataImagePageUrlsFromClaims(entity.Claims);
        var commonsCategory = SelectCommonsCategory(entity.Claims);

        return new WikidataEntitySnapshot(
            label,
            description,
            enWikiUrl,
            commonsCategory,
            imageUrls);
    }

    internal static WikimediaSummaryInfo? ParseWikipediaSummary(
        byte[] jsonBytes,
        string fallbackPageUrl,
        string commonsCategory,
        IReadOnlyList<string> wikidataImageUrls)
    {
        var payload = JsonSerializer.Deserialize<WikipediaSummaryResponse>(jsonBytes);
        if (payload is null
            || string.Equals(payload.Type, "disambiguation", StringComparison.OrdinalIgnoreCase)
            || string.Equals(payload.Type, "no-extract", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var extract = NormalizeExtract(payload.Extract);
        var description = Clean(payload.Description);
        var title = Clean(payload.Title);
        if (extract.Length == 0 && description.Length == 0)
        {
            return null;
        }

        var pageUrl = MusicBrainzService.TryNormalizeWikipediaUrl(
                payload.ContentUrls?.Desktop?.Page,
                out var canonicalPage,
                out _)
            ? canonicalPage
            : fallbackPageUrl;

        return new WikimediaSummaryInfo(
            title,
            description,
            extract,
            pageUrl,
            "Wikipedia",
            commonsCategory,
            wikidataImageUrls);
    }

    private async Task<WikidataEntitySnapshot?> FetchWikidataEntityAsync(
        string entityId,
        CancellationToken cancellationToken)
    {
        var uri = new Uri(
            $"https://{WikidataHost}/w/api.php?action=wbgetentities&format=json&props=claims%7Csitelinks%7Cdescriptions%7Clabels&languages=en&sitefilter=enwiki&ids={entityId}");
        using var response = await SendWithRetriesAsync(uri, RequestKind.Wikidata, cancellationToken);
        if (!response.IsSuccessStatusCode
            || !IsJsonContentType(response.Content.Headers.ContentType?.MediaType))
        {
            return null;
        }

        var bytes = await ReadBoundedWithDeadlineAsync(response.Content, MaxResponseBytes, cancellationToken);
        return ParseWikidataEntity(entityId, bytes);
    }

    private async Task<WikimediaSummaryInfo?> FetchWikipediaSummaryAsync(
        string wikipediaUrl,
        string commonsCategory,
        IReadOnlyList<string> wikidataImageUrls,
        CancellationToken cancellationToken)
    {
        if (!TryBuildWikipediaSummaryApiUri(wikipediaUrl, out var apiUri))
        {
            return null;
        }

        using var response = await SendWithRetriesAsync(apiUri, RequestKind.Wikipedia, cancellationToken);
        if (!response.IsSuccessStatusCode
            || !IsJsonContentType(response.Content.Headers.ContentType?.MediaType))
        {
            return null;
        }

        var bytes = await ReadBoundedWithDeadlineAsync(response.Content, MaxResponseBytes, cancellationToken);
        return ParseWikipediaSummary(bytes, wikipediaUrl, commonsCategory, wikidataImageUrls);
    }

    internal static bool TryBuildWikipediaSummaryApiUri(string wikipediaUrl, out Uri apiUri)
    {
        apiUri = null!;
        if (!MusicBrainzService.TryNormalizeWikipediaUrl(wikipediaUrl, out var normalized, out _)
            || !Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var rawTitle = uri.AbsolutePath["/wiki/".Length..];
        string decodedTitle;
        try
        {
            decodedTitle = Uri.UnescapeDataString(rawTitle).Trim();
        }
        catch (UriFormatException)
        {
            return false;
        }

        if (decodedTitle.Length is 0 or > 300 || decodedTitle.Any(char.IsControl))
        {
            return false;
        }

        apiUri = new Uri(
            $"https://{uri.IdnHost}/api/rest_v1/page/summary/{Uri.EscapeDataString(decodedTitle.Replace(' ', '_'))}");
        return true;
    }

    private static string SelectCommonsCategory(Dictionary<string, List<ArtistArtworkService.WikidataStatement?>>? claims)
    {
        var statements = claims?.GetValueOrDefault("P373") ?? [];
        foreach (var statement in statements
                     .Where(s => s is not null
                                 && !string.Equals(s.Rank, "deprecated", StringComparison.OrdinalIgnoreCase)
                                 && string.Equals(s.MainSnak?.SnakType, "value", StringComparison.Ordinal)
                                 && s.MainSnak?.DataValue?.Value.ValueKind == JsonValueKind.String)
                     .OrderByDescending(s => string.Equals(s!.Rank, "preferred", StringComparison.OrdinalIgnoreCase)))
        {
            var value = statement!.MainSnak!.DataValue!.Value.GetString()?.Trim() ?? string.Empty;
            if (ArtistArtworkService.IsSafeCommonsCategoryName(value))
            {
                return value;
            }
        }

        return string.Empty;
    }

    private static string NormalizeExtract(string? value)
    {
        var cleaned = Clean(value);
        if (cleaned.Length == 0)
        {
            return string.Empty;
        }

        var paragraphs = cleaned
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var joined = string.Join("\n\n", paragraphs);
        if (joined.Length <= MaxExtractLength)
        {
            return joined;
        }

        var cut = joined.LastIndexOf('.', MaxExtractLength - 1);
        if (cut >= MaxExtractLength / 2)
        {
            return joined[..(cut + 1)];
        }

        var space = joined.LastIndexOf(' ', MaxExtractLength - 1);
        return (space > 0 ? joined[..space] : joined[..MaxExtractLength]).TrimEnd() + "…";
    }

    private void CacheResult(string key, WikimediaSummaryInfo? value)
    {
        lock (_cacheSync)
        {
            if (!_cache.ContainsKey(key))
            {
                _cacheOrder.Enqueue(key);
            }

            _cache[key] = value;
            while (_cache.Count > MaxCachedEntries && _cacheOrder.TryDequeue(out var oldest))
            {
                _cache.Remove(oldest);
            }
        }
    }

    private static bool IsValidCachedSummary(WikimediaSummaryInfo summary)
    {
        if (string.IsNullOrWhiteSpace(summary.Extract)
            && string.IsNullOrWhiteSpace(summary.Description)
            && string.IsNullOrWhiteSpace(summary.CommonsCategory)
            && (summary.WikidataImagePageUrls is not { Count: > 0 }))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(summary.PageUrl)
            && !MusicBrainzService.TryNormalizeWikipediaUrl(summary.PageUrl, out _, out _)
            && ArtistArtworkService.ParseWikidataEntityId(summary.PageUrl).Length == 0)
        {
            return false;
        }

        return true;
    }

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
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attemptCts.CancelAfter(AttemptTimeout);
                response = await SendOnceAsync(uri, kind, attemptCts.Token);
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
        CancellationToken cancellationToken)
    {
        var current = NormalizeRequestUri(uri, kind);
        for (var redirectCount = 0; redirectCount <= MaxRedirects; redirectCount++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.Accept.ParseAdd("application/json");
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
                throw new InvalidDataException("The summary service returned an invalid redirect.");
            }

            var redirected = location.IsAbsoluteUri ? location : new Uri(current, location);
            current = NormalizeRequestUri(redirected, kind);
        }

        throw new InvalidDataException("The summary service returned too many redirects.");
    }

    private static Uri NormalizeRequestUri(Uri uri, RequestKind kind)
    {
        if (!uri.IsAbsoluteUri
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidDataException("The summary service returned an invalid address.");
        }

        var trusted = kind switch
        {
            RequestKind.Wikidata => string.Equals(uri.IdnHost, WikidataHost, StringComparison.OrdinalIgnoreCase),
            RequestKind.Wikipedia => IsTrustedWikipediaHost(uri.IdnHost),
            _ => false
        };
        if (!trusted)
        {
            throw new InvalidDataException("The summary service returned an untrusted address.");
        }

        return uri;
    }

    private static bool IsTrustedWikipediaHost(string host)
    {
        if (!host.EndsWith(".wikipedia.org", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var subdomain = host[..^".wikipedia.org".Length];
        return subdomain.Length is >= 2 and <= 12
               && subdomain.All(ch => char.IsAsciiLetterLower(ch) || ch == '-');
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
            if (content.Headers.ContentLength is long length && length > maximumBytes)
            {
                throw new InvalidDataException("The summary response is too large.");
            }

            await using var input = await content.ReadAsStreamAsync(deadline.Token);
            using var output = new MemoryStream();
            var buffer = new byte[32768];
            while (true)
            {
                var read = await input.ReadAsync(buffer, deadline.Token);
                if (read == 0)
                {
                    break;
                }

                if (output.Length + read > maximumBytes)
                {
                    throw new InvalidDataException("The summary response is too large.");
                }

                output.Write(buffer, 0, read);
            }

            return output.ToArray();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The summary response took too long.");
        }
    }

    private static bool IsJsonContentType(string? mime) =>
        string.Equals(mime, "application/json", StringComparison.OrdinalIgnoreCase)
        || mime?.EndsWith("+json", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsOptionalFailure(Exception exception) =>
        exception is HttpRequestException
            or IOException
            or InvalidDataException
            or JsonException
            or NotSupportedException
            or TaskCanceledException
            or TimeoutException;

    private static bool IsTransientTransportFailure(Exception exception) =>
        exception is HttpRequestException
            or IOException
            or TaskCanceledException
            or TimeoutException;

    private static bool IsTransientStatus(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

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

    private static bool IsRedirect(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static string Clean(string? value) => value?.Trim() ?? string.Empty;

    private enum RequestKind
    {
        Wikidata,
        Wikipedia
    }

    internal sealed record WikidataEntitySnapshot(
        string Label,
        string Description,
        string EnglishWikipediaUrl,
        string CommonsCategory,
        IReadOnlyList<string> ImagePageUrls);

    private sealed class WikidataEntitiesResponse
    {
        [JsonPropertyName("entities")]
        public Dictionary<string, WikidataEntity>? Entities { get; init; }
    }

    private sealed class WikidataEntity
    {
        [JsonPropertyName("labels")]
        public Dictionary<string, WikidataTerm>? Labels { get; init; }

        [JsonPropertyName("descriptions")]
        public Dictionary<string, WikidataTerm>? Descriptions { get; init; }

        [JsonPropertyName("sitelinks")]
        public Dictionary<string, WikidataSitelink>? Sitelinks { get; init; }

        [JsonPropertyName("claims")]
        public Dictionary<string, List<ArtistArtworkService.WikidataStatement?>>? Claims { get; init; }
    }

    private sealed class WikidataTerm
    {
        [JsonPropertyName("value")]
        public string? Value { get; init; }
    }

    private sealed class WikidataSitelink
    {
        [JsonPropertyName("title")]
        public string? Title { get; init; }
    }

    private sealed class WikipediaSummaryResponse
    {
        [JsonPropertyName("type")]
        public string? Type { get; init; }

        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("description")]
        public string? Description { get; init; }

        [JsonPropertyName("extract")]
        public string? Extract { get; init; }

        [JsonPropertyName("content_urls")]
        public WikipediaContentUrls? ContentUrls { get; init; }
    }

    private sealed class WikipediaContentUrls
    {
        [JsonPropertyName("desktop")]
        public WikipediaDesktopUrl? Desktop { get; init; }
    }

    private sealed class WikipediaDesktopUrl
    {
        [JsonPropertyName("page")]
        public string? Page { get; init; }
    }
}
