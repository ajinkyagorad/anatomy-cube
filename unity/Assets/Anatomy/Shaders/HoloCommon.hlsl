#ifndef HOLO_COMMON_INCLUDED
#define HOLO_COMMON_INCLUDED

// Shared helpers for the Holo Showcase shader family.
// Everything here is cheap enough for Quest 3 mobile GPU (no loops, no texture fetches).

float Holo_Hash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

// Cheap value noise, 4 taps.
float Holo_ValueNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);

    float a = Holo_Hash21(i);
    float b = Holo_Hash21(i + float2(1, 0));
    float c = Holo_Hash21(i + float2(0, 1));
    float d = Holo_Hash21(i + float2(1, 1));

    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

float Holo_Fbm(float2 p)
{
    float v = 0.0;
    float amp = 0.5;
    [unroll]
    for (int k = 0; k < 3; k++)
    {
        v += amp * Holo_ValueNoise(p);
        p *= 2.03;
        amp *= 0.5;
    }
    return v;
}

// Signed distance to a rounded box. Negative inside.
// halfExtents is measured to the outer edge; radius is carved out of it.
float Holo_SdRoundBox(float2 p, float2 halfExtents, float radius)
{
    float2 q = abs(p) - (halfExtents - radius);
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
}

// Antialiased 0..1 coverage from a signed distance (1 = inside).
float Holo_Coverage(float d)
{
    float fw = max(fwidth(d), 1e-5);
    return saturate(1.0 - smoothstep(-fw, fw, d));
}

// Symmetric glow band centred on the d == 0 isoline.
float Holo_EdgeGlow(float d, float width)
{
    return exp(-abs(d) / max(width, 1e-5));
}

// A wide, soft bloom around the same isoline as Holo_EdgeGlow.
//
// The rim on its own is exp(-|d|/w), which at three times the width is already down to
// five percent - a hairline with nothing around it. Against passthrough that reads as
// almost nothing, and panels stop separating from each other and from the room. This is
// the term that gives them an edge you can find without thickening the line: the core
// stays exactly as thin, and a low, broad halo does the separating.
float Holo_EdgeHalo(float d, float width, float spread)
{
    return exp(-abs(d) / max(width * spread, 1e-5));
}

// Diagonal sheen sweep travelling across a 0..1 UV rect.
float Holo_Sheen(float2 uv, float speed, float width, float phase)
{
    float t = frac(_Time.y * speed + phase - (uv.x * 0.75 + uv.y * 0.25));
    return smoothstep(width, 0.0, abs(t - 0.5)) * smoothstep(0.0, width, abs(t - 0.5) + width);
}

// Bottom-up reveal wipe. Returns coverage in .x and the bright leading line in .y.
float2 Holo_Reveal(float2 uv, float reveal, float softness, float lineWidth)
{
    float mask = smoothstep(reveal, reveal - softness, uv.y);
    float lead = exp(-abs(uv.y - reveal) / max(lineWidth, 1e-5)) * step(0.001, reveal) * step(reveal, 0.999);
    return float2(mask, lead);
}

#endif // HOLO_COMMON_INCLUDED
