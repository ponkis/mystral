using System.Globalization;
using System.Text.Json.Serialization;

namespace Mystral.Models;

public sealed record class AppSettings
{
    public string Language { get; set; } = "en";
    public LastFmCredentials LastFm { get; set; } = new();
    public ScrobblingSettings Scrobbling { get; set; } = new();
    public BehaviorSettings Behavior { get; set; } = new();
    public AppearanceSettings Appearance { get; set; } = new();
    public SocialSettings Social { get; set; } = new();
    public ListenBrainzSettings ListenBrainz { get; set; } = new();
    public DiscordRichPresenceSettings DiscordRichPresence { get; set; } = new();
    public MediaSourceSettings MediaSource { get; set; } = new();
    public AssetCacheSettings Cache { get; set; } = new();
    public DownloadSettings Downloads { get; set; } = new();
}

public sealed record ScrobblingSettings
{
    public const int DefaultMaximumWaitSeconds = 240;
    public bool CleanAlbumName { get; init; } = true;
    public bool FirstArtistOnly { get; init; }
    public bool UseAppleMusicDuration { get; init; } = true;
    public int MaximumWaitSeconds { get; init; } = DefaultMaximumWaitSeconds;

    [JsonIgnore] public bool IsValid => MaximumWaitSeconds > 0;
}

public sealed record DownloadSettings
{
    public bool LookupEnabled { get; init; }
    public bool TermsAccepted { get; init; }
    public string YtDlpPath { get; init; } = "";
    public string DenoPath { get; init; } = "";
    public string FFmpegPath { get; init; } = "";
    public string Folder { get; init; } = "";
    // Existing custom destinations were flat. Keep those on upgrade.
    public bool? UseLibrary { get; init; }
    [JsonIgnore] public bool IsLibrary => UseLibrary ?? string.IsNullOrWhiteSpace(Folder);
    public bool TurboMode { get; init; }
    public int ResultCount { get; init; } = 5;
    public bool SaveAsWav { get; init; }
    [JsonIgnore] public string Extension => SaveAsWav ? ".wav" : ".mp3";
    public bool FetchMetadata { get; init; }
}

public sealed record class LastFmCredentials
{
    public bool Enabled { get; set; }

    [JsonIgnore]
    public string ApiKey { get; set; } = string.Empty;

    [JsonIgnore]
    public string ApiSecret { get; set; } = string.Empty;

    [JsonIgnore]
    public string Username { get; set; } = string.Empty;

    [JsonIgnore]
    public string Password { get; set; } = string.Empty;

    public bool ScrobblingEnabled { get; set; }

    /// <summary>
    /// Enough to look tracks up and open the Last.fm profile: API key + username.
    /// </summary>
    [JsonIgnore]
    public bool HasViewerCredentials =>
        Enabled
        && !string.IsNullOrWhiteSpace(ApiKey)
        && !string.IsNullOrWhiteSpace(Username);

    /// <summary>
    /// Scrobbling additionally signs requests and opens a session, so it needs
    /// the API secret and account password on top of the viewer credentials.
    /// </summary>
    [JsonIgnore]
    public bool HasScrobblingCredentials =>
        HasViewerCredentials
        && !string.IsNullOrWhiteSpace(ApiSecret)
        && !string.IsNullOrWhiteSpace(Password);

    /// <summary>
    /// Every credential the currently enabled feature set requires is present.
    /// </summary>
    [JsonIgnore]
    public bool IsConfigured =>
        ScrobblingEnabled ? HasScrobblingCredentials : HasViewerCredentials;
}

