// Sparks that drift upwards; each one belongs to a band and shines when that band sounds.
vec3 layer(vec2 p, float size, float speed, float seed)
{
    p.y += Clock.y * speed;
    p.x += 0.12 * sin(Clock.y * 0.21 + seed);
    vec2 cell = floor(p / size);
    vec3 c = vec3(0.0);
    for (int y = -1; y <= 1; y++)
    {
        for (int x = -1; x <= 1; x++)
        {
            vec2 near = cell + vec2(float(x), float(y));
            vec2 r = pick(near + seed * 17.0);
            vec2 s = pick(near.yx + seed * 31.0 + 7.0);
            vec2 where0 = (near + 0.5 + (r - 0.5) * 0.7) * size
                + 0.10 * size * vec2(sin(Clock.y * 0.6 + r.x * 6.3), cos(Clock.y * 0.5 + r.y * 6.3));
            float sound = level(s.x, 0.02 + 0.12 * s.y);
            float radius = size * (0.035 + 0.05 * s.y + 0.10 * sound);
            float d = length(p - where0) / radius;
            float glow = exp(-d * d * 1.6) + 0.20 * exp(-d * 0.9);
            c += palette(s.x) * glow * (0.10 + 1.25 * sound);
        }
    }
    return c;
}

vec3 picture(vec2 uv)
{
    vec2 p = (uv - 0.5) * vec2(Frame.x, 1.0) * 2.0;
    vec3 c = mix(ColourC, ColourA, uv.y) * (0.05 + 0.05 * Sound.x);
    c += layer(p, 0.62, 0.10, 1.0);
    c += layer(p + 3.1, 0.40, 0.065, 2.0) * 0.75;
    c += layer(p + 7.7, 0.26, 0.04, 3.0) * 0.5;
    c *= 1.0 + 0.25 * Clock.z;
    return finish(toneMap(c) * (1.0 - 0.3 * smoothstep(1.0, 2.2, length(p))), uv);
}
