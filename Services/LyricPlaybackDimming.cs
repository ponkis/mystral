using System.Windows.Media;
using Mystral.Models;

namespace Mystral.Services;

/// <summary>
/// How lyric rows read while playback is paused or stopped: the active row loses
/// its white highlight (text, karaoke overlay, glow, and <c>cd_thing.png</c> band)
/// and turns gray, and every other row dims a little. Scrolling while paused
/// temporarily lifts dimming until scrolling stops; resuming also animates back.
/// </summary>
public static class LyricPlaybackDimming
{
    /// <summary>Text color of the active row while paused.</summary>
    public static readonly Color PausedActiveColor = Color.FromRgb(150, 158, 158);

    /// <summary>Text color of plain (unsynced) lyrics while paused.</summary>
    public static readonly Color PausedPlainColor = Color.FromRgb(150, 158, 158);

    /// <summary>Opacity of an active row's text while paused (it is 1 while playing).</summary>
    public const double PausedActiveOpacity = 0.62;

    /// <summary>Scale applied to every inactive row's opacity while paused.</summary>
    public const double PausedInactiveOpacityScale = 0.75;

    /// <summary>Scale applied to the karaoke overlay's lit opacity (and with it, its glow).</summary>
    public const double PausedLitOverlayScale = 0.38;

    /// <summary>Scale applied to the active row's <c>cd_thing.png</c> band layers.</summary>
    public const double PausedHighlightScale = 0.3;

    /// <summary>Scale applied to plain lyrics' opacity while paused.</summary>
    public const double PausedPlainOpacityScale = 0.62;

    /// <summary>Milliseconds for the pause, scroll-wake, and resume transitions.</summary>
    public const int TransitionMilliseconds = 420;

    /// <summary>Milliseconds lyrics stay lit after the last scroll event while paused.</summary>
    public const int ScrollLitDurationMilliseconds = 4000;

    /// <summary>Lyrics gray out whenever a media session exists but is not playing.</summary>
    public static bool IsPaused(MediaSnapshot snapshot)
    {
        return snapshot.HasSession && !snapshot.IsPlaying;
    }

    /// <summary>
    /// Whether a lyric surface should show the paused dimmed appearance.
    /// Scrolling while paused temporarily lifts dimming until scrolling stops.
    /// </summary>
    public static bool ShouldDim(bool isPlaybackPaused, bool isScrollLit)
    {
        return isPlaybackPaused && !isScrollLit;
    }

    /// <summary>The paused variant of a synced row's playing-state opacity and color.</summary>
    public static (double Opacity, Color Color) ApplyToSyncedRow(
        bool isPaused,
        bool isActive,
        double opacity,
        Color color)
    {
        if (!isPaused)
        {
            return (opacity, color);
        }

        return isActive
            ? (Math.Min(opacity, PausedActiveOpacity), PausedActiveColor)
            : (opacity * PausedInactiveOpacityScale, color);
    }

    public static double ScaleLitOverlay(bool isPaused, double litOpacity)
    {
        return isPaused ? litOpacity * PausedLitOverlayScale : litOpacity;
    }

    public static double ScaleHighlight(bool isPaused, double opacity)
    {
        return isPaused ? opacity * PausedHighlightScale : opacity;
    }

    public static (double Opacity, Color Color) ApplyToPlainLyrics(bool isPaused, double opacity, Color color)
    {
        return isPaused ? (opacity * PausedPlainOpacityScale, PausedPlainColor) : (opacity, color);
    }
}