public sealed record class BehaviorSettings
{
    public bool CloseToTray { get; set; } = true;
    public bool EnableNotifications { get; set; } = true;
    public bool NotifyServiceRecovery { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;

    /// <summary>
    /// When <see cref="StartWithWindows"/> is enabled, launch silently in the
    /// system tray (default on) instead of opening the player window on login.
    /// </summary>
    public bool StartWithWindowsInTray { get; set; } = true;
    public bool CheckForUpdatesOnStartup { get; set; } = true;
    public bool AutoDownloadUpdates { get; set; } = true;
    public bool InstallUpdatesOnLaunch { get; set; } = true;

    /// <summary>
    /// Show the cover found online (MusicBrainz / Cover Art Archive) instead of the
    /// media session's thumbnail, falling back to the thumbnail when none is found.
    /// </summary>
    public bool PreferOnlineCoverArt { get; set; } = true;

    /// <summary>
    /// When enabled, hovering any synced-lyrics view reveals a floating offset
    /// control and applies saved per-track lyric offsets. When disabled, saved
    /// per-track offsets are ignored (while <see cref="DefaultLyricOffsetSeconds"/>
    /// still applies).
    /// </summary>
    public bool ShowLyricOffsetOverlay { get; set; }

    /// <summary>
    /// Persistent default timing offset in seconds (-60..+60) applied to all
    /// synced lyrics to compensate for consistent player or audio-device latency.
    /// Stacks with per-track hover offsets. Positive delays lyrics; negative
    /// advances them.
    /// </summary>
    public double DefaultLyricOffsetSeconds { get; set; }

    public PlayerLyricsProvider PlayerLyricsProvider { get; set; } = PlayerLyricsProvider.Auto;

    public bool AutomaticallyFetchBurnData { get; set; }
    public bool AllowIndividualBurnArtwork { get; set; }
    public bool OverwriteBurnData { get; set; }

    public BurnLyricsProvider BurnLyricsProvider { get; set; } = BurnLyricsProvider.MusicBrainzAssisted;

    /// <summary>
    /// Tracks whether the user has already been shown the first-time Burn Mode
    /// welcome guide (Microsoft HTML Help).
    /// </summary>
    public bool HasSeenBurnWelcomeGuide { get; set; }
    public bool HasSeenDownloadWelcomeGuide { get; set; }
}

public enum PlayerLyricsProvider
{
    Auto = 0,
    LyricsPlus = 1,
    Lrclib = 2
}

public enum BurnLyricsProvider
{
    MusicBrainzAssisted = 0,
    Lrclib = 1,
    LyricsPlus = 2,
    MusicBrainzLrclib = 3,
    MusicBrainzLyricsPlus = 4
}

public sealed record class AppearanceSettings
{
    public const string DefaultPlayerThemeColor = "#4A5258";
    public const int MinimumGlassTransparency = 0;
    public const int DefaultGlassTransparency = 50;
    public const int MaximumGlassTransparency = 100;

    /// <summary>
    /// An opaque RGB color in canonical #RRGGBB form. An empty value keeps the
    /// player's automatic artwork-derived tint.
    /// </summary>
    public string PlayerThemeColor { get; set; } = string.Empty;

    /// <summary>Recolor the blue transport and slider details to match the player theme.</summary>
    public bool TintPlaybackControls { get; set; }

    /// <summary>
    /// Glass background transparency on a 0–100 scale (0 = solid, 50 = default
    /// Aero glass, 100 = most transparent).
    /// </summary>
    public int GlassTransparency { get; set; } = DefaultGlassTransparency;

    public bool EnableTransparency { get; set; } = true;

    [JsonIgnore]
    public int EffectiveGlassTransparency =>
        EnableTransparency ? NormalizeGlassTransparency(GlassTransparency) : MinimumGlassTransparency;

    /// <summary>
    /// Places the regular player's window buttons on the left and right sides
    /// of the media card instead of above it.
    /// </summary>
    public bool CompactSideActionButtons { get; set; }

    public static int NormalizeGlassTransparency(int value)
    {
        return Math.Clamp(value, MinimumGlassTransparency, MaximumGlassTransparency);
    }

    public static string NormalizePlayerThemeColor(string? value)
    {
        return TryParsePlayerThemeColor(value, out var red, out var green, out var blue)
            ? FormatPlayerThemeColor(red, green, blue)
            : string.Empty;
    }

    public static bool TryParsePlayerThemeColor(
        string? value,
        out byte red,
        out byte green,
        out byte blue)
    {
        red = 0;
        green = 0;
        blue = 0;

        var candidate = value?.Trim();
        if (candidate is null || candidate.Length != 7 || candidate[0] != '#')
        {
            return false;
        }

        if (!byte.TryParse(
                candidate.AsSpan(1, 2),
                NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture,
                out var parsedRed)
            || !byte.TryParse(
                candidate.AsSpan(3, 2),
                NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture,
                out var parsedGreen)
            || !byte.TryParse(
                candidate.AsSpan(5, 2),
                NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture,
                out var parsedBlue))
        {
            return false;
        }

        red = parsedRed;
        green = parsedGreen;
        blue = parsedBlue;
        return true;
    }

