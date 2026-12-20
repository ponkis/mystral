using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Mystral.Models;

namespace Mystral.Controls;

/// <summary>
/// Dark Aero glass track-rating card for globe-linked accounts: pairs the
/// interactive WMP12 star-sprite picker and score readout on the left with a
/// 5-to-1 star distribution bar chart (using WMP12's glossy Aero meter bar and
/// star sprites) on the right.
/// </summary>
public sealed class GlobeTrackRatingCard : Border
{
    private const double MinVisibleBarWidth = 4;
    private const int BarAnimationMilliseconds = 220;

    private static readonly SolidColorBrush CardBackgroundBrush = CreateFrozenBrush(Color.FromArgb(0x28, 0x0A, 0x12, 0x16));
    private static readonly SolidColorBrush CardBorderBrush = CreateFrozenBrush(Color.FromArgb(0x38, 0xCF, 0xE2, 0xE8));
    private static readonly SolidColorBrush DividerBrush = CreateFrozenBrush(Color.FromArgb(0x28, 0xCF, 0xE2, 0xE8));
    private static readonly SolidColorBrush PrimaryTextBrush = CreateFrozenBrush(Color.FromRgb(239, 244, 242));
    private static readonly SolidColorBrush SecondaryTextBrush = CreateFrozenBrush(Color.FromRgb(184, 199, 203));
    private static readonly SolidColorBrush MutedTextBrush = CreateFrozenBrush(Color.FromRgb(148, 169, 175));
    private static readonly SolidColorBrush GoldAccentBrush = CreateFrozenBrush(Color.FromRgb(249, 213, 108));
    private static readonly SolidColorBrush LinkBrush = CreateFrozenBrush(Color.FromRgb(164, 224, 248));
    private static readonly SolidColorBrush ErrorTextBrush = CreateFrozenBrush(Color.FromRgb(255, 179, 168));
    private static readonly SolidColorBrush BarTrackBackgroundBrush = CreateFrozenBrush(Color.FromArgb(0x52, 0x04, 0x09, 0x0D));
    private static readonly SolidColorBrush BarTrackBorderBrush = CreateFrozenBrush(Color.FromArgb(0x36, 0xCF, 0xE2, 0xE8));
    private static readonly LinearGradientBrush GlossyGoldBarBrush = CreateFrozenGlossyGoldBarBrush();
    private static readonly LinearGradientBrush FallbackBlueBarBrush = CreateFrozenFallbackBlueBarBrush();
    private static readonly LinearGradientBrush BarInnerHighlightBrush = CreateFrozenInnerHighlightBrush();
    private static readonly DropShadowEffect ScoreShadow = CreateFrozenShadow();

    private readonly TextBlock _averageText;
    private readonly TextBlock _scaleSuffixText;
    private readonly TextBlock _countText;
    private readonly WmpStarRating _starRating;
    private readonly BusyWheelImage _savingWheel;
    private readonly TextBlock _hintText;
    private readonly TextBlock _clearLinkHost;
    private readonly Grid _errorRow;
    private readonly Image _errorIcon;
    private readonly TextBlock _errorText;
    private readonly DistributionBarRow[] _barRows = new DistributionBarRow[GlobeRatingSummary.MaxStars];

    private GlobeRatingSummary _summary = GlobeRatingSummary.Empty;
    private bool _canRate = true;
    private bool _isBusy;
    private string _restrictionMessage = string.Empty;
    private string _errorMessage = string.Empty;
    private LoadingStatusIcon _errorIconKind = LoadingStatusIcon.Error;
    private string _entityLabel = "track";

    public GlobeTrackRatingCard()
    {
        CornerRadius = new CornerRadius(7);
        Background = CardBackgroundBrush;
        BorderBrush = CardBorderBrush;
        BorderThickness = new Thickness(1);
        Padding = new Thickness(13, 11, 13, 10);
        Margin = new Thickness(0, 1, 0, 8);
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        var rootGrid = new Grid();
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(13) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left column: score readout + WMP star picker + status/clear hint.
        var leftPanel = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center
        };

