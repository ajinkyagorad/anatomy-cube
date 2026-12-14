using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Round 9 (owner, after the minimal big panel: "the hand panel is much better ... it just needs that skeleton, all
    /// mesh, skin off, skin glass, skin solid ... the hand panel only needs to have another tab regarding what happens,
    /// then we don't need the bigger panel"): the hand menu is the main control, with three tabs.
    ///  - LENS: what it always held (shape, style, colour, tissue, cuts, size, turn, enlarge) + HIDE LENS;
    ///  - BODY: one compact block - view, skin, glass bones, sides, size, room, reset;
    ///  - HOW IT WORKS (was WHAT HAPPENS): the sequences, a small player and the BOXES slider.
    /// No new design: the same buttons, packed. The big panel stays for the long sequence text and About.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public const int HandLens = 0, HandBody = 1, HandStories = 2, HandDetail = 3, HandHelp = 4;
        float m_HandStoriesTop; bool m_HandStoriesBuilt;
        static readonly string[] RoomShort = { "REAL ROOM", "TERRACE", "STUDIO", "NIGHT", "DUSK", "GALLERY", "VOID", "DARK" };

        // Round 16d (owner: "have the body and lens as one tab, and how it works as another tab, so it's less confusing"): EXPLORE holds
        // the lens and the body; the old BODY page id now opens EXPLORE.
        void SetHandPage(int p)
        {
            if (p == HandBody) p = HandLens;
            if (TreatmentPlaying && p != HandTreatments && p != HandHelp) StopStory();
            if (HormonePlaying && p != HandHormones && p != HandHelp) StopStory();
            // 0.2.63: on the main panel as on the wrist, leaving CELLULAR (for a tab other than ?) ends the film and the body map.
            // (On the wrist the per-frame rule in CellUpdateUi / CellMapFrame does it; the main panel stays up, so here it is the press.)
            if (HandHosted && p != HandCellular && p != HandHelp && m_HandMenu.CurrentPage == HandCellular) { if (CellularActive) StopCellular(); if (CellMapActive) CellMapClose(); }
            if (m_HandMenu != null) m_HandMenu.SetPage(p);
            if (p == HandLens) RefreshRoomThumbs();
        }
        readonly Renderer[] m_HandRoomThumbs = new Renderer[8];

        /// <summary>The tab row at the top of the hand menu (always shown). Returns the top of the page area.</summary>
        float BuildHandTabs(float y)
        {
            var Tb = AnatomyCubeMenu.Kind.Tab;
            T(m_HandMenu.Add("EXPLORE", -0.134f, y, 0.064f,   // CELLULAR: four tabs now (was -0.11, 0.094)
                 () => { EnterCube(); SetHandPage(HandLens); }, () => m_HandMenu.CurrentPage == HandLens, null, 0.028f, Tb),
              "EXPLORE: the lens (shape, style, colours, tissues) and the body (skeleton, skin, size, room).");
            if (BodyPartsOnly)
            {
                m_HandMenu.Heading("BodyParts3D", y);
                T(HelpGear(m_HandMenu.Add("?", 0.12f, y, 0.026f,
                    () => SetHandPage(m_HandMenu.CurrentPage == HandHelp ? HandLens : HandHelp),
                    () => m_HandMenu.CurrentPage == HandHelp, null, 0.026f, AnatomyCubeMenu.Kind.Round, "gear")),
                    "Settings, controller labels and credits.");
                return y - 0.03f;
            }
            T(m_HandMenu.Add("HOW IT WORKS", -0.059f, y, 0.082f,
                () => SetHandPage(HandStories), () => m_HandMenu.CurrentPage == HandStories, null, 0.028f, Tb),
                "Narrated body functions and senses.");
            T(m_HandMenu.Add("DEVICES", 0.011f, y, 0.054f,
                () => SetHandPage(HandSensors), () => m_HandMenu.CurrentPage == HandSensors, null, 0.028f, Tb),
                "Sensors, imaging, implants and surgery.");
            T(m_HandMenu.Add("CELLULAR", 0.072f, y, 0.064f,
                () => { SetHandPage(HandCellular); CellMapOpen(); }, () => m_HandMenu.CurrentPage == HandCellular, null, 0.028f, Tb),
                "Open the body map and follow a film down to molecules.");
            // Round 10 (owner: "a question mark help button ... the tour ... settings and credits"), beside the close button.
            T(HelpGear(m_HandMenu.Add("?", 0.12f, y, 0.026f, () => SetHandPage(m_HandMenu.CurrentPage == HandHelp ? HandLens : HandHelp), () => m_HandMenu.CurrentPage == HandHelp, null, 0.026f, AnatomyCubeMenu.Kind.Round, "gear")),
              "HELP: take the tour again, controller labels, sound, settings, ADD-ONS (install the Cellular films), credits.");
            // Keep the original tour targets and hit areas. The second row is shared
            // by the wrist and the main panel, above the performance meter.
            y -= 0.032f;
            T(m_HandMenu.Add("HORMONES", -0.104f, y, 0.116f, OpenHormones,
                () => m_HandMenu.CurrentPage == HandHormones, null, 0.028f, Tb, "pituitary"),
                "Follow signals between glands and organs, then open a related cellular film.");
            T(m_HandMenu.Add("TREATMENTS", 0.059f, y, 0.191f, OpenTreatments,
                () => m_HandMenu.CurrentPage == HandTreatments, null, 0.028f, Tb, "condition"),
                "Follow symptoms, care and medicine with animated 3D comparisons.");
            return y - 0.03f;
        }

        /// <summary>The body block, under the lens controls on the EXPLORE page (round 16d). Returns the y below it.</summary>
        float BuildHandBody(float y)
        {
            var K = AnatomyCubeMenu.Kind.Choice; var Tg = AnatomyCubeMenu.Kind.Toggle;
            m_HandMenu.AddPage = HandLens;
            m_HandMenu.LiveLine(() => "BODY    /    " + ActiveAtlas, y + .002f, .0085f, .017f);
            y -= .024f;
            string[] views = { "SKELETON", "SKELETON + SKIN", "LENS ONLY" };
            string[] viewTips = { "Around the lens: the skeleton.", "Around the lens: the skeleton and the glass skin, every tissue in the lens.", "Nothing but the lens." };
            for (int k = 0; k < 3; k++) { int v = k; T(m_HandMenu.Add(views[k], (k - (BodyPartsOnly ? 1f : 1.5f)) * (BodyPartsOnly ? 0.106f : 0.080f), y, BodyPartsOnly ? 0.103f : 0.077f, () => { StopStory(); SetView(v); }, () => View == v, null, 0.029f, K), viewTips[k]); }
            if (!BodyPartsOnly) T(m_HandMenu.Add("BP3D", 0.120f, y, 0.077f, ToggleParts, () => View == PartsView || m_PartsWanted, null, 0.029f, K), PartsTip);
            y -= 0.033f;
            string[] skins = { "NO SKIN", "GLASS SKIN", "SOLID SKIN" };
            string[] skinTips = { "No skin.", "Glass skin: see-through, rim-lit. Costs frame time.", "Solid skin: hides the inside except through the lens." };
            for (int k = 0; k < 3; k++) { int v = k; T(m_HandMenu.Add(skins[k], (k - 1) * 0.106f, y, 0.102f, () => { m_StorySkinAuto = false; SetSkin(v); }, () => Skin == v, null, 0.029f, K, SkinIcons[k]), skinTips[k]); }
            y -= 0.033f;
            T(m_HandMenu.Add("GLASS BONES", -0.08f, y, 0.155f, () => SetGlassBones(!GlassBones), () => GlassBones, null, 0.029f, Tg), "GLASS BONES: the skeleton turns see-through and rim-lit.");
            T(m_HandMenu.Add("L / R", 0.0605f, y, 0.075f, () => SetSideMode(!SideMode), () => SideMode, null, 0.029f, Tg), "L / R: left structures blue, right orange, with letters.");
            T(m_HandMenu.Add("RESET", 0.13f, y, 0.06f, RecenterAll), "RESET: the body back in front of you, standing on your floor, with the lens and the panels.");
            y -= 0.035f;
            m_HandMenu.LiveLine(() => $"BODY SIZE  <b>{BodyScale * 100f:0} %</b>", y + 0.002f, 0.0072f, 0.016f, AnatomyCubeMenu.CubeGlass.SubInk); y -= 0.02f;
            T(m_HandMenu.Add("SMALLER", -0.106f, y, 0.102f, () => ScaleBody(1f / 1.25f, BodyCentre), null, null, 0.029f), "Make the body smaller (the lens shrinks with it).");
            T(m_HandMenu.Add("REAL SIZE", 0f, y, 0.102f, () => ScaleBody(1f / BodyScale, BodyCentre), null, null, 0.029f), "Back to life size.");
            T(m_HandMenu.Add("BIGGER", 0.106f, y, 0.102f, () => ScaleBody(1.25f, BodyCentre), null, null, 0.029f), "Make the body bigger (the lens grows with it).");
            y -= 0.035f;
            m_HandMenu.LiveLine(() => "ROOM", y + 0.002f, 0.0072f, 0.016f, AnatomyCubeMenu.CubeGlass.SubInk); y -= 0.03f;
            // Round 9 (owner: "that button don't be rectangle"): each room is a round picture of itself.
            for (int ri = 0; ri < RoomOrder.Length; ri++)
            {
                int w = RoomOrder[ri], wm = w; float x = (ri - (RoomOrder.Length - 1) * 0.5f) * 0.05f;   // six rooms (round 16)
                m_HandRoomThumbs[w] = m_HandMenu.Quad("Room picture " + RoomShort[w], new Vector3(x, y, -0.006f), new Vector2(0.036f, 0.036f), new Color(.3f, .4f, .5f));
                T(m_HandMenu.Add("", x, y, 0.042f, () => SetWorld(wm), () => WorldMode == wm, null, 0.042f, AnatomyCubeMenu.Kind.Round),
                  w == 0 ? "REAL ROOM: your own room around the body (passthrough)." : WorldNames[w] + ": a VR room.");
                m_HandMenu.Heading(RoomShort[w], y - 0.028f, x, 0.048f);
            }
            y -= 0.05f;
            return y;
        }

        /// <summary>MORE TISSUE inside the hand menu: every kind with its 3D model, ALL / NONE, back to LENS.</summary>
        void BuildHandDetail(float top)
        {
            m_HandMenu.AddPage = HandDetail; float y = top;
            y = BuildTissueKinds(m_HandMenu, y + 0.004f);
            T(m_HandMenu.Add("ALL", -0.121f, y, 0.078f, AllTissue, () => (TissueCats & AllCats) == AllCats, null, 0.029f, AnatomyCubeMenu.Kind.Choice), "Every kind on (skin as it is).");
            T(m_HandMenu.Add("NONE", -0.041f, y, 0.078f, NoTissue, () => TissueCats == 0, null, 0.029f, AnatomyCubeMenu.Kind.Choice), "Everything off: then turn on just what you want.");
            T(m_HandMenu.Add("BACK", 0.121f, y, 0.078f, () => SetHandPage(HandLens), null, null, 0.029f), "Back to the LENS tab.");
            y -= 0.034f;
            // Round 11: the presets, which were only on the big panel's MORE strip.
            m_HandMenu.Heading("PRESETS  -  the whole setup, on this headset", y + 0.002f); y -= 0.022f;
            for (int k = 0; k < 3; k++)
            {
                int slot = k; float x = (k - 1) * 0.106f;
                T(m_HandMenu.Add("SAVE", x - 0.026f, y, 0.048f, () => SavePreset(slot), null, () => "SAVE " + (slot + 1), 0.027f), $"Save the whole setup as preset {slot + 1}.");
                T(m_HandMenu.Add("LOAD", x + 0.026f, y, 0.05f, () => LoadPreset(slot), null, () => "LOAD " + (slot + 1), 0.027f, AnatomyCubeMenu.Kind.Choice), $"Load preset {slot + 1}.");
            }
            y -= 0.03f;
            AnatomyCubePanel_FitHand(HandDetail, y);
            m_HandMenu.BakeIcons(HandDetail);
        }

        /// <summary>HELP on the hand: the tour (any time, not only at the first start), labels, sound, settings, credits.</summary>
        void BuildHandHelp(float top)
        {
            var Tg = AnatomyCubeMenu.Kind.Toggle;
            m_HandMenu.AddPage = HandHelp; float y = top;
            // 0.2.50 (owner: "the version number in the settings panel is far too small"): the version is the header, in full ink.
            var head = m_HandMenu.Heading("ANATOMY CUBE  v" + Application.version + "   |   HELP  +  SETTINGS", y + 0.002f);
            head.color = AnatomyCubeMenu.CubeGlass.Ink; head.fontStyle = TMPro.FontStyles.Bold; head.fontSizeMax = 11f;
            y -= 0.017f;
            // Round 16 (owner: "label the app in a developmental mode, like early access ... with very small font").
            m_HandMenu.LiveLine(() => "<alpha=#99>EARLY ACCESS  -  in development, more to come", y, 0.0052f, 0.012f, AnatomyCubeMenu.CubeGlass.SubInk);
            y -= 0.014f;
            if (!BodyPartsOnly) T(m_HandMenu.Add("TAKE THE TOUR", 0f, y, 0.31f, () => { HandOpen = false; StartTour(); }, null, null, 0.032f, AnatomyCubeMenu.Kind.Action, "hand"),
              "TAKE THE TOUR: the short narrated tour from the first start, with a guiding hand that shows what is where.");
            if (!BodyPartsOnly) y -= 0.034f;
            // Round 14 (owner: "the reason it's a cube visualizer is the performance limits of the headset").
            var why = m_HandMenu.LiveLine(() => "<b>WHY A CUBE</b>  The headset draws about 300,000 triangles smoothly; the whole body in full detail is " +
                (BodyPartsOnly ? "about 6.7 million" : "about 11 million") + ". So the full detail lives in the lens you carry - the bar under the tabs shows how much is in use.",
                y, 0.0066f, 0.03f, AnatomyCubeMenu.CubeGlass.SubInk);
            why.textWrappingMode = TMPro.TextWrappingModes.Normal;
            y -= 0.036f;
            T(m_HandMenu.Add("CONTROLLER LABELS", -0.0795f, y, 0.151f, ToggleGuide, () => GuideVisible, null, 0.03f, Tg), "Labels on your controllers: what each button does right now.");
            T(m_HandMenu.Sound(0.0795f, y, 0.151f, 0.03f, ToggleMute, () => m_Muted), "Sound on / off: the narrator and the button clicks.");
            y -= 0.04f;
            m_HandMenu.Heading("SETTINGS", y + 0.002f); y -= 0.026f;
            T(m_HandMenu.Add("SPOTLIGHT", -0.0795f, y, 0.151f, () => { StopStory(); ToggleSpotAtLens(); }, () => SpotId > 0, null, 0.03f, Tg),
              "SPOTLIGHT: the ONE structure at the lens centre, whole, in full detail. Or click a structure.");
            T(m_HandMenu.Add("BONE GUIDE", 0.0795f, y, 0.151f, () => BoneGuide = !BoneGuide, () => BoneGuide, null, 0.03f, Tg),
              "BONE GUIDE: when BONE is not one of the lens tissues, the simple skeleton stays inside the lens as faint glass.");
            y -= 0.036f;
            T(m_HandMenu.Add("BIG PANEL", 0f, y, 0.31f, () => SetBigPanel(!BigPanelShown), null, () => "BIG PANEL: " + (BigPanelShown ? "SHOWN" : "HIDDEN"), 0.03f, AnatomyCubeMenu.Kind.Cycler),
              "BIG PANEL: hide the floating panel (and its fly-outs) and use this hand menu only - less to draw, more frame time for the anatomy.");
            y -= 0.036f;
            T(m_HandMenu.Add("HAND MENU", 0f, y, 0.31f, () => SetHandMenuMode(HandMenuMode + 1), null, () => "HAND MENU: " + HandMenuModes[HandMenuMode] + (EffectiveHandMenuMode != HandMenuMode ? " (WRIST KEPT)" : ""), 0.03f, AnatomyCubeMenu.Kind.Cycler),
              "HAND MENU: WRIST (default) a small MENU pane on your left wrist; ALWAYS keeps this menu open; OFF uses the big panel only.");
            y -= 0.036f;
            T(m_HandMenu.Add("SIGHT LINE", 0f, y, 0.31f, () => TunnelMode = (TunnelMode + 1) % 3, null, () => "BONES BETWEEN YOU AND THE LENS: " + TunnelNames[TunnelMode], 0.03f, AnatomyCubeMenu.Kind.Cycler),
              "What the skeleton does between your eyes and the lens. GLASS (default), CUT AWAY, or SOLID.");
            y -= 0.036f;
            T(m_HandMenu.Add("PANEL STYLE", 0f, y, 0.31f, () => SetPanelTheme(AnatomyCubeMenu.ThemeIndex + 1), null, () => "PANEL STYLE: " + AnatomyCubeMenu.Theme.Name, 0.03f, AnatomyCubeMenu.Kind.Cycler),
              PanelThemeTip);
            y -= 0.04f;
            // 0.2.61 (owner on 0.2.60: "I don't know how to install the add-on ... it can be installed, say, from the settings"):
            // the ADD-ONS card - cover, what is in it, size, state, INSTALL ADD-ON (AnatomyCubeAddonCard).
            if (!BodyPartsOnly && !IncludedFilmsBuild) y = BuildAddonCard(m_HandMenu, y);
            T(m_HandMenu.Add("CREDITS + ABOUT", -0.0795f, y, 0.151f, () => { SetBigPanel(true); PlaceMenu(); m_AboutPage = 0; m_Menu.SetPage(AboutPage); HandOpen = false; }, null, null, 0.03f, AnatomyCubeMenu.Kind.Action, "info"),
              "Credits and licences, about, terms and privacy: opens on the big panel, in front of you.");
            T(m_HandMenu.Add("BACK", 0.0795f, y, 0.151f, () => SetHandPage(HandLens), null, null, 0.03f), "Back to the LENS tab.");
            y -= 0.03f;
            AnatomyCubePanel_FitHand(HandHelp, y);
            m_HandMenu.BakeIcons(HandHelp);
        }

        /// <summary>The sequences on the hand menu: made once the sequences have loaded (as the panel's buttons).</summary>
        void BuildHandStories()
        {
            if (m_HandMenu == null || m_HandStoriesBuilt || m_Scenarios.Count == 0) return;
            m_HandStoriesBuilt = true;
            int saved = m_HandMenu.AddPage; m_HandMenu.AddPage = HandStories;
            float y = m_HandStoriesTop; int col = 0; string cat = null;
            foreach (var sc0 in m_Scenarios)
            {
                var sc = sc0; int k = m_Scenarios.IndexOf(sc);
                if (sc.Category == "hormones" || sc.Category == "treatments" || sc.Category == "sensors" || sc.Category == "implants" || sc.Category == "imaging" || sc.Category == "surgery" /* SURGERY */) continue;   // they have their own tab (AnatomyCubeVitals)
                if (sc.Category != cat)
                {
                    if (col != 0) { y -= 0.031f; col = 0; }
                    cat = sc.Category;
                    m_HandMenu.Heading(cat == "condition" ? "CONDITIONS  -  educational, not medical advice" : cat == "senses" ? "SENSES" : "BODY FUNCTIONS", y + 0.002f, 0f, HandW - 0.04f);
                    y -= 0.019f;
                }
                var bt = m_HandMenu.Add(sc.Name, (col - 1) * 0.106f, y, 0.102f, () => ToggleStory(k), () => m_StoryActive && m_StorySource == sc, null, 0.029f, AnatomyCubeMenu.Kind.Demo, sc.Icon);
                bt.Tip = "Plays '" + sc.Name + "' on the real anatomy, narrated. Press again to restart.";
                if (sc.Category == "condition") bt.Tint = new Color(.30f, .30f, .30f);
                if (++col == 3) { col = 0; y -= 0.031f; }
            }
            if (col != 0) y -= 0.031f;
            y -= 0.004f;
            var R = AnatomyCubeMenu.Kind.Round; var Tg = AnatomyCubeMenu.Kind.Toggle;
            // Round 12 (owner: "there is no time slider so I can go forward ... no option to mute ... the speed is as if it's not
            // in that row"): the timeline (point and drag; the marks are the steps), then the transport with the narrator's mute.
            T(m_HandMenu.Slider(0f, y, HandW - 0.04f, 0.009f, () => StoryFraction, SeekFraction, StepMarks), "TIME: point and drag to move through the sequence; the marks are its steps.");
            y -= 0.024f;
            T(m_HandMenu.Add("", -0.15f, y, 0.03f, PrevStep, null, null, 0.03f, R, "prev"), "Previous step.");
            T(m_HandMenu.SwapButton(-0.115f, y, 0.03f, TogglePlay, () => m_StoryActive && !m_Paused && !m_Story.Ended, "play", "pause"), "PLAY / PAUSE.");
            T(m_HandMenu.Add("", -0.08f, y, 0.03f, NextStep, null, null, 0.03f, R, "next"), "Next step.");
            T(m_HandMenu.Add("STOP", -0.033f, y, 0.05f, StopStory, null, null, 0.029f), "Stop the sequence.");
            T(m_HandMenu.SwapButton(0.012f, y, 0.03f, ToggleVoice, () => VoiceOff, "speaker", "speaker-muted"), "MUTE: the narrator off / on (the captions stay).");
            // 0.2.63: REPLAY, NEXT and TIMING were only on the main panel's player (the main panel shows this very page now).
            T(m_HandMenu.Add("", 0.15f, y, 0.03f, Replay, null, null, 0.03f, R, "replay"), "Replay from the start.");
            // 0.2.48 (owner: "it was supposed to replace the number button ... keep it minimal"): the speed IS a small slider, in
            // the old button's place - a stop for each of the 8 speeds, the speed written over it.
            T(m_HandMenu.Slider(0.07f, y - 0.005f, 0.064f, 0.0065f, () => SpeedFraction, SetSpeedFraction, () => s_SpeedMarks),
              "SPEED: slide to any of the 8 speeds, 0.5x to 4x - narration and animation together. 1x is the third stop.");
            m_HandMenu.LiveLabel(() => "SPEED <b>" + Speeds[m_SpeedIdx].ToString("0.##") + "x</b>", 0.07f, y + 0.008f, 0.066f);
            // Round 14: the zoom levels as cube pictures over the slider (owner: "show small cubes ... so the user knows what the slider is about").
            y -= 0.034f;
            ZoomIcons(m_HandMenu, -0.06f, 0.14f, y);
            T(m_HandMenu.Add("TIMING", -0.125f, y, 0.085f, () => StoryTiming = !StoryTiming, () => StoryTiming, null, 0.029f, Tg),
              "TIMING: a clock of how long each stage really takes in the body (milliseconds for nerves, seconds for breath, hours for digestion), and a timing plot beside the flow.");
            y -= 0.026f;
            T(m_HandMenu.Add("NEXT", -0.12f, y, 0.085f, NextDemo, null, null, 0.029f, AnatomyCubeMenu.Kind.Action), "NEXT: the next sequence.");
            T(m_HandMenu.Slider(0.04f, y, 0.2f, 0.008f, () => StoryZoomMode == 0 ? 0.5f : (StoryZoomMode - 1) / 2f,
                f => { int m = 1 + Mathf.Clamp(Mathf.RoundToInt(f * 2f), 0, 2); if (m != StoryZoomMode) { StoryZoomMode = m; ApplyZoomMode(); Hands.Impulse(UnityEngine.XR.XRNode.RightHand, 0.35f + 0.15f * m, 0.04f); } }, () => s_BoxMarks),
              "BOXES: BODY ONLY, ONE BOX, TWO BOXES (a box from that box, for the smallest parts). A tick in the hand at each level.");
            y -= 0.022f;
            m_HandMenu.LiveLine(() => "BOXES  <b>" + (StoryZoomMode == 0 ? "AUTO" : StoryZoomMode == 1 ? "BODY ONLY" : StoryZoomMode == 2 ? "ONE BOX" : "TWO BOXES") + "</b>"
                + "    " + PlayerLine,
                y, 0.0068f, 0.016f, AnatomyCubeMenu.CubeGlass.SubInk);
            y -= 0.026f;
            // Round 11: how it is drawn, without leaving the sequence (owner: "opening the menu's visualization option makes How
            // it works vanish"; "add a transparency control"; "an x-ray-through mode"), and the player's options that were
            // only on the big panel (owner: "what is on the main menu panel that is NOT on the hand panel? Add those").
            var Cy = AnatomyCubeMenu.Kind.Cycler;
            // Round 14: the styles as bubbles (as on the LENS page), and SEE-THROUGH as a small button (owner: "make it smaller").
            y = StyleBubbles(m_HandMenu, y + 0.004f) - 0.008f;
            T(m_HandMenu.Add("SEE-THROUGH", -0.111f, y, 0.088f, () => StorySeeLevel = (StorySeeLevel + 1) % SeeLevelNames.Length, null,
                () => "SEE " + SeeLevelNames[StorySeeLevel], 0.026f, Cy),
              "SEE-THROUGH: OFF (all solid), LIGHT and DENSE (the resting parts are glass, the explained ones solid), HOLLOW (everything glass, so you see inside the eye or the heart).");
            T(m_HandMenu.Add("LOOP", -0.03f, y, 0.068f, () => StoryLoop = !StoryLoop, () => StoryLoop, null, 0.028f, Tg), "LOOP: play the sequence again and again.");
            T(m_HandMenu.Add("NAMES", 0.039f, y, 0.064f, () => StoryPointers = !StoryPointers, () => StoryPointers, null, 0.028f, Tg), "NAMES: the name beside each lit part.");
            T(m_HandMenu.Add("X-RAY THROUGH", 0.118f, y, 0.088f, () => XrayThrough = !XrayThrough, () => XrayThrough, null, 0.028f, Tg),
              "X-RAY THROUGH: whatever lies between your eyes and the parts being explained is not drawn, so nothing hides them.");
            y -= 0.03f;
            AnatomyCubePanel_FitHand(HandStories, y);
            m_HandMenu.BakeIcons(HandStories);
            m_HandMenu.AddPage = saved;
            m_HandMenu.SetPage(m_HandMenu.CurrentPage);
            BuildHandSensors();
        }

        /// <summary>Round 10 (owner: "option to HIDE the menu"): the big panel and its fly-out off, the hand menu stays.</summary>
        public bool BigPanelShown => m_Menu != null && m_Menu.gameObject.activeSelf;
        void SetBigPanel(bool on)
        {
            if (m_Menu == null) return;
            m_Menu.gameObject.SetActive(on);
            if (on && m_Menu.CurrentPage != AboutPage && m_Menu.CurrentPage != MainPage) m_Menu.SetPage(MainPage);   // 0.2.63: the page that carries the hand menu
            if (!on && DetailOpen) OpenFly(FlyPage);   // the same page again closes the fly-out
            Notify(on ? "BIG PANEL shown" : HandMenuMode == 2 ? "BIG PANEL hidden: the MENU pane on your left wrist stays (HAND MENU OFF needs the big panel)"
                                       : "BIG PANEL hidden: everything is on the hand menu (? HELP brings it back)", false);
        }

        const string PanelThemeTip = "PANEL STYLE: GLASS (the standard look), AIR (no panel, no edges - only the buttons in the air), OPAQUE (solid dark), BONE, VESSEL (tinted). Remembered.";

        public void SetPanelTheme(int k)
        {
            AnatomyCubeMenu.SetTheme(k);
            try { PlayerPrefs.SetInt("anatomycube.panelTheme", AnatomyCubeMenu.ThemeIndex); PlayerPrefs.Save(); } catch (System.Exception) { }
            Notify("PANEL STYLE " + AnatomyCubeMenu.Theme.Name, false);
        }

        /// <summary>
        /// Round 15 (owner: "make it a question mark settings icon"): the help button is a gear with the "?" on it - help and
        /// settings live on that page. The icon sits behind; the "?" is centred in front of it.
        /// </summary>
        static AnatomyCubeMenu.Button HelpGear(AnatomyCubeMenu.Button b)
        {
            if (b?.Label == null) return b;
            b.Label.alignment = TMPro.TextAlignmentOptions.Center;
            var lp = b.Label.transform.localPosition;
            b.Label.transform.localPosition = new Vector3(b.Rect.center.x, b.Rect.center.y, lp.z - 0.006f);
            b.Label.rectTransform.sizeDelta = new Vector2(b.Rect.width, b.Rect.height);
            b.Label.fontStyle = TMPro.FontStyles.Bold;
            return b;
        }

        void AnatomyCubePanel_FitHand(int page, float bottom) => m_HandMenu.PageHeight[page] = HandH / 2f - bottom + 0.012f;
    }
}
