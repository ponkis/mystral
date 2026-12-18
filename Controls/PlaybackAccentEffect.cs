using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace Mystral.Controls;

/// <summary>One animated accent for every transport surface and seek bar in the player.</summary>
internal sealed class PlaybackAccentEffect : ShaderEffect
{
    private static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input", typeof(PlaybackAccentEffect), 0);

    private static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        "Accent", typeof(Point3D), typeof(PlaybackAccentEffect),
        new PropertyMetadata(new Point3D(0, 0.5, 1), PixelShaderConstantCallback(0)));

    private static readonly DependencyProperty StrengthProperty = DependencyProperty.Register(
        "Strength", typeof(double), typeof(PlaybackAccentEffect),
        new PropertyMetadata(0d, PixelShaderConstantCallback(1)));

    private Color? _target;

    public PlaybackAccentEffect()
    {
        PixelShader = new PixelShader
        {
            UriSource = new Uri("pack://application:,,,/Mystral;component/Resources/Shaders/PlaybackAccent.ps")
        };
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(AccentProperty);
        UpdateShaderValue(StrengthProperty);
    }

    internal void SetTint(Color? tint, bool immediate)
    {
        if (!immediate && _target == tint) return;
        _target = tint;

        var accent = tint is { } colorTint ? ResolveAccent(colorTint) : null;
        var strength = accent.HasValue ? 1d : 0d;
        // Keep the last hue while fading back to the unmodified sprites.
        var color = accent ?? (Point3D)GetValue(AccentProperty);
        if (immediate)
        {
            BeginAnimation(AccentProperty, null);
            BeginAnimation(StrengthProperty, null);
            SetValue(AccentProperty, color);
            SetValue(StrengthProperty, strength);
            return;
        }

        var duration = TimeSpan.FromMilliseconds(520);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(AccentProperty, new Point3DAnimation(color, duration) { EasingFunction = ease });
        BeginAnimation(StrengthProperty, new DoubleAnimation(strength, duration) { EasingFunction = ease });
    }

    internal static Point3D? ResolveAccent(Color tint)
    {
        var minimum = Math.Min(tint.R, Math.Min(tint.G, tint.B));
        var maximum = Math.Max(tint.R, Math.Max(tint.G, tint.B));
        var range = maximum - minimum;
        if (range == 0) return null;

        // Use the artwork hue, but let the sprite supply the lightness. Restrict
        // saturation so dark colors stay luminous and pastels keep defined edges.
        var saturation = Math.Clamp(range / (double)maximum, 0.58, 0.96);
        double Channel(byte value) => 1 - saturation * (maximum - value) / range;
        var hue = new Point3D(Channel(tint.R), Channel(tint.G), Channel(tint.B));

        // Lift deep blues off dark glass and keep yellows below the white play symbol.
        var brightness = 0.2126 * hue.X + 0.7152 * hue.Y + 0.0722 * hue.Z;
        if (brightness < 0.34)
        {
            hue += (new Point3D(1, 1, 1) - hue) * ((0.34 - brightness) / (1 - brightness));
        }
        else if (brightness > 0.78)
        {
            hue = (Point3D)((Vector3D)hue * (0.78 / brightness));
        }
        return hue;
    }
}
