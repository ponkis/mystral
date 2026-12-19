using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Mystral.Models;
using Mystral.Services;
using Mystral.Views;

namespace Mystral.Controls;

public partial class MusicInfoPanel
{
    private static readonly SolidColorBrush LinkBrush = CreateFrozenBrush(Color.FromRgb(164, 224, 248));
    private static readonly SolidColorBrush PrimaryTextBrush = CreateFrozenBrush(Color.FromRgb(235, 241, 239));
    private static readonly SolidColorBrush SecondaryTextBrush = CreateFrozenBrush(Color.FromRgb(184, 199, 203));
    private static readonly SolidColorBrush LabelTextBrush = CreateFrozenBrush(Color.FromRgb(157, 177, 182));
    private static readonly SolidColorBrush ChipBackgroundBrush = CreateFrozenBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush ChipHoverBrush = CreateFrozenBrush(Color.FromArgb(0x46, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush ChipBorderBrush = CreateFrozenBrush(Color.FromArgb(0x4C, 0xCF, 0xE2, 0xE8));
    private static readonly SolidColorBrush SectionDividerBrush = CreateFrozenBrush(Color.FromArgb(0x32, 0xCF, 0xE2, 0xE8));
    private static readonly SolidColorBrush StatCardBackgroundBrush = CreateFrozenBrush(Color.FromArgb(0x24, 0x0A, 0x12, 0x16));

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static readonly SolidColorBrush TrackNumberBrush = CreateFrozenBrush(Color.FromRgb(183, 197, 200));
    private static readonly SolidColorBrush TrackTitleBrush = CreateFrozenBrush(Color.FromRgb(239, 244, 242));
    private static readonly SolidColorBrush TrackArtistBrush = CreateFrozenBrush(Color.FromRgb(183, 198, 201));
    private static readonly SolidColorBrush TrackDurationBrush = CreateFrozenBrush(Color.FromRgb(190, 203, 205));
    private static readonly DropShadowEffect SectionHeaderShadow = CreateFrozenDropShadow(2, 1, 0.42);
    private static readonly DropShadowEffect FlagShadow = CreateFrozenDropShadow(4, 1, 0.50, 270);
    private static readonly LinearGradientBrush FlagLowerShadeBrush = CreateFrozenLinearGradient(
        new Point(0, 0),
        new Point(0, 1),
        (Color.FromArgb(0, 0, 0, 0), 0.45),
        (Color.FromArgb(70, 0, 0, 0), 1.0));
    private static readonly LinearGradientBrush FlagHighlightBrush = CreateFrozenLinearGradient(
        new Point(0, 0),
        new Point(0, 1),
        (Color.FromArgb(170, 255, 255, 255), 0.0),
        (Color.FromArgb(70, 255, 255, 255), 0.48),
        (Color.FromArgb(0, 255, 255, 255), 0.5),
        (Color.FromArgb(0, 255, 255, 255), 0.82),
        (Color.FromArgb(40, 255, 255, 255), 1.0));
    private static readonly LinearGradientBrush FlagBevelBrush = CreateFrozenLinearGradient(
        new Point(0, 0),
        new Point(0, 1),
        (Color.FromArgb(150, 255, 255, 255), 0.0),
        (Color.FromArgb(120, 0, 0, 0), 1.0));
    private static readonly Dictionary<string, BitmapSource> FlagBitmapCache = new(StringComparer.OrdinalIgnoreCase);

    private static DropShadowEffect CreateFrozenDropShadow(
        double blurRadius,
        double shadowDepth,
        double opacity,
        double direction = 315)
    {
        var effect = new DropShadowEffect
        {
            BlurRadius = blurRadius,
            ShadowDepth = shadowDepth,
            Direction = direction,
            Opacity = opacity,
            Color = Colors.Black
        };
        effect.Freeze();
        return effect;
    }

    private static LinearGradientBrush CreateFrozenLinearGradient(
        Point start,
        Point end,
        params (Color Color, double Offset)[] stops)
    {
        var collection = new GradientStopCollection(stops.Length);
        foreach (var (color, offset) in stops)
        {
            collection.Add(new GradientStop(color, offset));
        }

        var brush = new LinearGradientBrush(collection, start, end);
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

    private void PopulateTrackDetails(MusicBrainzTrackInfo info)
    {
        var scrollOffset = TrackScrollViewer.VerticalOffset;
        TrackDetailsPanel.Children.Clear();

        var details = _trackDetails is not null
                      && string.Equals(_trackDetails.RecordingId, info.RecordingId, StringComparison.OrdinalIgnoreCase)
            ? _trackDetails
            : null;
        var summary = _trackSummary;
        var lastFm = _trackLastFm;

        AddSection(TrackDetailsPanel, Loc.Get("Track"));
        AddLinkedDetail(
            TrackDetailsPanel,
            Loc.Get("Title"),
            info.Title,
            MusicBrainzService.BuildRecordingUrl(info.RecordingId),
            Loc.Get("OpenTrackOnMusicBrainz"),
            prominent: true);
        AddArtistCreditsDetail(TrackDetailsPanel, Loc.Get("Artist"), info.ArtistCredits, info.Artist, prominent: true);
        AddLinkedDetail(
            TrackDetailsPanel,
            Loc.Get("Album"),
            info.Album,
            MusicBrainzService.BuildReleaseUrl(info.ReleaseId),
            Loc.Get("OpenAlbumOnMusicBrainz"),
            prominent: true);
        AddDetail(TrackDetailsPanel, Loc.Get("FirstReleased"), info.FirstReleaseDate);
        AddDetail(TrackDetailsPanel, Loc.Get("Track"), FormatTrackNumber(info.TrackNumber, info.TrackTotal));
        AddDetail(TrackDetailsPanel, Loc.Get("Length"), FormatDuration(info.Duration));
        AddDetail(TrackDetailsPanel, Loc.Get("Version"), info.Disambiguation);

        var primaryWork = details?.Works.FirstOrDefault();
        if (primaryWork is { Languages.Count: > 0 })
        {
            AddDetail(
                TrackDetailsPanel,
                Loc.Get("Language"),
                JoinValues(primaryWork.Languages.Select(FormatIsoLanguage)));
        }

        if (details?.Rating is { } trackRating)
        {
            AddDetail(TrackDetailsPanel, Loc.Get("Rating"), FormatRating(trackRating));
        }

        // Dynamic globe track-rating & community slot (updated in place without rebuilding the page).
        _globeTrackPage.Slot = new StackPanel();
        TrackDetailsPanel.Children.Add(_globeTrackPage.Slot);
        RefreshGlobeSlot(_globeTrackPage);

        // About / description with inline clickable entity links
        var descriptionEntities = BuildTrackDescriptionEntities(info, details);
        AddAboutSection(
            TrackDetailsPanel,
            summary,
            details?.Annotation,
            lastFm?.Summary,
            lastFm?.Url,
            descriptionEntities);

        // Songwriting & recording credits
        var allCredits = CombineTrackCredits(details);
        if (allCredits.Count > 0)
        {
            AddSection(TrackDetailsPanel, Loc.Get("Credits"));
            AddCreditsRows(TrackDetailsPanel, allCredits);
        }

        // Other releases this recording appears on
        var releases = (details?.Releases is { Count: > 0 } ? details.Releases : info.Releases) ?? [];
        var otherReleases = releases
            .Where(release => !string.Equals(release.ReleaseId, info.ReleaseId, StringComparison.OrdinalIgnoreCase))
            .Take(6)
            .ToArray();
        if (otherReleases.Length > 0)
        {
            AddSection(TrackDetailsPanel, Loc.Get("AlsoAppearsOn"));
            foreach (var release in otherReleases)
            {
                AddReleaseReferenceRow(TrackDetailsPanel, release);
            }
        }

        // Genres & tags as glass chips
        var combinedTags = MergeDistinctStrings(info.Genres, lastFm?.Tags);
        if (combinedTags.Count > 0)
        {
            AddSection(TrackDetailsPanel, Loc.Get("GenresTags"));
            AddTagChips(TrackDetailsPanel, combinedTags);
        }

        // Optional Last.fm stats
        if (lastFm is not null && (lastFm.Listeners > 0 || lastFm.PlayCount > 0 || lastFm.UserPlayCount is > 0))
        {
            AddSection(TrackDetailsPanel, Loc.Get("ListeningStats"));
            AddStatsStrip(TrackDetailsPanel, lastFm.Listeners, lastFm.PlayCount, lastFm.UserPlayCount);
        }

        // Identifiers
        var isrcs = info.Isrcs.Take(2).ToArray();
        var iswcs = primaryWork?.Iswcs.Take(2).ToArray() ?? [];
        if (isrcs.Length > 0 || iswcs.Length > 0)
        {
            AddSection(TrackDetailsPanel, Loc.Get("Identifiers"));
            AddDetail(TrackDetailsPanel, "ISRC", JoinValues(isrcs));
            AddDetail(TrackDetailsPanel, "ISWC", JoinValues(iswcs));
        }

        // Links
        var links = BuildTrackLinks(info, details, summary, lastFm);
        if (links.Count > 0)
        {
            AddSection(TrackDetailsPanel, Loc.Get("Links"));
            AddExternalLinkButtons(TrackDetailsPanel, links);
        }

        RestoreScrollOffset(TrackScrollViewer, scrollOffset);
    }

    private void PopulateArtistDetails(MusicBrainzArtistInfo info, string fullCredit)
    {
        var scrollOffset = ArtistScrollViewer.VerticalOffset;
        ArtistDetailsPanel.Children.Clear();

        _artistSummaryCache.TryGetValue(info.ArtistId, out var summary);
        _artistLastFmCache.TryGetValue(info.ArtistId, out var lastFm);

        AddSection(ArtistDetailsPanel, Loc.Get("Artist"));
        AddLinkedDetail(
            ArtistDetailsPanel,
            Loc.Get("Name"),
            info.Name,
            MusicBrainzService.BuildArtistUrl(info.ArtistId),
            Loc.Get("OpenArtistOnMusicBrainz"),
            prominent: true);

        if (!string.IsNullOrWhiteSpace(fullCredit)
            && !string.Equals(fullCredit.Trim(), info.Name.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            AddArtistCreditsDetail(
                ArtistDetailsPanel,
                Loc.Get("TrackCredit"),
                _trackInfo?.ArtistCredits ?? [],
                fullCredit,
                prominent: false);
        }

        AddDetail(ArtistDetailsPanel, Loc.Get("Profile"), FormatArtistKind(info));
        AddDetail(ArtistDetailsPanel, Loc.Get("KnownFor"), info.Disambiguation);
        AddDetail(ArtistDetailsPanel, Loc.Get("Origin"), FormatArtistOrigin(info));
        AddCountryDetail(ArtistDetailsPanel, Loc.Get("Country"), info.Country);
        AddDetail(
            ArtistDetailsPanel,
            string.Equals(info.Type, "Person", StringComparison.OrdinalIgnoreCase) ? Loc.Get("LifeSpan") : Loc.Get("Active"),
            FormatLifeSpan(info));
        if (info.Rating is { } rating)
        {
            AddDetail(ArtistDetailsPanel, Loc.Get("Rating"), FormatRating(rating));
        }
        AddDetail(ArtistDetailsPanel, Loc.Get("Aliases"), JoinValues(info.Aliases.Take(6)));

        // Dynamic globe artist-rating & community slot (updated in place without rebuilding the page).
        _globeArtistPage.Slot = new StackPanel();
        ArtistDetailsPanel.Children.Add(_globeArtistPage.Slot);
        RefreshGlobeSlot(_globeArtistPage);

        // About / biography with inline clickable album, member, and artist links
        var descriptionEntities = BuildArtistDescriptionEntities(info);
        AddAboutSection(
            ArtistDetailsPanel,
            summary,
            info.Annotation,
            lastFm?.Summary,
            lastFm?.Url,
            descriptionEntities);

        // Photos gallery
        var galleryPhotos = GetAvailableArtistPhotos(info.ArtistId);
        if (galleryPhotos.Count > 0)
        {
            AddSection(
                ArtistDetailsPanel,
                galleryPhotos.Count > 1 ? Loc.Get("Photos", galleryPhotos.Count) : Loc.Get("Photo"));
            AddArtistPhotoGallery(ArtistDetailsPanel, info.Name, galleryPhotos);
        }

        // Band members / associated groups
        var relations = info.ArtistRelations ?? [];
        var members = relations
            .Where(rel => !rel.IsMemberOfTarget && rel.RelationshipType is "member of band" or "founder")
            .ToArray();
        var memberOf = relations
            .Where(rel => rel.IsMemberOfTarget && rel.RelationshipType is "member of band" or "founder")
            .ToArray();
        var collaborations = relations
            .Where(rel => rel.RelationshipType is "subgroup" or "collaboration")
            .ToArray();

        if (members.Length > 0)
        {
            AddSection(ArtistDetailsPanel, Loc.Get("Members"));
            AddArtistRelationRows(ArtistDetailsPanel, members);
        }

        if (memberOf.Length > 0)
        {
            AddSection(ArtistDetailsPanel, Loc.Get("MemberOf"));
            AddArtistRelationRows(ArtistDetailsPanel, memberOf);
        }

        if (collaborations.Length > 0)
        {
            AddSection(ArtistDetailsPanel, Loc.Get("RelatedProjects"));
            AddArtistRelationRows(ArtistDetailsPanel, collaborations);
        }

        // Top songs (10 most popular) & Albums cover gallery (Most popular / Most recent / Oldest)
        _artistTopSongsSlot = new StackPanel();
        ArtistDetailsPanel.Children.Add(_artistTopSongsSlot);

        _artistAlbumsSlot = new StackPanel();
        ArtistDetailsPanel.Children.Add(_artistAlbumsSlot);
        RenderArtistCatalogSlots(info.ArtistId, info);

        // Similar artists (optional Last.fm)
        if (lastFm is { SimilarArtists.Count: > 0 })
        {
            AddSection(ArtistDetailsPanel, Loc.Get("SimilarArtists"));
            AddExternalLinkButtons(
                ArtistDetailsPanel,
                lastFm.SimilarArtists
                    .Where(similar => MusicInfoLinks.TryNormalizeExternalUri(similar.Url, out _))
                    .Select(similar => new MusicBrainzExternalLink(similar.Name, similar.Url, "Similar"))
                    .ToArray());
        }

        // Genres & tags
        var combinedTags = MergeDistinctStrings(info.Genres, lastFm?.Tags);
        if (combinedTags.Count > 0)
        {
            AddSection(ArtistDetailsPanel, Loc.Get("GenresTags"));
            AddTagChips(ArtistDetailsPanel, combinedTags);
        }

        // Optional Last.fm stats
        if (lastFm is not null && (lastFm.Listeners > 0 || lastFm.PlayCount > 0 || lastFm.UserPlayCount is > 0))
        {
            AddSection(ArtistDetailsPanel, Loc.Get("ListeningStats"));
            AddStatsStrip(ArtistDetailsPanel, lastFm.Listeners, lastFm.PlayCount, lastFm.UserPlayCount);
        }

        // Links
        var links = BuildArtistLinks(info, summary, lastFm);
        if (links.Count > 0)
        {
            AddSection(ArtistDetailsPanel, Loc.Get("Links"));
            AddExternalLinkButtons(ArtistDetailsPanel, links);
        }

        UpdateArtistIdentity(info.Name);
        _renderedArtistId = info.ArtistId;
        RestoreScrollOffset(ArtistScrollViewer, scrollOffset);
    }

    private void PopulateAlbumDetails(MusicBrainzAlbumInfo info)
    {
        var scrollOffset = AlbumScrollViewer.VerticalOffset;
        _albumTrackBatchGeneration++;
        AlbumDetailsPanel.Children.Clear();

        AddSection(AlbumDetailsPanel, Loc.Get("Album"));
        AddLinkedDetail(
            AlbumDetailsPanel,
            Loc.Get("Title"),
            info.Title,
            MusicBrainzService.BuildReleaseUrl(info.ReleaseId),
            Loc.Get("OpenAlbumOnMusicBrainz"),
            prominent: true);
        AddArtistCreditsDetail(
            AlbumDetailsPanel,
            Loc.Get("Artist"),
            info.ArtistCredits ?? _trackInfo?.ArtistCredits ?? [],
            info.Artist,
            prominent: true);
        AddDetail(AlbumDetailsPanel, Loc.Get("Type"), FormatReleaseType(info.PrimaryType, info.SecondaryTypes));
        AddDetail(AlbumDetailsPanel, Loc.Get("FirstReleased"), info.FirstReleaseDate);
        if (!string.IsNullOrWhiteSpace(info.ReleaseDate)
            && !string.Equals(info.ReleaseDate, info.FirstReleaseDate, StringComparison.OrdinalIgnoreCase))
        {
            AddDetail(AlbumDetailsPanel, Loc.Get("EditionDate"), info.ReleaseDate);
        }

        AddCountryDetail(AlbumDetailsPanel, Loc.Get("Country"), info.Country);
        AddDetail(AlbumDetailsPanel, Loc.Get("Length"), FormatAlbumTrackSummary(info));
        AddDetail(AlbumDetailsPanel, Loc.Get("Edition"), info.Disambiguation);

        // Dynamic globe album-rating & community slot (updated in place without rebuilding the page).
        _globeAlbumPage.Slot = new StackPanel();
        AlbumDetailsPanel.Children.Add(_globeAlbumPage.Slot);
        RefreshGlobeSlot(_globeAlbumPage);

        // Dynamic enrichment slot for About (updated in place without rebuilding track rows).
        _albumEnrichmentTopSlot = new StackPanel();
        AlbumDetailsPanel.Children.Add(_albumEnrichmentTopSlot);

        // Edition & release details
        var hasReleaseDetails = info.Labels.Count > 0
            || info.Formats.Count > 0
            || !string.IsNullOrWhiteSpace(info.Packaging)
            || !string.IsNullOrWhiteSpace(info.Status)
            || !string.IsNullOrWhiteSpace(info.Barcode);
        if (hasReleaseDetails)
        {
            AddSection(AlbumDetailsPanel, Loc.Get("ReleaseDetails"));
            if (info.Labels.Count > 0)
            {
                AddLabelsDetail(AlbumDetailsPanel, Loc.Get("Label"), info.Labels);
            }

            AddDetail(AlbumDetailsPanel, Loc.Get("Format"), JoinValues(info.Formats));
            AddDetail(AlbumDetailsPanel, Loc.Get("Packaging"), info.Packaging);
            AddDetail(AlbumDetailsPanel, Loc.Get("Status"), info.Status);
            AddDetail(AlbumDetailsPanel, Loc.Get("Barcode"), info.Barcode);
        }

        // Dynamic enrichment slot for Genres & tags + optional Last.fm stats.
        _albumEnrichmentMidSlot = new StackPanel();
        AlbumDetailsPanel.Children.Add(_albumEnrichmentMidSlot);

        // Track list: render the first batch immediately so the viewport fills without stalling,
        // and append any remaining tracks on large releases in background batches.
        if (info.Tracks.Count > 0)
        {
            AddSection(AlbumDetailsPanel, Loc.Get("TrackList"));
            var trackListHost = new StackPanel();
            AlbumDetailsPanel.Children.Add(trackListHost);

            var showMediumHeaders = info.Tracks
                .Select(track => track.MediumPosition)
                .Distinct()
                .Skip(1)
                .Any();
            var currentRecordingId = _trackInfo?.RecordingId;
            var batchGeneration = _albumTrackBatchGeneration;
            const int initialBatchSize = 20;
            const int backgroundBatchSize = 20;
            var currentMedium = -1;

            void AppendRange(int startIndex, int count)
            {
                var endIndex = Math.Min(startIndex + count, info.Tracks.Count);
                for (var i = startIndex; i < endIndex; i++)
                {
                    var track = info.Tracks[i];
                    if (showMediumHeaders && track.MediumPosition != currentMedium)
                    {
                        currentMedium = track.MediumPosition;
                        AddAlbumMediumHeader(trackListHost, track);
                    }

                    var isCurrentTrack = !string.IsNullOrWhiteSpace(currentRecordingId)
                        && string.Equals(
                            track.RecordingId,
                            currentRecordingId,
                            StringComparison.OrdinalIgnoreCase);
                    AddAlbumTrack(trackListHost, track, info.Artist, isCurrentTrack);
                }

                if (endIndex < info.Tracks.Count)
                {
                    Dispatcher.BeginInvoke(
                        System.Windows.Threading.DispatcherPriority.Background,
                        new Action(() =>
                        {
                            if (_isActive && batchGeneration == _albumTrackBatchGeneration)
                            {
                                AppendRange(endIndex, backgroundBatchSize);
                            }
                        }));
                }
            }

            AppendRange(0, initialBatchSize);
        }

        // Dynamic enrichment slot for Links.
        _albumEnrichmentBottomSlot = new StackPanel();
        AlbumDetailsPanel.Children.Add(_albumEnrichmentBottomSlot);

        RefreshAlbumEnrichmentSlots(info);
        _renderedAlbumReleaseId = info.ReleaseId;
        RestoreScrollOffset(AlbumScrollViewer, scrollOffset);
    }

    private void RefreshAlbumEnrichmentSlots(MusicBrainzAlbumInfo info)
    {
        if (_albumEnrichmentTopSlot is null
            || _albumEnrichmentMidSlot is null
            || _albumEnrichmentBottomSlot is null)
        {
            return;
        }

        var summary = _albumSummary;
        var lastFm = _albumLastFm;

        _albumEnrichmentTopSlot.Children.Clear();
        var descriptionEntities = BuildAlbumDescriptionEntities(info);
        AddAboutSection(
            _albumEnrichmentTopSlot,
            summary,
            info.Annotation,
            lastFm?.Summary,
            lastFm?.Url,
            descriptionEntities);

        _albumEnrichmentMidSlot.Children.Clear();
        var combinedTags = MergeDistinctStrings(info.Genres, lastFm?.Tags);
        if (combinedTags.Count > 0)
        {
            AddSection(_albumEnrichmentMidSlot, Loc.Get("GenresTags"));
            AddTagChips(_albumEnrichmentMidSlot, combinedTags);
        }

        if (lastFm is not null && (lastFm.Listeners > 0 || lastFm.PlayCount > 0 || lastFm.UserPlayCount is > 0))
        {
            AddSection(_albumEnrichmentMidSlot, Loc.Get("ListeningStats"));
            AddStatsStrip(_albumEnrichmentMidSlot, lastFm.Listeners, lastFm.PlayCount, lastFm.UserPlayCount);
        }

        _albumEnrichmentBottomSlot.Children.Clear();
        var links = BuildAlbumLinks(info, summary, lastFm);
        if (links.Count > 0)
        {
            AddSection(_albumEnrichmentBottomSlot, Loc.Get("Links"));
            AddExternalLinkButtons(_albumEnrichmentBottomSlot, links);
        }
    }

    private IReadOnlyList<ArtistPreviewPhotoItem> GetAvailableArtistPhotos(string artistId)
    {
        if (string.IsNullOrWhiteSpace(artistId))
        {
            return [];
        }

        if (_artistGalleryCache.TryGetValue(artistId, out var gallery) && gallery.Count > 0)
        {
            return gallery;
        }

        if (_artistPhotoCache.TryGetValue(artistId, out var hero))
        {
            return
            [
                new ArtistPreviewPhotoItem(
                    hero.Artwork,
                    hero.SourcePageUrl,
                    hero.Attribution,
                    hero.LicenseName,
                    hero.LicenseUrl)
            ];
        }

        return [];
    }

    private void AddArtistPhotoGallery(
        Panel panel,
        string artistName,
        IReadOnlyList<ArtistPreviewPhotoItem> photos)
    {
        var grid = new UniformGrid
        {
            Columns = ArtistAlbumGalleryColumns,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(-4, 4, -4, 4)
        };

        for (var i = 0; i < photos.Count; i++)
        {
            var index = i;
            var photo = photos[i];
            var image = new Image
            {
                Source = photo.Preview,
                Stretch = Stretch.UniformToFill,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);

            var imageGrid = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            imageGrid.SizeChanged += (_, _) =>
            {
                if (imageGrid.ActualWidth > 0 && imageGrid.ActualHeight > 0)
                {
                    imageGrid.Clip = CreateFrozenRoundedClip(imageGrid.ActualWidth, imageGrid.ActualHeight, 5);
                }
            };
            imageGrid.Children.Add(image);
            imageGrid.Children.Add(new Border
            {
                Height = 34,
                VerticalAlignment = VerticalAlignment.Top,
                Background = AlbumTileSheenBrush,
                IsHitTestVisible = false
            });

            var tile = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Height = 112,
                Margin = new Thickness(4, 0, 4, 8),
                CornerRadius = new CornerRadius(6),
                Background = StatCardBackgroundBrush,
                BorderBrush = ChipBorderBrush,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Child = imageGrid,
                ToolTip = string.IsNullOrWhiteSpace(photo.Attribution)
                    ? Loc.Get("OpenLargerPreview")
                    : Loc.Get("ClickToOpenLargerPreview", photo.Attribution)
            };
            tile.SizeChanged += (_, _) =>
            {
                if (tile.ActualWidth > 0 && Math.Abs(tile.Height - tile.ActualWidth) > 0.5)
                {
                    tile.Height = tile.ActualWidth;
                }
            };

            tile.MouseEnter += (_, _) => tile.BorderBrush = Brushes.White;
            tile.MouseLeave += (_, _) => tile.BorderBrush = ChipBorderBrush;
            tile.MouseLeftButtonDown += (_, e) => e.Handled = true;
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                OpenArtistPhotoPreview(artistName, photos, index);
            };
            grid.Children.Add(tile);
        }

        panel.Children.Add(grid);
    }

    private void OpenArtistPhotoPreview(
        string artistName,
        IReadOnlyList<ArtistPreviewPhotoItem> photos,
        int initialIndex)
    {
        if (photos.Count == 0)
        {
            return;
        }

        ArtistPhotoPreviewRequested?.Invoke(artistName, photos, initialIndex);
    }

    private static void AddSectionHeaderRule(Panel panel, string title)
    {
        var container = new StackPanel
        {
            Margin = panel.Children.Count == 0 ? new Thickness(0, 0, 0, 8) : new Thickness(0, 14, 0, 8)
        };
        container.Children.Add(new TextBlock
        {
            FontSize = 16.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            Effect = SectionHeaderShadow,
            Text = title
        });
        container.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(0, 4, 0, 0),
            Background = SectionDividerBrush,
            IsHitTestVisible = false
        });
        panel.Children.Add(container);
    }

