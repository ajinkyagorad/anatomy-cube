Shader "Holo/Orb"
{
    // Soft volumetric-looking body for organic / bioluminescent / crystal UI.
    // Two-sided additive fresnel shell with animated interior noise, so it reads as
    // a glowing volume rather than a solid ball.
    Properties
    {
        _BaseColor      ("Inner Color", Color)            = (0.35, 0.10, 0.65, 1)
        _RimColor       ("Rim Color", Color)              = (0.95, 0.45, 1.00, 1)
        _RimPower       ("Rim Power", Range(0.5, 12))     = 2.2
        _RimIntensity   ("Rim Intensity", Range(0, 8))    = 2.0
        _CoreIntensity  ("Core Intensity", Range(0, 4))   = 0.5

        [Header(Interior)]
        _NoiseScale     ("Noise Scale", Float)            = 3.5
        _NoiseSpeed     ("Noise Speed", Float)            = 0.25
        _NoiseIntensity ("Noise Intensity", Range(0, 3))  = 0.9

        [Header(Breathing)]
        _PulseSpeed     ("Pulse Speed", Float)            = 1.1
        _PulseAmount    ("Pulse Amount", Range(0, 0.4))   = 0.05
        _Phase          ("Phase", Float)                  = 0

        _Dim            ("Dim", Range(0, 1))              = 1
    }

    SubShader
    {
        Tags
        {
            "RenderType"     = "Transparent"
            "Queue"          = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "HoloOrbForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha One
            ZWrite Off
            Cull Off   // front + back shell doubles up the rim, giving depth

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "HoloCommon.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _RimColor;
                float  _RimPower;
                float  _RimIntensity;
                float  _CoreIntensity;
                float  _NoiseScale;
                float  _NoiseSpeed;
                float  _NoiseIntensity;
                float  _PulseSpeed;
                float  _PulseAmount;
                float  _Phase;
                float  _Dim;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                // Breathe along the normal so the silhouette moves like a living thing.
                float wobble = sin(_Time.y * _PulseSpeed + _Phase + IN.positionOS.y * 3.0) * 0.5 + 0.5;
                float3 posOS = IN.positionOS.xyz + IN.normalOS * wobble * _PulseAmount;

                OUT.positionOS = posOS;
                OUT.positionWS = TransformObjectToWorld(posOS);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS   = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 N = normalize(IN.normalWS);
                float3 V = normalize(GetCameraPositionWS() - IN.positionWS);
                float ndv = abs(dot(N, V));

                float fres = pow(saturate(1.0 - ndv), _RimPower);

                // Drifting interior structure, sampled in object space.
                float2 np = IN.positionOS.xy * _NoiseScale + float2(_Time.y * _NoiseSpeed, -_Time.y * _NoiseSpeed * 0.7);
                float n = Holo_Fbm(np + IN.positionOS.z * _NoiseScale * 0.5);
                n = pow(saturate(n), 1.8);

                float3 col = _BaseColor.rgb * _CoreIntensity;
                col += _BaseColor.rgb * n * _NoiseIntensity;
                col += _RimColor.rgb * fres * _RimIntensity;

                float alpha = _CoreIntensity * 0.18 + n * _NoiseIntensity * 0.22 + fres * _RimIntensity * 0.35;

                alpha *= _Dim * _BaseColor.a;
                col   *= _Dim;

                return half4(col, saturate(alpha));
            }
            ENDHLSL
        }
    }
    Fallback Off
}
