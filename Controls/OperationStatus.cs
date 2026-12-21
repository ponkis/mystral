using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mystral.Services;

namespace Mystral.Controls;

internal enum StatusKind { Info, Busy, Success, Warning }

public sealed class OperationStatus : DockPanel
{
    private readonly Image _icon = new() { Width = 12, Height = 12 };
    private readonly BusyWheelImage _wheel = new() { Visibility = Visibility.Collapsed };
    private readonly MarqueeText _message = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.DimGray };

    public OperationStatus()
    {
        RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.HighQuality);
        Children.Add(new Grid
        {
            Width = 16, Height = 16, Margin = new Thickness(0, 0, 6, 0),
            Children = { _icon, _wheel }
        });
        Children.Add(_message);
    }

    internal void Show(string text, StatusKind kind = StatusKind.Info)
    {
        _message.Text = text;
        _message.ToolTip = text;
        _wheel.Visibility = kind == StatusKind.Busy ? Visibility.Visible : Visibility.Collapsed;
        _icon.Visibility = kind == StatusKind.Busy ? Visibility.Collapsed : Visibility.Visible;
        _icon.Source = kind switch
        {
            StatusKind.Busy => null,
            StatusKind.Warning => IconImageSource.LoadSiteImage("Resources/Images/WarningIcon.png"),
            // The checkmark occupies the lower-left quadrant of the ICO frame.
            StatusKind.Success => new CroppedBitmap((BitmapSource)IconImageSource.LoadBestFitFrame(
                "Resources/checkmark.ico", 32), new Int32Rect(0, 16, 16, 16)),
            _ => IconImageSource.LoadBestFitFrame("Resources/Images/info.ico", 16)
        };
    }
}
