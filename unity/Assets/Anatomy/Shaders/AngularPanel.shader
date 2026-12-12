Shader "Bench/AngularPanel"
{
    // HUD panel in the reference's engineering style: clipped corners, L-brackets
    // at each corner, faint scanlines, a bright edge and a dark translucent fill.
    // Deliberately hard-edged — the rounded-rect language of the other projects
    // would read as consumer UI, not instrumentation.
    Properties
    {
        // Over passthrough the background is whatever the room is, but on the Quest's
        // dark scenes and in the editor it is near black - and a dark fill at low
        // alpha is then simply invisible. The panel has to carry its own luminance:
        // a fill bright enough to separate from black, and a border that reads as a
        // drawn line at arm's length.
        _BaseColor    ("Fill Color", Color)              = (0.04, 0.13, 0.20, 0.72)
        _EdgeColor    ("Edge Color", Color)              = (0.30, 0.85, 1.00, 1)
        _BracketColor ("Bracket Color", Color)           = (0.55, 0.95, 1.00, 1)

        _Aspect       ("Aspect (w/h)", Float)            = 1.6
        _Chamfer      ("Corner Chamfer", Range(0,0.5))   = 0.14
        _EdgeWidth    ("Edge Width", Range(0.001,0.08))  = 0.010
        _EdgeIntensity("Edge Intensity", Range(0,6))     = 2.8

        [Header(Corner brackets)]
        _BracketLen   ("Bracket Length", Range(0,0.6))   = 0.22
        _BracketWidth ("Bracket Width", Range(0.001,0.08)) = 0.016
        _BracketGap   ("Bracket Gap", Range(0,0.15))     = 0.035
        _BracketIntensity ("Bracket Intensity", Range(0,8)) = 4.0

        [Header(Texture)]
        _ScanCount    ("Scanline Count", Float)          = 180
        _ScanSpeed    ("Scanline Speed", Float)          = -0.06
        _ScanIntensity("Scanline Intensity", Range(0,1)) = 0.06
        _SweepSpeed   ("Sweep Speed", Float)             = 0.22
        _SweepIntensity("Sweep Intensity", Range(0,3))   = 0.18

        [Header(Ripple)]
        _RippleSpeed      ("Ripple Speed", Float)        = 0.55
        _RippleWavelength ("Ripple Wavelength", Float)   = 0.16
        _RippleDecay      ("Ripple Decay", Float)        = 1.7
        _RipplePacketWidth("Ripple Packet Width", Float) = 0.12
        _RippleHeight     ("Ripple Displacement", Float) = 0.012
        _RippleRefraction ("Ripple Refraction", Range(0,0.2)) = 0.035
        _RippleSpecular   ("Ripple Specular", Range(0,6)) = 2.2

        _Reveal       ("Reveal", Range(0,1))             = 1
        _Dim          ("Dim", Range(0,1))                = 1
        _Phase        ("Phase", Float)                   = 0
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
            Name "AngularPanelForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "RippleCommon.hlsl"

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
                float2 grad       : TEXCOORD1;   // ripple slope, for refraction + specular
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _EdgeColor;
                float4 _BracketColor;
                float  _Aspect;
                float  _Chamfer;
                float  _EdgeWidth;
                float  _EdgeIntensity;
                float  _BracketLen;
                float  _BracketWidth;
                float  _BracketGap;
                float  _BracketIntensity;
                float  _ScanCount;
                float  _ScanSpeed;
                float  _ScanIntensity;
                float  _SweepSpeed;
                float  _SweepIntensity;
                float  _RippleHeight;
                float  _RippleRefraction;
                float  _RippleSpecular;
                float  _Reveal;
                float  _Dim;
                float  _Phase;
            CBUFFER_END

            // Box with 45-degree clipped corners: intersection of a box and a
            // rotated box, which is what gives the octagonal instrument look.
            float SdChamferBox(float2 p, float2 h, float chamfer)
            {
                float2 q = abs(p);
                float box = max(q.x - h.x, q.y - h.y);
                float diag = (q.x + q.y - (h.x + h.y - chamfer)) * 0.70710678;
                return max(box, diag);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                // Real vertex displacement — the panel physically deforms, so the
                // ripple parallaxes correctly as the head moves. Requires a
                // tessellated grid mesh (BenchMesh.Grid), not a 2-triangle quad.
                float3 posOS = IN.positionOS.xyz;
                posOS.z -= Bench_RippleHeight(IN.uv) * _RippleHeight;

                OUT.positionCS = TransformObjectToHClip(posOS);
                OUT.uv = IN.uv;
                OUT.grad = Bench_RippleGradient(IN.uv, 0.01);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                // Content refracts through the deformed surface: sampling the panel's
                // own coordinate space offset by the ripple slope is what sells it as
                // a liquid sheet rather than a decal.
                float2 uv = IN.uv - IN.grad * _RippleRefraction;

                float2 p = (uv - 0.5) * 2.0;
                p.x *= _Aspect;

                float2 h = float2(_Aspect, 1.0);
                float d = SdChamferBox(p, h, _Chamfer);

                float fw = max(fwidth(d), 1e-5);
                float inside = saturate(1.0 - smoothstep(-fw, fw, d));

                // Border as a hard band of constant screen width rather than an
                // exponential falloff: an instrument has a drawn edge, not a glow.
                // The exp() version blooms as the panel gets closer, which is what
                // made these read as soft slabs.
                float border = 1.0 - smoothstep(_EdgeWidth - fw, _EdgeWidth + fw, abs(d));

                // A second hairline inset from the border. Two concentric lines is
                // the strongest "engineered panel" cue there is, and it costs nothing.
                float insetD = abs(d + _EdgeWidth * 3.5);
                float inset = (1.0 - smoothstep(fw, fw * 2.0 + _EdgeWidth * 0.35, insetD)) * inside;

                float edge = saturate(border + inset * 0.55);

                // --- corner brackets -------------------------------------------
                // Distance from each corner along both axes, so an L can be drawn
                // as two short bars that stop short of the corner itself.
                float2 fromCorner = h - abs(p);
                float bx = step(fromCorner.x, _BracketLen) * step(_BracketGap, fromCorner.x);
                float by = step(fromCorner.y, _BracketLen) * step(_BracketGap, fromCorner.y);

                // Arms sit just inside the border rather than on top of it, so the
                // L reads as a separate bracket instead of thickening the frame.
                float armH = step(fromCorner.y - _EdgeWidth * 2.0, _BracketWidth) *
                             step(_EdgeWidth * 2.0, fromCorner.y) * bx;
                float armV = step(fromCorner.x - _EdgeWidth * 2.0, _BracketWidth) *
                             step(_EdgeWidth * 2.0, fromCorner.x) * by;
                float bracket = saturate(armH + armV) * inside;

                // --- fill, scanlines, sweep -----------------------------------
                float scan = sin(uv.y * _ScanCount + _Time.y * _ScanSpeed * _ScanCount) * 0.5 + 0.5;

                float sweepT = frac(_Time.y * _SweepSpeed + _Phase);
                float sweep = smoothstep(0.12, 0.0, abs(uv.y - sweepT));

                // Specular glint off the wave slopes — light catching moving water.
                float slope = length(IN.grad);
                float glint = saturate(slope * _RippleSpecular);

                // Fill darkens toward the bottom - a flat wash reads as a sticker,
                // a gradient reads as a lit surface.
                float3 col = _BaseColor.rgb * (0.65 + 0.35 * uv.y);
                col *= 1.0 - _ScanIntensity * scan;
                col += _EdgeColor.rgb * glint;
                col += _EdgeColor.rgb * sweep * _SweepIntensity * inside;
                col += _EdgeColor.rgb * edge * _EdgeIntensity;
                col += _BracketColor.rgb * bracket * _BracketIntensity;

                float alpha = inside * _BaseColor.a;
                alpha += inside * glint * 0.5;
                alpha += edge * 0.9;
                alpha += bracket * 0.9;
                alpha += inside * sweep * _SweepIntensity * 0.15;

                // Reveal wipes upward with a hot leading line.
                float rev = smoothstep(_Reveal, _Reveal - 0.10, uv.y);
                float lead = exp(-abs(uv.y - _Reveal) / 0.014)
                           * step(0.001, _Reveal) * step(_Reveal, 0.999);
                col += _EdgeColor.rgb * lead * 3.0;
                alpha = alpha * rev + inside * lead;

                return half4(col * _Dim, saturate(alpha) * _Dim);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
