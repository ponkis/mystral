using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

public partial class BurningWindow
{
    private readonly BurnDisc? _disc;
    private readonly Dictionary<BurnTrackDraft, BurnEditorState> _baselines = [];
    private BurnTrackDraft? _previous;
    private bool _discChanged;
    private bool _refreshing;
    private bool EditingDisc => _disc?.Details == _draft;
    private string? _savedFolder;

    private sealed class TrackRow(BurnTrackDraft track, BitmapSource placeholder, Action<TrackRow, int> rate) : INotifyPropertyChanged
    {
        public BurnTrackDraft Track => track;
        public int Number => int.Parse(track.TrackNumber);
        public string SourcePath => track.SourcePath;
        public string FileName => Path.GetFileName(track.SourcePath);
        public string Title => track.Title.Length == 0 ? Path.GetFileNameWithoutExtension(track.SourcePath) : track.Title;
        public BitmapSource Cover => track.CoverArtwork?.Preview ?? placeholder;
        public string Length => FormatLength(track.Duration);
        public int Rating
        {
            get => track.Rating;
            set => rate(this, value);
        }
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private TrackRow[] _rows = [];
    private (DataGridColumn Column, DataGridLength Width, Visibility Visibility)[] _defaultColumns = [];
    private static string FormatLength(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    private void InitializeLibrary()
    {
        TrackStars.RatingSelected += SetTrackRating;
        AlbumStars.RatingSelected += n => { _draft.AlbumRating = AlbumStars.UserRating = n; UpdateDirtyState(); };
        ArtistStars.RatingSelected += n => { _draft.ArtistRating = ArtistStars.UserRating = n; UpdateDirtyState(); };
        LoadOptions();
        if (_disc == null) return;

        RatingSummary.Visibility = Visibility.Visible;
        PreviewStars.RatingSelected += n =>
        {
            if (EditingDisc)
            {
                _draft.AlbumRating = AlbumStars.UserRating = n;
                UpdateDirtyState();
            }
            else SetTrackRating(n);
        };
        Width = Math.Clamp(SystemParameters.WorkArea.Width - 12, 850, MaxWidth);
        Height = Math.Clamp(SystemParameters.WorkArea.Height - 12, 600, MaxHeight);
        // Both panes must use star sizing so GridSplitter constrains the
        // drag against both minimum widths and keeps the total width fixed.
        LibraryColumn.Width = new GridLength(55, GridUnitType.Star);
        EditorColumn.Width = new GridLength(45, GridUnitType.Star);
        LibraryColumn.MinWidth = 255;
        EditorColumn.MinWidth = 420;
        EditorTabs.Margin = new Thickness(8, 12, 14, 8);
        Library.Visibility = PaneSplitter.Visibility = IndividualArtwork.Visibility = Visibility.Visible;
        ReplaceSongButton.Visibility = Visibility.Collapsed;
        SaveButton.Content = Loc.Get("BurnCD");
        TrackNumberBox.Visibility = Visibility.Collapsed;
        TrackTotalBox.IsReadOnly = true;
        TrackPosition.ItemsSource = Enumerable.Range(1, _disc.Tracks.Count);
        TrackPosition.Visibility = Visibility.Visible;
        _defaultColumns = TrackList.Columns.Select(c => (c, c.Width, c.Visibility)).ToArray();
        _rows = _disc.Tracks.Select(t => new TrackRow(t, _placeholderArtwork, RateRow)).ToArray();
        TrackList.ItemsSource = new ListCollectionView(_rows);
        SortTracks(NumberColumn, ListSortDirection.Ascending);
    }

    private void LoadEditorContext()
    {
        TrackStars.UserRating = _draft.Rating;
        AlbumStars.UserRating = _draft.AlbumRating;
        ArtistStars.UserRating = _draft.ArtistRating;
        ImportRatings.Visibility = _globeConnectionService.State.IsLinked ? Visibility.Visible : Visibility.Collapsed;
        if (_disc == null) return;
        _previous = _draft.Copy();
        SelectionLabel.Text = EditingDisc ? Loc.Get("AlbumRating") : Loc.Get("TrackProgressLabel", _draft.TrackNumber, _draft.TrackTotal);
        var visibility = EditingDisc ? Visibility.Collapsed : Visibility.Visible;
        if (EditingDisc && LyricsTab.IsSelected) EditorTabs.SelectedIndex = 0;
        LyricsTab.Visibility = TitleLabel.Visibility = TitleBox.Visibility = TrackRatingRow.Visibility =
            TrackLabel.Visibility = TrackNumbers.Visibility = SharedArtwork.Visibility = visibility;
        SharedArtwork.IsChecked = !EditingDisc && _disc.SharesArtwork(_draft);
        ArtistLabel.Text = EditingDisc ? Loc.Get("AlbumArtist") : Loc.Get("Artist");
        DiscTip.Visibility = EditingDisc ? Visibility.Visible : Visibility.Collapsed;
        FetchButton.Content = EditingDisc ? Loc.Get("FetchAllTracks") : Loc.Get("FetchSongData");
        DiscButton.IsEnabled = !EditingDisc;
        EditCdLabel.Visibility = visibility;
        TrackPosition.SelectedIndex = EditingDisc ? -1 : int.Parse(_draft.TrackNumber) - 1;
        UpdateArtworkAccess();
        RefreshDiscSummary();
    }

    private void RefreshDiscSummary()
    {
        if (_disc == null) return;
        var cd = _disc.Details;
        DiscThumbnail.Source = cd.CoverArtwork?.Preview ?? _placeholderArtwork;
        DiscName.Text = cd.Album.Length > 0 ? cd.Album : Loc.Get("MyCD");
        DiscArtist.Text = cd.Artist.Length > 0 ? cd.Artist : Loc.Get("UnknownArtist");
        DiscSummary.Text = string.Join("   •   ", new[] { Loc.Get("Tracks", _disc.Tracks.Count),
            FormatLength(cd.Duration), cd.Year, cd.Genre }.Where(s => s.Length > 0));
    }

    private bool CanEditArtwork => _disc == null || EditingDisc || IndividualArtwork.IsChecked == true;

    private void UpdateArtworkAccess()
    {
        if (!CanEditArtwork && ArtworkTab.IsSelected) EditorTabs.SelectedIndex = 0;
        ArtworkTab.IsEnabled = CanEditArtwork;
        ArtworkTab.ToolTip = CanEditArtwork ? null : Loc.Get("EnableIndividualTrackArtworkInOptions");
        JewelPreview.IsEnabled = CanEditArtwork && !_isBusy;
    }

    private void SyncLibrary()
    {
        if (_disc == null || _previous == null) return;
        PreviewStars.UserRating = EditingDisc ? _draft.AlbumRating : _draft.Rating;
        SyncDraftFromForm();
        if (EditingDisc)
        {
            _disc.ApplyChanges(_previous);
            RefreshDiscSummary();
        }
        else if (_draft.CoverArtwork != _previous.CoverArtwork || _draft.DiscArtwork != _previous.DiscArtwork)
        {
            _disc.DetachArtwork(_draft);
            SharedArtwork.IsChecked = false;
        }
        _previous = _draft.Copy();
        if (CaptureEditorState() != _baselineState) _discChanged = true;
        foreach (var row in _rows)
            if (EditingDisc || row.Track == _draft) row.Refresh();
    }

    private void RefreshList(SortDescription? sort = null)
    {
        if (_disc == null) return;
        _refreshing = true;
        try
        {
            var view = (ListCollectionView)TrackList.ItemsSource;
            if (sort.HasValue)
            {
                using (view.DeferRefresh())
                {
                    view.SortDescriptions.Clear();
                    view.SortDescriptions.Add(sort.Value);
                }
            }
            else view.Refresh();
            var current = _rows.FirstOrDefault(r => r.Track == _draft);
            TrackList.SelectedItem = current;
        }
        finally { _refreshing = false; }
    }

    private async void DiscButton_Click(object sender, RoutedEventArgs e)
    {
        if (_disc == null || _isBusy) return;
        TrackList.SelectedItem = null;
        LoadDraftIntoEditor(_disc.Details);
        await RefreshArtworkUiAsync();
    }

    private async void TrackList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || _isBusy || TrackList.SelectedItem is not TrackRow row || _draft == row.Track) return;
        LoadDraftIntoEditor(row.Track);
        await RefreshArtworkUiAsync();
    }

