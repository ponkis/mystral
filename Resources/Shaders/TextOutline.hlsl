// Rebuild with the Windows SDK from the repo root:
// fxc /T ps_2_0 /E main /Fo Resources\Shaders\TextOutline.ps Resources\Shaders\TextOutline.hlsl

sampler2D text : register(s0);
float4 uvStep : register(c0);

// ---- Tuning knobs -------------------------------------------------------
// Sample distance in texels. 1.0 = full 1px stroke (original).
// Lower values (0.5 to 0.8) give a thinner, softer stroke.
#define STROKE_SCALE   0.75

// Contribution of the diagonal samples. 0.65 = original rounded look,
// 0.0 = plus-shaped stroke (thinnest, slightly squarer corners).
#define CORNER_WEIGHT  0.3

// Overall stroke opacity. 1.0 = solid black, lower = lighter stroke.
#define STROKE_OPACITY 0.85
// -------------------------------------------------------------------------

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 glyph = tex2D(text, uv);
    float2 x = uvStep.xy * STROKE_SCALE;
    float2 y = uvStep.zw * STROKE_SCALE;

    float edge = max(tex2D(text, uv + x).a, tex2D(text, uv - x).a);
    edge = max(edge, max(tex2D(text, uv + y).a, tex2D(text, uv - y).a));

    float corners = max(tex2D(text, uv + x + y).a, tex2D(text, uv - x - y).a);
    corners = max(corners, max(tex2D(text, uv + x - y).a, tex2D(text, uv - x + y).a));

    // Composite a black stroke behind the premultiplied glyph.
    float outline = max(edge, CORNER_WEIGHT * corners) * STROKE_OPACITY;
    return float4(glyph.rgb, glyph.a + (1 - glyph.a) * outline);
}