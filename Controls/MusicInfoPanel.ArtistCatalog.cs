using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Controls;

public partial class MusicInfoPanel
{
    private const int MaxArtistCatalogCacheEntries = 24;
    private const int MaxAlbumThumbnailCacheEntries = 80;
    private const int AlbumThumbnailDecodeSize = 200;
    private const int ArtistGalleryMaxItems = 10;
    private const int ArtistAlbumGalleryColumns = 5;

    private static readonly SolidColorBrush SongRowHoverBrush = CreateFrozenBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
    private static readonly LinearGradientBrush AlbumTileSheenBrush = CreateFrozenLinearGradient(
        new Point(0, 0),
        new Point(0, 1),
        (Color.FromArgb(0x52, 0xFF, 0xFF, 0xFF), 0.0),
        (Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1.0));
    private static readonly BitmapSource? AlbumPlaceholderSource = TryLoadAlbumPlaceholderImage();
    private static readonly ImageSource? AlbumPlaceholderGrayscaleSource = LoadingVeilAssets.CreateGrayscale(AlbumPlaceholderSource);

    private readonly Dictionary<string, ArtistCatalogInfo?> _artistCatalogCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _artistCatalogCacheOrder = new();
    private readonly Dictionary<string, BitmapSource> _albumThumbCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _albumThumbCacheOrder = new();

    private ItunesCoverArtService? _itunesCoverArtService;
    private CancellationTokenSource? _artistCatalogCts;
    private CancellationTokenSource? _artistAlbumThumbsCts;
    private int _artistCatalogGeneration;
    private int _artistAlbumThumbsGeneration;
    private string _artistCatalogInFlightKey = string.Empty;
    private string _artistCatalogCurrentKey = string.Empty;
    private string _artistCatalogCurrentName = string.Empty;
    private string _artistCatalogFailureKey = string.Empty;
    private LoadingStatusIcon _artistCatalogFailureIcon = LoadingStatusIcon.None;
    private ArtistAlbumSortOrder _artistAlbumSortOrder = ArtistAlbumSortOrder.Popular;
    private StackPanel? _artistTopSongsSlot;
    private StackPanel? _artistAlbumsSlot;

    private void CancelArtistCatalogLookups()
    {
        _artistCatalogCts?.Cancel();
        _artistAlbumThumbsCts?.Cancel();
        _artistCatalogGeneration++;
        _artistAlbumThumbsGeneration++;
        _artistCatalogInFlightKey = string.Empty;
    }

    private void ResetArtistCatalogSlots()
    {
        CancelArtistCatalogLookups();
        _artistCatalogCurrentKey = string.Empty;
        _artistCatalogCurrentName = string.Empty;
        _artistCatalogFailureKey = string.Empty;
        _artistCatalogFailureIcon = LoadingStatusIcon.None;
        _artistAlbumSortOrder = ArtistAlbumSortOrder.Popular;
        _artistTopSongsSlot = null;
        _artistAlbumsSlot = null;
    }

    private void DisposeArtistCatalogResources()
    {
        CancelArtistCatalogLookups();
        _artistCatalogCts?.Dispose();
        _artistAlbumThumbsCts?.Dispose();
        _artistCatalogCts = null;
        _artistAlbumThumbsCts = null;
        _artistCatalogCache.Clear();
        _artistCatalogCacheOrder.Clear();
        _albumThumbCache.Clear();
        _albumThumbCacheOrder.Clear();
        _artistTopSongsSlot = null;
        _artistAlbumsSlot = null;
    }

