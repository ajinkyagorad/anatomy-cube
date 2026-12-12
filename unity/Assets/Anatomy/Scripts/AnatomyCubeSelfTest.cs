using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Batch self-test: -cubeSelfTest &lt;outPrefix&gt; (DataPipeline/cube/cube_unity.sh shot).
    /// Cost at dense and sparse spots, the stability replay (selection never moves the body;
    /// grabs are 1:1 and jump-free), and four contact sheets: lens shapes and views, the 12
    /// styles and 4 colourings, and every phenomenon demo.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        /// <summary>Exact structure name (case-insensitive) to id, 0 if none.</summary>
        public int FindStructure(string name)
        {
            foreach (var kv in m_Names) if (string.Equals(kv.Value, name, StringComparison.OrdinalIgnoreCase)) return kv.Key;
            return 0;
        }

        public int SelfTestFailures { get; private set; }

        void Check(bool ok, string what)
        {
            if (!ok) SelfTestFailures++;
            Debug.Log($"[CubeSelfTest] {(ok ? "PASS" : "FAIL")} {what}");
        }

        IEnumerator SelfTest(string prefix)
        {
            while (!Ready) yield return null;
            // CELLULAR begin (0.3.0): the Krebs film's checks alone (-cubeCellularOnly); a failure is the exit code, so it can gate a build
            if (HasArg("-cubeCellularOnly"))
            {
                for (int i = 0; i < 60; i++) yield return null;
                if (HasArg("-cellModuleTest")) yield return CellModuleChecks(prefix);   // ADD-ON MODULES alone (AnatomyCubeCellularTest)
                else
                {
                yield return CellularChecks(prefix);
            if (!HasArg("-cellBudgetOnly")) yield return MechChecks(prefix);   // CELLULAR-MECH: the mechanism library's checks
                }
                Debug.Log($"[CubeSelfTest] DONE failures={SelfTestFailures}");
#if UNITY_EDITOR
                UnityEditor.EditorApplication.Exit(SelfTestFailures > 0 ? 3 : 0);
#endif
                yield break;
            }
            // CELLULAR end
            if (HasArg("-cubeSensorsOnly"))   // the SENSORS checks alone (0.2.42)
            {
                while (!m_IndexReady || m_Scenarios.Count == 0) yield return null;
                for (int i = 0; i < 60; i++) yield return null;
                yield return SensorChecks();
                yield return ImplantChecks();
                Debug.Log($"[CubeSelfTest] DONE failures={SelfTestFailures}");
#if UNITY_EDITOR
                UnityEditor.EditorApplication.Exit(0);
#endif
                yield break;
            }
            var cam = new GameObject("CubeTestCam").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.07f, 0.08f, 0.1f);
            cam.nearClipPlane = 0.02f; cam.fieldOfView = 40f;
            const int TW = 640, TH = 360;
            var rt = new RenderTexture(TW, TH, 24);
            cam.targetTexture = rt; cam.enabled = false;
            Texture2D Grab()
            {
                cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var tex = new Texture2D(TW, TH, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, TW, TH), 0, 0); tex.Apply(); RenderTexture.active = prev;
                return tex;
            }
            // Contact sheet: tiles in a 4-wide grid, one PNG.
            var tiles = new List<(string label, Texture2D tex)>();
            void Tile(string label) { tiles.Add((label, Grab())); }
            void Sheet(string name)
            {
                int cols = 4, rows = (tiles.Count + cols - 1) / cols;
                var sheet = new Texture2D(TW * cols, TH * rows, TextureFormat.RGB24, false);
                var fill = new Color32[TW * cols * TH * rows]; for (int i = 0; i < fill.Length; i++) fill[i] = new Color32(18, 20, 24, 255);
                sheet.SetPixels32(fill);
                for (int i = 0; i < tiles.Count; i++)
                {
                    int cx = i % cols, cy = rows - 1 - i / cols;
                    sheet.SetPixels(cx * TW, cy * TH, TW, TH, tiles[i].tex.GetPixels());
                    Destroy(tiles[i].tex);
                }
                sheet.Apply();
                File.WriteAllBytes($"{prefix}-{name}.png", sheet.EncodeToPNG());
                File.WriteAllText($"{prefix}-{name}.txt", string.Join("\n", tiles.ConvertAll(t => t.label)));
                Destroy(sheet); tiles.Clear();
            }
            // A single high-resolution close-up (panels, icons, the hand menu), antialiased.
            void Shot(string name, int w = 1600, int h = 1200)
            {
                var rt2 = new RenderTexture(w, h, 24) { antiAliasing = 4 };
                cam.targetTexture = rt2; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt2;
                var t = new Texture2D(w, h, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
                RenderTexture.active = prev; cam.targetTexture = rt;
                File.WriteAllBytes($"{prefix}-{name}.png", t.EncodeToPNG()); Destroy(t); rt2.Release();
            }
            void Frame(float sz, float dist = 2.6f)
            {
                cam.fieldOfView = 40f;
                cam.transform.position = m_Cube.position + BodyT.TransformDirection(new Vector3(-0.35f, 0.15f, 1f).normalized) * (sz * dist + 0.25f);
                cam.transform.LookAt(m_Cube.position);
            }
            Vector3 heart = new Vector3(-0.02f, 1.30f, 0.03f);

            // ---- round 3: the default view starts green or yellow, never red ----
            {
                RecenterBody(); PlaceCubeNearBody(); m_HoldSize = false; RequestedSize = 0.18f;
                for (int i = 0; i < 150; i++) yield return null;
                var (used, text, _) = MeterReading();
                Check(used < 1.0f && !text.Contains("RED"), $"startup view (lens on the chest, ALL TISSUE) settles out of red: {text}");
            }

            // ---- round 3: the ray passes through empty space; only real structures stop it ----
            {
                RecenterBody();
                var from = BodyT.TransformPoint(new Vector3(0.2f, 1.62f, 0.8f)); var to = BodyT.TransformPoint(new Vector3(0.2f, 1.62f, -0.5f));
                var beside = new Ray(from, (to - from).normalized);
                bool oldHit = BoundsRay(beside) < float.MaxValue, newHit = BodyRay(beside) < float.MaxValue;
                var f2 = BodyT.TransformPoint(new Vector3(0.10f, 0.70f, 0.9f)); var t2 = BodyT.TransformPoint(new Vector3(0.10f, 0.70f, 0f));
                float femur = BodyRay(new Ray(f2, (t2 - f2).normalized));
                Check(oldHit && !newHit && femur < float.MaxValue, $"no invisible box: a ray beside the head (inside the old bounds: {oldHit}) hits nothing ({!newHit}); a ray at the thigh hits bone at {femur:F2} m");
            }

            // ---- cost at dense and sparse spots ----
            var spots = new (string n, Vector3 c)[] { ("heart", heart), ("thigh", new Vector3(0.10f, 0.85f, 0.0f)), ("head", new Vector3(0f, 1.60f, 0.02f)) };
            foreach (var sp in spots)
                foreach (var sz in new[] { 0.10f, 0.20f })
                {
                    m_HoldSize = true;
                    m_Cube.position = BodyT.TransformPoint(sp.c); RequestedSize = sz; m_Size = sz;
                    for (int i = 0; i < 40; i++) yield return null;
                    m_Cube.localScale = Vector3.one * sz;
                    var sw = System.Diagnostics.Stopwatch.StartNew(); const int N = 20;
                    for (int i = 0; i < N; i++) DrawChunks();
                    Debug.Log($"[CubeSelfTest] {sp.n} {sz * 100:F0}cm: submitted tris {m_SubmittedTris} draws {m_Draws} cpu-pass {sw.Elapsed.TotalMilliseconds / N:F2} ms");
                }

            // ---- stability replay ----
            yield return StabilityReplay();

            // ---- sheet 1: shapes, views, spotlight ----
            m_HoldSize = true;
            void Put(Vector3 c, float sz) { m_Cube.position = BodyT.TransformPoint(c); m_Size = sz; RequestedSize = sz; m_Cube.localScale = Vector3.one * sz; }
            for (int k = 0; k < 8; k++)
            {
                if (k < 5) SetShape((Shape)k); else SetShape(Shape.Slice);
                Put(heart, k >= 5 ? 0.25f : 0.16f);
                for (int i = 0; i < 40; i++) yield return null;
                Frame(k >= 5 ? 0.5f : 0.16f, k >= 5 ? 2.0f : 2.6f); yield return null;
                Tile($"{ShapeName} {m_SubmittedTris / 1000}k tris"); Debug.Log($"[CubeSelfTest] shape {ShapeName}: {m_SubmittedTris} tris {m_Draws} draws");
            }
            Check(LensShape == Shape.Slice && m_SliceAxis == 2, "slice cycles coronal -> axial -> sagittal");
            SetShape(Shape.Box);
            // ALL MESHES: skeleton + glass skin outside, every tissue in the lens.
            SetView(1); Put(new Vector3(0.0f, 1.15f, 0.05f), 0.18f);
            m_HoldSize = false;   // the lens adapts to what the skin leaves, as on the headset
            for (int i = 0; i < 200; i++) yield return null;
            m_HoldSize = true;
            cam.fieldOfView = 55f; cam.transform.position = BodyT.TransformPoint(new Vector3(-0.45f, 1.2f, 1.5f)); cam.transform.LookAt(BodyT.TransformPoint(new Vector3(0f, 1.05f, 0f)));
            yield return null; Tile($"ALL MESHES ctx {m_ContextTris / 1000}k + lens {m_SubmittedTris / 1000}k");
            Check(View == 1 && Skin == 1 && !m_SkinShed && m_Lens == 0 && m_ContextTris + m_SubmittedTris <= m_Governor.Budget,
                $"ALL MESHES shows the skin (glass) and all tissue within budget: ref {m_ContextTris / 1000}k + lens {m_SubmittedTris / 1000}k <= {m_Governor.Budget / 1000}k");
            // The decimated whole-body model is internal only, not offered on the panel.
            SetView(3); for (int i = 0; i < 20; i++) yield return null;
            Check(m_ContextTris + LensReserve <= m_Governor.Budget, $"internal FULL LOD view fits the budget: {m_ContextTris / 1000}k");
            SetSkin(2); SetView(0); for (int i = 0; i < 10; i++) yield return null;
            Tile($"SKIN SOLID + skeleton, {m_ContextTris / 1000}k ref");
            SetSkin(0);
            SetGlassBones(true); for (int i = 0; i < 6; i++) yield return null; Tile("GLASS BONES"); SetGlassBones(false);
            SetSideMode(true); Put(new Vector3(0.0f, 1.3f, 0.03f), 0.3f); for (int i = 0; i < 20; i++) yield return null;
            cam.transform.position = BodyT.TransformPoint(new Vector3(0f, 1.3f, 1.3f)); cam.transform.LookAt(BodyT.TransformPoint(new Vector3(0f, 1.25f, 0f)));
            yield return null; Tile("SIDES L / R (left blue dots, right orange stripes)");
            SetSideMode(false);
            SetView(2); yield return null; Tile("LENS ONLY"); SetView(0);
            ToggleMute(); bool muted = Muted && m_Voice.mute; ToggleMute();
            Check(muted && !Muted, "SOUND ON / OFF button mutes and unmutes the narrator");
            // REMOTE: the region is drawn once, magnified in the viewer, the body is not cut.
            {
                SetRemote(false); Put(heart, 0.12f); for (int i = 0; i < 20; i++) yield return null;
                DrawChunks(); int localTris = m_SubmittedTris;
                SetRemote(true); for (int i = 0; i < 20; i++) yield return null;
                DrawChunks(); int remoteTris = m_SubmittedTris;
                var M = RemoteMatrix; float err = Vector3.Distance(M.MultiplyPoint3x4(m_Cube.position), ViewerPosition);
                cam.fieldOfView = 60f; cam.transform.position = (BodyCentre + ViewerPosition) * 0.5f + (Camera.main != null ? -Camera.main.transform.forward : Vector3.back) * 0.1f + BodyT.forward * 1.6f;
                cam.transform.LookAt((BodyT.TransformPoint(heart) + ViewerPosition) * 0.5f); yield return null;
                Tile($"REMOTE {RemoteMagnification:F1}x  {remoteTris / 1000}k tris (local {localTris / 1000}k)");
                Check(remoteTris == localTris && err < 1e-3f && RemoteMagnification > 3f,
                    $"remote viewer: same triangles drawn once ({remoteTris} vs local {localTris}), lens centre lands on the viewer ({err * 1000f:F2} mm), {RemoteMagnification:F1}x");
                SetRemote(false);
            }
            // Spotlight: a click on the femur from the front, then the lens-centre spotlight.
            {
                Put(new Vector3(0.3f, 1.3f, 0.6f), 0.12f);   // lens out of the way
                var from = BodyT.TransformPoint(new Vector3(0.10f, 0.70f, 0.9f));
                var to = BodyT.TransformPoint(new Vector3(0.10f, 0.70f, 0f));
                int id = PickStructure(new Ray(from, (to - from).normalized), out float hd);
                Check(id > 0 && StructureName(id).IndexOf("Femur", StringComparison.OrdinalIgnoreCase) >= 0, $"ray click picks the femur: '{StructureName(id)}' at {hd:F2} m");
                SetSpot(id);
                for (int i = 0; i < 30; i++) yield return null;
                cam.fieldOfView = 45f; cam.transform.position = BodyT.TransformPoint(new Vector3(-0.3f, 0.75f, 1.1f)); cam.transform.LookAt(BodyT.TransformPoint(new Vector3(0.1f, 0.65f, 0f)));
                yield return null; Tile("SPOTLIGHT " + StructureName(id));
                SetSpot(0);
                Put(heart, 0.12f); SetLens(0);
                bool found = ToggleSpotAtLens();
                Check(found && SpotId > 0, $"B spotlights the structure at the lens centre: '{StructureName(SpotId)}'");
                SetSpot(0);
            }
            // Panels face the eyes, top leaning back, at any viewer height (owner rule).
            {
                bool allOk = true; string info = "";
                foreach (float h in new[] { 1.2f, 1.6f, 1.9f })
                {
                    var eye = new Vector3(0f, h, 0f) + BodyT.forward * 1.5f;
                    PlaceMenuFor(eye, -BodyT.forward);
                    var mt0 = m_Menu.transform;
                    Vector3 toEye = (eye - mt0.position).normalized, front = -mt0.forward;
                    Vector3 flat = Vector3.ProjectOnPlane(toEye, Vector3.up).normalized;
                    float facing = Vector3.Dot(front, toEye), lean = Vector3.Dot(mt0.up, flat);
                    allOk &= facing > 0.99f && lean <= 0.001f;
                    info += $" {h:F1}m: facing {facing:F3}, top lean {(lean <= 0 ? "back" : "TOWARD")} ({lean:F3});";
                    cam.fieldOfView = 50f; cam.transform.position = eye; cam.transform.LookAt(mt0.position); yield return null;
                    Tile($"PANEL from eye height {h:F1} m");
                }
                Check(allOk, "panel faces the eyes with its top leaning back at every viewer height:" + info);
                PlaceMenu();
            }
            // Close-ups: the panel (button kinds, meter, speaker) and the hand grid.
            {
                var mt = m_Menu.transform;
                cam.fieldOfView = 40f; cam.transform.position = mt.position - mt.forward * 0.8f; cam.transform.rotation = Quaternion.LookRotation(mt.forward, Vector3.up);
                yield return null; Tile("PANEL page LENS");
                SetHandPage(HandStories); for (int i = 0; i < 3; i++) yield return null; Tile("PANEL tab HOW IT WORKS (player)");   // 0.2.63: the main panel carries the hand menu
                SetHandPage(HandLens); yield return null;
                m_Menu.SetPage(AboutPage); yield return null; Tile("PANEL page ABOUT / CREDITS / TERMS");
                m_Menu.SetPage(0);
                Debug.Log($"[CubeSelfTest] panel icons: {m_Menu.IconTriangles} triangles in one mesh per page");
            }

            // ---- round 4: icons, previews that follow, the hand menu, tooltips, the lens label ----
            {
                var mt = m_Menu.transform;
                float worst = float.MinValue;
                foreach (var nm in ShapeIcons)
                {
                    var v = new List<Vector3>(); var c = new List<Color>(); var ix = new List<int>();
                    AnatomyCubeIcons.Append(nm, new Vector3(0f, 0f, -0.009f), 0.024f, v, c, ix, AnatomyCubeMenu.PolyProvider);
                    foreach (var p in v) worst = Mathf.Max(worst, p.z);
                }
                Check(worst <= -0.0049f, $"shape icons lie wholly in front of the button glass: backmost point {worst * 1000f:F1} mm (glass at -3.0 mm)");
                // Every lens solid: each face plane passes through at least 3 of its vertices (the
                // dodecahedron's planes touched one each until round 4: clip and outline disagreed).
                string badPoly = "";
                for (int k = 0; k < 8; k++)
                {
                    if (k == 1) continue;
                    foreach (var pl in s_Polys[k].Planes)
                        for (int sg = -1; sg <= 1; sg += 2)
                        {
                            int on = 0; foreach (var v in s_Polys[k].Verts) if (Mathf.Abs(sg * Vector3.Dot(v, pl) - pl.w) < 1e-3f) on++;
                            if (on < 3) badPoly += $" poly{k}:{on}";
                        }
                }
                Check(badPoly == "", "every lens face plane lies on its solid's vertices (clip = outline)" + badPoly);
                SetStyle(4); SetSegment(2);
                Check(Mathf.Approximately(m_StyleSwatch[0].GetFloat("_SwatchSegment"), 2f) && Mathf.Approximately(m_SegmentSwatch[1].GetFloat("_SwatchStyle"), 4f),
                    "previews follow the choice: style swatches drawn with the current colouring, colour swatches with the current style");
                cam.fieldOfView = 34f; cam.transform.position = mt.position - mt.forward * 0.62f; cam.transform.rotation = Quaternion.LookRotation(mt.forward, Vector3.up);
                m_Menu.SetPage(0); yield return null; Shot("panel-lens-cel-leftright");
                SetStyle(0); SetSegment(0); yield return null; Shot("panel-lens");
                // The whole panel, and its top bar (round 4: the SOUND button stuck out of the glass).
                cam.fieldOfView = 50f; cam.transform.position = mt.position - mt.forward * 0.72f; yield return null; Shot("panel-full", 1000, 1300);
                cam.fieldOfView = 14f; cam.transform.position = mt.position - mt.forward * 0.62f + mt.up * 0.27f; yield return null; Shot("panel-top", 1600, 500);
                cam.fieldOfView = 34f; cam.transform.position = mt.position - mt.forward * 0.62f;
                float spinWorst = float.MinValue; int spins = 0;
                // Round 8: the shapes live in the LENS fly-out beside the panel.
                var panelButtons = new List<AnatomyCubeMenu.Button>(m_Menu.Buttons); panelButtons.AddRange(m_Detail.Buttons);
                foreach (var b in panelButtons)
                    if (b.Spin != null)
                    {
                        spins++; float r = 0f; foreach (var p in b.Spin.GetComponent<MeshFilter>().sharedMesh.vertices) r = Mathf.Max(r, p.magnitude);
                        spinWorst = Mathf.Max(spinWorst, b.Spin.localPosition.z + r);
                    }
                Check(spins == 6 && spinWorst <= -0.0044f, $"the 6 lens-shape icons are whole 3D solids, clear of the glass at any turn (deepest {spinWorst * 1000f:F1} mm, glass -3.0 mm)");
                SetHandPage(HandStories); for (int i = 0; i < 3; i++) yield return null; Shot("panel-view");   // (0.2.63: the main panel's HOW IT WORKS tab)
                SetHandPage(HandLens); m_Menu.SetPage(0);
                SetLabel();
                Check(!m_Label.text.Contains("budget") && !m_Label.text.Contains(" cm"), "the lens label carries no size / budget text: " + m_Label.text.Replace("\n", " / "));
                // Every button says what it does.
                int untipped = 0; var names = new List<string>();
                foreach (var b in panelButtons) if (b.Kind != AnatomyCubeMenu.Kind.Slider && string.IsNullOrEmpty(b.Tip)) { untipped++; names.Add(b.Text); }
                foreach (var b in m_HandMenu.Buttons) if (string.IsNullOrEmpty(b.Tip)) { untipped++; names.Add("hand " + b.Text); }
                Check(untipped == 0, $"every button has a tooltip ({m_Menu.Buttons.Count} panel, {m_HandMenu.Buttons.Count} hand){(untipped > 0 ? ": missing " + string.Join(", ", names) : "")}");
                // The hand menu: the same lens controls, and they work.
                m_HandPreview = true; m_HandMenu.gameObject.SetActive(true);
                var ht = m_HandMenu.transform; ht.position = mt.position + mt.right * 0.32f; ht.rotation = mt.rotation;
                AnatomyCubeMenu.Button clay = null, glassB = null; int choices = 0;
                foreach (var b in m_HandMenu.Buttons) { if (b.Kind == AnatomyCubeMenu.Kind.Choice && b.Page == HandLens) choices++; if (b.Page == HandLens && b.Tip != null && b.Tip.StartsWith("CLAY: ")) clay = b; if (b.Page == HandLens && b.Tip != null && b.Tip.StartsWith("GLASS: ")) glassB = b; }   // round 14: style bubbles carry no text
                clay?.Click();
                Check(choices == 42 && Style == 5, $"hand menu EXPLORE holds shape, style, colour, tissue groups, cuts and the body's views and skins ({choices} choices) and a hand button sets the style ({StyleNames[Style]})");
                SetStyle(0);
                cam.fieldOfView = 30f; cam.transform.position = ht.position - ht.forward * 0.42f; cam.transform.rotation = Quaternion.LookRotation(ht.forward, Vector3.up);
                yield return null; Shot("hand-menu", 1200, 1200);
                // Tooltip: nothing before 2 s, the tip after.
                var tray = new Ray(ht.position - ht.forward * 0.4f, ht.forward);
                var hc = new HandCtl { Hover = glassB, TipButton = glassB, HoverSince = Time.unscaledTime - 1f };
                UpdateTooltip(hc, tray, 0.4f); bool early = ShownTip.Length > 0;
                hc.HoverSince = Time.unscaledTime - TipDelay - 0.1f;
                UpdateTooltip(hc, tray, 0.4f);
                Check(!early && glassB != null && ShownTip == glassB.Tip, $"hover 2 s shows what the button does along the ray: '{ShownTip}'");
                int before = UiSounds; UiFeedback(false, ht.position, hc); UiFeedback(true, ht.position, hc);
                Check(UiSounds == before + 2 && m_HoverClip.length < 0.05f && m_ClickClip.length < 0.1f, $"hover tick ({m_HoverClip.length * 1000f:F0} ms) and click ({m_ClickClip.length * 1000f:F0} ms) sounds play");
                ShowTip(glassB.Tip, ht.position + ht.up * 0.02f, ht.forward);
                yield return null; Shot("tooltip", 1200, 1200);
                hc.Hover = null; UpdateTooltip(hc, tray, 0.4f);
                m_HandPreview = false; m_HandMenu.gameObject.SetActive(false);
            }
            Sheet("shapes");

            // ---- sheet 2: styles and colourings ----
            Put(heart, 0.14f);
            for (int s = 0; s < StyleNames.Length; s++)
            {
                SetStyle(s); for (int i = 0; i < 6; i++) yield return null;
                Frame(0.14f); yield return null; Tile("STYLE " + StyleNames[EffectiveStyle]);
            }
            SetStyle(0);
            for (int g = 0; g < SegmentNames.Length; g++)
            {
                SetSegment(g); for (int i = 0; i < 6; i++) yield return null;
                Frame(0.14f); yield return null; Tile("COLOUR " + SegmentNames[g]);
            }
            SetSegment(0);
            Check(m_ShapeStyle[(int)Shape.Box] == 0, "style is remembered per shape");
            // ---- round 4: FILLED CUTS ----
            {
                SetShape(Shape.Box); Put(heart, 0.14f);
                SetFilledCuts(false); for (int i = 0; i < 6; i++) yield return null;
                Frame(0.14f); yield return null; Tile("CUTS HOLLOW"); Shot("cuts-hollow", 1200, 900);
                SetFilledCuts(true); yield return null; yield return null;
                for (int i = 0; i < 600 && !CapsReady; i++) yield return null;
                Frame(0.14f); yield return null; Tile($"CUTS FILLED {CapLoops} sections"); Shot("cuts-filled", 1200, 900);
                Check(CapsReady && CapLoops >= 10 && CapTriangles > 0,
                    $"FILLED CUTS at the heart: {CapLoops} closed sections filled, {CapOpenChains} open chains left hollow, {CapTriangles} triangles, {CapMs:F0} ms on a worker thread");
                SetShape(Shape.Slice); SetShape(Shape.Slice);   // axial
                Put(new Vector3(0.10f, 0.75f, 0.0f), 0.25f);
                yield return null; yield return null;
                for (int i = 0; i < 600 && !CapsReady; i++) yield return null;
                cam.fieldOfView = 40f; cam.transform.position = BodyT.TransformPoint(new Vector3(0.10f, 1.10f, 0.22f)); cam.transform.LookAt(BodyT.TransformPoint(new Vector3(0.10f, 0.75f, 0f)));
                yield return null; Tile($"AXIAL SLICE FILLED (thigh) {CapLoops} sections"); Shot("slice-filled", 1200, 900);
                Check(CapsReady && CapLoops >= 3, $"FILLED axial slice through the thigh: {CapLoops} sections ({CapMs:F0} ms)");
                SetFilledCuts(false); for (int i = 0; i < 4; i++) yield return null; Shot("slice-hollow", 1200, 900);
                SetFilledCuts(false); SetShape(Shape.Box);
            }
            Sheet("styles");

            // ---- sheet 3: phenomena ----
            while (!m_IndexReady || m_Scenarios.Count == 0) yield return null;
            for (int k = 0; k < m_Scenarios.Count; k++)
            {
                RunScenario(m_Scenarios[k]);
                for (int i = 0; i < 600 && m_VoiceLoading; i++) yield return null;
                var run = m_Story.Current;
                float at = run.Period * 0.45f;
                if (m_Scenarios[k].Id == "seeing" || m_Scenarios[k].Id == "hearing") at = run.Beats[0].Start + 0.6f;   // the stimulus
                SeekStory(at);
                for (int i = 0; i < 40; i++) yield return null;
                var bb = m_Story.ShownBounds();
                var centre = BodyT.TransformPoint(bb.center);
                float extent = Mathf.Max(bb.size.y, Mathf.Max(bb.size.x, bb.size.z));
                cam.fieldOfView = 40f;
                cam.transform.position = centre + BodyT.TransformDirection(new Vector3(-0.25f, 0.1f, 1f).normalized) * (extent * 1.6f + 0.25f);
                cam.transform.LookAt(centre);
                yield return null;
                int clips = 0; if (m_Clips != null) foreach (var c in m_Clips) if (c != null) clips++;
                int said = 0; foreach (var b in run.Beats) if (!string.IsNullOrEmpty(b.Say)) said++;
                Debug.Log($"[CubeSelfTest] demo {m_Scenarios[k].Name}: {m_Story.Ids.Count} structures, {m_SubmittedTris} tris, {m_Draws} draws, " +
                          $"period {run.Period:F1} s, {clips}/{said} clips, {m_Story.StepCount} steps, caption '{m_Story.Caption}'" +
                          (m_Story.Missing.Count > 0 ? $", unmatched {string.Join(" | ", m_Story.Missing)}" : ""));
                Check(m_Story.Missing.Count == 0, $"demo {m_Scenarios[k].Name} resolves every structure");
                Check(clips == said, $"demo {m_Scenarios[k].Name} has a voice clip for every sentence ({clips}/{said})");
                Check(m_SubmittedTris <= 350000 && m_StoryBuilt == m_StoryChunks.Count && (m_SubmittedTris + m_ContextTris <= m_Governor.Budget || m_RefShed),
                    $"demo {m_Scenarios[k].Name} draws only its own triangles at full resolution: {m_SubmittedTris / 1000}k + reference {m_ContextTris / 1000}k{(m_RefShed ? " (glass skeleton paused)" : "")} vs budget {m_Governor.Budget / 1000}k");
                Check(NarrationInSync(run), $"demo {m_Scenarios[k].Name} narration: every sentence ends before the next narrated step");
                Tile(m_Scenarios[k].Name + (m_Scenarios[k].Category == "condition" ? " (condition)" : ""));
                StopStory();
            }
            Sheet("demos");
            yield return SensorChecks();   // SENSORS (0.2.42): each instrument measures what it should
            yield return ImplantChecks();  // IMPLANTS (0.2.44)

            // ---- the player: ends, steps, speed, and lens buttons stop a sequence ----
            {
                int touch = m_Scenarios.FindIndex(x => x.Id == "touch");
                StartStory(touch);
                for (int i = 0; i < 600 && m_VoiceLoading; i++) yield return null;
                SeekStory(m_Story.Current.Period - 0.05f);
                for (int i = 0; i < 30; i++) yield return null;
                Check(m_StoryActive && m_Story.Ended && Mathf.Approximately(m_Story.Clock, m_Story.Current.Period), $"a sequence ENDS (no loop): clock {m_Story.Clock:F2} of {m_Story.Current.Period:F2}, ended {m_Story.Ended}");
                Replay(); yield return null;
                NextStep(); int s1 = m_Story.StepAt(m_Story.Clock); NextStep(); int s2 = m_Story.StepAt(m_Story.Clock); PrevStep(); int s3 = m_Story.StepAt(m_Story.Clock);
                Check(s1 == 0 + 1 - 0 && s2 == s1 + 1 && s3 == s1, $"next / next / previous step: {s1}, {s2}, {s3}");
                SeekFraction(0.5f); Check(Mathf.Abs(StoryFraction - 0.5f) < 0.01f, $"timeline seek to half: {StoryFraction:F3}");
                // Speed: the 2x clips are exactly half as long as the 1x ones.
                var b0 = m_Story.StepBeat(0);
                float len1 = b0.VoiceLength;
                SetSpeed(SpeedIndex(2f));
                for (int i = 0; i < 600 && m_VoiceLoading; i++) yield return null;
                var c2 = ClipFor(b0);
                Check(c2 != null && Mathf.Abs(c2.length - len1 / 2f) < 0.04f * len1 + 0.05f, $"2x narration is time-stretched exactly: {c2?.length:F2} s vs 1x {len1:F2} s");
                // Sides: the right fingertip lights right-side nerves, the LEFT cortex.
                int bad = 0, nerves = 0, cortex = 0;
                for (int b = 0; b < m_Story.Current.Beats.Length; b++)
                    foreach (int id in m_Story.BeatIds(b))
                    {
                        string n = StructureName(id);
                        if (n.Contains("median nerve") || n.Contains("digital branches")) { nerves++; if (m_Story.SideOfId(id) != 2) bad++; }
                        if (n.StartsWith("Postcentral gyrus") || n.StartsWith("Thalamus")) { cortex++; if (m_Story.SideOfId(id) != 1) bad++; }
                    }
                Check(bad == 0 && nerves > 0 && cortex > 0, $"touch sides: {nerves} right-side nerves, {cortex} LEFT thalamus/cortex, {bad} wrong");
                SetSpeed(SpeedIndex(1f));
                SetShape(Shape.Sphere);
                Check(!m_StoryActive && LensShape == Shape.Sphere, "a lens button during a sequence stops it and takes effect");
                SetShape(Shape.Box);
            }

            // ---- localised highlight: only the region lights ----
            {
                int gyrus = FindStructure("Postcentral gyrus.l");
                var p = RegionPoint(gyrus, 1, 0.45f);
                float part = RegionFraction(gyrus, new Vector4(p.x, p.y, p.z, 0.012f), 0.005f);
                float whole = RegionFraction(gyrus, new Vector4(p.x, p.y, p.z, 5f), 0.01f);
                Check(gyrus > 0 && part > 0.01f && part < 0.35f && whole > 0.99f, $"region highlight on the left postcentral gyrus lights {part * 100f:F1}% of its vertices (whole structure {whole * 100f:F0}%)");
            }

            // ---- AI example sequences (the capability manifest's examples) ----
            {
                string dir = Path.Combine(Application.streamingAssetsPath, "anatomy-cube", "ai-examples");
                var api0 = new AnatomyCubeActivation(this);
                int n = 0;
                if (Directory.Exists(dir))
                    foreach (var f in Directory.GetFiles(dir, "*.json"))
                    {
                        bool ok = api0.Run(File.ReadAllText(f), out string msg);
                        for (int i = 0; i < 30; i++) yield return null;
                        Check(ok && m_Story.Missing.Count == 0 && m_Story.StepCount >= 3, $"AI example {Path.GetFileName(f)} plays: {msg}");
                        StopStory(); n++;
                    }
                Check(n >= 3, $"{n} AI example sequences shipped and played");
                Check(!AiEnabled, "AI ANSWERS is off by default");
            }

            // ---- activation API ----
            {
                var api = new AnatomyCubeActivation(this);
                bool okFx = api.Run("{\"schema\":\"anatomy-sequence/1\",\"id\":\"fx\",\"name\":\"FX\",\"period\":3,\"steps\":[{\"at\":0,\"for\":1,\"match\":[\"Heart\"],\"effect\":\"teleport\",\"say\":\"One.\"},{\"at\":1,\"for\":1,\"match\":[\"Heart\"],\"say\":\"Two.\"},{\"at\":2,\"for\":1,\"match\":[\"Heart\"],\"say\":\"Three.\"}]}", out string fxMsg);
                Check(okFx && api.LastWarnings.Length == 1, "an unknown effect is skipped with a warning, not an error: " + string.Join("; ", api.LastWarnings));
                StopStory();
                bool ok = api.Run("{\"schema\":\"anatomy-activation/1\",\"id\":\"api-test\",\"name\":\"API TEST\",\"period\":3," +
                                  "\"steps\":[{\"at\":0,\"for\":1,\"match\":[\"Heart\",\"~left ventricle\"],\"color\":\"blood\",\"squeeze\":0.08,\"say\":\"The heart contracts.\"}," +
                                  "{\"at\":1,\"for\":1,\"match\":[\"Ascending aorta\"],\"color\":\"blood\",\"pulse\":true,\"say\":\"Blood leaves.\"}," +
                                  "{\"at\":2,\"for\":1,\"match\":[\"No such structure\"],\"color\":\"white\",\"say\":\"Unknown.\"}]}", out string msg);
                Check(ok && msg.Contains("No such structure"), "activation API runs a script and reports unmatched names: " + msg);
                Check(api.Run("{\"schema\":\"anatomy-activation/1\",\"command\":\"style\",\"value\":\"x-ray\"}", out msg) && Style == 1, "activation API command: " + msg);
                api.Run("{\"schema\":\"anatomy-activation/1\",\"command\":\"stop\"}", out _);
                SetStyle(0);
            }

            // ---- round 4: ASK AI (Claude asked directly; the harness path still works) ----
            {
                Check(!AiEnabled, "AI ANSWERS still off before anything is asked");
                AnatomyCubeSpeech.Simulate("what happens when I touch", false); PollAsk(0.016f);
                bool live = Question == "what happens when I touch";
                AnatomyCubeSpeech.Simulate("what happens when I touch something hot", true); PollAsk(0.016f);
                Check(live && Question == "what happens when I touch something hot", "speech: the words appear in the question box while you speak, then the final text");
                m_ApiKey = "";
                Check(SendQuestion(Question) == null && ClaudeLine().Contains("not connected"), "without a Claude key (or a harness) SEND says to connect Claude: " + ClaudeLine());
                // The request the headset sends: the harness's prompt, candidates, the schema, the right model and version.
                yield return LoadAiFiles();
                string body = ClaudeRequestBody(Question);
                var parsed = MiniJson.Parse(body) as Dictionary<string, object>;
                Check(parsed != null && (string)parsed["model"] == ClaudeModel && body.Contains("\"json_schema\"") && body.Contains("Postcentral gyrus") && body.Contains("cache_control") && m_AiPrompt.Length > 5000,
                    $"Claude request: valid JSON, {ClaudeModel}, structured output, candidates include the postcentral gyrus, cached system prompt ({body.Length / 1024} KB)");
                // A canned API response (thinking block first, then the sequence as text) plays.
                string dir = Path.Combine(Application.streamingAssetsPath, "anatomy-cube", "ai-examples");
                string ex = Directory.Exists(dir) ? File.ReadAllText(Directory.GetFiles(dir, "*.json")[0]) : "{}";
                string canned = "{\"id\":\"msg_1\",\"type\":\"message\",\"content\":[{\"type\":\"thinking\",\"thinking\":\"...\"},{\"type\":\"text\",\"text\":" + J(ex) +
                                "}],\"stop_reason\":\"end_turn\",\"usage\":{\"input_tokens\":1200,\"cache_read_input_tokens\":5000,\"output_tokens\":1800}}";
                string got = HandleClaudeResponse(200, canned, null, out string fail);
                Check(got == ex && ClaudeLast.Contains("1800 out"), "Claude response read: the sequence text and the token use (" + ClaudeLast + ")");
                Check(HandleClaudeResponse(401, "{\"type\":\"error\",\"error\":{\"type\":\"authentication_error\",\"message\":\"invalid x-api-key\"}}", null, out fail) == null && fail.Contains("PASTE KEY"),
                    "a refused key says what to do: " + fail);
                // The harness path, timed.
                ApplyHarnessStatus(1, "", "idle", "");
                string qp = SendQuestion(Question);
                Check(qp != null && File.Exists(qp) && File.ReadAllText(qp).Contains("something hot") && AiEnabled, "with a harness running, SEND writes outbox/question.json (and turns AI ANSWERS on)");
                ApplyHarnessStatus(2, m_AskedIso, "received", Question); ApplyHarnessStatus(3, m_AskedIso, "asking", "claude-sonnet-5-5");
                string st = AskStatus();
                Check(HarnessConnected && st.Contains("connected") && st.Contains("picked up after") && st.Contains("Claude is writing"), "harness heartbeat and stages show with times: " + st.Replace("\n", " / "));
                var api = new AnatomyCubeActivation(this);
                bool ran = api.Run(ex, out _);
                st = AskStatus();
                Check(ran && st.Contains("ANSWER ARRIVED after") && m_AskLog.Count == 1, "the answer's arrival and response time show, and go into RECENT: " + st.Replace("\n", " / "));
                StopStory();
                RefreshIdeas();
                Check(Ideas.Count == 6, "ASK AI offers 6 ideas this body can show: " + string.Join(" | ", Ideas));
                var mt = m_Menu.transform;
                m_Menu.SetPage(AskPage);
                cam.fieldOfView = 50f; cam.transform.position = mt.position - mt.forward * 0.72f; cam.transform.rotation = Quaternion.LookRotation(mt.forward, Vector3.up);
                yield return null; Shot("panel-ask", 1000, 1300);
                ToggleDetail(); UpdateDetail();
                cam.fieldOfView = 55f; cam.transform.position = mt.position + mt.right * 0.18f - mt.forward * 0.8f; yield return null; Shot("panel-tissue", 1600, 1200);
                ToggleDetail(); cam.fieldOfView = 50f; cam.transform.position = mt.position - mt.forward * 0.72f;
                m_Menu.SetPage(2); yield return null; Shot("panel-player", 1000, 1300);
                m_Menu.SetPage(1); yield return null; Shot("panel-view-full", 1000, 1300);
                m_Menu.SetPage(0); yield return null; Shot("panel-lens-full", 1000, 1300);
                SetAi(false); m_HarnessBeat = -1; m_HarnessSeenAt = -100f;
            }

            // ---- round 4: tissue categories, anatomical colours, presets ----
            {
                Check(CountCat(Cat.Fascia) > 0 && CountCat(Cat.Artery) > 0 && CountCat(Cat.Vein) > 0 && CountCat(Cat.Cartilage) > 0 && CountCat(Cat.Ligament) > 0 && CountCat(Cat.Heart) > 0,
                    $"tissue categories: fascia {CountCat(Cat.Fascia)}, arteries {CountCat(Cat.Artery)}, veins {CountCat(Cat.Vein)}, cartilage {CountCat(Cat.Cartilage)}, ligaments {CountCat(Cat.Ligament)}, heart {CountCat(Cat.Heart)}, tendons {CountCat(Cat.Tendon)}, lymph {CountCat(Cat.Lymph)}");
                Check(Classify("Femoral vein.r", 4) == Cat.Vein && Classify("Femoral artery.r", 4) == Cat.Artery && AnatomicalColour("Pulmonary trunk", Cat.Artery).b > 0.5f && AnatomicalColour("Liver", Cat.Digest).r < 0.6f,
                    "anatomical colours: veins and arteries apart, pulmonary trunk blue, liver dark red-brown");
                Put(heart, 0.16f); SetShape(Shape.Box);
                AllTissue(); ToggleGroup(5);   // VEINS off
                Check(!CatOn(Cat.Vein) && CatOn(Cat.Artery) && (LensMask & (1 << 4)) != 0, "VEINS off keeps ARTERIES (same atlas system, split per structure): " + LensName);
                SetCats(B(Cat.Artery, Cat.Nerve));
                for (int i = 0; i < 20; i++) yield return null;
                Frame(0.16f); yield return null; Tile("TISSUE: ARTERIES + NERVES + bone guide");
                Check(LensName.Contains("ARTERIES") && LensName.Contains("NERVES") && BoneGuide, "a mix of tissues draws (" + LensName + "), with the bone guide in the lens");
                SetSegment(0); SetStyle(0); SavePreset(2);
                AllTissue(); SetStyle(4);
                bool loaded = LoadPreset(2);
                Check(loaded && TissueCats == B(Cat.Artery, Cat.Nerve) && Style == 0, "PRESET 3 saved and loaded: " + LensName + ", " + StyleNames[Style]);
                // Round 10: the WHOLE setup comes back, including a SLICE lens on its plane (it used to step to the next one).
                {
                    SetShape(Shape.Slice); SetShape(Shape.Slice);   // CORONAL -> the second plane
                    SetView(1);   // first: ALL MESHES sets its own tissue and skin
                    int axis = m_SliceAxis; SetStyle(3); SetSegment(1); SetCats(B(Cat.Muscle, Cat.Bone)); SetFilledCuts(true);
                    SetSkin(2); SetGlassBones(true); RequestedSize = 0.21f;
                    Vector3 lensOnBody = new Vector3(0.05f, 1.2f, 0.02f); m_Cube.position = BodyT.TransformPoint(lensOnBody);
                    SavePreset(1);
                    SetShape(Shape.Slice); SetStyle(0); SetSegment(0); AllTissue(); SetFilledCuts(false); SetView(0); SetSkin(0); SetGlassBones(false);
                    RequestedSize = 0.12f; PlaceCubeNearBody();
                    bool ok = LoadPreset(1);
                    float off = Vector3.Distance(BodyT.InverseTransformPoint(m_Cube.position), lensOnBody);
                    Check(ok && LensShape == Shape.Slice && m_SliceAxis == axis && Style == 3 && Segment == 1 && TissueCats == B(Cat.Muscle, Cat.Bone) && FilledCuts
                          && View == 1 && Skin == 2 && GlassBones && Mathf.Abs(RequestedSize - 0.21f) < 1e-3f && off < 1e-3f,
                        $"PRESET 2 restores the whole setup: slice plane {m_SliceAxis} (saved {axis}), style {StyleNames[Style]}, colour {Segment}, {LensName}, view {View}, skin {Skin}, glass bones {GlassBones}, size {RequestedSize:F2}, place {off * 100f:F1} cm off");
                    SetShape(Shape.Box); SetStyle(0); SetSegment(0); SetFilledCuts(false); SetView(0); SetSkin(0); SetGlassBones(false); RequestedSize = 0.16f;
                    SetCats(B(Cat.Artery, Cat.Nerve));
                }
                AllTissue(); SetCats(AllCats | (1 << (int)Cat.Skin)); for (int i = 0; i < 10; i++) yield return null;
                Frame(0.16f); yield return null; Tile("SKIN in the lens (one welded skin)");
                AllTissue(); SetCats(AllCats);
                Check(TunnelMode == 1, "the skeleton between the eye and the lens stays, as glass, by default");
            }

            // ---- round 4: TURN BODY turns forever, NONE empties the lens, fat is found ----
            {
                SetBodyTurn(0f); SetBodyTurn(0.9f); SetBodyTurn(1.25f);
                float turned = BodyTurnFraction;
                SetBodyTurn(0f);
                NoTissue(); bool none = TissueCats == 0 && LensName == "NONE" && LensMask == 0;
                AllTissue();
                Check(Mathf.Abs(turned - 0.25f) < 0.01f && none && CountCat(Cat.Fat) >= 2,
                    $"TURN BODY wraps past the end (1.25 turns -> {turned * 360f:0} deg); NONE empties the lens; fat pads found ({CountCat(Cat.Fat)})");
            }

            // ---- round 4: the wrist watch opens and closes the hand menu ----
            {
                bool before = HandOpen; ToggleHandMenu(); bool opened = HandOpen; ToggleHandMenu();
                Check(HandMenuMode == 0 && !before && opened && !HandOpen, "HAND MENU starts as a watch on the wrist; tapping it opens and closes the menu");
            }

            // ---- round 4: the remote viewer resized with two hands ----
            {
                SetRemote(true); for (int i = 0; i < 3; i++) yield return null;
                var lt = new GameObject("test left").transform; var rt2 = new GameObject("test right").transform;
                lt.position = new Vector3(0f, 1f, 0f); rt2.position = new Vector3(0.2f, 1f, 0f);
                m_LeftCtl.Mode = Hold.Viewer; m_RightCtl.Mode = Hold.Viewer;
                float e0 = RemoteEdge; TwoHandViewer(lt, rt2); rt2.position = new Vector3(0.4f, 1f, 0f); TwoHandViewer(lt, rt2);
                Check(Mathf.Abs(RemoteEdge - Mathf.Min(1.5f, e0 * 2f)) < 1e-3f, $"two hands on the remote viewer, pulled twice as far apart: the box grows {e0:F2} -> {RemoteEdge:F2} m");
                m_LeftCtl.Mode = Hold.None; m_RightCtl.Mode = Hold.None; TwoHandViewer(lt, rt2); RemoteEdge = e0;
                Destroy(lt.gameObject); Destroy(rt2.gameObject); SetRemote(false);
            }

            // ---- round 4: zoomed sequences, style during a sequence ----
            {
                int hb = m_Scenarios.FindIndex(x => x.Id == "heartbeat"), tc = m_Scenarios.FindIndex(x => x.Id == "touch");
                StartStory(hb); for (int i = 0; i < 30; i++) yield return null;
                bool zoomHeart = StoryZoomed;
                // The zoomed region follows the body, and its viewer box can be grabbed.
                Vector3 c0 = m_ZoomCentre; MoveBody(new Vector3(0.3f, 0f, 0f)); yield return null; yield return null;
                float moved = Vector3.Distance(m_ZoomCentre, c0); MoveBody(new Vector3(-0.3f, 0f, 0f));
                var toBox = new Ray(ViewerPosition + Vector3.back * 1.5f, Vector3.forward);
                Check(StoryZoomed && Mathf.Abs(moved - 0.3f) < 0.01f && ViewerRay(toBox) < float.MaxValue,
                    $"zoomed sequence: the region follows the body ({moved:F2} m for 0.30 m) and the viewer box can be grabbed");
                SetStyle(5);
                bool kept = m_StoryActive;
                cam.fieldOfView = 60f; var cm = Camera.main != null ? Camera.main.transform : cam.transform;
                cam.transform.position = cm.position; cam.transform.rotation = cm.rotation; yield return null;
                Tile($"HEARTBEAT zoomed {StoryZoomFactor:0.#}x, CLAY rest");
                StopStory(); SetStyle(0);
                // A tiny part gets a SUB-CUBE: magnified a second time (round 11: SEEING - HEARING is held back, its ear parts left out).
                int he = m_Scenarios.FindIndex(x => x.Id == "seeing");
                StoryZoomMode = 3;   // TWO BOXES: box 3 frames one eye's part (AUTO keeps it for parts under 5 cm; both corneas span more)
                StartStory(he); for (int i = 0; i < 20; i++) yield return null;
                SeekStory(m_Story.StepStart(0) + 0.3f); for (int i = 0; i < 6; i++) yield return null;
                bool sub = SubCubeShown;
                cam.fieldOfView = 70f; var cm2 = Camera.main != null ? Camera.main.transform : cam.transform;
                cam.transform.position = cm2.position; cam.transform.rotation = cm2.rotation; yield return null; Shot("subcube", 1400, 900);
                StopStory();
                StoryZoomMode = 0;
                Check(sub, "TWO BOXES on a small part (the cornea) opens box 3, magnifying it again");
                // TIMING: the real-time clock and the timing plot.
                StartStory(tc); for (int i = 0; i < 10; i++) yield return null;
                SeekStory(m_Story.Current.Period * 0.9f); for (int i = 0; i < 4; i++) yield return null;
                float real = RealNow(); string flow = FlowGraph(m_Story.StepAt(m_Story.Clock));
                StopStory();
                Check(real > 0.015f && real < 0.05f && flow.Contains("REAL TIME") && flow.Contains(" ms"), $"TIMING: touch reaches the cortex at about {RealTime(real)} (real), shown with a timing plot");
                StartStory(tc); for (int i = 0; i < 10; i++) yield return null;
                SeekStory(m_Story.StepStart(0) + 0.2f); for (int i = 0; i < 10; i++) yield return null;
                // Round 16: a pathway through the body (touch) keeps its whole path in the body; box 2 frames only the running
                // step's neighbourhood (the fingertip), never the whole arm-to-brain path.
                bool touchLocalBox = !StoryIsLocal(out _) && (!StoryZoomed || m_ZoomExtent < ZoomBelow);
                StopStory();
                Check(zoomHeart && touchLocalBox, $"SHOW AUTO: the heartbeat (local) is zoomed ({StoryZoomFactor:0.#}x); touch runs through the body and its box frames only the running step");
                Check(kept, "changing the style during a sequence restyles it and does not stop it");
            }

            // ---- round 5: BODY means no magnification; ZOOM refuses a whole-body sequence; sequences stay in budget ----
            {
                int he = m_Scenarios.FindIndex(x => x.Id == "seeing"), tc = m_Scenarios.FindIndex(x => x.Id == "touch");
                // AUTO on hearing: viewer, sub-cube and caption all apart.
                StoryZoomMode = 3;
                StartStory(he); for (int i = 0; i < 20; i++) yield return null;
                SeekStory(m_Story.StepStart(0) + 0.3f); for (int i = 0; i < 6; i++) yield return null;
                Vector3 vpos = m_Viewer != null ? m_Viewer.position : Vector3.zero, cap = CaptionAnchor(out _, out _);
                bool apart = StoryZoomed && SubCubeShown && Vector3.Distance(SubCubeCentre, vpos) > (RemoteEdge + Box3Edge) * 0.5f + 0.03f
                             && Vector3.Distance(cap, vpos) > RemoteEdge * 0.5f + StepW && Vector3.Distance(cap, SubCubeCentre) > Box3Edge * 0.5f;
                // Holding the viewer and turning the hand 60 degrees turns its content 60 degrees.
                var f0 = Quaternion.Euler(10f, 30f, 0f); var rot0 = ViewerContentRotation; var rl = Quaternion.Inverse(f0) * rot0;
                ViewerTurnTo(Quaternion.AngleAxis(60f, Vector3.up) * f0, rl, 1f);
                float turned = Quaternion.Angle(rot0, ViewerContentRotation);
                StopStory();
                Check(apart, $"TWO BOXES on seeing: box 2, sub-cube and caption spawn apart (sub-cube {Vector3.Distance(SubCubeCentre, vpos):F2} m from the viewer, caption {Vector3.Distance(cap, vpos):F2} m)");
                Check(Mathf.Abs(turned - 60f) < 1f, $"a held zoom viewer turns with the hand: hand 60 degrees, content {turned:F0} degrees");
                StoryZoomMode = 1;
                StartStory(he); for (int i = 0; i < 20; i++) yield return null;
                SeekStory(m_Story.StepStart(0) + 0.3f); for (int i = 0; i < 6; i++) yield return null;
                bool bodyPlain = !StoryZoomed && !SubCubeShown;
                StopStory();
                StoryZoomMode = 2;
                StartStory(tc); for (int i = 0; i < 10; i++) yield return null;
                SeekStory(m_Story.StepStart(0) + 0.2f); for (int i = 0; i < 6; i++) yield return null;
                bool fingerBoxed = StoryZoomed;
                StopStory(); StoryZoomMode = 0;
                Check(bodyPlain && fingerBoxed, "SHOW BODY: no viewer and no sub-cube; ONE BOX on touch boxes the step running now (the fingertip), round 10");
                // Round 10: ONE BOX on SEEING frames ONE eye, large; TWO BOXES adds a second box at twice that.
                {
                    int se = m_Scenarios.FindIndex(x => x.Id == "seeing");
                    var camT = Camera.main != null ? Camera.main.transform : cam.transform;
                    StoryZoomMode = 2; StartStory(se); for (int i = 0; i < 30; i++) yield return null;
                    SeekStory(m_Story.StepStart(2) + 0.3f); for (int i = 0; i < 60; i++) yield return null;   // the lens of the eye
                    // Round 16 (owner: "the second is local, the third sub-local"): box 2 frames SEEING's whole local system - both
                    // eyes and the visual cortex at the back of the head - and stands clear of the body, to its right.
                    float f1 = StoryZoomFactor; var fb = m_Story.FocusBounds(out bool anyF);
                    var hb = new Bounds(m_ZoomCentreBody, ZoomHalfBody * 2f);
                    int eyeR = m_Story.ResolveOne("Retina.r", AnatomyCubeStory.Side.Any), cortex = m_Story.ResolveOne("Calcarine sulcus.l", AnatomyCubeStory.Side.Any);
                    bool system = StoryZoomed && eyeR > 0 && cortex > 0 && hb.Contains(m_Story.CentroidOf(eyeR, Vector3.zero)) && hb.Contains(m_Story.CentroidOf(cortex, Vector3.zero)) && f1 >= 1f;
                    Vector3 toB = Vector3.ProjectOnPlane(BodyCentre - camT.position, Vector3.up).normalized, toBox = ViewerPosition - camT.position;
                    float bodyRight = 0f;
                    for (int i = 0; i < 8; i++)
                    {
                        var q = new Vector3((i & 1) == 0 ? m_BodyMin.x : m_BodyMax.x, (i & 2) == 0 ? m_BodyMin.y : m_BodyMax.y, (i & 4) == 0 ? m_BodyMin.z : m_BodyMax.z);
                        var w = BodyT.TransformPoint(q) - camT.position; float fz = Vector3.Dot(w, toB);
                        if (fz > 0.1f) bodyRight = Mathf.Max(bodyRight, Vector3.Dot(w, Vector3.Cross(Vector3.up, toB)) / fz);
                    }
                    float boxLeft = (Vector3.Dot(toBox, Vector3.Cross(Vector3.up, toB)) - RemoteEdge * 0.5f) / Mathf.Max(Vector3.Dot(toBox, toB), 0.1f);
                    bool beside = boxLeft > bodyRight;
                    cam.fieldOfView = 60f; cam.transform.position = camT.position; cam.transform.LookAt(ViewerPosition); yield return null; Shot("zoom-eye-one", 1400, 900);
                    // Round 11: the whole row from where you stand - level 1 (the body), 2 and 3 - at each box count.
                    Vector3 rowLook = Vector3.Lerp(BodyT.TransformPoint(m_ZoomCentreBody), Box3Slot(), 0.5f);
                    cam.fieldOfView = 96f; cam.transform.position = camT.position; cam.transform.LookAt(rowLook); yield return null; Shot("row-2-boxes1", 1800, 1000);
                    Vector3 b3Before = Box3Slot(), capBefore = CaptionAnchor(out _, out _);
                    StoryZoomMode = 3; ApplyZoomMode(); for (int i = 0; i < 40; i++) yield return null;
                    bool twoOk = SubCubeShown;
                    bool rowFixed = Vector3.Distance(SubCubeCentre, b3Before) < 0.01f && Vector3.Distance(CaptionAnchor(out _, out _), capBefore) < 0.01f;
                    var toV = Vector3.ProjectOnPlane(ViewerPosition - camT.position, Vector3.up); var toS = Vector3.ProjectOnPlane(SubCubeCentre - camT.position, Vector3.up);
                    bool rightOf = Vector3.Dot(Vector3.Cross(toV, toS), Vector3.up) > 0f && Mathf.Abs(SubCubeCentre.y - ViewerPosition.y) < 0.01f
                                   && Vector3.Distance(SubCubeCentre, ViewerPosition) >= (RemoteEdge + Box3Edge) * 0.5f + BoxGap - 0.005f;
                    var hitRay = new Ray(SubCubeCentre - (SubCubeCentre - camT.position).normalized * 0.6f, (SubCubeCentre - camT.position).normalized);
                    bool box3Hit = ViewerRay(hitRay) < float.MaxValue;
                    cam.transform.position = camT.position; cam.transform.LookAt((ViewerPosition + SubCubeCentre) * 0.5f); cam.fieldOfView = 60f; yield return null; Shot("zoom-eye-two", 1400, 900);
                    cam.fieldOfView = 96f; cam.transform.position = camT.position; cam.transform.LookAt(rowLook); yield return null; Shot("row-3-boxes2", 1800, 1000);
                    StoryZoomMode = 1; ApplyZoomMode(); for (int i = 0; i < 30; i++) yield return null;
                    cam.transform.position = camT.position; cam.transform.LookAt(rowLook); yield return null; Shot("row-1-body", 1800, 1000);
                    StopStory(); StoryZoomMode = 0;
                    Check(rowFixed && rightOf, "the row holds: box 3 sits right of box 2 at the same height and spacing, and box 3 and the caption keep their places when box 3 is turned on");
                    Check(box3Hit, "box 3 takes the ray (it can be grabbed)");
                    Check(system, $"ONE BOX on SEEING frames the local system: an eye and the visual cortex both inside box 2 ({hb.size.x * BodyScale * 100f:F0} x {hb.size.y * BodyScale * 100f:F0} x {hb.size.z * BodyScale * 100f:F0} cm), magnified {f1:F1}x");
                    Check(beside, $"box 2 stands clear of the body, to its right as seen from the eye (its left edge at {Mathf.Atan(boxLeft) * Mathf.Rad2Deg:F0} deg, the body's right edge at {Mathf.Atan(bodyRight) * Mathf.Rad2Deg:F0} deg)");
                    Check(twoOk, "TWO BOXES on SEEING: a second box magnifies the running part twice again");
                }
                // 0.2.40: the HuBMAP (CC BY 4.0) kidneys replace the excluded Z-Anatomy ones: new ids, on the right sides, between
                // the renal vessels, with their inner parts; the old ids stay out.
                {
                    int kl = FindStructure("Renal cortex.l"), kr = FindStructure("Renal cortex.r"), pl = FindStructure("Renal pyramid 1.l"), ur = FindStructure("Ureter.r");
                    Vector3 cl = kl > 0 ? m_Story.CentroidOf(kl, Vector3.zero) : Vector3.zero, cr = kr > 0 ? m_Story.CentroidOf(kr, Vector3.zero) : Vector3.zero;
                    Vector3 al = m_Story.CentroidOf(FindStructure("Left renal artery"), Vector3.zero);
                    bool sides = cl.x < -0.03f && cr.x > 0.03f && cl.y > 1.0f && cl.y < 1.2f && cr.y > 1.0f && cr.y < 1.2f;
                    Check(kl > 4600 && kr > 4600 && pl > 4600 && ur > 4600 && sides && !m_Names.ContainsKey(2614) && !m_Names.ContainsKey(2615),
                        $"HuBMAP kidneys in the body: renal cortex .l at x {cl.x * 100f:F1} cm, .r at x {cr.x * 100f:F1} cm, height {cl.y:F2} / {cr.y:F2} m (left renal artery at x {al.x * 100f:F1}); pyramids and ureters present; Z-Anatomy kidney ids excluded");
                    // 0.2.41 (owner: "it's showing animation on one side while it's showing the other kidney"): a step with no "region"
                    // lights its whole structures - both kidneys - not a 2 cm sphere around the first one.
                    int ks = m_Scenarios.FindIndex(x => x.Id == "kidney");
                    if (ks >= 0 && kl > 0 && kr > 0)
                    {
                        StartStory(ks); for (int i = 0; i < 10; i++) yield return null;
                        int cb = System.Array.FindIndex(m_Story.Current.Beats, b => b.Match != null && System.Array.IndexOf(b.Match, "Renal cortex") >= 0);
                        if (cb >= 0) { SeekStory(m_Story.Current.Beats[cb].Start + 0.3f); for (int i = 0; i < 4; i++) yield return null; }
                        var tx = m_Story.Texture;
                        bool bothLit = tx.GetPixel(kl, 0).a > 0.5f && tx.GetPixel(kr, 0).a > 0.5f;
                        float regL = tx.GetPixel(kl, 8).a, regR = tx.GetPixel(kr, 8).a;
                        StopStory();
                        Check(cb >= 0 && bothLit && regL <= 0f && regR <= 0f, $"KIDNEY's cortex step lights both kidneys whole (lit {bothLit}, region radius L {regL * 100f:F1} / R {regR * 100f:F1} cm, 0 = whole)");
                    }
                }
                int worst = 0; string worstId = "";
                foreach (var id in new[] { "breathing", "blood-round", "heartbeat", "kidney" })
                {
                    int k = m_Scenarios.FindIndex(x => x.Id == id); if (k < 0) continue;
                    StartStory(k); for (int i = 0; i < 90; i++) yield return null;
                    for (int f = 0; f < 4; f++) { SeekStory(m_Story.Current.Period * (0.15f + 0.22f * f)); for (int i = 0; i < 4; i++) yield return null;
                        int t = m_StoryTris + m_ContextTris; if (t > worst) { worst = t; worstId = id; } }
                    StopStory();
                }
                // STEPS strip: pressing step 3 jumps there.
                {
                    int k = m_Scenarios.FindIndex(x => x.Id == "seeing");
                    StartStory(k); for (int i = 0; i < 20; i++) yield return null;
                    AnatomyCubeMenu.Button st = null; int rows = 0, steps = m_Story.StepCount;
                    if (m_Steps != null) foreach (var b in m_Steps.Buttons) { if (b.Click != null) rows++; if (b.Text.StartsWith("3 ")) st = b; }
                    st?.Click(); for (int i = 0; i < 3; i++) yield return null;
                    int at = m_Story.StepAt(m_Story.Clock);
                    cam.fieldOfView = 70f; var ce = Camera.main != null ? Camera.main.transform : cam.transform;
                    cam.transform.position = ce.position; cam.transform.LookAt(m_Steps != null ? m_Steps.transform.position : BodyCentre); yield return null; Shot("steps", 1400, 1000);
                    StopStory();
                    Check(st != null && at == 2 && rows >= steps, $"STEPS strip beside the caption: pressing step 3 jumps to it (now at step {at + 1})");
                }
                Check(worst <= m_Governor.Budget * 1.05f, $"sequences stay in the frame budget: worst {worst / 1000}k of {m_Governor.Budget / 1000}k ({worstId}); far resting parts wait for their step; mid-detail meshes {(StoryMidTier ? "on" : "OFF")}");
            }

            // ---- round 11: the controller model - at rest, then grip pressed (owner: "shows the grab button pressed when I have
            // not pressed it"), in the bone skin ----
            if (m_Guide != null && m_Guide.RightModel != null)
            {
                var mdl = m_Guide.RightModel; bool was = mdl.gameObject.activeSelf; mdl.gameObject.SetActive(true);
                var an = mdl.GetComponentInChildren<Animator>(true);
                AnatomyControllerGuide.Animate(an, default); for (int i = 0; i < 10; i++) yield return null;
                cam.fieldOfView = 40f; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.07f, 0.08f, 0.1f);
                cam.transform.position = mdl.position + mdl.right * 0.16f + mdl.up * 0.05f + mdl.forward * 0.04f; cam.transform.LookAt(mdl.position);
                yield return null; Shot("controller-rest", 900, 900);
                AnatomyControllerGuide.Animate(an, new XrHands.HandState { Tracked = true, Grip = 1f }); for (int i = 0; i < 10; i++) yield return null;
                yield return null; Shot("controller-grip", 900, 900);
                AnatomyControllerGuide.Animate(an, default); mdl.gameObject.SetActive(was);
                Check(an == null || an.runtimeAnimatorController != null, "the controller model has its animator (its buttons follow the real input)");
            }

            // ---- round 11: BREATHING at TWO BOXES - the intercostal nerves firing, then the lungs (owner: "lungs and intercostals not
            // shown properly ... firing not visible ... below 50 FPS") ----
            {
                int br = m_Scenarios.FindIndex(x => x.Id == "breathing");
                var eT = Camera.main != null ? Camera.main.transform : cam.transform;
                StoryZoomMode = 3; StartStory(br); for (int i = 0; i < 30; i++) yield return null;
                foreach (var (step, name) in new[] { (4, "breathing-intercostal-nerves"), (5, "breathing-intercostal-muscles"), (6, "breathing-lungs") })
                {
                    SeekStory(m_Story.StepStart(step) + (m_Story.StepStart(step + 1) - m_Story.StepStart(step)) * 0.6f); m_Paused = true; for (int i = 0; i < 90; i++) yield return null;
                    for (int i = 0; i < 600 && m_StoryBuilt < m_StoryChunks.Count; i++) yield return null;
                    cam.fieldOfView = 96f; cam.transform.position = eT.position;
                    cam.transform.LookAt(Vector3.Lerp(BodyT.TransformPoint(m_ZoomCentreBody), Box3Slot(), 0.45f)); yield return null; Shot(name, 1800, 1000);
                    Debug.Log($"[CubeSelfTest] {name}: {m_StoryTris / 1000}k sequence + {m_ContextTris / 1000}k body of {m_Governor.Budget / 1000}k; boxes {(StoryZoomed ? 1 : 0) + (SubCubeShown ? 1 : 0)}");
                }
                StopStory(); StoryZoomMode = 0;
            }

            // ---- round 11: HOW IT WORKS in the body is bright, not faint ----
            {
                int hb2 = m_Scenarios.FindIndex(x => x.Id == "heartbeat");
                StoryZoomMode = 1; StartStory(hb2); for (int i = 0; i < 30; i++) yield return null;
                SeekStory(m_Story.Current.Period * 0.3f); for (int i = 0; i < 90; i++) yield return null;
                var eT = Camera.main != null ? Camera.main.transform : cam.transform;
                cam.fieldOfView = 50f; cam.transform.position = eT.position; cam.transform.LookAt(BodyT.TransformPoint(m_Story.LiveBounds(out _).center)); yield return null; Shot("story-heartbeat-body", 1400, 1000);
                StopStory(); StoryZoomMode = 0;
            }

            // ---- round 10: the rebuilt skin (one closed surface; the lens uses the 450k version) ----
            {
                RecenterBody(); PlaceCubeNearBody(); StopStory();
                var eyeT = Camera.main != null ? Camera.main.transform : cam.transform;
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.07f, 0.08f, 0.1f); cam.fieldOfView = 40f;
                SetView(0); SetSkin(2); LensHidden = true; for (int i = 0; i < 20; i++) yield return null;
                Vector3 front = BodyT.forward;
                cam.transform.position = BodyCentre + front * 2.6f + Vector3.up * 0.1f; cam.transform.LookAt(BodyCentre); yield return null; Shot("skin-body", 1000, 1400);
                // A hand, close (the fingers must stay apart).
                Vector3 hand = BodyT.TransformPoint(new Vector3(m_BodyMax.x - 0.06f, 0.82f, 0f));
                cam.fieldOfView = 30f; cam.transform.position = hand + front * 0.45f + BodyT.right * 0.25f; cam.transform.LookAt(hand); yield return null; Shot("skin-hand", 1000, 1000);
                LensHidden = false;
                // The lens on the belly with SKIN + MUSCLE, close: the skin must be whole.
                SetSkin(0); SetCats(B(Cat.Skin, Cat.Muscle)); m_HoldSize = true; m_Size = 0.16f; RequestedSize = 0.16f; m_Cube.localScale = Vector3.one * m_Size;
                m_Cube.position = BodyT.TransformPoint(new Vector3(0f, 1.08f, 0.06f)); for (int i = 0; i < 40; i++) yield return null;
                cam.fieldOfView = 40f; cam.transform.position = m_Cube.position + front * 0.42f + Vector3.up * 0.08f + BodyT.right * 0.12f; cam.transform.LookAt(m_Cube.position);
                yield return null; Shot("skin-lens-belly", 1200, 1000);
                // Round 11 item 13 (owner: "glass skin + lens only shows low-res torn skin meshes and a vertical digital grid").
                SetView(2); SetSkin(1); SetCats(AllCats); m_Size = 0.14f; RequestedSize = 0.14f; m_Cube.localScale = Vector3.one * m_Size;
                m_Cube.position = BodyT.TransformPoint(new Vector3(0f, 1.25f, 0.02f)); for (int i = 0; i < 40; i++) yield return null;
                cam.fieldOfView = 60f; cam.transform.position = eyeT.position; cam.transform.LookAt(BodyCentre + Vector3.up * 0.3f); yield return null; Shot("glass-skin-lens-only", 1600, 1000);
                cam.fieldOfView = 40f; cam.transform.position = m_Cube.position + front * 0.55f + Vector3.up * 0.05f; cam.transform.LookAt(m_Cube.position); yield return null; Shot("glass-skin-lens-only-close", 1400, 1000);
                SetView(0); SetSkin(0);
                Check(m_LensSkin != null && TotalTris(m_LensSkin) > 300000, $"the lens skin is the fine model ({(m_LensSkin != null ? TotalTris(m_LensSkin) / 1000 : 0)}k triangles), the body's {TotalTris(m_Shells[1]) / 1000}k");
                m_HoldSize = false; SetCats(AllCats); SetSkin(0); RecenterBody(); PlaceCubeNearBody();
                cam.fieldOfView = 60f; cam.transform.position = eyeT.position; cam.transform.rotation = eyeT.rotation;
            }

            // ---- round 4: VR rooms beside passthrough ----
            {
                // 0.2.41 (owner: the room pictures "are just square blocks now"): the hand menu's six room pictures carry their
                // images without any tab being pressed (they used to wait for SetHandPage).
                int pics = 0;
                for (int i = 0; i < 240 && pics < RoomOrder.Length; i++)
                {
                    pics = 0; foreach (int w in RoomOrder) if (m_HandRoomThumbs[w] != null && m_HandRoomThumbs[w].material.mainTexture != null) pics++;
                    if (pics < RoomOrder.Length) yield return null;
                }
                Check(pics == RoomOrder.Length, $"hand menu ROOM: {pics} of {RoomOrder.Length} round room pictures loaded at start (no square placeholders)");
                RecenterBody(); PlaceCubeNearBody();
                var eyeT = Camera.main != null ? Camera.main.transform : null;
                Vector3 eye = eyeT != null ? eyeT.position : new Vector3(0f, 1.6f, 0f);
                var oldClear = cam.clearFlags;
                cam.fieldOfView = 90f; cam.farClipPlane = 1000f;
                SetWorld(1); bool builtGone = WorldMode == 0; SetWorld(2); builtGone &= WorldMode == 0;   // round 11: TERRACE / STUDIO not offered
                // Round 10: NIGHT SKY and DUSK are photographed skies only (the islands are out): a sky, no triangles.
                bool skies = true;
                foreach (var (mode, name) in new[] { (NightSkyMode, "room-night"), (DuskMode, "room-dusk"), (GalleryMode, "room-gallery"), (VoidMode, "room-void"), (DarkStudioMode, "room-darkstudio") })
                {
                    SetWorld(mode);
                    for (int i = 0; i < 600 && !WorldReady; i++) yield return null;
                    yield return null;
                    cam.clearFlags = CameraClearFlags.Skybox;
                    cam.transform.position = eye; cam.transform.LookAt(BodyCentre + Vector3.up * 0.1f); yield return null; Shot(name, 1600, 1000);
                    skies &= WorldReady && RenderSettings.skybox != null && RenderSettings.skybox.mainTexture != null && WorldTriangles == 0;
                }
                Check(skies, "VR rooms: NIGHT SKY, DUSK, GALLERY, VOID and DARK STUDIO load their skies, 0 triangles");
                SetWorld(0);
                cam.clearFlags = oldClear; cam.backgroundColor = new Color(0.07f, 0.08f, 0.1f); cam.farClipPlane = 1000f;
                Check(builtGone && AnatomyEnvironment.Mode == RoomMode.Passthrough, "TERRACE and STUDIO are no longer offered; back to passthrough");
            }

            // ---- round 6: MOTION on the Z-Anatomy rig (only when MOTION ships: round 11 leaves its data out of the build) ----
            if (ShipMotion)
            {
                for (int i = 0; i < 300 && !MotionReady; i++) yield return null;
                RecenterBody(); SetView(0);
                int walk = Array.FindIndex(MotionShows, x => x.Label == "WALK");
                StartMotion(walk);
                MotionInPlace = true;
                for (int i = 0; i < 30; i++) yield return null;
                int femur = -1; foreach (var kv in m_Names) if (kv.Value == "Femur.r") femur = kv.Key;
                var knee = new Vector3(-0.09f, 0.5f, 0f);   // roughly the right knee, body space
                Vector3 moved = MotionPoint(femur, knee);
                bool ok = MotionActive && femur > 0 && Vector3.Distance(moved, knee) > 0.02f;
                cam.fieldOfView = 60f; cam.transform.position = BodyCentre + BodyT.forward * 2.6f + BodyT.right * 1.2f + Vector3.up * 0.1f;
                cam.transform.LookAt(BodyCentre); yield return null; Shot("motion-walk", 1000, 1300);
                int hop = Array.FindIndex(MotionShows, x => x.Label == "RANGE"); StartMotion(hop);
                for (int i = 0; i < 6; i++) yield return null;
                MotionClock = 4.2f; yield return null; yield return null; Shot("motion-range", 1000, 1300);
                StopMotion();
                Check(ok && MotionShows.Length == 12, $"MOTION: {m_Actions.Count} rig motions load; WALK moves the right femur ({Vector3.Distance(moved, knee) * 100f:F0} cm at the knee); 12 shows on the tab");
            }

            // ---- round 4 / round 12: the onboarding tour (v2: lens, controller, wrist MENU, each hand-menu tab) ----
            {
                for (int i = 0; i < 200 && m_Tour == null; i++) yield return null;
                bool wasPreview = m_HandPreview; m_HandPreview = true; bool wasPanel = BigPanelShown;
                StartTour(); for (int i = 0; i < 40; i++) yield return null;
                bool going = TourActive && TourStep == 0 && m_TourHand != null && m_TourHand.activeSelf && m_TourCard.gameObject.activeSelf;
                bool panelForced = BigPanelShown && !wasPanel;
                cam.fieldOfView = 70f; var ce = Camera.main != null ? Camera.main.transform : cam.transform;
                int steps = TourLength;
                int stories = -1; for (int k = 0; k < steps; k++) if (TourTargetAt(k) == "hand:HOW IT WORKS") stories = k;
                bool noHandLines = true; for (int k = 0; k < steps; k++) if (TourTargetAt(k) == "rhand") noHandLines = false;
                while (TourActive && TourStep < stories) NextTourStep();
                for (int i = 0; i < 50; i++) yield return null;
                bool onTab = HandOpen && m_HandMenu.CurrentPage == HandStories;
                // Round 15 (owner: the guiding hand "occludes the view"): seen from the eye, the hand must not cover its target.
                for (int i = 0; i < 60; i++) yield return null;   // the hand flies in and settles
                Bounds hb = default; bool hbAny = false;
                foreach (var r in m_TourHand.GetComponentsInChildren<Renderer>()) { if (!hbAny) { hb = r.bounds; hbAny = true; } else hb.Encapsulate(r.bounds); }
                Vector3 tgtPt = m_HandTo; Vector3 eyePt = ce.position; float tgtDist = Vector3.Distance(eyePt, tgtPt);
                bool clear = !hbAny || !hb.IntersectRay(new Ray(eyePt, (tgtPt - eyePt).normalized), out float hd) || hd > tgtDist - 0.01f;
                cam.transform.position = ce.position; cam.transform.LookAt(tgtPt); yield return null; Shot("tour", 1400, 1000);
                // The guiding hand itself, side-on from 45 cm (round 12: Meta's hand model replaces the icon).
                { var hp = m_TourHand.transform.position; cam.transform.position = hp + m_TourHand.transform.right * 0.4f + Vector3.up * 0.15f; cam.transform.LookAt(hp); cam.fieldOfView = 40f; yield return null; Shot("tour-hand", 1000, 800); cam.fieldOfView = 70f; }
                for (int i = 0; i < 20 && TourActive; i++) NextTourStep();
                m_HandPreview = wasPreview;
                Check(m_QuestHand && clear, $"tour guide: Meta's hand model ({m_QuestHand}), beside its target, not between it and your eyes ({clear})");
                Check(going && steps >= 10 && onTab && !panelForced && !TourActive && !TourForHands && noHandLines,
                    $"onboarding tour (controllers): {steps} narrated stops, no hand-only stops; the HOW IT WORKS stop opens the hand menu on that tab ({onTab}); the big panel is not forced open; NEXT runs to the end");
            }

            // ---- round 15: never locked out; fingertips press buttons by touch ----
            {
                bool panelWas = BigPanelShown; int modeWas = HandMenuMode;
                SetBigPanel(true); SetHandMenuMode(2); SetBigPanel(false);
                bool kept = EffectiveHandMenuMode == 0;
                SetBigPanel(true); SetHandMenuMode(modeWas); if (!panelWas) SetBigPanel(false);
                // 0.2.63: the main panel carries the hand menu: its HOW IT WORKS tab is what a fingertip presses there.
                SetBigPanel(true); m_Menu.SetPage(0); SetHandPage(HandLens); for (int i = 0; i < 4; i++) yield return null;
                AnatomyCubeMenu.Button tab = null; foreach (var b in m_HandMenu.Buttons) if (b.Kind == AnatomyCubeMenu.Kind.Tab && b.Text == "HOW IT WORKS") tab = b;
                var mt2 = m_HandMenu.transform; Vector3 eye2 = mt2.position - mt2.forward * 0.5f;
                Vector3 c = tab != null ? mt2.TransformPoint(new Vector3(tab.Rect.center.x, tab.Rect.center.y, 0f)) : mt2.position;
                Vector3 toEye = (eye2 - c).normalized;
                // From behind the glass up through it: nothing.
                TouchStep(m_HandMenu, false, c - toEye * 0.02f, eye2, m_RightCtl); TouchStep(m_HandMenu, false, c + toEye * 0.001f, eye2, m_RightCtl);
                bool notFromBehind = m_HandMenu.CurrentPage == HandLens;
                // From 3 cm in front onto the glass: pressed.
                TouchStep(m_HandMenu, false, c + toEye * 0.03f, eye2, m_RightCtl); TouchStep(m_HandMenu, false, c + toEye * 0.015f, eye2, m_RightCtl);
                TouchStep(m_HandMenu, false, c + toEye * 0.001f, eye2, m_RightCtl);
                bool pressed = m_HandMenu.CurrentPage == HandStories;
                bool onMain = HandHosted;
                SetHandPage(HandLens); if (!panelWas) SetBigPanel(false);
                Check(kept && tab != null && notFromBehind && pressed && onMain,
                    $"never locked out: HAND MENU OFF with the big panel hidden keeps the wrist MENU ({kept}); on the main panel ({onMain}) a fingertip pressing HOW IT WORKS opens it ({pressed}), one coming from behind the glass does not ({notFromBehind})");
            }

            // ---- round 15: panel styles ----
            {
                SetBigPanel(true);
                AnatomyCubeMenu.SetTheme(1); for (int i = 0; i < 3; i++) yield return null;
                bool airHidden = true; foreach (Transform t in m_Menu.transform) if (t.name == "Cube panel glass" && t.gameObject.activeSelf) airHidden = false;
                AnatomyCubeMenu.SetTheme(0); for (int i = 0; i < 3; i++) yield return null;
                bool glassBack = false; foreach (Transform t in m_Menu.transform) if (t.name == "Cube panel glass" && t.gameObject.activeSelf) glassBack = true;
                Check(airHidden && glassBack && AnatomyCubeMenu.Themes.Length >= 5, $"PANEL STYLE: AIR shows only the buttons ({airHidden}), GLASS brings the panel back ({glassBack}); {AnatomyCubeMenu.Themes.Length} styles");
            }

            // ---- round 12: the big panel closes from its own x; off switches are ghosted ----
            {
                SetBigPanel(true); m_Menu.SetPage(0); for (int i = 0; i < 4; i++) yield return null;
                AnatomyCubeMenu.Button close = null, offChip = null, onChip = null;
                for (int i = 0; i < 4; i++) yield return null;
                foreach (var b in m_HandMenu.Buttons) if (b.Text == "x" && b.Page < 0) close = b;   // 0.2.63: the carried hand menu's x closes the main panel
                bool hadClose = close != null; close?.Click?.Invoke(); for (int i = 0; i < 4; i++) yield return null;
                bool closed = !BigPanelShown;
                SetBigPanel(true); for (int i = 0; i < 4; i++) yield return null;
                for (int i = 0; i < 4; i++) yield return null;
                foreach (var b in m_HandMenu.Buttons)
                {
                    if (b.Page != m_HandMenu.CurrentPage || b.On == null || b.Label == null || b.NoGhost || b.Kind == AnatomyCubeMenu.Kind.Round) continue;
                    if (b.On()) { if (onChip == null) onChip = b; } else if (offChip == null) offChip = b;
                }
                bool ghosts = offChip != null && onChip != null && offChip.Label.alpha < 0.6f && onChip.Label.alpha > 0.95f;
                Check(hadClose && closed && ghosts,
                    $"big panel: its x closes it ({closed}); off switch '{offChip?.Text}' ghosted to {offChip?.Label.alpha:0.00}, on '{onChip?.Text}' at {onChip?.Label.alpha:0.00}");
            }

            // ---- controller guide labels ----
            Check(!string.IsNullOrEmpty(GuideLabel(0, 3)) && GuideLabel(0, 4) == "How it works" && GuideLabel(1, 3) == "" && GuideLabel(1, 4) == "", $"guide labels: X='{GuideLabel(0, 3)}', Y='{GuideLabel(0, 4)}'; A, B free");
            // Round 16 (owner: "the blue yellow stuff ... which button?", "the empty cubes, the diamond"): every icon has its word, A
            // shows the style it sets, and a button that changes something shows all the choices by its controller.
            // Round 16c: A and B are free unless a lens is held (then they size it): no style / spotlight on the right hand.
            Check(GuideIcon(1, 3) == "" && GuideWord(1, 3) == "" && GuideWord(1, 4) == "" && GuideWord(0, 3) == "SHAPE" && GuideWord(0, 4) == "LEARN" && GuideWord(0, 0) == "SELECT",
                  $"guide words: trigger '{GuideWord(0, 0)}', X '{GuideWord(0, 3)}', Y '{GuideWord(0, 4)}', A '{GuideWord(1, 3)}' (icon {GuideIcon(1, 3)}), B '{GuideWord(1, 4)}'");
            {
                var eyeT = Camera.main != null ? Camera.main.transform : cam.transform;
                Vector3 hp = eyeT.position + Vector3.ProjectOnPlane(eyeT.forward, Vector3.up).normalized * 0.42f + eyeT.right * 0.1f - Vector3.up * 0.3f;
                Hands.SimulateRightHand(hp, Quaternion.LookRotation(Vector3.ProjectOnPlane(eyeT.forward, Vector3.up).normalized, Vector3.up));
                for (int i = 0; i < 5; i++) yield return null;
                int st0 = Style; SetStyle(Style + 1); ShowPicker(1, 1);
                for (int i = 0; i < 6; i++) yield return null;
                bool grid = PickerShown && PickerRow == 1;
                cam.fieldOfView = 46f; cam.transform.position = eyeT.position; cam.transform.LookAt(hp + Vector3.up * 0.14f); yield return null; Shot("picker", 1400, 1000);
                // Round 16b: the strip goes by itself shortly after the stick or button (it never stays up).
                for (int i = 0; i < 900 && Time.unscaledTime < m_PickerUntil + 0.1f; i++) yield return null;
                yield return null;
                bool fades = !PickerShown;
                ShowPicker(1, 1); for (int i = 0; i < 3; i++) yield return null;
                SetStyle(st0); Hands.StopSimulateRight(); for (int i = 0; i < 6; i++) yield return null;
                bool gone = !PickerShown;
                // With a box selected the sticks move the box, not the body.
                Vector3 bodyAt = m_Body.position; bool movesBox = true;
                if (m_Viewer != null) { var vAt = m_Viewer.position; MoveBox(Vector3.up * 0.05f); movesBox = (m_Viewer.position - vAt).y > 0.049f && m_Body.position == bodyAt; MoveBox(-Vector3.up * 0.05f); }
                Check(grid && fades && gone && movesBox, $"A shows the STYLE strip on the right stick ({grid}), it fades by itself after {PickerSecs} s ({fades}) and goes with the controller ({gone}); a selected box moves alone ({movesBox})");
            }
            // Round 16d: a stick never stops a sequence; the stick grid waits for the menus to close; Y's LEARN strip starts and ends one.
            {
                int se = m_Scenarios.FindIndex(x => x.Id == "seeing");
                StartStory(se); for (int i = 0; i < 10; i++) yield return null;
                float c0 = m_Story.Clock; int row0 = GridRow, lens0 = m_Lens;
                while (GridRow != 2) GridMoveRow(1);
                GridStep(1); for (int i = 0; i < 10; i++) yield return null;
                bool keeps = m_StoryActive && m_Story.Clock >= c0;
                SetLens(lens0); while (GridRow != row0) GridMoveRow(1);
                StopStory(); for (int i = 0; i < 4; i++) yield return null;
                bool wasOpen = HandOpen; HandOpen = true; bool gated = !MenusHidden; HandOpen = wasOpen;
                OpenLearn(); m_LearnIdx = se; LearnStep(1);   // to SEEING (index se + 1)
                for (int i = 0; i < 300 && !m_StoryActive; i++) yield return null;
                bool learnStarts = m_StoryActive && m_StorySource == m_Scenarios[se];
                m_LearnIdx = 1; LearnStep(-1);                // to EXPLORE
                for (int i = 0; i < 300 && m_StoryActive; i++) yield return null;
                bool learnEnds = !m_StoryActive;
                var tw = ThickWire(0); bool thick = tw != null && tw.vertexCount >= 12 * 8 && tw.bounds.size.x > 0.9f && tw.bounds.size.x < 1.05f;
                Check(keeps && gated && learnStarts && learnEnds && thick,
                      $"a stick step during a sequence keeps it playing ({keeps}); the stick grid waits for the menus to close ({gated}); LEARN starts SEEING ({learnStarts}) and EXPLORE ends it ({learnEnds}); thick white shape outlines ({thick})");
            }
            // Round 16c (owner: "the grab symbol is on the wrong side ... mirrored ... make sure it's a Meta Quest 3 controller, render it,
            // match it with the controller"): both controllers held in front of you, their icons and words, from the eye and from above.
            {
                var eyeT = Camera.main != null ? Camera.main.transform : cam.transform;
                Vector3 f = Vector3.ProjectOnPlane(eyeT.forward, Vector3.up).normalized, r = Vector3.Cross(Vector3.up, f);
                Vector3 c = eyeT.position + f * 0.36f - Vector3.up * 0.3f;
                var hold = Quaternion.LookRotation(f, Vector3.up) * Quaternion.Euler(-25f, 0f, 0f);
                Hands.SimulateLeftHand(c - r * 0.1f, hold); Hands.SimulateRightHand(c + r * 0.1f, hold);
                for (int i = 0; i < 12; i++) yield return null;
                cam.fieldOfView = 30f; cam.transform.position = eyeT.position; cam.transform.LookAt(c); yield return null; Shot("controllers", 1600, 1000);
                cam.transform.position = c + Vector3.up * 0.32f - f * 0.06f; cam.transform.LookAt(c, f); yield return null; Shot("controllers-top", 1600, 1000);
                cam.transform.position = c + f * 0.3f + Vector3.up * 0.05f; cam.transform.LookAt(c); yield return null; Shot("controllers-front", 1600, 1000);
                if (m_Guide != null)
                    foreach (var (mdl, sd) in new[] { (m_Guide.LeftModel, 0), (m_Guide.RightModel, 1) })
                    {
                        if (mdl == null) continue;
                        var sb = new System.Text.StringBuilder($"[CubeSelfTest] controller {(sd == 0 ? "LEFT" : "RIGHT")} (user's right = +): ");
                        for (int ctl = 0; ctl < 5; ctl++)
                        {
                            var bn = AnatomyControllerGuide.FindControl(mdl, sd, ctl); if (bn == null) { sb.Append($"{ctl}: none  "); continue; }
                            Vector3 w = bn.position - mdl.position;
                            sb.Append($"{(ctl == 0 ? "trigger" : ctl == 1 ? "grip" : ctl == 2 ? "stick" : ctl == 3 ? (sd == 0 ? "X" : "A") : (sd == 0 ? "Y" : "B"))} side {Vector3.Dot(w, r) * 100f:+0.0;-0.0} up {w.y * 100f:+0.0;-0.0} fwd {Vector3.Dot(w, f) * 100f:+0.0;-0.0} cm  ");
                        }
                        Debug.Log(sb.ToString());
                    }
                bool both = m_Guide != null && m_Guide.LeftModel != null && m_Guide.RightModel != null && m_Guide.LeftModel.gameObject.activeInHierarchy && m_Guide.RightModel.gameObject.activeInHierarchy;
                Hands.StopSimulateRight(); for (int i = 0; i < 4; i++) yield return null;
                Check(both, "both controller models shown with their guide (controllers*.png)");
            }
            // Round 16: SEE-THROUGH HOLLOW makes the explained parts glass too (owner: "if I choose even hollow, the opaque still is opaque").
            {
                int se = m_Scenarios.FindIndex(x => x.Id == "seeing");
                StartStory(se); int was = StorySeeLevel; StorySeeLevel = 3; for (int i = 0; i < 8; i++) yield return null;
                bool hollow = SeeLevelNames[3] == "HOLLOW" && Shader.GetGlobalFloat("_StoryActiveGlass") > 0.5f && m_Systems[0].Story.renderQueue > 2500;
                StorySeeLevel = 2; for (int i = 0; i < 4; i++) yield return null;
                bool back = Shader.GetGlobalFloat("_StoryActiveGlass") < 0.5f && m_Systems[0].Story.renderQueue < 2500;
                StorySeeLevel = was; StopStory();
                Check(hollow && back, $"SEE-THROUGH HOLLOW: the explained parts are glass ({hollow}); back to DENSE they are solid again ({back})");
            }
            m_HoldSize = false;

            // CELLULAR begin (0.3.0): the film's checks, with the size audit (AnatomyCubeCellularTest)
            yield return CellularChecks(prefix);
            yield return MechChecks(prefix);   // CELLULAR-MECH: the mechanism library's checks
            // CELLULAR end

            // One overview of the whole context body with the lens on the chest.
            Put(new Vector3(-0.02f, 1.28f, 0.03f), 0.18f);
            for (int i = 0; i < 40; i++) yield return null;
            cam.transform.position = BodyT.TransformPoint(new Vector3(-0.5f, 1.1f, 1.6f)); cam.transform.LookAt(BodyT.TransformPoint(new Vector3(0f, 0.95f, 0f)));
            cam.fieldOfView = 60f; yield return null;
            var ov = Grab(); File.WriteAllBytes($"{prefix}-overview.png", ov.EncodeToPNG()); Destroy(ov);
            Debug.Log($"[CubeSelfTest] DONE failures={SelfTestFailures}");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#else
            Application.Quit();
