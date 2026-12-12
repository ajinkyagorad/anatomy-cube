using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Anatomy
{
    /// <summary>
    /// The film simulations against the page's own numbers (data/films-port/&lt;film&gt;/sim-keys.json, SCHEMA.md): the page's sim
    /// run over 10 seeds gives, at each key (segment start, camera key, film end), every counter's min / max / mean. This steps a
    /// simulation through the same film seconds in the same time scales (simSteppedFilmSeconds: the page's sim is frozen while
    /// the slab level is hidden) and reads each counter with CellFilmSim.TryCounter. A value passes inside [min, max] widened
    /// by 20 % of the range or by 2, whichever is more. Headless and allocation-light: no drawing beyond Draw's matrices.
    /// Pure C#: the self-test (AnatomyCubeCellularTest.cs, 9f) and an offline .NET driver both call Run.
    /// </summary>
    public static class CellSimKeyCheck
    {
        public sealed class Result
        {
            public string Film; public int Keys, Pass, Total, Seed0, Frames, FramesUs, FramesMs; public double Ms;
            /// <summary>RunFilm only: the slowest Step + Draw frame (ms, after 30 frames), frames whose stepping differs from
            /// sim-keys.json stepRuns, keys read in another frame than the reference's, the first value unequal to the reference's.</summary>
            public double WorstFrameMs; public int StepFrameMisses, KeyFrameMisses; public string FirstInexact;
            public readonly List<string> Unmapped = new List<string>(), Categorical = new List<string>();
            public readonly List<(double excess, string text)> Misses = new List<(double, string)>();
            /// <summary>The worst misses (by how far outside the widened band, in units of the widening), at most n.</summary>
            public string Worst(int n = 4)
            {
                Misses.Sort((a, b) => b.excess.CompareTo(a.excess));
                var sb = new StringBuilder();
                for (int i = 0; i < Misses.Count && i < n; i++) sb.Append(i > 0 ? "; " : "").Append(Misses[i].text);
                return sb.Length == 0 ? "none" : sb.ToString();
            }
            public string Summary => $"{Film}: {Pass} of {Total} counter values inside the page's 10-seed range (+-20 % of the range or +-2) at {Keys} keys ({Seed0} equal to the page's own seed 0), " +
                $"{FramesUs} us + {FramesMs} ms frames stepped in {Ms:F0} ms; unmapped: {(Unmapped.Count == 0 ? "none" : string.Join(", ", Unmapped))}; worst: {Worst()}";
        }

        static object G(object o, string k) => CellJson.Get(o, k);

        /// <summary>Steps sim (made and Init'ed as the app does) at dt through the keys of sim-keys.json (parsed), and compares.
        /// Step(dt, microseconds) then Draw(clock, dt), as CellularFrame does each frame while the slab is visible.</summary>
        public static Result Run(string film, CellFilmSim sim, object keysJson, float dt = 1f / 72f)
        {
            var r = new Result { Film = film };
            double kdt = G(keysJson, "dt") is double d0 && d0 > 0 ? d0 : 1.0 / 72.0;
            var keys = CellJson.Arr(G(keysJson, "keys")); r.Keys = keys.Count;
            int doneUs = 0, doneMs = 0; float clock = 0f; string prevMode = null;
            var unmapped = new HashSet<string>(); var cat = new HashSet<string>();
            var sw = Stopwatch.StartNew();
            void Run1(bool us, int n) { for (int i = 0; i < n; i++) { clock += dt; sim.Step(dt, us); sim.Draw(clock, dt); } }
            foreach (var k in keys)
            {
                var stepped = G(k, "simSteppedFilmSeconds");
                int toUs = (int)Math.Round(CellJson.Num(G(stepped, "us")) / kdt), toMs = (int)Math.Round(CellJson.Num(G(stepped, "ms")) / kdt);
                string mode = CellJson.Str(G(k, "simMode"));
                // Between two keys the sim ran in the earlier key's mode, then (when a segment start was crossed) the new one's.
                bool usFirst = (prevMode ?? mode) == "us";
                if (usFirst) { Run1(true, toUs - doneUs); Run1(false, toMs - doneMs); } else { Run1(false, toMs - doneMs); Run1(true, toUs - doneUs); }
                if (toUs > doneUs) doneUs = toUs; if (toMs > doneMs) doneMs = toMs; prevMode = mode;

                string where = CellJson.Str(G(k, "seg")) + " " + CellJson.Str(G(k, "at"));
                if (!(G(k, "counters") is Dictionary<string, object> cs)) continue;
                foreach (var kv in cs)
                {
                    var c = kv.Value;
                    if (G(c, "labelsBySeedCount") != null || !(G(c, "min") is double lo) || !(G(c, "max") is double hi)) { cat.Add(kv.Key); continue; }
                    if (!sim.TryCounter(kv.Key, out double v)) { unmapped.Add(kv.Key); continue; }
                    double w = Math.Max(0.2 * (hi - lo), 2.0);
                    r.Total++;
                    if (G(c, "perSeed") is List<object> ps && ps.Count > 0 && ps[0] is double s0 && s0 == v) r.Seed0++;
                    if (v >= lo - w && v <= hi + w) { r.Pass++; continue; }
                    double excess = (v < lo - w ? lo - w - v : v - hi - w) / w;
                    r.Misses.Add((excess, string.Format(CultureInfo.InvariantCulture, "{0} at {1} (t {2:F1}): {3} against [{4}, {5}]", kv.Key, where, CellJson.Num(G(k, "t")), v, lo, hi)));
                }
            }
            r.Ms = sw.Elapsed.TotalMilliseconds; r.FramesUs = doneUs; r.FramesMs = doneMs; r.Frames = doneUs + doneMs;
            r.Unmapped.AddRange(unmapped); r.Categorical.AddRange(cat);
            return r;
        }

        static double Ease(double x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);

        /// <summary>
        /// The generated films (data/films-gen/&lt;film&gt;/sim-keys.json, written by tools/sim_ref.mjs): Run does not fit them
        /// (their sim must be told each segment: its time scale, its blocked enzymes, its event molecules; their modes are not
        /// always "us" / "ms"), so this replays the app's own film clock as CellularFrame runs it: CellTime += fround(1/72) per
        /// frame; on entering a segment setSegment(id) (also while the stage is hidden); the camera distance of CellCamTick; Step
        /// and Draw only in frames where the stage level is visible (AlphaOf(slab, d) &gt; 0.01). Each key is read after the first
        /// frame with t &gt;= its time. A value passes inside [min, max] widened by 20 % of the range or by 2; it is exact when it
        /// equals the reference's own value for this seed (perSeed[seedIndex]: seeds 9, 0..8). The stepped frames are checked
        /// against sim-keys.json stepRuns. Headless, no drawing beyond Draw's matrices.
        /// </summary>
        public static Result RunFilm(string film, CellFilmSim sim, Action<string> setSegment, object filmJson, object keysJson, int seedIndex)
        {
            var r = new Result { Film = film };
            var segs = CellJson.Arr(G(filmJson, "segs")); var camKeys = G(filmJson, "keys"); double total = CellJson.Num(G(filmJson, "total"));
            object slab = null; foreach (var l in CellJson.Arr(G(filmJson, "levels"))) if (CellJson.Str(G(l, "id")) == "slab") slab = l;
            if (slab == null) { var ls = CellJson.Arr(G(filmJson, "levels")); slab = ls[ls.Count - 1]; }
            double Lv(string k) => G(slab, k) is double v ? v : 0;
            double in0 = Lv("in0"), in1 = Lv("in1"), out0 = Lv("out0"), out1 = Lv("out1");
            int n = segs.Count; var start = new double[n]; var dur = new double[n]; var ids = new string[n]; var dk = new double[n];
            for (int i = 0; i < n; i++) { ids[i] = CellJson.Str(G(segs[i], "id")); start[i] = CellJson.Num(G(segs[i], "start")); dur[i] = CellJson.Num(G(segs[i], "dur")); dk[i] = G(G(camKeys, ids[i]), "d") is double d ? d : 2.7; }
            int SegAt(double t) { for (int i = 0; i < n; i++) if (t >= start[i] && t < start[i] + dur[i]) return i; return t >= total ? n - 1 : 0; }
            var keys = CellJson.Arr(G(keysJson, "keys")); r.Keys = keys.Count;
            var runs = CellJson.Arr(G(G(keysJson, "stepRuns"), "runs")); var stepWant = new HashSet<int>(); foreach (var ru in runs) { var a = CellJson.Arr(ru); for (int f = (int)CellJson.Num(a[0]); f < (int)CellJson.Num(a[1]); f++) stepWant.Add(f); }
            float dt = 1f / 72f, T = (float)total, t = 0f, clock = 0f; int seg = -1, ki = 0, stepMiss = 0, keyFrameMiss = 0; double from = dk[0], to = dk[0], dist = dk[0];
            var unmapped = new HashSet<string>(); var cat = new HashSet<string>(); var sw = new Stopwatch(); double worst = 0;
            for (int fi = 0; fi < 10000000; fi++)
            {
                t = (float)((double)t + dt); if (t > T) t = T;
                int i = SegAt(t);
                if (i != seg) { seg = i; from = dist; to = dk[i]; setSegment(ids[i]); }
                double u = ((double)t - (float)start[i]) / (float)dur[i], e = Ease(Math.Min(1, u / .82));
                dist = Math.Exp(Math.Log(from) + (Math.Log(to) - Math.Log(from)) * e);
                double a = 1, lg = Math.Log(dist);
                if (in0 > 0) a *= Ease((Math.Log(in0) - lg) / (Math.Log(in0) - Math.Log(in1)));
                if (out0 > 0) a *= 1 - Ease((Math.Log(out0) - lg) / (Math.Log(out0) - Math.Log(out1)));
                bool vis = (float)a > .01;
                if (vis != stepWant.Contains(fi)) stepMiss++;
                if (vis)
                {
                    clock += dt; long t0 = Stopwatch.GetTimestamp(); sw.Start(); sim.Step(dt, false); sim.Draw(clock, dt); sw.Stop();
                    double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency; if (r.Frames++ > 30 && ms > worst) worst = ms;
                }
                bool lastFrame = t >= T;
                while (ki < keys.Count && ((double)t >= CellJson.Num(G(keys[ki], "t")) - 1e-9 || (lastFrame && CellJson.Str(G(keys[ki], "at")) == "filmEnd")))
                {
                    var k = keys[ki++]; if ((int)CellJson.Num(G(k, "frame")) != fi + 1) keyFrameMiss++;
                    string where = CellJson.Str(G(k, "seg")) + " " + CellJson.Str(G(k, "at"));
                    if (!(G(k, "counters") is Dictionary<string, object> cs)) continue;
                    foreach (var kv in cs)
                    {
                        var c = kv.Value;
                        if (!(G(c, "min") is double lo) || !(G(c, "max") is double hi)) { cat.Add(kv.Key); continue; }
                        if (!sim.TryCounter(kv.Key, out double v)) { unmapped.Add(kv.Key); continue; }
                        double w = Math.Max(0.2 * (hi - lo), 2.0);
                        r.Total++;
                        if (G(c, "perSeed") is List<object> ps && seedIndex >= 0 && seedIndex < ps.Count && ps[seedIndex] is double s0)
                        {
                            if (s0 == v) r.Seed0++;
                            else if (r.FirstInexact == null) r.FirstInexact = string.Format(CultureInfo.InvariantCulture, "{0} at {1} (frame {2}): {3}, reference {4}", kv.Key, where, fi + 1, v, s0);
                        }
                        if (v >= lo - w && v <= hi + w) { r.Pass++; continue; }
                        double excess = (v < lo - w ? lo - w - v : v - hi - w) / w;
                        r.Misses.Add((excess, string.Format(CultureInfo.InvariantCulture, "{0} at {1} (t {2:F1}): {3} against [{4}, {5}]", kv.Key, where, CellJson.Num(G(k, "t")), v, lo, hi)));
                    }
                }
                if (lastFrame) break;
            }
            r.Ms = sw.Elapsed.TotalMilliseconds; r.WorstFrameMs = worst; r.StepFrameMisses = stepMiss; r.KeyFrameMisses = keyFrameMiss;
            r.Unmapped.AddRange(unmapped); r.Categorical.AddRange(cat);
            return r;
        }
    }
}
