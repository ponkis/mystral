using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mystral.Configuration;
using Mystral.Models;

namespace Mystral.Services;

/// <summary>
/// Low-level client for the first-party Mystral endpoints. UI code should use
/// <see cref="GlobeConnectionService"/> so bearer tokens never leave the
/// connection layer.
/// </summary>
public sealed class GlobeApiClient : IDisposable
{
    private const int MaximumCoverBytes = 5 * 1024 * 1024;
    private const int MaximumAvatarDownloadBytes = 5 * 1024 * 1024;
    internal const int MaximumListensPerRequest = 500;
    private const int MaximumUsernameLength = 80;
    private const int MaximumDisplayNameLength = 160;
    private const int MaximumAvatarUrlLength = 2048;
    private const string LinkCancelledMessage = "The globe account link was canceled.";
    private const string LinkExpiredMessage =
        "The globe link request expired. Start again from Mystral.";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly HttpClient? _avatarHttpClient;
    private readonly bool _ownsHttpClient;

    public GlobeApiClient()
        : this(
            new HttpClient { Timeout = TimeSpan.FromSeconds(20) },
            AppMetadata.GlobeBaseUri,
            ownsHttpClient: true)
    {
    }

    public GlobeApiClient(HttpClient httpClient, Uri? baseUri = null)
        : this(httpClient, baseUri ?? httpClient.BaseAddress ?? AppMetadata.GlobeBaseUri, ownsHttpClient: false)
    {
    }

