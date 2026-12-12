#ifndef BENCH_HOLO_OPTICS_INCLUDED
#define BENCH_HOLO_OPTICS_INCLUDED

// The optics that separate a convincing hologram from a glowing decal.
//
// Four things give the "fake" tell, and all four are physical, not stylistic:
//   1. flat emission          - real holographic film scatters anisotropically,
//                               so brightness swings hard with view angle
//   2. no spectral separation - diffraction splits light; a hologram with no
//                               iridescence reads as a coloured light, not light
//                               reconstructed from an interference pattern
//   3. hard intersections     - anything that clips a surface at a razor edge
//                               announces itself as geometry
//   4. banding                - smooth 8-bit gradients contour visibly, and the
//                               eye reads contours as "rendered"

// ---------------------------------------------------------------------------
// Thin-film interference.
//
// Real diffraction gratings and holographic films split light by wavelength.
// Two-beam interference: reflections off the front and back of a film of optical
// thickness d differ in path length by 2*n*d*cos(theta_t), which puts each
// wavelength at a different point in its interference cycle -> spectral colour
// that shifts with view angle. This is why a hologram, a soap bubble and a CD
// all shimmer the same way.
//
// Evaluated at approximate RGB primaries (610 / 550 / 460 nm).
// ---------------------------------------------------------------------------
float3 Holo_ThinFilm(float cosTheta, float thicknessNm, float ior)
{
    // Snell: refracted angle inside the film.
    float sinTheta2 = (1.0 - cosTheta * cosTheta) / (ior * ior);
    float cosThetaT = sqrt(saturate(1.0 - sinTheta2));

    // Optical path difference, nanometres.
    float opd = 2.0 * ior * thicknessNm * cosThetaT;

    const float3 lambda = float3(610.0, 550.0, 460.0);
    float3 phase = 6.28318530718 * opd / lambda;

    // Two-beam interference intensity; half the pi offset accounts for the
    // hard-reflection phase flip at the front surface.
    float3 intensity = 0.5 + 0.5 * cos(phase + 3.14159265);

    return intensity;
}

// ---------------------------------------------------------------------------
// Anisotropic holographic scatter.
//
// Holographic film reconstructs a wavefront over a narrow angular window: it is
// brilliant near the reconstruction angle and dims sharply away from it. A plain
// fresnel term rises monotonically toward grazing, which is the wrong shape and
// reads as "shiny plastic". This gives a lobe with a real peak.
// ---------------------------------------------------------------------------
float Holo_ScatterLobe(float cosTheta, float peakAngleCos, float sharpness)
{
    float d = cosTheta - peakAngleCos;
    return exp(-d * d * sharpness);
}

// ---------------------------------------------------------------------------
// Interleaved gradient noise dither.
//
// Kills the contour bands that give away low-bit-depth gradients. IGN is the
// cheapest noise that stays perceptually flat under motion — value noise crawls,
// blue noise needs a texture fetch.
// ---------------------------------------------------------------------------
float Holo_Dither(float2 screenPos)
{
    return frac(52.9829189 * frac(dot(screenPos, float2(0.06711056, 0.00583715))));
}

/// Apply dither at the quantisation step of the target buffer.
float3 Holo_Deband(float3 col, float2 screenPos, float strength)
{
    return col + (Holo_Dither(screenPos) - 0.5) * strength;
}

// ---------------------------------------------------------------------------
// Soft depth intersection.
//
// Where a hologram meets a solid surface it should bloom and fade, not clip. The
// hard line is the single strongest "this is a polygon" cue in the whole frame.
//
// Requires the URP depth texture (Renderer > Depth Texture). In passthrough this
// tests against virtual geometry only — the room itself is not in the depth
// buffer unless the Quest depth API is enabled and feeding it.
//
// Takes the already-sampled raw depth rather than the texture: passing texture
// objects as function parameters only compiles on shader model 5.1 and up, and
// these passes target 3.0 for Quest. The caller does the sample.
// ---------------------------------------------------------------------------
float Holo_DepthFade(float rawSceneDepth, float fragEyeDepth, float fadeDistance)
{
    float sceneEye = LinearEyeDepth(rawSceneDepth, _ZBufferParams);
    return saturate((sceneEye - fragEyeDepth) / max(fadeDistance, 1e-4));
}

// ---------------------------------------------------------------------------
// Chromatic dispersion offset.
//
// Splits a sample direction per channel by refractive index. Applied at the rim,
// where dispersion is strongest in reality, it stops edges reading as flat colour.
// ---------------------------------------------------------------------------
float3 Holo_Disperse(float3 baseColor, float amount, float fresnel)
{
    float split = amount * fresnel;
    return float3(
        baseColor.r * (1.0 + split),
        baseColor.g,
        baseColor.b * (1.0 - split * 0.6));
}

#endif // BENCH_HOLO_OPTICS_INCLUDED
