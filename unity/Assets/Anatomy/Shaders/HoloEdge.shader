Shader "Holo/Edge"
{
    // Pure additive emissive, driven by vertex colour. Used for LineRenderers
    // (constellations, mind maps, ribbons, orbit rings) and wireframe meshes.
    // A travelling pulse can be sent along the line via UV.x.
    Properties
    {
        _BaseColor     ("Color", Color)                 = (0.45, 0.90, 1.00, 1)
        _Intensity     ("Intensity", Range(0, 8))       = 1.6

        [Header(Pulse)]
        _PulseSpeed    ("Pulse Speed", Float)           = 0.9
        _PulseWidth    ("Pulse Width", Range(0.01, 1))  = 0.12
        _PulseIntensity("Pulse Intensity", Range(0, 8)) = 2.5
        _Phase         ("Phase", Float)                 = 0

        [Header(Flow)]
        _DashCount     ("Dash Count", Float)            = 0      // 0 = solid line
        _DashSpeed     ("Dash Speed", Float)            = 1.0

        _Dim           ("Dim", Range(0, 1))             = 1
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
            Name "HoloEdgeForward"
            Tags { "LightMode" = "UniversalForward" }

            // Straight additive, and now actually true to the comment: the second pair
            // keeps the destination alpha, so lines really do not occlude passthrough.
            Blend One One, Zero One
            ZWrite Off
            Cull Off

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
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float  _Intensity;
                float  _PulseSpeed;
                float  _PulseWidth;
                float  _PulseIntensity;
                float  _Phase;
                float  _DashCount;
                float  _DashSpeed;
                float  _Dim;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv    = IN.uv;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 col = _BaseColor.rgb * IN.color.rgb * _Intensity;
                float alpha = _BaseColor.a * IN.color.a;

                // Soften across the ribbon width so lines don't alias to bare pixels.
                float across = 1.0 - pow(abs(IN.uv.y * 2.0 - 1.0), 2.0);
                alpha *= across;

                // Energy pulse running along the line.
                float t = frac(_Time.y * _PulseSpeed + _Phase);
                float dist = abs(frac(IN.uv.x - t + 0.5) - 0.5);
                float pulse = smoothstep(_PulseWidth, 0.0, dist);
                col += _BaseColor.rgb * pulse * _PulseIntensity;

                // Optional dashes (data-flow feel).
                if (_DashCount > 0.5)
                {
                    float dash = frac(IN.uv.x * _DashCount - _Time.y * _DashSpeed);
                    alpha *= smoothstep(0.0, 0.15, dash) * smoothstep(1.0, 0.55, dash);
                }

                return half4(col * alpha * _Dim, 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
