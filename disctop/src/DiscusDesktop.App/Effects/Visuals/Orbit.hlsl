// Orbital Grooves: concentric broken-arc rings rotating at alternating speeds with 4-colour palette cycling, bass-reactive thickness, and radial bloom.
#include "common.hlsli"

float3 ringColour(int i)
{
    int m = i - 4 * (i / 4);
    if (m == 0) return ColourA.rgb;
    if (m == 1) return ColourB.rgb;
    if (m == 2) return ColourC.rgb;
    return ColourD.rgb;
}

float bandOf(int i)
{
    int m = i - 3 * (i / 3);
    if (m == 0) return Sound.x;
    if (m == 1) return Sound.y;
    return Sound.z;
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = (uv - 0.5) * float2(Frame.x, 1) * 2;
    float r = length(p);
    float theta = atan2(p.y, p.x);
    float px = 2 / max(Frame.y, 1);

    // Soft radial bloom at the centre
    float3 c = float3(0.008, 0.009, 0.014);
    c += ColourA.rgb * exp(-r * r * 2.1) * (0.10 + 0.14 * Clock.w + 0.08 * Sound.x);
    c += ColourC.rgb * exp(-r * r * 4.4) * (0.06 + 0.09 * Sound.z);

    const float rings = 18;
    const float minR = 0.16;
    const float spanR = 0.88;
    float stepR = spanR / rings;
    int centerIdx = (int)floor((r - minR) / stepR + 0.5);

    [unroll] for (int offset = -1; offset <= 1; offset++)
    {
        int i = centerIdx + offset;
        if (i >= 1 && i <= 18)
        {
            float t = i / rings;
            float baseR = minR + t * spanR;
            float ringR = baseR + bandOf(i) * 0.036 + Clock.z * 0.014;
            float dist = abs(r - ringR);
            float3 col = ringColour(i);

            // Base full circle: bass-reactive thickness
            float baseThick = max(px * 0.9, 0.0024 + Sound.x * 0.0046);
            float baseAlpha = 0.11 + (1 - t) * 0.22 + Clock.w * 0.18;
            float baseLine = smoothstep(baseThick, baseThick * 0.22, dist) * baseAlpha
                           + exp(-dist / (baseThick * 2.4)) * baseAlpha * 0.28;
            c += col * baseLine;

            // Rotating frequency arc
            float arcSpan = (0.35 + Sound.y * 1.4) * PI * 0.5;
            float dir = (i - 2 * (i / 2)) == 0 ? 0.35 : -0.25;
            float start = Clock.y * dir + i * 0.85;
            float rel = frac((theta - start) / (2 * PI)) * (2 * PI);
            float angDist = rel <= arcSpan ? 0 : min(rel - arcSpan, 2 * PI - rel);
            float dArc = length(float2(dist, angDist * ringR));

            float arcThick = max(px * 1.2, 0.0048 + Sound.z * 0.0065);
            float arcAlpha = 0.28 + Sound.z * 0.35;
            float arcCore = smoothstep(arcThick, arcThick * 0.22, dArc) * arcAlpha;
            float arcBloom = exp(-dArc / (arcThick * 2.6)) * arcAlpha * 0.34;
            c += col * (arcCore + arcBloom);

            // Endpoint dot on every 4th ring
            if (i - 4 * (i / 4) == 0)
            {
                float endAngle = start + arcSpan;
                float s, k;
                sincos(endAngle, s, k);
                float dDot = length(p - float2(k, s) * ringR);
                float dotR = max(px * 1.4, 0.0075 + Sound.z * 0.0065);
                float dotVal = smoothstep(dotR, dotR * 0.2, dDot) * (0.45 + Sound.z * 0.45)
                             + exp(-dDot / (dotR * 2.0)) * 0.25;
                c += col * dotVal;
            }
        }
    }

    return finish(c * (1 - 0.28 * smoothstep(1.15, 2.0, r)), uv);
}
