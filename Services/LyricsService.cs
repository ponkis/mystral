using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mystral.Configuration;
using Mystral.Models;
using Mystral.Parsing;

namespace Mystral.Services;

public sealed partial class LyricsService : IDisposable
{
    private static readonly Uri DefaultLrclibBaseAddress = new("https://lrclib.net");
    private static readonly Uri DefaultLyricsPlusBaseAddress = new("https://lyricsplus.binimum.org");
    private static readonly TimeSpan LyricsPlusTimeout = TimeSpan.FromSeconds(6);
    private const double AutoMaxLyricsPlusDurationDeltaSeconds = 5.0;
    private const double ExplicitMaxLyricsPlusDurationDeltaSeconds = 12.0;

    private static readonly string[] VersionQualifiers =
    [
        "live",
        "remix",
        "acoustic",
        "instrumental",
        "karaoke",
        "sped up",
        "slowed",
        "nightcore",
        "a cappella",
        "acapella",
        "demo"
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly HttpClient? _lyricsPlusHttpClient;
    private readonly AssetCacheService? _assetCache;
    private readonly object _cacheSync = new();
    private readonly Dictionary<string, LyricsResult> _cache = new(StringComparer.OrdinalIgnoreCase);

    public PlayerLyricsProvider Provider { get; set; } = PlayerLyricsProvider.Auto;

    public LyricsService(AssetCacheService? assetCache = null)
        : this(
            new HttpClient
            {
                BaseAddress = DefaultLrclibBaseAddress,
                Timeout = TimeSpan.FromSeconds(28)
            },
            new HttpClient
            {
                BaseAddress = DefaultLyricsPlusBaseAddress,
                Timeout = LyricsPlusTimeout
            },
            assetCache)
    {
    }

    public static LyricsService CreateLrclibOnly(AssetCacheService? assetCache = null)
    {
        return new LyricsService(
            new HttpClient
            {
                BaseAddress = DefaultLrclibBaseAddress,
                Timeout = TimeSpan.FromSeconds(28)
            },
            lyricsPlusHttpClient: null,
            assetCache: assetCache);
    }

    internal LyricsService(HttpClient httpClient, AssetCacheService? assetCache = null)
        : this(httpClient, lyricsPlusHttpClient: null, assetCache: assetCache)
    {
    }

    internal LyricsService(
        HttpClient httpClient,
        HttpClient? lyricsPlusHttpClient,
        AssetCacheService? assetCache = null)
    {
        _httpClient = httpClient;
        _httpClient.BaseAddress ??= DefaultLrclibBaseAddress;
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(AppMetadata.UserAgent);

        _lyricsPlusHttpClient = lyricsPlusHttpClient;
        if (_lyricsPlusHttpClient is not null)
        {
            _lyricsPlusHttpClient.BaseAddress ??= DefaultLyricsPlusBaseAddress;
            _lyricsPlusHttpClient.DefaultRequestHeaders.UserAgent.ParseAdd(AppMetadata.UserAgent);
        }

        _assetCache = assetCache;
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
        }
    }

    private void AssetCache_CacheCleared(object? sender, AssetCacheClearedEventArgs e)
    {
        if (e.Contains(AssetCacheCategory.Lyrics))
        {
            ClearMemoryCache();
        }
    }

    public static string CreateTrackKey(MediaSnapshot snapshot)
    {
        if (!snapshot.HasSession)
        {
            return string.Empty;
        }

        snapshot = AppleMusicMediaMetadata.NormalizeLyricsLookup(snapshot);
        return $"{NormalizeKey(snapshot.Title)}|{NormalizeKey(snapshot.Artist)}|{NormalizeKey(snapshot.Album)}";
    }

    public Task<LyricsResult> GetLyricsAsync(MediaSnapshot snapshot, CancellationToken cancellationToken)
    {
        return GetLyricsAsync(snapshot, Provider, cancellationToken);
    }

