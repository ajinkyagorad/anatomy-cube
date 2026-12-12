// SEEING's light (round 16, owner: "the light rays, you can make them a bit prettier, to show in 3D the rays of light"):
// a soft volume of light - a parallel beam that narrows through the lens to a point on the back of the eye - drawn
// additively, densest through its middle, with bright pulses (photons) running along it and a glow where it focuses.
// _BeamHead (0..1 along the beam) is how far the light has come; a box draws it clipped to its own cube (_BeamClip).
Shader "Anatomy/LightBeam"
{
    Properties
    {
        _Color ("Colour", Color) = (0.75, 0.97, 1, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+30" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off ZTest LEqual Cull Off Blend One One
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
            CBUFFER_END
            float _BeamHead, _BeamFade, _BeamClipOn, _BeamClock;
            float4x4 _BeamClip;
            struct A { float4 pos : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; float3 ws : TEXCOORD1; float3 nw : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A v)
            {
                V o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.ws = TransformObjectToWorld(v.pos.xyz); o.nw = TransformObjectToWorldNormal(v.n); o.cs = TransformWorldToHClip(o.ws); o.uv = v.uv;
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                if (_BeamClipOn > 0.5) { float3 b = mul(_BeamClip, float4(i.ws, 1)).xyz; if (any(abs(b) > 0.5)) discard; }
                float u = i.uv.x;
                float front = saturate((_BeamHead - u) / 0.05);                  // the light's leading edge, soft
                float3 vdir = normalize(_WorldSpaceCameraPos - i.ws);
                float facing = abs(dot(normalize(i.nw), vdir));
                float body = pow(facing, 1.4);                                    // a volume: densest through its middle, no hard rim
                float ph = frac(u * 5.0 - _BeamClock * 0.9);
                float photons = pow(saturate(1.0 - abs(ph - 0.5) * 5.0), 3.0);    // pulses running toward the eye
                float focus = smoothstep(0.78, 1.0, u);                           // brightest where it converges on the retina
                float a = (0.16 + 0.55 * photons + 0.9 * focus * focus) * body * front * _BeamFade;
                return half4(_Color.rgb * a, a);
            }
            ENDHLSL
        }
    }
}
