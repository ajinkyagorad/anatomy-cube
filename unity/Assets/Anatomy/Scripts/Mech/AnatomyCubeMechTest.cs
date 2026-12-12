// CELLULAR-MECH: checks and pictures of the mechanism library, for the app's self-test chain.
// Call from the self-test next to CellularChecks:   yield return MechChecks(prefix);
// Pictures: <prefix>-mech-*.png. Costs: <prefix>-mech-bench.tsv (per mechanism: kinds, enzyme copies, triangles and draws
// submitted, render ms of one 1280 x 720 picture - software renderer on the server, NOT a headset time - and the index estimate).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Anatomy
{
    public partial class AnatomyCubeSection
    {
        int m_MechFramed = -1;   // the frame MechFrame last ran (the test draws a frame itself when the app's hook has not)
        int m_MechLastTris, m_MechLastDraws;

        public IEnumerator MechChecks(string prefix)
        {
            Debug.Log("[CubeSelfTest] ---- MECHANISMS ----");
            var cam = new GameObject("MechTestCam").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.07f, 0.08f, 0.1f);
            cam.nearClipPlane = 0.02f; cam.fieldOfView = 72f; cam.enabled = false;
            cam.transform.position = new Vector3(-6f, 1.5f, 0f); cam.transform.rotation = Quaternion.identity;
            var keepEye = m_CellEyeOverride; m_CellEyeOverride = cam.transform;
            void Shot(string name, int w = 1900, int h = 1100)
            {
                var rt = new RenderTexture(w, h, 24) { antiAliasing = 4 }; cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var t = new Texture2D(w, h, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
                RenderTexture.active = prev; cam.targetTexture = null;
                File.WriteAllBytes($"{prefix}-mech-{name}.png", t.EncodeToPNG()); Destroy(t); rt.Release();
            }
            double RenderMs()
            {
                var rt = new RenderTexture(1280, 720, 24); var one = new Texture2D(1, 1, TextureFormat.RGB24, false); double best = 1e9; cam.targetTexture = rt;
                for (int k = 0; k < 3; k++)
                {
                    long a = System.Diagnostics.Stopwatch.GetTimestamp(); cam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt; one.ReadPixels(new Rect(640, 360, 1, 1), 0, 0); RenderTexture.active = prev;
                    best = Math.Min(best, (System.Diagnostics.Stopwatch.GetTimestamp() - a) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                }
                cam.targetTexture = null; Destroy(one); rt.Release(); return best;
            }
            IEnumerator Frames(int n) { for (int i = 0; i < n; i++) { yield return null; if (MechActive && m_MechFramed != Time.frameCount) MechFrame(Time.deltaTime); } }
            void Draw() { if (MechActive && m_MechFramed != Time.frameCount) MechFrame(0f); }
            bool Ascii(string s) { foreach (char c in s ?? "") if (c > 126 && c != '\n') return false; return true; }

            // 1. The library loads.
            if (m_MechIndex == null) yield return MechLoadIndex();
            Check(m_MechIndex != null && m_MechShapes != null, "MECH: index and shapes load from StreamingAssets/anatomy-cube/cellular/mech" + (m_MechError != null ? " (" + m_MechError + ")" : ""));
            if (m_MechIndex == null) { m_CellEyeOverride = keepEye; Destroy(cam.gameObject); yield break; }
            Check(m_MechIndex.Pw.Count >= 336, $"MECH: {m_MechIndex.Pw.Count} pathways in the index (Metabolism alone has 336)");

            // 2. The hand page: the browser (groups, then a group's pathways).
            bool wasOpen = HandOpen;
            {
                m_HandPreview = true; m_HandMenu.gameObject.SetActive(true); SetHandPage(HandMech);
                var ht = m_HandMenu.transform; ht.position = cam.transform.position + new Vector3(0f, 0.2f, -3f); ht.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
                var keepPos = cam.transform.position; var keepRot = cam.transform.rotation;
                var eyeHold = new GameObject("mech eye hold").transform; eyeHold.SetPositionAndRotation(keepPos, keepRot); m_CellEyeOverride = eyeHold;
                cam.fieldOfView = 40f; cam.transform.position = ht.position - ht.forward * 0.45f + Vector3.up * 0.13f; cam.transform.rotation = Quaternion.LookRotation(ht.forward, Vector3.up);
                MechList(null, null, 0); yield return Frames(10); Shot("hand-groups", 1200, 1200);
                string met = null; foreach (var c in m_MechIndex.Cats) if (c.Name == "Metabolism") met = c.Id;
                if (met != null) { MechList(met, null, 0); yield return Frames(10); Shot("hand-metabolism", 1200, 1200); }
                int buttons = 0, tips = 0; foreach (var b in m_HandMenu.Buttons) if (b.Page == HandMech) { buttons++; if (!string.IsNullOrEmpty(b.Tip)) tips++; }
                Check(buttons >= 16 && tips == buttons, $"MECH: hand page has {buttons} controls, each with its tooltip");
                m_HandMenu.gameObject.SetActive(false); m_HandPreview = false;
                cam.transform.SetPositionAndRotation(keepPos, keepRot); cam.fieldOfView = 72f; m_CellEyeOverride = cam.transform; Destroy(eyeHold.gameObject);
            }

            // 3. Mechanisms in place: a film, a small pathway, the costliest one by the index estimate, and the urea cycle (liver).
            string worst = null; int worstCost = -1;
            foreach (var e in m_MechIndex.Pw.Values) if (e.Cost > worstCost) { worstCost = e.Cost; worst = e.Id; }
            var ids = new List<string> { "R-HSA-71403", "R-HSA-71737", worst, "R-HSA-70635" };
            var tsv = new StringBuilder("pathway\tname\tkinds\tenzyme_copies\twindow\ttriangles\tdraws\trender_ms_1280x720_software\tindex_estimate_tris\tturnovers_30s\n");
            foreach (var pid in ids)
            {
                if (pid == null || !m_MechIndex.Pw.ContainsKey(pid)) { Check(false, "MECH: " + pid + " is in the index"); continue; }
                MechOpen(pid);
                for (int i = 0; i < 900 && (m_MechLoadingScene || !MechActive); i++) yield return null;
                Check(MechActive && m_Mech != null, "MECH: " + pid + " opens in place");
                if (m_Mech == null) continue;
                var s = m_Mech; string tag = pid.Replace("R-HSA-", "");
                Check(s.WindowRx.Count > 0 && s.Kinds.Count > 0, $"MECH {tag}: the box holds {s.Kinds.Count} kinds ({s.Enzymes.Count} enzyme copies) for reactions {s.WindowStart + 1}-{s.WindowEnd} of {s.Pw.Rx.Length}");
                int enzKinds = 0; foreach (var k in s.Kinds) if (k.Enzyme) enzKinds++;   // catalysts only (protein participants have their own cap)
                Check(enzKinds <= MechScene.MaxEnzymeKinds, $"MECH {tag}: at most {MechScene.MaxEnzymeKinds} enzymes at a time (frame budget): {enzKinds}");
                bool labels = true, ph = true;
                foreach (var k in s.Kinds) { if (string.IsNullOrEmpty(k.Lab) || string.IsNullOrEmpty(k.Src)) labels = false; if (k.Placeholder && !k.Lab.StartsWith("PLACEHOLDER")) ph = false; }
                Check(labels, $"MECH {tag}: every kind shown says what it is (OBSERVED / PREDICTED / RECONSTRUCTED / SIMULATED / PLACEHOLDER) and its source");
                Check(ph, $"MECH {tag}: every placeholder is labelled PLACEHOLDER (never shown as a structure)");
                // 30 s of REACTIONS mode (3 s of real time): turnovers happen by chance at kcat when there are enzymes.
                s.Reactions = true; for (int i = 0; i < 600; i++) s.Tick(0.05f);
                if (s.Enzymes.Count > 0) Check(s.Turnovers > 0, $"MECH {tag}: enzymes turn over by chance ({s.Turnovers} in {s.SimSeconds:F1} s simulated)");
                yield return Frames(3); Draw();
                Check(Ascii(m_MechSide.text) && Ascii(m_MechTitle.text) && Ascii(m_MechEvents.text), $"MECH {tag}: the texts beside the box are ASCII");
                // Pictures: the whole view (box, texts, network), then close.
                cam.transform.position = m_MechBoxPos - m_MechBoxRot * Vector3.forward * 1.15f + Vector3.up * 0.05f; cam.transform.rotation = Quaternion.LookRotation(m_MechBoxPos - cam.transform.position, Vector3.up);
                yield return Frames(2); Draw(); Shot(tag + "-view");
                double ms = RenderMs();
                tsv.Append($"{pid}\t{s.Pw.Name}\t{s.Kinds.Count}\t{s.Enzymes.Count}\t{s.WindowStart + 1}-{s.WindowEnd}/{s.Pw.Rx.Length}\t{m_MechLastTris}\t{m_MechLastDraws}\t{ms:F1}\t{m_MechIndex.Pw[pid].Cost}\t{s.Turnovers}\n");
                Check(m_MechLastTris <= 300000, $"MECH {tag}: {m_MechLastTris} triangles, {m_MechLastDraws} draws submitted (budget 300k)");
                // Select the first enzyme: its atoms replace its surface.
                MechScene.Item first = null; foreach (var k in s.Kinds) if (k.Protein && !k.Placeholder && k.Items.Count > 0) { first = k.Items[0]; break; }
                if (first != null)
                {
                    MechSelect(first); for (int i = 0; i < 300 && m_MechSelMesh == null; i++) yield return null;
                    Check(m_MechSelMesh != null, $"MECH {tag}: pointing at {first.K.Name} shows its atoms (loaded on demand)");
                    float k2 = 2f * CellHalf / m_MechViewNm; var at = Matrix4x4.TRS(m_MechBoxPos, m_MechBoxRot * m_MechUser, Vector3.one * k2).MultiplyPoint3x4(first.P);
                    cam.transform.position = at - m_MechBoxRot * Vector3.forward * 0.35f; cam.transform.rotation = Quaternion.LookRotation(at - cam.transform.position, Vector3.up);
                    yield return Frames(2); Draw(); Shot(tag + "-selected");
                    MechSelect(null);
                }
                if (s.Windowed) { MechStep(1); yield return Frames(2); Draw(); cam.transform.position = m_MechBoxPos - m_MechBoxRot * Vector3.forward * 1.15f; cam.transform.rotation = Quaternion.LookRotation(m_MechBoxPos - cam.transform.position, Vector3.up); Shot(tag + "-next-steps"); Check(m_Mech.WindowStart > 0, $"MECH {tag}: STEPS moves to the next reactions ({m_Mech.WindowStart + 1}-{m_Mech.WindowEnd})"); }
                MechStop(); yield return null;
            }
            // 4. Body physiology: each model opens with its organ (or axon) and its curves; the side text names model and check.
            foreach (var pid in new[] { "phys:cardiac-cycle", "phys:breathing", "phys:action-potential" })
            {
                if (!m_MechIndex.Pw.ContainsKey(pid)) { Check(false, "MECH: " + pid + " is in the index"); continue; }
                MechOpen(pid);
                for (int i = 0; i < 900 && (m_MechLoadingScene || !MechActive); i++) yield return null;
                Check(MechActive && m_Phys != null, "MECH: " + pid + " opens in place");
                if (m_Phys == null) continue;
                string tag = pid.Substring(5);
                Check(m_Phys.Traces.Count >= 2 && (m_Phys.Parts.Count > 0 || m_Phys.Axon != null), $"MECH {tag}: {m_Phys.Parts.Count} organ parts{(m_Phys.Axon != null ? " + the axon" : "")}, {m_Phys.Traces.Count} curves");
                for (int k = 0; k < 3; k++)
                {
                    m_Phys.T = m_Phys.Period * (0.15f + 0.3f * k); m_Phys.Playing = false;
                    yield return Frames(2); Draw();
                    cam.transform.position = m_MechBoxPos - m_MechBoxRot * Vector3.forward * 1.2f + m_MechBoxRot * Vector3.right * 0.2f + Vector3.up * 0.05f;
                    cam.transform.rotation = Quaternion.LookRotation(m_MechBoxPos + m_MechBoxRot * Vector3.right * 0.2f - cam.transform.position, Vector3.up);
                    Shot(tag + "-" + k);
                }
                Check(Ascii(m_MechSide.text) && m_MechSide.text.Contains("CHECKED"), $"MECH {tag}: the side text says what was checked, in ASCII");
                tsv.Append($"{pid}\t{m_Phys.Name}\t{m_Phys.Parts.Count}\t0\t-\t{m_MechLastTris}\t{m_MechLastDraws}\t{RenderMs():F1}\t{m_MechIndex.Pw[pid].Cost}\t-\n");
                MechStop(); yield return null;
            }
            File.WriteAllText(prefix + "-mech-bench.tsv", tsv.ToString());
            HandOpen = wasOpen; SetHandPage(HandLens);
            m_CellEyeOverride = keepEye; Destroy(cam.gameObject);
        }
    }
}
