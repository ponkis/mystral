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

public partial class ArtistPhotoPreviewWindow : Window
{
    private static readonly Color DefaultTint = Color.FromRgb(74, 82, 88);
    private readonly IReadOnlyList<ArtistPreviewPhotoItem> _photos;
    private readonly ArtistArtworkService? _artworkService;
    private readonly ImageArtworkLoader _artworkLoader = new();
    private readonly Dictionary<string, BitmapSource> _largeCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Border> _thumbnailBorders = [];
    private CancellationTokenSource? _upgradeCts;
    private int _currentIndex;

    internal ArtistPhotoPreviewWindow(
        string artistName,
        IReadOnlyList<ArtistPreviewPhotoItem> photos,
        int initialIndex,
        ArtistArtworkService? artworkService)
    {
        InitializeComponent();
        _photos = photos ?? throw new ArgumentNullException(nameof(photos));
        _artworkService = artworkService;
        HeaderTitleText.Text = string.IsNullOrWhiteSpace(artistName) ? "Artist photo" : artistName.Trim();
        Title = HeaderTitleText.Text;

        BuildThumbnailStrip();
        if (_photos.Count > 0)
        {
            ShowPhoto(Math.Clamp(initialIndex, 0, _photos.Count - 1));
        }
    }

    private void BuildThumbnailStrip()
    {
        ThumbnailStripPanel.Children.Clear();
        _thumbnailBorders.Clear();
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
                Width = 58,
                Height = 44
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);

            var border = new Border
            {
                Width = 60,
                Height = 46,
                Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0),
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1.5),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xCF, 0xE2, 0xE8)),
                Background = new SolidColorBrush(Color.FromArgb(0x66, 0x10, 0x16, 0x1A)),
                ClipToBounds = true,
                Cursor = Cursors.Hand,
                Child = image
            };
            border.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                ShowPhoto(index);
            };
            _thumbnailBorders.Add(border);
            ThumbnailStripPanel.Children.Add(border);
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
            Foreground = new SolidColorBrush(Color.FromRgb(164, 224, 248)),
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
            link.Foreground = new SolidColorBrush(Color.FromRgb(164, 224, 248));
            link.TextDecorations = null;
        };
        link.Click += (_, _) => MusicInfoLinks.TryOpenExternalUrl(url);
        return link;
    }

    private void UpdateThumbnailSelection()
    {
        for (var i = 0; i < _thumbnailBorders.Count; i++)
        {
            var isSelected = i == _currentIndex;
            _thumbnailBorders[i].BorderBrush = isSelected
                ? Brushes.White
                : new SolidColorBrush(Color.FromArgb(0x66, 0xCF, 0xE2, 0xE8));
            _thumbnailBorders[i].Opacity = isSelected ? 1.0 : 0.72;
        }
    }

    private void ApplyTint(BitmapSource? source)
    {
        var tint = ExtractDominantTint(source) ?? DefaultTint;
        CardTopStop.Color = WithAlpha(Blend(tint, Colors.White, 0.16), 0xC2);
        CardUpperStop.Color = WithAlpha(Blend(tint, Colors.Black, 0.12), 0xBC);
        CardLowerStop.Color = WithAlpha(Blend(tint, Colors.Black, 0.48), 0xCC);
        CardBottomStop.Color = WithAlpha(Blend(tint, Colors.Black, 0.70), 0xD8);
        GlowStop.Color = WithAlpha(Blend(tint, Colors.White, 0.56), 0x70);
        RootCard.BorderBrush = new SolidColorBrush(WithAlpha(Blend(tint, Colors.White, 0.62), 0xA5));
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
        if (sender is not FrameworkElement element || e.NewSize.Width <= 0 || e.NewSize.Height <= 0)
        {
            return;
        }

        var geometry = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 9, 9);
        geometry.Freeze();
        element.Clip = geometry;
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _upgradeCts?.Cancel();
        _upgradeCts?.Dispose();
        _upgradeCts = null;
        _largeCache.Clear();
    }
}
