// The low-resolution reference body around the lens: the skeleton (opaque, bone material) and
// the skin of the regions system (off, glass or solid). Same packed v2 chunks as
// Anatomy/CubeSection, clipped the other way: everything INSIDE the lens is discarded, plus an
// X-ray tunnel from the eye to the lens, so the shell never hides the section. _FAST (no clip,
// no discard, so the Quest's early depth pass stays on) is used for every chunk the lens and the
// tunnel cannot touch. In story mode (demos) nothing is cut. The spotlit structure is left out
// and the rest dims while a spotlight is on.
Shader "Anatomy/CubeShell"
{
    Properties
    {
        _Tint ("Tint", Color) = (0.8, 0.8, 0.8, 1)
        _Gloss ("Gloss", Float) = 20
        _Spec ("Specular", Float) = 0.2
        _Rim ("Rim alpha boost (glass skin)", Float) = 0
        _InLens ("Keep only what is INSIDE the lens (reference skeleton in the lens)", Float) = 0
        _TunnelOnly ("Keep only what is in the sight line to the lens (the glass passes)", Float) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
        _ColorMask ("Colour mask", Float) = 15
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst", Float) = 0
        [Enum(Off, 0, On, 1)] _ZWrite ("ZWrite", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            ZTest [_ZTest]
            ColorMask [_ColorMask]
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _FAST
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float4x4 _CubeWorldToLocal;
            float4 _CubeHalf;
            float _LensShape, _PolyCount;
            float4 _PolyN[8];
            float _StoryMode, _StoryDim;
            float _TunnelMode;   // round 4: what the reference does between the eye and the lens: 0 cut, 1 glass (default), 2 solid
            float _SpotId, _SpotDim;
            float4x4 _BodyLocalToWorld, _BodyWorldToLocal;
            // MOTION (round 6): each structure rides one rig bone (_BoneOfId: bone + 1, 0 = not rigged)
            // and moves rigidly by that bone's matrix this frame (_BoneTex: 3 rows per bone, body space).
            Texture2D<float> _BoneOfId;
            Texture2D<float4> _BoneTex;
            float _MotionOn;
            float4 _LessonKnee;
            float MotionBone(float id) { int i = (int)id; return _BoneOfId.Load(int3(i & 1023, i >> 10, 0)); }
            float3 MotionMove(float bone, float3 p, inout float3 n)
            {
                int c = ((int)bone - 1) * 3;
                float4 r0 = _BoneTex.Load(int3(c, 0, 0)), r1 = _BoneTex.Load(int3(c + 1, 0, 0)), r2 = _BoneTex.Load(int3(c + 2, 0, 0));
                n = float3(dot(r0.xyz, n), dot(r1.xyz, n), dot(r2.xyz, n));
                return float3(dot(r0.xyz, p) + r0.w, dot(r1.xyz, p) + r1.w, dot(r2.xyz, p) + r2.w);
            }

            CBUFFER_START(UnityPerMaterial)
                float4 _Tint;
                float _Gloss, _Spec, _Rim, _InLens, _TunnelOnly, _SrcBlend, _DstBlend, _ZWrite, _Cull, _ZTest, _ColorMask;
            CBUFFER_END
            float _PassAlpha;   // global (round 11): see-through alpha boost in passthrough
            float _NearFade;    // global (round 14): surfaces nearer the eye than this are not drawn

            struct Attr { float4 pos : POSITION; float4 nrm : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V2F
            {
                float4 cs : SV_POSITION;
                float3 ws : TEXCOORD0;
                float3 nw : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            V2F vert(Attr v)
            {
                V2F o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(V2F, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float id = round(v.pos.w * 65535.0);
                if (_SpotId > 0.5 && abs(id - _SpotId) < 0.5 && _StoryMode < 0.5) { o.cs = float4(-2, -2, -2, 1); return o; }
                o.ws = mul(unity_ObjectToWorld, float4(v.pos.xyz, 1)).xyz;
                float3 nb = v.nrm.xyz;
                // Frozen primary atlas. All 27 foot bones ride the same hinge as the shin.
                if (_StoryMode > .5 && _LessonKnee.w > 0 && ((id >= 94 && id <= 120) || id == 154 || id == 155))
                {
                    float3 b = mul(_BodyWorldToLocal, float4(o.ws,1)).xyz - _LessonKnee.xyz;
                    float sn, cs;
                    sincos(_LessonKnee.w, sn, cs);
                    b.yz = float2(cs*b.y-sn*b.z, sn*b.y+cs*b.z);
                    nb.yz = float2(cs*nb.y-sn*nb.z, sn*nb.y+cs*nb.z);
                    o.ws = mul(_BodyLocalToWorld,float4(b+_LessonKnee.xyz,1)).xyz;
                }
                if (_MotionOn > 0.5 && _StoryMode < 0.5)
                {
                    float bone = MotionBone(id);
                    if (bone > 0.5)
                    {
                        float3 b = MotionMove(bone, mul(_BodyWorldToLocal, float4(o.ws, 1)).xyz, nb);
                        o.ws = mul(_BodyLocalToWorld, float4(b, 1)).xyz;
                    }
                }
                o.nw = normalize(mul((float3x3)_BodyLocalToWorld, nb) + 1e-6);
                o.cs = TransformWorldToHClip(o.ws);
                return o;
            }

            // 0.2.48 (owner: "when I choose dodecagon I still see the cuboid silhouette ... even octahedron"): the X-ray tunnel
            // follows the lens's own shape. It was tested against the lens's bounding BOX, so for every shape but the box a
            // box-shaped hole was cut in the skin and the context around the lens. Ray o + t d (p at t = 1) against the sphere,
            // or against the polytope's plane pairs |dot(l, n)| <= h; true when the ray enters the lens beyond the fragment.
            bool LensTunnel(float3 ol, float3 d)
            {
                if (_LensShape > 0.5)
                {
                    float a = dot(d, d), b = 2.0 * dot(ol, d), c = dot(ol, ol) - 0.25;
                    float disc = b * b - 4.0 * a * c;
                    return disc > 0.0 && (-b - sqrt(max(disc, 0.0))) / (2.0 * a) > 1.0;
                }
                float tn = -1e9, tf = 1e9;
                for (int k = 0; k < 8; k++)
                {
                    if (k >= (int)_PolyCount) break;
                    float3 n = _PolyN[k].xyz; float h = _PolyN[k].w;
                    float nd = dot(d, n), no = dot(ol, n);
                    if (abs(nd) < 1e-7) { if (abs(no) > h) return false; continue; }
                    float t0 = (-h - no) / nd, t1 = (h - no) / nd;
                    tn = max(tn, min(t0, t1)); tf = min(tf, max(t0, t1));
                }
                return tf >= tn && tn > 1.0;
            }

            // The reference between the eye and the lens. The main pass always cuts it (unless SOLID);
            // GLASS draws it again in two passes that keep only the sight line (_TunnelOnly): a depth
            // pass, then a blended pass with ZTest Equal, so only the NEAREST bone surface shows as
            // glass and nothing stacks (round 4: the 0.2.6 screen door looked dotted on the headset).
            void Tunnel(bool inTunnel, float2 px)
            {
                if (_TunnelOnly > 0.5) { clip(inTunnel ? 1 : -1); return; }
                if (!inTunnel || _TunnelMode > 1.5) return;
                clip(-1);
            }

            half4 frag(V2F i, bool front : SV_IsFrontFace) : SV_Target
            {
                if (distance(i.ws, _WorldSpaceCameraPos) < _NearFade) discard;   // round 14: near fade (see CubeSection)
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            #if !defined(_FAST)
                if (_StoryMode < 0.5 && _MotionOn < 0.5 && _InLens > 0.5)
                {
                    // Round 4: the low-res skeleton kept INSIDE the lens too, as faint glass, so you
                    // still see where you are when the lens shows only vessels or nerves.
                    float3 pl = mul(_CubeWorldToLocal, float4(i.ws, 1)).xyz;
                    float o = _LensShape > 0.5 ? length(pl) - 0.5 : -1e5;
                    if (_LensShape < 0.5)
                        for (int k = 0; k < 8; k++)
                        {
                            if (k >= (int)_PolyCount) break;
                            o = max(o, abs(dot(pl, _PolyN[k].xyz)) - _PolyN[k].w);
                        }
                    clip(-o);
                }
                else if (_StoryMode < 0.5 && _MotionOn < 0.5)   // a motion: the whole skeleton, no lens cut
                {
                    float3 pl = mul(_CubeWorldToLocal, float4(i.ws, 1)).xyz;
                    float3 ol = mul(_CubeWorldToLocal, float4(GetCameraPositionWS(), 1)).xyz;
                    float3 d = pl - ol;
                    if (_LensShape > 0.5)
                    {
                        // Keep only what lies outside the sphere, and cut the tunnel: if the
                        // view ray meets the sphere beyond this fragment (t > 1), it is in front.
                        clip(length(pl) - 0.5);
                        float a = dot(d, d), b = 2.0 * dot(ol, d), c = dot(ol, ol) - 0.25;
                        float disc = b * b - 4.0 * a * c;
                        float tEnter = (-b - sqrt(max(disc, 0.0))) / (2.0 * a);
                        Tunnel(disc > 0.0 && tEnter > 1.0, i.cs.xy);
                    }
                    else
                    {
                        float o = -1e5;
                        for (int k = 0; k < 8; k++)
                        {
                            if (k >= (int)_PolyCount) break;
                            o = max(o, abs(dot(pl, _PolyN[k].xyz)) - _PolyN[k].w);
                        }
                        clip(o);
                        Tunnel(LensTunnel(ol, d), i.cs.xy);   // the X-ray tunnel, against the lens's own planes
                    }
                }
            #endif
                float3 n = normalize(i.nw); if (!front) n = -n;
                float3 v = normalize(GetCameraPositionWS() - i.ws);
                float3 L = normalize(float3(0.35, 0.85, -0.4));
                float hemi = lerp(0.32, 0.55, n.y * 0.5 + 0.5);
                float key = saturate((dot(n, L) + 0.35) / 1.35) * 0.5;
                float head = saturate(dot(n, v)) * 0.25;
                float spec = pow(saturate(dot(n, normalize(L + v))), _Gloss) * _Spec;
                float rim = 1.0 - saturate(abs(dot(n, v)));
                // Bone: a warm ivory that darkens slightly into creases (cheap cavity term).
                float3 col = _Tint.rgb * (hemi + key + head) * lerp(0.82, 1.0, saturate(dot(n, v) * 1.6)) + spec;
                float dim = _SpotId > 0.5 && _StoryMode < 0.5 ? _SpotDim : 1.0;
                float a = _Rim > 0.5 ? saturate(_Tint.a * (0.4 + 1.6 * rim * rim)) : _Tint.a;
                // In a sequence the reference body steps back so the active structures pop.
                if (_StoryMode > 0.5) { dim *= 1.0 - 0.2 * _StoryDim; a *= 1.0 - 0.1 * _StoryDim; }   // round 16: was 0.55 / 0.45 - lost in passthrough
                return half4(col * dim, a >= 0.999 ? a : saturate(a * max(_PassAlpha, 1.0)));   // round 11: denser in passthrough
            }
            ENDHLSL
        }
    }
}
