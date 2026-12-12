using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Narration-visual sync (data/films-port/SYNC.md, SCHEMA.md "ADDITION (batch S2)"): film.json cues[], sync{} and
    /// behaviours.motion, as the film reads them.
    ///  - cues[]: one per name said, timed to its first word (film seconds at 1x; at any speed the voice plays the same film time).
    ///  - the cue camera (sync.camera.rule; data/films-port/tools/perf_model.mjs viewAt "guided+cues").
    ///  - behaviours.motion: the time scale's motion truth at 37 °C (CellShow draws it; the simulations are not touched).
    /// </summary>
    public sealed partial class CellularFilm
    {
        /// <summary>How the molecules are drawn now (behaviours.motion), shared with the film's simulation.</summary>
        public readonly CellShow Show = new CellShow();

        public sealed class Cue
        {
            /// <summary>The frame its words were last put beside the subtitle (nothing of it was on screen to glow).</summary>
            public int WordsFrame = -9;
            public string Id, Seg, Says, Highlight = "", Where = "", LabelText = "";
            public float T, WordEnd, Until, VisFrom = -1f; public bool VisNow, NamedElsewhere; public int SegIndex;
            // focus
            public string Group = "", HaloName = "", Enzyme = "", DrawId = ""; public string[] Molecules; public int LabelIndex = -1; public bool Flash, Box, Panel;
            public int Sentence; public bool Transport; public Cue[] CoNamed; public Halo GuidedAnchor; public Draw AnchorDraw; public int AnchorInstance = -1;
            public Halo OwnRing; public bool PortRing;   // (PortRing: the data's own ring was the halo itself; Krebs uses its port's halo)
            // arrow (frame units)
            public bool HasArrow; public int ArrowFrame; public Vector3 ArrowFrom, ArrowTo; public string ArrowText = "";
            // camera: 0 keep, 1 reframe, 2 back to the sentence's own path
            public int CamMode; public float CamAt; public CellV3 CamT; public double CamD;
            // resolved (ResolveCues)
            public Halo Ring; public Draw[] GlowDraws; public Label FilmLabel; public bool Protein;
            /// <summary>Per GlowDraws entry: the part of that draw this cue lights (null: the whole draw). LitKind: how its
            /// draws were found (CellularFilm.LitWhole ...; 0: nothing drawn is lit - its words only).</summary>
            public Halo[] GlowMask; public int LitKind;
            public string Tag = "", TagHeld = "", TagLine = "", AheadTag = "", ScreenText = "";
            // the subject's sphere (body metres; AnatomyCubeCellularCues: CellCueSphere)
            public bool SphereDone, HasSphere; public CellV3 C; public double R; public int Fade = -1;
            /// <summary>A screen tag only: the name has nothing drawn at this scale (sync.unmapped: screen / add, or named at another scale).</summary>
            public bool ScreenOnly => Where == "screen" || NamedElsewhere;
        }
        public Cue[] Cues = new Cue[0];
        /// <summary>Per sentence (index): its cues are Cues[CueFrom[i] .. CueTo[i]).</summary>
        public int[] CueFrom = new int[0], CueTo = new int[0];
        /// <summary>A change of the cue camera: Kind 0 back to the base path, 1 to (T, D), 2 to the GUIDED base path (EXPLORE only).</summary>
        public struct CamEv { public float At; public int Kind; public CellV3 T; public double D; }
        public CamEv[][] CamGuided = new CamEv[0][];
        public const float CueEaseS = 1.2f;

        public sealed class MotionMode { public string Key, Clock = ""; public bool Held, ProteinsLabelled, ProductsWalk; public double RealPerFilm = 1e-3, BoxNm = 100, ProtonRate; }
        /// <summary>The small molecules' D of the film's simulation (sim.D_nm2_per_s, nm2/s): what a walking product walks with.</summary>
        public double MotionD = 1.5e8;
        public sealed class MotionSeg { public string Mode = "", Clock = "", Moves = ""; public bool Tumble, Rotor, AllSmall; public float ProtonAt = float.PositiveInfinity; public int ProtonDirection; }
        public readonly Dictionary<string, MotionMode> MotionModes = new Dictionary<string, MotionMode>();
        public MotionSeg[] MotionSegs;   // by sentence index; null: the film has no behaviours.motion
        public string SyncNote = "";
        bool m_CuesResolved;

        /// <summary>Reads cues[], the cue camera and behaviours.motion (film.json; for Krebs its exported description).</summary>
        public void ParseSync(object j)
        {
            var segIx = new Dictionary<string, int>(); for (int i = 0; i < Segs.Length; i++) segIx[Segs[i].Id] = i;
            if (!Data)
            {
                // Krebs is built in code: its frames and levels are the exported ones, in the same order
                var fr = L(j, "frames"); var lv = L(j, "levels");
                if (FrameIndex.Count == 0 && fr.Count == Frames.Length) for (int i = 0; i < fr.Count; i++) FrameIndex[S(fr[i], "id")] = i;
                if (LevelIndex.Count == 0 && lv.Count == Levels.Length) for (int i = 0; i < lv.Count; i++) LevelIndex[S(lv[i], "id")] = i;
            }
            var labelsJ = L(j, "labels");
            if (!Data) PortHalos(j);
            var list = new List<Cue>();
            foreach (var c in L(j, "cues"))
            {
                var q = new Cue { Id = S(c, "id"), Seg = S(c, "seg"), Says = S(c, "says"), T = Fl(c, "t"), WordEnd = Fl(c, "t1"), Sentence = (int)Fl(c, "sentence"), Until = Fl(c, "until"), Highlight = S(c, "highlight"), Where = S(c, "where"), LabelText = S(c, "labelText") };
                if (!segIx.TryGetValue(q.Seg, out q.SegIndex)) { SyncNote += $" cue {q.Id}: sentence {q.Seg} unknown;"; continue; }
                var f = G(c, "focus");
                q.Group = S(f, "group"); q.HaloName = S(f, "halo"); q.Enzyme = S(f, "enzyme"); q.DrawId = S(f, "draw");
                q.Flash = Bo(f, "flash"); q.Box = Bo(f, "box"); q.Panel = G(f, "panel") != null;
                if (G(f, "label") is double li) q.LabelIndex = (int)li;
                var mo = G(f, "molecule");
                if (mo is string ms && ms.Length > 0) q.Molecules = new[] { ms };
                else if (mo is List<object> ml) { q.Molecules = new string[ml.Count]; for (int i = 0; i < ml.Count; i++) q.Molecules[i] = CellJson.Str(ml[i]); }
                if (Id == "electron-transport-atp-synthase" && (q.Says == "coenzyme Q" || q.Says == "reduced coenzyme Q"))
                {
                    bool reduced = q.Says == "reduced coenzyme Q";
                    string drawId = reduced ? "d52" : "d51";
                    if (DrawById.TryGetValue(drawId, out var carrier) && carrier.PickKey == (reduced ? "met:1" : "met:0"))
                    {
                        q.Molecules = new[] { reduced ? "QH2" : "U10" }; q.DrawId = drawId;
                        q.Where = "object"; q.Highlight = "glow";
                        q.LabelText = reduced ? "Reduced coenzyme Q (ubiquinol)" : "Coenzyme Q (ubiquinone)";
                    }
                }
                var ring = G(f, "ring");
                // (Krebs is built in code: a cue ring that is "the halo itself" is the port's own halo of that group, which rings the
                // port's own geometry - the exported position is the web page's layout, see PortHalos)
                if (ring != null && !Data && S(ring, "from").StartsWith("the halo itself", StringComparison.Ordinal) && Halos.ContainsKey(q.HaloName)) q.PortRing = true;
                else if (ring != null && FrameIndex.TryGetValue(S(ring, "frame"), out int rf) && LevelIndex.TryGetValue(S(ring, "fade"), out int rl))
                    q.OwnRing = new Halo { Frame = rf, Fade = rl, Pos = Vec(G(ring, "pos")), R = Fl(ring, "r") };
                var v = G(c, "visible");
                q.VisNow = Bo(v, "now");
                if (G(v, "from") is double vf) q.VisFrom = (float)vf;
                q.NamedElsewhere = !q.VisNow && q.VisFrom < 0 && S(v, "why").Length > 0;
                var ar = G(c, "arrow");
                if (ar != null && FrameIndex.TryGetValue(S(ar, "frame"), out int af))
                { q.HasArrow = true; q.ArrowFrame = af; q.ArrowFrom = Vec(G(ar, "from")); q.ArrowTo = Vec(G(ar, "to")); q.ArrowText = S(ar, "text"); }
                var cam = G(c, "camera"); string cm = S(cam, "mode");
                if (cm == "reframe" && G(cam, "tWorld") != null) { q.CamMode = 1; q.CamAt = Fl(cam, "at"); q.CamT = VecD(G(cam, "tWorld")); q.CamD = CellJson.Num(G(cam, "d")); }
                else if (cm == "base") { q.CamMode = 2; q.CamAt = Fl(cam, "at"); }
                // The exported rotor camera encloses four synthases. Frame one complete complex
                // so the moving subunits can be read against their stationary neighbours.
                if (!Data && q.Seg == "s15" && q.Says == "rotor" && Halos.TryGetValue("atp", out var synthase))
                {
                    q.CamMode = 1; q.CamAt = q.T;
                    q.CamT = Frames[synthase.Frame].Point(CellV3.From(synthase.Pos));
                    q.CamD = 3.2 * synthase.R * Frames[synthase.Frame].UniformScale;
                }
                // the label a cue names: the same index in a film read from data; Krebs (built in code) by its text
                if (q.LabelIndex >= 0)
                {
                    if (Data) { if (q.LabelIndex < Labels.Count) q.FilmLabel = Labels[q.LabelIndex]; }
                    else if (q.LabelIndex < labelsJ.Count) { string lt = S(labelsJ[q.LabelIndex], "text"); q.FilmLabel = Labels.Find(x => x.Text == lt); }
                }
                list.Add(q);
            }
            list.Sort((a, b) => a.SegIndex != b.SegIndex ? a.SegIndex.CompareTo(b.SegIndex) : a.T.CompareTo(b.T));
            Cues = list.ToArray();
            CueFrom = new int[Segs.Length]; CueTo = new int[Segs.Length];
            for (int i = 0, k = 0; i < Segs.Length; i++) { CueFrom[i] = k; while (k < Cues.Length && Cues[k].SegIndex == i) k++; CueTo[i] = k; }
            // the guided cue camera, per sentence, in time order
            CamGuided = new CamEv[Segs.Length][];
            var ev = new List<CamEv>();
            for (int i = 0; i < Segs.Length; i++)
            {
                ev.Clear();
                for (int k = CueFrom[i]; k < CueTo[i]; k++) { var q = Cues[k]; if (q.CamMode == 1) ev.Add(new CamEv { At = q.CamAt, Kind = 1, T = q.CamT, D = q.CamD }); else if (q.CamMode == 2) ev.Add(new CamEv { At = q.CamAt, Kind = 0 }); }
                ev.Sort((a, b) => a.At.CompareTo(b.At));
                CamGuided[i] = ev.ToArray();
            }
            // behaviours.motion
            MotionModes.Clear(); MotionSegs = null;
            var mj = G(G(j, "behaviours"), "motion");
            MotionD = G(G(j, "sim"), "D_nm2_per_s") is double sd && sd > 0 ? sd : G(G(G(j, "behaviours"), "sim"), "D_nm2_per_s") is double bd && bd > 0 ? bd : 1.5e8;
            if (mj != null)
            {
                if (G(mj, "modes") is Dictionary<string, object> modes)
                    foreach (var kv in modes)
                    {
                        var mv = G(G(mj, "movers"), kv.Key);   // movers[m] (round 2): products, protons, markers
                        MotionModes[kv.Key] = new MotionMode
                        {
                            Key = kv.Key, Clock = S(kv.Value, "clock"),
                            Held = S(G(G(kv.Value, "kinds"), "smallMolecule"), "truth") != "true drift",
                            ProteinsLabelled = S(G(kv.Value, "show"), "proteins").Contains("labelled"),
                            ProductsWalk = mv != null ? S(G(mv, "products"), "truth") == "true drift" : S(G(G(kv.Value, "kinds"), "smallMolecule"), "truth") == "true drift",
                            RealPerFilm = G(kv.Value, "realSecondsPerFilmSecond") is double rp ? rp : kv.Key == "us" ? 1e-6 : 1e-3,
                            BoxNm = G(kv.Value, "boxNm") is double bn && bn > 0 ? bn : 100,
                            ProtonRate = G(G(mv, "protons"), "crossingsPerFilmSecondPerSynthase") is double pr ? pr : 0,
                        };
                    }
                var ps = G(mj, "perSeg");
                MotionSegs = new MotionSeg[Segs.Length];
                for (int i = 0; i < Segs.Length; i++)
                {
                    var p = G(ps, Segs[i].Id); var m = new MotionSeg { Mode = S(p, "mode"), Clock = S(p, "clock") };
                    foreach (var mv in L(p, "moves"))
                    {
                        string what = S(mv, "what"), how = S(mv, "how");
                        m.Moves += (m.Moves.Length > 0 ? "; " : "") + what + ": " + how;
                        if (how.StartsWith("resampled each frame", StringComparison.Ordinal)) m.Tumble = true;
                        if (what.Contains("rotor")) m.Rotor = true;
                        if (what.Contains("all small molecules")) m.AllSmall = true;
                    }
                    if (!Data && (Segs[i].Id == "s14" || Segs[i].Id == "s15"))
                    {
                        for (int k = CueFrom[i]; k < CueTo[i]; k++)
                        {
                            if (!string.Equals(Cues[k].Says, "protons", StringComparison.OrdinalIgnoreCase)) continue;
                            m.ProtonAt = Cues[k].T;
                            m.ProtonDirection = Segs[i].Id == "s14" ? 1 : -1;
                            Cues[k].Transport = true; Cues[k].Molecules = new[] { "H+" };
                            Cues[k].LabelText = m.ProtonDirection > 0
                                ? "H+ to crista lumen (crossing slowed)"
                                : "H+ to matrix through ATP synthase (crossing slowed)";
                            break;
                        }
                    }
                    MotionSegs[i] = m;
                }
            }
            m_CuesResolved = false;
        }

        /// <summary>What each cue lights (its ring, its draws, its label) and its words: once, after the film is complete (the
        /// framing adds rings to groups without one; the simulation binds its draws).</summary>
        public void ResolveCues()
        {
            if (m_CuesResolved) return;
            m_CuesResolved = true;
            // the draws of each small-molecule species: by draws[].pickKey "met:N" (network.metabolites[N]) or "met:ID", by
            // userData.cid, by the metabolite's id, CCD code or drawnAs; Krebs: its own draws
            var byKey = new Dictionary<string, List<Draw>>(StringComparer.OrdinalIgnoreCase);
            void Add(string k, Draw d) { if (string.IsNullOrEmpty(k) || d == null) return; if (!byKey.TryGetValue(k, out var l)) byKey[k] = l = new List<Draw>(); if (!l.Contains(d)) l.Add(d); }
            var metById = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            if (Data)
            {
                var mets = L(G(Json, "network"), "metabolites"); var byIndex = new Dictionary<int, object>();
                for (int i = 0; i < mets.Count; i++) { byIndex[G(mets[i], "index") is double dx ? (int)dx : i] = mets[i]; string id = S(mets[i], "id"); if (id.Length > 0) metById[id] = mets[i]; }
                foreach (var dj in L(Json, "draws"))
                {
                    if (!DrawById.TryGetValue(S(dj, "id"), out var d) || d.Fade != SlabLevel) continue;
                    string pk = S(dj, "pickKey");
                    if (pk.StartsWith("met:", StringComparison.Ordinal))
                    {
                        string s = pk.Substring(4);
                        if (int.TryParse(s, out int n) && byIndex.TryGetValue(n, out var m))
                        {
                            Add(S(m, "id"), d); Add(S(m, "ccd"), d); Add(S(m, "drawnAs"), d);
                            // (its name's words, for a cue that marks a place with the species' name: "empagliflozin")
                            foreach (var w in S(m, "name").ToLowerInvariant().Split(' ', '(', ')', ',', '-')) if (w.Length >= 6) Add("word:" + w, d);
                        }
                        else Add(s, d);
                    }
                    Add(S(G(dj, "userData"), "cid"), d);
                }
            }
            else
            {
                if (MetDraws != null) for (int t = 0; t < MetDraws.Length && t < Ccd.Length; t++) Add(Ccd[t], MetDraws[t]);
                foreach (var kv in ProductDraws) Add(kv.Key, kv.Value);
                Add("H+", ProtonDraw);
            }
            var flashes = new List<Draw>();
            foreach (var d in Draws) if (d.Fade == SlabLevel && d.Bubble && d.Name != null && d.Name.IndexOf("track", StringComparison.OrdinalIgnoreCase) < 0) flashes.Add(d);
            if (!Data) flashes.AddRange(m_ReactionSurfaces);
            var glow = new List<Draw>(); var masks = new List<Halo>();
            foreach (var c in Cues)
            {
                c.Ring = c.OwnRing;
                if (c.Ring == null) foreach (var n in new[] { c.HaloName, c.Group, c.Enzyme }) if (n.Length > 0 && Halos.TryGetValue(n, out var h)) { c.Ring = h; break; }
                glow.Clear(); masks.Clear(); c.LitKind = 0;
                if (c.Molecules != null)
                    foreach (var m in c.Molecules)
                    {
                        if (byKey.TryGetValue(m, out var l)) foreach (var d in l) if (!glow.Contains(d)) glow.Add(d);
                        if (metById.TryGetValue(m, out var mj)) foreach (var k in new[] { S(mj, "ccd"), S(mj, "drawnAs") }) if (k.Length > 0 && byKey.TryGetValue(k, out var l2)) foreach (var d in l2) if (!glow.Contains(d)) glow.Add(d);
                    }
                if (c.DrawId.Length > 0 && DrawById.TryGetValue(c.DrawId, out var dd) && !glow.Contains(dd)) glow.Add(dd);
                if (c.Flash) foreach (var d in flashes) if (!glow.Contains(d)) glow.Add(d);
                while (masks.Count < glow.Count) masks.Add(null);   // (a named species, a named draw, the flashes: whole)
                if (glow.Count > 0) c.LitKind = LitWhole;
                // its group, in its own shape: the whole group, or - where its ring holds one of many, or a part of a large mesh -
                // only what the ring holds; a ring with no group: what is drawn at that place
                GlowGroups.TryGetValue(c.Group, out var gl);
                if (!c.ScreenOnly && gl == null && glow.Count == 0 && c.Ring != null)
                {
                    // a marked place with no draws of its own, named as a species the film draws: that species, whole
                    foreach (var w in (c.Says ?? "").ToLowerInvariant().Split(' ', '-', ','))
                        if (w.Length >= 6 && byKey.TryGetValue("word:" + w, out var wl)) foreach (var d in wl) if (!glow.Contains(d)) { glow.Add(d); masks.Add(null); c.LitKind = LitWhole; }
                }
                if (!c.ScreenOnly && !(gl == null && glow.Count > 0 && c.LitKind == LitWhole && c.Molecules == null && c.DrawId.Length == 0 && !c.Flash))
                {
                    int kind = LitGroup(gl, c.Ring, c.Says, c.HaloName.Length > 0 ? c.HaloName : c.Group, glow, masks);
                    if (kind == 0 && c.FilmLabel != null) kind = LitByName(c.FilmLabel.Fade, c.Says, glow, masks);   // (a label cue: the piece its label names)
                    if (kind > c.LitKind) c.LitKind = kind;
                }
                else if (gl != null) foreach (var d in gl) if (!glow.Contains(d)) { glow.Add(d); masks.Add(null); }
                if (!Data && c.Seg == "s15" && c.Says == "rotor" && RotorDraw != null)
                {
                    // The hand-built film has no exported d29 draw ID. Bind the spoken word to its actual moving PDB subunits.
                    glow.Clear(); masks.Clear(); glow.Add(RotorDraw); masks.Add(null); c.LitKind = LitWhole;
                    c.Ring = Halos["atp"];
                }
                c.GlowDraws = glow.Count > 0 ? glow.ToArray() : null; c.GlowMask = glow.Count > 0 ? masks.ToArray() : null;
                // a protein (an enzyme or carrier of the molecule level): its tag says that it is held still (behaviours.motion show.proteins)
                c.Protein = c.Enzyme.Length > 0 || (c.Ring != null && c.Ring.Fade == SlabLevel && c.Molecules == null && c.Group != "mets" && c.Group != "enz" && GlowGroups.TryGetValue(c.Group, out var pg) && pg.Exists(d => d.PickKey != null && !d.PickKey.StartsWith("met:", StringComparison.Ordinal) || d.Prot != null));
                // the words
                string says = Cap(c.Says), ft = FocusTextOf(c.Group.Length > 0 ? c.Group : c.HaloName);
                if (ft.StartsWith("in focus: ", StringComparison.Ordinal)) ft = ft.Substring(10);
                string main = c.FilmLabel != null ? c.FilmLabel.Text : c.Where == "object" && c.LabelText.Length > 0 ? c.LabelText : says;
                c.Tag = Ascii(ft.Length > 0 && c.FilmLabel == null && c.Where != "object" && ft.IndexOf(c.Says, StringComparison.OrdinalIgnoreCase) < 0 ? main + "\n<size=70%>" + ft + "</size>" : ft.Length > 0 && c.FilmLabel == null && c.Where != "object" ? Cap(ft) : main);
                c.TagHeld = !Data && c.Seg == "s15" && c.Group == "atp" ? c.Tag : c.Tag + "\n<size=70%>(held still)</size>";
                c.TagLine = Ascii(main);
                c.AheadTag = Ascii(says + ", ahead");
                c.ScreenText = Ascii(Readable(c.LabelText.Length > 0 ? c.LabelText : says, c.SegIndex));
            }
            BuildGuidedCues();
            // every sentence's focus resolved now, not in the first frame that lights it (that frame's garbage counted as the film's steady work)
            foreach (var kv in Focus) foreach (var (group, _) in kv.Value) FocusLit(group);
        }

        // A cue can stay active for the rest of a sentence even after another subject has been named.
        // Resolve those overlaps once at authored word boundaries. Seeking uses the same schedule as playback.
        public struct GuidedSpan { public float Start, End; public int Cue; }
        public GuidedSpan[][] GuidedCues = new GuidedSpan[0][];

        readonly Dictionary<Mesh, Vector3[]> m_CueSurface = new Dictionary<Mesh, Vector3[]>();
        public Vector3[] CueSurface(Mesh mesh) => m_CueSurface.TryGetValue(mesh, out var surface) ? surface : null;

        void BuildGuidedCues()
        {
            if (CueFrom.Length != Segs.Length || CueTo.Length != Segs.Length) return;
            GuidedCues = new GuidedSpan[Segs.Length][];
            foreach (var c in Cues)
            {
                if (c.ScreenOnly && !c.Transport || c.HasArrow || c.Box || c.Panel || c.GlowDraws == null) continue;
                if (!Keys.TryGetValue(c.Seg, out var key)) continue;
                CellV3 aim = c.Ring == null ? key.T : Frames[c.Ring.Frame].Point(CellV3.From(c.Ring.Pos));
                double nearest = double.PositiveInfinity;
                foreach (var d in c.GlowDraws)
                {
                    bool protein = d.Prot != null || !string.IsNullOrEmpty(d.PickKey) && Proteins.ContainsKey(d.PickKey);
                    if (d.Mesh == null || d.Local == null || d.Retired || (!protein && c.Molecules == null && !c.Flash)) continue;
                    if (!m_CueSurface.ContainsKey(d.Mesh) && d.Mesh.isReadable)
                    {
                        // Only actual triangle corners can anchor the leader. A mesh's bounding-box centre can be in a hollow.
                        var positions = d.Mesh.vertices;
                        var indices = d.Mesh.GetTriangles(0);
                        var points = new Vector3[Math.Min(24, indices.Length)];
                        for (int j = 0; j < points.Length; j++) points[j] = positions[indices[(long)j * indices.Length / points.Length]];
                        m_CueSurface.Add(d.Mesh, points);
                    }
                    if (!protein || c.Molecules != null || c.Flash || d.Moves || d.PreMergeLocal != null || d.Count == 0) continue;
                    if (c.GlowDraws.Length > 1 && string.IsNullOrEmpty(c.Enzyme)) continue;
                    var bounds = d.Mesh.bounds; var frame = Frames[d.Frame];
                    for (int j = 0; j < d.Count; j++)
                    {
                        var matrix = d.Local[j]; Vector3 centre = matrix.MultiplyPoint3x4(bounds.center);
                        double distance = (frame.Point(CellV3.From(centre)) - aim).Length;
                        if (distance >= nearest) continue;
                        nearest = distance;
                        float r = bounds.extents.magnitude * Mathf.Max(matrix.GetColumn(0).magnitude, Mathf.Max(matrix.GetColumn(1).magnitude, matrix.GetColumn(2).magnitude));
                        c.GuidedAnchor = new Halo { Frame = d.Frame, Fade = d.Fade, Pos = centre, R = r };
                        c.AnchorDraw = d; c.AnchorInstance = j;
                    }
                }
            }
            for (int i = 0; i < Segs.Length; i++)
            {
                var bounds = new List<float> { Segs[i].Start, Segs[i].Start + Segs[i].Dur };
                for (int k = CueFrom[i]; k < CueTo[i]; k++)
                {
                    var c = Cues[k]; bounds.Add(c.T); bounds.Add(c.Until);
                    if (c.WordEnd > c.T && c.WordEnd < c.Until) bounds.Add(c.WordEnd);
                    if (c.Molecules == null || c.ScreenOnly) continue;
                    List<Cue> related = null;
                    for (int j = CueFrom[i]; j < CueTo[i]; j++)
                    {
                        var other = Cues[j];
                        if (j == k || other.ScreenOnly || other.Molecules == null || other.GlowDraws == null ||
                            other.T != c.T || other.WordEnd != c.WordEnd || other.Says != c.Says) continue;
                        foreach (var draw in other.GlowDraws)
                        {
                            if (c.GlowDraws != null && Array.IndexOf(c.GlowDraws, draw) >= 0) continue;
                            (related ??= new List<Cue>()).Add(other);
                            break;
                        }
                    }
                    c.CoNamed = related?.ToArray();
                }
                bounds.Sort();
                var spans = new List<GuidedSpan>();
                for (int n = 1; n < bounds.Count; n++)
                {
                    float a = bounds[n - 1], b = bounds[n]; if (b <= a) continue;
                    int best = -1;
                    for (int k = CueFrom[i]; k < CueTo[i]; k++)
                    {
                        var c = Cues[k]; if (a < c.T || a >= c.Until) continue;
                        if (best < 0 || Better(c, Cues[best], a)) best = k;
                    }
                    if (spans.Count > 0 && spans[spans.Count - 1].Cue == best)
                    {
                        var last = spans[spans.Count - 1]; last.End = b; spans[spans.Count - 1] = last;
                    }
                    else spans.Add(new GuidedSpan { Start = a, End = b, Cue = best });
                }
                GuidedCues[i] = spans.ToArray();
            }

            static bool Better(Cue a, Cue b, float at)
            {
                if (a.Sentence != b.Sentence) return a.Sentence > b.Sentence;
                bool speakingA = at < a.WordEnd, speakingB = at < b.WordEnd;
                if (speakingA != speakingB) return speakingA;
                if (a.T != b.T) return a.T > b.T;
                return Specificity(a) > Specificity(b);
            }
            static int Specificity(Cue c)
            {
                if (c.ScreenOnly && !c.Transport) return 0;
                if (c.HasArrow || c.Panel || c.Flash) return 5;
                if (c.Molecules != null || c.Enzyme.Length > 0 || c.DrawId.Length > 0) return 4;
                if (c.GuidedAnchor != null || c.FilmLabel != null) return 3;
                return c.Group.Length > 0 ? 2 : 1;
            }
        }

        public GuidedSpan GuidedAt(int seg, double t)
        {
            if (seg >= 0 && seg < GuidedCues.Length)
                foreach (var span in GuidedCues[seg]) if (t >= span.Start && t < span.End) return span;
            return new GuidedSpan { Cue = -1 };
        }

        // ---- what a highlight lights (owner, 24 Nov 2026: the object itself, in its own shape; never a sphere, ring or box) ----

        public const int LitWhole = 1, LitPart = 2, LitPlace = 3, LitGroupWide = 4, LitName = 5;
        public static readonly string[] LitKindNames = { "nothing drawn (words only)", "whole draws", "the part in its ring", "what is drawn at its place", "its whole group (its ring holds none of it)", "the piece its label names" };
        /// <summary>The draws a highlight lights and, for each, the part of it (null: all of it).</summary>
        public sealed class Lit { public Draw[] Draws = new Draw[0]; public Halo[] Mask = new Halo[0]; public int Kind; }
        readonly Dictionary<string, Lit> m_FocusLit = new Dictionary<string, Lit>();
        readonly Dictionary<Mesh, Vector3[]> m_LitVerts = new Dictionary<Mesh, Vector3[]>();

        /// <summary>A sentence's focus group (film.json focus): its glow draws, only the part its ring holds where it has a ring.</summary>
        /// <summary>One of the cue's draws went to the renderer lit in this frame or the one before.</summary>
        public static bool CueLitDrawn(Cue c, int frame, int within = 1) { foreach (var d in c.GlowDraws) if (d.HlFrame >= frame - within) return true; return false; }
        /// <summary>Frames with none of a cue's draws on screen before its words stand in (molecules drift in and out of the box:
        /// the words must not flicker, and a text that changes is rebuilt).</summary>
        public const int CueWordsAfter = 30;
        public Lit FocusLit(string group)
        {
            if (m_FocusLit.TryGetValue(group, out var lit)) return lit;
            var draws = new List<Draw>(); var masks = new List<Halo>();
            GlowGroups.TryGetValue(group, out var gl); Halos.TryGetValue(group, out var h);
            int kind = LitGroup(gl, h, FocusTextOf(group), group, draws, masks);
            m_FocusLit[group] = lit = new Lit { Draws = draws.ToArray(), Mask = masks.ToArray(), Kind = kind };
            return lit;
        }

        /// <summary>
        /// Adds what a highlight on (group, ring) lights. The group's draws whole when the ring holds all of them (or there is
        /// no ring); when the group reaches beyond its ring (twenty copies of a carrier and the ring on one; a mark on a part of a
        /// large mesh) only what the ring holds, as a sphere in the SHADER that cuts the glow, not a drawn thing; a ring with no
        /// group: the draws of its level whose surface is inside it (those whose model part is named by the words, where the data
        /// name parts). Returns how (LitWhole ...), 0 when nothing drawn is there.
        /// </summary>
        int LitGroup(List<Draw> group, Halo ring, string words, string name, List<Draw> draws, List<Halo> masks)
        {
            void Put(Draw d, Halo m) { int at = draws.IndexOf(d); if (at < 0) { draws.Add(d); masks.Add(m); } else if (m == null) masks[at] = null; }
            if (ring == null) { if (group == null || group.Count == 0) return 0; foreach (var d in group) Put(d, null); return LitWhole; }
            var hf = Frames[ring.Frame]; CellV3 hc = hf.Point(CellV3.From(ring.Pos)); double hr = ring.R * hf.UniformScale;
            if (group != null && group.Count > 0)
            {
                bool outside = false, inside = false; double reach = hr;
                foreach (var d in group)
                {
                    if (d.Mesh == null || d.Local == null || d.FibCap) continue;   // (the fascicles' cut faces lie on the view region, not in the level: lit as the bodies are)
                    if (d.Moves) { outside = true; inside = true; continue; }   // (where it is now is not where it was built: the ring's own sphere)
                    var local = d.PreMergeLocal ?? d.Local; var mesh = d.PreMergeMesh ?? d.Mesh; int count = d.PreMergeLocal != null ? d.PreMergeCount : d.Count;
                    var df = Frames[d.Frame]; double fs = df.UniformScale; var b = mesh.bounds; int n = Math.Min(Math.Min(count, local.Length), 4096);
                    for (int i = 0; i < n; i++)
                    {
                        var m = local[i]; double sc = Math.Max(m.GetColumn(0).magnitude, Math.Max(m.GetColumn(1).magnitude, m.GetColumn(2).magnitude)) * fs;
                        double rw = b.extents.magnitude * sc, dist = (df.Point(CellV3.From(m.MultiplyPoint3x4(b.center))) - hc).Length;
                        if (rw > 2 * hr) { outside = true; if (dist < hr + rw && LitMeshIn(mesh, m, df, hc, hr, 0)) inside = true; }   // a part of a large mesh
                        else if (dist > hr) outside = true;
                        else { inside = true; reach = Math.Max(reach, dist + rw); }
                    }
                }
                if (!outside) { foreach (var d in group) Put(d, null); return LitWhole; }
                if (!inside) { foreach (var d in group) Put(d, null); return LitGroupWide; }
                var part = new Halo { Frame = ring.Frame, Fade = ring.Fade, Pos = ring.Pos, R = (float)(Math.Min(reach, 3 * hr) / hf.UniformScale) };
                foreach (var d in group) Put(d, part);
                return LitPart;
            }
            // no group: what is drawn there
            var found = new List<Draw>(); var score = new List<int>(); int best = 0;
            foreach (var d in Draws)
            {
                // (not what moves - a pool of molecules is not "at" a place - and not the shed-able context)
                if (d.Fade != ring.Fade || d.Mesh == null || d.Local == null || d.Count == 0 || d.Retired || d.FibCap || d.Bubble || d.Additive || d.Context || d.Moves) continue;
                var local = d.PreMergeLocal ?? d.Local; var mesh = d.PreMergeMesh ?? d.Mesh; int count = d.PreMergeLocal != null ? d.PreMergeCount : d.Count;
                var df = Frames[d.Frame]; double fs = df.UniformScale; var b = mesh.bounds; int n = Math.Min(Math.Min(count, local.Length), 4096); bool hit = false;
                for (int i = 0; i < n && !hit; i++)
                {
                    var m = local[i]; double sc = Math.Max(m.GetColumn(0).magnitude, Math.Max(m.GetColumn(1).magnitude, m.GetColumn(2).magnitude)) * fs;
                    double rw = b.extents.magnitude * sc, dist = (df.Point(CellV3.From(m.MultiplyPoint3x4(b.center))) - hc).Length;
                    if (dist > hr + rw) continue;
                    hit = rw <= hr ? dist <= hr : LitMeshIn(mesh, m, df, hc, hr, rw);
                }
                if (!hit) continue;
                int sco = LitPartScore(d.Part ?? (Data ? null : d.Name), words, name); found.Add(d); score.Add(sco); if (sco > best) best = sco;
            }
            if (found.Count == 0) return 0;
            for (int i = 0; i < found.Count; i++) if (score[i] == best) Put(found[i], ring);
            return LitPlace;
        }

        /// <summary>A label cue with no ring and no group: the draws of the label's level whose model part its words name
        /// (film.json draws[].journey.part), whole. 0 where the data name no such part.</summary>
        int LitByName(int fade, string words, List<Draw> draws, List<Halo> masks)
        {
            int best = 0; foreach (var d in Draws) if (d.Fade == fade && d.Mesh != null && !d.Bubble) best = Math.Max(best, LitPartScore(d.Part ?? (Data ? null : d.Name), words, ""));
            if (best < 2) return 0;
            foreach (var d in Draws) if (d.Fade == fade && d.Mesh != null && !d.Bubble && LitPartScore(d.Part ?? (Data ? null : d.Name), words, "") == best && !draws.Contains(d)) { draws.Add(d); masks.Add(null); }
            return LitName;
        }

        /// <summary>The mesh's own surface reaches into the sphere (body metres): one of its vertices (up to 20,000 of them, evenly
        /// taken) lies inside 1.25 radii. A mesh of a few large faces (a membrane patch) counts as in when it is the group's own or
        /// no more than four rings in size: its vertices say nothing.</summary>
        bool LitMeshIn(Mesh mesh, Matrix4x4 m, CellM4 df, CellV3 hc, double hr, double size)
        {
            if (!m_LitVerts.TryGetValue(mesh, out var vs))
            {
                vs = null;
                if (mesh.isReadable && mesh.vertexCount >= 64)
                {
                    var all = mesh.vertices; int step = Math.Max(1, all.Length / 20000); vs = new Vector3[(all.Length + step - 1) / step];
                    for (int i = 0, k = 0; i < all.Length && k < vs.Length; i += step) vs[k++] = all[i];
                }
                m_LitVerts[mesh] = vs;
            }
            if (vs == null) return size <= 4 * hr;   // (by place: not a slab of membrane many times the ring - a round patch of it would be a ring again)
            double lim = hr * 1.25; lim *= lim;
            foreach (var v in vs) { var q = df.Point(CellV3.From(m.MultiplyPoint3x4(v))) - hc; if (q.x * q.x + q.y * q.y + q.z * q.z <= lim) return true; }
            return false;
        }

        /// <summary>How well a model part's name ("glomerulus_capillaries") fits the words said ("glomerulus") and the ring's
        /// name ("glom", "s3Mark"): 2 for each word of four letters or more whose first five letters start a word of the part,
        /// 1 for each piece of the ring's name that starts one.</summary>
        static int LitPartScore(string part, string words, string name)
        {
            if (string.IsNullOrEmpty(part)) return 0;
            var pw = part.ToLowerInvariant().Split('_', ' ', ',', '(', ')'); int s = 0;   // (Krebs: its draws' own names)
            foreach (var w in (words ?? "").ToLowerInvariant().Split(' ', '-', ',', ':', '(', ')'))
            {
                if (w.Length < 4) continue;
                string st = w.Substring(0, Math.Min(5, w.Length));
                foreach (var x in pw) if (x.StartsWith(st, StringComparison.Ordinal)) { s += 2; break; }
            }
            int a = 0; name = name ?? "";
            for (int i = 1; i <= name.Length; i++)
                if (i == name.Length || char.IsUpper(name[i]))
                {
                    string t = name.Substring(a, i - a).ToLowerInvariant(); a = i;
                    if (t.Length < 2 || t == "mark") continue;
                    foreach (var x in pw) if (x.StartsWith(t, StringComparison.Ordinal)) { s += 1; break; }
                }
            return s;
        }

        /// <summary>
        /// Krebs is built in code, and its capillaries are its own (the Voronoi corners of its irregular fibres), not the web page's
        /// lattice corners that film.json exports: the "caps" ring sits on the port's capillary nearest the exported one (exact ties
        /// by angle), and that capillary is the one the label names. The exported point itself (-45, 26 um) lies inside a fibre in
        /// the port (data/films-port/SYNC.md section 8, round 2b, Krebs s5.6).
        /// </summary>
        void PortHalos(object j)
        {
            var hj = G(G(j, "halos"), "caps");
            if (hj == null || CapCentres.Count == 0 || !Halos.TryGetValue("caps", out var h)) return;
            var p = Vec(G(hj, "pos")); Vector3 best = CapCentres[0]; float bd = float.MaxValue;
            foreach (var c in CapCentres)
            {
                float dd = new Vector2(c.x - p.x, c.y - p.y).magnitude;
                if (dd < bd - 0.01f) { bd = dd; best = c; }   // (CapCentres is in angle order among equals: the first of a tie stays)
            }
            h.Pos = new Vector3(best.x, best.y, h.Pos.z);
            int k = NearCaps.FindIndex(c => (c - best).sqrMagnitude < 1e-6f);
            if (k > 0) { NearCaps.RemoveAt(k); NearCaps.Insert(0, best); }
            foreach (var l in Labels) if (l.Text == "capillary + red blood cells") l.Pos = new Vector3(best.x, best.y + 14f, l.Pos.z);
            Debug.Log($"[Cellular] krebs: the caps ring on the port's capillary ({best.x:F3}, {best.y:F3}) um (tissue), {bd:F1} um from film.json's ({p.x:F2}, {p.y:F2}), which lies inside a fibre in the port");
        }

        static string Cap(string s) => string.IsNullOrEmpty(s) ? "" : char.ToUpperInvariant(s[0]) + s.Substring(1);
        /// <summary>The font has no arrows or typographic dashes (DESIGN: ASCII only on dynamic labels).</summary>
        static string Ascii(string s) => s.Replace('→', '>').Replace('–', '-').Replace('—', '-').Replace('≈', '~').Replace('₂', '2');
        /// <summary>"glucose (shown at g5)" names a sentence id, which means nothing on screen: it reads "glucose (shown later,
        /// closer in)" - later or earlier in the film, closer in or further out than this sentence's view.</summary>
        string Readable(string s, int seg)
        {
            int a = s.IndexOf("(shown at ", StringComparison.Ordinal); if (a < 0) return s;
            int b = s.IndexOf(')', a); if (b < 0) return s;
            string id = s.Substring(a + 10, b - a - 10); int at = Array.FindIndex(Segs, x => x.Id == id);
            if (at < 0 || !Keys.TryGetValue(id, out var k) || seg < 0 || seg >= Segs.Length || !Keys.TryGetValue(Segs[seg].Id, out var here)) return s;
            return s.Substring(0, a) + "(shown " + (at > seg ? "later" : "earlier") + (k.D < here.D ? ", closer in)" : ", further out)") + s.Substring(b + 1);
        }

        /// <summary>The motion mode key the simulation runs in now (sim.timeScales key).</summary>
        public string MotionKey => Sim is CellFilmSimGeneric g && g.ResolvedMode(Microseconds).Length > 0 ? g.ResolvedMode(Microseconds) : Microseconds ? "us" : "ms";
        public MotionMode MotionNow => MotionModes.TryGetValue(MotionKey, out var m) ? m : null;
    }

    public partial class AnatomyCubeSection
    {
        // ---- motion (behaviours.motion) ----------------------------------------------------------------------------------------

        /// <summary>How the molecules are drawn this frame (CellShow): held at the slower time scales, the orientation resampled
        /// only in a sentence that says they tumble, the rotor turning only where the narration speaks of it.</summary>
        void CellMotionApply()
        {
            var f = m_Cell; var sh = f.Show; sh.RealClock = Time.unscaledTime;
            if (f.Sim != null && !ReferenceEquals(f.Sim.Show, sh)) f.Sim.Show = sh;
            var mode = f.MotionNow; var seg = f.MotionSegs != null && m_CellSeg >= 0 && m_CellSeg < f.MotionSegs.Length ? f.MotionSegs[m_CellSeg] : null;
            f.ProtonDirection = seg != null && CellTime >= seg.ProtonAt ? seg.ProtonDirection : 0;
            if (mode == null) { sh.Held = false; sh.Tumble = false; sh.ProductsWalk = false; sh.ProtonRate = f.Microseconds ? 0 : 0.8; f.RotorMoves = true; return; }   // a film without the data
            sh.Held = mode.Held; sh.Tumble = seg != null && seg.Tumble;
            // movers[m]: products walk like the small molecules at a walking scale; protons cross at the sourced rate
            sh.ProductsWalk = mode.ProductsWalk; sh.WalkD = f.MotionD; sh.RealPerFilm = mode.RealPerFilm; sh.LeaveNm = mode.BoxNm * 0.5; sh.ProtonRate = mode.ProtonRate;
            f.RotorMoves = seg != null && seg.Rotor;
        }

        /// <summary>The level line's clock for the molecule level: behaviours.motion.modes[mode].clock (null: no data).</summary>
        string CellMotionClock() { var m = m_Cell?.MotionNow; return m != null && m.Clock.Length > 0 ? m.Clock : null; }

        // ---- the cue camera (perf_model.mjs viewAt "guided+cues") ---------------------------------------------------------------

        readonly Dictionary<CellularFilm, CellularFilm.CamEv[][]> m_CellCamExplore = new Dictionary<CellularFilm, CellularFilm.CamEv[][]>();

        /// <summary>The base path at time t of sentence i (CellFilmView before the cues), GUIDED or EXPLORE keys.</summary>
        void CellBaseAt(int i, double t, bool guided, out CellV3 T, out double d, out CellV3 dir)
        {
            var s = m_Cell.Segs[i];
            var to = CellKeyOf(i, guided); var from = i > 0 ? CellKeyOf(i - 1, guided) : to;   // the first sentence starts on its own view
            double e = CellEase(Math.Min(1, (t - s.Start) / s.Dur / 0.82));
            double lf = Math.Log(from.D), lt = Math.Log(to.D); d = Math.Exp(lf + (lt - lf) * e);
            bool big = Math.Abs(lt - lf) > 0.7;
            double w = big ? (d - from.D) / (to.D - from.D) : e;
            T = CellV3.Lerp(from.T, to.T, w);
            dir = CellV3.Lerp(from.Dir, to.Dir, e).Normalized;
        }

        /// <summary>The cue camera over the base path (T, d): at a cue with camera "reframe" the view eases (smoothstep, 1.2 s) from
        /// the previous goal to its target and distance and holds; "base" eases back to the base path; at a sentence's start it
        /// eases from the last goal of the sentence before to the base path. T linear, d in log; the direction stays the path's.</summary>
        void CellCueView(CellularFilm.CamEv[][] ev, int i, double t, bool guided, ref CellV3 T, ref double d)
        {
            CellAuthoredView(ev, i, t, guided, ref T, ref d);
            if (!guided || !ReferenceEquals(ev, m_Cell.CamGuided)) return;
            m_Cell.ResolveCues();
            var span = m_Cell.GuidedAt(i, t);
            // Short lists of names use the pointer; a camera move needs time to arrive and hold.
            double duration = span.End - span.Start;
            if (span.Cue < 0 || duration <= 2.8) return;
            var c = m_Cell.Cues[span.Cue];
            var h = c.GuidedAnchor;
            var draw = c.AnchorDraw;
            if (h == null || h.R <= 0f || draw == null || draw.Retired) return;
            // Keep the framing anchored in the environment during a protein's brief binding-state
            // mesh swap. The pointer separately checks what is actually visible this frame.
            var frame = m_Cell.Frames[h.Frame];
            CellV3 centre = frame.Point(CellV3.From(h.Pos));
            double r = h.R * frame.UniformScale, half = d * CellTan;
            if (half <= 0) return;
            double fill = r / half;
            double smallWeight = CellEase((.22 - fill) / .08);
            double edgeWeight = CellEase(((centre - T).Length / half + fill - .86) / .20);
            double targetD = Math.Max(r / (.48 * CellTan), d * .38);
            var level = m_Cell.Levels[h.Fade];
            double visibility = Math.Min(CellularFilm.AlphaOf(level, d), CellularFilm.AlphaOf(level, targetD));
            double weight = CellEase(Math.Min(t - span.Start, span.End - t) / 1.35)
                * CellEase((duration - 2.8) / 1.2) * CellEase((visibility - .40) / .25)
                * CellEase((1 - fill) / .20) * Math.Max(smallWeight, edgeWeight);
            if (weight <= 0) return;
            T = CellV3.Lerp(T, centre, weight);
            d = Math.Exp(Math.Log(d) + (Math.Log(Math.Max(2e-9, targetD)) - Math.Log(d)) * weight);
        }

        void CellAuthoredView(CellularFilm.CamEv[][] ev, int i, double t, bool guided, ref CellV3 T, ref double d)
        {
            if (ev == null || i >= ev.Length || ev[i] == null) return;
            var e = ev[i]; var s = m_Cell.Segs[i];
            CellularFilm.CamEv prev = default, cur = default; double t0 = s.Start;   // (Kind 0: the base path)
            if (i > 0 && ev[i - 1] != null && ev[i - 1].Length > 0) prev = ev[i - 1][ev[i - 1].Length - 1];
            for (int k = 0; k < e.Length; k++) { if (e[k].At > t) break; prev = cur; cur = e[k]; t0 = e[k].At; }
            if (prev.Kind == 0 && cur.Kind == 0) return;
            double w = CellEase((t - t0) / CellularFilm.CueEaseS);
            CellV3 pT = T, cT = T; double pD = d, cD = d;
            Goal(prev, ref pT, ref pD); Goal(cur, ref cT, ref cD);
            T = CellV3.Lerp(pT, cT, w); d = Math.Min(3.0, Math.Max(2e-9, Math.Exp(Math.Log(pD) + (Math.Log(cD) - Math.Log(pD)) * w)));
            void Goal(CellularFilm.CamEv g, ref CellV3 gT, ref double gD)
            {
                if (g.Kind == 1) { gT = g.T; gD = g.D; }
                else if (g.Kind == 2) { CellBaseAt(i, t, true, out gT, out gD, out _); }   // the GUIDED base path (it frames what the narration names)
            }
        }

        /// <summary>
        /// EXPLORE's cue camera (once per film): the same reframes as GUIDED (their fill is measured on a sphere round the target,
        /// so they frame the thing from any angle), "base" to the film's own target and distance (which frames the later name); and where a cue names a thing that
        /// EXPLORE's centred view does not frame but the film's own camera does, the view eases to the film's own target and
        /// distance (never its angle: the angle stays the viewer's) - at least 1.2 s from any other camera change, and over before
        /// the sentence ends.
        /// </summary>
        CellularFilm.CamEv[][] CellCamExplore()
        {
            var f = m_Cell; if (f.CamGuided.Length != f.Segs.Length) return null;
            if (m_CellCamExplore.TryGetValue(f, out var have)) return have;
            f.ResolveCues();
            var all = new CellularFilm.CamEv[f.Segs.Length][]; var ev = new List<CellularFilm.CamEv>();
            for (int i = 0; i < f.Segs.Length; i++)
            {
                all[i] = (CellularFilm.CamEv[])f.CamGuided[i].Clone();
                // "base" (back to the sentence's own camera, which frames the later name) is the film's own target and distance here too
                for (int k = 0; k < all[i].Length; k++) if (all[i][k].Kind == 0) all[i][k].Kind = 2;
            }
            int added = 0;
            for (int i = 0; i < f.Segs.Length; i++)
            {
                var s = f.Segs[i]; float end = s.Start + s.Dur;
                for (int k = f.CueFrom[i]; k < f.CueTo[i]; k++)
                {
                    var c = f.Cues[k];
                    if (c.CamMode != 0 || c.ScreenOnly || (c.Highlight != "ring" && c.Highlight != "arrow") || !CellCueSphere(c)) continue;
                    // the first moment (from the word, or from when its level shows) where EXPLORE does not frame it and the film's own
                    // camera does, 1.2 s on; at least 1.2 s from any other change of the camera
                    float last = Mathf.Min(end, c.Until) - CellularFilm.CueEaseS, ts = -1f;
                    bool framed = false;
                    for (float t = Mathf.Max(c.T, c.VisFrom); t <= last; t += 0.25f)
                    {
                        if (CellCueFillAt(all, i, t, false, c) <= 1.0 / CellFrameMargin) { framed = true; break; }   // EXPLORE frames it already
                        bool near = false; foreach (var x in all[i]) if (Math.Abs(x.At - t) < CellularFilm.CueEaseS) near = true;
                        if (near) continue;
                        if (CellCueFillAt(f.CamGuided, i, t + CellularFilm.CueEaseS, true, c) <= 1.0 / CellFrameMargin) { ts = t; break; }
                    }
                    if (framed || ts < 0f) continue;
                    ev.Clear(); ev.AddRange(all[i]); ev.Add(new CellularFilm.CamEv { At = ts, Kind = 2 }); ev.Sort((a, b) => a.At.CompareTo(b.At)); all[i] = ev.ToArray(); added++;
                }
            }
            m_CellCamExplore[f] = all;
            Debug.Log($"[Cellular] cue camera {f.Id}: {f.Cues.Length} cues; EXPLORE takes the film's own framing for {added} of them");
            return all;
        }

        /// <summary>A cue's subject in the view at time t (base path + cue camera, no hand zoom): (|centre - target| + r) / (d tan 22.5),
        /// as framing_measure.mjs measures it (direction-free: a sphere round the target, so the same from every angle).</summary>
        double CellCueFillAt(CellularFilm.CamEv[][] ev, int i, double t, bool guided, CellularFilm.Cue c) => CellCueFillAt(ev, i, t, guided, c, out _);
        double CellCueFillAt(CellularFilm.CamEv[][] ev, int i, double t, bool guided, CellularFilm.Cue c, out double d)
        {
            CellBaseAt(i, t, guided, out var T, out d, out _);
            CellAuthoredView(ev, i, t, guided, ref T, ref d);
            return ((c.C - T).Length + c.R) / (d * CellTan);
        }

        /// <summary>The cue's subject as a sphere (body metres): its ring's group by its real geometry (CellGroupSphere), else its
        /// own ring, else the label it names; an arrow is taken in.</summary>
        bool CellCueSphere(CellularFilm.Cue c)
        {
            if (c.SphereDone) return c.HasSphere;
            c.SphereDone = true; var f = m_Cell; f.ResolveCues();
            if (c.Ring != null)
            {
                string g = c.OwnRing != null ? "" : c.HaloName.Length > 0 ? c.HaloName : c.Group.Length > 0 ? c.Group : c.Enzyme;
                if (g.Length > 0 && c.OwnRing == null) { var (sc, sr) = CellGroupSphere(f, g, c.Ring); c.C = sc; c.R = sr; }
                else { var hf = f.Frames[c.Ring.Frame]; c.C = hf.Point(CellV3.From(c.Ring.Pos)); c.R = c.Ring.R * hf.UniformScale; }
                c.Fade = c.Ring.Fade; c.HasSphere = true;
            }
            else if (c.FilmLabel != null) { var lf = f.Frames[c.FilmLabel.Frame]; c.C = lf.Point(CellV3.From(c.FilmLabel.Pos)); c.R = 0; c.Fade = c.FilmLabel.Fade; c.HasSphere = true; }
            if (c.HasArrow)
            {
                var af = f.Frames[c.ArrowFrame]; CellV3 a = af.Point(CellV3.From(c.ArrowFrom)), b = af.Point(CellV3.From(c.ArrowTo));
                if (!c.HasSphere) { c.C = (a + b) * 0.5; c.R = (b - a).Length * 0.5; c.HasSphere = true; if (c.Fade < 0) c.Fade = f.SlabLevel; }
                else { CellUnion(ref c.C, ref c.R, a, 0); CellUnion(ref c.C, ref c.R, b, 0); }
            }
            return c.HasSphere;
        }

        // ---- the cue highlights ----------------------------------------------------------------------------------------------

        /// <summary>What the self-test reads: each cue highlight drawn this frame - which cue, how, where (room) and its words.</summary>
        public struct CellCueShown { public int Cue; public int How; public Vector3 At; public string Text; }
        public const int CueRing = 1, CueGlow = 2, CueTag = 3, CueScreen = 4, CueAhead = 5, CueArrow = 6, CueCallout = 7, CueBox = 8, CuePanel = 9;
        public readonly CellCueShown[] CellCuesShown = new CellCueShown[24];
        public int CellCuesShownCount { get; private set; }
        const int CueMaxActive = 8;
        readonly int[] m_CueActive = new int[CueMaxActive]; int m_CueActiveN;
        readonly string[] m_CueGroups = new string[CueMaxActive]; int m_CueGroupsN;
        bool m_CueBoxNow, m_CuePanelNow;
        bool CellGuidedVisualCue { get; set; }
        readonly CellularFilm.Halo m_CueInstanceMask = new CellularFilm.Halo();
        CellularFilm.Cue m_PointCue;
        CellularFilm.Draw m_PointDraw;
        int m_PointInstance = -1;
        bool m_CueHasPoint;
        Vector3 m_CueWorldPoint;
        float m_CueWorldRadius;

        // Follow a real instance of a named species. Keep the same slot while it remains visible;
        // never turn a moving pool into a camera target or point at an inactive instance.
        bool CellCuePoint(CellularFilm.Cue c)
        {
            if (c.ScreenOnly && !c.Transport || c.HasArrow || c.CoNamed != null) return false;
            if (c.GuidedAnchor != null && Visible(c.AnchorDraw, c.AnchorInstance, c.GuidedAnchor)) return true;
            if (c.Molecules == null && !c.Flash || c.GlowDraws == null) return false;
            if (ReferenceEquals(c, m_PointCue) && Visible(m_PointDraw, m_PointInstance, null)) return true;
            m_PointCue = c; m_PointDraw = null; m_PointInstance = -1;
            float best = float.PositiveInfinity;
            foreach (var d in c.GlowDraws)
            {
                if (d.Mesh == null || !m_Cell.Levels[d.Fade].Vis) continue;
                var b = d.Mesh.bounds;
                for (int j = 0; j < d.Count; j++)
                {
                    if (d.HiddenInstance == j || d.StateHide != null && d.StateHide[j]) continue;
                    Vector3 pos = m_CellLevelBox[d.Frame].MultiplyPoint3x4(d.Local[j].MultiplyPoint3x4(b.center));
                    float dist = pos.sqrMagnitude;
                    if (dist >= best || !Inside(pos) || !Visible(d, j, null)) continue;
                    best = dist;
                }
            }
            return m_PointDraw != null;

            bool Inside(Vector3 pos) => CellSphere ? pos.sqrMagnitude < CellHalf * CellHalf * .90f
                : Mathf.Max(Mathf.Abs(pos.x), Mathf.Max(Mathf.Abs(pos.y), Mathf.Abs(pos.z))) < CellHalf * .96f;
            bool Visible(CellularFilm.Draw d, int j, CellularFilm.Halo h)
            {
                if (d == null || d.Retired || j < 0 || j >= d.Count || d.HiddenInstance == j || d.StateHide != null && d.StateHide[j]) return false;
                if (m_Cell.Levels[d.Fade].Alpha * d.Opacity < .12f || m_Cell.Levels[d.Fade].Alpha < .5f) return false;
                var points = m_Cell.CueSurface(d.Mesh); if (points == null) return false;
                var matrix = d.Local[j]; var room = m_CellLevelM[d.Frame]; var box = m_CellLevelBox[d.Frame];
                var eye = CellHead; if (eye == null) return false;
                Vector3 eyePos = eye.position; var cut = d.Cut ? Shader.GetGlobalVector("_CellCut") : Vector4.zero;
                var mito = d.MitoClip ? Shader.GetGlobalVector("_CellMito") : Vector4.zero;
                float nearest = float.PositiveInfinity;
                foreach (var v in points)
                {
                    Vector3 level = matrix.MultiplyPoint3x4(v);
                    if (!Inside(box.MultiplyPoint3x4(level)) || d.HoleR > 0 && level.x * level.x + level.y * level.y < d.HoleR * d.HoleR) continue;
                    Vector3 p = room.MultiplyPoint3x4(level);
                    Vector4 w = new Vector4(p.x, p.y, p.z, 1);
                    if (d.Cut && Vector4.Dot(w, cut) < 0 || d.MitoClip && Vector4.Dot(w, mito) < 0) continue;
                    float dist = (p - eyePos).sqrMagnitude;
                    if (dist < nearest) { nearest = dist; m_CueWorldPoint = p; }
                }
                if (float.IsPositiveInfinity(nearest)) return false;
                var bounds = d.Mesh.bounds;
                float radius = h != null ? h.R : bounds.extents.magnitude * Mathf.Max(matrix.GetColumn(0).magnitude, Mathf.Max(matrix.GetColumn(1).magnitude, matrix.GetColumn(2).magnitude));
                m_CueWorldRadius = radius * room.GetColumn(0).magnitude;
                m_CueInstanceMask.Frame = d.Frame; m_CueInstanceMask.Fade = d.Fade;
                m_CueInstanceMask.Pos = h != null ? h.Pos : matrix.MultiplyPoint3x4(bounds.center); m_CueInstanceMask.R = radius;
                m_PointCue = c; m_PointDraw = d; m_PointInstance = j; return true;
            }
        }
        readonly List<TextMeshPro> m_CueTags = new List<TextMeshPro>(), m_CueScreens = new List<TextMeshPro>();
        /// <summary>A cue tag over the thing it names (a pool: made at the film's load, CellPrefillUi, not when a sentence needs one).</summary>
        TextMeshPro CellNewCueTag()
        {
            var t = HoloFactory.Label(null, "", Vector3.zero, 0.01f, CellCueColour, TextAlignmentOptions.Center);
            t.gameObject.name = "Cellular cue tag"; t.textWrappingMode = TextWrappingModes.NoWrap; t.overflowMode = TextOverflowModes.Overflow; t.fontStyle = FontStyles.Bold; t.richText = true;
            var fm = t.fontMaterial; if (fm.HasProperty("unity_GUIZTestMode")) fm.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
            fm.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 72;
            // Keep the baseline at the leader. A centre-aligned label in the default 500-unit rectangle sits metres above its pivot.
            t.alignment = TextAlignmentOptions.Bottom; t.rectTransform.sizeDelta = new Vector2(48f, 1.5f);
            t.rectTransform.pivot = new Vector2(0.5f, 0f);
            m_CueTags.Add(t); return t;
        }
        /// <summary>A cue's words beside the subtitle strip (the same pool rule).</summary>
        TextMeshPro CellNewCueScreen()
        {
            if (m_CueScreenRoot == null)
            {
                // beside the subtitle strip, in its tilted plane; its own root, so the tags stay when the subtitles are off
                m_CueScreenRoot = new GameObject("Cellular cue tags").transform; m_CueScreenRoot.SetParent(m_CellUi, false);
                m_CueScreenRoot.localPosition = m_CellSubRoot.localPosition; m_CueScreenRoot.localRotation = m_CellSubRoot.localRotation;
            }
            var t = CellText(m_CueScreenRoot, Vector3.zero, 0.0165f, TextAlignmentOptions.Left, new Vector2(0.3f, 0.026f));
            t.gameObject.name = "Cellular cue tag (screen)"; t.textWrappingMode = TextWrappingModes.NoWrap; t.overflowMode = TextOverflowModes.Overflow; t.fontStyle = FontStyles.Bold;
            t.color = CellCueColour; t.rectTransform.pivot = new Vector2(0f, 0.5f);
            m_CueScreens.Add(t); return t;
        }
        static readonly Color CellCueColour = new Color(1f, 0.9f, 0.42f), CellCueRingColour = new Color(0.82f, 0.98f, 1f, 0.8f);
        Transform m_CueScreenRoot;

        /// <summary>A group a cue lights now: its plain "in focus" text steps aside for the cue's own (CellDrawRings).</summary>
        bool CellCueGroup(string g) { for (int i = 0; i < m_CueGroupsN; i++) if (m_CueGroups[i] == g) return true; return false; }

        /// <summary>Before the draws: which cues are spoken now (from t to until), and the steady glow of what they name. No allocation.</summary>
        void CellCueTick()
        {
            m_CueActiveN = 0; m_CueGroupsN = 0; m_CueBoxNow = m_CuePanelNow = false;
            CellGuidedVisualCue = false;
            m_CueHasPoint = false;
            var f = m_Cell; foreach (var l in f.Labels) l.Cued = false;
            if (f.Cues.Length == 0 || m_CellSeg < 0 || m_CellSeg >= f.CueFrom.Length) return;
            f.ResolveCues();
            bool guided = CellGuided && !CellHlLegacy;
            if (guided && f.HandoffCargo != null && f.Segs[m_CellSeg].Id == "s12" && CellTime >= 178.075f)
            {
                // In the final sentence the widening view of the live crowd carries the meaning of "cycle".
                // The opening sentence still points at the three irreversible reactions on the panel.
                CellGuidedVisualCue = true;
                foreach (var draw in f.Draws)
                    if (draw.HlRank == 1) draw.GlowNow *= 1f - Mathf.Clamp01((CellTime - 178.075f) * 2f);
                int active = f.GuidedAt(m_CellSeg, CellTime).Cue;
                if (active >= 0 && CellTime < 187.05f)
                {
                    m_CueActive[m_CueActiveN++] = active;
                    var cue = f.Cues[active];
                    var subject = cue.Id == "s12.2" ? f.HandoffDonor : cue.Id == "s12.3" ? f.HandoffReceiver : f.HandoffCargo;
                    if (subject.Count > 0) { subject.HlRank = 2; subject.GlowNow = subject == f.HandoffCargo ? .12f : .45f; }
                }
                return;
            }
            int first = f.CueTo[m_CellSeg] - 1, last = f.CueFrom[m_CellSeg];
            if (guided)
            {
                int winner = f.GuidedAt(m_CellSeg, CellTime).Cue;
                if (winner < 0) return;
                first = last = winner;
                var c = f.Cues[winner];
                m_CueHasPoint = CellCuePoint(c);
                CellGuidedVisualCue = m_CueHasPoint || !c.ScreenOnly && (c.Box || c.Panel || c.HasArrow && f.Levels[f.SlabLevel].Vis ||
                    c.FilmLabel != null && f.Levels[c.FilmLabel.Fade].Vis || c.Ring != null && f.Levels[c.Ring.Fade].Alpha >= .5f && c.GlowDraws != null);
                if (CellGuidedVisualCue)
                    foreach (var d in f.Draws)
                        if (d.HlRank == 1) d.GlowNow *= .18f;
            }
            for (int k = first; k >= last && m_CueActiveN < CueMaxActive; k--)
            {
                var c = f.Cues[k]; if (CellTime < c.T || CellTime >= c.Until) continue;
                m_CueActive[m_CueActiveN++] = k;
                if (c.ScreenOnly && !m_CueHasPoint) continue;
                if (c.Group.Length > 0 && m_CueGroupsN < CueMaxActive) m_CueGroups[m_CueGroupsN++] = c.Group;
                if (c.Box) m_CueBoxNow = true;
                if (c.Panel) m_CuePanelNow = true;
                if (c.FilmLabel != null) c.FilmLabel.Cued = true;
                // The thing itself glows in its own shape, with three short attention pulses as its word is said, then calm (owner,
                // 24 Nov 2026; this replaces "no pulse" of SYNC.md section 6: the pulse is light only - brighter, a wider rim -
                // and nothing moves, so it cannot read as vibration under a 1 µs clock). The pulse runs on the film's own time
                // from the word (or from when its level shows, or from a seek that lands inside the cue).
                // (the named species, flashes and things that fill the view at full strength; the rest a little less)
                if (c.GlowDraws != null)
                {
                    float g = c.Highlight == "glow" || c.Molecules != null || c.Flash ? 1f : 0.85f;
                    if (CellHlLegacy) { foreach (var d in c.GlowDraws) if (d.GlowNow < g) d.GlowNow = g; continue; }
                    float pulse = CellHlPulse(CellHlSince(Mathf.Max(c.T, c.VisFrom), c.Until));
                    if (guided && c.CoNamed != null)
                        foreach (var other in c.CoNamed)
                            foreach (var d in other.GlowDraws)
                            { d.HlRank = 2; d.HlMask = null; d.GlowNow = g; d.HlPulse = pulse; }
                    for (int i = 0; i < c.GlowDraws.Length; i++)
                    {
                        var d = c.GlowDraws[i]; var mask = m_CueHasPoint && ReferenceEquals(d, m_PointDraw) ? m_CueInstanceMask : c.GlowMask[i];
                        if (d.HlRank < 2) { d.HlRank = 2; d.HlMask = mask; d.GlowNow = g; d.HlPulse = pulse; }   // (a cue takes the draw over from the sentence's focus)
                        else { if (mask == null) d.HlMask = null; if (d.GlowNow < g) d.GlowNow = g; if (d.HlPulse < pulse) d.HlPulse = pulse; }   // (two cues on one draw: the first one's part, or all of it)
                    }
                }
            }
        }

        /// <summary>The cue highlights (after the focus texts and the callouts): the thing glowing in its own shape with the cue's words over it, an
        /// arrow across the membrane, a tag on the object, or a tag beside the subtitle for a name with nothing drawn at this
        /// scale ("..., ahead" while its level is still coming). Words always shown with LABELS on.</summary>
        void CellDrawCues(Vector3 eye, Vector3 right, Vector3 up, Vector3 lineEye)
        {
            int nShown = 0, tags = 0, screens = 0, cur = -1; var f = m_Cell; var toBox = Quaternion.Inverse(m_CellBoxRot);
            var mode = f.MotionNow; bool protHeld = mode != null && mode.ProteinsLabelled;
            bool handoff = f.HandoffWeight > 0f && CellTime >= 178.075f;
            if (handoff && f.HandoffWeight > .55f)
            {
                cur = m_CueActiveN > 0 ? m_CueActive[0] : -1;
                var room = m_CellLevelM[CellularFilm.FrameMito];
                void HandoffLabel(string text, Vector3 nm, float x, float y, Color colour)
                {
                    Vector3 point = room.MultiplyPoint3x4(nm);
                    Note(CueTag, point, text);
                    if (!CellLabels) return;
                    if (tags >= m_CueTags.Count) CellNewCueTag();
                    var tag = m_CueTags[tags++];
                    if (!tag.gameObject.activeSelf) tag.gameObject.SetActive(true);
                    tag.enableAutoSizing = false; tag.fontSize = 10f;
                    tag.textWrappingMode = TextWrappingModes.NoWrap; tag.overflowMode = TextOverflowModes.Overflow;
                    tag.alignment = TextAlignmentOptions.Bottom; tag.rectTransform.sizeDelta = new Vector2(48f, 1.5f);
                    tag.rectTransform.pivot = new Vector2(.5f, 0f); tag.color = CellCueColour;
                    if (!ReferenceEquals(tag.text, text)) tag.text = text;
                    var facing = Vector3.Cross(right, up);
                    // Put the text in front of the cube's nearer face for both eyes. Its leader
                    // still starts on the measured protein or the moving ligand's carbon.
                    var anchor = m_CellBoxPos + right * x + up * y - facing * (CellHalf + .018f);
                    tag.transform.SetPositionAndRotation(anchor, Quaternion.LookRotation(facing, up));
                    float textScale = .021f * Mathf.Max(.3f, Vector3.Dot(anchor - eye, facing));
                    tag.transform.localScale = Vector3.one * textScale;
                    var lineEnd = y < 0f ? anchor + up * (2.1f * textScale) : anchor - up * .002f;
                    m_CellTopLines.Seg(point, lineEnd, .0018f, (Color32)colour, lineEye);
                }
                if (CellTime >= 179.1f && CellTime <= 187.2f)
                    HandoffLabel("Malate\ndehydrogenase", f.HandoffDonor.Local[0].MultiplyPoint3x4(f.HandoffDonor.Mesh.bounds.center), -.099f, -.172f, f.HandoffDonor.Color);
                if (CellTime >= 180.85f && CellTime <= 187.2f)
                    HandoffLabel("Citrate\nsynthase", f.HandoffReceiver.Local[0].MultiplyPoint3x4(f.HandoffReceiver.Mesh.bounds.center), .099f, -.172f, f.HandoffReceiver.Color);
                if (f.HandoffCargo.Count > 0)
                {
                    var atom = f.HandoffCargo.Local[0].MultiplyPoint3x4(f.Ligands["OAA"].Pos[7]);
                    var p = room.MultiplyPoint3x4(atom);
                    float x = Mathf.Clamp(Vector3.Dot(p - m_CellBoxPos, right), -.092f, .092f);
                    HandoffLabel("Oxaloacetate\n<size=70%>illustrated transfer · 2.5× size</size>", atom, x * .68f, .140f, CellCueColour);
                }
            }
            for (int a = 0; !handoff && a < m_CueActiveN; a++)
            {
                int k = m_CueActive[a]; var c = f.Cues[k]; cur = k;
                var ring = c.Ring; int fade = ring != null ? ring.Fade : c.FilmLabel != null ? c.FilmLabel.Fade : -1; var lv = fade >= 0 ? f.Levels[fade] : null;
                bool levelShown = lv != null && lv.Vis && lv.Alpha >= 0.5f;
                if (c.ScreenOnly && !m_CueHasPoint) { Screen(c.ScreenText, CueScreen); continue; }
                if (c.VisFrom >= 0f && CellTime < c.VisFrom && !levelShown) { Screen(c.AheadTag, CueAhead); continue; }
                if (c.Box) { Note(CueBox, m_CellBoxPos, c.Says); continue; }
                if (c.Panel) { Note(CuePanel, m_CellBoxPos, c.Says); continue; }
                string tag = c.Protein && protHeld && ring != null && ring.Fade == f.SlabLevel ? c.TagHeld : c.Tag;
                if (m_CueHasPoint && a == 0 && !c.HasArrow)
                {
                    Note(CueGlow, m_CueWorldPoint, c.Says);
                    Tag3D(c.Transport ? c.ScreenText : c.Where == "object" ? c.Tag : c.TagLine, m_CueWorldPoint);
                    continue;
                }
                if (CellGuidedVisualCue && c.HasArrow && ring == null && f.Levels[f.SlabLevel].Vis)
                { DrawArrow(c); continue; }
                if (c.FilmLabel != null && (c.Highlight == "label" || ring == null))
                {
                    // the film's own callout, lit (CellDrawCallouts): if it is not drawn now, its words beside the subtitle
                    if (c.FilmLabel.ShownFrame == m_Frame) Note(CueCallout, m_CellLevelM[c.FilmLabel.Frame].MultiplyPoint3x4(c.FilmLabel.Pos), c.FilmLabel.Text);
                    else CueWords(c);
                    continue;
                }
                if (ring == null || !levelShown)
                {
                    // nothing to ring at this zoom (or the thing is not on a ring): the species glows, the words go beside the subtitle
                    if (c.GlowDraws != null && c.Highlight == "glow") Note(CueGlow, m_CellBoxPos, c.Says);
                    CueWords(c);
                    continue;
                }
                var M = m_CellLevelM[ring.Frame];
                Vector3 centre = M.MultiplyPoint3x4(ring.Pos); float r = ring.R * M.GetColumn(0).magnitude;
                Vector3 inBox = toBox * (centre - m_CellBoxPos);
                bool small = r <= CellHalf * 0.6f;
                bool inside = Mathf.Abs(inBox.x) - (small ? 0f : r) <= CellHalf && Mathf.Abs(inBox.y) - (small ? 0f : r) <= CellHalf && Mathf.Abs(inBox.z) - (small ? 0f : r) <= CellHalf;
                if (!inside) { CueWords(c); continue; }
                // nothing drawn is there to glow (a place the film marks but draws nothing at): its words beside the subtitle, never a ring
                if (!CellHlLegacy && c.GlowDraws == null && c.Highlight != "label" && !c.HasArrow) { CueWords(c); continue; }
                // its draws are not on screen now (not yet made, faded out, none in the box): the words, so the cue never shows nothing
                if (!CellHlLegacy && c.GlowDraws != null && c.Highlight != "label" && !c.HasArrow && !CellularFilm.CueLitDrawn(c, m_Frame, CellularFilm.CueWordsAfter)) { CueWords(c); continue; }
                if (c.Highlight == "label") Note(CueTag, centre, c.TagLine);   // a label on the thing (a condition, a drug, a person): its words only
                else if (c.Highlight == "glow" || !small)
                {
                    // bigger than a ring can mark (it fills the view): it glows, its words stand over it
                    Note(CueGlow, centre, c.Says);
                }
                else
                {
                    // CueRing: the thing at its place, lit in its own shape (CellCueTick) with its words over it. Until 0.2.59 a
                    // bubble stood round it (owner, 24 Nov 2026: wrong - "the actual object pulses as a hologram of its shape").
                    if (CellHlLegacy) CellBubble(centre, Mathf.Max(r * 1.12f, 0.008f), CellCueRingColour, true, 1);
                    Note(CueRing, centre, c.Says);
                }
                DrawArrow(c);
                Tag3D(tag, centre);
            }
            for (int i = tags; i < m_CueTags.Count; i++) if (m_CueTags[i].gameObject.activeSelf) m_CueTags[i].gameObject.SetActive(false);
            for (int i = screens; i < m_CueScreens.Count; i++) if (m_CueScreens[i].gameObject.activeSelf) m_CueScreens[i].gameObject.SetActive(false);
            CellCuesShownCount = nShown;

            // the box edge and the counter panel, lit while a cue names them
            if (m_CuePanelNow)
            {
                var pr = m_Cell.Data ? m_CellCountRoot : m_CellCycleRoot;
                if (pr != null && pr.gameObject.activeInHierarchy)
                {
                    bool counters = m_Cell.Data; var quad = counters && m_CellCountGlass != null ? m_CellCountGlass.Find("Glass") : null;
                    float w = counters ? 0.36f : 0.3f, h = counters ? (quad != null ? quad.localScale.y + 0.02f : 0.28f) : 0.32f, top = counters ? 0.01f : 0.125f;
                    var pm = pr.localToWorldMatrix; var col = (Color32)CellCueColour;
                    Vector3 P(float x, float y) => pm.MultiplyPoint3x4(new Vector3(x, y, -0.004f));
                    m_CellUiLines.Seg(P(-w / 2, top), P(w / 2, top), 0.003f, col, lineEye); m_CellUiLines.Seg(P(w / 2, top), P(w / 2, top - h), 0.003f, col, lineEye);
                    m_CellUiLines.Seg(P(w / 2, top - h), P(-w / 2, top - h), 0.003f, col, lineEye); m_CellUiLines.Seg(P(-w / 2, top - h), P(-w / 2, top), 0.003f, col, lineEye);
                }
            }

            void DrawArrow(CellularFilm.Cue c)
            {
                if (!c.HasArrow || !f.Levels[f.SlabLevel].Vis) return;
                var AM = m_CellLevelM[c.ArrowFrame];
                Vector3 p0 = AM.MultiplyPoint3x4(c.ArrowFrom), p1 = AM.MultiplyPoint3x4(c.ArrowTo), dv = p1 - p0;
                if (dv.sqrMagnitude > 1e-8f)
                {
                    var col = (Color32)new Color(1f, 0.78f, 0.25f, 0.95f); Vector3 dn = dv.normalized, side = Vector3.Cross(dn, lineEye - p1);
                    side = side.sqrMagnitude > 1e-10f ? side.normalized : right;
                    float head = Mathf.Min(0.025f, dv.magnitude * 0.35f);
                    m_CellTopLines.Seg(p0, p1, 0.0035f, col, lineEye);
                    m_CellTopLines.Seg(p1, p1 - dn * head + side * head * 0.55f, 0.0035f, col, lineEye);
                    m_CellTopLines.Seg(p1, p1 - dn * head - side * head * 0.55f, 0.0035f, col, lineEye);
                    Note(CueArrow, p1, c.ArrowText);
                    if (c.ArrowText.Length > 0) Tag3D(c.ArrowText, p1);
                }
            }

            void Note(int how, Vector3 at, string text) { if (nShown < CellCuesShown.Length) CellCuesShown[nShown++] = new CellCueShown { Cue = cur, How = how, At = at, Text = text }; }
            void CueWords(CellularFilm.Cue cw) { cw.WordsFrame = m_Frame; Screen(cw.TagLine, CueScreen); }
            void Screen(string text, int how)
            {
                Note(how, Vector3.zero, text);
                if (!CellLabels || screens >= 4 || m_CellSubRoot == null || string.IsNullOrEmpty(text)) return;   // (the newest four)
                if (screens >= m_CueScreens.Count) CellNewCueScreen();
                var st = m_CueScreens[screens];
                if (CellPlaceCaption(st, text, m_CellBoxPos, CellCueColour, false, true)) screens++;
            }
            void Tag3D(string text, Vector3 c)
            {
                if (!CellLabels || tags >= CueMaxActive || string.IsNullOrEmpty(text)) return;
                if (tags >= m_CueTags.Count) CellNewCueTag();
                var ft = m_CueTags[tags];
                if (CellPlaceCaption(ft, text, c, CellCueColour, true, true)) tags++;
            }
        }

        void CellHideCues()
        {
            foreach (var t in m_CueTags) if (t != null) t.gameObject.SetActive(false);
            foreach (var t in m_CueScreens) if (t != null) t.gameObject.SetActive(false);
            CellCuesShownCount = 0;
        }
    }
}
