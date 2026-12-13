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
    private const int MaxArtworkRedirects = 4;
    private const int MaxCacheEntries = 64;
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(5);
    private static readonly string[] ArtistListSeparators = [", ", " & ", "; ", " / ", " x "];

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly bool _enforceTrustedHosts;
    private readonly object _cacheSync = new();
    private readonly Dictionary<string, string?> _urlCache = new(StringComparer.Ordinal);
    private readonly Queue<string> _urlCacheOrder = new();

    public ItunesCoverArtService()
        : this(CreateHttpClient(), ownsHttpClient: true, enforceTrustedHosts: true)
    {
    }

    internal ItunesCoverArtService(
        HttpClient httpClient,
        bool ownsHttpClient = false,
        bool enforceTrustedHosts = false)
    {
        _httpClient = httpClient;
        _ownsHttpClient = ownsHttpClient;
        _enforceTrustedHosts = ownsHttpClient || enforceTrustedHosts;
        if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(AppMetadata.UserAgent);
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

        string? resolvedUrl = null;
        try
        {
            resolvedUrl = await SearchArtworkUrlAsync(
                cleanTitle,
                cleanArtist,
                cleanAlbum,
                duration,
                cancellationToken);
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

    private async Task<string?> SearchArtworkUrlAsync(
        string title,
        string artist,
        string album,
        TimeSpan duration,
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

            var match = SelectBestMatch(payload.Results, title, artist, album, duration, _enforceTrustedHosts);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    internal static string? SelectBestMatch(
        IReadOnlyList<ItunesTrackItem> candidates,
        string requestedTitle,
        string requestedArtist,
        string requestedAlbum,
        TimeSpan requestedDuration,
        bool enforceTrustedHosts = true)
    {
        var albumProvided = !string.IsNullOrWhiteSpace(requestedAlbum);
        string? bestUrl = null;
        var bestScore = double.NegativeInfinity;

        foreach (var item in candidates)
        {
            if (!string.Equals(item.WrapperType, "track", StringComparison.OrdinalIgnoreCase)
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

            if (!TryBuildHighResArtworkUrl(item.ArtworkUrl100, enforceTrustedHosts, out var highResUrl))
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
                bestUrl = highResUrl;
            }
        }

        return bestUrl;
    }

    internal static bool TryBuildHighResArtworkUrl(
        string? rawUrl,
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
        var upgraded = ArtworkSizeSegmentPattern().Replace(absolute, "/600x600bb.jpg");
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
        using var response = await SendWithRetryAsync(uri, "image/*", isArtworkDownload: true, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await ReadBoundedBytesAsync(response, MaxArtworkBytes, requireImageContentType: true, cancellationToken);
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
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    [GeneratedRegex(@"/\d+x\d+bb\.(?:jpg|jpeg|png|webp)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtworkSizeSegmentPattern();

    [GeneratedRegex(@"\b(?:greatest\s+hits|best\s+of|now\s+that'?s\s+what\s+i\s+call|anthology|compilation|top\s+\d+\s+hits|ultimate\s+collection)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CompilationNamePattern();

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

        [JsonPropertyName("artistName")]
        public string? ArtistName { get; init; }

        [JsonPropertyName("collectionName")]
        public string? CollectionName { get; init; }

        [JsonPropertyName("trackName")]
        public string? TrackName { get; init; }

        [JsonPropertyName("trackTimeMillis")]
        public double? TrackTimeMillis { get; init; }

        [JsonPropertyName("artworkUrl100")]
        public string? ArtworkUrl100 { get; init; }

        [JsonPropertyName("primaryGenreName")]
        public string? PrimaryGenreName { get; init; }
    }
}
