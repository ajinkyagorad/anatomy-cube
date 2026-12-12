Shader "Bench/Beam"
{
    // Controller rays, leader lines and dimension lines.
    //
    // The profile is a real Gaussian beam rather than a soft-edged quad: the waist
    // expands along the beam as w(z) = w0*sqrt(1 + (z/zR)^2) and the intensity falls
    // as (w0/w(z))^2, so a long ray genuinely thins and dims into the distance and a
    // short one stays tight. That divergence is the cue that reads as "projected
    // light" instead of "a drawn line".
    //
    // Built for a LineRenderer: u runs along the beam, v across it.
    Properties
    {
        _BaseColor    ("Beam Color", Color)              = (0.22, 0.78, 1.00, 1)
        _TipColor     ("Tip Color", Color)               = (0.70, 0.95, 1.00, 1)

        [Header(Beam optics)]
        _Waist        ("Waist (v units)", Range(0.02,1)) = 0.30
        _Rayleigh     ("Rayleigh Range (u)", Range(0.02,8)) = 0.55
        _Intensity    ("Intensity", Range(0,8))          = 2.0

        [Header(Transport)]
        _PulseSpeed   ("Pulse Speed", Float)             = 1.7
        _PulseCount   ("Pulse Count", Float)             = 3
        _PulseWidth   ("Pulse Width", Range(0.005,0.5))  = 0.06
        _PulseGain    ("Pulse Gain", Range(0,6))         = 1.4

        _TipGlow      ("Tip Glow", Range(0,8))           = 2.0
        _Reveal       ("Reveal", Range(0,1))             = 1
        _Dim          ("Dim", Range(0,1))                = 1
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
            Name "BeamForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "HoloOptics.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _TipColor;
                float  _Waist;
                float  _Rayleigh;
                float  _Intensity;
                float  _PulseSpeed;
                float  _PulseCount;
                float  _PulseWidth;
                float  _PulseGain;
                float  _TipGlow;
                float  _Reveal;
                float  _Dim;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float z = IN.uv.x;                 // along the beam, 0 at the emitter
                float x = (IN.uv.y - 0.5) * 2.0;   // across it, -1..1

                // Gaussian beam width and the intensity that follows from it.
                float zr = z / max(_Rayleigh, 1e-4);
                float w = _Waist * sqrt(1.0 + zr * zr);
                float profile = exp(-(x * x) / max(w * w, 1e-6));
                float spread = (_Waist * _Waist) / max(w * w, 1e-6);

                // Energy packets running out along the beam. They dim with the same
                // spread term, so a packet fades as the beam widens rather than
                // marching at constant brightness.
                float pulsePhase = z * _PulseCount - _Time.y * _PulseSpeed;
                float pulse = exp(-pow(frac(pulsePhase) - 0.5, 2.0) /
                                  (2.0 * _PulseWidth * _PulseWidth));

                // The tip is where the beam lands - it blooms.
                float tip = smoothstep(0.86, 1.0, z);

                float3 col = _BaseColor.rgb * profile * spread * _Intensity;
                col += _BaseColor.rgb * profile * pulse * _PulseGain * spread;
                col += _TipColor.rgb * profile * tip * _TipGlow;

                float alpha = profile * spread * 0.9
                            + profile * pulse * 0.5
                            + profile * tip * 0.8;

                // Reveal runs the beam out from the emitter.
                float rev = smoothstep(_Reveal, _Reveal - 0.08, z);

                col = Holo_Deband(col, IN.positionCS.xy, 0.010);
                return half4(col * _Dim, saturate(alpha) * rev * _Dim);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