    private static void AddLinkedDetail(
        Panel panel,
        string label,
        string? value,
        string? url,
        string tooltip,
        bool prominent = false)
    {
        value = value?.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (!MusicInfoLinks.TryNormalizeExternalUri(url, out var uri))
        {
            AddDetail(panel, label, value, prominent);
            return;
        }

        var block = new TextBlock
        {
            FontSize = prominent ? 14 : 13,
            FontWeight = prominent ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap
        };
        block.Inlines.Add(CreateInlineHyperlink(value, uri.AbsoluteUri, tooltip, prominent));
        AddDetailRow(panel, label, block, prominent);
    }

    private static void AddArtistCreditsDetail(
        Panel panel,
        string label,
        IReadOnlyList<MusicBrainzArtistCredit> credits,
        string fallbackText,
        bool prominent)
    {
        var usableCredits = credits
            .Where(credit => !string.IsNullOrWhiteSpace(credit.Name))
            .ToArray();
        if (usableCredits.Length == 0)
        {
            AddDetail(panel, label, fallbackText, prominent);
            return;
        }

        var block = new TextBlock
        {
            Foreground = PrimaryTextBrush,
            FontSize = prominent ? 14 : 13,
            FontWeight = prominent ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap
        };
        foreach (var credit in usableCredits)
        {
            var artistUrl = MusicBrainzService.BuildArtistUrl(credit.ArtistId);
            if (MusicInfoLinks.TryNormalizeExternalUri(artistUrl, out var uri))
            {
                block.Inlines.Add(CreateInlineHyperlink(
                    credit.Name,
                    uri.AbsoluteUri,
                    Loc.Get("OpenOnMusicBrainz", credit.Name),
                    prominent));
            }
            else
            {
                block.Inlines.Add(new Run(credit.Name));
            }

            if (!string.IsNullOrEmpty(credit.JoinPhrase))
            {
                block.Inlines.Add(new Run(credit.JoinPhrase));
            }
        }

        AddDetailRow(panel, label, block, prominent);
    }

