// Ink in dark water: slow folds of the cover's colours that loud music stirs and low notes open.
#include "common.hlsli"

float fbm(float2 p)
{
    float s = 0.5 * noise(p);
    p = float2(1.6 * p.x + 1.2 * p.y, 1.6 * p.y - 1.2 * p.x);
    s += 0.25 * noise(p);
    p = float2(1.6 * p.x + 1.2 * p.y, 1.6 * p.y - 1.2 * p.x);
    s += 0.125 * noise(p);
    return s / 0.875;
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = (uv - 0.5) * float2(Frame.x, 1) * (2.6 - 0.16 * Clock.z) + 20;
    float t = Clock.y * 0.13;
    float2 q = float2(fbm(p + float2(0, t)), fbm(p + float2(5.2, 1.3 - t)));
    float open = 2.1 + 1.25 * Sound.x + 0.35 * Clock.z;
    float2 r = float2(fbm(p + open * q + float2(1.7 - t * 0.7, 9.2)), fbm(p + open * q + float2(8.3, 2.8 + t * 0.9)));
    float f = fbm(p + 2.25 * r);

    // threads where the folds turn over
    float thread = pow(1 - abs(2 * frac(f * 3.2 + q.x * 1.4) - 1), 6.5);
    float body = smoothstep(0.30, 0.84, f + 0.26 * (r.x - 0.5));
    float3 tone = palette(saturate(r.y * 1.55 - 0.25));
    float3 c = tone * (0.045 + body * body * (0.78 + 0.28 * Clock.w));
    c += lerp(tone, palette(saturate(q.y * 1.45 - 0.15)), 0.65) * thread * (0.12 + 0.58 * body + 0.40 * Sound.y);
    c += lerp(ColourD.rgb, 1, 0.35) * pow(thread, 3) * body * (0.14 + 0.38 * Sound.z + 0.20 * Clock.z);
    c *= smoothstep(0.10, 0.58, q.x + 0.36 * f);
    return finish(c * (1 - 0.48 * dot(uv - 0.5, uv - 0.5)), uv);
}
