using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Mystral.Services;

namespace Mystral.Views;

public partial class SettingsWindow
{
    internal void ShowDownloadsSection() => CategoriesListBox.SelectedItem = DownloadsCategoryItem;

    private static string ReadPath(TextBox field) => field.Text.Trim().Trim('"');

    private void DownloadPath_Changed(object sender, TextChangedEventArgs e)
    {
        if (_isLoadingSettings) return;
        if ((sender == FFmpegBox || sender == DenoBox) && DetectTools.IsEnabled)
        {
            DetectMessage.Text = "FFmpeg, Deno";
            DetectIcon.Source = IconImageSource.LoadBestFitFrame("Resources/Images/info.ico", 16);
        }
        RefreshDirtyState();
    }

    private void DownloadHelp_Click(object sender, RoutedEventArgs e) => DownloadWindow.ShowGuide(this, _settingsService);

    private void Terms_Click(object sender, RoutedEventArgs e) => AppDialogWindow.ShowDownloadTerms(this, false);

    private void AcceptDownloads_Click(object sender, RoutedEventArgs e)
    {
        if (AcceptDownloads.IsChecked == true)
            AcceptDownloads.IsChecked = AppDialogWindow.ShowDownloadTerms(this, true);
        if (AcceptDownloads.IsChecked == true)
            ToolPaths.BringIntoView();
        else
        {
            DownloaderBox.Text = FFmpegBox.Text = DenoBox.Text = "";
            TurboMode.IsChecked = false;
            DetectMessage.Text = "FFmpeg, Deno";
            DetectIcon.Source = IconImageSource.LoadBestFitFrame("Resources/Images/info.ico", 16);
        }
        RefreshDirtyState();
    }

    private void ChooseTool_Click(object sender, RoutedEventArgs e)
    {
        if (AcceptDownloads.IsChecked != true) return;
        var tool = (string)((Button)sender).Tag;
        var picker = new OpenFileDialog { Filter = tool == "yt-dlp" ? "yt-dlp|*.exe" : $"{tool}|{tool}.exe" };
        if (picker.ShowDialog(this) != true) return;
        var box = tool switch { "ffmpeg" => FFmpegBox, "deno" => DenoBox, _ => DownloaderBox };
        box.Text = picker.FileName;
    }

    private async void DetectTools_Click(object sender, RoutedEventArgs e)
    {
        if (AcceptDownloads.IsChecked != true || !DetectTools.IsEnabled) return;
        DetectTools.IsEnabled = false;
        DetectIcon.Visibility = Visibility.Collapsed;
        DetectWheel.Visibility = Visibility.Visible;
        DetectMessage.Text = Loc.Get("DetectingTools");
        var oldDeno = DenoBox.Text;
        var oldFFmpeg = FFmpegBox.Text;
        try
        {
            var buffer = Task.Delay(500);
            var tools = await Task.Run(AudioDownloadService.DetectTools);
            await buffer;
            if (_isWindowClosed || AcceptDownloads.IsChecked != true) return;
            if (tools.FFmpeg.Length > 0 && FFmpegBox.Text == oldFFmpeg) FFmpegBox.Text = tools.FFmpeg;
            if (tools.Deno.Length > 0 && DenoBox.Text == oldDeno) DenoBox.Text = tools.Deno;
            var missing = new List<string>();
            if (tools.FFmpeg.Length == 0) missing.Add("FFmpeg");
            if (tools.Deno.Length == 0) missing.Add("Deno");
            // The checkmark is an overlay in the lower-left quadrant of its ICO frame.
            DetectIcon.Source = missing.Count == 0
                ? new CroppedBitmap((BitmapSource)IconImageSource.LoadBestFitFrame("Resources/checkmark.ico", 32),
                    new Int32Rect(0, 16, 16, 16))
                : IconImageSource.LoadSiteImage("Resources/Images/WarningIcon.png");
            DetectMessage.Text = missing.Count == 0 ? Loc.Get("ToolsFound") : Loc.Get("ToolsMissing", string.Join(", ", missing));
            RefreshDirtyState();
        }
        catch (Exception)
        {
            DetectIcon.Source = IconImageSource.LoadSiteImage("Resources/Images/WarningIcon.png");
            DetectMessage.Text = Loc.Get("ToolsMissing", "FFmpeg, Deno");
        }
        finally
        {
            DetectTools.IsEnabled = true;
            DetectWheel.Visibility = Visibility.Collapsed;
            DetectIcon.Visibility = Visibility.Visible;
        }
    }

    private void ChooseDownloadFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog();
        if (picker.ShowDialog(this) != true) return;
        DownloadFolderBox.Text = picker.FolderName;
    }

    private void ResetDownloadFolder_Click(object sender, RoutedEventArgs e)
    {
        DownloadFolderBox.Text = AudioDownloadService.DefaultFolder;
    }
}
