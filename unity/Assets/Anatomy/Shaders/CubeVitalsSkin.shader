// SENSORS (0.2.42): a field painted on the skin, in the world - the face as the thermal camera sees it (ironbow), or the
// electric potential of the heart or the cortex on the chest or the scalp (blue - white - red). The anatomy's own skin
// chunks (packed v2 vertex format), drawn once more over the region, blended over whatever skin is shown.
// A box can draw it again clipped to its cube (_ClipOn, _Clip: world -> box unit cube).
Shader "Anatomy/CubeVitalsSkin"
{
    Properties
    {
        _Mode ("0 thermal, 1 potential", Float) = 0
        _Alpha ("Alpha", Float) = 0.85
        _TLow ("Thermal span low (C)", Float) = 26
        _THigh ("Thermal span high (C)", Float) = 37
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+12" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off ZTest LEqual Cull Back Blend SrcAlpha OneMinusSrcAlpha
            Offset -1, -1
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "CubeVitals.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Mode, _Alpha, _TLow, _THigh;
            CBUFFER_END
            float4x4 _BodyWorldToLocal;
            float _ClipOn; float4x4 _Clip;
            struct A { float4 pos : POSITION; float4 nrm : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs : SV_POSITION; float3 ws : TEXCOORD0; float3 nw : TEXCOORD1; float3 pb : TEXCOORD2; float field : TEXCOORD3; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A v)
            {
                V o; UNITY_SETUP_INSTANCE_ID(v); ZERO_INITIALIZE(V, o); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.ws = TransformObjectToWorld(v.pos.xyz);
                o.nw = normalize(mul((float3x3)unity_ObjectToWorld, v.nrm.xyz) + 1e-6);
                o.pb = mul(_BodyWorldToLocal, float4(o.ws, 1)).xyz;
                o.field = _Mode > 0.5 ? VitPotential(o.pb) : 0;   // smooth: per vertex is enough
                o.cs = TransformWorldToHClip(o.ws);
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                if (_ClipOn > 0.5) { float3 b = mul(_Clip, float4(i.ws, 1)).xyz; if (any(abs(b) > 0.5)) discard; }
                float3 n = normalize(i.nw), vd = normalize(_WorldSpaceCameraPos - i.ws);
                if (_Mode < 0.5)
                {
                    // What a thermal camera at the eye would see: emission falls at grazing angles.
                    float t = VitApparent(VitSkinTemperature(i.pb), abs(dot(n, vd)));
                    return half4(VitIronbow((t - _TLow) / max(_THigh - _TLow, 0.5)), _Alpha);
                }
                float v = i.field / max(_VitPotRange, 1e-6);
                float rim = 0.65 + 0.35 * abs(dot(n, vd));
                return half4(VitDiverging(v) * rim, _Alpha * saturate(0.12 + pow(abs(v), 0.7) * 1.4));
            }
            ENDHLSL
        }
    }
}
