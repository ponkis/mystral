using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Mystral.Controls;

/// <summary>
/// Shared animated Windows 7 busy-wheel indicator backed by
/// <see cref="LoadingVeilAssets.BusyWheelFrames"/> so lyrics, rating, and
/// artwork surfaces reuse the same frames and 65 ms cadence without duplicating
/// bitmaps or leaking timers after unload.
/// </summary>
public sealed class BusyWheelImage : Image
{
    public const int DefaultFrameIntervalMilliseconds = 65;

    private static readonly SolidColorBrush LoadingCardBackgroundBrush = CreateFrozenBrush(Color.FromArgb(0x26, 0x00, 0x00, 0x00));
    private static readonly SolidColorBrush LoadingCardBorderBrush = CreateFrozenBrush(Color.FromArgb(0x34, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush LoadingMessageTextBrush = CreateFrozenBrush(Color.FromRgb(0xE6, 0xF3, 0xEB));
    private static readonly DropShadowEffect LoadingTextShadow = CreateFrozenShadow();

    private readonly DispatcherTimer _timer;
    private int _frameIndex;
    private bool _isAnimating = true;

    public BusyWheelImage()
    {
        Stretch = Stretch.Uniform;
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

        var frames = LoadingVeilAssets.BusyWheelFrames;
        if (frames.Count > 0)
        {
            Source = frames[0];
        }

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(DefaultFrameIntervalMilliseconds)
        };
        _timer.Tick += (_, _) => AdvanceFrame();

        Loaded += (_, _) => SyncTimerState();
        Unloaded += (_, _) => _timer.Stop();
        IsVisibleChanged += (_, _) => SyncTimerState();
    }

    public bool IsAnimating
    {
        get => _isAnimating;
        set
        {
            if (_isAnimating == value)
            {
                return;
            }

            _isAnimating = value;
            SyncTimerState();
        }
    }

    /// <summary>
    /// Creates a dark translucent glass loading banner matching the lyrics
    /// loading card (animated busy wheel + bold shadowed status message).
    /// </summary>
    public static Border CreateLoadingCard(string message, double iconSize = 28)
    {
        var grid = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            MinHeight = Math.Max(28, iconSize)
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var wheel = new BusyWheelImage
        {
            Width = iconSize,
            Height = iconSize,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (LoadingVeilAssets.BusyWheelFrames.Count == 0)
        {
            wheel.Visibility = Visibility.Collapsed;
        }

        grid.Children.Add(wheel);

        var text = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = LoadingMessageTextBrush,
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Effect = LoadingTextShadow,
            Text = message
        };
        Grid.SetColumn(text, 2);
        grid.Children.Add(text);

        return new Border
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 1, 0, 8),
            Padding = new Thickness(12, 13, 12, 13),
            CornerRadius = new CornerRadius(7),
            BorderBrush = LoadingCardBorderBrush,
            BorderThickness = new Thickness(1),
            Background = LoadingCardBackgroundBrush,
            Child = grid
        };
    }

    private void SyncTimerState()
    {
        var frames = LoadingVeilAssets.BusyWheelFrames;
        var shouldRun = _isAnimating && IsLoaded && IsVisible && frames.Count > 1;
        if (shouldRun)
        {
            if (Source is null && frames.Count > 0)
            {
                Source = frames[_frameIndex % frames.Count];
            }

            if (!_timer.IsEnabled)
            {
                _timer.Start();
            }
        }
        else
        {
            _timer.Stop();
        }
    }

    private void AdvanceFrame()
    {
        var frames = LoadingVeilAssets.BusyWheelFrames;
        if (frames.Count <= 1 || !IsLoaded || !IsVisible || !_isAnimating)
        {
            _timer.Stop();
            return;
        }

        _frameIndex = (_frameIndex + 1) % frames.Count;
        Source = frames[_frameIndex];
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static DropShadowEffect CreateFrozenShadow()
    {
        var effect = new DropShadowEffect
        {
            BlurRadius = 2,
            ShadowDepth = 1,
            Opacity = 0.45,
            Color = Colors.Black
        };
        effect.Freeze();
        return effect;
    }
}
