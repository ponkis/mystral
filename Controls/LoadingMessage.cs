using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Mystral.Controls;

// Downloads and Settings share a minimum display time to avoid a flash on fast refreshes.
public sealed class LoadingMessage : Border
{
    private readonly TextBlock _label = new()
    {
        Margin = new Thickness(8, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = new SolidColorBrush(Color.FromRgb(33, 75, 117)),
        TextWrapping = TextWrapping.Wrap
    };
    private int _generation;

    public LoadingMessage()
    {
        Visibility = Visibility.Collapsed;
        Background = Brushes.White;
        Child = new DockPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new BusyWheelImage { Width = 21, Height = 21 }, _label }
        };
    }

    public string Text { get => _label.Text; set => _label.Text = value; }

    internal async Task<T> ShowWhileAsync<T>(Func<Task<T>> load, CancellationToken token = default)
    {
        var generation = ++_generation;
        Visibility = Visibility.Visible;
        try
        {
            var minimum = Task.Delay(350, token);
            var result = await load();
            await minimum;
            token.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            if (generation == _generation) Visibility = Visibility.Collapsed;
        }
    }
}
