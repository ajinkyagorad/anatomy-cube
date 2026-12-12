using System;
using System.Collections.Generic;
using System.Text;
#if !FRAMEGUARD_OFFLINE
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
#endif

namespace Anatomy.EditorTools
{
    /// <summary>
    /// The 0.2.66 frame guard (AnatomyFrameGuard) driven by a simulated GPU-time source, and the viewport scale measured on real
    /// rendered pixels.
    ///
    /// The GPU model: a frame costs load x (10 % fixed + 90 % per pixel), the per-pixel part times the viewport scale squared
    /// (time proportional to pixels), x0.93 / x0.86 for foveation medium / high, x0.94 per shed rung, x0.85 for MSAA 2x. The
    /// guard sees that time two frames late (the runtime's metrics lag) with +-4 % noise; a frame over 13.9 ms waits for the next
    /// vsync. These factors are assumptions; the checks are about the control loop (reaction, hold, no oscillation, recovery).
    ///
    /// Batch: -executeMethod Anatomy.EditorTools.AnatomyFrameGuardTest.Run   (exit 0 = every check passed and the bite bit)
    /// </summary>
    public static class AnatomyFrameGuardTest
    {
        const float Vsync = 1000f / 72f;

        public static float ModelMs(float load, AnatomyFrameGuard g) => AnatomyFrameGuard.ModelMs(load, g);

        struct Sample { public float T, Gpu, Dt, Scale, Target, Effort; public int Fov, Shed, Changes; public bool Msaa; }

        /// <summary>Run one scripted load. load(t) in ms at full quality; hold(t): the view must stay sharp (whole body).</summary>
        static List<Sample> Simulate(AnatomyFrameGuard g, float seconds, Func<float, float> load, Func<float, bool> hold, int shedRungs, bool gpuKnown, int seed)
        {
            var rng = new System.Random(seed);
            var list = new List<Sample>(6000);
            float t = 0f, lag1 = -1f, lag2 = -1f;
            while (t < seconds)
            {
                g.Configure(shedRungs, hold(t));
                float gpu = ModelMs(load(t), g) * (1f + (float)(rng.NextDouble() - 0.5) * 0.08f);
                float dt = Math.Max(1f, (float)Math.Ceiling(gpu / Vsync - 0.02f)) * Vsync / 1000f;
                float seen = lag2; lag2 = lag1; lag1 = gpu;
                g.Tick(dt, gpuKnown ? seen : -1f);
                t += dt;
                list.Add(new Sample { T = t, Gpu = gpu, Dt = dt, Scale = g.Scale, Target = g.TargetScale, Effort = g.Effort, Fov = g.FovStep, Shed = g.Shed, Msaa = g.MsaaLow, Changes = g.Changes });
            }
            return list;
        }

        // ---- checks over a time span ------------------------------------------------------------------------------------------
        static IEnumerable<Sample> Span(List<Sample> s, float a, float b) { foreach (var x in s) if (x.T >= a && x.T < b) yield return x; }
        static float MeanGpu(List<Sample> s, float a, float b) { double sum = 0; int n = 0; foreach (var x in Span(s, a, b)) { sum += x.Gpu; n++; } return n > 0 ? (float)(sum / n) : -1f; }
        static float PctOver(List<Sample> s, float a, float b, float ms) { int n = 0, o = 0; foreach (var x in Span(s, a, b)) { n++; if (x.Gpu > ms) o++; } return n > 0 ? 100f * o / n : 0f; }
        static float PctLate(List<Sample> s, float a, float b) { int n = 0, o = 0; foreach (var x in Span(s, a, b)) { n++; if (x.Dt * 1000f > Vsync * 1.5f) o++; } return n > 0 ? 100f * o / n : 0f; }
        static int ChangesIn(List<Sample> s, float a, float b) { int first = -1, last = -1; foreach (var x in Span(s, a, b)) { if (first < 0) first = x.Changes; last = x.Changes; } return first < 0 ? 0 : last - first; }
        static float ScaleRange(List<Sample> s, float a, float b) { float lo = 9f, hi = -9f; foreach (var x in Span(s, a, b)) { lo = Math.Min(lo, x.Scale); hi = Math.Max(hi, x.Scale); } return hi - lo; }
        static float MinScale(List<Sample> s, float a, float b) { float lo = 9f; foreach (var x in Span(s, a, b)) lo = Math.Min(lo, x.Scale); return lo; }
        static bool FullAt(List<Sample> s, float a, float b) { foreach (var x in Span(s, a, b)) if (x.Scale < 0.999f || x.Fov != 0 || x.Shed != 0 || x.Msaa) return false; return true; }
        static Sample At(List<Sample> s, float t) { foreach (var x in s) if (x.T >= t) return x; return s[s.Count - 1]; }

