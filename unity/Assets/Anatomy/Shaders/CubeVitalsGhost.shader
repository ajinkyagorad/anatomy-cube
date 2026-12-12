// DEVICES (0.2.50): the big imaging machines (the CT gantry, the MRI magnet) at their real size round the life-size body,
// drawn as tinted glass so the body inside stays visible: faint face-on, stronger at grazing angles (the edges read),
// vertex colours, no depth write.
Shader "Anatomy/CubeVitalsGhost"
{
    Properties { _Alpha ("Alpha", Float) = 0.13 }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+12" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off ZTest LEqual Cull Off Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Alpha;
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
                float f = 1.0 - abs(dot(n, vd));
                float diff = 0.55 + 0.45 * saturate(dot(n, normalize(vd + float3(0, 0.8, 0))));
                float a = _Alpha * i.col.a * (0.5 + 1.5 * f * f * f);
                return half4(i.col.rgb * diff + f * f * 0.15, saturate(a));
            }
            ENDHLSL
        }
    }
}
