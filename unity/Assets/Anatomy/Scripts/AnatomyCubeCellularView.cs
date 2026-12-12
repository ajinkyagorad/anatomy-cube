using System;
using System.Collections.Generic;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// CELLULAR: framing (owner, 0.2.54 headset test: "the camera goes too close, half of the mitochondrion is out of view";
    /// "when I orient it by hand I see nothing useful"). Each sentence frames the whole subject the narration names, in GUIDED
    /// and from any angle in EXPLORE.
    ///
    /// The subject of a sentence: its focus groups (film.Focus) that are on a level at least half shown at the sentence's
    /// key. Each group is measured from its real geometry - the instances of its glow draws whose centre lies inside the
    /// group's ring (film.Halos) - and only falls back to the ring where there is none (a ring is the page's marker, often
    /// smaller than the thing: the mitochondrion's ring is 330 nm, the organelle is 1 um long). A group bigger than the view
    /// can ever be at this level fills the view: it glows and is named, it is not framed. Then all the groups (the narration
    /// names each), else those of priority 2 and 3, else those of the top priority, else the first: the first set whose
    /// enclosing sphere fits.
    ///
    /// GUIDED keeps the film's target and angle and only moves back as far as the whole subject needs, with a margin; if
    /// that would leave the sentence's level (another level name, a level fading in or out, the molecules' stage switching),
    /// it stops there (and never goes more than 2.5 times back) and moves the target toward the subject instead. EXPLORE centres the subject (the viewer's turn pivots
    /// about the box centre, so a centred subject stays in view at every angle) at the film's distance or the fit, whichever
    /// is farther, under the same limit.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        /// <summary>The subject's enclosing sphere may fill at most 1 / this of the view's half-size.</summary>
        public const double CellFrameMargin = 1.15;
        /// <summary>The farthest framing moves a key back (more in view costs frame time: owner, 16 Nov, FPS first).</summary>
        public const double CellFrameMaxBack = 2.5;

        public sealed class CellSubject { public CellV3 C; public double R; public readonly List<string> Groups = new List<string>(); public bool Shifted, Backed; }
        sealed class CellFraming { public CellularFilm Film; public CellularFilm.Key[] Guided, Explore; public CellSubject[] Subject; }
        readonly Dictionary<CellularFilm, CellFraming> m_CellFramings = new Dictionary<CellularFilm, CellFraming>();
        CellFraming m_CellFraming;
        static readonly Dictionary<Mesh, Vector4> s_CellMeshSphere = new Dictionary<Mesh, Vector4>();

        /// <summary>Sentence i's subject (null: the sentence names none, e.g. the whole body).</summary>
        public CellSubject CellSubjectOf(int i) => m_CellFraming != null && m_CellFraming.Film == m_Cell && i >= 0 && i < m_CellFraming.Subject.Length ? m_CellFraming.Subject[i] : null;

        /// <summary>Sentence i's framed camera key, GUIDED or EXPLORE as now.</summary>
        CellularFilm.Key CellKeyOf(int i) => CellKeyOf(i, CellGuided);
        CellularFilm.Key CellKeyOf(int i, bool guided)
        {
            if (m_CellFraming == null || m_CellFraming.Film != m_Cell) CellFrameFilm();
            return (guided ? m_CellFraming.Guided : m_CellFraming.Explore)[i];
        }

        /// <summary>Frames every sentence of the film in the box (once per film).</summary>
        void CellFrameFilm()
        {
            var film = m_Cell; if (film == null) return;
            if (m_CellFramings.TryGetValue(film, out m_CellFraming)) return;
            CellAddMissingHalos(film);
            var fr = new CellFraming { Film = film, Guided = new CellularFilm.Key[film.Segs.Length], Explore = new CellularFilm.Key[film.Segs.Length], Subject = new CellSubject[film.Segs.Length] };
            int moved = 0;
            for (int i = 0; i < film.Segs.Length; i++)
            {
                var key = film.Keys[film.Segs[i].Id];
                fr.Guided[i] = key; fr.Explore[i] = key;
                if (!film.Focus.TryGetValue(film.Segs[i].Id, out var focus) || focus.Length == 0) continue;
                double d0 = key.D;
                var keepShown = new List<int>();   // the levels of the focus groups stay at least half shown (their texts with them)
                foreach (var (g, _) in focus) if (film.Halos.TryGetValue(g, out var hh) && CellularFilm.AlphaOf(film.Levels[hh.Fade], d0) >= 0.5f) keepShown.Add(hh.Fade);
                double dMax = Math.Min(CellMaxDistance(film, d0, keepShown), d0 * CellFrameMaxBack), rMax = dMax * CellTan / CellFrameMargin;
                var items = new List<(string g, int pr, CellV3 c, double r)>();
                foreach (var (g, pr) in focus)
                {
                    if (!film.Halos.TryGetValue(g, out var h)) continue;
                    if (CellularFilm.AlphaOf(film.Levels[h.Fade], d0) < 0.5f) continue;   // a marker of another level
                    var (c, r) = CellGroupSphere(film, g, h);
                    if (r > rMax) continue;                                               // bigger than this level's view: it fills it
                    items.Add((g, pr, c, r));
                }
                if (items.Count == 0) continue;
                int top = 0; foreach (var it in items) top = Math.Max(top, it.pr);
                var sets = new List<List<(string g, int pr, CellV3 c, double r)>> { items, items.FindAll(x => x.pr >= 2), items.FindAll(x => x.pr == top), new List<(string, int, CellV3, double)> { items.Find(x => x.pr == top) } };
                foreach (var set in sets)
                {
                    if (set.Count == 0) continue;
                    CellV3 uc = set[0].c; double ur = set[0].r;
                    for (int k = 1; k < set.Count; k++) CellUnion(ref uc, ref ur, set[k].c, set[k].r);
                    if (ur > rMax) continue;
                    // GUIDED: the film's target and angle, back as far as the whole subject needs
                    double off = (uc - key.T).Length, need = (off + ur) * CellFrameMargin / CellTan;
                    var g = new CellularFilm.Key { T = key.T, D = d0, Dir = key.Dir }; var subj = new CellSubject { C = uc, R = ur };
                    if (need > d0 * 1.0001)
                    {
                        if (need <= dMax) { g.D = need; subj.Backed = true; }
                        else
                        {
                            // as far back as this level allows, the target moved toward the subject just enough
                            double allowed = dMax * CellTan / CellFrameMargin - ur;
                            g.D = dMax; g.T = off > 1e-30 ? uc + (key.T - uc) * Math.Max(0, Math.Min(1, allowed / off)) : uc; subj.Backed = subj.Shifted = true;
                        }
                        moved++;
                    }
                    // EXPLORE: the subject centred, at the film's distance or the fit
                    var e = new CellularFilm.Key { T = uc, D = Math.Min(dMax, Math.Max(d0, ur * CellFrameMargin / CellTan)), Dir = key.Dir };
                    foreach (var it in set) subj.Groups.Add(it.g);
                    fr.Guided[i] = g; fr.Explore[i] = e; fr.Subject[i] = subj;
                    break;
                }
            }
            m_CellFramings[film] = m_CellFraming = fr;
            Debug.Log($"[Cellular] framing {film.Id}: {Array.FindAll(fr.Subject, s => s != null).Length} of {film.Segs.Length} sentences have a subject; {moved} keys moved back or over to show all of it");
        }

        /// <summary>How far the camera may move back from d0 and still show the same sentence: the same level name, no level
        /// fading in or out by more than a third, the molecules' stage neither appearing nor going, and the levels of the
        /// sentence's focus groups still at least half shown.</summary>
        static double CellMaxDistance(CellularFilm film, double d0, List<int> keepShown)
        {
            string name = film.InfoAt(d0).Name; var a0 = new float[film.Levels.Length];
            for (int l = 0; l < a0.Length; l++) a0[l] = CellularFilm.AlphaOf(film.Levels[l], d0);
            bool slab0 = a0[film.SlabLevel] > 0.01f; double best = d0;
            for (int k = 1; k <= 90; k++)
            {
                double d = d0 * Math.Pow(1.03, k); if (d > 3.0 || film.InfoAt(d).Name != name) break;
                bool ok = (CellularFilm.AlphaOf(film.Levels[film.SlabLevel], d) > 0.01f) == slab0;
                for (int l = 0; l < a0.Length && ok; l++) ok = Math.Abs(CellularFilm.AlphaOf(film.Levels[l], d) - a0[l]) <= 0.35f;
                foreach (int l in keepShown) ok &= CellularFilm.AlphaOf(film.Levels[l], d) >= 0.5f;
                if (!ok) break;
                best = d;
            }
            return best;
        }

        /// <summary>A focus group's real extent (body metres): the instances of its glow draws whose centre lies in its ring,
        /// each by the sphere round its mesh; the ring itself where it holds none.</summary>
        static (CellV3 c, double r) CellGroupSphere(CellularFilm film, string g, CellularFilm.Halo h)
        {
            var hf = film.Frames[h.Frame]; CellV3 hc = hf.Point(CellV3.From(h.Pos)); double hr = h.R * hf.UniformScale;
            bool any = false; CellV3 uc = hc; double ur = 0;
            if (film.GlowGroups.TryGetValue(g, out var draws))
                foreach (var d in draws)
                {
                    if (d.Mesh == null || d.Local == null) continue;
                    // The red cells move: where they are now is not the group's shape (Krebs s5.6: a red cell passing through the
                    // capillary's ring made the subject that cell, a different sphere at every moment). Their build-time places are,
                    // as the data measure them (framing_measure.mjs reads film-data.bin); Krebs, built in code, has none: left out.
                    // A merged draw (MergeStatic: one mesh of all its instances) is measured by its instances before the merge, as
                    // the data measure it (Krebs s6.2 'connected network', pentose q4.2 'capillary': the merged mesh was skipped as
                    // too big, so the subject fell back to the whole ring).
                    var local = d.PreMergeLocal ?? d.Local; var mesh = d.PreMergeMesh ?? d.Mesh; int count = d.PreMergeLocal != null ? d.PreMergeCount : d.Count;
                    if (d == film.RbcDraw) { local = film.RbcBase; if (local == null) continue; }
                    var df = film.Frames[d.Frame]; double fs = df.UniformScale;
                    var b = mesh.bounds; int n = Math.Min(Math.Min(count, local.Length), 4096);
                    for (int i = 0; i < n; i++)
                    {
                        var m = local[i]; double sc = Math.Max(m.GetColumn(0).magnitude, Math.Max(m.GetColumn(1).magnitude, m.GetColumn(2).magnitude)) * fs;
                        if (b.extents.magnitude / 1.7320508 * sc > 2 * hr) continue;   // surely bigger than the thing the ring marks (a merged layer)
                        var cw = df.Point(CellV3.From(m.MultiplyPoint3x4(b.center)));
                        if ((cw - hc).Length > hr) continue;                          // not what this ring marks
                        double rw = CellMeshSphere(mesh).w * sc;
                        if (rw > 2 * hr) continue;
                        if (!any) { uc = cw; ur = rw; any = true; } else CellUnion(ref uc, ref ur, cw, rw);
                    }
                }
            return any ? (uc, ur) : (hc, hr);
        }

        /// <summary>The sphere round a mesh's own vertices (centre = its bounds' centre).</summary>
        static Vector4 CellMeshSphere(Mesh mesh)
        {
            if (s_CellMeshSphere.TryGetValue(mesh, out var s)) return s;
            var c = mesh.bounds.center; float r2 = 0f;
            if (mesh.isReadable && mesh.vertexCount <= 400000) { var v = mesh.vertices; for (int i = 0; i < v.Length; i++) r2 = Mathf.Max(r2, (v[i] - c).sqrMagnitude); }
            else r2 = mesh.bounds.extents.sqrMagnitude;
            s = new Vector4(c.x, c.y, c.z, Mathf.Sqrt(r2)); s_CellMeshSphere[mesh] = s;
            return s;
        }

        /// <summary>The smallest sphere round two spheres.</summary>
        static void CellUnion(ref CellV3 c, ref double r, CellV3 c2, double r2)
        {
            double dist = (c2 - c).Length;
            if (dist + r2 <= r) return;
            if (dist + r <= r2) { c = c2; r = r2; return; }
            double nr = (dist + r + r2) * 0.5;
            c = c + (c2 - c) * ((nr - r) / dist); r = nr;
        }

        /// <summary>A focus group the film names but gives no ring (it would have no bubble and no "in focus" text): a ring
        /// round its draws' instances, in the first draw's frame.</summary>
        static void CellAddMissingHalos(CellularFilm film)
        {
            var seen = new HashSet<string>();
            foreach (var kv in film.Focus)
                foreach (var (g, _) in kv.Value)
                {
                    if (film.Halos.ContainsKey(g) || !seen.Add(g) || !film.GlowGroups.TryGetValue(g, out var draws) || draws.Count == 0) continue;
                    int frame = draws[0].Frame, fade = draws[0].Fade; bool any = false; var c = Vector3.zero; float r = 0f;
                    foreach (var d in draws)
                    {
                        if (d.Frame != frame || d.Mesh == null || d.Local == null) continue;
                        var dl = d.PreMergeLocal ?? d.Local; int dc = d.PreMergeLocal != null ? d.PreMergeCount : d.Count;   // (instances before a merge)
                        var ms = CellMeshSphere(d.PreMergeMesh ?? d.Mesh); int n = Math.Min(Math.Min(dc, dl.Length), 4096);
                        for (int i = 0; i < n; i++)
                        {
                            var m = dl[i]; float sc = Mathf.Max(m.GetColumn(0).magnitude, Mathf.Max(m.GetColumn(1).magnitude, m.GetColumn(2).magnitude));
                            Vector3 p = m.MultiplyPoint3x4(new Vector3(ms.x, ms.y, ms.z)); float rr = ms.w * sc;
                            if (!any) { c = p; r = rr; any = true; continue; }
                            float dist = Vector3.Distance(p, c);
                            if (dist + rr <= r) continue;
                            if (dist + r <= rr) { c = p; r = rr; continue; }
                            float nr = (dist + r + rr) * 0.5f; c += (p - c) * ((nr - r) / dist); r = nr;
                        }
                    }
                    if (any && r > 0f) film.Halos[g] = new CellularFilm.Halo { Frame = frame, Fade = fade, Pos = c, R = r };
                }
        }

        /// <summary>A point of the film (body metres) in the box's own frame, as drawn now (the viewer's turn included).</summary>
        public Vector3 CellBodyToBox(CellV3 p)
        {
            var fb = m_CellSDir.Normalized; var fu = (new CellV3(0, 1, 0) - fb * fb.y).Normalized; var fr = CellV3.Cross(fu, fb); var c = p - m_CellST;
            return m_CellUser * new Vector3((float)(m_CellK * CellV3.Dot(fr, c)), (float)(m_CellK * CellV3.Dot(fu, c)), (float)(-m_CellK * CellV3.Dot(fb, c)));
        }

        /// <summary>How much of the box's half-size sentence i's subject takes along its worst axis, as drawn now (&lt;= 1: all of it
        /// is inside the box); and how far its centre is from the box centre, as a share of the half-size.</summary>
        public (float fill, float offCentre) CellSubjectFit(int i)
        {
            var s = CellSubjectOf(i); if (s == null) return (0f, 0f);
            var p = CellBodyToBox(s.C); float r = (float)(s.R * m_CellK);
            float worst = Mathf.Max(Mathf.Abs(p.x), Mathf.Max(Mathf.Abs(p.y), Mathf.Abs(p.z))) + r;
            return (worst / CellHalf, p.magnitude / CellHalf);
        }

        // ---- the time readout ------------------------------------------------------------------------------------------------

        /// <summary>"1:23 / 4:05": where the narration is, of how long the film is (the hand menu's player and the line over the view).</summary>
        public string CellTimeReadout => m_Cell == null ? "0:00 / 0:00" : CellularFilm.Clock(CellTime) + " / " + CellularFilm.Clock(m_Cell.Total);

        // ---- the sticks: angle and zoom, never time --------------------------------------------------------------------------

        /// <summary>
        /// The two sticks while the film runs. Both turn the model (left: about the box's up and right axes; right: left / right
        /// turns too), the right stick's up / down zooms by hand. None of them touches the narration time (owner, 0.2.54: the
        /// right stick's left / right used to scrub 30 s a second, so trying to turn the view with it ran the film away).
        /// </summary>
        public void CellSticks(Vector2 left, Vector2 right, float dt, bool leftBusy = false, bool rightBusy = false)
        {
            if (!leftBusy && (left.x != 0f || left.y != 0f)) CellTurn(left.x * dt * 80f, left.y * dt * 80f);
            if (!rightBusy && right.x != 0f) CellTurn(right.x * dt * 80f, 0f);
            if (!rightBusy && right.y != 0f) CellZoom(Mathf.Exp(-right.y * dt * 1.6f));
        }
    }
}