    public async Task<LyricsResult> GetLyricsAsync(
        MediaSnapshot snapshot,
        PlayerLyricsProvider provider,
        CancellationToken cancellationToken,
        bool refresh = false)
    {
        if (!Enum.IsDefined(provider))
        {
            provider = PlayerLyricsProvider.Auto;
        }

        snapshot = AppleMusicMediaMetadata.NormalizeLyricsLookup(snapshot);
        var key = CreateTrackKey(snapshot);
        if (string.IsNullOrWhiteSpace(key) || !snapshot.HasSession || string.IsNullOrWhiteSpace(snapshot.Title))
        {
            return LyricsResult.Empty;
        }

        var cacheKey = $"{provider}|{key}";
        lock (_cacheSync)
        {
            if (!refresh && _cache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }
        }

        var diskKey = $"lyrics:{cacheKey}";
        var diskCached = refresh ? null : _assetCache?.TryGetJson<LyricsResult>(AssetCacheCategory.Lyrics, diskKey);
        if (diskCached is not null && IsPersistableLyricsResult(diskCached))
        {
            // A cached track may have been fetched with a different UI language.
            diskCached = diskCached with
            {
                Message = diskCached.Status switch
                {
                    LyricsStatus.Synced => Loc.Get("SyncedLyrics"),
                    LyricsStatus.Plain => Loc.Get("UnsyncedLyrics"),
                    _ => Loc.Get("InstrumentalTrack")
                }
            };
            lock (_cacheSync)
            {
                _cache[cacheKey] = diskCached;
            }

            return diskCached;
        }

        var result = await FetchLyricsAsync(snapshot, provider, cancellationToken);
        // A failed manual refresh must not evict a playable cached result.
        if (refresh && !IsPersistableLyricsResult(result)) return result;
        lock (_cacheSync)
        {
            _cache[cacheKey] = result;
        }

        if (IsPersistableLyricsResult(result))
        {
            _assetCache?.SetJson(AssetCacheCategory.Lyrics, diskKey, result, AssetCacheService.LyricsTtl);
        }

        return result;
    }

    private static bool IsPersistableLyricsResult(LyricsResult result) =>
        result.Status is LyricsStatus.Synced or LyricsStatus.Plain or LyricsStatus.Instrumental;

    public Task<LyricsResult> GetLyricsAsync(
        string title,
        string artist,
        string album,
        TimeSpan duration,
        CancellationToken cancellationToken)
    {
        return GetLyricsAsync(title, artist, album, duration, Provider, cancellationToken);
    }

    public Task<LyricsResult> GetLyricsAsync(
        string title,
        string artist,
        string album,
        TimeSpan duration,
        PlayerLyricsProvider provider,
        CancellationToken cancellationToken)
    {
        var snapshot = MediaSnapshot.Empty with
        {
            HasSession = true,
            Title = title,
            Artist = artist,
            Album = album,
            Duration = duration
        };
        return GetLyricsAsync(snapshot, provider, cancellationToken);
    }

    private async Task<LyricsResult> FetchLyricsAsync(
        MediaSnapshot snapshot,
        PlayerLyricsProvider provider,
        CancellationToken cancellationToken)
    {
        var durationSeconds = Math.Max(0, (int)Math.Round(snapshot.Duration.TotalSeconds));
        if (provider == PlayerLyricsProvider.LyricsPlus)
        {
            var explicitRich = await TryGetLyricsPlusAsync(
                snapshot,
                durationSeconds,
                ExplicitMaxLyricsPlusDurationDeltaSeconds,
                propagateErrors: true,
                cancellationToken);
            return explicitRich ?? LyricsResult.NotFound;
        }

        if (provider == PlayerLyricsProvider.Auto)
        {
            var rich = await TryGetLyricsPlusAsync(
                snapshot,
                durationSeconds,
                AutoMaxLyricsPlusDurationDeltaSeconds,
                propagateErrors: false,
                cancellationToken);
            if (rich is not null)
            {
                return rich;
            }
        }

        var exact = await GetExactAsync(snapshot, durationSeconds, cancellationToken);
        if (exact is not null)
        {
            return ToResult(exact);
        }

        var searched = await SearchAsync(snapshot, durationSeconds, cancellationToken);
        return searched is not null ? ToResult(searched) : LyricsResult.NotFound;
    }

    private async Task<LyricsResult?> TryGetLyricsPlusAsync(
        MediaSnapshot snapshot,
        int durationSeconds,
        double maxDurationDeltaSeconds,
        bool propagateErrors,
        CancellationToken cancellationToken)
    {
        if (_lyricsPlusHttpClient is null
            || string.IsNullOrWhiteSpace(snapshot.Title)
            || string.IsNullOrWhiteSpace(snapshot.Artist))
        {
            return null;
        }

        var query = new Dictionary<string, string>
        {
            ["title"] = CleanSearchTerm(snapshot.Title),
            ["artist"] = CleanSearchTerm(snapshot.Artist),
            ["source"] = "apple,lyricsplus"
        };

        if (!string.IsNullOrWhiteSpace(snapshot.Album))
        {
            query["album"] = CleanSearchTerm(snapshot.Album);
        }

        if (durationSeconds > 0)
        {
            query["duration"] = durationSeconds.ToString(CultureInfo.InvariantCulture);
        }

        var path = "/v2/lyrics/get?" + string.Join("&", query
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
            .Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));

