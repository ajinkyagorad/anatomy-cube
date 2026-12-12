using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// First-person store trailer and screenshots (owner, 3 Nov 2026: "generate a trailer ... like a natural movement, as if a
    /// person wearing [it] and it's natural head movement in space ... connect all kinds of features ... and screenshots").
    /// Editor only: -cubeStoreHead (cube_unity.sh store &lt;dir&gt; head).
    ///
    /// The app's own head camera (Camera.main) is moved along a standing person's head path, so everything that faces or
    /// follows the user - the hand menu, the close-up boxes, the step cards, the panels' tilt - does what it does in the
    /// headset. The head turns toward what it looks at on a critically damped spring (about 0.4 s, a real head turn), the eye
    /// sits 8 cm in front of and 7 cm above the neck's pivot (so turning and nodding move it, as they do), walking adds the
    /// step's bob and sway, and slow noise keeps it from ever being a tripod. Hands are never simulated: a simulated hand is a
    /// controller to the app and its model must not appear (VRC.Quest.Asset.6); the hand menu is put where a raised left hand
    /// holds it, with the app's own offset. The lens is the app's, at the size its triangle budget settles to.
    ///
    /// head/trailer/NN-name/00000.jpg: 1920 x 1080 at 30 fps (Store/AnatomyCube/tools/cut_head_trailer.py cuts them).
    /// head/screenshots/*.png: 2560 x 1440 stills taken on the same path.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        sealed class Head
        {
            public Vector3 Neck, NeckV, Hand, HandV;
            public float Yaw, Pitch, YawV, PitchV, Roll, Phase, Time;
            public Vector3 Eye; public Quaternion Rot;
        }

        const float HeadFps = 30f, EyeUp = 0.07f, EyeFwd = 0.08f, HeadFov = 62f;

        static void Spring(ref float x, ref float v, float to, float w, float dt) { float a = w * w * (to - x) - 2f * w * v; v += a * dt; x += v * dt; }
        static void Spring(ref Vector3 x, ref Vector3 v, Vector3 to, float w, float dt) { var a = w * w * (to - x) - 2f * w * v; v += a * dt; x += v * dt; }
        static float Noise(float t, float f, float seed) => (Mathf.PerlinNoise(seed, t * f) - 0.5f) * 2f;
        static float Smooth(float u) { u = Mathf.Clamp01(u); return u * u * (3f - 2f * u); }

        /// <summary>Piecewise smooth path through keys (time, value): eased between neighbours, held before the first and after the last.</summary>
        static Vector3 Keys(float t, params (float t, Vector3 v)[] k)
        {
            if (t <= k[0].t) return k[0].v;
            for (int i = 1; i < k.Length; i++)
                if (t <= k[i].t) return Vector3.Lerp(k[i - 1].v, k[i].v, Smooth((t - k[i - 1].t) / Mathf.Max(1e-4f, k[i].t - k[i - 1].t)));
            return k[k.Length - 1].v;
        }

        /// <summary>What the eye is on: the latest key at or before t (the head spring does the turning between them).</summary>
        static Vector3 LookAt(float t, params (float t, Func<Vector3> at)[] k)
        {
            var f = k[0].at;
            foreach (var x in k) if (t >= x.t) f = x.at;
            return f();
        }

        static bool Between(float t, params (float a, float b)[] spans) { foreach (var s in spans) if (t >= s.a && t < s.b) return true; return false; }

        /// <summary>One shot's plan, in the body's own frame (the user stands on its +Z side): where the feet are (x, z) and the
        /// eye height, what the eye is on, whether the left hand holds the menu up, and what the user changes when.</summary>
        sealed class HeadShot
        {
            public string Name; public float Secs = 7f;
            public Func<float, Vector3> Stand;          // (x, eye height above the floor, z), body frame
            public Func<float, Vector3> Look;           // world point
            public Func<float, bool> Menu = _ => false;
            public int MenuPage = HandLens;
            public Action<float, float> Act;            // (t before, t now): fire what falls between
            public float[] Stills = new float[0];
            public string[] StillNames = new string[0];
        }

        static bool Fired(float t0, float t1, float at) => t0 < at && t1 >= at;

        Vector3 BodyPt(float x, float y, float z) => BodyT.TransformPoint(new Vector3(x, y, z));
        float FloorWorld => BodyT.TransformPoint(m_BodyMin).y;

        Vector3 NeckFor(Vector3 stand)
        {
            var p = BodyT.TransformPoint(new Vector3(stand.x, 0f, stand.z));
            p.y = FloorWorld + stand.y - EyeUp;
            return p;
        }

        void HeadAim(Head h, Vector3 look, out float yaw, out float pitch)
        {
            var d = look - (h.Neck + Vector3.up * EyeUp);
            yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            pitch = -Mathf.Asin(Mathf.Clamp(d.y / Mathf.Max(1e-4f, d.magnitude), -1f, 1f)) * Mathf.Rad2Deg;
            while (yaw - h.Yaw > 180f) yaw -= 360f;
            while (yaw - h.Yaw < -180f) yaw += 360f;
        }

        void HeadSnap(Head h, HeadShot s)
        {
            h.Neck = NeckFor(s.Stand(0f)); h.NeckV = Vector3.zero; h.YawV = h.PitchV = 0f; h.Roll = 0f;
            HeadAim(h, s.Look(0f), out h.Yaw, out h.Pitch);
            h.Hand = h.Neck + Quaternion.Euler(0f, h.Yaw, 0f) * HandDown; h.HandV = Vector3.zero;
            HeadPose(h, 0f);
        }

        static readonly Vector3 HandUp = new Vector3(-0.13f, -0.27f, 0.50f), HandDown = new Vector3(-0.24f, -0.78f, 0.10f);

        /// <summary>Advance the head by dt toward the plan at time t.</summary>
        void HeadStep(Head h, HeadShot s, float t, float dt)
        {
            Vector3 stand = NeckFor(s.Stand(t)), look = s.Look(t);
            bool up = s.Menu(t);
            const int Sub = 4; float sdt = dt / Sub;
            for (int i = 0; i < Sub; i++)
            {
                Spring(ref h.Neck, ref h.NeckV, stand, 4.2f, sdt);
                HeadAim(h, look, out float yaw, out float pitch);
                Spring(ref h.Yaw, ref h.YawV, yaw, 7.5f, sdt);
                Spring(ref h.Pitch, ref h.PitchV, pitch, 7.5f, sdt);
                var hq = Quaternion.Euler(0f, h.Yaw, 0f);
                Spring(ref h.Hand, ref h.HandV, h.Neck + hq * (up ? HandUp : HandDown), 6.5f, sdt);
            }
            var hv = h.NeckV; hv.y = 0f; float speed = hv.magnitude;
            h.Phase += dt * speed / 0.7f * Mathf.PI;   // a step every 0.7 m
            // The head leans a little into a turn (roll against the yaw rate), never more than 3 degrees.
            h.Roll = Mathf.Lerp(h.Roll, Mathf.Clamp(-h.YawV * 0.02f, -3f, 3f), 0.15f);
            HeadPose(h, t);
        }

        void HeadPose(Head h, float t)
        {
            float walk = Mathf.Clamp01(h.NeckV.magnitude / 0.45f);
            float n = t;
            float yaw = h.Yaw + 0.55f * Noise(n, 0.31f, 3.1f) + 0.12f * Noise(n, 1.4f, 7.7f);
            float pitch = h.Pitch + 0.45f * Noise(n, 0.27f, 11.3f) + 0.10f * Noise(n, 1.2f, 2.9f);
            float roll = h.Roll + 0.35f * Noise(n, 0.22f, 5.3f) + 0.7f * walk * Mathf.Sin(h.Phase);
            h.Rot = Quaternion.Euler(pitch, yaw, roll);
            var side = Quaternion.Euler(0f, h.Yaw, 0f) * Vector3.right;
            Vector3 sway = new Vector3(0.004f * Noise(n, 0.2f, 13.7f), 0.003f * Noise(n, 0.25f, 17.1f), 0.004f * Noise(n, 0.18f, 19.9f))
                         + Vector3.up * (0.012f * walk * (Mathf.Abs(Mathf.Sin(h.Phase)) - 0.5f)) + side * (0.008f * walk * Mathf.Sin(h.Phase));
            h.Eye = h.Neck + sway + h.Rot * new Vector3(0f, EyeUp, EyeFwd);
        }

        IEnumerator HeadRun(Camera cam, string outDir)
        {
            string trDir = Path.Combine(outDir, "trailer"), shDir = Path.Combine(outDir, "screenshots");
            Directory.CreateDirectory(trDir); Directory.CreateDirectory(shDir);
            if (m_Menu != null) m_Menu.gameObject.SetActive(false);   // the hand menu is the UI (the big panel stays put away)
            if (m_Watch != null) m_Watch.gameObject.SetActive(false);
            if (m_HandMenu != null) m_HandMenu.gameObject.SetActive(false);
            m_HandPreview = true; m_VideoMode = false; LogoFloor = false;
            // Solid ivory bones (the GLASS BONES toggle off: glass bones wash out in a picture); otherwise the app's defaults: hollow see-through, boxes AUTO, pointers on, the sight line in glass.
            StoryZoomMode = 0; StorySeeLevel = 3; StoryPointers = true; TunnelMode = 1;
            var eyeT = Camera.main != null ? Camera.main.transform : null;
            // The rig's own controller rays and visuals stay where the (untracked) controllers rest - a stray line in the sky once
            // the head walks away from them. No hand or controller is shown in store media (VRC.Quest.Asset.6).
            var rig = FindAnyObjectByType<Unity.XR.CoreUtils.XROrigin>();
            if (rig != null)
                foreach (var r in rig.GetComponentsInChildren<Renderer>(true))
                    if (r.enabled && (eyeT == null || !r.transform.IsChildOf(eyeT))) { Debug.Log($"[CubeStore] head: rig renderer off: {r.name} ({r.GetType().Name})"); r.enabled = false; }
            var h = new Head();
            void Apply()
            {
                if (eyeT != null) eyeT.SetPositionAndRotation(h.Eye, h.Rot);
                cam.transform.SetPositionAndRotation(h.Eye, h.Rot);
            }
            // Stand where the app starts you: the body 0.9 m in front, then the shots move about it.
            if (eyeT != null) eyeT.SetPositionAndRotation(new Vector3(0f, FloorY() + 1.64f, 0f), Quaternion.identity);
            yield return null;
            if (eyeT != null) Debug.Log($"[CubeStore] head: Camera.main '{eyeT.name}' at {eyeT.position} after a frame (set 0,{FloorY() + 1.64f:F2},0)");
            yield return SetRoom(int.TryParse(Arg("-cubeHeadRoom"), out int headRoom) ? headRoom : DuskMode);   // 0.2.49 trailer: VOID (owner: "a dark background for all the trailer")
            RecenterBody(); StandOnFloor(); PlaceCubeNearBody();
            var faceL = BodyT.InverseTransformPoint(BodyPt(0f, 1.6f, 0.2f)); var skullL = new Vector3(0f, 1.6f, 0f);
            Debug.Log($"[CubeStore] head: body at {BodyT.position} fwd {BodyT.forward}, eye {(eyeT != null ? eyeT.position : Vector3.zero)} fwd {(eyeT != null ? eyeT.forward : Vector3.zero)}, eye in body {(eyeT != null ? BodyT.InverseTransformPoint(eyeT.position) : Vector3.zero)}, bounds {m_BodyMin}-{m_BodyMax}, centre {BodyCentre}");
            SetView(0); ApplyGlassBones(false); SetShape(Shape.Box); SetStyle(0); SetSegment(0);
            cam.fieldOfView = HeadFov; cam.nearClipPlane = 0.01f;
            var rtV = new RenderTexture(TrailerW, TrailerH, 24) { antiAliasing = 4 };
            var txV = new Texture2D(TrailerW, TrailerH, TextureFormat.RGB24, false);
            var rtS = new RenderTexture(ShotW, ShotH, 24) { antiAliasing = 4 };
            var txS = new Texture2D(ShotW, ShotH, TextureFormat.RGB24, false);
            void Grab(RenderTexture rt, Texture2D tex, string path, bool png)
            {
                m_NoticeUntil = 0f;
                cam.aspect = rt.width / (float)rt.height;
                cam.clearFlags = WorldMode == 1 || IsSkybox(WorldMode) ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                cam.backgroundColor = WorldMode == 2 ? new Color(0.58f, 0.57f, 0.56f) : StoreBack;
                cam.targetTexture = rt; cam.Render(); cam.targetTexture = null;
                var prev = RenderTexture.active; RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply(false);
                RenderTexture.active = prev;
                File.WriteAllBytes(path, png ? tex.EncodeToPNG() : tex.EncodeToJPG(93));
            }
            void PlaceMenu(HeadShot s)
            {
                if (m_HandMenu == null) return;
                var hq = Quaternion.Euler(0f, h.Yaw, 0f);
                float yDown = (h.Neck + hq * HandDown).y, yUp = (h.Neck + hq * HandUp).y;
                bool show = Mathf.InverseLerp(yDown, yUp, h.Hand.y) > 0.6f;
                if (m_HandMenu.gameObject.activeSelf != show) { m_HandMenu.gameObject.SetActive(show); if (show) SetHandPage(s.MenuPage); }
                if (!show) return;
                // As UpdateHandMenu: the page's glass 5 cm above the hand, facing the eye.
                float gh = (m_HandMenu.GlassHeight > 0f ? m_HandMenu.GlassHeight : HandH) * HandScale;
                var tremor = new Vector3(Noise(h.Time, 0.9f, 23.1f), Noise(h.Time, 0.8f, 29.3f), Noise(h.Time, 0.7f, 31.7f)) * 0.0025f;
                var p = h.Hand + tremor + Vector3.up * (0.05f + gh - HandH * HandScale * 0.5f);
                m_HandMenu.transform.SetPositionAndRotation(p, Quaternion.LookRotation(p - h.Eye, Vector3.up));
            }
            Vector3 MenuAt() => m_HandMenu != null && m_HandMenu.gameObject.activeSelf ? m_HandMenu.transform.position + Vector3.down * 0.03f : h.Neck + Quaternion.Euler(0f, h.Yaw, 0f) * HandUp + Vector3.up * 0.12f;
            Vector3 Lens() => m_Cube.position;
            Vector3 Box() => m_Viewer != null && StoryZoomed ? m_Viewer.position : StoryFocus();
            Vector3 Box3() => SubCubeShown ? SubCubeCentre : Box();

            if (HasArg("-cubeHeadProbe"))
            {
                foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                {
                    if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                    var sz = r.bounds.size;
                    if (r is LineRenderer || r is TrailRenderer || (sz.y > 0.8f && sz.x < 0.05f && sz.z < 0.05f))
                        Debug.Log($"[CubeStore] head probe renderer: {r.GetType().Name} '{r.name}' parent '{(r.transform.parent != null ? r.transform.parent.name : "-")}' bounds {r.bounds.center} size {sz}");
                }
                // Which side is the front: the app's own eye, and the store's Orbit "front" (yaw 0).
                cam.transform.SetPositionAndRotation(eyeT.position, Quaternion.LookRotation(BodyCentre + Vector3.up * 0.5f - eyeT.position));
                Grab(rtV, txV, Path.Combine(outDir, "probe-eye.jpg"), false);
                Orbit(cam, BodyCentre + Vector3.up * 0.5f, 1.2f, 0f, 0f); Grab(rtV, txV, Path.Combine(outDir, "probe-orbit0.jpg"), false);
                h.Neck = NeckFor(new Vector3(0f, 1.64f, 1.0f)); HeadAim(h, BodyCentre + Vector3.up * 0.5f, out h.Yaw, out h.Pitch); HeadPose(h, 0f);
                cam.transform.SetPositionAndRotation(h.Eye, h.Rot); Grab(rtV, txV, Path.Combine(outDir, "probe-head.jpg"), false);
                Debug.Log($"[CubeStore] head probe: eye {eyeT.position}, head {h.Eye} yaw {h.Yaw:F1} pitch {h.Pitch:F1}, orbit cam {cam.transform.position}");
            }
            int shotNo = 0;
            // Review runs: -cubeHeadStep 6 keeps every 6th frame; -cubeHeadOnly a,b renders only those shots.
            int step = Mathf.Max(1, int.TryParse(Arg("-cubeHeadStep"), out int st) ? st : 1);
            var only = string.IsNullOrEmpty(Arg("-cubeHeadOnly")) ? null : new HashSet<string>(Arg("-cubeHeadOnly").Split(','));
            IEnumerator Shoot(HeadShot s, Func<IEnumerator> before = null, float storyA = -1f, float storyB = -1f)
            {
                ++shotNo;
                if (only != null && !only.Contains(s.Name)) yield break;
                string d = Path.Combine(trDir, $"{shotNo:D2}-{s.Name}"); Directory.CreateDirectory(d);
                HeadSnap(h, s); Apply();
                Debug.Log($"[CubeStore] head shot {s.Name} start: body at {BodyT.position} fwd {BodyT.forward}, eye {h.Eye} in body {BodyT.InverseTransformPoint(h.Eye)}, look fwd {h.Rot * Vector3.forward}");
                for (int i = 0; i < 3; i++) { yield return null; Apply(); }
                if (before != null) yield return before();
                // Pre-roll 0.6 s so the springs start moving, not from rest.
                float period = m_StoryActive && m_Story.Current != null ? m_Story.Current.Period : 0f;
                int n = Mathf.RoundToInt(s.Secs * HeadFps), still = 0;
                float dt = 1f / HeadFps, prev = -1f;
                for (int f = -18; f < n; f++)
                {
                    float t = f * dt; h.Time = t;
                    s.Act?.Invoke(prev, t); prev = t;
                    if (storyA >= 0f && period > 0f) { m_Paused = true; SeekStory(period * Mathf.Lerp(storyA, storyB, Mathf.Clamp01(t / s.Secs))); }
                    HeadStep(h, s, Mathf.Max(0f, t), dt);
                    PlaceMenu(s);
                    Apply();
                    yield return null;
                    Apply(); PlaceMenu(s);
                    if (f < 0) continue;
                    if (f % step == 0) Grab(rtV, txV, Path.Combine(d, $"{f:D5}.jpg"), false);
                    while (still < s.Stills.Length && t + dt * 0.5f >= s.Stills[still])
                    {
                        Grab(rtS, txS, Path.Combine(shDir, $"{shotNo:D2}-{s.StillNames[still]}.png"), true);
                        cam.aspect = ShotW / (float)ShotH;
                        var vp = cam.WorldToViewportPoint(s.Look(t));
                        Debug.Log($"[CubeStore] head still {s.StillNames[still]}: look target at viewport ({vp.x:F2},{vp.y:F2}) depth {vp.z:F2}, yaw {h.Yaw:F1} pitch {h.Pitch:F1}, eye {h.Eye}, cam {cam.transform.position} fwd {cam.transform.forward}, lens {m_Size * 100f:F1} cm, budget used {BudgetUsed:P0}");
                        still++;
                    }
                }
                Debug.Log($"[CubeStore] head shot {s.Name}: {n} frames, lens {m_Size * 100f:F1} cm, budget used {BudgetUsed:P0}" +
                          (m_StoryActive ? $", sequence {m_StoryTris / 1000}k, zoomed {StoryZoomed} sub {SubCubeShown}" : ""));
            }
            IEnumerator Story(string id, float a, int zoom)
            {
                if (only != null && !only.Overlaps(new[] { id == "heartbeat" ? "heartbeat" : id == "kidney" ? "kidney" : id == "breathing" ? "night-breathing" : id == "seeing" ? "studio-seeing" : "studio-arm" })) yield break;
                StoryZoomMode = zoom;
                yield return PlayAt(id, a);
            }
            IEnumerator Room(int w) { if (WorldMode != w) { yield return SetRoom(w); for (int i = 0; i < 20; i++) yield return null; } }

            Vector3 shoulder = new Vector3(0.17f, 1.32f, 0.02f);

            // 1. Arriving: glancing round the gallery, then walking up to the body; the muscle lens at the shoulder.
            SetCats(B(Cat.Muscle)); LensAt(shoulder, 0.24f); yield return Settle("head arrive", 200);
            yield return Shoot(new HeadShot
            {
                Name = "arrive", Secs = 7f,
                Stand = t => Keys(t, (0f, new Vector3(0.6f, 1.64f, 2.0f)), (1.0f, new Vector3(0.58f, 1.64f, 1.95f)), (4.8f, new Vector3(0.2f, 1.64f, 1.05f)), (7f, new Vector3(0.16f, 1.63f, 0.98f))),
                Look = t => LookAt(t, (0f, () => BodyPt(-1.2f, 2.2f, -3f)), (1.1f, () => BodyPt(0f, 1.45f, 0f)), (3.6f, Lens)),
                Stills = new[] { 6.4f }, StillNames = new[] { "arrive" },
            });

            // 2. The hand menu: raise the left hand, choose NERVES + VESSELS, look back at the lens; then a SPHERE.
            yield return Shoot(new HeadShot
            {
                Name = "hand-menu", Secs = 8f,
                Stand = t => Keys(t, (0f, new Vector3(0.16f, 1.63f, 0.98f)), (8f, new Vector3(0.1f, 1.63f, 0.92f))),
                Look = t => LookAt(t, (0f, Lens), (0.7f, MenuAt), (2.0f, () => Vector3.Lerp(MenuAt(), Lens(), 0.55f)), (3.0f, Lens), (4.9f, MenuAt), (6.5f, Lens)),
                Menu = t => Between(t, (0.3f, 3.6f), (4.5f, 7.0f)),
                Act = (a, b) =>
                {
                    if (Fired(a, b, 1.7f)) { SetCats(B(Cat.Nerve, Cat.Artery, Cat.Vein)); LensAt(shoulder, 0.3f); }
                    if (Fired(a, b, 5.8f)) SetShape(Shape.Sphere);
                },
                Stills = new[] { 2.55f }, StillNames = new[] { "hand-menu" },
            });

            // 3. Carrying the lens down the arm: the head follows it, leaning in.
            SetShape(Shape.Box);
            yield return Shoot(new HeadShot
            {
                Name = "carry", Secs = 7f,
                Stand = t => Keys(t, (0f, new Vector3(0.12f, 1.63f, 0.92f)), (3.5f, new Vector3(0.3f, 1.56f, 0.8f)), (7f, new Vector3(0.42f, 1.46f, 0.74f))),
                Look = t => Lens(),
                Act = (a, b) => LensAt(Keys(Mathf.Max(0f, b), (0f, shoulder), (3.4f, new Vector3(0.235f, 1.1f, 0.03f)), (6.8f, new Vector3(0.27f, 0.86f, 0.04f))), 0.3f),
                Stills = new[] { 3.6f }, StillNames = new[] { "carry-arm" },
            });

            // 4. Crouching at the knee, every tissue; drawing styles flick past. The dark studio.
            yield return Room(DarkStudioMode);
            StoreTissue(); LensAt(new Vector3(0.09f, 0.45f, 0.02f), 0.3f); yield return Settle("head knee", 160);
            yield return Shoot(new HeadShot
            {
                Name = "knee", Secs = 7f,
                Stand = t => Keys(t, (0f, new Vector3(0.42f, 1.5f, 0.78f)), (2.2f, new Vector3(0.28f, 0.92f, 0.6f)), (7f, new Vector3(0.22f, 0.9f, 0.55f))),
                Look = t => LookAt(t, (0f, Lens)),
                Act = (a, b) =>
                {
                    if (Fired(a, b, 3.0f)) SetStyle(4);   // CEL
                    if (Fired(a, b, 4.0f)) SetStyle(1);   // X-RAY
                    if (Fired(a, b, 5.0f)) SetStyle(8);   // CONTOUR
                    if (Fired(a, b, 6.0f)) SetStyle(0);
                },
                Stills = new[] { 2.6f, 4.5f }, StillNames = new[] { "knee", "knee-xray" },
            });
            SetStyle(0);

            // 5. Walking round to the side in the void: bone and joints of the pelvis.
            yield return Room(VoidMode);
            SetCats(B(Cat.Bone, Cat.Cartilage, Cat.Ligament)); LensAt(new Vector3(0f, 0.98f, 0f), 0.3f); yield return Settle("head walk", 160);
            Vector3 Arc(float deg, float r, float eye) { float a = deg * Mathf.Deg2Rad; return new Vector3(Mathf.Sin(a) * r, eye, Mathf.Cos(a) * r); }
            yield return Shoot(new HeadShot
            {
                Name = "walk-around", Secs = 8f,
                Stand = t => Keys(t, (0f, Arc(18f, 1.05f, 1.62f)), (0.8f, Arc(20f, 1.05f, 1.62f)), (6.6f, Arc(105f, 1.0f, 1.62f)), (8f, Arc(110f, 0.98f, 1.62f))),
                Look = t => LookAt(t, (0f, Lens), (6.9f, () => BodyPt(0f, 1.55f, 0f))),
                Stills = new[] { 4.2f }, StillNames = new[] { "walk-pelvis" },
            });

            // 6. HOW IT WORKS: the menu's sequence list, then the heartbeat in the body and its close-up box.
            yield return Room(VoidMode);
            var heartStand = new Vector3(0.06f, 1.63f, 1.0f);
            yield return Shoot(new HeadShot
            {
                Name = "heartbeat", Secs = 8f, MenuPage = HandStories,
                Stand = t => Keys(t, (0f, heartStand), (8f, heartStand + new Vector3(-0.08f, 0f, -0.05f))),
                Look = t => LookAt(t, (0f, MenuAt), (1.6f, StoryFocus), (4.2f, Box), (6.6f, StoryFocus)),
                Menu = t => t < 1.9f,
                Stills = new[] { 5.0f }, StillNames = new[] { "heartbeat-box" },
            }, () => Story("heartbeat", 0.08f, 0), 0.08f, 0.4f);
            StopStory();

            // 7. KIDNEY (new in 0.2.40): both kidneys in the body, magnified in a box, and the closest box beside it.
            yield return Shoot(new HeadShot
            {
                Name = "kidney", Secs = 8f,
                Stand = t => Keys(t, (0f, new Vector3(0.02f, 1.63f, 1.0f)), (8f, new Vector3(-0.12f, 1.6f, 0.92f))),
                Look = t => LookAt(t, (0f, StoryFocus), (2.0f, Box), (4.4f, Box3), (6.7f, StoryFocus)),
                Stills = new[] { 3.4f }, StillNames = new[] { "kidney-boxes" },
            }, () => Story("kidney", 0.16f, 3), 0.16f, 0.4f);
            StopStory();

            // 8. Under the night sky: a look up, then breathing.
            yield return Room(NightSkyMode);
            yield return Shoot(new HeadShot
            {
                Name = "night-breathing", Secs = 8f,
                Stand = t => Keys(t, (0f, new Vector3(0.1f, 1.64f, 1.15f)), (8f, new Vector3(0.0f, 1.63f, 1.0f))),
                Look = t => LookAt(t, (0f, () => BodyPt(-0.8f, 4.2f, -2.5f)), (2.0f, StoryFocus), (5.2f, Box)),
                Stills = new[] { 4.4f }, StillNames = new[] { "night-breathing" },
            }, () => Story("breathing", 0.3f, 0), 0.3f, 0.6f);
            StopStory();

            // 9. The dark studio: SEEING - the eye, magnified twice.
            yield return Room(DarkStudioMode);
            yield return Shoot(new HeadShot
            {
                Name = "studio-seeing", Secs = 7f,
                Stand = t => Keys(t, (0f, new Vector3(-0.05f, 1.66f, 0.95f)), (7f, new Vector3(-0.15f, 1.66f, 0.9f))),
                Look = t => LookAt(t, (0f, StoryFocus), (1.8f, Box), (4.2f, Box3)),
                Stills = new[] { 5.4f }, StillNames = new[] { "studio-seeing" },
            }, () => Story("seeing", 0.2f, 3), 0.2f, 0.45f);
            StopStory();

            // 10. The dark studio: bending the elbow, seen from the arm's side.
            yield return Room(DarkStudioMode);
            yield return Shoot(new HeadShot
            {
                Name = "studio-arm", Secs = 7f,
                Stand = t => Keys(t, (0f, new Vector3(0.55f, 1.6f, 0.85f)), (7f, new Vector3(0.45f, 1.56f, 0.7f))),
                Look = t => StoryFocus(),
                Stills = new[] { 2.8f }, StillNames = new[] { "studio-arm" },
            }, () => Story("arm-move", 0.4f, 1), 0.4f, 0.75f);
            StopStory();

            // 11. Stepping back at dusk: the whole body, the lens at the shoulder.
            yield return Room(DuskMode);
            StoryZoomMode = 0; SetCats(B(Cat.Muscle)); LensAt(shoulder, 0.24f); yield return Settle("head outro", 160);
            yield return Shoot(new HeadShot
            {
                Name = "outro", Secs = 6f,
                Stand = t => Keys(t, (0f, new Vector3(0.15f, 1.63f, 1.0f)), (6f, new Vector3(0.05f, 1.64f, 2.1f))),
                Look = t => LookAt(t, (0f, Lens), (2.2f, () => BodyPt(0f, 1.0f, 0f))),
            });

            if (m_HandMenu != null) m_HandMenu.gameObject.SetActive(false);
            Debug.Log("[CubeStore] HEAD DONE");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#endif
        }
    }
}
