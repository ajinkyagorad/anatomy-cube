// Full-resolution anatomy clipped to a lens, the low-resolution FULL ANATOMY context (clipped
// the other way), the SPOTLIGHT, and the phenomenon demos. Chunk format v2: 16-bit normalised
// positions (xyz inside the chunk's own bounding box) with the structure id in w, plus a smooth
// SNORM8 normal in body space (DataPipeline/cube/build_cube_chunks.py).
//
// Two compiled variants. The default one clips to the lens; _FAST has no clip and no discard at
// all. Any discard in a shader turns off the Quest GPU's low-resolution depth pre-pass (LRZ), so
// every hidden layer of nested anatomy would be fully shaded: that, not the triangle count, is
// what took FULL ANATOMY to 18 FPS in 0.2.2. The CPU sends a chunk to the _FAST material when
// the lens cannot touch it (context away from the lens and the eye-to-lens tunnel, lens chunks
// entirely inside the lens, demos, spotlight).
//
// Lens: a sphere (_LensShape 1) or a convex polytope (_LensShape 0): |dot(l, n_i)| <= h_i for
// _PolyCount plane pairs. Box, slice, regular hexagonal prism, octahedron and dodecahedron are
// all polytopes, in the lens's unit space.
Shader "Anatomy/CubeSection"
{
    Properties
    {
        _Tint ("System tint", Color) = (0.9, 0.85, 0.8, 1)
        _CapColor ("Cut-face colour", Color) = (0.95, 0.35, 0.3, 1)
        _Gloss ("Gloss", Float) = 24
        _Spec ("Specular", Float) = 0.25
        _Context ("Context (clip inside the lens)", Float) = 0
        _Spot ("Spotlight material", Float) = 0
        _Overlay ("X-ray overlay (sequence xray effect)", Float) = 0
        _StoryMat ("Sequence material", Float) = 0
        _StoryGhost ("Sequence see-through pass (the resting structures)", Float) = 0
        _SubCube ("Box pass: keep only the source box (_SubWorldToBox)", Float) = 0
        _Swatch ("Style preview swatch", Float) = 0
        _SwatchStyle ("Swatch style (-1 = global)", Float) = -1
        _SwatchSegment ("Swatch colouring (-1 = global)", Float) = -1
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst", Float) = 0
        [Enum(Off, 0, On, 1)] _ZWrite ("ZWrite", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull [_Cull]
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            ZTest [_ZTest]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _FAST
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float4x4 _CubeWorldToLocal;
            float4 _CubeHalf;          // xyz: half extents of the lens's bounding box (unit space)
            float4 _CubeCenterSize;    // xyz: lens centre (world), w: lens edge (world metres)
            float _LensShape;          // 0 polytope, 1 sphere
            float _PolyCount;
            float4 _PolyN[8];          // xyz plane normal, w half extent along it
            float _Style, _Segment;
            float _SpotId, _SpotDim;   // spotlit structure id (0 = none), dimming of the rest
            float4 _LessonMotion; // atrial squeeze, ventricular ejection, inspiration, enabled
            float _StoryMode, _StoryClock, _StoryDim, _SideMode;
            float _StorySeeThrough;    // 1: a sequence's resting structures are glass, so the active ones show through them
            float _StorySeeLevel;      // SEE INSIDE: 1 LIGHT, 2 DENSE, 3 HOLO (round 5)
            // MOTION (round 6): each structure rides one rig bone (_BoneOfId: bone + 1, 0 = not rigged)
            // and moves rigidly by that bone's matrix this frame (_BoneTex: 3 rows per bone, body space).
            Texture2D<float> _BoneOfId;
            Texture2D<float4> _BoneTex;
            float _MotionOn;
            float MotionBone(float id) { int i = (int)id; return _BoneOfId.Load(int3(i & 1023, i >> 10, 0)); }
            float3 MotionMove(float bone, float3 p, inout float3 n)
            {
                int c = ((int)bone - 1) * 3;
                float4 r0 = _BoneTex.Load(int3(c, 0, 0)), r1 = _BoneTex.Load(int3(c + 1, 0, 0)), r2 = _BoneTex.Load(int3(c + 2, 0, 0));
                n = float3(dot(r0.xyz, n), dot(r1.xyz, n), dot(r2.xyz, n));
                return float3(dot(r0.xyz, p) + r0.w, dot(r1.xyz, p) + r1.w, dot(r2.xyz, p) + r2.w);
            }

            float _StoryActiveGlass;   // 1: the active ones are bright glass too, so they never hide what is inside them
            // REMOTE view: the lens content is drawn in a viewer cube beside the body. Positions
            // arrive already moved (the CPU folds the remote matrix into the draw); clipping,
            // body-space effects and the depth style use the SOURCE position inside the body.
            float _RemoteMode;
            // ZOOMED sequences (round 4): the sequence's meshes magnified beside the body. Same idea as
            // REMOTE: the CPU folds _ZoomMatrix into the draw; effects use the source position.
            float _StoryZoom;
            float4x4 _ZoomToSource, _ZoomMatrix;
            float _SpecimenOpening;
            float4x4 _SubWorldToBox;   // BOX 2 / BOX 3: source world -> the region box's unit cube (oriented with the body), set per draw
            float _XrayThrough; float4 _StoryFocusWS;
            // Round 11 (owner: "objects too faint in the real room but fine in the night sky"): in passthrough a see-through
            // surface lets the camera feed show through its alpha. The app raises see-through alpha there (1 in VR rooms).
            float _PassAlpha;
            float _NearFade;   // global (round 14): surfaces nearer the eye than this are not drawn
            float PassA(float a) { return a >= 0.999 ? a : saturate(a * max(_PassAlpha, 1.0)); }   // round 11: X-RAY THROUGH - the explained parts' centre (world) and radius
            float4x4 _RemoteToSource, _RemoteMatrix;
            float4x4 _BodyWorldToLocal, _BodyLocalToWorld;
            TEXTURE2D(_StoryTex);
            // Round 4: per structure id, rgb = anatomical colour, a = tissue category (AnatomyCubeTissue);
            // _CatOn says which categories the lens draws.
            TEXTURE2D(_AnatTex);
            float _AnatReady, _StoryStyle;
            float _CatOn[32];
            float4 Anat(float id) { return LOAD_TEXTURE2D(_AnatTex, int2((int)id, 0)); }
            CBUFFER_START(UnityPerMaterial)
                float4 _Tint;
                float4 _CapColor;
                float _Gloss, _Spec, _Context, _Spot, _Overlay, _StoryMat, _StoryGhost, _SubCube, _Swatch, _SwatchStyle, _SwatchSegment, _SrcBlend, _DstBlend, _ZWrite, _Cull, _ZTest;
            CBUFFER_END

            struct Attr { float4 pos : POSITION; float4 nrm : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V2F
            {
                float4 cs : SV_POSITION;
                float3 ws : TEXCOORD0;
                float id : TEXCOORD1;
                float3 bs : TEXCOORD2;   // body space: signal band, left/right, slices
                float3 nw : TEXCOORD3;   // smooth world normal
                float3 src : TEXCOORD4;  // world position in the body (= ws unless drawn in the remote viewer)
                float cap : TEXCOORD5;   // 1 on a FILLED CUT face (AnatomyCubeCaps: normal.w = 1)
                float camd : TEXCOORD6;  // distance from the eye to where this vertex is DRAWN (round 14: near fade)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float4 Story(float id, int row) { return LOAD_TEXTURE2D(_StoryTex, int2((int)id, row)); }

            float3 Hue(float h, float s, float v)
            {
                float3 k = saturate(abs(frac(h + float3(0, 2.0 / 3.0, 1.0 / 3.0)) * 6 - 3) - 1);
                return v * lerp(1.0, k, s);
            }

            // ---- sequences: one parameter row set per structure id (AnatomyCubeStory) ----------
            // R0 rgb colour, w state (-1 hidden, 0 rest, 1 owned by a step)
            // R1 centroid xyz, w amplitude      R2 band origin xyz, w step start (story clock)
            // R3 axis/len xyz, w step end       R4 shift xyz, w tail
            // R5 effect, rate, speed, width     R6 colour2 rgb, w structure length (m)
            // R7 side (0 mid, 1 left, 2 right), x-ray / ghost flag
            // R8 region centre xyz, w radius (0 = the whole structure)   R9 x region falloff
            // Effects: 0 glow 1 spikes 2 wave 3 spark 4 contract 5 load 6 flow 7 pulse 8 beat
            //          9 inflate 10 drift 11 rim 12 shift 13 xray. The CPU writes a row only
            //          when a step starts or ends; everything that moves is computed here.
            static const float TAU = 6.2831853;
            float Hash1(float x) { return frac(sin(x * 12.9898) * 43758.5453); }
            float BeatCurve(float ph) { return exp(-pow((ph - 0.06) / 0.045, 2)) + 0.55 * exp(-pow((ph - 0.24) / 0.05, 2)); }

            // Envelope of a step at story time T: rises at its start, fades over its tail.
            float Envelope(float start, float end, float tail, float T, out float u)
            {
                u = (T - start) / max(end - start, 0.01);
                if (T < start) return 0;
                if (u <= 1) return smoothstep(0, 1, saturate(u * 6));
                return saturate(1 - (T - end) / max(tail, 0.01));
            }

            // Squeeze (+ toward the centroid, - swell) for the effects that change shape.
            float ShapeChange(float eff, float amp, float rate, float trel, float u, float env)
            {
                float k = 0;
                if (eff == 4) k = rate > 0 ? amp * (0.5 - 0.5 * cos(TAU * rate * trel)) : amp * sin(3.14159 * saturate(u));
                else if (eff == 8) k = amp * BeatCurve(frac(trel * rate));
                else if (eff == 9) k = -amp * (0.5 - 0.5 * cos(TAU * rate * trel));
                else if (eff == 7) k = -amp * 0.4 * BeatCurve(frac(trel * rate));
                return k * env;
            }

            // Rodrigues: v turned by angle a about the unit axis k.
            float3 Rot(float3 v, float3 k, float a) { float cs = cos(a), sn = sin(a); return v * cs + cross(k, v) * sn + k * dot(k, v) * (1 - cs); }

            // A local highlight: 1 inside the region, falling to 0 over the falloff (whole structure if none).
            float RegionMask(float id, float3 bs)
            {
                float4 r8 = Story(id, 8);
                if (r8.w <= 0) return 1;
                return 1 - smoothstep(0, 1, saturate((length(bs - r8.xyz) - r8.w) / max(Story(id, 9).x, 1e-4)));
            }

            float3 SideColour(float side) { return side < 1.5 ? float3(0.0, 0.45, 0.70) : float3(0.90, 0.62, 0.0); }   // Okabe-Ito blue / orange
            // Left: a dot texture. Right: diagonal stripes. Carries the side without colour.
            bool SidePattern(float side, float3 bs)
            {
                if (side < 1.5) return length(frac(bs * 70.0) - 0.5) < 0.24;
                return frac((bs.x + bs.y - bs.z) * 55.0) < 0.42;
            }

            // <= 0 inside the lens (lens unit space).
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

            float LensOutside(float3 l)
            {
                if (_LensShape > 0.5) return length(l) - 0.5;
                float o = -1e5;
                for (int k = 0; k < 8; k++)
                {
                    if (k >= (int)_PolyCount) break;
                    o = max(o, abs(dot(l, _PolyN[k].xyz)) - _PolyN[k].w);
                }
                return o;
            }

            // Hemisphere ambient + wrapped key + head light + Blinn specular: reads as a
            // real surface (bone, wet muscle) instead of the flat facets of 0.2.2.
            float3 Shade(float3 col, float3 n, float3 v, float gloss, float spec)
            {
                float3 L = normalize(float3(0.35, 0.85, -0.4));
                float hemi = lerp(0.30, 0.52, n.y * 0.5 + 0.5);
                float key = saturate((dot(n, L) + 0.35) / 1.35) * 0.55;
                float head = saturate(dot(n, v)) * 0.28;
                float3 h = normalize(L + v);
                float s = pow(saturate(dot(n, h)), gloss) * spec + pow(saturate(dot(n, v)), gloss * 2.0) * spec * 0.4;
                return col * (hemi + key + head) + s;
            }

            V2F vert(Attr v)
            {
                V2F o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(V2F, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.ws = mul(unity_ObjectToWorld, float4(v.pos.xyz, 1)).xyz;
                o.camd = distance(o.ws, _WorldSpaceCameraPos);
                o.id = round(v.pos.w * 65535.0);
                bool remote = _RemoteMode > 0.5 && _Context < 0.5 && _StoryMat < 0.5 && _Spot < 0.5 && _Swatch < 0.5;
                if (remote) o.ws = mul(_RemoteToSource, float4(o.ws, 1)).xyz;
                bool zoom = _StoryZoom > 0.5 && _StoryMat > 0.5;
                if (zoom) o.ws = mul(_ZoomToSource, float4(o.ws, 1)).xyz;
                // Structures not shown are collapsed to a point outside the view (demo and
                // spotlight meshes are already filtered on the CPU; this is the safety net).
                bool isSpot = _SpotId > 0.5 && abs(o.id - _SpotId) < 0.5;
                bool story = _StoryMode > 0.5 && _StoryMat > 0.5;
                bool hidden = story ? Story(o.id, 0).a < -0.5
                            : _Spot > 0.5 ? !isSpot : isSpot;
                // The lens drawn during a sequence leaves the sequence's own structures to the sequence meshes.
                if (_StoryMode > 0.5 && _StoryMat < 0.5 && _Spot < 0.5 && Story(o.id, 0).a > -0.5) hidden = true;
                // SEE INSIDE (round 4, owner: "everything happens behind the stomach ... I couldn't see
                // anything"): the opaque pass draws only the structures a live step owns, the see-through
                // pass only the resting ones, so each triangle is still rasterised once.
                if (story && _Overlay < 0.5)
                {
                    bool active = Story(o.id, 0).a > 0.5;
                    if (_StoryGhost > 0.5) hidden = hidden || active || _StorySeeThrough < 0.5;
                    else if (_StorySeeThrough > 0.5) hidden = hidden || !active;
                }
                // The x-ray overlay draws only the structures of an active xray step.
                if (_Overlay > 0.5) hidden = hidden || Story(o.id, 7).y < 0.5 || Story(o.id, 0).a < 0.5;
                // Tissue categories that are off (the lens only: not the context, sequences, spotlight or swatches).
                if (!hidden && _AnatReady > 0.5 && _Context < 0.5 && _StoryMat < 0.5 && _Spot < 0.5 && _Swatch < 0.5 && _Overlay < 0.5)
                    hidden = _CatOn[(int)round(Anat(o.id).a * 255.0)] < 0.5;
                // Round 5: TISSUE during a sequence filters its resting structures; the active ones always show.
                if (!hidden && story && _AnatReady > 0.5 && _Overlay < 0.5 && Story(o.id, 0).a <= 0.5)
                    hidden = _CatOn[(int)round(Anat(o.id).a * 255.0)] < 0.5;
                if (hidden) { o.cs = float4(-2, -2, -2, 1); return o; }
                float3 b = mul(_BodyWorldToLocal, float4(o.ws, 1)).xyz;
                float3 nb = v.nrm.xyz;
                if (_MotionOn > 0.5 && _Swatch < 0.5 && _Spot < 0.5 && !story)
                {
                    // A motion plays: the lens steps aside; rigged structures (bone, joints) move, the rest wait.
                    float bone = MotionBone(o.id);
                    if (bone < 0.5 || _Context < 0.5) { o.cs = float4(-2, -2, -2, 1); return o; }
                    b = MotionMove(bone, b, nb);
                    o.ws = mul(_BodyLocalToWorld, float4(b, 1)).xyz;
                }
                float2 part = story && _LessonMotion.w > 0.5 ? Story(o.id, 7).zw : float2(0, 0);
                if (part.x > 0.5)
                {
                    // Illustrative deformations in body metres. The narration can pause or
                    // jump mid-cycle. Use the same pose for all passes and both eyes.
                    if (part.x < 2.5)
                    {
                        float squeeze = part.x < 1.5 ? 0.06 * _LessonMotion.x : 0.10 * _LessonMotion.y;
                        b = lerp(b, Story(o.id, 1).xyz, squeeze);
                    }
                    // Role 3 is the AV leaflets: highlight the opening cue without ballooning them.
                    else if (part.x > 3.5 && part.x < 4.5)
                    {
                        // One transformation across all five lobes. Maximum descent at the bases.
                        float yScale = 1.0 + 0.015 * _LessonMotion.z / max(0.10, part.y - Story(o.id, 9).z);
                        float3 stretch = float3(1.0 + 0.025 * _LessonMotion.z, yScale, 1.0 + 0.025 * _LessonMotion.z);
                        float3 apex = float3(0, part.y, 0);
                        b = apex + (b - apex) * stretch;
                        nb /= stretch;
                    }
                    else if (part.x == 5) b.y -= 0.015 * _LessonMotion.z;
                    else if (part.x == 6) b += float3(0.002, 0.004, 0.003) * _LessonMotion.z;
                    // In-place changes use the same local coordinates as the
                    // heartbeat and breathing lessons. Sizes are illustrative.
                    else if (part.x == 7)
                    {
                        // Smooth-muscle relaxation restores the bronchus to
                        // the original atlas calibre. Keep both ends attached.
                        float3 centre = Story(o.id, 1).xyz;
                        // Long axis fitted to this atlas right main bronchus.
                        float3 axis = normalize(float3(.49,-.85,-.21));
                        float3 d = b-centre;
                        float z = dot(d,axis);
                        float weight = 1-smoothstep(.003,.014,abs(z));
                        b -= (d-axis*z) * (.32 * (1-_LessonMotion.x) * weight);
                    }
                    else if (part.x == 8) b += (b-Story(o.id,1).xyz)*.025*_LessonMotion.z;
                    else if (part.x == 9) b += nb*.0015*(1-_LessonMotion.x);
                    else if (part.x == 10) b.y -= .012*_LessonMotion.z;
                    else if (part.x == 11)
                    {
                        float3 d = b-Story(o.id,1).xyz;
                        float contraction = _LessonMotion.y*(.5-.5*cos(6.283185*_StoryClock*.68));
                        b += d*float3(.025,-.03,.025)*contraction;
                    }
                    else if (part.x == 12 || part.x == 13)
                        b = lerp(b,Story(o.id,1).xyz,.07*BeatCurve(frac(_LessonMotion.w)));
                    else if (part.x == 14)
                    {
                        float3 pivot = Story(o.id,4).xyz;
                        float angle = .16*_LessonMotion.x;
                        b = pivot + Rot(b-pivot,float3(1,0,0),angle);
                        nb = Rot(nb,float3(1,0,0),angle);
                    }
                    o.ws = mul(_BodyLocalToWorld, float4(b, 1)).xyz;
                }
                else if (story && Story(o.id, 0).a > 0.5 && round(Story(o.id, 5).x) == 14)
                {
                    // HINGE (round 4): the structure turns rigidly about a joint (R4 pivot, R6 axis, R1.w
                    // angle), out while the step runs and back over its tail - the forearm about the elbow.
                    float4 c = Story(o.id, 1), r2 = Story(o.id, 2), r3 = Story(o.id, 3), r4 = Story(o.id, 4), r6 = Story(o.id, 6);
                    float u, env = Envelope(r2.w, r3.w, r4.w, _StoryClock, u);
                    float ang = c.w * env * (u <= 1 ? smoothstep(0, 1, saturate(u * 1.4)) : 1);
                    float3 ax = normalize(r6.xyz + 1e-6);
                    b = r4.xyz + Rot(b - r4.xyz, ax, ang);
                    nb = Rot(nb, ax, ang);
                    o.ws = mul(_BodyLocalToWorld, float4(b, 1)).xyz;
                }
                else if (story && Story(o.id, 0).a > 0.5)
                {
                    // Squeeze toward (or swell from) the structure's centroid, then shift:
                    // a muscle contracting, a chamber beating, a lung filling, the diaphragm descending.
                    float4 c = Story(o.id, 1), r2 = Story(o.id, 2), r3 = Story(o.id, 3), r4 = Story(o.id, 4), r5 = Story(o.id, 5);
                    float u, env = Envelope(r2.w, r3.w, r4.w, _StoryClock, u);
                    float k = ShapeChange(round(r5.x), c.w, r5.y, _StoryClock - r2.w, u, env) * RegionMask(o.id, b);
                    float3 sh = u <= 1 ? r4.xyz * sin(3.14159 * saturate(u)) * env : 0;
                    b = c.xyz + (b - c.xyz) * (1.0 - k) + sh;
                    o.ws = mul(_BodyLocalToWorld, float4(b, 1)).xyz;
                }
                o.bs = _Swatch > 0.5 ? (v.pos.xyz - 0.5) * 0.025 : b;   // a swatch is its own 2.5 cm body
                o.nw = normalize(mul((float3x3)_BodyLocalToWorld, nb) + 1e-6);
                o.src = o.ws;
                o.cap = v.nrm.w > 0.5 ? 1 : 0;
                if (remote) { o.nw = normalize(mul((float3x3)_RemoteMatrix, o.nw)); o.ws = mul(_RemoteMatrix, float4(o.ws, 1)).xyz; }
                if (zoom) o.ws = mul(_ZoomMatrix, float4(o.ws, 1)).xyz;   // uniform scale: normals unchanged
                o.cs = TransformWorldToHClip(o.ws);
                // Round 7: coincident layers (pleura on the lung, pericardium on the heart, the diaphragm under
                // the lungs) fought pixel by pixel - the "noisy" speckle. A tiny constant depth offset per structure
                // (about 1 mm at arm's length) makes one of them win everywhere, with no flicker.
                o.cs.z += o.cs.w * (frac(o.id * 0.6180339) - 0.5) * 1e-5;
                return o;
            }

            half4 frag(V2F i, bool front : SV_IsFrontFace) : SV_Target
            {
                // Round 14 (owner: "the user may go inside the model ... the FPS may drop"): what is closer to the eye than the
                // headset can focus is not drawn - with the head inside the body, layers of glass filled the whole view.
                if (i.camd < _NearFade) discard;
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 vdir = normalize(GetCameraPositionWS() - i.ws);
                float3 n = normalize(i.nw);
                float3 nf = front ? n : -n;
                float rim = 1.0 - saturate(abs(dot(n, vdir)));
                if (_StoryMode > 0.5 && _StoryMat > 0.5)
                {
                #if !defined(_FAST)
                    // SUB-CUBE (round 4): a second magnification of a tiny part keeps only its own box.
                    if (_SubCube > 0.5) { float3 pb = abs(mul(_SubWorldToBox, float4(i.src, 1)).xyz); clip(0.5 - max(pb.x, max(pb.y, pb.z))); clip(length(pb.xy) - _SpecimenOpening); }
                #endif
                    float4 r0 = Story(i.id, 0), r7 = Story(i.id, 7);
                    // X-RAY THROUGH (round 11, owner: "stops rendering occluders of the active parts"): a resting part in the cone
                    // from the eye to the explained parts, in front of them, is not drawn. In the body only (src = ws there).
                    if (_XrayThrough > 0.5 && r0.w < 0.5 && _StoryFocusWS.w > 0)
                    {
                        float3 c = GetCameraPositionWS(), d = _StoryFocusWS.xyz - c; float L = length(d); d /= max(L, 1e-4);
                        float3 v = i.src - c; float t = dot(v, d);
                        if (t > 0 && t < L - _StoryFocusWS.w * 0.3 && length(v - d * t) < _StoryFocusWS.w * 1.15 * saturate(t / L) + 0.012) clip(-1);
                    }
                    // Everything not active steps back: darker and greyer, so the active part pops.
                    // The resting body follows the colouring and style chosen during the sequence (round 4).
                    int sseg = (int)round(_Segment), sst = (int)round(_StoryStyle);
                    float3 tint = _AnatReady > 0.5 ? Anat(i.id).rgb : _Tint.rgb;
                    if (sseg == 1) tint = Hue(frac(i.id * 0.6180339), 0.55, 0.95);
                    else if (sseg == 2) tint = SideColour(i.bs.x > 0 ? 2 : 1) * 1.15 + 0.08;
                    if (sst == 5) tint = lerp(float3(0.88, 0.86, 0.82), tint, 0.12);
                    else if (sst == 6) tint = nf * 0.5 + 0.5;
                    else if (sst == 11) tint = lerp(float3(0.96, 0.95, 0.92), tint, 0.35);
                    float3 rest = lerp(tint, dot(tint, float3(0.3, 0.59, 0.11)).xxx, 0.5 * _StoryDim) * (1.0 - 0.32 * _StoryDim);   // round 16: was 0.8 / 0.62 (too faint)
                    // Round 10: context - a done step's parts keep a softer version of their own colour, the next step's glow faintly.
                    float ctx = r0.w > 0.5 ? 0 : Story(i.id, 9).y;
                    rest = lerp(rest, tint, saturate(ctx * 1.6));
                    bool endocrine = false;
                    float I = 0; float3 C = r0.rgb; float3 Cs = r0.rgb; float env = 0;
                    if (r0.w > 0.5)
                    {
                        float4 r1 = Story(i.id, 1), r2 = Story(i.id, 2), r3 = Story(i.id, 3), r4 = Story(i.id, 4), r5 = Story(i.id, 5), r6 = Story(i.id, 6);
                        float u; env = Envelope(r2.w, r3.w, r4.w, _StoryClock, u);
                        float T = _StoryClock, trel = T - r2.w, eff = round(r5.x), amp = r1.w, rate = r5.y, v = max(r5.z, 0.005), w = r5.w;
                        float L = max(r6.w, 0.01);
                        float x = saturate(dot(i.bs - r2.xyz, r3.xyz)) * L;   // metres along the structure from where the signal enters
                        if (eff == 1)          // spikes: a burst of action potentials conducting along the fibre, then an afterglow
                        {
                            float n = clamp(round(amp), 1, 8), P = L / v + n / rate + 0.9;
                            float tl = fmod(max(trel, 0), P), sp = 0;
                            for (int k = 0; k < 8; k++)
                            {
                                if (k >= (int)n) break;
                                float tk = tl - k / rate;
                                float d = x - v * tk;   // > 0: ahead of this spike's front, < 0: behind it
                                // Round 14 (owner: "intensify the signal in a narrow region ... like actual spikes"): a comet - a sharp
                                // 8 mm front and a 5 cm tail fading behind it, so the spike is narrow yet still seen from a metre away.
                                sp += tk > 0 ? (d > 0 ? exp(-pow(d / 0.008, 2)) : exp(d / 0.05)) : 0;
                            }
                            float tpass = tl - (n - 1) / rate - x / v;
                            float after = tpass > 0 ? exp(-tpass / 0.45) * 0.35 : 0;
                            I = 0.22 + 4.2 * sp + after;   // a dim fibre, a bright travelling spike
                            C = lerp(C, float3(1, 1, 1), saturate(sp) * 0.85);
                        }
                        else if (eff == 2)     // wave: one smooth band
                        {
                            float P = L / v + 0.4, tl = fmod(max(trel, 0), P);
                            float band = exp(-pow((x - v * tl) / max(w, 0.01), 2));
                            I = 0.3 + 1.4 * band;
                        }
                        else if (eff == 3)     // spark: firing in place - whole-structure flashes and a soft travelling glow
                        {
                            // Round 7: the per-pixel sparkle points (1 cm hash cells) aliased into white static on
                            // the headset and in video. Only smooth, large-scale terms now.
                            float cell = floor(T * rate), ph = frac(T * rate);
                            float flash = step(0.45, Hash1(i.id * 7.13 + cell)) * exp(-ph * 7.0);
                            float glow = 0.5 + 0.5 * sin(dot(i.bs, float3(31.0, 23.0, 17.0)) - T * 6.0);
                            I = 0.35 + 1.2 * flash + 0.35 * glow * glow;
                            C = lerp(C, float3(1, 1, 1), flash * 0.25);
                        }
                        else if (eff == 4)     // contract: shortens, and the colour runs relaxed -> tense
                        {
                            float t = rate > 0 ? 0.5 - 0.5 * cos(TAU * rate * trel) : sin(3.14159 * saturate(u));
                            if (r7.z == 5 || r7.z == 6) t = _LessonMotion.z;
                            C = lerp(C * 0.75, float3(1.0, 0.22, 0.12), t);
                            I = 0.55 + 0.8 * t;   // (the 1.5 cm fibre stripes aliased: round 7)
                        }
                        else if (eff == 5)     // load: a stress heat map along the bone
                        {
                            float st = saturate(max(amp, 0.2) * (0.65 + 0.35 * sin(TAU * rate * trel)) *
                                                (0.3 + 0.7 * (1 - pow(abs(2 * x / L - 1), 2))));   // no per-cell noise (round 7)
                            C = st < 0.5 ? lerp(float3(0.15, 0.35, 1.0), float3(1.0, 0.9, 0.2), st * 2) : lerp(float3(1.0, 0.9, 0.2), float3(1.0, 0.15, 0.1), st * 2 - 1);
                            I = 1.0;
                        }
                        else if (eff == 6)     // flow: dashes streaming along the vessel or tube
                        {
                            // Dashes at least 2.5 cm long with soft ends (round 7: 8 mm dashes aliased into speckle).
                            float ph = frac((x - v * trel) / max(w, 0.025));
                            float dash = smoothstep(0.0, 0.25, ph) * smoothstep(0.75, 0.45, ph);
                            C = lerp(C, dot(r6.rgb, 1) > 0.01 ? r6.rgb : float3(1, 1, 1), dash * 0.7);
                            I = 0.45 + 0.9 * dash;
                        }
                        else if (eff == 7 || eff == 8)   // pulse / beat: the cardiac rhythm
                        {
                            float bc = BeatCurve(frac(trel * rate));
                            if (r7.z == 1 || r7.z == 2) bc = r7.z == 1 ? _LessonMotion.x : _LessonMotion.y;
                            if (eff == 8) C = lerp(C * 0.7, C * 1.25 + 0.12, saturate(bc));
                            I = 0.4 + 0.9 * bc;
                        }
                        else if (eff == 9)     // inflate: fills and brightens, then empties
                        {
                            float f = 0.5 - 0.5 * cos(TAU * rate * trel);
                            if (r7.z == 4) f = _LessonMotion.z;
                            else if (r7.z == 2 || r7.z == 3) f = 1.0 - _LessonMotion.y;
                            C = lerp(C * 0.6, C + 0.25, f);
                            I = 0.45 + 0.7 * f;
                        }
                        else if (eff == 10)    // drift: a slow shimmer
                        {
                            float sh = 0.5 + 0.5 * sin(dot(i.bs, float3(37, 23, 31)) - trel * v * 220.0);
                            I = 0.5 + 0.35 * sh;
                        }
                        else if (eff == 11)    // rim: an outline that breathes
                            I = 0.3 + 0.4 * (0.5 + 0.5 * sin(TAU * rate * trel)) + 2.2 * rim * rim;
                        else if (eff == 12)    // shift: colour to colour2 over the step (oxygenation)
                        {
                            C = lerp(C, r6.rgb, smoothstep(0, 1, saturate(u)));
                            I = 1.0;
                        }
                        else if (eff == 14) I = 0.55;   // hinge: the moving bones lit gently
                        else if (eff == 15)
                        {
                            // Surface recruitment follows the authored phase. These
                            // are teaching cues, not measured concentrations.
                            endocrine = true;
                            float q = x/L;
                            float r = length(i.bs - r1.xyz)/L;
                            float travel = rate == 2 ? r : (rate == 3 ? 1-r : q);
                            float front = abs(frac(travel - trel*.37 + .5)-.5);
                            float wave = 1-smoothstep(.018,.12,front);
                            float recruitment = smoothstep(q-.12,q+.12,saturate(u*1.35));
                            if (rate == 4) recruitment = 1-recruitment;
                            I = .48 + .16*recruitment + .25*wave;
                            if (rate == 4) I *= 1-.48*smoothstep(.18,.95,u);
                        }
                        else I = max(amp, 0.3); // glow, xray
                        float m = RegionMask(i.id, i.bs);
                        env *= m;
                        I *= env;
                        // Round 4: an active part keeps some of its own anatomical colour (cardiac veins
                        // blue, arteries red, chamber walls dark red, valves pale, lungs pink), so a step's
                        // colour no longer paints every structure the same.
                        // Round 10 (owner: "show organs in their own colour ... with several highlighted, indicate them without
                        // erasing identity"): a lit part keeps ~72 % of its own anatomical colour; the step's colour is a tint and
                        // an outline glow, so the eye's lens, iris and retina stay distinguishable when all three are lit.
                        Cs = C;
                        if (_AnatReady > 0.5 && eff != 5) C = lerp(Anat(i.id).rgb * 1.08, C, r7.z > 0.5 ? 0.14 : 0.28);
                    }
                    float3 col = Shade(lerp(rest, C, saturate(I)), nf, vdir, _Gloss, _Spec * 0.6);
                    // Retain the shape of the moving wall and lung surfaces at peak emphasis.
                    float emission = endocrine ? 0.075 : (r7.z > 0.5 ? 0.38 : 1.0);
                    col += emission * (C * (0.34 * saturate(I) + 0.6 * max(I - 1, 0)) + Cs * (0.12 * saturate(I) + rim * rim * 1.1 * env));
                    col += r0.rgb * ctx * (0.18 + 0.5 * rim * rim);   // context parts: a faint rim of their step's colour
                    if (_SideMode > 0.5 && r7.x > 0.5)
                    {
                        bool pat = SidePattern(r7.x, i.bs);
                        if (I < 0.05) col = lerp(col, SideColour(r7.x) * (0.4 + 0.5 * saturate(dot(nf, vdir))), 0.6);
                        col *= pat ? 0.62 : 1.0;
                    }
                    if (_Overlay > 0.5) return half4(C * env * (0.18 + 0.9 * rim), 1);
                    // The resting body takes the chosen STYLE during a sequence (round 4: "I wasn't able to
                    // change the graphic style for some"). SLICES needs the cut pass and is not applied here.
                    // Round 16c (owner: "the style on the panel should apply to the explanation, whatever is happening"): the parts
                    // being explained take it too, at half strength, so their signal colour still reads.
                    {
                        float sk = I < 0.05 ? 1.0 : 0.55; float3 sb = I < 0.05 ? rest : col;
                        if (sst == 4) { float q = floor(saturate(dot(nf, normalize(float3(0.35, 0.85, -0.4))) * 0.5 + 0.5) * 3.0) / 3.0 + 0.3; float3 cc = sb * q * 1.2; if (rim > 0.8) cc *= 0.15; col = lerp(col, cc, sk); }
                        else if (sst == 7) { float t = saturate((length(i.src - GetCameraPositionWS()) - 0.5) / 0.9); col = lerp(col, Shade(lerp(float3(1.0, 0.75, 0.3), float3(0.25, 0.4, 1.0), t), nf, vdir, 16, 0.1), sk); }
                        else if (sst == 8) col *= frac(i.bs.y / 0.012) < 0.14 ? lerp(1.0, 0.35, sk) : 1.0;
                        else if (sst == 3) { float scan = 0.65 + 0.35 * step(0.5, frac(i.bs.y * 220.0 + _Time.y * 0.8)); col = lerp(col, lerp(col, float3(0.3, 0.9, 1.0), 0.6) * scan + rim * 0.25, sk); }
                    }
                    // Resting structures as glass, shaped by the style: X-RAY edges only, GLASS bright rims,
                    // HOLOGRAM scan lines, SECTION flat; otherwise SEE INSIDE's faint glass.
                    if (_StoryGhost > 0.5)
                    {
                        // SEE INSIDE level (round 5: "too faint ... a bit denser, hollow translucency as default").
                        // Round 9: one see-through (owner: LIGHT "too transparent", DENSE "too solid"): DENSE is now between the two.
                        float ga = _StorySeeLevel > 1.5 ? saturate(0.2 + 0.6 * rim * rim) : saturate(0.1 + 0.55 * rim * rim);   // round 16: denser (was 0.13 / 0.07)
                        if (sst == 1) ga = saturate(0.04 + 0.8 * rim * rim);
                        else if (sst == 2) { float f = pow(rim, 3); col = col * 0.6 + f * 0.55; ga = 0.07 + 0.55 * f; }
                        else if (sst == 3) ga = saturate(0.12 + 0.7 * rim);
                        else if (sst == 10) ga = 0.16;
                        // Round 16 (owner: box 2 "just missing the eyes and the entire system pathway"): resting BONE is a faint shell,
                        // so the skull around the eye and the optic pathway no longer hides them.
                        if (_AnatReady > 0.5 && abs(Anat(i.id).a * 255.0 - 1.0) < 0.5) ga *= 0.4;
                        return half4(col * 0.85 + rest * rim * 0.35, PassA(ga));
                    }
                    // Round 4 ("when it's highlighting, it makes the thing opaque"): with SEE INSIDE the
                    // active parts are strong glass, brightest at their edges and where the signal is.
                    // Round 16 HOLLOW: the explained parts are bright glass - densest at their rims and where the signal is - so the
                    // parts inside them show.
                    // Round 16c: the chosen see-through style shapes it - X-RAY edges only, GLASS bright rims, HOLOGRAM rim glow; HOLLOW and
                    // SECTION a thin even glass. Thin enough that two lungs' lobes in a row still let the airways inside show.
                    if (_StoryActiveGlass > 0.5)
                    {
                        float aa = saturate(0.07 + 0.55 * rim * rim);
                        if (sst == 1) aa = saturate(0.02 + 0.85 * rim * rim);
                        else if (sst == 2) { float gf = pow(rim, 3); col = col * 0.7 + gf * 0.5; aa = 0.05 + 0.6 * gf; }
                        else if (sst == 3) aa = saturate(0.08 + 0.7 * rim);
                        aa = saturate(aa + 0.3 * saturate(I - 0.6));   // where the signal is stays bright
                        return half4(col * (0.9 + 0.3 * rim), PassA(aa));
                    }
                    return half4(col, 1);
                }

                int style = _SwatchStyle >= 0 ? (int)round(_SwatchStyle) : (int)round(_Style);
                int seg = _SwatchSegment >= 0 ? (int)round(_SwatchSegment) : (int)round(_Segment);
                float4 lensCS = _Swatch > 0.5 ? float4(mul(unity_ObjectToWorld, float4(0.5, 0.5, 0.5, 1)).xyz, 0.02) : _CubeCenterSize;
            #if !defined(_FAST)
                if (_Spot < 0.5 && _Swatch < 0.5)
                {
                    float3 l = mul(_CubeWorldToLocal, float4(i.src, 1)).xyz;
                    float outside = LensOutside(l);
                    if (_Context < 0.5) clip(-outside);
                    else
                    {
                        clip(outside);
                        // X-ray tunnel: cut what stands between the eye and the lens - the lens's own shape (LensTunnel).
                        float3 ol = mul(_CubeWorldToLocal, float4(GetCameraPositionWS(), 1)).xyz;
                        clip(LensTunnel(ol, l - ol) ? -1 : 1);
                    }
                }
                if (style == 9 && frac(i.bs.y / 0.008) > 0.32) discard;   // SLICES (never in _FAST)
            #endif

                // ---- colour: what the structure is ----
                float hsh = frac(sin(i.id * 12.9898) * 43758.5453);
                float3 col = _AnatReady > 0.5 && _Swatch < 0.5 ? Anat(i.id).rgb : _Tint.rgb * (0.82 + 0.3 * hsh);
                float lensD = length(i.src - lensCS.xyz);
                if (seg == 1) col = Hue(frac(i.id * 0.6180339), 0.55, 0.95);
                else if (seg == 2)
                {
                    // Round 4: just two colours, the same as SIDES L / R (the swatch read as a flag
                    // with the old white midline band). The body faces +z, so its right is +x.
                    float x = i.bs.x;
                    col = SideColour(x > 0 ? 2 : 1) * 1.15 + 0.08;
                }
                else if (seg == 3) col = Hue(frac(floor(lensD / 0.012) * 0.17), 0.5, 0.95);
                if (_SideMode > 0.5)
                {
                    float sd = Story(i.id, 7).x;
                    if (sd > 0.5) col = lerp(col, SideColour(sd), 0.55) * (SidePattern(sd, i.bs) ? 0.62 : 1.0);
                }
                if (_Spot > 0.5) col = lerp(col, float3(1.0, 0.92, 0.55), 0.3);
                else if (_SpotId > 0.5) col *= _SpotDim;

                // Cut face (seen through the cut): the structure's colour pulled toward the cap.
                if (!front && _Spot < 0.5 && _Context < 0.5 && _Swatch < 0.5)
                {
                    float3 cap = lerp(col, _CapColor.rgb, 0.4) * 0.8;
                    bool seeThrough = style == 1 || style == 2 || style == 3;
                    return half4(cap, PassA(seeThrough ? 0.45 : 1.0));
                }

                // A FILLED CUT face: the cross-section of a closed structure, flat on the lens surface,
                // in the structure's colour with fine hatching so it reads as cut, not as skin.
                if (i.cap > 0.5)
                {
                    float hatch = frac((i.bs.x + i.bs.y + i.bs.z) / 0.004) < 0.18 ? 0.82 : 1.0;
                    float3 cut = lerp(col, _CapColor.rgb, 0.25) * hatch;
                    return half4(Shade(cut, nf, vdir, 8, 0.05) * 0.9 + cut * 0.15, 1);
                }

                // ---- style: how it is drawn ----
                float a = 1.0;
                float3 lit = Shade(col, nf, vdir, _Gloss, _Spec);
                if (style == 1) { col = lit; a = saturate(0.1 + 0.8 * rim * rim); }                               // X-RAY
                else if (style == 2) { float f = pow(rim, 3); col = lit * 0.6 + f * 0.55; a = 0.07 + 0.55 * f; }  // GLASS
                else if (style == 3)                                                                              // HOLOGRAM
                {
                    float scan = 0.65 + 0.35 * step(0.5, frac(i.bs.y * 220.0 + _Time.y * 0.8));
                    col = lerp(col, float3(0.3, 0.9, 1.0), 0.6) * scan + rim * 0.25;
                    a = saturate((0.12 + 0.7 * rim) * scan);
                }
                else if (style == 4)                                                                              // CEL
                {
                    float q = floor(saturate(dot(nf, normalize(float3(0.35, 0.85, -0.4))) * 0.5 + 0.5) * 3.0) / 3.0 + 0.3;
                    col *= q;
                    if (rim > 0.8) col *= 0.15;
                }
                else if (style == 5) col = Shade(lerp(float3(0.88, 0.86, 0.82), col, 0.12), nf, vdir, 12, 0.08); // CLAY
                else if (style == 6) col = nf * 0.5 + 0.5;                                                         // NORMALS
                else if (style == 7)                                                                               // DEPTH
                {
                    float dc = length(i.src - GetCameraPositionWS());
                    float c0 = length(lensCS.xyz - GetCameraPositionWS());
                    float t = saturate((dc - c0) / max(lensCS.w * 1.2, 0.02) + 0.5);
                    col = Shade(lerp(float3(1.0, 0.75, 0.3), float3(0.25, 0.4, 1.0), t), nf, vdir, 16, 0.1);
                }
                else if (style == 8) col = lit * (frac(lensD / 0.005) < 0.14 ? 0.35 : 1.0);                       // CONTOUR
                else if (style == 10) { col = lit; a = 0.16; }                                                     // SECTION (caps solid)
                else if (style == 11) col = lerp(float3(0.96, 0.95, 0.92), col, 0.35) * (1.0 - 0.85 * saturate((rim - 0.62) * 4.0)); // INK
                else col = lit;                                                                                    // SOLID, SLICES
                return half4(col, PassA(a));
            }
            ENDHLSL
        }
    }
}