    private GlobeApiClient(HttpClient httpClient, Uri baseUri, bool ownsHttpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(baseUri);
        if (!baseUri.IsAbsoluteUri)
        {
            throw new ArgumentException("globe base URI must be absolute.", nameof(baseUri));
        }

        _httpClient = httpClient;
        _ownsHttpClient = ownsHttpClient;
        BaseUri = EnsureTrailingSlash(baseUri);
        if (!_httpClient.DefaultRequestHeaders.UserAgent.Any())
        {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(AppMetadata.UserAgent);
        }

        if (_ownsHttpClient)
        {
            _avatarHttpClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = TimeSpan.FromSeconds(15)
            };
            _avatarHttpClient.DefaultRequestHeaders.UserAgent.ParseAdd(AppMetadata.UserAgent);
        }
    }

    public Uri BaseUri { get; }

    public Uri CreateApprovalUri(string linkCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(linkCode);
        var builder = new UriBuilder(new Uri(BaseUri, "settings/connections/mystral/approve"))
        {
            Query = "code=" + Uri.EscapeDataString(linkCode)
        };
        return builder.Uri;
    }

    internal Task<GlobeLinkClaimResult> RegisterLinkAsync(
        string linkCode,
        string codeChallenge,
        CancellationToken cancellationToken = default)
    {
        ValidatePkceValue(codeChallenge, nameof(codeChallenge));
        return SendLinkClaimAsync(
            new LinkCodePayload
            {
                LinkCode = linkCode,
                CodeChallenge = codeChallenge,
                DeviceName = ResolveDeviceName(),
                ClientVersion = AppMetadata.Version
            },
            cancellationToken);
    }

    internal Task<GlobeLinkClaimResult> ClaimLinkAsync(
        string linkCode,
        string codeVerifier,
        CancellationToken cancellationToken = default)
    {
        ValidatePkceValue(codeVerifier, nameof(codeVerifier));
        return SendLinkClaimAsync(
            new LinkCodePayload
            {
                LinkCode = linkCode,
                CodeVerifier = codeVerifier,
                DeviceName = ResolveDeviceName(),
                ClientVersion = AppMetadata.Version
            },
            cancellationToken);
    }

    private async Task<GlobeLinkClaimResult> SendLinkClaimAsync(
        LinkCodePayload payload,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payload.LinkCode);
        using var request = CreateJsonRequest(
            HttpMethod.Post,
            "api/mystral/link/claim",
            payload);
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.NoContent)
        {
            return new GlobeLinkClaimResult(GlobeLinkClaimStatus.Pending);
        }

        if (response.StatusCode == HttpStatusCode.Gone)
        {
            var errorCode = ReadErrorCode(body);
            if (errorCode.Equals("link_code_cancelled", StringComparison.OrdinalIgnoreCase)
                || errorCode.Equals("link_cancelled", StringComparison.OrdinalIgnoreCase))
            {
                return new GlobeLinkClaimResult(
                    GlobeLinkClaimStatus.Cancelled,
                    Message: LinkCancelledMessage);
            }

            return new GlobeLinkClaimResult(
                GlobeLinkClaimStatus.Expired,
                Message: LinkExpiredMessage);
        }

        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response, body, "globe could not claim the link code.");
        }

        using var document = ParseJson(body, "globe returned an invalid link response.");
        var root = UnwrapData(document.RootElement);
        var status = ReadString(root, "status");
        if (ReadBoolean(root, "pending") || status.Equals("pending", StringComparison.OrdinalIgnoreCase))
        {
            return new GlobeLinkClaimResult(GlobeLinkClaimStatus.Pending);
        }

        if (ReadBoolean(root, "expired") || status.Equals("expired", StringComparison.OrdinalIgnoreCase))
        {
            return new GlobeLinkClaimResult(
                GlobeLinkClaimStatus.Expired,
                Message: LinkExpiredMessage);
        }

        if (ReadBoolean(root, "cancelled")
            || ReadBoolean(root, "canceled")
            || status.Equals("cancelled", StringComparison.OrdinalIgnoreCase)
            || status.Equals("canceled", StringComparison.OrdinalIgnoreCase))
        {
            return new GlobeLinkClaimResult(
                GlobeLinkClaimStatus.Cancelled,
                Message: LinkCancelledMessage);
        }

        var token = ReadString(root, "token");
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new GlobeApiException("globe approved the link but did not return a token.");
        }

        return new GlobeLinkClaimResult(
            GlobeLinkClaimStatus.Claimed,
            token,
            ReadProfile(root));
    }

    internal async Task AcknowledgeLinkAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        using var request = CreateAuthorizedRequest(HttpMethod.Post, "api/mystral/link/ack", token);
        AttachClientMetadataHeaders(request);
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        ThrowIfAuthenticationRejected(response);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response, body, "globe could not finish the account link.");
        }

        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            return;
        }

        using var document = ParseJson(body, "globe returned an invalid link acknowledgement.");
        var root = UnwrapData(document.RootElement);
        if (!ReadBoolean(root, "linked") || !ReadBoolean(root, "acknowledged"))
        {
            throw new GlobeApiException("globe did not confirm the account link.");
        }
    }

    internal async Task<GlobeProfile> GetStatusAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        using var request = CreateAuthorizedRequest(HttpMethod.Get, "api/mystral/link/status", token);
        AttachClientMetadataHeaders(request);
        request.Headers.CacheControl = new CacheControlHeaderValue
        {
            NoCache = true,
            NoStore = true
        };
        request.Headers.Pragma.ParseAdd("no-cache");
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        ThrowIfAuthenticationRejected(response);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response, body, "globe could not validate the account link.");
        }

        using var document = ParseJson(body, "globe returned an invalid link status.");
        var root = UnwrapData(document.RootElement);
        if (TryReadBoolean(root, "linked", out var linked) && !linked)
        {
            throw new GlobeAuthenticationException("Your globe account is no longer linked.");
        }

        return ReadProfile(root);
    }

    internal async Task RevokeAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        using var request = CreateAuthorizedRequest(HttpMethod.Post, "api/mystral/link/revoke", token);
        request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode
            || response.StatusCode is HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        throw CreateApiException(response, body, "globe could not unlink the account.");
    }

    internal async Task<GlobeBurnShareResult> ShareBurnAsync(
        string token,
        GlobeBurnShareRequest burn,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(burn);
        if (string.IsNullOrWhiteSpace(burn.BurnId))
        {
            throw new ArgumentException("A stable burn id is required for safe retries.", nameof(burn));
        }

        using var request = CreateJsonRequest(
            HttpMethod.Post,
            "api/mystral/burns",
            new BurnPayload
            {
                BurnId = burn.BurnId,
                Album = burn.Album,
                Artist = burn.Artist,
                BurnedAt = burn.BurnedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                TrackCount = burn.TrackCount,
                Cover = burn.Cover is null ? null : CreateCoverDataUrl(burn.Cover)
            });
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", NormalizeToken(token));
        request.Headers.TryAddWithoutValidation("Idempotency-Key", burn.BurnId);

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        ThrowIfAuthenticationRejected(response);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response, body, "globe could not share the burned CD.");
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            throw new GlobeApiException("globe did not confirm that the burned CD was shared.");
        }

        using var document = ParseJson(body, "globe returned an invalid burn response.");
        var root = UnwrapData(document.RootElement);
        if (!ReadBoolean(root, "shared"))
        {
            throw new GlobeApiException("globe did not confirm that the burned CD was shared.");
        }

        var postId = ReadString(root, "post_id", "postId");
        if (string.IsNullOrWhiteSpace(postId)
            && root.TryGetProperty("post", out var post)
            && post.ValueKind == JsonValueKind.Object)
        {
            postId = ReadString(post, "id");
        }

        var collectionEntryId = ReadString(root, "collection_entry_id", "collectionEntryId", "cd_id");
        if (root.TryGetProperty("burn", out var savedBurn) && savedBurn.ValueKind == JsonValueKind.Object)
        {
            postId = FirstNonEmpty(postId, ReadString(savedBurn, "post_id", "postId"));
            collectionEntryId = FirstNonEmpty(collectionEntryId, ReadString(savedBurn, "id"));
        }

        if (string.IsNullOrWhiteSpace(postId) || string.IsNullOrWhiteSpace(collectionEntryId))
        {
            throw new GlobeApiException("globe returned an incomplete burned CD response.");
        }

        return new GlobeBurnShareResult(
            postId,
            collectionEntryId,
            "The burned CD was shared to globe.",
            TryReadBoolean(root, "created", out var created) && created);
    }

    internal async Task<GlobeSongPostConfig> GetSongPostConfigAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        using var request = CreateAuthorizedRequest(HttpMethod.Get, "api/mystral/song-posts/config", token);
        request.Headers.CacheControl = new CacheControlHeaderValue
        {
            NoCache = true,
            NoStore = true
        };
        request.Headers.Pragma.ParseAdd("no-cache");
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        ThrowIfAuthenticationRejected(response);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response, body, "globe couldn't load posting options.");
        }

        using var document = ParseJson(body, "globe returned invalid posting options.");
        var root = UnwrapData(document.RootElement);
        if (root.TryGetProperty("song_post", out var nested) && nested.ValueKind == JsonValueKind.Object)
        {
            root = nested;
        }

        return ReadSongPostConfig(root)
            ?? throw new GlobeApiException("globe returned incomplete posting options.");
    }

    internal async Task<GlobeSongPostResult> CreateSongPostAsync(
        string token,
        GlobeSongPostRequest post,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(post);

        using var request = CreateJsonRequest(
            HttpMethod.Post,
            "api/mystral/song-posts",
            new SongPostPayload
            {
                Track = post.Track,
                Artist = post.Artist,
                Album = string.IsNullOrWhiteSpace(post.Album) ? null : post.Album,
                Text = string.IsNullOrWhiteSpace(post.Text) ? null : post.Text,
                Visibility = post.Visibility,
                Url = string.IsNullOrWhiteSpace(post.TrackUrl) ? null : post.TrackUrl,
                Cover = post.Cover is null ? null : CreateCoverDataUrl(post.Cover)
            });
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", NormalizeToken(token));

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var errorCode = response.IsSuccessStatusCode ? string.Empty : ReadErrorCode(body);
        if (response.StatusCode == HttpStatusCode.Unauthorized
            || (response.StatusCode == HttpStatusCode.Forbidden && !IsAccountPostingRestrictionCode(errorCode)))
        {
            ThrowIfAuthenticationRejected(response);
        }

        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response, body, "globe couldn't post this track.");
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            throw new GlobeApiException("globe didn't confirm that your post was created.");
        }

        using var document = ParseJson(body, "globe returned an invalid song post response.");
        var root = UnwrapData(document.RootElement);
        if (!ReadBoolean(root, "posted"))
        {
            throw new GlobeApiException("globe didn't confirm that your post was created.");
        }

        var postId = ReadString(root, "post_id", "postId");
        if (string.IsNullOrWhiteSpace(postId)
            && root.TryGetProperty("post", out var savedPost)
            && savedPost.ValueKind == JsonValueKind.Object)
        {
            postId = ReadString(savedPost, "id");
        }

        if (string.IsNullOrWhiteSpace(postId))
        {
            throw new GlobeApiException("globe returned an incomplete post response.");
        }

        return new GlobeSongPostResult(postId, "Posted to your globe profile.");
    }

    internal async Task<GlobeTrackInfo> GetTrackInfoAsync(
        string token,
        string artist,
        string track,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(artist);
        ArgumentException.ThrowIfNullOrWhiteSpace(track);

        var query = $"artist={Uri.EscapeDataString(artist.Trim())}&track={Uri.EscapeDataString(track.Trim())}";
        using var request = CreateAuthorizedRequest(HttpMethod.Get, $"api/mystral/track-info?{query}", token);
        request.Headers.CacheControl = new CacheControlHeaderValue
        {
            NoCache = true,
            NoStore = true
        };
        request.Headers.Pragma.ParseAdd("no-cache");

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        ThrowIfAuthenticationRejected(response);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response, body, "globe couldn't load track details right now.");
        }

        using var document = ParseJson(body, "globe returned invalid track information.");
        var root = UnwrapData(document.RootElement);
        return ReadTrackInfo(root, artist.Trim(), track.Trim());
    }

    internal async Task<GlobeTrackRatingResult> RateTrackAsync(
        string token,
        string artist,
        string track,
        int stars,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(artist);
        ArgumentException.ThrowIfNullOrWhiteSpace(track);
        if (stars is < 0 or > GlobeRatingSummary.MaxStars)
        {
            throw new ArgumentOutOfRangeException(
                nameof(stars),
                $"Stars must be from 0 to {GlobeRatingSummary.MaxStars}.");
        }

        using var request = CreateJsonRequest(
            HttpMethod.Put,
            "api/mystral/track-rating",
            new TrackRatingPayload
            {
                Artist = artist.Trim(),
                Track = track.Trim(),
                Stars = stars
            });
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", NormalizeToken(token));

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var errorCode = response.IsSuccessStatusCode ? string.Empty : ReadErrorCode(body);
        if (response.StatusCode == HttpStatusCode.Unauthorized
            || (response.StatusCode == HttpStatusCode.Forbidden && !IsAccountPostingRestrictionCode(errorCode)))
        {
            ThrowIfAuthenticationRejected(response);
        }

        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(
                response,
                body,
                "globe couldn't save your rating.",
                standingRestrictedMessage: FriendlyRatingRestrictionMessage("standing_restricted"));
        }

        using var document = ParseJson(body, "globe returned an invalid track rating response.");
        var root = UnwrapData(document.RootElement);
        if (TryReadBoolean(root, "rated", out var rated) && !rated)
        {
            throw new GlobeApiException("globe didn't confirm that your rating was saved.");
        }

        var rating = ReadRatingSummary(root)
            ?? throw new GlobeApiException("globe returned an incomplete rating response.");
        return new GlobeTrackRatingResult(
            FirstNonEmpty(ReadString(root, "artist"), artist.Trim()),
            FirstNonEmpty(ReadString(root, "track"), track.Trim()),
            ReadString(root, "rating_key", "ratingKey"),
            rating);
    }

    internal async Task<GlobeMusicInfo> GetMusicInfoAsync(
        string token,
        GlobeMusicEntityType entityType,
        string artist,
        string name,
        CancellationToken cancellationToken = default)
    {
        var (normalizedArtist, normalizedName) = ValidateMusicEntityNames(entityType, artist, name);
        var typeValue = ToApiEntityType(entityType);
        var query = entityType == GlobeMusicEntityType.Artist
            ? $"type={typeValue}&name={Uri.EscapeDataString(normalizedName)}"
            : $"type={typeValue}&artist={Uri.EscapeDataString(normalizedArtist)}&name={Uri.EscapeDataString(normalizedName)}";
        using var request = CreateAuthorizedRequest(HttpMethod.Get, $"api/mystral/music-info?{query}", token);
        request.Headers.CacheControl = new CacheControlHeaderValue
        {
            NoCache = true,
            NoStore = true
        };
        request.Headers.Pragma.ParseAdd("no-cache");

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        ThrowIfAuthenticationRejected(response);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response, body, $"globe couldn't load {typeValue} details right now.");
        }

        using var document = ParseJson(body, $"globe returned invalid {typeValue} information.");
        var root = UnwrapData(document.RootElement);
        return ReadMusicInfo(root, entityType, normalizedArtist, normalizedName);
    }

    internal async Task<GlobeMusicRatingResult> RateMusicAsync(
        string token,
        GlobeMusicEntityType entityType,
        string artist,
        string name,
        int stars,
        CancellationToken cancellationToken = default)
    {
        var (normalizedArtist, normalizedName) = ValidateMusicEntityNames(entityType, artist, name);
        if (stars is < 0 or > GlobeRatingSummary.MaxStars)
        {
            throw new ArgumentOutOfRangeException(
                nameof(stars),
                $"Stars must be from 0 to {GlobeRatingSummary.MaxStars}.");
        }

        var typeValue = ToApiEntityType(entityType);
        using var request = CreateJsonRequest(
            HttpMethod.Put,
            "api/mystral/music-rating",
            new MusicRatingPayload
            {
                Type = typeValue,
                Artist = entityType == GlobeMusicEntityType.Artist ? null : normalizedArtist,
                Name = normalizedName,
                Stars = stars
            });
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", NormalizeToken(token));

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var errorCode = response.IsSuccessStatusCode ? string.Empty : ReadErrorCode(body);
        if (response.StatusCode == HttpStatusCode.Unauthorized
            || (response.StatusCode == HttpStatusCode.Forbidden && !IsAccountPostingRestrictionCode(errorCode)))
        {
            ThrowIfAuthenticationRejected(response);
        }

        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(
                response,
                body,
                "globe couldn't save your rating.",
                standingRestrictedMessage: FriendlyRatingRestrictionMessage("standing_restricted", entityType));
        }

        using var document = ParseJson(body, "globe returned an invalid rating response.");
        var root = UnwrapData(document.RootElement);
        if (TryReadBoolean(root, "rated", out var rated) && !rated)
        {
            throw new GlobeApiException("globe didn't confirm that your rating was saved.");
        }

        var rating = ReadRatingSummary(root)
            ?? throw new GlobeApiException("globe returned an incomplete rating response.");
        return new GlobeMusicRatingResult(
            entityType,
            FirstNonEmpty(ReadString(root, "artist"), normalizedArtist),
            FirstNonEmpty(ReadString(root, "name", "track"), normalizedName),
            ReadString(root, "rating_key", "ratingKey"),
            rating);
    }

    /// <summary>
    /// Sends finished plays to globe's listening history; returns how many
    /// globe did not have yet. At most <see cref="MaximumListensPerRequest"/>.
    /// </summary>
    internal async Task<int> SubmitListensAsync(
        string token,
        IReadOnlyList<GlobeListen> listens,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(listens);
        if (listens.Count is 0 or > MaximumListensPerRequest)
        {
            throw new ArgumentOutOfRangeException(nameof(listens), $"Send 1 to {MaximumListensPerRequest} plays at a time.");
        }

        using var request = CreateJsonRequest(
            HttpMethod.Post,
            "api/mystral/listens",
            new ListensPayload
            {
                Listens = listens.Select(listen => new ListenPayload
                {
                    Artist = listen.Artist,
                    Track = listen.Track,
                    Album = string.IsNullOrWhiteSpace(listen.Album) ? null : listen.Album,
                    ListenedAt = listen.ListenedAt,
                    DurationMs = listen.DurationSeconds > 0 ? listen.DurationSeconds * 1000L : null
                }).ToList()
            });
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", NormalizeToken(token));
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        ThrowIfAuthenticationRejected(response);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response, body, "globe could not save your plays.");
        }

        using var document = ParseJson(body, "globe returned an invalid listening response.");
        var root = UnwrapData(document.RootElement);
        return root.TryGetProperty("added", out var added) && added.TryGetInt32(out var count) ? count : 0;
    }

    /// <summary>Tells globe what is playing now; null when playback stopped.</summary>
    internal async Task SetNowPlayingAsync(
        string token,
        GlobeNowPlaying? track,
        CancellationToken cancellationToken = default)
    {
        object payload = track is null
            ? new StoppedPayload()
            : new NowPlayingPayload
            {
                Artist = track.Artist,
                Track = track.Track,
                Album = string.IsNullOrWhiteSpace(track.Album) ? null : track.Album,
                DurationMs = track.DurationSeconds > 0 ? track.DurationSeconds * 1000L : null
            };
        using var request = CreateJsonRequest(HttpMethod.Post, "api/mystral/now-playing", payload);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", NormalizeToken(token));
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        ThrowIfAuthenticationRejected(response);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response, body, "globe could not show what you're playing.");
        }
    }

    /// <summary>
    /// Downloads an avatar image from a trusted globe origin or avatar CDN
    /// without attaching bearer credentials or following cross-origin redirects.
    /// Returns null for untrusted URLs, non-success responses, or oversized payloads.
    /// </summary>
    internal bool TryNormalizeTrustedAvatarUri(string avatarUrl, out Uri normalizedUri)
    {
        normalizedUri = null!;
        if (string.IsNullOrWhiteSpace(avatarUrl) || avatarUrl.Length > MaximumAvatarUrlLength)
        {
            return false;
        }

        if (!Uri.TryCreate(avatarUrl.Trim(), UriKind.RelativeOrAbsolute, out var avatarUri))
        {
            return false;
        }

        avatarUri = avatarUri.IsAbsoluteUri
            ? avatarUri
            : new Uri(BaseUri, avatarUri);
        if (!AppMetadata.IsTrustedGlobeAvatarUri(avatarUri, BaseUri))
        {
            return false;
        }

        normalizedUri = avatarUri;
        return true;
    }

    internal async Task<byte[]?> DownloadAvatarBytesAsync(
        string avatarUrl,
        CancellationToken cancellationToken = default)
    {
        return (await DownloadAvatarWithOutcomeAsync(avatarUrl, cancellationToken)).Value;
    }

    internal async Task<AssetFetchResult<byte[]>> DownloadAvatarWithOutcomeAsync(
        string avatarUrl,
        CancellationToken cancellationToken = default)
    {
        if (!TryNormalizeTrustedAvatarUri(avatarUrl, out var avatarUri))
        {
            return AssetFetchResult<byte[]>.Empty;
        }

        var client = _avatarHttpClient ?? _httpClient;
        using var request = new HttpRequestMessage(HttpMethod.Get, avatarUri);
        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return AssetFetchResult<byte[]>.Failure(
                LoadingFailureClassifier.ClassifyHttpStatus(response.StatusCode));
        }

        if (response.RequestMessage?.RequestUri is { } finalUri
            && !AppMetadata.IsTrustedGlobeAvatarUri(finalUri, BaseUri))
        {
            return AssetFetchResult<byte[]>.Failure(LoadingStatusIcon.Error);
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (!string.IsNullOrWhiteSpace(mediaType)
            && !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            && !mediaType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase))
        {
            return AssetFetchResult<byte[]>.Failure(LoadingStatusIcon.Error);
        }

        if (response.Content.Headers.ContentLength is > MaximumAvatarDownloadBytes)
        {
            return AssetFetchResult<byte[]>.Failure(LoadingStatusIcon.Error);
        }

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await input.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0)
            {
                return output.Length > 0
                    ? AssetFetchResult<byte[]>.Success(output.ToArray())
                    : AssetFetchResult<byte[]>.Failure(LoadingStatusIcon.Error);
            }

            if (output.Length + read > MaximumAvatarDownloadBytes)
            {
                return AssetFetchResult<byte[]>.Failure(LoadingStatusIcon.Error);
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
            _avatarHttpClient?.Dispose();
        }
    }

    private GlobeProfile ReadProfile(JsonElement root)
    {
        var source = root;
        if (root.TryGetProperty("profile", out var profile) && profile.ValueKind == JsonValueKind.Object)
        {
            source = profile;
        }

        var username = ReadString(source, "username").Trim().TrimStart('@');
        if (string.IsNullOrWhiteSpace(username) || username.Length > MaximumUsernameLength)
        {
            throw new GlobeApiException("globe did not return the linked username.");
        }

        var avatarUrl = ReadString(source, "avatar_url", "avatarUrl", "profile_picture", "profilePicture");
        if (avatarUrl.Length > MaximumAvatarUrlLength)
        {
            avatarUrl = string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(avatarUrl))
        {
            if (!Uri.TryCreate(avatarUrl, UriKind.RelativeOrAbsolute, out var avatarUri))
            {
                avatarUrl = string.Empty;
            }
            else
            {
                avatarUri = avatarUri.IsAbsoluteUri
                    ? avatarUri
                    : new Uri(BaseUri, avatarUri);
                avatarUrl = AppMetadata.IsTrustedGlobeAvatarUri(avatarUri, BaseUri)
                    ? avatarUri.AbsoluteUri
                    : string.Empty;
            }
        }

        var displayName = ReadString(source, "name", "display_name", "displayName").Trim();
        if (displayName.Length > MaximumDisplayNameLength)
        {
            displayName = displayName[..MaximumDisplayNameLength];
        }

        GlobeSongPostConfig? songPostConfig = null;
        if (source.TryGetProperty("song_post", out var songPostElement)
            && songPostElement.ValueKind == JsonValueKind.Object)
        {
            songPostConfig = ReadSongPostConfig(songPostElement);
        }

        return new GlobeProfile(
            username,
            displayName,
            avatarUrl,
            ReadInteger(source, "cd_count", "burn_count", "cdCount", "burnCount"),
            songPostConfig);
    }

    private static GlobeSongPostConfig? ReadSongPostConfig(JsonElement source)
    {
        var maxLength = ReadInteger(source, "max_length", "maxLength", "post_max_length", "postMaxLength");
        if (maxLength <= 0)
        {
            return null;
        }

        maxLength = Math.Min(maxLength, 10_000);
        if (!source.TryGetProperty("visibilities", out var visibilitiesElement)
            || visibilitiesElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var options = new List<GlobePostVisibilityOption>();
        var seenValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in visibilitiesElement.EnumerateArray())
        {
            if (options.Count >= 20)
            {
                break;
            }

            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var value = ReadString(item, "value").Trim();
            var label = ReadString(item, "label").Trim();
            if (string.IsNullOrWhiteSpace(value)
                || value.Length > 64
                || string.IsNullOrWhiteSpace(label)
                || label.Length > 80
                || !seenValues.Add(value))
            {
                continue;
            }

            options.Add(new GlobePostVisibilityOption(value, label));
        }

        if (options.Count == 0)
        {
            return null;
        }

        var defaultVisibility = ReadString(source, "default_visibility", "defaultVisibility").Trim();
        if (string.IsNullOrWhiteSpace(defaultVisibility)
            || !options.Any(option => string.Equals(option.Value, defaultVisibility, StringComparison.OrdinalIgnoreCase)))
        {
            defaultVisibility = options[0].Value;
        }

        var canPost = !TryReadBoolean(source, "can_post", out var parsedCanPost) || parsedCanPost;
        var restrictionCode = ReadString(source, "restriction_code", "restrictionCode").Trim();

        return new GlobeSongPostConfig(
            maxLength,
            defaultVisibility,
            options,
            canPost,
            restrictionCode);
    }

    private GlobeTrackInfo ReadTrackInfo(JsonElement root, string fallbackArtist, string fallbackTrack)
    {
        var music = ReadMusicInfo(root, GlobeMusicEntityType.Track, fallbackArtist, fallbackTrack);
        return new GlobeTrackInfo(
            music.Artist,
            music.Name,
            music.RatingKey,
            music.Rating,
            music.Stats,
            music.Fans,
            music.Posts,
            music.CanRate,
            music.RestrictionCode);
    }

    private GlobeMusicInfo ReadMusicInfo(
        JsonElement root,
        GlobeMusicEntityType entityType,
        string fallbackArtist,
        string fallbackName)
    {
        var name = FirstNonEmpty(ReadString(root, "name", "track"), fallbackName);
        var artist = entityType == GlobeMusicEntityType.Artist
            ? FirstNonEmpty(ReadString(root, "artist"), FirstNonEmpty(name, fallbackArtist))
            : FirstNonEmpty(ReadString(root, "artist"), fallbackArtist);
        var ratingKey = ReadString(root, "rating_key", "ratingKey");
        var rating = ReadRatingSummary(root) ?? GlobeRatingSummary.Empty;
        var canRate = !TryReadBoolean(root, "can_rate", out var parsedCanRate) || parsedCanRate;
        var restrictionCode = ReadString(root, "restriction_code", "restrictionCode").Trim();

        var stats = GlobeTrackStats.Empty;
        if (root.TryGetProperty("stats", out var statsElement) && statsElement.ValueKind == JsonValueKind.Object)
        {
            stats = new GlobeTrackStats(
                ReadLong(statsElement, "plays", "playcount", "play_count"),
                ReadLong(statsElement, "listeners", "listener_count", "fan_count", "fanCount"),
                ReadLong(statsElement, "user_plays", "userPlays"));
        }

        var fans = new List<GlobeTrackFan>();
        if (root.TryGetProperty("fans", out var fansElement) && fansElement.ValueKind == JsonValueKind.Array)
        {
            var seenUsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in fansElement.EnumerateArray())
            {
                if (fans.Count >= 12)
                {
                    break;
                }

                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var username = ReadString(item, "username").Trim().TrimStart('@');
                if (string.IsNullOrWhiteSpace(username)
                    || username.Length > MaximumUsernameLength
                    || !seenUsers.Add(username))
                {
                    continue;
                }

                var displayName = ReadString(item, "name", "display_name", "displayName").Trim();
                if (displayName.Length > MaximumDisplayNameLength)
                {
                    displayName = displayName[..MaximumDisplayNameLength];
                }

                var avatarUrl = SanitizeAvatarUrl(ReadString(item, "avatar_url", "avatarUrl", "picture"));
                var plays = ReadLong(item, "plays", "playcount");
                var status = ReadString(item, "status").Trim().ToLowerInvariant();
                var hasOnlineFlag = TryReadBoolean(item, "is_online", out var isOnline)
                    || TryReadBoolean(item, "isOnline", out isOnline);
                if (!hasOnlineFlag)
                {
                    isOnline = status is not ("" or "offline" or "invisible");
                }

                if (string.IsNullOrWhiteSpace(status))
                {
                    status = isOnline ? "online" : "offline";
                }

                fans.Add(new GlobeTrackFan(username, displayName, avatarUrl, plays, isOnline, status));
            }
        }

        var posts = new List<GlobeTrackPost>();
        if (root.TryGetProperty("posts", out var postsElement) && postsElement.ValueKind == JsonValueKind.Array)
        {
            var seenPosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in postsElement.EnumerateArray())
            {
                if (posts.Count >= 8)
                {
                    break;
                }

                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var postId = ReadString(item, "id", "post_id", "postId").Trim();
                var username = ReadString(item, "username").Trim().TrimStart('@');
                if (string.IsNullOrWhiteSpace(postId)
                    || string.IsNullOrWhiteSpace(username)
                    || username.Length > MaximumUsernameLength
                    || !seenPosts.Add(postId))
                {
                    continue;
                }

                var trackName = ReadString(item, "name", "track").Trim();
                var createdAt = ReadString(item, "created_at", "createdAt").Trim();
                posts.Add(new GlobeTrackPost(postId, username, trackName, createdAt));
            }
        }

        return new GlobeMusicInfo(
            entityType,
            artist,
            name,
            ratingKey,
            rating,
            stats,
            fans,
            posts,
            canRate,
            restrictionCode);
    }

    internal static (string Artist, string Name) ValidateMusicEntityNames(
        GlobeMusicEntityType entityType,
        string artist,
        string name)
    {
        if (entityType == GlobeMusicEntityType.Artist)
        {
            var resolved = !string.IsNullOrWhiteSpace(name) ? name.Trim() : artist?.Trim() ?? string.Empty;
            if (resolved.Length == 0)
            {
                throw new ArgumentException("Artist name is required.", nameof(name));
            }

            return (resolved, resolved);
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(artist);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return (artist.Trim(), name.Trim());
    }

    private static string ToApiEntityType(GlobeMusicEntityType entityType) =>
        entityType switch
        {
            GlobeMusicEntityType.Artist => "artist",
            GlobeMusicEntityType.Album => "album",
            _ => "track"
        };

    private static GlobeRatingSummary? ReadRatingSummary(JsonElement root)
    {
        var source = root;
        if (root.TryGetProperty("rating", out var nested) && nested.ValueKind == JsonValueKind.Object)
        {
            source = nested;
        }
        else if (!root.TryGetProperty("average", out _)
                 && !root.TryGetProperty("count", out _)
                 && !root.TryGetProperty("distribution", out _))
        {
            return null;
        }

        var average = Math.Clamp(ReadDouble(source, "average"), 0, GlobeRatingSummary.MaxStars);
        var count = ReadInteger(source, "count");
        var mine = Math.Clamp(ReadInteger(source, "mine"), 0, GlobeRatingSummary.MaxStars);

        var distribution = new int[GlobeRatingSummary.MaxStars];
        if (source.TryGetProperty("distribution", out var distElement) && distElement.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var entry in distElement.EnumerateArray())
            {
                if (index >= GlobeRatingSummary.MaxStars)
                {
                    break;
                }

                if (entry.ValueKind == JsonValueKind.Number && entry.TryGetInt32(out var bucket))
                {
                    distribution[index] = Math.Max(0, bucket);
                }
                else if (entry.ValueKind == JsonValueKind.String
                         && int.TryParse(entry.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out bucket))
                {
                    distribution[index] = Math.Max(0, bucket);
                }

                index++;
            }
        }

        if (count == 0)
        {
            var distributionSum = distribution.Sum();
            if (distributionSum > 0)
            {
                count = distributionSum;
            }
        }

        return new GlobeRatingSummary(average, count, mine, distribution);
    }

    private string SanitizeAvatarUrl(string avatarUrl)
    {
        if (string.IsNullOrWhiteSpace(avatarUrl) || avatarUrl.Length > MaximumAvatarUrlLength)
        {
            return string.Empty;
        }

        if (!Uri.TryCreate(avatarUrl, UriKind.RelativeOrAbsolute, out var avatarUri))
        {
            return string.Empty;
        }

        avatarUri = avatarUri.IsAbsoluteUri
            ? avatarUri
            : new Uri(BaseUri, avatarUri);
        return AppMetadata.IsTrustedGlobeAvatarUri(avatarUri, BaseUri)
            ? avatarUri.AbsoluteUri
            : string.Empty;
    }

    private HttpRequestMessage CreateAuthorizedRequest(HttpMethod method, string relativePath, string token)
    {
        var request = new HttpRequestMessage(method, new Uri(BaseUri, relativePath));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", NormalizeToken(token));
        return request;
    }

    private HttpRequestMessage CreateJsonRequest<T>(HttpMethod method, string relativePath, T payload)
    {
        return new HttpRequestMessage(method, new Uri(BaseUri, relativePath))
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json")
        };
    }

    private static string NormalizeToken(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        return token.Trim();
    }

    private static void ValidatePkceValue(string value, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        if (value.Length is < 43 or > 128
            || value.Any(character =>
                !char.IsAsciiLetterOrDigit(character)
                && character is not ('-' or '_' or '.' or '~')))
        {
            throw new ArgumentException("The PKCE value is invalid.", parameterName);
        }
    }

    private static void ThrowIfAuthenticationRejected(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new GlobeAuthenticationException(
                "Your globe account is no longer linked.",
                response.StatusCode);
        }
    }

    private static GlobeApiException CreateApiException(
        HttpResponseMessage response,
        string body,
        string fallback,
        string? standingRestrictedMessage = null)
    {
        var retryAfter = response.Headers.RetryAfter?.Delta;
        if (retryAfter is null && response.Headers.RetryAfter?.Date is { } retryDate)
        {
            retryAfter = retryDate - DateTimeOffset.UtcNow;
            if (retryAfter < TimeSpan.Zero)
            {
                retryAfter = TimeSpan.Zero;
            }
        }

        var errorCode = ReadErrorCode(body);
        return new GlobeApiException(
            FriendlyErrorMessage(response.StatusCode, errorCode, fallback, standingRestrictedMessage),
            response.StatusCode,
            errorCode,
            retryAfter);
    }

    private static string FriendlyErrorMessage(
        HttpStatusCode statusCode,
        string errorCode,
        string fallback,
        string? standingRestrictedMessage = null)
    {
        var code = errorCode.Trim().ToLowerInvariant();
        if (statusCode == HttpStatusCode.TooManyRequests || code == "too_many_requests")
        {
            return "globe is receiving too many requests. Please wait a moment and try again.";
        }

        if (code == "invalid_cover")
        {
            return "globe couldn't use the cover image. Choose another image and try again.";
        }

        if (code is "cover_validation_busy" or "cover_storage_unavailable")
        {
            return "globe couldn't process the cover right now. Please try again.";
        }

        if (code is "invalid_burn" or "invalid_idempotency_key")
        {
            return "globe couldn't share this CD. Check the album details and try again.";
        }

        if (code == "standing_restricted")
        {
            return string.IsNullOrWhiteSpace(standingRestrictedMessage)
                ? "Your globe account can't make song posts right now."
                : standingRestrictedMessage;
        }

        if (code == "account_suspended")
        {
            return "Your globe account is suspended.";
        }

        if (code == "region_unavailable")
        {
            return "globe isn't available for this account's region.";
        }

        if (code == "caption_too_long")
        {
            return "Your message is too long for globe. Shorten it and try again.";
        }

        if (code == "invalid_audience")
        {
            return "Choose a valid privacy setting and try again.";
        }

        if (code == "invalid_song_post")
        {
            return "globe couldn't post this track. Check the track details and try again.";
        }

        if (code == "invalid_rating")
        {
            return "globe couldn't save that rating. Please try again.";
        }

        if (code is "invalid_track" or "invalid_music_target")
        {
            return "globe couldn't look up this music item.";
        }

        if (code is "invalid_link_code"
            or "invalid_code_challenge"
            or "invalid_code_verifier"
            or "link_code_used"
            or "link_code_already_approved"
            or "link_already_completed"
            or "link_not_approved"
            or "desktop_not_waiting"
            or "link_claim_failed"
            or "acknowledgement_failed")
        {
            return "Mystral couldn't complete the account link. Please try again.";
        }

        if (statusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout)
        {
            return "globe is unavailable right now. Please try again.";
        }

        if ((int)statusCode >= 500)
        {
            return "globe couldn't complete the request right now. Please try again.";
        }

        // Every fallback is authored locally for its operation. Server prose is
        // deliberately ignored so internal validation details never reach WPF.
        return fallback;
    }

    private static JsonDocument ParseJson(string json, string message)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new GlobeApiException(message, innerException: ex);
        }
    }

    private static JsonElement UnwrapData(JsonElement root)
    {
        return root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
            ? data
            : root;
    }

    internal static string FriendlyRestrictionMessage(string restrictionCode)
    {
        return restrictionCode.Trim().ToLowerInvariant() switch
        {
            "account_suspended" => "Your globe account is suspended.",
            "region_unavailable" => "globe isn't available for this account's region.",
            _ => "Your globe account can't make song posts right now."
        };
    }

    internal static string FriendlyRatingRestrictionMessage(
        string restrictionCode,
        GlobeMusicEntityType entityType = GlobeMusicEntityType.Track)
    {
        return restrictionCode.Trim().ToLowerInvariant() switch
        {
            "account_suspended" => "Your globe account is suspended.",
            "region_unavailable" => "globe isn't available for this account's region.",
            _ => entityType switch
            {
                GlobeMusicEntityType.Artist => "Your globe account can't rate artists right now.",
                GlobeMusicEntityType.Album => "Your globe account can't rate albums right now.",
                _ => "Your globe account can't rate tracks right now."
            }
        };
    }

    private static bool IsAccountPostingRestrictionCode(string errorCode)
    {
        return errorCode.Trim().ToLowerInvariant() is
            "standing_restricted"
            or "account_suspended"
            or "region_unavailable";
    }

    private static string ReadErrorCode(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var code = ReadString(root, "code", "error_code");
            if (!string.IsNullOrWhiteSpace(code))
            {
                return code;
            }

            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
            {
                return error.GetString() ?? string.Empty;
            }

            if (root.TryGetProperty("error", out error) && error.ValueKind == JsonValueKind.Object)
            {
                return ReadString(error, "code");
            }
        }
        catch (JsonException)
        {
        }

        return string.Empty;
    }

    private static string ReadString(JsonElement element, params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            if (element.TryGetProperty(propertyName, out var property)
                && property.ValueKind == JsonValueKind.String)
            {
                return property.GetString() ?? string.Empty;
            }

            if (element.TryGetProperty(propertyName, out property)
                && property.ValueKind == JsonValueKind.Number)
            {
                return property.GetRawText();
            }
        }

        return string.Empty;
    }

    private static bool ReadBoolean(JsonElement element, string propertyName)
    {
        return TryReadBoolean(element, propertyName, out var value) && value;
    }

    private static bool TryReadBoolean(JsonElement element, string propertyName, out bool value)
    {
        value = false;
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return false;
        }

        if (property.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            value = property.GetBoolean();
            return true;
        }

        return property.ValueKind == JsonValueKind.String
               && bool.TryParse(property.GetString(), out value);
    }

    private static int ReadInteger(JsonElement element, params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            if (!element.TryGetProperty(propertyName, out var property))
            {
                continue;
            }

            if (property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var number))
            {
                return Math.Max(0, number);
            }

            if (property.ValueKind == JsonValueKind.String
                && int.TryParse(property.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
            {
                return Math.Max(0, number);
            }
        }

        return 0;
    }

    private static long ReadLong(JsonElement element, params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            if (!element.TryGetProperty(propertyName, out var property))
            {
                continue;
            }

            if (property.ValueKind == JsonValueKind.Number && property.TryGetInt64(out var number))
            {
                return Math.Max(0, number);
            }

            if (property.ValueKind == JsonValueKind.String
                && long.TryParse(property.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
            {
                return Math.Max(0, number);
            }
        }

        return 0;
    }

    private static double ReadDouble(JsonElement element, params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            if (!element.TryGetProperty(propertyName, out var property))
            {
                continue;
            }

            if (property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var number) && double.IsFinite(number))
            {
                return number;
            }

            if (property.ValueKind == JsonValueKind.String
                && double.TryParse(property.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number)
                && double.IsFinite(number))
            {
                return number;
            }
        }

        return 0;
    }

    private static string FirstNonEmpty(string? first, string fallback)
    {
        return string.IsNullOrWhiteSpace(first) ? fallback : first;
    }

    private static string? CreateCoverDataUrl(byte[] cover)
    {
        if (cover.Length > MaximumCoverBytes)
        {
            return null;
        }

        var mimeType = cover.AsSpan() switch
        {
            var bytes when bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47 }) => "image/png",
            var bytes when bytes.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }) => "image/jpeg",
            var bytes when bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8) => "image/gif",
            var bytes when bytes.Length >= 12
                           && bytes.StartsWith("RIFF"u8)
                           && bytes[8..].StartsWith("WEBP"u8) => "image/webp",
            _ => null
        };
        if (mimeType is null)
        {
            // globe supplies its jewel-case placeholder when no supported
            // cover is sent; an unusual local image must not fail the share.
            return null;
        }

        return $"data:{mimeType};base64,{Convert.ToBase64String(cover)}";
    }

    private static Uri EnsureTrailingSlash(Uri uri)
    {
        return uri.AbsoluteUri.EndsWith("/", StringComparison.Ordinal)
            ? uri
            : new Uri(uri.AbsoluteUri + "/", UriKind.Absolute);
    }

    internal static string? ResolveDeviceName()
    {
        try
        {
            var raw = Environment.MachineName;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var cleaned = new string(raw.Where(static ch => !char.IsControl(ch)).ToArray()).Trim();
            if (cleaned.Length == 0)
            {
                return null;
            }

            return cleaned.Length > 80 ? cleaned[..80] : cleaned;
        }
        catch
        {
            return null;
        }
    }

    private static void AttachClientMetadataHeaders(HttpRequestMessage request)
    {
        var deviceName = ResolveDeviceName();
        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            var asciiHeader = new string(deviceName.Where(static ch => ch is >= (char)0x20 and <= (char)0x7E).ToArray()).Trim();
            if (asciiHeader.Length > 0)
            {
                request.Headers.TryAddWithoutValidation("X-Mystral-Device", asciiHeader);
            }
        }

        if (!string.IsNullOrWhiteSpace(AppMetadata.Version))
        {
            request.Headers.TryAddWithoutValidation("X-Mystral-Version", AppMetadata.Version);
        }
    }

    private sealed class LinkCodePayload
    {
        [JsonPropertyName("link_code")]
        public required string LinkCode { get; init; }

        [JsonPropertyName("code_challenge")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? CodeChallenge { get; init; }

        [JsonPropertyName("code_verifier")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? CodeVerifier { get; init; }

        [JsonPropertyName("device_name")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? DeviceName { get; init; }

        [JsonPropertyName("client_version")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ClientVersion { get; init; }
    }

    private sealed class ListensPayload
    {
        [JsonPropertyName("listens")]
        public required List<ListenPayload> Listens { get; init; }
    }

    private sealed class ListenPayload
    {
        [JsonPropertyName("artist")]
        public required string Artist { get; init; }

        [JsonPropertyName("track")]
        public required string Track { get; init; }

        [JsonPropertyName("album")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Album { get; init; }

        [JsonPropertyName("listened_at")]
        public long ListenedAt { get; init; }

        [JsonPropertyName("duration_ms")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public long? DurationMs { get; init; }
    }

    private sealed class NowPlayingPayload
    {
        [JsonPropertyName("artist")]
        public required string Artist { get; init; }

        [JsonPropertyName("track")]
        public required string Track { get; init; }

        [JsonPropertyName("album")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Album { get; init; }

        [JsonPropertyName("duration_ms")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public long? DurationMs { get; init; }
    }

    private sealed class StoppedPayload
    {
        [JsonPropertyName("playing")]
        public bool Playing { get; init; }
    }

    private sealed class BurnPayload
    {
        [JsonPropertyName("client_burn_id")]
        public required string BurnId { get; init; }

        [JsonPropertyName("album")]
        public required string Album { get; init; }

        [JsonPropertyName("artist")]
        public required string Artist { get; init; }

        [JsonPropertyName("burned_at")]
        public required string BurnedAt { get; init; }

        [JsonPropertyName("track_count")]
        public int TrackCount { get; init; }

        [JsonPropertyName("cover")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Cover { get; init; }
    }

    private sealed class SongPostPayload
    {
        [JsonPropertyName("track")]
        public required string Track { get; init; }

        [JsonPropertyName("artist")]
        public required string Artist { get; init; }

        [JsonPropertyName("album")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Album { get; init; }

        [JsonPropertyName("text")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Text { get; init; }

        [JsonPropertyName("visibility")]
        public required string Visibility { get; init; }

        [JsonPropertyName("url")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Url { get; init; }

        [JsonPropertyName("cover")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Cover { get; init; }
    }

    private sealed class TrackRatingPayload
    {
        [JsonPropertyName("artist")]
        public required string Artist { get; init; }

        [JsonPropertyName("track")]
        public required string Track { get; init; }

        [JsonPropertyName("stars")]
        public int Stars { get; init; }
    }

    private sealed class MusicRatingPayload
    {
        [JsonPropertyName("type")]
        public required string Type { get; init; }

        [JsonPropertyName("artist")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Artist { get; init; }

        [JsonPropertyName("name")]
        public required string Name { get; init; }

        [JsonPropertyName("stars")]
        public int Stars { get; init; }
    }
}
