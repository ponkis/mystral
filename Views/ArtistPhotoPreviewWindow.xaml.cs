using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Mystral.Models;
using Mystral.Services;
using static Mystral.Services.ArtworkTint;

namespace Mystral.Views;

internal sealed record ArtistPreviewPhotoItem(
    BitmapSource Preview,
    string SourcePageUrl,
    string Attribution,
    string LicenseName,
    string LicenseUrl);

public partial class ArtistPhotoPreviewWindow : Window
{
    private static readonly Color DefaultTint = Color.FromRgb(74, 82, 88);
    private static readonly SolidColorBrush LinkBrush = CreateFrozenBrush(Color.FromRgb(164, 224, 248));
    private static readonly SolidColorBrush UnselectedThumbBorderBrush = CreateFrozenBrush(Color.FromArgb(0x66, 0xCF, 0xE2, 0xE8));
    private static readonly SolidColorBrush ThumbBackgroundBrush = CreateFrozenBrush(Color.FromArgb(0x66, 0x10, 0x16, 0x1A));
    private static readonly RectangleGeometry StripThumbnailClip = CreateFrozenRoundedClip(58, 44, 5, 1, 1);
    private readonly IReadOnlyList<ArtistPreviewPhotoItem> _photos;
    private readonly ArtistArtworkService? _artworkService;
    private readonly ImageArtworkLoader _artworkLoader = new();
    private readonly Dictionary<string, BitmapSource> _largeCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(Grid Tile, Border BorderOverlay)> _thumbnails = [];
    private CancellationTokenSource? _upgradeCts;
    private int _currentIndex;
    private bool _hasPlayedOpenAnimation;
    private bool _isCloseAnimationRunning;
    private bool _isCloseCommitted;
    private bool _isClosed;
    private int _glassTransparency;
    private BitmapSource? _lastTintSource;

    internal ArtistPhotoPreviewWindow(
        string artistName,
        IReadOnlyList<ArtistPreviewPhotoItem> photos,
        int initialIndex,
        ArtistArtworkService? artworkService,
        int glassTransparency = AppearanceSettings.DefaultGlassTransparency)
    {
        InitializeComponent();
        _photos = photos ?? throw new ArgumentNullException(nameof(photos));
        _artworkService = artworkService;
        _glassTransparency = AppearanceSettings.NormalizeGlassTransparency(glassTransparency);
        HeaderTitleText.Text = string.IsNullOrWhiteSpace(artistName) ? "Artist photo" : artistName.Trim();
        Title = HeaderTitleText.Text;

        ApplyGlassOverlayOpacities(_glassTransparency);
        BuildThumbnailStrip();
        if (_photos.Count > 0)
        {
            ShowPhoto(Math.Clamp(initialIndex, 0, _photos.Count - 1));
        }
        else
        {
            ApplyTint(null);
        }
    }

    internal void SetGlassTransparency(int transparency)
    {
        if (_isClosed)
        {
            return;
        }

        _glassTransparency = AppearanceSettings.NormalizeGlassTransparency(transparency);
        ApplyGlassOverlayOpacities(_glassTransparency);
        ApplyTint(_lastTintSource);
    }

    private void ApplyGlassOverlayOpacities(int transparency)
    {
        BlurredPhotoImage.Opacity = GlassTransparency.ScaleBackdropOpacity(0.18, transparency);
        CardGlowOverlay.Opacity = GlassTransparency.ScaleGlowOpacity(0.36, transparency);
        CardGlossOverlay.Opacity = GlassTransparency.ScaleGlossOpacity(0.32, transparency);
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

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static RectangleGeometry CreateFrozenRoundedClip(
        double width,
        double height,
        double radius,
        double offsetX = 0,
        double offsetY = 0)
    {
        var clip = new RectangleGeometry(new Rect(offsetX, offsetY, width, height), radius, radius);
        clip.Freeze();
        return clip;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_hasPlayedOpenAnimation)
        {
            _hasPlayedOpenAnimation = true;
            PlayOpenAnimation();
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_isCloseCommitted)
        {
            return;
        }

        e.Cancel = true;
        PlayCloseAnimation();
    }