    private static void AddLabelsDetail(
        Panel panel,
        string label,
        IReadOnlyList<MusicBrainzLabelInfo> labels)
    {
        var block = new TextBlock
        {
            Foreground = PrimaryTextBrush,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap
        };
        var added = 0;
        foreach (var item in labels.Take(4))
        {
            if (added > 0)
            {
                block.Inlines.Add(new Run(", "));
            }

            var hasName = !string.IsNullOrWhiteSpace(item.Name);
            if (hasName)
            {
                var labelUrl = MusicBrainzService.BuildLabelUrl(item.LabelId);
                if (MusicInfoLinks.TryNormalizeExternalUri(labelUrl, out var uri))
                {
                    block.Inlines.Add(CreateInlineHyperlink(
                        item.Name,
                        uri.AbsoluteUri,
                        Loc.Get("OpenOnMusicBrainz", item.Name),
                        prominent: false));
                }
                else
                {
                    block.Inlines.Add(new Run(item.Name));
                }
            }

            if (!string.IsNullOrWhiteSpace(item.CatalogNumber))
            {
                var catText = hasName ? $" ({item.CatalogNumber})" : item.CatalogNumber;
                block.Inlines.Add(new Run(catText) { Foreground = SecondaryTextBrush });
            }

            added++;
        }

        if (added > 0)
        {
            AddDetailRow(panel, label, block, prominent: false);
        }
    }

