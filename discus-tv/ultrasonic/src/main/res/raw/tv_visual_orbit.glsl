// Concentric glowing multi-color broken-arc rings rotating at alternating speeds.
vec3 ringColour(int index)
{
    int ci = index & 3;
    if (ci == 0) return ColourA;
    if (ci == 1) return ColourB;
    if (ci == 2) return ColourC;
    return ColourD;
}

vec3 picture(vec2 uv)
{
    vec2 p = (uv - 0.5) * vec2(Frame.x, 1.0) * 2.0;
    float r = length(p);
    float angle = atan(p.y, p.x);
    float px = 2.0 / max(Frame.y, 1.0);

    // Subtle album-tinted ambient backdrop with a soft beat-reactive core glow.
    vec3 backdrop = Frame.w > 0.5
        ? textureLod(Wide, clamp(uv * 0.9 + 0.05, 0.02, 0.98), 0.0).rgb * 0.20
        : mix(ColourC, ColourA, 0.5 - 0.5 * uv.y) * 0.12;
    backdrop *= 0.72 + 0.40 * Clock.w;
    vec3 c = backdrop + mix(ColourA, ColourB, 0.5) * exp(-r * 2.6) * (0.06 + 0.14 * Clock.z + 0.10 * Sound.x);

    const float rings = 16.0;
    const float minR = 0.19;
    const float maxR = 1.18;
    const float spanR = maxR - minR;
    const float stepR = spanR / rings;

    // Evaluate only the 3 nearest candidate rings per pixel for lean rtd285o performance.
    float centerIdx = floor((r - minR) / stepR + 0.5);
    float arcSpan = (0.35 + Sound.y * 1.4) * PI * 0.5;
    float halfSpan = arcSpan * 0.5;
    float baseWidth = px * (1.2 + Sound.x * 2.1);
    float arcWidth = px * (2.4 + Sound.z * 3.1);
    float arcAlpha = 0.30 + Sound.z * 0.38;

    for (int k = -1; k <= 1; k++)
    {
        float idx = centerIdx + float(k);
        if (idx < 1.0 || idx > rings) continue;

        int ii = int(idx + 0.5);
        int bi = ii - (ii / 3) * 3;
        float band = bi == 0 ? Sound.x : (bi == 1 ? Sound.y : Sound.z);
        float pulse = band * (0.032 + 0.014 * Clock.z);
        float ringR = minR + (idx / rings) * spanR + pulse;
        float d = abs(r - ringR);

        vec3 col = ringColour(ii);
        float t = idx / rings;

        // Subtle full base ring
        float baseMask = smoothstep(baseWidth + px, max(baseWidth - px, 0.0), d);
        float baseAlpha = 0.11 + (1.0 - t) * 0.22 + Clock.w * 0.18;
        c += col * baseMask * baseAlpha;

        // Rotating broken-arc ring with soft bloom
        float dir = (ii & 1) == 0 ? 0.35 : -0.25;
        float start = Clock.y * dir + idx * 0.85;
        float midA = start + halfSpan;
        float da = abs(mod(angle - midA + PI, 2.0 * PI) - PI);
        float angPx = px / max(ringR, 0.15) * 1.5;
        float arcMask = 1.0 - smoothstep(halfSpan - angPx, halfSpan + angPx, da);

        float core = smoothstep(arcWidth + px, max(arcWidth - px, 0.0), d);
        float bloom = exp(-d / max(arcWidth * 2.5, 0.004)) * 0.35;
        c += col * arcMask * (core + bloom) * arcAlpha;

        // Leading bead on every 4th ring
        if ((ii & 3) == 0)
        {
            float endA = start + arcSpan;
            float tipDist = length(p - vec2(cos(endA), sin(endA)) * ringR);
            float tipR = px * (2.6 + Sound.z * 2.2);
            float tipGlow = smoothstep(tipR + px, 0.0, tipDist);
            c += mix(col, vec3(1.0), 0.35) * tipGlow * (0.45 + Sound.z * 0.45);
        }
    }

    return finish(toneMap(c) * (1.0 - 0.26 * smoothstep(1.25, 2.2, r)), uv);
}
