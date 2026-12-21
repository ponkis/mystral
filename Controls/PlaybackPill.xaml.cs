using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Mystral.Models;

namespace Mystral.Controls;

public partial class PlaybackPill : UserControl
{
    public PlaybackPill()
    {
        InitializeComponent();
        SetPlaybackState(MediaSnapshot.Empty);
    }

    private void Shell_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Keep the end caps and raised bezel circular as the wings grow in fullscreen.
        var width = e.NewSize.Width;
        if (width < 32) return;
        Shell.Data = CreateShellGeometry(width);
    }

    internal static Geometry CreateShellGeometry(double width) =>
        Geometry.Combine(
            new RectangleGeometry(new Rect(0.5, 10.5, width - 1, 30), 15, 15),
            new EllipseGeometry(new Point(width / 2, 25.5), 23.5, 23.5),
            GeometryCombineMode.Union, null);

    internal void ShowDownload(bool show)
    {
        DownloadButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ActionsColumn.Width = new GridLength(show ? 3 : 2, GridUnitType.Star);
        InfoButton.Width = show ? 21 : 25;
        foreach (var button in new[] { LyricsButton, InfoButton, StopButton, DownloadButton })
        {
            var image = (Image)button.Content;
            image.Width = image.Height = show ? 21 : 25;
        }
    }

    internal void SetPlaybackState(MediaSnapshot snapshot)
    {
        PreviousButton.IsEnabled = snapshot.CanPrevious;
        NextButton.IsEnabled = snapshot.CanNext;
        PlayPauseButton.IsEnabled = snapshot.CanPlay || snapshot.CanPause;
        PlayPauseButton.ToolTip = snapshot.IsPlaying ? Loc.Get("Pause") : Loc.Get("Play");
        PlayPauseIcon.Source = (ImageSource)Resources[snapshot.IsPlaying ? "Pause" : "Play"];
        StopButton.IsEnabled = snapshot.CanStop;
    }

    internal void SetVolumeIcon(double volume, bool muted)
    {
        VolumeIcon.Source = (ImageSource)Resources[muted || volume <= 0 ? "Muted" : volume switch
        {
            <= 33 => "Low",
            <= 66 => "Mid",
            _ => "High"
        }];
        VolumeButton.ToolTip = muted ? Loc.Get("Unmute") : Loc.Get("Mute");
    }
}