    private void PlayOpenAnimation()
    {
        if (_isClosed || _isCloseAnimationRunning)
        {
            return;
        }

        var duration = TimeSpan.FromMilliseconds(190);
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        WindowScale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.96, 1, duration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);
        WindowScale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.96, 1, duration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);
        WindowContainer.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, 1, duration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);
    }

    private void PlayCloseAnimation()
    {
        if (_isCloseAnimationRunning || _isClosed)
        {
            return;
        }

        _isCloseAnimationRunning = true;
        var duration = TimeSpan.FromMilliseconds(155);
        var easing = new CubicEase { EasingMode = EasingMode.EaseIn };
        WindowScale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.94, duration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);
        WindowScale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.94, duration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);

        var fade = new DoubleAnimation(0, duration) { EasingFunction = easing };
        fade.Completed += (_, _) =>
        {
            if (_isClosed)
            {
                return;
            }

            _isCloseCommitted = true;
            Close();
        };
        WindowContainer.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private void BuildThumbnailStrip()
    {
        ThumbnailStripPanel.Children.Clear();
        _thumbnails.Clear();
        var hasMultiple = _photos.Count > 1;
        ThumbnailStripScroll.Visibility = hasMultiple ? Visibility.Visible : Visibility.Collapsed;
        PreviousButton.Visibility = hasMultiple ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Visibility = hasMultiple ? Visibility.Visible : Visibility.Collapsed;
        if (!hasMultiple)
        {
            return;
        }

        for (var i = 0; i < _photos.Count; i++)
        {
            var index = i;
            var image = new Image
            {
                Source = _photos[i].Preview,
                Stretch = Stretch.UniformToFill,
                Width = 60,
                Height = 46,
                Clip = StripThumbnailClip
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);

            var borderOverlay = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                BorderBrush = UnselectedThumbBorderBrush,
                IsHitTestVisible = false
            };

            var tile = new Grid
            {
                Width = 60,
                Height = 46,
                Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };
            tile.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = ThumbBackgroundBrush,
                IsHitTestVisible = false
            });
            tile.Children.Add(image);
            tile.Children.Add(borderOverlay);
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                ShowPhoto(index);
            };
            _thumbnails.Add((tile, borderOverlay));
            ThumbnailStripPanel.Children.Add(tile);
        }
    }

    private void ShowPhoto(int index)
    {
        if (index < 0 || index >= _photos.Count)
        {
            return;
        }

        _currentIndex = index;
        var item = _photos[index];

        CounterText.Text = _photos.Count > 1 ? $"{index + 1} of {_photos.Count}" : string.Empty;
        PreviousButton.IsEnabled = _photos.Count > 1;
        NextButton.IsEnabled = _photos.Count > 1;

        var displayed = !string.IsNullOrWhiteSpace(item.SourcePageUrl)
                        && _largeCache.TryGetValue(item.SourcePageUrl, out var cachedLarge)
            ? cachedLarge
            : item.Preview;
        PreviewImage.Source = displayed;
        BlurredPhotoImage.Source = item.Preview;
        ApplyTint(item.Preview);

        AttributionText.Text = !string.IsNullOrWhiteSpace(item.Attribution)
            ? item.Attribution.Trim()
            : "Wikimedia Commons";
        PopulateLicense(item.LicenseName, item.LicenseUrl);
        PopulateSourceLink(item.SourcePageUrl);
        UpdateThumbnailSelection();

        _ = UpgradeToLargePreviewAsync(item, index);
    }

    private async Task UpgradeToLargePreviewAsync(ArtistPreviewPhotoItem item, int index)
    {
        _upgradeCts?.Cancel();
        _upgradeCts?.Dispose();
        _upgradeCts = null;

        if (_artworkService is null
            || string.IsNullOrWhiteSpace(item.SourcePageUrl)
            || _largeCache.ContainsKey(item.SourcePageUrl))
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _upgradeCts = cts;
        try
        {
            var bytes = await _artworkService.FetchLargePreviewAsync(
                item.SourcePageUrl,
                cancellationToken: cts.Token);
            if (cts.IsCancellationRequested || bytes is null)
            {
                return;
            }

            var loaded = await _artworkLoader.LoadAsync(bytes, cts.Token);
            if (cts.IsCancellationRequested || _currentIndex != index)
            {
                return;
            }

            _largeCache[item.SourcePageUrl] = loaded.Preview;
            PreviewImage.Source = loaded.Preview;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // Keep the already-visible 512px preview if the larger fetch fails.
        }
    }

    private void PopulateLicense(string licenseName, string licenseUrl)
    {
        LicenseText.Inlines.Clear();
        var cleanName = licenseName?.Trim() ?? string.Empty;
        if (cleanName.Length == 0)
        {
            LicenseText.Visibility = Visibility.Collapsed;
            return;
        }

        LicenseText.Visibility = Visibility.Visible;
        if (MusicInfoLinks.TryNormalizeExternalUri(licenseUrl, out var uri))
        {
            var link = CreateExternalHyperlink(cleanName, uri.AbsoluteUri);
            LicenseText.Inlines.Add(link);
        }
        else
        {
            LicenseText.Inlines.Add(new Run(cleanName));
        }
    }

    private void PopulateSourceLink(string sourcePageUrl)
    {
        SourceLinkBlock.Inlines.Clear();
        if (!MusicInfoLinks.TryNormalizeExternalUri(sourcePageUrl, out var uri))
        {
            SourceLinkBlock.Visibility = Visibility.Collapsed;
            return;
        }

        SourceLinkBlock.Visibility = Visibility.Visible;
        SourceLinkBlock.Inlines.Add(CreateExternalHyperlink("Open on Wikimedia Commons", uri.AbsoluteUri));
    }

    private static Hyperlink CreateExternalHyperlink(string text, string url)
    {
        var link = new Hyperlink(new Run(text))
        {
            Foreground = LinkBrush,
            TextDecorations = null,
            ToolTip = url,
            Cursor = Cursors.Hand
        };
        link.MouseEnter += (_, _) =>
        {
            link.Foreground = Brushes.White;
            link.TextDecorations = TextDecorations.Underline;
        };
        link.MouseLeave += (_, _) =>
        {
            link.Foreground = LinkBrush;
            link.TextDecorations = null;
        };
        link.Click += (_, _) => MusicInfoLinks.TryOpenExternalUrl(url);
        return link;
    }

    private void UpdateThumbnailSelection()
    {
        for (var i = 0; i < _thumbnails.Count; i++)
        {
            var isSelected = i == _currentIndex;
            _thumbnails[i].BorderOverlay.BorderBrush = isSelected ? Brushes.White : UnselectedThumbBorderBrush;
            _thumbnails[i].Tile.Opacity = isSelected ? 1.0 : 0.72;
        }
    }

    private void ApplyTint(BitmapSource? source)
    {
        _lastTintSource = source;
        var tint = ExtractDominantTint(source) ?? DefaultTint;
        var transparency = _glassTransparency;
        CardTopStop.Color = WithAlpha(Blend(tint, Colors.White, 0.16), GlassTransparency.ScaleBackingAlpha(0xC2, transparency));
        CardUpperStop.Color = WithAlpha(Blend(tint, Colors.Black, 0.12), GlassTransparency.ScaleBackingAlpha(0xBC, transparency));
        CardLowerStop.Color = WithAlpha(Blend(tint, Colors.Black, 0.48), GlassTransparency.ScaleBackingAlpha(0xCC, transparency));
        CardBottomStop.Color = WithAlpha(Blend(tint, Colors.Black, 0.70), GlassTransparency.ScaleBackingAlpha(0xD8, transparency));
        GlowStop.Color = WithAlpha(Blend(tint, Colors.White, 0.56), GlassTransparency.ScaleGlowAlpha(0x70, transparency));
        RootCard.BorderBrush = CreateFrozenBrush(WithAlpha(Blend(tint, Colors.White, 0.62), GlassTransparency.ScaleBorderAlpha(0xA5, transparency)));
    }

    private void PreviousButton_Click(object sender, RoutedEventArgs e)
    {
        if (_photos.Count > 1)
        {
            ShowPhoto((_currentIndex - 1 + _photos.Count) % _photos.Count);
        }
    }

    private void NextButton_Click(object sender, RoutedEventArgs e)
    {
        if (_photos.Count > 1)
        {
            ShowPhoto((_currentIndex + 1) % _photos.Count);
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Close();
                break;
            case Key.Left when _photos.Count > 1:
                e.Handled = true;
                ShowPhoto((_currentIndex - 1 + _photos.Count) % _photos.Count);
                break;
            case Key.Right when _photos.Count > 1:
                e.Handled = true;
                ShowPhoto((_currentIndex + 1) % _photos.Count);
                break;
        }
    }

    private void RoundedSurface_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyRoundedClip(sender, e, 9);
    }

    private void PhotoStageHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyRoundedClip(sender, e, 7);
    }

    private static void ApplyRoundedClip(object sender, SizeChangedEventArgs e, double radius)
    {
        if (sender is not FrameworkElement element || e.NewSize.Width <= 0 || e.NewSize.Height <= 0)
        {
            return;
        }

        element.Clip = CreateFrozenRoundedClip(e.NewSize.Width, e.NewSize.Height, radius);
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _isClosed = true;
        _upgradeCts?.Cancel();
        _upgradeCts?.Dispose();
        _upgradeCts = null;
        _largeCache.Clear();
    }
}
