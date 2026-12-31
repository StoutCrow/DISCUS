// Ink in dark water: slow folds of the cover's colours that loud music stirs.
float fbm(vec2 p)
{
    float s = 0.5 * vnoise(p);
    p = vec2(1.6 * p.x + 1.2 * p.y, 1.6 * p.y - 1.2 * p.x);
    s += 0.25 * vnoise(p);
    p = vec2(1.6 * p.x + 1.2 * p.y, 1.6 * p.y - 1.2 * p.x);
    s += 0.125 * vnoise(p);
    return s / 0.875;
}

vec3 picture(vec2 uv)
{
    vec2 p = (uv - 0.5) * vec2(Frame.x, 1.0) * (2.5 - 0.18 * Clock.z) + 20.0;
    float t = Clock.y * 0.13;
    vec2 q = vec2(fbm(p + vec2(0.0, t)), fbm(p + vec2(5.2, 1.3 - t)));
    float open = 2.0 + 1.25 * Sound.x + 0.35 * Clock.z;
    vec2 r = vec2(fbm(p + open * q + vec2(1.7 - t * 0.7, 9.2)), fbm(p + open * q + vec2(8.3, 2.8 + t * 0.9)));
    float f = fbm(p + 2.25 * r);

    float thread = pow(1.0 - abs(2.0 * fract(f * 3.4 + q.x * 1.5) - 1.0), 6.5);
    float body = smoothstep(0.28, 0.84, f + 0.28 * (r.x - 0.5));

    vec3 primary = palette(saturate(r.y * 1.45 - 0.22));
    vec3 secondary = palette(saturate(q.y * 1.45 - 0.15 + 0.25));
    vec3 tone = mix(primary, secondary, smoothstep(0.25, 0.78, f));

    vec3 c = tone * (0.045 + body * body * (0.85 + 0.35 * Clock.w));
    c += mix(secondary, ColourD, 0.45) * thread * (0.14 + 0.65 * body + 0.45 * Sound.y);
    c += mix(ColourD, vec3(1.0), 0.35) * pow(thread, 2.6) * body * (0.18 + 0.48 * Sound.z + 0.25 * Clock.z);
    c *= smoothstep(0.10, 0.58, q.x + 0.38 * f);
    return finish(toneMap(c) * (1.0 - 0.42 * dot(uv - 0.5, uv - 0.5)), uv);
}
