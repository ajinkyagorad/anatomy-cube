// VR rooms (round 4): the terrace and the studio. Unlit and opaque: a photoscanned texture (Poly
// Haven, CC0) times its ambient-occlusion map times light baked into the vertex colours when the
// room is built. No real-time lights, no shadows, one texture pair per material, so the room costs
// a few thousand triangles and almost no fragment work.
Shader "Anatomy/CubeWorld"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _AOTex ("Ambient occlusion", 2D) = "white" {}
        _Tint ("Tint", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry-10" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_AOTex); SAMPLER(sampler_AOTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST; float4 _Tint;
            CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; float4 col : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; float4 col : COLOR; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A v)
            {
                V o; UNITY_SETUP_INSTANCE_ID(v); ZERO_INITIALIZE(V, o); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.cs = TransformObjectToHClip(v.pos.xyz); o.uv = v.uv * _MainTex_ST.xy + _MainTex_ST.zw; o.col = v.col;
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb * SAMPLE_TEXTURE2D(_AOTex, sampler_AOTex, i.uv).r;
                return half4(c * i.col.rgb * _Tint.rgb, 1);
            }
            ENDHLSL
        }
    }
}
