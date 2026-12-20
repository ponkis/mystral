using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mystral.Configuration;
using Mystral.Models;

namespace Mystral.Services;

public sealed class LastFmService : IDisposable
{
    private const string BaseUrl = "https://ws.audioscrobbler.com/2.0/";
    public static string KeyRefusedMessage => Loc.Get("LastFmRejectedYourAPIKey");

    // Last.fm's errors for a key it will not serve: 10 is an invalid key, 26 a
    // suspended one.
    private static readonly HashSet<int> KeyRefusedCodes = [10, 26];

    private readonly AppSettingsService _settingsService;
    private readonly HttpClient _httpClient;
    private readonly Dictionary<string, LastFmTrackInfo?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LastFmTrackEnrichment?> _trackEnrichmentCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LastFmArtistEnrichment?> _artistEnrichmentCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LastFmAlbumEnrichment?> _albumEnrichmentCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Regex LastFmTrailingLinkPattern = new(
        @"\s*<a\s+href\s*=\s*""[^""]*last\.fm[^""]*""[^>]*>.*?</a>\.?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(150));
    private static readonly Regex LastFmHtmlTagPattern = new(
        "<[^>]*>",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(150));
    private string _sessionKey = string.Empty;
    private string _sessionCredentialKey = string.Empty;
    // The API key Last.fm last refused. Lookups stop while it is the saved key,
    // until settings are saved again or the app restarts.
    private volatile string _refusedApiKey = string.Empty;

    public LastFmService(AppSettingsService settingsService)
        : this(settingsService, new HttpClient { Timeout = TimeSpan.FromSeconds(10) })
    {
    }

    internal LastFmService(AppSettingsService settingsService, HttpClient httpClient)
    {
        _settingsService = settingsService;
        _httpClient = httpClient;
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(AppMetadata.UserAgent);
        _settingsService.SettingsChanged += SettingsService_SettingsChanged;
    }

    private int _offline;
    internal event EventHandler? BackOnline;

    private async Task<HttpResponseMessage> SendAsync(string url, HttpContent? body, CancellationToken token)
    {
        HttpResponseMessage response;
        try
        {
            response = body == null
                ? await _httpClient.GetAsync(url, token)
                : await _httpClient.PostAsync(url, body, token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
        {
            Interlocked.Exchange(ref _offline, 1);
            throw;
        }

        if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.RequestTimeout)
            Interlocked.Exchange(ref _offline, 1);
        else if (response.IsSuccessStatusCode && Interlocked.Exchange(ref _offline, 0) == 1)
            BackOnline?.Invoke(this, EventArgs.Empty);
        return response;
    }

    public bool IsConfigured => _settingsService.Settings.LastFm.HasViewerCredentials;
    /// <summary>Last.fm refused the saved API key.</summary>
    public bool IsKeyRefused => IsKeyRefusedFor(_settingsService.Settings.LastFm.ApiKey);

    /// <summary>Last.fm refused this API key the last time it was used.</summary>
    public bool IsKeyRefusedFor(string apiKey) =>
        !string.IsNullOrEmpty(_refusedApiKey)
        && string.Equals(_refusedApiKey, apiKey.Trim(), StringComparison.Ordinal);

    public bool IsScrobblingEnabled =>
        _settingsService.Settings.LastFm.ScrobblingEnabled
        && _settingsService.Settings.LastFm.HasScrobblingCredentials;

    public async Task<LastFmValidationResult> ValidateCredentialsAsync(LastFmCredentials credentials, CancellationToken cancellationToken = default)
    {
        if (!credentials.HasViewerCredentials)
        {
            return new LastFmValidationResult(false, Loc.Get("FillInTheLastFmAPIKey"));
        }

        if (credentials.ScrobblingEnabled && !credentials.HasScrobblingCredentials)
        {
            return new LastFmValidationResult(false, Loc.Get("ScrobblingAlsoNeedsTheAPISecretAnd"));
        }

        try
        {
            if (credentials.ScrobblingEnabled)
            {
                var session = await GetSessionKeyAsync(credentials, forceRefresh: true, cancellationToken);
                if (string.IsNullOrWhiteSpace(session))
                {
                    return new LastFmValidationResult(false, Loc.Get("LastFmDidNotReturnAScrobbling"));
                }

                ClearRefusal(credentials.ApiKey);
                return new LastFmValidationResult(true, Loc.Get("LastFmAccountAndScrobblingVerified"));
            }

            var url = $"{BaseUrl}?method=user.getInfo" +
                      $"&api_key={Uri.EscapeDataString(credentials.ApiKey.Trim())}" +
                      $"&user={Uri.EscapeDataString(credentials.Username.Trim())}" +
                      "&format=json";

            using var response = await SendAsync(url, null, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);

            if (response.IsSuccessStatusCode && doc.RootElement.TryGetProperty("user", out _))
            {
                ClearRefusal(credentials.ApiKey);
                return LastFmValidationResult.Success;
            }

            if (NoteRefusal(doc, credentials.ApiKey))
            {
                return new LastFmValidationResult(false, KeyRefusedMessage);
            }

            var message = TryGetLastFmErrorMessage(doc) ?? Loc.Get("LastFmRejectedTheCredentials", (int)response.StatusCode);
            return new LastFmValidationResult(false, message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (InvalidOperationException ex)
        {
            return new LastFmValidationResult(false, ex.Message);
        }
        catch (Exception ex)
        {
            return new LastFmValidationResult(false, Loc.Get("CouldNotReachLastFm", ex.Message));
        }
    }

    private void SettingsService_SettingsChanged(object? sender, EventArgs e)
    {
        _cache.Clear();
        _trackEnrichmentCache.Clear();
        _artistEnrichmentCache.Clear();
        _albumEnrichmentCache.Clear();
        _sessionKey = string.Empty;
        _sessionCredentialKey = string.Empty;
        _refusedApiKey = string.Empty;
    }

    public async Task<LastFmTrackInfo?> GetTrackInfoAsync(LastFmTrackQuery query, CancellationToken cancellationToken = default)
    {
        var credentials = _settingsService.Settings.LastFm;
        if (!credentials.HasViewerCredentials
            || string.IsNullOrWhiteSpace(query.ArtistName)
            || string.IsNullOrWhiteSpace(query.TrackName)
            || IsKeyRefusedFor(credentials.ApiKey))
        {
            return null;
        }

        var key = $"{query.ArtistName.Trim().ToLowerInvariant()}|{query.TrackName.Trim().ToLowerInvariant()}";
        if (_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        try
        {
            var url = $"{BaseUrl}?method=track.getInfo" +
                      $"&api_key={Uri.EscapeDataString(credentials.ApiKey)}" +
                      $"&artist={Uri.EscapeDataString(query.ArtistName.Trim())}" +
                      $"&track={Uri.EscapeDataString(query.TrackName.Trim())}" +
                      "&format=json&autocorrect=1";

            using var response = await SendAsync(url, null, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            if (NoteRefusal(doc, credentials.ApiKey))
            {
                // Not cached: the track is looked up again once the key works.
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                _cache[key] = null;
                return null;
            }

            if (!doc.RootElement.TryGetProperty("track", out var trackElement))
            {
                _cache[key] = null;
                return null;
            }

            var trackUrl = trackElement.TryGetProperty("url", out var urlProp)
                ? urlProp.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(trackUrl))
            {
                _cache[key] = null;
                return null;
            }

            var trackName = trackElement.TryGetProperty("name", out var nameProp)
                ? nameProp.GetString()
                : query.TrackName;

            var artistName = trackElement.TryGetProperty("artist", out var artistProp)
                             && artistProp.TryGetProperty("name", out var artistNameProp)
                ? artistNameProp.GetString()
                : query.ArtistName;

            var albumName = ReadAlbumName(trackElement, query.AlbumName);
            var duration = ReadDuration(trackElement);

            var result = new LastFmTrackInfo(
                TrackName: LastFmMetadataCleaner.CleanTrackName(trackName ?? query.TrackName),
                ArtistName: LastFmMetadataCleaner.CleanArtistName(artistName ?? query.ArtistName, albumName),
                Url: trackUrl,
                AlbumName: albumName,
                Duration: duration);

            _cache[key] = result;
            return result;
        }
        catch
        {
            _cache[key] = null;
            return null;
        }
    }

    public async Task<LastFmTrackEnrichment?> GetTrackEnrichmentAsync(
        string artistName,
        string trackName,
        CancellationToken cancellationToken = default)
    {
        var credentials = _settingsService.Settings.LastFm;
        if (!credentials.HasViewerCredentials
            || string.IsNullOrWhiteSpace(artistName)
            || string.IsNullOrWhiteSpace(trackName)
            || IsKeyRefusedFor(credentials.ApiKey))
        {
            return null;
        }

        var key = $"{artistName.Trim().ToLowerInvariant()}|{trackName.Trim().ToLowerInvariant()}";
        if (_trackEnrichmentCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        try
        {
            var url = $"{BaseUrl}?method=track.getInfo" +
                      $"&api_key={Uri.EscapeDataString(credentials.ApiKey.Trim())}" +
                      $"&artist={Uri.EscapeDataString(artistName.Trim())}" +
                      $"&track={Uri.EscapeDataString(trackName.Trim())}" +
                      $"&username={Uri.EscapeDataString(credentials.Username.Trim())}" +
                      "&format=json&autocorrect=1";

            using var response = await SendAsync(url, null, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            if (NoteRefusal(doc, credentials.ApiKey))
            {
                return null;
            }

            if (!response.IsSuccessStatusCode
                || !doc.RootElement.TryGetProperty("track", out var trackElement))
            {
                _trackEnrichmentCache[key] = null;
                return null;
            }

            var result = new LastFmTrackEnrichment(
                ReadString(trackElement, "name") is { Length: > 0 } resolvedTrack ? resolvedTrack : trackName.Trim(),
                trackElement.TryGetProperty("artist", out var artistObj) && ReadString(artistObj, "name") is { Length: > 0 } resolvedArtist
                    ? resolvedArtist
                    : artistName.Trim(),
                ReadHttpsUrl(trackElement, "url"),
                ReadCount(trackElement, "listeners"),
                ReadCount(trackElement, "playcount"),
                ReadOptionalCount(trackElement, "userplaycount"),
                ReadWikiSummary(trackElement, "wiki"),
                ReadTagNames(trackElement, "toptags"));
            _trackEnrichmentCache[key] = result;
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            _trackEnrichmentCache[key] = null;
            return null;
        }
    }

    public async Task<LastFmArtistEnrichment?> GetArtistEnrichmentAsync(
        string artistName,
        CancellationToken cancellationToken = default)
    {
        var credentials = _settingsService.Settings.LastFm;
        if (!credentials.HasViewerCredentials
            || string.IsNullOrWhiteSpace(artistName)
            || IsKeyRefusedFor(credentials.ApiKey))
        {
            return null;
        }

        var key = artistName.Trim().ToLowerInvariant();
        if (_artistEnrichmentCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        try
        {
            var url = $"{BaseUrl}?method=artist.getInfo" +
                      $"&api_key={Uri.EscapeDataString(credentials.ApiKey.Trim())}" +
                      $"&artist={Uri.EscapeDataString(artistName.Trim())}" +
                      $"&username={Uri.EscapeDataString(credentials.Username.Trim())}" +
                      "&format=json&autocorrect=1";

            using var response = await SendAsync(url, null, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            if (NoteRefusal(doc, credentials.ApiKey))
            {
                return null;
            }

            if (!response.IsSuccessStatusCode
                || !doc.RootElement.TryGetProperty("artist", out var artistElement))
            {
                _artistEnrichmentCache[key] = null;
                return null;
            }

            var hasStats = artistElement.TryGetProperty("stats", out var statsElement)
                && statsElement.ValueKind == JsonValueKind.Object;
            var result = new LastFmArtistEnrichment(
                ReadString(artistElement, "name") is { Length: > 0 } resolvedName ? resolvedName : artistName.Trim(),
                ReadHttpsUrl(artistElement, "url"),
                hasStats ? ReadCount(statsElement, "listeners") : 0,
                hasStats ? ReadCount(statsElement, "playcount") : 0,
                hasStats ? ReadOptionalCount(statsElement, "userplaycount") : null,
                ReadWikiSummary(artistElement, "bio"),
                ReadTagNames(artistElement, "tags"),
                ReadSimilarArtists(artistElement));
            _artistEnrichmentCache[key] = result;
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            _artistEnrichmentCache[key] = null;
            return null;
        }
    }

    public async Task<LastFmAlbumEnrichment?> GetAlbumEnrichmentAsync(
        string artistName,
        string albumName,
        CancellationToken cancellationToken = default)
    {
        var credentials = _settingsService.Settings.LastFm;
        if (!credentials.HasViewerCredentials
            || string.IsNullOrWhiteSpace(artistName)
            || string.IsNullOrWhiteSpace(albumName)
            || IsKeyRefusedFor(credentials.ApiKey))
        {
            return null;
        }

        var key = $"{artistName.Trim().ToLowerInvariant()}|{albumName.Trim().ToLowerInvariant()}";
        if (_albumEnrichmentCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        try
        {
            var url = $"{BaseUrl}?method=album.getInfo" +
                      $"&api_key={Uri.EscapeDataString(credentials.ApiKey.Trim())}" +
                      $"&artist={Uri.EscapeDataString(artistName.Trim())}" +
                      $"&album={Uri.EscapeDataString(albumName.Trim())}" +
                      $"&username={Uri.EscapeDataString(credentials.Username.Trim())}" +
                      "&format=json&autocorrect=1";

            using var response = await SendAsync(url, null, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            if (NoteRefusal(doc, credentials.ApiKey))
            {
                return null;
            }

            if (!response.IsSuccessStatusCode
                || !doc.RootElement.TryGetProperty("album", out var albumElement))
            {
                _albumEnrichmentCache[key] = null;
                return null;
            }

            var result = new LastFmAlbumEnrichment(
                ReadString(albumElement, "name") is { Length: > 0 } resolvedAlbum ? resolvedAlbum : albumName.Trim(),
                ReadString(albumElement, "artist") is { Length: > 0 } resolvedArtist ? resolvedArtist : artistName.Trim(),
                ReadHttpsUrl(albumElement, "url"),
                ReadCount(albumElement, "listeners"),
                ReadCount(albumElement, "playcount"),
                ReadOptionalCount(albumElement, "userplaycount"),
                ReadWikiSummary(albumElement, "wiki"),
                ReadTagNames(albumElement, "tags"));
            _albumEnrichmentCache[key] = result;
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            _albumEnrichmentCache[key] = null;
            return null;
        }
    }

    public async Task<LastFmSubmitResult> UpdateNowPlayingAsync(LastFmTrackInfo track, CancellationToken cancellationToken = default)
    {
        var credentials = _settingsService.Settings.LastFm;
        if (!IsScrobblingEnabled)
        {
            return LastFmSubmitResult.Failure(Loc.Get("ScrobblingIsDisabled"));
        }

        if (IsKeyRefusedFor(credentials.ApiKey))
        {
            return LastFmSubmitResult.Failure(KeyRefusedMessage);
        }

        try
        {
            var sessionKey = await GetSessionKeyAsync(credentials, forceRefresh: false, cancellationToken);
            var parameters = CreateTrackParameters("track.updateNowPlaying", track, credentials.ApiKey, sessionKey);
            var result = await PostSignedAsync(parameters, credentials.ApiSecret, cancellationToken);
            return result.IsSuccess
                ? LastFmSubmitResult.Success(Loc.Get("NowPlayingSentToLastFm"))
                : LastFmSubmitResult.Failure(result.Message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return LastFmSubmitResult.Failure(IsKeyRefusedFor(credentials.ApiKey) ? KeyRefusedMessage : Loc.Get("LastFmNowPlayingFailed", ex.Message));
        }
    }

    public async Task<LastFmSubmitResult> ScrobbleAsync(LastFmTrackInfo track, DateTimeOffset startedAt, CancellationToken cancellationToken = default)
    {
        var credentials = _settingsService.Settings.LastFm;
        if (!IsScrobblingEnabled)
        {
            return LastFmSubmitResult.Failure(Loc.Get("ScrobblingIsDisabled"));
        }

        if (IsKeyRefusedFor(credentials.ApiKey))
        {
            return LastFmSubmitResult.Failure(KeyRefusedMessage);
        }

        try
        {
            var sessionKey = await GetSessionKeyAsync(credentials, forceRefresh: false, cancellationToken);
            var parameters = CreateTrackParameters("track.scrobble", track, credentials.ApiKey, sessionKey);
            parameters["timestamp"] = startedAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            var result = await PostSignedAsync(parameters, credentials.ApiSecret, cancellationToken);
            return result.IsSuccess
                ? LastFmSubmitResult.Success(Loc.Get("Scrobbled", track.ArtistName, track.TrackName))
                : LastFmSubmitResult.Failure(result.Message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return LastFmSubmitResult.Failure(IsKeyRefusedFor(credentials.ApiKey) ? KeyRefusedMessage : Loc.Get("LastFmScrobbleFailed", ex.Message));
        }
    }

    public void Dispose()
    {
        _settingsService.SettingsChanged -= SettingsService_SettingsChanged;
        _httpClient.Dispose();
    }

    private async Task<string> GetSessionKeyAsync(LastFmCredentials credentials, bool forceRefresh, CancellationToken cancellationToken)
    {
        var credentialKey = $"{credentials.ApiKey.Trim()}|{credentials.Username.Trim()}|{credentials.Password}";
        if (!forceRefresh && !string.IsNullOrWhiteSpace(_sessionKey) && credentialKey == _sessionCredentialKey)
        {
            return _sessionKey;
        }

        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["method"] = "auth.getMobileSession",
            ["username"] = credentials.Username.Trim(),
            ["password"] = credentials.Password,
            ["api_key"] = credentials.ApiKey.Trim()
        };

        var result = await PostSignedAsync(parameters, credentials.ApiSecret, cancellationToken);
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException(result.Message);
        }

        if (string.IsNullOrWhiteSpace(result.SessionKey))
        {
            throw new InvalidOperationException(Loc.Get("LastFmDidNotReturnASession"));
        }

        _sessionKey = result.SessionKey;
        _sessionCredentialKey = credentialKey;
        return _sessionKey;
    }

    private async Task<SignedPostResult> PostSignedAsync(SortedDictionary<string, string> parameters, string apiSecret, CancellationToken cancellationToken)
    {
        parameters["api_sig"] = CreateSignature(parameters, apiSecret.Trim());
        parameters["format"] = "json";

        using var content = new FormUrlEncodedContent(parameters);
        using var response = await SendAsync(BaseUrl, content, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(json);

        if (response.IsSuccessStatusCode
            && doc.RootElement.TryGetProperty("session", out var session)
            && session.TryGetProperty("key", out var sessionKey))
        {
            return SignedPostResult.Success(sessionKey.GetString() ?? string.Empty);
        }

        if (response.IsSuccessStatusCode && !doc.RootElement.TryGetProperty("error", out _))
        {
            return SignedPostResult.Success();
        }

        if (NoteRefusal(doc, parameters.TryGetValue("api_key", out var apiKey) ? apiKey : string.Empty))
        {
            return SignedPostResult.Failure(KeyRefusedMessage);
        }

        var message = TryGetLastFmErrorMessage(doc) ?? Loc.Get("LastFmRejectedTheRequest", (int)response.StatusCode);
        return SignedPostResult.Failure(message);
    }

    private static SortedDictionary<string, string> CreateTrackParameters(string method, LastFmTrackInfo track, string apiKey, string sessionKey)
    {
        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["method"] = method,
            ["api_key"] = apiKey.Trim(),
            ["sk"] = sessionKey,
            ["artist"] = track.ArtistName,
            ["track"] = track.TrackName
        };

        if (!string.IsNullOrWhiteSpace(track.AlbumName))
        {
            parameters["album"] = track.AlbumName;
        }

        if (track.Duration > TimeSpan.Zero)
        {
            parameters["duration"] = Math.Round(track.Duration.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        return parameters;
    }

    private static string CreateSignature(SortedDictionary<string, string> parameters, string apiSecret)
    {
        var builder = new StringBuilder();
        foreach (var (key, value) in parameters)
        {
            if (key.Equals("format", StringComparison.OrdinalIgnoreCase)
                || key.Equals("callback", StringComparison.OrdinalIgnoreCase)
                || key.Equals("api_sig", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            builder.Append(key);
            builder.Append(value);
        }

        builder.Append(apiSecret);
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string ReadAlbumName(JsonElement trackElement, string fallback)
    {
        if (trackElement.TryGetProperty("album", out var albumElement)
            && albumElement.TryGetProperty("title", out var titleElement))
        {
            var title = LastFmMetadataCleaner.CleanAlbumName(titleElement.GetString() ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(title))
            {
                return title;
            }
        }

        return LastFmMetadataCleaner.CleanAlbumName(fallback);
    }

    private static TimeSpan ReadDuration(JsonElement trackElement)
    {
        if (!trackElement.TryGetProperty("duration", out var durationElement))
        {
            return TimeSpan.Zero;
        }

        var durationText = durationElement.ValueKind == JsonValueKind.Number
            ? durationElement.GetInt64().ToString(CultureInfo.InvariantCulture)
            : durationElement.GetString();

        return long.TryParse(durationText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var milliseconds)
               && milliseconds > 0
            ? TimeSpan.FromMilliseconds(milliseconds)
            : TimeSpan.Zero;
    }

    /// <summary>Remembers the key when Last.fm's answer refuses it.</summary>
    private bool NoteRefusal(JsonDocument doc, string apiKey)
    {
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("error", out var error)
            || error.ValueKind != JsonValueKind.Number
            || !error.TryGetInt32(out var code)
            || !KeyRefusedCodes.Contains(code))
        {
            return false;
        }

        _refusedApiKey = apiKey.Trim();
        return true;
    }

    private void ClearRefusal(string apiKey)
    {
        if (IsKeyRefusedFor(apiKey))
        {
            _refusedApiKey = string.Empty;
        }
    }

    private static string? TryGetLastFmErrorMessage(JsonDocument doc)
    {
        if (!doc.RootElement.TryGetProperty("message", out var message))
        {
            return null;
        }

        var text = message.GetString();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string ReadString(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty(property, out var value)
               && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? string.Empty
            : string.Empty;
    }

    private static string ReadHttpsUrl(JsonElement element, string property)
    {
        var raw = ReadString(element, property);
        return raw.Length <= 512
               && Uri.TryCreate(raw, UriKind.Absolute, out var uri)
               && uri.Scheme == Uri.UriSchemeHttps
               && uri.IsDefaultPort
               && string.IsNullOrEmpty(uri.UserInfo)
            ? uri.AbsoluteUri
            : string.Empty;
    }

    private static long ReadCount(JsonElement element, string property)
    {
        return ReadOptionalCount(element, property) ?? 0;
    }

    private static long? ReadOptionalCount(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) && number >= 0)
        {
            return number;
        }

        if (value.ValueKind == JsonValueKind.String
            && long.TryParse(value.GetString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            && parsed >= 0)
        {
            return parsed;
        }

        return null;
    }

    private static string ReadWikiSummary(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty(property, out var wiki)
            || wiki.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        var raw = ReadString(wiki, "summary");
        if (raw.Length == 0)
        {
            return string.Empty;
        }

        var withoutTail = LastFmTrailingLinkPattern.Replace(raw, string.Empty);
        var withoutTags = LastFmHtmlTagPattern.Replace(withoutTail, " ");
        var decoded = WebUtility.HtmlDecode(withoutTags);
        var normalized = string.Join(' ', decoded.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return normalized.Length <= 1400 ? normalized : normalized[..1400].TrimEnd() + "…";
    }

    private static IReadOnlyList<string> ReadTagNames(JsonElement element, string containerProperty)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty(containerProperty, out var container)
            || container.ValueKind != JsonValueKind.Object
            || !container.TryGetProperty("tag", out var tagNode))
        {
            return [];
        }

        var names = new List<string>();
        if (tagNode.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in tagNode.EnumerateArray())
            {
                var name = ReadString(item, "name");
                if (name.Length > 0 && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    names.Add(name);
                }
            }
        }
        else if (tagNode.ValueKind == JsonValueKind.Object)
        {
            var name = ReadString(tagNode, "name");
            if (name.Length > 0)
            {
                names.Add(name);
            }
        }

        return names.Take(10).ToArray();
    }

    private static IReadOnlyList<LastFmRelatedArtist> ReadSimilarArtists(JsonElement artistElement)
    {
        if (artistElement.ValueKind != JsonValueKind.Object
            || !artistElement.TryGetProperty("similar", out var similar)
            || similar.ValueKind != JsonValueKind.Object
            || !similar.TryGetProperty("artist", out var artists)
            || artists.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var results = new List<LastFmRelatedArtist>();
        foreach (var item in artists.EnumerateArray())
        {
            var name = ReadString(item, "name");
            var url = ReadHttpsUrl(item, "url");
            if (name.Length > 0)
            {
                results.Add(new LastFmRelatedArtist(name, url));
            }
        }

        return results.Take(8).ToArray();
    }

    private sealed record SignedPostResult(bool IsSuccess, string Message, string SessionKey = "")
    {
        public static SignedPostResult Success(string sessionKey = "") => new(true, string.Empty, sessionKey);
        public static SignedPostResult Failure(string message) => new(false, message);
    }
}
