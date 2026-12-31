// Sparks that drift upwards; each one belongs to a band and shines when that band sounds.
#include "common.hlsli"

float3 layer(float2 p, float size, float speed, float seed)
{
    p.y += Clock.y * speed;
    p.x += 0.12 * sin(Clock.y * 0.21 + seed);
    float2 cell = floor(p / size);
    float3 c = 0;
    [unroll] for (int y = -1; y <= 1; y++)
    {
        [unroll] for (int x = -1; x <= 1; x++)
        {
            float2 near = cell + float2(float(x), float(y));
            float2 r = pick(near + seed * 17);
            float2 s = pick(near.yx + seed * 31 + 7);
            float2 where0 = (near + 0.5 + (r - 0.5) * 0.7) * size
                + 0.10 * size * float2(sin(Clock.y * 0.6 + r.x * 6.3), cos(Clock.y * 0.5 + r.y * 6.3));
            float sound = level(s.x, 0.02 + 0.12 * s.y);
            float radius = size * (0.035 + 0.05 * s.y + 0.10 * sound);
            float d = length(p - where0) / radius;
            float glow = exp(-d * d * 1.6) + 0.20 * exp(-d * 0.9);
            c += palette(s.x) * glow * (0.10 + 1.25 * sound);
        }
    }
    return c;
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = (uv - 0.5) * float2(Frame.x, 1) * 2;
    float3 c = lerp(ColourC.rgb, ColourA.rgb, uv.y) * (0.05 + 0.05 * Sound.x);
    c += layer(p, 0.62, 0.10, 1);
    c += layer(p + 3.1, 0.40, 0.065, 2) * 0.75;
    c += layer(p + 7.7, 0.26, 0.04, 3) * 0.5;
    c *= 1 + 0.25 * Clock.z;
    return finish(soften(c) * (1 - 0.3 * smoothstep(1, 2.2, length(p))), uv);
}
