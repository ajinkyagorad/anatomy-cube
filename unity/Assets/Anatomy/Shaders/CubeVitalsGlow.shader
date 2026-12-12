// SENSORS (0.2.42): the instruments' light - air and gas particles, photons, glows on the cortex (billboards that always face
// the eye), and ribbons (the heart's dipole loop, a camera's field of view, lead axes). One dynamic mesh per frame:
//   POSITION   the point (world space)
//   COLOR      colour and strength
//   TEXCOORD0  xy corner (-1..1); z size (m); w 0 = billboard, 1 = ribbon
//   TEXCOORD1  xyz the ribbon's direction (ribbons only)
// Additive, no depth write. A box draws the mesh again with its matrix and clips it to the box (_ClipOn, _Clip).
Shader "Anatomy/CubeVitalsGlow"
{
    Properties { }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+25" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off ZTest LEqual Cull Off Blend One One
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float _ClipOn; float4x4 _Clip;
            struct A { float4 pos : POSITION; half4 col : COLOR; float4 uv : TEXCOORD0; float3 dir : TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs : SV_POSITION; half4 col : COLOR; float3 uv : TEXCOORD0; float3 ws : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A v)
            {
                V o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = TransformObjectToWorld(v.pos.xyz);
                float3 toEye = normalize(GetCameraPositionWS() - p);
                float scale = length(float3(unity_ObjectToWorld[0].x, unity_ObjectToWorld[1].x, unity_ObjectToWorld[2].x));   // a box magnifies the size too
                float size = v.uv.z * scale;
                float3 off;
                if (v.uv.w < 0.5)
                {
                    float3 right = normalize(cross(float3(0, 1, 0), toEye) + float3(1e-5, 0, 0));
                    float3 up = cross(toEye, right);
                    off = (right * v.uv.x + up * v.uv.y) * size;
                }
                else
                {
                    float3 d = normalize(mul((float3x3)unity_ObjectToWorld, v.dir) + 1e-6);
                    float3 side = normalize(cross(d, toEye) + 1e-6);
                    off = side * v.uv.y * size;
                }
                o.ws = p + off;
                o.cs = TransformWorldToHClip(o.ws);
                o.col = v.col; o.uv = float3(v.uv.xy, v.uv.w);
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                if (_ClipOn > 0.5) { float3 b = mul(_Clip, float4(i.ws, 1)).xyz; if (any(abs(b) > 0.5)) discard; }
                float r = i.uv.z < 0.5 ? length(i.uv.xy) : abs(i.uv.y);
                float core = saturate(1.0 - r);
                float a = i.uv.z < 0.5 ? core * core * (0.6 + 0.4 * core) : smoothstep(0.0, 1.0, core);
                return half4(i.col.rgb * i.col.a * a, 0);
            }
            ENDHLSL
        }
    }
}
