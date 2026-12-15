using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Mystral.Models;
using Mystral.Parsing;
using Mystral.Services;

namespace Mystral.Views;

/// <summary>
/// Karaoke-style synced lyrics: each row stacks a dim base text with an identical
/// glowing overlay. With word timing, the overlay's per-word gradient brushes sweep
/// from left to right as each word is sung; line-timed rows light as a whole. An
/// optional smaller background-vocal sub-line is built the same way.
/// </summary>
public partial class MainWindow
{
    /// <summary>Compensates for the delay between the reported position and audible output.</summary>
    private static readonly TimeSpan KaraokeFillLead = TimeSpan.FromMilliseconds(80);

    /// <summary>Base-text opacity of the active row; the lit overlay carries full brightness.</summary>
    private const double KaraokeActiveUnsungOpacity = 0.42;
    private const double KaraokeBackgroundActiveUnsungOpacity = 0.32;
    private const double KaraokeBackgroundLitOpacity = 0.9;
    private const double KaraokeBackgroundInactiveOpacityScale = 0.8;
    private const double KaraokeGlowRestOpacity = 0.32;
    private const double KaraokeGlowHeldBoost = 0.42;
    private static readonly TimeSpan KaraokeHeldWordThreshold = TimeSpan.FromMilliseconds(700);
    private static readonly Color KaraokeLitColor = Color.FromRgb(255, 255, 255);

    internal sealed class KaraokeWord(LyricWord word, GradientStop lit, GradientStop unlit, double edge)
    {
        public LyricWord Word { get; } = word;
        public GradientStop Lit { get; } = lit;
        public GradientStop Unlit { get; } = unlit;

        /// <summary>Width of the soft leading edge, relative to the word's width.</summary>
        public double Edge { get; } = edge;

        public double Progress { get; set; } = -1;
    }

    internal sealed class KaraokeText(
        TextBlock baseText,
        TextBlock overlay,
        DropShadowEffect glow,
        double glowRadius,
        IReadOnlyList<KaraokeWord> words,
        bool isTimed)
    {
        public TextBlock Base { get; } = baseText;
        public TextBlock Overlay { get; } = overlay;
        public DropShadowEffect Glow { get; } = glow;
        public double GlowRadius { get; } = glowRadius;
        public IReadOnlyList<KaraokeWord> Words { get; } = words;

        /// <summary>False for line-timed text, which stays fully lit while its row is active.</summary>
        public bool IsTimed { get; } = isTimed;
        public double GlowIntensity { get; set; } = -1;
        public bool IsActive { get; set; }

        /// <summary>The overlay opacity the active row was last given; lower while playback is paused.</summary>
        public double LitOpacity { get; set; } = -1;
    }

    internal sealed record KaraokeRow(KaraokeText Main, KaraokeText? Background);

    internal static (FrameworkElement Content, TextBlock Block, KaraokeRow Karaoke) CreateKaraokeLyricContent(
        LyricLine line,
        double fontSize,
        double opacity,
        Thickness margin,
        Color foreground,
        double duetOppositeInset = 0)
    {
        var isSecondary = line.IsSecondaryVocal;
        var textAlignment = isSecondary ? TextAlignment.Right : TextAlignment.Left;
        var effectiveMargin = duetOppositeInset > 0
            ? isSecondary
                ? new Thickness(margin.Left + duetOppositeInset, margin.Top, margin.Right, margin.Bottom)
                : new Thickness(margin.Left, margin.Top, margin.Right + duetOppositeInset, margin.Bottom)
            : margin;

        var content = new StackPanel
        {
            Margin = effectiveMargin,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };

        var main = CreateKaraokeText(
            LyricKaraokeTiming.BuildMain(line),
            line.MainText,
            fontSize,
            FontWeights.Bold,
            opacity,
            foreground,
            glowRadius: Math.Round(fontSize * 0.5),
            textAlignment: textAlignment);
        content.Children.Add(main.Host);

        KaraokeText? background = null;
        if (line.HasBackground)
        {
            var backgroundFontSize = Math.Round(fontSize * 0.66 * 2) / 2;
            var created = CreateKaraokeText(
                LyricKaraokeTiming.BuildBackground(line),
                line.BackgroundText,
                backgroundFontSize,
                FontWeights.SemiBold,
                opacity * KaraokeBackgroundInactiveOpacityScale,
                foreground,
                glowRadius: Math.Round(backgroundFontSize * 0.45),
                textAlignment: textAlignment);
            created.Host.Margin = new Thickness(0, Math.Round(fontSize * 0.14), 0, 0);
            content.Children.Add(created.Host);
            background = created.Text;
        }

        return (content, main.Text.Base, new KaraokeRow(main.Text, background));
    }

