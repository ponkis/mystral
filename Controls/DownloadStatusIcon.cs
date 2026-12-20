using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Mystral.Controls;

public sealed class DownloadStatusIcon : Image
{
    // WMP strip 45221. Each frame includes the full travel of the arrow.
    private static readonly BitmapSource[] Frames = LoadFrames();

    private static BitmapSource[] LoadFrames()
    {
        var strip = new BitmapImage(new Uri("pack://application:,,,/Mystral;component/Resources/Images/Playback/download-status.png"));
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

    internal void Start() => Play(0, 12, true);

    internal void Finish(bool success) => Play(success ? 15 : 12, 3, false);

    private void Play(int first, int count, bool repeat)
    {
        var animation = new ObjectAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(100 * count),
            RepeatBehavior = repeat ? RepeatBehavior.Forever : new RepeatBehavior(1),
            FillBehavior = FillBehavior.Stop
        };
        for (var i = 0; i < count; i++)
            animation.KeyFrames.Add(new DiscreteObjectKeyFrame(Frames[first + i], TimeSpan.FromMilliseconds(100 * i)));
        Source = Frames[first + count - 1];
        BeginAnimation(SourceProperty, animation);
    }
}
