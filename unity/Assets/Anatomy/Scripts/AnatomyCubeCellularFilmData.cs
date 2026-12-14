using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Anatomy
{
    /// <summary>A film's own simulation (its reactions, its molecules, its counters): one class per film, made by CellFilmSims.</summary>
    public abstract class CellFilmSim
    {
        public abstract void Init(CellularFilm film);
        /// <summary>Advances by dtFilm seconds of film time; microseconds = the sentence explains diffusion (one second = one microsecond).</summary>
        public abstract void Step(float dtFilm, bool microseconds);
        /// <summary>Writes the moving instances (Draw.Local, Draw.Count) for this frame.</summary>
        public abstract void Draw(float clock, float dt);
        /// <summary>The counter panel: what went in and what came out so far. Empty = no panel.</summary>
        public virtual string CounterText => "";
        /// <summary>The same text without a string made for it (null: this simulation has only CounterText), and a number that
        /// changes whenever it is rebuilt.</summary>
        public virtual System.Text.StringBuilder CounterSb => null;
        public virtual int CounterVersion => 0;
        /// <summary>One of the page's counters by its sim-keys.json name (data/films-port/SCHEMA.md: "count.G6P", "flow.HK.forward",
        /// "ureaMade", ...), as this simulation holds it now. False: this simulation has no such counter.</summary>
        public virtual bool TryCounter(string key, out double value) { value = 0; return false; }
        /// <summary>How the molecules are DRAWN (behaviours.motion; set by the app every frame). Display only: the simulation's
        /// state and its random stream never read it, so the counters stay exactly the reference's (sim-keys.json).</summary>
        public CellShow Show = new CellShow();
    }

    public static class CellSbNum
    {
        /// <summary>v with one decimal ("0.0"), digit by digit.</summary>
        public static System.Text.StringBuilder AppendFixed1(this System.Text.StringBuilder b, float v)
        {
            int t = (int)Math.Round(v * 10.0, MidpointRounding.AwayFromZero); if (t < 0) { b.Append('-'); t = -t; }
            return b.AppendNum(t / 10).Append('.').Append((char)('0' + t % 10));
        }
        /// <summary>A film clock "m:ss".</summary>
        public static System.Text.StringBuilder AppendClock(this System.Text.StringBuilder b, float t)
        {
            int s = (int)(t % 60); return b.AppendNum((int)(t / 60)).Append(':').Append((char)('0' + s / 10)).Append((char)('0' + s % 10));
        }
        /// <summary>Same characters?</summary>
        public static bool SameAs(this System.Text.StringBuilder a, System.Text.StringBuilder b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
        /// <summary>b becomes a copy of a (no string made).</summary>
        public static void CopyFrom(this System.Text.StringBuilder b, System.Text.StringBuilder a) { b.Clear(); for (int i = 0; i < a.Length; i++) b.Append(a[i]); }
        /// <summary>A whole number appended digit by digit (StringBuilder.Append(int) makes a string of it on Mono).</summary>
        public static System.Text.StringBuilder AppendNum(this System.Text.StringBuilder b, int v)
        {
            if (v < 0) { b.Append('-'); if (v == int.MinValue) return b.Append("2147483648"); v = -v; }
            int div = 1; while (v / div >= 10) div *= 10;
            for (; div > 0; div /= 10) b.Append((char)('0' + v / div % 10));
            return b;
        }
    }

    /// <summary>A molecule's drawn pose while it is held (display only, never read by a simulation).</summary>
    public struct CellHeld { public bool Has, Gone; public long Sig; public double X, Y, Z, Qx, Qy, Qz, Qw, Ox, Oy, Oz; }   // (O: where a product was made)

    /// <summary>
    /// Motion truth at 37 °C (data/films-port/SYNC.md section 5; film.json behaviours.motion), as drawn. The simulations keep
    /// their own state and random stream (proven against sim-keys.json); this decides only what the instance matrices show:
    ///  - Held = false (a time scale where small molecules really walk, 1 µs per film second): each molecule at its simulated
    ///    place, which is the true random walk.
    ///  - Held = true (1 ms per film second and slower: the real motion is a blur): every molecule is drawn where it was; it is
    ///    put anew only when its state changes (it binds at an enzyme, reacts into another kind, crosses into another
    ///    compartment, is made or resupplied): "held still, and shown where they react". The slowed drift is not drawn.
    ///  - The orientation is never tumbled slowly: it is held (the slow 0.05 / 0.012 rad tumble is still computed, so the random
    ///    stream is unchanged, but not drawn), or resampled every frame where the sentence says the molecules tumble.
    ///  - Products (behaviours.motion.movers[m].products) are small molecules: at a walking scale a true random walk from where
    ///    they were made, with the film's D (display stream), drawn until they leave the box (half its size from where they were
    ///    made) or their life is up; at the held scales placed where made and held. The simulation's own glide is not drawn.
    ///  - Protons are crossing markers only (movers[m].protons, drawn by the Krebs film): one appears on the far side when one
    ///    crosses, at ProtonRate per ATP synthase, held for its life; never a conveyor.
    /// Markers (the tracked molecule's bubble) pulse on RealClock, real seconds, not on the film clock.
    /// </summary>
    public sealed class CellShow
    {
        public bool Held, Tumble; public float RealClock;
        /// <summary>Products walk (movers[m].products.truth "true drift"): D (nm2/s), real seconds per film second, how far from
        /// where made counts as out of the box (nm), and the film seconds of this frame.</summary>
        public bool ProductsWalk; public double WalkD = 1.5e8, RealPerFilm = 1e-6, LeaveNm = 50; public float FilmDt;
        /// <summary>Proton crossings per film second per ATP synthase (movers[m].protons.crossingsPerFilmSecondPerSynthase).</summary>
        public double ProtonRate;
        readonly CellRng m_Rng = new CellRng(20261117);   // display-only numbers: never the simulation's
        /// <summary>A display-only random number (never the simulation's stream).</summary>
        public double Next() => m_Rng.Next();
        double Gauss() => Math.Sqrt(-2 * Math.Log(m_Rng.Next() + 1e-12)) * Math.Cos(6.2832 * m_Rng.Next());

        /// <summary>The pose to draw for a molecule now at (x, y, z, q) whose state signature is sig.</summary>
        public void Pose(ref CellHeld h, long sig, double x, double y, double z, double qx, double qy, double qz, double qw,
            out double px, out double py, out double pz, out double ox, out double oy, out double oz, out double ow)
        {
            if (!h.Has) { h.Has = true; h.Qx = qx; h.Qy = qy; h.Qz = qz; h.Qw = qw; h.Sig = sig; h.X = x; h.Y = y; h.Z = z; }
            else if (!Held || sig != h.Sig) { h.Sig = sig; h.X = x; h.Y = y; h.Z = z; }
            px = h.X; py = h.Y; pz = h.Z;
            if (Tumble) RandomQ(out ox, out oy, out oz, out ow); else { ox = h.Qx; oy = h.Qy; oz = h.Qz; ow = h.Qw; }
        }
        public void Pose(ref CellHeld h, long sig, Vector3 p, Quaternion q, out Vector3 po, out Quaternion qo)
        {
            Pose(ref h, sig, p.x, p.y, p.z, q.x, q.y, q.z, q.w, out double x, out double y, out double z, out double a, out double b, out double c, out double d);
            po = new Vector3((float)x, (float)y, (float)z); qo = new Quaternion((float)a, (float)b, (float)c, (float)d);
        }
        /// <summary>A product (a short-lived output), first seen at (x, y, z): where to draw it, false once it has left the box.
        /// Walking scale: a true random walk from where it was made; held scales: where it was made.</summary>
        public bool Product(ref CellHeld h, double x, double y, double z, double qx, double qy, double qz, double qw,
            out double px, out double py, out double pz, out double ox, out double oy, out double oz, out double ow)
        {
            if (!h.Has) { h.Has = true; h.Gone = false; h.Qx = qx; h.Qy = qy; h.Qz = qz; h.Qw = qw; h.Sig = 0; h.X = h.Ox = x; h.Y = h.Oy = y; h.Z = h.Oz = z; }
            if (ProductsWalk && !h.Gone && FilmDt > 0f)
            {
                double st = Math.Sqrt(2 * WalkD * FilmDt * RealPerFilm);
                h.X += Gauss() * st; h.Y += Gauss() * st; h.Z += Gauss() * st;
                double dx = h.X - h.Ox, dy = h.Y - h.Oy, dz = h.Z - h.Oz;
                if (dx * dx + dy * dy + dz * dz > LeaveNm * LeaveNm) h.Gone = true;   // it has left the box
            }
            px = h.X; py = h.Y; pz = h.Z;
            if (Tumble) RandomQ(out ox, out oy, out oz, out ow); else { ox = h.Qx; oy = h.Qy; oz = h.Qz; ow = h.Qw; }
            return !h.Gone;
        }
        public bool Product(ref CellHeld h, Vector3 p, Quaternion q, out Vector3 po, out Quaternion qo)
        {
            bool on = Product(ref h, p.x, p.y, p.z, q.x, q.y, q.z, q.w, out double x, out double y, out double z, out double a, out double b, out double c, out double d);
            po = new Vector3((float)x, (float)y, (float)z); qo = new Quaternion((float)a, (float)b, (float)c, (float)d);
            return on;
        }
        /// <summary>A uniformly random orientation (Shoemake), from the display stream.</summary>
        void RandomQ(out double x, out double y, out double z, out double w)
        {
            double u1 = m_Rng.Next(), u2 = m_Rng.Next() * 2 * Math.PI, u3 = m_Rng.Next() * 2 * Math.PI, a = Math.Sqrt(1 - u1), b = Math.Sqrt(u1);
            x = a * Math.Sin(u2); y = a * Math.Cos(u2); z = b * Math.Sin(u3); w = b * Math.Cos(u3);
        }
        /// <summary>Marker pulse (0..1) on real time.</summary>
        public float Pulse => 0.5f + 0.5f * Mathf.Sin(RealClock * 8f);
    }

    /// <summary>
    /// A film read from its own files (data/films-port/SCHEMA.md): film.json says every frame, level, draw, line, label,
    /// highlight, camera key and sentence; the meshes and matrices are in the binary files beside it. Nothing here is
    /// invented: what the file does not say is not drawn. The Krebs cycle keeps its own builder (AnatomyCubeCellularFilm.cs).
    /// </summary>
    public sealed partial class CellularFilm
    {
        /// <summary>The film's own description (film.json), kept for its simulation.</summary>
        public object Json;
        /// <summary>film.json ship.files (data/films-ship/SHIP.md): a path the app opens by name (atoms/&lt;key&gt;.bin, img/&lt;name&gt;.jpg)
        /// -> its "pack:" reference. Null for a film without the ship form and for Krebs: every path is then the film's own.</summary>
        public Dictionary<string, object> ShipFiles;
        /// <summary>Real milliseconds shown in one film second while reactions run (film.json sim.timeScale.ms).</summary>
        public double MsPerSecond => Json != null && CellJson.Get(CellJson.Get(CellJson.Get(Json, "sim"), "timeScale"), "ms") is object o ? CellJson.Num(o) * 1000.0 : 1.0;

        /// <summary>Point clouds (one dot = one molecule or one cell at its real place), drawn as discs of their real size.</summary>
        public sealed class PointSet
        {
            public string Name; public int Frame, Fade; public Vector3[] Pts; public Color Color; public float Diameter;
            /// <summary>The dots by place (an 8 x 8 x 8 grid over the cloud), so that only the parts in the view region are sent.</summary>
            public readonly List<(Mesh mesh, Vector3 centre, float radius, int count)> Parts = new List<(Mesh, Vector3, float, int)>();
        }
        public readonly List<PointSet> Points = new List<PointSet>();
        public readonly Dictionary<string, Draw> DrawById = new Dictionary<string, Draw>();
        public readonly Dictionary<string, int> FrameIndex = new Dictionary<string, int>(), LevelIndex = new Dictionary<string, int>();
        // A single, authored molecular actor moving in its own frame. Keep the
        // motion on the narration clock so rewinding and seeking reproduce the pose.
        sealed class TimedMove
        {
            public Draw Draw;
            public float[] Times;
            public Vector3[] Positions;
        }
        readonly List<TimedMove> m_TimedMoves = new List<TimedMove>();
        void ApplyTimedMoves(float t)
        {
            foreach (var move in m_TimedMoves)
            {
                if (!Levels[move.Draw.Fade].Vis) continue;
                int right = 0;
                while (right < move.Times.Length - 1 && t > move.Times[right]) right++;
                int left = Mathf.Max(0, right - 1);
                float blend = Mathf.InverseLerp(move.Times[left], move.Times[right], t);
                Vector3 p = Vector3.Lerp(move.Positions[left], move.Positions[right], blend);
                move.Draw.Local[0].SetColumn(3, new Vector4(p.x, p.y, p.z, 1));
            }
        }
        Matrix4x4[] m_RbcBase; float m_RbcLen = LEN, m_RbcSpeed = 250f;
        /// <summary>The red cells' build-time matrices (a film read from data; null for Krebs, whose red cells are placed in code).</summary>
        public Matrix4x4[] RbcBase => m_RbcBase;
        /// <summary>A draw whose opacity follows the camera or the sentence (the ribs over the liver, the haemoglobin crowd).</summary>
        public Draw XrayDraw, CrowdDraw; public readonly Dictionary<string, float> CrowdBySeg = new Dictionary<string, float>(); public float CrowdDefault = 1f, CrowdRate = 2.5f, CrowdNow = -1f;

        static object G(object o, string k) => CellJson.Get(o, k);
        static string S(object o, string k) => CellJson.Str(CellJson.Get(o, k));
        static float Fl(object o, string k) => CellJson.F(CellJson.Get(o, k));
        static bool Bo(object o, string k) => CellJson.Get(o, k) is bool b && b;
        static List<object> L(object o, string k) => CellJson.Get(o, k) as List<object> ?? new List<object>();
        static Vector3 Vec(object a) { var l = CellJson.Arr(a); return new Vector3(CellJson.F(l[0]), CellJson.F(l[1]), CellJson.F(l[2])); }
        static CellV3 VecD(object a) { var l = CellJson.Arr(a); return new CellV3(CellJson.Num(l[0]), CellJson.Num(l[1]), CellJson.Num(l[2])); }
        static Color HexS(string s, float a = 1f) => string.IsNullOrEmpty(s) ? new Color(1, 1, 1, a) : Hex(Convert.ToInt32(s.TrimStart('#'), 16), a);
        static byte[] Opt(Reader read, string file) { try { return read(file); } catch (Exception) { return null; } }

        /// <summary>Reads one film (StreamingAssets/anatomy-cube/cellular/&lt;id&gt;/...). Throws if a needed file is missing or malformed.</summary>
        public static CellularFilm Load(Reader read, string id)
        {
            var f = new CellularFilm { Id = id, Data = true };
            f.LoadFilm(read);
            if (LoadL2) f.LoadPerf(read);   // batch L2 cost variants, where the film has them (AnatomyCubeCellularL2.cs)
            f.MergeStatic();
            foreach (var d in f.Draws) { d.Mpb = new MaterialPropertyBlock(); if (d.Radius <= 0f) d.Radius = d.Mesh != null ? d.Mesh.bounds.extents.magnitude + d.Mesh.bounds.center.magnitude : 1f; }
            f.Sim = CellFilmSims.Make(f);
            f.Sim?.Init(f);
            f.BuildDataPicks();   // what the ray can point at: every protein and small molecule of the molecule level (AnatomyCubeCellularPick.cs)
            f.Diagram = CellMechDiagram.FromBytes(Opt(read, "diagram.json"), id);   // optional: the side mechanism diagram
            return f;
        }

        void LoadFilm(Reader read)
        {
            var j = CellJson.Parse(Text(read, "film.json")); Json = j;
            Title = S(j, "title"); if (Title.EndsWith(" Zoom", StringComparison.Ordinal)) Title = Title.Substring(0, Title.Length - 5);

            // Frames: each in body metres (toBody, 16 numbers, column-major).
            var frames = L(j, "frames"); Frames = new CellM4[frames.Count];
            for (int i = 0; i < frames.Count; i++)
            {
                var m = L(frames[i], "toBody"); double N(int k) => CellJson.Num(m[k]);
                Frames[i] = new CellM4 { X = new CellV3(N(0), N(1), N(2)), Y = new CellV3(N(4), N(5), N(6)), Z = new CellV3(N(8), N(9), N(10)), T = new CellV3(N(12), N(13), N(14)) };
                FrameIndex[S(frames[i], "id")] = i;
            }
            var levels = L(j, "levels"); Levels = new Level[levels.Count];
            for (int i = 0; i < levels.Count; i++)
            {
                var l = levels[i];
                Levels[i] = new Level { Name = S(l, "id"), Frame = FrameIndex[S(l, "frame")], In0 = CellJson.Num(G(l, "in0")), In1 = CellJson.Num(G(l, "in1")), Out0 = CellJson.Num(G(l, "out0")), Out1 = CellJson.Num(G(l, "out1")) };
                var span = L(l, "showDuring");
                if (span.Count == 2)
                {
                    Levels[i].ShowFrom = CellJson.F(span[0]);
                    Levels[i].ShowUntil = CellJson.F(span[1]);
                    if (Levels[i].ShowUntil <= Levels[i].ShowFrom) throw new InvalidDataException("Invalid visibility interval on " + Levels[i].Name);
                }
                LevelIndex[Levels[i].Name] = i;
            }
            if (!LevelIndex.TryGetValue("slab", out SlabLevel)) SlabLevel = Levels.Length - 1;
            if (!LevelIndex.TryGetValue("tissue", out TissueLevel)) TissueLevel = Mathf.Min(1, Levels.Length - 1);
            SimFrame = Levels[SlabLevel].Frame;

            // Meshes (the light variants beside them, where the content chat made them: one protein at full detail is as many
            // triangles as a whole level may cost).
            // The ship form (data/films-ship/SHIP.md) lists every mesh file to read, in order: the film's own, each whole, then
            // pack files, of which it takes only the names in meshPick.
            var ship = G(j, "ship"); var pick = G(ship, "meshPick") as Dictionary<string, object>;
            if (ship != null)
                foreach (var mf in L(ship, "meshFiles"))
                {
                    string f = CellJson.Str(mf); HashSet<string> only = null;
                    if (pick != null && pick.TryGetValue(f, out var names)) { only = new HashSet<string>(); foreach (var n in CellJson.Arr(names)) only.Add(CellJson.Str(n)); }
                    ReadMeshes(read(f), f, Meshes, only);
                }
            else
            {
                ReadMeshes(read("meshes.bin"), "meshes.bin", Meshes);
                ReadMeshes(read("meshes-gen.bin"), "meshes-gen.bin", Meshes);
                foreach (var lf in new[] { "meshes-lod.bin", "meshes-gen-lod.bin" }) { var b = Opt(read, lf); if (b != null) ReadMeshes(b, lf, Meshes); }
            }
            var blocks = new Dictionary<string, byte[]> { { "film-data.bin", read("film-data.bin") } };
            byte[] Block(object b, out int offset, out int bytes)
            {
                string file = S(b, "file"); offset = (int)CellJson.Num(G(b, "offset")); bytes = (int)CellJson.Num(G(b, "bytes"));
                if (!blocks.TryGetValue(file, out var data)) blocks[file] = data = read(file);
                if (offset < 0 || offset + bytes > data.Length) throw new InvalidDataException($"{file}: block {offset}+{bytes} is outside the file");
                return data;
            }
            Vector3[] Vecs(object b)
            {
                if (b == null) return new Vector3[0];   // (an empty line set: a run-time buffer with no stored points)
                var data = Block(b, out int o, out int n); var v = new Vector3[n / 12];
                for (int i = 0; i < v.Length; i++, o += 12) v[i] = new Vector3(BitConverter.ToSingle(data, o), BitConverter.ToSingle(data, o + 4), BitConverter.ToSingle(data, o + 8));
                return v;
            }

            var tex = new Dictionary<string, (Texture2D t, Vector2 rep, Vector2 off)>();
            foreach (var t in L(j, "textures"))
            {
                var t2 = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "Cellular " + id_(t), wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
                if (!t2.LoadImage(read(S(t, "file")), true)) throw new InvalidDataException(S(t, "file") + ": not an image");
                var rp = L(t, "repeat"); var of = L(t, "offset");
                tex[id_(t)] = (t2, rp.Count == 2 ? new Vector2(CellJson.F(rp[0]), CellJson.F(rp[1])) : Vector2.one, of.Count == 2 ? new Vector2(CellJson.F(of[0]), CellJson.F(of[1])) : Vector2.zero);
            }
            string id_(object o) => S(o, "id");

            var uvMesh = new Dictionary<string, Mesh>();
            foreach (var dj in L(j, "draws"))
            {
                var mat = G(dj, "material"); string name = S(dj, "mesh");
                if (!Meshes.TryGetValue(name, out var full)) throw new InvalidDataException($"film.json: draw {id_(dj)} names mesh '{name}', which is in no mesh file");
                var mesh = full; var lod1 = G(G(dj, "lod"), "lod1");
                if (lod1 != null && Meshes.TryGetValue(S(lod1, "mesh"), out var light)) mesh = light;
                // The exported capillary and sinusoid instances share a flattened sphere.
                // Keep their authored transforms, spacing and distant LODs.
                var groups = L(dj, "glowGroups");
                if (S(dj, "frame") == "tissue" && name.EndsWith("-SphereGeometry", StringComparison.Ordinal)
                    && S(mat, "colour") == "#d01c24" && groups.Exists(g => CellJson.Str(g) == "caps" || CellJson.Str(g) == "sinus"))
                {
                    if (RbcMesh == null) RbcMesh = Make("red blood cell", b => CellMesh.RedCell(b, RbcDiameterUm));
                    mesh = full = RbcMesh;
                }
                bool bubble = Bo(dj, "bubble"); var uni = G(mat, "uniforms");
                float opacity = bubble && uni != null ? Fl(uni, "o") : G(mat, "opacity") == null ? 1f : Fl(mat, "opacity");
                var d = new Draw
                {
                    Name = id_(dj) + " " + name, Frame = FrameIndex[S(dj, "frame")], Fade = LevelIndex[S(dj, "fade")], Mesh = mesh, Full = mesh != full ? full : null,
                    Color = HexS(bubble && uni != null ? S(uni, "c") : S(mat, "colour")), Opacity = opacity,
                    Transparent = Bo(mat, "transparent"), DepthWrite = G(mat, "depthWrite") == null || Bo(mat, "depthWrite"), Unlit = Bo(dj, "unlit"), VertexColour = Bo(dj, "vertexColour"),
                    Cut = Bo(dj, "cut"), MitoClip = Bo(dj, "mitoClip"), Additive = Bo(dj, "additive"), Bubble = bubble, Closed = Bo(dj, "closed"),
                    Moves = Bo(dj, "moves"), PickKey = G(dj, "pickKey") as string, Order = Draws.Count,
                };
                // three.js polygonOffset [factor, units]: the page pushes the cross-section behind the fibres' coplanar cut faces
                // (+2) and draws its outline overlay in front (-2). Without it a depth tie decides, i.e. the order of the draws.
                if (G(mat, "polygonOffset") is List<object> po && po.Count == 2) d.PolyOffset = new Vector2(CellJson.F(po[0]), CellJson.F(po[1]));
                if (G(mat, "emissive") is string em) d.Emissive = HexS(em) * (G(mat, "emissiveIntensity") == null ? 1f : Fl(mat, "emissiveIntensity"));
                { string part = S(G(dj, "journey"), "part"); if (part.Length > 0) d.Part = part; }   // (what a highlight by place prefers: AnatomyCubeCellularCues.cs LitByPlace)
                int count = (int)CellJson.Num(G(dj, "count")), capacity = Mathf.Max(1, (int)CellJson.Num(G(dj, "capacity")));
                var data = Block(G(dj, "instances"), out int o, out int bytes);
                if (bytes < capacity * 64) throw new InvalidDataException($"film.json: draw {id_(dj)} has {capacity} instances and {bytes} bytes of matrices");
                d.Local = new Matrix4x4[capacity]; d.Count = count; float scale = 0f;
                for (int i = 0; i < capacity; i++)
                {
                    var m = new Matrix4x4(); for (int k = 0; k < 16; k++, o += 4) m[k] = BitConverter.ToSingle(data, o);
                    d.Local[i] = m; scale = Mathf.Max(scale, Mathf.Max(m.GetColumn(0).magnitude, Mathf.Max(m.GetColumn(1).magnitude, m.GetColumn(2).magnitude)));
                }
                d.NoMerge = d.Moves || d.PickKey != null || count != capacity || d.Bubble;
                var motion = G(dj, "translationKeys") as List<object>;
                if (motion != null)
                {
                    if (count != 1 || capacity != 1 || motion.Count < 2) throw new InvalidDataException("Translation keys need one instance and at least two poses");
                    var move = new TimedMove { Draw = d, Times = new float[motion.Count], Positions = new Vector3[motion.Count] };
                    for (int i = 0; i < motion.Count; i++)
                    {
                        move.Times[i] = Fl(motion[i], "t");
                        move.Positions[i] = Vec(G(motion[i], "pos"));
                        if (i > 0 && move.Times[i] <= move.Times[i - 1]) throw new InvalidDataException("Translation times must increase");
                    }
                    d.NoMerge = d.Moves = true;
                    m_TimedMoves.Add(move);
                }
                if (G(dj, "instanceColours") is Dictionary<string, object> icb)
                {
                    var cd = Block(icb, out int co, out int cn); d.InstanceColours = new Color32[Mathf.Min(capacity, cn / 12)];
                    for (int i = 0; i < d.InstanceColours.Length; i++, co += 12)
                        d.InstanceColours[i] = new Color(Mathf.LinearToGammaSpace(BitConverter.ToSingle(cd, co)), Mathf.LinearToGammaSpace(BitConverter.ToSingle(cd, co + 4)), Mathf.LinearToGammaSpace(BitConverter.ToSingle(cd, co + 8)), 1f);
                    if (d.InstanceColours.Length < capacity) d.InstanceColours = null;
                }
                string map = S(mat, "map");
                if (map.Length > 0 && tex.TryGetValue(map, out var tx))
                {
                    d.Tex = tx.t;
                    if (tx.rep != Vector2.one || tx.off != Vector2.zero)
                    {
                        // three.js: uv x repeat + offset. Baked into a copy of the mesh, so that one shader serves every film.
                        string key = name + "|" + map;
                        if (!uvMesh.TryGetValue(key, out var um))
                        {
                            um = UnityEngine.Object.Instantiate(d.Mesh); um.name = d.Mesh.name + " (" + map + ")"; var uv = um.uv;
                            for (int i = 0; i < uv.Length; i++) uv[i] = Vector2.Scale(uv[i], tx.rep) + tx.off;
                            um.uv = uv; uvMesh[key] = um;
                        }
                        d.Mesh = um; d.Full = null; d.TexRep = tx.rep; d.TexOff = tx.off;
                    }
                }
                // One instance that is not at the frame's origin keeps its matrix; the radius is of the mesh as it stands there.
                if (d.NoMerge || capacity < 2) d.Radius = (d.Mesh.bounds.extents.magnitude + d.Mesh.bounds.center.magnitude) * Mathf.Max(scale, 1e-9f);
                var glow = L(dj, "glowGroups"); d.Glow = new string[glow.Count];
                for (int i = 0; i < glow.Count; i++) { string g = CellJson.Str(glow[i]); d.Glow[i] = g; if (!GlowGroups.TryGetValue(g, out var gl)) GlowGroups[g] = gl = new List<Draw>(); gl.Add(d); }
                Draws.Add(d); DrawById[id_(dj)] = d;
            }

            foreach (var lj in L(j, "lines"))
            {
                var mat = G(lj, "material"); var clip = L(mat, "clip");
                Lines.Add(new LineSet { Frame = FrameIndex[S(lj, "frame")], Fade = LevelIndex[S(lj, "fade")], Pts = Vecs(G(lj, "pts")), Color = HexS(S(mat, "colour")), Tinted = true,
                    Opacity = G(mat, "opacity") == null ? 1f : Fl(mat, "opacity"), MitoClip = clip.Exists(c => CellJson.Str(c) == "clip") });
            }
            foreach (var pj in L(j, "points"))
            {
                var mat = G(pj, "material"); var src = G(pj, "pts");
                var lod = G(G(pj, "lod"), "variants"); string rec = S(G(pj, "lod"), "recommended");
                if (lod != null && G(lod, rec) != null && Opt(read, S(G(G(lod, rec), "pts"), "file")) != null) src = G(G(lod, rec), "pts");
                Points.Add(new PointSet { Name = id_(pj), Frame = FrameIndex[S(pj, "frame")], Fade = LevelIndex[S(pj, "fade")], Pts = Vecs(src), Color = HexS(S(mat, "colour")), Diameter = Fl(G(pj, "userData"), "diam") });
            }
            foreach (var lb in L(j, "labels"))
                Labels.Add(new Label { Text = S(lb, "text"), Frame = FrameIndex[S(lb, "frame")], Fade = LevelIndex[S(lb, "fade")], Pos = Vec(G(lb, "pos")), Focus = G(lb, "focus") as string });
            if (G(j, "halos") is Dictionary<string, object> halos)
                foreach (var kv in halos) Halos[kv.Key] = new Halo { Frame = FrameIndex[S(kv.Value, "frame")], Fade = LevelIndex[S(kv.Value, "fade")], Pos = Vec(G(kv.Value, "pos")), R = Fl(kv.Value, "r") };
            // The original floating text was offset from the structure. Leader
            // lines need the anatomical landmark in that same coordinate frame.
            foreach (var label in Labels)
            {
                if (label.Frame==FrameTissue && label.Text=="capillary + red blood cells" &&
                    Halos.TryGetValue("caps",out var cap) && cap.Frame==label.Frame)
                    label.Pos=new Vector3(cap.Pos.x,cap.Pos.y,label.Pos.z);
                if (label.Frame!=FrameBody || label.Focus!=null) continue;
                string group=label.Text switch {
                    "right vastus lateralis" => "vl", "liver" => "liver",
                    "left ventricle" => "lv", "heart" => "heart",
                    "heart (atria, right ventricle)" => "heartRest",
                    "right hip bone" => "hipR", "rectus abdominis muscles" => "rectus",
                    "femoral nerve (right)" => "femN", "pancreas" => "pancreas",
                    "stomach" => "stomach", "duodenum" => "duodenum",
                    "small intestine: duodenum and jejunum" => "gut",
                    "hepatic portal vein" => "portal", _ => null
                };
                if (group!=null && Halos.TryGetValue(group,out var landmark) && landmark.Frame==label.Frame)
                    label.Pos=landmark.Pos;
            }
            foreach (var g in L(j, "glowGroups")) { string gn = CellJson.Str(g); if (!GlowGroups.ContainsKey(gn)) GlowGroups[gn] = new List<Draw>(); }

            // Camera: every key in body metres.
            foreach (var kv in CellJson.Obj(G(j, "keys")))
                Keys[kv.Key] = new Key { T = VecD(G(kv.Value, "tWorld")), D = CellJson.Num(G(kv.Value, "d")), Dir = VecD(G(kv.Value, "dirWorld")).Normalized };
            var st = G(j, "start");
            if (st != null) { StartT = VecD(G(st, "t")); StartD = CellJson.Num(G(st, "d")); StartDir = VecD(G(st, "dirFront")).Normalized; StartExplore = VecD(G(st, "exploreDir")).Normalized; }
            BodyTarget = StartT;
            if (G(j, "focus") is Dictionary<string, object> focus)
                foreach (var kv in focus)
                {
                    var l = CellJson.Arr(kv.Value); var a = new (string, int)[l.Count];
                    for (int i = 0; i < l.Count; i++) a[i] = (S(l[i], "group"), (int)CellJson.Num(G(l[i], "pr")));
                    Focus[kv.Key] = a;
                }
            FocusTexts = new Dictionary<string, string>();
            if (G(j, "focusText") is Dictionary<string, object> ft) foreach (var kv in ft) FocusTexts[kv.Key] = CellJson.Str(kv.Value);

            // Narration: one sentence per camera key.
            var segs = L(j, "segs"); Segs = new Seg[segs.Count]; MicroSegs = new HashSet<string>();
            for (int i = 0; i < segs.Count; i++)
            {
                Segs[i] = new Seg { Id = S(segs[i], "id"), Scene = S(segs[i], "scene"), Text = S(segs[i], "text"), Start = Fl(segs[i], "start"), Speech = Fl(segs[i], "speech"), Dur = Fl(segs[i], "dur") };
                if (S(segs[i], "sim") == "us") MicroSegs.Add(Segs[i].Id);
                if (!Keys.ContainsKey(Segs[i].Id)) throw new InvalidDataException($"film.json: sentence {Segs[i].Id} has no camera key");
            }
            Total = Fl(j, "total");
            var ch = L(j, "chapters"); ChapterSegs = new string[ch.Count]; ChapterNames = new string[ch.Count];
            for (int i = 0; i < ch.Count; i++) { ChapterSegs[i] = S(ch[i], "seg"); ChapterNames[i] = S(ch[i], "name"); }
            var voice = G(j, "voice"); Voice = S(voice, "credit"); if (S(voice, "base").Length > 0) VoiceBase = S(voice, "base");

            // The sources panel.
            var byLevel = G(G(j, "pictures"), "byInfoLevel");
            foreach (var ij in L(j, "info"))
            {
                var li = new LevelInfo { Above = CellJson.Num(G(ij, "above")), Name = S(ij, "name") };
                foreach (var r in L(ij, "rows")) li.Rows.Add(new AssetRow { Name = S(r, "name"), Tag = S(r, "tag"), Source = S(r, "source"), Licence = S(r, "licence") });
                var pics = L(ij, "pictures"); if (pics.Count == 0) pics = L(byLevel, li.Name);
                if (pics.Count > 0) { li.Pictures = new string[pics.Count]; for (int i = 0; i < pics.Count; i++) li.Pictures[i] = CellJson.Str(pics[i]); }
                Info.Add(li);
            }
            LoadCatalogues(read);
            Stages = ParseStages(j);
            var facts = new System.Text.StringBuilder("<b>FACTS USED, WITH SOURCES</b>\n<size=85%>");
            foreach (var fj in L(j, "facts")) facts.Append("- ").Append(S(fj, "text")).Append('\n');
            DataFacts = facts.ToString();

            // The planes: the cut through the organ, and the cut that opens the organelle.
            var beh = G(j, "behaviours");
            var cut = G(beh, "cut"); HasCut = false; HasMitoClip = false;
            if (cut != null && Plane(G(G(cut, "plane"), "frames"), "tissue", out CutFrame, out CutNormal, out CutPoint)) { HasCut = true; CutBelow = Fl(cut, "activeBelow"); }
            var clipP = G(G(beh, "clipPlanes"), "clip");
            if (clipP != null && Plane(G(G(clipP, "plane"), "frames"), null, out MitoClipFrame, out MitoClipNormal, out MitoClipPoint)) HasMitoClip = true;

            // Red cells move along their capillary at about their real speed (250 um per second of the film's clock).
            var rbc = G(beh, "redCells");
            if (rbc != null && DrawById.TryGetValue(S(rbc, "draw"), out RbcDraw))
            {
                m_RbcBase = (Matrix4x4[])RbcDraw.Local.Clone();
                if (G(rbc, "LEN") != null) m_RbcLen = Fl(rbc, "LEN");
                if (G(rbc, "speed_um_per_s") != null) m_RbcSpeed = Fl(rbc, "speed_um_per_s");
                RbcDraw.Moves = true; RbcDraw.NoMerge = true;
            }
            // Dots of a real size (frame units): one per cell far away (liver), one per haemoglobin molecule (red cell).
            var far = G(beh, "farPoints"); var fd = L(far, "diameterUm"); var fp = L(far, "points");
            for (int i = 0; i < fp.Count && i < fd.Count; i++) foreach (var ps in Points) if (ps.Name == CellJson.Str(fp[i])) ps.Diameter = CellJson.F(fd[i]);
            var psz = G(beh, "pointSize");
            foreach (var pn in L(psz, "draws")) foreach (var ps in Points) if (ps.Name == CellJson.Str(pn)) ps.Diameter = Fl(psz, "diameterNm");
            foreach (var ps in Points) BuildPointParts(ps);
            var xr = G(beh, "xray"); if (xr != null && DrawById.TryGetValue(S(xr, "draw"), out XrayDraw)) { m_XrayBase = XrayDraw.Opacity; XrayDraw.Transparent = true; XrayDraw.NoMerge = true; }
            var hb = G(beh, "hbOpacity");
            if (hb != null && DrawById.TryGetValue(S(hb, "draw"), out CrowdDraw))
            {
                CrowdDefault = Fl(hb, "default"); CrowdRate = Fl(hb, "rate");
                if (G(hb, "table") is Dictionary<string, object> tb) foreach (var kv in tb) CrowdBySeg[kv.Key] = CellJson.F(kv.Value);
                CrowdDraw.Transparent = true;
            }
            ParseStates(j);
        }

        /// <summary>
        /// Two real structures of one protein (film.json behaviours.states; data/films-gen README, batch F11 "Two real structures
        /// of one protein"): draw A and draw B carry the same instances (instance i of A is instance i of B, the same matrix),
        /// two measured structures superposed in one frame (proteins.json stateB rows), nothing interpolated. Per copy exactly
        /// one of the two is drawn: B while that copy is busy (a reaction it catalyses or carries has started: the engine's
        /// busyFilmSeconds) and for holdFilmSeconds after it fired, else A. The simulation sets it (CellFilmSimGeneric);
        /// without one, and away from the molecules, every copy is in A (StatesToA).
        /// </summary>
        public sealed class StatePair
        {
            public string Protein; public Draw A, B; public int Copies;
            /// <summary>Per copy: drawn in state B now.</summary>
            public bool[] InB;
            /// <summary>How many times a copy went into B, and back into A (the self-test).</summary>
            public int ToB, ToA;
            public void Set(int i, bool b)
            {
                if (InB[i] == b) return;
                InB[i] = b; A.StateHide[i] = b; B.StateHide[i] = !b;
                if (b) { A.StateShown--; B.StateShown++; ToB++; } else { A.StateShown++; B.StateShown--; ToA++; }
            }
        }
        public StatePair[] StatePairs = new StatePair[0];
        /// <summary>behaviours.states.holdFilmSeconds: how long a copy stays in B after its reaction fired (film seconds).</summary>
        public double StateHoldFilmSeconds = 0.8;
        /// <summary>What reading behaviours.states found: every state-B draw hidden at build (the self-test), and any problem.</summary>
        public bool StatesHiddenAtBuild = true; public string StatesNote = "";

        /// <summary>Reads behaviours.states and draws[].stateOf (at load, after the draws; the offline check calls it too).</summary>
        public void ParseStates(object j)
        {
            var st = G(G(j, "behaviours"), "states"); var pairs = new List<StatePair>();
            if (st != null)
            {
                if (G(st, "holdFilmSeconds") is double h && h >= 0) StateHoldFilmSeconds = h;
                if (G(st, "proteins") is Dictionary<string, object> pr)
                    foreach (var kv in pr)
                    {
                        if (!DrawById.TryGetValue(S(kv.Value, "A"), out var a) || !DrawById.TryGetValue(S(kv.Value, "B"), out var b) || a == b || a.StateHide != null || b.StateHide != null)
                        { StatesNote += $" {kv.Key}: draws '{S(kv.Value, "A")}'/'{S(kv.Value, "B")}' are not two draws of the film free for it;"; continue; }
                        int n = Mathf.Min(Mathf.Min(a.Count, b.Count), Mathf.Min(a.Local.Length, b.Local.Length));
                        var p = new StatePair { Protein = kv.Key, A = a, B = b, Copies = n, InB = new bool[n] };
                        a.StateHide = new bool[a.Local.Length]; a.StateShown = a.Local.Length;
                        b.StateHide = new bool[b.Local.Length]; for (int i = 0; i < b.StateHide.Length; i++) b.StateHide[i] = true; b.StateShown = 0;
                        a.NoMerge = b.NoMerge = true;   // (each copy is shown or hidden on its own)
                        int moved = 0; for (int i = 0; i < n; i++) if (!Same(a.Local[i], b.Local[i])) moved++;
                        if (moved > 0 || a.Count != b.Count) StatesNote += $" {kv.Key}: {moved} of {n} copies of {a.Name} / {b.Name} not at the same matrix, counts {a.Count}/{b.Count};";
                        pairs.Add(p);
                    }
            }
            // draws[].stateOf: every state-B draw is hidden at build, also one that no pair names
            foreach (var dj in L(j, "draws"))
            {
                var so = G(dj, "stateOf"); if (so == null || S(so, "state") == "A" || !DrawById.TryGetValue(S(dj, "id"), out var d)) continue;
                if (d.StateHide == null)
                {
                    d.StateHide = new bool[d.Local.Length]; for (int i = 0; i < d.StateHide.Length; i++) d.StateHide[i] = true; d.StateShown = 0; d.NoMerge = true;
                    StatesNote += $" {S(dj, "id")}: a state-B draw no pair of behaviours.states names (kept hidden);";
                }
                foreach (bool hid in d.StateHide) if (!hid) StatesHiddenAtBuild = false;
            }
            foreach (var p in pairs) if (p.B.StateShown != 0 || p.A.StateShown != p.A.Local.Length) StatesHiddenAtBuild = false;
            StatePairs = pairs.ToArray();
            if (StatesNote.Length > 0) Debug.LogWarning("[Cellular] behaviours.states:" + StatesNote);
            bool Same(Matrix4x4 x, Matrix4x4 y) { for (int k = 0; k < 16; k++) if (Mathf.Abs(x[k] - y[k]) > 1e-4f * (1f + Mathf.Abs(x[k]))) return false; return true; }
        }

        /// <summary>Every copy of every two-state protein in state A (no simulation, or away from the molecules). No allocation.</summary>
        public void StatesToA() { for (int k = 0; k < StatePairs.Length; k++) { var p = StatePairs[k]; for (int i = 0; i < p.Copies; i++) p.Set(i, false); } }

        /// <summary>A plane given per frame as { normal, constant } (kept: normal . p + constant >= 0): as a point and a normal in one frame.</summary>
        bool Plane(object frames, string prefer, out int frame, out Vector3 normal, out Vector3 point)
        {
            frame = 0; normal = Vector3.up; point = Vector3.zero;
            if (!(frames is Dictionary<string, object> fd)) return false;
            string pick = null;
            if (prefer != null && fd.ContainsKey(prefer)) pick = prefer;
            else foreach (var kv in FrameIndex) if (fd.ContainsKey(kv.Key) && (pick == null || kv.Value > FrameIndex[pick])) pick = kv.Key;   // the deepest frame: the plane's own
            if (pick == null) return false;
            frame = FrameIndex[pick]; var n = VecD(G(fd[pick], "normal")); double c = CellJson.Num(G(fd[pick], "constant")); double len = n.Length;
            if (len < 1e-12) return false;
            n = n * (1.0 / len); var p = n * (-c / len);
            normal = new Vector3((float)n.x, (float)n.y, (float)n.z); point = new Vector3((float)p.x, (float)p.y, (float)p.z);
            return true;
        }

        /// <summary>The red cells of a film read from data: each keeps its place across the capillary and its turn, and moves along z.</summary>
        public void MoveRedCellsData(float clock)
        {
            if (RbcDraw == null || m_RbcBase == null) return;
            for (int i = 0; i < m_RbcBase.Length; i++)
            {
                var m = m_RbcBase[i]; m.m23 = Mathf.Repeat(m.m23 + m_RbcLen / 2 + clock * m_RbcSpeed, m_RbcLen) - m_RbcLen / 2;
                RbcDraw.Local[i] = m;
            }
        }

        /// <summary>One quad per dot (the centre in every corner, the corner in uv: Anatomy/CellularAtoms turns it to the eye).</summary>
        static void BuildPointParts(PointSet ps)
        {
            if (ps.Pts.Length == 0 || ps.Diameter <= 0f) return;
            Vector3 mn = ps.Pts[0], mx = mn; foreach (var p in ps.Pts) { mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p); }
            // 4 x 4 x 4, not 8 x 8 x 8 (films12: the haemoglobin cloud and slice of the pentose film were sent as 450-880 draws a
            // frame, one per part in view): at most 64 draws a cloud. A part reaching out of the view region costs only vertices -
            // its dots outside are clipped by the hardware (Anatomy/CellularAtoms) - and one dot is 4 of them.
            var size = Vector3.Max(mx - mn, Vector3.one * 1e-6f); const int G8 = 4;
            var cells = new Dictionary<int, List<int>>();
            for (int i = 0; i < ps.Pts.Length; i++)
            {
                var q = ps.Pts[i] - mn; int cx = Mathf.Min(G8 - 1, (int)(q.x / size.x * G8)), cy = Mathf.Min(G8 - 1, (int)(q.y / size.y * G8)), cz = Mathf.Min(G8 - 1, (int)(q.z / size.z * G8));
                int key = (cx * G8 + cy) * G8 + cz; if (!cells.TryGetValue(key, out var l)) cells[key] = l = new List<int>(); l.Add(i);
            }
            Color32 col = ps.Color;
            foreach (var kv in cells)
            {
                var l = kv.Value; int n = l.Count;
                var v = new Vector3[n * 4]; var uv = new Vector2[n * 4]; var c = new Color32[n * 4]; var idx = new int[n * 6];
                Vector3 a = ps.Pts[l[0]], b = a;
                for (int i = 0; i < n; i++)
                {
                    var p = ps.Pts[l[i]]; a = Vector3.Min(a, p); b = Vector3.Max(b, p); int k = i * 4;
                    v[k] = v[k + 1] = v[k + 2] = v[k + 3] = p;
                    uv[k] = new Vector2(-1, -1); uv[k + 1] = new Vector2(1, -1); uv[k + 2] = new Vector2(1, 1); uv[k + 3] = new Vector2(-1, 1);
                    c[k] = c[k + 1] = c[k + 2] = c[k + 3] = col;
                    int t = i * 6; idx[t] = k; idx[t + 1] = k + 1; idx[t + 2] = k + 2; idx[t + 3] = k; idx[t + 4] = k + 2; idx[t + 5] = k + 3;
                }
                var m = new Mesh { name = "Cellular dots " + ps.Name, indexFormat = n * 4 > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
                m.vertices = v; m.uv = uv; m.colors32 = c; m.triangles = idx;
                m.bounds = new Bounds((a + b) * 0.5f, b - a + Vector3.one * ps.Diameter);
                ps.Parts.Add((m, (a + b) * 0.5f, (b - a).magnitude * 0.5f + ps.Diameter, n));
            }
        }

        float m_XrayBase = 1f;
        /// <summary>What follows the camera or the sentence: the ribs thin out as the view closes on the liver (opacity x (1 - 0.72 s),
        /// s rising smoothly from 1.6 m to 0.7 m of view); the haemoglobin crowd thins when the sentence is about what lies among it.</summary>
        public void TickBehaviours(double d, string segId, float dt)
        {
            if (XrayDraw != null)
            {
                float s = Mathf.Clamp01((float)((Math.Log(1.6) - Math.Log(d)) / (Math.Log(1.6) - Math.Log(0.7)))); s = s * s * (3 - 2 * s);
                XrayDraw.Opacity = m_XrayBase * (1f - 0.72f * s);
            }
            if (CrowdDraw != null)
            {
                float to = CrowdBySeg.TryGetValue(segId, out var v) ? v : CrowdDefault;
                CrowdNow = CrowdNow < 0f ? to : Mathf.Lerp(CrowdNow, to, 1f - Mathf.Exp(-CrowdRate * dt));
                CrowdDraw.Opacity = CrowdNow;
            }
        }

        public string FocusTextOf(string group) => FocusTexts != null && FocusTexts.TryGetValue(group, out var t) ? t : "";

        /// <summary>What the time slider says about a level (a film read from data): the level's own name and the size across the view.</summary>
        public string LevelTitle(double d)
        {
            foreach (var l in Info) if (d > l.Above) return l.Name;
            return Info.Count > 0 ? Info[Info.Count - 1].Name : "";
        }
    }
}
