using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

/// <summary>
/// Shared base window for Mystral's independent Aero glass tool windows
/// (such as the CD burn editor and artist photo preview). Encapsulates
/// unowned taskbar/topmost defaults, open/hide/show/close scale-and-fade
/// animations, glass transparency settings sync and live preview, smooth
/// tint transitions, safe title-bar dragging, and rounded-surface clipping.
/// </summary>
public abstract class GlassToolWindow : Window
{
    private enum PresentationVisibilityState
    {
        Visible,
        Hiding,
        Hidden,
        Showing
    }

    protected static readonly Color DefaultGlassTint = Color.FromRgb(74, 82, 88);

    private const double HiddenScale = 0.96;
    private const double CloseScale = 0.94;
    private static readonly TimeSpan OpenAnimationDuration = TimeSpan.FromMilliseconds(190);
    private static readonly TimeSpan CloseAnimationDuration = TimeSpan.FromMilliseconds(155);
    private static readonly TimeSpan TintAnimationDuration = TimeSpan.FromMilliseconds(460);

    private FrameworkElement? _presentationSurface;
    private ScaleTransform? _presentationScale;
    private bool _subscribedSettingsChanged;
    private bool _hasPlayedInitialOpenAnimation;
    private bool _isCloseRequestPending;
    private bool _isCloseAnimationRunning;
    private bool _isCloseCommitted;
    private bool _isClosed;
    private int _visibilityGeneration;
    private PresentationVisibilityState _visibilityState = PresentationVisibilityState.Visible;
    private int? _glassTransparencyPreview;

