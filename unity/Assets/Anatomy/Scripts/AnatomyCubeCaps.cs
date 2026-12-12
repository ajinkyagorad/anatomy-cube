using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// FILLED CUTS (round 4, owner: "closed meshes ... you should rather want to fill that mesh ...
    /// looking at it like a mesh just makes it a bit hollow ... have that closed mesh option").
    ///
    /// HOLLOW (the default, as before): the lens cuts every surface open and you look into each
    /// structure like a shell. FILLED: where the lens cuts a CLOSED structure, its cross-section is
    /// drawn as a solid face on the lens surface, like a real anatomical section; an artery inside a
    /// cut muscle shows as its own section within the muscle's, not as a tube seen through a shell.
    ///
    /// How, per flat lens face (all lens shapes except the sphere):
    ///  1. every triangle of the shown tissue that crosses the face's plane gives one segment,
    ///     oriented by the triangle's outward normal so the inside of the structure lies on its left;
    ///  2. segments are chained into loops per structure; a loop that does not close (an open
    ///     mesh, or a section reaching past the chunks looked at) is left hollow;
    ///  3. outer loops and their holes (a vertebra round the spinal canal) are triangulated by ear
    ///     clipping, clipped to the face, and lifted a fraction of a millimetre off the lens surface,
    ///     smaller sections higher, so a structure inside another always shows on top.
    /// This runs on a worker thread when the lens stops moving relative to the body (caps are in
    /// body space, so carrying or turning the body keeps them), and the result is one small mesh per
    /// system, drawn with the no-clip material. Nothing is done while the lens moves through the body.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public bool FilledCuts { get; private set; }
        public int CapTriangles { get; private set; }
        public int CapLoops { get; private set; }
        public int CapOpenChains { get; private set; }
        public float CapMs { get; private set; }
        public bool CapsReady => m_CapValid;

        readonly Mesh[] m_CapMeshes = new Mesh[8];
        Task<CapResult> m_CapTask;
        Matrix4x4 m_CapKey, m_CapAsked;
        int m_CapKeyMask = -1, m_CapAskedMask = -1;
        bool m_CapKeyParts, m_CapAskedParts;
        bool m_CapValid; float m_CapStill;
        Vector3 m_CapMin, m_CapExt;

        public void SetFilledCuts(bool on)
        {
            FilledCuts = on; m_CapValid = false; m_CapKeyMask = -1;
            if (on && LensShape == Shape.Sphere) Notify("FILLED CUTS need flat lens faces: pick BOX, SLICE or another solid", true);
            else if (on && SeeThrough[EffectiveStyle]) Notify("FILLED CUTS show with solid styles (not " + StyleNames[EffectiveStyle] + ")", true);
            else Notify(on ? "CUTS FILLED: closed structures are solid where the lens cuts them" : "CUTS HOLLOW: you look into each cut structure", false);
        }

        sealed class CapJob
        {
            public Matrix4x4 BodyToLens, LensToBody;
            public Vector4[] Planes;
            public float LensMetres, BodyScale;
            public Vector3 CapMin, CapExt;
            public readonly List<(int system, byte[] bytes, Chunk chunk)> Chunks = new List<(int, byte[], Chunk)>();
            public byte[] Cat; public int Cats;   // tissue categories: a structure whose category is off has no cap
        }

        sealed class CapResult
        {
            public readonly List<byte>[] Verts = new List<byte>[8];
            public readonly List<int>[] Index = new List<int>[8];
            public int Loops, Open, Tris, Chunks; public float Ms;
        }

        /// <summary>Per frame (lens view only): restart the job when the lens settles, draw the caps when they match.</summary>
        void UpdateCaps(float dt, Matrix4x4 body2world)
        {
            bool want = FilledCuts && LensShape != Shape.Sphere && !SeeThrough[EffectiveStyle] && CurrentPoly != null;
            if (!want) { m_CapValid = false; return; }
            var key = m_Cube.worldToLocalMatrix * BodyT.localToWorldMatrix;
            int mask = (TissueCats * 31) ^ ((int)LensShape << 24) ^ (m_SliceAxis << 28);
            if (PartsActive != m_CapKeyParts || mask != m_CapKeyMask || !Near(key, m_CapKey)) { m_CapKeyParts = PartsActive; m_CapKey = key; m_CapKeyMask = mask; m_CapStill = 0f; m_CapValid = false; }
            else m_CapStill += dt;

            if (m_CapTask != null && m_CapTask.IsCompleted)
            {
                var r = m_CapTask.IsFaulted ? null : m_CapTask.Result;
                if (m_CapTask.IsFaulted) Debug.LogWarning("[CubeCaps] " + m_CapTask.Exception?.GetBaseException().Message);
                m_CapTask = null;
                if (r != null && m_CapAskedParts == PartsActive && m_CapAskedMask == m_CapKeyMask && Near(m_CapAsked, m_CapKey)) { ApplyCaps(r); m_CapValid = true; }
            }
            if (!m_CapValid && m_CapTask == null && m_CapStill >= 0.12f) StartCaps(key, mask);
            if (!m_CapValid) return;
            var tris = 0;
            for (int s = 0; s < (PartsActive ? 1 : m_Systems.Count) && s < 8; s++)
            {
                if (m_CapMeshes[s] == null || m_CapMeshes[s].vertexCount == 0) continue;
                var rp = new RenderParams(PartsActive ? m_PartsLens.Fast : m_Systems[s].Fast) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer };
                if (PartsActive) rp.matProps = m_PartsProps;
                Graphics.RenderMesh(rp, m_CapMeshes[s], 0, body2world * Matrix4x4.TRS(m_CapMin, Quaternion.identity, m_CapExt));
                tris += (int)m_CapMeshes[s].GetIndexCount(0) / 3; m_Draws++;
            }
            m_SubmittedTris += tris;
        }

        static bool Near(Matrix4x4 a, Matrix4x4 b)
        {
            for (int i = 0; i < 16; i++) if (Mathf.Abs(a[i] - b[i]) > 2e-4f) return false;
            return true;
        }

        void StartCaps(Matrix4x4 bodyToLens, int mask)
        {
            var poly = CurrentPoly;
            var job = new CapJob
            {
                BodyToLens = bodyToLens, LensToBody = bodyToLens.inverse, Planes = poly.Planes, LensMetres = m_Size, BodyScale = BodyScale,
                CapMin = m_BodyMin - Vector3.one * 0.1f, CapExt = (m_BodyMax - m_BodyMin) + Vector3.one * 0.2f,
            };
            m_CapMin = job.CapMin; m_CapExt = job.CapExt;
            // Chunks touching the lens, plus a margin so a section reaching a little past the lens still closes.
            var body = BodyT; Vector3 half = LensHalf;
            Vector3 bmin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), bmax = -bmin;
            for (int i = 0; i < 8; i++)
            {
                var p = body.InverseTransformPoint(m_Cube.TransformPoint(Vector3.Scale(new Vector3((i & 1) * 2 - 1, ((i >> 1) & 1) * 2 - 1, ((i >> 2) & 1) * 2 - 1), half)));
                bmin = Vector3.Min(bmin, p); bmax = Vector3.Max(bmax, p);
            }
            float margin = 0.003f;   // only what the lens touches: sections are closed along the face's edge
            bmin -= Vector3.one * margin; bmax += Vector3.one * margin;
            int tissue = LensMask;
            for (int s = 0; s < (PartsActive ? 1 : m_Systems.Count) && s < 8; s++)
            {
                if (!PartsActive && (tissue & (1 << s)) == 0) continue;
                var sd = PartsActive ? m_PartsLens : m_Systems[s];
                for (int i = 0; i < sd.Chunks.Length; i++)
                {
                    var c = sd.Chunks[i];
                    if (c.Min.x > bmax.x || c.Max.x < bmin.x || c.Min.y > bmax.y || c.Max.y < bmin.y || c.Min.z > bmax.z || c.Max.z < bmin.z) continue;
                    job.Chunks.Add((s, sd.Bytes, c));
                }
            }
            job.Cat = PartsActive ? m_PartsCats : m_Cat; job.Cats = TissueCats;
            m_CapAskedParts = PartsActive;
            m_CapAsked = bodyToLens; m_CapAskedMask = mask;
            m_CapTask = Task.Run(() => ComputeCaps(job));
        }

        void ApplyCaps(CapResult r)
        {
            CapLoops = r.Loops; CapOpenChains = r.Open; CapTriangles = r.Tris; CapMs = r.Ms;
            for (int s = 0; s < 8; s++)
            {
                if (m_CapMeshes[s] == null) m_CapMeshes[s] = new Mesh { name = "Caps " + s, indexFormat = IndexFormat.UInt32 };
                var m = m_CapMeshes[s]; m.Clear();
                var v = r.Verts[s]; var ix = r.Index[s];
                if (v == null || v.Count == 0) continue;
                int n = v.Count / Stride;
                m.SetVertexBufferParams(n, Layout);
                m.SetVertexBufferData(v, 0, 0, v.Count, 0, MeshUpdateFlags.DontRecalculateBounds);
                m.SetIndexBufferParams(ix.Count, IndexFormat.UInt32);
                m.SetIndexBufferData(ix, 0, 0, ix.Count, MeshUpdateFlags.DontRecalculateBounds);
                m.subMeshCount = 1; m.SetSubMesh(0, new SubMeshDescriptor(0, ix.Count), MeshUpdateFlags.DontRecalculateBounds);
                m.bounds = new Bounds(Vector3.one * 0.5f, Vector3.one);
            }
            Debug.Log($"[CubeCaps] {CapLoops} closed sections ({CapOpenChains} open chains left hollow), {CapTriangles} triangles, {r.Chunks} chunks cut, {CapMs:F1} ms");
        }

        // ---- the worker (no Unity objects below this line) ---------------------------------------

        struct Seg { public int A, B, Id, Sys; }

        static CapResult ComputeCaps(CapJob job)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var res = new CapResult();
            for (int s = 0; s < 8; s++) { res.Verts[s] = new List<byte>(); res.Index[s] = new List<int>(); }
            var planes = job.Planes;
            int np = planes.Length;
            // Faces: plane k, side +1 / -1. Per face: a 2D basis (u, w), the face polygon (CCW in u, w),
            // the points (2D, plus the perimeter parameter for points ON the face's edge) and segments.
            int faces = np * 2;
            var U = new Vector3[faces]; var Wb = new Vector3[faces]; var Fn = new Vector3[faces]; var faceH = new float[faces];
            var poly2 = new List<Vector2>[faces];
            var pts = new List<Vector2>[faces]; var pts3 = new List<Vector3>[faces]; var perim = new List<float>[faces];
            var segs = new List<Seg>[faces]; var grid = new Dictionary<long, int>[faces];
            for (int f = 0; f < faces; f++)
            {
                int k = f / 2; float sgn = f % 2 == 0 ? 1f : -1f;
                var F = new Vector3(planes[k].x, planes[k].y, planes[k].z) * sgn; Fn[f] = F; faceH[f] = planes[k].w;
                U[f] = Vector3.Cross(F, Mathf.Abs(F.y) < 0.9f ? Vector3.up : Vector3.right).normalized; Wb[f] = Vector3.Cross(F, U[f]);
                // The face: a big square on the plane, clipped by every other plane pair.
                Vector3 c0 = F * planes[k].w; float big = 4f;
                var sq = new List<Vector3> { c0 + (-U[f] - Wb[f]) * big, c0 + (U[f] - Wb[f]) * big, c0 + (U[f] + Wb[f]) * big, c0 + (-U[f] + Wb[f]) * big };
                var fc = ClipToFace(sq, planes, k, 0f);
                var p2 = new List<Vector2>(); foreach (var q in fc) p2.Add(new Vector2(Vector3.Dot(q, U[f]), Vector3.Dot(q, Wb[f])));
                if (SignedArea(p2) < 0f) p2.Reverse();
                poly2[f] = p2;
                pts[f] = new List<Vector2>(); pts3[f] = new List<Vector3>(); perim[f] = new List<float>(); segs[f] = new List<Seg>(); grid[f] = new Dictionary<long, int>();
            }
            float cell = 2e-5f / Mathf.Max(job.LensMetres, 1e-3f);   // 20 micrometres, in lens units

            // Merge interior points within 1.5 cells (30 um): shared edges agree exactly, and a structure
            // split across chunks differs by the chunks' 16-bit quantisation.
            int PointId(int f, Vector3 l)
            {
                long Key(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
                int cx = Mathf.RoundToInt(l.x / cell), cy = Mathf.RoundToInt(l.y / cell), cz = Mathf.RoundToInt(l.z / cell);
                var g = grid[f];
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                    if (g.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out int id) && (pts3[f][id] - l).sqrMagnitude < cell * cell * 2.25f) return id;
                int nid = pts3[f].Count; pts3[f].Add(l); pts[f].Add(new Vector2(Vector3.Dot(l, U[f]), Vector3.Dot(l, Wb[f]))); perim[f].Add(-1f);
                g[Key(cx, cy, cz)] = nid;
                return nid;
            }
            int EdgePoint(int f, Vector2 q, float s)
            {
                int nid = pts[f].Count; pts[f].Add(q); pts3[f].Add(Vector3.zero); perim[f].Add(s);
                return nid;
            }

            var lp = new Vector3[0]; var ids = new int[0];
            var dist = new float[np][];
            int looked = 0;
            foreach (var (sys, bytes, c) in job.Chunks)
            {
                // Skip a chunk no lens face plane passes through (wholly inside the lens, or beside it).
                bool any = false;
                for (int k = 0; k < np && !any; k++)
                {
                    float lo = float.MaxValue, hi = float.MinValue;
                    for (int q = 0; q < 8; q++)
                    {
                        var l = job.BodyToLens.MultiplyPoint3x4(new Vector3((q & 1) == 0 ? c.Min.x : c.Max.x, (q & 2) == 0 ? c.Min.y : c.Max.y, (q & 4) == 0 ? c.Min.z : c.Max.z));
                        float dd = l.x * planes[k].x + l.y * planes[k].y + l.z * planes[k].z;
                        lo = Mathf.Min(lo, dd); hi = Mathf.Max(hi, dd);
                    }
                    any = (lo <= planes[k].w && hi >= planes[k].w) || (lo <= -planes[k].w && hi >= -planes[k].w);
                }
                if (!any) continue;
                looked++;
                if (lp.Length < c.Verts) { lp = new Vector3[c.Verts]; ids = new int[c.Verts]; }
                for (int k = 0; k < np; k++) if (dist[k] == null || dist[k].Length < c.Verts) dist[k] = new float[Math.Max(c.Verts, 1024)];
                Vector3 ext = c.Max - c.Min;
                for (int v = 0; v < c.Verts; v++)
                {
                    int o = (int)c.VertOff + v * Stride;
                    var b = new Vector3(c.Min.x + BitConverter.ToUInt16(bytes, o) / 65535f * ext.x, c.Min.y + BitConverter.ToUInt16(bytes, o + 2) / 65535f * ext.y,
                                        c.Min.z + BitConverter.ToUInt16(bytes, o + 4) / 65535f * ext.z);
                    ids[v] = BitConverter.ToUInt16(bytes, o + 6);
                    var l = job.BodyToLens.MultiplyPoint3x4(b); lp[v] = l;
                    for (int k = 0; k < np; k++) dist[k][v] = l.x * planes[k].x + l.y * planes[k].y + l.z * planes[k].z;
                }
                for (int t = 0; t < c.Tris; t++)
                {
                    int io = (int)c.IdxOff + t * 6;
                    int a = BitConverter.ToUInt16(bytes, io), b = BitConverter.ToUInt16(bytes, io + 2), cc = BitConverter.ToUInt16(bytes, io + 4);
                    if (job.Cat != null && ids[a] < job.Cat.Length && (job.Cats & (1 << job.Cat[ids[a]])) == 0) continue;
                    for (int k = 0; k < np; k++)
                    {
                        float h = planes[k].w; var dk = dist[k];
                        for (int sg = 0; sg < 2; sg++)
                        {
                            float sgn = sg == 0 ? 1f : -1f;
                            float da = sgn * dk[a] - h, db = sgn * dk[b] - h, dc = sgn * dk[cc] - h;
                            bool pa = da >= 0f, pb = db >= 0f, pc = dc >= 0f;
                            if (pa == pb && pb == pc) continue;
                            int f = k * 2 + sg;
                            Span2(a, b, da, db, pa != pb, out var l1, out bool e1);
                            Span2(b, cc, db, dc, pb != pc, out var l2, out bool e2);
                            Span2(cc, a, dc, da, pc != pa, out var l3, out bool e3);
                            Vector3 P, Q;
                            if (e1 && e2) { P = l1; Q = l2; } else if (e2 && e3) { P = l2; Q = l3; } else { P = l3; Q = l1; }
                            if ((P - Q).sqrMagnitude < cell * cell) continue;
                            var no = Vector3.Cross(lp[b] - lp[a], lp[cc] - lp[a]);
                            // Inside of the structure on the LEFT (Cross(F, e)) of the segment.
                            if (Vector3.Dot(Vector3.Cross(Fn[f], Q - P), no) > 0f) { var tq = P; P = Q; Q = tq; }
                            // Keep only what lies on the face: clipped ends are on its edge (perimeter parameter).
                            var P2 = new Vector2(Vector3.Dot(P, U[f]), Vector3.Dot(P, Wb[f])); var Q2 = new Vector2(Vector3.Dot(Q, U[f]), Vector3.Dot(Q, Wb[f]));
                            if (!ClipSegment(poly2[f], P2, Q2, out float t0, out float t1, out float s0, out float s1)) continue;
                            int ia = t0 > 0f ? EdgePoint(f, Vector2.Lerp(P2, Q2, t0), s0) : PointId(f, P);
                            int ib = t1 < 1f ? EdgePoint(f, Vector2.Lerp(P2, Q2, t1), s1) : PointId(f, Q);
                            if (ia != ib) segs[f].Add(new Seg { A = ia, B = ib, Id = ids[a], Sys = sys });
                        }
                    }
                }

                void Span2(int i, int j, float di, float dj, bool cross, out Vector3 l, out bool ok)
                {
                    ok = cross; l = default;
                    if (!cross) return;
                    if (j < i) { var ti = i; i = j; j = ti; var td = di; di = dj; dj = td; }
                    float t = di / (di - dj);
                    l = lp[i] + (lp[j] - lp[i]) * t;
                }
            }

            // Per face and structure: closed loops inside the face, plus chains that enter and leave it,
            // closed by walking along the face's edge counter-clockwise (the inside stays on the left).
            float lift0 = 2e-4f / Mathf.Max(job.LensMetres, 1e-3f), liftSpan = 6e-4f / Mathf.Max(job.LensMetres, 1e-3f);
            for (int f = 0; f < faces; f++)
            {
                if (segs[f].Count == 0) continue;
                var P2f = poly2[f]; int E = P2f.Count; if (E < 3) continue;
                var byId = new Dictionary<int, List<Seg>>();
                foreach (var sg in segs[f]) { if (!byId.TryGetValue(sg.Id, out var l)) byId[sg.Id] = l = new List<Seg>(); l.Add(sg); }
                var polys = new List<(int id, int sys, List<Vector2> loop, float area)>();
                foreach (var kv in byId)
                {
                    var next = new Dictionary<int, int>(); bool dup = false;
                    foreach (var sg in kv.Value) { if (next.ContainsKey(sg.A)) dup = true; next[sg.A] = sg.B; }
                    if (dup) { res.Open++; continue; }
                    var used = new HashSet<int>();
                    var chains = new List<(float s0, float s1, List<Vector2> pts)>();
                    // Chains from the face's edge back to it.
                    foreach (var sg in kv.Value)
                    {
                        if (perim[f][sg.A] < 0f || used.Contains(sg.A)) continue;
                        var chain = new List<Vector2>(); int cur = sg.A; bool ok = false;
                        for (int guard = 0; guard < 200000; guard++)
                        {
                            if (!used.Add(cur)) break;
                            chain.Add(pts[f][cur]);
                            if (!next.TryGetValue(cur, out int nx)) { ok = perim[f][cur] >= 0f && chain.Count > 1; break; }
                            cur = nx;
                        }
                        if (ok) chains.Add((perim[f][sg.A], perim[f][cur], chain)); else res.Open++;
                    }
                    // Loops wholly inside the face.
                    foreach (var sg in kv.Value)
                    {
                        if (used.Contains(sg.A)) continue;
                        var loop = new List<Vector2>(); int cur = sg.A, start = sg.A; bool closed = false;
                        for (int guard = 0; guard < 200000; guard++)
                        {
                            if (!used.Add(cur)) { closed = cur == start; break; }
                            loop.Add(pts[f][cur]);
                            if (!next.TryGetValue(cur, out cur)) break;
                        }
                        if (closed && loop.Count >= 3) polys.Add((kv.Key, kv.Value[0].Sys, loop, SignedArea(loop)));
                        else res.Open++;
                    }
                    // Join the edge chains along the face's edge.
                    var done = new bool[chains.Count];
                    for (int c0 = 0; c0 < chains.Count; c0++)
                    {
                        if (done[c0]) continue;
                        var loop = new List<Vector2>(); int cur = c0; bool closed = false;
                        for (int guard = 0; guard < chains.Count + 1; guard++)
                        {
                            done[cur] = true; loop.AddRange(chains[cur].pts);
                            float se = chains[cur].s1;
                            // The next chain start counter-clockwise from here (the inside stays on the left).
                            int best = -1; float bestD = float.MaxValue;
                            for (int j = 0; j < chains.Count; j++)
                            {
                                if (done[j] && j != c0) continue;
                                float d = Mathf.Repeat(chains[j].s0 - se, E); if (d < 1e-6f) d += E * (j == c0 ? 0f : 0f);
                                if (d < bestD) { bestD = d; best = j; }
                            }
                            if (best < 0) break;
                            // The face's corners passed on the way.
                            float sTo = se + bestD;
                            for (int corner = Mathf.FloorToInt(se) + 1; corner <= sTo; corner++) loop.Add(P2f[corner % E]);
                            if (best == c0) { closed = true; break; }
                            cur = best;
                        }
                        if (closed && loop.Count >= 3) polys.Add((kv.Key, kv.Value[0].Sys, loop, SignedArea(loop)));
                        else res.Open++;
                    }
                }
                // Smaller sections sit higher, so the innermost structure shows on top.
                var outers = polys.FindAll(p => p.area > 0f);
                outers.Sort((a, b) => b.area.CompareTo(a.area));
                int k2 = f / 2; var F2 = Fn[f]; var u = U[f]; var w = Wb[f];
                for (int oi = 0; oi < outers.Count; oi++)
                {
                    var (id, sys, outer2, area) = outers[oi];
                    var holes = new List<List<Vector2>>();
                    foreach (var p in polys)
                        if (p.id == id && p.area < 0f && Inside(p.loop[0], outer2)) holes.Add(p.loop);
                    var poly = holes.Count > 0 ? Bridge(outer2, holes) : outer2;
                    var tri = EarClip(poly);
                    if (tri == null) { res.Open++; continue; }
                    res.Loops++;
                    // The face is dot(l, F) = h; the cap sits just outside it (lens units).
                    float d = faceH[f] + lift0 + liftSpan * (outers.Count > 1 ? oi / (float)(outers.Count - 1) : 1f);
                    Vector3 Lift(Vector2 q) => u * q.x + w * q.y + F2 * d;
                    var nb = job.LensToBody.MultiplyVector(F2).normalized;
                    var vs = res.Verts[sys]; var ix = res.Index[sys];
                    for (int t = 0; t + 2 < tri.Count; t += 3)
                    {
                        var clip = ClipToFace(new List<Vector3> { Lift(poly[tri[t]]), Lift(poly[tri[t + 1]]), Lift(poly[tri[t + 2]]) }, planes, k2, 1e-5f);
                        if (clip.Count < 3) continue;
                        int baseV = vs.Count / Stride;
                        foreach (var lpnt in clip) Emit(vs, job.LensToBody.MultiplyPoint3x4(lpnt), nb, id, job.CapMin, job.CapExt);
                        for (int i = 1; i + 1 < clip.Count; i++) { ix.Add(baseV); ix.Add(baseV + i); ix.Add(baseV + i + 1); res.Tris++; }
                    }
                }
            }
            res.Ms = (float)sw.Elapsed.TotalMilliseconds;
            res.Chunks = looked;
            return res;
        }

        static float SignedArea(List<Vector2> p)
        {
            float a = 0f;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) a += p[j].x * p[i].y - p[i].x * p[j].y;
            return a * 0.5f;
        }

        /// <summary>
        /// Cyrus-Beck: the part of segment P-Q inside a convex CCW polygon, as t0..t1, with the perimeter
        /// parameter (edge index + fraction along it) of a clipped end. False when nothing is inside.
        /// </summary>
        static bool ClipSegment(List<Vector2> poly, Vector2 P, Vector2 Q, out float t0, out float t1, out float s0, out float s1)
        {
            t0 = 0f; t1 = 1f; s0 = s1 = -1f; int e0 = -1, e1 = -1;
            Vector2 d = Q - P;
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Count], ed = b - a;
                Vector2 n = new Vector2(-ed.y, ed.x);           // inward for CCW
                float num = Vector2.Dot(n, P - a), den = Vector2.Dot(n, d);
                if (Mathf.Abs(den) < 1e-12f) { if (num < 0f) return false; continue; }
                float t = -num / den;
                if (den > 0f) { if (t > t0) { t0 = t; e0 = i; } }   // entering
                else { if (t < t1) { t1 = t; e1 = i; } }             // leaving
                if (t0 > t1) return false;
            }
            if (e0 >= 0 && t0 > 0f) s0 = EdgeParam(poly, e0, Vector2.Lerp(P, Q, t0)); else t0 = 0f;
            if (e1 >= 0 && t1 < 1f) s1 = EdgeParam(poly, e1, Vector2.Lerp(P, Q, t1)); else t1 = 1f;
            return t1 - t0 > 1e-6f;
        }

        static float EdgeParam(List<Vector2> poly, int e, Vector2 x)
        {
            Vector2 a = poly[e], b = poly[(e + 1) % poly.Count];
            return e + Mathf.Clamp01(Vector2.Distance(a, x) / Mathf.Max(Vector2.Distance(a, b), 1e-9f));
        }

        static List<Vector2> To2D(List<int> loop, List<Vector3> pts, Vector3 u, Vector3 w)
        {
            var r = new List<Vector2>(loop.Count);
            foreach (int i in loop) r.Add(new Vector2(Vector3.Dot(pts[i], u), Vector3.Dot(pts[i], w)));
            return r;
        }

        static void Emit(List<byte> vs, Vector3 body, Vector3 n, int id, Vector3 min, Vector3 ext)
        {
            for (int a = 0; a < 3; a++)
            {
                ushort q = (ushort)Mathf.Clamp(Mathf.RoundToInt((body[a] - min[a]) / ext[a] * 65535f), 0, 65535);
                vs.Add((byte)q); vs.Add((byte)(q >> 8));
            }
            vs.Add((byte)id); vs.Add((byte)(id >> 8));
            vs.Add((byte)(sbyte)Mathf.Clamp(Mathf.RoundToInt(n.x * 127f), -127, 127));
            vs.Add((byte)(sbyte)Mathf.Clamp(Mathf.RoundToInt(n.y * 127f), -127, 127));
            vs.Add((byte)(sbyte)Mathf.Clamp(Mathf.RoundToInt(n.z * 127f), -127, 127));
            vs.Add(127);   // normal.w = 1: a cap face (the shader draws it as a cut)
        }

        /// <summary>Sutherland-Hodgman against the lens's other plane pairs: keep the part on this face.</summary>
        static List<Vector3> ClipToFace(List<Vector3> poly, Vector4[] planes, int skip, float eps)
        {
            for (int k = 0; k < planes.Length && poly.Count >= 3; k++)
            {
                if (k == skip) continue;
                var n = new Vector3(planes[k].x, planes[k].y, planes[k].z);
                for (int sg = -1; sg <= 1 && poly.Count >= 3; sg += 2)
                {
                    var outp = new List<Vector3>(poly.Count + 2);
                    for (int i = 0; i < poly.Count; i++)
                    {
                        var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                        float da = sg * Vector3.Dot(a, n) - planes[k].w - eps, db = sg * Vector3.Dot(b, n) - planes[k].w - eps;
                        if (da <= 0f) outp.Add(a);
                        if ((da <= 0f) != (db <= 0f)) outp.Add(a + (b - a) * (da / (da - db)));
                    }
                    poly = outp;
                }
            }
            return poly;
        }

        static bool Inside(Vector2 p, List<Vector2> poly)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i].y > p.y) != (poly[j].y > p.y) && p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x) c = !c;
            return c;
        }

        static float Cross2(Vector2 a, Vector2 b, Vector2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

        static bool SegCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float d1 = Cross2(c, d, a), d2 = Cross2(c, d, b), d3 = Cross2(a, b, c), d4 = Cross2(a, b, d);
            return ((d1 > 0) != (d2 > 0)) && ((d3 > 0) != (d4 > 0));
        }

        /// <summary>Join each hole (clockwise) to the outer loop (counter-clockwise) by a visible bridge.</summary>
        static List<Vector2> Bridge(List<Vector2> outer, List<List<Vector2>> holes)
        {
            var poly = new List<Vector2>(outer);
            holes.Sort((a, b) => MaxX(b).CompareTo(MaxX(a)));
            foreach (var hole in holes)
            {
                int hm = 0; for (int i = 1; i < hole.Count; i++) if (hole[i].x > hole[hm].x) hm = i;
                var M = hole[hm];
                int best = -1; float bestD = float.MaxValue;
                for (int i = 0; i < poly.Count; i++)
                {
                    float dd = (poly[i] - M).sqrMagnitude;
                    if (dd >= bestD) continue;
                    bool blocked = false;
                    for (int j = 0; j < poly.Count && !blocked; j++)
                    {
                        int j2 = (j + 1) % poly.Count; if (j == i || j2 == i) continue;
                        blocked = SegCross(M, poly[i], poly[j], poly[j2]);
                    }
                    foreach (var other in holes)
                        for (int j = 0; j < other.Count && !blocked; j++)
                        {
                            int j2 = (j + 1) % other.Count; if (other == hole && (j == hm || j2 == hm)) continue;
                            blocked = SegCross(M, poly[i], other[j], other[j2]);
                        }
                    if (!blocked) { best = i; bestD = dd; }
                }
                if (best < 0) continue;   // no clear bridge: the hole stays filled (rare)
                var merged = new List<Vector2>(poly.Count + hole.Count + 2);
                for (int i = 0; i <= best; i++) merged.Add(poly[i]);
                for (int i = 0; i <= hole.Count; i++) merged.Add(hole[(hm + i) % hole.Count]);
                merged.Add(poly[best]);
                for (int i = best + 1; i < poly.Count; i++) merged.Add(poly[i]);
                poly = merged;
            }
            return poly;
        }

        static float MaxX(List<Vector2> l) { float m = float.MinValue; foreach (var p in l) m = Mathf.Max(m, p.x); return m; }

        /// <summary>Ear clipping of a counter-clockwise polygon (bridged holes allowed). Null if it degenerates.</summary>
        static List<int> EarClip(List<Vector2> poly)
        {
            int n = poly.Count;
            if (n < 3) return null;
            var idx = new List<int>(n); for (int i = 0; i < n; i++) idx.Add(i);
            var tris = new List<int>((n - 2) * 3);
            int guard = 0;
            while (idx.Count > 3 && guard++ < n * n + 100)
            {
                bool cut = false;
                for (int i = 0; i < idx.Count; i++)
                {
                    int ip = idx[(i + idx.Count - 1) % idx.Count], ic = idx[i], inx = idx[(i + 1) % idx.Count];
                    Vector2 a = poly[ip], b = poly[ic], c = poly[inx];
                    if (Cross2(a, b, c) <= 1e-12f) continue;   // reflex or flat
                    bool empty = true;
                    for (int j = 0; j < idx.Count && empty; j++)
                    {
                        int q = idx[j]; if (q == ip || q == ic || q == inx) continue;
                        var p = poly[q];
                        if (p == a || p == b || p == c) continue;   // the bridge's repeated vertices
                        if (Cross2(a, b, p) >= 0 && Cross2(b, c, p) >= 0 && Cross2(c, a, p) >= 0) empty = false;
                    }
                    if (!empty) continue;
                    tris.Add(ip); tris.Add(ic); tris.Add(inx);
                    idx.RemoveAt(i); cut = true; break;
                }
                if (!cut)
                {
                    // Degenerate (self-touching) remainder: drop the flattest vertex and go on.
                    int worst = 0; float wa = float.MaxValue;
                    for (int i = 0; i < idx.Count; i++)
                    {
                        float ar = Mathf.Abs(Cross2(poly[idx[(i + idx.Count - 1) % idx.Count]], poly[idx[i]], poly[idx[(i + 1) % idx.Count]]));
                        if (ar < wa) { wa = ar; worst = i; }
                    }
                    idx.RemoveAt(worst);
                }
            }
            if (idx.Count == 3 && Cross2(poly[idx[0]], poly[idx[1]], poly[idx[2]]) > 0) { tris.Add(idx[0]); tris.Add(idx[1]); tris.Add(idx[2]); }
            return tris.Count > 0 ? tris : null;
        }
    }
}
