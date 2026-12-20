using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Microsoft.Win32;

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
            DenoBox.Clear();
        }
        RefreshDirtyState();
    }

    private void ChooseTool_Click(object sender, RoutedEventArgs e)
    {
        if (AcceptDownloads.IsChecked != true) return;
        var deno = (string)((Button)sender).Tag == "deno";
        var picker = new OpenFileDialog { Filter = deno ? "Deno|deno.exe" : "yt-dlp|*.exe" };
        if (picker.ShowDialog(this) != true) return;
        (deno ? DenoBox : DownloaderBox).Text = picker.FileName;
        RefreshDirtyState();
    }

    private void ResetDeno_Click(object sender, RoutedEventArgs e)
    {
        DenoBox.Clear();
        RefreshDirtyState();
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
        DownloadFolderBox.Clear();
        RefreshDirtyState();
    }
}
