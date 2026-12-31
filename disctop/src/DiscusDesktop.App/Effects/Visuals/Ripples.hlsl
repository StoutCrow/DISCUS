// The cover lying under water: low notes send rings out from the middle, high ones make the surface shiver.
#include "common.hlsli"

float surface(float r)
{
    float ring = 5.0 * swell(r * 0.42) * exp(-0.75 * r);
    float pulseWave = 0.22 * Clock.z * sin(r * 16 - Clock.y * 5) * exp(-1.4 * r);
    return ring + pulseWave;
}

float3 art(float2 q)
{
    return Frame.w > 0.5 ? tex2Dlod(Cover, float4(q * 0.5 + 0.5, 0, 0)).rgb : palette(saturate(0.5 + 0.35 * q.x + 0.35 * q.y)) * 0.72;
}

float3 blur(float2 q)
{
    return Frame.w > 0.5 ? tex2Dlod(Wide, float4(q * 0.5 + 0.5, 0, 0)).rgb : art(q);
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = (uv - 0.5) * float2(Frame.x, 1) * 2;
    float r = length(p);
    float2 dir = p / max(r, 0.001);
    float slope = (surface(r + 0.02) - surface(max(0, r - 0.02))) * smoothstep(0, 0.45, r);
    float2 shiver = float2(noise(p * 9 + 40 + Clock.y * 0.55), noise(p * 9 + 71 - Clock.y * 0.55)) - 0.5;
    float2 q = p + dir * slope * 0.08 + shiver * (0.008 + 0.038 * Sound.z);

    // around the cover: the cover again, wide and out of focus
    float3 wide = 0;
    float2 w = q / max(Frame.x, 1) * 0.9;
    [unroll] for (int i = 0; i < 8; i++)
    {
        float s, k;
        sincos(i * 0.7854 + 0.3, s, k);
        wide += blur(clamp(w + float2(k, s) * (i % 2 ? 0.16 : 0.08), -0.98, 0.98));
    }
    float3 c = wide / 8 * 0.44;

    const float size = 0.64;
    float2 e = abs(q) - size;
    float away = length(max(e, 0)) + min(max(e.x, e.y), 0);
    c *= 1 - 0.45 * exp(-max(away, 0) * 9);
    float px = 2 / Frame.y;
    c = lerp(art(q / size), c, smoothstep(-px, px, away));

    // subtle caustic shimmer & frame highlight
    float caustic = pow(saturate(1 - abs(shiver.x + shiver.y) * 2.5), 4) * (0.12 + 0.25 * Sound.y + 0.22 * Clock.z);
    c += lerp(ColourA.rgb, ColourC.rgb, 0.5) * caustic * 0.32;
    c += ColourD.rgb * exp(-abs(away) * 35) * (0.08 + 0.20 * Clock.z);

    float glint = dot(dir, float2(-0.6, -0.8)) * slope;
    c += lerp(ColourA.rgb, 1, 0.55) * saturate(glint * 1.6 + shiver.x * 0.18 * Sound.z) * 0.58;
    c *= 1 - saturate(-glint) * 0.45;
    return finish(c * (1 - 0.3 * smoothstep(1, 2.1, r)), uv);
}
