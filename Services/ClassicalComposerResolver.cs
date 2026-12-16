using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mystral.Models;

namespace Mystral.Services;

/// <summary>
/// Resolves the MusicBrainz composer for classical pieces so Discord Rich
/// Presence can optionally display the composer in place of the performer.
/// Non-classical tracks (even those with MusicBrainz songwriting/composer
/// credits) are deliberately left untouched.
/// </summary>
public sealed partial class ClassicalComposerResolver
{
    private const int MaxCacheEntries = 64;

    private static readonly HashSet<string> ClassicalGenres = new(StringComparer.OrdinalIgnoreCase)
    {
        "classical",
        "classical music",
        "western classical",
        "western classical music",
        "modern classical",
        "contemporary classical",
        "classical crossover",
        "neoclassical",
        "neo-classical",
        "baroque",
        "baroque music",
        "romantic",
        "romanticism",
        "early romantic",
        "late romantic",
        "renaissance",
        "renaissance music",
        "medieval",
        "medieval music",
        "early music",
        "opera",
        "operetta",
        "orchestral",
        "orchestra",
        "chamber music",
        "chamber",
        "choral",
        "choral music",
        "art song",
        "lieder",
        "lied",
        "cantata",
        "oratorio",
        "string quartet",
        "impressionism",
        "impressionist",
        "sacred music",
        "symphony",
        "symphonic",
        "concerto",
        "sonata",
        "requiem",
        "gregorian chant",
        "plainsong",
        "minimalism",
        "minimalist",
        "classical period"
    };

