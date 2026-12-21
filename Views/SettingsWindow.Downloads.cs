using System.Windows;
using System.Windows.Controls;
using Mystral.Controls;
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
            DetectStatus.Show("FFmpeg, Deno");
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
            DetectStatus.Show("FFmpeg, Deno");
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
        DetectStatus.Show(Loc.Get("DetectingTools"), StatusKind.Busy);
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
            if (missing.Count == 0) DetectStatus.Show(Loc.Get("ToolsFound"), StatusKind.Success);
            else DetectStatus.Show(Loc.Get("ToolsMissing", string.Join(", ", missing)), StatusKind.Warning);
            RefreshDirtyState();
        }
        catch (Exception)
        {
            DetectStatus.Show(Loc.Get("ToolsMissing", "FFmpeg, Deno"), StatusKind.Warning);
        }
        finally
        {
            DetectTools.IsEnabled = true;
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
