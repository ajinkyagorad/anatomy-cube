using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// SENSORS review renders (editor only): -cubeStore &lt;dir&gt; -cubeStoreVitals [ids]. For each sensor sequence: the
    /// narrated steps from a standing viewer's eye, a close view of the instrument, then LIVE with the instrument moved to
    /// each of its standard places - every picture logged with what the instrument measured, so a render that looks right
    /// but measures nothing is caught.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        IEnumerator VitalsRun(Camera cam, string outDir)
        {
            Directory.CreateDirectory(outDir);
            if (m_Menu != null) m_Menu.gameObject.SetActive(false);
            if (m_Watch != null) m_Watch.gameObject.SetActive(false);
            if (m_HandMenu != null) m_HandMenu.gameObject.SetActive(false);
            m_HandPreview = true; m_VideoMode = false; LogoFloor = false;
            StoryZoomMode = 0; StorySeeLevel = 3; StoryPointers = true; TunnelMode = 1;
            var eyeT = Camera.main != null ? Camera.main.transform : null;
            var rig = FindAnyObjectByType<Unity.XR.CoreUtils.XROrigin>();
            if (rig != null) foreach (var r in rig.GetComponentsInChildren<Renderer>(true)) if (eyeT == null || !r.transform.IsChildOf(eyeT)) r.enabled = false;
            Vector3 eye0 = new Vector3(0f, FloorY() + 1.64f, 0f);
            if (eyeT != null) eyeT.SetPositionAndRotation(eye0, Quaternion.identity);
            yield return null;
            int room = int.TryParse(Arg("-cubeVitalsRoom"), out int rm) ? rm : DarkStudioMode;
            yield return SetRoom(room);
            RecenterBody(); StandOnFloor(); PlaceCubeNearBody();
            SetView(0); ApplyGlassBones(false);
            cam.fieldOfView = 62f; cam.nearClipPlane = 0.01f;
            var rt = new RenderTexture(1920, 1080, 24) { antiAliasing = 4 };
            var tx = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            void Grab(string name)
            {
                m_NoticeUntil = 0f;
                cam.aspect = 16f / 9f;
                cam.clearFlags = WorldMode == 1 || IsSkybox(WorldMode) ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                cam.backgroundColor = StoreBack;
                cam.targetTexture = rt; cam.Render(); cam.targetTexture = null;
                var prev = RenderTexture.active; RenderTexture.active = rt;
                tx.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); tx.Apply(false);
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(outDir, name + ".jpg"), tx.EncodeToJPG(92));
                Debug.Log($"[CubeVitals] shot {name}: zoom {StoryZoomed} {m_ZoomCentreBody:F3} {m_ZoomExtent:F3} box3 {SubCubeShown} | {m_Lab?.Id} live {VitalsLive} t {m_PhysT:F2} story {m_Story.Clock:F2} step {m_Story.StepAt(m_Story.Clock)} tris {m_SubmittedTris} vit {VitalsTris} | {m_Lab?.Report()}");
            }
            void Look(Vector3 from, Vector3 at)
            {
                var r = Quaternion.LookRotation(at - from, Vector3.up);
                if (eyeT != null) eyeT.SetPositionAndRotation(from, r);
                cam.transform.SetPositionAndRotation(from, r);
            }
            IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
            string only = Arg("-cubeStoreVitals");
            var ids = new List<string>(SensorIds);
            foreach (var sc in m_Scenarios) if ((sc.Category == "implants" || sc.Category == "imaging" || sc.Category == "surgery" /* SURGERY */) && !string.IsNullOrEmpty(sc.Instrument)) ids.Add(sc.Instrument);
            foreach (var id in ids)
            {
                if (!string.IsNullOrEmpty(only) && only != "all" && !only.Contains(id) && !(only.Contains("implants") && id.StartsWith("implant-"))) continue;
                int k = m_Scenarios.FindIndex(s => s.Instrument == id);
                if (k < 0) { Debug.LogWarning("[CubeVitals] no sequence for " + id); continue; }
                Look(eye0, BodyCentre + Vector3.up * 0.25f);
                yield return Frames(3);
                StartStory(k);
                yield return Frames(30);
                if (m_Lab == null) { Debug.LogError("[CubeVitals] " + id + ": no lab"); continue; }
                Vector3 eyeStand = BodyT.TransformPoint(new Vector3(-0.28f, FloorY() - BodyT.position.y + 1.64f, 0.95f));
                // Narrated: a few steps, from the eye (the monitor beside the body).
                int n = m_Story.StepCount;
                foreach (int s in new[] { 1, n / 3, n / 2, 2 * n / 3, n - 2 })
                {
                    SeekStory(m_Story.StepStart(Mathf.Clamp(s, 0, n - 1)) + 0.4f); m_Paused = true;
                    yield return Frames(6);
                    Look(eyeStand, Vector3.Lerp(BodyCentre + Vector3.up * 0.3f, m_Monitor != null ? m_Monitor.transform.position : BodyCentre, 0.45f));
                    yield return Frames(3);
                    Grab($"{id}-step{s:00}");
                }
                m_Paused = false;
                // The monitor up close (what the instrument says).
                if (m_Monitor != null)
                {
                    var mp = m_Monitor.transform.position;
                    Look(mp - m_Monitor.transform.forward * 0.55f + Vector3.up * 0.05f, mp);
                    yield return Frames(4); Grab($"{id}-monitor-narrated");
                }
                // LIVE, the instrument at each of its places.
                SetVitalsLive(true);
                yield return Frames(40);
                foreach (var place in m_Lab.ReviewPlaces())
                {
                    m_Lab.Place(place);
                    yield return Frames(45);
                    if (m_Lab is ScanLab scan) for (float t0 = Time.realtimeSinceStartup; !scan.PictureReady && Time.realtimeSinceStartup < t0 + 20f;) yield return null;   // DEXA: the arm's sweep
                    Look(eyeStand, Vector3.Lerp(BodyT.TransformPoint(m_Lab.Focus()), m_Monitor != null ? m_Monitor.transform.position : BodyCentre, 0.4f));
                    yield return Frames(3); Grab($"{id}-live-{place}");
                    if (m_Lab.ReviewImage() is RenderTexture img)
                    {
                        var t2 = new Texture2D(img.width, img.height, TextureFormat.RGBA32, false);
                        var prev = RenderTexture.active; RenderTexture.active = img;
                        t2.ReadPixels(new Rect(0, 0, img.width, img.height), 0, 0); t2.Apply(false); RenderTexture.active = prev;
                        File.WriteAllBytes(Path.Combine(outDir, $"{id}-live-{place}-image.png"), t2.EncodeToPNG()); Destroy(t2);
                        if (m_Lab is EchoLab el && HasArg("-cubeEchoDebug"))
                        {
                            el.DebugKinds = true; yield return Frames(6);
                            var t3 = new Texture2D(img.width, img.height, TextureFormat.RGBA32, false);
                            RenderTexture.active = img; t3.ReadPixels(new Rect(0, 0, img.width, img.height), 0, 0); t3.Apply(false); RenderTexture.active = prev;
                            File.WriteAllBytes(Path.Combine(outDir, $"{id}-live-{place}-kinds.png"), t3.EncodeToPNG()); Destroy(t3);
                            el.DebugKinds = false;
                        }
                    }
                    if (m_Monitor != null)
                    {
                        var mp = m_Monitor.transform.position + (place == "sweep" ? Vector3.up * 0.2f : Vector3.zero);
                        Look(mp - m_Monitor.transform.forward * (place == "sweep" ? 0.8f : 0.55f) + Vector3.up * 0.05f, mp);
                        yield return Frames(3); Grab($"{id}-live-{place}-monitor");
                    }
                    // Close to the instrument and the part it measures.
                    Vector3 f = BodyT.TransformPoint(m_Lab.Focus());
                    Look(f + BodyT.TransformDirection(m_Lab.CloseView()), f);
                    yield return Frames(3); Grab($"{id}-live-{place}-close");
                }
                StopStory();
                yield return Frames(10);
            }
            Debug.Log("[CubeVitals] review done");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#endif
        }
            /// <summary>
        /// Self-test (0.2.42): every sensor starts, builds its monitor, and measures what the physiology says it should - the
        /// thermal camera finds the nostrils from below and reads a breathing swing that the view from above loses, the ECG's
        /// lead II and V1 have their textbook shapes, alpha grows with the eyes closed, the PPG pulses by about 2 %, and the
        /// ultrasound sees tissue under the probe and nothing off the skin.
        /// </summary>
        IEnumerator SensorChecks()
        {
            IEnumerator Wait(float seconds) { float until = Time.realtimeSinceStartup + seconds; int f0 = Time.frameCount; while (Time.realtimeSinceStartup < until || Time.frameCount < f0 + 8) yield return null; }
            foreach (var id in SensorIds)
            {
                int k = m_Scenarios.FindIndex(s => s.Instrument == id);
                Check(k >= 0, $"sensor {id}: a sequence is loaded");
                if (k < 0) continue;
                StartStory(k);
                for (int i = 0; i < 30; i++) yield return null;
                Check(m_Lab != null && m_Lab.Id == id && m_Monitor != null && m_Lab.SideText().Length > 40 && m_Lab.Controls.Count > 0, $"sensor {id}: the instrument, its monitor, side text and hand-menu controls are up");
                if (m_Lab == null) { StopStory(); continue; }
                SetVitalsLive(true);
                yield return Wait(1.5f);
                int traces = 0, alive = 0; foreach (var tr in m_Lab.Scope.Rows) { traces++; if (!float.IsNaN(tr.Last)) alive++; }
                if (traces > 0) Check(alive >= traces - 1, $"sensor {id}: {alive} of {traces} traces carry a signal");
                Check(m_SubmittedTris <= 360000, $"sensor {id}: {m_SubmittedTris / 1000}k triangles with the instrument ({VitalsTris / 1000}k of it)");
                switch (m_Lab)
                {
                    case BreathLab b:
                        b.Preset("BELOW"); yield return Wait(Mathf.Max(3f * b.Cycle, 8f));
                        float below = b.P2P, rate = b.EstRate;
                        Check(b.RoiOk && below > 0.35f, $"thermal camera from below finds the nostrils and reads a {below:F2} C swing (true rim swing {b.TrueSwing:F2} C)");
                        Check(!float.IsNaN(rate) && Mathf.Abs(rate - b.Rate) < 3f, $"thermal camera counts {rate:F1} breaths a minute (set {b.Rate:0})");
                        b.Preset("ABOVE"); yield return Wait(Mathf.Max(3f * b.Cycle, 8f));
                        Check(!b.RoiOk || float.IsNaN(b.P2P) || b.P2P < below * 0.8f, $"thermal camera from above reads less: {b.P2P:F2} C vs {below:F2} C from below");
                        b.Hold = true; b.Preset("BELOW"); yield return Wait(Mathf.Max(3f * b.Cycle, 8f));
                        Check(float.IsNaN(b.EstRate) || b.P2P < 0.15f, $"thermal camera, breath held: no breathing ({b.P2P:F2} C swing)");
                        b.Hold = false;
                        break;
                    case EcgLab e:
                        float ii = e.Peak(1), v1 = e.Peak(6), v6 = e.Peak(11);
                        Check(ii > 0.9f && ii < 1.7f, $"ECG lead II R wave {ii:F2} mV (0.9-1.7)");
                        Check(v1 < 0f, $"ECG V1 main deflection negative ({v1:F2} mV), V6 positive ({v6:F2} mV)");
                        Check(v6 > 0f, "ECG V6 positive");
                        break;
                    case EegLab g:
                        g.State = "eyes-open"; yield return Wait(2f); float open = g.Rms("O1", m_PhysT);
                        g.State = "eyes-closed"; yield return Wait(2f); float closed = g.Rms("O1", m_PhysT);
                        Check(closed > open * 2f && closed > 12f, $"EEG alpha at O1: {closed:F1} uV eyes closed vs {open:F1} uV open");
                        g.State = "blink"; yield return Wait(1f); float fp = g.Rms("Fp1", m_PhysT, 3f), o1 = g.Rms("O1", m_PhysT, 3f);
                        Check(fp > o1 * 1.5f, $"EEG blinks show at the front: Fp1 {fp:F1} uV vs O1 {o1:F1} uV");
                        break;
                    case PpgLab p:
                        float mn = float.MaxValue, mx = float.MinValue;
                        for (int i = 0; i < 200; i++) { float l = p.Light(m_PhysT + i * p.Cycle / 200f, false); mn = Mathf.Min(mn, l); mx = Mathf.Max(mx, l); }
                        Check(mx - mn > 0.01f && mx - mn < 0.035f, $"PPG infrared pulses by {(mx - mn) * 100f:F1} % of the light (1-3.5)");
                        break;
                    case EchoLab u:
                        for (int i = 0; i < 600 && s_EchoVol == null; i++) yield return null;
                        Check(s_EchoVol != null, "ultrasound tissue volume loaded");
                        u.Place("liver"); yield return Wait(1.5f);
                        float mean = Brightness(u.Picture);
                        Check(u.Contact && mean > 0.04f, $"ultrasound on the liver: contact, mean echo {mean:F3}");
                        u.Place("sweep"); yield return Wait(7f);
                        Check(u.Covered > 300, $"ultrasound 3D sweep covers {u.Covered * 0.125f:F0} ml");
                        u.Sweep = false; u.Probe.Pos += new Vector3(0f, 0f, 0.35f); u.PropMoved(u.Probe); yield return Wait(1f);   // 35 cm in front of the body
                        Debug.Log("[CubeSelfTest] off-skin probe: " + u.Report());
                        Check(!u.Contact && Brightness(u.Picture) < mean * 0.35f, $"ultrasound off the skin: no picture ({Brightness(u.Picture):F3} vs {mean:F3} on the skin, sRGB)");
                        break;
                }
                StopStory();
                for (int i = 0; i < 10; i++) yield return null;
                Check(m_Lab == null && m_Monitor == null, $"sensor {id}: stopping removes the instrument");
            }
            // IMAGING (0.2.50): each scanner (X-ray with and without implants, CT, MRI, PET-CT, DEXA) starts, makes a picture at every one of its places, and moving it changes the picture.
            foreach (var id in new[] { "xray", "ct", "mri", "pet", "dexa" })
            {
                int k = m_Scenarios.FindIndex(s => s.Instrument == id);
                Check(k >= 0, $"imaging {id}: a sequence is loaded");
                if (k < 0) continue;
                StartStory(k);
                for (int i = 0; i < 30; i++) yield return null;
                var lab = m_Lab as ScanLab;
                Check(lab != null && m_Monitor != null && lab.SideText().Length > 40 && lab.Controls.Count >= 3, $"imaging {id}: the scanner, its monitor, side text and controls are up");
                if (lab == null) { StopStory(); continue; }
                for (int i = 0; i < 900 && s_ImgVol == null; i++) yield return null;
                Check(s_ImgVol != null, "imaging tissue volume loaded");
                SetVitalsLive(true);
                foreach (var place in lab.ReviewPlaces())
                {
                    lab.Place(place); yield return Wait(0.6f);
                    for (float t0 = Time.realtimeSinceStartup; !lab.PictureReady && Time.realtimeSinceStartup < t0 + 20f;) yield return null;   // DEXA: the arm's sweep
                    float b = Brightness((RenderTexture)lab.ReviewImage());
                    float top = id == "pet" && place == "body" ? 0.97f : 0.9f;   // a PET MIP is black on white
                    Check(lab.PictureReady && b > 0.03f && b < top, $"imaging {id} {place}: a picture, mean {b:F3} | {lab.Report()}");
                }
                lab.Place(lab.ReviewPlaces()[0]); yield return Wait(0.6f);
                for (float t0 = Time.realtimeSinceStartup; !lab.PictureReady && Time.realtimeSinceStartup < t0 + 20f;) yield return null;
                float before = Brightness((RenderTexture)lab.ReviewImage());
                var moved = id == "xray" ? lab.Panel : lab.Machine;
                moved.Pos += Vector3.down * 0.45f; lab.PropMoved(moved); yield return Wait(0.6f);
                float after = Brightness((RenderTexture)lab.ReviewImage());
                Check(Mathf.Abs(after - before) > 0.005f, $"imaging {id}: moving the {moved.Name} changes the picture ({before:F3} -> {after:F3})");
                StopStory();
                for (int i = 0; i < 10; i++) yield return null;
                Check(m_Lab == null && m_Monitor == null, $"imaging {id}: stopping removes the scanner");
            }
        }

        /// <summary>Self-test (0.2.44): every implant starts, builds its parts and its card, and shows them all when live.</summary>
        IEnumerator ImplantChecks()
        {
            foreach (var sc in m_Scenarios.FindAll(s => s.Category == "implants"))
            {
                int k = m_Scenarios.IndexOf(sc);
                StartStory(k);
                for (int i = 0; i < 20; i++) yield return null;
                var lab = m_Lab as ImplantLab;
                Check(lab != null && (m_Monitor != null) == (lab.Scope.Rows.Count > 0 || lab.ImageSize.y > 0f) && lab.SideText().Length > 40, $"implant {sc.Name}: the implant, its side text and (when it has waveforms) its monitor are up");
                if (lab == null) { StopStory(); continue; }
                SetVitalsLive(true);
                for (int i = 0; i < 20; i++) yield return null;
                int parts = lab.LiveParts, shown = lab.Props.FindAll(p => p.Visible).Count;   // parts kept for one step (a balloon) excluded
                Check((parts > 0 || lab.HasOutline) && shown == parts, $"implant {sc.Name}: {shown} of {parts} parts in place{(lab.HasOutline ? " (and the cast, an outline)" : "")}, {VitalsTris} triangles");
                // 0.2.47: every real KIND of the device builds in place, and the side text has its pages.
                for (int v = 1; v < lab.KindCount; v++)
                {
                    lab.Place("kind" + v);
                    for (int i = 0; i < 8; i++) yield return null;
                    int pv = lab.LiveParts, sv = lab.Props.FindAll(p => p.Visible).Count;
                    Check(pv > 0 && sv == pv, $"implant {sc.Name}: kind {v + 1} of {lab.KindCount} builds, {sv} of {pv} parts in place");
                }
                Check(lab.Pages >= 4, $"implant {sc.Name}: {lab.Pages} pages of side text");
                Check(lab.Active, $"implant {sc.Name}: working when live");
                StopStory();
                for (int i = 0; i < 6; i++) yield return null;
            }
        }

        static float Brightness(RenderTexture rt)
        {
            if (rt == null) return 0f;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            var prev = RenderTexture.active; RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply(false);
            RenderTexture.active = prev;
            var px = tex.GetPixels32(); double s = 0; int n = 0;
            foreach (var c in px) if (c.a > 10) { s += c.r / 255.0; n++; }
            UnityEngine.Object.Destroy(tex);
            return n > 0 ? (float)(s / n) : 0f;
        }
    }
}
