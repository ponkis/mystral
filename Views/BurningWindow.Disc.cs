using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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
        SaveButton.Content = "Burn CD";
        TrackNumberBox.IsReadOnly = TrackTotalBox.IsReadOnly = true;
        TrackNumbers.ToolTip = "Use Move up and Move down to change the track order.";
        _rows = _disc.Tracks.Select(t => new TrackRow(t, _placeholderArtwork, RateRow)).ToArray();
        TrackList.ItemsSource = new ListCollectionView(_rows);
        SortTracks(NumberHeader, ListSortDirection.Ascending);
    }

    private void LoadEditorContext()
    {
        TrackStars.UserRating = _draft.Rating;
        AlbumStars.UserRating = _draft.AlbumRating;
        ArtistStars.UserRating = _draft.ArtistRating;
        ImportRatings.Visibility = _globeConnectionService.State.IsLinked ? Visibility.Visible : Visibility.Collapsed;
        if (_disc == null) return;
        _previous = _draft.Copy();
        SelectionLabel.Text = EditingDisc ? "Album rating" : $"Track {_draft.TrackNumber} of {_draft.TrackTotal}";
        var visibility = EditingDisc ? Visibility.Collapsed : Visibility.Visible;
        if (EditingDisc && LyricsTab.IsSelected) EditorTabs.SelectedIndex = 0;
        LyricsTab.Visibility = TitleLabel.Visibility = TitleBox.Visibility = TrackRatingRow.Visibility =
            TrackLabel.Visibility = TrackNumbers.Visibility = SharedArtwork.Visibility = visibility;
        SharedArtwork.IsChecked = !EditingDisc && _disc.SharesArtwork(_draft);
        ArtistLabel.Text = EditingDisc ? "Album artist" : "Artist";
        DiscTip.Visibility = EditingDisc ? Visibility.Visible : Visibility.Collapsed;
        FetchButton.Content = EditingDisc ? "Fetch all tracks" : "Fetch song data";
        DiscButton.IsEnabled = !EditingDisc;
        MoveUp.IsEnabled = !EditingDisc && _draft != _disc.Tracks[0];
        MoveDown.IsEnabled = !EditingDisc && _draft != _disc.Tracks[^1];
        UpdateArtworkAccess();
        RefreshDiscSummary();
    }

    private void RefreshDiscSummary()
    {
        if (_disc == null) return;
        var cd = _disc.Details;
        DiscThumbnail.Source = cd.CoverArtwork?.Preview ?? _placeholderArtwork;
        DiscName.Text = cd.Album.Length > 0 ? cd.Album : "My CD";
        DiscSummary.Text = $"{_disc.Tracks.Count} tracks   •   {FormatLength(cd.Duration)}   •   {cd.Artist}";
    }

    private bool CanEditArtwork => _disc == null || EditingDisc || IndividualArtwork.IsChecked == true;

    private void UpdateArtworkAccess()
    {
        if (!CanEditArtwork && ArtworkTab.IsSelected) EditorTabs.SelectedIndex = 0;
        ArtworkTab.IsEnabled = CanEditArtwork;
        ArtworkTab.ToolTip = CanEditArtwork ? null : "Enable individual track artwork in Options.";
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

    private GridViewColumnHeader? _sortHeader;
    private ListSortDirection _sortDirection;

    private void TrackHeader_Click(object sender, RoutedEventArgs e)
    {
        var header = (GridViewColumnHeader)sender;
        var descending = _sortHeader == header && _sortDirection == ListSortDirection.Ascending;
        SortTracks(header, descending ? ListSortDirection.Descending : ListSortDirection.Ascending);
    }

    private void SortTracks(GridViewColumnHeader header, ListSortDirection direction)
    {
        if (_sortHeader != null) _sortHeader.ContentStringFormat = null;
        _sortHeader = header;
        _sortDirection = direction;
        header.ContentStringFormat = direction == ListSortDirection.Ascending ? "{0} ↑" : "{0} ↓";
        RefreshList(new SortDescription((string)header.Tag, direction));
    }

    private void MoveTrack_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _disc == null || TrackList.SelectedItem is not TrackRow row) return;
        var offset = sender == MoveUp ? -1 : 1;
        if (!_disc.MoveTo(row.Track, row.Number - 1 + offset)) return;
        _discChanged = true;
        LoadDraftIntoEditor(row.Track);
        foreach (var item in _rows) item.Refresh();
        SortTracks(NumberHeader, ListSortDirection.Ascending);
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
        // The picker consumes the mouse click before the ListView sees it.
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
            AppDialogWindow.ShowWarning(this, "Check the metadata", ex.Message);
            return false;
        }
        var picker = new OpenFolderDialog { Title = "Choose where to create the new CD folder" };
        if (picker.ShowDialog(this) != true) return false;

        _isSaving = true;
        try
        {
            var parent = picker.FolderName;
            var completed = RunDiscOperation("Burning CD", "Writing copies and artwork…", async (window, token) =>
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