        try
        {
            using var response = await _lyricsPlusHttpClient.GetAsync(path, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                if (propagateErrors)
                {
                    response.EnsureSuccessStatusCode();
                }

                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var parsed = await LyricsPlusParser.ParseAsync(stream, cancellationToken);
            if (parsed is null || !IsConfidentLyricsPlusMatch(snapshot, durationSeconds, parsed, maxDurationDeltaSeconds))
            {
                return null;
            }

            var trackInfo = new LyricsTrackInfo(
                string.IsNullOrWhiteSpace(parsed.Title) ? snapshot.Title.Trim() : parsed.Title,
                string.IsNullOrWhiteSpace(parsed.Artist) ? snapshot.Artist.Trim() : parsed.Artist,
                string.IsNullOrWhiteSpace(parsed.Album) ? snapshot.Album.Trim() : parsed.Album,
                parsed.DurationSeconds > 0 ? parsed.DurationSeconds : durationSeconds,
                parsed.SourceName);

            return LyricsResult.Synced(
                parsed.Lines,
                trackInfo,
                parsed.SyncedLrcText,
                parsed.PlainText);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception) when (!propagateErrors)
        {
            // Fall back cleanly to LRCLIB whenever the community multi-singer endpoint is unavailable or times out.
            return null;
        }
    }