#endif
        }

        static bool NarrationInSync(AnatomyCubeStory.Scenario run)
        {
            float lastEnd = -1f; bool any = false;
            var narrated = new List<AnatomyCubeStory.Beat>();
            foreach (var b in run.Beats) if (!string.IsNullOrEmpty(b.Say)) narrated.Add(b);
            narrated.Sort((a, b) => a.Start.CompareTo(b.Start));
            foreach (var b in narrated)
            {
                any = true;
                if (b.Start < lastEnd - 0.01f) return false;
                lastEnd = b.Start + (b.VoiceLength > 0f ? b.VoiceLength : AnatomyCubeStory.ReadingTime(b.Say));
            }
            return !any || lastEnd <= run.Period + 0.01f;
        }

        /// <summary>
        /// The owner's report: "When I click/select the model it lifts; the model jumps around".
        /// Replays clicks, grips and drags through the real input path with the XR rig offset
        /// from the world origin, and asserts the body's pose exactly.
        /// </summary>
        IEnumerator StabilityReplay()
        {
            var rig = new GameObject("Test rig offset").transform; rig.position = new Vector3(0.3f, 1.1f, -0.4f);
            var aim = new GameObject("Test aim").transform; aim.SetParent(rig, true);
            var grip = new GameObject("Test grip").transform; grip.SetParent(rig, true);
            var other = new GameObject("Test other grip").transform; other.SetParent(rig, true);
            RecenterBody(); PlaceCubeNearBody();
            m_Cube.position = BodyT.TransformPoint(new Vector3(0.45f, 1.6f, 0.5f));   // lens off the body, so rays hit the body
            m_Size = 0.10f; m_Cube.localScale = Vector3.one * m_Size;

            Vector3 p0 = m_Body.position; Quaternion r0 = m_Body.rotation; float s0 = BodyScale;
            float PosErr() => Vector3.Distance(p0, m_Body.position);
            float RotErr() => Quaternion.Angle(r0, m_Body.rotation);
            Vector3 chest = BodyT.TransformPoint(new Vector3(0f, 1.2f, 0f));
            aim.position = chest + BodyT.forward * 0.7f + Vector3.up * 0.1f;
            aim.rotation = Quaternion.LookRotation(chest - aim.position, Vector3.up);
            grip.position = aim.position; grip.rotation = aim.rotation;
            var st = new XrHands.HandState { Tracked = true };
            var ctl = new HandCtl();

            // 1. Twenty clicks with hand tremor inside the dead zone: the body must not move at all.
            var rng = new System.Random(7);
            float J() => (float)(rng.NextDouble() - 0.5);
            int clicks = 0;
            for (int n = 0; n < 20; n++)
            {
                st.Trigger = 1f; UpdateHand(ctl, st, aim, grip, true, false, 0.014f, false);
                bool pressedBody = ctl.Mode == Hold.BodyRay; if (pressedBody) clicks++;
                var basePos = aim.position; var baseRot = aim.rotation;
                for (int f = 0; f < 4; f++)
                {
                    aim.position = basePos + new Vector3(J(), J(), J()) * 0.008f;
                    aim.rotation = baseRot * Quaternion.Euler(J() * 1.2f, J() * 1.2f, 0f);
                    UpdateHand(ctl, st, aim, grip, false, false, 0.014f, false);
                }
                st.Trigger = 0f; UpdateHand(ctl, st, aim, grip, false, false, 0.014f, false);
                aim.position = basePos; aim.rotation = baseRot;
                yield return null;
            }
            Check(clicks == 20 && PosErr() < 1e-5f && RotErr() < 1e-3f && Mathf.Approximately(BodyScale, s0),
                $"20 clicks on the body with tremor: body moved {PosErr() * 1000f:F3} mm, turned {RotErr():F4} deg (spotlight '{StructureName(SpotId)}')");
            SetSpot(0);

            // 2. Grip held still while the wrist twists and pitches past vertical: no motion.
            st.Grip = 1f; UpdateHand(ctl, st, aim, grip, false, true, 0.014f, false);
            Check(ctl.Mode == Hold.BodyGrip, "grip takes the body");
            for (int f = 0; f <= 30; f++)
            {
                grip.rotation = Quaternion.Euler(-100f * f / 30f, 70f * f / 30f, 40f * f / 30f);
                UpdateHand(ctl, st, aim, grip, false, false, 0.014f, false);
            }
            Check(PosErr() < 1e-5f && RotErr() < 1e-3f, $"wrist twist 70 deg + pitch past vertical while gripping: body moved {PosErr() * 1000f:F3} mm, turned {RotErr():F4} deg");
            // 3. Then the hand moves 10 cm sideways and 5 cm up: the body follows exactly 1:1.
            Vector3 move = BodyT.right * 0.10f + Vector3.up * 0.05f;
            for (int f = 1; f <= 10; f++) { grip.position += move / 10f; UpdateHand(ctl, st, aim, grip, false, false, 0.014f, false); }
            float follow = Vector3.Distance(m_Body.position - p0, move);
            Check(follow < 1e-4f && RotErr() < 1e-3f, $"grip carry is 1:1: error {follow * 1000f:F3} mm, rotation {RotErr():F4} deg");
            st.Grip = 0f; UpdateHand(ctl, st, aim, grip, false, false, 0.014f, false);
            Vector3 afterGrip = m_Body.position;
            for (int f = 0; f < 10; f++) UpdateHand(ctl, st, aim, grip, false, false, 0.014f, false);
            Check(Vector3.Distance(afterGrip, m_Body.position) < 1e-6f, "released body stays where it was put");

            // 4. Ray drag: past the dead zone the body follows the ray point, with no jump at the start.
            p0 = m_Body.position;
            aim.position = chest + move + BodyT.forward * 0.7f + Vector3.up * 0.1f;
            aim.rotation = Quaternion.LookRotation(chest + move - aim.position, Vector3.up);
            st.Trigger = 1f; UpdateHand(ctl, st, aim, grip, true, false, 0.014f, false);
            bool dragArmed = ctl.Mode == Hold.BodyRay;
            aim.position += BodyT.right * 0.02f; UpdateHand(ctl, st, aim, grip, false, false, 0.014f, false);   // crosses the dead zone
            float jump = Vector3.Distance(p0, m_Body.position);
            for (int f = 0; f < 10; f++) { aim.position += BodyT.right * 0.005f; UpdateHand(ctl, st, aim, grip, false, false, 0.014f, false); }
            Vector3 drag = m_Body.position - p0;
            st.Trigger = 0f; UpdateHand(ctl, st, aim, grip, false, false, 0.014f, false);
            Check(dragArmed && jump < 1e-5f && Mathf.Abs(Vector3.Dot(drag, BodyT.right) - 0.05f) < 1e-3f && Mathf.Abs(drag.y) < 1e-3f,
                $"ray drag: no jump at start ({jump * 1000f:F3} mm), followed {Vector3.Dot(drag, BodyT.right) * 100f:F2} cm sideways (expect 5.00), {drag.y * 1000f:F2} mm vertical");

            // 5. Round 13 (owner: "I'm unable to move the cube using hand"): a tracked hand's INDEX pinch carries the lens; a short
            // pinch only selects it; two pinching hands carry it and pull it bigger. (All in one frame: the live input loop would
            // reset these hand states on the next one.)
            {
                var hs = new XrHands.HandState { Tracked = true, Source = HandSource.Hand };
                var hc = new HandCtl();
                Vector3 lens = BodyT.TransformPoint(new Vector3(0.45f, 1.6f, 0.5f)); m_Cube.position = lens; m_Size = 0.10f; m_Cube.localScale = Vector3.one * m_Size;
                aim.position = lens - BodyT.forward * 0.5f + BodyT.right * 0.05f; aim.rotation = Quaternion.LookRotation(lens - aim.position, Vector3.up);
                grip.position = aim.position; grip.rotation = aim.rotation;
                bool wasSel = LensSelected;
                hs.Trigger = 1f; UpdateHand(hc, hs, aim, grip, true, false, 0.014f, false); bool took = hc.Mode == Hold.Lens;
                hs.Trigger = 0f; UpdateHand(hc, hs, aim, grip, false, false, 0.014f, false);
                bool tapSelects = took && LensSelected != wasSel && Vector3.Distance(m_Cube.position, lens) < 1e-5f;
                Vector3 l0 = m_Cube.position;
                hs.Trigger = 1f; UpdateHand(hc, hs, aim, grip, true, false, 0.014f, false);
                for (int f = 1; f <= 10; f++) { aim.position += BodyT.right * 0.01f; grip.position = aim.position; UpdateHand(hc, hs, aim, grip, false, false, 0.014f, false); }
                float carried = Vector3.Dot(m_Cube.position - l0, BodyT.right);
                hs.Trigger = 0f; UpdateHand(hc, hs, aim, grip, false, false, 0.014f, false);
                Vector3 put = m_Cube.position; UpdateHand(hc, hs, aim, grip, false, false, 0.014f, false);
                bool stays = hc.Mode == Hold.None && Vector3.Distance(put, m_Cube.position) < 1e-6f;
                // Two hands, 30 cm apart, both pinching the lens, then pulled to 50 cm.
                var aimL = new GameObject("Test aim L").transform; var aimR = new GameObject("Test aim R").transform;
                lens = m_Cube.position; float size0 = RequestedSize;
                aimL.position = lens - BodyT.forward * 0.45f - BodyT.right * 0.15f; aimR.position = lens - BodyT.forward * 0.45f + BodyT.right * 0.15f;
                aimL.rotation = Quaternion.LookRotation(lens - aimL.position, Vector3.up); aimR.rotation = Quaternion.LookRotation(lens - aimR.position, Vector3.up);
                m_LeftCtl.Mode = m_RightCtl.Mode = Hold.None; hs.Trigger = 1f;   // both hands pinching
                UpdateHand(m_LeftCtl, hs, aimL, aimL, true, false, 0.014f, false); UpdateHand(m_RightCtl, hs, aimR, aimR, true, false, 0.014f, false);
                bool both = m_LeftCtl.Mode == Hold.Lens && m_RightCtl.Mode == Hold.Lens;
                TwoHandLens(aimL, aimR);
                aimL.position -= BodyT.right * 0.10f; aimR.position += BodyT.right * 0.10f;
                UpdateHand(m_LeftCtl, hs, aimL, aimL, false, false, 0.014f, false); UpdateHand(m_RightCtl, hs, aimR, aimR, false, false, 0.014f, false);
                TwoHandLens(aimL, aimR);
                float grow = RequestedSize / Mathf.Max(size0, 1e-4f);
                m_LeftCtl.Mode = m_RightCtl.Mode = Hold.None; m_TwoLens = false; RequestedSize = size0;
                Destroy(aimL.gameObject); Destroy(aimR.gameObject);
                Check(tapSelects && carried > 0.075f && carried < 0.1001f && stays && both && Mathf.Abs(grow - 5f / 3f) < 0.05f,
                    $"hand: a short pinch selects ({tapSelects}); pinch and move carries the lens {carried * 100f:F1} cm of 10 (1:1 after the 1.5 cm dead zone); let go and it stays ({stays}); two pinches ({both}) pulled 30 -> 50 cm size it x{grow:F2} (expect 1.67)");
            }
            Check(RotErr() < 1e-3f, "ray drag never rotates the body");

            // 5. Two hands: the distance resizes the body about the midpoint, no rotation.
            var ctl2 = new HandCtl { Left = true }; var st2 = new XrHands.HandState { Tracked = true, Grip = 1f };
            grip.position = chest + BodyT.forward * 0.5f + BodyT.right * 0.1f; other.position = chest + BodyT.forward * 0.5f - BodyT.right * 0.1f;
            st.Grip = 1f;
            UpdateHand(ctl, st, aim, grip, false, true, 0.014f, false);
            UpdateHand(ctl2, st2, aim, other, false, true, 0.014f, true);
            // TwoHands reads the controllers' own HandCtl; drive it through them.
            m_LeftCtl.Mode = Hold.BodyGrip; m_RightCtl.Mode = Hold.BodyGrip;
            TwoHands(other, grip);
            for (int f = 1; f <= 10; f++)
            {
                grip.position += BodyT.right * 0.01f; other.position -= BodyT.right * 0.01f;
                TwoHands(other, grip);
            }
            m_LeftCtl.Mode = Hold.None; m_RightCtl.Mode = Hold.None; m_TwoHand = false;
            Check(Mathf.Abs(BodyScale - 2f * s0) < 0.01f && RotErr() < 1e-3f, $"two-hand resize: scale {BodyScale:F3} (expect 2.000), rotation {RotErr():F4} deg");

            // 6. The lens: the GRIP on it from 60 cm picks it up and carries it (round 10: the trigger only selects).
            ScaleBody(1f / BodyScale, BodyCentre);
            RecenterBody(); PlaceCubeNearBody(); m_Size = 0.12f; m_Cube.localScale = Vector3.one * m_Size;
            Vector3 start = m_Cube.position;
            aim.position = start + BodyT.forward * 0.6f + Vector3.up * 0.05f;
            aim.rotation = Quaternion.LookRotation(start - aim.position, Vector3.up);
            grip.position = aim.position;
            var ls = new XrHands.HandState { Tracked = true, Grip = 1f };
            var lc = new HandCtl();
            Vector3 bodyBefore = m_Body.position;
            SelectLens(false);
            UpdateHand(lc, ls, aim, grip, false, true, 0.016f, false);
            bool picked = lc.Mode == Hold.Lens;
            Vector3 dragStart = m_Cube.position;
            aim.position += Vector3.right * 0.2f; grip.position = aim.position;
            UpdateHand(lc, ls, aim, grip, false, false, 0.016f, false);
            float moved = Vector3.Distance(dragStart, m_Cube.position);
            ls.Grip = 0f; UpdateHand(lc, ls, aim, grip, false, false, 0.016f, false);
            Check(picked && Mathf.Abs(moved - 0.2f) < 1e-3f && m_Body.position == bodyBefore && LensSelected && lc.Mode == Hold.None,
                $"the grip carries the lens {moved * 100f:F1} cm (expect 20), leaves the body alone, makes the lens the active box and lets go with the grip");
            // A trigger press on the lens selects it and does not pick it up (round 10).
            SelectLens(false);
            ls = new XrHands.HandState { Tracked = true, Trigger = 1f };
            Vector3 beforeTrig = m_Cube.position;
            UpdateHand(lc, ls, aim, grip, true, false, 0.016f, false);
            aim.position += Vector3.right * 0.1f; UpdateHand(lc, ls, aim, grip, false, false, 0.016f, false);
            bool trigSel = LensSelected && lc.Mode != Hold.Lens && Vector3.Distance(beforeTrig, m_Cube.position) < 1e-6f;
            ls.Trigger = 0f; UpdateHand(lc, ls, aim, grip, false, false, 0.016f, false); aim.position -= Vector3.right * 0.1f;
            Check(trigSel, "the trigger on the lens selects it and never moves it");
            // The grip on the panel glass picks the panel up and moves it; letting go of the grip drops it (round 10).
            {
                var mt = m_Menu.transform; Vector3 panel0 = mt.position;
                var pa = new GameObject("panel aim").transform;
                pa.position = mt.position - mt.forward * 0.4f + mt.up * (PanelH * 0.5f - 0.2f) + mt.right * 0.05f;
                pa.rotation = Quaternion.LookRotation(mt.forward, mt.up);
                var pc = new HandCtl(); var ps = new XrHands.HandState { Tracked = true, Grip = 1f };
                UpdateHand(pc, ps, pa, pa, false, true, 0.016f, false);
                bool held = pc.Mode == Hold.Panel;
                pa.position += Vector3.up * 0.1f; UpdateHand(pc, ps, pa, pa, false, false, 0.016f, false);
                float lifted = mt.position.y - panel0.y;
                ps.Grip = 0f; UpdateHand(pc, ps, pa, pa, false, false, 0.016f, false);
                Check(held && Mathf.Abs(lifted - 0.1f) < 0.01f && pc.Mode == Hold.None, $"the grip on the panel moves it ({lifted * 100f:F1} cm for 10) and lets go with the grip");
                mt.position = panel0; if (pc.Ray != null) Destroy(pc.Ray.gameObject); Destroy(pa.gameObject);
            }

            // 7. Selected lens: the left stick steps the style, then (row down) the colouring.
            SelectLens(false);
            Vector3 lensBefore = m_Cube.position;
            ls.Trigger = 1f; UpdateHand(lc, ls, aim, grip, true, false, 0.016f, false);
            ls.Trigger = 0f; UpdateHand(lc, ls, aim, grip, false, false, 0.016f, false);
            bool clickSelected = LensSelected && Vector3.Distance(lensBefore, m_Cube.position) < 1e-6f;
            int s0Style = Style, s0Seg = Segment;
            GridStick(new Vector2(1f, 0f), 0.016f); GridStick(Vector2.zero, 0.016f); GridStick(new Vector2(1f, 0f), 0.016f); GridStick(Vector2.zero, 0.016f);
            int afterStyle = Style;
            GridStick(new Vector2(0f, -1f), 0.016f); GridStick(Vector2.zero, 0.016f); GridStick(new Vector2(1f, 0f), 0.016f); GridStick(Vector2.zero, 0.016f);
            Check(clickSelected && afterStyle == (s0Style + 2) % StyleNames.Length && GridRow == 1 && Segment == (s0Seg + 1) % SegmentNames.Length,
                $"click selects the lens without moving it; left stick: style {StyleNames[s0Style]} -> {StyleNames[afterStyle]}, row -> {GridRows[GridRow]}, colour -> {SegmentNames[Segment]}");
            GridMoveRow(-1); SetStyle(0); SetSegment(0); SelectLens(false);

            foreach (var c in new[] { ctl, ctl2, lc }) if (c.Ray != null) Destroy(c.Ray.gameObject);
            Destroy(rig.gameObject);
            RecenterBody(); PlaceCubeNearBody();
            yield return null;
        }
    }
}