    private static void AddAboutSection(
        Panel panel,
        WikimediaSummaryInfo? summary,
        string? annotation,
        string? lastFmSummary,
        string? lastFmUrl,
        IReadOnlyList<MusicInfoLinkedEntity> knownEntities)
    {
        string body = string.Empty;
        string sourceLabel = string.Empty;
        string sourceUrl = string.Empty;

        if (!string.IsNullOrWhiteSpace(summary?.Extract))
        {
            body = summary.Extract;
            sourceLabel = Loc.Get("ReadMoreOn", summary.SourceName);
            sourceUrl = summary.PageUrl;
        }
        else if (!string.IsNullOrWhiteSpace(annotation))
        {
            body = annotation.Trim();
        }
        else if (!string.IsNullOrWhiteSpace(lastFmSummary))
        {
            body = lastFmSummary.Trim();
            if (!string.IsNullOrWhiteSpace(lastFmUrl))
            {
                sourceLabel = Loc.Get("ReadMoreOnLastFm");
                sourceUrl = lastFmUrl;
            }
        }
        else if (!string.IsNullOrWhiteSpace(summary?.Description))
        {
            body = summary.Description;
            sourceLabel = Loc.Get("ViewOn", summary.SourceName);
            sourceUrl = summary.PageUrl;
        }

        if (body.Length == 0)
        {
            return;
        }

        AddSection(panel, Loc.Get("About"));
        var segments = MusicInfoLinks.ParseDescriptionSegments(body, knownEntities);
        var textBlock = new TextBlock
        {
            Margin = new Thickness(0, 0, 0, 4),
            Foreground = PrimaryTextBrush,
            FontSize = 12.5,
            LineHeight = 19,
            TextWrapping = TextWrapping.Wrap
        };

        foreach (var segment in segments)
        {
            if (!string.IsNullOrWhiteSpace(segment.Url)
                && MusicInfoLinks.TryNormalizeExternalUri(segment.Url, out var uri))
            {
                textBlock.Inlines.Add(CreateInlineHyperlink(
                    segment.Text,
                    uri.AbsoluteUri,
                    segment.Tooltip ?? uri.AbsoluteUri,
                    prominent: false));
            }
            else
            {
                textBlock.Inlines.Add(new Run(segment.Text));
            }
        }

        panel.Children.Add(textBlock);

        if (sourceLabel.Length > 0 && MusicInfoLinks.TryNormalizeExternalUri(sourceUrl, out var sourceUri))
        {
            var footer = new TextBlock
            {
                Margin = new Thickness(0, 2, 0, 6),
                FontSize = 11.5
            };
            footer.Inlines.Add(CreateInlineHyperlink(sourceLabel, sourceUri.AbsoluteUri, sourceUri.AbsoluteUri, prominent: false));
            panel.Children.Add(footer);
        }
    }

