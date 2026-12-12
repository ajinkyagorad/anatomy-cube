using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// MEASURE (round 8, owner: "benchmark every performance compute taken, the fraction of compute taken by the panel,
    /// by the 3D visualizer, by the text on the right"). On the headset, with whatever is showing (best: a sequence at
    /// the step that drops frames), the moment is frozen, the frame-rate governor held still, and each part is switched
    /// off in turn for a second: what the frame saves without it is what it costs. GPU and CPU (main thread) times come
    /// from FrameTimingManager. The result shows on the About page and is written to anatomycube-measure.txt in the
    /// app's data folder. Only the headset can answer this: the editor here has no Quest GPU.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        // Parts the draw loop skips while measuring.
        [Flags] enum BenchSkip { None = 0, Context = 1, Story = 2, StoryLens = 4 }
        BenchSkip m_BenchSkip;
        public bool Measuring { get; private set; }
        string m_BenchResult;
        readonly FrameTiming[] m_BenchTiming = new FrameTiming[1];

        // The app's own main-thread work per frame, by phase (smoothed), and the panels' LateUpdate.
        static readonly string[] PhaseNames = { "input", "tips / tour / detail", "governor", "enlarged view link, L/R", "body around it",
            "player (caption, steps, arrows)", "zoom + sub-cube", "step effects + narration", "sequence 3D (build + submit)",
            "step lens detail", "focus, label, hand menu", "panels (all buttons and texts)" };
        readonly float[] m_PhaseMs = new float[12];
        long m_PhaseT;
        void PhaseStart()
        {
            m_PhaseT = System.Diagnostics.Stopwatch.GetTimestamp();
            long late = AnatomyCubeMenu.LateTicks; AnatomyCubeMenu.LateTicks = 0;
            Smooth(11, late);
        }
        void Phase(int i)
        {
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            Smooth(i, t - m_PhaseT); m_PhaseT = t;
        }
        void Smooth(int i, long ticks)
        {
            float ms = ticks * 1000f / System.Diagnostics.Stopwatch.Frequency;
            m_PhaseMs[i] = m_PhaseMs[i] * 0.95f + ms * 0.05f;
        }

        public void StartMeasure()
        {
            if (Measuring) return;
            StartCoroutine(Measure());
        }

        /// <summary>Average GPU and CPU frame time over n frames (after a few to settle).</summary>
        IEnumerator Sample(int n, Action<float, float> done)
        {
            for (int i = 0; i < 12; i++) yield return null;
            double g = 0, c = 0; int ng = 0, nc = 0;
            for (int i = 0; i < n; i++)
            {
                yield return null;
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, m_BenchTiming) > 0)
                {
                    if (m_BenchTiming[0].gpuFrameTime > 0) { g += m_BenchTiming[0].gpuFrameTime; ng++; }
                    if (m_BenchTiming[0].cpuMainThreadFrameTime > 0) { c += m_BenchTiming[0].cpuMainThreadFrameTime; nc++; }
                }
            }
            done(ng > 0 ? (float)(g / ng) : -1f, nc > 0 ? (float)(c / nc) : Time.unscaledDeltaTime * 1000f);
        }

        IEnumerator Measure()
        {
            Measuring = true;
            bool story = m_StoryActive, wasPaused = m_Paused, governor = m_GovernorActive;
            if (story) m_Paused = true;
            m_GovernorActive = false;
            Notify("MEASURING: about 15 seconds - keep your head still", false);
            var parts = new List<(string name, Action off, Action on)>();
            void Obj(string n, GameObject go)
            {
                if (go == null || !go.activeSelf) return;
                parts.Add((n, () => go.SetActive(false), () => go.SetActive(true)));
            }
            Obj("panel", m_Menu != null ? m_Menu.gameObject : null);
            Obj("caption text (right)", m_StoryLabel != null ? m_StoryLabel.gameObject : null);
            Obj("steps strip", m_Steps != null ? m_Steps.gameObject : null);
            Obj("hand menu", m_HandMenu != null ? m_HandMenu.gameObject : null);
            Obj("watch", m_Watch != null ? m_Watch.gameObject : null);
            Obj("frame-rate readout", m_PerfHud != null ? m_PerfHud.gameObject : null);
            Obj("room (VR)", WorldMode > 0 && m_WorldRoot != null ? m_WorldRoot : null);
            if (story)
            {
                parts.Add(("sequence 3D (all its parts)", () => m_BenchSkip |= BenchSkip.Story, () => m_BenchSkip &= ~BenchSkip.Story));
                int see = StorySeeLevel;
                if (see > 0) parts.Add(($"SEE INSIDE {SeeLevelNames[see]} (glass layers)", () => StorySeeLevel = 0, () => StorySeeLevel = see));
                if (m_StoryLens) parts.Add(("step's lens detail", () => m_BenchSkip |= BenchSkip.StoryLens, () => m_BenchSkip &= ~BenchSkip.StoryLens));
                bool arrows = StoryPointers;
                if (arrows) parts.Add(("arrows", () => StoryPointers = false, () => StoryPointers = true));
            }
            int skin = Skin;
            if (skin > 0) parts.Add(("skin", () => SetSkinQuiet(0), () => SetSkinQuiet(skin)));
            parts.Add(("body around it (skeleton / glass)", () => m_BenchSkip |= BenchSkip.Context, () => m_BenchSkip &= ~BenchSkip.Context));

            float baseG = 0f, baseC = 0f;
            yield return Sample(72, (g, c) => { baseG = g; baseC = c; });
            var rows = new List<(string, float, float)>();
            foreach (var (name, off, on) in parts)
            {
                off();
                float g0 = 0f, c0 = 0f;
                yield return Sample(60, (g, c) => { g0 = g; c0 = c; });
                on();
                rows.Add((name, baseG > 0f && g0 > 0f ? baseG - g0 : float.NaN, baseC - c0));
            }
            float endG = 0f, endC = 0f;
            yield return Sample(60, (g, c) => { endG = g; endC = c; });

            var sb = new StringBuilder();
            string where = story ? $"{m_StorySource?.Name} step {m_Story.StepAt(m_Story.Clock) + 1} of {m_Story.StepCount}" : "lens view";
            sb.Append($"MEASURED ({where}, {DateTime.Now:HH:mm}): frame GPU {Ms(baseG)} CPU {Ms(baseC)}  (72 FPS = 13.9 ms)\n");
            sb.Append($"tris {(m_ContextTris + m_SubmittedTris + m_SpotTris) / 1000}k, style {StyleNames[EffectiveStyle]}; repeat GPU {Ms(endG)}\n");
            sb.Append("what each part costs (the frame without it):\n");
            rows.Sort((a, b) => (float.IsNaN(b.Item2) ? b.Item3 : b.Item2).CompareTo(float.IsNaN(a.Item2) ? a.Item3 : a.Item2));
            foreach (var (n, g, c) in rows)
                sb.Append($"  {n}: GPU {(float.IsNaN(g) ? "n/a" : $"{g:F1} ms ({(baseG > 0f ? g / baseG * 100f : 0f):F0}%)")}, CPU {c:F1} ms\n");
            sb.Append("the app's own CPU work per frame:\n");
            var ph = new List<(string, float)>();
            for (int i = 0; i < PhaseNames.Length; i++) ph.Add((PhaseNames[i], m_PhaseMs[i]));
            ph.Sort((a, b) => b.Item2.CompareTo(a.Item2));
            float sum = 0f; foreach (var (_, v) in ph) sum += v;
            foreach (var (n, v) in ph) if (v >= 0.05f) sb.Append($"  {n}: {v:F2} ms\n");
            sb.Append($"  (sum {sum:F1} ms; the rest of the CPU frame is Unity: culling, draw submission, scripts' text meshes)\n");
            m_BenchResult = sb.ToString();
            Debug.Log("[CubeMeasure]\n" + m_BenchResult);
            try { File.WriteAllText(Path.Combine(Application.persistentDataPath, "anatomycube-measure.txt"), m_BenchResult); } catch (Exception) { }

            m_GovernorActive = governor;
            if (story) m_Paused = wasPaused;
            Measuring = false;
            Notify("MEASURED: the result is on the About page", false);
            if (m_Menu != null) { m_Menu.gameObject.SetActive(true); m_AboutPage = 0; m_Menu.SetPage(AboutPage); }
        }

        /// <summary>Headless: -cubeMeasure id@fraction (e.g. breathing@0.48) plays there and measures, then exits.</summary>
        IEnumerator MeasureRun(string what)
        {
            while (!Ready || !m_IndexReady || m_Scenarios.Count == 0) yield return null;
            for (int i = 0; i < 60; i++) yield return null;
            m_TourPending = false; if (TourActive) EndTour();
            var parts = what.Split('@');
            yield return PlayAt(parts[0], parts.Length > 1 ? float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) : 0.5f);
            for (int i = 0; i < 200; i++) yield return null;   // the phases' averages settle
            StartMeasure();
            while (Measuring) yield return null;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#endif
        }

        static string Ms(float v) => v > 0f ? $"{v:F1} ms" : "n/a";
    }
}
