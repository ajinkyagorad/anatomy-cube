Shader "Anatomy/DiagramGlass"
{
    // Holo/Glass (Shaders/HoloGlass.shader), unchanged, with the CELLULAR mechanism diagram's region fills composited on top
    // in the same pixel (frame budget, 18 Nov): they were a second blended layer (Sprites/Default, alpha 0.9 / 0.55) over most
    // of the glass. Same blend in one step: each fill over what is below, in the diagram's order, then the result over the room.
    // Fills: rounded boxes in the panel's metres (x right, y up, origin at its centre), colours as the drawing's vertex colours.
    Properties
    {
        [Header(Color)]
        _BaseColor      ("Fill Color", Color)            = (0.16, 0.42, 0.62, 1)
        _TintColor      ("Fill Tint (top)", Color)       = (0.05, 0.12, 0.26, 1)
        _EdgeColor      ("Edge Color", Color)            = (0.55, 0.92, 1.0, 1)

        [Header(Shape)]
        _Aspect         ("Aspect (width/height)", Float) = 1.6
        _Radius         ("Corner Radius", Range(0, 1))   = 0.12
        _EdgeWidth      ("Edge Width", Range(0.001, 0.3))= 0.02
        _EdgeIntensity  ("Edge Intensity", Range(0, 8))  = 3.2
        _FillAlpha      ("Fill Alpha", Range(0, 1))      = 0.30

        [Header(Motion)]
        _SheenSpeed     ("Sheen Speed", Float)           = 0.28
        _HaloSpread     ("Edge Halo Spread", Range(1, 12)) = 5.0
        _HaloStrength   ("Edge Halo Strength", Range(0, 2)) = 0.55

        _SheenWidth     ("Sheen Width", Range(0.01, 1))  = 0.16
        _SheenIntensity ("Sheen Intensity", Range(0, 4)) = 0.55
        _Phase          ("Anim Phase", Float)            = 0

        [Header(Texture)]
        _ScanCount      ("Scanline Count", Float)        = 260
        _ScanSpeed      ("Scanline Speed", Float)        = -0.05
        _ScanIntensity  ("Scanline Intensity", Range(0,1)) = 0.07
        _Grain          ("Grain", Range(0, 0.5))         = 0.035

        [Header(Reveal)]
        _Reveal         ("Reveal", Range(0, 1))          = 1
        _RevealSoft     ("Reveal Softness", Range(0.001, 0.5)) = 0.09
        _Dim            ("Dim", Range(0, 1))             = 1
    }

    SubShader
    {
        Tags
        {
            "RenderType"     = "Transparent"
            "Queue"          = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector"= "True"
        }

        Pass
        {
            Name "HoloGlassForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ HOLO_BATCHED

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Anatomy/Shaders/HoloCommon.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                #if defined(HOLO_BATCHED)
                float4 batchShape : TEXCOORD1;
                float4 batchState : TEXCOORD2;
                float4 batchColor : COLOR;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                #if defined(HOLO_BATCHED)
                float4 batchShape : TEXCOORD1;
                float4 batchState : TEXCOORD2;
                float4 batchColor : COLOR;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _TintColor;
                float4 _EdgeColor;
                float  _Aspect;
                float  _Radius;
                float  _EdgeWidth;
                float  _EdgeIntensity;
                float  _HaloSpread;
                float  _HaloStrength;
                float  _FillAlpha;
                float  _SheenSpeed;
                float  _SheenWidth;
                float  _SheenIntensity;
                float  _Phase;
                float  _ScanCount;
                float  _ScanSpeed;
                float  _ScanIntensity;
                float  _Grain;
                float  _Reveal;
                float  _RevealSoft;
                float  _Dim;
            CBUFFER_END
            float4 _CompRect[8];    // x0, y0, x1, y1 (metres)
            float4 _CompCol[8];     // rgb, alpha (as the vertex colour was)
            float4 _CompShape[8];   // x: corner radius (metres)
            float  _CompN;
            float4 _PanelSize;      // x: width, y: height (metres)

            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                #if defined(HOLO_BATCHED)
                OUT.batchShape=IN.batchShape;OUT.batchState=IN.batchState;OUT.batchColor=IN.batchColor;
                #endif
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float2 uv = IN.uv;
                #if defined(HOLO_BATCHED)
                float aspect=IN.batchShape.x, radius=IN.batchShape.y;
                float phase=IN.batchShape.z, reveal=IN.batchShape.w;
                float fillAlpha=IN.batchColor.a, edgeIntensity=IN.batchState.x;
                float3 baseColor=IN.batchColor.rgb;
                #else
                float aspect=_Aspect, radius=_Radius, phase=_Phase, reveal=_Reveal;
                float fillAlpha=_FillAlpha, edgeIntensity=_EdgeIntensity;
                float3 baseColor=_BaseColor.rgb;
                #endif

                // Rounded-rect SDF in aspect-corrected centred space.
                float2 p = (uv - 0.5) * 2.0;
                p.x *= aspect;
                float d = Holo_SdRoundBox(p, float2(aspect, 1.0), radius);

                float inside = Holo_Coverage(d);
                float edge   = Holo_EdgeGlow(d, _EdgeWidth);
                float halo   = Holo_EdgeHalo(d, _EdgeWidth, _HaloSpread) * _HaloStrength;

                // Vertical gradient across the fill, brighter at the bottom.
                float3 fill = lerp(_TintColor.rgb, baseColor, saturate(1.0 - uv.y * 0.85));

                // Sheen sweep.
                float sheen = Holo_Sheen(uv, _SheenSpeed, _SheenWidth, phase) * _SheenIntensity;

                // Scanlines and grain keep the glass from reading as flat plastic.
                float scan  = sin((uv.y * _ScanCount) + _Time.y * _ScanSpeed * _ScanCount) * 0.5 + 0.5;
                float grain = Holo_Hash21(uv * 512.0 + frac(_Time.y) * 91.7);

                float3 col = fill;
                col *= 1.0 - _ScanIntensity * scan;
                col += (grain - 0.5) * _Grain;
                col += _EdgeColor.rgb * sheen;
                col += _EdgeColor.rgb * edge * edgeIntensity;
                col += _EdgeColor.rgb * halo * edgeIntensity * 0.55;

                float alpha = inside * fillAlpha;
                alpha += inside * edge * edgeIntensity * 0.35;
                alpha += inside * halo * 0.45;
                alpha += inside * sheen * 0.35;

                // Reveal wipe with a bright leading line.
                float2 rev = Holo_Reveal(uv, reveal, _RevealSoft, 0.012);
                col   += _EdgeColor.rgb * rev.y * 2.5;
                alpha  = alpha * rev.x + inside * rev.y * 0.9;

                alpha *= _Dim;
                col   *= _Dim;

                float a = saturate(alpha) * _BaseColor.a;
                float3 pm = col * a;
                float2 pp = (uv - 0.5) * _PanelSize.xy;
                [loop] for (int k = 0; k < 8; k++)
                {
                    if (k >= (int)_CompN) break;
                    float2 c = (_CompRect[k].xy + _CompRect[k].zw) * 0.5, h = (_CompRect[k].zw - _CompRect[k].xy) * 0.5;
                    float dk = Holo_SdRoundBox(pp - c, h, _CompShape[k].x);
                    float cov = saturate(0.5 - dk / max(fwidth(dk), 1e-7));   // (a one-pixel edge, as the mesh's own)
                    float ak = _CompCol[k].a * cov;
                    pm = _CompCol[k].rgb * ak + pm * (1.0 - ak);
                    a = ak + a * (1.0 - ak);
                }
                return half4(a > 1e-5 ? pm / a : col, a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
