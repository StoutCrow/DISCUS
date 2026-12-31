// Northern lights over still water, lows at the left and highs at the right.
vec3 curtain(vec2 p, float i)
{
    float sway = vnoise(vec2(p.x * 1.1 + i * 7.0 + 20.0, Clock.y * 0.10 + i * 3.0)) - 0.5;
    float fold = vnoise(vec2(p.x * 3.4 - Clock.y * 0.05 + i * 11.0 + 20.0, Clock.y * 0.16)) - 0.5;
    float foot = 0.30 - 0.24 * i + 0.42 * sway + 0.10 * fold;
    float up = foot - p.y;
    float along = p.x / Frame.x * 0.5 + 0.5;
    float h = level(along * 0.92 + 0.06 * fold, i * 0.06 + 0.05 * abs(fold));
    float tall = 0.24 + 0.92 * h + 0.09 * Clock.z;
    float rays = 0.52 + 0.48 * vnoise(vec2(p.x * 28.0 + fold * 9.0 + i * 5.0 + 60.0, Clock.y * 0.38 + i));
    rays *= 0.85 + 0.35 * Sound.z;
    float v = smoothstep(-0.015, 0.05, up) * exp(-max(0.0, up) / tall * 2.25);
    float hem = exp(-abs(up - 0.03) * 24.0);
    vec3 lowTone = palette(saturate(i * 0.30 + 0.12 * fold + 0.08));
    vec3 highTone = palette(saturate(i * 0.30 + 0.48));
    vec3 tone = mix(lowTone, highTone, saturate(up / (tall + 0.14)));
    return tone * 1.45 * (v * rays * (0.14 + 1.15 * h) + hem * (0.15 + h * h * 0.75 + 0.25 * Clock.z));
}

vec3 picture(vec2 uv)
{
    vec2 p = (uv - 0.5) * vec2(Frame.x, 1.0) * 2.0;
    float shore = 0.56;
    float water = step(shore, p.y);
    float depth = max(0.0, p.y - shore);
    vec2 s = p;
    s.y = mix(p.y, shore - depth * 1.9, water);
    float ripple = vnoise(vec2(p.x * 5.5 + 20.0, depth * 64.0 - Clock.x * 0.8)) - 0.5;
    s.x += water * ripple * (0.02 + 0.22 * depth);

    vec3 c = mix(vec3(0.012, 0.015, 0.028), ColourB * 0.18, saturate(0.45 + 0.8 * s.y));
    vec2 grid = uv * vec2(Frame.x, 1.0) * 78.0;
    float star = step(0.980, hash(floor(grid))) * (1.0 - smoothstep(0.03, 0.16, length(fract(grid) - 0.2 - 0.6 * pick(floor(grid) + 31.0))));
    float twinkle = 0.6 + 0.4 * sin(Clock.x * 1.3 + hash(floor(grid) + 17.0) * 35.0);
    c += mix(vec3(1.0), ColourD, 0.35) * star * twinkle * (1.0 - water) * saturate(0.42 - p.y) * 0.75;

    c += curtain(s, 0.0) + curtain(s, 1.0) * 0.85 + curtain(s, 2.0) * 0.65;
    float crest = smoothstep(0.28, 0.48, abs(ripple)) * water * exp(-depth * 2.5);
    c += mix(ColourB, ColourD, 0.5) * crest * (0.12 + 0.28 * Sound.y);
    c *= mix(1.0, 0.70 * exp(-depth * 1.1), water);

    float hill = 0.035 + 0.05 * vnoise(vec2(p.x * 2.3 + 20.0, 4.0)) + 0.012 * vnoise(vec2(p.x * 17.0 + 60.0, 9.0));
    float land = smoothstep(shore - hill - 0.004, shore - hill, p.y) * (1.0 - smoothstep(shore, shore + 0.004, p.y));
    c = mix(c, vec3(0.008, 0.009, 0.014), land);
    return finish(toneMap(c), uv);
}
