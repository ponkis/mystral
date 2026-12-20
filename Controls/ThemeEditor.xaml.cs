using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ColorPicker.Models;
using Mystral.Models;

namespace Mystral.Controls;

public partial class ThemeEditor : UserControl
{
    // Sampled below the reflection on each glass tile.
    private static readonly (string Name, string Hex)[] Presets =
    [
        ("Default", "#D4E9FF"), ("Graphite", "#626262"), ("Blue", "#6592EB"),
        ("Teal", "#8ACAD6"), ("Red", "#DE5B5D"), ("Orange", "#FFA251"),
        ("Pink", "#FDBAF6"), ("Frost", "#E8F1F1")
    ];

    private bool _updating = true;
    private Color _customColor;
    private Color _mixerColor;

    public ThemeEditor()
    {
        InitializeComponent();
        foreach (var (name, hex) in Presets)
        {
            var uri = new Uri($"pack://application:,,,/Mystral;component/Resources/Images/Theme/{name}.png");
            Palette.Children.Insert(Palette.Children.Count - 1, new RadioButton
            {
                Content = Loc.Get(name),
                Tag = hex,
                Background = new ImageBrush(new BitmapImage(uri))
            });
        }
    }

    internal event Action<Color?>? ThemeChanged;
    internal event Action<int>? GlassChanged;

    internal string PlayerThemeColor => Automatic.IsChecked == true ? string.Empty : Format(_mixerColor);
    internal int GlassTransparency => (int)Math.Round(Transparency.Value);
    internal bool TransparencyEnabled => EnableTransparency.IsChecked == true;

    internal void LoadSettings(AppearanceSettings settings)
    {
        _updating = true;
        var hex = AppearanceSettings.NormalizePlayerThemeColor(settings.PlayerThemeColor);
        var preset = Palette.Children.OfType<RadioButton>().FirstOrDefault(button => hex == button.Tag as string);
        var selected = hex.Length == 0 ? Automatic : preset ?? Custom;
        selected.IsChecked = true;
        SetCustomColor(Parse(selected == Custom ? hex : AppearanceSettings.DefaultPlayerThemeColor));
        SetMixerColor(preset == null ? _customColor : Parse(hex));
        EnableTransparency.IsChecked = settings.EnableTransparency;
        Transparency.Value = AppearanceSettings.NormalizeGlassTransparency(settings.GlassTransparency);
        ResetTransparency.IsEnabled = GlassTransparency != AppearanceSettings.DefaultGlassTransparency;
        _updating = false;
    }

    private static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static string Format(Color color) => AppearanceSettings.FormatPlayerThemeColor(color.R, color.G, color.B);

    private void Swatch_Checked(object sender, RoutedEventArgs e)
    {
        if (_updating || e.OriginalSource is not RadioButton button)
            return;

        _updating = true;
        SetMixerColor(button.Tag is string hex ? Parse(hex) : _customColor);
        _updating = false;
        ThemeChanged?.Invoke(button == Automatic ? null : _mixerColor);
    }

    private void Custom_Click(object sender, RoutedEventArgs e) => Mixer.IsExpanded = true;

    private void Mixer_Expanded(object sender, RoutedEventArgs e)
    {
        Dispatcher.InvokeAsync(() => MixerContents.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void SetCustomColor(Color color)
    {
        _customColor = color;
        Custom.Background = new SolidColorBrush(color);
    }

    private void SetMixerColor(Color color, bool fromSliders = false)
    {
        _mixerColor = color;
        // Keep the slider positions during a drag, including the hue of a gray
        // and the saturation of black. RGB cannot carry those values.
        if (!fromSliders)
        {
            var (h, s, v) = ColorSpaceHelper.RgbToHsv(color.R, color.G, color.B);
            if (s > 0)
                Hue.Value = h;
            Saturation.Value = s * 100;
            Brightness.Value = v * 100 / 255;
        }

        var hue = Hue.Value;
        var saturation = Saturation.Value / 100;
        var brightness = Brightness.Value / 100;
        Saturation.Background = new LinearGradientBrush(
            FromHsv(hue, 0, brightness), FromHsv(hue, 1, brightness), 0);
        Brightness.Background = new LinearGradientBrush(Colors.Black, FromHsv(hue, saturation, 1), 0);
        ColorSample.Background = new SolidColorBrush(color);
    }

    private static Color FromHsv(double hue, double saturation, double brightness)
    {
        var (r, g, b) = ColorSpaceHelper.HsvToRgb(hue % 360, saturation, brightness);
        return Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
    }

    private void MixColor(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating)
            return;

        var color = FromHsv(Hue.Value, Saturation.Value / 100, Brightness.Value / 100);
        _updating = true;
        SetCustomColor(color);
        Custom.IsChecked = true;
        SetMixerColor(color, fromSliders: true);
        _updating = false;
        ThemeChanged?.Invoke(color);
    }

    private void TransparencyChanged(object sender, RoutedEventArgs e)
    {
        if (_updating)
            return;

        ResetTransparency.IsEnabled = GlassTransparency != AppearanceSettings.DefaultGlassTransparency;
        GlassChanged?.Invoke(TransparencyEnabled ? GlassTransparency : AppearanceSettings.MinimumGlassTransparency);
    }

    private void ResetTransparency_Click(object sender, RoutedEventArgs e) =>
        Transparency.Value = AppearanceSettings.DefaultGlassTransparency;
}
