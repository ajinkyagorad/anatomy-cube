// SENSORS (0.2.42): the thermal camera's sensor. Drawn into a small render target (160 x 120, like an uncooled
// microbolometer core) from the camera's own pose - not the eye's - with the skin chunks of the face. Each pixel stores the
// APPARENT temperature minus 30 C (background pixels hold -100, so the monitor shows the head alone): the skin's own temperature, its emissivity at the angle this camera sees it, the room it
// reflects, and the sensor's noise (NETD about 0.05 C). Background pixels are cleared to the room.
// No stereo and no instancing: it never draws into the eye buffers.
Shader "Anatomy/CubeThermalMeasure"
{
    Properties { }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            ZWrite On ZTest LEqual Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "CubeVitals.hlsl"
            float4x4 _VitBodyToWorld, _VitCamVP;   // body -> world (the object matrix is body space already), world -> camera clip
            float3 _VitCamPos;
            float _VitFrame, _VitNetd;
            struct A { float4 pos : POSITION; float4 nrm : NORMAL; };
            struct V { float4 cs : SV_POSITION; float3 pb : TEXCOORD0; float3 nb : TEXCOORD1; };
            V vert(A v)
            {
                V o;
                o.pb = mul(unity_ObjectToWorld, float4(v.pos.xyz, 1)).xyz;     // object -> BODY space (set by the caller)
                o.nb = normalize(mul((float3x3)unity_ObjectToWorld, v.nrm.xyz) + 1e-6);
                float3 w = mul(_VitBodyToWorld, float4(o.pb, 1)).xyz;
                o.cs = mul(_VitCamVP, float4(w, 1));
                return o;
            }
            float Hash(float2 p) { p = frac(p * float2(443.897, 441.423)); p += dot(p, p.yx + 19.19); return frac((p.x + p.y) * p.x); }
            float4 frag(V i) : SV_Target
            {
                // The view direction in body space: the camera position brought into the body frame by the caller.
                float3 vd = normalize(_VitCamPos - i.pb);
                float t = VitApparent(VitSkinTemperature(i.pb), abs(dot(normalize(i.nb), vd)));
                float2 px = i.cs.xy;
                float n = (Hash(px + _VitFrame * 17.31) + Hash(px * 1.7 + _VitFrame * 3.1) - 1.0) * 1.7;   // ~ unit spread
                return float4(t + n * _VitNetd - 30.0, 0, 0, 1);
            }
            ENDHLSL
        }
    }
}
