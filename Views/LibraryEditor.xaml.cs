using System.IO;
using System.Windows;
using System.Windows.Controls;
using Mystral.Controls;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

public partial class LibraryEditor : Window
{
    private readonly AudioTagService _tags = new();
    private readonly LibraryTrack _track;
    private readonly DownloadMetadataService _metadata;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly IReadOnlyList<LibraryTrack>? _batch;
    private CancellationTokenSource? _savingBatch;
    private BurnTrackDraft _original = null!;
    private BurnTrackDraft Draft => (BurnTrackDraft)EditorTabs.DataContext;
    internal LibraryTrack? SavedTrack { get; private set; }
    internal bool Skipped { get; private set; }

    internal LibraryEditor(LibraryTrack track, DownloadMetadataService metadata, bool fetch,
        IReadOnlyList<LibraryTrack>? batch = null)
    {
        InitializeComponent();
        _track = track;
        _metadata = metadata;
        _batch = batch;
        if (batch == null)
        {
            FilePath.Text = track.SourcePath;
            Status.Show(Loc.Get("LoadingTrackDetailsAndArtwork"), StatusKind.Busy);
            Loaded += async (_, _) => await LoadAsync(fetch);
        }
        else
        {
            FilePath.Text = Loc.Get("Selected", batch.Count);
            TitleField.Visibility = NumberField.Visibility = TotalField.Visibility =
                LyricsTab.Visibility = FetchButton.Visibility = Visibility.Collapsed;
            AlbumArtistField.Visibility = Visibility.Visible;
            Grid.SetColumnSpan(YearField, 3);
            RemoveCover.Content = Loc.Get("Clear");
            EditorTabs.DataContext = new BurnTrackDraft { SourcePath = "" };
            SetBusy(false, "LibraryShared");
        }
        Closing += (_, e) =>
        {
            if (_savingBatch != null)
            {
                _savingBatch.Cancel();
                Status.Show(Loc.Get("Canceling"), StatusKind.Busy);
                e.Cancel = true;
            }
            else if (!CancelButton.IsEnabled) e.Cancel = true;
        };
        Closed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    private async Task LoadAsync(bool fetch)
    {
        var token = _lifetime.Token;
        try
        {
            _track.CheckUnchanged();
            _original = await _tags.ReadAsync(_track.SourcePath, token);
            if (token.IsCancellationRequested) return;
            var draft = _original.Copy();
            // A tag edit should leave a non-square original picture intact.
            draft.CoverArtworkWasCropped = false;
            draft.Title = _track.Title;
            draft.Artist = _track.Artist;
            EditorTabs.DataContext = draft;
            SetBusy(false, "LibraryReview");
            if (fetch) await FetchAsync();
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            AppDialogWindow.ShowWarning(this, Loc.Get("Library"), ex.Message);
            Skipped = true;
            Close();
        }
    }

    private void SetBusy(bool busy, string message, StatusKind kind = StatusKind.Info)
    {
        EditorTabs.IsEnabled = SaveButton.IsEnabled = FetchButton.IsEnabled = !busy;
        if (!busy) RemoveCover.IsEnabled = Draft.CoverArtwork != null;
        Status.Show(Loc.Get(message), busy ? StatusKind.Busy : kind);
    }

    private async void ChooseCover_Click(object sender, RoutedEventArgs e)
    {
        var path = ArtworkPicker.Choose(this);
        if (path == null) return;
        var token = _lifetime.Token;
        SetBusy(true, "Reading");
        try
        {
            var cover = await ArtworkPicker.LoadAsync(new ImageArtworkLoader(), path, token);
            if (!token.IsCancellationRequested) SetCover(cover);
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            SetBusy(false, "UnsupportedImage", StatusKind.Warning);
            AppDialogWindow.ShowWarning(this, Loc.Get("UnsupportedImage"), ex.Message);
        }
    }

    private void RemoveCover_Click(object sender, RoutedEventArgs e) => SetCover(null);

    private void SetCover(ArtworkAsset? cover)
    {
        var draft = Draft.Copy();
        draft.CoverArtwork = cover;
        draft.CoverArtworkChanged = cover != null || _batch == null;
        EditorTabs.DataContext = draft;
        SetBusy(false, _batch == null ? "LibraryReview" : "LibraryShared");
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        Skipped = true;
        Close();
    }

    private async void Fetch_Click(object sender, RoutedEventArgs e) => await FetchAsync();

    private async Task FetchAsync()
    {
        var draft = Draft.Copy();
        if (string.IsNullOrWhiteSpace(draft.Title) || string.IsNullOrWhiteSpace(draft.Artist))
        {
            EditorTabs.SelectedIndex = 0;
            Status.Show(Loc.Get("LibraryNeedArtist"), StatusKind.Warning);
            (string.IsNullOrWhiteSpace(draft.Title) ? TitleBox : ArtistBox).Focus();
            return;
        }
        SetBusy(true, "FetchingSongData");
        var token = _lifetime.Token;
        try
        {
            var song = MediaSnapshot.Empty with
            {
                HasSession = true, Title = draft.Title.Trim(), Artist = draft.Artist.Trim(),
                Album = draft.Album.Trim(), Duration = draft.Duration
            };
            var complete = await _metadata.PopulateAsync(song, draft, token, refresh: true);
            if (token.IsCancellationRequested) return;
            EditorTabs.DataContext = draft;
            SetBusy(false, complete ? "LibraryReview" : "LibraryPartial", complete ? StatusKind.Success : StatusKind.Warning);
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested) SetBusy(false, "SongDataAndLyricsNotFound", StatusKind.Warning);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_batch != null)
        {
            await SaveBatchAsync(_batch);
            return;
        }
        var draft = Draft;
        draft.LyricsChanged = draft.SynchronizedLyrics != _original.SynchronizedLyrics
            || draft.UnsynchronizedLyrics != _original.UnsynchronizedLyrics;
        SetBusy(true, "Saving");
        CancelButton.IsEnabled = SkipButton.IsEnabled = false;
        try
        {
            await Task.Run(async () =>
            {
                _track.CheckUnchanged();
                await _tags.ReplaceAsync(draft, _track.SavedAt, CancellationToken.None);
                try { SavedTrack = DownloadLibrary.Read(new FileInfo(_track.SourcePath)); }
                catch (Exception) { /* The list will rescan if the saved file cannot be reopened. */ }
            });
            CancelButton.IsEnabled = true;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            CancelButton.IsEnabled = SkipButton.IsEnabled = true;
            SetBusy(false, "LibraryReview", StatusKind.Warning);
            AppDialogWindow.ShowWarning(this, Loc.Get("LibraryEdit"), ex.Message);
        }
    }

