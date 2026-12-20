using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Mystral.Models;
using Mystral.Services;
using static Mystral.Services.ArtworkTint;

namespace Mystral.Views;

public partial class TurboDownloadWindow : Window
{
    private readonly CancellationTokenSource _lifetime = new();
    private string? _file;
    internal bool Running { get; private set; } = true;

    internal TurboDownloadWindow(Color tint)
    {
        InitializeComponent();
        SetTint(tint);
        Motion.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(-5, 5, TimeSpan.FromMilliseconds(720))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
    }

    internal void SetTint(Color tint)
    {
        Card.Background = new LinearGradientBrush(
            Blend(tint, Colors.White, .94), Blend(tint, Colors.White, .70), 90);
        Card.BorderBrush = new SolidColorBrush(Blend(tint, Colors.White, .43));
        Meter.Foreground = new SolidColorBrush(Blend(tint, Colors.SteelBlue, .55));
    }

    internal async Task RunAsync(DownloadSettings settings, MediaSnapshot track, YouTubeMatch match, DownloadMetadataService metadataService)
    {
        var token = _lifetime.Token;
        var name = AudioDownloadService.FileName(track);
        TrackLabel.Text = name;
        Message.Text = Loc.Get("Downloading");
        var progress = new Progress<double>(value =>
        {
            if (token.IsCancellationRequested || !Running || _file != null) return;
            Meter.IsIndeterminate = false;
            Meter.Value = value;
            Message.Text = value >= 96 ? Loc.Get("ConvertingAudio", settings.Extension[1..].ToUpperInvariant())
                : $"{value:F0}%   ·   {match.Channel}";
        });
        var failed = false;
        try
        {
            _file = await AudioDownloadService.DownloadAsync(settings, match.Id,
                AudioDownloadService.Folder(settings, track), name, progress, token);
            token.ThrowIfCancellationRequested();
            if (settings.FetchMetadata)
            {
                Message.Text = Loc.Get("FetchingSongData");
                Meter.IsIndeterminate = true;
                await metadataService.FetchMetadataAsync(track, _file, File.GetLastWriteTimeUtc(_file), token);
            }
            Message.Text = Loc.Get("DownloadComplete");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            failed = true;
            Message.Text = _file != null ? Loc.Get("DownloadTagMiss")
                : ex is UnauthorizedAccessException or DirectoryNotFoundException ? Loc.Get("TheDestinationFolderIsInvalid")
                : ex is InvalidOperationException ? ex.Message : Loc.Get("DownloadFailed");
        }
        if (token.IsCancellationRequested) return;
        Running = false;
        Meter.Visibility = Visibility.Collapsed;
        Trail.Visibility = Visibility.Collapsed;
        Motion.BeginAnimation(TranslateTransform.YProperty, null);
        if (failed)
        {
            Symbol.Source = (ImageSource)Resources["Error"];
            Message.TextWrapping = TextWrapping.Wrap;
            Message.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            Message.LineHeight = 14;
            Message.MaxHeight = 28;
        }
        else Badge.Visibility = Visibility.Visible;
        Dismiss.ToolTip = Loc.Get("Close");
        Body.ToolTip = Message.Text;
        if (_file != null)
        {
            TrackLabel.Text = Path.GetFileName(_file);
            Body.Cursor = Cursors.Hand;
            Body.ToolTip = $"{Message.Text}\n{_file}";
        }
        try
        {
            await Task.Delay(failed ? 9500 : 6200, token);
            BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300)));
            await Task.Delay(300, token);
            if (!token.IsCancellationRequested) Close();
        }
        catch (OperationCanceledException) { }
    }

    private void Body_Click(object sender, RoutedEventArgs e)
    {
        if (Running || _file == null) return;
        try
        {
            Process.Start(new ProcessStartInfo(System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
                { ArgumentList = { "/select,", _file } });
            Close();
        }
        catch { Message.Text = Loc.Get("CouldNotOpenFolder"); }
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        Motion.BeginAnimation(TranslateTransform.YProperty, null);
        base.OnClosed(e);
    }
}
