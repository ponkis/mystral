using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;
using PixelPoint = System.Drawing.Point;
using PixelSize = System.Drawing.Size;

namespace Mystral.Controls;

// A layered HWND keeps its previous bitmap when moved. LocationChanged is
// too late to correct that bitmap. Supply the pixels and bounds together for
// the single native resize, then let WPF present the live animation as usual.
internal sealed class PlayerWindowFrame
{
    private readonly PixelPoint _origin;
    private readonly PixelSize _size;
    internal PixelPoint Offset { get; }
    internal BitmapSource Pixels { get; }

    private PlayerWindowFrame(PixelPoint origin, PixelSize size, PixelPoint offset, RenderTargetBitmap frame)
    {
        _origin = origin;
        _size = size;
        Offset = offset;
        Pixels = frame;
    }

    internal static PlayerWindowFrame? Capture(FrameworkElement window, Point oldOrigin, Rect bounds, DpiScale dpi,
        IEnumerable<FrameworkElement> layers)
    {
        var x = dpi.DpiScaleX;
        var y = dpi.DpiScaleY;
        var origin = new PixelPoint((int)Math.Round(bounds.X * x), (int)Math.Round(bounds.Y * y));
        var size = new PixelSize((int)Math.Round(bounds.Width * x), (int)Math.Round(bounds.Height * y));
        var current = new System.Drawing.Rectangle((int)oldOrigin.X, (int)oldOrigin.Y,
            (int)Math.Round(window.ActualWidth * x), (int)Math.Round(window.ActualHeight * y));
        var overlap = System.Drawing.Rectangle.Intersect(current, new System.Drawing.Rectangle(origin, size));
        if (overlap.Width <= 0 || overlap.Height <= 0) return null;

        // Rendering the entire window would process the cached fullscreen
        // blur even when hidden. Sample just the visible foreground layers.
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            foreach (var layer in layers)
            {
                if (layer.Visibility != Visibility.Visible || layer.Opacity <= 0 ||
                    layer.ActualWidth <= 0 || layer.ActualHeight <= 0) continue;
                // Absolute brush coordinates include the layer's offset and
                // transform in its parent. Account for them exactly once.
                var parent = (Visual)VisualTreeHelper.GetParent(layer);
                var rect = PlayerMotion.Bounds(layer, window);
                rect.Offset((current.Left - overlap.Left) / x, (current.Top - overlap.Top) / y);
                context.DrawRectangle(new VisualBrush(layer)
                {
                    AutoLayoutContent = false,
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = PlayerMotion.Bounds(layer, parent),
                    Stretch = Stretch.Fill
                }, null, rect);
            }
        }
        if (drawing.ContentBounds.IsEmpty) return null;
        var frame = new RenderTargetBitmap(overlap.Width, overlap.Height, dpi.PixelsPerInchX,
            dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        frame.Render(drawing);
        return new PlayerWindowFrame(origin, size,
            new PixelPoint(overlap.Left - origin.X, overlap.Top - origin.Y), frame);
    }

    internal bool TryPresent(nint hwnd, double opacity)
    {
        if (hwnd == 0) return false;
        var dc = CreateCompatibleDC(0);
        if (dc == 0) return false;
        var header = new BitmapHeader
        {
            Size = Marshal.SizeOf<BitmapHeader>(), Width = _size.Width, Height = -_size.Height,
            Planes = 1, BitCount = 32
        };
        var bitmap = CreateDIBSection(dc, in header, 0, out var bits, 0, 0);
        var previous = bitmap == 0 ? 0 : SelectObject(dc, bitmap);
        try
        {
            if (previous == 0 || bits == 0) return false;
            const uint blackness = 0x00000042;
            if (!PatBlt(dc, 0, 0, _size.Width, _size.Height, blackness)) return false;
            GdiFlush();
            var stride = _size.Width * 4;
            var offset = Offset.Y * stride + Offset.X * 4;
            Pixels.CopyPixels(Int32Rect.Empty, bits + offset, stride * _size.Height - offset, stride);
            var blend = new BlendFunction { Alpha = (byte)Math.Round(opacity * 255), Format = 1 };
            const uint layeredAlpha = 2;
            if (!UpdateLayeredWindow(hwnd, 0, _origin, _size, dc, new PixelPoint(), 0, blend, layeredAlpha))
                return false;

            // UpdateLayeredWindow updates the HWND without the usual size
            // and move messages. Notify our own HwndSource synchronously so
            // its layout and render target agree with the native bounds.
            var position = new WindowPosition
            {
                Handle = hwnd, X = _origin.X, Y = _origin.Y, Width = _size.Width, Height = _size.Height,
                Flags = 0x0004 | 0x0010 // SWP_NOZORDER | SWP_NOACTIVATE
            };
            const uint windowPosChanged = 0x0047;
            SendMessage(hwnd, windowPosChanged, 0, ref position);
            return true;
        }
        finally
        {
            if (previous != 0) SelectObject(dc, previous);
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        internal nint Handle, After;
        internal int X, Y, Width, Height;
        internal uint Flags;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nint wParam, ref WindowPosition position);

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        internal int Size, Width, Height;
        internal ushort Planes, BitCount;
        internal int Compression, ImageSize, XResolution, YResolution, ColorsUsed, ImportantColors;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendFunction
    {
        internal byte Operation, Flags, Alpha, Format;
    }

    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(nint window, nint screen, in PixelPoint position,
        in PixelSize size, nint dc, in PixelPoint source, uint key, in BlendFunction blend, uint flags);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint source);
    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint dc, in BitmapHeader header, uint usage,
        out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")]
    private static extern bool PatBlt(nint dc, int x, int y, int width, int height, uint operation);
    [DllImport("gdi32.dll")]
    private static extern bool GdiFlush();
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);
}
