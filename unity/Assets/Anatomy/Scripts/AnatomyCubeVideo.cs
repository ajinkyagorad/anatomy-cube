using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Video export for the user guide (round 4, owner: "generate the videos in portrait format for
    /// Samsung S25 ... not just static angle but moving angle, so it's evident that it's in 3D ... 1.5x").
    ///
    /// Editor only (-cubeVideo &lt;dir&gt; [-cubeVideoIds a,b]): every sequence is played at 1.5x by setting its
    /// clock frame by frame (exact, no dropped frames), with the camera orbiting slowly round what is
    /// shown (or the zoomed viewer). Frames are 1080 x 2340 JPEGs; timeline.json lists each narrated
    /// step's real start, its 1.5x voice clip and its sentence. DataPipeline/cube/make_videos.py lays
    /// the clips on a sound track, burns the sentences in as subtitles and encodes an MP4. A short tour
    /// of the lens (shapes, styles, colours, tissues, cuts, remote viewer, rooms) is made the same way.
    /// The panel, the hand menu and the world captions are hidden: subtitles carry the words.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public const int VideoW = 1080, VideoH = 2340, VideoFps = 24;
        public const float VideoSpeed = 1.5f;
        bool m_VideoMode;

        [Serializable] sealed class VideoCue { public float start; public string clip; public string say; }
        [Serializable] sealed class VideoTimeline { public string id; public string title; public float seconds; public int frames; public int fps; public List<VideoCue> cues = new List<VideoCue>(); }

        IEnumerator VideoRun(string outDir, string ids)
        {
            m_VideoMode = true;
            while (!Ready || !m_IndexReady || m_Scenarios.Count == 0) yield return null;
            for (int i = 0; i < 60; i++) yield return null;
            Directory.CreateDirectory(outDir);
            var cam = new GameObject("Video camera").AddComponent<Camera>();
            cam.enabled = false; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.06f, 0.07f, 0.09f);
            cam.nearClipPlane = 0.02f; cam.farClipPlane = 1000f; cam.fieldOfView = 58f;
            var rt = new RenderTexture(VideoW, VideoH, 24) { antiAliasing = 4 };
            cam.targetTexture = rt;
            var tex = new Texture2D(VideoW, VideoH, TextureFormat.RGB24, false);
            void Save(string path)
            {
                cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, VideoW, VideoH), 0, 0); tex.Apply(false);
                RenderTexture.active = prev;
                File.WriteAllBytes(path, tex.EncodeToJPG(88));
            }
            HideForVideo();
            SetSpeed(SpeedIndex(VideoSpeed));
            // Explainer look (round 6: "like a YouTube animated video ... close-ups ... change angles"):
            // the camera does the zooming, so no viewer boxes; denser see-through; no world arrows.
            StoryZoomMode = 1; StorySeeLevel = 2; StoryPointers = false;
            cam.nearClipPlane = 0.01f;
            var want = ids == "all" ? null : new HashSet<string>(ids.Split(','));

            // ---- the tour of the lens ----
            if (want == null || want.Contains("tour")) yield return VideoTour(outDir, cam, Save);
            if (want == null || want.Contains("motion")) yield return VideoMotion(outDir, cam, Save);

            // ---- every sequence ----
            for (int k = 0; k < m_Scenarios.Count; k++)
            {
                var sc = m_Scenarios[k];
                if (want != null && !want.Contains(sc.Id)) continue;
                RecenterBody(); PlaceCubeNearBody();
                StartStory(k);
                for (int i = 0; i < 900 && m_VoiceLoading; i++) yield return null;
                m_Paused = true;
                var run = m_Story.Current;
                const float Pre = 1.6f;   // a title hold before the first step
                float realLen = Pre + run.Period / VideoSpeed + 1.2f;
                int frames = Mathf.CeilToInt(realLen * VideoFps);
                string dir = Path.Combine(outDir, sc.Id); string fdir = Path.Combine(dir, "frames");
                Directory.CreateDirectory(fdir);
                var tl = new VideoTimeline { id = sc.Id, title = sc.Title, seconds = realLen, frames = frames, fps = VideoFps };
                string voice = Path.Combine(Application.streamingAssetsPath, "anatomy-cube", "voice", sc.Id, SpeedTags[m_SpeedIdx]);
                foreach (var b in run.Beats)
                    if (!string.IsNullOrEmpty(b.Say))
                        tl.cues.Add(new VideoCue { start = Pre + b.Start / VideoSpeed, clip = Path.Combine(voice, b.JsonIndex + ".ogg"), say = b.Say });
                tl.cues.Insert(0, new VideoCue { start = 0f, clip = "", say = sc.Title.ToUpperInvariant() });
                var sw = System.Diagnostics.Stopwatch.StartNew();
                for (int f = 0; f < frames; f++)
                {
                    float t = f / (float)VideoFps;
                    SeekStory(Mathf.Clamp((t - Pre) * VideoSpeed, 0f, run.Period));
                    m_Paused = true;
                    yield return null;
                    DirectStory(cam, Mathf.Max(0f, t - Pre), f == 0);
                    Save(Path.Combine(fdir, $"{f:D5}.jpg"));
                }
                File.WriteAllText(Path.Combine(dir, "timeline.json"), JsonUtility.ToJson(tl, true));
                Debug.Log($"[CubeVideo] {sc.Id}: {frames} frames ({realLen:F1} s) in {sw.Elapsed.TotalSeconds:F0} s");
                StopStory();
            }
            Debug.Log("[CubeVideo] DONE");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#else
            Application.Quit();