    private static void AddCreditsRows(Panel panel, IReadOnlyList<MusicBrainzCreditEntry> credits)
    {
        var byRole = credits
            .GroupBy(credit => credit.Role, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => GetCreditRolePriority(group.Key))
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var group in byRole)
        {
            var block = new TextBlock
            {
                Foreground = PrimaryTextBrush,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap
            };
            var index = 0;
            foreach (var entry in group.Take(8))
            {
                if (index > 0)
                {
                    block.Inlines.Add(new Run(", "));
                }

                var artistUrl = MusicBrainzService.BuildArtistUrl(entry.ArtistId);
                if (MusicInfoLinks.TryNormalizeExternalUri(artistUrl, out var uri))
                {
                    block.Inlines.Add(CreateInlineHyperlink(
                        entry.ArtistName,
                        uri.AbsoluteUri,
                        Loc.Get("OpenOnMusicBrainz", entry.ArtistName),
                        prominent: false));
                }
                else
                {
                    block.Inlines.Add(new Run(entry.ArtistName));
                }

                if (entry.Attributes.Count > 0)
                {
                    block.Inlines.Add(new Run($" ({JoinValues(entry.Attributes.Take(3))})")
                    {
                        Foreground = SecondaryTextBrush,
                        FontSize = 11.5
                    });
                }

                index++;
            }

            AddDetailRow(panel, group.Key, block, prominent: false);
        }
    }

    private static void AddArtistRelationRows(
        Panel panel,
        IReadOnlyList<MusicBrainzArtistRelation> relations)
    {
        foreach (var relation in relations.Take(12))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var nameBlock = new TextBlock
            {
                Foreground = PrimaryTextBrush,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap
            };
            var artistUrl = MusicBrainzService.BuildArtistUrl(relation.ArtistId);
            if (MusicInfoLinks.TryNormalizeExternalUri(artistUrl, out var uri))
            {
                nameBlock.Inlines.Add(CreateInlineHyperlink(
                    relation.Name,
                    uri.AbsoluteUri,
                    Loc.Get("OpenOnMusicBrainz", relation.Name),
                    prominent: false));
            }
            else
            {
                nameBlock.Inlines.Add(new Run(relation.Name));
            }

            if (relation.Attributes.Count > 0)
            {
                nameBlock.Inlines.Add(new Run($"  ·  {JoinValues(relation.Attributes.Take(3))}")
                {
                    Foreground = SecondaryTextBrush,
                    FontSize = 11.5
                });
            }

            row.Children.Add(nameBlock);

            var spanText = FormatRelationSpan(relation);
            if (spanText.Length > 0)
            {
                var spanBlock = new TextBlock
                {
                    Margin = new Thickness(10, 1, 0, 0),
                    Foreground = SecondaryTextBrush,
                    FontSize = 11.5,
                    Text = spanText
                };
                Grid.SetColumn(spanBlock, 1);
                row.Children.Add(spanBlock);
            }

            panel.Children.Add(row);
        }
    }

    private static void AddReleaseGroupRow(Panel panel, MusicBrainzReleaseGroupSummary releaseGroup)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new TextBlock
        {
            Foreground = LabelTextBrush,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            Text = ExtractDisplayYear(releaseGroup.FirstReleaseDate)
        });

        var titleBlock = new TextBlock
        {
            Foreground = PrimaryTextBrush,
            FontSize = 12.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var url = MusicBrainzService.BuildReleaseGroupUrl(releaseGroup.ReleaseGroupId);
        if (MusicInfoLinks.TryNormalizeExternalUri(url, out var uri))
        {
            titleBlock.Inlines.Add(CreateInlineHyperlink(
                releaseGroup.Title,
                uri.AbsoluteUri,
                Loc.Get("OpenOnMusicBrainz", releaseGroup.Title),
                prominent: false));
        }
        else
        {
            titleBlock.Inlines.Add(new Run(releaseGroup.Title));
        }

        Grid.SetColumn(titleBlock, 1);
        row.Children.Add(titleBlock);

        var badgeText = FormatReleaseType(releaseGroup.PrimaryType, releaseGroup.SecondaryTypes);
        if (badgeText.Length > 0)
        {
            var badge = new Border
            {
                Margin = new Thickness(8, 0, 0, 0),
                Padding = new Thickness(6, 1, 6, 1),
                CornerRadius = new CornerRadius(4),
                Background = ChipBackgroundBrush,
                BorderBrush = SectionDividerBrush,
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Foreground = SecondaryTextBrush,
                    FontSize = 10.5,
                    Text = badgeText
                }
            };
            Grid.SetColumn(badge, 2);
            row.Children.Add(badge);
        }

        panel.Children.Add(row);
    }

    private static void AddReleaseReferenceRow(Panel panel, MusicBrainzReleaseReference release)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new TextBlock
        {
            Foreground = LabelTextBrush,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            Text = ExtractDisplayYear(release.Date)
        });

        var titleBlock = new TextBlock
        {
            Foreground = PrimaryTextBrush,
            FontSize = 12.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var url = MusicBrainzService.BuildReleaseUrl(release.ReleaseId);
        if (MusicInfoLinks.TryNormalizeExternalUri(url, out var uri))
        {
            titleBlock.Inlines.Add(CreateInlineHyperlink(
                release.Title,
                uri.AbsoluteUri,
                Loc.Get("OpenOnMusicBrainz", release.Title),
                prominent: false));
        }
        else
        {
            titleBlock.Inlines.Add(new Run(release.Title));
        }

        Grid.SetColumn(titleBlock, 1);
        row.Children.Add(titleBlock);

        if (!string.IsNullOrWhiteSpace(release.PrimaryType))
        {
            var badge = new Border
            {
                Margin = new Thickness(8, 0, 0, 0),
                Padding = new Thickness(6, 1, 6, 1),
                CornerRadius = new CornerRadius(4),
                Background = ChipBackgroundBrush,
                BorderBrush = SectionDividerBrush,
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Foreground = SecondaryTextBrush,
                    FontSize = 10.5,
                    Text = release.PrimaryType
                }
            };
            Grid.SetColumn(badge, 2);
            row.Children.Add(badge);
        }

        panel.Children.Add(row);
    }

    private static void AddTagChips(Panel panel, IReadOnlyList<string> tags)
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 1, 0, 4) };
        foreach (var tag in tags.Take(12))
        {
            wrap.Children.Add(new Border
            {
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(9, 3, 9, 3),
                CornerRadius = new CornerRadius(10),
                Background = ChipBackgroundBrush,
                BorderBrush = SectionDividerBrush,
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Foreground = PrimaryTextBrush,
                    FontSize = 11.5,
                    Text = tag
                }
            });
        }

        panel.Children.Add(wrap);
    }

    private static void AddStatsStrip(Panel panel, long listeners, long playCount, long? userPlayCount)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 6) };
        var items = new List<(string Label, string Value)>();
        if (listeners > 0)
        {
            items.Add((Loc.Get("Listeners"), FormatCompactNumber(listeners)));
        }

        if (playCount > 0)
        {
            items.Add((Loc.Get("Scrobbles"), FormatCompactNumber(playCount)));
        }

        if (userPlayCount is > 0)
        {
            items.Add((Loc.Get("YourPlays"), userPlayCount.Value.ToString("N0", CultureInfo.CurrentCulture)));
        }

        if (items.Count == 0)
        {
            return;
        }

        for (var i = 0; i < items.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var cell = new Border
            {
                Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0),
                Padding = new Thickness(10, 7, 10, 7),
                CornerRadius = new CornerRadius(6),
                Background = StatCardBackgroundBrush,
                BorderBrush = SectionDividerBrush,
                BorderThickness = new Thickness(1),
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock
                        {
                            Foreground = LabelTextBrush,
                            FontSize = 11,
                            FontWeight = FontWeights.SemiBold,
                            Text = items[i].Label
                        },
                        new TextBlock
                        {
                            Margin = new Thickness(0, 2, 0, 0),
                            Foreground = Brushes.White,
                            FontSize = 15,
                            FontWeight = FontWeights.SemiBold,
                            Text = items[i].Value
                        }
                    }
                }
            };
            Grid.SetColumn(cell, i);
            grid.Children.Add(cell);
        }

        panel.Children.Add(grid);
    }

    private static void AddExternalLinkButtons(Panel panel, IReadOnlyList<MusicBrainzExternalLink> links)
    {
        var block = new TextBlock
        {
            Margin = new Thickness(0, 1, 0, 6),
            Foreground = SecondaryTextBrush,
            FontSize = 12.5,
            LineHeight = 21,
            TextWrapping = TextWrapping.Wrap
        };
        var count = 0;
        foreach (var link in links)
        {
            if (!MusicInfoLinks.TryNormalizeExternalUri(link.Url, out var uri))
            {
                continue;
            }

            if (count > 0)
            {
                block.Inlines.Add(new Run("  ·  ") { Foreground = LabelTextBrush });
            }

            block.Inlines.Add(CreateInlineHyperlink(
                link.Label,
                uri.AbsoluteUri,
                uri.AbsoluteUri,
                prominent: false));
            count++;
        }

        if (count > 0)
        {
            panel.Children.Add(block);
        }
    }

    private static Hyperlink CreateInlineHyperlink(
        string text,
        string url,
        string tooltip,
        bool prominent)
    {
        var link = new Hyperlink(new Run(text))
        {
            Foreground = prominent ? PrimaryTextBrush : LinkBrush,
            TextDecorations = null,
            ToolTip = tooltip,
            Cursor = Cursors.Hand
        };
        link.MouseEnter += (_, _) =>
        {
            link.Foreground = Brushes.White;
            link.TextDecorations = TextDecorations.Underline;
        };
        link.MouseLeave += (_, _) =>
        {
            link.Foreground = prominent ? PrimaryTextBrush : LinkBrush;
            link.TextDecorations = null;
        };
        link.Click += (_, _) => MusicInfoLinks.TryOpenExternalUrl(url);
        return link;
    }

    private static IReadOnlyList<MusicInfoLinkedEntity> BuildTrackDescriptionEntities(
        MusicBrainzTrackInfo info,
        MusicBrainzTrackDetails? details)
    {
        var entities = new List<MusicInfoLinkedEntity>();
        if (!string.IsNullOrWhiteSpace(info.Album) && !string.IsNullOrWhiteSpace(info.ReleaseId))
        {
            entities.Add(new MusicInfoLinkedEntity(
                info.Album,
                MusicBrainzService.BuildReleaseUrl(info.ReleaseId),
                Loc.Get("OpenOnMusicBrainz", info.Album)));
        }

        foreach (var credit in info.ArtistCredits)
        {
            if (!string.IsNullOrWhiteSpace(credit.Name) && !string.IsNullOrWhiteSpace(credit.ArtistId))
            {
                entities.Add(new MusicInfoLinkedEntity(
                    credit.Name,
                    MusicBrainzService.BuildArtistUrl(credit.ArtistId),
                    Loc.Get("OpenOnMusicBrainz", credit.Name)));
            }
        }

        if (!string.IsNullOrWhiteSpace(info.Title) && !string.IsNullOrWhiteSpace(info.RecordingId))
        {
            entities.Add(new MusicInfoLinkedEntity(
                info.Title,
                MusicBrainzService.BuildRecordingUrl(info.RecordingId),
                Loc.Get("OpenOnMusicBrainz", info.Title)));
        }

        foreach (var release in (details?.Releases ?? info.Releases ?? []).Take(6))
        {
            if (!string.IsNullOrWhiteSpace(release.Title) && !string.IsNullOrWhiteSpace(release.ReleaseId))
            {
                entities.Add(new MusicInfoLinkedEntity(
                    release.Title,
                    MusicBrainzService.BuildReleaseUrl(release.ReleaseId),
                    Loc.Get("OpenOnMusicBrainz", release.Title)));
            }
        }

        return entities;
    }

    private IReadOnlyList<MusicInfoLinkedEntity> BuildArtistDescriptionEntities(MusicBrainzArtistInfo info)
    {
        var entities = new List<MusicInfoLinkedEntity>();

        if (_trackInfo is not null)
        {
            if (!string.IsNullOrWhiteSpace(_trackInfo.Album) && !string.IsNullOrWhiteSpace(_trackInfo.ReleaseId))
            {
                entities.Add(new MusicInfoLinkedEntity(
                    _trackInfo.Album,
                    MusicBrainzService.BuildReleaseUrl(_trackInfo.ReleaseId),
                    Loc.Get("OpenOnMusicBrainz", _trackInfo.Album)));
            }

            if (!string.IsNullOrWhiteSpace(_trackInfo.Title) && !string.IsNullOrWhiteSpace(_trackInfo.RecordingId))
            {
                entities.Add(new MusicInfoLinkedEntity(
                    _trackInfo.Title,
                    MusicBrainzService.BuildRecordingUrl(_trackInfo.RecordingId),
                    Loc.Get("OpenOnMusicBrainz", _trackInfo.Title)));
            }
        }

        foreach (var releaseGroup in (info.ReleaseGroups ?? []).Take(16))
        {
            if (!string.IsNullOrWhiteSpace(releaseGroup.Title) && !string.IsNullOrWhiteSpace(releaseGroup.ReleaseGroupId))
            {
                entities.Add(new MusicInfoLinkedEntity(
                    releaseGroup.Title,
                    MusicBrainzService.BuildReleaseGroupUrl(releaseGroup.ReleaseGroupId),
                    Loc.Get("OpenOnMusicBrainz", releaseGroup.Title)));
            }
        }

        foreach (var relation in (info.ArtistRelations ?? []).Take(16))
        {
            if (!string.IsNullOrWhiteSpace(relation.Name) && !string.IsNullOrWhiteSpace(relation.ArtistId))
            {
                entities.Add(new MusicInfoLinkedEntity(
                    relation.Name,
                    MusicBrainzService.BuildArtistUrl(relation.ArtistId),
                    Loc.Get("OpenOnMusicBrainz", relation.Name)));
            }
        }

        if (!string.IsNullOrWhiteSpace(info.Name) && !string.IsNullOrWhiteSpace(info.ArtistId))
        {
            entities.Add(new MusicInfoLinkedEntity(
                info.Name,
                MusicBrainzService.BuildArtistUrl(info.ArtistId),
                Loc.Get("OpenOnMusicBrainz", info.Name)));
        }

        return entities;
    }

    private static IReadOnlyList<MusicInfoLinkedEntity> BuildAlbumDescriptionEntities(MusicBrainzAlbumInfo info)
    {
        var entities = new List<MusicInfoLinkedEntity>();
        if (!string.IsNullOrWhiteSpace(info.Title) && !string.IsNullOrWhiteSpace(info.ReleaseId))
        {
            entities.Add(new MusicInfoLinkedEntity(
                info.Title,
                MusicBrainzService.BuildReleaseUrl(info.ReleaseId),
                Loc.Get("OpenOnMusicBrainz", info.Title)));
        }

        foreach (var credit in info.ArtistCredits ?? [])
        {
            if (!string.IsNullOrWhiteSpace(credit.Name) && !string.IsNullOrWhiteSpace(credit.ArtistId))
            {
                entities.Add(new MusicInfoLinkedEntity(
                    credit.Name,
                    MusicBrainzService.BuildArtistUrl(credit.ArtistId),
                    Loc.Get("OpenOnMusicBrainz", credit.Name)));
            }
        }

        foreach (var label in info.Labels)
        {
            if (!string.IsNullOrWhiteSpace(label.Name) && !string.IsNullOrWhiteSpace(label.LabelId))
            {
                entities.Add(new MusicInfoLinkedEntity(
                    label.Name,
                    MusicBrainzService.BuildLabelUrl(label.LabelId),
                    Loc.Get("OpenOnMusicBrainz", label.Name)));
            }
        }

        foreach (var track in info.Tracks.Take(16))
        {
            if (!string.IsNullOrWhiteSpace(track.Title) && !string.IsNullOrWhiteSpace(track.RecordingId))
            {
                entities.Add(new MusicInfoLinkedEntity(
                    track.Title,
                    MusicBrainzService.BuildRecordingUrl(track.RecordingId),
                    Loc.Get("OpenOnMusicBrainz", track.Title)));
            }
        }

        return entities;
    }

    private static IReadOnlyList<MusicBrainzCreditEntry> CombineTrackCredits(MusicBrainzTrackDetails? details)
    {
        if (details is null)
        {
            return [];
        }

        var combined = new List<MusicBrainzCreditEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Append(IEnumerable<MusicBrainzCreditEntry> source)
        {
            foreach (var entry in source)
            {
                var key = $"{entry.Role}|{(entry.ArtistId.Length > 0 ? entry.ArtistId : entry.ArtistName)}";
                if (seen.Add(key))
                {
                    combined.Add(entry);
                }
            }
        }

        Append(details.Credits);
        foreach (var work in details.Works)
        {
            Append(work.Credits);
        }

        return combined;
    }

    private static IReadOnlyList<MusicBrainzExternalLink> BuildTrackLinks(
        MusicBrainzTrackInfo info,
        MusicBrainzTrackDetails? details,
        WikimediaSummaryInfo? summary,
        LastFmTrackEnrichment? lastFm)
    {
        var links = new List<MusicBrainzExternalLink>();
        AddUniqueLink(links, "MusicBrainz", MusicBrainzService.BuildRecordingUrl(info.RecordingId), "Reference");
        if (!string.IsNullOrWhiteSpace(info.ReleaseId))
        {
            AddUniqueLink(links, Loc.Get("AlbumPage"), MusicBrainzService.BuildReleaseUrl(info.ReleaseId), "Reference");
        }

        var workId = details?.Works.FirstOrDefault()?.WorkId;
        if (!string.IsNullOrWhiteSpace(workId))
        {
            AddUniqueLink(links, Loc.Get("Composition"), MusicBrainzService.BuildWorkUrl(workId), "Reference");
        }

        if (summary is { SourceName: "Wikipedia" })
        {
            AddUniqueLink(links, "Wikipedia", summary.PageUrl, "Reference");
        }

        if (details is not null)
        {
            foreach (var link in details.ExternalLinks)
            {
                AddUniqueLink(links, link.Label, link.Url, link.Category);
            }
        }

        if (!string.IsNullOrWhiteSpace(lastFm?.Url))
        {
            AddUniqueLink(links, "Last.fm", lastFm.Url, "Reference");
        }

        return links;
    }

    private static IReadOnlyList<MusicBrainzExternalLink> BuildArtistLinks(
        MusicBrainzArtistInfo info,
        WikimediaSummaryInfo? summary,
        LastFmArtistEnrichment? lastFm)
    {
        var links = new List<MusicBrainzExternalLink>();
        AddUniqueLink(links, "MusicBrainz", MusicBrainzService.BuildArtistUrl(info.ArtistId), "Reference");
        if (summary is { SourceName: "Wikipedia" })
        {
            AddUniqueLink(links, "Wikipedia", summary.PageUrl, "Reference");
        }

        foreach (var link in info.ExternalLinks ?? [])
        {
            AddUniqueLink(links, link.Label, link.Url, link.Category);
        }

        if (!string.IsNullOrWhiteSpace(lastFm?.Url))
        {
            AddUniqueLink(links, "Last.fm", lastFm.Url, "Reference");
        }

        return links;
    }

    private static IReadOnlyList<MusicBrainzExternalLink> BuildAlbumLinks(
        MusicBrainzAlbumInfo info,
        WikimediaSummaryInfo? summary,
        LastFmAlbumEnrichment? lastFm)
    {
        var links = new List<MusicBrainzExternalLink>();
        AddUniqueLink(links, "MusicBrainz", MusicBrainzService.BuildReleaseUrl(info.ReleaseId), "Reference");
        if (!string.IsNullOrWhiteSpace(info.ReleaseGroupId))
        {
            AddUniqueLink(links, Loc.Get("AllEditions"), MusicBrainzService.BuildReleaseGroupUrl(info.ReleaseGroupId), "Reference");
        }

        if (summary is { SourceName: "Wikipedia" })
        {
            AddUniqueLink(links, "Wikipedia", summary.PageUrl, "Reference");
        }

        foreach (var link in info.ExternalLinks ?? [])
        {
            AddUniqueLink(links, link.Label, link.Url, link.Category);
        }

        if (!string.IsNullOrWhiteSpace(lastFm?.Url))
        {
            AddUniqueLink(links, "Last.fm", lastFm.Url, "Reference");
        }

        return links;
    }

    private static void AddUniqueLink(
        List<MusicBrainzExternalLink> target,
        string label,
        string? url,
        string category)
    {
        if (string.IsNullOrWhiteSpace(label)
            || !MusicInfoLinks.TryNormalizeExternalUri(url, out var uri))
        {
            return;
        }

        if (target.Any(existing =>
                string.Equals(existing.Url, uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase)
                || string.Equals(existing.Label, label, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        target.Add(new MusicBrainzExternalLink(label, uri.AbsoluteUri, category));
    }

    private static IReadOnlyList<string> MergeDistinctStrings(
        IEnumerable<string>? primary,
        IEnumerable<string>? secondary)
    {
        return (primary ?? [])
            .Concat(secondary ?? [])
            .Select(item => item?.Trim() ?? string.Empty)
            .Where(item => item.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToArray();
    }

    private static string FormatArtistKind(MusicBrainzArtistInfo info)
    {
        var parts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(info.Type))
        {
            parts.Add(info.Type.Trim());
        }

        if (string.Equals(info.Type, "Person", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(info.Gender))
        {
            parts.Add(info.Gender.Trim());
        }

        return string.Join(" · ", parts);
    }

    private static string FormatArtistOrigin(MusicBrainzArtistInfo info)
    {
        var beginArea = info.BeginArea.Trim();
        var area = info.Area.Trim();
        var countryName = !string.IsNullOrWhiteSpace(info.Country)
            ? GetCountryDisplayName(info.Country.Trim())
            : string.Empty;

        if (beginArea.Length > 0 && area.Length > 0
            && !string.Equals(beginArea, area, StringComparison.OrdinalIgnoreCase))
        {
            return $"{beginArea}, {area}";
        }

        var chosen = beginArea.Length > 0 ? beginArea : area;
        if (chosen.Length > 0
            && countryName.Length > 0
            && string.Equals(chosen, countryName, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return chosen;
    }

    private static string FormatLifeSpan(MusicBrainzArtistInfo info)
    {
        var begin = info.BeginDate.Trim();
        var end = info.EndDate.Trim();
        var isPerson = string.Equals(info.Type, "Person", StringComparison.OrdinalIgnoreCase);

        if (begin.Length == 0 && end.Length == 0)
        {
            return string.Empty;
        }

        if (begin.Length > 0 && end.Length > 0)
        {
            return $"{begin} – {end}";
        }

        if (begin.Length > 0)
        {
            if (info.Ended)
            {
                return Loc.Get("Ended", begin);
            }

            return isPerson ? Loc.Get("Born", begin) : Loc.Get("Present", begin);
        }

        return isPerson ? Loc.Get("Died", end) : Loc.Get("Until", end);
    }

    private static string FormatRelationSpan(MusicBrainzArtistRelation relation)
    {
        var begin = ExtractDisplayYear(relation.BeginDate);
        var end = ExtractDisplayYear(relation.EndDate);
        if (begin.Length > 0 && end.Length > 0)
        {
            return begin == end ? begin : $"{begin}–{end}";
        }

        if (begin.Length > 0)
        {
            return relation.Ended ? Loc.Get("FormerSince", begin) : Loc.Get("MemberSince", begin);
        }

        if (end.Length > 0)
        {
            return Loc.Get("MemberUntil", end);
        }

        return relation.Ended ? Loc.Get("FormerMember") : string.Empty;
    }

    private static string FormatReleaseType(string primaryType, IReadOnlyList<string> secondaryTypes)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(primaryType))
        {
            parts.Add(primaryType.Trim());
        }

        foreach (var secondary in secondaryTypes ?? [])
        {
            if (!string.IsNullOrWhiteSpace(secondary))
            {
                parts.Add(secondary.Trim());
            }
        }

        return string.Join(" · ", parts);
    }

    private static string FormatAlbumTrackSummary(MusicBrainzAlbumInfo info)
    {
        var parts = new List<string>(2);
        var count = info.TrackTotal > 0 ? info.TrackTotal : info.Tracks.Count;
        if (count > 0)
        {
            parts.Add(count == 1 ? Loc.Get("Count1Track") : Loc.Get("Tracks", count));
        }

        var totalDuration = TimeSpan.Zero;
        foreach (var track in info.Tracks)
        {
            if (track.Duration > TimeSpan.Zero)
            {
                totalDuration += track.Duration;
            }
        }

        if (totalDuration > TimeSpan.Zero)
        {
            parts.Add(FormatDuration(totalDuration));
        }

        return string.Join(" · ", parts);
    }

    private static string FormatRating(MusicBrainzRating rating)
    {
        var score = rating.Value.ToString("0.0", CultureInfo.CurrentCulture);
        var votes = rating.VotesCount == 1
            ? Loc.Get("Count1Rating")
            : Loc.Get("RatingCount", rating.VotesCount);
        return $"{score} / 5 ({votes})";
    }

    private static string FormatCompactNumber(long value)
    {
        if (value >= 1_000_000)
        {
            return (value / 1_000_000d).ToString("0.0", CultureInfo.CurrentCulture) + "M";
        }

        if (value >= 10_000)
        {
            return (value / 1_000d).ToString("0.0", CultureInfo.CurrentCulture) + "K";
        }

        return value.ToString("N0", CultureInfo.CurrentCulture);
    }

    private static string ExtractDisplayYear(string? date)
    {
        var trimmed = date?.Trim() ?? string.Empty;
        return trimmed.Length >= 4 && trimmed[..4].All(char.IsAsciiDigit)
            ? trimmed[..4]
            : string.Empty;
    }

    private static string FormatIsoLanguage(string code)
    {
        return code.Trim().ToLowerInvariant() switch
        {
            "eng" => Loc.Get("English"),
            "spa" => Loc.Get("Spanish"),
            "fra" or "fre" => Loc.Get("French"),
            "deu" or "ger" => Loc.Get("German"),
            "ita" => Loc.Get("Italian"),
            "por" => Loc.Get("Portuguese"),
            "jpn" => Loc.Get("Japanese"),
            "kor" => Loc.Get("Korean"),
            "zho" or "chi" or "cmn" => Loc.Get("Chinese"),
            "rus" => Loc.Get("Russian"),
            "nld" or "dut" => Loc.Get("Dutch"),
            "swe" => Loc.Get("Swedish"),
            "nor" => Loc.Get("Norwegian"),
            "fin" => Loc.Get("Finnish"),
            "pol" => Loc.Get("Polish"),
            "ara" => Loc.Get("Arabic"),
            "hin" => Loc.Get("Hindi"),
            "zxx" => Loc.Get("Instrumental"),
            "mul" => Loc.Get("MultipleLanguages"),
            var other => other.ToUpperInvariant()
        };
    }

    private static int GetCreditRolePriority(string role)
    {
        return role.ToLowerInvariant() switch
        {
            "producer" => 1,
            "co-producer" => 2,
            "executive producer" => 3,
            "writer" => 4,
            "composer" => 5,
            "lyricist" => 6,
            "arranger" => 7,
            "vocals" => 8,
            "instruments" => 9,
            "performer" => 10,
            "mixing" => 11,
            "mastering" => 12,
            "engineer" => 13,
            "recording" => 14,
            _ => 20
        };
    }

    private static void RestoreScrollOffset(ScrollViewer viewer, double offset)
    {
        if (offset > 0)
        {
            viewer.ScrollToVerticalOffset(offset);
        }
    }
}
