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
    private readonly CancellationTokenSource _lifetime = new();
    private readonly MediaSnapshot _track;
    private readonly YouTubeSearchService _search;
    private readonly MusicBrainzService _music;
    private readonly AppSettingsService _settings;
    private readonly Action _openSettings;
    private DownloadProgressWindow? _progress;
    private string? _defaultFolder;
    internal YouTubeMatch[] Matches { get; }
    internal bool HasProgress => _progress != null;

    internal DownloadWindow(MediaSnapshot track, YouTubeMatch[] matches, YouTubeSearchService search,
        MusicBrainzService music, AppSettingsService settings, Action openSettings)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        _track = track;
        Matches = matches;
        _search = search;
        _music = music;
        _settings = settings;
        _openSettings = openSettings;
        TrackName.Text = string.IsNullOrWhiteSpace(track.Artist) ? track.Title : $"{track.Artist} — {track.Title}";
        FileName.Text = AudioTagService.SafeName(TrackName.Text, "", 128);
        RefreshSettings();
        Loaded += async (_, _) => await LoadPageAsync();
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
        var folder = AudioDownloadService.Folder(settings, _track);
        if (folder != _defaultFolder) Folder.Text = _defaultFolder = folder;
        var enabled = AudioDownloadService.CanDownload(settings);
        if (!enabled) _progress?.Close();
        Destination.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        SetupNotice.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        Download.IsEnabled = enabled && Results.SelectedIndex >= 0 && !HasProgress;
    }

    private async Task LoadPageAsync()
    {
        var start = Results.Items.Count;
        Busy.Visibility = Visibility.Visible;
        More.IsEnabled = false;
        var token = _lifetime.Token;
        var rows = await Task.WhenAll(Matches.Skip(start).Take(5).Select(async video =>
            new DownloadRow(video, await _search.ThumbnailAsync(video.Id, token))));
        if (token.IsCancellationRequested) return;
        foreach (var row in rows) Results.Items.Add(row);
        if (start == 0) Results.SelectedIndex = 0;
        else Results.ScrollIntoView(rows[^1]);
        Busy.Visibility = Visibility.Collapsed;
        More.Visibility = Results.Items.Count < Matches.Length ? Visibility.Visible : Visibility.Collapsed;
        More.IsEnabled = true;
    }

    private async void More_Click(object sender, RoutedEventArgs e) => await LoadPageAsync();

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) => RefreshSettings();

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
        var name = string.IsNullOrWhiteSpace(FileName.Text) ? TrackName.Text : FileName.Text.Trim();
        _progress = new DownloadProgressWindow(row, _track, settings, Folder.Text, name, _music) { Owner = this };
        Download.IsEnabled = false;
        _progress.Closed += (_, _) =>
        {
            _progress = null;
            RefreshSettings();
        };
        _progress.Show();
    }

    protected override void OnClosed(EventArgs e)
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        base.OnClosed(e);
    }
}
