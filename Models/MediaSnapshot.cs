using System.Windows.Media.Imaging;

namespace Mystral.Models;

public sealed record MediaSnapshot(
    bool HasSession,
    string Title,
    string Artist,
    string Album,
    string SourceApp,
    string Description,
    string StatusText,
    TimeSpan Position,
    TimeSpan Duration,
    bool IsPlaying,
    bool CanPlay,
    bool CanPause,
    bool CanNext,
    bool CanPrevious,
    bool CanSeek,
    BitmapImage? CoverArt)
{
    public DateTimeOffset TimelineUpdatedAt { get; init; }

    public bool HasReliableTimelineUpdatedAt { get; init; }

    public double PlaybackRate { get; init; } = 1.0;

    public bool CanStop { get; init; }

    public string CoverArtFingerprint { get; init; } = string.Empty;

    /// <summary>
    /// Fingerprint of the media session's own thumbnail, kept even when an online
    /// cover replaced it, so a provider's stale outgoing thumbnail stays recognizable.
    /// </summary>
    public string SessionCoverArtFingerprint { get; init; } = string.Empty;

    /// <summary>True while an online cover lookup for this track has not finished.</summary>
    public bool IsCoverArtPending { get; init; }

    /// <summary>
    /// Genres reported by the Windows media session (when the source player provides them).
    /// </summary>
    public IReadOnlyList<string> Genres { get; init; } = [];

    /// <summary>
    /// Resolved HTTPS URL of the track's online cover art (MusicBrainz / Cover Art Archive
    /// or iTunes) when the online lookup succeeded.
    /// </summary>
    public string OnlineCoverArtUrl { get; init; } = string.Empty;

    /// <summary>
    /// True once the media session's online cover lookup finished (hit or miss) for this track,
    /// allowing consumers like Discord Rich Presence to avoid duplicate lookups.
    /// </summary>
    public bool OnlineCoverArtResolved { get; init; }

    /// <summary>
    /// Non-none when the track's online cover lookup ended in a timeout/transient warning
    /// or hard error (distinct from a normal no-cover miss).
    /// </summary>
    public LoadingStatusIcon CoverArtFailureIcon { get; init; } = LoadingStatusIcon.None;

    public static MediaSnapshot Empty { get; } = new(
        HasSession: false,
        Title: Loc.Get("NoActiveTrack"),
        Artist: string.Empty,
        Album: string.Empty,
        SourceApp: string.Empty,
        Description: Loc.Get("StartPlaybackInAnyMediaApp"),
        StatusText: Loc.Get("Idle"),
        Position: TimeSpan.Zero,
        Duration: TimeSpan.Zero,
        IsPlaying: false,
        CanPlay: false,
        CanPause: false,
        CanNext: false,
        CanPrevious: false,
        CanSeek: false,
        CoverArt: null);
}

public sealed record WindowPlacement(double Left, double Top);