    internal static bool IsConfidentLyricsPlusMatch(
        MediaSnapshot snapshot,
        int requestedDurationSeconds,
        ParsedLyricsPlus parsed,
        double maxDurationDeltaSeconds = AutoMaxLyricsPlusDurationDeltaSeconds)
    {
        if (parsed.Lines.Count == 0)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(parsed.Title)
            && !TitlesMatch(CleanSearchTerm(snapshot.Title), parsed.Title))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(parsed.Artist)
            && !ArtistsMatch(snapshot.Artist, parsed.Artist))
        {
            return false;
        }

        if (requestedDurationSeconds > 0)
        {
            if (parsed.DurationSeconds > 0)
            {
                if (Math.Abs(parsed.DurationSeconds - requestedDurationSeconds) > maxDurationDeltaSeconds)
                {
                    return false;
                }
            }
            else if (parsed.Lines[^1].Time.TotalSeconds > requestedDurationSeconds + 15.0)
            {
                return false;
            }
        }

        return true;
    }

    private static bool TitlesMatch(string requested, string returned)
    {
        var reqFolded = FoldText(requested);
        var retFolded = FoldText(returned);
        if (string.IsNullOrEmpty(reqFolded) || string.IsNullOrEmpty(retFolded))
        {
            return true;
        }

        foreach (var qualifier in VersionQualifiers)
        {
            if (ContainsWholePhrase(reqFolded, qualifier) != ContainsWholePhrase(retFolded, qualifier))
            {
                return false;
            }
        }

        var reqBase = NormalizeTitleCore(reqFolded);
        var retBase = NormalizeTitleCore(retFolded);
        if (string.IsNullOrEmpty(reqBase) || string.IsNullOrEmpty(retBase))
        {
            return reqFolded == retFolded;
        }

        if (reqBase == retBase)
        {
            return true;
        }

        if ((reqBase.Length >= 3 && retBase.Contains(reqBase, StringComparison.Ordinal))
            || (retBase.Length >= 3 && reqBase.Contains(retBase, StringComparison.Ordinal)))
        {
            return true;
        }

        var reqTokens = SplitAlphaNumericTokens(reqBase);
        var retTokens = SplitAlphaNumericTokens(retBase);
        if (reqTokens.Count == 0 || retTokens.Count == 0)
        {
            return false;
        }

        var overlap = reqTokens.Count(token => retTokens.Contains(token));
        var denominator = Math.Max(reqTokens.Count, retTokens.Count);
        return overlap > 0 && ((double)overlap / denominator) >= 0.6;
    }

    private static bool ArtistsMatch(string requested, string returned)
    {
        var reqCredits = SplitArtistCredits(requested);
        var retCredits = SplitArtistCredits(returned);
        if (reqCredits.Count == 0 || retCredits.Count == 0)
        {
            return true;
        }

        foreach (var req in reqCredits)
        {
            foreach (var ret in retCredits)
            {
                if (req == ret)
                {
                    return true;
                }

                if (req.Length >= 2 && ret.Length >= 2
                    && (ret.Contains(req, StringComparison.Ordinal) || req.Contains(ret, StringComparison.Ordinal)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static List<string> SplitArtistCredits(string value)
    {
        var folded = FoldText(value);
        if (string.IsNullOrEmpty(folded))
        {
            return [];
        }

        var parts = ArtistSeparatorRegex().Split(folded);
        var result = new List<string>();
        foreach (var part in parts)
        {
            var cleaned = StripPunctuation(part);
            if (!string.IsNullOrEmpty(cleaned))
            {
                result.Add(cleaned);
            }
        }

        var combined = StripPunctuation(folded);
        if (!string.IsNullOrEmpty(combined) && !result.Contains(combined))
        {
            result.Add(combined);
        }

        return result;
    }

    private static string NormalizeTitleCore(string foldedTitle)
    {
        var stripped = ParentheticalRegex().Replace(foldedTitle, " ");
        var dashIndex = stripped.IndexOf(" - ", StringComparison.Ordinal);
        if (dashIndex > 0)
        {
            stripped = stripped[..dashIndex];
        }

        return StripPunctuation(stripped);
    }

    private static HashSet<string> SplitAlphaNumericTokens(string value)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Length > 0)
            {
                set.Add(token);
            }
        }

        return set;
    }

    private static bool ContainsWholePhrase(string text, string phrase)
    {
        var index = 0;
        while ((index = text.IndexOf(phrase, index, StringComparison.Ordinal)) >= 0)
        {
            var beforeOk = index == 0 || !char.IsLetterOrDigit(text[index - 1]);
            var afterIndex = index + phrase.Length;
            var afterOk = afterIndex >= text.Length || !char.IsLetterOrDigit(text[afterIndex]);
            if (beforeOk && afterOk)
            {
                return true;
            }

            index += phrase.Length;
        }

        return false;
    }

    private static string FoldText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    private static string StripPunctuation(string value)
    {
        var builder = new StringBuilder(value.Length);
        var pendingSpace = false;
        foreach (var c in value)
        {
            if (char.IsLetterOrDigit(c))
            {
                if (pendingSpace && builder.Length > 0)
                {
                    builder.Append(' ');
                }

                pendingSpace = false;
                builder.Append(c);
            }
            else if (c is '\'' or '\u2019')
            {
                // Keep contractions together ("don't" -> "dont").
                continue;
            }
            else
            {
                pendingSpace = true;
            }
        }

        return builder.ToString();
    }

    [GeneratedRegex(@"\s*(?:,|&|;|/|\bfeat\.?|\bft\.?|\bfeaturing\b|\bwith\b|\bx\b|\band\b)\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtistSeparatorRegex();

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*[\)\]]", RegexOptions.CultureInvariant)]
    private static partial Regex ParentheticalRegex();

    private async Task<LrclibLyrics?> GetExactAsync(
        MediaSnapshot snapshot,
        int durationSeconds,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(snapshot.Artist)
            || string.IsNullOrWhiteSpace(snapshot.Album)
            || durationSeconds <= 0)
        {
            return null;
        }

        var query = new Dictionary<string, string>
        {
            ["track_name"] = CleanSearchTerm(snapshot.Title),
            ["artist_name"] = CleanSearchTerm(snapshot.Artist),
            ["album_name"] = CleanSearchTerm(snapshot.Album),
            ["duration"] = durationSeconds.ToString(CultureInfo.InvariantCulture)
        };

        var exact = await GetJsonAsync<LrclibLyrics>("/api/get", query, cancellationToken);
        return exact is not null && HasAnyLyrics(exact) ? exact : null;
    }

    private async Task<LrclibLyrics?> SearchAsync(
        MediaSnapshot snapshot,
        int durationSeconds,
        CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string>
        {
            ["track_name"] = CleanSearchTerm(snapshot.Title)
        };

        if (!string.IsNullOrWhiteSpace(snapshot.Artist))
        {
            query["artist_name"] = CleanSearchTerm(snapshot.Artist);
        }

        if (!string.IsNullOrWhiteSpace(snapshot.Album))
        {
            query["album_name"] = CleanSearchTerm(snapshot.Album);
        }

        var results = await GetJsonAsync<List<LrclibLyrics>>("/api/search", query, cancellationToken);
        if (results is null || results.Count == 0)
        {
            return null;
        }

        var title = NormalizeKey(snapshot.Title);
        var artist = NormalizeKey(snapshot.Artist);

        return results
            .Where(item => HasAnyLyrics(item))
            .OrderBy(item => item.SyncedLyrics is null ? 1 : 0)
            .ThenBy(item => DurationPenalty(item.Duration, durationSeconds))
            .ThenBy(item => TextPenalty(item.TrackName, title))
            .ThenBy(item => string.IsNullOrWhiteSpace(artist) ? 0 : TextPenalty(item.ArtistName, artist))
            .FirstOrDefault();
    }

    private async Task<T?> GetJsonAsync<T>(
        string endpoint,
        Dictionary<string, string> query,
        CancellationToken cancellationToken)
    {
        var path = endpoint + "?" + string.Join("&", query
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
            .Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));

        using var response = await _httpClient.GetAsync(path, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return default;
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, cancellationToken);
    }

    private static LyricsResult ToResult(LrclibLyrics lyrics)
    {
        var trackInfo = new LyricsTrackInfo(
            lyrics.TrackName ?? string.Empty,
            lyrics.ArtistName ?? string.Empty,
            lyrics.AlbumName ?? string.Empty,
            lyrics.Duration,
            "LRCLIB");

        if (lyrics.Instrumental)
        {
            return LyricsResult.InstrumentalWithInfo(trackInfo);
        }

        var syncedLines = LrcParser.Parse(lyrics.SyncedLyrics);
        if (syncedLines.Count > 0)
        {
            return LyricsResult.Synced(
                syncedLines,
                trackInfo,
                lyrics.SyncedLyrics,
                lyrics.PlainLyrics);
        }

        var plainLines = SplitPlainLyrics(lyrics.PlainLyrics);
        return plainLines.Count > 0
            ? LyricsResult.Plain(plainLines, trackInfo, lyrics.PlainLyrics)
            : LyricsResult.NotFound;
    }

    private static List<string> SplitPlainLyrics(string? lyrics)
    {
        if (string.IsNullOrWhiteSpace(lyrics))
        {
            return [];
        }

        return lyrics
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToList();
    }

    private static bool HasAnyLyrics(LrclibLyrics lyrics)
    {
        return lyrics.Instrumental
            || !string.IsNullOrWhiteSpace(lyrics.SyncedLyrics)
            || !string.IsNullOrWhiteSpace(lyrics.PlainLyrics);
    }

    private static int DurationPenalty(double duration, int expected)
    {
        if (duration <= 0 || expected <= 0)
        {
            return 12;
        }

        return (int)Math.Abs(Math.Round(duration) - expected);
    }

    private static int TextPenalty(string? value, string expected)
    {
        var normalized = NormalizeKey(value);
        if (normalized == expected)
        {
            return 0;
        }

        if (normalized.Contains(expected, StringComparison.Ordinal)
            || expected.Contains(normalized, StringComparison.Ordinal))
        {
            return 1;
        }

        return 4;
    }

    private static string NormalizeKey(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim().ToLowerInvariant();
    }

    private static string CleanSearchTerm(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var cleaned = value.Trim();
        cleaned = RemoveSuffix(cleaned, " - official");
        cleaned = RemoveSuffix(cleaned, " (official");
        cleaned = RemoveSuffix(cleaned, " [official");
        cleaned = RemoveSuffix(cleaned, " - lyric");
        cleaned = RemoveSuffix(cleaned, " (lyric");
        cleaned = RemoveSuffix(cleaned, " [lyric");
        cleaned = cleaned.Replace("  ", " ", StringComparison.Ordinal).Trim();
        return cleaned;
    }

    private static string RemoveSuffix(string value, string marker)
    {
        var index = value.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        return index > 0 ? value[..index].Trim() : value;
    }

    public void Dispose()
    {
        if (_assetCache is not null)
        {
            _assetCache.CacheCleared -= AssetCache_CacheCleared;
        }

        ClearMemoryCache();
        _httpClient.Dispose();
        _lyricsPlusHttpClient?.Dispose();
    }
}

internal sealed record LrclibLyrics(
    int Id,
    string? TrackName,
    string? ArtistName,
    string? AlbumName,
    double Duration,
    bool Instrumental,
    string? PlainLyrics,
    string? SyncedLyrics);
