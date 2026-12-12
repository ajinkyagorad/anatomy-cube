// SENSORS (0.2.42): ULTRASOUND - the B-mode picture, traced through the atlas's trunk voxelised into acoustic materials
// (DataPipeline/cube/echo_volume.py -> echo-volume.bin, 2.5 mm). For each pixel of the fan (a convex 3.5 MHz probe: apex
// _Rc behind the face, +-_Half radians, _Depth deep) the beam is followed from the skin down: every step loses some energy
// (soft tissue a little, fluid almost none, bone and air nearly all), every change of material reflects part of it (a
// bright interface, strongest where the impedances differ most), and the echo from the pixel is its material's own
// scattering (speckle, elongated across the beam) times what survived the round trip, with time-gain compensation for
// ordinary soft tissue and log compression. So, as on a real scanner: the skin line, the fat and muscle layers, organs
// in grey, vessels, chambers and the bladder black with brighter tissue behind, bone a bright curve with a black shadow,
// lung and gas a bright line repeating below (A-lines). Output: grey in R, alpha 0 outside the fan.
Shader "Anatomy/CubeEchoScan"
{
    Properties { _MainTex ("unused", 2D) = "black" {} }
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
            Texture3D<float4> _Vol;          // R material id / 255, G brightness (0.5 = 1.0)
            float4 _VolOrigin;               // xyz origin (body), w voxel size
            float4 _VolSize;                 // voxels
            float4 _Mat[24];                 // per material: echogenicity, intensity loss per metre, impedance, style
            float _Rc, _Half, _Depth, _Contact, _Gain, _Debug, _Frame;
            float4x4 _EchoProbeToBody;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A v) { V o; o.cs = UnityObjectToClipPos(v.pos); o.uv = v.uv; return o; }

            float H(float3 p) { uint3 q = (uint3)(int3)floor(p + 65536.0); uint h = q.x * 73856093u ^ q.y * 19349663u ^ q.z * 83492791u; h ^= h >> 13; h *= 1274126177u; h ^= h >> 16; return (h & 0xFFFFFF) / 16777215.0; }
            float N3(float3 q) { float3 i = floor(q), f = frac(q); f = f * f * (3 - 2 * f);
                return lerp(lerp(lerp(H(i), H(i + float3(1, 0, 0)), f.x), lerp(H(i + float3(0, 1, 0)), H(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(H(i + float3(0, 0, 1)), H(i + float3(1, 0, 1)), f.x), lerp(H(i + float3(0, 1, 1)), H(i + float3(1, 1, 1)), f.x), f.y), f.z); }

            // The material at a probe-space point (x across, z depth): id and brightness. Positions are dithered by a fraction
            // of a voxel so the 2.5 mm grid never shows as steps.
            float2 Mat(float x, float z, float jit)
            {
                float3 pb = mul(_EchoProbeToBody, float4(x, 0, z, 1)).xyz;
                float3 g = (pb - _VolOrigin.xyz) / _VolOrigin.w + (float3(H(pb * 3000 + jit), H(pb * 3100 + 7), H(pb * 2900 + 13)) - 0.5) * 0.9;
                int3 k = (int3)floor(g);
                if (any(k < 0) || any(k >= (int3)_VolSize.xyz)) return float2(3, 1);   // beyond the volume: soft tissue
                float4 s = _Vol.Load(int4(k, 0));
                return float2(round(s.r * 255.0), s.g * 2.0);
            }

            float4 frag(V i) : SV_Target
            {
                float wImg = 2.0 * (_Rc + _Depth) * sin(_Half);
                float zTop = -_Rc * (1.0 - cos(_Half));
                float x = (i.uv.x - 0.5) * wImg, z = zTop + (1.0 - i.uv.y) * (_Depth - zTop);
                float zc = z + _Rc;
                float r = length(float2(x, zc)), th = atan2(x, zc);
                if (abs(th) > _Half || r < _Rc || r > _Rc + _Depth) return float4(0, 0, 0, 0);
                if (_Debug > 0.5) { float2 q = Mat(x, z, 0); return float4(q.x / 24.0, 0, 0, 1); }
                if (_Contact < 0.5) return float4(0.012, 0, 0, 1);   // no contact: air under the probe, nothing returns
                float2 dir = float2(sin(th), cos(th));
                const int N = 44; const float dI = 0.0012;
                float rEnd = max(r - dI, _Rc);
                float ds = (rEnd - _Rc) / N;
                float I = 1.0, prevImp = 1.6, airAt = -1;
                for (int s = 1; s <= N; s++)
                {
                    float rr = _Rc + ds * s;
                    float2 p = dir * rr - float2(0, _Rc);
                    float id = Mat(p.x, p.y, s).x;
                    if (id < 0.5 && rr < _Rc + 0.025) id = 3;   // the probe pressed into the skin with gel: no air under its face
                    float4 m = _Mat[(int)id];
                    float R = (m.z - prevImp) / (m.z + prevImp); R *= R;
                    I *= (1.0 - R) * exp(-m.y * ds);
                    if (m.w > 1.5 && m.w < 2.5 && airAt < 0) airAt = rr;
                    prevImp = m.z;
                }
                // This pixel's own material, and an interface if the material changes within the last 1.2 mm.
                float2 p0 = dir * rEnd - float2(0, _Rc);
                float2 q0 = Mat(p0.x, p0.y, 99), q1 = Mat(x, z, 98);
                if (r < _Rc + 0.025) { if (q0.x < 0.5) q0.x = 3; if (q1.x < 0.5) q1.x = 3; }
                float4 m0 = _Mat[(int)q0.x], m1 = _Mat[(int)q1.x];
                float Rp = (m1.z - m0.z) / (m1.z + m0.z);
                float edge = q0.x != q1.x ? (abs(Rp) * 2.2 + 0.18) : 0;
                // Speckle: fine grains, longer across the beam than along it; it changes as the probe moves, as in life.
                float3 sp3 = float3(x * 650.0, z * 1500.0, 0.0);
                float n = N3(sp3) * 0.6 + N3(sp3 * 2.1 + 17.0) * 0.4;
                float speck = -log(max(1.0 - n * 0.985, 1e-3)) * 0.75;
                float style = m1.w;
                if (style > 0.5 && style < 1.5) speck *= 0.55 + 0.6 * N3(float3(x * 250.0, z * 2600.0, 3.0));   // muscle and nerve: fibres
                if (style > 4.5 && style < 5.5) speck += step(0.86, N3(float3(x * 300.0, z * 500.0, 9.0))) * 1.5;   // fat: bright septa
                if (style > 5.5) speck *= 0.6 + 0.8 * N3(float3(x * 120.0, z * 160.0, 5.0));                       // bowel: mixed contents
                float scatter = m1.x * q1.y * speck;
                if (style > 3.5 && style < 4.5) scatter *= 0.25;   // fluid: nearly no scatterers
                // A-lines: the air surface's echo bounces between it and the probe, repeating at equal depths.
                float reverb = 0;
                if (airAt > 0 && r > airAt + 0.002)
                {
                    float d0 = airAt - _Rc, mm = (r - _Rc) / max(d0, 0.004);
                    float k = frac(mm); reverb = exp(-pow((k < 0.5 ? k : 1 - k) * d0 / 0.0011, 2)) * exp(-mm * 0.6) * 0.9 + 0.04 * N3(sp3 * 0.7);
                }
                float g = ((scatter + edge) * I + reverb) * _Gain;
                g = 1.0 - exp(-g * 2.4);
                g *= smoothstep(_Rc + _Depth, _Rc + _Depth - 0.004, r) * smoothstep(_Half, _Half - 0.03, abs(th));
                return float4(saturate(g), 0, 0, 1);
            }
            ENDHLSL
        }
    }
}
