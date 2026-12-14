// CELLULAR (0.3.0): everything inside the specimen box of the Krebs film - anatomy, fibres, membranes, protein surfaces,
// ball-and-stick metabolites, lines. One shader, GPU-instanced.
//
// Each instance's own matrix places it in its LEVEL (micrometres or nanometres); _CellM takes the level to the room. The
// app works that product out in doubles (the floating origin), so the GPU only ever sees box-sized numbers.
// Everything outside the 60 cm specimen box is discarded (_CellBoxW2L), plus the anatomical cut through the thigh
// (_CellCut) and the cut that opens the mitochondrion (_CellMito) where a material asks for them.
// In Resources so that it is in every build without being listed (it is only ever found by name).
Shader "Anatomy/Cellular"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Colour", Color) = (1, 1, 1, 1)
        _Emis ("Emissive", Color) = (0, 0, 0, 1)
        _Glow ("Focus glow 0..1", Float) = 0
        _Flags ("x texture, y thigh cut, z mitochondrion cut, w vertex colour", Vector) = (0, 0, 0, 0)
        _Flags2 ("x unlit, y hole radius, z no box clip, w bubble (fresnel shell)", Vector) = (0, 0, 0, 0)
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst", Float) = 0
        [Enum(Off, 0, On, 1)] _ZWrite ("ZWrite", Float) = 1
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 0
        _ColorMask ("Colour mask (0 = depth only)", Float) = 15
        _Pre ("1 = depth first pass: no shading", Float) = 0
        _OffsetFactor ("Polygon offset factor (film.json material.polygonOffset)", Float) = 0
        _OffsetUnits ("Polygon offset units", Float) = 0
        _Bundle ("1 = the back faces of a packed bundle, only of its closed parts the eye may look into", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            ZTest [_ZTest]
            Cull [_Cull]
            ColorMask [_ColorMask]
            Offset [_OffsetFactor], [_OffsetUnits]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            // CELL_NOKILL (owner, 16 Nov: never under 72 FPS): the same picture with no discard anywhere in the fragment shader.
            // A tiled GPU (Quest 3's Adreno) tests depth only AFTER shading any draw that may discard and writes depth: every
            // layer behind the front one was shaded anyway - up to about 7 per pixel of the box through the disc of fibres, 4 among
            // the myofibrils (geometry of the staged films) - and the depth-first pass bought nothing. In this variant the view cube and the two cut planes are hardware clip distances
            // (exact planes, so nothing visible changes); only the sphere region, the soft edge and the hole in the cross-section
            // still need a discard, and the app draws just those with the variant without the keyword (the old one, unchanged).
            #pragma multi_compile_local _ CELL_NOKILL
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float4x4 _CellBoxW2L;      // room -> the view region's unit cube (+-0.5)
            float4 _CellRegion;        // x: 1 sphere, 0 cube; y: soft edge width (in the unit cube's units; 0 = hard edge); z: 1 = no clip planes (the 0.3.0-alpha1 way, kept only to measure against)
            float4 _CellCut;           // plane (room): keep dot(n, p) + d >= 0; w = 0 and xyz = 0 means off
            float4 _CellMito;          // the same, for the opened mitochondrion
            float4 _CellGlowCol;
            float _CellCount;          // 1 = the self-test's measure: every shaded fragment adds 1/32 (layers of shading per pixel)
            float _CellCountSel;       // 1 = count only the draw whose _CellCountMe is 1 (the per-draw cost), 0 = every draw
            float _CellCountMe;        // per draw (property block): this draw is the one measured
            float _CellCountLate;      // 0 = count every draw; 1 = only draws the GPU can depth-test before shading; 2 = only the others; 3 = only the dot clouds (Anatomy/CellularAtoms)
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            // batch L2 overlayOf: an overlay map drawn in this draw's own pass (the fascicle outlines over the cross-section). Per draw
            // (property block): _Tex2ST maps this mesh's uv to the overlay's; _Over = overlay colour and its alpha (0 = none).
            TEXTURE2D(_Tex2); SAMPLER(sampler_Tex2);
            float4 _Tex2ST, _Over; float _OverGlow;
            // The highlight (owner, 24 Nov 2026: "the actual object pulses as a hologram of its own shape", never a sphere round it).
            // Per draw (property block), in this draw's own pass - no extra geometry, no extra fragments:
            //  _CellHl  xyz = centre (room), w = radius of the part of this draw that is lit (one instance among many, a part of a
            //           large mesh); w = 0: the whole draw.
            //  _CellHlP x = the attention pulse now, 0..1 (brighter and a wider rim; nothing moves or grows); y = 1: the hologram
            //           look (0: the plain tint of 0.2.59, kept for the draws that do not set this - the map, the mechanisms).
            float4 _CellHl, _CellHlP;

            // Level -> room. Not in UnityPerMaterial: a matrix cannot be a declared property, and what is not declared is not
            // uploaded with that buffer (the first build drew nothing: every vertex at the origin).
            float4x4 _CellM;
            // A packed block of pieces (0.2.62, the myofibrils: CellularFilm.Lattice). Per draw (property block): _CellLatInv room ->
            // level; _CellLat the block in level units (|x| <= X, y >= Y0, inside the circle Rt round the z axis, |z| <= Z);
            // _CellLat2 x = half the piece's length along z, y = how far across the rods a point is still seen, z = the piece's
            // radius, w = 1: on. A piece the block itself hides from THIS eye is not rasterised at all (every vertex outside the
            // view): no fragments, nothing on the CPU, each eye of the headset for itself.
            float4x4 _CellLatInv; float4 _CellLat, _CellLat2;
            // The fascicle level as one opaque layer (0.2.65, AnatomyCubeCellularFascicles.cs). Per draw (property block): the fibre
            // map - signed distance to the nearest fibre's real cross-section (r), to the nearest capillary (g), inside the fibre we
            // enter (b), the fibre's colour against the reference (a, halved) - over the tissue level's xy. _Fib: x 1 on, y how far
            // inside a side wall the map is read (level units), z half length along z, w 1 = the view region's cut faces (FibCap).
            // _FibK: x, y the map's distance ranges (r, g), z the middle along z. _FibEndo.a endomysium width, _FibPeri.a how far from a
            // fibre the cut faces still show tissue. _FibInv: room -> tissue level.
            TEXTURE2D(_FibMap); SAMPLER(sampler_FibMap);
            float4x4 _FibInv; float4 _Fib, _FibK, _FibST, _FibEndo, _FibPeri, _FibCapC;
            CBUFFER_START(UnityPerMaterial)
                float4 _Color, _Emis, _Flags, _Flags2;
                float _Glow, _SrcBlend, _DstBlend, _ZWrite, _ZTest, _Cull, _ColorMask, _Pre, _OffsetFactor, _OffsetUnits, _Bundle;
            CBUFFER_END

            // uv1, uv2 (0.2.63, a packed bundle's meshes only: CellularFilm.PrepBundle): the closed part this vertex belongs to - its box
            // in the mesh's own units (uv1.xyz centre, uv2.xyz half size) and uv1.w = 1 when that part is closed and wound outward.
            struct Attr { float4 pos : POSITION; float3 nrm : NORMAL; float2 uv : TEXCOORD0; float4 uv1 : TEXCOORD1; float4 uv2 : TEXCOORD2; float4 col : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V2F
            {
                float4 cs : SV_POSITION;
                float3 ws : TEXCOORD0;
                half3 nw : TEXCOORD1;    // (half: a direction, normalised per pixel)
                float4 uvl : TEXCOORD2;   // uv, level-space xy (for the hole in the section)
                half4 col : COLOR;
                float3 q : TEXCOORD3;     // position in the view region's unit cube
                // The view region's six faces as hardware clip planes. 0.3.0-alpha1 cut the region only by discarding fragments:
                // a fibre 2.5 mm long in a 280 um view, or a 30 um myofibril in a 200 nm one, was rasterised over the whole
                // screen in many layers and thrown away pixel by pixel (under 20 FPS on the headset). Clipped here, what is
                // outside the region costs no pixel at all; the sphere and the soft edge are then cut inside that cube.
                // clipB.zw: the anatomical cut and the cut that opens the mitochondrion, also as clip distances (they were
                // discards; a plane is exact either way).
                float4 clipA : SV_ClipDistance0;
                float4 clipB : SV_ClipDistance1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            bool CellSlab(float a, float d, float lo, float hi, inout float t0, inout float t1)
            {
                if (abs(d) < 1e-9) return a >= lo && a <= hi;
                float ta = (lo - a) / d, tb = (hi - a) / d;
                t0 = max(t0, min(ta, tb)); t1 = min(t1, max(ta, tb));
                return t0 < t1;
            }
            // Can this point of the block be seen from the eye? The part of the line from the eye to it that lies in the opaque part of
            // the view region AND in the block (both convex): more than _CellLat2.y ACROSS the rods (they run along z) - it has
            // passed at least three of them: hidden. e, p: eye and point in level units; eb, pb: the same in the region's unit cube;
            // m: farther out than this the piece cannot reach in (its other points decide); inner: the opaque part's half (the soft
            // edge's outer part is see-through); nearL: the near plane in level units (what is nearer is cut away; up to 63 degrees
            // off the view axis).
            bool CellLatNeeded(float3 e, float3 eb, float3 p, float3 pb, float m, float inner, bool sphere, float nearL)
            {
                if (sphere ? dot(pb, pb) > m * m : (abs(pb.x) > m || abs(pb.y) > m || abs(pb.z) > m)) return false;
                float t0 = 0.0, t1 = 1.0; float3 db = pb - eb;
                if (sphere)
                {
                    float a = dot(db, db), b = dot(eb, db), c = dot(eb, eb) - inner * inner, disc = b * b - a * c;
                    if (a < 1e-20 || disc <= 0.0) return true;
                    float sq = sqrt(disc); t0 = max(t0, (-b - sq) / a); t1 = min(t1, (-b + sq) / a);
                    if (t0 >= t1) return true;
                }
                else if (!CellSlab(eb.x, db.x, -inner, inner, t0, t1) || !CellSlab(eb.y, db.y, -inner, inner, t0, t1) || !CellSlab(eb.z, db.z, -inner, inner, t0, t1)) return true;
                float3 d = p - e; float d2 = d.x * d.x + d.y * d.y;
                if (!CellSlab(e.x, d.x, -_CellLat.x, _CellLat.x, t0, t1) || !CellSlab(e.z, d.z, -_CellLat.w, _CellLat.w, t0, t1)) return true;
                if (abs(d.y) > 1e-9) { float ty = (_CellLat.y - e.y) / d.y; if (d.y > 0.0) t0 = max(t0, ty); else t1 = min(t1, ty); }
                else if (e.y < _CellLat.y) return true;
                float cc = e.x * e.x + e.y * e.y - _CellLat.z * _CellLat.z;
                if (d2 < 1e-12) { if (cc > 0.0) return true; }
                else
                {
                    float bq = e.x * d.x + e.y * d.y, disc = bq * bq - d2 * cc;
                    if (disc <= 0.0) return true;
                    float sq = sqrt(disc); t0 = max(t0, (-bq - sq) / d2); t1 = min(t1, (-bq + sq) / d2);
                }
                float len3 = sqrt(d2 + d.z * d.z);
                if (len3 > 1e-9) t0 = max(t0, nearL * 2.2 / len3);
                if (t0 >= t1) return true;
                return (t1 - t0) * sqrt(d2) <= _CellLat2.y;
            }
            // the piece (this instance) is hidden by its block from this eye: three points of its axis, none can be seen
            bool CellLatHidden()
            {
                float3 c = mul(UNITY_MATRIX_M, float4(0, 0, 0, 1)).xyz, ax = mul(UNITY_MATRIX_M, float4(0, 0, _CellLat2.x, 0)).xyz;
                float3 cam = GetCameraPositionWS();
                float3 e = mul(_CellLatInv, float4(cam, 1)).xyz, eb = mul(_CellBoxW2L, float4(cam, 1)).xyz;
                float3x3 toB = mul((float3x3)_CellBoxW2L, (float3x3)_CellM);
                float3 cb = mul(_CellBoxW2L, float4(mul(_CellM, float4(c, 1)).xyz, 1)).xyz, axb = mul(toB, ax);
                float sB = length(mul(toB, float3(1, 0, 0)));
                float m = 0.5 + (_CellLat2.x * 0.5 + _CellLat2.z * 1.2) * sB, inner = 0.5 - _CellRegion.y;
                bool sph = _CellRegion.x > 0.5;
                float nearL = _ProjectionParams.y / max(1e-12, length(mul((float3x3)_CellM, float3(1, 0, 0))));
                return !(CellLatNeeded(e, eb, c, cb, m, inner, sph, nearL) || CellLatNeeded(e, eb, c + ax, cb + axb, m, inner, sph, nearL) || CellLatNeeded(e, eb, c - ax, cb - axb, m, inner, sph, nearL));
            }

            // A packed bundle (0.2.63: the fibre bundles of the fascicle steps, AnatomyCubeCellularBundle.cs) is drawn twice: its front
            // faces only, then (_Bundle = 1) its back faces only - and of those only the closed parts this eye may look INTO. A back
            // face of a closed part is seen only along a line that is already inside that part where it comes into the drawn space
            // (through the view region's surface, or the near plane): else the line enters the part through one of its own front
            // faces first, which is drawn and hides it. So a part whose box meets no face of the region that this eye sees from
            // outside (a sphere region: its surface anywhere), and is not near the eye, has no back face to draw. Front + back is
            // Cull Off: the picture is the same; the back faces of the parts no eye can look into are not rasterised at all.
            float _CellBundleBite;     // the self-test's bite (-cellBundleBite): no part is ever open - the proof pictures must fail
            bool CellBundleOpen(float3 c, float3 e)
            {
                if (_CellBundleBite > 0.5) return false;
                float3x3 T = mul((float3x3)_CellBoxW2L, mul((float3x3)_CellM, (float3x3)UNITY_MATRIX_M));
                float3 cb = mul(_CellBoxW2L, float4(mul(_CellM, float4(mul(UNITY_MATRIX_M, float4(c, 1)).xyz, 1)).xyz, 1)).xyz;
                float3 r = mul(abs(T), e);
                float3 eb = mul(_CellBoxW2L, float4(GetCameraPositionWS(), 1)).xyz;
                float sB = length(mul((float3x3)_CellBoxW2L, float3(1, 0, 0)));
                // the eye, or the near plane round it (63 degrees off the axis at most), at or inside the part's box
                float3 dd = abs(eb - cb) - r;
                if (max(dd.x, max(dd.y, dd.z)) <= _ProjectionParams.y * 2.5 * sB + 1e-4) return true;
                if (_CellRegion.x > 0.5) { float lc = length(cb), lr = length(r); return lc - lr <= 0.5001; }
                float3 lo = abs(cb) - r;
                [unroll] for (int k = 0; k < 3; k++)
                {
                    float o1 = lo[(k + 1) % 3], o2 = lo[(k + 2) % 3];
                    if (o1 > 0.5001 || o2 > 0.5001) continue;   // (beside that face, not on it)
                    if (eb[k] > 0.4999 && abs(cb[k] - 0.5) <= r[k] + 1e-4) return true;
                    if (eb[k] < -0.4999 && abs(cb[k] + 0.5) <= r[k] + 1e-4) return true;
                }
                return false;
            }

            V2F vert(Attr v)
            {
                V2F o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(V2F, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // Rejected pieces have no fragments. Both eyes still run their own visibility test.
                if ((_CellLat2.w > 0.5 && CellLatHidden()) ||
                    (_Bundle > 0.5 && v.uv1.w > 0.5 && !CellBundleOpen(v.uv1.xyz, v.uv2.xyz)))
                {
                    o.cs = float4(2, 2, 2, 1);
                    o.clipA = o.clipB = float4(-1, -1, -1, -1);
                    return o;
                }
                // UNITY_MATRIX_M, not unity_ObjectToWorld: with GPU instancing only the macro is the instance's matrix (the first
                // builds read the per-draw uniform, which is empty for an instanced draw, and drew nothing).
                float3 lv = mul(UNITY_MATRIX_M, float4(v.pos.xyz, 1)).xyz;            // level units
                o.ws = mul(_CellM, float4(lv, 1)).xyz;
                // The disc and many other instances are squeezed along one axis.
                float3 ln = mul(v.nrm, (float3x3)UNITY_MATRIX_I_M);
                o.nw = (half3)normalize(mul((float3x3)_CellM, ln) + 1e-9);
                o.uvl = float4(v.uv, lv.xy);
                o.col = (half4)v.col;
                o.q = mul(_CellBoxW2L, float4(o.ws, 1)).xyz;
                if (_Flags2.z > 0.5 || _CellRegion.z > 0.5) { o.clipA = float4(1, 1, 1, 1); o.clipB.xy = float2(1, 1); }
                else { o.clipA = float4(0.5 - o.q.x, 0.5 + o.q.x, 0.5 - o.q.y, 0.5 + o.q.y); o.clipB.xy = float2(0.5 - o.q.z, 0.5 + o.q.z); }
                // (the 0.3.0-alpha1 way, kept only to measure against, cut by discarding: z of _CellRegion)
                bool planes = _CellRegion.z < 0.5;
                o.clipB.z = planes && _Flags.y > 0.5 ? dot(_CellCut.xyz, o.ws) + _CellCut.w : 1.0;
                o.clipB.w = planes && _Flags.z > 0.5 ? dot(_CellMito.xyz, o.ws) + _CellMito.w : 1.0;
                o.cs = TransformWorldToHClip(o.ws);
                return o;
            }

            half4 frag(V2F i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float regionFade = 1.0;
            #if defined(CELL_NOKILL)
                // No discard: the cube and both cut planes are clip distances. The soft edge, if this variant ever draws it, is
                // only an opacity ramp (the app gives soft-edged and sphere-shaped regions the variant below).
                if (_Flags2.z < 0.5 && _CellRegion.y > 0.0)
                {
                    float3 bq = abs(i.q);
                    regionFade = smoothstep(0.5, 0.5 - _CellRegion.y, _CellRegion.x > 0.5 ? length(i.q) : max(bq.x, max(bq.y, bq.z)));
                }
                bool lateZ = false;
            #else
                bool lateZ = _ZWrite > 0.5;   // may discard and writes depth: a tiled GPU shades it before the depth test
                if (_Flags2.z < 0.5)
                {
                    // The view region: a sphere or a cube (the cube's faces are already hardware clip planes). Soft edge: a SMOOTH
                    // opacity ramp over the outer part (owner: no dithered, screen-door or stippled transparency anywhere) - the
                    // alpha falls to zero toward the boundary, on the blended materials the app gives to whatever reaches into
                    // that part; everything further in stays opaque.
                    float3 q = i.q;
                    float3 b = abs(q);
                    float d = _CellRegion.x > 0.5 ? length(q) : max(b.x, max(b.y, b.z));
                    regionFade = _CellRegion.y > 0.0 ? smoothstep(0.5, 0.5 - _CellRegion.y, d) : step(d, 0.5);
                    clip(regionFade - 0.004);
                }
                if (_Flags.y > 0.5) clip(dot(_CellCut.xyz, i.ws) + _CellCut.w);
                if (_Flags.z > 0.5) clip(dot(_CellMito.xyz, i.ws) + _CellMito.w);
                if (_Flags2.y > 0.0) clip(dot(i.uvl.zw, i.uvl.zw) - _Flags2.y * _Flags2.y);
            #endif
                // Depth first (owner: never under 72 FPS): solid things are drawn once to the depth buffer only, with none of the
                // work below, so that the shading afterwards runs once per pixel however many fibres or proteins lie behind.
                if (_Pre > 0.5) return half4(0, 0, 0, 0);
                if (_CellCount > 0.5)
                {
                    // The self-test's measures: all draws, or one draw; all, or only those the GPU shades before testing depth.
                    float me = _CellCountSel > 0.5 ? step(0.5, _CellCountMe) : 1.0;
                    float pick = _CellCountLate < 0.5 ? 1.0 : _CellCountLate > 2.5 ? 0.0 : ((_CellCountLate > 1.5) == lateZ ? 1.0 : 0.0);
                    return half4(0.03125, 0.03125, 0.03125, 0.03125) * (half)(me * pick);
                }
                // (0.2.64, owner's headset reading of 0.2.63: the GPU is busy per pixel at the fascicles. The shading below runs in
                //  half precision - Quest 3's Adreno does twice the half-precision arithmetic per clock, and every value here is a
                //  colour, a unit vector or a weight that ends as 8 bits a channel. Only the eye-to-point vector is made in full
                //  precision (room positions), then turned to half.)
                half4 base = (half4)_Color;
                if (_Flags.x > 0.5) base *= (half4)SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uvl.xy);
                if (_Flags.w > 0.5) base.rgb *= (half3)i.col.rgb;
                bool fibSide = false;
                if (_Fib.x > 0.5)
                {
                    // The fibres of a fascicle, from the map: on a cut or an end the fibres' own cross-sections with the endomysium
                    // between them (and the perimysium where the gap widens); on a side wall the map is read just inside the wall,
                    // so the fibres show as the straws running along it.
                    // (the tissue level's position made here, not interpolated: one more interpolant beside the clip distances
                    //  broke the cut planes' clipping in the no-discard variant on the editor's device)
                    float2 xy = mul(_FibInv, float4(i.ws, 1)).xy;
                    if (_Fib.w < 0.5)
                    {
                        float3 nl = normalize(mul((float3x3)_FibInv, (float3)i.nw) + 1e-9);
                        if (abs(nl.z) < 0.7) { xy -= normalize(nl.xy + 1e-9) * _Fib.y; fibSide = true; }
                    }
                    float4 fm = SAMPLE_TEXTURE2D(_FibMap, sampler_FibMap, xy * _FibST.xy + _FibST.zw);
                    float fd = (fm.r - 0.5) * 2.0 * _FibK.x;
                    float faa = max(fwidth(fd), 1e-4);
                    half inF = (half)(1.0 - smoothstep(-faa, faa, fd));
                    half3 fc = base.rgb * (half)(_Fib.w > 0.5 ? fm.a * 2.0 : 1.0);
                    fc = lerp(fc, fc * (half)1.3, (half)fm.b);   // the fibre we enter, cut: a little lighter (its own colour)
                    half3 fcol = lerp((half3)_FibEndo.rgb, fc, inF);
                    fcol = lerp(fcol, (half3)_FibPeri.rgb, (half)smoothstep(_FibEndo.a, _FibEndo.a * 2.2, fd));
                    fcol *= (half)1.0 - (half)0.28 * (half)(1.0 - smoothstep(0.0, faa * 1.2 + _FibEndo.a * 0.25, abs(fd)));   // the fibre's edge: a thin darker line
                    float cd = (fm.g - 0.5) * 2.0 * _FibK.y; float caa = max(fwidth(cd), 1e-4);
                    fcol = lerp(fcol, (half3)_FibCapC.rgb, (half)(1.0 - smoothstep(-caa, caa, cd)));
                    base.rgb = fcol;
                }
                half3 col = base.rgb;
                bool lit = _Flags2.x < 0.5;
                half3 v = 0, n = 0;
                if (lit || _Glow > 0.0 || _Flags2.w > 0.5)
                {
                    v = (half3)normalize(GetCameraPositionWS() - i.ws);
                    n = normalize((half3)i.nw);
                }
                if (lit)
                {
                    half3 nf = dot(n, v) < 0 ? -n : n;   // two-sided: the film's frame is right-handed, and cut-open shells show their inside
                    const half3 L = half3(0.3491, 0.8479, 0.3990);   // normalize(0.35, 0.85, 0.4)
                    half hemi = lerp((half)0.34, (half)0.58, nf.y * (half)0.5 + (half)0.5);
                    half key = saturate((dot(nf, L) + (half)0.3) * (half)(0.5 / 1.3));
                    half head = saturate(dot(nf, v)) * (half)0.22;
                    half spec = pow(saturate(dot(nf, normalize(L + v))), (half)24.0) * (half)0.12;
                    col = base.rgb * (hemi + key + head) + spec + (half3)_Emis.rgb;
                    // a fascicle's side wall: the perimysium as a pale sheen, stronger where the wall turns away (no blended sheet)
                    if (fibSide) col = lerp(col, (half3)_FibPeri.rgb * (half)0.92, (half)0.16 + (half)0.42 * pow((half)1.0 - saturate(abs(dot(n, v))), (half)2.0));
                }
                // Focus: what the narration explains pulses (a glow on the object itself).
                half hlA = 0.0;
                half3 glowCol = (half3)_CellGlowCol.rgb;
                if (_CellHlP.y < 0.5) col = lerp(col, glowCol * (half)(lit ? 0.85 : 1.0) + col * (half)0.35, (half)saturate(_Glow) * (half)0.5);   // a glow, not a repaint: the thing keeps its own colour
                else if (_Glow > 0.0)
                {
                    // Its own shape as a hologram: a tint, and a bright rim where its own surface turns away from the eye. The
                    // pulse makes both brighter and the rim wider. Only the part inside _CellHl, with a short soft edge.
                    half g = (half)saturate(_Glow);
                    if (_CellHl.w > 0.0) g *= (half)(1.0 - smoothstep(0.88, 1.0, distance(i.ws, _CellHl.xyz) / _CellHl.w));
                    half p = (half)saturate(_CellHlP.x), rim = 0.0;
                    if (lit) rim = pow((half)1.0 - saturate(abs(dot(n, v))), lerp((half)2.4, (half)1.2, p));
                    col = lerp(col, glowCol * (half)(lit ? 0.8 : 0.95) + col * (half)0.22, g * ((half)0.62 + (half)0.3 * p));
                    col += glowCol * (rim * g * ((half)0.9 + (half)1.1 * p));
                    hlA = g * ((half)0.35 + (half)0.65 * rim + (half)0.4 * p);
                }
                if (_Over.a > 0.0)
                {
                    // the overlay as it was blended over this surface in its own pass: unlit, with its own glow
                    half4 ov = (half4)SAMPLE_TEXTURE2D(_Tex2, sampler_Tex2, i.uvl.xy * _Tex2ST.xy + _Tex2ST.zw);
                    half3 oc = ov.rgb * (half3)_Over.rgb;
                    oc = lerp(oc, glowCol + oc * (half)0.35, (half)saturate(_OverGlow) * (half)0.5);
                    col = lerp(col, oc, saturate(ov.a * (half)_Over.a));
                }
                half alpha = saturate(base.a * ((half)1.0 + (half)1.6 * hlA));   // (a translucent thing that is lit stands out of its own veil; a fading level stays faded)
                if (_Flags2.w > 0.5)
                {
                    // A highlight bubble: a translucent shell with a bright rim, a real 3D sphere (never a circle turned to the eye).
                    half rim = (half)1.0 - saturate(abs(dot(n, v)));
                    alpha = base.a * ((half)0.07 + (half)0.93 * rim * rim * rim);
                    col = base.rgb * ((half)0.7 + (half)0.6 * rim);
                }
                return half4(col, alpha * (half)regionFade);
            }
            ENDHLSL
        }
    }
}