#endif
        }

        void HideForVideo()
        {
            if (m_Menu != null) m_Menu.gameObject.SetActive(false);
            if (m_HandMenu != null) m_HandMenu.gameObject.SetActive(false);
            if (m_Watch != null) m_Watch.gameObject.SetActive(false);
            if (m_Detail != null) m_Detail.gameObject.SetActive(false);
            m_HandPreview = true;   // keeps UpdateHandMenu from showing it again
            // The FPS readout shares the app's own GameObject: hide its text, never the object.
            foreach (var h in FindObjectsByType<PerfHud>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                h.enabled = false;
            }
            var hud = GameObject.Find("Perf HUD"); if (hud != null) hud.SetActive(false);   // its text, parented to the head camera
            if (m_Label != null) m_Label.gameObject.SetActive(false);
        }

        // ---- the director (round 6) ----
        Vector3 m_DirPos, m_DirLook; int m_DirShot = -1;

        /// <summary>
        /// One shot per half narrated step (a step longer than 5 s gets two), cycling through five framings
        /// round what is lit right now: wide establishing, close-up with a slow push, low angle, overhead
        /// three-quarter, and a side sweep. A new shot is a cut; inside a shot the camera glides and
        /// follows the action smoothly.
        /// </summary>
        void DirectStory(Camera cam, float t, bool first)
        {
            int step = Mathf.Max(0, m_Story.StepAt(m_Story.Clock));
            float s0 = m_Story.StepStart(step) / VideoSpeed, s1 = m_Story.StepStart(step + 1) / VideoSpeed;
            float len = Mathf.Max(0.5f, s1 - s0), local = Mathf.Clamp(t - s0, 0f, len);
            int half = len > 5f && local > len * 0.5f ? 1 : 0;
            float segLen = len > 5f ? len * 0.5f : len, u = Mathf.Clamp01((local - half * segLen) / segLen);
            var lb = m_Story.LiveBounds(out bool any); var sb = m_Story.ShownBounds();
            var fb = any ? lb : sb;
            Vector3 focus = BodyT.TransformPoint(fb.center);
            float size = Mathf.Max(0.04f, Mathf.Max(fb.size.x, Mathf.Max(fb.size.y, fb.size.z)) * BodyScale);
            float body = Mathf.Max(sb.size.x, Mathf.Max(sb.size.y, sb.size.z)) * BodyScale;
            int shot = t <= 0.01f ? 0 : (step * 2 + half) % 5;
            float yaw, pitch, dist;
            switch (shot)
            {
                case 0: yaw = 20f - 10f * u; pitch = 6f; dist = Mathf.Clamp(body * 1.35f + 0.35f, 0.6f, 3.4f) * (1f - 0.12f * u); focus = Vector3.Lerp(BodyT.TransformPoint(sb.center), focus, 0.35f); break;
                case 1: yaw = -28f + 18f * u; pitch = 10f; dist = Mathf.Clamp(size * 2.2f + 0.12f, 0.16f, 1.1f) * (1.08f - 0.16f * u); break;
                case 2: yaw = 80f + 12f * u; pitch = -16f; dist = Mathf.Clamp(size * 3f + 0.2f, 0.25f, 1.6f); break;      // low, from the side
                case 3: yaw = -95f - 15f * u; pitch = 48f; dist = Mathf.Clamp(size * 3f + 0.25f, 0.3f, 1.8f); break;     // overhead, other side
                default: yaw = 160f - 45f * u; pitch = 8f; dist = Mathf.Clamp(size * 2.6f + 0.18f, 0.22f, 1.4f); break;  // from behind, sweeping round
            }
            Vector3 front = BodyT.forward, side = Vector3.Cross(Vector3.up, front);
            Vector3 dir = Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(-pitch, side) * front;
            Vector3 pos = focus + dir * dist;
            if (shot != m_DirShot || first) { m_DirPos = pos; m_DirLook = focus; m_DirShot = shot; }   // a cut
            else { m_DirPos = Vector3.Lerp(m_DirPos, pos, 0.12f); m_DirLook = Vector3.Lerp(m_DirLook, focus, 0.12f); }
            cam.transform.position = m_DirPos;
            cam.transform.LookAt(m_DirLook);
        }

        /// <summary>The MOTION reel: six motions on the rig, each with a cut between two framings.</summary>
        IEnumerator VideoMotion(string outDir, Camera cam, Action<string> save)
        {
            while (!MotionReady) yield return null;
            string dir = Path.Combine(outDir, "motion"); string fdir = Path.Combine(dir, "frames");
            Directory.CreateDirectory(fdir);
            var tl = new VideoTimeline { id = "motion", title = "Anatomy Cube: motion", fps = VideoFps };
            bool glass = GlassBones; ApplyGlassBones(false);
            RecenterBody(); SetView(0); MotionInPlace = true; MotionSpeed = 1f;
            string[] picks = { "WALK", "RANGE", "PUSH BOX", "RUN JUMP", "PUSH-UP", "YOGA" };
            int f = 0; float t0 = 0f; const float Each = 6.5f;
            tl.cues.Add(new VideoCue { start = 0f, clip = "", say = "MOTION: the Z-Anatomy skeleton moved by its biomechanics rig" });
            foreach (var label in picks)
            {
                int k = Array.FindIndex(MotionShows, x => x.Label == label); if (k < 0) continue;
                StartMotion(k);
                if (t0 > 0f) tl.cues.Add(new VideoCue { start = t0, clip = "", say = label + ": " + MotionShows[k].Tip });
                int n = Mathf.RoundToInt(Each * VideoFps);
                for (int i = 0; i < n; i++, f++)
                {
                    MotionClock = i / (float)VideoFps;
                    yield return null;
                    float u = i / (float)n; int shot = u < 0.5f ? 0 : 1;
                    Vector3 c = BodyCentre, front = BodyT.forward;
                    float yaw = shot == 0 ? 35f - 30f * u : 110f - 40f * u, pitch = shot == 0 ? 8f : -6f, dist = shot == 0 ? 2.9f : 2.2f;
                    if (label == "PUSH-UP") { pitch += 14f; c.y -= 0.55f; }
                    var d = Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(-pitch, Vector3.Cross(Vector3.up, front)) * front;
                    cam.transform.position = c + d * dist; cam.transform.LookAt(c);
                    save(Path.Combine(fdir, $"{f:D5}.jpg"));
                }
                t0 += Each;
            }
            StopMotion(); ApplyGlassBones(glass);
            tl.seconds = t0; tl.frames = f;
            File.WriteAllText(Path.Combine(dir, "timeline.json"), JsonUtility.ToJson(tl, true));
            Debug.Log($"[CubeVideo] motion: {f} frames ({t0:F1} s)");
        }

        /// <summary>A slow arc round what the sequence shows (or its zoomed viewer), from the viewer's side.</summary>

        void OrbitStory(Camera cam, float p)
        {
            Vector3 c; float ext;
            if (StoryZoomed) { c = m_ZoomTarget; ext = RemoteEdge; }
            else
            {
                var bb = m_Story.ShownBounds();
                c = BodyT.TransformPoint(bb.center); ext = Mathf.Max(bb.size.x, Mathf.Max(bb.size.y, bb.size.z)) * BodyScale;
            }
            float dist = Mathf.Clamp(ext * 2.3f + 0.45f, 0.55f, 3.6f);
            float yaw = -40f + 80f * Mathf.SmoothStep(0f, 1f, p), pitch = 8f + 6f * Mathf.Sin(p * Mathf.PI);
            Vector3 front = StoryZoomed ? Vector3.ProjectOnPlane(c - (Camera.main != null ? Camera.main.transform.position : c - Vector3.forward), Vector3.up).normalized * -1f : BodyT.forward;
            if (front.sqrMagnitude < 1e-4f) front = Vector3.back;
            var dir = Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(-pitch, Vector3.Cross(Vector3.up, front)) * front;
            cam.transform.position = c + dir * dist;
            cam.transform.LookAt(c);
        }

        /// <summary>The lens tour: each choice held ~2 s while the camera circles, with its own subtitle.</summary>
        IEnumerator VideoTour(string outDir, Camera cam, Action<string> save)
        {
            string dir = Path.Combine(outDir, "tour"); string fdir = Path.Combine(dir, "frames");
            Directory.CreateDirectory(fdir);
            var tl = new VideoTimeline { id = "tour", title = "Anatomy Cube: the lens", fps = VideoFps };
            var acts = new List<(string say, Action set, float secs)>
            {
                ("A life-size body, and a lens you move through it: inside the lens, full-detail anatomy.", () => { SetShape(Shape.Box); SetStyle(0); SetSegment(0); AllTissue(); }, 4f),
            };
            for (int s = 0; s < 6; s++) { var sh = (Shape)s; acts.Add(($"Lens shape: {ShapeNames[s]}.", () => SetShape(sh), 2.2f)); }
            acts.Add(("Back to the box.", () => SetShape(Shape.Box), 1.0f));
            for (int s = 0; s < StyleNames.Length; s++) { int st = s; acts.Add(($"Style: {StyleNames[s]}.", () => SetStyle(st), 2.0f)); }
            acts.Add(("Style SOLID again.", () => SetStyle(0), 0.8f));
            for (int g = 0; g < SegmentNames.Length; g++) { int sg = g; acts.Add(($"Colour: {SegmentNames[g]}.", () => SetSegment(sg), 2.4f)); }
            acts.Add(("Colour ANATOMICAL.", () => SetSegment(0), 0.8f));
            acts.Add(("Tissue: bone only.", () => SetCats(B(Cat.Bone)), 2.4f));
            acts.Add(("Arteries and veins only.", () => SetCats(B(Cat.Artery, Cat.Vein, Cat.Heart)), 2.6f));
            acts.Add(("Nerves only, with the bone guide.", () => SetCats(B(Cat.Nerve, Cat.Cns, Cat.Sense)), 2.6f));
            acts.Add(("All tissue again.", () => AllTissue(), 1.4f));
            acts.Add(("Filled cuts: closed structures are solid where the lens cuts them.", () => SetFilledCuts(true), 3.5f));
            acts.Add(("Hollow cuts: you look into each structure.", () => SetFilledCuts(false), 2.5f));
            acts.Add(("The gallery, a clean VR room.", () => SetWorld(GalleryMode), 3.5f));
            acts.Add(("And back to your own room, in passthrough.", () => SetWorld(0), 2.5f));
            RecenterBody(); PlaceCubeNearBody();
            m_HoldSize = true; m_Size = RequestedSize = 0.2f; m_Cube.localScale = Vector3.one * m_Size;
            m_Cube.position = BodyT.TransformPoint(new Vector3(-0.02f, 1.3f, 0.03f));
            float total = 0f; foreach (var a in acts) total += a.secs;
            int frames = Mathf.CeilToInt(total * VideoFps), f = 0; float t0 = 0f;
            foreach (var (say, set, secs) in acts)
            {
                set();
                tl.cues.Add(new VideoCue { start = t0, clip = "", say = say });
                for (int i = 0; i < 12 && m_WorldLoading; i++) yield return null;
                int n = Mathf.RoundToInt(secs * VideoFps);
                for (int i = 0; i < n; i++, f++)
                {
                    yield return null;
                    bool sky = WorldMode == 1 || IsSkybox(WorldMode);
                    cam.clearFlags = sky ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                    cam.backgroundColor = WorldMode == 2 ? new Color(0.58f, 0.57f, 0.56f) : new Color(0.06f, 0.07f, 0.09f);
                    float p = f / (float)Mathf.Max(1, frames - 1);
                    var c = m_Cube.position; float dist = WorldMode > 0 ? 1.6f : 0.62f;
                    var odir = Quaternion.AngleAxis(-60f + 120f * p, Vector3.up) * Quaternion.AngleAxis(-12f, Vector3.Cross(Vector3.up, BodyT.forward)) * BodyT.forward;
                    cam.transform.position = c + odir * dist + (WorldMode > 0 ? Vector3.up * 0.2f : Vector3.zero); cam.transform.LookAt(WorldMode > 0 ? BodyCentre : c);
                    save(Path.Combine(fdir, $"{f:D5}.jpg"));
                }
                t0 += secs;
            }
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.06f, 0.07f, 0.09f);
            tl.seconds = t0; tl.frames = f;
            File.WriteAllText(Path.Combine(dir, "timeline.json"), JsonUtility.ToJson(tl, true));
            m_HoldSize = false;
            Debug.Log($"[CubeVideo] tour: {f} frames ({t0:F1} s)");
        }
    }
}
