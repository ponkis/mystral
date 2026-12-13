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
    private static readonly ConcurrentDictionary<string, ImageSource> TaskbarGlyphCache = new(StringComparer.OrdinalIgnoreCase);
    private const double TaskbarGlyphCanvasSize = 16.0;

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

    public static ImageSource CreateTaskbarPlaybackIcon(
        TaskbarPlaybackGlyph glyph,
        bool isEnabled,
        TaskbarPlaybackTheme theme)
    {
        var color = ResolveTaskbarGlyphColor(isEnabled, theme);
        var cacheKey = $"{glyph}|{(isEnabled ? 1 : 0)}|{theme}|{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
        return TaskbarGlyphCache.GetOrAdd(cacheKey, _ =>
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();

            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(
                Brushes.Transparent,
                null,
                new RectangleGeometry(new Rect(0, 0, TaskbarGlyphCanvasSize, TaskbarGlyphCanvasSize))));
            drawing.Children.Add(new GeometryDrawing(
                brush,
                null,
                CreateTaskbarGlyphGeometry(glyph)));
            drawing.Freeze();

            var source = new DrawingImage(drawing);
            source.Freeze();
            return source;
        });
    }

    internal static Color ResolveTaskbarGlyphColor(bool isEnabled, TaskbarPlaybackTheme theme)
    {
        return theme switch
        {
            TaskbarPlaybackTheme.Light => isEnabled
                ? Color.FromArgb(0xE6, 0x1A, 0x1A, 0x1A)
                : Color.FromArgb(0x5C, 0x1A, 0x1A, 0x1A),
            TaskbarPlaybackTheme.HighContrast => isEnabled
                ? SystemColors.WindowTextColor
                : SystemColors.GrayTextColor,
            _ => isEnabled
                ? Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF)
                : Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)
        };
    }

    private static Geometry CreateTaskbarGlyphGeometry(TaskbarPlaybackGlyph glyph)
    {
        Geometry geometry = glyph switch
        {
            TaskbarPlaybackGlyph.Play => CreateRoundedTriangle(
                new Point(4.6, 2.8),
                new Point(12.8, 8.0),
                new Point(4.6, 13.2),
                cornerRadius: 0.85),
            TaskbarPlaybackGlyph.Pause => CreatePauseGeometry(),
            TaskbarPlaybackGlyph.Previous => CreateSkipGeometry(isNext: false),
            TaskbarPlaybackGlyph.Next => CreateSkipGeometry(isNext: true),
            _ => Geometry.Empty
        };

        if (geometry.CanFreeze && !geometry.IsFrozen)
        {
            geometry.Freeze();
        }

        return geometry;
    }

    private static Geometry CreatePauseGeometry()
    {
        var group = new GeometryGroup();
        group.Children.Add(new RectangleGeometry(new Rect(5.0, 3.0, 2.0, 10.0), 0.6, 0.6));
        group.Children.Add(new RectangleGeometry(new Rect(9.0, 3.0, 2.0, 10.0), 0.6, 0.6));
        group.Freeze();
        return group;
    }

    private static Geometry CreateSkipGeometry(bool isNext)
    {
        var group = new GeometryGroup();
        if (isNext)
        {
            group.Children.Add(CreateRoundedTriangle(
                new Point(3.1, 3.5),
                new Point(10.7, 8.0),
                new Point(3.1, 12.5),
                cornerRadius: 0.75));
            group.Children.Add(new RectangleGeometry(new Rect(11.3, 3.5, 1.6, 9.0), 0.55, 0.55));
        }
        else
        {
            group.Children.Add(new RectangleGeometry(new Rect(3.1, 3.5, 1.6, 9.0), 0.55, 0.55));
            group.Children.Add(CreateRoundedTriangle(
                new Point(12.9, 3.5),
                new Point(5.3, 8.0),
                new Point(12.9, 12.5),
                cornerRadius: 0.75));
        }

        group.Freeze();
        return group;
    }

    private static PathGeometry CreateRoundedTriangle(Point p0, Point p1, Point p2, double cornerRadius)
    {
        var points = new[] { p0, p1, p2 };
        var figure = new PathFigure { IsClosed = true, IsFilled = true };

        for (var i = 0; i < 3; i++)
        {
            var prev = points[(i + 2) % 3];
            var curr = points[i];
            var next = points[(i + 1) % 3];

            var toPrev = prev - curr;
            var toNext = next - curr;
            var lenPrev = toPrev.Length;
            var lenNext = toNext.Length;
            var radius = Math.Min(cornerRadius, Math.Min(lenPrev, lenNext) * 0.45);

            var entry = curr + (toPrev * (radius / lenPrev));
            var exit = curr + (toNext * (radius / lenNext));

            if (i == 0)
            {
                figure.StartPoint = entry;
            }
            else
            {
                figure.Segments.Add(new LineSegment(entry, isStroked: false));
            }

            figure.Segments.Add(new QuadraticBezierSegment(curr, exit, isStroked: false));
        }

        var path = new PathGeometry([figure]);
        path.Freeze();
        return path;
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
