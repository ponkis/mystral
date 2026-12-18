using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mystral.Models;

namespace Mystral.Services;

public sealed class ImageArtworkLoader
{
    public async Task<ArtworkAsset> LoadFileAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var data = await File.ReadAllBytesAsync(path, cancellationToken);
        return await LoadAsync(data, cancellationToken);
    }

    public Task<ArtworkAsset> LoadAsync(byte[] data, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0)
        {
            throw new InvalidDataException("The selected image is empty.");
        }

        return Task.Run(() => Load(data, cancellationToken), cancellationToken);
    }

    // Crop the actual front-cover bytes as well as the preview. Some files
    // have a wide cover inside a square PNG with transparent padding.
    internal static ArtworkAsset CropCover(ArtworkAsset art)
    {
        var image = art.Preview;
        var bounds = VisibleBounds(image);
        var size = Math.Min(bounds.Width, bounds.Height);
        if (image.PixelWidth == size && image.PixelHeight == size) return art;

        // A CroppedBitmap retains the source decoder, which can belong to
        // another dispatcher even when its frame is frozen.
        var rect = new Int32Rect(bounds.X + (bounds.Width - size) / 2,
            bounds.Y + (bounds.Height - size) / 2, size, size);
        var stride = checked((size * image.Format.BitsPerPixel + 7) / 8);
        var pixels = new byte[checked(size * stride)];
        image.CopyPixels(rect, pixels, stride, 0);
        var crop = BitmapSource.Create(size, size, 96, 96, image.Format, image.Palette, pixels, stride);
        crop.Freeze();
        BitmapEncoder encoder = art.Data is [0xff, 0xd8, ..]
            ? new JpegBitmapEncoder { QualityLevel = 95 }
            : new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(crop, null, null, null));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return new ArtworkAsset(stream.ToArray(), crop);
    }

    private static Int32Rect VisibleBounds(BitmapSource image)
    {
        var width = image.PixelWidth;
        var height = image.PixelHeight;
        var full = new Int32Rect(0, 0, width, height);
        if (image.Format == PixelFormats.Bgr24 || image.Format == PixelFormats.Bgr32
            || image.Format == PixelFormats.Gray8) return full;

        var source = image.Format == PixelFormats.Bgra32 || image.Format == PixelFormats.Pbgra32
            ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var stride = checked(width * 4);
        var pixels = new byte[checked(stride * height)];
        source.CopyPixels(pixels, stride, 0);
        int left = width, right = -1, top = height, bottom = -1;
        for (var y = 0; y < height; y++)
        {
            var row = y * stride + 3;
            int start = 0, end = width - 1;
            while (start < width && pixels[row + start * 4] == 0) start++;
            if (start == width) continue;
            while (end > start && pixels[row + end * 4] == 0) end--;
            top = Math.Min(top, y);
            bottom = y;
            left = Math.Min(left, start);
            right = Math.Max(right, end);
        }
        return right < left ? full : new Int32Rect(left, top, right - left + 1, bottom - top + 1);
    }

    public BitmapSource LoadApplicationImage(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Resources", "Images", fileName);
        return Load(File.ReadAllBytes(path), CancellationToken.None).Preview;
    }

    internal static ArtworkAsset Load(byte[] data, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            using var stream = new MemoryStream(data, writable: false);
            var decoder = BitmapDecoder.Create(
                stream,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0
                || decoder.Frames[0].PixelWidth <= 0
                || decoder.Frames[0].PixelHeight <= 0)
            {
                throw new InvalidDataException("The selected file does not contain a valid image.");
            }

            BitmapSource preview = decoder.Frames[0];
            if (!preview.IsFrozen)
            {
                preview.Freeze();
            }

            return new ArtworkAsset(data, preview);
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex) when (ex is NotSupportedException
                                   or FileFormatException
                                   or ArgumentException
                                   or IOException)
        {
            throw new InvalidDataException("The selected file is not a supported image.", ex);
        }
    }
}
