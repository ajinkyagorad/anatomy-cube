// CELLULAR-MECH: body physiology mechanisms (not in Reactome), opened from the same MECHANISMS page in the same 60 cm box.
// Everything comes from data (schema v1, PHYSIOLOGY.md; merged by tools/phys_pack.py into StreamingAssets/.../mech/phys/):
//   - a published model run offline, one cycle or one run as rows of columns (time first), with its checks against the
//     published values it must reproduce (only files whose checks all pass ship);
//   - a HuBMAP reference organ at true size (OBSERVED shape) whose parts are animated by rules over the columns:
//       volume  : a part's outer size follows a blood/air volume plus its wall (uniform scale about its centre)
//       light   : a part glows while a 0/1 column is 1 (a valve open, a region firing)
//       stretch : all parts stretch from the organ's top with a volume (most of it downward: the diaphragm)
//       scale   : a part scales by the column's value directly
//     or the axon of the Hodgkin-Huxley run (organ "axon": the wave along it from the cable snapshots);
//   - up to four curves beside the box with a moving time cursor, the phase in words, the checks in the side text.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

namespace Anatomy
{
    public partial class AnatomyCubeSection
    {
        sealed class PhysPart { public string Key, Name; public Mesh Mesh; public Vector3 C; public Color Colour; public float Lit; public readonly List<PhysRule> Rules = new List<PhysRule>(); }
        sealed class PhysRule { public string Part, Kind; public int Col; public float Wall, Mean, Ref, Down = 0.7f, Lo, Hi = 1f; public Vector3 Axis; public Color From, To; public bool HasPivot; public Vector3 Pivot; }
        sealed class PhysTrace { public string Name, Unit; public int[] Cols; public Color[] Colours; public float Lo, Hi; public Mesh Mesh; public TextMeshPro Label; }
        sealed class PhysScene
        {
            public string Id, Name, Src, Label, Human, Organ, Hubmap, TimeUnit, Checks, Notes; public readonly Dictionary<string, int> Col = new Dictionary<string, int>();
            public float[][] Rows; public float Period, T, Speed = 1f, Show = 1f, Zoom = 1f; public bool Playing = true;
            public readonly List<PhysPart> Parts = new List<PhysPart>(); public readonly List<PhysTrace> Traces = new List<PhysTrace>(); public readonly List<PhysRule> Stretch = new List<PhysRule>();
            public Vector3 Anchor; public int PhaseCol = -1; public string[] PhaseNames; public string Phase = "";
            // organ "axon": V along the axon (cable snapshots)
            public float[] CableX; public readonly List<float> SnapT = new List<float>(); public readonly List<float[]> SnapV = new List<float[]>();
            public Mesh Axon; public float AxonRadiusM, AxonShownCm = 4f, RunEnd;
        }
        PhysScene m_Phys; byte[] m_PhysOrgans; Dictionary<string, (int off, int len)> m_PhysOrganToc; object m_PhysOrganInfo;
        Mesh m_PhysCursor;
        const float PhysTraceW = 0.42f, PhysBandH = 0.085f;

        IEnumerator PhysOpenRoutine(string pid)
        {
            m_MechLoadingScene = true; string id = pid.Substring(5), txt = null;
            using (var r = UnityWebRequest.Get(MechUri("phys/" + id + ".json"))) { yield return r.SendWebRequest(); if (r.result == UnityWebRequest.Result.Success) txt = r.downloadHandler.text; else Notify("phys " + id + ": " + r.error, true); }
            if (txt == null) { m_MechLoadingScene = false; yield break; }
            object doc = null; try { doc = CellJson.Parse(txt); } catch (Exception e) { Notify("phys " + id + " unreadable: " + e.Message, true); }
            if (doc == null) { m_MechLoadingScene = false; yield break; }
            if ((CellJson.Get(doc, "model_key") is string || CellJson.Get(doc, "hubmap") is string) && m_PhysOrgans == null)
            {
                using (var r = UnityWebRequest.Get(MechUri("phys/organs.bin"))) { yield return r.SendWebRequest(); if (r.result == UnityWebRequest.Result.Success) { m_PhysOrgans = r.downloadHandler.data; m_PhysOrganToc = MechShapes.Toc(m_PhysOrgans); } }
                using (var r = UnityWebRequest.Get(MechUri("phys/organs.json"))) { yield return r.SendWebRequest(); if (r.result == UnityWebRequest.Result.Success) m_PhysOrganInfo = CellJson.Parse(r.downloadHandler.text); }
            }
            BuildCellMaterials(); CellProbeInstancing(); MechMaterials();
            MechStopScene();
            try { m_Phys = PhysBuild(doc); MechPlaceBox(); m_MechUser = Quaternion.identity; MechBuildUi(); PhysBuildTraces(); PhysRelayout(); MechActive = true; MechRemember(pid); Debug.Log($"[Mech] physiology {id}: {m_Phys.Parts.Count} parts, {m_Phys.Traces.Count} curves, period {m_Phys.Period:F3} {m_Phys.TimeUnit}"); }
            catch (Exception e) { Debug.LogException(e); Notify("could not open " + pid + ": " + e.Message, true); MechStopScene(); }
            m_MechLoadingScene = false;
        }

