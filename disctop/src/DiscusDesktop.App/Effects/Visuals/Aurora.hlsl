// Northern lights over still water: each curtain is lit along its length by the notes, lows at the left and highs at the right.
#include "common.hlsli"

float3 curtain(float2 p, float i)
{
    float sway = noise(float2(p.x * 1.1 + i * 7 + 20, Clock.y * 0.11 + i * 3)) - 0.5;
    float fold = noise(float2(p.x * 3.4 - Clock.y * 0.06 + i * 11 + 20, Clock.y * 0.17)) - 0.5;
    float foot = 0.30 - 0.24 * i + 0.42 * sway + 0.10 * fold; // the lower edge
    float up = foot - p.y;                                   // y grows downwards
    float along = p.x / Frame.x * 0.5 + 0.5;
    float h = level(along * 0.92 + 0.06 * fold, i * 0.06 + 0.05 * abs(fold));
    float tall = 0.22 + 0.90 * h + 0.10 * Clock.z + 0.08 * Sound.x;
    float rays = 0.52 + 0.48 * noise(float2(p.x * 26 + fold * 9 + i * 5 + 60, Clock.y * 0.36 + i));
    float v = smoothstep(-0.015, 0.05, up) * exp(-max(0, up) / tall * 2.3);
    float hem = exp(-abs(up - 0.03) * 26);
    float3 tone = lerp(palette(saturate(i * 0.34 + 0.12 * fold + 0.08)), palette(saturate(i * 0.34 + 0.48)), saturate(up / (tall + 0.15)));
    tone = lerp(tone, ColourD.rgb, 0.22 * hem * (h + 0.5 * Clock.z));
    return tone * 1.30 * (v * rays * (0.12 + 1.10 * h) + hem * h * h * 0.62);
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = (uv - 0.5) * float2(Frame.x, 1) * 2;
    const float shore = 0.56;
    float water = step(shore, p.y);
    float depth = max(0, p.y - shore);
    float2 s = p;
    s.y = lerp(p.y, shore - depth * 1.9, water);
    s.x += water * (noise(float2(p.x * 5 + 20, depth * 60 - Clock.x * 0.7)) - 0.5) * (0.02 + 0.24 * depth + 0.04 * Sound.z);

    float3 horizon = lerp(ColourA.rgb * 0.08, ColourB.rgb * 0.15, saturate(0.5 + 0.5 * s.x / max(Frame.x, 1)));
    float3 c = lerp(float3(0.010, 0.012, 0.022), horizon, saturate(0.45 + 0.85 * s.y));
    float2 grid = uv * float2(Frame.x, 1) * 75;
    float twinkle = 0.55 + 0.45 * sin(Clock.x * 1.6 + hash(floor(grid) + 17) * 35) * (0.5 + Sound.z);
    float star = step(0.980, hash(floor(grid))) * smoothstep(0.16, 0.03, length(frac(grid) - 0.2 - 0.6 * pick(floor(grid) + 31)));
    c += star * (1 - water) * saturate(0.4 - p.y) * 0.65 * twinkle;
    c += curtain(s, 0) + curtain(s, 1) * 0.82 + curtain(s, 2) * 0.64;
    c *= lerp(1, 0.65 * exp(-depth * 1.15), water);

    // a low far shore between the two
    float hill = 0.035 + 0.05 * noise(float2(p.x * 2.3 + 20, 4)) + 0.012 * noise(float2(p.x * 17 + 60, 9));
    float land = smoothstep(shore - hill - 0.004, shore - hill, p.y) * (1 - smoothstep(shore, shore + 0.004, p.y));
    c = lerp(c, float3(0.008, 0.009, 0.012), land);
    return finish(c, uv);
}
