using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

internal sealed record DownloadRow(YouTubeMatch Video, BitmapSource? Thumbnail);

public partial class DownloadWindow : Window
{
    private static readonly HtmlHelpService Guide = new(HelpGuide.Download);
    private CancellationTokenSource? _loading;
    private readonly MediaSnapshot _track;
    private readonly YouTubeSearchService _search;
    private readonly Func<MediaSnapshot, YouTubeMatch, DownloadOperation> _createOperation;
    private readonly AppSettingsService _settings;
    private readonly Action _openSettings;
    private DownloadProgressWindow? _progress;
    private string? _defaultFolder;
    private int _count;
    internal YouTubeMatch[] Matches { get; }
    internal bool HasProgress => _progress != null;

    internal DownloadWindow(MediaSnapshot track, YouTubeMatch[] matches, YouTubeSearchService search,
        Func<MediaSnapshot, YouTubeMatch, DownloadOperation> createOperation, AppSettingsService settings, Action openSettings)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        _track = AudioDownloadService.NormalizeTrack(track);
        Matches = matches;
        _search = search;
        _createOperation = createOperation;
        _settings = settings;
        _openSettings = openSettings;
        TrackName.Text = string.IsNullOrWhiteSpace(track.Artist) ? track.Title : $"{track.Artist} — {track.Title}";
        FileName.Text = AudioDownloadService.FileName(_track);
        RefreshSettings();
        Loaded += async (_, _) =>
        {
            var loading = LoadResultsAsync();
            Guide.TryShowFirstTimeWelcome(_settings);
            await loading;
        };
        PreviewKeyDown += (_, e) => HandleGuideKey(this, e, _settings);
    }

    internal static void HandleGuideKey(Window owner, System.Windows.Input.KeyEventArgs e, AppSettingsService settings)
    {
        if (e.Key != System.Windows.Input.Key.F1) return;
        e.Handled = true;
        ShowGuide(owner, settings);
    }

    internal static void ShowGuide(Window owner, AppSettingsService settings)
    {
        if (!Guide.TryOpenGuide(settings))
            AppDialogWindow.ShowWarning(owner, Loc.Get("DownloadGuide"), Loc.Get("DownloadGuideUnavailable"));
    }

    internal void BringForward()
    {
        Window window = _progress is null ? this : _progress;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    internal void RefreshSettings()
    {
        var settings = _settings.Settings.Downloads;
        ExtensionLabel.Text = settings.Extension;
        var folder = AudioDownloadService.Folder(settings, _track);
        if (folder != _defaultFolder) Folder.Text = _defaultFolder = folder;
        var enabled = AudioDownloadService.CanDownload(settings);
        if (!enabled) _progress?.Close();
        Destination.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        SetupNotice.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        Download.IsEnabled = enabled && Results.SelectedIndex >= 0 && !HasProgress;
        var count = Math.Min(Matches.Length, settings.ResultCount);
        if (_count == count) return;
        _count = count;
        // Aero's scroll presenter reserves one DIP on each edge.
        Results.Height = Math.Min(3, count) * DownloadRowHeight + 2;
        if (IsLoaded) _ = LoadResultsAsync();
    }

    public const double DownloadRowHeight = 76;

    private async Task LoadResultsAsync()
    {
        _loading?.Cancel();
        using var loading = new CancellationTokenSource();
        _loading = loading;
        var token = loading.Token;
        var selected = Math.Clamp(Results.SelectedIndex, 0, Math.Max(0, _count - 1));
        Results.ItemsSource = null;
        Busy.Visibility = Visibility.Visible;
        try
        {
            var buffer = Task.Delay(350, token);
            var rows = await Task.WhenAll(Matches.Take(_count).Select(async video =>
                new DownloadRow(video, await _search.ThumbnailAsync(video.Id, token))));
            await buffer;
            token.ThrowIfCancellationRequested();
            Results.ItemsSource = rows;
            if (rows.Length > 0)
            {
                Results.SelectedIndex = selected;
                Results.ScrollIntoView(rows[selected]);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (_loading == loading)
            {
                _loading = null;
                Busy.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) =>
        Download.IsEnabled = Results.SelectedIndex >= 0 && !HasProgress
            && AudioDownloadService.CanDownload(_settings.Settings.Downloads);

    private void Settings_Click(object sender, RoutedEventArgs e) => _openSettings();

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog();
        if (picker.ShowDialog(this) == true) Folder.Text = picker.FolderName;
    }

    private void Download_Click(object sender, RoutedEventArgs e)
    {
        var settings = _settings.Settings.Downloads;
        if (HasProgress || Results.SelectedItem is not DownloadRow row || !AudioDownloadService.CanDownload(settings))
            return;
        var name = string.IsNullOrWhiteSpace(FileName.Text) ? AudioDownloadService.FileName(_track) : FileName.Text.Trim();
        var target = AudioDownloadService.TargetPath(Folder.Text, name, settings.Extension);
        if (File.Exists(target) && !AppDialogWindow.ShowAction(this, Loc.Get("Download"),
                Loc.Get("DownloadConflict", Path.GetFileName(target)), Loc.Get("SaveNumberedCopy"), isWarning: true))
            return;
        _progress = new DownloadProgressWindow(row, settings, Folder.Text, name, _createOperation(_track, row.Video)) { Owner = this };
        Download.IsEnabled = false;
        _progress.PreviewKeyDown += (window, args) => HandleGuideKey((Window)window, args, _settings);
        _progress.Closed += (_, _) =>
        {
            _progress = null;
            RefreshSettings();
        };
        _progress.Show();
    }

    protected override void OnClosed(EventArgs e)
    {
        _loading?.Cancel();
        base.OnClosed(e);
    }
}
