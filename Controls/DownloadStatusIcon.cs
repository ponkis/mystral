using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Mystral.Controls;

public sealed class DownloadStatusIcon : Image
{
    // WMP strips 45221 (transfer) and 45217 (sync) have matching 16 x 34 frames.
    private static readonly BitmapSource[] Frames = LoadFrames("download-status");
    private static readonly BitmapSource[] SyncFrames = LoadFrames("download-sync");

    private static BitmapSource[] LoadFrames(string name)
    {
        var strip = new BitmapImage(new Uri($"pack://application:,,,/Mystral;component/Resources/Images/Playback/{name}.png"));
        return Enumerable.Range(0, 19).Select(i =>
        {
            var frame = new CroppedBitmap(strip, new Int32Rect(i * 16, 0, 16, 34));
            frame.Freeze();
            return frame;
        }).ToArray();
    }

    public DownloadStatusIcon()
    {
        Width = 16;
        Height = 34;
        Source = Frames[18];
        Unloaded += (_, _) => BeginAnimation(SourceProperty, null);
    }

    internal void Start(bool fetching = false) => Play(fetching ? SyncFrames : Frames, 0, 12, true);

    internal void Finish(bool success) => Play(Frames, success ? 15 : 12, 3, false);

    private void Play(BitmapSource[] frames, int first, int count, bool repeat)
    {
        var animation = new ObjectAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(100 * count),
            RepeatBehavior = repeat ? RepeatBehavior.Forever : new RepeatBehavior(1),
            FillBehavior = FillBehavior.Stop
        };
        for (var i = 0; i < count; i++)
            animation.KeyFrames.Add(new DiscreteObjectKeyFrame(frames[first + i], TimeSpan.FromMilliseconds(100 * i)));
        Source = frames[first + count - 1];
        BeginAnimation(SourceProperty, animation);
    }
}
