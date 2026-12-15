using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mystral.Models;

namespace Mystral.Controls;

/// <summary>
/// Frame indices inside Windows Media Player 12's 33-frame star sprite sheet
/// (<c>Resources/Images/wmp_stars.png</c>, 429x16, 13x16 per star).
/// </summary>
public enum WmpStarSpriteState
{
    Empty = 0,
    UserFilled = 5,
    HoverOutline = 10,
    HoverFilled = 15,
    Disabled = 20,
    AverageFilled = 25,
    AverageQuarter = 30,
    AverageHalf = 31,
    AverageThreeQuarter = 32
}

/// <summary>
/// Pure sprite-frame selection, quarter-star quantization, distribution-chart
/// math, and cached <see cref="CroppedBitmap"/> slices for WMP12 star and meter
/// assets.
/// </summary>
public static class WmpStarSprites
{
    public const int FrameWidth = 13;
    public const int FrameHeight = 16;
    public const int FrameCount = 33;
    private const string StarSheetRelativePath = "Resources/Images/wmp_stars.png";
    private const string BlueBarRelativePath = "Resources/Images/wmp_bar_blue.png";

    private static readonly object CacheSync = new();
    private static Dictionary<WmpStarSpriteState, BitmapSource>? _starFrames;
    private static BitmapSource? _glossyBlueBar;
    private static bool _starSheetAttempted;
    private static bool _blueBarAttempted;

    public static Int32Rect GetFrameRect(WmpStarSpriteState state)
    {
        var index = (int)state;
        if (index < 0 || index >= FrameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "Invalid WMP star sprite frame index.");
        }

        return new Int32Rect(index * FrameWidth, 0, FrameWidth, FrameHeight);
    }

    public static WmpStarSpriteState GetStarState(
        int starIndexOneBased,
        double average,
        int userRating,
        int hoverStars,
        bool isInteractive,
        bool isEnabled)
    {
        if (starIndexOneBased is < 1 or > GlobeRatingSummary.MaxStars)
        {
            throw new ArgumentOutOfRangeException(
                nameof(starIndexOneBased),
                starIndexOneBased,
                $"Star index must be from 1 to {GlobeRatingSummary.MaxStars}.");
        }

        if (!isEnabled)
        {
            if (userRating is >= 1 and <= GlobeRatingSummary.MaxStars)
            {
                return starIndexOneBased <= userRating
                    ? WmpStarSpriteState.UserFilled
                    : WmpStarSpriteState.Disabled;
            }

            if (average > 0)
            {
                return GetAverageStarState(starIndexOneBased, average, WmpStarSpriteState.Disabled);
            }

            return WmpStarSpriteState.Disabled;
        }

        if (isInteractive && hoverStars is >= 1 and <= GlobeRatingSummary.MaxStars)
        {
            return starIndexOneBased <= hoverStars
                ? WmpStarSpriteState.HoverFilled
                : WmpStarSpriteState.HoverOutline;
        }

        if (userRating is >= 1 and <= GlobeRatingSummary.MaxStars)
        {
            return starIndexOneBased <= userRating
                ? WmpStarSpriteState.UserFilled
                : WmpStarSpriteState.Empty;
        }

        if (average > 0)
        {
            return GetAverageStarState(starIndexOneBased, average, WmpStarSpriteState.Empty);
        }

        return WmpStarSpriteState.Empty;
    }

    public static WmpStarSpriteState GetAverageStarState(
        int starIndexOneBased,
        double average,
        WmpStarSpriteState emptyState = WmpStarSpriteState.Empty)
    {
        if (!double.IsFinite(average) || average <= 0)
        {
            return emptyState;
        }

        var clamped = Math.Clamp(average, 0, GlobeRatingSummary.MaxStars);
        var delta = clamped - (starIndexOneBased - 1);
        if (delta >= 0.875)
        {
            return WmpStarSpriteState.AverageFilled;
        }

        if (delta >= 0.625)
        {
            return WmpStarSpriteState.AverageThreeQuarter;
        }

        if (delta >= 0.375)
        {
            return WmpStarSpriteState.AverageHalf;
        }

        if (delta >= 0.125)
        {
            return WmpStarSpriteState.AverageQuarter;
        }

        return emptyState;
    }

    public static double GetDistributionBarFraction(int bucketCount, int totalCount)
    {
        if (totalCount <= 0 || bucketCount <= 0)
        {
            return 0;
        }

        return Math.Clamp((double)bucketCount / totalCount, 0, 1);
    }

    public static int GetDistributionPercent(int bucketCount, int totalCount)
    {
        if (totalCount <= 0 || bucketCount <= 0)
        {
            return 0;
        }

        return (int)Math.Round(GetDistributionBarFraction(bucketCount, totalCount) * 100d, MidpointRounding.AwayFromZero);
    }

    public static BitmapSource? GetStarSprite(WmpStarSpriteState state)
    {
        lock (CacheSync)
        {
            if (!_starSheetAttempted)
            {
                _starSheetAttempted = true;
                _starFrames = TryLoadStarFrames();
            }

            return _starFrames is not null && _starFrames.TryGetValue(state, out var sprite)
                ? sprite
                : null;
        }
    }

    /// <summary>
    /// Returns the clean inner 40x6 glossy Aero cyan-blue strip cropped from
    /// WMP12's 48x8 meter bar so it stretches crisply at any width inside a
    /// rounded glass bar track.
    /// </summary>
    public static BitmapSource? GetGlossyBlueBarSprite()
    {
        lock (CacheSync)
        {
            if (!_blueBarAttempted)
            {
                _blueBarAttempted = true;
                _glossyBlueBar = TryLoadGlossyBlueBar();
            }

            return _glossyBlueBar;
        }
    }

    private static Dictionary<WmpStarSpriteState, BitmapSource>? TryLoadStarFrames()
    {
        if (!TryLoadSiteBitmap(StarSheetRelativePath, out var sheet))
        {
            return null;
        }

        if (sheet.PixelWidth < FrameWidth * FrameCount || sheet.PixelHeight < FrameHeight)
        {
            return null;
        }

        var frames = new Dictionary<WmpStarSpriteState, BitmapSource>();
        foreach (var state in Enum.GetValues<WmpStarSpriteState>())
        {
            var cropped = new CroppedBitmap(sheet, GetFrameRect(state));
            cropped.Freeze();
            frames[state] = cropped;
        }

        return frames;
    }

    private static BitmapSource? TryLoadGlossyBlueBar()
    {
        if (!TryLoadSiteBitmap(BlueBarRelativePath, out var sheet))
        {
            return null;
        }

        if (sheet.PixelWidth < 12 || sheet.PixelHeight < 8)
        {
            return null;
        }

        var cropped = new CroppedBitmap(sheet, new Int32Rect(4, 1, sheet.PixelWidth - 8, sheet.PixelHeight - 2));
        cropped.Freeze();
        return cropped;
    }

    private static bool TryLoadSiteBitmap(string relativePath, out BitmapSource bitmap)
    {
        bitmap = null!;
        var fullPath = Path.Combine(AppContext.BaseDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(fullPath))
        {
            return false;
        }

        try
        {
            var loaded = new BitmapImage();
            loaded.BeginInit();
            loaded.CacheOption = BitmapCacheOption.OnLoad;
            loaded.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
            loaded.UriSource = new Uri(fullPath, UriKind.Absolute);
            loaded.EndInit();
            loaded.Freeze();
            bitmap = loaded;
            return true;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or UriFormatException)
        {
        }

        return false;
    }
}
