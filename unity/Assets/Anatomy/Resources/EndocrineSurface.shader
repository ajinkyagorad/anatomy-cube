Shader "Anatomy/EndocrineSurface"
{
    Properties { _Spin("Rotation",Vector)=(0,0,0,1)  _Frame("Local to crop",Vector)=(0,0,0,1) _Section("Section",Vector)=(0,0,0,0) }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Frame, _Section, _Spin;
            CBUFFER_END
            struct A { float4 pos:POSITION; float3 normal:NORMAL; half4 col:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs:SV_POSITION; float3 p:TEXCOORD0; half3 n:TEXCOORD1; half3 c:COLOR; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A a)
            {
                V o; UNITY_SETUP_INSTANCE_ID(a); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.cs=TransformObjectToHClip(a.pos.xyz);
                float3 q=a.pos.xyz+2*cross(_Spin.xyz,cross(_Spin.xyz,a.pos.xyz)+_Spin.w*a.pos.xyz);
                o.p=q*_Frame.w+_Frame.xyz;
                o.n=TransformWorldToViewDir(TransformObjectToWorldNormal(a.normal));
                o.c=a.col.rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                o.c=SRGBToLinear(o.c);
                #endif
                return o;
            }
            half4 frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 d=abs(i.p);
                clip(.492-max(d.z,max(d.x,d.y)));
                // A section through the near wall leaves the volume open on rotation.
                float sectionRadius=_Section.z>.5 ? abs(i.p.x) : length(i.p.xy);
                clip(max(i.p.z-_Section.x,sectionRadius-_Section.y));
                half3 n=normalize(i.n+1e-5);
                n=n.z<0?-n:n;
                half key=saturate(dot(n,half3(-.44,.63,.64)));
                half shine=pow(saturate(dot(n,half3(-.26,.34,.90))),24);
                return half4(i.c*(.36+.72*key+.11*n.z)+.105*shine,1);
            }
            ENDHLSL
        }
    }
}
