using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// The main panel = the hand menu (0.2.63, owner after the 0.2.62 headset test, 26 Nov 2026: "I do not like that the hand menu
    /// has different [tabs] than the main menu, and main menu is so awkwardly big. The tabs don't match from the hand menu to main
    /// menu. Modify the main menu like hand menu so the tabs would match").
    ///
    /// The floating main panel (m_Menu) no longer has a face of its own. Its page 0 (MainPage) CARRIES the hand menu object itself:
    /// the same tab bar (EXPLORE / HOW IT WORKS / DEVICES / CELLULAR / ?), the same pages and the same buttons, scaled for the panel's
    /// distance (MainScale) - one set of builders, one set of buttons, so the two can never drift apart again. Over it, a slim title
    /// strip of the main panel's own: the drag handle and the status line (the notices, what is playing, what is in the lens).
    ///  - The hand menu is in ONE place at a time: on the wrist while it is open there, otherwise on the main panel (while the main
    ///    panel is shown and on page 0). While it is on the wrist the main panel shows only its strip, which says so.
    ///  - ABOUT / CREDITS / TERMS (and MEASURE, TOUR) stay the main panel's own page (AboutPage), at its old full width.
    ///  - The main panel is moved as before: its title, or a grip / trigger on any glass of it that is not a button.
    /// Before: 34 cm wide, up to 58 cm tall, plus a 34 cm fly-out sheet beside it (69 cm across with a sheet open), about 73 cm
    /// from the eye. After: HandW x MainScale = 24 cm wide, no fly-outs; the height is the hand menu's (one height on every tab).
    /// </summary>
    public partial class AnatomyCubeSection
    {
        /// <summary>The main panel's page that carries the hand menu (page 0, so every old SetPage(0) lands on it).</summary>
        public const int MainPage = 0;
        /// <summary>The hand menu's scale on the main panel (on the wrist: HandScale 0.55). 0.7 keeps the main panel no taller
        /// than the old one (0.58 m) with 24 cm of width; its text reads at the hand menu's size from about 1.3 x its distance.</summary>
        public const float MainScale = 0.70f;
        const float MainStripH = 0.05f, MainStripGap = 0.003f;   // (5 cm: AnatomyCubeMenu.FitGlass never makes glass shorter than that; a shorter strip had its glass lying over the carried tab row, taking its rays)
        /// <summary>The old minimal face (round 8, AnatomyCubePanel.cs) is archived: not built since 0.2.63.</summary>
        static readonly bool MainFaceArchived = true;
        bool m_DemoArchivedDone;

        /// <summary>The main panel's width while it carries the hand menu.</summary>
        public static float MainHostW => HandW * MainScale;
        /// <summary>The local y (in the main panel) of the carried hand menu's top edge.</summary>
        float MainHostTop => PanelH / 2f - MainStripH - MainStripGap;

        /// <summary>The main panel is up and on the page that carries the hand menu.</summary>
        public bool MainHosting => m_Menu != null && m_Menu.gameObject.activeSelf && m_Menu.CurrentPage == MainPage && !m_IntroHold;
        /// <summary>The hand menu is drawn on the main panel right now (not on the wrist).</summary>
        public bool HandHosted => m_HandMenu != null && m_Menu != null && m_HandMenu.transform.parent == m_Menu.transform && m_HandMenu.gameObject.activeInHierarchy;
        /// <summary>Which ray may point at the hand menu: only the right one while it rides on the left hand; either on the main panel.</summary>
        bool HandMenuRayable(HandCtl h) => HandMenuShown && (!h.Left || HandHosted);

        // The self-test close-ups show the hand menu without a tracked hand, placed by the test itself: off the main panel.
        bool m_HandPreviewOn;
        bool m_HandPreview { get => m_HandPreviewOn; set { m_HandPreviewOn = value; if (value) UnhostHandMenu(); } }

        /// <summary>The main panel's title strip (every page): the drag handle and the status line. Returns the top of the page area.</summary>
        float BuildMainFrame(float W, float H)
        {
            float hw = MainHostW, y = H / 2f - MainStripH * 0.5f;
            m_Menu.AddPage = -1;
            var handle = m_Menu.Add("ANATOMY CUBE", -hw / 2f + 0.045f, y, 0.082f, null, null, null, 0.024f, AnatomyCubeMenu.Kind.Handle); handle.Drag = true;
            T(handle, "Point here and hold the trigger to move the panel (a grip on any of its glass moves it too).");
            m_MainStatus = m_Menu.LiveLabel(MainStatusText, 0.043f, y, hw - 0.098f, 0.0068f, AnatomyCubeMenu.CubeGlass.SubInk);
            m_MainStatus.textWrappingMode = TMPro.TextWrappingModes.Normal; m_MainStatus.fontSizeMin = 4.5f;   // (a long notice: two lines)
            m_MainStatus.rectTransform.sizeDelta = new Vector2((hw - 0.098f) * 100f, (MainStripH - 0.006f) * 100f);
            m_Menu.PageHeight[MainPage] = MainStripH; m_Menu.PageWidth[MainPage] = hw;
            m_Menu.BakeIcons(-1);
            return H / 2f - MainStripH - 0.008f;
        }
        TMPro.TextMeshPro m_MainStatus;
        float m_MainActiveAt = -1f; string m_MainActive = "";

        /// <summary>The strip's words: a notice for 4 s, else what is going on (as the old status line and IN LENS readout said).</summary>
        string MainStatusText()
        {
            if (Time.unscaledTime < m_NoticeUntil) return m_Notice;
            if (!Ready) return m_Status;
            if (HandMenuShown && !HandHosted) return "<alpha=#BB>the menu is on your wrist now - close it there to have it here";
            if (m_StoryActive) return $"<color=#9FE8FF>PLAYING: {m_StorySource?.Name}</color>";
            if (CellularActive) return "<color=#9FE8FF>CELLULAR</color>  " + CellFilmShort(m_CellFilmId);
            if (Time.unscaledTime - m_MainActiveAt > 0.5f)   // (the lens's contents, twice a second: LensShares walks the systems)
            {
                m_MainActiveAt = Time.unscaledTime; string a = ActiveLine; int nl = a.IndexOf('\n');
                m_MainActive = nl > 0 ? a.Substring(0, nl) : a;
            }
            return m_MainActive;
        }

        /// <summary>The hand menu onto the main panel, under its strip, at MainScale (the same plane: it faces the eyes with it).</summary>
        void HostHandMenu()
        {
            var t = m_HandMenu.transform;
            if (t.parent != m_Menu.transform) t.SetParent(m_Menu.transform, false);
            t.localPosition = new Vector3(0f, MainHostTop - HandH * 0.5f * MainScale, 0f);
            t.localRotation = Quaternion.identity; t.localScale = Vector3.one * MainScale;
        }

        /// <summary>The hand menu back to the world at its wrist size (the wrist code then places it).</summary>
        void UnhostHandMenu()
        {
            if (m_HandMenu == null) return;
            var t = m_HandMenu.transform;
            if (t.parent != null) t.SetParent(null, true);
            t.localScale = Vector3.one * HandScale;
        }

        /// <summary>The main panel as drawn now (self-test): width and height in metres of glass, the carried menu included.</summary>
        public Vector2 MainPanelSize()
        {
            if (m_Menu == null) return Vector2.zero;
            float s = m_Menu.transform.lossyScale.x;
            if (m_Menu.CurrentPage != MainPage) return new Vector2(m_Menu.Width, m_Menu.GlassHeight) * s;
            float gh = m_HandMenu != null && m_HandMenu.GlassHeight > 0f ? m_HandMenu.GlassHeight : HandH;
            return new Vector2(Mathf.Max(m_Menu.Width, HandW * MainScale), MainStripH + MainStripGap + gh * MainScale) * s;
        }
    }
}
