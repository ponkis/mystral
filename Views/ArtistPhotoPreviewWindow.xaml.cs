using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mystral.Services;
using static Mystral.Services.ArtworkTint;

namespace Mystral.Views;

internal sealed record ArtistPreviewPhotoItem(
    BitmapSource Preview,
    string SourcePageUrl,
    string Attribution,
    string LicenseName,
    string LicenseUrl);

public partial class ArtistPhotoPreviewWindow : GlassToolWindow
{
    private static readonly SolidColorBrush LinkBrush = CreateFrozenBrush(Color.FromRgb(164, 224, 248));
    private static readonly SolidColorBrush UnselectedThumbBorderBrush = CreateFrozenBrush(Color.FromArgb(0x66, 0xCF, 0xE2, 0xE8));
    private static readonly SolidColorBrush ThumbBackgroundBrush = CreateFrozenBrush(Color.FromArgb(0x66, 0x10, 0x16, 0x1A));
    private static readonly RectangleGeometry StripThumbnailClip = CreateFrozenRoundedClip(48, 48, 5, 1, 1);
    private IReadOnlyList<ArtistPreviewPhotoItem> _photos = Array.Empty<ArtistPreviewPhotoItem>();
    private readonly ArtistArtworkService? _artworkService;
    private readonly ImageArtworkLoader _artworkLoader = new();
    private readonly Dictionary<string, BitmapSource> _largeCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(Grid Tile, Border BorderOverlay)> _thumbnails = [];
    private CancellationTokenSource? _upgradeCts;
    private int _currentIndex;
    private BitmapSource? _lastTintSource;

    internal ArtistPhotoPreviewWindow(
        string artistName,
        IReadOnlyList<ArtistPreviewPhotoItem> photos,
        int initialIndex,
        ArtistArtworkService? artworkService,
        AppSettingsService settingsService)
        : base(settingsService)
    {
        ArgumentNullException.ThrowIfNull(photos);
        _artworkService = artworkService;

        InitializeComponent();
        InitializeGlassPresentation(WindowContainer, WindowScale);
        ShowGallery(artistName, photos, initialIndex);
    }

    internal void ShowGallery(
        string artistName,
        IReadOnlyList<ArtistPreviewPhotoItem> photos,
        int initialIndex)
    {
        ArgumentNullException.ThrowIfNull(photos);
        if (IsClosingOrClosed)
        {
            return;
        }

        var title = string.IsNullOrWhiteSpace(artistName) ? Loc.Get("ArtistPhoto") : artistName.Trim();
        HeaderTitleText.Text = title;
        Title = title;

        if (!AreSameGallery(_photos, photos))
        {
            CancelPendingUpgrade();
            if (!SharesAnySourceUrl(_photos, photos))
            {
                _largeCache.Clear();
            }

            _photos = photos;
            BuildThumbnailStrip();
        }

        if (_photos.Count > 0)
        {
            ShowPhoto(Math.Clamp(initialIndex, 0, _photos.Count - 1));
        }
        else
        {
            CancelPendingUpgrade();
            PreviewImage.Source = null;
            BlurredPhotoImage.Source = null;
            CounterText.Text = string.Empty;
            AttributionText.Text = string.Empty;
            PopulateLicense(string.Empty, string.Empty);
            PopulateSourceLink(string.Empty);
            ApplyTint(null);
        }
    }

