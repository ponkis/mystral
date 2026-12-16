using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Mystral.Models;

namespace Mystral.Controls;

/// <summary>
/// Reusable artwork loading veil matching Mystral's track-cover and artist-photo
/// loading style: overlays a grayscale copy of the placeholder image, a dark
/// translucent scrim (#80101418), and a centered <see cref="BusyWheelImage"/>
/// over the normal placeholder and target image, then dissolves smoothly once
/// the target image loads (or swaps in a warning/error icon briefly before
/// falling back to the placeholder on timeout/failure).
/// </summary>
public sealed class ImageLoadingVeil : Grid
{
    public const int FadeInMilliseconds = 140;
    public const int FadeOutMilliseconds = 340;
    public const int FailureHoldMilliseconds = 1350;

    private static readonly SolidColorBrush DimScrimBrush = CreateFrozenBrush(Color.FromArgb(0x80, 0x10, 0x14, 0x18));

    private readonly BusyWheelImage _spinner;
    private readonly Image _statusIcon;
    private DispatcherTimer? _failureHoldTimer;
    private bool _isLoading = true;
    private bool _pendingFailureHold;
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

        _statusIcon = new Image
        {
            Width = 16,
            Height = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Stretch = Stretch.None,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(_statusIcon, BitmapScalingMode.NearestNeighbor);
        Children.Add(_statusIcon);

        Loaded += (_, _) => OnVeilLoaded();
        Unloaded += (_, _) => OnVeilUnloaded();
    }

    public bool IsLoading => _isLoading;

    public LoadingStatusIcon DisplayedFailureIcon { get; private set; } = LoadingStatusIcon.None;

    /// <summary>
    /// Smoothly dissolves the veil away to reveal whatever lies underneath (the
    /// newly loaded image at full opacity, or the normal placeholder on failure).
    /// </summary>
    public void Reveal(bool animate = true)
    {
        StopFailureHoldTimer();
        _pendingFailureHold = false;
        DisplayedFailureIcon = LoadingStatusIcon.None;
        _statusIcon.Visibility = Visibility.Collapsed;
        _statusIcon.Source = null;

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

        FadeOutAndCollapse(epoch);
    }

    /// <summary>
    /// Replaces the spinning buffer wheel with a warning or error icon for
    /// <see cref="FailureHoldMilliseconds"/> before smoothly dissolving to the
    /// placeholder underneath.
    /// </summary>
    public void RevealWithFailure(LoadingStatusIcon failureIcon, bool animate = true)
    {
        if (failureIcon == LoadingStatusIcon.None)
        {
            Reveal(animate);
            return;
        }

        var iconSource = LoadingVeilAssets.GetStatusIcon(failureIcon);
        if (iconSource is null)
        {
            Reveal(animate);
            return;
        }

        StopFailureHoldTimer();
        _isLoading = false;
        DisplayedFailureIcon = failureIcon;
        _spinner.IsAnimating = false;
        _spinner.Visibility = Visibility.Collapsed;
        _statusIcon.Source = iconSource;
        _statusIcon.Visibility = Visibility.Visible;

        if (!animate)
        {
            _pendingFailureHold = false;
            CollapseImmediate();
            return;
        }

        var epoch = ++_epoch;
        if (!IsLoaded)
        {
            _pendingFailureHold = true;
            return;
        }

        _pendingFailureHold = false;
        Visibility = Visibility.Visible;
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        StartFailureHoldTimer(epoch);
    }

    private void OnVeilLoaded()
    {
        if (_pendingFailureHold && DisplayedFailureIcon != LoadingStatusIcon.None)
        {
            _pendingFailureHold = false;
            var epoch = ++_epoch;
            Visibility = Visibility.Visible;
            BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(FadeInMilliseconds))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                },
                HandoffBehavior.SnapshotAndReplace);
            StartFailureHoldTimer(epoch);
            return;
        }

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

    private void OnVeilUnloaded()
    {
        StopFailureHoldTimer();
        _spinner.IsAnimating = false;
    }

    private void StartFailureHoldTimer(int epoch)
    {
        StopFailureHoldTimer();
        _failureHoldTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(FailureHoldMilliseconds)
        };
        _failureHoldTimer.Tick += (_, _) =>
        {
            StopFailureHoldTimer();
            if (epoch == _epoch)
            {
                FadeOutAndCollapse(epoch);
            }
        };
        _failureHoldTimer.Start();
    }

    private void StopFailureHoldTimer()
    {
        if (_failureHoldTimer is not null)
        {
            _failureHoldTimer.Stop();
            _failureHoldTimer = null;
        }
    }

    private void FadeOutAndCollapse(int epoch)
    {
        if (!IsLoaded)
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

    private void CollapseImmediate()
    {
        StopFailureHoldTimer();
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