        static int s_Pass, s_Fail;
        static readonly StringBuilder s_Log = new StringBuilder();
        static bool Check(string scenario, string what, bool ok, string detail)
        {
            if (ok) s_Pass++; else s_Fail++;
            Line($"[FrameGuardTest] {(ok ? "PASS" : "FAIL")} {scenario}: {what}: {detail}");
            return ok;
        }
        static void Line(string s) { s_Log.AppendLine(s); Out?.Invoke(s); }
        public static Action<string> Out;

        static string State(Sample x) => $"res {x.Scale * 100f:0} %, fov {x.Fov}, shed {x.Shed}, MSAA {(x.Msaa ? 2 : 4)}x, effort {x.Effort:0.00}, GPU {x.Gpu:0.0} ms";

        /// <summary>All the scenarios; returns (passes, fails). With bite, the resolution and MSAA levers are switched off and the
        /// same Krebs scenario is run: its hold check must FAIL.</summary>
        public static (int pass, int fail) Simulations(bool bite)
        {
            s_Pass = s_Fail = 0;
            const string A = "A krebs zoom (calm 10 ms, fascicles 18 ms at 5 s for 35 s, then 8 ms)";
            {
                var g = new AnatomyFrameGuard();
                if (bite) { g.ResolutionLever = false; g.MsaaLever = false; }
                var s = Simulate(g, 70f, t => t < 5f ? 10f : t < 40f ? 18f : 8f, t => false, 3, true, 1);
                string tag = bite ? "BITE " + A + " without the resolution and MSAA levers" : A;
                Check(tag, "calm step stays at full quality (0-5 s)", FullAt(s, 0f, 5f), State(At(s, 4.9f)));
                float react = MeanGpu(s, 5.4f, 5.5f);
                Check(tag, "18 ms load brought to <= 13 ms within 0.5 s", react > 0f && react <= 13f, $"mean GPU 5.4-5.5 s {react:0.00} ms; at 5.5 s {State(At(s, 5.5f))}");
                float over = PctOver(s, 6f, 40f, 13f), late = PctLate(s, 6f, 40f);
                Check(tag, "held <= 13 ms from 6 to 40 s (>= 99 % of frames, < 0.5 % late)", over <= 1f && late < 0.5f, $"{over:0.00} % frames over 13 ms, {late:0.00} % late; at 39 s {State(At(s, 39f))}");
                float mean = MeanGpu(s, 15f, 40f);
                Check(tag, "not degraded more than needed (mean GPU 15-40 s >= 10.5 ms)", mean >= 10.5f, $"mean {mean:0.00} ms");
                int ch = ChangesIn(s, 10f, 40f); float range = ScaleRange(s, 10f, 40f);
                Check(tag, "no oscillation over 30 s (10-40 s: <= 2 stepped changes, resolution range <= 0.05)", ch <= 2 && range <= 0.05f, $"{ch} stepped changes, resolution {MinScale(s, 10f, 40f) * 100f:0}-{(MinScale(s, 10f, 40f) + range) * 100f:0} %");
                Check(tag, "recovers to full resolution, light foveation, no shed, MSAA 4x by 55 s (load 8 ms from 40 s)", FullAt(s, 55f, 70f), State(At(s, 55f)));
                Check(tag, "recovered state holds (55-70 s: no change)", ChangesIn(s, 55f, 70f) == 0, $"{ChangesIn(s, 55f, 70f)} changes");
                if (bite) return (s_Pass, s_Fail);
            }
            {
                const string B = "B zoom keeps getting heavier (10 -> 22 ms over 5-25 s, held to 45 s)";
                var g = new AnatomyFrameGuard();
                var s = Simulate(g, 45f, t => t < 5f ? 10f : t < 25f ? 10f + 12f * (t - 5f) / 20f : 22f, t => false, 3, true, 2);
                float over = PctOver(s, 5f, 45f, 13f), late = PctLate(s, 5f, 45f);
                Check(B, "tracks the load: <= 13 ms in >= 99 % of frames, < 0.5 % late", over <= 1f && late < 0.5f, $"{over:0.00} % over, {late:0.00} % late; at 44 s {State(At(s, 44f))}");
                Check(B, "no oscillation once the load is steady (30-45 s: <= 2 stepped changes, resolution range <= 0.05)", ChangesIn(s, 30f, 45f) <= 2 && ScaleRange(s, 30f, 45f) <= 0.05f, $"{ChangesIn(s, 30f, 45f)} changes, range {ScaleRange(s, 30f, 45f):0.000}");
            }
            {
                const string C = "C whole-body step (15 ms, resolution held at 100 %), then the fascicles (18 ms) at 20 s";
                var g = new AnatomyFrameGuard();
                var s = Simulate(g, 40f, t => t < 20f ? 15f : 18f, t => t < 20f, 3, true, 3);
                Check(C, "whole body: resolution stays 100 % (0-20 s)", MinScale(s, 0f, 20f) >= 0.999f, $"lowest {MinScale(s, 0f, 20f) * 100f:0.0} %");
                float over = PctOver(s, 1f, 20f, 13f);
                Check(C, "whole body: held <= 13 ms by the other levers (1-20 s, >= 99 %)", over <= 1f, $"{over:0.00} % over; at 19 s {State(At(s, 19f))}");
                float over2 = PctOver(s, 21f, 40f, 13f);
                Check(C, "fascicles: held <= 13 ms, resolution now allowed (21-40 s)", over2 <= 1f, $"{over2:0.00} % over; at 39 s {State(At(s, 39f))}");
            }
            {
                const string D = "D no GPU time from any source (frame times only), 18 ms then 8 ms at 30 s";
                var g = new AnatomyFrameGuard();
                var s = Simulate(g, 80f, t => t < 30f ? 18f : 8f, t => false, 3, false, 4);
                float late = PctLate(s, 4f, 30f);
                Check(D, "late frames < 3 % after 4 s", late < 3f, $"{late:0.00} % late; at 29 s {State(At(s, 29f))}");
                Check(D, "recovers to full quality by 75 s (probing)", FullAt(s, 75f, 80f), State(At(s, 75f)));
            }
            {
                const string E = "E calm all along (9 ms, 60 s)";
                var g = new AnatomyFrameGuard();
                var s = Simulate(g, 60f, t => 9f, t => false, 3, true, 5);
                Check(E, "never leaves full quality, no change", FullAt(s, 0f, 60f) && ChangesIn(s, 0f, 60f) == 0, State(At(s, 59f)));
            }
            {
                const string F = "F anatomy viewer (resolution held, the governor as one shed stage, not exhausted)";
                var g = new AnatomyFrameGuard();
                var rng = new System.Random(6); float t = 0f; int over = 0, n = 0; float minScale = 1f, maxEff = 0f;
                while (t < 20f)
                {
                    g.Configure(1, true, false);
                    float gpu = ModelMs(16f, g) * (1f + (float)(rng.NextDouble() - 0.5) * 0.08f);
                    g.Tick(Vsync / 1000f, gpu); t += Vsync / 1000f; minScale = Math.Min(minScale, g.Scale); maxEff = Math.Max(maxEff, g.Effort);
                    if (t > 5f) { n++; if (g.MsaaLow) over++; }
                }
                Check(F, "resolution stays 100 % and MSAA is not touched while the governor still has detail to shed", minScale >= 0.999f && over == 0 && g.Shed == 1, $"lowest res {minScale * 100f:0} %, MSAA 2x frames {over}, shed {g.Shed}, effort max {maxEff:0.00}");
            }
            {
                const string I = "I fascicles (18 ms) for 20 s, then a calm step that is not light (10.5 ms)";
                var g = new AnatomyFrameGuard();
                var s = Simulate(g, 50f, t => t < 20f ? 18f : 10.5f, t => false, 3, true, 8);
                Check(I, "back to full resolution, light foveation, no shed by 35 s", FullAt(s, 35f, 50f), State(At(s, 35f)));
            }
            {
                const string G = "G deepest step (30 ms): every lever, in order, MSAA last";
                var g = new AnatomyFrameGuard();
                var s = Simulate(g, 40f, t => t < 2f ? 10f : 30f, t => false, 3, true, 7);
                float over = PctOver(s, 4f, 40f, 13f), late = PctLate(s, 4f, 40f);
                bool order = true; foreach (var x in s) if ((x.Shed > 0 && x.Target > g.MinScale + 0.001f) || (x.Msaa && x.Shed < 3)) order = false;
                Check(G, "held <= 13 ms from 4 s (>= 99 %, < 0.5 % late)", over <= 1f && late < 0.5f, $"{over:0.00} % over, {late:0.00} % late; at 39 s {State(At(s, 39f))}");
                Check(G, "lever order kept: no shed rung before the resolution is asked at its floor, no MSAA 2x before the last rung", order, State(At(s, 39f)));
            }
            {
                const string H = "H the Krebs scenario A over 10 noise seeds";
                int bad = 0; string first = "";
                for (int seed = 11; seed <= 20; seed++)
                {
                    var g = new AnatomyFrameGuard();
                    var s = Simulate(g, 70f, t => t < 5f ? 10f : t < 40f ? 18f : 8f, t => false, 3, true, seed);
                    bool ok = MeanGpu(s, 5.4f, 5.5f) <= 13f && PctOver(s, 6f, 40f, 13f) <= 1f && PctLate(s, 6f, 40f) < 0.5f && ChangesIn(s, 10f, 40f) <= 2 && ScaleRange(s, 10f, 40f) <= 0.05f && FullAt(s, 55f, 70f);
                    if (!ok) { bad++; if (first == "") first = $"seed {seed}: react {MeanGpu(s, 5.4f, 5.5f):0.0} ms, over {PctOver(s, 6f, 40f, 13f):0.0} %, changes {ChangesIn(s, 10f, 40f)}, range {ScaleRange(s, 10f, 40f):0.000}"; }
                }
                Check(H, "reaction, hold, no oscillation and recovery hold for every seed", bad == 0, bad == 0 ? "10 of 10" : $"{bad} of 10 failed, first {first}");
            }
            return (s_Pass, s_Fail);
        }

#if !FRAMEGUARD_OFFLINE
        public static void Run()
        {
            int code = 1;
            var lines = new List<string>();
            Out = s => { Debug.Log(s); lines.Add(s); };
            try
            {
                Line("[FrameGuardTest] === simulated GPU time ===");
                var (p, f) = Simulations(false);
                Line("[FrameGuardTest] === the bite: same Krebs load, resolution and MSAA levers switched off (its hold check must FAIL) ===");
                var (bp, bf) = Simulations(true);
                bool bit = bf > 0;
                Line($"[FrameGuardTest] {(bit ? "PASS" : "FAIL")} bite: with the levers off {bf} check(s) failed, as they must");
                Line("[FrameGuardTest] === viewport scale on rendered pixels ===");
                bool px = PixelCheck();
                bool ok = f == 0 && bit && px;
                Line($"[FrameGuardTest] {(ok ? "PASS" : "FAIL")}: simulations {p} pass / {f} fail; bite {(bit ? "bit" : "DID NOT BITE")} ({bf} failing without the levers); pixels {(px ? "pass" : "FAIL")}");
                code = ok ? 0 : 3;
            }
            catch (Exception e) { Debug.LogError("[FrameGuardTest] FAIL exception: " + e); code = 2; }
            try
            {
                string dir = Environment.GetEnvironmentVariable("FRAMEGUARD_OUT") ?? "/home/triton/builds/z-anatomy-xr/selftest";
                Directory.CreateDirectory(dir);
                File.WriteAllLines(Path.Combine(dir, "frameguard-test.txt"), lines);
            }
            catch (Exception e) { Debug.LogWarning("[FrameGuardTest] report not written: " + e.Message); }
            EditorApplication.Exit(code);
        }

