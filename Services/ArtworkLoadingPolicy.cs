using Mystral.Models;

namespace Mystral.Services;

public readonly record struct ArtworkLoadingDecision(
    bool ShouldAccept,
    LoadingStatusIcon FailureIcon = LoadingStatusIcon.None);

/// <summary>
/// Decides when a track change's incoming cover may replace the outgoing one.
/// Until it does, the player keeps the previous cover on screen (grayed, with
/// the busy wheel, unless the new track is from the same album).
/// </summary>
public static class ArtworkLoadingPolicy
{
    /// <summary>
    /// How long a thumbnail identical to the outgoing one must persist before it
    /// counts as the new track's cover. The media session's delayed artwork
    /// refreshes (350 ms and 1 s after a change) land inside this window.
    /// </summary>
    public static readonly TimeSpan StaleThumbnailSettle = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// How long a new session thumbnail must stay unchanged before it is shown.
    /// Some players publish a stand-in first (Chrome sends its own app icon for
    /// a few hundred milliseconds before the video thumbnail).
    /// </summary>
    public static readonly TimeSpan ThumbnailStableTime = TimeSpan.FromMilliseconds(400);

    /// <summary>How long a track with no thumbnail waits before it shows the placeholder.</summary>
    public static readonly TimeSpan MissingArtworkSettle = TimeSpan.FromMilliseconds(1500);

    /// <summary>How long a pending online cover lookup may hold back the media session's own cover.</summary>
    public static readonly TimeSpan OnlineLookupWait = TimeSpan.FromSeconds(4);

    /// <summary>After this, whatever the media session reports is shown.</summary>
    public static readonly TimeSpan MaximumWait = TimeSpan.FromSeconds(6);

    public static bool ShouldAccept(
        TimeSpan elapsed,
        bool hasIncomingArtwork,
        string incomingFingerprint,
        bool isOnlineCover,
        TimeSpan incomingStableFor,
        bool isOnlineLookupPending,
        string outgoingFingerprint,
        string outgoingSessionFingerprint,
        bool isSameAlbum)
    {
        return Evaluate(
            elapsed,
            hasIncomingArtwork,
            incomingFingerprint,
            isOnlineCover,
            incomingStableFor,
            isOnlineLookupPending,
            outgoingFingerprint,
            outgoingSessionFingerprint,
            isSameAlbum,
            LoadingStatusIcon.None).ShouldAccept;
    }

    public static ArtworkLoadingDecision Evaluate(
        TimeSpan elapsed,
        bool hasIncomingArtwork,
        string incomingFingerprint,
        bool isOnlineCover,
        TimeSpan incomingStableFor,
        bool isOnlineLookupPending,
        string outgoingFingerprint,
        string outgoingSessionFingerprint,
        bool isSameAlbum,
        LoadingStatusIcon onlineFailureIcon = LoadingStatusIcon.None)
    {
        var isStale = !string.IsNullOrEmpty(incomingFingerprint)
            && (string.Equals(incomingFingerprint, outgoingFingerprint, StringComparison.Ordinal)
                || string.Equals(incomingFingerprint, outgoingSessionFingerprint, StringComparison.Ordinal));

        if (elapsed >= MaximumWait)
        {
            if (isOnlineLookupPending)
            {
                return new ArtworkLoadingDecision(true, LoadingStatusIcon.Warning);
            }

            if (!isOnlineCover && onlineFailureIcon != LoadingStatusIcon.None)
            {
                return new ArtworkLoadingDecision(true, onlineFailureIcon);
            }

            if (hasIncomingArtwork && isStale && !isSameAlbum)
            {
                return new ArtworkLoadingDecision(true, LoadingStatusIcon.Warning);
            }

            return new ArtworkLoadingDecision(true, LoadingStatusIcon.None);
        }

        // An online cover replaces the session's thumbnail once it resolves, so
        // showing the thumbnail first would swap the cover twice.
        if (isOnlineLookupPending && elapsed < OnlineLookupWait)
        {
            return new ArtworkLoadingDecision(false, LoadingStatusIcon.None);
        }

        bool accept;
        if (!hasIncomingArtwork)
        {
            accept = elapsed >= MissingArtworkSettle;
        }
        else if (isStale)
        {
            // The next track of the same album repeats its cover; nothing to wait for.
            accept = isSameAlbum || elapsed >= StaleThumbnailSettle;
        }
        else
        {
            accept = isOnlineCover || incomingStableFor >= ThumbnailStableTime;
        }

        if (!accept)
        {
            return new ArtworkLoadingDecision(false, LoadingStatusIcon.None);
        }

        if (isOnlineLookupPending)
        {
            // Settled because the online cover lookup exceeded OnlineLookupWait.
            return new ArtworkLoadingDecision(true, LoadingStatusIcon.Warning);
        }

        if (!isOnlineCover && onlineFailureIcon != LoadingStatusIcon.None)
        {
            return new ArtworkLoadingDecision(true, onlineFailureIcon);
        }

        return new ArtworkLoadingDecision(true, LoadingStatusIcon.None);
    }
}
