// A calculator's display: each column is a band, lit from the bottom, with a fading ghost above.
#include "common.hlsli"

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 cells = float2(floor(18 * Frame.x), 18);
    float2 at = uv * cells;
    float2 cell = floor(at);
    float2 inside = abs(frac(at) - 0.5);
    float px = cells.y / Frame.y;
    float dot0 = 1 - smoothstep(0.40 - px, 0.40 + px, max(inside.x, inside.y));

    float band = (cell.x + 0.5) / cells.x;
    float high = (cells.y - cell.y - 0.5) / cells.y;
    float now = level(band, 0) * 0.94;
    float ghost = now;
    [unroll] for (int i = 1; i <= 6; i++)
        ghost = max(ghost, level(band, float(i) * 0.03) * 0.94 - float(i) * 0.055);

    float lit = step(high, now);
    float top = step(high, now) * step(now, high + 1 / cells.y);
    float trail = step(high, ghost) * (1 - lit);
    float3 colour = palette(saturate(high * 0.9 + 0.1 * band));
    float3 c = lerp(ColourA.rgb, ColourC.rgb, uv.y) * 0.05;
    c += colour * dot0 * (0.045 + 0.24 * trail + lit * (0.72 + 0.22 * Clock.z) + 0.30 * top);
    return finish(soften(c), uv);
}
