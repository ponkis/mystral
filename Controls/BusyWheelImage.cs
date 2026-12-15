using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Mystral.Controls;

/// <summary>
/// Shared animated Windows 7 busy-wheel indicator backed by
/// <see cref="LoadingVeilAssets.BusyWheelFrames"/>. All visible animating
/// instances on a dispatcher share a single 65 ms clock so loading cards,
/// album tiles, and avatar veils spin in lockstep with zero timer leaks.
/// </summary>
public sealed class BusyWheelImage : Image
{
    public const int DefaultFrameIntervalMilliseconds = 65;

    private static readonly SolidColorBrush LoadingCardBackgroundBrush = CreateFrozenBrush(Color.FromArgb(0x26, 0x00, 0x00, 0x00));
    private static readonly SolidColorBrush LoadingCardBorderBrush = CreateFrozenBrush(Color.FromArgb(0x34, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush LoadingMessageTextBrush = CreateFrozenBrush(Color.FromRgb(0xE6, 0xF3, 0xEB));
    private static readonly DropShadowEffect LoadingTextShadow = CreateFrozenShadow();
    private static readonly ConditionalWeakTable<Dispatcher, SharedWheelClock> ClocksByDispatcher = new();

    private bool _isAnimating = true;
    private bool _isRegistered;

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

        Loaded += (_, _) => SyncClockRegistration();
        Unloaded += (_, _) => UnregisterFromClock();
        IsVisibleChanged += (_, _) => SyncClockRegistration();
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
            SyncClockRegistration();
        }
    }

    internal static int ActiveWheelCountFor(Dispatcher dispatcher) =>
        ClocksByDispatcher.TryGetValue(dispatcher, out var clock) ? clock.ActiveCount : 0;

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

    private void SyncClockRegistration()
    {
        var frames = LoadingVeilAssets.BusyWheelFrames;
        var shouldRun = _isAnimating && IsLoaded && IsVisible && frames.Count > 1;
        if (shouldRun)
        {
            if (!_isRegistered)
            {
                _isRegistered = true;
                GetClock().Register(this);
            }
        }
        else
        {
            UnregisterFromClock();
        }
    }

    private void UnregisterFromClock()
    {
        if (!_isRegistered)
        {
            return;
        }

        _isRegistered = false;
        if (ClocksByDispatcher.TryGetValue(Dispatcher, out var clock))
        {
            clock.Unregister(this);
        }
    }

    private SharedWheelClock GetClock() =>
        ClocksByDispatcher.GetValue(Dispatcher, static dispatcher => new SharedWheelClock(dispatcher));

    private void ApplyFrame(ImageSource frame)
    {
        Source = frame;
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

    private sealed class SharedWheelClock
    {
        private readonly DispatcherTimer _timer;
        private readonly HashSet<BusyWheelImage> _active = [];
        private int _frameIndex;

        public SharedWheelClock(Dispatcher dispatcher)
        {
            _timer = new DispatcherTimer(
                TimeSpan.FromMilliseconds(DefaultFrameIntervalMilliseconds),
                DispatcherPriority.Normal,
                (_, _) => Advance(),
                dispatcher);
            _timer.Stop();
        }

        public int ActiveCount => _active.Count;

        public void Register(BusyWheelImage wheel)
        {
            var frames = LoadingVeilAssets.BusyWheelFrames;
            if (frames.Count > 0)
            {
                wheel.ApplyFrame(frames[_frameIndex % frames.Count]);
            }

            _active.Add(wheel);
            if (frames.Count > 1 && !_timer.IsEnabled)
            {
                _timer.Start();
            }
        }

        public void Unregister(BusyWheelImage wheel)
        {
            _active.Remove(wheel);
            if (_active.Count == 0 && _timer.IsEnabled)
            {
                _timer.Stop();
            }
        }

        private void Advance()
        {
            var frames = LoadingVeilAssets.BusyWheelFrames;
            if (frames.Count <= 1 || _active.Count == 0)
            {
                _timer.Stop();
                return;
            }

            _frameIndex = (_frameIndex + 1) % frames.Count;
            var frame = frames[_frameIndex];
            List<BusyWheelImage>? stale = null;
            foreach (var wheel in _active)
            {
                if (!wheel.IsLoaded || !wheel.IsVisible || !wheel.IsAnimating)
                {
                    stale ??= [];
                    stale.Add(wheel);
                    continue;
                }

                wheel.ApplyFrame(frame);
            }

            if (stale is not null)
            {
                foreach (var wheel in stale)
                {
                    wheel._isRegistered = false;
                    _active.Remove(wheel);
                }

                if (_active.Count == 0)
                {
                    _timer.Stop();
                }
            }
        }
    }
}
