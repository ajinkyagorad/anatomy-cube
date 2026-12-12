// The tour's guiding hand (round 15, owner: "Meta Quest hands ... not real skin colour, but this translucent hand"):
// pale, see-through, its silhouette brighter than its middle (fresnel), like the headset's own hands. A depth pre-pass keeps
// the fingers from showing through the palm.
Shader "Anatomy/GhostHand"
{
    Properties
    {
        _Tint ("Tint", Color) = (0.86, 0.92, 1, 1)
        _Core ("Alpha at the middle", Range(0, 1)) = 0.16
        _Rim ("Alpha at the edge", Range(0, 1)) = 0.75
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+100" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "Depth"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZWrite On ColorMask 0 Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct A { float4 pos : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A v) { V o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); o.cs = TransformObjectToHClip(v.pos.xyz); return o; }
            half4 frag(V i) : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "Glass"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off ZTest LEqual Cull Back Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Tint; half _Core; half _Rim;
            CBUFFER_END
            struct A { float4 pos : POSITION; float3 n : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs : SV_POSITION; float3 nw : TEXCOORD0; float3 ws : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A v)
            {
                V o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.ws = TransformObjectToWorld(v.pos.xyz); o.nw = TransformObjectToWorldNormal(v.n); o.cs = TransformWorldToHClip(o.ws);
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                float3 vdir = normalize(_WorldSpaceCameraPos - i.ws);
                half rim = pow(1.0 - saturate(abs(dot(normalize(i.nw), vdir))), 2.2);
                return half4(_Tint.rgb * (0.75 + 0.35 * rim), lerp(_Core, _Rim, rim));
            }
            ENDHLSL
        }
    }
}
