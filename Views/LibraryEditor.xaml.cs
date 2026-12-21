using System.IO;
using System.Windows;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

public partial class LibraryEditor : Window
{
    private readonly AudioTagService _tags = new();
    private readonly LibraryTrack _track;
    private readonly DownloadMetadataService _metadata;
    private readonly CancellationTokenSource _lifetime = new();
    private BurnTrackDraft _original = null!;
    private BurnTrackDraft Draft => (BurnTrackDraft)EditorTabs.DataContext;
    internal LibraryTrack? SavedTrack { get; private set; }

    internal LibraryEditor(LibraryTrack track, DownloadMetadataService metadata, bool fetch)
    {
        InitializeComponent();
        _track = track;
        _metadata = metadata;
        FilePath.Text = track.SourcePath;
        Status.Text = Loc.Get("LoadingTrackDetailsAndArtwork");
        Loaded += async (_, _) => await LoadAsync(fetch);
        Closing += (_, e) => e.Cancel = !CancelButton.IsEnabled;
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
            Close();
        }
    }

    private void SetBusy(bool busy, string message)
    {
        EditorTabs.IsEnabled = SaveButton.IsEnabled = FetchButton.IsEnabled = !busy;
        Status.Text = Loc.Get(message);
    }

    private async void Fetch_Click(object sender, RoutedEventArgs e) => await FetchAsync();

    private async Task FetchAsync()
    {
        var draft = Draft.Copy();
        if (string.IsNullOrWhiteSpace(draft.Title) || string.IsNullOrWhiteSpace(draft.Artist))
        {
            EditorTabs.SelectedIndex = 0;
            Status.Text = Loc.Get("LibraryNeedArtist");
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
            SetBusy(false, complete ? "LibraryReview" : "LibraryPartial");
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested) SetBusy(false, "SongDataAndLyricsNotFound");
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var draft = Draft;
        draft.LyricsChanged = draft.SynchronizedLyrics != _original.SynchronizedLyrics
            || draft.UnsynchronizedLyrics != _original.UnsynchronizedLyrics;
        SetBusy(true, "Saving");
        CancelButton.IsEnabled = false;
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
            CancelButton.IsEnabled = true;
            SetBusy(false, "LibraryReview");
            AppDialogWindow.ShowWarning(this, Loc.Get("LibraryEdit"), ex.Message);
        }
    }
}
