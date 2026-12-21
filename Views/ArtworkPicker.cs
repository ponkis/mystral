using System.Windows;
using Microsoft.Win32;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

internal static class ArtworkPicker
{
    internal static string? Choose(Window owner, bool disc = false)
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.Get(disc ? "ChooseCDArtwork" : "ChooseCoverArtwork"),
            CheckFileExists = true,
            Multiselect = false,
            Filter = Loc.Get("ImageFiles") + "|*.png;*.jpg;*.jpeg;*.jfif;*.bmp;*.gif;*.tif;*.tiff;*.webp|" + Loc.Get("AllFiles") + "|*.*"
        };
        return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
    }

    internal static async Task<ArtworkAsset> LoadAsync(ImageArtworkLoader loader, string path,
        CancellationToken token, bool disc = false)
    {
        var artwork = await loader.LoadFileAsync(path, token);
        return disc ? artwork : await Task.Run(() => ImageArtworkLoader.CropCover(artwork), token);
    }
}
