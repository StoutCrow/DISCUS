// A calculator's display: each column is a band, lit from the bottom, with a fading ghost above.
vec3 picture(vec2 uv)
{
    vec2 cells = vec2(floor(18.0 * Frame.x), 18.0);
    vec2 at = uv * cells;
    vec2 cell = floor(at);
    vec2 inside = abs(fract(at) - 0.5);
    float px = cells.y / Frame.y;
    float dot0 = 1.0 - smoothstep(0.40 - px, 0.40 + px, max(inside.x, inside.y));

    float band = (cell.x + 0.5) / cells.x;
    float high = (cells.y - cell.y - 0.5) / cells.y;
    float now = level(band, 0.0) * 0.94;
    float ghost = now;
    for (int i = 1; i <= 6; i++)
        ghost = max(ghost, level(band, float(i) * 0.03) * 0.94 - float(i) * 0.055);

    float lit = step(high, now);
    float top = step(high, now) * step(now, high + 1.0 / cells.y);
    float trail = step(high, ghost) * (1.0 - lit);
    vec3 colour = palette(saturate(high * 0.9 + 0.1 * band));
    vec3 c = mix(ColourA, ColourC, uv.y) * 0.05;
    c += colour * dot0 * (0.045 + 0.24 * trail + lit * (0.72 + 0.22 * Clock.z) + 0.30 * top);
    return finish(toneMap(c), uv);
}
