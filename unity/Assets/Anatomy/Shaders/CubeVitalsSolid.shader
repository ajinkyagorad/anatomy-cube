// SENSORS (0.2.42): the instruments themselves - the thermal camera, electrodes, the finger clip, the ultrasound probe.
// Procedural meshes with vertex colours, a soft key light from above the eye, a little specular and a rim, opaque.
Shader "Anatomy/CubeVitalsSolid"
{
    Properties { _Emit ("Emission from vertex alpha", Float) = 1 }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry+5" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On ZTest LEqual Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Emit;
            CBUFFER_END
            float _ClipOn; float4x4 _Clip;
            struct A { float4 pos : POSITION; float3 n : NORMAL; half4 col : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs : SV_POSITION; float3 nw : TEXCOORD0; float3 ws : TEXCOORD1; half4 col : COLOR; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A v)
            {
                V o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.ws = TransformObjectToWorld(v.pos.xyz); o.nw = TransformObjectToWorldNormal(v.n);
                o.cs = TransformWorldToHClip(o.ws); o.col = v.col; return o;
            }
            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                if (_ClipOn > 0.5) { float3 b = mul(_Clip, float4(i.ws, 1)).xyz; if (any(abs(b) > 0.5)) discard; }
                float3 n = normalize(i.nw), vd = normalize(GetCameraPositionWS() - i.ws);
                float3 l = normalize(vd + float3(0, 0.8, 0));
                float diff = 0.35 + 0.65 * saturate(dot(n, l));
                float spec = pow(saturate(dot(n, normalize(l + vd))), 40.0) * 0.35;
                float rim = pow(1.0 - saturate(dot(n, vd)), 3.0) * 0.25;
                // Vertex alpha below 1 marks a light (an LED, a lens glint): it glows instead of shading.
                float glow = (1.0 - i.col.a) * _Emit;
                half3 c = i.col.rgb * lerp(diff, 1.6, glow) + spec + rim;
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
