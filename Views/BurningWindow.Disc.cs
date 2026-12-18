using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Mystral.Controls;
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

    private sealed class TrackRow(BurnTrackDraft track, BitmapSource placeholder) : INotifyPropertyChanged
    {
        public BurnTrackDraft Track => track;
        public int Number => int.Parse(track.TrackNumber);
        public string Title => track.Title.Length == 0 ? Path.GetFileNameWithoutExtension(track.SourcePath) : track.Title;
        public BitmapSource Cover => track.CoverArtwork?.Preview ?? placeholder;
        public string Length => FormatLength(track.Duration);
        public IEnumerable<BitmapSource?> Stars => Enumerable.Range(1, 5).Select(i =>
            WmpStarSprites.GetStarSprite(i <= track.Rating ? WmpStarSpriteState.UserFilled : WmpStarSpriteState.Empty));
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private TrackRow[] _rows = [];
    private static string FormatLength(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    private void InitializeLibrary()
    {
        TrackStars.RatingSelected += n => { _draft.Rating = TrackStars.UserRating = n; UpdateDirtyState(); };
        AlbumStars.RatingSelected += n => { _draft.AlbumRating = AlbumStars.UserRating = n; UpdateDirtyState(); };
        ArtistStars.RatingSelected += n => { _draft.ArtistRating = ArtistStars.UserRating = n; UpdateDirtyState(); };
        LoadOptions();
        if (_disc == null) return;

        RatingSummary.Visibility = Visibility.Visible;
        PreviewStars.RatingSelected += n =>
        {
            if (EditingDisc) _draft.AlbumRating = AlbumStars.UserRating = n;
            else _draft.Rating = TrackStars.UserRating = n;
            UpdateDirtyState();
        };
        Width = Math.Clamp(SystemParameters.WorkArea.Width - 12, 850, MaxWidth);
        Height = Math.Clamp(SystemParameters.WorkArea.Height - 12, 600, MaxHeight);
        LibraryColumn.Width = new GridLength((Width - 30) * .49);
        Library.Visibility = Visibility.Visible;
        ReplaceSongButton.Visibility = Visibility.Collapsed;
        SaveButton.Content = "Burn CD";
        TrackNumberBox.IsReadOnly = TrackTotalBox.IsReadOnly = true;
        TrackNumbers.ToolTip = "Use Move up and Move down to change the track order.";
        _rows = _disc.Tracks.Select(t => new TrackRow(t, _placeholderArtwork)).ToArray();
        var view = new ListCollectionView(_rows);
        view.SortDescriptions.Add(new SortDescription(nameof(TrackRow.Number), ListSortDirection.Ascending));
        TrackList.ItemsSource = view;
        TrackList.Items.Filter = item =>
        {
            var track = ((TrackRow)item).Track;
            var query = SearchBox.Text.Trim();
            return query.Length == 0 || new[] { track.Title, track.Artist, track.Album, track.Genre, Path.GetFileName(track.SourcePath) }
                .Any(value => value.Contains(query, StringComparison.CurrentCultureIgnoreCase));
        };
        TrackList.Columns[0].SortDirection = ListSortDirection.Ascending;
        RefreshList();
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
        DiscButton.Background = EditingDisc ? new SolidColorBrush(Color.FromRgb(192, 225, 251)) : Brushes.Transparent;
        RefreshDiscSummary();
    }

    private void RefreshDiscSummary()
    {
        if (_disc == null) return;
        var cd = _disc.Details;
        DiscThumbnail.Source = cd.CoverArtwork?.Preview ?? _placeholderArtwork;
        DiscName.Text = cd.Album.Length > 0 ? cd.Album : "My CD";
        DiscSummary.Text = $"{_disc.Tracks.Count} tracks   •   {FormatLength(cd.Duration)}   •   {cd.Artist}";
        MoveUp.IsEnabled = !EditingDisc && _draft != _disc.Tracks[0];
        MoveDown.IsEnabled = !EditingDisc && _draft != _disc.Tracks[^1];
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

    private void RefreshList()
    {
        if (_disc == null) return;
        _refreshing = true;
        try
        {
            ((ListCollectionView)TrackList.ItemsSource).Refresh();
            var current = _rows.FirstOrDefault(r => r.Track == _draft);
            TrackList.SelectedItem = current != null && TrackList.Items.Contains(current) ? current : null;
            MatchCount.Text = $"{TrackList.Items.Count} of {_rows.Length} tracks";
        }
        finally { _refreshing = false; }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshList();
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

    private void MoveTrack_Click(object sender, RoutedEventArgs e)
    {
        if (_disc == null || EditingDisc) return;
        _disc.Move(_draft, sender == MoveUp ? -1 : 1);
        _discChanged = true;
        LoadDraftIntoEditor(_draft);
        foreach (var row in _rows) row.Refresh();
        TrackList.Items.SortDescriptions.Clear();
        foreach (var column in TrackList.Columns) column.SortDirection = null;
        TrackList.Items.SortDescriptions.Add(new SortDescription(nameof(TrackRow.Number), ListSortDirection.Ascending));
        TrackList.Columns[0].SortDirection = ListSortDirection.Ascending;
        RefreshList();
        if (TrackList.SelectedItem != null) TrackList.ScrollIntoView(TrackList.SelectedItem);
    }

    private async void SharedArtwork_Click(object sender, RoutedEventArgs e)
    {
        if (_disc == null || EditingDisc) return;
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