    /// <summary>
    /// Builds base and overlay text from <paramref name="timedWords"/>, or from
    /// <paramref name="text"/> as a fully lit line when there is no word timing.
    /// </summary>
    private static (Grid Host, KaraokeText Text) CreateKaraokeText(
        IReadOnlyList<LyricWord> timedWords,
        string text,
        double fontSize,
        FontWeight fontWeight,
        double opacity,
        Color foreground,
        double glowRadius,
        TextAlignment textAlignment = TextAlignment.Left)
    {
        TextBlock CreateTextBlock() => new()
        {
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = textAlignment,
            FontSize = fontSize,
            FontWeight = fontWeight,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };

        var baseText = CreateTextBlock();
        baseText.Foreground = new SolidColorBrush(foreground);
        baseText.Opacity = opacity;

        var glow = new DropShadowEffect
        {
            Color = KaraokeLitColor,
            ShadowDepth = 0,
            BlurRadius = glowRadius,
            Opacity = KaraokeGlowRestOpacity,
            RenderingBias = RenderingBias.Performance
        };
        var overlay = CreateTextBlock();
        overlay.Foreground = Brushes.Transparent;
        overlay.Opacity = 0;
        overlay.Visibility = Visibility.Hidden;
        overlay.IsHitTestVisible = false;
        overlay.Effect = glow;

        var isTimed = timedWords.Count > 0;
        var words = isTimed ? timedWords : LyricKaraokeTiming.SplitUntimed(text);
        var karaokeWords = new List<KaraokeWord>(words.Count);
        foreach (var word in words)
        {
            var wordText = word.Text.TrimEnd();
            var trailing = word.Text[wordText.Length..];
            baseText.Inlines.Add(new Run(wordText));

            var lit = new GradientStop(KaraokeLitColor, 0);
            var unlit = new GradientStop(Color.FromArgb(0, KaraokeLitColor.R, KaraokeLitColor.G, KaraokeLitColor.B), 0);
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.5),
                EndPoint = new Point(1, 0.5),
                GradientStops = { lit, unlit }
            };
            overlay.Inlines.Add(new Run(wordText) { Foreground = brush });

            // Trailing spaces get their own runs so each word's gradient spans only its glyphs.
            if (trailing.Length > 0)
            {
                baseText.Inlines.Add(new Run(trailing));
                overlay.Inlines.Add(new Run(trailing));
            }