    private async Task LoadArtistCatalogAsync(
        string cacheKey,
        string artistName,
        MusicBrainzArtistInfo? artistInfo,
        int trackGeneration,
        bool force = false)
    {
        var itunesService = _itunesCoverArtService;
        if (!_isActive || itunesService is null || string.IsNullOrWhiteSpace(artistName))
        {
            return;
        }

        cacheKey = cacheKey.Trim();
        artistName = artistName.Trim();
        _artistCatalogCurrentKey = cacheKey;
        _artistCatalogCurrentName = artistName;

        if (!force && _artistCatalogCache.ContainsKey(cacheKey))
        {
            if (string.Equals(_artistCatalogFailureKey, cacheKey, StringComparison.OrdinalIgnoreCase))
            {
                _artistCatalogFailureKey = string.Empty;
                _artistCatalogFailureIcon = LoadingStatusIcon.None;
            }

            RenderArtistCatalogSlots(cacheKey, artistInfo);
            return;
        }

        if (!force
            && string.Equals(_artistCatalogInFlightKey, cacheKey, StringComparison.OrdinalIgnoreCase)
            && _artistCatalogCts is { IsCancellationRequested: false })
        {
            return;
        }

        _artistCatalogCts?.Cancel();
        _artistCatalogCts?.Dispose();
        var cts = new CancellationTokenSource();
        _artistCatalogCts = cts;
        var generation = ++_artistCatalogGeneration;
        _artistCatalogInFlightKey = cacheKey;
        if (string.Equals(_artistCatalogFailureKey, cacheKey, StringComparison.OrdinalIgnoreCase))
        {
            _artistCatalogFailureKey = string.Empty;
            _artistCatalogFailureIcon = LoadingStatusIcon.None;
        }

        RenderArtistCatalogSlots(cacheKey, artistInfo);

        bool IsStillCurrent() =>
            _isActive
            && !cts.IsCancellationRequested
            && ReferenceEquals(_artistCatalogCts, cts)
            && generation == _artistCatalogGeneration
            && trackGeneration == _trackLookupGeneration
            && string.Equals(_artistCatalogCurrentKey, cacheKey, StringComparison.OrdinalIgnoreCase);

        try
        {
            var result = await itunesService.FetchArtistCatalogWithOutcomeAsync(artistName, cts.Token);
            if (!IsStillCurrent())
            {
                return;
            }

            if (result.FailureIcon != LoadingStatusIcon.None)
            {
                _artistCatalogFailureKey = cacheKey;
                _artistCatalogFailureIcon = result.FailureIcon;
            }
            else
            {
                _artistCatalogFailureKey = string.Empty;
                _artistCatalogFailureIcon = LoadingStatusIcon.None;
                CacheArtistCatalog(cacheKey, result.Value);
            }

            RenderArtistCatalogSlots(cacheKey, artistInfo);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!IsStillCurrent())
            {
                return;
            }

            _artistCatalogFailureKey = cacheKey;
            _artistCatalogFailureIcon = LoadingFailureClassifier.ClassifyException(ex);
            RenderArtistCatalogSlots(cacheKey, artistInfo);
        }
        finally
        {
            if (ReferenceEquals(_artistCatalogCts, cts))
            {
                _artistCatalogInFlightKey = string.Empty;
                if (IsStillCurrent() && !_artistCatalogCache.ContainsKey(cacheKey))
                {
                    RenderArtistCatalogSlots(cacheKey, artistInfo);
                }
            }
        }
    }

    private void RenderArtistCatalogSlots(string cacheKey, MusicBrainzArtistInfo? artistInfo)
    {
        _artistCatalogCurrentKey = cacheKey.Trim();
        _artistCatalogCache.TryGetValue(_artistCatalogCurrentKey, out var catalog);
        var isLoading = string.Equals(_artistCatalogInFlightKey, _artistCatalogCurrentKey, StringComparison.OrdinalIgnoreCase)
                        && _artistCatalogCts is { IsCancellationRequested: false };
        var failureIcon = !isLoading
                          && string.Equals(_artistCatalogFailureKey, _artistCatalogCurrentKey, StringComparison.OrdinalIgnoreCase)
            ? _artistCatalogFailureIcon
            : LoadingStatusIcon.None;

        RenderArtistTopSongsSlot(_artistCatalogCurrentKey, artistInfo, catalog, isLoading, failureIcon);
        RenderArtistAlbumsSlot(_artistCatalogCurrentKey, artistInfo, catalog, isLoading, failureIcon);
    }

    private void RenderArtistTopSongsSlot(
        string cacheKey,
        MusicBrainzArtistInfo? artistInfo,
        ArtistCatalogInfo? catalog,
        bool isLoading,
        LoadingStatusIcon failureIcon)
    {
        if (_artistTopSongsSlot is null)
        {
            return;
        }

        _artistTopSongsSlot.Children.Clear();
        var songs = catalog?.TopSongs;
        if (songs is not { Count: > 0 })
        {
            if (isLoading)
            {
                AddSection(_artistTopSongsSlot, Loc.Get("TopSongs"));
                _artistTopSongsSlot.Children.Add(BusyWheelImage.CreateLoadingCard(Loc.Get("LoadingPopularSongs")));
            }
            else if (failureIcon != LoadingStatusIcon.None)
            {
                AddSection(_artistTopSongsSlot, Loc.Get("TopSongs"));
                AddArtistCatalogStatusCard(
                    _artistTopSongsSlot,
                    failureIcon == LoadingStatusIcon.Warning
                        ? Loc.Get("PopularSongsArentAvailableRightNow")
                        : Loc.Get("CouldntLoadPopularSongsRightNow"),
                    failureIcon,
                    cacheKey,
                    artistInfo);
            }

            return;
        }

        AddSection(_artistTopSongsSlot, Loc.Get("TopSongs"));
        for (var i = 0; i < Math.Min(songs.Count, ArtistGalleryMaxItems); i++)
        {
            AddArtistTopSongRow(_artistTopSongsSlot, i + 1, songs[i]);
        }
    }

    private static void AddArtistTopSongRow(Panel panel, int rank, ArtistTopSongItem song)
    {
        var row = new Grid
        {
            MinHeight = 25,
            Margin = new Thickness(0, 0, 0, 2)
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var rowHost = new Border
        {
            Padding = new Thickness(2, 3, 6, 3),
            CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
            Child = row
        };

        var rankBlock = new TextBlock
        {
            Margin = new Thickness(0, 0, 8, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = LabelTextBrush,
            FontSize = 11.5,
            Text = rank.ToString()
        };
        row.Children.Add(rankBlock);

        var titleBlock = new MarqueeText
        {
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = PrimaryTextBrush,
            FontSize = 12.5,
            Text = song.Title
        };
        Grid.SetColumn(titleBlock, 1);
        row.Children.Add(titleBlock);

        var durationText = FormatDuration(song.Duration);
        if (durationText.Length > 0)
        {
            var durationBlock = new TextBlock
            {
                Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = TrackDurationBrush,
                FontSize = 11.5,
                Text = durationText
            };
            Grid.SetColumn(durationBlock, 2);
            row.Children.Add(durationBlock);
        }

        if (MusicInfoLinks.TryNormalizeExternalUri(song.Url, out var uri))
        {
            rowHost.Cursor = Cursors.Hand;
            rowHost.ToolTip = string.IsNullOrWhiteSpace(song.Album)
                ? song.Title
                : $"{song.Title} · {song.Album}";
            rowHost.MouseEnter += (_, _) =>
            {
                rowHost.Background = SongRowHoverBrush;
                titleBlock.Foreground = LinkBrush;
            };
            rowHost.MouseLeave += (_, _) =>
            {
                rowHost.Background = Brushes.Transparent;
                titleBlock.Foreground = PrimaryTextBrush;
            };
            rowHost.MouseLeftButtonDown += (_, e) => e.Handled = true;
            rowHost.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                MusicInfoLinks.TryOpenExternalUrl(uri.AbsoluteUri);
            };
        }
        else if (!string.IsNullOrWhiteSpace(song.Album))
        {
            rowHost.ToolTip = song.Album;
        }

        panel.Children.Add(rowHost);
    }

    private void RenderArtistAlbumsSlot(
        string cacheKey,
        MusicBrainzArtistInfo? artistInfo,
        ArtistCatalogInfo? catalog,
        bool isLoading,
        LoadingStatusIcon failureIcon = LoadingStatusIcon.None)
    {
        if (_artistAlbumsSlot is null)
        {
            return;
        }

        _artistAlbumsSlot.Children.Clear();
        _artistAlbumThumbsCts?.Cancel();
        _artistAlbumThumbsGeneration++;

        var albums = ItunesCoverArtService.MergeAndSortArtistAlbums(
            catalog?.Albums,
            artistInfo?.ReleaseGroups,
            _artistAlbumSortOrder,
            ArtistGalleryMaxItems);

        if (albums.Count == 0)
        {
            if (isLoading)
            {
                AddSection(_artistAlbumsSlot, Loc.Get("Albums"));
                _artistAlbumsSlot.Children.Add(BusyWheelImage.CreateLoadingCard(Loc.Get("LoadingAlbums")));
            }
            else if (failureIcon != LoadingStatusIcon.None)
            {
                AddSection(_artistAlbumsSlot, Loc.Get("Albums"));
                AddArtistCatalogStatusCard(
                    _artistAlbumsSlot,
                    failureIcon == LoadingStatusIcon.Warning
                        ? Loc.Get("AlbumsArentAvailableRightNow")
                        : Loc.Get("CouldntLoadAlbumsRightNow"),
                    failureIcon,
                    cacheKey,
                    artistInfo);
            }

            return;
        }

        AddAlbumsHeaderWithSortSwitcher(_artistAlbumsSlot, cacheKey, artistInfo);

        var gallery = new UniformGrid
        {
            Columns = ArtistAlbumGalleryColumns,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(-4, 4, -4, 4)
        };
        var pendingDownloads = new List<(string Url, Image TargetImage, ImageLoadingVeil Veil)>();

        foreach (var album in albums)
        {
            var tile = CreateArtistAlbumTile(album, pendingDownloads);
            gallery.Children.Add(tile);
        }

        _artistAlbumsSlot.Children.Add(gallery);

        if (pendingDownloads.Count > 0)
        {
            _ = LoadAlbumGalleryThumbnailsAsync(pendingDownloads, _trackLookupGeneration);
        }
    }

    private void AddArtistCatalogStatusCard(
        Panel panel,
        string message,
        LoadingStatusIcon statusIcon,
        string cacheKey,
        MusicBrainzArtistInfo? artistInfo)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconSource = LoadingVeilAssets.GetStatusIcon(statusIcon);
        if (iconSource is not null)
        {
            var iconImage = new Image
            {
                Width = 16,
                Height = 16,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.None,
                Source = iconSource,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(iconImage, BitmapScalingMode.NearestNeighbor);
            Grid.SetColumn(iconImage, 0);
            row.Children.Add(iconImage);
        }

        var messageBlock = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = PrimaryTextBrush,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Text = message
        };
        Grid.SetColumn(messageBlock, 1);
        row.Children.Add(messageBlock);

        var retryLinkHost = new TextBlock
        {
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12
        };
        var retryLink = new Hyperlink(new Run(Loc.Get("TryAgain")))
        {
            Foreground = LinkBrush,
            TextDecorations = null,
            Cursor = Cursors.Hand
        };
        retryLink.MouseEnter += (_, _) =>
        {
            retryLink.Foreground = Brushes.White;
            retryLink.TextDecorations = TextDecorations.Underline;
        };
        retryLink.MouseLeave += (_, _) =>
        {
            retryLink.Foreground = LinkBrush;
            retryLink.TextDecorations = null;
        };
        retryLink.Click += (_, _) =>
        {
            var retryArtist = !string.IsNullOrWhiteSpace(artistInfo?.Name)
                ? artistInfo.Name
                : _artistCatalogCurrentName;
            if (!string.IsNullOrWhiteSpace(retryArtist))
            {
                _ = LoadArtistCatalogAsync(cacheKey, retryArtist, artistInfo, _trackLookupGeneration, force: true);
            }
        };
        retryLinkHost.MouseLeftButtonDown += (_, e) => e.Handled = true;
        retryLinkHost.Inlines.Add(retryLink);
        Grid.SetColumn(retryLinkHost, 2);
        row.Children.Add(retryLinkHost);

        panel.Children.Add(new Border
        {
            Margin = new Thickness(0, 1, 0, 8),
            Padding = new Thickness(12, 11, 12, 11),
            CornerRadius = new CornerRadius(7),
            Background = GlobeStatusCardBackgroundBrush,
            BorderBrush = GlobeStatusCardBorderBrush,
            BorderThickness = new Thickness(1),
            Child = row
        });
    }

    private void AddAlbumsHeaderWithSortSwitcher(
        Panel panel,
        string cacheKey,
        MusicBrainzArtistInfo? artistInfo)
    {
        var container = new StackPanel
        {
            Margin = panel.Children.Count == 0 ? new Thickness(0, 0, 0, 8) : new Thickness(0, 14, 0, 8)
        };

        var headerRow = new Grid();
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        headerRow.Children.Add(new TextBlock
        {
            FontSize = 16.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            Effect = SectionHeaderShadow,
            VerticalAlignment = VerticalAlignment.Center,
            Text = Loc.Get("Albums")
        });

        var switcher = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        switcher.Children.Add(CreateAlbumSortLink(Loc.Get("MostPopular"), ArtistAlbumSortOrder.Popular, cacheKey, artistInfo, isFirst: true));
        switcher.Children.Add(CreateAlbumSortLink(Loc.Get("MostRecent"), ArtistAlbumSortOrder.Recent, cacheKey, artistInfo, isFirst: false));
        switcher.Children.Add(CreateAlbumSortLink(Loc.Get("Oldest"), ArtistAlbumSortOrder.Oldest, cacheKey, artistInfo, isFirst: false));

        Grid.SetColumn(switcher, 1);
        headerRow.Children.Add(switcher);
        container.Children.Add(headerRow);

        container.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(0, 4, 0, 0),
            Background = SectionDividerBrush,
            IsHitTestVisible = false
        });
        panel.Children.Add(container);
    }

    private Border CreateAlbumSortLink(
        string label,
        ArtistAlbumSortOrder order,
        string cacheKey,
        MusicBrainzArtistInfo? artistInfo,
        bool isFirst)
    {
        var isSelected = _artistAlbumSortOrder == order;
        var text = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = isSelected ? Brushes.White : SecondaryTextBrush,
            Text = label
        };
        var linkHost = new Border
        {
            Margin = new Thickness(isFirst ? 0 : 12, 0, 0, 0),
            Padding = new Thickness(0, 2, 0, 2),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = isSelected ? Cursors.Arrow : Cursors.Hand,
            Child = text
        };

        if (!isSelected)
        {
            linkHost.MouseEnter += (_, _) =>
            {
                text.Foreground = Brushes.White;
                text.TextDecorations = TextDecorations.Underline;
            };
            linkHost.MouseLeave += (_, _) =>
            {
                text.Foreground = SecondaryTextBrush;
                text.TextDecorations = null;
            };
            linkHost.MouseLeftButtonDown += (_, e) => e.Handled = true;
            linkHost.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (_artistAlbumSortOrder == order)
                {
                    return;
                }

                _artistAlbumSortOrder = order;
                _artistCatalogCache.TryGetValue(cacheKey, out var catalog);
                RenderArtistAlbumsSlot(cacheKey, artistInfo, catalog, isLoading: false);
            };
        }
        else
        {
            linkHost.MouseLeftButtonDown += (_, e) => e.Handled = true;
        }

        return linkHost;
    }

    private FrameworkElement CreateArtistAlbumTile(
        ArtistAlbumGalleryItem album,
        List<(string Url, Image TargetImage, ImageLoadingVeil Veil)> pendingDownloads)
    {
        var tile = new StackPanel
        {
            Margin = new Thickness(4, 0, 4, 12),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = Brushes.Transparent
        };

        var coverFrame = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Height = 112,
            CornerRadius = new CornerRadius(6),
            Background = StatCardBackgroundBrush,
            BorderBrush = ChipBorderBrush,
            BorderThickness = new Thickness(1)
        };
        coverFrame.SizeChanged += (_, _) =>
        {
            if (coverFrame.ActualWidth > 0 && Math.Abs(coverFrame.Height - coverFrame.ActualWidth) > 0.5)
            {
                coverFrame.Height = coverFrame.ActualWidth;
            }
        };

        var coverGrid = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        coverGrid.SizeChanged += (_, _) =>
        {
            if (coverGrid.ActualWidth > 0 && coverGrid.ActualHeight > 0)
            {
                coverGrid.Clip = CreateFrozenRoundedClip(coverGrid.ActualWidth, coverGrid.ActualHeight, 5);
            }
        };

        if (AlbumPlaceholderSource is not null)
        {
            var placeholder = new Image
            {
                Source = AlbumPlaceholderSource,
                Stretch = Stretch.UniformToFill,
                Opacity = 0.82,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(placeholder, BitmapScalingMode.HighQuality);
            coverGrid.Children.Add(placeholder);
        }

        var coverImage = new Image
        {
            Stretch = Stretch.UniformToFill,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(coverImage, BitmapScalingMode.HighQuality);

        ImageLoadingVeil? loadingVeil = null;
        if (!string.IsNullOrWhiteSpace(album.ArtworkUrl))
        {
            if (_albumThumbCache.TryGetValue(album.ArtworkUrl, out var cachedBitmap))
            {
                coverImage.Source = cachedBitmap;
                coverImage.Opacity = 1;
            }
            else if (_itunesCoverArtService is not null)
            {
                coverImage.Opacity = 0;
                loadingVeil = new ImageLoadingVeil(AlbumPlaceholderGrayscaleSource, spinnerSize: 26);
                pendingDownloads.Add((album.ArtworkUrl, coverImage, loadingVeil));
            }
            else
            {
                coverImage.Opacity = 0;
            }
        }
        else
        {
            coverImage.Opacity = 0;
        }

        coverGrid.Children.Add(coverImage);
        if (loadingVeil is not null)
        {
            coverGrid.Children.Add(loadingVeil);
        }

        coverGrid.Children.Add(new Border
        {
            Height = 34,
            VerticalAlignment = VerticalAlignment.Top,
            Background = AlbumTileSheenBrush,
            IsHitTestVisible = false
        });
        coverFrame.Child = coverGrid;
        tile.Children.Add(coverFrame);

        var titleText = new MarqueeText
        {
            Margin = new Thickness(1, 5, 1, 0),
            Foreground = PrimaryTextBrush,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Text = album.Title
        };
        tile.Children.Add(titleText);

        tile.Children.Add(new TextBlock
        {
            Margin = new Thickness(1, 1, 1, 0),
            Foreground = SecondaryTextBrush,
            FontSize = 10.5,
            Text = string.IsNullOrWhiteSpace(album.Year) ? "—" : album.Year
        });

        var hasValidLink = MusicInfoLinks.TryNormalizeExternalUri(album.Url, out var uri);
        var tooltipText = string.IsNullOrWhiteSpace(album.Year)
            ? album.Title
            : $"{album.Title} ({album.Year})";
        tile.ToolTip = tooltipText;

        if (hasValidLink)
        {
            tile.Cursor = Cursors.Hand;
            tile.MouseEnter += (_, _) =>
            {
                coverFrame.BorderBrush = Brushes.White;
                titleText.Foreground = LinkBrush;
            };
            tile.MouseLeave += (_, _) =>
            {
                coverFrame.BorderBrush = ChipBorderBrush;
                titleText.Foreground = PrimaryTextBrush;
            };
            tile.MouseLeftButtonDown += (_, e) => e.Handled = true;
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                MusicInfoLinks.TryOpenExternalUrl(uri.AbsoluteUri);
            };
        }

        return tile;
    }

    private async Task LoadAlbumGalleryThumbnailsAsync(
        IReadOnlyList<(string Url, Image TargetImage, ImageLoadingVeil Veil)> items,
        int trackGeneration)
    {
        var itunesService = _itunesCoverArtService;
        if (!_isActive || itunesService is null || items.Count == 0)
        {
            foreach (var item in items)
            {
                item.Veil.Reveal(animate: false);
            }

            return;
        }

        _artistAlbumThumbsCts?.Cancel();
        _artistAlbumThumbsCts?.Dispose();
        var cts = new CancellationTokenSource();
        _artistAlbumThumbsCts = cts;
        var generation = ++_artistAlbumThumbsGeneration;

        bool IsStillCurrent() =>
            _isActive
            && !cts.IsCancellationRequested
            && ReferenceEquals(_artistAlbumThumbsCts, cts)
            && generation == _artistAlbumThumbsGeneration
            && trackGeneration == _trackLookupGeneration;

        using var concurrency = new SemaphoreSlim(4, 4);
        var tasks = items.Select(async item =>
        {
            await concurrency.WaitAsync(cts.Token);
            try
            {
                if (!IsStillCurrent())
                {
                    return;
                }

                BitmapSource? decoded = null;
                var failureIcon = LoadingStatusIcon.None;
                try
                {
                    var fetchResult = await itunesService.DownloadThumbnailWithOutcomeAsync(item.Url, cts.Token);
                    if (fetchResult.Value is { Length: > 0 } && IsStillCurrent())
                    {
                        decoded = await Task.Run(() => DecodeAlbumThumbnail(fetchResult.Value), cts.Token);
                        if (decoded is null)
                        {
                            failureIcon = LoadingStatusIcon.Error;
                        }
                    }
                    else if (fetchResult.FailureIcon != LoadingStatusIcon.None)
                    {
                        failureIcon = fetchResult.FailureIcon;
                    }
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested)
                {
                    throw;
                }
                catch (ObjectDisposedException) when (cts.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    decoded = null;
                    failureIcon = LoadingFailureClassifier.ClassifyException(ex);
                }

                if (!IsStillCurrent())
                {
                    return;
                }

                await Dispatcher.InvokeAsync(() =>
                {
                    if (!IsStillCurrent())
                    {
                        return;
                    }

                    if (decoded is not null)
                    {
                        CacheAlbumThumbnail(item.Url, decoded);
                        item.TargetImage.Source = decoded;
                        item.TargetImage.Opacity = 1;
                        item.Veil.Reveal(animate: true);
                    }
                    else if (failureIcon != LoadingStatusIcon.None)
                    {
                        item.Veil.RevealWithFailure(failureIcon, animate: true);
                    }
                    else
                    {
                        item.Veil.Reveal(animate: true);
                    }
                });
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
            }
            catch (ObjectDisposedException) when (cts.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
            }
            finally
            {
                concurrency.Release();
            }
        });

        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
    }

    private static BitmapSource? DecodeAlbumThumbnail(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = AlbumThumbnailDecodeSize;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap.PixelWidth > 0 && bitmap.PixelHeight > 0 ? bitmap : null;
        }
        catch
        {
            return null;
        }
    }

    private void CacheArtistCatalog(string key, ArtistCatalogInfo? catalog)
    {
        if (!_artistCatalogCache.ContainsKey(key))
        {
            _artistCatalogCacheOrder.Enqueue(key);
        }

        _artistCatalogCache[key] = catalog;
        while (_artistCatalogCache.Count > MaxArtistCatalogCacheEntries
               && _artistCatalogCacheOrder.TryDequeue(out var oldest))
        {
            _artistCatalogCache.Remove(oldest);
        }
    }

    private void CacheAlbumThumbnail(string url, BitmapSource bitmap)
    {
        if (!_albumThumbCache.ContainsKey(url))
        {
            _albumThumbCacheOrder.Enqueue(url);
        }

        _albumThumbCache[url] = bitmap;
        while (_albumThumbCache.Count > MaxAlbumThumbnailCacheEntries
               && _albumThumbCacheOrder.TryDequeue(out var oldest))
        {
            _albumThumbCache.Remove(oldest);
        }
    }

    private static BitmapSource? TryLoadAlbumPlaceholderImage()
    {
        try
        {
            var fullPath = Path.Combine(AppContext.BaseDirectory, "Resources", "Images", "unknown.png");
            if (!File.Exists(fullPath))
            {
                return null;
            }

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = AlbumThumbnailDecodeSize;
            bitmap.UriSource = new Uri(fullPath, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
