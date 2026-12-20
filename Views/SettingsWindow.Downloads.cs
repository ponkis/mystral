using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Microsoft.Win32;
using Mystral.Services;

namespace Mystral.Views;

public partial class SettingsWindow
{
    internal void ShowDownloadsSection() => CategoriesListBox.SelectedItem = DownloadsCategoryItem;

    private void DownloadLink_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(((Hyperlink)sender).NavigateUri.AbsoluteUri) { UseShellExecute = true }); }
        catch { AppDialogWindow.ShowWarning(this, Loc.Get("Downloads"), Loc.Get("CouldNotOpenBrowser")); }
    }

    private void AcceptDownloads_Click(object sender, RoutedEventArgs e)
    {
        if (AcceptDownloads.IsChecked != true)
        {
            DownloaderBox.Clear();
            FFmpegBox.Clear();
            TurboMode.IsChecked = false;
            DenoBox.Clear();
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
        RefreshDirtyState();
    }

    private async void DetectTools_Click(object sender, RoutedEventArgs e)
    {
        DetectTools.IsEnabled = false;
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
            DetectMessage.Text = missing.Count == 0 ? Loc.Get("ToolsFound") : Loc.Get("ToolsMissing", string.Join(", ", missing));
            RefreshDirtyState();
        }
        catch (Exception) { DetectMessage.Text = Loc.Get("ToolsMissing", "FFmpeg, Deno"); }
        finally
        {
            DetectTools.IsEnabled = true;
            DetectWheel.Visibility = Visibility.Collapsed;
        }
    }

    private void ChooseDownloadFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog();
        if (picker.ShowDialog(this) != true) return;
        DownloadFolderBox.Text = picker.FolderName;
        RefreshDirtyState();
    }

    private void ResetDownloadFolder_Click(object sender, RoutedEventArgs e)
    {
        DownloadFolderBox.Text = AudioDownloadService.DefaultFolder;
        RefreshDirtyState();
    }
}
