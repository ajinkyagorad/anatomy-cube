using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Store trailer 0.2.49 (owner: "include everything in the trailer ... show like 4 things at once ... fast moving through all
    /// of the things ... smooth, non-schizophrenic ... vary the skybox"). Editor only: -cubeStoreFeatures [-cubeFeatOnly a,b]
    /// (cube_unity.sh store &lt;dir&gt; features). Each feature is rendered as its own clip, the app itself at 30 fps on a fixed
    /// frame time (OfflineDt), the camera on a slow, eased orbit: HOW IT WORKS sequences, the five sensors (the instrument on the
    /// body and, where the picture is the point, its monitor), every implant built part by part as its narration runs, in the
    /// rooms and skies the app offers - varied clip to clip. features/NN-name/00000.jpg at the clip's own size: 960 x 540 for a
    /// cell of a 2 x 2 grid, 960 x 1080 for half the frame, 1920 x 1080 for the whole. No hands, controllers or menus are drawn;
    /// the app's floating captions are off (the trailer has its own). Store/AnatomyCube/trailer-0249 composes them.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        sealed class FeatClip
        {
            public string Name, Id;                 // clip folder; scenario id (a sequence or an instrument's sequence)
            public int Room = VoidMode, W = 960, H = 540;
            public float Secs = 7f, A = 0.1f, B = 0.9f;  // narrated from A to B (fractions of the sequence); LIVE when Live
            public bool Live; public string Place;
            public int View;                          // 0 the subject close (its CloseView or the sequence's focus), 1 the monitor, 2 subject and monitor
            public float Yaw0 = -9f, Yaw1 = 9f, Dolly = 0.92f, Dist = 1f, Fov = 50f;
            public int Zoom = 1;                      // the story's boxes: 1 body only
            public bool Still;                        // a store screenshot: only the last frame, 2560 x 1440 PNG, in screenshots/
        }

        IEnumerator FeaturesRun(Camera cam, string outDir)
        {
            Directory.CreateDirectory(outDir);
            if (m_Menu != null) m_Menu.gameObject.SetActive(false);
            if (m_Watch != null) m_Watch.gameObject.SetActive(false);
            if (m_HandMenu != null) m_HandMenu.gameObject.SetActive(false);
            m_HandPreview = true; m_VideoMode = true; LogoFloor = false;
            StorySeeLevel = 3; StoryPointers = false; TunnelMode = 1;
            var eyeT = Camera.main != null ? Camera.main.transform : null;
            var rig = FindAnyObjectByType<Unity.XR.CoreUtils.XROrigin>();
            if (rig != null) foreach (var r in rig.GetComponentsInChildren<Renderer>(true)) if (eyeT == null || !r.transform.IsChildOf(eyeT)) r.enabled = false;
            Vector3 eye0 = new Vector3(0f, FloorY() + 1.64f, 0f);
            if (eyeT != null) eyeT.SetPositionAndRotation(eye0, Quaternion.identity);
            yield return null;
            RecenterBody(); StandOnFloor(); PlaceCubeNearBody();
            SetView(0); ApplyGlassBones(false); SetShape(Shape.Box); SetStyle(0); SetSegment(0);
            cam.nearClipPlane = 0.01f;
            var only = string.IsNullOrEmpty(Arg("-cubeFeatOnly")) ? null : new HashSet<string>(Arg("-cubeFeatOnly").Split(','));

            var clips = new List<FeatClip>
            {
                // HOW IT WORKS (2 x 2)
                new FeatClip { Name = "how-heartbeat", Id = "heartbeat", Room = VoidMode, A = 0.08f, B = 0.45f, Dist = 0.62f },
                new FeatClip { Name = "how-breathing", Id = "breathing", Room = NightSkyMode, A = 0.25f, B = 0.6f, Dist = 0.9f },
                new FeatClip { Name = "how-seeing", Id = "seeing", Room = DarkStudioMode, A = 0.15f, B = 0.5f, Dist = 0.45f },
                new FeatClip { Name = "how-knee-reflex", Id = "knee-reflex", Room = VoidMode, A = 0.1f, B = 0.7f, Dist = 1.1f },
                // SENSORS (2 x 2) and the ultrasound (two halves)
                new FeatClip { Name = "sens-thermal", Id = "sensor-thermal", Room = DarkStudioMode, Live = true, View = 2 },
                new FeatClip { Name = "sens-ecg", Id = "sensor-ecg", Room = NightSkyMode, Live = true, View = 2 },
                new FeatClip { Name = "sens-ppg", Id = "sensor-ppg", Room = VoidMode, Live = true, View = 2, Dist = 0.85f },
                new FeatClip { Name = "sens-eeg", Id = "sensor-eeg", Room = NightSkyMode, Live = true, View = 2 },
                new FeatClip { Name = "sens-echo-probe", Id = "sensor-ultrasound", Room = NightSkyMode, Live = true, Place = "sweep", View = 0, W = 960, H = 1080, Secs = 8f, Fov = 62f, Dist = 1.9f },
                new FeatClip { Name = "sens-echo-monitor", Id = "sensor-ultrasound", Room = NightSkyMode, Live = true, Place = "sweep", View = 1, W = 960, H = 1080, Secs = 8f, Fov = 62f },
                // IMPLANTS - REPAIR (two 2 x 2), built part by part as their narration runs
                new FeatClip { Name = "imp-hip", Id = "implant-hip", Room = VoidMode, Yaw0 = -32f, Yaw1 = -16f, A = 0.12f, B = 0.97f },
                new FeatClip { Name = "imp-spinefix", Id = "implant-spinefix", Room = DarkStudioMode, A = 0.12f, B = 0.97f },
                new FeatClip { Name = "imp-knee", Id = "implant-knee", Room = NightSkyMode, A = 0.12f, B = 0.97f },
                new FeatClip { Name = "imp-tooth", Id = "implant-tooth", Room = DarkStudioMode, A = 0.12f, B = 0.97f, Dist = 1.7f, Yaw0 = -20f, Yaw1 = 0f },
                new FeatClip { Name = "imp-pacemaker", Id = "implant-pacemaker", Room = NightSkyMode, A = 0.15f, B = 0.97f },
                new FeatClip { Name = "imp-lvad", Id = "implant-lvad", Room = DarkStudioMode, A = 0.12f, B = 0.97f },
                new FeatClip { Name = "imp-stent", Id = "implant-stent", Room = VoidMode, A = 0.12f, B = 0.97f },
                new FeatClip { Name = "imp-lens", Id = "implant-lens", Room = NightSkyMode, A = 0.08f, B = 0.97f },
                new FeatClip { Name = "imp-dbs", Id = "implant-dbs", Room = VoidMode, A = 0.15f, B = 0.97f, W = 960, H = 1080, Fov = 62f, Dist = 0.8f },
                new FeatClip { Name = "imp-heal", Id = "implant-heal", Room = DarkStudioMode, A = 0.05f, B = 0.97f, W = 960, H = 1080, Fov = 62f },
                // IMPLANTS - ENHANCE (two halves)
                new FeatClip { Name = "imp-link", Id = "implant-link", Room = NightSkyMode, A = 0.3f, B = 0.97f, W = 960, H = 1080, Fov = 62f },
                new FeatClip { Name = "imp-chip", Id = "implant-chip", Room = DarkStudioMode, A = 0.05f, B = 0.97f, W = 960, H = 1080, Fov = 62f },
                // Store screenshots (2560 x 1440, the app's own picture, nothing added)
                new FeatClip { Name = "shot-ecg", Id = "sensor-ecg", Room = NightSkyMode, Live = true, View = 2, Still = true, W = 2560, H = 1440, Secs = 2f, Fov = 52f },
                new FeatClip { Name = "shot-ultrasound", Id = "sensor-ultrasound", Room = NightSkyMode, Live = true, Place = "sweep", View = 2, Still = true, W = 2560, H = 1440, Secs = 7f, Fov = 52f },
                new FeatClip { Name = "shot-thermal", Id = "sensor-thermal", Room = DarkStudioMode, Live = true, View = 2, Still = true, W = 2560, H = 1440, Secs = 3f, Fov = 52f },
                new FeatClip { Name = "shot-heart-pump", Id = "implant-lvad", Room = VoidMode, A = 0.9f, B = 0.97f, Still = true, W = 2560, H = 1440, Secs = 2f, Fov = 50f },
                new FeatClip { Name = "shot-spine-fix", Id = "implant-spinefix", Room = DarkStudioMode, A = 0.9f, B = 0.97f, Still = true, W = 2560, H = 1440, Secs = 2f, Fov = 50f },
                new FeatClip { Name = "shot-knee", Id = "implant-knee", Room = NightSkyMode, A = 0.9f, B = 0.97f, Still = true, W = 2560, H = 1440, Secs = 2f, Fov = 50f },
                new FeatClip { Name = "shot-brain-link", Id = "implant-link", Room = NightSkyMode, A = 0.9f, B = 0.97f, Still = true, W = 2560, H = 1440, Secs = 2f, Fov = 50f },
                new FeatClip { Name = "shot-pacemaker", Id = "implant-pacemaker", Room = VoidMode, A = 0.9f, B = 0.97f, Still = true, W = 2560, H = 1440, Secs = 2f, Fov = 50f },
            };
            string shotDir = Path.Combine(Path.GetDirectoryName(outDir), "screenshots"); Directory.CreateDirectory(shotDir);

            int no = 0;
            foreach (var c in clips)
            {
                ++no;
                if (only != null && !only.Contains(c.Name)) continue;
                int k = m_Scenarios.FindIndex(s => s.Id == c.Id);
                if (k < 0) { Debug.LogWarning("[CubeStore] features: no sequence " + c.Id); continue; }
                string dir = Path.Combine(outDir, $"{no:D2}-{c.Name}"); if (!c.Still) Directory.CreateDirectory(dir);
                if (WorldMode != c.Room) { yield return SetRoom(c.Room); for (int i = 0; i < 20; i++) yield return null; }
                StoryZoomMode = c.Zoom;
                yield return PlayAt(c.Id, c.A);
                if (m_Lab != null && c.Live)
                {
                    SetVitalsLive(true); m_Paused = false;
                    for (int i = 0; i < 40; i++) yield return null;
                    if (!string.IsNullOrEmpty(c.Place)) { m_Lab.Place(c.Place); for (int i = 0; i < 30; i++) yield return null; }
                }
                var rt = new RenderTexture(c.W, c.H, 24) { antiAliasing = 4 };
                var tx = new Texture2D(c.W, c.H, TextureFormat.RGB24, false);
                float period = m_Story.Current != null ? m_Story.Current.Period : 1f;
                int n = Mathf.RoundToInt((HasArg("-cubeFeatTest") ? Mathf.Min(c.Secs, 1f) : c.Secs) * 30f);   // -cubeFeatTest: a 1 s framing test
                Vector3 focus = m_Lab != null ? BodyT.TransformPoint(m_Lab.Focus()) : StoryFocus();
                OfflineDt = 1f / 30f;
                for (int f = -6; f < n; f++)
                {
                    float u = Mathf.Clamp01(f / (float)Mathf.Max(1, n - 1)), e = u * u * (3f - 2f * u);
                    if (!c.Live) { m_Paused = true; SeekStory(period * Mathf.Lerp(c.A, c.B, u)); }
                    yield return null;
                    // The camera: a slow eased orbit (3 degrees a second or less) and a gentle push in.
                    float yaw = Mathf.Lerp(c.Yaw0, c.Yaw1, e);
                    if (m_Lab != null && c.View != 0 && m_Monitor != null && m_Monitor.gameObject.activeInHierarchy)
                    {
                        var mt = m_Monitor.transform;
                        Vector3 at = c.View == 1 ? mt.position + (c.Place == "sweep" ? Vector3.up * 0.2f : Vector3.zero) : Vector3.Lerp(BodyT.TransformPoint(m_Lab.Focus()), mt.position, 0.45f);
                        float d = (c.View == 1 ? (c.Place == "sweep" ? 0.85f : 0.62f) : 1.35f) * c.Dist * Mathf.Lerp(1f, c.Dolly, e);
                        Vector3 back = c.View == 1 ? Vector3.ProjectOnPlane(-mt.forward, Vector3.up).normalized : (BodyT.forward * 0.8f - BodyT.right * 0.35f).normalized;   // level, even though the panel tilts to the face
                        Vector3 from = at + Quaternion.AngleAxis(yaw * 0.5f, Vector3.up) * back * d + Vector3.up * (c.View == 1 ? 0.03f : 0.12f);
                        cam.transform.SetPositionAndRotation(from, Quaternion.LookRotation(at - from, Vector3.up));
                    }
                    else if (m_Lab != null)
                    {
                        focus = Vector3.Lerp(focus, BodyT.TransformPoint(m_Lab.Focus()), 0.1f);
                        Vector3 off = BodyT.TransformDirection(m_Lab.CloseView()) * (c.H > c.W ? 1.25f : 1f) * c.Dist * Mathf.Lerp(1f, c.Dolly, e);
                        Vector3 from = focus + Quaternion.AngleAxis(yaw, Vector3.up) * off;
                        cam.transform.SetPositionAndRotation(from, Quaternion.LookRotation(focus - from, Vector3.up));
                    }
                    else
                    {
                        focus = Vector3.Lerp(focus, StoryFocus(), f < 0 ? 1f : 0.04f);
                        Orbit(cam, focus, c.Dist * Mathf.Lerp(1f, c.Dolly, e), 20f + yaw, 8f);
                    }
                    if (eyeT != null) eyeT.SetPositionAndRotation(cam.transform.position, cam.transform.rotation);
                    if (f < 0) continue;
                    m_NoticeUntil = 0f;
                    cam.fieldOfView = c.Fov; cam.aspect = c.W / (float)c.H;
                    cam.clearFlags = WorldMode == 1 || IsSkybox(WorldMode) ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                    cam.backgroundColor = WorldMode == 2 ? new Color(0.58f, 0.57f, 0.56f) : StoreBack;
                    cam.targetTexture = rt; cam.Render(); cam.targetTexture = null;
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    tx.ReadPixels(new Rect(0, 0, c.W, c.H), 0, 0); tx.Apply(false); RenderTexture.active = prev;
                    if (c.Still) { if (f == n - 1) File.WriteAllBytes(Path.Combine(shotDir, c.Name + ".png"), tx.EncodeToPNG()); }
                    else File.WriteAllBytes(Path.Combine(dir, $"{f:D5}.jpg"), tx.EncodeToJPG(93));
                }
                OfflineDt = -1f;
                Debug.Log($"[CubeStore] feature {c.Name}: {n} frames {c.W}x{c.H}, room {WorldMode}, lab {m_Lab?.Id} live {VitalsLive}, {m_Lab?.Report()}");
                rt.Release(); Destroy(rt); Destroy(tx);
                StopStory(); m_Paused = false;
                for (int i = 0; i < 10; i++) yield return null;
            }
            Debug.Log("[CubeStore] FEATURES DONE");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#endif
        }
    }
}
