using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// CELLULAR batch L2 (anatomycell, 16 Nov 2026; data/films-port/PERF.md, SCHEMA.md "ADDITION (batch L2)"): cost variants of
    /// the films read from data. Nothing shown changes position, size or count: lighter meshes keep only points of the page's own
    /// surface and are used only where their largest deviation is under half a Quest 3 pixel; chunks only leave out what cannot
    /// reach into the view. Five parts, each with its own switch (AnatomyCubeSection.CellL2*):
    ///  1. load meshes-perf.bin / meshes-gen-perf.bin (CellularFilm.LoadL2, at load);
    ///  2. lodN by the box's real size (useWhenBoxAboveM);
    ///  3. chunks: only the triangle ranges / instance groups that can reach into the view region. Default: each chunk's own box
    ///     tested against the view region every frame (exact for any zoom, turn or seek). Mode 2: the film's per-sentence span
    ///     lists (perf.keys) while they are valid (not easing after a seek, no zoom out by hand, keys the spans were made for);
    ///  4. opaqueOk: an opacity-1 "transparent" material drawn opaque at full level alpha;
    ///  5. overlayOf: the overlay (fascicle outlines) drawn in its base's pass.
    /// Krebs is built by its own code (its draws are not the data's), so L2 does not apply to it.
    /// </summary>
    public sealed partial class CellularFilm
    {
        /// <summary>Part 1: read the L2 files and fields at load (a film loaded with it off has no L2 at all).</summary>
        public static bool LoadL2 = true;
        /// <summary>A chunked mesh is also kept as one small mesh per chunk and one per group of 8 chunks (films v0.2.55: four
        /// submeshes re-pointed every frame into the shared index buffer were "undefined behaviour" in Unity's own words, and drew
        /// the wrong ranges in the whole-app run). Up to PerfMaxPieces of them are drawn instead of the whole mesh.</summary>
        public const int PerfGroup = 8, PerfMaxPieces = 8, PerfPiecesFrom = 2000;

        public sealed class PerfVariant
        {
            public string Name; public Mesh Mesh; public double AboveM = -1;   // -1: the base (no box threshold)
            public int[] First, Count;          // per chunk: first triangle and triangles (null: no chunks)
            public bool NeedsMerge;             // a per-instance mesh of a draw the app merges
            public Mesh[] ChunkMesh, GroupMesh;  // the same triangles, chunk by chunk and 8 chunks at a time (null: draw the whole)
            public int[] GroupTris;

            /// <summary>The pieces cut before (a packed bundle's mesh is prepared after the cut: PrepBundles cuts them again).</summary>
            public void DestroyPieces()
            {
                if (ChunkMesh != null) foreach (var m in ChunkMesh) if (m != null) UnityEngine.Object.Destroy(m);
                if (GroupMesh != null) foreach (var m in GroupMesh) if (m != null) UnityEngine.Object.Destroy(m);
                ChunkMesh = GroupMesh = null;
            }

            /// <summary>Cuts the mesh into its chunks and groups of chunks (vertices copied, triangle order kept).</summary>
            public void BuildPieces()
            {
                ChunkMesh = GroupMesh = null;
                if (First == null || Mesh == null || Mesh.GetIndexCount(0) / 3 < PerfPiecesFrom) return;
                var v = Mesh.vertices; var n = Mesh.normals; var uv = Mesh.uv; var c = Mesh.colors32; var t = Mesh.GetTriangles(0);
                // (a packed bundle's parts, AnatomyCubeCellularBundle.cs: uv1, uv2 go with the vertices)
                var b1 = new List<Vector4>(); var b2 = new List<Vector4>(); Mesh.GetUVs(1, b1); Mesh.GetUVs(2, b2); bool bun = b1.Count == v.Length && b2.Count == v.Length;
                int nc = First.Length, ng = (nc + PerfGroup - 1) / PerfGroup;
                ChunkMesh = new Mesh[nc]; GroupMesh = new Mesh[ng]; GroupTris = new int[ng];
                var map = new int[v.Length];
                Mesh Piece(int f, int cnt, string nm)
                {
                    for (int i = 0; i < map.Length; i++) map[i] = -1;
                    var pv = new List<Vector3>(); var pn = new List<Vector3>(); var pu = new List<Vector2>(); var pc = new List<Color32>(); var pi = new int[cnt * 3];
                    var p1 = new List<Vector4>(); var p2 = new List<Vector4>();
                    for (int i = 0; i < cnt * 3; i++)
                    {
                        int s = t[f * 3 + i];
                        if (map[s] < 0) { map[s] = pv.Count; pv.Add(v[s]); if (n.Length == v.Length) pn.Add(n[s]); if (uv.Length == v.Length) pu.Add(uv[s]); if (c != null && c.Length == v.Length) pc.Add(c[s]); if (bun) { p1.Add(b1[s]); p2.Add(b2[s]); } }
                        pi[i] = map[s];
                    }
                    var m = new Mesh { name = Mesh.name + " " + nm, indexFormat = pv.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                    m.SetVertices(pv); if (pn.Count > 0) m.SetNormals(pn); if (pu.Count > 0) m.SetUVs(0, pu); if (pc.Count > 0) m.SetColors(pc); if (p1.Count > 0) { m.SetUVs(1, p1); m.SetUVs(2, p2); }
                    m.SetTriangles(pi, 0, true); m.UploadMeshData(true);   // (no CPU copy kept: these are only drawn)
                    return m;
                }
                for (int j = 0; j < nc; j++) ChunkMesh[j] = Count[j] > 0 ? Piece(First[j], Count[j], "chunk " + j) : null;
                for (int g = 0; g < ng; g++)
                {
                    int j0 = g * PerfGroup, j1 = Math.Min(nc, j0 + PerfGroup), f = First[j0], end = f;
                    bool contiguous = true; for (int j = j0; j < j1; j++) { if (First[j] != end) contiguous = false; end = First[j] + Count[j]; }
                    if (!contiguous) { GroupMesh = null; GroupTris = null; break; }
                    GroupTris[g] = end - f; GroupMesh[g] = end > f ? Piece(f, end - f, "chunks " + j0 + "-" + (j1 - 1)) : null;
                }
            }
        }

        public sealed class DrawPerf
        {
            public PerfVariant Base;            // the drawn mesh with chunk ranges (chunked, or merged in chunk order); null = d.Mesh as it is
            public PerfVariant ThinBase;        // Krebs: the half filler (d.Thin) cut along the same chunks
            public readonly List<PerfVariant> Lods = new List<PerfVariant>();   // largest threshold first
            public Vector3[] ChunkMin, ChunkMax; public int[][] ChunkInstances;
            public bool OpaqueOk, OverlayMerged; public int OverlayOf = -1, Overlay = -1; public Vector4 OverlayST = new Vector4(1, 1, 0, 0);
            public bool[] Vis; public readonly Mesh[] Draw = new Mesh[PerfMaxPieces]; public readonly int[] DrawTris = new int[PerfMaxPieces];
            public int Chunks => ChunkMin?.Length ?? 0;

            /// <summary>The instances in chunk order (and any no chunk names after them, as one more chunk that is always drawn).</summary>
            public int[] InstanceOrder(int n)
            {
                if (ChunkInstances == null) return null;
                var o = new List<int>(n); var seen = new bool[n];
                foreach (var c in ChunkInstances) foreach (int i in c) if (i >= 0 && i < n && !seen[i]) { seen[i] = true; o.Add(i); }
                int listed = o.Count; for (int i = 0; i < n; i++) if (!seen[i]) o.Add(i);
                if (o.Count > listed)
                {
                    // the rest: one more chunk, everywhere
                    Array.Resize(ref ChunkInstances, ChunkInstances.Length + 1); var rest = new int[o.Count - listed];
                    for (int i = 0; i < rest.Length; i++) rest[i] = o[listed + i];
                    ChunkInstances[ChunkInstances.Length - 1] = rest;
                    Array.Resize(ref ChunkMin, ChunkMin.Length + 1); Array.Resize(ref ChunkMax, ChunkMax.Length + 1);
                    ChunkMin[ChunkMin.Length - 1] = Vector3.one * -1e30f; ChunkMax[ChunkMax.Length - 1] = Vector3.one * 1e30f;
                }
                Vis = new bool[ChunkMin.Length];
                return o.ToArray();
            }

            /// <summary>MergeStatic merged the draw (instances in chunk order): the chunk ranges of the merged mesh, and the lighter
            /// per-instance meshes merged the same way.</summary>
            public void Merged(Mesh whole, Mesh perInstance, Func<Mesh, Mesh> merge)
            {
                if (ChunkInstances != null) Base = new PerfVariant { Name = "merged in chunk order", Mesh = whole };
                if (Base != null) { Ranges(Base, (int)(perInstance.GetIndexCount(0) / 3)); Base.BuildPieces(); }
                foreach (var v in Lods)
                {
                    if (!v.NeedsMerge) continue;
                    int tpi = (int)(v.Mesh.GetIndexCount(0) / 3);
                    v.Mesh = merge(v.Mesh); v.NeedsMerge = false;
                    if (ChunkInstances != null) { Ranges(v, tpi); v.BuildPieces(); }
                }
            }

            void Ranges(PerfVariant v, int trisPerInstance)
            {
                if (ChunkInstances == null) return;
                v.First = new int[ChunkInstances.Length]; v.Count = new int[ChunkInstances.Length]; int at = 0;
                for (int j = 0; j < ChunkInstances.Length; j++) { v.First[j] = at; v.Count[j] = ChunkInstances[j].Length * trisPerInstance; at += v.Count[j]; }
            }
        }

        /// <summary>Where the L2 data came from ("film.json", "perf.json" staged beside it, or "" none), and whether its span lists
        /// were made for the keys this film has (perf.json carries the keys they were made for).</summary>
        public string PerfSource = ""; public bool PerfKeysValid;
        /// <summary>perf.spanEnds (ship 3778c625): the lists were also sampled at both ends of every span. Mode 2 uses span lists
        /// only then: before it, a list could stop 0.5 % short and mark a level "off" while it faded in.</summary>
        public bool PerfSpanEnds;
        /// <summary>perf.keys per sentence: spans (u0, u1, per draw: null = all, empty = none, else chunk indices).</summary>
        public (float u0, float u1, int[][] draws)[][] PerfSpans;
        public int PerfDraws;

        static Mesh BakeUv(Mesh m, Vector2 rep, Vector2 off)
        {
            if (rep == Vector2.one && off == Vector2.zero) return m;
            var c = UnityEngine.Object.Instantiate(m); c.name = m.name + " (uv)"; var uv = c.uv;
            for (int i = 0; i < uv.Length; i++) uv[i] = Vector2.Scale(uv[i], rep) + off;
            c.uv = uv; return c;
        }

        static int[] TriRanges(object chunkTris, out int[] count)
        {
            count = null; var l = chunkTris as List<object>; if (l == null) return null;
            var first = new int[l.Count]; count = new int[l.Count];
            for (int j = 0; j < l.Count; j++) { var p = CellJson.Arr(l[j]); first[j] = (int)CellJson.Num(p[0]); count[j] = (int)CellJson.Num(p[1]); }
            return first;
        }

        /// <summary>Part 1: reads the L2 fields (film.json "perf" and draws[].perf; or perf.json staged beside it) and mesh files.</summary>
        void LoadPerf(Reader read)
        {
            var top = G(Json, "perf"); Dictionary<string, object> drawsPerf = null; object keysFor = null, startFor = null;
            PerfSource = top != null ? "film.json" : "";
            if (top == null)
            {
                var pb = Opt(read, "perf.json"); if (pb == null) return;
                var pj = CellJson.Parse(System.Text.Encoding.UTF8.GetString(pb));
                top = G(pj, "perf"); drawsPerf = G(pj, "draws") as Dictionary<string, object>; keysFor = G(pj, "keysFor"); startFor = G(pj, "startFor");
                if (top == null) return;
                PerfSource = "perf.json";
            }
            // the mesh files (the ship form will list them in ship.meshFiles: read already; with --gzip as "<name>.bin.gz", one file with "<name>.bin")
            var shipMeshes = L(G(Json, "ship"), "meshFiles");
            foreach (var fo in L(top, "files"))
            {
                string f = CellJson.Str(fo); if (!f.EndsWith(".bin", StringComparison.Ordinal) || shipMeshes.Exists(x => CellKey(CellJson.Str(x)) == f)) continue;
                var b = Opt(read, f); if (b != null) ReadMeshes(b, f, Meshes);
            }
            Mesh M(object v) => v != null && Meshes.TryGetValue(S(v, "mesh"), out var m) ? m : null;
            var index = new Dictionary<string, int>(); for (int i = 0; i < Draws.Count; i++) foreach (var kv in DrawById) if (kv.Value == Draws[i]) index[kv.Key] = i;
            foreach (var dj in L(Json, "draws"))
            {
                string id = S(dj, "id"); if (!DrawById.TryGetValue(id, out var d)) continue;
                object pj = drawsPerf != null && drawsPerf.TryGetValue(id, out var x) ? x : G(dj, "perf");
                if (pj == null) continue;
                var p = new DrawPerf(); bool merged = !(d.NoMerge || d.Moves || d.Local.Length < 2);
                // lod1Page: the page's own outline at lod1's triangle count, in place of lod1
                var page = M(G(pj, "lod1Page")); if (page != null) d.Mesh = BakeUv(page, d.TexRep, d.TexOff);
                // chunked: the same triangles reordered into ranges (only if it is the mesh the draw really has)
                var ch = G(pj, "chunked"); var chm = M(ch);
                if (chm != null && !merged && chm.vertexCount == d.Mesh.vertexCount && chm.GetIndexCount(0) == d.Mesh.GetIndexCount(0))
                    p.Base = new PerfVariant { Name = S(ch, "mesh"), Mesh = BakeUv(chm, d.TexRep, d.TexOff), First = TriRanges(G(ch, "chunkTris"), out var cc), Count = cc };
                foreach (string k in new[] { "lod4", "lod3", "lod2" })
                {
                    var lj = G(pj, k); var lm = M(lj); if (lm == null) continue;
                    var v = new PerfVariant { Name = S(lj, "mesh"), Mesh = BakeUv(lm, d.TexRep, d.TexOff), AboveM = CellJson.Num(G(lj, "useWhenBoxAboveM")), NeedsMerge = merged };
                    if (!merged) { v.First = TriRanges(G(lj, "chunkTris"), out var lc); v.Count = lc; }
                    p.Lods.Add(v);
                }
                p.Lods.Sort((a, b) => b.AboveM.CompareTo(a.AboveM));
                // chunks: boxes, and for merged instanced draws the instances of each
                if (G(pj, "chunks") is List<object> chl && chl.Count > 0)
                {
                    bool inst = S(pj, "chunkOf") == "instances";
                    p.ChunkMin = new Vector3[chl.Count]; p.ChunkMax = new Vector3[chl.Count]; if (inst) p.ChunkInstances = new int[chl.Count][];
                    for (int j = 0; j < chl.Count; j++)
                    {
                        var bb = CellJson.Arr(G(chl[j], "aabb")); p.ChunkMin[j] = Vec(bb[0]); p.ChunkMax[j] = Vec(bb[1]);
                        if (inst) { var il = L(chl[j], "instances"); p.ChunkInstances[j] = new int[il.Count]; for (int q = 0; q < il.Count; q++) p.ChunkInstances[j][q] = (int)CellJson.Num(il[q]); }
                    }
                    if (!inst) p.Vis = new bool[chl.Count];
                    if (inst && !merged) p.ChunkInstances = null;   // (a draw the app does not merge keeps its own per-instance culling)
                    if (!inst && p.Base == null && p.Lods.TrueForAll(v => v.First == null)) { p.ChunkMin = null; p.ChunkMax = null; p.Vis = null; }
                    if (inst && !merged) { p.ChunkMin = null; p.ChunkMax = null; }
                }
                if (p.ChunkMin != null && p.ChunkInstances == null) { p.Base?.BuildPieces(); foreach (var lv in p.Lods) if (!lv.NeedsMerge) lv.BuildPieces(); }
                p.OpaqueOk = G(pj, "opaqueOk") != null && d.Opacity >= 0.999f;
                var ov = G(pj, "overlayOf");
                if (ov != null && index.TryGetValue(S(ov, "draw"), out int bi) && Draws[bi].Tex != null && d.Tex != null && Draws[bi].Mesh != null)
                {
                    var bd = Draws[bi];
                    p.OverlayOf = bi;
                    if (bd.Perf == null) bd.Perf = new DrawPerf();
                    bd.Perf.Overlay = index[id];
                    // the overlay's uv from the base's baked uv: (uv - off0) / rep0 * rep1 + off1
                    var s = new Vector2(d.TexRep.x / bd.TexRep.x, d.TexRep.y / bd.TexRep.y);
                    bd.Perf.OverlayST = new Vector4(s.x, s.y, d.TexOff.x - bd.TexOff.x * s.x, d.TexOff.y - bd.TexOff.y * s.y);
                }
                if (d.Perf != null) { p.Overlay = d.Perf.Overlay; p.OverlayST = d.Perf.OverlayST; }   // (it was made a base before its own entry)
                d.Perf = p; PerfDraws++;
            }
            // perf.keys: the span lists, if they were made for the keys this film has
            PerfKeysValid = PerfSource == "film.json" || KeysMatch(keysFor, startFor);
            PerfSpanEnds = G(top, "spanEnds") is bool se && se;
            if (G(top, "keys") is Dictionary<string, object> keys)
            {
                PerfSpans = new (float, float, int[][])[Segs.Length][];
                for (int si = 0; si < Segs.Length; si++)
                {
                    if (!keys.TryGetValue(Segs[si].Id, out var spl) || !(spl is List<object> sl)) continue;
                    var arr = new (float, float, int[][])[sl.Count];
                    for (int k = 0; k < sl.Count; k++)
                    {
                        var u = CellJson.Arr(G(sl[k], "u")); var per = new int[Draws.Count][];
                        for (int i = 0; i < per.Length; i++) per[i] = null;
                        if (G(sl[k], "draws") is Dictionary<string, object> dd)
                            foreach (var kv in dd)
                            {
                                if (!index.TryGetValue(kv.Key, out int di)) continue;
                                if (kv.Value is string sv) per[di] = sv == "none" ? new int[0] : null;   // "all", "off": drawn as the app decides
                                else if (kv.Value is List<object> cl) { var c = new int[cl.Count]; for (int q = 0; q < c.Length; q++) c[q] = (int)CellJson.Num(cl[q]); per[di] = c; }
                            }
                        arr[k] = (CellJson.F(u[0]), CellJson.F(u[1]), per);
                    }
                    PerfSpans[si] = arr;
                }
            }
        }

        // ---- Krebs: the hand-built film's own cost variants (it has no film.json draws for batch L2 to describe) ----------

        /// <summary>The body's light meshes taken from the shared Krebs data (data/films-port/krebs/meshes-lod.bin: meshoptimizer,
        /// at most 1.5 mm from the full mesh, same source meshes byte for byte).</summary>
        static readonly HashSet<string> KrebsLodNames = new HashSet<string> { "body/skeleton|lod1", "body/muscles_context|lod1", "body/thigh_r|lod1", "body/vastus_lateralis_r|lod1" };
        /// <summary>1.5 mm is under half a pixel of Quest 3 (2064 px over 104 deg: about 484 px across the 60 cm box at 1 m, 0.81 px
        /// per mm) only while the box is above 1.5 mm x 0.6 m / (0.5 px / 0.81 px/mm) = 1.45 m: the whole body, the first sentences.</summary>
        public const double KrebsBodyLodAboveM = 1.45;
        const int AutoFrom = 2000, AutoChunkTris = 600, AutoChunksMax = 64;

        /// <summary>Krebs: lod1 for the body above KrebsBodyLodAboveM; the meshes of 2,000+ triangles of the body and of the
        /// mitochondrion (the box crosses them from 2 m to 1 cm, and from 2 um to 100 nm) cut into up to 64 SPATIAL chunks: a small
        /// box draws only the chunks that reach it (a translucent mesh's triangles are then drawn in another order; layers of one
        /// colour blend alike in any order - but LIT layers do not, their colours differ: the cristae, a mesh of overlapping lit
        /// sheets drawn at 0.3 with no depth write, changed their look with the order, by an amount that depends on the view
        /// (0.05 to 3.2 of 255 between two runs of 0.2.59), so they keep their own order: Draw.KeepOrder); the tissue and cell levels' one-mesh draws into up to 64 runs of their triangles in
        /// their own order, as in 0.2.58 (they fit the box: space gained nothing there).</summary>
        /// <summary>The self-test's switch (-cellCristaeOld): the cristae cut spatially again, as in 0.2.59, to show what that did.</summary>
        public static bool L2ReorderAll;
        /// <summary>-cellKrebsOwnRuns: the tissue and cell levels' opaque meshes in runs of their own order, as until 0.2.63 (the before pictures).</summary>
        public static bool KrebsOwnRuns;
        void KrebsL2()
        {
            var nameOf = new Dictionary<Mesh, string>(); foreach (var kv in Meshes) if (kv.Value != null && !nameOf.ContainsKey(kv.Value)) nameOf[kv.Value] = kv.Key;
            foreach (var d in Draws)
            {
                if (d.Perf != null || d.Mesh == null || d.Count != 1 || d.Moves || d.Prot != null || d.Met >= 0 || d.Product != null) continue;
                if (d.BoundsCull) continue;   // (0.2.64: one fascicle's fibres, sent whole or not at all by its own bounds - pieces would only add draws)
                var p = new DrawPerf(); bool any = false;
                if (nameOf.TryGetValue(d.Mesh, out var nm) && Meshes.TryGetValue(nm + "|lod1", out var lod))
                { p.Lods.Add(new PerfVariant { Name = nm + "|lod1", Mesh = lod, AboveM = KrebsBodyLodAboveM }); any = true; }
                int tris = (int)(d.Mesh.GetIndexCount(0) / 3);
                // (0.2.64: the tissue and cell levels' OPAQUE meshes - the fibres, the mitochondrial network - are cut spatially too.
                //  They do not fit the box past the fascicles: at "muscle fibres" and "inside the fibre" (boxes of 59 and 14 um) the
                //  20k triangles of the neighbouring fascicles' fibres were sent every frame for no pixel. Opaque: the depth test
                //  makes the order irrelevant. Translucent ones keep their own order, as before. -cellKrebsOwnRuns: as 0.2.63.)
                bool ownOrder = (d.Fade != FadeBody && d.Fade != FadeMito && (d.Transparent || KrebsOwnRuns)) || (d.KeepOrder && !L2ReorderAll);
                if (tris >= AutoFrom && ownOrder)
                {
                    int nc = Mathf.Clamp(tris / AutoChunkTris, 8, AutoChunksMax);
                    var v = d.Mesh.vertices; var t = d.Mesh.GetTriangles(0); var m = d.Local[0];
                    var b = new PerfVariant { Name = "own triangle runs", Mesh = d.Mesh, First = new int[nc], Count = new int[nc] };
                    p.ChunkMin = new Vector3[nc]; p.ChunkMax = new Vector3[nc]; p.Vis = new bool[nc];
                    for (int j = 0; j < nc; j++)
                    {
                        int f = (int)((long)tris * j / nc), e = (int)((long)tris * (j + 1) / nc); b.First[j] = f; b.Count[j] = e - f;
                        Vector3 mn = Vector3.one * float.MaxValue, mx = Vector3.one * float.MinValue;
                        for (int i = f * 3; i < e * 3; i++) { var q = m.MultiplyPoint3x4(v[t[i]]); mn = Vector3.Min(mn, q); mx = Vector3.Max(mx, q); }
                        p.ChunkMin[j] = mn; p.ChunkMax[j] = mx;
                    }
                    b.BuildPieces(); p.Base = b; any = true;
                }
                else if (tris >= AutoFrom)
                {
                    // LOD by zoom level (owner, 17 Nov evening: "you need LODs by zoom level - that's why we have a cube"): the
                    // triangles are sorted into SPATIAL chunks - a k-d tree over the triangle centres, halved along the longest
                    // side at the median until each leaf holds about AutoChunkTris - so a small box draws only the leaves that
                    // reach into it (until 0.2.58 the runs were in the mesh's own order and each spanned the whole body: at a
                    // 1 cm box the skeleton and the muscles were still sent whole). Same triangles; only their order changes.
                    int nc = 8; while (nc < AutoChunksMax && nc * AutoChunkTris < tris) nc *= 2;
                    var v = d.Mesh.vertices; var t = d.Mesh.GetTriangles(0); var m = d.Local[0];
                    var cen = new Vector3[tris]; var order = new int[tris]; var keys = new float[tris];
                    for (int i = 0; i < tris; i++) { cen[i] = m.MultiplyPoint3x4((v[t[3 * i]] + v[t[3 * i + 1]] + v[t[3 * i + 2]]) / 3f); order[i] = i; }
                    var leaves = new List<(int f, int e)>(nc);
                    var planeAx = new int[nc]; var planeAt = new float[nc]; bool clean = true;   // (heap order: node 1 the root; leaves are nodes nc..2nc-1)
                    void Split(int f, int e, int n, int node)
                    {
                        if (n <= 1 || e - f < 2) { if (n > 1) clean = false; leaves.Add((f, e)); for (int k = 1; k < n; k++) leaves.Add((e, e)); return; }
                        Vector3 mn = Vector3.one * float.MaxValue, mx = Vector3.one * float.MinValue;
                        for (int i = f; i < e; i++) { mn = Vector3.Min(mn, cen[order[i]]); mx = Vector3.Max(mx, cen[order[i]]); }
                        var ext = mx - mn; int ax = ext.x >= ext.y && ext.x >= ext.z ? 0 : ext.y >= ext.z ? 1 : 2;
                        for (int i = f; i < e; i++) keys[i] = cen[order[i]][ax];
                        Array.Sort(keys, order, f, e - f);
                        int mid = (f + e) / 2; planeAx[node] = ax; planeAt[node] = keys[mid];
                        Split(f, mid, n / 2, 2 * node); Split(mid, e, n - n / 2, 2 * node + 1);
                    }
                    Split(0, tris, nc, 1);
                    var t2 = new int[tris * 3];
                    for (int i = 0; i < tris; i++) { int q = order[i]; t2[3 * i] = t[3 * q]; t2[3 * i + 1] = t[3 * q + 1]; t2[3 * i + 2] = t[3 * q + 2]; }
                    var sm = UnityEngine.Object.Instantiate(d.Mesh); sm.name = d.Mesh.name + " (spatial chunks)"; sm.SetTriangles(t2, 0, true);
                    var b = new PerfVariant { Name = "spatial chunks", Mesh = sm, First = new int[nc], Count = new int[nc] };
                    p.ChunkMin = new Vector3[nc]; p.ChunkMax = new Vector3[nc]; p.Vis = new bool[nc];
                    for (int j = 0; j < nc; j++)
                    {
                        var (f, e) = leaves[j]; b.First[j] = f; b.Count[j] = e - f;
                        Vector3 mn = Vector3.one * float.MaxValue, mx = Vector3.one * float.MinValue;
                        for (int i = f * 3; i < e * 3; i++) { var q = m.MultiplyPoint3x4(v[t2[i]]); mn = Vector3.Min(mn, q); mx = Vector3.Max(mx, q); }
                        if (e <= f) { mn = mx = Vector3.one * 1e20f; }   // (an empty leaf: never in view)
                        p.ChunkMin[j] = mn; p.ChunkMax[j] = mx;
                    }
                    b.BuildPieces(); p.Base = b; any = true;
                    // the half filler (d.Thin, shed step 2) along the same planes, each chunk's box grown to hold both
                    if (d.Thin != null && clean)
                    {
                        var tv = d.Thin.vertices; var tt = d.Thin.GetTriangles(0); int tn = tt.Length / 3;
                        var leafOf = new int[tn]; var cnt = new int[nc];
                        for (int i = 0; i < tn; i++)
                        {
                            var c = m.MultiplyPoint3x4((tv[tt[3 * i]] + tv[tt[3 * i + 1]] + tv[tt[3 * i + 2]]) / 3f);
                            int node = 1; while (node < nc) node = 2 * node + (c[planeAx[node]] < planeAt[node] ? 0 : 1);
                            leafOf[i] = node - nc; cnt[node - nc]++;
                        }
                        var tb = new PerfVariant { Name = "half filler, spatial chunks", First = new int[nc], Count = new int[nc] };
                        for (int j = 0, at = 0; j < nc; j++) { tb.First[j] = at; tb.Count[j] = cnt[j]; at += cnt[j]; }
                        var fill = (int[])tb.First.Clone(); var tt2 = new int[tt.Length];
                        for (int i = 0; i < tn; i++) { int o = fill[leafOf[i]]++; tt2[3 * o] = tt[3 * i]; tt2[3 * o + 1] = tt[3 * i + 1]; tt2[3 * o + 2] = tt[3 * i + 2]; }
                        var thin = UnityEngine.Object.Instantiate(d.Thin); thin.name = d.Thin.name + " (spatial chunks)"; thin.SetTriangles(tt2, 0, true);
                        tb.Mesh = thin;
                        for (int j = 0; j < nc; j++)
                            for (int i = tb.First[j] * 3; i < (tb.First[j] + tb.Count[j]) * 3; i++) { var q = m.MultiplyPoint3x4(tv[tt2[i]]); p.ChunkMin[j] = Vector3.Min(p.ChunkMin[j], q); p.ChunkMax[j] = Vector3.Max(p.ChunkMax[j], q); }
                        tb.BuildPieces(); p.ThinBase = tb;
                    }
                }
                if (any) { d.Perf = p; PerfDraws++; PerfSource = "the app (Krebs: body lod1 and its own triangle runs)"; }
            }
        }

        /// <summary>The span lists hold only for the camera keys they were computed with.</summary>
        bool KeysMatch(object keysFor, object startFor)
        {
            if (!(keysFor is Dictionary<string, object> kf)) return false;
            bool Near(CellV3 a, CellV3 b, double scale) => (a - b).Length <= 1e-7 * Math.Max(1e-12, scale);
            foreach (var kv in Keys)
            {
                if (!kf.TryGetValue(kv.Key, out var k)) return false;
                var t = VecD(G(k, "tWorld")); double dd = CellJson.Num(G(k, "d")); var dir = VecD(G(k, "dirWorld")).Normalized;
                if (!Near(t, kv.Value.T, Math.Max(1.0, kv.Value.D)) || Math.Abs(dd - kv.Value.D) > 1e-9 * kv.Value.D || !Near(dir, kv.Value.Dir, 1.0)) return false;
            }
            return true;
        }
    }

    public partial class AnatomyCubeSection
    {
        /// <summary>Parts 2-5 of batch L2 (part 1 is CellularFilm.LoadL2), each on its own; CellL2 turns all four off at once.</summary>
        public static bool CellL2 = true, CellL2Lod = true, CellL2Chunks = true, CellL2Opaque = true, CellL2Overlay = true;
        /// <summary>Chunks: 1 = each chunk's box against the view region every frame (default; any zoom, turn or seek), 2 = the
        /// film's span lists while valid, else 1.</summary>
        public static int CellL2ChunkMode = 1;
        static readonly int CellTex2Id = Shader.PropertyToID("_Tex2"), CellTex2StId = Shader.PropertyToID("_Tex2ST"), CellOverId = Shader.PropertyToID("_Over"), CellOverGlowId = Shader.PropertyToID("_OverGlow");
        /// <summary>The self-test holds the films' clocks (red cells, molecules) while it compares pictures.</summary>
        bool m_CellFreeze;
        /// <summary>Triangles the chunk lists left out this frame (in view of nothing).</summary>
        public int CellL2TrianglesSkipped { get; private set; }

        // ---- material.polygonOffset (films20: the glycolysis section d6 and the fibre bundle's cut faces are coplanar) ----------

        readonly Dictionary<(Material, Vector2), Material> m_CellOffsetMats = new Dictionary<(Material, Vector2), Material>();
        readonly Dictionary<Material, Material> m_CellOffsetBase = new Dictionary<Material, Material>();
        /// <summary>The material with the draw's own polygon offset (film.json material.polygonOffset, as three.js: factor, units).
        /// The page draws the cross-section +2 behind the fibres' cut faces that lie in its plane and its outline overlay -2 in
        /// front; without the offset the depth tie was won by whichever draw came last - so cutting the fibre bundle into pieces
        /// (films20) changed which surface showed there. Made once per material and offset.</summary>
        Material CellOffsetMat(Material m, Vector2 offset)
        {
            if (offset == Vector2.zero || m == null) return m;
            if (m_CellOffsetMats.TryGetValue((m, offset), out var o)) return o;
            o = new Material(m) { name = m.name + $" (offset {offset.x:0.#}, {offset.y:0.#})" };
            o.SetFloat("_OffsetFactor", offset.x); o.SetFloat("_OffsetUnits", offset.y);
            m_CellOffsetMats[(m, offset)] = o; m_CellOffsetBase[o] = m;
            // the self-test's count treats it as its source (blend One One while counting)
            int i = Array.IndexOf(m_CellCountMats, m);
            if (i >= 0)
            {
                Array.Resize(ref m_CellCountMats, m_CellCountMats.Length + 1); Array.Resize(ref m_CellCountBlend, m_CellCountMats.Length);
                m_CellCountMats[m_CellCountMats.Length - 1] = o; m_CellCountBlend[m_CellCountMats.Length - 1] = m_CellCountBlend[i];
                if (m_CellCounting) { o.SetFloat("_SrcBlend", m.GetFloat("_SrcBlend")); o.SetFloat("_DstBlend", m.GetFloat("_DstBlend")); }
            }
            return o;
        }

        /// <summary>Part 2: the mesh to draw (a lodN while the box is big enough for it to look the same; else the chunked base).</summary>
        CellularFilm.PerfVariant CellL2Variant(CellularFilm.Draw d, int di, Mesh mesh)
        {
            var p = d.Perf; if (!CellL2 || p == null) return null;
            if (d.Thin != null && mesh == d.Thin) return p.ThinBase != null && CellL2On(di, CellL2KindChunks) ? p.ThinBase : null;
            if (CellL2Lod && CellL2On(di, CellL2KindLod)) { double box = CellBoxRealSize; foreach (var v in p.Lods) if (!v.NeedsMerge && box > v.AboveM) return v; }
            return CellL2On(di, CellL2KindChunks) ? p.Base : null;
        }

        // ---- one variant at a time (the self-test's diagnosis when L2 changes a picture) ----
        public const int CellL2KindLod = 1, CellL2KindChunks = 2, CellL2KindOpaque = 4, CellL2KindOverlay = 8;
        public static readonly string[] CellL2KindNames = { "", "lodN", "chunks (reordered/merged mesh + culling)", "", "opaqueOk", "", "", "", "overlayOf" };
        /// <summary>-1: every L2 variant as switched; else only this draw's variant of kind m_CellL2SoloKind.</summary>
        int m_CellL2SoloDraw = -1, m_CellL2SoloKind;
        bool CellL2On(int di, int kind) => CellL2 && (m_CellL2SoloDraw < 0 || (m_CellL2SoloDraw == di && (m_CellL2SoloKind & kind) != 0));
        /// <summary>The kinds of variant a draw has (CellL2Kind* bits).</summary>
        static int CellL2Kinds(CellularFilm.Draw d)
        {
            var p = d.Perf; if (p == null) return 0;
            return (p.Lods.Count > 0 ? CellL2KindLod : 0) | (p.Base != null || p.ChunkMin != null ? CellL2KindChunks : 0) | (p.OpaqueOk ? CellL2KindOpaque : 0) | (p.OverlayOf >= 0 ? CellL2KindOverlay : 0);
        }

        /// <summary>Part 4: an opacity-1 "transparent" draw at full level alpha is drawn opaque (same pixels, depth written).</summary>
        bool CellL2OpaqueNow(CellularFilm.Draw d, int di, float alpha) => CellL2 && CellL2Opaque && d.Perf != null && d.Perf.OpaqueOk && alpha >= 0.999f && CellL2On(di, CellL2KindOpaque);

        /// <summary>Part 5: the overlay goes into its base's pass when the base was drawn this frame.</summary>
        bool CellL2OverlayInBase(CellularFilm.Draw d)
        {
            if (!CellL2 || !CellL2Overlay || d.Perf == null || d.Perf.OverlayOf < 0 || d.Perf.OverlayOf >= m_CellCostInst.Length) return false;
            var b = m_Cell.Draws[d.Perf.OverlayOf];
            if (b.Perf == null || !CellL2On(b.Perf.Overlay, CellL2KindOverlay)) return false;   // (the overlay draw's own index)
            return b.Perf != null && b.Perf.OverlayMerged && m_CellCostInst[d.Perf.OverlayOf] > 0;
        }

        /// <summary>The base's pass takes its overlay only while the base is drawn opaque (a fading base keeps the two blends, so a
        /// fade looks exactly as before).</summary>
        void CellL2OverlayParams(CellularFilm.Draw d, MaterialPropertyBlock mpb, bool baseBlended)
        {
            var p = d.Perf; if (p != null) p.OverlayMerged = false;
            if (!CellL2 || !CellL2Overlay || p == null || p.Overlay < 0 || baseBlended || !CellL2On(p.Overlay, CellL2KindOverlay)) { if (p != null && p.Overlay >= 0) mpb.SetVector(CellOverId, Vector4.zero); return; }
            p.OverlayMerged = true;
            var ov = m_Cell.Draws[p.Overlay]; var lv = m_Cell.Levels[ov.Fade];
            float a = lv.Vis ? lv.Alpha * ov.Opacity : 0f; if (a < 0.02f) a = 0f;
            mpb.SetTexture(CellTex2Id, ov.Tex); mpb.SetVector(CellTex2StId, p.OverlayST);
            mpb.SetVector(CellOverId, new Vector4(ov.Color.r, ov.Color.g, ov.Color.b, a)); mpb.SetFloat(CellOverGlowId, ov.GlowNow);
        }

        /// <summary>Part 3: which chunks of the drawn mesh can reach into the view. Returns how many pieces to draw (p.Draw: chunk
        /// meshes, or group meshes of 8 chunks, at most PerfMaxPieces); -1: draw the whole mesh; 0: nothing of it is in view.</summary>
        int CellL2Runs(CellularFilm.Draw d, int di, CellularFilm.PerfVariant v)
        {
            CellularFilm.DrawPerf p = d.Perf;
            if (!CellL2 || !CellL2Chunks || !CellL2On(di, CellL2KindChunks) || v == null || v.First == null || v.ChunkMesh == null || p == null || p.Vis == null || p.Chunks != v.First.Length) return -1;
            int nc = p.Chunks; bool listed = false;
            if (CellL2ChunkMode == 2 && m_Cell.PerfKeysValid && m_Cell.PerfSpanEnds && m_Cell.PerfSpans != null && m_CellEaseU >= 1f && m_CellZoom <= 1.0 && m_CellSeg >= 0 && m_Cell.PerfSpans[m_CellSeg] != null)
            {
                var s = m_Cell.Segs[m_CellSeg]; float u = (CellTime - s.Start) / Mathf.Max(1e-3f, s.Dur);
                foreach (var sp in m_Cell.PerfSpans[m_CellSeg])
                {
                    if (u < sp.u0 || u > sp.u1) continue;
                    var c = di < sp.draws.Length ? sp.draws[di] : null;
                    if (c == null) return -1;   // "all"
                    Array.Clear(p.Vis, 0, nc); foreach (int j in c) if (j >= 0 && j < nc) p.Vis[j] = true;
                    listed = true; break;
                }
            }
            if (!listed)
            {
                var toBox = m_CellLevelBox[d.Frame]; float lim = CellHalf * 1.02f;
                for (int j = 0; j < nc; j++)
                {
                    Vector3 mn = p.ChunkMin[j], mx = p.ChunkMax[j];
                    if (mn.x < -1e29f) { p.Vis[j] = true; continue; }
                    Vector3 c = (mn + mx) * 0.5f, e = (mx - mn) * 0.5f, pc = toBox.MultiplyPoint3x4(c);
                    float ex = Mathf.Abs(toBox.m00) * e.x + Mathf.Abs(toBox.m01) * e.y + Mathf.Abs(toBox.m02) * e.z;
                    float ey = Mathf.Abs(toBox.m10) * e.x + Mathf.Abs(toBox.m11) * e.y + Mathf.Abs(toBox.m12) * e.z;
                    float ez = Mathf.Abs(toBox.m20) * e.x + Mathf.Abs(toBox.m21) * e.y + Mathf.Abs(toBox.m22) * e.z;
                    p.Vis[j] = Mathf.Abs(pc.x) <= lim + ex && Mathf.Abs(pc.y) <= lim + ey && Mathf.Abs(pc.z) <= lim + ez;
                }
            }
            int vis = 0, visTris = 0, all = 0;
            for (int j = 0; j < nc; j++) { all += v.Count[j]; if (p.Vis[j]) { vis++; visTris += v.Count[j]; } }
            if (vis == 0) { CellL2TrianglesSkipped += all; return 0; }
            int k = 0;
            if (vis <= CellularFilm.PerfMaxPieces)
            {
                for (int j = 0; j < nc; j++) if (p.Vis[j] && v.ChunkMesh[j] != null) { p.Draw[k] = v.ChunkMesh[j]; p.DrawTris[k] = v.Count[j]; k++; }
                CellL2TrianglesSkipped += all - visTris; return k;
            }
            if (v.GroupMesh != null)
            {
                int groups = 0, tris = 0, ng = v.GroupMesh.Length;
                for (int g = 0; g < ng; g++)
                {
                    bool any = false; for (int j = g * CellularFilm.PerfGroup; j < Math.Min(nc, (g + 1) * CellularFilm.PerfGroup); j++) any |= p.Vis[j];
                    if (!any) continue;
                    if (groups == CellularFilm.PerfMaxPieces || v.GroupMesh[g] == null) return -1;
                    p.Draw[groups] = v.GroupMesh[g]; p.DrawTris[groups] = v.GroupTris[g]; groups++; tris += v.GroupTris[g];
                }
                if (groups < ng) { CellL2TrianglesSkipped += all - tris; return groups; }
            }
            return -1;   // nearly all of it is in view: the whole mesh, one draw
        }

        /// <summary>Submits the pieces chosen by CellL2Runs, with the depth-first pass where the draw has one.</summary>
        void CellSubmitRuns(RenderParams rp, RenderParams rpPre, bool zFirst, CellularFilm.DrawPerf p, Mesh mesh, int pieces, Matrix4x4 local, bool ordered = false)
        {
            m_CellOne[0] = local;   // (the chunk boxes are in the draw's frame: a one-mesh draw keeps its own matrix)
            m_RasFull = mesh;   // (-cellRasterOnly: the pieces are counted as their whole mesh)
            // ordered (Draw.KeepOrder, the cristae): the pieces of a blended mesh share one bounds and one priority, so the
            // renderer's order among them is a tie it may break differently from run to run (0.2.59: the same view gave 0.05
            // and 3.2 of 255 against the whole mesh). Each piece's bounds a little farther from the eye than the next one's:
            // blended draws go far to near, so the pieces are drawn in the mesh's own order, as the whole mesh is.
            Vector3 away = Vector3.zero; var head = ordered ? CellHead : null; Bounds b0 = rp.worldBounds;
            if (head != null) { away = b0.center - head.position; away = away.sqrMagnitude > 1e-8f ? away.normalized : Vector3.forward; }
            for (int r = 0; r < pieces; r++)
            {
                int tris = p.DrawTris[r];
                if (head != null) rp.worldBounds = new Bounds(b0.center + away * ((pieces - r) * 0.002f), b0.size);
                if (zFirst) { CellSubmit(rpPre, p.Draw[r], m_CellOne, 1); CellDrawCalls++; CellPreTriangles += tris; CellVertices += p.Draw[r].vertexCount; }
                CellSubmit(rp, p.Draw[r], m_CellOne, 1); CellDrawCalls++; CellTriangles += tris; CellVertices += p.Draw[r].vertexCount;
                if (m_CellBundleNow) CellSubmitBundleB(zFirst, p.Draw[r], m_CellOne, 1, tris);   // (a packed bundle's back faces: AnatomyCubeCellularBundle.cs)
            }
            CellInstances++; m_CellOne[0] = Matrix4x4.identity; m_RasFull = null;
        }
    }
}