    private static readonly HashSet<string> ClassicalWorkTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "symphony",
        "concerto",
        "sonata",
        "string quartet",
        "quartet",
        "opera",
        "operetta",
        "cantata",
        "oratorio",
        "mass",
        "suite",
        "partita",
        "étude",
        "etude",
        "prelude",
        "prélude",
        "fugue",
        "nocturne",
        "overture",
        "requiem",
        "aria",
        "motet",
        "madrigal",
        "symphonic poem",
        "tone poem",
        "ballet",
        "chamber music",
        "rhapsody",
        "variations",
        "toccata",
        "fantasia",
        "lied",
        "song cycle",
        "scherzo",
        "waltz",
        "mazurka",
        "polonaise",
        "ballade",
        "impromptu",
        "intermezzo",
        "movement",
        "zarzuela",
        "choral",
        "incidental music",
        "chaconne",
        "passacaglia",
        "divertimento",
        "serenade",
        "bagatelle",
        "barcarolle",
        "berceuse",
        "capriccio",
        "elegy",
        "humoresque",
        "invention",
        "minuet",
        "pavane",
        "polka",
        "romance",
        "rondo",
        "sarabande",
        "sinfonia"
    };

    private readonly Func<string, string, string, TimeSpan, CancellationToken, Task<MusicBrainzTrackInfo?>> _fetchTrackInfo;
    private readonly Func<string, CancellationToken, Task<MusicBrainzTrackDetails?>> _fetchTrackDetails;
    private readonly object _cacheSync = new();
    private readonly Dictionary<string, string?> _cache = new(StringComparer.Ordinal);
    private readonly Queue<string> _cacheOrder = new();

    public ClassicalComposerResolver(MusicBrainzService musicBrainzService)
        : this(
            (title, artist, album, duration, ct) =>
                musicBrainzService.FetchTrackInfoAsync(title, artist, album, duration, ct),
            async (recordingId, ct) =>
                await musicBrainzService.FetchTrackDetailsAsync(recordingId, ct))
    {
        ArgumentNullException.ThrowIfNull(musicBrainzService);
    }

    internal ClassicalComposerResolver(
        Func<string, string, string, TimeSpan, CancellationToken, Task<MusicBrainzTrackInfo?>> fetchTrackInfo,
        Func<string, CancellationToken, Task<MusicBrainzTrackDetails?>> fetchTrackDetails)
    {
        _fetchTrackInfo = fetchTrackInfo ?? throw new ArgumentNullException(nameof(fetchTrackInfo));
        _fetchTrackDetails = fetchTrackDetails ?? throw new ArgumentNullException(nameof(fetchTrackDetails));
    }

    public void ClearMemoryCache()
    {
        lock (_cacheSync)
        {
            _cache.Clear();
            _cacheOrder.Clear();
        }
    }

    /// <summary>
    /// Resolves the composer name(s) for a classical track, or null when the
    /// track is not classical or has no composer credit on MusicBrainz.
    /// </summary>
    public async Task<string?> ResolveComposerAsync(
        MediaSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!snapshot.HasSession)
        {
            return null;
        }

        var normalized = AppleMusicMediaMetadata.NormalizeLyricsLookup(snapshot);
        var title = LastFmMetadataCleaner.CleanTrackName(normalized.Title);
        var album = LastFmMetadataCleaner.CleanAlbumName(normalized.Album);
        var artist = LastFmMetadataCleaner.CleanArtistName(normalized.Artist, album);
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist))
        {
            return null;
        }

        var sessionHasClassicalGenre = HasClassicalGenre(snapshot.Genres);
        var cacheKey = CreateCacheKey(title, artist, album, sessionHasClassicalGenre);
        lock (_cacheSync)
        {
            if (_cache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }
        }

        string? resolvedComposer = null;
        try
        {
            var trackInfo = await _fetchTrackInfo(title, artist, album, snapshot.Duration, cancellationToken);
            if (trackInfo is null || string.IsNullOrWhiteSpace(trackInfo.RecordingId))
            {
                CacheResult(cacheKey, null);
                return null;
            }

            var musicBrainzHasClassicalGenre = HasClassicalGenre(trackInfo.Genres);
            var hasClassicalTextCue = HasClassicalTextCue(title, artist, album);

            // Avoid an extra MusicBrainz recording-details call for clearly
            // non-classical tracks that have neither classical genres nor cues.
            if (!sessionHasClassicalGenre && !musicBrainzHasClassicalGenre && !hasClassicalTextCue)
            {
                CacheResult(cacheKey, null);
                return null;
            }

            var details = await _fetchTrackDetails(trackInfo.RecordingId, cancellationToken);
            if (details is null)
            {
                CacheResult(cacheKey, null);
                return null;
            }

            var hasClassicalWork = details.Works.Any(static work => IsClassicalWorkType(work.Type));
            if (sessionHasClassicalGenre || musicBrainzHasClassicalGenre || hasClassicalWork)
            {
                resolvedComposer = ExtractComposers(details);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsOptionalFailure(ex))
        {
            // Transient lookup errors should not permanently cache a miss.
            return null;
        }

        CacheResult(cacheKey, resolvedComposer);
        return resolvedComposer;
    }

    public static bool HasClassicalGenre(IEnumerable<string>? genres)
    {
        if (genres is null)
        {
            return false;
        }

        foreach (var genre in genres)
        {
            if (IsClassicalGenre(genre))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsClassicalGenre(string? genre)
    {
        var trimmed = genre?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return false;
        }

        if (NonClassicalClassicGenrePattern().IsMatch(trimmed))
        {
            return false;
        }

        if (ClassicalGenres.Contains(trimmed))
        {
            return true;
        }

        return ClassicalGenreWordPattern().IsMatch(trimmed);
    }

    public static bool IsClassicalWorkType(string? workType)
    {
        var trimmed = workType?.Trim();
        return !string.IsNullOrWhiteSpace(trimmed) && ClassicalWorkTypes.Contains(trimmed);
    }

    public static bool HasClassicalTextCue(string? title, string? artist, string? album)
    {
        var combined = $"{title} {artist} {album}";
        return !string.IsNullOrWhiteSpace(combined)
            && (ClassicalCatalogCuePattern().IsMatch(combined)
                || ClassicalFormCuePattern().IsMatch(combined));
    }

    public static string? ExtractComposers(MusicBrainzTrackDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);

        var composers = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static void Collect(IEnumerable<MusicBrainzCreditEntry> credits, List<string> target, HashSet<string> seenNames)
        {
            foreach (var credit in credits)
            {
                if (!string.Equals(credit.Role, "Composer", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var name = credit.ArtistName?.Trim();
                if (!string.IsNullOrWhiteSpace(name) && seenNames.Add(name))
                {
                    target.Add(name);
                }
            }
        }

        // MusicBrainz stores classical composers primarily on Work relations.
        foreach (var work in details.Works)
        {
            Collect(work.Credits, composers, seen);
        }

        if (composers.Count == 0)
        {
            Collect(details.Credits, composers, seen);
        }

        return composers.Count == 0 ? null : string.Join(", ", composers);
    }

    private static string CreateCacheKey(string title, string artist, string album, bool sessionHasClassicalGenre)
    {
        return $"{title.Trim()}|{artist.Trim()}|{album.Trim()}|{(sessionHasClassicalGenre ? '1' : '0')}"
            .ToUpperInvariant();
    }

    private void CacheResult(string key, string? composer)
    {
        lock (_cacheSync)
        {
            if (_cache.TryAdd(key, composer))
            {
                _cacheOrder.Enqueue(key);
                while (_cacheOrder.Count > MaxCacheEntries)
                {
                    _cache.Remove(_cacheOrder.Dequeue());
                }
            }
            else
            {
                _cache[key] = composer;
            }
        }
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

    [GeneratedRegex(@"\bclassic\s+(?:rock|pop|hip[\s-]?hop|country|soul|r&b|metal|jazz|blues|funk|disco|punk|house|rap)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NonClassicalClassicGenrePattern();

    [GeneratedRegex(@"\b(?:classical|baroque|orchestral|chamber\s+music|opera|choral|symphonic|renaissance\s+music|early\s+music|art\s+song|lieder|gregorian)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ClassicalGenreWordPattern();

    [GeneratedRegex(@"\b(?:op\.?\s*\d|bwv\s*\d|kv\.?\s*\d|k\.?\s*\d{2,4}\b|hob\.?\s*[ivx\d]|rv\.?\s*\d|woo\s*\d|hwv\s*\d|wq\.?\s*\d|d\.?\s*\d{2,4}\b|s\.?\s*\d{2,4}\b|sz\.?\s*\d|twv\s*\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ClassicalCatalogCuePattern();

    [GeneratedRegex(@"\b(?:symphon(?:y|ie|ia)|concert(?:o|ino)|konzert|sonat(?:a|e|ina)|quartet(?:t|to)?|quintet(?:t|to)?|sextet|octet|nocturne|(?:\u00e9|e)tude|pr(?:\u00e9|e)lude|fugue|fuga|requiem|cantata|kantate|oratorio|overture|ouvert(?:\u00fc|u)re|partita|toccata|scherzo|mazurka|polonaise|ballade|impromptu|intermezzo|rhapsod(?:y|ie)|adagio|allegro|andante|largo|presto|vivace|moderato|andantino|larghetto|allegretto|lento|maestoso|philharmon(?:ic|iker|ia)|symphony\s+orchestra|chamber\s+orchestra|sinfonietta|sinfonia|string\s+orchestra|staatskapelle|gewandhausorchester|concertgebouw)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ClassicalFormCuePattern();
}
