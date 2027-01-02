// Hills made of the last four seconds: each line is a moment of the song, moving from the horizon to you. Low notes are the hills at the sides.
#include "common.hlsli"

float height(float x, float age)
{
    float side = saturate(sqrt(x * x + 0.01) * 0.62 - 0.06);
    float band = (1 - side) * (1 - side) * 0.9; // the lows at the sides, the highs in the valley
    float roll = 0.76 + 0.24 * sin(x * 2.9 + 1.3 * sin(x * 1.7 + 0.6)); // so that the two sides differ
    float t = 1 - age;
    float heard = level(band, t) * 0.5 + (level(band, t - 0.008) + level(band, t + 0.008)) * 0.25; // steadier than one moment
    return heard * (0.12 + 1.5 * side * side) * roll;
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = (uv - float2(0.5, 0.40)) * float2(Frame.x, 1) * 2; // y grows downwards from the horizon

    // sky: a glow that breathes slowly behind the hills, and a few stars
    float glow = exp(-2.1 * length(p * float2(0.55, 1.25)));
    float3 sky = ColourA.rgb * glow * (0.62 + 0.42 * Clock.w + 0.18 * Clock.z) + ColourB.rgb * 0.06 * saturate(1 + p.y);
    float2 grid = uv * float2(Frame.x, 1) * 90;
    float star = step(0.984, hash(floor(grid))) * smoothstep(0.18, 0.04, length(frac(grid) - 0.2 - 0.6 * pick(floor(grid) + 31)));
    sky += star * saturate(-p.y - 0.15) * (0.4 + 0.35 * sin(Clock.x * 1.1 + hash(floor(grid) + 9) * 40)) * (0.7 + 0.35 * Sound.z);

    // the cover rises behind the hills as a sun, turning with the record and swelling on the beat
    float2 from = p - float2(0, -0.2);
    float size = 0.27 + 0.025 * Clock.z;
    float far = length(from);
    sky += lerp(ColourA.rgb, ColourB.rgb, 0.5) * exp(-9 * max(0, far - size)) * (0.16 + 0.3 * Clock.z);
    float s = sin(Frame.z), co = cos(Frame.z);
    float2 turned = float2(from.x * co + from.y * s, from.y * co - from.x * s) / size;
    float3 face = Frame.w > 0.5 ? tex2Dlod(Cover, float4(turned * 0.5 + 0.5, 0, 0)).rgb : lerp(ColourD.rgb, ColourA.rgb, saturate(turned.y * 0.5 + 0.5));
    sky = lerp(sky, face * (0.85 + 0.15 * Clock.w), smoothstep(size + 2.5 / Frame.y, size - 2.5 / Frame.y, far));

    // along the ray until it goes under the hills
    float last = 0.5, hit = 0; // no hill is higher than 1.62
    [loop] for (int i = 0; i < 56; i++)
    {
        float t = i / 55.0;
        float z = 0.5 + 7.5 * t * t * (0.35 + 0.65 * t);
        float gap = 0.62 - p.y * z * 0.62 - height(p.x * z * 0.5, (z - 0.5) / 7.5);
        if (gap < 0)
        {
            hit = 1;
            float under = z;
            [unroll] for (int k = 0; k < 5; k++) // closer, between the last two steps
            {
                float mid = 0.5 * (last + under);
                if (0.62 - p.y * mid * 0.62 < height(p.x * mid * 0.5, (mid - 0.5) / 7.5))
                    under = mid;
                else
                    last = mid;
            }
            last = 0.5 * (last + under);
            break;
        }
        if (-p.y * z * 0.62 > 1)
            break; // over them all from here on
        last = z;
    }
    float age = (last - 0.5) / 7.5;
    float x = p.x * last * 0.5;
    float h = height(x, age);
    float3 tone = palette(saturate(0.15 + 1.1 * h + 0.25 * age));

    // one line for every fourth row; it belongs to its moment, so it travels with it
    float row = (Rows.x - (1 - age) * 126) / 4;
    float rise = (height(p.x * (last + 0.03) * 0.5, age + 0.004) - height(p.x * (last - 0.03) * 0.5, age - 0.004)) / 0.06;
    float width = 126 / 4.0 / 7.5 * 0.62 * last / max(0.05, abs(0.62 * p.y + rise)) * 2 / Frame.y; // one pixel, on any slope
    float across = abs(frac(row) - 0.5);
    float ridge = smoothstep(0.485 - width * 1.8, 0.485 - width * 0.3, across) * saturate(1.25 - width * 2.2);
    float slope = height(x + 0.02, age) - height(x - 0.02, age);
    float3 ground = tone * (0.05 + 0.48 * h + 0.18 * saturate(0.5 - slope * 6));
    ground += lerp(tone, ColourD.rgb, 0.38) * ridge * (0.48 + 0.85 * h + 0.22 * Sound.z);
    float lane = abs(frac(x * 5) - 0.5);
    float thin = 5.0 * last / Frame.y * 2.4; // about a pixel, however far off
    ground += tone * smoothstep(0.5 - thin, 0.5, lane) * saturate(1 - thin * 4) * (0.12 + 0.5 * h);
    ground = lerp(ground, sky, smoothstep(0.48, 1, age));
    float3 c = lerp(sky, ground, hit);
    return finish(c * (1 - 0.6 * dot(uv - 0.5, uv - 0.5)), uv);
}
