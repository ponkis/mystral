using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Mystral.Models;

namespace Mystral.Controls;

/// <summary>
/// Interactive or read-only five-star control rendered with Windows Media Player 12
/// star sprites (<see cref="WmpStarSprites"/>): gold for the user's own rating,
/// bright gold + gold outline on hover preview, and quarter-precision silver-blue
/// stars for community averages when the user has not rated yet.
/// </summary>
public sealed class WmpStarRating : Border
{
    private static readonly SolidColorBrush HitTargetBrush = CreateFrozenBrush(Color.FromArgb(0x01, 0x00, 0x00, 0x00));
    private static readonly DropShadowEffect StarShadow = CreateFrozenShadow();

    private readonly StackPanel _starsHost;
    private readonly Border[] _starButtons = new Border[GlobeRatingSummary.MaxStars];
    private readonly Image[] _starImages = new Image[GlobeRatingSummary.MaxStars];
    private readonly WmpStarSpriteState[] _displayedStates = new WmpStarSpriteState[GlobeRatingSummary.MaxStars];
    private double _average;
    private int _hoveredStars;
    private int _pressedStar;
    private bool _isInteractive = true;
    private bool _isRatingEnabled = true;
    private bool _isBusy;
    private double _starScale = 1.25;

    public WmpStarRating()
    {
        Background = HitTargetBrush;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;

        _starsHost = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        for (var i = 0; i < GlobeRatingSummary.MaxStars; i++)
        {
            var starNumber = i + 1;
            var image = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Effect = StarShadow,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);

            var button = new Border
            {
                Background = HitTargetBrush,
                SnapsToDevicePixels = true,
                Child = image
            };
            AutomationProperties.SetName(button, starNumber == 1 ? Loc.Get("RateOne") : Loc.Get("RateStars", starNumber));

            button.MouseEnter += (_, _) => OnStarMouseEnter(starNumber);
            button.MouseLeftButtonDown += (_, e) => OnStarMouseLeftButtonDown(starNumber, e);
            button.MouseLeftButtonUp += (_, e) => OnStarMouseLeftButtonUp(starNumber, e);

            _starImages[i] = image;
            _starButtons[i] = button;
            _starsHost.Children.Add(button);
        }

