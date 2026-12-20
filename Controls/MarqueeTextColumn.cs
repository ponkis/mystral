using System.Windows;
using System.Windows.Controls;

namespace Mystral.Controls;

public sealed class MarqueeTextColumn : DataGridTextColumn
{
    protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
    {
        var text = new MarqueeText { Style = ElementStyle };
        text.SetBinding(MarqueeText.TextProperty, Binding);
        return text;
    }
}
