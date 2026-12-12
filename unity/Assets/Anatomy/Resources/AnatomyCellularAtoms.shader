// CELLULAR (0.3.0): every heavy atom of one protein, loaded when you point at it. One quad per atom, turned to the eye in
// the vertex stage and drawn as a lit disc (a sphere impostor): pos = the atom's centre (the protein's own frame), uv =
// the corner (-1..1), colour = the element (C grey, N blue, O red, S yellow, P orange).
Shader "Anatomy/CellularAtoms"
{
    Properties
    {
        _Radius ("Atom radius (object units)", Float) = 1.6
        _NoClip ("1 = not cut by the view region (the enlarged copy on the info panel)", Float) = 0
        // (the self-test's count sets these: blend One One, and ZTest Always to count what is rasterised)
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst", Float) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+1" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off
            Blend [_SrcBlend] [_DstBlend]
            ZTest [_ZTest]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4x4 _CellBoxW2L;
            float4 _CellRegion;
            float4x4 _CellM;   // level -> room (see Anatomy/Cellular)
            // The self-test's count (see Anatomy/Cellular): a dot is a sphere impostor - its round edge is a discard, and it writes
            // depth, so a tiled GPU shades every dot it rasterises before the depth test. Counted as its own kind (_CellCountLate 3).
            float _CellCount, _CellCountSel, _CellCountMe, _CellCountLate;
            CBUFFER_START(UnityPerMaterial)
                float _Radius, _NoClip, _SrcBlend, _DstBlend, _ZTest;
            CBUFFER_END
            struct Attr { float4 pos : POSITION; float2 uv : TEXCOORD0; float4 col : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V2F { float4 cs : SV_POSITION; float3 ws : TEXCOORD0; float2 uv : TEXCOORD1; float4 col : COLOR; float4 clipA : SV_ClipDistance0; float2 clipB : SV_ClipDistance1; UNITY_VERTEX_OUTPUT_STEREO };
            V2F vert(Attr v)
            {
                V2F o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(V2F, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 lv = mul(UNITY_MATRIX_M, float4(v.pos.xyz, 1)).xyz;
                float3 c = mul(_CellM, float4(lv, 1)).xyz;
                float r = _Radius * length(mul((float3x3)_CellM, mul((float3x3)UNITY_MATRIX_M, float3(1, 0, 0))));
                float3 f = normalize(GetCameraPositionWS() - c);
                float3 rt = normalize(cross(float3(0, 1, 0), f)); float3 up = cross(f, rt);
                o.ws = c + (rt * v.uv.x + up * v.uv.y) * r;
                o.uv = v.uv; o.col = v.col;
                // an atom outside the view region's cube costs no pixel (clipped by its centre, so no ball is cut in half by the cube)
                float3 qc = mul(_CellBoxW2L, float4(c, 1)).xyz; float m = 0.02;
                if (_NoClip > 0.5 || _CellRegion.z > 0.5) { o.clipA = float4(1, 1, 1, 1); o.clipB = float2(1, 1); }
                else { o.clipA = float4(0.5 + m - qc.x, 0.5 + m + qc.x, 0.5 + m - qc.y, 0.5 + m + qc.y); o.clipB = float2(0.5 + m - qc.z, 0.5 + m + qc.z); }
                o.cs = TransformWorldToHClip(o.ws);
                return o;
            }
            half4 frag(V2F i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float d2 = dot(i.uv, i.uv);
                clip(1.0 - d2);
                float3 q = mul(_CellBoxW2L, float4(i.ws, 1)).xyz; float3 b = abs(q);
                float d = _CellRegion.x > 0.5 ? length(q) : max(b.x, max(b.y, b.z));
                float f = _CellRegion.y > 0.0 ? smoothstep(0.5, 0.5 - _CellRegion.y, d) : step(d, 0.5);
                if (_NoClip < 0.5 && f < 0.5) discard;   // atoms are opaque balls: cut at the middle of a soft edge (no stipple)
                if (_CellCount > 0.5)
                {
                    float me = _CellCountSel > 0.5 ? step(0.5, _CellCountMe) : 1.0;
                    float pick = _CellCountLate < 0.5 || _CellCountLate > 2.5 ? 1.0 : 0.0;
                    return half4(0.03125, 0.03125, 0.03125, 0.03125) * (half)(me * pick);
                }
                float z = sqrt(1.0 - d2);
                float lit = 0.38 + 0.62 * saturate(z * 0.75 + i.uv.y * 0.35 + 0.1);
                return half4(i.col.rgb * lit, 1);
            }
            ENDHLSL
        }
    }
}
