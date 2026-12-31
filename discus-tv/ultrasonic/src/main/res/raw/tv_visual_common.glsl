#version 300 es
// What every visual gets (docs/visualizers.md). The PC's common.hlsli, in GLSL.
precision highp float;
precision highp int;

uniform sampler2D Levels; // 48 bands across, 128 rows down (newest first); green: a wave of the low notes, 0.5 at rest
uniform sampler2D Cover;
uniform sampler2D Noise;  // 128 x 128 random values repeating every 127; red is the cell, green the one to its right
uniform sampler2D Wide;   // the cover again, 32 pixels across: a blur for free
uniform vec4 Clock;       // seconds, flow, pulse, light
uniform vec4 Sound;       // bass, mid, high, how far the next row is on its way
uniform vec4 Frame;       // width over height, height in pixels, the record's turn, 1 with a cover
uniform vec3 ColourA;
uniform vec3 ColourB;
uniform vec3 ColourC;
uniform vec3 ColourD;
uniform float Rows;       // rows so far
uniform float Fade;       // 0 black, 1 the picture

in vec2 uv0;
out vec4 fragment;

#define PI 3.14159265

float saturate(float v) { return clamp(v, 0.0, 1.0); }

float level(float band, float age)
{
    vec2 at = vec2((saturate(band) * 47.0 + 0.5) / 48.0, (max(0.0, saturate(age) * 126.0 - Sound.w) + 0.5) / 128.0);
    return textureLod(Levels, at, 0.0).r;
}

float swell(float age)
{
    return textureLod(Levels, vec2(0.5, (max(0.0, saturate(age) * 126.0 - Sound.w) + 0.5) / 128.0), 0.0).g - 0.5;
}

float shimmer(float age)
{
    return textureLod(Levels, vec2(0.5, (max(0.0, saturate(age) * 126.0 - Sound.w) + 0.5) / 128.0), 0.0).b;
}

// Soft highlight roll-off so vivid reactive peaks glow richly without clipping to flat white.
vec3 toneMap(vec3 c)
{
    return c / (1.0 + 0.35 * c);
}

vec2 pick(vec2 cell)
{
    return textureLod(Noise, (cell - 127.0 * floor(cell / 127.0) + 0.5) / 128.0, 0.0).rg;
}

float hash(vec2 p) { return pick(floor(p)).r; }

float vnoise(vec2 p)
{
    vec2 i = floor(p), f = p - i;
    f = f * f * (3.0 - 2.0 * f);
    vec2 row = mix(pick(i), pick(i + vec2(0.0, 1.0)), f.y);
    return mix(row.x, row.y, f.x);
}

vec3 palette(float t)
{
    vec3 c = mix(ColourA, ColourB, smoothstep(0.0, 0.34, t));
    c = mix(c, ColourC, smoothstep(0.33, 0.67, t));
    return mix(c, ColourD, smoothstep(0.66, 1.0, t));
}

// A grain too fine to see, so that dark gradients do not show steps.
vec3 finish(vec3 c, vec2 uv)
{
    c += (hash(uv * Frame.y * vec2(Frame.x, 1.0) + fract(Clock.x) * 61.0) - 0.5) / 160.0;
    return clamp(c, 0.0, 1.0);
}