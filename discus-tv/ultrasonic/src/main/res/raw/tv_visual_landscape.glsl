// Hills made of the last four seconds, moving from the horizon to you.
float height(float x, float age)
{
    float side = saturate(sqrt(x * x + 0.01) * 0.62 - 0.06);
    float band = (1.0 - side) * (1.0 - side) * 0.9;
    float roll = 0.76 + 0.24 * sin(x * 2.9 + 1.3 * sin(x * 1.7 + 0.6));
    return level(band, 1.0 - age) * (0.14 + 1.55 * side * side) * roll;
}

vec3 picture(vec2 uv)
{
    vec2 p = (uv - vec2(0.5, 0.40)) * vec2(Frame.x, 1.0) * 2.0;

    float glow = exp(-2.0 * length(p * vec2(0.52, 1.15)));
    float orb = exp(-7.5 * length(p - vec2(0.0, 0.05))) * (0.35 + 0.45 * Sound.x + 0.35 * Clock.z);
    vec3 sky = ColourA * glow * (0.68 + 0.45 * Clock.w)
        + ColourB * orb
        + ColourC * 0.09 * saturate(1.0 + p.y);
    vec2 grid = uv * vec2(Frame.x, 1.0) * 90.0;
    float starSeed = hash(floor(grid) + 9.0);
    float star = step(0.982, hash(floor(grid))) * (1.0 - smoothstep(0.04, 0.18, length(fract(grid) - 0.2 - 0.6 * pick(floor(grid) + 31.0))));
    sky += mix(vec3(1.0), ColourD, 0.45) * star * saturate(-p.y - 0.10) * (0.45 + 0.45 * sin(Clock.x * 1.1 + starSeed * 40.0 + Sound.z * 2.0)) * 0.85;

    float last = 0.5, hit = 0.0;
    for (int i = 0; i < 40; i++)
    {
        float t = float(i) / 39.0;
        float z = 0.5 + 7.5 * t * t * (0.35 + 0.65 * t);
        float gap = 0.62 - p.y * z * 0.62 - height(p.x * z * 0.5, (z - 0.5) / 7.5);
        if (gap < 0.0)
        {
            hit = 1.0;
            float under = z;
            for (int k = 0; k < 5; k++)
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
        if (-p.y * z * 0.62 > 1.0)
            break;
        last = z;
    }
    float age = (last - 0.5) / 7.5;
    float x = p.x * last * 0.5;
    float h = height(x, age);
    vec3 tone = palette(saturate(0.12 + 1.15 * h + 0.28 * age));

    float row = (Rows - (1.0 - age) * 126.0) / 4.0;
    float rise = (height(p.x * (last + 0.03) * 0.5, age + 0.004) - height(p.x * (last - 0.03) * 0.5, age - 0.004)) / 0.06;
    float width = 126.0 / 4.0 / 7.5 * 0.62 * last / max(0.05, abs(0.62 * p.y + rise)) * 2.0 / Frame.y;
    float across = abs(fract(row) - 0.5);
    float ridge = smoothstep(0.485 - width * 1.9, 0.485 - width * 0.3, across) * saturate(1.25 - width * 2.2);
    float rib = smoothstep(0.47, 0.50, abs(fract(x * 2.5) - 0.5)) * (1.0 - smoothstep(0.35, 0.9, age));
    float slope = height(x + 0.02, age) - height(x - 0.02, age);
    vec3 ground = tone * (0.07 + 0.52 * h + 0.22 * saturate(0.5 - slope * 6.0));
    ground += mix(tone, ColourD, 0.45) * ridge * (0.55 + 0.95 * h + 0.3 * Sound.y);
    ground += mix(tone, ColourB, 0.5) * rib * (0.12 + 0.25 * h);
    ground = mix(ground, sky + ColourA * 0.14, smoothstep(0.48, 1.0, age));
    vec3 c = mix(sky, ground, hit);
    return finish(toneMap(c) * (1.0 - 0.48 * dot(uv - 0.5, uv - 0.5)), uv);
}
