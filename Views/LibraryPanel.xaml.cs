using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.VisualBasic.FileIO;
using Mystral.Controls;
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

    private void Pill_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width >= 32) PillShell.Data = PlaybackPill.CreateShellGeometry(e.NewSize.Width);
    }

    internal void Stop() => _scan?.Cancel();

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = LoadFolderAsync(_settings);

    internal async Task LoadFolderAsync(DownloadSettings settings)
    {
        _settings = settings;
        Stop();
        using var scan = _scan = new CancellationTokenSource();
        var selected = SelectedPaths();
        Tracks.UnselectAll();
        _tracks.Clear();
        _view.Refresh();
        UpdateSelection();
        CountText.Text = "";
        EmptyMessage.Text = "";
        try
        {
            var result = await Busy.ShowWhileAsync(
                () => Task.Run(() => DownloadLibrary.Scan(settings, scan.Token), scan.Token), scan.Token);
            if (scan.IsCancellationRequested) return;
            _skipped = result.Skipped;
            _tracks.AddRange(result.Tracks);
            _view.Refresh();
            RestoreSelection(selected);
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
        var selected = SelectedPaths();
        Tracks.UnselectAll();
        _view.Filter = query.Length == 0 ? null : item => ((LibraryTrack)item).Matches(query);
        if (_scan == null) RestoreSelection(selected);
    }

    private HashSet<string> SelectedPaths() =>
        Tracks.SelectedItems.Cast<LibraryTrack>().Select(t => t.SourcePath).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private void RestoreSelection(HashSet<string> paths)
    {
        if (paths.Count > 0)
        {
            foreach (LibraryTrack track in _view)
                if (paths.Contains(track.SourcePath)) Tracks.SelectedItems.Add(track);
        }
        if (Tracks.SelectedItem != null) Tracks.ScrollIntoView(Tracks.SelectedItem);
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
        var count = Tracks.SelectedItems.Count;
        Actions.IsEnabled = count > 0;
        RevealButton.IsEnabled = count == 1;
        PathText.Text = count > 1 ? Loc.Get("Selected", count)
            : (Tracks.SelectedItem as LibraryTrack)?.SourcePath ?? DownloadLibrary.Root(_settings);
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
        if (Tracks.SelectedItems.Count == 1 && Tracks.SelectedItem is LibraryTrack track
            && !DownloadOperation.RevealFile(track.SourcePath))
            AppDialogWindow.ShowWarning(Window.GetWindow(this), Loc.Get("Library"), Loc.Get("CouldNotOpenFolder"));
    }

    private void Edit_Click(object sender, RoutedEventArgs e) => Edit(false);
    private void Fetch_Click(object sender, RoutedEventArgs e) => Edit(true);

    private void Edit(bool fetch)
    {
        var selected = SelectedPaths();
        var tracks = _view.Cast<LibraryTrack>().Where(t => selected.Contains(t.SourcePath)).ToArray();
        if (tracks.Length == 0) return;
        var owner = Window.GetWindow(this);
        if (tracks.Length > 1 && !fetch)
        {
            var batch = new LibraryEditor(tracks[0], Metadata, false, tracks) { Owner = owner };
            if (batch.ShowDialog() == true) _ = LoadFolderAsync(_settings);
            return;
        }

        // Review one lookup at a time, in visible order. Cancel stops the queue.
        var updates = new Dictionary<string, LibraryTrack>();
        var rescan = false;
        for (var i = 0; i < tracks.Length; i++)
        {
            var track = tracks[i];
            var editor = new LibraryEditor(track, Metadata, fetch) { Owner = owner };
            if (tracks.Length > 1)
            {
                editor.Title += " — " + Loc.Get("TrackProgressLabel", i + 1, tracks.Length);
                editor.SkipButton.Visibility = Visibility.Visible;
            }
            if (editor.ShowDialog() != true)
            {
                if (editor.Skipped) continue;
                break;
            }
            if (editor.SavedTrack == null) rescan = true;
            else updates[track.SourcePath] = editor.SavedTrack;
        }
        if (rescan) { _ = LoadFolderAsync(_settings); return; }
        if (updates.Count == 0) return;
        Tracks.UnselectAll();
        for (var i = 0; i < _tracks.Count; i++)
            if (updates.TryGetValue(_tracks[i].SourcePath, out var edited)) _tracks[i] = edited;
        _view.Refresh();
        RestoreSelection(selected);
    }

    private void Delete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        var tracks = Tracks.SelectedItems.Cast<LibraryTrack>().ToArray();
        if (tracks.Length == 0) return;
        var owner = Window.GetWindow(this);
        var paths = string.Join(Environment.NewLine, tracks.Take(5).Select(t => t.SourcePath));
        if (tracks.Length > 5) paths += Environment.NewLine + "…";
        var message = tracks.Length == 1 ? Loc.Get("LibraryDeletePrompt", paths)
            : Loc.Get("LibraryDeleteMany", tracks.Length, paths);
        if (AppDialogWindow.ShowQuestion(owner, Loc.Get("LibraryDelete"), message,
            "Resources/delete.ico") != MessageBoxResult.Yes) return;

        var deleted = new HashSet<LibraryTrack>();
        try
        {
            foreach (var track in tracks)
            {
                track.CheckUnchanged();
                FileSystem.DeleteFile(track.SourcePath, UIOption.AllDialogs, RecycleOption.SendToRecycleBin,
                    UICancelOption.ThrowException);
                deleted.Add(track);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AppDialogWindow.ShowWarning(owner, Loc.Get("LibraryDelete"), ex.Message);
        }
        finally
        {
            _tracks.RemoveAll(deleted.Contains);
            _view.Refresh();
            UpdateSelection();
            UpdateSummary();
        }
    }
}