        /// <summary>Render a lit square that fills the view into a texture at viewport scales 1.0, 0.85 and 0.7, applied the way
        /// the XR display applies it (a sub-rectangle of the eye texture), and count the pixels drawn: they must fall with the
        /// square of the scale. (Without a headset the XR display's own renderViewportScale cannot be exercised here.)</summary>
        static bool PixelCheck()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = new GameObject("guard test camera"); var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black; cam.orthographic = true; cam.orthographicSize = 1f;
            cam.transform.position = new Vector3(0, 0, -5); cam.nearClipPlane = 0.1f; cam.farClipPlane = 20f;
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad); quad.transform.localScale = new Vector3(4f, 4f, 1f);
            var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            var mat = new Material(sh); mat.color = Color.white; if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            quad.GetComponent<MeshRenderer>().sharedMaterial = mat;
            const int W = 512, H = 512;
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32); rt.Create();
            cam.targetTexture = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            bool ok = true; long full = -1;
            foreach (float s in new[] { 1f, 0.85f, 0.7f })
            {
                var prev = RenderTexture.active; RenderTexture.active = rt; GL.Clear(true, true, Color.black); RenderTexture.active = prev;
                AnatomyCubeSection.GuardEmulateViewport(cam, s);
                cam.Render();
                RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, W, H), 0, 0); tex.Apply(); RenderTexture.active = prev;
                var px = tex.GetPixels32(); long lit = 0; foreach (var c in px) if (c.r > 128) lit++;
                if (full < 0) full = lit;
                float ratio = full > 0 ? (float)lit / full : 0f;
                bool pass = full > W * H * 0.95f && Math.Abs(ratio - s * s) <= 0.02f;
                ok &= Check("pixels", $"viewport scale {s:0.00} draws {s * s * 100f:0} % of the pixels", pass, $"{lit} of {W * H} lit ({ratio * 100f:0.0} % of full {full})");
            }
            cam.targetTexture = null; rt.Release(); UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(camGo); UnityEngine.Object.DestroyImmediate(quad); UnityEngine.Object.DestroyImmediate(mat);
            return ok;
        }
#endif
    }
}
