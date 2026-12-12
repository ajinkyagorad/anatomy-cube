// SENSORS (0.2.42): what the vitals instruments share - the skin's temperature as a thermal camera would measure it, the
// electric field of a few current dipoles on the skin (ECG, EEG), and the colour scales a monitor uses.
// Body space throughout (metres, +Y up, +Z front, +X the body's right), the same frame as the anatomy chunks.
#ifndef CUBE_VITALS_INCLUDED
#define CUBE_VITALS_INCLUDED

// ---- skin temperature ----
// Resting face temperatures (deg C) are set by blood flow under the skin: warmest at the inner corners of the eyes, cooler on
// the nose (it sticks out and has little flow), the nostril rims follow the air passing them. _VitHot: xyz centre, w delta;
// _VitHotR.x the radius.
float4 _VitHot[12];
float4 _VitHotR[12];
float4 _VitHair;        // xyz the hairline plane's normal (pointing into the hair), w its offset
float _VitTHair;        // hair: it insulates, so its surface sits near the room
float _VitHotCount;
float _VitTBase;        // the face's mean skin temperature
float4 _VitNares[2];    // xyz each nostril opening, w radius of the rim the airflow reaches
float _VitTNose;        // the nostril rims now (the airflow's work)
float _VitTNoseRest;    // the same rims with no airflow (the base model there)
float4 _VitLip;         // xyz the upper lip below the nose, w radius
float _VitTLip;         // the lip now (warmed by the breath going out)
float _VitTRoom;        // the room: what skin reflects at grazing angles, and the background
float4 _VitMouth;       // xyz mouth, w radius (mouth breathing)
float _VitTMouth;

float VitSkinTemperature(float3 p)
{
    float t = _VitTBase;
    for (int k = 0; k < 12; k++)
    {
        if (k >= (int)_VitHotCount) break;
        float3 d = p - _VitHot[k].xyz;
        t += _VitHot[k].w * exp(-dot(d, d) / (_VitHotR[k].x * _VitHotR[k].x));
    }
    // Above and behind the hairline the camera sees hair, not skin: a few degrees above the room.
    float hair = smoothstep(-0.004, 0.014, dot(p, _VitHair.xyz) - _VitHair.w);
    t = lerp(t, _VitTHair, hair);
    // The nostril rims: the airflow sets them (a smooth weight that is 1 on the rim, gone 1.5 rim-radii away).
    float wn = 0;
    for (int n = 0; n < 2; n++)
    {
        float3 d = p - _VitNares[n].xyz;
        wn = max(wn, exp(-dot(d, d) / (_VitNares[n].w * _VitNares[n].w)));
    }
    t += wn * (_VitTNose - _VitTNoseRest);
    float3 dl = p - _VitLip.xyz;
    t += exp(-dot(dl, dl) / (_VitLip.w * _VitLip.w)) * (_VitTLip - _VitTNoseRest) * 0.6;
    float3 dm = p - _VitMouth.xyz;
    t += exp(-dot(dm, dm) / (_VitMouth.w * _VitMouth.w)) * _VitTMouth;
    return t;
}

// Skin is nearly a black body (emissivity 0.98) seen straight on; at grazing angles it reflects more of the room and emits
// less, so a camera that sees the skin edge-on reads it cooler than it is. cosTheta: between the surface normal and the view.
float VitEmissivity(float cosTheta)
{
    float g = pow(saturate(1.0 - saturate(cosTheta)), 7.0);
    return 0.98 * (1.0 - 0.9 * g);
}

// What a radiometric camera reports for that patch (linearised): emitted plus reflected.
float VitApparent(float t, float cosTheta) { float e = VitEmissivity(cosTheta); return e * t + (1.0 - e) * _VitTRoom; }

// ---- current dipoles (ECG: the heart, EEG: patches of cortex) ----
float4 _VitDipPos[12];   // xyz body space
float4 _VitDipMom[12];   // xyz moment (arbitrary units: _VitPotScale makes it volts at the skin)
float _VitDipCount, _VitPotScale, _VitPotRef, _VitPotRange, _VitPotSoft;

float VitPotential(float3 p)
{
    float v = 0;
    for (int k = 0; k < 12; k++)
    {
        if (k >= (int)_VitDipCount) break;
        // A softened point dipole: the torso's bounded volume (ECG) or the skull's smearing (EEG) keep the near field finite.
        float3 r = p - _VitDipPos[k].xyz;
        float q = dot(r, r) + _VitPotSoft * _VitPotSoft;
        v += dot(_VitDipMom[k].xyz, r) / (q * sqrt(q));
    }
    return v * _VitPotScale - _VitPotRef;
}

// ---- colour scales ----
// IRONBOW: black - purple - red - orange - yellow - white, the usual thermal palette.
half3 VitIronbow(float x)
{
    x = saturate(x);
    half3 c0 = half3(0.00, 0.00, 0.04), c1 = half3(0.32, 0.00, 0.52), c2 = half3(0.80, 0.08, 0.34),
          c3 = half3(0.98, 0.42, 0.04), c4 = half3(1.00, 0.84, 0.12), c5 = half3(1.00, 1.00, 0.92);
    if (x < 0.2) return lerp(c0, c1, x / 0.2);
    if (x < 0.42) return lerp(c1, c2, (x - 0.2) / 0.22);
    if (x < 0.66) return lerp(c2, c3, (x - 0.42) / 0.24);
    if (x < 0.88) return lerp(c3, c4, (x - 0.66) / 0.22);
    return lerp(c4, c5, (x - 0.88) / 0.12);
}

// Negative blue, zero white-grey, positive red (body-surface and scalp potential maps).
half3 VitDiverging(float v)
{
    v = clamp(v, -1.0, 1.0);
    half3 neg = half3(0.16, 0.42, 1.00), mid = half3(0.92, 0.92, 0.95), pos = half3(1.00, 0.24, 0.16);
    return v < 0 ? lerp(mid, neg, -v) : lerp(mid, pos, v);
}

// The chunk vertex format: UNorm16 xyz in the chunk's box (+ id in w), SNorm8 normal.
#endif
