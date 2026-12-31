// What every visual gets (see docs/visualizers.md). Compiled with tools/visuals/compile.ps1 into the .ps files beside this one.
sampler2D Levels : register(s0); // 48 bands across (low to high), 128 rows down (newest first, 30 a second); green is a smooth wave made of the low notes, 0.5 at rest
sampler2D Cover : register(s1);
sampler2D Noise : register(s2);  // 128 x 128 blocks of random values, repeating every 127; red is the cell, green the one to its right
sampler2D Wide : register(s3);   // the cover again, 32 pixels across: a blur for free
float4 Clock : register(c0);     // seconds, flow (runs faster with louder music), pulse (a softened beat), light (slow loudness)
float4 Sound : register(c1);     // bass, mid, high, how far the next row is on its way (0 to 1)
float4 Frame : register(c2);     // width over height, height in pixels, the record's turn in radians, 1 with a cover
float4 ColourA : register(c3);   // the four colours, most common first, already light enough to see
float4 ColourB : register(c4);
float4 ColourC : register(c5);
float4 ColourD : register(c6);
float4 Rows : register(c7);      // rows so far, with the part on its way

#define PI 3.14159265

float level(float band, float age)
{
    float2 at = float2((saturate(band) * 47 + 0.5) / 48, (max(0, saturate(age) * 126 - Sound.w) + 0.5) / 128);
    return tex2Dlod(Levels, float4(at, 0, 0)).r;
}

float swell(float age)
{
    return tex2Dlod(Levels, float4(0.5, (max(0, saturate(age) * 126 - Sound.w) + 0.5) / 128, 0, 0)).g - 0.5;
}

float onset(float band, float age)
{
    float2 at = float2((saturate(band) * 47 + 0.5) / 48, (max(0, saturate(age) * 126 - Sound.w) + 0.5) / 128);
    return tex2Dlod(Levels, float4(at, 0, 0)).b;
}

// Random values at whole numbers, from a table: reckoning them here is slower, and differs a little from cell to cell, which shows as cuts.
float2 pick(float2 cell) // this cell's and its right neighbour's
{
    return tex2Dlod(Noise, float4((cell - 127 * floor(cell / 127) + 0.5) / 128, 0, 0)).rg;
}

float hash(float2 p)
{
    return pick(floor(p)).r;
}

float noise(float2 p)
{
    float2 i = floor(p), f = p - i;
    f = f * f * (3 - 2 * f);
    float2 row = lerp(pick(i), pick(i + float2(0, 1)), f.y);
    return lerp(row.x, row.y, f.x);
}
float3 palette(float t) // A, B, C, D from 0 to 1
{
    float3 c = lerp(ColourA.rgb, ColourB.rgb, smoothstep(0, 0.34, t));
    c = lerp(c, ColourC.rgb, smoothstep(0.33, 0.67, t));
    return lerp(c, ColourD.rgb, smoothstep(0.66, 1, t));
}

// A grain too fine to see, so that dark gradients do not show steps.
float4 finish(float3 c, float2 uv)
{
    c += (hash(uv * Frame.y * float2(Frame.x, 1) + frac(Clock.x) * 61) - 0.5) / 160;
    return float4(saturate(c), 1);
}

// Bright peaks roll off softly instead of turning flat white.
float3 soften(float3 c)
{
    return c / (1 + 0.35 * c);
}