    protected GlassToolWindow(AppSettingsService settingsService)
    {
        SettingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));

        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = true;
        Topmost = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        Loaded += GlassToolWindow_Loaded;
    }

    protected AppSettingsService SettingsService { get; }

    internal bool IsClosed => _isClosed;

    internal bool IsClosingOrClosed => _isClosed || _isCloseCommitted || _isCloseAnimationRunning;

    protected int EffectiveGlassTransparency => AppearanceSettings.NormalizeGlassTransparency(
        _glassTransparencyPreview ?? SettingsService.Settings.Appearance.GlassTransparency);

    protected void InitializeGlassPresentation(FrameworkElement surface, ScaleTransform scale)
    {
        _presentationSurface = surface ?? throw new ArgumentNullException(nameof(surface));
        _presentationScale = scale ?? throw new ArgumentNullException(nameof(scale));
        StopPresentationAnimations(0, HiddenScale, HiddenScale);

        if (!_subscribedSettingsChanged)
        {
            SettingsService.SettingsChanged += SettingsService_SettingsChanged;
            _subscribedSettingsChanged = true;
        }
    }

    internal void PreviewGlassTransparency(int? transparency)
    {
        if (_isClosed)
        {
            return;
        }

        _glassTransparencyPreview = transparency is { } value
            ? AppearanceSettings.NormalizeGlassTransparency(value)
            : null;
        OnGlassAppearanceChanged(immediate: true);
    }

    internal void BringToFront()
    {
        if (IsClosingOrClosed)
        {
            return;
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        if (!IsVisible)
        {
            Show();
        }

        Activate();
    }

    internal void PrepareForCloseRequest()
    {
        if (IsClosingOrClosed)
        {
            return;
        }

        _visibilityGeneration++;
        _visibilityState = PresentationVisibilityState.Visible;
        StopPresentationAnimations(1, 1, 1);
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        if (!IsVisible)
        {
            Show();
        }

        Activate();
    }

    internal void CloseImmediately()
    {
        if (_isClosed)
        {
            return;
        }

        _isCloseCommitted = true;
        Close();
    }

    protected abstract void OnGlassAppearanceChanged(bool immediate);

    protected virtual Task OnGlassWindowLoadedAsync() => Task.CompletedTask;

    protected virtual Task<bool> ConfirmCloseAsync() => Task.FromResult(true);

    protected virtual void OnGlassWindowClosed()
    {
    }

    protected void PlayAnimatedHide()
    {
        if (IsClosingOrClosed
            || _isCloseRequestPending
            || _visibilityState is PresentationVisibilityState.Hidden or PresentationVisibilityState.Hiding)
        {
            return;
        }

        if (!IsVisible || _presentationSurface is null || _presentationScale is null)
        {
            _visibilityState = PresentationVisibilityState.Hidden;
            return;
        }

        var fromOpacity = _presentationSurface.Opacity;
        var fromScaleX = _presentationScale.ScaleX;
        var fromScaleY = _presentationScale.ScaleY;
        StopPresentationAnimations(fromOpacity, fromScaleX, fromScaleY);

        var generation = ++_visibilityGeneration;
        _visibilityState = PresentationVisibilityState.Hiding;
        var easing = new CubicEase { EasingMode = EasingMode.EaseIn };
        _presentationScale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(fromScaleX, CloseScale, CloseAnimationDuration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);
        _presentationScale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(fromScaleY, CloseScale, CloseAnimationDuration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);

        var fade = new DoubleAnimation(fromOpacity, 0, CloseAnimationDuration) { EasingFunction = easing };
        fade.Completed += (_, _) =>
        {
            if (generation != _visibilityGeneration
                || _visibilityState != PresentationVisibilityState.Hiding
                || _isClosed
                || _isCloseAnimationRunning)
            {
                return;
            }

            Hide();
            StopPresentationAnimations(0, HiddenScale, HiddenScale);
            _visibilityState = PresentationVisibilityState.Hidden;
        };
        _presentationSurface.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    protected void PlayAnimatedShow()
    {
        if (IsClosingOrClosed)
        {
            return;
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        if (_visibilityState == PresentationVisibilityState.Visible && IsVisible)
        {
            Activate();
            return;
        }

        if (_presentationSurface is null || _presentationScale is null)
        {
            if (!IsVisible)
            {
                Show();
            }

            Activate();
            return;
        }

        var wasVisible = IsVisible;
        var fromOpacity = wasVisible ? _presentationSurface.Opacity : 0;
        var fromScaleX = wasVisible ? _presentationScale.ScaleX : HiddenScale;
        var fromScaleY = wasVisible ? _presentationScale.ScaleY : HiddenScale;
        var generation = ++_visibilityGeneration;
        _visibilityState = PresentationVisibilityState.Showing;
        StopPresentationAnimations(fromOpacity, fromScaleX, fromScaleY);
        if (!wasVisible)
        {
            Show();
        }

        void BeginAnimation()
        {
            if (generation != _visibilityGeneration
                || _visibilityState != PresentationVisibilityState.Showing
                || _isClosed
                || _isCloseAnimationRunning)
            {
                return;
            }

            StartShowAnimation(generation, fromOpacity, fromScaleX, fromScaleY);
        }

        if (wasVisible)
        {
            BeginAnimation();
        }
        else
        {
            Dispatcher.BeginInvoke(BeginAnimation, DispatcherPriority.Loaded);
        }

        Activate();
    }

    protected void AnimateColor(GradientStop stop, Color color, bool immediate = false)
    {
        if (immediate || !IsLoaded)
        {
            stop.BeginAnimation(GradientStop.ColorProperty, null);
            stop.Color = color;
            return;
        }

        stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation
        {
            To = color,
            Duration = TintAnimationDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        }, HandoffBehavior.SnapshotAndReplace);
    }

    protected void AnimateBrushColor(Brush brush, Color color, bool immediate = false)
    {
        if (brush is not SolidColorBrush solidBrush || solidBrush.IsFrozen)
        {
            return;
        }

        if (immediate || !IsLoaded)
        {
            solidBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            solidBrush.Color = color;
            return;
        }

        solidBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation
        {
            To = color,
            Duration = TintAnimationDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        }, HandoffBehavior.SnapshotAndReplace);
    }

    protected void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
        }
    }

    protected void RoundedSurface_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyRoundedClip(sender, e, 9);
    }

    protected static void ApplyRoundedClip(object sender, SizeChangedEventArgs e, double radius)
    {
        if (sender is not FrameworkElement element || e.NewSize.Width <= 0 || e.NewSize.Height <= 0)
        {
            return;
        }

        var geometry = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), radius, radius);
        geometry.Freeze();
        element.Clip = geometry;
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (_isCloseCommitted)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        if (_isCloseRequestPending || _isCloseAnimationRunning)
        {
            return;
        }

        _visibilityGeneration++;
        _visibilityState = PresentationVisibilityState.Visible;
        StopPresentationAnimations(1, 1, 1);

        _isCloseRequestPending = true;
        try
        {
            if (!await ConfirmCloseAsync())
            {
                return;
            }

            PlayCloseAnimation();
        }
        finally
        {
            _isCloseRequestPending = false;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _isClosed = true;
        Loaded -= GlassToolWindow_Loaded;
        if (_subscribedSettingsChanged)
        {
            SettingsService.SettingsChanged -= SettingsService_SettingsChanged;
            _subscribedSettingsChanged = false;
        }

        _visibilityGeneration++;
        _visibilityState = PresentationVisibilityState.Hidden;
        OnGlassWindowClosed();
        base.OnClosed(e);
    }

    private void SettingsService_SettingsChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => SettingsService_SettingsChanged(sender, e));
            return;
        }

        if (_isClosed)
        {
            return;
        }

        OnGlassAppearanceChanged(immediate: false);
    }

    private async void GlassToolWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_hasPlayedInitialOpenAnimation)
        {
            _hasPlayedInitialOpenAnimation = true;
            PlayOpenAnimation();
        }

        await OnGlassWindowLoadedAsync();
    }

    private void PlayOpenAnimation()
    {
        if (IsClosingOrClosed || _presentationSurface is null || _presentationScale is null)
        {
            return;
        }

        var generation = ++_visibilityGeneration;
        _visibilityState = PresentationVisibilityState.Showing;
        StopPresentationAnimations(0, HiddenScale, HiddenScale);
        StartShowAnimation(generation, 0, HiddenScale, HiddenScale);
    }

    private void StartShowAnimation(
        int generation,
        double fromOpacity,
        double fromScaleX,
        double fromScaleY)
    {
        if (_presentationSurface is null || _presentationScale is null)
        {
            return;
        }

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        _presentationScale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(fromScaleX, 1, OpenAnimationDuration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);
        _presentationScale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(fromScaleY, 1, OpenAnimationDuration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);

        var fade = new DoubleAnimation(fromOpacity, 1, OpenAnimationDuration) { EasingFunction = easing };
        fade.Completed += (_, _) =>
        {
            if (generation != _visibilityGeneration
                || _visibilityState != PresentationVisibilityState.Showing
                || _isClosed
                || _isCloseAnimationRunning)
            {
                return;
            }

            StopPresentationAnimations(1, 1, 1);
            _visibilityState = PresentationVisibilityState.Visible;
        };
        _presentationSurface.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private void StopPresentationAnimations(double opacity, double scaleX, double scaleY)
    {
        if (_presentationSurface is not null)
        {
            _presentationSurface.BeginAnimation(OpacityProperty, null);
            _presentationSurface.Opacity = opacity;
        }

        if (_presentationScale is not null)
        {
            _presentationScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _presentationScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _presentationScale.ScaleX = scaleX;
            _presentationScale.ScaleY = scaleY;
        }
    }

    private void PlayCloseAnimation()
    {
        if (_isCloseAnimationRunning || _isClosed)
        {
            return;
        }

        _visibilityGeneration++;
        _visibilityState = PresentationVisibilityState.Hiding;
        _isCloseAnimationRunning = true;

        if (_presentationSurface is null || _presentationScale is null)
        {
            _isCloseCommitted = true;
            Close();
            return;
        }

        var easing = new CubicEase { EasingMode = EasingMode.EaseIn };
        _presentationScale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(CloseScale, CloseAnimationDuration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);
        _presentationScale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(CloseScale, CloseAnimationDuration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);

        var fade = new DoubleAnimation(0, CloseAnimationDuration) { EasingFunction = easing };
        fade.Completed += (_, _) =>
        {
            if (_isClosed)
            {
                return;
            }

            _isCloseCommitted = true;
            Close();
        };
        _presentationSurface.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }
}
