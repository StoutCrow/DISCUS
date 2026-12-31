// Bars standing around a ring, low notes at the top, the same on both sides.
#include "common.hlsli"

static const float COUNT = 44;

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = (uv - 0.5) * float2(Frame.x, 1) * 2;
    float r = length(p);
    float around = abs(atan2(p.x, -p.y)) / PI * COUNT;
    float i = min(floor(around), COUNT - 1);
    float band = (i + 0.5) / COUNT;
    float v = level(band, 0);
    float px = 2 / Frame.y;

    float inner = 0.50 + 0.03 * Clock.z;
    float outer = inner + 0.025 + 0.46 * v;
    float side = abs(around - i - 0.5) * r * PI / COUNT;
    float half0 = 0.30 * inner * PI / COUNT;
    float bar = (1 - smoothstep(half0 - px, half0 + px, side))
        * smoothstep(inner - px, inner + px, r) * (1 - smoothstep(outer - px, outer + px, r));

    float3 colour = palette(band);
    float3 c = lerp(ColourA.rgb, ColourC.rgb, uv.y) * 0.05;
    c += colour * bar * (0.55 + 0.55 * v);
    c += colour * v * 0.20 * exp(-7 * abs(r - outer)) * step(inner, r);
    c += ColourB.rgb * 0.35 * (1 - smoothstep(px, 2.5 * px, abs(r - inner + 0.02)));
    return finish(soften(c), uv);
}
