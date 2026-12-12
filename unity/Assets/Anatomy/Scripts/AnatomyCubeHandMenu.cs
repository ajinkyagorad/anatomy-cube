using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Round 4 (owner, on 0.2.4):
    ///  - "the entire thing would have just been the hand ... those 12 small spheres, and then the
    ///    colour, layers and tissue all in the hand": the lens controls (shape, style, colour,
    ///    tissue, cuts) are built ONCE by BuildLensControls, for the panel's LENS page and for a hand
    ///    menu above the left controller. Where they show is a setting (HAND MENU: AUTO / ALWAYS / OFF).
    ///  - "style and colour don't follow ... you have merged all the style and color": STYLE (how
    ///    surfaces are drawn) and COLOUR (what the colours mean, laid over the style) are separate
    ///    headed groups, and every preview shows the combination you would get: the style swatches
    ///    are drawn with the current colouring, the colour swatches with the current style.
    ///  - "the colour things shading ... in front of me ... should be on the hand": the current /
    ///    next style swatches beside the lens are gone; the hand menu shows the current choice.
    ///  - "if I hover at one button for 2 or more seconds, show what the button does along the ray":
    ///    every button has a Tip, shown beside the ray's end after a 2 s hover.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        static readonly string[] ShapeShort = { "BOX", "SPHERE", "HEXAGON", "OCTAHEDRON", "DODECA", "SLICE" };
        static readonly string[] ColourShort = { "ANATOMY", "STRUCTURE", "LEFT/RIGHT", "LAYERS" };
        // Round 4 (owner: "the hand panel is always on ... I need it minimized as a watch on my wrist,
        // so I can tap the watch to open it"): WATCH (default) keeps a small watch face on the left
        // wrist; tap it (ray or fingertip) to open or close the menu.
        static readonly string[] HandMenuModes = { "WRIST", "ALWAYS", "OFF" };

        static readonly string[] StyleTips =
        {
            "SOLID: lit, opaque surfaces. The plain look.",
            "X-RAY: see-through, only the edges glow. Shows what lies behind.",
            "GLASS: clear glass with bright rims. See-through, costs frame time.",
            "HOLOGRAM: cyan see-through scan lines.",
            "CEL: flat cartoon bands with dark outlines.",
            "CLAY: one neutral matte colour, so only the shape reads.",
            "NORMALS: colour by surface direction (a debug look that shows form).",
            "DEPTH: warm = nearer the lens centre, cool = farther away.",
            "CONTOUR: rings at fixed distances from the lens centre, like a map.",
            "SLICES: thin horizontal slices with gaps between them.",
            "SECTION: faint surfaces, solid cut faces: shows what the lens cuts through.",
            "INK: pale paper with dark outlines, like a drawing.",
        };
        static readonly string[] ColourTips =
        {
            "ANATOMICAL colour: arteries red, veins blue, nerves yellow, liver red-brown, lungs pink, cartilage blue-white ... Laid over the style you chose.",
            "COLOUR BY STRUCTURE: every structure its own colour, so neighbours stand apart.",
            "COLOUR LEFT / RIGHT: the body's left half blue, its right half orange.",
            "COLOUR BY LAYERS: bands by distance from the lens centre, like onion layers.",
        };
        static readonly string[] GroupTips =
        {
            "BONE on / off: the bones. Combine with any other tissue.",
            "ATTACH on / off: where muscles attach to bone (origins and insertions).",
            "JOINTS on / off: cartilage, ligaments and joint capsules.",
            "MUSCLE on / off: the muscles.",
            "VESSELS on / off: arteries (red) and veins (blue).",
            "LYMPH on / off: lymph nodes, vessels and lymphoid organs.",
            "NERVES on / off: brain, spinal cord, nerves, eye and ear.",
            "ORGANS on / off: heart, lungs, gut, glands.",
            "SKIN on / off: the skin, inside the lens (a simpler model than the rest).",
        };
        static readonly string[] TissueTips =
        {
            "ALL TISSUE: everything inside the lens.",
            "BONE + JOINTS only inside the lens (with cartilage and ligaments).",
            "MUSCLES only (with their tendons and attachments).",
            "VESSELS only: arteries and veins.",
            "NERVES + SENSES only: brain, spinal cord, nerves, eye and ear.",
            "ORGANS only: heart, lungs, gut, glands.",
        };

        // ---- shared controls ----------------------------------------------------------------------

        static void T(AnatomyCubeMenu.Button b, string tip) { if (b != null) b.Tip = tip; }

        /// <summary>
        /// The lens controls, top down from y: SHAPE, STYLE, COLOUR, TISSUE, and a row with CUTS and
        /// the lens size. The same buttons on the panel and on the hand. Returns the y below them.
        /// </summary>
        /// <summary>
        /// Round 14 (owner: "the style is confusing ... better if there are bubbles, sphere, cell-like, instead of any text, so the
        /// user can just select"): the twelve styles as their own spheres, two rows of six, no text; the name and what it does
        /// on a 2 s hover; the chosen one lit. Returns the y under the grid.
        /// </summary>
        float StyleBubbles(AnatomyCubeMenu menu, float y)
        {
            BuildSwatchAssets();
            y -= 0.006f;
            for (int k = 0; k < StyleNames.Length; k++)
            {
                int st = k; float x = (k % 6 - 2.5f) * 0.053f;
                var b = menu.Add("", x, y, 0.049f, () => SetStyle(st), () => Style == st, null, 0.042f, AnatomyCubeMenu.Kind.Choice);
                menu.Swatch(b, m_SwatchMesh, m_StyleSwatch[k], 0.03f);
                T(b, StyleNames[k] + ": " + StyleTips[k]);
                if (k % 6 == 5) y -= 0.046f;
            }
            return y + 0.012f;
        }

        /// <summary>Round 14: the three zoom levels as tiny cube pictures, each pressable, over the BOXES slider's stops.</summary>
        void ZoomIcons(AnatomyCubeMenu menu, float x0, float x1, float y)
        {
            string[] tip = { "BODY ONLY: real size, nothing magnified.", "ONE BOX: the region magnified beside the body.", "TWO BOXES: a box from that box, for the smallest parts." };
            for (int m = 0; m < 3; m++)
            {
                int mode = m + 1;
                T(menu.Add("", Mathf.Lerp(x0, x1, m * 0.5f), y, 0.036f, () => { if (StoryZoomMode != mode) { StoryZoomMode = mode; ApplyZoomMode(); Hands.Impulse(UnityEngine.XR.XRNode.RightHand, 0.35f + 0.15f * mode, 0.04f); } },
                    () => StoryZoomMode == mode, null, 0.03f, AnatomyCubeMenu.Kind.Choice, "zoom" + m), tip[m]);
            }
        }

        float BuildLensControls(AnatomyCubeMenu menu, float y, bool hand)
        {
            var K = AnatomyCubeMenu.Kind.Choice;
            string Head(int row, string name, string what) =>
                (LensSelected && GridRow == row ? "<color=#FFFFFF>> " + name + "  (left stick < >)</color>" : "<b>" + name + "</b>") + "  <alpha=#AA>" + what;

            menu.Heading("SHAPE  -  the lens you move through the body", y + 0.002f); y -= 0.018f;
            for (int k = 0; k < 6; k++)
            {
                var sh = (Shape)k;
                float x = (k % 3 - 1) * 0.105f;
                var b = menu.Add(ShapeShort[k], x, y, 0.102f, () => SetShape(sh), () => LensShape == sh,
                    sh == Shape.Slice ? () => LensShape == Shape.Slice ? "SLICE " + SliceAxes[m_SliceAxis].Substring(0, 3) : "SLICE" : (Func<string>)null, 0.029f, K, ShapeIcons[k]);
                T(b, sh == Shape.Slice ? "SLICE: a thin flat lens. Press again to turn it: coronal, axial, sagittal."
                                       : $"{ShapeNames[k]} lens: everything inside it is drawn at full detail.");
                if (k % 3 == 2) y -= 0.031f;
            }
            y += 0.004f;
            menu.LiveLine(() => Head(0, "STYLE", "how the surfaces are drawn"), y, 0.0078f, 0.018f, AnatomyCubeMenu.CubeGlass.SubInk);
            y -= 0.018f;
            y = StyleBubbles(menu, y);
            menu.LiveLine(() => SideMode ? "<color=#FFD54A><b>COLOUR</b>  SIDES L / R is on (VIEW + BODY): it overrides these - pick one to turn it off</color>"
                                         : Head(1, "COLOUR", "what the colours mean, laid over the style"), y, 0.0078f, 0.018f, AnatomyCubeMenu.CubeGlass.SubInk);
            y -= 0.018f;
            for (int k = 0; k < SegmentNames.Length; k++)
            {
                int sg = k; float x = (k - 1.5f) * 0.0805f;
                var b = menu.Add(ColourShort[k], x, y, 0.079f, () => SetSegment(sg), () => Segment == sg, null, 0.028f, K);
                menu.Swatch(b, m_SwatchMesh, m_SegmentSwatch[k], 0.018f);
                T(b, ColourTips[k]);
            }
            y -= 0.03f;
            menu.LiveLine(() => Head(2, "TISSUE", "what is drawn inside the lens: ALL, or any mix"), y, 0.0078f, 0.018f, AnatomyCubeMenu.CubeGlass.SubInk);
            y -= 0.018f;
            // ALL, the quick groups and DETAIL (every kind, and presets). Any mix draws (round 4:
            // skin, fascia, arteries vs veins were missing, and only one tissue at a time).
            for (int k = 0; k < 12; k++)
            {
                int g = k - 1; float x = (k % 4 - 1.5f) * 0.0805f;
                AnatomyCubeMenu.Button b;
                if (k == 0)
                {
                    // ALL and NONE share the first cell (round 4: "I need to have an option of none").
                    T(menu.Add("NONE", x + 0.0205f, y, 0.038f, NoTissue, () => TissueCats == 0, null, 0.029f, K), "NONE: everything off, then turn on just what you want.");
                    b = menu.Add("ALL", x - 0.0205f, y, 0.038f, AllTissue, () => (TissueCats & AllCats) == AllCats, null, 0.029f, K);
                }
                // Round 9 (owner: "you should just expand the buttons in the hand menu itself"): on the hand, DETAIL opens
                // the hand menu's own MORE TISSUE page; on the panel, the sheet beside it.
                else if (k == 11) b = hand ? menu.Add("DETAIL", x, y, 0.079f, () => SetHandPage(HandDetail), null, null, 0.029f, AnatomyCubeMenu.Kind.Action)
                                           : menu.Add("DETAIL", x, y, 0.079f, ToggleDetail, () => DetailOpen, null, 0.029f, AnatomyCubeMenu.Kind.Toggle);
                else b = menu.Add(TissueGroups[g].name, x, y, 0.079f, () => ToggleGroup(g), () => GroupOn(g), null, 0.029f, K, TissueGroups[g].icon);
                T(b, k == 0 ? "ALL: every kind of tissue in the lens (skin stays as you set it)." : k == 11 ? "DETAIL: a strip beside the panel with every kind of structure on / off (cartilage, ligaments, fascia, tendons, heart ...) and presets." : TissueGroups[g].tip);
                if (k % 4 == 3) y -= 0.031f;
            }
            y -= 0.002f;
            T(menu.Add("HOLLOW", -0.121f, y, 0.078f, () => SetFilledCuts(false), () => !FilledCuts, null, 0.029f, K),
              "CUTS HOLLOW: the lens cuts every structure open, so you look into it like a shell.");
            T(menu.Add("FILLED", -0.041f, y, 0.078f, () => SetFilledCuts(true), () => FilledCuts, null, 0.029f, K),
              "CUTS FILLED: closed structures are filled where the lens cuts them, like a real anatomical section. Flat lens faces only (not the sphere).");
            T(menu.Add("LENS -", 0.041f, y, 0.078f, () => RequestedSize = Mathf.Max(MinSize * Mathf.Min(1f, BodyScale), RequestedSize * 0.8f)), "Make the lens smaller.");
            T(menu.Add("LENS +", 0.121f, y, 0.078f, () => RequestedSize = Mathf.Min(MaxSize, RequestedSize * 1.25f)),
              "Make the lens bigger. If the frame rate needs it, the lens is held smaller (the meter turns yellow).");
            y -= 0.033f;
            return y;
        }

        /// <summary>
        /// The previews follow the combination you would get (round 4): style swatches with the
        /// current colouring, colour swatches with the current style (and its see-through blend).
        /// Called when the style or the colouring changes, never per frame.
        /// </summary>
        void RefreshSwatches()
        {
            if (m_StyleSwatch == null) return;
            foreach (var m in m_StyleSwatch) m.SetFloat("_SwatchSegment", Segment);
            foreach (var m in m_SegmentSwatch)
            {
                m.SetFloat("_SwatchStyle", Style);
                SetBlend(m, SeeThrough[Style]);
                m.renderQueue = SeeThrough[Style] ? (int)UnityEngine.Rendering.RenderQueue.Transparent + 5 : -1;
            }
        }

        // ---- the hand menu ------------------------------------------------------------------------

        AnatomyCubeMenu m_HandMenu;
        public int HandMenuMode { get; private set; }   // 0 AUTO, 1 ALWAYS, 2 OFF
        public bool HandMenuShown => m_HandMenu != null && m_HandMenu.gameObject.activeSelf;
        const float HandScale = 0.55f, HandW = 0.34f, HandH = 0.94f;   // round 16d: EXPLORE holds lens + body   // round 9: tabs + HIDE LENS (glass fits each tab); round 14: 0.66 for HOW IT WORKS with the bubbles
        AnatomyCubeMenu m_Watch;
        public bool HandOpen { get; private set; }
        float m_PokeCool;
        public void ToggleHandMenu() { HandOpen = !HandOpen; }
        // m_HandPreview (self-test close-up: show it without a tracked hand) is in AnatomyCubeMainPanel (0.2.63: it also takes the
        // menu off the main panel).

        /// <summary>
        /// Round 15 (owner: "I hid the hand panel ... I don't even have the menu panel ... I can't do anything; I need to close the
        /// app"): OFF only holds while the big panel is there. With the big panel hidden, the MENU pane stays on the wrist whatever
        /// the setting, so there is always a way back to every control.
        /// </summary>
        public int EffectiveHandMenuMode => HandMenuMode == 2 && !BigPanelShown ? 0 : HandMenuMode;

        public void SetHandMenuMode(int mode)
        {
            HandMenuMode = ((mode % 3) + 3) % 3;
            if (HandMenuMode == 2 && !BigPanelShown)
            {
                Notify("HAND MENU stays on your wrist while the big panel is hidden - otherwise there would be no menu at all", false);
                return;
            }
            Notify("HAND MENU " + HandMenuModes[HandMenuMode] + (HandMenuMode == 0 ? ": tap MENU on your left wrist to open it" : ""), false);
        }

        void BuildHandMenu()
        {
            m_HandMenu = AnatomyCubeMenu.Create(HandW, HandH);
            m_HandMenu.gameObject.name = "Cube hand menu";
            m_HandMenu.transform.localScale = Vector3.one * HandScale;
            float y = HandH / 2 - 0.018f;
            float top = BuildHandTabs(y);   // round 9: LENS / BODY / HOW IT WORKS (AnatomyCubeHandTabs)
            // Round 14 (owner: "show the budget used or left on the panel ... the reason it's a cube visualizer is the performance
            // limits of the headset"): the frame budget, on every tab, under the tabs.
            m_HandMenu.AddPage = -1; m_HandMenu.MeterBar(top - 0.002f); m_HandMenu.Meter = HandMeterReading;
            top -= 0.03f;
            m_HandMenu.AddPage = HandLens; y = top;
            // 0.2.63: with the lens size the main panel's LENS line showed (and why the frame budget holds it smaller).
            m_HandMenu.LiveLine(() => $"{ShapeName}  |  {StyleNames[EffectiveStyle]}  |  {ColourShort[Segment]}  |  {LensName}" +
                                     (FilledCuts ? "  |  FILLED" : "") + $"  |  {m_Size * 100f:0} cm" + (LensLimited ? $" <alpha=#99>(asked {RequestedSize * 100f:0}: frame budget)" : ""), y, 0.0085f, 0.02f, Color.white);
            y -= 0.022f;
            y = BuildLensControls(m_HandMenu, y, true);
            y = TurnControls(m_HandMenu, y + 0.008f);
            // The remote viewer from the hand: the hand menu is nearer than any viewer, so it can
            // always be shrunk or closed (round 4).
            T(m_HandMenu.Add("ENLARGE", -0.121f, y, 0.078f, ToggleEnlarge, () => Remote, null, 0.029f, AnatomyCubeMenu.Kind.Toggle),
              "ENLARGE on / off: the lens region magnified in a box beside the body. Grab the box to move and turn it.");
            T(m_HandMenu.Add("BOX -", -0.041f, y, 0.078f, () => RemoteEdge = Mathf.Max(0.15f, RemoteEdge / 1.3f)), "Make the enlarged box smaller. (Or grab it with both hands and push them together.)");
            T(m_HandMenu.Add("BOX +", 0.041f, y, 0.078f, () => RemoteEdge = Mathf.Min(1.5f, RemoteEdge * 1.3f)), "Make the enlarged box bigger.");
            T(m_HandMenu.Add("BRING BACK", 0.121f, y, 0.078f, BringBack), "Bring the enlarged box back beside the body, away from the panel, square to it.");
            y -= 0.033f;
            T(m_HandMenu.Add("HIDE LENS", -0.0805f, y, 0.159f, () => { LensHidden = !LensHidden; Notify(LensHidden ? "lens hidden: the body whole. HIDE LENS again to bring it back" : "lens back", false); },
                () => LensHidden, null, 0.029f, AnatomyCubeMenu.Kind.Toggle), "HIDE LENS: put the lens away and see the body whole; press again to bring it back.");
            // 0.2.63: what the main panel's LENS sheet had and the hand menu lacked (the main panel shows this very page now).
            T(m_HandMenu.Add("LOCK BOX", 0.041f, y, 0.078f, () => RemoteLocked = !RemoteLocked, () => RemoteLocked, null, 0.029f, AnatomyCubeMenu.Kind.Toggle),
              "LOCK BOX: the enlarged box stays put; the trigger no longer grabs or turns it.");
            T(m_HandMenu.Add("FOLLOWS HEAD", 0.121f, y, 0.078f, () => RemoteFollow = !RemoteFollow, () => RemoteFollow, null, 0.029f, AnatomyCubeMenu.Kind.Toggle),
              "FOLLOWS HEAD: the enlarged box drifts to stay beside the body on the side you look from.");
            y = BuildHandBody(y - 0.02f);
            AnatomyCubePanel_FitHand(HandLens, y);
            m_HandMenu.BakeIcons(HandLens);
            BuildHandDetail(top);
            BuildHandHelp(top);
            if (!BodyPartsOnly) BuildHandCellular(top);   // CELLULAR (0.3.0): the Krebs film's page (AnatomyCubeCellularUi)
            if (!BodyPartsOnly) BuildHandMech(top);   // CELLULAR-MECH: mechanism library page
            m_HandMenu.AddPage = HandStories; m_HandStoriesTop = top;
            m_HandMenu.AddPage = -1;
            // 0.2.63: on the main panel the same x closes the main panel (? HELP > BIG PANEL, or the wrist MENU, brings everything back).
            T(m_HandMenu.Add("x", HandW / 2 - 0.02f, HandH / 2 - 0.018f, 0.026f, () => { if (HandHosted) SetBigPanel(false); else HandOpen = false; }, null, null, 0.026f, AnatomyCubeMenu.Kind.Round),
              "Close: on your wrist, back to the MENU pane there; on the main panel, the main panel closes (? HELP > BIG PANEL brings it back).");
            m_HandMenu.BakeIcons(-1);
            m_HandMenu.SetPage(HandLens);
            RefreshRoomThumbs();   // 0.2.41: the room pictures from the start, not only after a tab press
            if (!BodyPartsOnly) BuildHandStories();
            m_HandMenu.gameObject.SetActive(false);
            // The wrist panel. Round 10 (owner, 1 Nov 2026: "that watch doesn't mean 12-hour clock ... something
            // holographic panel, flat ... very simple ... no diamond, yellow stuff ... it's not a game, it's an application"):
            // no dial, no hour marks, no strap, no icon - one small flat pane of the menus' glass that says MENU.
            m_Watch = AnatomyCubeMenu.Create(0.064f, 0.03f);
            m_Watch.gameObject.name = "Cube wrist panel";
            m_Watch.HideGlass();   // the button is the pane: one sheet of glass, not two
            var w = m_Watch.Add("MENU", 0f, 0f, 0.062f, ToggleHandMenu, () => HandOpen, null, 0.028f, AnatomyCubeMenu.Kind.Action);
            w.Tip = "The menu: tap to open or close it (point and click, or touch it with your right fingertip).";
            m_Watch.BakeIcons(-1);
            m_Watch.gameObject.SetActive(false);
        }

        LineRenderer m_Strap;

        /// <summary>The watch strap: an arc over the back of the wrist (only the back half: nothing occludes the far side).</summary>
        void DrawStrap(bool on, Vector3 axis, Vector3 along, Vector3 back)
        {
            if (m_Strap == null) { if (!on) return; m_Strap = ThumbLine("Cube watch strap", 15, 0.011f); m_Strap.loop = false;
                m_Strap.sharedMaterial.color = new Color(0.08f, 0.16f, 0.2f, 0.55f); }
            m_Strap.enabled = on;
            if (!on) return;
            Vector3 side = Vector3.Cross(along, back).normalized;
            for (int i = 0; i < 15; i++)
            {
                float a = Mathf.Lerp(-80f, 80f, i / 14f) * Mathf.Deg2Rad;
                // The wrist is wider than it is thick: an ellipse, 3.2 cm across, 2.2 cm to the back.
                m_Strap.SetPosition(i, axis + back * (Mathf.Cos(a) * 0.022f) + side * (Mathf.Sin(a) * 0.032f));
            }
        }

        /// <summary>
        /// WATCH: a small watch face on the left wrist; tapping it opens the menu above the controller
        /// (facing the eyes, owner rule: top leaning back). ALWAYS keeps the menu open, OFF hides both.
        /// It never shows while the left hand is carrying something.
        /// </summary>
        void UpdateHandMenu(float dt)
        {
            if (m_HandMenu == null) return;
            UpdateCtlSlots();   // the DEVICES tab's control row: only the running device's own buttons
            CellChooserUpdate();   // the CELLULAR tab's film tiles: only the chosen chip's films (AnatomyCubeCellularUi)
            AddonPromptUpdate();   // 0.2.63: the GET ADD-ON card at a pressed locked film (AnatomyCubeAddonPrompt)
            if (m_HandPreview) return;
            var hands = Hands; var anchor = hands != null ? hands.LeftAnchor : null; var cam = Camera.main;
            bool tracked = anchor != null && anchor.gameObject.activeInHierarchy && cam != null && hands.Left.Tracked && Ready;
            int mode = EffectiveHandMenuMode;
            bool free = tracked && mode != 2 && m_LeftCtl.Mode == Hold.None && !hands.Left.GripHeld;
            bool show = free && (mode == 1 || HandOpen);
            bool watch = free && mode == 0;
            // 0.2.63: while it is not on the wrist, the hand menu is the main panel's page (AnatomyCubeMainPanel).
            bool hosted = !show && MainHosting;
            bool up = show || hosted;
            if (m_HandMenu.gameObject.activeSelf != up) m_HandMenu.gameObject.SetActive(up);
            if (m_Watch != null && m_Watch.gameObject.activeSelf != watch) m_Watch.gameObject.SetActive(watch);
            if (!watch) DrawStrap(false, default, default, default);
            if (watch)
            {
                // A WATCH on the BACK OF THE WRIST (round 5: it sat on the thumb; round 8: it sat on the palm side
                // and floated - "anchored to the back of the wrist, like a watch"). Hands: on the wrist, its face
                // out of the back of the wrist, 12 o'clock toward the fingers, tilted a little toward the eyes,
                // with a strap over the wrist. Controllers: behind the grip, on the back of the hand.
                Vector3 wp; Quaternion wr;
                if (hands.Left.Source == HandSource.Hand && hands.Left.PalmForward.sqrMagnitude > 0.5f)
                {
                    Vector3 palm = hands.LeftPalmPositionWorld, back = -hands.LeftPalmNormalWorld.normalized;
                    Vector3 along = hands.Space != null ? hands.Space.TransformDirection(hands.Left.PalmForward).normalized : hands.Left.PalmForward.normalized;
                    // PalmPosition is halfway from the wrist joint to the middle knuckle (~4.5 cm); the watch sits
                    // 2 cm up the forearm from the joint, on the skin of the back of the wrist (~2 cm above its axis).
                    Vector3 axis = palm - along * 0.065f;
                    wp = axis + back * 0.024f;
                    Vector3 face = Vector3.Slerp(back, (cam.transform.position - wp).normalized, 0.3f);
                    wr = Quaternion.LookRotation(-face, Vector3.ProjectOnPlane(along, face));
                }
                else
                {
                    wp = anchor.position - anchor.forward * 0.1f - anchor.right * 0.03f + anchor.up * 0.03f;
                    wr = Quaternion.LookRotation(wp - cam.transform.position, Vector3.up);
                    DrawStrap(false, default, default, default);
                }
                m_Watch.transform.SetPositionAndRotation(wp, wr);
                // A fingertip touch on the watch face toggles it (hands or controllers).
                m_PokeCool -= dt;
                var poke = hands.Right.Tracked ? hands.RightPokeWorld : Vector3.zero;
                if (m_PokeCool <= 0f && poke != Vector3.zero && Vector3.Distance(poke, wp) < 0.025f) { ToggleHandMenu(); m_PokeCool = 0.8f; UiFeedback(true, wp, m_RightCtl); }
            }
            if (!up) return;
            // CELLULAR begin (owner on 0.3.0-alpha1: "the panel's height / position shifts when switching tabs: keep it fixed"):
            // the glass is as tall as the tallest tab on every tab, so the panel keeps one size and one place over the wrist.
            {
                float tall = 0f; foreach (var ph in m_HandMenu.PageHeight.Values) tall = Mathf.Max(tall, ph);
                if (tall > 0f && Mathf.Abs(m_HandMenu.GlassHeight - tall) > 1e-4f) m_HandMenu.FitGlass(tall);
            }
            // CELLULAR end
            if (hosted) { HostHandMenu(); return; }   // (top-anchored under the main panel's strip: it keeps its place on every tab)
            UnhostHandMenu();
            // The page's glass (not the menu's full height) sits 5 cm above the wrist, whichever tab is open (round 14).
            float gh = (m_HandMenu.GlassHeight > 0f ? m_HandMenu.GlassHeight : HandH) * HandScale;
            var p = anchor.position + Vector3.up * (0.05f + gh - HandH * HandScale * 0.5f);
            m_HandMenu.transform.SetPositionAndRotation(p, Quaternion.LookRotation(p - cam.transform.position, Vector3.up));
        }

        /// <summary>
        /// TURN BODY as a turntable (round 4, owner: "make it a bit pretty, it looks like a time playing
        /// stuff ... rotate forever"): 45 degree steps either side, and a track with a tick every 90
        /// degrees and no fill; the knob wraps, and dragging past an end keeps turning.
        /// </summary>
        float TurnControls(AnatomyCubeMenu menu, float y)
        {
            menu.LiveLine(() => $"TURN BODY   <b>{BodyTurnFraction * 360f:0}\u00B0</b>   <alpha=#88>drag past the end to keep turning", y + 0.002f, 0.0075f, 0.018f, AnatomyCubeMenu.CubeGlass.SubInk);
            y -= 0.02f;
            var R = AnatomyCubeMenu.Kind.Round;
            T(menu.Add("<", -0.15f, y, 0.026f, () => TurnBody(-45f), null, null, 0.026f, R), "Turn the body 45 degrees one way.");
            T(menu.Add(">", 0.15f, y, 0.026f, () => TurnBody(45f), null, null, 0.026f, R), "Turn the body 45 degrees the other way.");
            var sl = menu.Slider(0f, y, 0.26f, 0.009f, () => BodyTurnFraction, SetBodyTurn, () => s_TurnMarks);
            sl.Wrap = true;
            T(sl, "TURN BODY: drag along it to turn the body; past either end it keeps turning, round and round.");
            return y - 0.028f;
        }

        // ---- tooltips -----------------------------------------------------------------------------

        public const float TipDelay = 2f;
        TextMeshPro m_TipText;
        Renderer m_TipBack;
        public string ShownTip => m_TipRoot != null && m_TipRoot.gameObject.activeSelf ? m_TipText.text : "";

        Transform m_TipRoot;

        void BuildTooltip()
        {
            // Text at the shared label convention (HoloFactory: size in metres), on a dark card.
            m_TipRoot = new GameObject("Cube tooltip").transform;
            m_TipText = HoloFactory.Label(m_TipRoot, "", new Vector3(0f, 0f, -0.001f), 0.0072f, Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(0.15f, 0.038f));
            m_TipText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            m_TipText.textWrappingMode = TextWrappingModes.Normal; m_TipText.richText = true; m_TipText.overflowMode = TextOverflowModes.Truncate;
            m_TipText.enableAutoSizing = true; m_TipText.fontSizeMin = 4.5f; m_TipText.fontSizeMax = 7.2f;
            var back = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(back.GetComponent<Collider>());
            back.transform.SetParent(m_TipRoot, false);
            back.transform.localPosition = new Vector3(0f, 0f, 0.0005f); back.transform.localScale = new Vector3(0.158f, 0.045f, 1f);
            m_TipBack = back.GetComponent<Renderer>();
            m_TipBack.sharedMaterial = new Material(Shader.Find("Sprites/Default")) { name = "Tooltip back", color = new Color(0.03f, 0.05f, 0.08f, 0.93f) };
            m_TipBack.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // Drawn after every panel: by distance, the panel's own labels sorted over the card.
            m_TipBack.sortingOrder = 99;
            m_TipText.GetComponent<MeshRenderer>().sortingOrder = 100;
            m_TipRoot.gameObject.SetActive(false);
        }

        /// <summary>After a 2 s hover on one button, its tip beside the end of the ray, facing the eyes.</summary>
        void UpdateTooltip(HandCtl h, Ray ray, float dist)
        {
            if (m_TipText == null) return;
            var b = h.Hover;
            if (b != h.TipButton) { h.TipButton = b; h.HoverSince = Time.unscaledTime; }
            bool mine = m_TipOwner == h || m_TipOwner == null;
            if (b == null || string.IsNullOrEmpty(b.Tip) || Time.unscaledTime - h.HoverSince < TipDelay)
            {
                if (mine && m_TipRoot.gameObject.activeSelf) { m_TipRoot.gameObject.SetActive(false); m_TipOwner = null; }
                return;
            }
            ShowTip(b.Tip, ray.GetPoint(dist), ray.direction);
            m_TipOwner = h;
        }
        HandCtl m_TipOwner;

        public void ShowTip(string tip, Vector3 at, Vector3 rayDir)
        {
            if (m_TipText == null) return;
            var cam = Camera.main;
            Vector3 eye = cam != null ? cam.transform.position : at - rayDir;
            // Along the ray, a little before the button and just above it, so it never covers the button.
            Vector3 p = at - rayDir * 0.03f + Vector3.up * 0.035f;
            m_TipRoot.gameObject.SetActive(true);
            if (m_TipText.text != tip) m_TipText.text = tip;
            m_TipRoot.SetPositionAndRotation(p, Quaternion.LookRotation(p - eye, Vector3.up));
        }

        // ---- button feedback: sound and touch ---------------------------------------------------
        // Round 4 (owner: "I need the sound feedbacks on the button, like hovering feedback ...
        // button tactile feedback and the clicking feedback"). A soft tick when the ray enters a
        // button and a click when it is pressed, from the button's position; with a controller,
        // a light buzz on hover and a firm one on the click (tracked hands have no motor, so the
        // sound carries it). Both clips are made in code (no audio files). SOUND OFF silences them.

        AudioSource m_UiAudio;
        AudioClip m_HoverClip, m_ClickClip;
        public int UiSounds { get; private set; }   // played so far (self-test)

        static AudioClip Tone(string name, float seconds, Func<float, float> wave)
        {
            const int rate = 48000;
            int n = Mathf.CeilToInt(seconds * rate);
            var data = new float[n];
            for (int i = 0; i < n; i++) data[i] = Mathf.Clamp(wave(i / (float)rate), -1f, 1f);
            var clip = AudioClip.Create(name, n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        void BuildFeedback()
        {
            // Hover: a 25 ms high tick. Click: a short noise transient on a falling two-tone "tock".
            m_HoverClip = Tone("UI hover", 0.025f, t => 0.22f * Mathf.Sin(2f * Mathf.PI * 2600f * t) * Mathf.Exp(-t / 0.006f));
            var rng = new System.Random(3);
            m_ClickClip = Tone("UI click", 0.06f, t =>
                0.55f * Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(1500f, 900f, t / 0.06f) * t) * Mathf.Exp(-t / 0.018f)
                + (t < 0.004f ? 0.35f * ((float)rng.NextDouble() * 2f - 1f) * (1f - t / 0.004f) : 0f));
            var go = new GameObject("Cube UI sound");
            m_UiAudio = go.AddComponent<AudioSource>();
            m_UiAudio.playOnAwake = false; m_UiAudio.spatialBlend = 0.6f; m_UiAudio.minDistance = 0.3f; m_UiAudio.maxDistance = 4f;
            m_UiAudio.volume = 0.8f;
        }

        void UiFeedback(bool click, Vector3 at, HandCtl h)
        {
            if (click) NotePress(at);   // 0.2.63: where the press landed (AnatomyCubeAddonPrompt)
            if (!m_Muted && m_UiAudio != null)
            {
                m_UiAudio.transform.position = at;
                m_UiAudio.PlayOneShot(click ? m_ClickClip : m_HoverClip, click ? 1f : 0.55f);
                UiSounds++;
            }
            var hands = Hands;
            if (hands != null) hands.Impulse(h.Left ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand, click ? 0.55f : 0.12f, click ? 0.035f : 0.012f);
        }
    }
}
