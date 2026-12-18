// Rebuild with the Windows SDK from the repo root:
// fxc /T ps_2_0 /E main /Fo Resources\Shaders\PlaybackAccent.ps Resources\Shaders\PlaybackAccent.hlsl
sampler2D surface : register(s0);
float3 accent : register(c0);
float strength : register(c1);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 pixel = tex2D(surface, uv);

    // The WMP enamel runs from deep blue through azure to cyan. In premultiplied
    // RGB, red is its neutral component and blue is its peak. Whites, grays,
    // transparent pixels and the red mute badge all have zero blue chroma.
    float chroma = max(pixel.b - pixel.r, 0);
    float glint = clamp(pixel.g - pixel.r, 0, chroma) - 0.5 * chroma;
    float3 shift = chroma * (accent - float3(0, 0.5, 1));

    // Translate the variation in green into light and shade in the new hue.
    shift.g -= glint;
    shift += max(glint, 0) * (1 - accent) + min(glint, 0) * accent * 0.65;
    return float4(clamp(pixel.rgb + strength * shift, 0, pixel.a), pixel.a);
}
