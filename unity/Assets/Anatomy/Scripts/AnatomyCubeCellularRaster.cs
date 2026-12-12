using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// -cellRasterOnly (0.2.65): what the headset's rasteriser is handed at the fascicle steps, counted on the CPU from the very
    /// draws the film submits in one frame (the frame budget's GPU count is at 1/6 of the eye and without multisampling, so it
    /// could not see why 127k triangles cost 17 ms). For one Quest 3 eye (1680 x 1760, the owner's eye buffer; x2 for both),
    /// every triangle after the same culling, clipping and vertex-shader dropping as the shader does (view region, cut planes,
    /// near plane, face culling, the packed bundles' back faces, the cut faces' turned-away faces; a packed block's hidden pieces
    /// are NOT left out here - only the cell level has them):
    ///  - fragments = pixels with at least one of the 4 MSAA samples covered (what is rasterised, shaded or depth-rejected);
    ///  - samples = MSAA samples covered (the depth/colour work at 4x);
    ///  - quads = 2x2 pixel quads a triangle touches: the GPU shades whole quads, so 4 x quads / fragments is the over-shading
    ///    of small and thin triangles (1.0 = none);
    ///  - edge pixels = fragments with only some of their samples covered (thin slivers are nearly all edge);
    /// per draw, and for the fascicle level's own draws. With the GPU's own count of blended film layers per eye pixel and the
    /// triangles / vertices sent for both eyes. Writes {prefix}-cellular-raster.tsv and pictures (seat, leaning in, a cut face).
    /// </summary>
    public partial class AnatomyCubeSection
    {
        sealed class RasRec { public Material Mat; public Mesh Mesh; public int Sub; public Matrix4x4[] Ms; public Matrix4x4 CellM; public Vector4 Flags, Flags2, Fib, Lat2; public string Name; public bool Level; }
        List<RasRec> m_RasRec; string m_RasName = "other"; bool m_RasLevel;
        public const int RasW = 1680, RasH = 1760;

        /// <summary>A one-mesh draw sent as chunk pieces (L2, CellSubmitRuns): the pieces are not readable, so the whole mesh is counted
        /// once in their place (the pieces not sent hold only triangles outside the view region: no pixel either way).</summary>
        internal Mesh m_RasFull; readonly HashSet<(Material, Mesh, string)> m_RasOnce = new HashSet<(Material, Mesh, string)>();
        void RasNote(RenderParams rp, Mesh mesh, Matrix4x4[] ms, int n, int submesh, int start)
        {
            if (!mesh.isReadable && m_RasFull != null && m_RasFull.isReadable)
            {
                if (!m_RasOnce.Add((rp.material, m_RasFull, m_RasName))) return;
                mesh = m_RasFull; submesh = 0;
            }
            var r = new RasRec { Mat = rp.material, Mesh = mesh, Sub = submesh, Ms = new Matrix4x4[n], Name = m_RasName, Level = m_RasLevel };
            Array.Copy(ms, start, r.Ms, 0, n);
            var p = rp.matProps;
            if (p != null) { r.CellM = p.GetMatrix(CellMId); r.Flags = p.GetVector(CellFlagsId); r.Flags2 = p.GetVector(CellFlags2Id); r.Fib = p.GetVector(FibId); r.Lat2 = p.GetVector(CellLat2Id); }
            m_RasRec.Add(r);
        }
        /// <summary>Called by CellDrawAll for each draw it handles: the name and whether it is the fascicle level's own.</summary>
        void RasDraw(CellularFilm.Draw d)
        {
            if (m_RasRec == null) return;
            m_RasName = d.Name; int f0 = -1; for (int i = 0; i < m_Cell.Levels.Length; i++) if (m_Cell.Levels[i] != null && m_Cell.Levels[i].Name == "fibre0") f0 = i;
            m_RasLevel = d.Fade == m_Cell.TissueLevel || d.Fade == f0;
        }

        sealed class RasAcc { public long Tris, TrisRas, Frags, Samples, Quads, Edge, Verts; }
        readonly Dictionary<Mesh, (Vector3[] v, int[] t, List<Vector4> u1, List<Vector4> u2, Vector3[] n)> s_RasMesh = new Dictionary<Mesh, (Vector3[], int[], List<Vector4>, List<Vector4>, Vector3[])>();
        int[] m_RasQuadStamp; int m_RasTriId; int RasUnreadable; string RasUnreadableName = "";

        static readonly Vector2[] RasSamples = { new Vector2(-2f / 16, -6f / 16), new Vector2(6f / 16, -2f / 16), new Vector2(-6f / 16, 2f / 16), new Vector2(2f / 16, 6f / 16) };

        /// <summary>Rasterises the recorded submits for one eye at the camera; per draw name.</summary>
        Dictionary<string, RasAcc> RasCount(Camera cam, out RasAcc level, out RasAcc all)
        {
            var res = new Dictionary<string, RasAcc>(); level = new RasAcc(); all = new RasAcc();
            if (m_RasQuadStamp == null) m_RasQuadStamp = new int[(RasW / 2 + 1) * (RasH / 2 + 1)];
            Array.Clear(m_RasQuadStamp, 0, m_RasQuadStamp.Length); m_RasTriId = 0;
            s_RasMesh.Clear();   // (the cut faces' mesh changes with the view)
            var view = cam.worldToCameraMatrix; float near = cam.nearClipPlane;
            var proj = Matrix4x4.Perspective(BudVFov, RasW / (float)RasH, near, 1000f);
            var vp = proj * view;
            var w2l = Matrix4x4.TRS(m_CellBoxPos, m_CellBoxRot, Vector3.one * (2 * CellHalf)).inverse;
            Vector4 cut = Shader.GetGlobalVector("_CellCut"), mito = Shader.GetGlobalVector("_CellMito");
            Vector3 camW = cam.transform.position; Vector3 eb = w2l.MultiplyPoint3x4(camW); bool sphere = CellSphere;
            var poly = new List<Vector3>(16); var tmp = new List<Vector3>(16); var px = new List<Vector2>(16);
            foreach (var r in m_RasRec)
            {
                if (r.Mat == null || r.Mesh == null) continue;
                if (!s_RasMesh.TryGetValue(r.Mesh, out var md))
                {
                    if (!r.Mesh.isReadable) { RasUnreadable++; RasUnreadableName = r.Name; continue; }
                    var u1 = new List<Vector4>(); var u2 = new List<Vector4>(); r.Mesh.GetUVs(1, u1); r.Mesh.GetUVs(2, u2);
                    md = (r.Mesh.vertices, r.Mesh.GetTriangles(r.Sub), u1, u2, r.Mesh.normals); s_RasMesh[r.Mesh] = md;
                }
                int cull = r.Mat.HasProperty("_Cull") ? (int)r.Mat.GetFloat("_Cull") : 0;
                bool bundleB = r.Mat.HasProperty("_Bundle") && r.Mat.GetFloat("_Bundle") > 0.5f;
                bool noClip = r.Flags2.z > 0.5f, cutOn = r.Flags.y > 0.5f, mitoOn = r.Flags.z > 0.5f;
                if (!res.TryGetValue(r.Name, out var acc)) res[r.Name] = acc = new RasAcc();
                var v = md.v; var t = md.t; var ws = new Vector3[v.Length]; var drop = new bool[v.Length];
                foreach (var M in r.Ms)
                {
                    acc.Verts += v.Length;
                    var full = r.CellM * M;
                    for (int i = 0; i < v.Length; i++) ws[i] = full.MultiplyPoint3x4(v[i]);
                    if (bundleB && md.u1.Count == v.Length)
                        for (int i = 0; i < v.Length; i++) drop[i] = md.u1[i].w > 0.5f && !RasBundleOpen(md.u1[i], md.u2[i], r.CellM * M, w2l, eb, near, sphere);
                    else Array.Clear(drop, 0, drop.Length);
                    for (int f = 0; f + 2 < t.Length; f += 3)
                    {
                        acc.Tris++;
                        if (drop[t[f]] || drop[t[f + 1]] || drop[t[f + 2]]) continue;
                        poly.Clear(); poly.Add(ws[t[f]]); poly.Add(ws[t[f + 1]]); poly.Add(ws[t[f + 2]]);
                        // the clip distances, in the room (all affine): near plane, the region's six faces, the cut planes
                        if (!RasClip(poly, tmp, p => -(view.m20 * p.x + view.m21 * p.y + view.m22 * p.z + view.m23) - near)) continue;
                        if (!noClip)
                        {
                            bool gone = false;
                            for (int k = 0; k < 6 && !gone; k++)
                            {
                                int ax = k >> 1; float s = (k & 1) == 0 ? 1f : -1f;
                                gone = !RasClip(poly, tmp, p => 0.5f - s * w2l.MultiplyPoint3x4(p)[ax]);
                            }
                            if (gone) continue;
                        }
                        if (cutOn && !RasClip(poly, tmp, p => cut.x * p.x + cut.y * p.y + cut.z * p.z + cut.w)) continue;
                        if (mitoOn && !RasClip(poly, tmp, p => mito.x * p.x + mito.y * p.y + mito.z * p.z + mito.w)) continue;
                        px.Clear();
                        foreach (var p in poly)
                        {
                            var c = vp * new Vector4(p.x, p.y, p.z, 1f);
                            px.Add(new Vector2((c.x / c.w * 0.5f + 0.5f) * RasW, (c.y / c.w * 0.5f + 0.5f) * RasH));
                        }
                        // face culling: Unity's front face is clockwise as seen (negative area with y up)
                        double area = 0; for (int i = 0; i < px.Count; i++) { var a = px[i]; var b = px[(i + 1) % px.Count]; area += (double)a.x * b.y - (double)b.x * a.y; }
                        if (Math.Abs(area) < 1e-12) continue;
                        bool front = area < 0;
                        if (cull == 2 && !front) continue; if (cull == 1 && front) continue;
                        acc.TrisRas++;
                        m_RasTriId++;
                        for (int i = 1; i + 1 < px.Count; i++) RasTri(px[0], px[i], px[i + 1], acc);
                    }
                }
            }
            foreach (var kv in res)
            {
                var a = kv.Value; bool lev = false; foreach (var r in m_RasRec) if (r.Name == kv.Key) { lev = r.Level; break; }
                foreach (var tgt in lev ? new[] { all, level } : new[] { all }) { tgt.Verts += a.Verts; tgt.Tris += a.Tris; tgt.TrisRas += a.TrisRas; tgt.Frags += a.Frags; tgt.Samples += a.Samples; tgt.Quads += a.Quads; tgt.Edge += a.Edge; }
            }
            return res;
        }

        static bool RasClip(List<Vector3> poly, List<Vector3> tmp, Func<Vector3, float> dist)
        {
            tmp.Clear();
            for (int i = 0; i < poly.Count; i++)
            {
                Vector3 a = poly[i], b = poly[(i + 1) % poly.Count]; float da = dist(a), db = dist(b);
                if (da >= 0f) tmp.Add(a);
                if ((da >= 0f) != (db >= 0f)) tmp.Add(a + (b - a) * (da / (da - db)));
            }
            poly.Clear(); poly.AddRange(tmp);
            return poly.Count >= 3;
        }

        /// <summary>One screen triangle (one fan piece of a clipped polygon; pieces of one polygon share its quads).</summary>
        void RasTri(Vector2 a, Vector2 b, Vector2 c, RasAcc acc)
        {
            double area = (double)(b.x - a.x) * (c.y - a.y) - (double)(b.y - a.y) * (c.x - a.x);
            if (Math.Abs(area) < 1e-9) return;
            if (area < 0) { var x = b; b = c; c = x; }
            int x0 = Math.Max(0, (int)Math.Floor(Mathf.Min(a.x, Mathf.Min(b.x, c.x)))), x1 = Math.Min(RasW - 1, (int)Math.Ceiling(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
            int y0 = Math.Max(0, (int)Math.Floor(Mathf.Min(a.y, Mathf.Min(b.y, c.y)))), y1 = Math.Min(RasH - 1, (int)Math.Ceiling(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
            if (x0 > x1 || y0 > y1) return;
            double E(Vector2 p, Vector2 q, double x, double y) => (q.x - p.x) * (y - p.y) - (q.y - p.y) * (x - p.x);
            int qw = RasW / 2 + 1;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int s = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        double sx = x + 0.5 + RasSamples[k].x, sy = y + 0.5 + RasSamples[k].y;
                        if (E(a, b, sx, sy) >= 0 && E(b, c, sx, sy) >= 0 && E(c, a, sx, sy) >= 0) s++;
                    }
                    if (s == 0) continue;
                    acc.Frags++; acc.Samples += s; if (s < 4) acc.Edge++;
                    int qi = (y >> 1) * qw + (x >> 1);
                    if (m_RasQuadStamp[qi] != m_RasTriId) { m_RasQuadStamp[qi] = m_RasTriId; acc.Quads++; }
                }
        }

        /// <summary>The shader's CellBundleOpen for one vertex's part (box c, half size e, in the mesh's units; m: mesh -> room).</summary>
        static bool RasBundleOpen(Vector4 c4, Vector4 e4, Matrix4x4 m, Matrix4x4 w2l, Vector3 eb, float near, bool sphere)
        {
            var T = w2l * m; Vector3 c = new Vector3(c4.x, c4.y, c4.z), e = new Vector3(e4.x, e4.y, e4.z);
            Vector3 cb = T.MultiplyPoint3x4(c);
            Vector3 r = new Vector3(Mathf.Abs(T.m00) * e.x + Mathf.Abs(T.m01) * e.y + Mathf.Abs(T.m02) * e.z, Mathf.Abs(T.m10) * e.x + Mathf.Abs(T.m11) * e.y + Mathf.Abs(T.m12) * e.z, Mathf.Abs(T.m20) * e.x + Mathf.Abs(T.m21) * e.y + Mathf.Abs(T.m22) * e.z);
            float sB = ((Vector3)w2l.GetColumn(0)).magnitude;
            Vector3 dd = new Vector3(Mathf.Abs(eb.x - cb.x) - r.x, Mathf.Abs(eb.y - cb.y) - r.y, Mathf.Abs(eb.z - cb.z) - r.z);
            if (Mathf.Max(dd.x, Mathf.Max(dd.y, dd.z)) <= near * 2.5f * sB + 1e-4f) return true;
            if (sphere) return cb.magnitude - r.magnitude <= 0.5001f;
            Vector3 lo = new Vector3(Mathf.Abs(cb.x) - r.x, Mathf.Abs(cb.y) - r.y, Mathf.Abs(cb.z) - r.z);
            for (int k = 0; k < 3; k++)
            {
                float o1 = lo[(k + 1) % 3], o2 = lo[(k + 2) % 3];
                if (o1 > 0.5001f || o2 > 0.5001f) continue;
                if (eb[k] > 0.4999f && Mathf.Abs(cb[k] - 0.5f) <= r[k] + 1e-4f) return true;
                if (eb[k] < -0.4999f && Mathf.Abs(cb[k] + 0.5f) <= r[k] + 1e-4f) return true;
            }
            return false;
        }

        /// <summary>The fascicle steps of the five muscle films: each at 20 / 50 / 85 %, seat, leaning in and a cut face from the side.</summary>
        public IEnumerator CellRasterAll(string prefix, Camera cam)
        {
            var ci = CultureInfo.InvariantCulture; string tag = (CellularFilm.FasciclesOld ? "old" : "new") + (CellLodOn ? "-lod" : "-nolod");
            Debug.Log($"[CellularRaster] ---- raster work at the fascicle steps ({tag} drawing) ----");
            float fov = cam.fieldOfView; var keepPos = cam.transform.position; var keepRot = cam.transform.rotation;
            cam.fieldOfView = BudVFov; var eyeHold = m_CellEyeOverride; m_CellEyeOverride = cam.transform;
            CellBudMeasuring = true; float off = OfflineDt; OfflineDt = 1f / 72f;
            var tsv = new StringBuilder("drawing\tfilm\tsentence\tpoint\tview\tlevel\tbox\tgroup\ttriangles_one_eye\ttriangles_rasterised\tfragments\tmsaa_samples\tquads\tedge_pixels\tovershading\tsamples_per_eye_px\tfragments_per_eye_px\tfilm_blended_layers_per_px\ttriangles_both_eyes\tvertices_both_eyes\tdraws\tother_triangles_one_eye\tother_draws\tvertices_one_eye\tlod_standins\tlod_left_out\n");
            var films = new (string id, string[] segs)[] { (CellKrebs, new[] { "s3", "s4" }), ("glycolysis", new[] { "g3", "g4" }), ("beta-oxidation", new[] { "s3", "s4" }),
                ("electron-transport-atp-synthase", new[] { "et2b", "et3" }), ("pentose-phosphate", new[] { "q2", "q3" }) };
            string only = Arg("-cellRasterFilms");
            foreach (var (fid, segs) in films)
            {
                if (!string.IsNullOrEmpty(only) && Array.IndexOf(only.Split(','), fid) < 0) continue;
                if (CellularActive) StopCellular();
                cam.transform.SetPositionAndRotation(keepPos, keepRot); m_CellPlaced = false;
                yield return StartCellular(fid);
                if (!(CellularActive && m_Cell != null && m_Cell.Id == fid)) { Debug.Log($"[CellularRaster] {fid}: did not start"); continue; }
                CellSetGuided(true); m_CellZoom = 1.0;
                for (int i = 0; i < 30; i++) yield return null;
                CellPause();
                if (m_Cell.Fib != null) Debug.Log($"[CellularRaster] {fid}: fibre map {m_Cell.Fib.Size} px, {m_Cell.Fib.Fibres} fibres, {m_Cell.Fib.Fascicles} fascicles, built in {m_Cell.Fib.Ms:F0} ms");
                foreach (string sid in segs)
                {
                    int si = Array.FindIndex(m_Cell.Segs, s => s.Id == sid); if (si < 0) continue; var sg = m_Cell.Segs[si];
                    foreach (float at in new[] { 0.2f, 0.5f, 0.85f })
                    {
                        BudAt(sg.Start + sg.Dur * at); yield return null; yield return null;
                        var keep = cam.transform.position; var keepR = cam.transform.rotation; bool freeze = m_CellFreeze; m_CellFreeze = true;
                        var lean = keep + (m_CellBoxPos - keep).normalized * (1f - BudLeanIn);
                        var sidePos = m_CellBoxPos + cam.transform.right * 0.62f + cam.transform.up * 0.08f;
                        var sideRot = Quaternion.LookRotation(m_CellBoxPos - sidePos, Vector3.up);
                        string lvName = m_Cell.InfoAt(m_CellSD).Name, box = CellularFilm.UnitStr(CellBoxRealSize), point = $"{at * 100:0} %";
                        foreach (var (vn, pos, rot) in new[] { ("seat", keep, keepR), ("lean", lean, keepR), ("side cut", sidePos, sideRot) })
                        {
                            cam.transform.SetPositionAndRotation(pos, rot); yield return null; yield return null;
                            m_RasOnce.Clear(); m_RasRec = new List<RasRec>(); yield return null;
                            var recs = m_RasRec; m_RasRec = null; m_RasName = "other"; int lodP = CellProxyDraws, lodT = CellTinySkipped;
                            long trisBoth = 2L * (CellTriangles + CellPreTriangles), vertsBoth = 2L * CellVertices; int draws = CellDrawCalls;
                            m_RasRec = recs; var per = RasCount(cam, out var lev, out var all); m_RasRec = null;
                            var e = BudMeasureEye(cam);
                            BudOthers(cam, out int oTris, out _, out int oDraws, new HashSet<Material>());   // (panels, text, lines: everything that is not the film)
                            double eyePx = (double)RasW * RasH;
                            void Row(string g, RasAcc a)
                            {
                                tsv.Append(tag).Append('\t').Append(fid).Append('\t').Append(sid).Append('\t').Append(point).Append('\t').Append(vn).Append('\t').Append(lvName).Append('\t').Append(box).Append('\t').Append(g)
                                   .Append('\t').Append(a.Tris).Append('\t').Append(a.TrisRas).Append('\t').Append(a.Frags).Append('\t').Append(a.Samples).Append('\t').Append(a.Quads).Append('\t').Append(a.Edge)
                                   .Append('\t').Append((a.Frags > 0 ? 4.0 * a.Quads / a.Frags : 0).ToString("0.00", ci)).Append('\t').Append((a.Samples / eyePx).ToString("0.000", ci)).Append('\t').Append((a.Frags / eyePx).ToString("0.000", ci))
                                   .Append('\t').Append(e.FilmBlAvg.ToString("0.000", ci)).Append('\t').Append(trisBoth).Append('\t').Append(vertsBoth).Append('\t').Append(draws).Append('\t').Append(oTris).Append('\t').Append(oDraws).Append('\t').Append(a.Verts).Append('\t').Append(lodP).Append('\t').Append(lodT).Append('\n');
                            }
                            Row("ALL (film)", all); Row("FASCICLE LEVEL", lev);
                            foreach (var kv in per) if (kv.Value.Tris > 0) Row(kv.Key, kv.Value);
                            Debug.Log(string.Format(ci, "[CellularRaster] {0} {1} {2} {3} {4} {5}: film {6:F2} M samples, {7:F2} M fragments, overshading {8:F2}, {9:F2} M edge px; fascicle level {10:F2} M samples, {11:F2} M fragments, overshading {12:F2}; blended film layers {13:F3}/px; {14}k film triangles both eyes; {15}k triangles of panels, text and lines one eye",
                                tag, fid, sid, point, vn, box, all.Samples / 1e6, all.Frags / 1e6, all.Frags > 0 ? 4.0 * all.Quads / all.Frags : 0, all.Edge / 1e6, lev.Samples / 1e6, lev.Frags / 1e6, lev.Frags > 0 ? 4.0 * lev.Quads / lev.Frags : 0, e.FilmBlAvg, trisBoth / 1000, oTris / 1000));
                            if (at >= 0.5f) BudSavePicture(CellColourShot(cam, 4), $"{prefix}-raster-{tag}-{fid}-{sid}-{at * 100:0}-{vn.Replace(' ', '-')}.png", 4);
                        }
                        cam.transform.SetPositionAndRotation(keep, keepR); m_CellFreeze = freeze; yield return null;
                    }
                }
            }
            File.WriteAllText($"{prefix}-cellular-raster.tsv", tsv.ToString());
            Debug.Log($"[CellularRaster] submits of a mesh that could not be read (not counted): {RasUnreadable}{(RasUnreadable > 0 ? " (last: " + RasUnreadableName + ")" : "")}");
            CellBudMeasuring = false; OfflineDt = off;
            cam.fieldOfView = fov; cam.transform.SetPositionAndRotation(keepPos, keepRot); m_CellEyeOverride = eyeHold;
            Debug.Log($"[CellularRaster] written {prefix}-cellular-raster.tsv");
        }
    }
}
