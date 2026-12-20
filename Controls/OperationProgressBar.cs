using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Mystral.Controls;

public sealed class OperationProgressBar : Grid
{
    internal readonly ProgressBar Bar = new()
    {
        Height = 22,
        Minimum = 0,
        Maximum = 100,
        Foreground = Brushes.DodgerBlue
    };
    internal readonly MarqueeText Label = new()
    {
        TextAlignment = TextAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = Brushes.Black,
        FontSize = 11
    };

    public OperationProgressBar()
    {
        Children.Add(Bar);
        Children.Add(Label);
    }
}