    private async Task SaveBatchAsync(IReadOnlyList<LibraryTrack> tracks)
    {
        var changes = Draft;
        try { AudioTagService.ValidateDraft(changes); }
        catch (InvalidDataException ex)
        {
            Status.Show(ex.Message, StatusKind.Warning);
            return;
        }
        if (!changes.CoverArtworkChanged && string.IsNullOrWhiteSpace(changes.AlbumArtist)
            && string.IsNullOrWhiteSpace(changes.Artist) && string.IsNullOrWhiteSpace(changes.Album)
            && string.IsNullOrWhiteSpace(changes.Genre) && string.IsNullOrWhiteSpace(changes.Year))
        {
            Status.Show(Loc.Get("LibraryShared"), StatusKind.Warning);
            return;
        }
        using var saving = _savingBatch = new CancellationTokenSource();
        var token = saving.Token;
        SetBusy(true, "Saving");
        var saved = 0;
        try
        {
            foreach (var track in tracks)
            {
                token.ThrowIfCancellationRequested();
                Status.Show(Loc.Get("TrackProgress", saved + 1, tracks.Count, track.Title), StatusKind.Busy);
                await Task.Run(async () =>
                {
                    track.CheckUnchanged();
                    var draft = await _tags.ReadAsync(track.SourcePath, token);
                    if (DownloadLibrary.ApplySharedEdits(draft, changes))
                        await _tags.ReplaceAsync(draft, track.SavedAt, token);
                }, token);
                saved++;
            }
        }
        catch (Exception ex)
        {
            var reason = token.IsCancellationRequested ? "" : Environment.NewLine + ex.Message;
            AppDialogWindow.ShowWarning(this, Loc.Get("LibraryEdit"),
                Loc.Get("LibraryStopped", saved, tracks.Count) + reason);
        }
        finally { _savingBatch = null; }
        DialogResult = true;
    }
}
