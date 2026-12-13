using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mystral.Services;

public static class IconImageSource
{
    private static readonly ConcurrentDictionary<string, ImageSource> SiteImageCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, ImageSource> FrameCache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource LoadSiteImage(string relativePath)
    {
        var normalizedPath = relativePath.TrimStart('/', '\\').Replace('\\', '/');
        return SiteImageCache.GetOrAdd(normalizedPath, static key =>
            key.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
                ? LoadBestFrame(key)
                : LoadBitmap(key));
    }

    public static ImageSource LoadBestFrame(string relativePath)
    {
        return LoadFrame(relativePath, targetSize: null);
    }

    public static ImageSource LoadBestFitFrame(string relativePath, int targetSize)
    {
        return LoadFrame(relativePath, targetSize);
    }

    public static ImageSource LoadOverlayIcon(
        string primaryRelativePath,
        string badgeRelativePath)
    {
        var primary = LoadBestFitFrame(primaryRelativePath, 32);
        var badge = LoadBestFitFrame(badgeRelativePath, 16);
        var drawing = new DrawingGroup();
        drawing.Children.Add(new ImageDrawing(primary, new Rect(0, 0, 29, 29)));
        drawing.Children.Add(new ImageDrawing(badge, new Rect(16, 16, 16, 16)));
        drawing.Freeze();
        var source = new DrawingImage(drawing);
        source.Freeze();
        return source;
    }

    private static ImageSource LoadFrame(string relativePath, int? targetSize)
    {
        var normalizedPath = relativePath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        var cacheKey = targetSize is { } size ? $"{normalizedPath}|{size}" : normalizedPath;
        return FrameCache.GetOrAdd(cacheKey, _ =>
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, normalizedPath);

            var decoder = BitmapDecoder.Create(
                new Uri(iconPath, UriKind.Absolute),
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);

            var frames = decoder.Frames;
            var frame = targetSize is null
                ? frames
                    .OrderByDescending(static candidate => candidate.PixelWidth * candidate.PixelHeight)
                    .ThenByDescending(static candidate => candidate.Format.BitsPerPixel)
                    .First()
                : frames
                    .OrderBy(candidate => Math.Abs(candidate.PixelWidth - targetSize.Value) + Math.Abs(candidate.PixelHeight - targetSize.Value))
                    .ThenBy(candidate => candidate.PixelWidth < targetSize.Value || candidate.PixelHeight < targetSize.Value)
                    .ThenByDescending(static candidate => candidate.Format.BitsPerPixel)
                    .ThenBy(static candidate => candidate.PixelWidth * candidate.PixelHeight)
                    .First();

            frame.Freeze();
            return frame;
        });
    }

    private static ImageSource LoadBitmap(string normalizedPath)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri($"pack://siteoforigin:,,,/{normalizedPath}", UriKind.Absolute);
        image.EndInit();
        image.Freeze();
        return image;
    }
}
