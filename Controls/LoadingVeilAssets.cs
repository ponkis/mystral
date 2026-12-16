using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mystral.Models;

namespace Mystral.Controls;

/// <summary>
/// Shared pieces of the loading surfaces and artwork veils: the bundled busy-wheel
/// frames, warning/error status icons, and grayscale placeholder conversion.
/// </summary>
internal static class LoadingVeilAssets
{
    private static IReadOnlyList<BitmapImage>? _busyWheelFrames;
    private static BitmapImage? _warningIcon;
    private static bool _warningIconLoaded;
    private static BitmapImage? _errorIcon;
    private static bool _errorIconLoaded;

    public static IReadOnlyList<BitmapImage> BusyWheelFrames => _busyWheelFrames ??= LoadBusyWheelFrames();

    public static BitmapImage? WarningIcon
    {
        get
        {
            if (!_warningIconLoaded)
            {
                _warningIcon = LoadBundledImage("WarningIcon.png");
                _warningIconLoaded = true;
            }

            return _warningIcon;
        }
    }

    public static BitmapImage? ErrorIcon
    {
        get
        {
            if (!_errorIconLoaded)
            {
                _errorIcon = LoadBundledImage("ErrorIcon.png");
                _errorIconLoaded = true;
            }

            return _errorIcon;
        }
    }

    public static BitmapImage? GetStatusIcon(LoadingStatusIcon icon) =>
        icon switch
        {
            LoadingStatusIcon.Warning => WarningIcon,
            LoadingStatusIcon.Error => ErrorIcon,
            _ => null
        };

    /// <summary>The picture in grayscale, or null when there is none.</summary>
    public static ImageSource? CreateGrayscale(BitmapSource? picture)
    {
        if (picture is null)
        {
            return null;
        }

        try
        {
            return ConvertToGray(picture);
        }
        catch (InvalidOperationException)
        {
            // A frame decoded on a worker thread (artist photos) stays tied to that
            // thread even when frozen; its pixels can still be copied.
            try
            {
                return ConvertToGray(CopyPixels(picture));
            }
            catch (Exception)
            {
                return null;
            }
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static ImageSource ConvertToGray(BitmapSource picture)
    {
        var gray = new FormatConvertedBitmap(picture, PixelFormats.Gray8, null, 0);
        gray.Freeze();
        return gray;
    }

    private static BitmapSource CopyPixels(BitmapSource picture)
    {
        var stride = (picture.PixelWidth * picture.Format.BitsPerPixel + 7) / 8;
        var pixels = new byte[stride * picture.PixelHeight];
        picture.CopyPixels(pixels, stride, 0);
        var copy = BitmapSource.Create(
            picture.PixelWidth,
            picture.PixelHeight,
            picture.DpiX,
            picture.DpiY,
            picture.Format,
            picture.Palette,
            pixels,
            stride);
        copy.Freeze();
        return copy;
    }

    private static IReadOnlyList<BitmapImage> LoadBusyWheelFrames()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Resources", "Images");
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var frames = new List<BitmapImage>();
        foreach (var file in Directory.GetFiles(directory, "Windows 7 Busy_page_*.png").OrderBy(static file => file))
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(file, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            frames.Add(image);
        }

        return frames;
    }

    private static BitmapImage? LoadBundledImage(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Resources", "Images", fileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
