// DEVICES (0.2.50): IMAGING - the picture of an X-ray, a CT slice, an MRI slice, a PET scan or a DEXA scan, computed from the
// atlas body voxelised into tissue classes (DataPipeline/cube/imaging_volume.py -> imaging-volume.bin, 3 mm, R8 = tissue id).
// Per tissue the C# side passes one number in _Val (Anatomy/Scripts/AnatomyCubeVitalsImaging.cs works it out from real
// tissue properties):
//   _Mode 0, PROJECTION (X-ray, DEXA): the linear attenuation (per metre) at the tube's voltage - or for DEXA the bone
//            mineral per metre. Each pixel of the detector follows the ray from the focal spot (_Src) to itself and sums
//            value x length (what the exponential of the transmitted beam gives back); shown as on a radiograph: bone white,
//            air black. Metal implants (_Met*) are added analytically: the ray's chord through each capsule, x its metal.
//   _Mode 1, SLICE: CT numbers (Hounsfield units) or the MRI signal from the sequence; the eight voxels round each pixel
//            are blended so the 3 mm grid does not show as steps.
//   _Mode 2, PET MIP: parallel rays along _Dir, the maximum of the tracer uptake (_Val2, SUV) on each; shown black on white.
//   _Mode 3, PET SLICE: the CT slice (_Val, soft-tissue window) under the uptake (_Val2) blurred to PET's ~5 mm, in a hot
//            colour scale (_View 0 fused, 1 PET alone black on white, 2 CT alone).
//   _Mode 9: a copy of _MainTex revealed from the top down to _Reveal (DEXA's arm sweeping down the body).
// _ImgToBody maps the image (x, y in -0.5..0.5) to the body; _Map = (scale, bias, gamma, noise); _Clip = the body box
// the X-ray integrates over (arms out of the beam for a lateral). Output: grey (or colour) in RGB, alpha 0 where only air is.
Shader "Anatomy/CubeScan"
{
    Properties { _MainTex ("source (mode 9)", 2D) = "black" {} }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            ZWrite Off ZTest Always Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            Texture3D<float> _Vol;
            sampler2D _MainTex;
            float4 _VolOrigin, _VolSize;
            float _Val[32], _Val2[32];
            float _Mode, _Circle, _View, _Reveal, _MetN;
            float4 _Map, _Map2, _Src, _Dir, _ClipMin, _ClipMax, _Split;
            float4 _MetA[40], _MetB[40], _MetC[40];
            float4x4 _ImgToBody;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A v) { V o; o.cs = UnityObjectToClipPos(v.pos); o.uv = v.uv; return o; }

            float H(float2 p) { uint2 q = (uint2)(int2)floor(p + 65536.0); uint h = q.x * 73856093u ^ q.y * 19349663u; h ^= h >> 13; h *= 1274126177u; h ^= h >> 16; return (h & 0xFFFFFF) / 16777215.0; }
            float Id(int3 k) { if (any(k < 0) || any(k >= (int3)_VolSize.xyz)) return 0; return round(_Vol.Load(int4(k, 0)) * 255.0); }
            int3 Cell(float3 pb) { return (int3)floor((pb - _VolOrigin.xyz) / _VolOrigin.w); }
            float ValAt(float3 pb)
            {
                float3 g = (pb - _VolOrigin.xyz) / _VolOrigin.w - 0.5;
                int3 b = (int3)floor(g); float3 f = g - b;
                float v000 = _Val[(int)Id(b)], v100 = _Val[(int)Id(b + int3(1, 0, 0))], v010 = _Val[(int)Id(b + int3(0, 1, 0))], v110 = _Val[(int)Id(b + int3(1, 1, 0))];
                float v001 = _Val[(int)Id(b + int3(0, 0, 1))], v101 = _Val[(int)Id(b + int3(1, 0, 1))], v011 = _Val[(int)Id(b + int3(0, 1, 1))], v111 = _Val[(int)Id(b + int3(1, 1, 1))];
                return lerp(lerp(lerp(v000, v100, f.x), lerp(v010, v110, f.x), f.y), lerp(lerp(v001, v101, f.x), lerp(v011, v111, f.x), f.y), f.z);
            }
            // The tracer's uptake at a point: the urine/bile class is the bladder below _Split.x (urine, hot) and the
            // gallbladder above it (bile, _Split.y).
            float Up(float3 pb)
            {
                int id = (int)Id(Cell(pb));
                return id == 10 && pb.y > _Split.x ? _Split.y : _Val2[id];
            }
            float AirAt(float3 pb) { return Id(Cell(pb)) < 0.5 ? 1 : 0; }

            // The length of the ray (from o along unit d) inside metal capsule i: a cylinder a-b of radius r (a sphere if
            // a = b; flat-ended if _MetC.w < 0), or (_MetC.w > 0) a hemispherical shell - the cup of a hip - between radius r and _MetC.w, open along _MetC.xyz.
            float Chord(int i, float3 o, float3 d)
            {
                float3 a = _MetA[i].xyz, b = _MetB[i].xyz; float r = _MetA[i].w;
                if (_MetC[i].w > 0)
                {
                    float3 w = o - a; float bq = dot(w, d), c0 = dot(w, w) - r * r, h0 = bq * bq - c0;
                    if (h0 <= 0) return 0;
                    float s0 = sqrt(h0), t0 = -bq - s0, t3 = -bq + s0;
                    float ri = _MetC[i].w, h1 = bq * bq - (dot(w, w) - ri * ri);
                    float sum = 0;
                    if (h1 <= 0) { float3 m = o + d * (0.5 * (t0 + t3)); return dot(m - a, _MetC[i].xyz) < 0 ? t3 - t0 : 0; }
                    float s1 = sqrt(h1), t1 = -bq - s1, t2 = -bq + s1;
                    if (dot(o + d * (0.5 * (t0 + t1)) - a, _MetC[i].xyz) < 0) sum += t1 - t0;
                    if (dot(o + d * (0.5 * (t2 + t3)) - a, _MetC[i].xyz) < 0) sum += t3 - t2;
                    return sum;
                }
                float3 ab = b - a; float len = length(ab);
                if (len < 1e-5)
                {
                    float dist = length(cross(a - o, d));
                    return dist < r ? 2 * sqrt(r * r - dist * dist) : 0;
                }
                float3 e = ab / len;
                float be = dot(d, e), den = 1 - be * be;
                if (_MetC[i].w < 0)
                {
                    // A flat-ended cylinder (a disc, a plate): the ray inside the infinite cylinder and between the end planes.
                    float3 w = o - a; float s0 = dot(w, e);
                    float3 ws = w - e * s0, ds = d - e * be;
                    float qa = dot(ds, ds), qb = dot(ws, ds), qc = dot(ws, ws) - r * r;
                    float t0 = -1e9, t1 = 1e9, t2 = -1e9, t3 = 1e9;
                    if (qa < 1e-8) { if (qc > 0) return 0; }
                    else { float h = qb * qb - qa * qc; if (h <= 0) return 0; h = sqrt(h); t0 = (-qb - h) / qa; t1 = (-qb + h) / qa; }
                    if (abs(be) < 1e-6) { if (s0 < 0 || s0 > len) return 0; }
                    else { float ta = -s0 / be, tb = (len - s0) / be; t2 = min(ta, tb); t3 = max(ta, tb); }
                    return max(0, min(t1, t3) - max(t0, t2));
                }
                if (den < 1e-4)
                {
                    float dist = length(cross(a - o, d));
                    return dist < r ? len : 0;
                }
                float3 w0 = o - a;
                float tc = clamp((dot(e, w0) - be * dot(d, w0)) / den, 0, len);
                float dist = length(cross(a + e * tc - o, d));
                if (dist >= r) return 0;
                return min(2 * sqrt(r * r - dist * dist) / sqrt(den), len / max(abs(be), 1e-3));
            }

            // The ray's entry and exit of the volume (and the clip box).
            float2 Slab(float3 o, float3 d)
            {
                float3 lo = max(_ClipMin.xyz, _VolOrigin.xyz), hi = min(_ClipMax.xyz, _VolOrigin.xyz + _VolSize.xyz * _VolOrigin.w);
                float3 inv = 1.0 / (abs(d) > 1e-6 ? d : 1e-6);
                float3 t0 = (lo - o) * inv, t1 = (hi - o) * inv;
                return float2(max(max(min(t0.x, t1.x), min(t0.y, t1.y)), min(t0.z, t1.z)), min(min(max(t0.x, t1.x), max(t0.y, t1.y)), max(t0.z, t1.z)));
            }

            float3 Hot(float t) { return saturate(float3(t * 2.6, t * 2.6 - 1.0, t * 3.0 - 2.0)); }

            float4 frag(V i) : SV_Target
            {
                if (_Mode > 8.5)
                {
                    if (i.uv.y < 1.0 - _Reveal) return float4(0, 0, 0, 1);
                    return tex2D(_MainTex, i.uv);
                }
                float2 c = i.uv - 0.5;
                if (_Circle > 0.5 && length(c) > 0.5) return float4(0, 0, 0, 0);
                float3 p = mul(_ImgToBody, float4(c, 0, 1)).xyz;
                float noise = (H(i.uv * 4096.0) + H(i.uv * 4096.0 + 17.0) - 1.0) * _Map.w;
                if (_Mode < 0.5)
                {
                    float3 d = p - _Src.xyz; float L = length(d); d /= L;
                    float2 t = Slab(_Src.xyz, d);
                    float ta = t.x, tb = min(t.y, L);
                    float sum = 0;
                    if (tb > ta)
                    {
                        const int N = 200;
                        float ds = (tb - ta) / N, j = H(i.uv * 2048.0);
                        for (int s = 0; s < N; s++)
                            sum += _Val[(int)Id(Cell(_Src.xyz + d * (ta + ds * (s + j))))];
                        sum *= ds;
                    }
                    for (int m = 0; m < (int)_MetN; m++) sum += Chord(m, _Src.xyz, d) * _MetB[m].w;
                    float g = pow(saturate(sum * _Map.x + _Map.y), _Map.z) + noise * saturate(sum);
                    return float4(g, g, g, 1);
                }
                if (_Mode < 1.5)
                {
                    float v = ValAt(p);
                    float g = pow(saturate(v * _Map.x + _Map.y + noise), _Map.z);
                    return float4(g, g, g, AirAt(p) > 0.5 ? 0.25 : 1);   // air faint: in the body only the slice of tissue shows
                }
                if (_Mode < 2.5)
                {
                    float3 d = normalize(_Dir.xyz), o = p - d * 2.0;
                    float2 t = Slab(o, d);
                    float mx = 0;
                    if (t.y > t.x)
                    {
                        const int N = 180;
                        float ds = (t.y - t.x) / N, j = H(i.uv * 2048.0);
                        for (int s = 0; s < N; s++) mx = max(mx, Up(o + d * (t.x + ds * (s + j))));
                    }
                    mx *= 1.0 + noise;   // counting noise: few photons, a grainy picture
                    float g = 1.0 - pow(saturate(mx * _Map.x), _Map.z);
                    return float4(g, g, g, 1);
                }
                // PET slice: the uptake blurred over ~5 mm (PET's resolution), the CT under it.
                float3 du = mul((float3x3)_ImgToBody, float3(1, 0, 0)), dv = mul((float3x3)_ImgToBody, float3(0, 1, 0));
                float3 su = normalize(du) * 0.0035, sv = normalize(dv) * 0.0035;
                float pet = (Up(p) * 2 + Up(p + su) + Up(p - su) + Up(p + sv) + Up(p - sv) + Up(p + su + sv) + Up(p - su - sv) + Up(p + su - sv) + Up(p - su + sv)) / 10.0;
                pet = max(0, pet * (1.0 + noise * 3.0));
                float ct = pow(saturate(ValAt(p) * _Map.x + _Map.y), 1.0);
                float u = saturate(pet * _Map2.x);
                float alpha = AirAt(p) > 0.5 && u < 0.05 ? 0.25 : 1;
                if (_View > 1.5) return float4(ct, ct, ct, alpha);
                if (_View > 0.5) { float g = 1.0 - pow(u, 0.8); return float4(g, g, g, alpha); }
                float a = saturate(u * 1.6) * 0.85;
                return float4(lerp(float3(ct, ct, ct), Hot(u), a), alpha);
            }
            ENDHLSL
        }
    }
}