            var edge = Math.Clamp(1.4 / Math.Max(1, wordText.Length), 0.1, 0.6);
            var karaokeWord = new KaraokeWord(word, lit, unlit, edge);
            SetKaraokeWordProgress(karaokeWord, isTimed ? 0 : 1);
            karaokeWords.Add(karaokeWord);
        }

        var host = new Grid();
        host.Children.Add(baseText);
        host.Children.Add(overlay);
        return (host, new KaraokeText(baseText, overlay, glow, glowRadius, karaokeWords, isTimed));
    }

    private static void SetKaraokeWordProgress(KaraokeWord word, double progress)
    {
        // The lit/unlit boundary travels from fully before the word (progress 0) to fully
        // past it (progress 1), with a soft edge so characters brighten one after another.
        var leading = progress * (1 + word.Edge);
        word.Lit.Offset = leading - word.Edge;
        word.Unlit.Offset = leading;
        word.Progress = progress;
    }

    private void ApplyKaraokeVisualState(
        IReadOnlyList<LyricVisual> visuals,
        int index,
        bool isActive,
        bool isDimmed,
        double targetOpacity,
        Color targetColor,
        int milliseconds)
    {
        if (index < 0 || index >= visuals.Count || visuals[index].Karaoke is not { } karaoke)
        {
            return;
        }

        // The overlay must keep the base text's weight so its glyphs stay aligned while it fades.
        karaoke.Main.Overlay.FontWeight = isActive ? FontWeights.Bold : FontWeights.SemiBold;
        SetKaraokeOverlayActive(karaoke.Main, isActive, LyricPlaybackDimming.ScaleLitOverlay(isDimmed, 1));
        if (karaoke.Background is not { } background)
        {
            return;
        }

        if (background.Base.Foreground is SolidColorBrush brush && !brush.IsFrozen)
        {
            AnimateBrushColor(brush, targetColor);
        }

        AnimateDouble(
            background.Base,
            OpacityProperty,
            isActive ? KaraokeBackgroundActiveUnsungOpacity : targetOpacity * KaraokeBackgroundInactiveOpacityScale,
            milliseconds);
        SetKaraokeOverlayActive(
            background,
            isActive,
            LyricPlaybackDimming.ScaleLitOverlay(isDimmed, KaraokeBackgroundLitOpacity));
    }

    /// <summary>
    /// Fades the lit overlay in or out, hiding it once faded so idle rows carry no live effect.
    /// An active row whose lit opacity changes (pause and resume) eases to the new level.
    /// </summary>
    private static void SetKaraokeOverlayActive(KaraokeText text, bool isActive, double litOpacity)
    {
        var wasActive = text.IsActive;
        if (wasActive == isActive
            && (isActive
                ? Math.Abs(text.LitOpacity - litOpacity) < 0.001
                : text.Overlay.Visibility != Visibility.Visible))
        {
            return;
        }

        text.IsActive = isActive;
        var overlay = text.Overlay;
        if (isActive)
        {
            text.LitOpacity = litOpacity;
            overlay.Visibility = Visibility.Visible;
            AnimateDouble(
                overlay,
                OpacityProperty,
                litOpacity,
                wasActive ? LyricPlaybackDimming.TransitionMilliseconds : 180);
            return;
        }

        text.LitOpacity = -1;

        var fadeOut = new DoubleAnimation
        {
            To = 0,
            Duration = TimeSpan.FromMilliseconds(260),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        fadeOut.Completed += (_, _) =>
        {
            if (!text.IsActive)
            {
                overlay.Visibility = Visibility.Hidden;
            }
        };
        overlay.BeginAnimation(OpacityProperty, fadeOut, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>Advances the karaoke fill of each visible surface's active row; runs every frame.</summary>
    private void UpdateKaraokeFill()
    {
        if (Lyrics.Status != LyricsStatus.Synced)
        {
            return;
        }

        var position = _lastLyricsPosition + KaraokeFillLead;
        UpdateKaraokeRow(_lyricVisuals, _activeLyricIndex, position);
        if (_isMusicInfoLyricsVisible)
        {
            UpdateKaraokeRow(_musicInfoLyricVisuals, _activeMusicInfoLyricIndex, position);
        }

        if (_isFullscreen && _isFullscreenLyrics)
        {
            UpdateKaraokeRow(_fullscreenLyricVisuals, _activeFullscreenLyricIndex, position);
        }
    }

    private static void UpdateKaraokeRow(IReadOnlyList<LyricVisual> visuals, int activeIndex, TimeSpan position)
    {
        if (activeIndex < 0 || activeIndex >= visuals.Count || visuals[activeIndex].Karaoke is not { } karaoke)
        {
            return;
        }

        UpdateKaraokeText(karaoke.Main, position);
        if (karaoke.Background is { } background)
        {
            UpdateKaraokeText(background, position);
        }
    }

    private static void UpdateKaraokeText(KaraokeText text, TimeSpan position)
    {
        if (!text.IsTimed)
        {
            return;
        }

        var heldIntensity = 0.0;
        foreach (var word in text.Words)
        {
            var progress = LyricKaraokeTiming.GetProgress(word.Word, position);
            if (Math.Abs(progress - word.Progress) > 0.001)
            {
                SetKaraokeWordProgress(word, progress);
            }

            // Sustained words swell the glow while they are held, like a singer leaning into a note.
            var duration = word.Word.End - word.Word.Start;
            if (progress is > 0 and < 1 && duration >= KaraokeHeldWordThreshold)
            {
                var ramp = Math.Min(1, (duration.TotalSeconds - KaraokeHeldWordThreshold.TotalSeconds) / 0.8 + 0.4);
                heldIntensity = Math.Max(heldIntensity, Math.Sin(Math.PI * progress) * ramp);
            }
        }

        if (Math.Abs(heldIntensity - text.GlowIntensity) > 0.01)
        {
            text.GlowIntensity = heldIntensity;
            text.Glow.Opacity = KaraokeGlowRestOpacity + (KaraokeGlowHeldBoost * heldIntensity);
            text.Glow.BlurRadius = text.GlowRadius * (1 + (0.6 * heldIntensity));
        }
    }
}
