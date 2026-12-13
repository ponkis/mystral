using System.Windows.Media.Imaging;

namespace Mystral.Models;

public sealed record ArtworkAsset(byte[] Data, BitmapSource Preview);

/// <summary>
/// An online album cover lookup result carrying both the resolved HTTPS image
/// URL (used by external surfaces such as Discord Rich Presence) and optionally
/// the downloaded image bytes (used by Mystral's local artwork surfaces).
/// </summary>
public sealed record OnlineCoverArtLookupResult(
    byte[]? Data,
    string ImageUrl,
    string Source = "")
{
    public bool HasImageBytes => Data is { Length: > 0 };
    public bool HasImageUrl => !string.IsNullOrWhiteSpace(ImageUrl);
}
