// The record from above: sound leaves the label and travels outwards along the grooves.
vec3 picture(vec2 uv)
{
    vec2 p = (uv - 0.5) * vec2(Frame.x, 1.0) * 2.0;
    float r = length(p);
    float label = 0.30 * (1.0 + 0.045 * Clock.z);
    vec2 dir = p / max(r, 0.001);
    float band = 0.5 - 0.5 * dir.y;
    float age = (r - label) / 1.75;

    float h = level(band, age);
    float one = 1.0 / 126.0;
    float slope = level(band, age + one) - level(band, age - one);
    float fade = exp(-0.95 * saturate(age));
    float wave = swell(age);

    vec2 light = normalize(vec2(0.76, -0.65));
    float sheen = pow(abs(dot(dir, light)), 9.0) + 0.55 * pow(abs(dot(dir, vec2(light.y, -light.x))), 16.0);
    float px = 2.0 / Frame.y;
    float groove = 0.5 + 0.5 * sin(r * 260.0 - wave * 6.0);
    groove = mix(groove, 0.5, saturate(px * 60.0));

    // Ambient backdrop tinted by the album cover or palette so the disc pops off the screen.
    vec3 backdrop = Frame.w > 0.5
        ? textureLod(Wide, clamp(uv * 0.9 + 0.05, 0.02, 0.98), 0.0).rgb * 0.24
        : mix(ColourC, ColourA, 0.5 - 0.5 * uv.y) * 0.14;
    backdrop *= 0.75 + 0.45 * Clock.w;

    vec3 tone = palette(saturate(band * 0.72 + 0.32 * h + 0.12 * Sound.z));
    vec3 vinyl = tone * 0.028 + vec3(0.014);
    vinyl += sheen * (0.07 + 0.07 * groove) * mix(tone, ColourD, 0.45) * (0.75 + 0.5 * Clock.w + 0.25 * Sound.z);
    vinyl += tone * fade * (h * h * (0.48 + 0.58 * groove) + saturate(-slope * 5.5) * 0.90);
    vinyl += mix(tone, vec3(1.0), 0.55) * fade * saturate(-slope * 8.5 - 0.45) * (0.55 + 0.3 * Clock.z);
    vinyl += ColourB * fade * saturate(wave * 2.2) * (0.18 + 0.22 * Sound.x);

    // Outer rim of the vinyl disc blending into the ambient backdrop.
    float disc = 1.0 - smoothstep(1.38 - px * 2.0, 1.38 + px * 2.0, r);
    float rimGlow = exp(-abs(r - 1.38) * 18.0) * (0.18 + 0.32 * Sound.x + 0.25 * Clock.z);
    vec3 c = mix(backdrop, vinyl, disc) + ColourA * rimGlow;

    // The label: the cover, turning with the song, with a beat-reactive luminous collar.
    float s = sin(-Frame.z), k = cos(-Frame.z);
    vec2 q = vec2(p.x * k - p.y * s, p.x * s + p.y * k) / label;
    vec3 art = Frame.w > 0.5 ? textureLod(Cover, q * 0.5 + 0.5, 0.0).rgb : mix(ColourA, ColourB, 0.5 + 0.5 * q.y) * 0.7;
    float edge = px / label * 1.5;
    float at = length(q);
    art *= 0.98 * smoothstep(0.045, 0.045 + edge, at);
    float collar = exp(-abs(at - 1.02) * 16.0) * (0.25 + 0.65 * Clock.z + 0.3 * Sound.x);
    c *= smoothstep(1.0, 1.12, at) * 0.85 + 0.15;
    c = mix(art, c, smoothstep(1.0 - edge, 1.0 + edge, at));
    c += mix(ColourB, ColourD, 0.5) * collar;
    return finish(toneMap(c) * (1.0 - 0.28 * smoothstep(1.35, 2.2, r)), uv);
}