        static float[][] PhysRows(object o)
        {
            var a = CellJson.Arr(o); var r = new float[a.Count][];
            for (int i = 0; i < r.Length; i++) { var row = CellJson.Arr(a[i]); r[i] = new float[row.Count]; for (int j = 0; j < row.Count; j++) r[i][j] = CellJson.F(row[j]); }
            return r;
        }

        static Color PhysHex(string h, Color fallback)
        {
            if (string.IsNullOrEmpty(h) || h[0] != '#' || h.Length < 7) return fallback;
            int v = int.Parse(h.Substring(1, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f);
        }

        PhysScene PhysBuild(object d)
        {
            string S(string k) => CellJson.Get(d, k) as string;
            var p = new PhysScene { Id = S("id"), Name = S("name"), Src = S("src"), Label = S("label"), Human = S("human"), Organ = S("organ"), Hubmap = S("model_key") ?? S("hubmap"), TimeUnit = S("time_unit") ?? "s" };
            if (S("asset_src") is string asrc) p.Src += "; 3D model: " + asrc;
            var cols = CellJson.Arr(CellJson.Get(d, "cols")); for (int i = 0; i < cols.Count; i++) p.Col[CellJson.Str(cols[i])] = i;
            p.Rows = PhysRows(CellJson.Get(d, "rows")); p.RunEnd = p.Rows[p.Rows.Length - 1][0]; p.Period = p.RunEnd;
            p.Speed = Mathf.Max(1e-4f, CellJson.F(CellJson.Get(d, "speed"))); float show = CellJson.F(CellJson.Get(d, "show")); p.Show = show > 0f ? show : 1f;
            // curves
            foreach (var t in CellJson.Arr(CellJson.Get(d, "traces")))
            {
                var tc = CellJson.Arr(CellJson.Get(t, "cols")); var tcol = CellJson.Arr(CellJson.Get(t, "colours")); var tr = new PhysTrace { Name = CellJson.Str(CellJson.Get(t, "name")), Unit = CellJson.Str(CellJson.Get(t, "unit")), Lo = CellJson.F(CellJson.Get(t, "lo")), Hi = CellJson.F(CellJson.Get(t, "hi")) };
                tr.Cols = new int[tc.Count]; tr.Colours = new Color[tc.Count];
                for (int i = 0; i < tc.Count; i++) { tr.Cols[i] = p.Col[CellJson.Str(tc[i])]; tr.Colours[i] = PhysHex(tcol != null && i < tcol.Count ? CellJson.Str(tcol[i]) : null, Color.white); }
                p.Traces.Add(tr);
            }
            // phase in words
            if (S("phase_col") is string pc && p.Col.TryGetValue(pc, out int pci)) { p.PhaseCol = pci; var pn = CellJson.Arr(CellJson.Get(d, "phase_names")); p.PhaseNames = new string[pn.Count]; for (int i = 0; i < pn.Count; i++) p.PhaseNames[i] = CellJson.Str(pn[i]); }
            // checks and notes for the side text
            // checks: one short line each ("end-diastolic volume  119 mL  (published 120)"), their sources once, below
            var sb = new StringBuilder(); var srcs = new List<string>();
            foreach (var c in CellJson.Arr(CellJson.Get(d, "checks")))
            {
                string unit = CellJson.Str(CellJson.Get(c, "unit")), src = CellJson.Str(CellJson.Get(c, "src"));
                sb.Append(CellJson.Str(CellJson.Get(c, "what")) + "  <b>" + CellJson.F(CellJson.Get(c, "model")).ToString("0.##") + " " + unit + "</b>  (published " + CellJson.F(CellJson.Get(c, "ref")).ToString("0.##") + ")\n");
                if (!srcs.Contains(src)) srcs.Add(src);
            }
            p.Checks = sb.ToString() + "<size=80%><alpha=#99>" + string.Join("; ", srcs) + "<alpha=#FF></size>\n"; sb.Clear();
            if (CellJson.Get(d, "notes") is List<object> notes) foreach (var n in notes) sb.Append(CellJson.Str(n) + "\n");
            p.Notes = sb.ToString();
            if (p.Organ == "axon")
            {
                var cab = CellJson.Get(d, "cable"); var xs = CellJson.Arr(CellJson.Get(cab, "x_cm")); p.CableX = new float[xs.Count]; for (int i = 0; i < xs.Count; i++) p.CableX[i] = CellJson.F(xs[i]);
                foreach (var s in CellJson.Arr(CellJson.Get(cab, "snaps"))) { var a = CellJson.Arr(s); p.SnapT.Add(CellJson.F(a[0])); var v = CellJson.Arr(a[1]); var f = new float[v.Count]; for (int i = 0; i < f.Length; i++) f[i] = CellJson.F(v[i]); p.SnapV.Add(f); }
                p.RunEnd = p.SnapT[p.SnapT.Count - 1]; p.Period = p.RunEnd + 2f;          // the run, then a pause
                float shown = CellJson.F(CellJson.Get(cab, "shown_cm")); if (shown > 0f) p.AxonShownCm = shown;
                p.AxonRadiusM = CellJson.F(CellJson.Get(cab, "radius_um")) * 1e-6f;
                p.Show = (2f * CellHalf * 0.85f) / (p.AxonShownCm * 0.01f);              // the shown length fills the box
                p.Axon = PhysAxonMesh(p.AxonRadiusM, p.AxonShownCm * 0.01f, 64);
                return p;
            }
            // the organ and its rules
            var rules = new List<PhysRule>();
            if (CellJson.Get(d, "animate") is List<object> an)
                foreach (var a in an)
                {
                    var r = new PhysRule { Part = CellJson.Str(CellJson.Get(a, "part")), Kind = CellJson.Str(CellJson.Get(a, "kind")), Col = p.Col[CellJson.Str(CellJson.Get(a, "col"))],
                                           Wall = CellJson.F(CellJson.Get(a, "wall_ml")), Mean = CellJson.F(CellJson.Get(a, "mean_ml")), Ref = CellJson.F(CellJson.Get(a, "ref")) };
                    float dn = CellJson.F(CellJson.Get(a, "down")); if (dn > 0f) r.Down = dn;
                    // the data's frame is right-handed (glTF), the app's left-handed (z negated, like the meshes): a move vector is (x, y, -z);
                    // a rotation axis is (-x, -y, z) for the same turn seen in the room (T1)
                    if (CellJson.Get(a, "axis") is List<object> ax && ax.Count == 3)
                        r.Axis = r.Kind == "rotate" ? new Vector3(-CellJson.F(ax[0]), -CellJson.F(ax[1]), CellJson.F(ax[2])) : new Vector3(CellJson.F(ax[0]), CellJson.F(ax[1]), -CellJson.F(ax[2]));
                    r.Lo = CellJson.F(CellJson.Get(a, "lo")); if (CellJson.Get(a, "hi") != null) r.Hi = CellJson.F(CellJson.Get(a, "hi"));
                    if (CellJson.Get(a, "pivot") is List<object> pv && pv.Count == 3) { r.HasPivot = true; r.Pivot = new Vector3(CellJson.F(pv[0]), CellJson.F(pv[1]), -CellJson.F(pv[2])); }   // scale about this point (organ frame, glTF: z negated)
                    r.From = PhysHex(CellJson.Get(a, "from") as string, Color.white); r.To = PhysHex(CellJson.Get(a, "to") as string, Color.white);
                    if (r.Kind == "stretch") p.Stretch.Add(r); else rules.Add(r);
                }
            var pcol = CellJson.Get(d, "part_colours") as Dictionary<string, object>;
            var parts = CellJson.Get(m_PhysOrganInfo, "parts") as Dictionary<string, object>; float top = float.MinValue;
            if (parts != null && m_PhysOrganToc != null && p.Hubmap != null)
                foreach (var kv in parts)
                {
                    if (CellJson.Str(CellJson.Get(kv.Value, "organ")) != p.Hubmap || !m_PhysOrganToc.TryGetValue(kv.Key, out var at)) continue;
                    var c = CellJson.Arr(CellJson.Get(kv.Value, "centroid_m")); var col = CellJson.Arr(CellJson.Get(kv.Value, "colour"));
                    var part = new PhysPart { Key = kv.Key, Name = CellJson.Str(CellJson.Get(kv.Value, "part")), Mesh = MechShapes.Surface(m_PhysOrgans, at.off, kv.Key), C = new Vector3(CellJson.F(c[0]), CellJson.F(c[1]), CellJson.F(c[2])),
                                              Colour = col != null && col.Count >= 3 ? new Color(CellJson.F(col[0]), CellJson.F(col[1]), CellJson.F(col[2])) : new Color(0.75f, 0.3f, 0.28f) };
                    if (pcol != null) foreach (var pc2 in pcol) if (part.Name.Contains(pc2.Key)) part.Colour = PhysHex(CellJson.Str(pc2.Value), part.Colour);
                    foreach (var r in rules) if (r.Part == "*" || part.Name.Contains(r.Part)) part.Rules.Add(r);
                    p.Parts.Add(part); top = Mathf.Max(top, part.Mesh.bounds.max.y);
                }
            p.Anchor = new Vector3(0f, top, 0f);
            return p;
        }

        static Mesh PhysAxonMesh(float radiusM, float lengthM, int rings)
        {
            const int seg = 16; var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            for (int i = 0; i <= rings; i++)
                for (int k = 0; k < seg; k++)
                {
                    float a = k * Mathf.PI * 2f / seg, x = -lengthM / 2f + lengthM * i / rings; var dd = new Vector3(0, Mathf.Cos(a), Mathf.Sin(a));
                    v.Add(new Vector3(x, 0, 0) + dd * radiusM); n.Add(dd); c.Add(Color.white);
                }
            for (int i = 0; i < rings; i++) for (int k = 0; k < seg; k++) { int a = i * seg + k, b = i * seg + (k + 1) % seg, a2 = a + seg, b2 = b + seg; t.Add(a); t.Add(a2); t.Add(b); t.Add(b); t.Add(a2); t.Add(b2); }
            var m = new Mesh { name = "HH axon" }; m.SetVertices(v); m.SetNormals(n); m.SetColors(c); m.SetTriangles(t, 0); m.RecalculateBounds(); m.MarkDynamic(); return m;
        }

        Matrix4x4 PhysTraceMatrix(int band) => Matrix4x4.TRS(m_MechBoxPos + m_MechBoxRot * new Vector3(CellHalf + 0.06f, CellHalf - 0.05f - band * (PhysBandH + 0.03f) - PhysBandH, -CellHalf), m_MechBoxRot, Vector3.one);

        void PhysBuildTraces()
        {
            var p = m_Phys;
            for (int b = 0; b < p.Traces.Count; b++)
            {
                var tr = p.Traces[b]; var v = new List<Vector3>(); var c = new List<Color>(); var idx = new List<int>();
                for (int s = 0; s < tr.Cols.Length; s++)
                    for (int i = 0; i < p.Rows.Length; i++)
                    {
                        float x = PhysTraceW * (p.Rows[i][0] / Mathf.Max(1e-6f, p.Rows[p.Rows.Length - 1][0])), y = PhysBandH * Mathf.Clamp01((p.Rows[i][tr.Cols[s]] - tr.Lo) / (tr.Hi - tr.Lo));
                        if (i > 0) { idx.Add(v.Count - 1); idx.Add(v.Count); }
                        v.Add(new Vector3(x, y, 0)); c.Add(tr.Colours[s]);
                    }
                foreach (float y in new[] { 0f, PhysBandH }) { idx.Add(v.Count); v.Add(new Vector3(0, y, 0)); c.Add(new Color(1, 1, 1, 0.25f)); idx.Add(v.Count); v.Add(new Vector3(PhysTraceW, y, 0)); c.Add(new Color(1, 1, 1, 0.25f)); }
                tr.Mesh = new Mesh { name = "phys trace " + b, indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 }; tr.Mesh.SetVertices(v); tr.Mesh.SetColors(c); tr.Mesh.SetIndices(idx, MeshTopology.Lines, 0); tr.Mesh.RecalculateBounds();
                tr.Label = CellText(m_MechUi, Vector3.zero, 0.0092f, TextAlignmentOptions.BottomLeft, new Vector2(PhysTraceW, 0.03f));
                tr.Label.text = tr.Name + "  <alpha=#AA>" + tr.Lo.ToString("0.##") + " to " + tr.Hi.ToString("0.##") + " " + tr.Unit;
            }
            if (m_PhysCursor == null)
            {
                m_PhysCursor = new Mesh { name = "phys cursor" }; m_PhysCursor.SetVertices(new List<Vector3> { Vector3.zero, new Vector3(0, PhysBandH, 0) });
                m_PhysCursor.SetColors(new List<Color> { new Color(0.35f, 0.88f, 1f), new Color(0.35f, 0.88f, 1f) }); m_PhysCursor.SetIndices(new[] { 0, 1 }, MeshTopology.Lines, 0);
            }
        }

        void PhysRelayout()
        {
            if (m_Phys == null) return;
            for (int b = 0; b < m_Phys.Traces.Count; b++) { var M = PhysTraceMatrix(b); if (m_Phys.Traces[b].Label != null) m_Phys.Traces[b].Label.transform.SetPositionAndRotation(M.MultiplyPoint3x4(new Vector3(PhysTraceW / 2f, PhysBandH + 0.004f, 0)), m_MechBoxRot); }
            if (m_MechNetTitle != null) m_MechNetTitle.text = "";   // each curve has its own label; the cyan line is now (said on the time line)
        }

        float[] PhysAt(float t)
        {
            var R = m_Phys.Rows; float tt = Mathf.Clamp(t, R[0][0], R[R.Length - 1][0]);
            int lo = 0, hi = R.Length - 1; while (hi - lo > 1) { int mid = (lo + hi) / 2; if (R[mid][0] <= tt) lo = mid; else hi = mid; }
            float u = R[hi][0] > R[lo][0] ? (tt - R[lo][0]) / (R[hi][0] - R[lo][0]) : 0f; var o = new float[R[lo].Length];
            for (int j = 0; j < o.Length; j++) o[j] = Mathf.Lerp(R[lo][j], R[hi][j], u);
            if (m_Phys.PhaseCol >= 0) o[m_Phys.PhaseCol] = R[lo][m_Phys.PhaseCol];   // a phase is a label, never interpolated
            return o;
        }

        void PhysFrame(float dt)
        {
            var p = m_Phys; m_MechFramed = Time.frameCount;
            if (p.Playing) p.T += dt * p.Speed;
            float tm = Mathf.Repeat(p.T, p.Period), tShown = Mathf.Min(tm, p.RunEnd);
            var boxOnly = Matrix4x4.TRS(m_MechBoxPos, m_MechBoxRot, Vector3.one * (2 * CellHalf));
            Shader.SetGlobalMatrix("_CellBoxW2L", boxOnly.inverse); Shader.SetGlobalVector("_CellRegion", Vector4.zero);
            Shader.SetGlobalVector("_CellCut", new Vector4(0, 0, 0, 1)); Shader.SetGlobalVector("_CellMito", new Vector4(0, 0, 0, 1));
            var bounds = new Bounds(m_MechBoxPos, Vector3.one * 3f); int draws = 0, tris = 0;
            var level = Matrix4x4.TRS(m_MechBoxPos, m_MechBoxRot * m_MechUser, Vector3.one * (p.Show * p.Zoom));
            float[] now = PhysAt(Mathf.Min(tShown, p.Rows[p.Rows.Length - 1][0]));
            if (p.Organ == "axon")
            {
                int k = Mathf.Clamp(Mathf.RoundToInt(tShown / Mathf.Max(1e-4f, p.SnapT.Count > 1 ? p.SnapT[1] - p.SnapT[0] : 0.05f)), 0, p.SnapV.Count - 1); var V = p.SnapV[k];
                var cols = new Color[p.Axon.vertexCount]; int seg = 16, rings = cols.Length / seg - 1; float x0 = (p.CableX[p.CableX.Length - 1] - p.AxonShownCm) / 2f;
                for (int i = 0; i <= rings; i++)
                {
                    float xcm = x0 + p.AxonShownCm * i / rings, fi = xcm / (p.CableX[1] - p.CableX[0]); int a = Mathf.Clamp((int)fi, 0, V.Length - 2);
                    float mv = Mathf.Lerp(V[a], V[a + 1], Mathf.Clamp01(fi - a)), u = Mathf.Clamp01((mv + 80f) / 120f);
                    var c = Color.Lerp(new Color(0.16f, 0.22f, 0.45f), new Color(0.75f, 0.97f, 1f), u * u);
                    for (int s = 0; s < seg; s++) cols[i * seg + s] = c;
                }
                p.Axon.colors = cols;
                var mpb = new MaterialPropertyBlock(); mpb.SetMatrix(CellMId, level); mpb.SetColor(CellColorId, Color.white); mpb.SetVector(CellFlagsId, new Vector4(0, 0, 0, 1)); mpb.SetVector(CellFlags2Id, Vector4.zero); mpb.SetFloat(CellGlowId, 0f);
                m_MechScratch[0] = Matrix4x4.identity; CellSubmit(new RenderParams(m_MechSurf) { matProps = mpb, worldBounds = bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, p.Axon, m_MechScratch, 1);
                draws++; tris += (int)(p.Axon.GetIndexCount(0) / 3);
                p.Phase = tm > p.RunEnd ? "the axon is back at rest; the next impulse follows" : "the impulse runs along the axon (the bright band); time slowed for the eye";
            }
            else
            {
                Vector3 stretch = Vector3.one;
                foreach (var r in p.Stretch) { float f = now[r.Col] / Mathf.Max(1e-6f, r.Ref); stretch = new Vector3(Mathf.Sqrt(1f + (1f - r.Down) * f), 1f + r.Down * f, Mathf.Sqrt(1f + (1f - r.Down) * f)); }
                foreach (var part in p.Parts)
                {
                    float s = 1f; part.Lit = 0f; var move = Vector3.zero; bool visible = true; var colour = part.Colour; var rot = Quaternion.identity; Vector3 pivot = part.C;
                    foreach (var r in part.Rules)
                    {
                        if (r.Kind == "move") move += r.Axis * now[r.Col];
                        else if (r.Kind == "visible") visible &= now[r.Col] > 0.5f;
                        else if (r.Kind == "colour") colour = Color.Lerp(r.From, r.To, Mathf.Clamp01((now[r.Col] - r.Lo) / (r.Hi - r.Lo)));   // e.g. a red cell from venous to arterial red
                        else if (r.Kind == "rotate") { float deg = r.Axis.magnitude * now[r.Col]; if (deg != 0f) rot = Quaternion.AngleAxis(deg, r.Axis.normalized) * rot; }
                        else
                        if (r.HasPivot) pivot = r.Pivot;
                        if (r.Kind == "volume") s *= Mathf.Pow(Mathf.Max(0f, now[r.Col] + r.Wall) / Mathf.Max(1e-6f, r.Mean + r.Wall), 1f / 3f);
                        else if (r.Kind == "scale") s *= now[r.Col];
                        else if (r.Kind == "light") part.Lit = Mathf.Max(part.Lit, Mathf.Clamp01(now[r.Col]));
                    }
                    if (!visible) continue;
                    var m = Matrix4x4.Translate(move) * Matrix4x4.Translate(p.Anchor) * Matrix4x4.Scale(stretch) * Matrix4x4.Translate(-p.Anchor) * Matrix4x4.Translate(pivot) * Matrix4x4.Rotate(rot) * Matrix4x4.Scale(Vector3.one * s) * Matrix4x4.Translate(-pivot);
                    var mpb = new MaterialPropertyBlock(); mpb.SetMatrix(CellMId, level); mpb.SetColor(CellColorId, colour); mpb.SetVector(CellFlagsId, Vector4.zero); mpb.SetVector(CellFlags2Id, Vector4.zero);
                    mpb.SetFloat(CellGlowId, part.Lit * 0.9f); mpb.SetColor(CellEmisId, new Color(0.02f, 0.02f, 0.02f, 1));
                    m_MechScratch[0] = m; CellSubmit(new RenderParams(m_MechSurf) { matProps = mpb, worldBounds = bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, part.Mesh, m_MechScratch, 1);
                    draws++; tris += (int)(part.Mesh.GetIndexCount(0) / 3);
                }
                p.Phase = p.PhaseCol >= 0 && p.PhaseNames != null ? p.PhaseNames[Mathf.Clamp((int)now[p.PhaseCol], 0, p.PhaseNames.Length - 1)] : "";
            }
            {
                var mpb = new MaterialPropertyBlock(); mpb.SetMatrix(CellMId, Matrix4x4.identity); mpb.SetColor(CellColorId, Color.white); mpb.SetVector(CellFlagsId, new Vector4(0, 0, 0, 1)); mpb.SetVector(CellFlags2Id, new Vector4(1, 0, 1, 0));
                var rp = new RenderParams(m_MechLines) { matProps = mpb, worldBounds = bounds, layer = gameObject.layer };
                Graphics.RenderMesh(rp, m_MechBoxLines, 0, boxOnly); draws++;
                float frac = Mathf.Clamp01((Mathf.Min(tShown, p.Rows[p.Rows.Length - 1][0]) - p.Rows[0][0]) / Mathf.Max(1e-6f, p.Rows[p.Rows.Length - 1][0] - p.Rows[0][0]));
                for (int b = 0; b < p.Traces.Count; b++) { var M = PhysTraceMatrix(b); Graphics.RenderMesh(rp, p.Traces[b].Mesh, 0, M); Graphics.RenderMesh(rp, m_PhysCursor, 0, M * Matrix4x4.Translate(new Vector3(PhysTraceW * frac, 0, 0))); draws += 2; }
            }
            m_MechLastTris = tris; m_MechLastDraws = draws;
            if (m_MechUi != null)
            {
                m_MechTitle.text = "<b>" + p.Name + "</b>" + (CellPerfShown ? "\n<size=65%>" + Mathf.RoundToInt(1f / Mathf.Max(1e-3f, Time.smoothDeltaTime)) + " FPS   " + draws + " draws   " + (tris / 1000) + "k triangles</size>" : "");
                var sb = new StringBuilder();
                if (p.Phase.Length > 0) sb.Append("<b>NOW</b>  " + p.Phase + "\n\n");
                sb.Append("<b>CHECKED</b> against published values\n<size=90%>" + p.Checks + "</size>");
                if (p.Notes.Length > 0) sb.Append("<size=85%>" + p.Notes + "</size>");
                sb.Append("\n<size=85%><b>WHAT YOU SEE</b>  " + p.Label + "</size>\n");
                if (!string.IsNullOrEmpty(p.Human)) sb.Append("\n<size=85%>" + p.Human + "</size>\n");
                sb.Append("\n<size=70%><alpha=#99>" + p.Src + "<alpha=#FF></size>");
                m_MechSide.text = sb.ToString();
                m_MechEvents.text = PhysTime(tShown, p) + " of " + PhysTime(p.RunEnd, p) + (p.Speed != 1f ? "   (" + (p.TimeUnit == "ms" ? (1000f / p.Speed).ToString("N0") + "x slower than real" : p.Speed < 1f ? (1f / p.Speed).ToString("0.#") + "x slower than real" : p.Speed.ToString("0.#") + "x faster than real") + ")" : "   (real time)") + (p.Playing ? "" : "   PAUSED") + "   <alpha=#AA>the cyan line on the curves is now";
                m_MechScale.text = p.Organ == "axon" ? "axon " + (p.AxonRadiusM * 2e3f).ToString("0.00") + " mm thick, " + p.AxonShownCm.ToString("0") + " cm shown (x" + (p.Show * p.Zoom).ToString("0.#") + ")" : "x" + (p.Show * p.Zoom).ToString("0.0") + " of true size";
                m_MechHover.gameObject.SetActive(false);
            }
        }

        /// <summary>Model time in words: ms or s as the model runs, but hours and days for slow processes (an immune response, a day's rhythm).</summary>
        static string PhysTime(float t, PhysScene p)
        {
            if (p.TimeUnit == "ms") return t.ToString("0.00") + " ms";
            if (p.TimeUnit == "s" && p.RunEnd > 3f * 86400f) return "day " + (t / 86400f).ToString("0.0");
            if (p.TimeUnit == "s" && p.RunEnd > 3f * 3600f) return (t / 3600f).ToString("0.0") + " h";
            return t.ToString("0.00") + " " + p.TimeUnit;
        }

        void PhysStop()
        {
            if (m_Phys == null) return;
            foreach (var t in m_Phys.Traces) if (t.Mesh != null) Destroy(t.Mesh);
            foreach (var part in m_Phys.Parts) if (part.Mesh != null) Destroy(part.Mesh);
            if (m_Phys.Axon != null) Destroy(m_Phys.Axon);
            m_Phys = null;
        }
    }
}
