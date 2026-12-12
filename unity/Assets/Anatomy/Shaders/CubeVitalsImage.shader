// SENSORS (0.2.42): an instrument's picture on the monitor (and, for ultrasound, on the fan in the body).
//   _Mode 0: the thermal camera's sensor (R = apparent temperature - 30 C), shown in IRONBOW or WHITE HOT over
//            _TLow.._THigh, pixel for pixel (point sampled: at a distance the nostrils really are a few pixels).
//   _Mode 1: a grey image (ultrasound B-mode), _Fan: only inside the scan sector, transparent outside it.
//   _Mode 2: a colour image (0.2.50: PET fused over CT), as _Mode 1 otherwise.
Shader "Anatomy/CubeVitalsImage"
{
    Properties
    {
        _MainTex ("Image", 2D) = "black" {}
        _Mode ("Mode", Float) = 0
        _Palette ("0 ironbow, 1 white hot", Float) = 0
        _TLow ("Low (C)", Float) = 26
        _THigh ("High (C)", Float) = 37
        _Alpha ("Alpha", Float) = 1
        _Fan ("Fan: x half angle (rad), y apex depth / range, z 1 = on", Vector) = (0.5, 0.3, 0, 0)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+18" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off ZTest LEqual Cull Off Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "CubeVitals.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_point_clamp); SAMPLER(sampler_linear_clamp);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST; float _Mode, _Palette, _TLow, _THigh, _Alpha; float4 _Fan;
            CBUFFER_END
            float _ClipOn; float4x4 _Clip;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; float3 ws : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A v)
            {
                V o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.ws = TransformObjectToWorld(v.pos.xyz); o.cs = TransformWorldToHClip(o.ws); o.uv = v.uv; return o;
            }
            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                if (_ClipOn > 0.5) { float3 b = mul(_Clip, float4(i.ws, 1)).xyz; if (any(abs(b) > 0.5)) discard; }
                if (_Mode < 0.5)
                {
                    float raw = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_point_clamp, i.uv, 0).r;
                    if (raw < -50.0) return half4(0, 0, 0, 0);   // no skin there: the head alone, no room behind it
                    float t = raw + 30.0;
                    float x = saturate((t - _TLow) / max(_THigh - _TLow, 0.5));
                    half3 c = _Palette < 0.5 ? VitIronbow(x) : half3(x, x, x);
                    return half4(c, _Alpha);
                }
                // The scan converter writes alpha 0 outside the sector; _Fan.z: in the body, faint where the image is dark.
                float4 s = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_linear_clamp, i.uv, 0);
                float g = s.r, a = _Alpha * s.a;
                if (_Mode > 1.5)   // colour (a PET scan fused over its CT)
                {
                    if (_Fan.z > 0.5) a *= saturate(0.3 + max(s.r, max(s.g, s.b)) * 1.5);
                    return half4(s.rgb, a);
                }
                if (_Fan.z > 0.5) a *= saturate(0.3 + g * 1.5);
                return half4(g * 0.95, g * 0.98, g, a);
            }
            ENDHLSL
        }
    }
}
