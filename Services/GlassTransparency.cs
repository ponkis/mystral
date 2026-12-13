namespace Mystral.Services;

/// <summary>
/// Maps the user's 0–100 glass transparency setting (0 = solid, 50 = default
/// Aero glass, 100 = most transparent) onto per-layer alpha values and element
/// opacities while preserving Mystral's default look at 50% and keeping a
/// non-zero hit-test floor at 100%.
/// </summary>
public static class GlassTransparency
{
    public const int Minimum = 0;
    public const int Default = 50;
    public const int Maximum = 100;

    private const double BackingClearRatio = 0.08;
    private const double PillBackingClearRatio = 0.12;
    private const double ScrimClearRatio = 0.08;
    private const double ContentWellClearRatio = 0.28;
    private const double BackdropClearRatio = 0.12;
    private const double GlowClearRatio = 0.24;
    private const double GlossClearRatio = 0.30;
    private const double BorderClearRatio = 0.65;
    private const double BorderSolidBoost = 0.35;
    private const byte MinimumBackingAlpha = 8;
    private const byte MinimumPillBackingAlpha = 12;

    public static int Normalize(int value)
    {
        return Math.Clamp(value, Minimum, Maximum);
    }

    /// <summary>
    /// Scales a primary glass backing alpha stop (e.g. CardTopStop, ShellTopStop).
    /// 0% reaches 0xFF (solid), 50% preserves baseAlpha, and 100% clears down to
    /// a thin glass floor (at least 8/255 so layered-window hit testing stays intact).
    /// </summary>
    public static byte ScaleBackingAlpha(byte baseAlpha, int transparency)
    {
        var level = Normalize(transparency);
        if (level == Default)
        {
            return baseAlpha;
        }

        if (level < Default)
        {
            var solidFactor = (Default - level) / (double)Default;
            return ClampByte(baseAlpha + ((255 - baseAlpha) * solidFactor));
        }

        var clearFactor = (level - Default) / (double)(Maximum - Default);
        var minAlpha = Math.Max((double)MinimumBackingAlpha, baseAlpha * BackingClearRatio);
        return ClampByte(baseAlpha - ((baseAlpha - minAlpha) * clearFactor));
    }

    /// <summary>
    /// Scales the floating playback pill's backing alpha stops.
    /// </summary>
    public static byte ScalePillBackingAlpha(byte baseAlpha, int transparency)
    {
        var level = Normalize(transparency);
        if (level == Default)
        {
            return baseAlpha;
        }

        if (level < Default)
        {
            var solidFactor = (Default - level) / (double)Default;
            return ClampByte(baseAlpha + ((255 - baseAlpha) * solidFactor));
        }

        var clearFactor = (level - Default) / (double)(Maximum - Default);
        var minAlpha = Math.Max((double)MinimumPillBackingAlpha, baseAlpha * PillBackingClearRatio);
        return ClampByte(baseAlpha - ((baseAlpha - minAlpha) * clearFactor));
    }

    /// <summary>
    /// Scales an internal tinted scrim layered above a glass backing (MediaPanel,
    /// LyricsTint, InfoShell base). Keeps baseAlpha from 0%..50% so it does not
    /// hide the solid backing's gradient and gloss, then clears from 50%..100%.
    /// </summary>
    public static byte ScaleOverlayScrimAlpha(byte baseAlpha, int transparency)
    {
        return ScaleClearOnlyAlpha(baseAlpha, transparency, ScrimClearRatio, minFloor: 3);
    }

    /// <summary>
    /// Scales the Music Information tab and content-well scrims so tabs remain
    /// structured and readable across both solid and ultra-clear glass.
    /// </summary>
    public static byte ScaleContentWellAlpha(byte baseAlpha, int transparency)
    {
        return ScaleClearOnlyAlpha(baseAlpha, transparency, ContentWellClearRatio, minFloor: 10);
    }

    /// <summary>
    /// Scales an internal glass glow gradient stop alpha.
    /// </summary>
    public static byte ScaleGlowAlpha(byte baseAlpha, int transparency)
    {
        return ScaleClearOnlyAlpha(baseAlpha, transparency, GlowClearRatio, minFloor: 4);
    }

    /// <summary>
    /// Scales a glass card outer border alpha, keeping the frame outline legible
    /// across the full range.
    /// </summary>
    public static byte ScaleBorderAlpha(byte baseAlpha, int transparency)
    {
        var level = Normalize(transparency);
        if (level == Default)
        {
            return baseAlpha;
        }

        if (level < Default)
        {
            var solidFactor = (Default - level) / (double)Default;
            return ClampByte(baseAlpha + ((255 - baseAlpha) * BorderSolidBoost * solidFactor));
        }

        var clearFactor = (level - Default) / (double)(Maximum - Default);
        var minAlpha = baseAlpha * BorderClearRatio;
        return ClampByte(baseAlpha - ((baseAlpha - minAlpha) * clearFactor));
    }

    /// <summary>
    /// Scales blurred cover-art backdrop opacity.
    /// </summary>
    public static double ScaleBackdropOpacity(double baseOpacity, int transparency)
    {
        return ScaleClearOnlyOpacity(baseOpacity, transparency, BackdropClearRatio);
    }

    /// <summary>
    /// Scales decorative glass glow overlay opacity.
    /// </summary>
    public static double ScaleGlowOpacity(double baseOpacity, int transparency)
    {
        return ScaleClearOnlyOpacity(baseOpacity, transparency, GlowClearRatio);
    }

    /// <summary>
    /// Scales specular glass gloss highlight opacity.
    /// </summary>
    public static double ScaleGlossOpacity(double baseOpacity, int transparency)
    {
        return ScaleClearOnlyOpacity(baseOpacity, transparency, GlossClearRatio);
    }

    private static byte ScaleClearOnlyAlpha(
        byte baseAlpha,
        int transparency,
        double clearRatio,
        byte minFloor)
    {
        var level = Normalize(transparency);
        if (level <= Default || baseAlpha == 0)
        {
            return baseAlpha;
        }

        var clearFactor = (level - Default) / (double)(Maximum - Default);
        var minAlpha = Math.Min(baseAlpha, Math.Max((double)minFloor, baseAlpha * clearRatio));
        return ClampByte(baseAlpha - ((baseAlpha - minAlpha) * clearFactor));
    }

    private static double ScaleClearOnlyOpacity(
        double baseOpacity,
        int transparency,
        double clearRatio)
    {
        baseOpacity = Math.Clamp(baseOpacity, 0, 1);
        var level = Normalize(transparency);
        if (level <= Default || baseOpacity <= 0)
        {
            return baseOpacity;
        }

        var clearFactor = (level - Default) / (double)(Maximum - Default);
        var minOpacity = baseOpacity * clearRatio;
        return Math.Clamp(baseOpacity - ((baseOpacity - minOpacity) * clearFactor), 0, 1);
    }

    private static byte ClampByte(double value)
    {
        return (byte)Math.Clamp(Math.Round(value), 0, 255);
    }
}