        Child = _starsHost;
        MouseLeave += (_, _) => ClearHover();
        ApplyStarSizing();
        RefreshVisuals();
    }

    public event Action<int>? RatingSelected;

    public event Action<int>? HoveredStarsChanged;

    public double Average
    {
        get => _average;
        set
        {
            var normalized = double.IsFinite(value) ? Math.Clamp(value, 0, GlobeRatingSummary.MaxStars) : 0;
            if (Math.Abs(_average - normalized) < 0.0001)
            {
                return;
            }

            _average = normalized;
            RefreshVisuals();
        }
    }

    public static readonly DependencyProperty UserRatingProperty = DependencyProperty.Register(
        nameof(UserRating), typeof(int), typeof(WmpStarRating),
        new FrameworkPropertyMetadata(0,
            (control, _) => ((WmpStarRating)control).RefreshVisuals(),
            (_, value) => Math.Clamp((int)value, 0, GlobeRatingSummary.MaxStars)));

    public int UserRating
    {
        get => (int)GetValue(UserRatingProperty);
        set => SetValue(UserRatingProperty, value);
    }

    public bool IsInteractive
    {
        get => _isInteractive;
        set
        {
            if (_isInteractive == value)
            {
                return;
            }

            _isInteractive = value;
            if (!value)
            {
                SetHoveredStars(0);
                _pressedStar = 0;
            }

            RefreshVisuals();
        }
    }

    public bool IsRatingEnabled
    {
        get => _isRatingEnabled;
        set
        {
            if (_isRatingEnabled == value)
            {
                return;
            }

            _isRatingEnabled = value;
            if (!value)
            {
                SetHoveredStars(0);
                _pressedStar = 0;
            }

            RefreshVisuals();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value)
            {
                return;
            }

            _isBusy = value;
            if (value)
            {
                SetHoveredStars(0);
                _pressedStar = 0;
            }

            RefreshVisuals();
        }
    }

    public double StarScale
    {
        get => _starScale;
        set
        {
            var normalized = double.IsFinite(value) ? Math.Clamp(value, 0.75, 2.5) : 1.25;
            if (Math.Abs(_starScale - normalized) < 0.001)
            {
                return;
            }

            _starScale = normalized;
            ApplyStarSizing();
        }
    }

    internal int HoveredStars => _hoveredStars;

    internal bool CanClick => _isInteractive && _isRatingEnabled && !_isBusy;

    internal WmpStarSpriteState GetDisplayedState(int starIndexOneBased)
    {
        if (starIndexOneBased is < 1 or > GlobeRatingSummary.MaxStars)
        {
            throw new ArgumentOutOfRangeException(nameof(starIndexOneBased));
        }

        return _displayedStates[starIndexOneBased - 1];
    }

    public void SetRating(double average, int userRating)
    {
        _average = double.IsFinite(average) ? Math.Clamp(average, 0, GlobeRatingSummary.MaxStars) : 0;
        var stars = Math.Clamp(userRating, 0, GlobeRatingSummary.MaxStars);
        if (UserRating == stars) RefreshVisuals();
        else SetCurrentValue(UserRatingProperty, stars);
    }

    internal void SimulateHover(int starNumber)
    {
        if (!CanClick)
        {
            return;
        }

        SetHoveredStars(Math.Clamp(starNumber, 0, GlobeRatingSummary.MaxStars));
    }

    internal void SimulateClick(int starNumber)
    {
        if (!CanClick || starNumber is < 1 or > GlobeRatingSummary.MaxStars)
        {
            return;
        }

        SelectRating(starNumber);
    }

    private void OnStarMouseEnter(int starNumber)
    {
        if (!CanClick)
        {
            return;
        }

        SetHoveredStars(starNumber);
    }

    private void OnStarMouseLeftButtonDown(int starNumber, MouseButtonEventArgs e)
    {
        // Always consume left-button down on the rating strip so MainWindow's DragMove
        // never swallows a click or drags the window when attempting to rate.
        e.Handled = true;
        if (!CanClick)
        {
            return;
        }

        _pressedStar = starNumber;
    }

    private void OnStarMouseLeftButtonUp(int starNumber, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var wasPressed = _pressedStar == starNumber;
        _pressedStar = 0;
        if (!wasPressed || !CanClick)
        {
            return;
        }

        SelectRating(starNumber);
    }

    private void SelectRating(int starNumber)
    {
        var nextStars = starNumber == UserRating ? 0 : starNumber;
        // Bound editors commit locally. Unbound globe cards wait for the
        // server response before displaying a new personal rating.
        if (GetBindingExpression(UserRatingProperty)?.ParentBinding.Mode == System.Windows.Data.BindingMode.TwoWay)
            SetCurrentValue(UserRatingProperty, nextStars);
        RatingSelected?.Invoke(nextStars);
    }

    private void ClearHover()
    {
        _pressedStar = 0;
        SetHoveredStars(0);
    }

    private void SetHoveredStars(int stars)
    {
        if (_hoveredStars == stars)
        {
            return;
        }

        _hoveredStars = stars;
        RefreshVisuals();
        HoveredStarsChanged?.Invoke(stars);
    }

    private void ApplyStarSizing()
    {
        var imageWidth = Math.Round(WmpStarSprites.FrameWidth * _starScale);
        var imageHeight = Math.Round(WmpStarSprites.FrameHeight * _starScale);
        var hitWidth = Math.Max(imageWidth + 4, 20);
        var hitHeight = Math.Max(imageHeight + 4, 22);

        for (var i = 0; i < GlobeRatingSummary.MaxStars; i++)
        {
            _starImages[i].Width = imageWidth;
            _starImages[i].Height = imageHeight;
            _starButtons[i].Width = hitWidth;
            _starButtons[i].Height = hitHeight;
        }
    }

    private void RefreshVisuals()
    {
        var canClick = CanClick;
        _starsHost.Opacity = _isBusy ? 0.62 : (_isRatingEnabled ? 1.0 : 0.72);

        for (var i = 0; i < GlobeRatingSummary.MaxStars; i++)
        {
            var starNumber = i + 1;
            var state = WmpStarSprites.GetStarState(
                starNumber,
                _average,
                UserRating,
                _hoveredStars,
                isInteractive: canClick,
                isEnabled: _isRatingEnabled);

            _displayedStates[i] = state;
            _starImages[i].Source = WmpStarSprites.GetStarSprite(state);
            _starButtons[i].Cursor = canClick ? Cursors.Hand : Cursors.Arrow;

            if (canClick)
            {
                var tooltip = starNumber == UserRating
                    ? Loc.Get("RemoveYourStarRating", starNumber)
                    : starNumber == 1 ? Loc.Get("RateOne") : Loc.Get("RateStars", starNumber);
                _starButtons[i].ToolTip = tooltip;
                AutomationProperties.SetName(_starButtons[i], tooltip);
            }
            else
            {
                _starButtons[i].ToolTip = null;
            }
        }

        var groupLabel = UserRating > 0
            ? Loc.Get("TrackRatingOf5StarsYouGave", _average, UserRating)
            : _average > 0
                ? Loc.Get("TrackRatingOf5Stars", _average)
                : Loc.Get("TrackRatingNoRatingsYet");
        AutomationProperties.SetName(this, groupLabel);
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static DropShadowEffect CreateFrozenShadow()
    {
        var shadow = new DropShadowEffect
        {
            BlurRadius = 3,
            ShadowDepth = 1,
            Direction = 315,
            Opacity = 0.45,
            Color = Colors.Black
        };
        shadow.Freeze();
        return shadow;
    }
}
