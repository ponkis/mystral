using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Mystral.Controls;

public sealed class MarqueeText : FrameworkElement
{
    private const double GeometryChangeTolerance = 0.5;
    private const double MaxFrameDeltaSeconds = 0.1;

    private enum MarqueeState
    {
        Idle,
        WaitingToScroll,
        Scrolling,
        LoopPause,
        Returning
    }

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(MarqueeText),
        new FrameworkPropertyMetadata(
            string.Empty,
            FrameworkPropertyMetadataOptions.AffectsMeasure
            | FrameworkPropertyMetadataOptions.AffectsArrange
            | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextChanged,
            CoerceTextValue));

    public static readonly DependencyProperty TextAlignmentProperty = DependencyProperty.Register(
        nameof(TextAlignment),
        typeof(TextAlignment),
        typeof(MarqueeText),
        new FrameworkPropertyMetadata(
            TextAlignment.Left,
            FrameworkPropertyMetadataOptions.AffectsArrange
            | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextAlignmentChanged));

    public static readonly DependencyProperty HoverDelayProperty = DependencyProperty.Register(
        nameof(HoverDelay),
        typeof(TimeSpan),
        typeof(MarqueeText),
        new FrameworkPropertyMetadata(MarqueeScrollPolicy.DefaultHoverDelay));

    public static readonly DependencyProperty LoopPauseProperty = DependencyProperty.Register(
        nameof(LoopPause),
        typeof(TimeSpan),
        typeof(MarqueeText),
        new FrameworkPropertyMetadata(MarqueeScrollPolicy.DefaultLoopPause));

    public static readonly DependencyProperty ScrollSpeedProperty = DependencyProperty.Register(
        nameof(ScrollSpeed),
        typeof(double),
        typeof(MarqueeText),
        new FrameworkPropertyMetadata(0.0));

    private static readonly DependencyPropertyKey IsTruncatedPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsTruncated),
        typeof(bool),
        typeof(MarqueeText),
        new FrameworkPropertyMetadata(false));

    public static readonly DependencyProperty IsTruncatedProperty = IsTruncatedPropertyKey.DependencyProperty;

    public static readonly DependencyProperty ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner(typeof(MarqueeText));

    public static readonly DependencyProperty FontFamilyProperty =
        TextElement.FontFamilyProperty.AddOwner(typeof(MarqueeText));

    public static readonly DependencyProperty FontSizeProperty =
        TextElement.FontSizeProperty.AddOwner(typeof(MarqueeText));

    public static readonly DependencyProperty FontWeightProperty =
        TextElement.FontWeightProperty.AddOwner(typeof(MarqueeText));

    public static readonly DependencyProperty FontStyleProperty =
        TextElement.FontStyleProperty.AddOwner(typeof(MarqueeText));

    public static readonly DependencyProperty FontStretchProperty =
        TextElement.FontStretchProperty.AddOwner(typeof(MarqueeText));

    private readonly TextBlock _restingTextBlock;
    private readonly TextBlock _primaryScrollText;
    private readonly TextBlock _secondaryScrollText;
    private readonly Canvas _scrollTrack;
    private readonly Canvas _scrollViewport;
    private readonly TranslateTransform _scrollTransform = new();
    private readonly LinearGradientBrush _edgeFadeBrush;
    private readonly GradientStop _leftOuterStop;
    private readonly GradientStop _leftInnerStop;
    private readonly GradientStop _rightInnerStop;
    private readonly GradientStop _rightOuterStop;
    private readonly DispatcherTimer _phaseTimer;

    private MarqueeState _state = MarqueeState.Idle;
    private MarqueeScrollPlan _plan = MarqueeScrollPlan.Empty;
    private MarqueeReturnPlan _returnPlan;
    private double _fullTextWidth;
    private double _viewportWidth;
    private double _viewportHeight;
    private double _clipWidth = -1;
    private double _clipHeight = -1;
    private double _currentOffset;
    private double _phaseElapsedSeconds;
    private TimeSpan _lastRenderingTime = TimeSpan.MinValue;
    private bool _isRenderingAttached;

    // Keep the existing hyperlink's focus, click and hover behavior. An inline
    // measures its child unconstrained, so limit it to the single-line host.
    internal static void SetInline(TextBlock host, string text, Hyperlink? link)
    {
        var label = new MarqueeText { Text = text };
        label.SetBinding(MaxWidthProperty, new Binding(nameof(ActualWidth)) { Source = host });
        var inline = new InlineUIContainer(label);
        host.Inlines.Clear();
        if (link == null) host.Inlines.Add(inline);
        else
        {
            link.Inlines.Clear();
            link.Inlines.Add(inline);
            host.Inlines.Add(link);
        }
    }

    public MarqueeText()
    {
        _restingTextBlock = new TextBlock
        {
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false
        };

        _primaryScrollText = new TextBlock
        {
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.None,
            IsHitTestVisible = false
        };

        _secondaryScrollText = new TextBlock
        {
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.None,
            IsHitTestVisible = false
        };

        _scrollTrack = new Canvas
        {
            IsHitTestVisible = false,
            RenderTransform = _scrollTransform
        };
        _scrollTrack.Children.Add(_primaryScrollText);
        _scrollTrack.Children.Add(_secondaryScrollText);

        _leftOuterStop = new GradientStop(Colors.Black, 0.0);
        _leftInnerStop = new GradientStop(Colors.Black, 0.0);
        _rightInnerStop = new GradientStop(Colors.Black, 1.0);
        _rightOuterStop = new GradientStop(Colors.Transparent, 1.0);
        _edgeFadeBrush = new LinearGradientBrush(
            new GradientStopCollection
            {
                _leftOuterStop,
                _leftInnerStop,
                _rightInnerStop,
                _rightOuterStop
            },
            new Point(0, 0),
            new Point(1, 0))
        {
            MappingMode = BrushMappingMode.Absolute
        };

        _scrollViewport = new Canvas
        {
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            OpacityMask = _edgeFadeBrush
        };
        _scrollViewport.Children.Add(_scrollTrack);

        AddVisualChild(_restingTextBlock);
        AddVisualChild(_scrollViewport);

        _phaseTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
        _phaseTimer.Tick += PhaseTimer_Tick;

        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                ResetToIdle();
            }
        };

        IsHitTestVisibleChanged += (_, _) =>
        {
            if (!IsHitTestVisible)
            {
                ResetToIdle();
            }
        };

        Unloaded += (_, _) => ResetToIdle();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value ?? string.Empty);
    }

    public TextAlignment TextAlignment
    {
        get => (TextAlignment)GetValue(TextAlignmentProperty);
        set => SetValue(TextAlignmentProperty, value);
    }

    public TimeSpan HoverDelay
    {
        get => (TimeSpan)GetValue(HoverDelayProperty);
        set => SetValue(HoverDelayProperty, value);
    }

    public TimeSpan LoopPause
    {
        get => (TimeSpan)GetValue(LoopPauseProperty);
        set => SetValue(LoopPauseProperty, value);
    }

    public double ScrollSpeed
    {
        get => (double)GetValue(ScrollSpeedProperty);
        set => SetValue(ScrollSpeedProperty, value);
    }

    public bool IsTruncated
    {
        get => (bool)GetValue(IsTruncatedProperty);
        private set => SetValue(IsTruncatedPropertyKey, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public FontFamily FontFamily
    {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public FontWeight FontWeight
    {
        get => (FontWeight)GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    public FontStyle FontStyle
    {
        get => (FontStyle)GetValue(FontStyleProperty);
        set => SetValue(FontStyleProperty, value);
    }

    public FontStretch FontStretch
    {
        get => (FontStretch)GetValue(FontStretchProperty);
        set => SetValue(FontStretchProperty, value);
    }

    protected override int VisualChildrenCount => 2;

    internal bool IsScrollingActive => _state is MarqueeState.Scrolling or MarqueeState.LoopPause or MarqueeState.Returning;

    internal bool IsInLoopPause => _state == MarqueeState.LoopPause;

    internal double CurrentScrollOffset => _currentOffset;

    internal TextBlock RestingTextBlockForTest => _restingTextBlock;

    internal TextBlock PrimaryScrollTextBlockForTest => _primaryScrollText;

    protected override Visual GetVisualChild(int index)
    {
        return index switch
        {
            0 => _restingTextBlock,
            1 => _scrollViewport,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _restingTextBlock.Measure(availableSize);
        _primaryScrollText.Measure(new Size(double.PositiveInfinity, availableSize.Height));

        if (_scrollViewport.Visibility == Visibility.Visible)
        {
            _scrollViewport.Measure(availableSize);
        }

        var desiredWidth = double.IsFinite(availableSize.Width)
            ? Math.Min(availableSize.Width, Math.Max(_restingTextBlock.DesiredSize.Width, _primaryScrollText.DesiredSize.Width))
            : _restingTextBlock.DesiredSize.Width;

        return new Size(desiredWidth, _restingTextBlock.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var previousViewportWidth = _viewportWidth;
        var previousFullTextWidth = _fullTextWidth;

        _restingTextBlock.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));

        _viewportWidth = finalSize.Width;
        _viewportHeight = finalSize.Height;
        _fullTextWidth = _primaryScrollText.DesiredSize.Width;

        var isTruncated = MarqueeScrollPolicy.IsTruncated(_fullTextWidth, _viewportWidth);
        if (IsTruncated != isTruncated)
        {
            IsTruncated = isTruncated;
        }

        var geometryChanged =
            Math.Abs(previousViewportWidth - _viewportWidth) > GeometryChangeTolerance
            || Math.Abs(previousFullTextWidth - _fullTextWidth) > GeometryChangeTolerance;

        if (!isTruncated)
        {
            if (_state != MarqueeState.Idle)
            {
                ResetToIdle();
            }
        }
        else if (geometryChanged && _state is MarqueeState.Scrolling or MarqueeState.LoopPause or MarqueeState.Returning)
        {
            ResetToIdle();
            if (CanHoverStart())
            {
                StartHoverWait();
            }
        }
        else if (_state == MarqueeState.Idle && CanHoverStart())
        {
            StartHoverWait();
        }

        if (_scrollViewport.Visibility == Visibility.Visible)
        {
            ApplyViewportGeometry(finalSize);
            _scrollViewport.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
        }

        return finalSize;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (RenderSize.Width > 0 && RenderSize.Height > 0)
        {
            drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        }
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (_state == MarqueeState.Idle && CanHoverStart())
        {
            StartHoverWait();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        HandlePointerExit();
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        HandlePointerExit();
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (_state == MarqueeState.Idle && CanHoverStart())
        {
            StartHoverWait();
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new MarqueeTextAutomationPeer(this);
    }

    internal bool StartScrollForTest()
    {
        return TryEnterScrollingState();
    }

    internal void BeginReturnForTest()
    {
        StartReturning();
    }

    internal void AdvanceFrameForTest(double deltaSeconds, bool simulateHovered = true)
    {
        StepAnimation(deltaSeconds, simulateHovered);
    }

    private static object CoerceTextValue(DependencyObject d, object? baseValue)
    {
        return baseValue as string ?? string.Empty;
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not MarqueeText control)
        {
            return;
        }

        var oldText = e.OldValue as string ?? string.Empty;
        var newText = e.NewValue as string ?? string.Empty;
        if (string.Equals(oldText, newText, StringComparison.Ordinal))
        {
            return;
        }

        control._restingTextBlock.Text = newText;
        control._primaryScrollText.Text = newText;
        control._secondaryScrollText.Text = newText;
        control.ResetToIdle();
    }

    private static void OnTextAlignmentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MarqueeText control && e.NewValue is TextAlignment alignment)
        {
            control._restingTextBlock.TextAlignment = alignment;
        }
    }

    private bool CanHoverStart()
    {
        return IsLoaded
               && IsVisible
               && IsHitTestVisible
               && IsMouseOver
               && IsTruncated
               && Mouse.LeftButton != MouseButtonState.Pressed;
    }

    private void StartHoverWait()
    {
        if (!IsTruncated)
        {
            ResetToIdle();
            return;
        }

        if (HoverDelay <= TimeSpan.Zero)
        {
            TryEnterScrollingState();
            return;
        }

        _state = MarqueeState.WaitingToScroll;
        _phaseTimer.Stop();
        _phaseTimer.Interval = HoverDelay;
        _phaseTimer.Start();
    }

    private void HandlePointerExit()
    {
        switch (_state)
        {
            case MarqueeState.WaitingToScroll:
            case MarqueeState.LoopPause:
                ResetToIdle();
                break;
            case MarqueeState.Scrolling:
                StartReturning();
                break;
        }
    }

    private void PhaseTimer_Tick(object? sender, EventArgs e)
    {
        _phaseTimer.Stop();

        if (!CanHoverStart())
        {
            ResetToIdle();
            return;
        }

        if (_state == MarqueeState.WaitingToScroll)
        {
            TryEnterScrollingState();
            return;
        }

        if (_state == MarqueeState.LoopPause)
        {
            if (!_plan.IsScrollable)
            {
                ResetToIdle();
                return;
            }

            _state = MarqueeState.Scrolling;
            _phaseElapsedSeconds = 0;
            _currentOffset = 0;
            ApplyScrollPosition(0);
            AttachRendering();
        }
    }

    private bool TryEnterScrollingState()
    {
        var plan = MarqueeScrollPolicy.CreatePlan(_fullTextWidth, _viewportWidth, FontSize, ScrollSpeed);
        if (!plan.IsScrollable)
        {
            ResetToIdle();
            return false;
        }

        _plan = plan;
        _state = MarqueeState.Scrolling;
        _phaseElapsedSeconds = 0;
        _currentOffset = 0;

        _restingTextBlock.Visibility = Visibility.Hidden;
        _scrollViewport.Visibility = Visibility.Visible;

        var size = new Size(_viewportWidth, _viewportHeight);
        ApplyViewportGeometry(size);
        _scrollViewport.Measure(size);
        _scrollViewport.Arrange(new Rect(size));

        ApplyScrollPosition(0);
        AttachRendering();
        return true;
    }

    private void StartReturning()
    {
        _phaseTimer.Stop();
        if (!_plan.IsScrollable)
        {
            ResetToIdle();
            return;
        }

        var returnPlan = MarqueeScrollPolicy.CreateReturnPlan(_plan, _currentOffset);
        if (returnPlan.DurationSeconds <= 0)
        {
            ResetToIdle();
            return;
        }

        _returnPlan = returnPlan;
        _state = MarqueeState.Returning;
        _phaseElapsedSeconds = 0;
        AttachRendering();
    }

    private void ResetToIdle()
    {
        _phaseTimer.Stop();
        DetachRendering();
        _state = MarqueeState.Idle;
        _plan = MarqueeScrollPlan.Empty;
        _returnPlan = default;
        _phaseElapsedSeconds = 0;
        _currentOffset = 0;
        _scrollTransform.X = 0;
        _scrollViewport.Visibility = Visibility.Collapsed;
        _restingTextBlock.Visibility = Visibility.Visible;
    }

    private void AttachRendering()
    {
        if (_isRenderingAttached)
        {
            return;
        }

        _lastRenderingTime = TimeSpan.MinValue;
        CompositionTarget.Rendering += CompositionTarget_Rendering;
        _isRenderingAttached = true;
    }

    private void DetachRendering()
    {
        if (!_isRenderingAttached)
        {
            return;
        }

        CompositionTarget.Rendering -= CompositionTarget_Rendering;
        _isRenderingAttached = false;
        _lastRenderingTime = TimeSpan.MinValue;
    }

    private void CompositionTarget_Rendering(object? sender, EventArgs e)
    {
        if (!IsVisible || !IsHitTestVisible)
        {
            ResetToIdle();
            return;
        }

        var renderingTime = e is RenderingEventArgs args
            ? args.RenderingTime
            : TimeSpan.Zero;
        if (_lastRenderingTime == TimeSpan.MinValue)
        {
            _lastRenderingTime = renderingTime;
            return;
        }

        if (renderingTime == _lastRenderingTime)
        {
            return;
        }

        var deltaSeconds = (renderingTime - _lastRenderingTime).TotalSeconds;
        _lastRenderingTime = renderingTime;
        if (!double.IsFinite(deltaSeconds) || deltaSeconds <= 0)
        {
            return;
        }

        StepAnimation(Math.Min(deltaSeconds, MaxFrameDeltaSeconds), CanHoverStart());
    }

    private void StepAnimation(double deltaSeconds, bool keepLooping)
    {
        if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0)
        {
            return;
        }

        if (_state == MarqueeState.Scrolling)
        {
            if (!_plan.IsScrollable)
            {
                ResetToIdle();
                return;
            }

            _phaseElapsedSeconds += deltaSeconds;
            if (_phaseElapsedSeconds >= _plan.ScrollDurationSeconds)
            {
                _currentOffset = 0;
                ApplyScrollPosition(0);

                if (!keepLooping)
                {
                    ResetToIdle();
                    return;
                }

                if (LoopPause <= TimeSpan.Zero)
                {
                    _phaseElapsedSeconds = 0;
                    return;
                }

                DetachRendering();
                _state = MarqueeState.LoopPause;
                _phaseElapsedSeconds = 0;
                _phaseTimer.Stop();
                _phaseTimer.Interval = LoopPause;
                _phaseTimer.Start();
                return;
            }

            _currentOffset = MarqueeScrollPolicy.EvaluateLoopOffset(_plan, _phaseElapsedSeconds);
            ApplyScrollPosition(_currentOffset);
            return;
        }

        if (_state == MarqueeState.Returning)
        {
            _phaseElapsedSeconds += deltaSeconds;
            if (_phaseElapsedSeconds >= _returnPlan.DurationSeconds)
            {
                ResetToIdle();
                if (keepLooping && CanHoverStart())
                {
                    StartHoverWait();
                }

                return;
            }

            _currentOffset = MarqueeScrollPolicy.EvaluateReturnOffset(_returnPlan, _phaseElapsedSeconds);
            ApplyScrollPosition(_currentOffset);
        }
    }

    private void ApplyViewportGeometry(Size size)
    {
        var width = Math.Max(0, size.Width);
        var height = Math.Max(0, size.Height);

        Canvas.SetLeft(_primaryScrollText, 0);
        Canvas.SetTop(_primaryScrollText, 0);
        Canvas.SetLeft(_secondaryScrollText, _plan.IsScrollable ? _plan.CycleDistance : _fullTextWidth);
        Canvas.SetTop(_secondaryScrollText, 0);

        if (Math.Abs(_clipWidth - width) > 0.01 || Math.Abs(_clipHeight - height) > 0.01)
        {
            _clipWidth = width;
            _clipHeight = height;

            var clip = new RectangleGeometry(new Rect(0, -2, width, height + 4));
            if (clip.CanFreeze)
            {
                clip.Freeze();
            }

            _scrollViewport.Clip = clip;
            _edgeFadeBrush.EndPoint = new Point(Math.Max(1, width), 0);
        }
    }

    private void ApplyScrollPosition(double offset)
    {
        _scrollTransform.X = -offset;

        var fade = MarqueeScrollPolicy.EvaluateEdgeFade(_plan, offset);
        var leftAlpha = (byte)Math.Round(Math.Clamp(fade.LeftEdgeAlpha, 0.0, 1.0) * 255.0);
        var rightAlpha = (byte)Math.Round(Math.Clamp(fade.RightEdgeAlpha, 0.0, 1.0) * 255.0);

        _leftOuterStop.Color = Color.FromArgb(leftAlpha, 0, 0, 0);
        _leftInnerStop.Offset = fade.FadeFraction;
        _rightInnerStop.Offset = 1.0 - fade.FadeFraction;
        _rightOuterStop.Color = Color.FromArgb(rightAlpha, 0, 0, 0);
    }

    private sealed class MarqueeTextAutomationPeer : FrameworkElementAutomationPeer
    {
        public MarqueeTextAutomationPeer(MarqueeText owner)
            : base(owner)
        {
        }

        protected override AutomationControlType GetAutomationControlTypeCore()
        {
            return AutomationControlType.Text;
        }

        protected override string GetClassNameCore()
        {
            return nameof(MarqueeText);
        }

        protected override string GetNameCore()
        {
            var text = ((MarqueeText)Owner).Text;
            return !string.IsNullOrEmpty(text) ? text : base.GetNameCore();
        }
    }
}
