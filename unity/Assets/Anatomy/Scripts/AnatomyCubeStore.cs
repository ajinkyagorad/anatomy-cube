using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Store renders (round 7, owner: "generate the assets ... and the trailer: the camera moves quickly and
    /// gracefully across all sides and dimensions, not spending too much time on one ... morphing from one scene
    /// to another"). Editor only: -cubeStore &lt;dir&gt;.
    ///
    /// screenshots/: five 2560 x 1440 stills of the real app (its own panel and captions are in-experience UI,
    /// allowed by VRC.Quest.Asset.5; nothing is added). trailer/NN-name/: 1920 x 1080 frames at 30 fps for each
    /// scene, the camera always moving; Store/AnatomyCube/tools/make_trailer.py joins them with cross-dissolves,
    /// the logo cards and the music.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        // Round 11 (owner, items 42-43: "the screenshots show much bigger regions than the app really renders ... must be
        // HONEST"): the trailer shows the body as the app does (SKELETON view, glass bones, the default) with the lens at its
        // real size in it - not LENS ONLY close-ups, which hid the scale (round 10's look). No room, no logo floor.
        static readonly Color StoreBack = new Color(0.028f, 0.03f, 0.034f);
        IEnumerator StoreLook()
        {
            LogoFloor = false; ShowPlatform();
            yield return SetRoom(0);
            SetView(0); SetSkin(0); ApplyGlassBones(true);
        }

        const int ShotW = 2560, ShotH = 1440, TrailerW = 1920, TrailerH = 1080, TrailerFps = 30;

        IEnumerator StoreRun(string outDir)
        {
            while (!Ready || !m_IndexReady || m_Scenarios.Count == 0 || m_Tour == null) yield return null;
            for (int i = 0; i < 60; i++) yield return null;
            m_TourPending = false; if (TourActive) EndTour();
            if (m_Menu != null) m_Menu.SetPage(0);
            var hud = GameObject.Find("Perf HUD"); if (hud != null) hud.SetActive(false);   // the frame-rate readout is not the app's look
            var cam = new GameObject("Store camera").AddComponent<Camera>();
            cam.enabled = false; cam.nearClipPlane = 0.01f; cam.farClipPlane = 1000f; cam.fieldOfView = 50f;
            cam.clearFlags = CameraClearFlags.Skybox;
            // 4x MSAA, as the video export (8x rendered black under the headless software renderer).
            var big = new RenderTexture(ShotW, ShotH, 24) { antiAliasing = 4 };
            var mid = new RenderTexture(TrailerW, TrailerH, 24) { antiAliasing = 4 };
            var texBig = new Texture2D(ShotW, ShotH, TextureFormat.RGB24, false);
            var texMid = new Texture2D(TrailerW, TrailerH, TextureFormat.RGB24, false);
            void Grab(RenderTexture rt, Texture2D tex, string path, bool png)
            {
                m_NoticeUntil = 0f;   // no transient notices ("CUTS FILLED ...") across a store picture
                cam.clearFlags = WorldMode == 1 || IsSkybox(WorldMode) ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                cam.backgroundColor = WorldMode == 2 ? new Color(0.58f, 0.57f, 0.56f) : StoreBack;
                cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply(false);
                RenderTexture.active = prev;
                File.WriteAllBytes(path, png ? tex.EncodeToPNG() : tex.EncodeToJPG(94));
            }
            StoryZoomMode = 1; StorySeeLevel = 2; StoryPointers = true;
            ApplyGlassBones(false);   // solid ivory bones read far better in a picture than glass
            var eye = Camera.main != null ? Camera.main.transform : cam.transform;
            if (HasArg("-cubeStoreCover")) { yield return CoverRun(cam, outDir); yield break; }
            if (HasArg("-cubeStorePanel")) { yield return PanelRun(cam, outDir); yield break; }
            if (HasArg("-cubeStoreKeyart")) { yield return KeyartRun(cam, outDir); yield break; }
            if (HasArg("-cubeStoreCoverage")) { yield return CoverageRun(cam, outDir); yield break; }
            if (HasArg("-cubeStoreFeatures")) { yield return FeaturesRun(cam, Path.Combine(outDir, "features")); yield break; }
            if (HasArg("-cubeStoreShapes")) { yield return ShapesRun(cam, Path.Combine(outDir, "shapes")); yield break; }
            if (HasArg("-cubeStoreArt")) { yield return ArtRun(cam, outDir, Arg("-cubeStoreArt")); yield break; }
            if (HasArg("-cubeStoreHead")) { yield return HeadRun(cam, Path.Combine(outDir, "head")); yield break; }
            if (HasArg("-cubeStoreVitals")) { yield return VitalsRun(cam, Path.Combine(outDir, "vitals")); yield break; }
            string shots = Path.Combine(outDir, "screenshots"); Directory.CreateDirectory(shots);

            // ---- screenshots ----
            // 1. The muscle lens at the shoulder, the hand menu beside it (the app's own controls).
            yield return StoreLook();
            RecenterBody(); StandOnFloor(); PlaceCubeNearBody(); SetShape(Shape.Box); SetStyle(0); SetSegment(0);
            // Lens sizes are whatever the budget allows for the tissue chosen (measured, round 8: all tissue 5-6 cm,
            // organs 6-7, vessels 7-12, muscle 13-17, nerves 17-18, bone 16-23).
            // Hollow: filled muscle cuts read as a solid red block in a picture (round 8 review).
            // At the shoulder: deltoid, biceps and the rotator cuff read as muscles; at the chest the box cut the
            // pectoral into two flat slabs (round 8 review).
            SetCats(B(Cat.Muscle)); LensAt(new Vector3(0.17f, 1.32f, 0.02f), 0.24f); SetFilledCuts(false);
            yield return Settle("shot 1 muscle");
            if (m_Menu != null) m_Menu.gameObject.SetActive(false);
            m_VideoMode = true;   // no lens readout (its text label) in the lens pictures: clutter at picture size
            Orbit(cam, m_Cube.position, 0.42f, -24f, 8f);
            cam.transform.position -= cam.transform.right * 0.10f;   // the lens right of centre, the menu on the left (clear of it)
            if (m_HandMenu != null)
            {
                m_HandPreview = true; m_HandMenu.gameObject.SetActive(true); SetHandPage(HandLens);
                var ct = cam.transform;
                Vector3 at = ct.position + ct.forward * 0.36f - ct.right * 0.13f - ct.up * 0.005f;
                m_HandMenu.transform.SetPositionAndRotation(at, Quaternion.LookRotation(at - ct.position, ct.up) * Quaternion.Euler(0f, 14f, 0f));
                for (int i = 0; i < 20; i++) yield return null;
            }
            yield return null; Grab(big, texBig, Path.Combine(shots, "1-lens-menu.png"), true);
            SetFilledCuts(false);
            // The rest: the anatomy and its own in-app captions, no panel (and no frame-rate meter).
            if (m_Menu != null) m_Menu.gameObject.SetActive(false);
            if (m_HandMenu != null) m_HandMenu.gameObject.SetActive(false);
            if (m_Watch != null) m_Watch.gameObject.SetActive(false);
            m_HandPreview = true;
            // 2. HEARTBEAT, close, with its caption.
            m_VideoMode = false;
            StoryPointers = false;   // the pointer line ran out of frame from a far label
            // Early in the beat: the whole heart is live (at 0.42 only the two valves were, the rest faint glass).
            yield return PlayAt("heartbeat", 0.3f);   // mid-beat: the heart inside the glass lungs (the trailer's best frame)
            Orbit(cam, StoryFocus(), 0.3f, -5f, 6f);   // the heart filling the picture, the step card out of it
            yield return null; Grab(big, texBig, Path.Combine(shots, "2-heartbeat.png"), true);
            StopStory();
            m_VideoMode = true;
            // 3. Bone and joints of the pelvis and hip, the largest lens the budget allows.
            SetCats(B(Cat.Bone, Cat.Cartilage, Cat.Ligament)); SetStyle(0);
            LensAt(new Vector3(0f, 0.98f, 0.0f), 0.3f);
            yield return Settle("shot 3 bone");
            Orbit(cam, m_Cube.position, m_Size * 2.3f, -22f, 10f);   // the lens about half the picture's height
            yield return null; Grab(big, texBig, Path.Combine(shots, "3-bone-joints.png"), true);
            StoreTissue();
            // 4. Nerves, arteries and veins at the shoulder: the plexus and the axillary vessels (round 10: the chest
            // lens read as a red slab, nerves alone as a few loose threads).
            SetCats(B(Cat.Nerve, Cat.Artery, Cat.Vein)); SetStyle(0);
            LensAt(new Vector3(0.13f, 1.32f, 0.02f), 0.3f);
            yield return Settle("shot 4 nerves and vessels");
            Orbit(cam, m_Cube.position, m_Size * 2.3f, 28f, 8f);
            yield return null; Grab(big, texBig, Path.Combine(shots, "4-nerves-vessels.png"), true);
            // 5. Bending the elbow (WHAT HAPPENS): brain, nerve, blood and the arm muscles (the owner: "the arm muscle
            // thing is proper"). Replaces the filled slice, which read as a red slab.
            SetStyle(0); StoreTissue(); m_VideoMode = false;
            yield return PlayAt("arm-move", 0.55f);
            // Between the arm and its step card + caption (the caption ran off the right edge when aimed at the arm).
            var armAt = m_Steps != null ? Vector3.Lerp(StoryFocus(), m_Steps.transform.position, 0.7f) : StoryFocus();
            Orbit(cam, armAt, 1.55f, 8f, 6f);
            yield return null; Grab(big, texBig, Path.Combine(shots, "5-arm-move.png"), true);
            StopStory(); SetShape(Shape.Box);
            Debug.Log("[CubeStore] screenshots done");
#if UNITY_EDITOR
            if (HasArg("-cubeStoreShotsOnly")) { UnityEditor.EditorApplication.Exit(0); yield break; }
#endif

            // ---- trailer scenes (camera always moving, ~4 s each) ----
            string tr = Path.Combine(outDir, "trailer"); Directory.CreateDirectory(tr);
            m_VideoMode = true;   // the trailer carries no world captions (the cards and the pictures speak)
            if (m_Label != null) m_Label.gameObject.SetActive(false);
            if (m_Menu != null) m_Menu.gameObject.SetActive(false);
            if (m_HandMenu != null) m_HandMenu.gameObject.SetActive(false);
            if (m_Watch != null) m_Watch.gameObject.SetActive(false);
            m_HandPreview = true;
            int scene = 0;
            IEnumerator Scene(string name, float secs, Action<float> step)
            {
                string d = Path.Combine(tr, $"{++scene:D2}-{name}"); Directory.CreateDirectory(d);
                int n = Mathf.RoundToInt(secs * TrailerFps);
                for (int f = 0; f < n; f++)
                {
                    float u = f / (float)(n - 1);
                    step(u);
                    yield return null;
                    Grab(mid, texMid, Path.Combine(d, $"{f:D5}.jpg"), false);
                }
                Debug.Log($"[CubeStore] scene {name}: {n} frames");
            }
            float Ease(float u) => u * u * (3f - 2f * u);

            // A. The lens at the shoulder: a fast sweep from the side to the front, closing in (round 11: from the lens's own
            // side - with the body drawn, a sweep from the far side looked at the lens through the ribcage).
            yield return StoreLook();
            // The lens at the shoulder (at the chest it cut the pectoral into two flat red slabs).
            SetShape(Shape.Box); SetStyle(0); SetCats(B(Cat.Muscle)); LensAt(new Vector3(0.17f, 1.32f, 0.02f), 0.24f);
            yield return Settle("trailer reveal");
            // SIGHT LINE: CUT AWAY (the app's own setting) for the close lens scenes, so the ribs between the camera and
            // the lens do not hide it (round 8 review: the styles and tissues scenes were behind the ribcage).
            int tunnelWas = TunnelMode;
            yield return Scene("reveal", 4f, u => Orbit(cam, m_Cube.position, Mathf.Lerp(1.0f, LensDist(), Ease(u)), Mathf.Lerp(110f, -10f, Ease(u)), Mathf.Lerp(2f, 10f, u)));
            // B. The lens glides down the torso; the camera circles it closely.
            TunnelMode = 0;
            // B. A nerve lens glides across the shoulder: the brachial plexus fans out into the arm (yellow reads well;
            // a muscle lens down the chest was two red slabs).
            SetCats(B(Cat.Nerve, Cat.Cns, Cat.Sense)); LensAt(new Vector3(0.02f, 1.36f, 0f), 0.3f);
            yield return Settle("trailer glide");
            yield return Scene("lens-glide", 4.5f, u =>
            {
                LensAt(new Vector3(Mathf.Lerp(0.02f, 0.13f, Ease(u)), Mathf.Lerp(1.36f, 1.31f, u), 0f), 0.3f);
                Orbit(cam, m_Cube.position, LensDist(), Mathf.Lerp(30f, -5f, u), 8f);
            });
            // C. Styles flick past as the camera arcs (SOLID, GLASS, HOLOGRAM, X-RAY, CEL, SECTION).
            int[] styles = { 0, 4, 1, 8, 5, 11 };   // SOLID, CEL, X-RAY, CONTOUR, CLAY, INK on the hip joint
            SetCats(B(Cat.Bone, Cat.Cartilage, Cat.Ligament)); LensAt(new Vector3(0f, 0.98f, 0f), 0.3f);
            yield return Settle("trailer styles");
            yield return Scene("styles", 4.5f, u =>
            {
                int k = Mathf.Min(styles.Length - 1, (int)(u * styles.Length)); if (Style != styles[k]) SetStyle(styles[k]);
                Orbit(cam, m_Cube.position, LensDist(), Mathf.Lerp(-35f, 25f, u), Mathf.Lerp(14f, 6f, u));
            });
            SetStyle(0);
            // D. Tissues: bone, then vessels, then nerves, from below and behind.
            int[] cats = { B(Cat.Bone, Cat.Cartilage, Cat.Ligament), B(Cat.Artery, Cat.Vein, Cat.Heart), B(Cat.Nerve, Cat.Cns, Cat.Sense) };
            SetCats(cats[0]); LensAt(new Vector3(0.12f, 1.32f, 0.02f), 0.3f);
            yield return Settle("trailer tissues");
            yield return Scene("tissues", 4.5f, u =>
            {
                int k = Mathf.Min(2, (int)(u * 3)); if (TissueCats != cats[k]) SetCats(cats[k]);
                Orbit(cam, m_Cube.position, LensDist(), Mathf.Lerp(-20f, 25f, u), Mathf.Lerp(10f, 4f, u));
            });
            StoreTissue(); TunnelMode = tunnelWas;
            // E. HEARTBEAT, close.
            yield return PlayScene("heartbeat", 0.08f, 0.5f, 5f, (u, f) => Orbit(cam, f, Mathf.Lerp(0.75f, 0.45f, Ease(u)), Mathf.Lerp(-40f, 30f, u), 8f), Scene);
            // (ARM MUSCLE and SEEING read too faint at trailer size; left out.)
            // H. BREATHING, the lungs filling, slow push in.
            yield return PlayScene("breathing", 0.3f, 0.7f, 4f, (u, f) => Orbit(cam, f, Mathf.Lerp(0.95f, 0.7f, u), Mathf.Lerp(20f, -15f, u), 5f), Scene);
            // (The filled slice read as red outlines at trailer size: left out, round 8.)
            SetShape(Shape.Box);
            // J. The lens again, pulling back slowly into the dark.
            SetCats(B(Cat.Muscle)); LensAt(new Vector3(0.17f, 1.32f, 0.02f), 0.24f);
            yield return Settle("trailer outro");
            yield return Scene("outro", 4f, u => Orbit(cam, m_Cube.position, Mathf.Lerp(LensDist(), 1.3f, Ease(u)), Mathf.Lerp(-20f, 35f, u), Mathf.Lerp(8f, 14f, u)));
            Debug.Log("[CubeStore] DONE");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#endif
        }

        /// <summary>
        /// Cover sources (owner: "take the real image and make the cover out of it ... we don't want false
        /// anatomy"): the real figure on no background, each view rendered twice, on black and on white, so
        /// Store/AnatomyCube/tools/store_art.py can recover an exact matte (glass included) and lay the unaltered
        /// anatomy over a generated, anatomy-free backdrop. Terrace lighting, the room itself hidden.
        /// </summary>
        /// <summary>
        /// Key art for the covers, icon and tile. Round 10 (owner: "don't put a skeleton there ... it's anatomy cube ... better
        /// without any background"): the lens alone (VIEW: LENS ONLY) on plain near-black, large in the frame, so
        /// store_art.py only crops and sets the wordmark - no generated imagery, no altered anatomy, no room.
        /// keyart-wide (3200x1800): the lens right of centre (the wordmark sits in the left third). keyart-square (2400):
        /// the lens left of centre (the wordmark top right). icon-mark (1024): the lens centred.
        /// </summary>
        IEnumerator KeyartRun(Camera cam, string outDir)
        {
            string dir = Path.Combine(outDir, "keyart"); Directory.CreateDirectory(dir);
            if (m_Menu != null) m_Menu.gameObject.SetActive(false);
            if (m_HandMenu != null) m_HandMenu.gameObject.SetActive(false);
            if (m_Watch != null) m_Watch.gameObject.SetActive(false);
            if (m_Label != null) m_Label.gameObject.SetActive(false);
            m_HandPreview = true; StoryPointers = false; m_VideoMode = true;
            void Save(string name, int w, int h)
            {
                var rt = new RenderTexture(w, h, 24) { antiAliasing = 4 };
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply(false); RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
                cam.targetTexture = null; rt.Release(); Destroy(rt); Destroy(tex);
                Debug.Log($"[CubeStore] keyart {name} {w}x{h}");
            }
            yield return StoreLook();
            RecenterBody(); StandOnFloor();
            SetShape(Shape.Box); SetStyle(0); SetSegment(0);
            // The shoulder: arteries red, veins blue, nerves yellow (the plexus and the axillary vessels).
            SetCats(B(Cat.Nerve, Cat.Artery, Cat.Vein));
            LensAt(new Vector3(0.13f, 1.32f, 0.02f), 0.3f);
            yield return Settle("keyart lens", 240);
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = StoreBack; cam.fieldOfView = 30f;
            // Wide: the lens 35 % of the height (30 degrees: the view is 0.54 x the distance tall), at ~62 % across, so
            // the hero's centred 3000x900 band and the landscape's left-third wordmark both stay clear of it.
            // (A box seen three-quarter projects ~1.4x its face: 30 % nominal is ~42 % of the height on the picture.)
            float d = m_Size / (0.30f * 0.536f);
            Orbit(cam, m_Cube.position, d, -32f, 18f);
            float viewH = 0.536f * d;
            cam.transform.position -= cam.transform.right * (viewH * 16f / 9f * 0.10f);
            yield return null; Save("keyart-wide", 3200, 1800);
            // Square: 36 % nominal (~50 % on the picture), at (40 %, 42 %): the wordmark goes bottom right, and the
            // portrait crop's wordmark along the bottom clears it too.
            d = m_Size / (0.36f * 0.536f); viewH = 0.536f * d;
            Orbit(cam, m_Cube.position, d, -32f, 18f);
            cam.transform.position += cam.transform.right * (viewH * 0.10f) - cam.transform.up * (viewH * 0.08f);
            yield return null; Save("keyart-square", 2400, 2400);
            Orbit(cam, m_Cube.position, m_Size * 3.4f, -32f, 20f);
            yield return null; Save("icon-mark", 1024, 1024);
            m_VideoMode = false; SetView(0);
            Debug.Log("[CubeStore] KEYART DONE");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#endif
        }

        /// <summary>
        /// Round 11 (owner: "the screenshots and cover are misleading ... check what the app really covers (hands, chest,
        /// vessels) and list the limits"): how big the lens really settles for each tissue set at each body region, at the
        /// app's own frame budget (the headset's governor can lower it further when the frame rate drops). Writes
        /// coverage.csv: set, region, lens edge in cm, asked 40 cm. Also a picture of each region's ALL-tissue lens in the body.
        /// </summary>
        IEnumerator CoverageRun(Camera cam, string outDir)
        {
            Directory.CreateDirectory(outDir);
            if (m_Menu != null) m_Menu.gameObject.SetActive(false);
            if (m_HandMenu != null) m_HandMenu.gameObject.SetActive(false);
            m_HandPreview = true; m_VideoMode = true; LogoFloor = false;
            yield return SetRoom(0);
            RecenterBody(); StandOnFloor(); SetShape(Shape.Box); SetStyle(0); SetSegment(0); SetView(0); SetSkin(0);
            float handX = m_BodyMax.x - 0.05f;
            var regions = new (string name, Vector3 at)[]
            {
                ("head", new Vector3(0f, 1.6f, 0.02f)), ("shoulder", new Vector3(0.17f, 1.36f, 0.02f)), ("chest", new Vector3(0.03f, 1.24f, 0.04f)),
                ("abdomen", new Vector3(0f, 1.05f, 0.05f)), ("hand", new Vector3(handX, 0.8f, 0.02f)), ("knee", new Vector3(0.1f, 0.5f, 0.03f)),
            };
            var sets = new (string name, int cats)[]
            {
                ("ALL TISSUE", AllCats & ~B(Cat.Fascia, Cat.Fat)), ("BONE", FaceCats(0)), ("MUSCLE", FaceCats(1)), ("VESSELS", FaceCats(2)), ("NERVES", FaceCats(3)), ("ORGANS", FaceCats(4)),
            };
            var csv = new System.Text.StringBuilder("set,region,lens_cm,asked_cm,budget_k\n");
            foreach (var (sn, cats) in sets)
            {
                SetCats(cats);
                foreach (var (rn, at) in regions)
                {
                    LensAt(at, 0.4f);
                    yield return Settle($"coverage {sn} {rn}", 180);
                    csv.Append($"{sn},{rn},{m_Size * 100f:F1},40,{m_Governor.Budget / 1000}\n");
                    if (sn == "ALL TISSUE")
                    {
                        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = StoreBack; cam.fieldOfView = 40f;
                        Orbit(cam, BodyT.TransformPoint(at), 0.9f, -20f, 8f);
                        var rt = new RenderTexture(1280, 720, 24) { antiAliasing = 4 }; var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                        cam.targetTexture = rt; cam.Render(); var prev = RenderTexture.active; RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply(false); RenderTexture.active = prev; cam.targetTexture = null;
                        File.WriteAllBytes(Path.Combine(outDir, $"coverage-{rn}.jpg"), tex.EncodeToJPG(90)); rt.Release(); Destroy(rt); Destroy(tex);
                    }
                }
            }
            File.WriteAllText(Path.Combine(outDir, "coverage.csv"), csv.ToString());
            Debug.Log("[CubeStore] COVERAGE DONE\n" + csv);
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#endif
        }

        /// <summary>0.2.48 review (owner: "with the dodecahedron or octahedron I still see a cuboid silhouette"): each lens shape in
        /// the chest, glass skin on, from an angle, so the cut through the skin shows its outline.</summary>
        IEnumerator ShapesRun(Camera cam, string outDir)
        {
            Directory.CreateDirectory(outDir);
            if (m_Menu != null) m_Menu.gameObject.SetActive(false);
            if (m_HandMenu != null) m_HandMenu.gameObject.SetActive(false);
            m_HandPreview = true; m_VideoMode = true; LogoFloor = false;
            yield return SetRoom(0);
            RecenterBody(); StandOnFloor(); SetStyle(0); SetSegment(0); SetView(0); SetSkin(1);
            SetCats(FaceCats(0));
            foreach (var sh in new[] { Shape.Box, Shape.Octahedron, Shape.Dodecahedron, Shape.Sphere, Shape.Hexagon })
            {
                SetShape(sh); LensAt(new Vector3(0.05f, 1.25f, 0.04f), 0.3f);
                yield return Settle("shape " + sh, 120);
                foreach (var (yaw, tag) in new[] { (-25f, "a"), (35f, "b") })
                {
                    cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = StoreBack; cam.fieldOfView = 40f;
                    Orbit(cam, m_Cube.position, 0.95f, yaw, 12f);
                    var rt = new RenderTexture(1280, 720, 24) { antiAliasing = 4 }; var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                    cam.targetTexture = rt; cam.Render(); var prev = RenderTexture.active; RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply(false); RenderTexture.active = prev; cam.targetTexture = null;
                    File.WriteAllBytes(Path.Combine(outDir, $"shape-{sh.ToString().ToLowerInvariant()}-{tag}.jpg"), tex.EncodeToJPG(90)); rt.Release(); Destroy(rt); Destroy(tex);
                }
            }
            Debug.Log("[CubeStore] SHAPES DONE");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#endif
        }

        IEnumerator CoverRun(Camera cam, string outDir)
        {
            string dir = Path.Combine(outDir, "cover"); Directory.CreateDirectory(dir);
            if (m_Menu != null) m_Menu.gameObject.SetActive(false);
            if (m_HandMenu != null) m_HandMenu.gameObject.SetActive(false);
            if (m_Watch != null) m_Watch.gameObject.SetActive(false);
            if (m_Label != null) m_Label.gameObject.SetActive(false);
            m_HandPreview = true; StoryPointers = false;
            yield return SetRoom(GalleryMode);
            for (int k = 1; k < 3; k++) if (m_Worlds[k] != null) m_Worlds[k].SetActive(false);
            RenderSettings.skybox = null;
            cam.clearFlags = CameraClearFlags.SolidColor;
            RecenterBody(); StandOnFloor(); PlaceCubeNearBody(); SetShape(Shape.Box); SetStyle(0); SetSegment(0);

            void Matte(string name, int w, int h)
            {
                var rt = new RenderTexture(w, h, 24) { antiAliasing = 4 };
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                foreach (var (bg, tag) in new[] { (Color.black, "black"), (Color.white, "white") })
                {
                    cam.backgroundColor = bg; cam.targetTexture = rt; cam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply(false);
                    RenderTexture.active = prev;
                    File.WriteAllBytes(Path.Combine(dir, $"{name}-{tag}.png"), tex.EncodeToPNG());
                }
                cam.targetTexture = null; rt.Release(); Destroy(rt); Destroy(tex);
                Debug.Log($"[CubeStore] cover {name} {w}x{h}");
            }

            // The sequences are the honest showpiece: HEARTBEAT draws the whole heart at full resolution inside the glass
            // body, within the budget, exactly as on the headset. No zoom box, no captions (as the trailer).
            m_VideoMode = true; StoryZoomMode = 1; StorySeeLevel = 2; StoryPointers = false;
            yield return PlayAt("heartbeat", 0.42f);
            for (int i = 0; i < 90; i++) yield return null;
            Debug.Log($"[CubeStore] cover heartbeat: {m_StoryTris / 1000}k sequence + {m_ContextTris / 1000}k body, budget used {BudgetUsed:P0}");
            cam.fieldOfView = 26f;
            Orbit(cam, BodyCentre + Vector3.up * 0.02f, 4.3f, -24f, 4f);
            yield return null; Matte("full", 2000, 3000);
            cam.fieldOfView = 30f;
            Orbit(cam, StoryFocus() + Vector3.up * 0.1f, 1.25f, -22f, 6f);
            yield return null; Matte("torso", 2400, 2400);
            Orbit(cam, StoryFocus(), 0.42f, -18f, 6f);
            yield return null; Matte("heart", 1600, 1600);
            StopStory(); m_VideoMode = false;
            // The lens itself: muscle (what the budget allows: ~15 cm), not filled, upper body.
            SetCats(B(Cat.Muscle)); SetFilledCuts(false);
            LensAt(new Vector3(0.0f, 1.3f, 0.04f), 0.26f);
            yield return Settle("cover lens");
            cam.fieldOfView = 30f;
            Orbit(cam, m_Cube.position + Vector3.up * 0.08f, 1.25f, -22f, 6f);
            yield return null; Matte("lens", 2400, 2400);
            // The whole body, every tissue (VIEW: ALL MESHES), with the muscle lens in the chest.
            SetView(1); StoreTissue();
            for (int i = 0; i < 120; i++) yield return null;
            yield return Settle("cover all meshes");
            cam.fieldOfView = 26f;
            Orbit(cam, BodyCentre + Vector3.up * 0.02f, 4.3f, -24f, 4f);
            yield return null; Matte("all-full", 2000, 3000);
            cam.fieldOfView = 30f;
            Orbit(cam, BodyCentre + Vector3.up * 0.45f, 1.5f, -22f, 6f);
            yield return null; Matte("all-torso", 2400, 2400);
            SetView(0);
            Debug.Log("[CubeStore] COVER DONE");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#endif
        }

        /// <summary>Each panel page straight on, for UI design reviews (round 8): LENS, VIEW + BODY, WHAT HAPPENS (playing), About.</summary>
        IEnumerator PanelRun(Camera cam, string outDir)
        {
            string dir = Path.Combine(outDir, "panel"); Directory.CreateDirectory(dir);
            yield return SetRoom(GalleryMode);
            m_Body.position += BodyT.right * 4f;   // the body out of the picture: its glass skin dimmed the fly-out behind it
            var rt = new RenderTexture(1600, 2400, 24) { antiAliasing = 4 };
            var tex = new Texture2D(1600, 2400, TextureFormat.RGB24, false);
            var rtWide = new RenderTexture(3000, 2400, 24) { antiAliasing = 4 };
            var texWide = new Texture2D(3000, 2400, TextureFormat.RGB24, false);
            void Shot(string name, bool wide = false, float up = 0f)
            {
                var t = m_Menu.transform; var r = wide ? rtWide : rt; var x = wide ? texWide : tex;
                cam.fieldOfView = 50f; cam.clearFlags = CameraClearFlags.Skybox;
                // Wide: the panel and the fly-out beside it (to its right), centred between them. Up: the top of a tall page.
                var at = t.position + (wide ? t.right * (PanelW / 2 + 0.006f) : Vector3.zero) + t.up * up;
                cam.transform.position = at - t.forward * 0.78f; cam.transform.rotation = Quaternion.LookRotation(t.forward, t.up);
                cam.targetTexture = r; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = r;
                x.ReadPixels(new Rect(0, 0, r.width, r.height), 0, 0); x.Apply(false); RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), x.EncodeToPNG());
                cam.targetTexture = null;
            }
            foreach (var (page, name) in new[] { (0, "1-explore"), (1, "2-body"), (SettingsPage, "4-help"), (AboutPage, "5-about") })
            {
                m_Menu.SetPage(page);
                for (int i = 0; i < 30; i++) yield return null;
                Shot(name);
            }
            // Round 8: each fly-out sheet beside the EXPLORE face.
            m_Menu.SetPage(0);
            foreach (var (fly, name) in new[] { (FlyMore, "6-more"), (FlyLook, "7-look"), (FlyLens, "8-lens"), (FlyRoom, "9-room") })
            {
                OpenFly(fly);
                for (int i = 0; i < 40; i++) yield return null;
                if (fly == FlyRoom) { RefreshRoomThumbs(); for (int i = 0; i < 10; i++) yield return null; }
                Shot(name, true);
                OpenFly(fly);   // the same page again closes it
            }
            // Round 9: the hand menu's three tabs, where the panel stands (scaled up to the panel's size for the picture).
            if (m_HandMenu != null)
            {
                m_HandPreview = true; m_HandMenu.gameObject.SetActive(true);
                var hm = m_HandMenu.transform; var keep = (hm.position, hm.rotation, hm.localScale);
                hm.SetPositionAndRotation(m_Menu.transform.position - m_Menu.transform.forward * 0.01f, m_Menu.transform.rotation);
                hm.localScale = Vector3.one;
                m_Menu.gameObject.SetActive(false);
                foreach (var (tab, name) in new[] { (HandLens, "h1-explore"), (HandStories, "h3-how-it-works"), (HandDetail, "h4-more-tissue"), (HandHelp, "h5-help") })
                {
                    SetHandPage(tab);
                    for (int i = 0; i < 30; i++) yield return null;
                    Shot(name);
                    if (tab == HandHelp) Shot(name + "-top", false, 0.34f);   // 0.2.50: the header with the version
                }
                // 0.2.47: the DEVICES tab, idle and with a device running (its own controls, the BOXES control).
                SetHandPage(HandSensors); for (int i = 0; i < 30; i++) yield return null; Shot("h2-devices");
                int li = m_Scenarios.FindIndex(sc => sc.Id == "implant-link");
                if (li >= 0)
                {
                    StartStory(li); for (int i = 0; i < 60; i++) yield return null;
                    m_HandMenu.gameObject.SetActive(true); SetHandPage(HandSensors); for (int i = 0; i < 30; i++) yield return null;
                    Shot("h2-devices-running");
                    StopStory(); for (int i = 0; i < 10; i++) yield return null;
                }
                // Round 15: the LENS tab in every panel style.
                SetHandPage(HandLens);
                for (int k = 0; k < AnatomyCubeMenu.Themes.Length; k++)
                {
                    AnatomyCubeMenu.SetTheme(k); for (int i = 0; i < 10; i++) yield return null;
                    Shot("style-" + AnatomyCubeMenu.Themes[k].Name.ToLowerInvariant());
                }
                AnatomyCubeMenu.SetTheme(0);
                m_HandMenu.gameObject.SetActive(false);
                if (m_Watch != null)
                {
                    // The watch face, enlarged to the panel's size for the picture.
                    var wt = m_Watch.transform; var wk = (wt.position, wt.rotation, wt.localScale);
                    m_Watch.gameObject.SetActive(true);
                    wt.SetPositionAndRotation(m_Menu.transform.position, m_Menu.transform.rotation); wt.localScale = Vector3.one * 6f;
                    for (int i = 0; i < 20; i++) yield return null;
                    Shot("h0-wrist");
                    wt.SetPositionAndRotation(wk.position, wk.rotation); wt.localScale = wk.localScale; m_Watch.gameObject.SetActive(false);
                }
                m_Menu.gameObject.SetActive(true);
                hm.SetPositionAndRotation(keep.position, keep.rotation); hm.localScale = keep.localScale;
                m_HandPreview = false;
            }
            yield return PlayAt("heartbeat", 0.4f);
            m_Menu.SetPage(2);
            for (int i = 0; i < 30; i++) yield return null;
            Shot("3-what-happens");
            Debug.Log("[CubeStore] PANEL DONE");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#endif
        }

        /// <summary>Every tissue but fascia and fat: their thin sheets stack up at a cut face into speckle.</summary>
        void StoreTissue() => SetCats(AllCats & ~B(Cat.Fascia, Cat.Fat));

        void AxialSlice()
        {
            if (LensShape != Shape.Slice) { m_SliceAxis = 0; SetShape(Shape.Slice); }
            for (int i = 0; i < 3 && m_SliceAxis != 1; i++) SetShape(Shape.Slice);   // 1 = AXIAL
        }

        IEnumerator SetRoom(int w)
        {
            SetWorld(w);
            for (int i = 0; i < 1200 && (m_WorldLoading || m_SkyboxLoading || (w > 0 && !WorldReady)); i++) yield return null;
            for (int i = 0; i < 4; i++) yield return null;
        }

        /// <summary>
        /// Ask for a lens there, as a user would: the app's own triangle budget (300k, as on Quest 3) still decides
        /// how big it may really be (owner, round 8: the trailer's lens was far larger than the headset can draw).
        /// </summary>
        void LensAt(Vector3 body, float size)
        {
            m_HoldSize = false; RequestedSize = size; if (m_Size > size) m_Size = size;
            m_Cube.position = BodyT.TransformPoint(body);
        }

        /// <summary>Let the lens settle to the budget, then report what it came to.</summary>
        IEnumerator Settle(string what, int frames = 150)
        {
            for (int i = 0; i < frames; i++) yield return null;
            Debug.Log($"[CubeStore] {what}: lens {m_Size * 100f:F0} cm of {RequestedSize * 100f:F0} asked, budget used {BudgetUsed:P0}");
        }

        /// <summary>
        /// Camera distance that frames the lens as it really is: about 30 % of the picture's height at the trailer's 50 degrees,
        /// so the body around it shows its true scale (round 11; at 2.5 lens widths a 9 cm lens filled the frame).
        /// </summary>
        float LensDist(float max = 1.6f) => Mathf.Clamp(m_Size * 5.2f, 0.45f, max);

        /// <summary>The feet on the room's floor (y 0): the app hangs the body from the eye, and the store camera is not a standing person's eye.</summary>
        void StandOnFloor()
        {
            float y = BodyT.TransformPoint(m_BodyMin).y;
            m_Body.position -= Vector3.up * y;
        }

        static void Aim(Camera cam, Vector3 from, Vector3 at) { cam.transform.position = from; cam.transform.LookAt(at); }

        /// <summary>The camera at a distance from a point, turned by yaw (round the body's up) and pitch, from the body's front.</summary>
        void Orbit(Camera cam, Vector3 c, float dist, float yaw, float pitch)
        {
            Vector3 front = BodyT.forward, side = Vector3.Cross(Vector3.up, front);
            var d = Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(-pitch, side) * front;
            cam.transform.position = c + d * dist; cam.transform.LookAt(c);
        }

        Vector3 StoryFocus()
        {
            var lb = m_Story.LiveBounds(out bool any);
            return BodyT.TransformPoint(any ? lb.center : m_Story.ShownBounds().center);
        }

        IEnumerator PlayAt(string id, float frac)
        {
            int k = m_Scenarios.FindIndex(x => x.Id == id); if (k < 0) yield break;
            StartStory(k);
            for (int i = 0; i < 600 && m_VoiceLoading; i++) yield return null;
            for (int i = 0; i < 40; i++) yield return null;
            m_Paused = true; SeekStory(m_Story.Current.Period * frac);
            for (int i = 0; i < 6; i++) yield return null;
            // A sequence builds its meshes over many frames: a grab before that shows a few loose parts (round 8, the
            // heartbeat shot had two valves in empty space). Wait until every chunk is built and merged.
            for (int i = 0; i < 1200 && (m_StoryBuilt < m_StoryChunks.Count || (BatchSequences && !StoryGroupsReady)); i++) yield return null;
            for (int i = 0; i < 30; i++) yield return null;
            Debug.Log($"[CubeStore] {id} built: {m_StoryTris / 1000}k sequence + {m_ContextTris / 1000}k body, {StoryDraws} draws, budget used {BudgetUsed:P0}");
        }

        /// <summary>A sequence played from a to b (fractions of its length) over the scene, the camera following its focus.</summary>
        IEnumerator PlayScene(string id, float a, float b, float secs, Action<float, Vector3> cam,
                              Func<string, float, Action<float>, IEnumerator> scene)
        {
            yield return PlayAt(id, a);
            float period = m_Story.Current.Period;
            Vector3 focus = StoryFocus();
            yield return scene(id, secs, u =>
            {
                SeekStory(period * Mathf.Lerp(a, b, u)); m_Paused = true;
                focus = Vector3.Lerp(focus, StoryFocus(), 0.08f);
                cam(u, focus);
            });
            StopStory();
        }
    }
}
