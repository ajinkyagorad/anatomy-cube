// SENSORS (0.2.42): ULTRASOUND 3D - the volume the probe has swept, rebuilt as a hologram. Every slice the fan passed
// through is marked in a coverage volume (_Cov); this raymarches a box through the tissue volume (_Vol) where it is
// covered, the way a 3D scanner renders its reconstruction: tissue as a faint haze, bone and strong boundaries bright,
// and fluid - blood in vessels and chambers, urine, bile - shown solid in colour ("inversion" mode), so the vessels and
// the bladder stand out as shapes. The box's local [-0.5, 0.5] maps to _RegionMin.._RegionMax of the volume (uvw).
Shader "Anatomy/CubeEchoHolo"
{
    Properties { _Alpha ("Alpha", Float) = 1 }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+28" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off ZTest LEqual Cull Front Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            Texture3D<float4> _Vol; Texture3D<float> _Cov;
            float4 _VolSize, _CovSize, _RegionMin, _RegionMax;
            float4 _Mat[24];
            CBUFFER_START(UnityPerMaterial)
                float _Alpha;
            CBUFFER_END
            struct A { float4 pos : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs : SV_POSITION; float3 os : TEXCOORD0; float3 co : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A v)
            {
                V o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.os = v.pos.xyz; o.cs = TransformObjectToHClip(v.pos.xyz);
                o.co = TransformWorldToObject(GetCameraPositionWS());
                return o;
            }
            float H(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 ro = i.co, rd = normalize(i.os - i.co);
                float3 t0 = (-0.5 - ro) / rd, t1 = (0.5 - ro) / rd;
                float3 tmin = min(t0, t1), tmax = max(t0, t1);
                float a = max(max(tmin.x, tmin.y), max(tmin.z, 0.0)), b = min(min(tmax.x, tmax.y), tmax.z);
                if (b <= a) discard;
                const int N = 56;
                float dt = (b - a) / N;
                float t = a + dt * H(i.cs.xy);   // dithered start: no slice rings
                float4 acc = 0; float prevId = -1;
                for (int s = 0; s < N; s++, t += dt)
                {
                    float3 p = ro + rd * t + 0.5;                                   // 0..1 in the box
                    float3 uvw = lerp(_RegionMin.xyz, _RegionMax.xyz, p);
                    int3 kc = (int3)floor(uvw * _CovSize.xyz);
                    if (_Cov.Load(int4(clamp(kc, 0, (int3)_CovSize.xyz - 1), 0)) < 0.5) { prevId = -1; continue; }
                    float id = round(_Vol.Load(int4(clamp((int3)floor(uvw * _VolSize.xyz), 0, (int3)_VolSize.xyz - 1), 0)).r * 255.0);
                    float4 m = _Mat[(int)id];
                    float4 c = 0;
                    if (m.w > 3.5 && m.w < 4.5) c = id < 9.5 ? float4(1.0, 0.18, 0.15, 0.22) : float4(1.0, 0.85, 0.25, 0.2);   // blood red, urine and bile amber
                    else if (id > 11.5 && id < 12.5) c = float4(0.95, 0.95, 0.9, 0.16);                                         // bone
                    else if (m.w > 1.5 && m.w < 2.5) c = float4(0.4, 0.55, 0.7, 0.03);                                          // air: a ghost
                    else if (id > 0.5) c = float4(0.55, 0.75, 0.9, 0.012 + 0.02 * m.x);                                          // tissue haze
                    if (prevId >= 0 && id != prevId && id > 0.5) c += float4(0.7, 0.9, 1.0, 0.06);                               // boundaries
                    prevId = id;
                    c.rgb *= c.a;
                    acc += (1.0 - acc.a) * c;
                    if (acc.a > 0.97) break;
                }
                return acc * _Alpha;
            }
            ENDHLSL
        }
    }
}