    public static string FormatPlayerThemeColor(byte red, byte green, byte blue)
    {
        return $"#{red:X2}{green:X2}{blue:X2}";
    }
}

public sealed record class SocialSettings
{
    // Link state is derived from the protected Globe token and its server-side
    // validation. Keep this runtime-only property while the WPF views migrate
    // away from treating settings.json as the source of truth.
    [JsonIgnore]
    public bool IsAccountLinked { get; set; }

    public bool AutomaticallyShareBurns { get; set; }

    /// <summary>
    /// Send finished plays and the song playing now to globe's listening
    /// history while linked. On unless the member turns it off.
    /// </summary>
    public bool SendPlaysToGlobe { get; set; } = true;
}

/// <summary>
/// Scrobbling to a ListenBrainz-compatible server: listenbrainz.org, or any
/// server that speaks its API (Settings → Scrobbling). Only the choice lives
/// here; the connection (server, account, token) is kept by
/// <see cref="Services.ListenBrainzConnectionService"/>, the token only in the
/// DPAPI store.
/// </summary>
public sealed record class ListenBrainzSettings
{
    /// <summary>Send finished plays and the song playing now while connected.</summary>
    public bool SendPlays { get; set; } = true;
}

public enum DiscordStatusDisplayMode
{
    Artist = 0,
    TrackTitle = 1,
    AppName = 2
}

/// <summary>
/// Live "Listening to" status broadcast over Discord's local Rich Presence IPC
/// using the user's own Discord Application ID (Settings → Discord).
/// </summary>
public sealed record class DiscordRichPresenceSettings
{
    public bool Enabled { get; set; }

    /// <summary>
    /// Discord Application ID (numeric snowflake) created by the user in the
    /// Discord Developer Portal. Public identifier, not a secret token.
    /// </summary>
    public string ApplicationId { get; set; } = string.Empty;

    /// <summary>
    /// Controls which field Discord displays in the compact member-list status
    /// line (Artist/composer by default, matching Spotify / AMWin-RP).
    /// </summary>
    public DiscordStatusDisplayMode StatusDisplayMode { get; set; } = DiscordStatusDisplayMode.Artist;

    /// <summary>
    /// When enabled, classical pieces display their MusicBrainz work/recording
    /// composer instead of the performer on Discord Rich Presence.
    /// </summary>
    public bool TreatComposerAsArtist { get; set; }

    [JsonIgnore]
    public bool HasValidApplicationId => IsValidApplicationId(ApplicationId);

    [JsonIgnore]
    public bool IsValid => !Enabled || HasValidApplicationId;

    public static string NormalizeApplicationId(string? value)
    {
        return (value ?? string.Empty).Trim();
    }

    public static bool IsValidApplicationId(string? value)
    {
        var normalized = NormalizeApplicationId(value);
        if (normalized.Length is < 17 or > 20)
        {
            return false;
        }

        foreach (var ch in normalized)
        {
            if (!char.IsAsciiDigit(ch))
            {
                return false;
            }
        }

        return true;
    }
}

public enum MediaAppMatchKind
{
    PackageFamily,
    Executable,
    AppUserModelId
}

public sealed record class MediaAppRule
{
    public MediaAppMatchKind Kind { get; set; }
    public string Value { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;

    [JsonIgnore]
    public bool IsValid =>
        Enum.IsDefined(Kind)
        && !string.IsNullOrWhiteSpace(NormalizeValue(Kind, Value));

    [JsonIgnore]
    public string CanonicalKey =>
        $"{Kind}:{NormalizeValue(Kind, Value)}";

    public static string NormalizeValue(MediaAppMatchKind kind, string? value)
    {
        var trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        if (kind == MediaAppMatchKind.Executable)
        {
            var leaf = trimmed.Replace('/', '\\');
            leaf = leaf[(leaf.LastIndexOf('\\') + 1)..].Trim();
            return leaf.ToLowerInvariant();
        }

        return trimmed.ToLowerInvariant();
    }

    public static MediaAppRule Normalize(MediaAppRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        var kind = Enum.IsDefined(rule.Kind) ? rule.Kind : MediaAppMatchKind.AppUserModelId;
        var rawValue = (rule.Value ?? string.Empty).Trim();
        if (kind == MediaAppMatchKind.Executable && rawValue.Length > 0)
        {
            var leaf = rawValue.Replace('/', '\\');
            rawValue = leaf[(leaf.LastIndexOf('\\') + 1)..].Trim();
        }

        var displayName = string.IsNullOrWhiteSpace(rule.DisplayName)
            ? DefaultDisplayName(kind, rawValue)
            : rule.DisplayName.Trim();

        return new MediaAppRule
        {
            Kind = kind,
            Value = rawValue,
            DisplayName = displayName
        };
    }

    internal static string DefaultDisplayName(MediaAppMatchKind kind, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        if (kind == MediaAppMatchKind.Executable
            && value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return value[..^4];
        }

        return value;
    }

    public bool Equals(MediaAppRule? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return Kind == other.Kind
            && string.Equals(
                NormalizeValue(Kind, Value),
                NormalizeValue(other.Kind, other.Value),
                StringComparison.Ordinal);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Kind, NormalizeValue(Kind, Value));
    }
}

public sealed record class MediaSourceSettings
{
    /// <summary>
    /// When false (default), Mystral follows any active Windows media session.
    /// When true, Mystral only listens to sessions matching <see cref="AllowedApps"/>.
    /// </summary>
    public bool LockToSelectedApps { get; set; }

