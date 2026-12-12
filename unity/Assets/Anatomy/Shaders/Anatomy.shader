Shader "Anatomy/Structure"
{
    // One material per anatomical system. Per-structure identity lives in the mesh:
    // vertex colour carries the structure's colour and UV1.x carries its integer id,
    // so a single draw call can still highlight or isolate one structure out of
    // several hundred.
    Properties
    {
        _UseVertexAlpha ("Use icon alpha", Float) = 0
        _ExplosionPreview ("Continuous explode preview", Float) = 0
        _Cull ("Cull", Float) = 0
        _Alpha            ("Alpha", Range(0,1)) = 0.85
        _HighlightId      ("Highlight Structure Id", Float) = -1
        _SelectedId       ("Selected Structure Id", Float) = -1
        _ContextAlpha     ("Context Opacity", Range(0,1)) = .16
        _IsolateId        ("Isolate Structure Id", Float) = -1
        // Per-structure visibility, one texel per structure, R=1 means extracted.
        // A texture rather than a uniform array because a system can hold 700
        // structures and any number of them may be pulled out at once.
        _StateTex         ("Structure State", 2D) = "black" {}
        _StateCount       ("Structure Count", Float) = 1

        // Per-structure colour, same indexing. Recolouring the body is then a
        // few-hundred-texel upload instead of rewriting millions of vertex colours,
        // so colour modes can be switched instantly at runtime.
        _PaletteTex       ("Structure Palette", 2D) = "white" {}
        _UsePalette       ("Use Palette", Float) = 0
        _HighlightColor   ("Highlight Colour", Color) = (1, 0.95, 0.6, 1)
        _RimPower         ("Rim Power", Range(0.5, 6)) = 2.5
        _RimStrength      ("Rim Strength", Range(0, 2)) = 0.55
        _Dim              ("Dim when isolating", Range(0, 1)) = 0.06
        _Context ("Passive context", Float) = 0
        _PreviewLayers ("UI example layer context", Float) = 0
        _SoftEdges ("Gaussian regional opacity", Float) = 0
        _Solid            ("Solid", Float) = 0
        _Grow             ("Grow", Float) = 0
        _ClipOn           ("Clip On", Float) = 0
        _ClipPlane        ("Clip Plane", Vector) = (0,1,0,0)
        _ZWrite           ("ZWrite", Float) = 0
        _SrcBlend         ("Src Blend", Float) = 5
        _DstBlend         ("Dst Blend", Float) = 10
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }

            // Translucent anatomy is layered many surfaces deep. Writing depth would
            // make the innermost structure win arbitrarily; leaving it off and drawing
            // back faces first keeps the stack readable.
            ZWrite [_ZWrite]
            Cull [_Cull]
            Blend [_SrcBlend] [_DstBlend]

            HLSLPROGRAM
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ ANATOMY_FRAGMENT_REFERENCE
            #pragma multi_compile_local _ ANATOMY_DEVELOPMENT
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
                float2 uv1        : TEXCOORD1;
                float3 explodeOffset : TEXCOORD2;
            };

            struct Varyings
            {
                UNITY_VERTEX_OUTPUT_STEREO
                float4 positionCS : SV_POSITION;
                #if defined(ANATOMY_FRAGMENT_REFERENCE)
                float3 normalWS : TEXCOORD0;
                float3 viewWS : TEXCOORD1;
                #endif
                float4 color      : COLOR;
                float  id         : TEXCOORD2;
                float3 positionWS : TEXCOORD3;
                float focus : TEXCOORD4;
                float hidden : TEXCOORD5;
            };

            float _ExplosionPreview, _UseVertexAlpha;
            float _Alpha, _HighlightId, _SelectedId, _ContextAlpha, _IsolateId, _RimPower, _RimStrength, _Dim;
            float _StateCount, _UsePalette, _Solid, _ClipOn, _Grow, _Context, _SoftEdges, _PreviewLayers;
            float4 _HighlightColor, _ClipPlane;

            // Joint Action articulation (AnatomyJointArticulation.cs). Nine texels per
            // structure id: row 0 anchor F + mode, row 1 rest axis + length, row 2
            // stretch/bulge/glue, rows 3-5 the muscle swing Q, rows 6-8 the bone
            // rotation R about _ArticPivot. A uniform branch, so ordinary views pay nothing.
            float _Articulate;
            float4 _ArticPivot, _ArticLimb;
            TEXTURE2D(_ArticTex);

            float3 ArticRow(float id, int row) { return LOAD_TEXTURE2D(_ArticTex, int2((int)id, row)).xyz; }
            float3 ArticMul(float id, int row, float3 v)
            {
                return float3(dot(ArticRow(id, row), v), dot(ArticRow(id, row + 1), v), dot(ArticRow(id, row + 2), v));
            }
            void Articulate(float id, inout float3 p, inout float3 n)
            {
                float4 r0 = LOAD_TEXTURE2D(_ArticTex, int2((int)id, 0));
                float mode = r0.w;
                if (mode < .5) return;
                float3 pivot = _ArticPivot.xyz;
                float3 rigidP = pivot + ArticMul(id, 6, p - pivot);
                float3 rigidN = ArticMul(id, 6, n);
                if (mode < 1.5) { p = rigidP; n = rigidN; return; }
                if (mode > 2.5)
                {
                    // Capsule sleeve: proximal ring stays, distal ring turns with the bone.
                    float w = smoothstep(-_ArticLimb.w, _ArticLimb.w, dot(p - pivot, _ArticLimb.xyz));
                    p = lerp(p, rigidP, w); n = normalize(lerp(n, rigidN, w)); return;
                }
                // Muscle: straight line of action from its fixed anchor F to its moving
                // anchor, scaled along that line (shortening) with a volume-keeping belly.
                float4 r1 = LOAD_TEXTURE2D(_ArticTex, int2((int)id, 1));
                float4 r2 = LOAD_TEXTURE2D(_ArticTex, int2((int)id, 2));
                float3 d = p - r0.xyz;
                float t = dot(d, r1.xyz);
                float3 radial = d - t * r1.xyz;
                float len = max(r1.w, 1e-4), u = t / len;
                float tc = u <= 0 ? t : (u >= 1 ? t - len + len * r2.x : t * r2.x);
                radial *= 1 + r2.y * sin(PI * saturate(u));
                float3 chordP = r0.xyz + ArticMul(id, 3, r1.xyz * tc + radial);
                float3 chordN = ArticMul(id, 3, n);
                float glueIns = r2.w * smoothstep(.82, 1, u);
                float glueOrig = r2.z * (1 - smoothstep(0, .18, u));
                p = lerp(lerp(chordP, rigidP, glueIns), p, glueOrig);
                n = normalize(lerp(lerp(chordN, rigidN, glueIns), n, glueOrig));
            }

            TEXTURE2D(_StateTex);
            SAMPLER(sampler_StateTex);
            TEXTURE2D(_PaletteTex);
            SAMPLER(sampler_PaletteTex);


            #if defined(ANATOMY_DEVELOPMENT)
            TEXTURE3D(_DevelopmentFlow);
            SAMPLER(sampler_DevelopmentFlow);
            float3 _DevelopmentCanonicalCenter, _DevelopmentCanonicalExtent, _DevelopmentCenter, _DevelopmentExtent;
            float _DevelopmentGridSize, _DevelopmentBakedBurst, _DevelopmentManualSampling;

            float3 DevelopmentFlow(float3 q)
            {
                if(_DevelopmentManualSampling<.5)
                {
                    float3 uv=(q*.5+.5)*((_DevelopmentGridSize-1)/_DevelopmentGridSize)+.5/_DevelopmentGridSize;
                    return SAMPLE_TEXTURE3D_LOD(_DevelopmentFlow,sampler_DevelopmentFlow,uv,0).xyz;
                }
                float3 p=clamp((q+1)*((_DevelopmentGridSize-1)*.5),0,_DevelopmentGridSize-1);
                int3 lo=(int3)floor(p),hi=min(lo+1,(int)_DevelopmentGridSize-1);float3 f=p-lo;
                float3 a=lerp(lerp(_DevelopmentFlow.Load(int4(lo.x,lo.y,lo.z,0)).xyz,_DevelopmentFlow.Load(int4(hi.x,lo.y,lo.z,0)).xyz,f.x),
                              lerp(_DevelopmentFlow.Load(int4(lo.x,hi.y,lo.z,0)).xyz,_DevelopmentFlow.Load(int4(hi.x,hi.y,lo.z,0)).xyz,f.x),f.y);
                float3 b=lerp(lerp(_DevelopmentFlow.Load(int4(lo.x,lo.y,hi.z,0)).xyz,_DevelopmentFlow.Load(int4(hi.x,lo.y,hi.z,0)).xyz,f.x),
                              lerp(_DevelopmentFlow.Load(int4(lo.x,hi.y,hi.z,0)).xyz,_DevelopmentFlow.Load(int4(hi.x,hi.y,hi.z,0)).xyz,f.x),f.y);
                return lerp(a,b,f.z);
            }

            float3 DevelopmentPosition(float3 p)
            {
                float3 voxel=float3(-p.x,p.z,p.y)*2000;
                float3 q=(voxel-_DevelopmentCanonicalCenter)/_DevelopmentCanonicalExtent;
                q+=DevelopmentFlow(q);
                voxel=q*_DevelopmentExtent+_DevelopmentCenter;
                return float3(-voxel.x,voxel.z,voxel.y)*.0005;
            }
            void DevelopmentSurface(inout float3 p,inout float3 n)
            {
                float3 t=normalize(cross(n,abs(n.y)<.9?float3(0,1,0):float3(1,0,0)));
                float3 b=cross(n,t);
                float3 origin=DevelopmentPosition(p);
                float3 a=DevelopmentPosition(p+t*.00005)-origin;
                float3 c=DevelopmentPosition(p+b*.00005)-origin;
                n=normalize(cross(a,c));p=origin;
            }
            #endif

            // Source geometry is detailed; lighting once per vertex avoids repeating
            // normalization and Fresnel for every overlapping transparent fragment.
            // The reference variant exists for fixed-camera visual regression checks.
            half4 Shade(float3 normalWS, float3 viewWS, half4 color, float id)
            {
                float3 n = normalize(normalWS);
                float3 view = normalize(viewWS);

                // Two-sided: back faces read as the inside of a hollow structure.
                n = dot(n, view) < 0 ? -n : n;

                // Fresnel rim. On translucent tissue this is what conveys form —
                // flat alpha alone looks like coloured fog with no surface.
                float rim = pow(1.0 - saturate(dot(n, view)), _RimPower);

                // A soft key so structures are not uniformly flat.
                float key = saturate(dot(n, normalize(float3(0.4, 0.8, -0.45)))) * 0.45 + 0.55;

                // Palette when a colour mode is active, baked vertex colour otherwise.
                half3 base = color.rgb;

                half3 rgb = base * key;
                half a = _Solid > 0.5 ? 1 : _Alpha;

                bool isolating = _IsolateId >= 0;
                bool isIsolated = abs(id - _IsolateId) < 0.5;
                bool isHighlit = abs(id - _HighlightId) < 0.5 || abs(id - _SelectedId) < 0.5 || (isolating && isIsolated);
                bool context = _Context > .5 || (_PreviewLayers > .5 && abs(id-1)<.5) || (isolating && !isIsolated);

                // Continuous alpha, restored from the original hologram renderer.
                // No screen-door pattern, quantization or pixel-coordinate masking.
                if (context)
                {
                    a = _ContextAlpha;
                    rgb *= .94;
                }

                if (isHighlit)
                {
                    rgb = lerp(rgb, _HighlightColor.rgb, 0.55);
                    // Highlight changes colour, not the user's opacity.
                    rim *= 2.2;
                }

                rgb += rim * (context ? .16 : _RimStrength) * (isHighlit ? _HighlightColor.rgb : half3(1,1,1));
                if (_UseVertexAlpha > .5) a *= color.a;
                return half4(rgb, saturate(a));
            }

            Varyings vert (Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // Thin tubes (nerves, lymph, vessels) vanish at tabletop scale.
                // Push along the normal in object space so they keep a readable
                // thickness after the body is scaled to 20 cm, without extra tris.
                float3 posOS = v.positionOS.xyz;
                if (_Articulate > .5) Articulate(v.uv1.x, posOS, v.normalOS);
                #if defined(ANATOMY_DEVELOPMENT)
                posOS-=v.explodeOffset*_DevelopmentBakedBurst;
                DevelopmentSurface(posOS,v.normalOS);
                posOS+=v.explodeOffset*_DevelopmentBakedBurst;
                #endif
                posOS+=v.normalOS*_Grow+v.explodeOffset*_ExplosionPreview;
                float3 posWS = TransformObjectToWorld(posOS);
                o.positionCS = TransformWorldToHClip(posWS);
                float3 normalWS = TransformObjectToWorldNormal(v.normalOS);
                float3 viewWS = GetWorldSpaceViewDir(posWS);
                #if defined(ANATOMY_FRAGMENT_REFERENCE)
                o.normalWS=normalWS; o.viewWS=viewWS;
                #endif
                float u=(v.uv1.x+.5)/max(_StateCount,1.0);
                o.color = _UsePalette > .5 ? SAMPLE_TEXTURE2D_LOD(_PaletteTex,sampler_PaletteTex,float2(u,.5),0) : v.color;
                o.hidden=SAMPLE_TEXTURE2D_LOD(_StateTex,sampler_StateTex,float2(u,.5),0).r;
                o.id         = v.uv1.x;
                o.focus = v.uv1.y;
                o.positionWS = posWS;
                #if !defined(ANATOMY_FRAGMENT_REFERENCE)
                o.color=Shade(normalWS,viewWS,o.color,o.id);
                #endif
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                if (_ClipOn > 0.5 && dot(i.positionWS, _ClipPlane.xyz) + _ClipPlane.w < 0)
                    discard;

                // Extracted structures are drawn as a separate grabbable object, so
                // the copy still inside the body has to stop rendering or the bone
                // appears in two places at once. Sample at the texel centre.
                if (i.hidden > .5)
                    discard;

                #if defined(ANATOMY_FRAGMENT_REFERENCE)
                half4 result = Shade(i.normalWS, i.viewWS, i.color, i.id);
                #else
                half4 result = i.color;
                #endif
                half a = result.a;
                bool context = _Context > .5 || (_PreviewLayers > .5 && abs(i.id-1)<.5) || (_IsolateId >= 0 && abs(i.id-_IsolateId)>=.5);
                // Baked from ORIGINAL source positions; explosion and dragging do
                // not move the focus envelope through the tissue. Whole structures
                // have weight 1 throughout, so their ends never dissolve.
                if (_SoftEdges > .5)
                {
                    // Opaque means opaque. Fade mode alone dissolves the boundary.
                    // Very remote zero-weight source triangles must never write depth.
                    if(i.focus <= .005) discard;
                    if(_Solid < .5 || context) a *= saturate(i.focus);
                }
                if (a <= .0001) discard;

                return half4(result.rgb, a);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
