// SENSORS (0.2.42): one trace on the vitals monitor, drawn the way a bedside monitor sweeps: the newest sample is written at
// the head, which runs left to right and wraps, and a short gap ahead of it erases the oldest. The samples are one row of a
// small float texture (_Samples, 0..1 = bottom..top of the strip), written by the CPU each frame. A thin glowing line,
// with the vertical runs between columns filled so a QRS spike or a blink stays one unbroken stroke.
Shader "Anatomy/CubeTrace"
{
    Properties
    {
        _Color ("Colour", Color) = (0.3, 1, 0.5, 1)
        _Row ("Row (v of the sample row)", Float) = 0.5
        _Head ("Write head 0..1", Float) = 0
        _Width ("Line half width (strip heights)", Float) = 0.035
        _Count ("Columns", Float) = 512
        _Grid ("Grid lines", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off ZTest LEqual Cull Off Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Samples); SAMPLER(sampler_point_clamp);
            CBUFFER_START(UnityPerMaterial)
                half4 _Color; float _Row, _Head, _Width, _Count, _Grid;
            CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A v)
            {
                V o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.cs = TransformObjectToHClip(v.pos.xyz); o.uv = v.uv; return o;
            }
            float S(float col) { return SAMPLE_TEXTURE2D_LOD(_Samples, sampler_point_clamp, float2((col + 0.5) / _Count, _Row), 0).r; }
            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float x = i.uv.x, y = i.uv.y;
                float col = floor(x * _Count);
                float gap = frac(x - _Head + 1.0);   // 0 at the head, growing to the right
                // A faint grid (the monitor's 5 mm squares).
                float gx = abs(frac(x * 10.0) - 0.5), gy = abs(frac(y * 4.0) - 0.5);
                float grid = _Grid * (smoothstep(0.47, 0.5, gx) + smoothstep(0.46, 0.5, gy)) * 0.05;
                if (gap < 0.025) return half4(_Color.rgb, grid * 0.4);
                float a = S(col), b = S(max(col - 1.0, 0.0)), c = S(min(col + 1.0, _Count - 1.0));
                // Unwritten columns hold -1.
                if (a < -0.5) return half4(_Color.rgb, grid);
                float lo = min(a, min(lerp(a, b, 0.5), lerp(a, c, 0.5))), hi = max(a, max(lerp(a, b, 0.5), lerp(a, c, 0.5)));
                if (b < -0.5) { lo = min(a, lerp(a, c, 0.5)); hi = max(a, lerp(a, c, 0.5)); }
                float d = y < lo ? lo - y : y > hi ? y - hi : 0.0;
                float stroke = saturate(1.0 - d / _Width);
                float glow = saturate(1.0 - d / (_Width * 4.0)) * 0.25;
                // Older samples fade a little (the sweep has passed them).
                float age = 1.0 - 0.45 * gap;
                float alpha = max(grid, (stroke * 0.95 + glow) * age);
                return half4(lerp(_Color.rgb, half3(1, 1, 1), stroke * 0.35), alpha);
            }
            ENDHLSL
        }
    }
}