    public List<MediaAppRule> AllowedApps { get; set; } = [];

    [JsonIgnore]
    public bool IsValid =>
        !LockToSelectedApps
        || (AllowedApps is not null && AllowedApps.Any(static app => app is not null && app.IsValid));

    public static List<MediaAppRule> NormalizeAllowedApps(IEnumerable<MediaAppRule>? apps)
    {
        if (apps is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new List<MediaAppRule>();
        foreach (var entry in apps)
        {
            if (entry is null || !entry.IsValid)
            {
                continue;
            }

            var clean = MediaAppRule.Normalize(entry);
            if (clean.Value.Length == 0 || !seen.Add(clean.CanonicalKey))
            {
                continue;
            }

            normalized.Add(clean);
        }

        return normalized;
    }

    public bool Equals(MediaSourceSettings? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null || LockToSelectedApps != other.LockToSelectedApps)
        {
            return false;
        }

        var left = NormalizeAllowedApps(AllowedApps);
        var right = NormalizeAllowedApps(other.AllowedApps);
        if (left.Count != right.Count)
        {
            return false;
        }

        left.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.CanonicalKey, b.CanonicalKey));
        right.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.CanonicalKey, b.CanonicalKey));
        for (var i = 0; i < left.Count; i++)
        {
            if (!left[i].Equals(right[i]))
            {
                return false;
            }
        }

        return true;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(LockToSelectedApps);
        var normalized = NormalizeAllowedApps(AllowedApps);
        normalized.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.CanonicalKey, b.CanonicalKey));
        foreach (var app in normalized)
        {
            hash.Add(app);
        }

        return hash.ToHashCode();
    }
}

public sealed record class AssetCacheSettings
{
    public const int MinimumMaxSizeMegabytes = 32;
    public const int DefaultMaxSizeMegabytes = 250;
    public const int MaximumMaxSizeMegabytes = 16384;
    public const int UnlimitedMaxSizeMegabytes = 0;

    public static IReadOnlyList<int> SizePresetsMegabytes { get; } =
    [
        100,
        250,
        500,
        1024,
        UnlimitedMaxSizeMegabytes
    ];

    /// <summary>
    /// When true (default), Mystral caches downloaded covers, artist photos,
    /// lyrics, and music metadata on disk for faster loads across sessions.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Maximum disk cache size in megabytes, or 0 for unlimited.
    /// </summary>
    public int MaxSizeMegabytes { get; set; } = DefaultMaxSizeMegabytes;

    [JsonIgnore]
    public long MaxBytes =>
        MaxSizeMegabytes <= 0
            ? 0
            : (long)MaxSizeMegabytes * 1024L * 1024L;

    public static int NormalizeMaxSizeMegabytes(int value)
    {
        if (value == UnlimitedMaxSizeMegabytes)
        {
            return UnlimitedMaxSizeMegabytes;
        }

        if (value < 0)
        {
            return DefaultMaxSizeMegabytes;
        }

        return Math.Clamp(value, MinimumMaxSizeMegabytes, MaximumMaxSizeMegabytes);
    }
}
