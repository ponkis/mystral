using System.Text.RegularExpressions;
using Mystral.Models;

namespace Mystral.Services;

internal static partial class ScrobblingPolicy
{
    public static TimeSpan Threshold(TimeSpan duration, ScrobblingSettings settings)
    {
        var limit = TimeSpan.FromSeconds(settings.MaximumWaitSeconds);
        return duration > TimeSpan.Zero && duration / 2 < limit ? duration / 2 : limit;
    }

    public static LastFmTrackInfo PrepareTrack(LastFmTrackInfo track, ScrobblingSettings settings,
        TimeSpan playerDuration, TimeSpan? appleDuration)
    {
        var album = settings.CleanAlbumName
            ? AlbumSuffix().Replace(track.AlbumName, "").TrimEnd()
            : track.AlbumName;
        return track with
        {
            AlbumName = album.Length > 0 ? album : track.AlbumName,
            ArtistName = settings.FirstArtistOnly ? FirstArtist(track.ArtistName) : track.ArtistName,
            Duration = settings.UseAppleMusicDuration && appleDuration > TimeSpan.Zero
                ? appleDuration.Value
                : track.Duration > TimeSpan.Zero ? track.Duration : playerDuration
        };
    }

    public static string FirstArtist(string artist)
    {
        var primary = MusicBrainzService.StripFeaturingQualifier(artist);
        var separator = ArtistSeparator().Match(primary);
        if (separator.Success && separator.Index > 0)
        {
            primary = primary[..separator.Index].TrimEnd();
        }
        return primary.Length > 0 ? primary : artist;
    }

    [GeneratedRegex(@"(?:\s+[-–—]\s*(?:single|ep)|\s*\((?:single|ep)\)|\s*\[(?:single|ep)\])\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AlbumSuffix();

    // Require spaces around / and & to preserve names such as AC/DC and R&B.
    [GeneratedRegex(@"[,;、]|\s+(?:&|/|x|×|and|with|vs\.?)\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtistSeparator();
}