    private void TrackList_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        SortTracks(e.Column);
    }

    private void SortTracks(DataGridColumn column, ListSortDirection? direction = null)
    {
        direction ??= column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending : ListSortDirection.Ascending;
        foreach (var item in TrackList.Columns)
            item.SortDirection = item == column ? direction : null;
        RefreshList(new SortDescription(column.SortMemberPath, direction.Value));
    }

    private void TrackHeaderMenu_Opened(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        menu.Items.Clear();
        if (menu.PlacementTarget is DataGridColumnHeader { Column: { } target })
        {
            var sort = new MenuItem { Header = Loc.Get("SortBy", target.Header) };
            sort.Click += (_, _) => SortTracks(target);
            menu.Items.Add(sort);
            menu.Items.Add(new Separator());
        }

        var choose = new MenuItem { Header = Loc.Get("ChooseColumns") };
        foreach (var column in TrackList.Columns.OrderBy(c => c.DisplayIndex))
        {
            var toggle = new MenuItem
            {
                Header = column == NumberColumn ? Loc.Get("TrackNumber") : column.Header,
                IsCheckable = true,
                IsChecked = column.Visibility == Visibility.Visible,
                IsEnabled = column != TitleColumn,
                StaysOpenOnClick = true
            };
            toggle.Click += (_, _) =>
            {
                column.Visibility = toggle.IsChecked ? Visibility.Visible : Visibility.Collapsed;
                if (!toggle.IsChecked && column.SortDirection.HasValue)
                    SortTracks(NumberColumn.Visibility == Visibility.Visible ? NumberColumn : TitleColumn,
                        ListSortDirection.Ascending);
            };
            choose.Items.Add(toggle);
        }
        menu.Items.Add(choose);
        var restore = new MenuItem { Header = Loc.Get("RestoreColumns") };
        restore.Click += (_, _) =>
        {
            for (var i = 0; i < _defaultColumns.Length; i++)
            {
                var (column, width, visibility) = _defaultColumns[i];
                column.DisplayIndex = i;
                column.Width = width;
                column.Visibility = visibility;
            }
            if (TrackList.Columns.Any(c => c.SortDirection.HasValue && c.Visibility != Visibility.Visible))
                SortTracks(NumberColumn, ListSortDirection.Ascending);
        };
        menu.Items.Add(restore);
    }

    private void TrackPosition_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _isBusy || _disc == null || TrackList.SelectedItem is not TrackRow row) return;
        if (!_disc.MoveTo(row.Track, TrackPosition.SelectedIndex)) return;
        _discChanged = true;
        LoadDraftIntoEditor(row.Track);
        foreach (var item in _rows) item.Refresh();
        SortTracks(NumberColumn, ListSortDirection.Ascending);
        TrackList.ScrollIntoView(row);
    }

    private void SetTrackRating(int stars)
    {
        _draft.Rating = TrackStars.UserRating = stars;
        UpdateDirtyState();
    }

    private void RateRow(TrackRow row, int stars)
    {
        if (_isBusy) return;
        // The picker consumes the mouse click before the grid sees it.
        TrackList.SelectedItem = row;
        SetTrackRating(stars);
    }

    private async void SharedArtwork_Click(object sender, RoutedEventArgs e)
    {
        if (_disc == null || EditingDisc || !CanEditArtwork) return;
        _disc.SetSharedArtwork(_draft, SharedArtwork.IsChecked == true);
        _discChanged = true;
        LoadDraftIntoEditor(_draft);
        await RefreshArtworkUiAsync();
    }

    private async Task<bool> SaveDiscAsync()
    {
        if (_disc == null) return false;
        try { BurnDiscService.Validate(_disc); }
        catch (InvalidDataException ex)
        {
            AppDialogWindow.ShowWarning(this, Loc.Get("CheckTheMetadata"), ex.Message);
            return false;
        }
        var picker = new OpenFolderDialog { Title = Loc.Get("ChooseWhereToCreateTheNewCD") };
        if (picker.ShowDialog(this) != true) return false;

        _isSaving = true;
        try
        {
            var parent = picker.FolderName;
            var completed = RunDiscOperation(Loc.Get("BurningCD"), Loc.Get("WritingCopiesAndArtwork"), async (window, token) =>
            {
                var progress = new Progress<double>(p => window.SetProgress(p));
                _savedFolder = await Task.Run(() => BurnDiscService.SaveAsync(_disc, _audioTagService, parent, progress, token));
            });
            if (!completed) return false;
            SetBusy(true);
            _discChanged = _hasUnsavedChanges = false;
            await HandleBurnCompletionAsync(GlobeBurnShareRequest.FromDraft(_disc.Details), true);
            BurnCompleted?.Invoke(this, EventArgs.Empty);
            return true;
        }
        finally
        {
            _isSaving = false;
            SetBusy(false);
        }
    }

    private bool RunDiscOperation(string heading, string detail, Func<OperationProgressWindow, CancellationToken, Task> action)
    {
        BeginOperation();
        SetBusy(true);
        var token = _operationCts!.Token;
        var progress = new OperationProgressWindow(this, heading, heading, detail, true, _operationCts.Cancel);
        Exception? failure = null;
        var completed = false;
        progress.ContentRendered += async (_, _) =>
        {
            try
            {
                await action(progress, token);
                completed = true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) { failure = ex; }
            finally { progress.CloseOperationWindow(); }
        };
        try
        {
            progress.ShowDialog();
            if (failure != null) AppDialogWindow.ShowWarning(this, heading, failure.Message);
            return completed;
        }
        finally
        {
            EndOperation();
            SetBusy(false);
        }
    }
}
