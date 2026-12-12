using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// Packed bundles (0.2.63; owner's headset reading of 0.2.62, Krebs FASCICLES: about 30 FPS with 124k triangles - the cost is per
    /// pixel). The fibre bundle of the fascicle and fibre steps of every muscle film (Krebs s3/s4, glycolysis g3/g4, beta-oxidation
    /// s3/s4, electron transport et2b/et3, pentose q2/q3) was ONE opaque two-sided mesh with a depth-first pass: the frame budget's
    /// per-draw count (-cellBudgetDraws) gave 1.0 - 2.9 fragments rasterised per eye pixel for it leaning in, of which 0.05 - 0.18
    /// were shaded: every fibre's far end, its walls turned away from the eye and every wall behind its neighbours, each twice.
    ///
    /// A fibre is a CLOSED surface. Its back faces (turned away from the eye) can be seen only along a line that is already inside
    /// the fibre where it comes into the drawn space - through the view region's surface or the near plane, where the region cuts it
    /// open. Any other line enters the fibre through one of its own front faces first, which is drawn and hides it. So such a mesh
    /// is drawn twice: front faces only, then back faces only, and in that second pass a closed part (a fibre) the eye cannot look
    /// into is dropped in the vertex shader, for each eye (AnatomyCellular.shader CellBundleOpen). Front + back is Cull Off: the
    /// picture is the same; the back faces nobody can see are not rasterised.
    ///
    /// What each vertex needs is made once per mesh at load (PrepBundle): the closed parts (welded positions, every edge on exactly
    /// two triangles), each wound outward (its triangles turned consistently, then all of it if its volume came out negative), and
    /// per vertex its part's box (uv1.xyz centre, uv2.xyz half size; uv1.w = 1 closed). A part that is not closed keeps both faces
    /// (uv1.w = 0). Turning a triangle round changes nothing seen anywhere else: every Cellular surface is lit two-sided.
    /// -cellNoBundle draws them as before (Cull Off), for the proof pictures and the measure.
    /// </summary>
    public sealed partial class CellularFilm
    {
        /// <summary>A mesh with at least this many triangles may be a packed bundle (small things gain nothing from a second pass).</summary>
        public const int BundleMinTris = 1000;
        /// <summary>-cellNoBundle: no bundle draws at all (the meshes are not even prepared).</summary>
        public static bool BundleOff;
        /// <summary>Meshes prepared, and how many of their parts are closed / not (for the log and the self-test).</summary>
        public int BundleMeshes, BundleClosedParts, BundleOpenParts; public double BundlePrepMs;
        readonly Dictionary<Mesh, int> s_BundleDone = new Dictionary<Mesh, int>();   // mesh -> closed parts (prepared once)

        /// <summary>After the film is built: every opaque two-sided mesh big enough (and used by no other kind of draw) is prepared,
        /// its chunk pieces cut again from the prepared mesh; draws with at least one closed part become bundle draws.</summary>
        public void PrepBundles() { var e = PrepBundlesSteps(); while (e.MoveNext()) { } }

        /// <summary>The same, one mesh per step (the loader yields a frame between them: no single long frame while a film opens).</summary>
        public System.Collections.IEnumerator PrepBundlesSteps()
        {
            // (0.2.65: the fibre bundles of the fascicle level become fascicle bodies first; what they replace is never drawn)
            if (!FasciclesOld) { var fs = FasciclesSteps(); while (fs.MoveNext()) yield return null; }
            MakeLodProxies(); yield return null;   // (the live LOD's stand-ins: made here, never in a step)
            if (BundleOff) yield break;
            double ms = 0; long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var other = new HashSet<Mesh>();
            foreach (var d in Draws) if (!BundleCandidate(d)) foreach (var m in BundleMeshesOf(d)) other.Add(m);
            foreach (var d in Draws)
            {
                if (!BundleCandidate(d)) continue;
                bool shared = false; foreach (var m in BundleMeshesOf(d)) if (other.Contains(m)) shared = true;
                if (shared) continue;
                int closed = 0;
                foreach (var m in BundleMeshesOf(d))
                {
                    closed += PrepBundle(m);
                    ms += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    yield return null;
                    t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                }
                if (closed == 0) { d.BundleOpen = true; continue; }   // (open tubes, glycolysis: only the depth-first pass is left out)
                d.Bundle = true;
                if (d.Perf != null)
                {
                    // the chunk pieces were cut before: cut again (same ranges) so that they carry the parts and the turned triangles
                    foreach (var v in BundleVariants(d.Perf)) if (v.ChunkMesh != null) { v.DestroyPieces(); v.BuildPieces(); }
                }
            }
            BundlePrepMs = ms + (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            var names = new System.Text.StringBuilder(); foreach (var d in Draws) if (d.Bundle || d.BundleOpen) names.Append(names.Length > 0 ? "; " : "").Append(d.Name).Append(d.BundleOpen ? " (no closed part: no depth-first pass only)" : "");
            Debug.Log($"[Cellular] packed bundles {Id}: {names} ({BundleMeshes} meshes, {BundleClosedParts} closed parts, {BundleOpenParts} not closed, {BundlePrepMs:F0} ms of main thread in all, one mesh per frame)");
        }

        static bool BundleCandidate(Draw d) =>
            d.Mesh != null && !d.Retired && !d.FibBody && !d.FibCap && !d.Transparent && !d.Additive && !d.Bubble && !d.Cut && !d.MitoClip && d.HoleR <= 0f && d.Lattice == null && !d.Moves && !d.Closed
            && d.StateHide == null && d.Prot == null && d.Met < 0 && d.Product == null && d.Mesh.GetIndexCount(0) / 3 >= BundleMinTris;

        static IEnumerable<PerfVariant> BundleVariants(DrawPerf p)
        {
            if (p.Base != null) yield return p.Base;
            if (p.ThinBase != null) yield return p.ThinBase;
            foreach (var v in p.Lods) yield return v;
        }

        static IEnumerable<Mesh> BundleMeshesOf(Draw d)
        {
            if (d.Mesh != null) yield return d.Mesh;
            if (d.Thin != null) yield return d.Thin;
            if (d.Full != null) yield return d.Full;
            if (d.Perf != null) foreach (var v in BundleVariants(d.Perf)) if (v.Mesh != null) yield return v.Mesh;
        }

        /// <summary>Finds the closed parts of one mesh, winds each outward, and writes every vertex's part (uv1, uv2). Returns the
        /// number of closed parts (0: nothing written; the mesh is left exactly as it was).</summary>
        public int PrepBundle(Mesh m)
        {
            if (m == null || !m.isReadable || m.subMeshCount != 1 || m.GetTopology(0) != MeshTopology.Triangles) return 0;
            if (s_BundleDone.TryGetValue(m, out int known)) return known;
            var v = m.vertices; var t = m.triangles; int nv = v.Length, nt = t.Length / 3;
            if (nv == 0 || nt == 0) { s_BundleDone[m] = 0; return 0; }
            // welded positions (normals and uvs split a corner into several vertices; the surface is one): 21 bits per axis over
            // the mesh's box, packed into one key (no tuple keys: this runs over every vertex of every bundle mesh at load)
            var bmin = m.bounds.min; var size = m.bounds.size; float span = Mathf.Max(size.x, Mathf.Max(size.y, size.z)), q = Mathf.Max(1e-12f, span / 2000000f);
            var weld = new Dictionary<long, int>(nv); var wid = new int[nv];
            for (int i = 0; i < nv; i++)
            {
                long ix = (long)Math.Round((v[i].x - bmin.x) / q), iy = (long)Math.Round((v[i].y - bmin.y) / q), iz = (long)Math.Round((v[i].z - bmin.z) / q);
                long key = ix << 42 | iy << 21 | iz;
                if (!weld.TryGetValue(key, out wid[i])) weld[key] = wid[i] = weld.Count;
            }
            // each undirected edge with the triangle slot it belongs to, sorted: an edge of a closed surface is on exactly two
            var ek = new long[nt * 3]; var es = new int[nt * 3]; var bad = new bool[nt];
            for (int f = 0; f < nt; f++)
                for (int j = 0; j < 3; j++)
                {
                    int a = wid[t[3 * f + j]], b = wid[t[3 * f + (j + 1) % 3]];
                    if (a == b) bad[f] = true;
                    ek[3 * f + j] = a < b ? (long)a << 32 | (uint)b : (long)b << 32 | (uint)a; es[3 * f + j] = 3 * f + j;
                }
            Array.Sort(ek, es);
            var adj = new int[nt * 3]; for (int i = 0; i < adj.Length; i++) adj[i] = -1;
            for (int i = 0; i < ek.Length;)
            {
                int k = i + 1; while (k < ek.Length && ek[k] == ek[i]) k++;
                if (k - i == 2) { adj[es[i]] = es[i + 1] / 3; adj[es[i + 1]] = es[i] / 3; }
                else for (int x = i; x < k; x++) bad[es[x] / 3] = true;   // an edge on one triangle (a hole) or on more than two
                i = k;
            }
            // parts: triangles joined by shared edges; orientation spread from one triangle of each part to its neighbours
            var part = new int[nt]; for (int f = 0; f < nt; f++) part[f] = -1;
            var flip = new bool[nt]; var closedPart = new List<bool>(); var stack = new int[nt]; int sp = 0;
            bool Runs(int f, int a, int b)
            {
                for (int j = 0; j < 3; j++) if (wid[t[3 * f + j]] == a && wid[t[3 * f + (j + 1) % 3]] == b) return true;
                return false;
            }
            for (int s0 = 0; s0 < nt; s0++)
            {
                if (part[s0] >= 0) continue;
                int p = closedPart.Count; closedPart.Add(true); part[s0] = p; stack[sp++] = s0;
                while (sp > 0)
                {
                    int f = stack[--sp];
                    if (bad[f]) closedPart[p] = false;
                    for (int j = 0; j < 3; j++)
                    {
                        int g = adj[3 * f + j]; if (g < 0 || g == f) continue;
                        int a = wid[t[3 * f + j]], b = wid[t[3 * f + (j + 1) % 3]];
                        bool fRuns = Runs(f, a, b) ^ flip[f];
                        if (part[g] < 0)
                        {
                            // (a consistent neighbour runs the other way along the shared edge: g is turned when it would not)
                            part[g] = p; flip[g] = fRuns == Runs(g, a, b); stack[sp++] = g;
                        }
                        else if (part[g] == p && fRuns == (Runs(g, a, b) ^ flip[g])) closedPart[p] = false;   // cannot be wound consistently
                    }
                }
            }
            int np = closedPart.Count;
            // each part's volume (as wound): negative = wound inward, turn all of it; its box
            var vol = new double[np]; var mn = new Vector3[np]; var mx = new Vector3[np]; var refP = new Vector3[np]; var hasRef = new bool[np];
            for (int p = 0; p < np; p++) { mn[p] = Vector3.one * float.MaxValue; mx[p] = Vector3.one * float.MinValue; }
            for (int f = 0; f < nt; f++)
            {
                // (in doubles, about a point of the part: a fibre 1 mm from the origin would lose its volume in float rounding)
                int p = part[f]; Vector3 a = v[t[3 * f]], b = v[t[3 * f + 1]], c = v[t[3 * f + 2]];
                if (!hasRef[p]) { hasRef[p] = true; refP[p] = a; }
                Vector3 o = refP[p];
                double ax = a.x - o.x, ay = a.y - o.y, az = a.z - o.z, bx = b.x - o.x, by = b.y - o.y, bz = b.z - o.z, cx = c.x - o.x, cy = c.y - o.y, cz = c.z - o.z;
                double sv = ax * (by * cz - bz * cy) - ay * (bx * cz - bz * cx) + az * (bx * cy - by * cx); vol[p] += flip[f] ? -sv : sv;
                mn[p] = Vector3.Min(mn[p], Vector3.Min(a, Vector3.Min(b, c))); mx[p] = Vector3.Max(mx[p], Vector3.Max(a, Vector3.Max(b, c)));
            }
            int closedN = 0; for (int p = 0; p < np; p++) if (closedPart[p] && Math.Abs(vol[p]) > 0) closedN++;
            if (closedN == 0) { s_BundleDone[m] = 0; return 0; }
            bool changed = false;
            for (int f = 0; f < nt; f++)
            {
                int p = part[f]; if (!closedPart[p]) continue;
                bool turn = flip[f] ^ (vol[p] < 0);
                if (turn) { int x = t[3 * f + 1]; t[3 * f + 1] = t[3 * f + 2]; t[3 * f + 2] = x; changed = true; }
            }
            // per vertex: its part. Every vertex of a part must decide alike (a triangle with one vertex dropped and two kept would be
            // drawn stretched), so a vertex used by two parts (a corner they share) makes both keep their back faces.
            var owner = new int[nv]; for (int i = 0; i < nv; i++) owner[i] = -1;
            var usable = new bool[np]; for (int p = 0; p < np; p++) usable[p] = closedPart[p] && Math.Abs(vol[p]) > 0;
            for (int f = 0; f < nt; f++)
                for (int j = 0; j < 3; j++)
                {
                    int i = t[3 * f + j], p = part[f];
                    if (owner[i] == -1) owner[i] = p; else if (owner[i] != p) { usable[p] = false; usable[owner[i]] = false; }
                }
            var u1 = new Vector4[nv]; var u2 = new Vector4[nv];
            for (int i = 0; i < nv; i++)
            {
                int p = owner[i]; if (p < 0) continue;
                Vector3 c = (mn[p] + mx[p]) * 0.5f, h = (mx[p] - mn[p]) * 0.5f;
                u1[i] = new Vector4(c.x, c.y, c.z, usable[p] ? 1f : 0f); u2[i] = new Vector4(h.x, h.y, h.z, 0f);
            }
            closedN = 0; for (int p = 0; p < np; p++) if (usable[p]) closedN++;
            if (changed) m.SetTriangles(t, 0, false);
            m.SetUVs(1, u1); m.SetUVs(2, u2);
            BundleMeshes++; BundleClosedParts += closedN; BundleOpenParts += np - closedN;
            s_BundleDone[m] = closedN;
            return closedN;
        }
    }

    public partial class AnatomyCubeSection
    {
        /// <summary>Packed bundles drawn front faces, then the back faces of only the parts the eye may look into (default; off:
        /// -cellNoBundle, or the self-test's proof pictures, which draw them as before).</summary>
        public static bool CellBundleCull = true;
        /// <summary>Whether a bundle draw also gets the depth-first pass (front faces, and the open parts' back faces). Off (0.2.63):
        /// with the back faces gone the pass only doubled what is rasterised - the frame budget's model, every fascicle step of the
        /// five muscle films: 9 to 40 % fewer fragments rasterised, more shaded, lower GPU time at every one (-cellBundlePre: on).</summary>
        public static bool CellBundlePre = false;

        // the twins: B = cull Back, F = cull Front; the second pass's (_Bundle 1) of each
        Material m_CellOpaqueBack, m_CellPreBack, m_CellFadeLateBack, m_CellPreLateBack;
        Material m_CellOpaqueB_B, m_CellOpaqueB_F, m_CellPreB_B, m_CellPreB_F, m_CellFadeLateB_B, m_CellFadeLateB_F, m_CellPreLateB_B, m_CellPreLateB_F;

        static Material CellTwin(Material m, string name, CullMode cull, bool second)
        {
            var o = new Material(m) { name = m.name + name }; o.SetFloat("_Cull", (float)cull); o.SetFloat("_Bundle", second ? 1f : 0f); return o;
        }

        /// <summary>Made with the fast materials (CellBuildFastMaterials), so each has its discard twin and is counted.</summary>
        Material[] CellBundleMaterials()
        {
            m_CellOpaqueBack = CellTwin(m_CellOpaque, ", front faces", CullMode.Back, false);
            m_CellPreBack = CellTwin(m_CellPre, ", front faces", CullMode.Back, false);
            m_CellFadeLateBack = CellTwin(m_CellFadeLate, ", front faces", CullMode.Back, false);
            m_CellPreLateBack = CellTwin(m_CellPreLate, ", front faces", CullMode.Back, false);
            m_CellOpaqueB_B = CellTwin(m_CellOpaque, ", bundle back faces", CullMode.Back, true); m_CellOpaqueB_F = CellTwin(m_CellOpaque, ", bundle back faces", CullMode.Front, true);
            m_CellPreB_B = CellTwin(m_CellPre, ", bundle back faces", CullMode.Back, true); m_CellPreB_F = CellTwin(m_CellPre, ", bundle back faces", CullMode.Front, true);
            m_CellFadeLateB_B = CellTwin(m_CellFadeLate, ", bundle back faces", CullMode.Back, true); m_CellFadeLateB_F = CellTwin(m_CellFadeLate, ", bundle back faces", CullMode.Front, true);
            m_CellPreLateB_B = CellTwin(m_CellPreLate, ", bundle back faces", CullMode.Back, true); m_CellPreLateB_F = CellTwin(m_CellPreLate, ", bundle back faces", CullMode.Front, true);
            return new[] { m_CellOpaqueBack, m_CellPreBack, m_CellFadeLateBack, m_CellPreLateBack, m_CellOpaqueB_B, m_CellOpaqueB_F, m_CellPreB_B, m_CellPreB_F,
                           m_CellFadeLateB_B, m_CellFadeLateB_F, m_CellPreLateB_B, m_CellPreLateB_F };
        }

        /// <summary>The bundle draw's four materials: colour and depth-first, front faces (A) and the second pass (B). Outward faces are
        /// Unity's front faces in the mesh's own space; a mirroring level or instance matrix (negative determinant) turns them.</summary>
        void CellBundleMats(CellularFilm.Draw d, bool fadeSolid, bool kill, out Material a, out Material aPre, out Material b, out Material bPre)
        {
            var M = m_CellLevelM[d.Frame] * d.Local[0];
            float det = M.m00 * (M.m11 * M.m22 - M.m12 * M.m21) - M.m01 * (M.m10 * M.m22 - M.m12 * M.m20) + M.m02 * (M.m10 * M.m21 - M.m11 * M.m20);
            bool back = det > 0f;   // cull Back keeps the outward faces
            if (fadeSolid)
            {
                a = back ? m_CellFadeLateBack : m_CellFadeLateCull; aPre = back ? m_CellPreLateBack : m_CellPreLateCull;
                b = back ? m_CellFadeLateB_F : m_CellFadeLateB_B; bPre = back ? m_CellPreLateB_F : m_CellPreLateB_B;
            }
            else
            {
                a = back ? m_CellOpaqueBack : m_CellOpaqueCull; aPre = back ? m_CellPreBack : m_CellPreCull;
                b = back ? m_CellOpaqueB_F : m_CellOpaqueB_B; bPre = back ? m_CellPreB_F : m_CellPreB_B;
            }
            a = CellOffsetMat(CellK(a, kill), d.PolyOffset); aPre = CellOffsetMat(CellK(aPre, kill), d.PolyOffset);
            b = CellOffsetMat(CellK(b, kill), d.PolyOffset); bPre = CellOffsetMat(CellK(bPre, kill), d.PolyOffset);
        }
    }
}
