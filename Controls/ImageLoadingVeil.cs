using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Mystral.Controls;

/// <summary>
/// Reusable artwork loading veil matching Mystral's track-cover and artist-photo
/// loading style: overlays a grayscale copy of the placeholder image, a dark
/// translucent scrim (#80101418), and a centered <see cref="BusyWheelImage"/>
/// over the normal placeholder and target image, then dissolves smoothly once
/// the target image loads (or falls back cleanly to the placeholder on failure).
/// </summary>
public sealed class ImageLoadingVeil : Grid
{
    public const int FadeInMilliseconds = 140;
    public const int FadeOutMilliseconds = 340;

    private static readonly SolidColorBrush DimScrimBrush = CreateFrozenBrush(Color.FromArgb(0x80, 0x10, 0x14, 0x18));

    private readonly BusyWheelImage _spinner;
    private bool _isLoading = true;
    private int _epoch;

    public ImageLoadingVeil(ImageSource? grayscalePlaceholder, double spinnerSize = 26)
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        Opacity = 0;

        if (grayscalePlaceholder is not null)
        {
            var grayImage = new Image
            {
                Source = grayscalePlaceholder,
                Stretch = Stretch.UniformToFill,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(grayImage, BitmapScalingMode.HighQuality);
            Children.Add(grayImage);
        }

        Children.Add(new Rectangle
        {
            Fill = DimScrimBrush,
            IsHitTestVisible = false
        });

        _spinner = new BusyWheelImage
        {
            Width = spinnerSize,
            Height = spinnerSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsAnimating = true
        };
        if (LoadingVeilAssets.BusyWheelFrames.Count == 0)
        {
            _spinner.Visibility = Visibility.Collapsed;
        }

        Children.Add(_spinner);

        Loaded += (_, _) => OnVeilLoaded();
        Unloaded += (_, _) => _spinner.IsAnimating = false;
    }

    public bool IsLoading => _isLoading;

    /// <summary>
    /// Smoothly dissolves the veil away to reveal whatever lies underneath (the
    /// newly loaded image at full opacity, or the normal placeholder on failure).
    /// </summary>
    public void Reveal(bool animate = true)
    {
        if (!_isLoading && Visibility == Visibility.Collapsed)
        {
            return;
        }

        _isLoading = false;
        var epoch = ++_epoch;

        if (!animate || !IsLoaded)
        {
            CollapseImmediate();
            return;
        }

        var fade = new DoubleAnimation
        {
            To = 0,
            Duration = TimeSpan.FromMilliseconds(FadeOutMilliseconds),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        fade.Completed += (_, _) =>
        {
            if (epoch == _epoch)
            {
                CollapseImmediate();
            }
        };
        BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private void OnVeilLoaded()
    {
        if (!_isLoading)
        {
            CollapseImmediate();
            return;
        }

        BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(FadeInMilliseconds))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            },
            HandoffBehavior.SnapshotAndReplace);
    }

    private void CollapseImmediate()
    {
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        Visibility = Visibility.Collapsed;
        _spinner.IsAnimating = false;
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
