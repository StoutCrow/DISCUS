// The cover lying under water: low notes send rings out, high ones make the surface shiver.
float rings(float r)
{
    float kick = sin(r * 18.0 - Clock.x * 7.5) * Clock.z * 0.28 * exp(-1.1 * r);
    return (4.8 * swell(r * 0.42) + kick) * exp(-0.72 * r);
}

vec3 art(vec2 q)
{
    return Frame.w > 0.5 ? textureLod(Cover, q * 0.5 + 0.5, 0.0).rgb : palette(saturate(0.5 + 0.35 * q.x + 0.35 * q.y)) * 0.75;
}

vec3 blur(vec2 q)
{
    return Frame.w > 0.5 ? textureLod(Wide, q * 0.5 + 0.5, 0.0).rgb : art(q);
}

vec3 picture(vec2 uv)
{
    vec2 p = (uv - 0.5) * vec2(Frame.x, 1.0) * 2.0;
    float r = length(p);
    vec2 dir = p / max(r, 0.001);
    float slope = (rings(r + 0.02) - rings(max(0.0, r - 0.02))) * smoothstep(0.0, 0.45, r);
    vec2 shiver = vec2(vnoise(p * 9.5 + 40.0 + Clock.y * 0.55), vnoise(p * 9.5 + 71.0 - Clock.y * 0.55)) - 0.5;
    vec2 q = p + dir * slope * 0.085 + shiver * (0.009 + 0.042 * Sound.z);

    vec3 wide = vec3(0.0);
    vec2 w = q / max(Frame.x, 1.0) * 0.9;
    for (int i = 0; i < 8; i++)
    {
        float a = float(i) * 0.7854 + 0.3;
        wide += blur(clamp(w + vec2(cos(a), sin(a)) * ((i & 1) == 1 ? 0.16 : 0.08), -0.98, 0.98));
    }
    vec3 c = wide / 8.0 * (0.46 + 0.12 * Clock.w);

    float size = 0.64;
    vec2 e = abs(q) - size;
    float away = length(max(e, 0.0)) + min(max(e.x, e.y), 0.0);
    c *= 1.0 - 0.52 * exp(-max(away, 0.0) * 8.5);
    float px = 2.0 / Frame.y;
    c = mix(art(q / size), c, smoothstep(-px, px, away));

    float glint = dot(dir, vec2(-0.6, -0.8)) * slope;
    vec3 caustic = mix(ColourB, ColourD, 0.45);
    c += mix(caustic, vec3(1.0), 0.45) * saturate(glint * 1.75 + shiver.x * 0.20 * Sound.z) * (0.65 + 0.25 * Clock.z);
    c *= 1.0 - saturate(-glint) * 0.45;
    return finish(toneMap(c) * (1.0 - 0.28 * smoothstep(1.0, 2.1, r)), uv);
}
