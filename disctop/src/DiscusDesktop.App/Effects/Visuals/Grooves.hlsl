// The record from above: sound leaves the label and travels outwards along the grooves. Low notes lie at the bottom, high ones at the top.
#include "common.hlsli"

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = (uv - 0.5) * float2(Frame.x, 1) * 2;
    float r = length(p);
    float label = 0.3 * (1 + 0.045 * Clock.z);
    float2 dir = p / max(r, 0.001);
    float band = 0.5 - 0.5 * dir.y;
    float age = (r - label) / 1.75;

    float h = level(band, age);
    float hit = onset(band, age);
    float ring = saturate(swell(age) * 2.2);
    float one = 1.0 / 126;
    float slope = level(band, age + one) - level(band, age - one);
    float fade = exp(-1.05 * saturate(age));

    // two broad sheens that lie still while the record turns, as light does on vinyl, with subtle prismatic tint
    float2 light = float2(0.76, -0.65);
    float sheenA = pow(abs(dot(dir, light)), 10);
    float sheenB = pow(abs(dot(dir, float2(light.y, -light.x))), 18);
    float sheen = sheenA + 0.55 * sheenB;
    float px = 2 / Frame.y;
    float groove = 0.5 + 0.5 * sin(r * 260);
    groove = lerp(groove, 0.5, saturate(px * 60)); // too fine for a small window: an even grey instead of a moire

    float3 tone = palette(saturate(band * 0.72 + 0.28 * h + 0.1 * Clock.w));
    float3 sheenTint = lerp(lerp(ColourB.rgb, ColourC.rgb, sheenB), 1, 0.45);
    float3 c = tone * 0.022 + 0.012;
    c += sheen * (0.055 + 0.055 * groove) * sheenTint * (0.7 + 0.45 * Clock.w + 0.25 * Sound.z);
    c += tone * fade * (h * h * (0.38 + 0.52 * groove) + saturate(-slope * 5) * 0.78 + ring * 0.28);
    c += lerp(tone, ColourD.rgb, 0.55) * fade * (saturate(-slope * 9 - 0.55) * 0.48 + hit * 0.35);

    // subtle pulse halo around the label
    float rim = exp(-abs(r - label - 0.02) * 24) * (0.08 + 0.35 * Clock.z + 0.2 * Sound.x);
    c += ColourA.rgb * rim;

    // the label: the cover, turning with the song
    float s, k;
    sincos(-Frame.z, s, k);
    float2 q = float2(p.x * k - p.y * s, p.x * s + p.y * k) / label;
    float3 art = Frame.w > 0.5 ? tex2Dlod(Cover, float4(q * 0.5 + 0.5, 0, 0)).rgb : lerp(ColourA.rgb, ColourB.rgb, 0.5 + 0.5 * q.y) * 0.65;
    float edge = px / label * 1.5;
    float at = length(q);
    art *= 0.96 * smoothstep(0.045, 0.045 + edge, at);
    c *= smoothstep(1.0, 1.12, at) * 0.85 + 0.15;
    c = lerp(art, c, smoothstep(1 - edge, 1 + edge, at));
    return finish(c * (1 - 0.32 * smoothstep(1.2, 2.1, r)), uv);
}
