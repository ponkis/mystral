namespace Mystral.Services;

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
        if (elapsed >= MaximumWait)
        {
            return true;
        }

        // An online cover replaces the session's thumbnail once it resolves, so
        // showing the thumbnail first would swap the cover twice.
        if (isOnlineLookupPending && elapsed < OnlineLookupWait)
        {
            return false;
        }

        if (!hasIncomingArtwork)
        {
            return elapsed >= MissingArtworkSettle;
        }

        var isStale = !string.IsNullOrEmpty(incomingFingerprint)
            && (string.Equals(incomingFingerprint, outgoingFingerprint, StringComparison.Ordinal)
                || string.Equals(incomingFingerprint, outgoingSessionFingerprint, StringComparison.Ordinal));

        // The next track of the same album repeats its cover; nothing to wait for.
        if (isStale)
        {
            return isSameAlbum || elapsed >= StaleThumbnailSettle;
        }

        return isOnlineCover || incomingStableFor >= ThumbnailStableTime;
    }
}