        var scoreRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        _averageText = new TextBlock
        {
            FontSize = 27,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryTextBrush,
            LineHeight = 29,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Effect = ScoreShadow,
            Text = "0.0"
        };
        _scaleSuffixText = new TextBlock
        {
            Margin = new Thickness(4, 0, 0, 3),
            VerticalAlignment = VerticalAlignment.Bottom,
            FontSize = 11.5,
            Foreground = MutedTextBrush,
            Text = "/ 5"
        };
        scoreRow.Children.Add(_averageText);
        scoreRow.Children.Add(_scaleSuffixText);
        leftPanel.Children.Add(scoreRow);

        _starRating = new WmpStarRating
        {
            Margin = new Thickness(-2, 5, 0, 0),
            StarScale = 1.25
        };
        _starRating.RatingSelected += stars => RatingSubmitted?.Invoke(stars);
        _starRating.HoveredStarsChanged += _ => UpdateHintLine();
        leftPanel.Children.Add(_starRating);

        _countText = new TextBlock
        {
            Margin = new Thickness(0, 4, 0, 0),
            FontSize = 11.5,
            Foreground = SecondaryTextBrush,
            TextWrapping = TextWrapping.Wrap,
            Text = Loc.Get("NoRatingsYet")
        };
        leftPanel.Children.Add(_countText);

        var hintRow = new WrapPanel
        {
            Margin = new Thickness(0, 3, 0, 0)
        };
        _savingWheel = new BusyWheelImage
        {
            Width = 15,
            Height = 15,
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            IsAnimating = false
        };
        hintRow.Children.Add(_savingWheel);

