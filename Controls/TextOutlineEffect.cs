using System.Windows;
using System.Windows.Media.Effects;

namespace Mystral.Controls;

public sealed class TextOutlineEffect : ShaderEffect
{
    private static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input", typeof(TextOutlineEffect), 0);

    public TextOutlineEffect()
    {
        PixelShader = new PixelShader
        {
            UriSource = new Uri("pack://application:,,,/Mystral;component/Resources/Shaders/TextOutline.ps")
        };
        DdxUvDdyUvRegisterIndex = 0;
        PaddingLeft = PaddingRight = PaddingTop = PaddingBottom = 2;
        UpdateShaderValue(InputProperty);
    }
}
