Shader "Anatomy/SelectionGlass"
{
 Properties { _HoverId("Hover",Float)=-1 _HighlightId("Pointer",Float)=-1 _GuideBody("Navigation body",Float)=0 }
 SubShader {
  Tags { "RenderType"="Transparent" "Queue"="Transparent+4" "RenderPipeline"="UniversalPipeline" }
  Pass {
   Tags { "LightMode"="UniversalForward" }
   Blend SrcAlpha OneMinusSrcAlpha
   ZWrite Off
   Cull Back
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma multi_compile_instancing
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   struct A {float4 vertex:POSITION;float3 normal:NORMAL;float4 color:COLOR;float2 id:TEXCOORD1;UNITY_VERTEX_INPUT_INSTANCE_ID};
   struct V {float4 pos:SV_POSITION;float3 world:TEXCOORD0;float3 normal:TEXCOORD1;float4 color:COLOR;float id:TEXCOORD2;float3 source:TEXCOORD3;UNITY_VERTEX_OUTPUT_STEREO};
   CBUFFER_START(UnityPerMaterial)
   float _HoverId;float _HighlightId;float _GuideBody;float _SelectionCount;
   float4 _SourceMapping;float4 _SelectionPlanes[128];float4 _SelectionRanges[16];
   CBUFFER_END
   V vert(A v){V o=(V)0;UNITY_SETUP_INSTANCE_ID(v);UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);o.pos=TransformObjectToHClip(v.vertex.xyz);o.world=TransformObjectToWorld(v.vertex.xyz);o.normal=TransformObjectToWorldNormal(v.normal);o.color=v.color;o.id=v.id.x;o.source=v.vertex.xyz*_SourceMapping.w+_SourceMapping.xyz;return o;}
   half4 frag(V i):SV_Target {
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    float facing=abs(dot(normalize(i.normal),normalize(GetCameraPositionWS()-i.world)));
    // A tight rim with fast decay; no screen-space blur, noise or layered bloom.
    float rim=pow(saturate(1-facing),8);
    float active=0,adjacent=i.color.g*(1-_GuideBody),cap=i.color.b*(1-_GuideBody);
    // Only the small selection guide evaluates planes; detailed anatomy is
    // pre-clipped on a worker and retains its existing low-overdraw shaders.
    if(_GuideBody<.5 && _SelectionCount>0) {
     float3 p=float3(-i.source.x,i.source.y,i.source.z);
     [loop] for(int v=0;v<(int)_SelectionCount;v++) {
      int start=(int)_SelectionRanges[v].x;int count=(int)_SelectionRanges[v].y;float distance=-1e10;
      [loop] for(int j=0;j<count;j++){float4 plane=_SelectionPlanes[start+j];distance=max(distance,dot(p,plane.xyz)+plane.w);}
      active=max(active,1-step(.000003,distance));
     }
    }
    active=max(active,cap);
    float hover=1-step(.4,abs(i.id-lerp(_HoverId,_HighlightId,_GuideBody)));
    half3 tint=lerp(half3(.72,.48,.35),half3(.95,.73,.49),active);
    tint=lerp(tint,half3(.85,.72,.60),adjacent*.3);tint=lerp(tint,half3(1,.95,.84),hover*.5);
    float alpha=.66+rim*.12+active*.13+adjacent*.05+hover*.10+cap*.07;
    float3 n=normalize(i.normal);
    float key=.32+.68*saturate(dot(n,normalize(float3(-.55,.72,-.42))))+.13*saturate(dot(n,normalize(float3(.6,.15,.65))));
    return half4(tint*key+rim*.10,saturate(alpha));
   }
   ENDHLSL
  }
 }
}
