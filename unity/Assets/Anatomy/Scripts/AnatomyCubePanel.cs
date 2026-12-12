using System;
using System.Collections;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// The minimal panel (round 8, owner, 1 Nov 2026: "less cluttered, easy, minimal ... none of the functionality is to be
    /// compromised, but effectively packed into interfaces"; chosen layout: concept F's face with concept E's fly-out).
    ///
    /// The face shows about ten controls: the header (title / drag, ROOM, RESET, settings), the EXPLORE / BODY /
    /// WHAT HAPPENS switch and, on EXPLORE, five big tissue buttons + MORE, one LOOK row, the lens SIZE slider and ENLARGE.
    /// Everything else is one press deeper, in the fly-out beside the panel (MORE tissue, every LOOK, every LENS option,
    /// the ROOM ring of round sky pictures) or on the SETTINGS page. Nothing was removed except the SHOW cycler (by request).
    /// Checklist: Docs/AnatomyCube-UI-rework.md.
    /// ARCHIVED in 0.2.63: the face (BuildFaceHeader, BuildExplorePage, BuildBodyPage, BuildSettingsPage) is no longer built - the
    /// main panel carries the hand menu itself (AnatomyCubeMainPanel). The fly-out sheets and the room pictures below are still made.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public const int SettingsPage = 8;
        public const int FlyMore = 0, FlyLook = 1, FlyLens = 2, FlyRoom = 3;
        public int FlyPage { get; private set; } = -1;
        static readonly string[] FlyNames = { "MORE TISSUE", "LOOK", "LENS", "ROOM" };
        static readonly System.Collections.Generic.List<float> s_BoxMarks = new System.Collections.Generic.List<float> { 0f, 0.5f, 1f };

        /// <summary>Open a fly-out page beside the panel; the same page again closes it.</summary>
        public void OpenFly(int page)
        {
            if (m_Detail == null) return;
            bool close = DetailOpen && FlyPage == page;
            FlyPage = close ? -1 : page;
            DetailOpen = !close;
            m_Detail.gameObject.SetActive(DetailOpen);
            if (DetailOpen) { m_Detail.SetPage(page); if (page == FlyRoom) RefreshRoomThumbs(); }
        }

        bool FlyOn(int page) => DetailOpen && FlyPage == page;

        // The face's five tissues: BONE, MUSCLE, VESSELS (arteries + veins together), NERVES, ORGANS.
        static readonly (string name, int[] groups, string icon)[] FaceTissue =
        {
            ("BONE", new[] { 0 }, "bone"), ("MUSCLE", new[] { 2 }, "muscle"), ("VESSELS", new[] { 4, 5 }, "vessels"),
            ("NERVES", new[] { 7 }, "nerves"), ("ORGANS", new[] { 8 }, "organs"),
        };

        int FaceCats(int k) { int c = 0; foreach (int g in FaceTissue[k].groups) c |= TissueGroups[g].cats; return c; }
        bool FaceOn(int k) { int c = FaceCats(k); return (TissueCats & c) == c; }
        void FaceToggle(int k) { EnterCube(); int c = FaceCats(k); SetCats(FaceOn(k) ? TissueCats & ~c : TissueCats | c); }

        /// <summary>
        /// Round 10 (owner: "explore body: the cube did not activate"; "two products ... keep them clearly separate"): the cube's
        /// controls bring the cube back. A running HOW IT WORKS sequence stops (it hides the lens), a hidden lens shows again,
        /// and a lens that has wandered off the body comes back onto the chest. (Round 5 let tissue buttons filter a running
        /// sequence; with the two separated, the sequence's own page holds its controls.)
        /// </summary>
        void EnterCube()
        {
            if (m_StoryActive) { StopStory(); Notify("HOW IT WORKS stopped: back to the anatomy cube", false); }
            if (LensHidden) LensHidden = false;
            if (m_Body != null)
            {
                var local = BodyT.InverseTransformPoint(m_Cube.position); var pad = Vector3.one * 0.15f;
                if (local.x < m_BodyMin.x - pad.x || local.y < m_BodyMin.y - pad.y || local.z < m_BodyMin.z - pad.z
                    || local.x > m_BodyMax.x + pad.x || local.y > m_BodyMax.y + pad.y || local.z > m_BodyMax.z + pad.z) PlaceCubeNearBody();
            }
        }

        // Lens size on a log scale between the smallest and the largest a person would ask for.
        const float SizeLo = 0.04f, SizeHi = 0.40f;
        float LensSizeFraction => Mathf.InverseLerp(Mathf.Log(SizeLo), Mathf.Log(SizeHi), Mathf.Log(Mathf.Clamp(RequestedSize, SizeLo, SizeHi)));
        void SetLensSizeFraction(float f) { RequestedSize = Mathf.Exp(Mathf.Lerp(Mathf.Log(SizeLo), Mathf.Log(SizeHi), Mathf.Clamp01(f))); }

        /// <summary>Header, status and mode switch. Returns the top of the page area.</summary>
        float BuildFaceHeader(float W, float H)
        {
            float y = H / 2 - 0.028f;
            var handle = m_Menu.Add("ANATOMY CUBE", -0.098f, y, 0.124f, null, null, null, 0.03f, AnatomyCubeMenu.Kind.Handle); handle.Drag = true;
            T(handle, "Point here and hold the trigger to move the panel.");
            T(m_Menu.Add("ROOM", 0.0f, y, 0.062f, () => OpenFly(FlyRoom), () => FlyOn(FlyRoom), null, 0.03f, AnatomyCubeMenu.Kind.Choice, "skin-glass"),
              "ROOM: your real room (passthrough) or a calm VR place. Opens the pictures beside the panel.");
            T(m_Menu.Add("RESET", 0.066f, y, 0.058f, RecenterAll, null, null, 0.03f, AnatomyCubeMenu.Kind.Action),
              "RESET POSITION: the body, the lens and this panel back in front of you.");
            T(HelpGear(m_Menu.Add("?", 0.115f, y, 0.03f, () => m_Menu.SetPage(m_Menu.CurrentPage == SettingsPage ? 0 : SettingsPage), () => m_Menu.CurrentPage == SettingsPage, null, 0.03f, AnatomyCubeMenu.Kind.Round, "gear")),
              "HELP: take the tour again, controller labels, settings, credits.");
            // Round 12 (owner: "I cannot close the main menu once it opens"): its own close button. The hand menu has
            // everything; ? HELP > BIG PANEL there brings this panel back.
            T(m_Menu.Add("x", 0.151f, y, 0.03f, () => SetBigPanel(false), null, null, 0.03f, AnatomyCubeMenu.Kind.Round),
              "CLOSE this panel. Everything is on the hand menu (MENU on your left wrist); its HELP page has BIG PANEL to bring it back.");
            y -= 0.026f; m_Menu.StatusLine(y);
            m_Menu.Status = () =>
            {
                string s = !Ready ? m_Status : m_StoryActive ? $"<color=#9FE8FF>PLAYING: {m_StorySource?.Name}</color>" : "point and pull the trigger. Hover 2 s: what a button does";
                return Time.unscaledTime < m_NoticeUntil ? m_Notice : s;
            };
            y -= 0.02f; m_Menu.MeterBar(y);
            m_Menu.Meter = MeterReading;
            y -= 0.032f;
            var Tb = AnatomyCubeMenu.Kind.Tab;
            T(m_Menu.Add("EXPLORE", -0.1055f, y, 0.1f, () => { EnterCube(); m_Menu.SetPage(0); }, () => m_Menu.CurrentPage == 0, null, 0.034f, Tb),
              "EXPLORE: the anatomy cube - what the lens shows, how it looks, its size. (Stops a running HOW IT WORKS sequence.)");
            T(m_Menu.Add("BODY", 0f, y, 0.1f, () => m_Menu.SetPage(1), () => m_Menu.CurrentPage == 1, null, 0.034f, Tb),
              "BODY: the skeleton and skin around the lens, turning and sizing the body.");
            T(m_Menu.Add("HOW IT WORKS", 0.1055f, y, 0.1f, () => m_Menu.SetPage(2), () => m_Menu.CurrentPage == 2, null, 0.034f, Tb),
              "HOW IT WORKS: narrated sequences on the real anatomy (touch, heartbeat, breathing ...).");
            // Round 10 (owner: "effectively two products ... keep them clearly separate in the app and UI"): a divider
            // between the cube's tabs and HOW IT WORKS.
            m_Menu.Quad("Tab divider", new Vector3(0.0528f, y, -0.0062f), new Vector2(0.0016f, 0.03f), new Color(1f, 1f, 1f, 0.55f));
            m_Menu.BakeIcons(-1);   // the header's icons (ROOM)
            return y - 0.04f;
        }

        /// <summary>The glass of a page ends just under its last row (top-anchored).</summary>
        static void FitPage(AnatomyCubeMenu m, int page, float bottom) => m.PageHeight[page] = m.Height / 2f - bottom + 0.016f;

        void BuildExplorePage(float top)
        {
            m_Menu.AddPage = 0; float y = top;
            m_Menu.Heading("SHOW", y + 0.004f, -0.12f, 0.08f, TMPro.TextAlignmentOptions.Left);
            y -= 0.03f;
            for (int k = 0; k < 6; k++)
            {
                float x = (k % 3 - 1) * 0.106f;
                if (k < 5)
                {
                    int t = k;
                    T(m_Menu.Add(FaceTissue[k].name, x, y, 0.102f, () => FaceToggle(t), () => FaceOn(t), null, 0.042f, AnatomyCubeMenu.Kind.Choice, FaceTissue[k].icon),
                      FaceTissue[k].name + " on / off inside the lens. MORE: every kind, ALL / NONE, presets.");
                }
                else T(m_Menu.Add("MORE", x, y, 0.102f, () => OpenFly(FlyMore), () => FlyOn(FlyMore), null, 0.042f, AnatomyCubeMenu.Kind.Choice, "all-tissue"),
                       "MORE: joints, fascia, lymph, skin, every finer kind, ALL / NONE, and presets, beside the panel.");
                if (k % 3 == 2) y -= 0.047f;
            }
            y -= 0.006f;
            m_Menu.Heading("LOOK", y + 0.004f, -0.12f, 0.08f, TMPro.TextAlignmentOptions.Left);
            y -= 0.03f;
            var R = AnatomyCubeMenu.Kind.Round;
            T(m_Menu.Add("<", -0.15f, y, 0.028f, () => SetStyle((Style + StyleNames.Length - 1) % StyleNames.Length), null, null, 0.028f, R), "The previous style.");
            var look = m_Menu.Add("LOOK", 0f, y, 0.25f, () => OpenFly(FlyLook), () => FlyOn(FlyLook), () => StyleNames[Style] + "   <alpha=#88>" + ColourShort[Segment], 0.042f, AnatomyCubeMenu.Kind.Choice);
            m_LookSwatch = look;
            T(look, "LOOK: the style and the colours. Press for every style, colouring and the cuts; < > step the style.");
            T(m_Menu.Add(">", 0.15f, y, 0.028f, () => SetStyle((Style + 1) % StyleNames.Length), null, null, 0.028f, R), "The next style.");
            y -= 0.05f;
            m_Menu.LiveLine(() => $"LENS   <b>{m_Size * 100f:0} cm</b>" + (LensLimited ? $"  <alpha=#88>(asked {RequestedSize * 100f:0}: the frame budget)" : ""),
                y + 0.004f, 0.0078f, 0.02f, AnatomyCubeMenu.CubeGlass.SubInk);
            y -= 0.026f;
            T(m_Menu.Add("-", -0.15f, y, 0.026f, () => SetLensSizeFraction(LensSizeFraction - 0.1f), null, null, 0.026f, R), "Smaller lens.");
            T(m_Menu.Slider(0f, y, 0.25f, 0.009f, () => LensSizeFraction, SetLensSizeFraction, null),
              "LENS SIZE: drag. The frame budget may keep it smaller than asked: denser tissue, smaller lens.");
            T(m_Menu.Add("+", 0.15f, y, 0.026f, () => SetLensSizeFraction(LensSizeFraction + 0.1f), null, null, 0.026f, R), "Bigger lens.");
            y -= 0.044f;
            T(m_Menu.Add("ENLARGE", -0.0535f, y, 0.196f, ToggleEnlarge, () => Remote, () => Remote ? "ENLARGED" : "ENLARGE", 0.044f, AnatomyCubeMenu.Kind.Toggle),
              "ENLARGE: what the lens holds, magnified in a box beside the body. Grab the box to move it and turn it with your hand. Press again to bring it back into the body.");
            T(m_Menu.Add("LENS OPTIONS", 0.1015f, y, 0.1f, () => OpenFly(FlyLens), () => FlyOn(FlyLens), null, 0.044f, AnatomyCubeMenu.Kind.Choice),
              "LENS OPTIONS: shape, slice direction, filled cuts, the enlarged box.");
            FitPage(m_Menu, 0, y - 0.022f);
            m_Menu.BakeIcons(0);
        }
        AnatomyCubeMenu.Button m_LookSwatch;

        void BuildBodyPage(float top)
        {
            var K = AnatomyCubeMenu.Kind.Choice;
            m_Menu.AddPage = 1; float y = top;
            string[] viewTips = { "SKELETON: the whole skeleton around you; full detail inside the lens.", "ALL MESHES: the skeleton and glass skin around you, every tissue in the lens.", "LENS ONLY: nothing but the lens content." };
            string[] skinTips = { "No skin.", "Glass skin: see-through, rim-lit. Costs frame time.", "Solid skin: hides the inside except through the lens." };
            m_Menu.Heading("AROUND THE LENS", y + 0.004f, -0.09f, 0.14f, TMPro.TextAlignmentOptions.Left); y -= 0.03f;
            for (int k = 0; k < 3; k++) { int v = k; T(m_Menu.Add(ViewNames[k], (k - 1.5f) * 0.080f, y, 0.077f, () => { StopStory(); SetView(v); }, () => View == v, null, 0.04f, K), viewTips[k]); }
            T(m_Menu.Add("BP3D", 0.120f, y, 0.077f, ToggleParts, () => View == PartsView || m_PartsWanted, null, 0.04f, K), PartsTip);
            y -= 0.045f;
            for (int k = 0; k < 3; k++) { int v = k; T(m_Menu.Add(SkinNames[k], (k - 1) * 0.106f, y, 0.102f, () => { m_StorySkinAuto = false; SetSkin(v); }, () => Skin == v, null, 0.04f, K, SkinIcons[k]), skinTips[k]); }
            y -= 0.045f;
            T(m_Menu.Add("GLASS BONES", -0.0775f, y, 0.15f, () => SetGlassBones(!GlassBones), () => GlassBones, null, 0.036f, AnatomyCubeMenu.Kind.Toggle),
              "GLASS BONES: the skeleton turns see-through and rim-lit.");
            T(m_Menu.Add("SIDES L / R", 0.0775f, y, 0.15f, () => SetSideMode(!SideMode), () => SideMode, null, 0.036f, AnatomyCubeMenu.Kind.Toggle),
              "SIDES L / R: left structures blue with dots, right ones orange with stripes, with L / R letters.");
            y -= 0.05f;
            y = TurnControls(m_Menu, y);
            m_Menu.LiveLine(() => $"BODY SIZE   <b>{BodyScale * 100f:0} %</b>", y + 0.004f, 0.0075f, 0.018f, AnatomyCubeMenu.CubeGlass.SubInk); y -= 0.024f;
            T(m_Menu.Add("SMALLER", -0.106f, y, 0.102f, () => ScaleBody(1f / 1.25f, BodyCentre), null, null, 0.036f), "Make the body smaller.");
            T(m_Menu.Add("REAL SIZE", 0f, y, 0.102f, () => ScaleBody(1f / BodyScale, BodyCentre), null, null, 0.036f), "Back to life size.");
            T(m_Menu.Add("BIGGER", 0.106f, y, 0.102f, () => ScaleBody(1.25f, BodyCentre), null, null, 0.036f), "Make the body bigger.");
            FitPage(m_Menu, 1, y - 0.018f);
            m_Menu.BakeIcons(1);
        }

        void BuildSettingsPage(float top)
        {
            var Tg = AnatomyCubeMenu.Kind.Toggle;
            m_Menu.AddPage = SettingsPage; float y = top;
            // Round 10 (owner: "a question mark help button, which would have the tour ... settings and credits", so the
            // tour can be taken again any time after installing): HELP first, then the settings, then the credits.
            m_Menu.Heading("HELP", y + 0.004f); y -= 0.03f;
            T(m_Menu.Add("TAKE THE TOUR", 0f, y, 0.302f, () => { m_Menu.SetPage(0); StartTour(); }, null, null, 0.036f, AnatomyCubeMenu.Kind.Action, "hand"),
              "TAKE THE TOUR: the short narrated tour from the first start, with a guiding hand that shows what is where.");
            y -= 0.042f;
            T(m_Menu.Add("CONTROLLER LABELS", -0.0775f, y, 0.15f, ToggleGuide, () => GuideVisible, null, 0.034f, Tg), "Labels on your controllers: what each button does right now.");
            T(m_Menu.Sound(0.0775f, y, 0.15f, 0.034f, ToggleMute, () => m_Muted), "Sound on / off: the narrator and the button clicks.");
            y -= 0.046f;
            m_Menu.Heading("SETTINGS", y + 0.004f); y -= 0.03f;
            T(m_Menu.Add("SPOTLIGHT", -0.0775f, y, 0.15f, () => { StopStory(); ToggleSpotAtLens(); }, () => SpotId > 0, null, 0.034f, Tg),
              "SPOTLIGHT: draws the ONE structure at the lens centre whole, in full detail. Or click a structure.");
            T(m_Menu.Add("BONE GUIDE", 0.0775f, y, 0.15f, () => BoneGuide = !BoneGuide, () => BoneGuide, null, 0.034f, Tg),
              "BONE GUIDE: when BONE is not one of the lens tissues, the simple skeleton stays inside the lens as faint glass.");
            y -= 0.04f;
            T(m_Menu.Add("SIGHT LINE", 0f, y, 0.302f, () => TunnelMode = (TunnelMode + 1) % 3, null, () => "BONES BETWEEN YOU AND THE LENS: " + TunnelNames[TunnelMode], 0.034f, AnatomyCubeMenu.Kind.Cycler),
              "What the skeleton does between your eyes and the lens. GLASS (default), CUT AWAY, or SOLID.");
            y -= 0.04f;
            T(m_Menu.Add("HAND MENU", 0f, y, 0.302f, () => SetHandMenuMode(HandMenuMode + 1), null, () => "HAND MENU: " + HandMenuModes[HandMenuMode] + (EffectiveHandMenuMode != HandMenuMode ? " (WRIST KEPT)" : ""), 0.034f, AnatomyCubeMenu.Kind.Cycler),
              "HAND MENU: WRIST (default) puts a small MENU pane on your left wrist - tap it for the menu; ALWAYS keeps them open; OFF uses this panel only.");
            y -= 0.04f;
            T(m_Menu.Add("PANEL STYLE", 0f, y, 0.302f, () => SetPanelTheme(AnatomyCubeMenu.ThemeIndex + 1), null, () => "PANEL STYLE: " + AnatomyCubeMenu.Theme.Name, 0.034f, AnatomyCubeMenu.Kind.Cycler), PanelThemeTip);
            y -= 0.046f;
            m_Menu.LiveLine(() => ModeLine, y, 0.0072f, 0.02f); y -= 0.022f;
            m_Menu.LiveLine(() => Ready ? ActiveLine : "", y, 0.0072f, 0.032f, new Color(.92f, .96f, 1f)); y -= 0.044f;
            T(m_Menu.Add("CREDITS + ABOUT", -0.0775f, y, 0.15f, () => { m_AboutPage = 0; m_Menu.SetPage(AboutPage); }, null, null, 0.036f, AnatomyCubeMenu.Kind.Action, "info"),
              "Credits and licences, about, terms and privacy; MEASURE (what each part costs the frame).");
            T(m_Menu.Add("BACK", 0.0775f, y, 0.15f, () => m_Menu.SetPage(0), null, null, 0.036f), "Back to EXPLORE.");
            FitPage(m_Menu, SettingsPage, y - 0.018f);
            m_Menu.BakeIcons(SettingsPage);
        }

        // ---- the fly-out pages (MORE TISSUE is BuildDetail's page 0) ----

        void BuildFlyPages()
        {
            var dm = m_Detail; var K = AnatomyCubeMenu.Kind.Choice;
            float top = DetailH / 2 - 0.02f;
            BuildSwatchAssets();

            // LOOK: every style with its live swatch, the colourings, the cuts.
            dm.AddPage = FlyLook; float y = top;
            dm.Heading("LOOK  -  how the lens draws", y + 0.002f); y -= 0.032f;
            for (int k = 0; k < StyleNames.Length; k++)
            {
                int st = k; float x = (k % 3 - 1) * 0.106f;
                var b = dm.Add(StyleNames[k], x, y, 0.102f, () => SetStyle(st), () => Style == st, null, 0.034f, K);
                dm.Swatch(b, m_SwatchMesh, m_StyleSwatch[k], 0.022f);
                b.Tip = StyleTips[k];
                if (k % 3 == 2) y -= 0.039f;
            }
            y -= 0.006f;
            dm.Heading("COLOURS", y + 0.002f); y -= 0.03f;
            for (int k = 0; k < SegmentNames.Length; k++)
            {
                int sg = k; float x = (k % 2 - 0.5f) * 0.159f;
                var b = dm.Add(ColourShort[k], x, y, 0.155f, () => SetSegment(sg), () => Segment == sg, null, 0.034f, K);
                dm.Swatch(b, m_SwatchMesh, m_SegmentSwatch[k], 0.022f);
                b.Tip = ColourTips[k];
                if (k % 2 == 1) y -= 0.039f;
            }
            y -= 0.006f;
            dm.Add("CLOSE", 0f, y, 0.15f, () => OpenFly(FlyLook), null, null, 0.03f).Tip = "Close this sheet.";
            FitPage(dm, FlyLook, y - 0.015f);
            dm.BakeIcons(FlyLook);

            // LENS: shape (SLICE again turns it), cuts, the enlarged box.
            dm.AddPage = FlyLens; y = top;
            dm.Heading("LENS  -  shape and cuts", y + 0.002f); y -= 0.032f;
            for (int k = 0; k < 6; k++)
            {
                var sh = (Shape)k; float x = (k % 3 - 1) * 0.106f;
                var b = dm.Add(ShapeShort[k], x, y, 0.102f, () => SetShape(sh), () => LensShape == sh,
                    sh == Shape.Slice ? () => LensShape == Shape.Slice ? "SLICE " + SliceAxes[m_SliceAxis].Substring(0, 3) : "SLICE" : (Func<string>)null, 0.036f, K, ShapeIcons[k]);
                b.Tip = sh == Shape.Slice ? "SLICE: a thin flat lens. Press again to turn it: coronal, axial, sagittal." : $"{ShapeNames[k]} lens: everything inside it is drawn at full detail.";
                if (k % 3 == 2) y -= 0.042f;
            }
            dm.Add("HOLLOW", -0.0775f, y, 0.15f, () => SetFilledCuts(false), () => !FilledCuts, null, 0.034f, K).Tip = "HOLLOW: the cut parts stay open shells.";
            dm.Add("FILLED CUTS", 0.0775f, y, 0.15f, () => SetFilledCuts(true), () => FilledCuts, null, 0.034f, K).Tip = "FILLED CUTS: closed structures are solid where the lens cuts them, like a real section.";
            y -= 0.046f;
            dm.Heading("ENLARGED BOX", y + 0.002f); y -= 0.03f;
            dm.Add("BRING BACK", -0.106f, y, 0.102f, BringBack, null, null, 0.034f).Tip = "Bring the enlarged box back beside the body, square to it (turns ENLARGE on).";
            dm.Add("LOCK BOX", 0f, y, 0.102f, () => RemoteLocked = !RemoteLocked, () => RemoteLocked, null, 0.034f, AnatomyCubeMenu.Kind.Toggle).Tip = "LOCK BOX: the enlarged box stays put; the trigger no longer grabs or turns it.";
            dm.Add("FOLLOWS HEAD", 0.106f, y, 0.102f, () => RemoteFollow = !RemoteFollow, () => RemoteFollow, null, 0.034f, AnatomyCubeMenu.Kind.Toggle).Tip = "FOLLOWS HEAD: the enlarged box drifts to stay beside the body on the side you look from.";
            y -= 0.046f;
            dm.Add("CLOSE", 0f, y, 0.15f, () => OpenFly(FlyLens), null, null, 0.03f).Tip = "Close this sheet.";
            FitPage(dm, FlyLens, y - 0.015f);
            dm.BakeIcons(FlyLens);

            // ROOM: a ring of round pictures, the real room first.
            dm.AddPage = FlyRoom; y = top;
            dm.Heading("ROOM  -  where the body stands", y + 0.002f); y -= 0.03f;
            string[] tips = { "REAL ROOM: passthrough, your own room around the body (the logo floor under the body: SETTINGS).", "TERRACE: an open marble terrace under a wide calm sky (VR).",
                              "STUDIO: a soft, bright studio with a curved wall (VR).", "NIGHT SKY: the Milky Way over a dark field (VR).",
                              "DUSK: a calm evening sky over a lake (VR).", "GALLERY: a clean, softly lit space, nothing in it but the body (VR).",
                              "VOID: all black, only a faint floor under you - nothing but the body (VR).", "DARK STUDIO: a dim charcoal studio with a soft pool of light (VR)." };
            var centre = new Vector2(0f, y - 0.145f);   // the rooms round a ring
            for (int ri = 0; ri < RoomOrder.Length; ri++)
            {
                int w = RoomOrder[ri], wm = w;
                float a = Mathf.PI / 2f + ri * 2f * Mathf.PI / RoomOrder.Length;
                var p = centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.1f;
                var b = dm.Add(WorldNames[w], p.x, p.y - 0.043f, 0.092f, () => SetWorld(wm), () => WorldMode == wm, null, 0.024f, K);
                b.Tip = tips[w];
                m_RoomThumbs[w] = dm.Quad("Room picture " + WorldNames[w], new Vector3(p.x, p.y, -0.006f), new Vector2(0.056f, 0.056f), Color.white);
                var hit = dm.Add("", p.x, p.y, 0.061f, () => SetWorld(wm), () => WorldMode == wm, null, 0.061f, AnatomyCubeMenu.Kind.Round);
                hit.Tip = tips[w];
            }
            // 0.2.41: below the bottom room's name (DARK STUDIO's label, at -0.143, sat on CLOSE at -0.16).
            dm.Add("CLOSE", 0f, centre.y - 0.19f, 0.15f, () => OpenFly(FlyRoom), null, null, 0.03f).Tip = "Close the room pictures.";
            FitPage(dm, FlyRoom, centre.y - 0.205f);
            dm.BakeIcons(FlyRoom);
            dm.AddPage = -1;
            dm.SetPage(FlyMore);
        }

        readonly Renderer[] m_RoomThumbs = new Renderer[8];
        bool m_SkyThumbAsked;

        IEnumerator LoadSkyboxThumb(int mode)
        {
            using var rq = UnityEngine.Networking.UnityWebRequestTexture.GetTexture(AnatomyLibrary.Url("world/" + SkyboxFile(mode) + "_thumb.png", "anatomy-cube"), true);
            yield return rq.SendWebRequest();
            if (rq.result != UnityEngine.Networking.UnityWebRequest.Result.Success) yield break;
            var t = UnityEngine.Networking.DownloadHandlerTexture.GetContent(rq); t.wrapMode = TextureWrapMode.Clamp;
            m_RoomTex[mode] = t; ApplyRoomThumbs();
        }
        /// <summary>0.2.41: the room pictures, kept, so a menu built (or rebuilt) later gets them too.</summary>
        readonly Texture[] m_RoomTex = new Texture[8];
        void ApplyRoomThumbs()
        {
            for (int w = 0; w < m_RoomTex.Length; w++)
                if (m_RoomTex[w] != null)
                    foreach (var r in new[] { m_RoomThumbs[w], m_HandRoomThumbs[w] })
                        if (r != null && r.material.mainTexture != m_RoomTex[w]) { r.material.mainTexture = m_RoomTex[w]; r.material.color = Color.white; }
        }

        /// <summary>Round pictures for the ROOM ring: the terrace's own sky, the studio's light, the real room as dark glass.</summary>
        /// 0.2.41 (owner: "real room, night, void, dark, dusk, gallery ... are just square blocks now"): the hand menu opens on EXPLORE
        /// without SetHandPage, so until the tour, the EXPLORE tab or the panel's ROOM sheet ran this, its six room pictures stayed
        /// the grey placeholder squares. It now runs when the hand menu is built, and the pictures are kept (ApplyRoomThumbs).
        /// TERRACE / STUDIO are no longer offered (round 11): their world textures are not loaded for a picture any more.
        void RefreshRoomThumbs()
        {
            if (!m_SkyThumbAsked) { m_SkyThumbAsked = true; StartCoroutine(LoadSkyboxThumb(NightSkyMode)); StartCoroutine(LoadSkyboxThumb(DuskMode)); StartCoroutine(LoadSkyboxThumb(GalleryMode)); StartCoroutine(LoadSkyboxThumb(VoidMode)); StartCoroutine(LoadSkyboxThumb(DarkStudioMode)); }
            const int N = 128;
            for (int w = 0; w < 3; w++)   // the skies bring their own round pictures (LoadSkyboxThumb)
            {
                if (m_RoomTex[w] != null || (m_RoomThumbs[w] == null && m_HandRoomThumbs[w] == null)) continue;
                if (w == 1 && (m_SkyMat == null || m_SkyMat.mainTexture == null)) continue;
                var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Room thumb " + w };
                Color[] src = null;
                if (w == 1 && m_SkyMat != null && m_SkyMat.mainTexture != null)
                {
                    // The terrace sky ahead of you, around the horizon (the texture is not readable: copy it on the GPU).
                    var rt = RenderTexture.GetTemporary(N, N, 0);
                    Graphics.Blit(m_SkyMat.mainTexture, rt, new Vector2(0.22f, 0.45f), new Vector2(0.39f, 0.38f));
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    var tmp = new Texture2D(N, N, TextureFormat.RGBA32, false); tmp.ReadPixels(new Rect(0, 0, N, N), 0, 0); tmp.Apply(false);
                    RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
                    src = tmp.GetPixels(); Destroy(tmp);
                }
                var px = new Color[N * N];
                for (int j = 0; j < N; j++)
                    for (int i = 0; i < N; i++)
                    {
                        float u = (i + 0.5f) / N * 2f - 1f, v = (j + 0.5f) / N * 2f - 1f, r = Mathf.Sqrt(u * u + v * v);
                        Color c = src != null ? src[j * N + i]
                                : w == 0 ? Color.Lerp(new Color(.10f, .13f, .17f), new Color(.24f, .30f, .36f), (v + 1f) * 0.5f)
                                : w == 2 ? (v < -0.25f ? new Color(.78f, .76f, .72f) : Color.Lerp(new Color(.93f, .92f, .90f), new Color(.86f, .85f, .83f), (v + 1f) * 0.5f))
                                : new Color(.5f, .6f, .75f);
                        if (w == 0 && Mathf.Abs(r - 0.45f) < 0.05f) c = new Color(.45f, .9f, 1f);   // the passthrough mark: a cyan ring
                        c.a = Mathf.Clamp01((1f - r) * N * 0.5f);                                  // round, anti-aliased edge
                        px[j * N + i] = c;
                    }
                tex.SetPixels(px); tex.Apply(false);
                m_RoomTex[w] = tex;
            }
            ApplyRoomThumbs();
        }
    }
}