    internal static bool AreSameGallery(
        IReadOnlyList<ArtistPreviewPhotoItem> first,
        IReadOnlyList<ArtistPreviewPhotoItem> second)
    {
        if (ReferenceEquals(first, second))
        {
            return true;
        }

        if (first.Count != second.Count)
        {
            return false;
        }

        for (var i = 0; i < first.Count; i++)
        {
            if (!string.Equals(first[i].SourcePageUrl, second[i].SourcePageUrl, StringComparison.OrdinalIgnoreCase)
                || !ReferenceEquals(first[i].Preview, second[i].Preview))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SharesAnySourceUrl(
        IReadOnlyList<ArtistPreviewPhotoItem> first,
        IReadOnlyList<ArtistPreviewPhotoItem> second)
    {
        if (first.Count == 0 || second.Count == 0)
        {
            return false;
        }

        var urls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < first.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(first[i].SourcePageUrl))
            {
                urls.Add(first[i].SourcePageUrl);
            }
        }

        if (urls.Count == 0)
        {
            return false;
        }

        for (var i = 0; i < second.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(second[i].SourcePageUrl)
                && urls.Contains(second[i].SourcePageUrl))
            {
                return true;
            }
        }

        return false;
    }

    protected override void OnGlassAppearanceChanged(bool immediate)
    {
        ApplyTint(_lastTintSource, immediate);
    }

    protected override void OnGlassWindowClosed()
    {
        CancelPendingUpgrade();
        _largeCache.Clear();
    }

    private void CancelPendingUpgrade()
    {
        _upgradeCts?.Cancel();
        _upgradeCts?.Dispose();
        _upgradeCts = null;
    }

    private void ApplyGlassOverlayOpacities(int transparency)
    {
        BlurredPhotoImage.Opacity = GlassTransparency.ScaleBackdropOpacity(0.18, transparency);
        CardGlowOverlay.Opacity = GlassTransparency.ScaleGlowOpacity(0.36, transparency);
        CardGlossOverlay.Opacity = GlassTransparency.ScaleGlossOpacity(0.32, transparency);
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

        const double thumbSize = 50;
        for (var i = 0; i < _photos.Count; i++)
        {
            var index = i;
            var image = new Image
            {
                Source = _photos[i].Preview,
                Stretch = Stretch.UniformToFill,
                Width = thumbSize,
                Height = thumbSize,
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
                Width = thumbSize,
                Height = thumbSize,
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

        CounterText.Text = _photos.Count > 1 ? Loc.Get("PhotoPosition", index + 1, _photos.Count) : string.Empty;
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
        CancelPendingUpgrade();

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
            if (cts.IsCancellationRequested
                || !ReferenceEquals(_upgradeCts, cts)
                || IsClosed
                || _currentIndex != index)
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
        SourceLinkBlock.Inlines.Add(CreateExternalHyperlink(Loc.Get("OpenOnWikimediaCommons"), uri.AbsoluteUri));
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

    private void ApplyTint(BitmapSource? source, bool immediate = false)
    {
        _lastTintSource = source;
        var tint = ExtractDominantTint(source) ?? DefaultGlassTint;
        var transparency = EffectiveGlassTransparency;
        ApplyGlassOverlayOpacities(transparency);
        AnimateColor(CardTopStop, WithAlpha(Blend(tint, Colors.White, 0.16), GlassTransparency.ScaleBackingAlpha(0xC2, transparency)), immediate);
        AnimateColor(CardUpperStop, WithAlpha(Blend(tint, Colors.Black, 0.12), GlassTransparency.ScaleBackingAlpha(0xBC, transparency)), immediate);
        AnimateColor(CardLowerStop, WithAlpha(Blend(tint, Colors.Black, 0.48), GlassTransparency.ScaleBackingAlpha(0xCC, transparency)), immediate);
        AnimateColor(CardBottomStop, WithAlpha(Blend(tint, Colors.Black, 0.70), GlassTransparency.ScaleBackingAlpha(0xD8, transparency)), immediate);
        AnimateColor(GlowStop, WithAlpha(Blend(tint, Colors.White, 0.56), GlassTransparency.ScaleGlowAlpha(0x70, transparency)), immediate);
        AnimateBrushColor(RootCard.BorderBrush, WithAlpha(Blend(tint, Colors.White, 0.62), GlassTransparency.ScaleBorderAlpha(0xA5, transparency)), immediate);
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

    private void PhotoStageHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyRoundedClip(sender, e, 7);
    }
}
