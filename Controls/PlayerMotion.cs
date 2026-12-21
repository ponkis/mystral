using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Mystral.Controls;

// Each moving element owns its render transform and has a top-left origin.
// Measure the rendered bounds (including an unfinished move) before reflow.
internal static class PlayerMotion
{
    internal static Rect Bounds(FrameworkElement element, Visual host) =>
        element.TransformToVisual(host).TransformBounds(new Rect(element.RenderSize));

    // Place the whole compact surface by aligning its thumbnail with the
    // traveling cover, even when the Information sheet has a layout scale.
    internal static MatrixTransform AlignFrame(Rect thumbnail, Rect cover)
    {
        var x = cover.Width / thumbnail.Width;
        var y = cover.Height / thumbnail.Height;
        return new MatrixTransform(x, 0, 0, y, cover.X - thumbnail.X * x, cover.Y - thumbnail.Y * y);
    }

    // The player root normally stretches to the window. A native resize can
    // present its own frames before the next mode has even been arranged.
    internal static void HoldLayout(FrameworkElement surface, TranslateTransform offset, Action resize)
    {
        var size = surface.RenderSize;
        var transform = surface.RenderTransform;
        surface.Width = size.Width;
        surface.Height = size.Height;
        surface.HorizontalAlignment = HorizontalAlignment.Left;
        surface.VerticalAlignment = VerticalAlignment.Top;
        // Keep the translated artwork out of the layout clip when shrinking.
        surface.Margin = new Thickness(0, 0, -size.Width, -size.Height);
        surface.RenderTransform = offset;
        try
        {
            resize();
        }
        finally
        {
            surface.RenderTransform = transform;
            surface.ClearValue(FrameworkElement.MarginProperty);
            surface.ClearValue(FrameworkElement.WidthProperty);
            surface.ClearValue(FrameworkElement.HeightProperty);
            surface.ClearValue(FrameworkElement.HorizontalAlignmentProperty);
            surface.ClearValue(FrameworkElement.VerticalAlignmentProperty);
        }
    }

    internal static DoubleAnimation Tween(double from, double to, int milliseconds, int delay = 0) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            BeginTime = TimeSpan.FromMilliseconds(delay),
            AccelerationRatio = 0.26,
            DecelerationRatio = 0.68
        };

    private static readonly DependencyProperty FadeTokenProperty =
        DependencyProperty.RegisterAttached("FadeToken", typeof(object), typeof(PlayerMotion));

    internal static void Fade(UIElement element, double opacity, int milliseconds,
        int delay = 0, double? from = null, Action? completed = null)
    {
        // Removing a WPF clock does not retract a queued Completed event.
        // A late fade-out must never clear the replacement fade-in.
        var token = new object();
        element.SetValue(FadeTokenProperty, token);
        var start = from ?? element.Opacity;
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = start;
        var fade = Tween(start, opacity, milliseconds, delay);
        fade.Completed += (_, _) =>
        {
            if (!ReferenceEquals(element.GetValue(FadeTokenProperty), token)) return;
            element.ClearValue(FadeTokenProperty);
            element.Opacity = opacity;
            element.BeginAnimation(UIElement.OpacityProperty, null);
            completed?.Invoke();
        };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    internal static void Move(FrameworkElement element, Visual host, int milliseconds,
        Rect? from = null, Rect? to = null, Action? completed = null)
    {
        var start = from ?? Bounds(element, host);
        // WPF installs a replaced RenderTransform during Arrange. Read the
        // layout offset from the parent so a reversal needs no extra layout pass.
        var parent = (Visual)VisualTreeHelper.GetParent(element);
        var slot = new Rect((Point)VisualTreeHelper.GetOffset(element), element.RenderSize);
        var layout = ReferenceEquals(parent, host) ? slot : parent.TransformToVisual(host).TransformBounds(slot);
        var end = to ?? layout;
        if (layout.Width <= 0 || layout.Height <= 0 || start.IsEmpty || end.IsEmpty)
        {
            element.RenderTransform = Transform.Identity;
            completed?.Invoke();
            return;
        }

        var scale = new ScaleTransform(start.Width / layout.Width, start.Height / layout.Height);
        var offset = new TranslateTransform(start.X - layout.X, start.Y - layout.Y);
        var motion = new TransformGroup { Children = { scale, offset } };
        element.RenderTransform = motion;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Tween(scale.ScaleX, end.Width / layout.Width, milliseconds));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Tween(scale.ScaleY, end.Height / layout.Height, milliseconds));
        offset.BeginAnimation(TranslateTransform.XProperty, Tween(offset.X, end.X - layout.X, milliseconds));
        var vertical = Tween(offset.Y, end.Y - layout.Y, milliseconds);
        vertical.Completed += (_, _) =>
        {
            if (!ReferenceEquals(element.RenderTransform, motion)) return;
            if (to is null) element.RenderTransform = Transform.Identity;
            completed?.Invoke();
        };
        offset.BeginAnimation(TranslateTransform.YProperty, vertical);
    }
}