        _hintText = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 11,
            Foreground = MutedTextBrush,
            TextWrapping = TextWrapping.Wrap
        };
        hintRow.Children.Add(_hintText);

        _clearLinkHost = new TextBlock
        {
            Margin = new Thickness(6, 0, 0, 0),
            FontSize = 11,
            Visibility = Visibility.Collapsed
        };
        var clearLink = new Hyperlink(new Run(Loc.Get("Clear")))
        {
            Foreground = LinkBrush,
            TextDecorations = null,
            Cursor = Cursors.Hand
        };
        clearLink.MouseEnter += (_, _) =>
        {
            clearLink.Foreground = Brushes.White;
            clearLink.TextDecorations = TextDecorations.Underline;
        };
        clearLink.MouseLeave += (_, _) =>
        {
            clearLink.Foreground = LinkBrush;
            clearLink.TextDecorations = null;
        };
        clearLink.Click += (_, _) =>
        {
            if (_canRate && !_isBusy && _summary.Mine > 0)
            {
                RatingSubmitted?.Invoke(0);
            }
        };
        _clearLinkHost.MouseLeftButtonDown += (_, e) => e.Handled = true;
        _clearLinkHost.Inlines.Add(clearLink);
        hintRow.Children.Add(_clearLinkHost);
        leftPanel.Children.Add(hintRow);

        _errorRow = new Grid
        {
            Margin = new Thickness(0, 4, 0, 0),
            Visibility = Visibility.Collapsed
        };
        _errorRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _errorRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _errorIcon = new Image
        {
            Width = 16,
            Height = 16,
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Stretch = Stretch.None,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        RenderOptions.SetBitmapScalingMode(_errorIcon, BitmapScalingMode.NearestNeighbor);
        Grid.SetColumn(_errorIcon, 0);
        _errorRow.Children.Add(_errorIcon);

        _errorText = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 11,
            Foreground = ErrorTextBrush,
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetColumn(_errorText, 1);
        _errorRow.Children.Add(_errorText);
        leftPanel.Children.Add(_errorRow);

        Grid.SetColumn(leftPanel, 0);
        rootGrid.Children.Add(leftPanel);

        // Subtle vertical glass hairline between score and chart.
        var verticalDivider = new Border
        {
            Width = 1,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 2, 0, 2),
            Background = DividerBrush,
            IsHitTestVisible = false
        };
        Grid.SetColumn(verticalDivider, 1);
        rootGrid.Children.Add(verticalDivider);

        // Right column: 5★ down to 1★ distribution bar chart.
        var chartPanel = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center
        };
        for (var i = 0; i < GlobeRatingSummary.MaxStars; i++)
        {
            var starValue = GlobeRatingSummary.MaxStars - i;
            var row = CreateDistributionRow(starValue, isLast: i == GlobeRatingSummary.MaxStars - 1);
            _barRows[starValue - 1] = row;
            chartPanel.Children.Add(row.Root);
        }

        Grid.SetColumn(chartPanel, 2);
        rootGrid.Children.Add(chartPanel);

        Child = rootGrid;
        ApplyState(animateBars: false);
    }

    public event Action<int>? RatingSubmitted;

    internal WmpStarRating StarRatingControl => _starRating;

    public void Update(
        GlobeRatingSummary summary,
        bool canRate,
        bool isBusy = false,
        string restrictionMessage = "",
        string errorMessage = "",
        bool animateBars = true,
        string entityLabel = "track",
        LoadingStatusIcon errorIcon = LoadingStatusIcon.Error)
    {
        ArgumentNullException.ThrowIfNull(summary);
        _summary = summary;
        _canRate = canRate;
        _isBusy = isBusy;
        _restrictionMessage = restrictionMessage?.Trim() ?? string.Empty;
        _errorMessage = errorMessage?.Trim() ?? string.Empty;
        _errorIconKind = errorIcon;
        _entityLabel = string.IsNullOrWhiteSpace(entityLabel) ? "track" : entityLabel.Trim();
        ApplyState(animateBars);
    }

    private DistributionBarRow CreateDistributionRow(int starValue, bool isLast)
    {
        var row = new Grid
        {
            Margin = isLast ? new Thickness(0) : new Thickness(0, 0, 0, 5),
            Background = Brushes.Transparent
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });

        var labelStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        var labelText = new TextBlock
        {
            Width = 10,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 11,
            Foreground = SecondaryTextBrush,
            Text = starValue.ToString(CultureInfo.InvariantCulture)
        };
        var starImage = new Image
        {
            Width = 11,
            Height = 13,
            Margin = new Thickness(3, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Stretch = Stretch.Uniform,
            Source = WmpStarSprites.GetStarSprite(WmpStarSpriteState.AverageFilled)
        };
        RenderOptions.SetBitmapScalingMode(starImage, BitmapScalingMode.HighQuality);
        labelStack.Children.Add(labelText);
        labelStack.Children.Add(starImage);
        Grid.SetColumn(labelStack, 0);
        row.Children.Add(labelStack);

        var trackBorder = new Border
        {
            Height = 8,
            Margin = new Thickness(4, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(3),
            Background = BarTrackBackgroundBrush,
            BorderBrush = BarTrackBorderBrush,
            BorderThickness = new Thickness(1),
            ClipToBounds = true
        };

        var trackGrid = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        var fillBorder = new Border
        {
            Width = 0,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            CornerRadius = new CornerRadius(2),
            ClipToBounds = true
        };
        var fillImage = new Image
        {
            Stretch = Stretch.Fill,
            Source = WmpStarSprites.GetGlossyBlueBarSprite(),
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(fillImage, BitmapScalingMode.HighQuality);

        var fillHost = new Grid();
        fillHost.Children.Add(fillImage);
        fillHost.Children.Add(new Border
        {
            Background = BarInnerHighlightBrush,
            IsHitTestVisible = false
        });
        fillBorder.Child = fillHost;
        trackGrid.Children.Add(fillBorder);
        trackBorder.Child = trackGrid;

        Grid.SetColumn(trackBorder, 1);
        row.Children.Add(trackBorder);

        var countText = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 11,
            Foreground = SecondaryTextBrush,
            Text = "0"
        };
        Grid.SetColumn(countText, 2);
        row.Children.Add(countText);

        var percentText = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 10.5,
            Foreground = MutedTextBrush,
            Text = "0%"
        };
        Grid.SetColumn(percentText, 3);
        row.Children.Add(percentText);

        var barRow = new DistributionBarRow(
            starValue,
            row,
            labelText,
            starImage,
            trackGrid,
            fillBorder,
            fillImage,
            countText,
            percentText);

        trackGrid.SizeChanged += (_, _) => UpdateBarWidth(barRow, animate: false);
        return barRow;
    }

    private void ApplyState(bool animateBars)
    {
        var hasRatings = _summary.Count > 0;
        _averageText.Text = hasRatings
            ? _summary.Average.ToString("0.0", CultureInfo.CurrentCulture)
            : "0.0";
        _averageText.Foreground = hasRatings ? PrimaryTextBrush : MutedTextBrush;
        _scaleSuffixText.Opacity = hasRatings ? 1.0 : 0.6;

        _starRating.SetRating(_summary.Average, _summary.Mine);
        _starRating.IsInteractive = _canRate;
        _starRating.IsRatingEnabled = _canRate;
        _starRating.IsBusy = _isBusy;

        _countText.Text = FormatSummaryLine(_summary);
        UpdateHintLine();

        if (!string.IsNullOrWhiteSpace(_errorMessage))
        {
            _errorText.Text = _errorMessage;
            var statusIcon = LoadingVeilAssets.GetStatusIcon(_errorIconKind);
            if (statusIcon is not null)
            {
                _errorIcon.Source = statusIcon;
                _errorIcon.Visibility = Visibility.Visible;
            }
            else
            {
                _errorIcon.Visibility = Visibility.Collapsed;
            }

            _errorRow.Visibility = Visibility.Visible;
        }
        else
        {
            _errorText.Text = string.Empty;
            _errorIcon.Visibility = Visibility.Collapsed;
            _errorRow.Visibility = Visibility.Collapsed;
        }

        for (var star = 1; star <= GlobeRatingSummary.MaxStars; star++)
        {
            var barRow = _barRows[star - 1];
            var bucketCount = _summary.CountForStars(star);
            var isMine = _summary.Mine == star;
            var fraction = WmpStarSprites.GetDistributionBarFraction(bucketCount, _summary.Count);
            var percent = WmpStarSprites.GetDistributionPercent(bucketCount, _summary.Count);

            barRow.Fraction = fraction;
            barRow.Count = bucketCount;

            barRow.LabelText.Foreground = isMine ? GoldAccentBrush : SecondaryTextBrush;
            barRow.LabelText.FontWeight = isMine ? FontWeights.Bold : FontWeights.Normal;
            barRow.CountText.Text = bucketCount.ToString("N0", CultureInfo.CurrentCulture);
            barRow.CountText.Foreground = isMine ? PrimaryTextBrush : (bucketCount > 0 ? SecondaryTextBrush : MutedTextBrush);
            barRow.CountText.FontWeight = isMine ? FontWeights.SemiBold : FontWeights.Normal;
            barRow.PercentText.Text = $"{percent}%";
            barRow.PercentText.Foreground = isMine ? GoldAccentBrush : MutedTextBrush;

            var iconState = isMine
                ? WmpStarSpriteState.UserFilled
                : bucketCount > 0
                    ? WmpStarSpriteState.AverageFilled
                    : WmpStarSpriteState.Empty;
            barRow.StarImage.Source = WmpStarSprites.GetStarSprite(iconState);

            if (isMine)
            {
                barRow.FillImage.Visibility = Visibility.Collapsed;
                barRow.FillBorder.Background = GlossyGoldBarBrush;
            }
            else if (barRow.FillImage.Source is not null)
            {
                barRow.FillImage.Visibility = Visibility.Visible;
                barRow.FillBorder.Background = Brushes.Transparent;
            }
            else
            {
                barRow.FillImage.Visibility = Visibility.Collapsed;
                barRow.FillBorder.Background = FallbackBlueBarBrush;
            }

            var starWord = star == 1 ? Loc.Get("Count1Star") : Loc.Get("Stars", star);
            var ratingWord = bucketCount == 1 ? Loc.Get("Count1Rating") : Loc.Get("RatingCount", bucketCount);
            barRow.Root.ToolTip = _summary.Count > 0
                ? $"{starWord}: {ratingWord} ({percent}%)"
                : Loc.Get("StarNoRatings", starWord);

            UpdateBarWidth(barRow, animate: animateBars && IsLoaded);
        }
    }

    private void UpdateHintLine()
    {
        if (_isBusy)
        {
            _savingWheel.IsAnimating = LoadingVeilAssets.BusyWheelFrames.Count > 0;
            _savingWheel.Visibility = LoadingVeilAssets.BusyWheelFrames.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            _hintText.Text = Loc.Get("SavingRating");
            _hintText.Foreground = SecondaryTextBrush;
            _clearLinkHost.Visibility = Visibility.Collapsed;
            return;
        }

        _savingWheel.IsAnimating = false;
        _savingWheel.Visibility = Visibility.Collapsed;

        if (!_canRate)
        {
            _hintText.Text = !string.IsNullOrWhiteSpace(_restrictionMessage)
                ? _restrictionMessage
                : Loc.Get("RatingIsUnavailableRightNow");
            _hintText.Foreground = MutedTextBrush;
            _clearLinkHost.Visibility = Visibility.Collapsed;
            return;
        }

        var hovered = _starRating.HoveredStars;
        if (hovered > 0)
        {
            _hintText.Text = hovered == _summary.Mine
                ? Loc.Get("ClickToRemoveYourStarRating", hovered)
                : Loc.Get("ClickToRate", hovered == 1 ? Loc.Get("Count1Star") : Loc.Get("Stars", hovered));
            _hintText.Foreground = GoldAccentBrush;
            _clearLinkHost.Visibility = Visibility.Collapsed;
            return;
        }

        if (_summary.Mine > 0)
        {
            _hintText.Text = Loc.Get("YouGave", _summary.Mine == 1 ? Loc.Get("Count1Star") : Loc.Get("Stars", _summary.Mine));
            _hintText.Foreground = GoldAccentBrush;
            _clearLinkHost.Visibility = Visibility.Visible;
            return;
        }

        _hintText.Text = Loc.Get("ClickAStarToRateThisOn", _entityLabel);
        _hintText.Foreground = MutedTextBrush;
        _clearLinkHost.Visibility = Visibility.Collapsed;
    }

    private static void UpdateBarWidth(DistributionBarRow barRow, bool animate)
    {
        var trackWidth = barRow.TrackGrid.ActualWidth;
        if (trackWidth <= 0)
        {
            return;
        }

        var targetWidth = barRow.Count <= 0
            ? 0
            : Math.Clamp(Math.Max(MinVisibleBarWidth, trackWidth * barRow.Fraction), 0, trackWidth);

        if (!animate)
        {
            barRow.FillBorder.BeginAnimation(WidthProperty, null);
            barRow.FillBorder.Width = targetWidth;
            return;
        }

        var animation = new DoubleAnimation
        {
            To = targetWidth,
            Duration = TimeSpan.FromMilliseconds(BarAnimationMilliseconds),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        barRow.FillBorder.BeginAnimation(WidthProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private static string FormatSummaryLine(GlobeRatingSummary summary)
    {
        if (summary.Count <= 0)
        {
            return Loc.Get("NoRatingsYet");
        }

        return summary.Count == 1
            ? Loc.Get("Count1RatingOnGlobe")
            : Loc.Get("GlobeRatingCount", summary.Count);
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateFrozenGlossyGoldBarBrush()
    {
        var brush = new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromRgb(255, 238, 168), 0.0),
                new(Color.FromRgb(249, 206, 86), 0.48),
                new(Color.FromRgb(219, 152, 24), 0.50),
                new(Color.FromRgb(236, 179, 48), 1.0)
            },
            new Point(0, 0),
            new Point(0, 1));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateFrozenFallbackBlueBarBrush()
    {
        var brush = new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromRgb(93, 216, 246), 0.0),
                new(Color.FromRgb(60, 180, 212), 0.48),
                new(Color.FromRgb(4, 114, 143), 0.50),
                new(Color.FromRgb(10, 126, 157), 1.0)
            },
            new Point(0, 0),
            new Point(0, 1));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateFrozenInnerHighlightBrush()
    {
        var brush = new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromArgb(0x52, 0xFF, 0xFF, 0xFF), 0.0),
                new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.55)
            },
            new Point(0, 0),
            new Point(0, 1));
        brush.Freeze();
        return brush;
    }

    private static DropShadowEffect CreateFrozenShadow()
    {
        var shadow = new DropShadowEffect
        {
            BlurRadius = 3,
            ShadowDepth = 1,
            Opacity = 0.45,
            Color = Colors.Black
        };
        shadow.Freeze();
        return shadow;
    }

    private sealed class DistributionBarRow(
        int starValue,
        Grid root,
        TextBlock labelText,
        Image starImage,
        Grid trackGrid,
        Border fillBorder,
        Image fillImage,
        TextBlock countText,
        TextBlock percentText)
    {
        public int StarValue { get; } = starValue;
        public Grid Root { get; } = root;
        public TextBlock LabelText { get; } = labelText;
        public Image StarImage { get; } = starImage;
        public Grid TrackGrid { get; } = trackGrid;
        public Border FillBorder { get; } = fillBorder;
        public Image FillImage { get; } = fillImage;
        public TextBlock CountText { get; } = countText;
        public TextBlock PercentText { get; } = percentText;
        public double Fraction { get; set; }
        public int Count { get; set; }
    }
}
