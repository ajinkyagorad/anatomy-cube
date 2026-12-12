using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// Pipeline warm-up at film load (0.2.64; owner's headset reading of 0.2.63, Krebs: "when it goes to the sarcomere / inside the
    /// fibre, it just freezes").
    ///
    /// On Vulkan (the headset) a draw is a pipeline: shader variant + blend / depth / cull / colour mask / polygon offset + the mesh's
    /// vertex layout + the render pass. The driver builds that pipeline the first time a draw needs it, on the frame that needs it,
    /// and on a Quest that is milliseconds per pipeline. A film has many: every fade of a level runs through its own materials (faint
    /// level with its depth-first twin, fading with depth, opaque), each with and without discard, culled and two-sided, polygon
    /// offset copies (made the first time a draw asked for one), the packed bundles' front and back passes and the packed blocks'
    /// closed pieces, over three or four vertex layouts. Until 0.2.63 each was first used where the film first needed it: the
    /// fades into the fibres, the myofibrils and the sarcomere put a dozen or more new pipelines (and new materials) in a few frames.
    ///
    /// Now, while the film loads (before its first frame): a dry run of the film's own draw choice (CellDrawAll in collect mode, the
    /// same code) at 24 times in every sentence, each draw also at the alphas of each kind of fade (faint, fading, solid), with what
    /// changes from frame to frame (counts, two-state copies, sims) taken as present; every (material, vertex layout) found, plus
    /// the lines, the dot clouds and atoms, and the film's panel renderers, is drawn once as a point (scale 1e-6: no pixel) in the
    /// eye's own pass, a few dozen a frame. The materials a draw may ask for are all made then.
    ///
    /// The frame budget tracks every (material state, vertex layout) the film submits after its load (CellPsoUse) and every
    /// renderer seen by the eye: one not warmed at load fails the step it appears in (-cellNoWarm: no warm-up, the bite).
    /// </summary>
    public partial class AnatomyCubeSection
    {
        /// <summary>-cellNoWarm: no pipeline warm-up at film load (the 0.2.63 behaviour; the frame budget's check must fail).</summary>
        public static bool CellWarmOff;
        /// <summary>Dry-run times per sentence, and pipeline warm draws per frame while the film loads.</summary>
        const int CellWarmSamples = 24, CellWarmPerFrame = 48;
        static readonly float[] s_CellWarmAlphas = { -1f, 0.3f, 0.8f, 1f };   // (-1: the level's own alpha at that time)

        // ---- keys: material state x vertex layout ----------------------------------------------------------------------------------

        readonly Dictionary<Material, int> m_PsoMat = new Dictionary<Material, int>();
        readonly Dictionary<ulong, int> m_PsoLayout = new Dictionary<ulong, int>();
        readonly Dictionary<string, int> m_PsoSig = new Dictionary<string, int>();
        readonly List<string> m_PsoSigNames = new List<string>();
        static readonly string[] s_PsoProps = { "_SrcBlend", "_DstBlend", "_ZWrite", "_ZTest", "_Cull", "_ColorMask", "_OffsetFactor", "_OffsetUnits", "_SrcBlendA", "_DstBlendA", "_BlendOp" };

        int PsoSigId(string s)
        {
            if (!m_PsoSig.TryGetValue(s, out int id)) { id = m_PsoSig.Count; m_PsoSig[s] = id; m_PsoSigNames.Add(s); }
            return id;
        }

        /// <summary>What decides a material's pipeline: shader, enabled keywords, instancing, the render-state properties. Made once per
        /// material (materials are never changed after they are made, except by the self-test's counting renders, which put them back).</summary>
        int PsoMatId(Material m)
        {
            if (m_PsoMat.TryGetValue(m, out int id)) return id;
            var sb = new StringBuilder(m.shader != null ? m.shader.name : "?");
            var kw = m.shaderKeywords; Array.Sort(kw, StringComparer.Ordinal);
            foreach (var k in kw) sb.Append(' ').Append(k);
            if (m.enableInstancing && CellInstancing) sb.Append(" INSTANCING");
            foreach (var p in s_PsoProps) if (m.HasProperty(p)) sb.Append(' ').Append(p).Append('=').Append(m.GetFloat(p).ToString(System.Globalization.CultureInfo.InvariantCulture));
            id = PsoSigId("M " + sb); m_PsoMat[m] = id; return id;
        }

        /// <summary>A mesh's vertex layout (attributes, formats, streams), index format and topology; -1 while it is empty.</summary>
        int PsoLayoutId(Mesh mesh)
        {
            // (no allocation, no per-mesh cache: the layout is read from the mesh each time - films make and drop many meshes)
            if (mesh.vertexCount == 0) return -1;
            int n = mesh.vertexAttributeCount; ulong h = 1469598103934665603UL;
            for (int i = 0; i < n; i++)
            {
                var a = mesh.GetVertexAttribute(i);
                h = (h ^ (ulong)((int)a.attribute * 1000003 + (int)a.format * 131 + a.dimension * 7 + a.stream)) * 1099511628211UL;
            }
            var topo = mesh.subMeshCount > 0 ? mesh.GetTopology(0) : MeshTopology.Triangles;
            h = (h ^ (ulong)((int)mesh.indexFormat * 17 + (int)topo)) * 1099511628211UL;
            if (m_PsoLayout.TryGetValue(h, out int id)) return id;
            var sb = new StringBuilder("L");
            foreach (var a in mesh.GetVertexAttributes()) sb.Append(' ').Append(a.attribute).Append(':').Append(a.format).Append('x').Append(a.dimension).Append('@').Append(a.stream);
            sb.Append(' ').Append(mesh.indexFormat).Append(' ').Append(topo);
            id = PsoSigId(sb.ToString()); m_PsoLayout[h] = id; return id;
        }

        static long PsoKey(int mat, int layout) => (long)mat << 32 | (uint)layout;
        string PsoName(long key) => m_PsoSigNames[(int)(key >> 32)].Substring(2) + " | " + m_PsoSigNames[(int)(key & 0xffffffff)].Substring(2);

        // ---- collect (the dry run) and warm --------------------------------------------------------------------------------------

        bool m_PsoCollect;
        /// <summary>Not tracked: the self-test's own diagnostics (other ways of drawing, never in the app), and the warm-up's own frames.</summary>
        bool m_PsoPause, m_CellWarming;
        readonly Dictionary<long, (Material mat, Mesh mesh, int sub)> m_PsoFound = new Dictionary<long, (Material, Mesh, int)>();
        readonly List<Material> m_PsoScratch = new List<Material>(8);
        /// <summary>This film's pipelines warmed at load, and every pipeline the film used since its load (the budget's tracking).</summary>
        readonly HashSet<long> m_PsoWarm = new HashSet<long>(), m_PsoUsed = new HashSet<long>();
        /// <summary>Renderers' pipelines (panels, text, pictures): seen by the eye at any time since the app started, or warmed.</summary>
        readonly HashSet<long> m_PsoRendSeen = new HashSet<long>();
        /// <summary>The budget's counters: pipelines first used since the last read, with their names (the first few).</summary>
        public int CellPsoFirstUses; readonly List<string> m_PsoFirstNames = new List<string>();
        /// <summary>The last film load's warm-up: pipelines warmed, dry-run and warm milliseconds, frames.</summary>
        public int CellWarmPipelines { get; private set; }
        public double CellWarmMs { get; private set; }
        int m_CellWarmFrames;
        Mesh m_PsoLinesMesh, m_PsoAtomsMesh;

        void PsoNote(Material m, Mesh mesh, int sub = 0)
        {
            if (m == null || mesh == null) return;
            int l = PsoLayoutId(mesh); if (l < 0) return;
            long k = PsoKey(PsoMatId(m), l);
            if (!m_PsoFound.ContainsKey(k)) m_PsoFound[k] = (m, mesh, sub);
        }

        /// <summary>Collect mode, from CellDrawAll: the materials one draw may be drawn with now, on every mesh it may draw.</summary>
        void PsoNoteDraw(CellularFilm.Draw d, List<Material> mats)
        {
            void Mesh1(Mesh mesh) { if (mesh != null) foreach (var m in mats) PsoNote(m, mesh); }
            Mesh1(d.Mesh); Mesh1(d.Thin); Mesh1(CellularFilm.LodProxyOf(d.Mesh)); Mesh1(CellularFilm.LodProxyOf(d.Thin));   // (and the live LOD's stand-ins)
            if (d.Perf == null) return;
            var vs = new List<CellularFilm.PerfVariant>(d.Perf.Lods); if (d.Perf.Base != null) vs.Add(d.Perf.Base); if (d.Perf.ThinBase != null) vs.Add(d.Perf.ThinBase);
            foreach (var v in vs)
            {
                Mesh1(v.Mesh);
                if (v.ChunkMesh != null) foreach (var c in v.ChunkMesh) Mesh1(c);
                if (v.GroupMesh != null) foreach (var g in v.GroupMesh) Mesh1(g);
            }
        }

        /// <summary>From CellSubmit: a draw while the frame budget measures (first use since the film loaded is counted).</summary>
        void PsoUse(Material m, Mesh mesh)
        {
            if (m == null || mesh == null || m_PsoPause || m_CellWarming) return;
            int l = PsoLayoutId(mesh); if (l < 0) return;
            long k = PsoKey(PsoMatId(m), l);
            if (m_PsoUsed.Add(k)) { CellPsoFirstUses++; if (m_PsoFirstNames.Count < 12) m_PsoFirstNames.Add("film: " + m.name + " on " + mesh.name + " [" + PsoName(k) + "]"); }
        }

        /// <summary>While the frame budget measures: every renderer the eye saw last frame whose pipeline was never seen before.</summary>
        readonly List<Material> m_PsoRendMats = new List<Material>(4);
        readonly List<Renderer> m_PsoRendList = new List<Renderer>(512), m_PsoRendTmp = new List<Renderer>(256);
        void PsoScanRenderers()
        {
            if (m_PsoPause) return;
            // (the film's own renderers - its panels, texts, cards, diagram, pool texts - read into a kept list: no allocation, so the
            //  measure leaves the film's GC count alone)
            m_PsoRendList.Clear();
            void Add(Transform root) { if (root == null) return; root.GetComponentsInChildren(false, m_PsoRendTmp); m_PsoRendList.AddRange(m_PsoRendTmp); }
            Add(m_CellUi); Add(m_CellCardRoot); if (m_CellSideProto != null) Add(m_CellSideProto.transform);
            foreach (var t in m_CueTags) if (t != null) Add(t.transform);
            foreach (var t in m_CellFocusTexts) if (t != null) Add(t.transform);
            foreach (var t in m_CellCallouts) if (t != null) Add(t.transform);
            foreach (var r in m_PsoRendList)
            {
                if (r == null || !r.enabled || !r.isVisible || r is ParticleSystemRenderer) continue;
                Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;
                if (mesh == null) continue;
                int l = PsoLayoutId(mesh); if (l < 0) continue;
                r.GetSharedMaterials(m_PsoRendMats);
                foreach (var m in m_PsoRendMats)
                {
                    if (m == null) continue;
                    long k = PsoKey(PsoMatId(m), l);
                    if (m_PsoRendSeen.Add(k)) { CellPsoFirstUses++; if (m_PsoFirstNames.Count < 12) m_PsoFirstNames.Add("renderer: " + r.name + " " + m.name + " [" + PsoName(k) + "]"); }
                }
            }
        }
        /// <summary>The first-use names gathered since the last call (and cleared).</summary>
        string PsoTakeNames() { var s = string.Join("; ", m_PsoFirstNames); m_PsoFirstNames.Clear(); return s; }

        /// <summary>The meshes the line ribbons and the atoms draw are filled per frame (empty at load): small stand-ins with the
        /// same vertex layout (position + colour; position + colour + uv).</summary>
        void PsoStandIns()
        {
            if (m_PsoLinesMesh != null) return;
            var v = new List<Vector3> { Vector3.zero, Vector3.right, Vector3.up }; var c = new List<Color32> { Color.white, Color.white, Color.white };
            m_PsoLinesMesh = new Mesh { name = "Cellular warm-up stand-in (lines)" }; m_PsoLinesMesh.SetVertices(v); m_PsoLinesMesh.SetColors(c); m_PsoLinesMesh.SetTriangles(new[] { 0, 1, 2 }, 0, false);
            m_PsoAtomsMesh = new Mesh { name = "Cellular warm-up stand-in (atoms)" };
            m_PsoAtomsMesh.vertices = v.ToArray(); m_PsoAtomsMesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up }; m_PsoAtomsMesh.colors32 = c.ToArray(); m_PsoAtomsMesh.triangles = new[] { 0, 1, 2 };
        }

        /// <summary>What the film's panels used to make the first time a sentence needed it (the budget's bite run, 0.2.64: up to 47
        /// objects at once - the mechanism diagram with its texts at the first molecule sentence, a text from a pool): made now.
        /// Text objects are made active (their mesh is made then) and put away. The pools' sizes: what CellDrawCues /
        /// CellDrawRings / CellDrawCallouts can show at once (cue tags 8, cue words 4; focus texts: the sentence's groups, 6).</summary>
        void CellPrefillUi(CellularFilm film)
        {
            while (m_CueTags.Count < CueMaxActive) CellNewCueTag().gameObject.SetActive(false);
            if (m_CellSubRoot != null) while (m_CueScreens.Count < 4) CellNewCueScreen().gameObject.SetActive(false);
            while (m_CellFocusTexts.Count < 6) CellNewFocusText().gameObject.SetActive(false);
            while (m_CellCallouts.Count < 24) CellNewCallout().gameObject.SetActive(false);
            if (film.Diagram != null && !m_CellDiags.ContainsKey(film))
            {
                CellDiagPanel p = null;
                try { p = CellBuildDiagram(film); }
                catch (Exception e) { Debug.LogException(e); Debug.LogWarning("[Cellular] " + film.Id + ": its diagram could not be built; the film plays without it"); film.Diagram = null; }
                m_CellDiags[film] = p;
                if (p != null) p.Root.gameObject.SetActive(false);   // (shown by CellDrawDiagram when the molecules are)
            }
        }

        /// <summary>The film's renderers (panels, cards, text, pictures, stage cubes): every one with a mesh, shown or not.</summary>
        void PsoNoteRenderers()
        {
            var roots = new List<Transform>(); if (m_CellUi != null) roots.Add(m_CellUi);
            if (m_CellCardRoot != null) roots.Add(m_CellCardRoot);
            if (m_CellSideProto != null) roots.Add(m_CellSideProto.transform);
            foreach (var root in roots)
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer) continue;
                    Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;
                    if (mesh == null || mesh.vertexCount == 0) continue;
                    var ms = r.sharedMaterials;
                    for (int s = 0; s < ms.Length; s++)
                    {
                        if (ms[s] == null) continue;
                        int l = PsoLayoutId(mesh); if (l < 0) continue;
                        long k = PsoKey(PsoMatId(ms[s]), l) | 1L << 62;   // (a renderer's: kept apart from the film's own submits)
                        if (!m_PsoFound.ContainsKey(k)) m_PsoFound[k] = (ms[s], mesh, Math.Min(s, mesh.subMeshCount - 1));
                    }
                }
        }

        /// <summary>
        /// At film load (CellPreload, before the film's first frame): the dry run, then every pipeline it found drawn once, a few dozen
        /// a frame. The film's own state (time, sentence, view) is put back; nothing of it is drawn (the film is not active yet).
        /// </summary>
        IEnumerator CellWarmFilm(CellularFilm film)
        {
            m_PsoWarm.Clear(); m_PsoUsed.Clear(); m_PsoFound.Clear(); CellWarmPipelines = 0; CellWarmMs = 0; m_CellWarmFrames = 0;
            // (the caches forget what a film before this one destroyed)
            foreach (var k in new List<Material>(m_PsoMat.Keys)) if (k == null) m_PsoMat.Remove(k);
            if (CellWarmOff || film == null) yield break;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            // (the view exactly as it was - a glide from the body map included - is put back afterwards)
            float keepT = CellTime; int keepLod = m_CellLod; bool keepGuided = CellGuided; double keepZoom = m_CellZoom; var keepUser = m_CellUser;
            var kT = m_CellT; var kD = m_CellD; var kDir = m_CellDir; var kST = m_CellST; var kSD = m_CellSD; var kSDir = m_CellSDir; var kFrom = m_CellEaseFrom; float kU = m_CellEaseU;
            CellGuided = true; m_CellZoom = 1.0; m_CellLod = 0; m_CellUser = Quaternion.identity;
            if (!m_CellPlaced) CellPlaceBox();
            m_PsoCollect = true;
            try
            {
                foreach (var sg in film.Segs)
                    for (int k = 0; k < CellWarmSamples; k++)
                    {
                        CellTime = sg.Start + sg.Dur * (k + 0.5f) / CellWarmSamples;
                        CellFilmTick(); CellSettle(); CellUpdateMatrices(); film.ApplyFades(m_CellSD, CellTime);
                        CellDrawAll(); CellDrawPoints();
                    }
            }
            finally
            {
                m_PsoCollect = false;
                // (the view as it was: the sentence is entered again on the next frame, as after a seek)
                CellTime = keepT; m_CellSeg = -1; m_CellLod = keepLod; CellGuided = keepGuided; m_CellZoom = keepZoom; m_CellUser = keepUser;
                m_CellT = kT; m_CellD = kD; m_CellDir = kDir; m_CellST = kST; m_CellSD = kSD; m_CellSDir = kSDir; m_CellEaseFrom = kFrom; m_CellEaseU = kU;
                CellUpdateMatrices(); film.ApplyFades(m_CellSD, CellTime);
            }
            // what the per-frame code fills (lines, atoms on demand) and the renderers of the film's panels
            PsoStandIns();
            foreach (var m in new[] { m_CellLine, m_CellLineTop, m_CellLineUi }) PsoNote(m, m_PsoLinesMesh);
            PsoNote(m_CellAtomMat, m_PsoAtomsMesh);
            foreach (var ps in film.Points) foreach (var part in ps.Parts) PsoNote(m_CellAtomMat, part.mesh);
            CellPrefillUi(film);
            PsoNoteRenderers();
            double dryMs = CellMsSince(t0);
            // drawn once each: a point in front of the eye (no pixel), in the eye's own pass
            var head = CellHead; Vector3 at = head != null ? head.position + head.forward * 1.0f : m_CellBoxPos;
            var mpb = new MaterialPropertyBlock(); mpb.SetMatrix(CellMId, Matrix4x4.identity); mpb.SetColor(CellColorId, Color.clear);
            mpb.SetVector(CellFlagsId, Vector4.zero); mpb.SetVector(CellFlags2Id, new Vector4(1, 0, 1, 0));
            var one = new[] { Matrix4x4.TRS(at, Quaternion.identity, Vector3.one * 1e-6f) };
            var bounds = new Bounds(at, Vector3.one * 0.5f);
            int n = 0; long w0 = System.Diagnostics.Stopwatch.GetTimestamp(); double warmMs = 0;
            m_CellWarming = true;
            try
            {
            foreach (var kv in m_PsoFound)
            {
                var (mat, mesh, sub) = kv.Value;
                var rp = new RenderParams(mat) { matProps = mpb, worldBounds = bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                if ((kv.Key & 1L << 62) != 0) { Graphics.RenderMesh(rp, mesh, sub, one[0]); m_PsoRendSeen.Add(kv.Key & ~(1L << 62)); }
                else { if (CellInstancing) Graphics.RenderMeshInstanced(rp, mesh, 0, one, 1); else Graphics.RenderMesh(rp, mesh, 0, one[0]); m_PsoWarm.Add(kv.Key); }
                if (++n % CellWarmPerFrame == 0)
                {
                    warmMs += CellMsSince(w0); m_CellWarmFrames++; yield return null; w0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (film != m_Cell) yield break;
                }
            }
            warmMs += CellMsSince(w0); yield return null; m_CellWarmFrames++;
            }
            finally { m_CellWarming = false; m_PsoUsed.UnionWith(m_PsoWarm); }
            CellWarmPipelines = n; CellWarmMs = dryMs + warmMs;
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture, "[Cellular] pipelines warmed {0}: {1} (film draws {2}, renderers {3}; {4} materials, {5} vertex layouts), dry run {6:F0} ms, warm draws {7:F0} ms over {8} frames",
                film.Id, n, m_PsoWarm.Count, n - m_PsoWarm.Count, m_PsoMat.Count, m_PsoLayout.Count, dryMs, warmMs, m_CellWarmFrames));
        }
    }
}
