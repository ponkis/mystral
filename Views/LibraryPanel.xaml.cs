using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.VisualBasic.FileIO;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

public partial class LibraryPanel : UserControl
{
    private readonly List<LibraryTrack> _tracks = [];
    private readonly ListCollectionView _view;
    private DownloadSettings _settings = new();
    private CancellationTokenSource? _scan;
    private int _skipped;
    internal DownloadMetadataService Metadata { private get; set; } = null!;

    public LibraryPanel()
    {
        InitializeComponent();
        _view = new ListCollectionView(_tracks);
        Tracks.ItemsSource = _view;
    }

    internal void Stop() => _scan?.Cancel();

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = LoadFolderAsync(_settings);

    internal async Task LoadFolderAsync(DownloadSettings settings)
    {
        _settings = settings;
        Stop();
        using var scan = _scan = new CancellationTokenSource();
        var selected = (Tracks.SelectedItem as LibraryTrack)?.SourcePath;
        _tracks.Clear();
        _view.Refresh();
        UpdateSelection();
        CountText.Text = "";
        EmptyMessage.Text = Loc.Get("LoadingTrackDetailsAndArtwork");
        try
        {
            var result = await Task.Run(() => DownloadLibrary.Scan(settings, scan.Token), scan.Token);
            if (scan.IsCancellationRequested) return;
            _skipped = result.Skipped;
            _tracks.AddRange(result.Tracks);
            _view.Refresh();
            Select(_tracks.FirstOrDefault(t => t.SourcePath == selected));
        }
        catch (OperationCanceledException) when (scan.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!scan.IsCancellationRequested) EmptyMessage.Text = Loc.Get("CouldNotOpenFolder");
        }
        finally
        {
            if (_scan == scan) _scan = null;
        }
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text.Trim();
        _view.Filter = query.Length == 0 ? null : item => ((LibraryTrack)item).Matches(query);
        if (_scan == null) UpdateSummary();
    }

    private void Select(LibraryTrack? track)
    {
        if (track != null && _view.Contains(track))
        {
            Tracks.SelectedItem = track;
            Tracks.ScrollIntoView(track);
        }
        UpdateSelection();
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        CountText.Text = $"{_view.Count} / {_tracks.Count}";
        if (_skipped > 0) CountText.Text += "   " + Loc.Get("LibrarySkipped", _skipped);
        EmptyMessage.Text = _view.Count > 0 ? "" :
            Loc.Get(_tracks.Count == 0 ? "LibraryEmpty" : "LibraryNoMatch");
    }

    private void Tracks_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelection();

    private void UpdateSelection()
    {
        var selected = Tracks.SelectedItem as LibraryTrack;
        Actions.IsEnabled = selected != null;
        PathText.Text = selected?.SourcePath ?? DownloadLibrary.Root(_settings);
    }

    private void Tracks_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(Tracks, source) is DataGridRow)
            Edit(false);
    }

    private void Tracks_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat || e.OriginalSource is not DependencyObject source
            || ItemsControl.ContainerFromElement(Tracks, source) is not DataGridRow) return;
        if (e.Key == Key.Enter) { e.Handled = true; Edit(false); }
        else if (e.Key == Key.Delete) { e.Handled = true; DeleteSelected(); }
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (Tracks.SelectedItem is LibraryTrack track && !DownloadOperation.RevealFile(track.SourcePath))
            AppDialogWindow.ShowWarning(Window.GetWindow(this), Loc.Get("Library"), Loc.Get("CouldNotOpenFolder"));
    }

    private void Edit_Click(object sender, RoutedEventArgs e) => Edit(false);
    private void Fetch_Click(object sender, RoutedEventArgs e) => Edit(true);

    private void Edit(bool fetch)
    {
        if (Tracks.SelectedItem is not LibraryTrack track) return;
        var editor = new LibraryEditor(track, Metadata, fetch) { Owner = Window.GetWindow(this) };
        if (editor.ShowDialog() != true) return;
        var index = _tracks.IndexOf(track);
        if (index < 0) return;
        if (editor.SavedTrack == null) { _ = LoadFolderAsync(_settings); return; }
        _tracks[index] = editor.SavedTrack;
        _view.Refresh();
        Select(editor.SavedTrack);
    }

    private void Delete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        if (Tracks.SelectedItem is not LibraryTrack track) return;
        var owner = Window.GetWindow(this);
        if (AppDialogWindow.ShowQuestion(owner, Loc.Get("LibraryDelete"),
            Loc.Get("LibraryDeletePrompt", track.SourcePath), "Resources/delete.ico") != MessageBoxResult.Yes) return;
        try
        {
            track.CheckUnchanged();
            FileSystem.DeleteFile(track.SourcePath, UIOption.AllDialogs, RecycleOption.SendToRecycleBin,
                UICancelOption.ThrowException);
            _tracks.Remove(track);
            _view.Refresh();
            UpdateSummary();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AppDialogWindow.ShowWarning(owner, Loc.Get("LibraryDelete"), ex.Message);
        }
    }
}
