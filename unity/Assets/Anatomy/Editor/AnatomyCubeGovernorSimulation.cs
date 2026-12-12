using System;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Anatomy.EditorTools
{
    /// <summary>
    /// Drives <see cref="AnatomyCubeGovernor"/> with a modelled Quest GPU and a scripted user
    /// moving the cube thigh -> heart -> head -> thigh, X-ray requested throughout. It checks the
    /// control loop, not the device: the cost model is an assumption, so each scenario is also
    /// run on a GPU 1.6x slower than assumed and with GPU timing unavailable, the two ways the
    /// real headset is most likely to differ.
    ///
    /// Batch: -executeMethod Anatomy.EditorTools.AnatomyCubeGovernorSimulation.Run
    /// </summary>
    public static class AnatomyCubeGovernorSimulation
    {
        struct Scene { public string Name; public float Seconds; public int Demand; }

        static readonly Scene[] Script =
        {
            new Scene { Name = "thigh 20cm", Seconds = 15, Demand = 520_000 },
            new Scene { Name = "heart 20cm", Seconds = 20, Demand = 1_920_000 },
            new Scene { Name = "head 20cm", Seconds = 20, Demand = 3_530_000 },
            new Scene { Name = "thigh 20cm", Seconds = 40, Demand = 520_000 },
        };

        // Assumed per-frame GPU cost on Quest 3 multiview, flat unlit shading, ms.
        static float GpuMs(int tris, bool ghost, bool skin, bool fov, bool lowRes, float slow)
        {
            float ms = 3.0f                                // passthrough composition, UI, shell skeleton
                     + tris / 1_000_000f * 9.0f            // section geometry
                     + (ghost ? 3.5f : 0f)                 // translucent overdraw
                     + (skin ? 1.2f : 0f);                 // translucent full-body skin
            if (fov) ms *= 0.88f;
            if (lowRes) ms *= 0.82f;
            return ms * slow;
        }

        public static void Run()
        {
            bool ok = true;
            ok &= Scenario("nominal GPU, timings available", 1.0f, true);
            ok &= Scenario("GPU 1.6x slower than assumed", 1.6f, true);
            ok &= Scenario("nominal GPU, no GPU timing (vsync deltas only)", 1.0f, false);
            Debug.Log(ok ? "[CubeGovernorSim] PASS" : "[CubeGovernorSim] FAIL");
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Scenario(string title, float slow, bool gpuKnown)
        {
            var g = new AnatomyCubeGovernor();
            var rng = new System.Random(7);
            const float vsync = 1f / 72f;
            var log = new StringBuilder();
            log.AppendLine($"[CubeGovernorSim] === {title} ===");
            bool pass = true;
            foreach (var sc in Script)
            {
                float t = 0f, settledFrames = 0, settledMissed = 0, worstWindowFps = 999f;
                float winT = 0f; int winN = 0;
                while (t < sc.Seconds)
                {
                    int tris = Math.Min(sc.Demand, g.Budget);
                    float gpu = GpuMs(tris, g.GhostAllowed, g.SkinAllowed, g.HighFoveation, g.LowResolution, slow)
                                * (1f + (float)(rng.NextDouble() - 0.5) * 0.08f);
                    // A frame that misses vsync is held to the next one.
                    float dt = Mathf.Ceil(gpu / (vsync * 1000f) - 0.02f) * vsync;
                    // The box is budget-limited when the region holds more than the budget.
                    g.Tick(dt, gpuKnown ? gpu : -1f, true, sc.Demand > g.Budget * 0.9f);
                    t += dt; winT += dt; winN++;
                    if (t > 4f) { settledFrames++; if (dt > vsync * 1.5f) settledMissed++; }
                    if (winT >= 1f) { if (t > 4f) worstWindowFps = Mathf.Min(worstWindowFps, winN / winT); winT = 0f; winN = 0; }
                }
                float missPct = settledFrames > 0 ? settledMissed / settledFrames * 100f : 0f;
                log.AppendLine($"[CubeGovernorSim]   {sc.Name,-11} {sc.Seconds,3:F0}s  budget {g.Budget / 1000,5}k  drawn {Math.Min(sc.Demand, g.Budget) / 1000,5}k  " +
                               $"xray {(g.GhostAllowed ? "on " : "off")} skin {(g.SkinAllowed ? "on " : "off")} fov {(g.HighFoveation ? "hi" : "lo")} res {(g.LowResolution ? "80%" : "100%")}  " +
                               $"missed after settling {missPct:F1}%  worst 1s window {worstWindowFps:F1} fps  last change '{g.LastChange}'");
                // Settled = after the first 4 s of each scene; allow a few probe misses.
                if (missPct > 3f || worstWindowFps < 66f) pass = false;
            }
            log.Append($"[CubeGovernorSim]   => {(pass ? "holds 72 Hz after settling" : "DOES NOT HOLD")}  ({g.Changes} downgrades)");
            Debug.Log(log.ToString());
            return pass;
        }
    }
}
