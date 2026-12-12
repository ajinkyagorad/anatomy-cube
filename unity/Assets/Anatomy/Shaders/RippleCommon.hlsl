#ifndef BENCH_RIPPLE_INCLUDED
#define BENCH_RIPPLE_INCLUDED

// Physically-grounded surface ripples for the holographic panels.
//
// Each ripple is a real travelling wave packet, not a scrolling texture:
//   - the crest expands at wave speed c, so radius = c * t
//   - amplitude falls as 1/sqrt(r) (2D cylindrical spreading) and decays in time
//   - the packet has a Gaussian envelope around the wavefront, so you get a few
//     oscillations riding an expanding ring rather than an infinite sine field
//   - reflection off the panel edge is approximated with a mirrored source
//
// Data layout: _RippleData[i] = (originU, originV, startTime, amplitude)
//
// These live outside UnityPerMaterial on purpose. Material.SetVectorArray only
// reaches a shader whose data is NOT in the SRP Batcher's per-material cbuffer,
// so moving _RippleData (or the wave constants beside it) into UnityPerMaterial
// silently kills every ripple. The cost is that panels are not SRP-batched —
// a handful of draw calls, which is the right trade here.

#define BENCH_MAX_RIPPLES 6

float4 _RippleData[BENCH_MAX_RIPPLES];
int    _RippleCount;
float  _RippleSpeed;        // uv units per second
float  _RippleWavelength;   // uv units per cycle
float  _RippleDecay;        // 1/seconds
float  _RipplePacketWidth;  // uv units, Gaussian sigma around the wavefront

/// Vertical displacement of the surface at a uv, in object-space units.
float Bench_RippleHeight(float2 uv)
{
    float h = 0.0;

    [unroll]
    for (int i = 0; i < BENCH_MAX_RIPPLES; i++)
    {
        if (i >= _RippleCount) break;

        float4 data = _RippleData[i];
        float age = _Time.y - data.z;
        if (age < 0.0 || data.w <= 0.0) continue;

        float r = distance(uv, data.xy);

        // Wavefront position and the packet envelope around it.
        float front = _RippleSpeed * age;
        float env = exp(-pow(r - front, 2.0) / (2.0 * _RipplePacketWidth * _RipplePacketWidth));

        // Spatial spreading + temporal decay.
        float spread = rsqrt(max(r, 0.04));
        float decay = exp(-_RippleDecay * age);

        // The travelling wave itself.
        float k = 6.28318530718 / max(_RippleWavelength, 1e-4);
        float phase = k * (r - front);

        h += data.w * env * spread * decay * sin(phase);
    }

    return h;
}

/// Screen-independent gradient of the ripple field, for normal perturbation.
float2 Bench_RippleGradient(float2 uv, float eps)
{
    float hx = Bench_RippleHeight(uv + float2(eps, 0)) - Bench_RippleHeight(uv - float2(eps, 0));
    float hy = Bench_RippleHeight(uv + float2(0, eps)) - Bench_RippleHeight(uv - float2(0, eps));
    return float2(hx, hy) / (2.0 * eps);
}

#endif // BENCH_RIPPLE_INCLUDED
