// Panel icons (AnatomyCubeIcons): vertex colour with the shading already baked in. Opaque and
// depth-tested so compound icons sort themselves; no lighting, no textures.
Shader "Anatomy/CubeIcon"
{
    Properties
    {
        _IconCull("Culling",Float)=0
        _IconTint("Tint",Color)=(1,1,1,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+10" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull [_IconCull]
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _IconTint;
            CBUFFER_END
            struct A { float4 pos : POSITION; half4 col : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs : SV_POSITION; half4 col : COLOR; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A a)
            {
                V o; UNITY_SETUP_INSTANCE_ID(a); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.cs = TransformObjectToHClip(a.pos.xyz); o.col = a.col * _IconTint; return o;
            }
            half4 frag(V i) : SV_Target { return half4(i.col.rgb, 1); }
            ENDHLSL
        }
    }
}
