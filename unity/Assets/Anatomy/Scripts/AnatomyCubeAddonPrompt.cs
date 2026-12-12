using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// GET ADD-ON where the user meets the add-on (0.2.63, owner on 0.2.62, 26 Nov 2026: "I click on many things, add-on not
    /// install ... at each place you could just have a button to get add-on").
    /// Every press of a locked (greyed) film - a film chooser tile, a body-map dot or card, a direct start - ends in CellLockedPress,
    /// which now also opens this small card RIGHT THERE (where the press landed, a few cm toward the eye, facing it):
    ///   "Cellular Mechanisms  -  12 narrated films" / which film is in it / one big GET ADD-ON button / the store's state.
    /// The button is the same single action as every other add-on button, AddonInstallPressed (store build: Meta's checkout or the
    /// download, its label GET ADD-ON &lt;price&gt; / DOWNLOADING n % / the store's message; development build: the file install).
    /// The card closes with its x, after 20 s unpointed and idle, or by itself once the film is unlocked (owned and mounted).
    /// </summary>
    public partial class AnatomyCubeSection
    {
        const float PromptW = 0.27f, PromptH = 0.128f, PromptScale = 0.75f, PromptLife = 20f;
        AnatomyCubeMenu m_AddonPrompt;
        AnatomyCubeMenu.Button m_AddonPromptButton;
        string m_AddonPromptFilm; float m_AddonPromptUntil;
        Vector3 m_LastPressAt; float m_LastPressTime = -10f;

        public bool AddonPromptShown => m_AddonPrompt != null && m_AddonPrompt.gameObject.activeSelf;
        public string AddonPromptFilm => AddonPromptShown ? m_AddonPromptFilm : null;
        public AnatomyCubeMenu.Button AddonPromptButton => m_AddonPromptButton;
        public Transform AddonPromptTransform => m_AddonPrompt != null ? m_AddonPrompt.transform : null;

        /// <summary>Where the last press landed (ray end or fingertip), world.</summary>
        void NotePress(Vector3 at) { m_LastPressAt = at; m_LastPressTime = Time.unscaledTime; }

        static System.Collections.Generic.Dictionary<string, object> s_AddonSizes;
        string m_AddonPromptSize;
        int m_AddonPromptNoticeAtOpen;

        static string AddonSizeLine(string sku)
        {
            if (s_AddonSizes == null)
            {
                var asset = Resources.Load<TextAsset>("AnatomyCubeAddonSizes");
                if (asset == null) return "";
                s_AddonSizes = CellJson.Obj(CellJson.Parse(asset.text));
            }
            if (sku == null || !s_AddonSizes.TryGetValue(sku, out var item)) return "";
            double download = CellJson.Num(CellJson.Get(item, "download"));
            double stored = download + CellJson.Num(CellJson.Get(item, "payload"));
            const double mib = 1048576d;
            return $"Download {download / mib:F1} MiB   |   App storage {stored / mib:F1} MiB";
        }

        string AddonPromptStatus()
        {
            if (ModuleBusy || ModulePicking || IapBusy || IapDownloading) return ModuleLine() ?? m_AddonPromptSize;
            if (m_ModuleNoticeNumber != m_AddonPromptNoticeAtOpen &&
                (m_ModuleNoticeWarn || m_ModuleNoticeSku == CellModuleSku(m_AddonPromptFilm)))
                return ModuleLine() ?? m_AddonPromptSize;
            string sku = CellModuleSku(m_AddonPromptFilm);
            return AddonStoreMode && sku != null && s_IapPacks.TryGetValue(sku, out var pack)
                ? IapCardState(out _, pack) : m_AddonPromptSize;
        }

        void BuildAddonPrompt()
        {
            m_AddonPrompt = AnatomyCubeMenu.Create(PromptW, PromptH);
            m_AddonPrompt.gameObject.name = "Cube add-on prompt";
            m_AddonPrompt.transform.localScale = Vector3.one * PromptScale;
            // a dark backing in front of the glass: the card sits over the film tiles, whose pictures must not show through its words
            m_AddonPrompt.Quad("Add-on prompt backing", new Vector3(0f, 0f, -0.001f), new Vector2(PromptW - 0.012f, PromptH - 0.012f), new Color(0.03f, 0.035f, 0.045f, 0.9f));
            float y = PromptH / 2f - 0.019f;
            var title = m_AddonPrompt.LiveLabel(() => "<b>" + CellModuleTitle(m_AddonPromptFilm) + "</b>", -0.014f, y, PromptW - 0.06f, 0.0095f, AnatomyCubeMenu.CubeGlass.Ink);
            title.fontSizeMin = 6f;
            T(m_AddonPrompt.Add("x", PromptW / 2f - 0.018f, y, 0.024f, AddonPromptHide, null, null, 0.024f, AnatomyCubeMenu.Kind.Round), "Close this card (the film stays greyed until the add-on is in).");
            y -= 0.023f;
            m_AddonPrompt.LiveLabel(() => m_AddonPromptFilm == null ? "" : m_CellEntries.TryGetValue(m_AddonPromptFilm, out var film) ? film.Title : CellFilmShort(m_AddonPromptFilm),
                0f, y, PromptW - 0.03f, 0.0068f, AnatomyCubeMenu.CubeGlass.SubInk);
            y -= 0.033f;
            m_AddonPromptButton = m_AddonPrompt.Add("GET ADD-ON", AddonStoreMode ? 0f : -0.062f, y, AddonStoreMode ? PromptW - 0.03f : 0.12f, () => AddonGetFor(m_AddonPromptFilm), () => ModulePicking || IapBusy, () => AddonLabelFor(m_AddonPromptFilm), 0.042f, AnatomyCubeMenu.Kind.Action);
            m_AddonPromptButton.NoGhost = true; m_AddonPromptButton.Tint = new Color(.55f, .42f, .12f);
            if (!AddonStoreMode) AddBrowseButton(m_AddonPrompt, 0.062f, y, 0.12f, 0.042f);
            m_AddonPromptButton.Tip = AddonHowTo;
            if (m_AddonPromptButton.Label != null) { m_AddonPromptButton.Label.fontStyle = TMPro.FontStyles.Bold; m_AddonPromptButton.Label.fontSizeMax = 13f; }
            y -= 0.032f;
            var st = m_AddonPrompt.LiveLabel(AddonPromptStatus, 0f, y, PromptW - 0.03f, 0.0068f, AnatomyCubeMenu.CubeGlass.Ink);
            st.fontSizeMin = 4.5f;
            m_AddonPrompt.BakeIcons(-1);
            m_AddonPrompt.gameObject.SetActive(false);
        }

        /// <summary>A locked film was pressed: the card opens where the press landed (or in front of the eyes for a press from code).</summary>
        void AddonPromptShow(string id)
        {
            if (m_AddonPrompt == null || id == null) return;
            var eyeT = CellHead;
            Vector3 eye = eyeT != null ? eyeT.position : new Vector3(0f, 1.6f, 0f);
            Vector3 fwd = eyeT != null ? eyeT.forward : Vector3.forward;
            Vector3 at = Time.unscaledTime - m_LastPressTime < 0.6f ? m_LastPressAt : eye + fwd * 0.5f - Vector3.up * 0.08f;
            Vector3 toEye = eye - at; float d = toEye.magnitude;
            Vector3 p = d > 0.12f ? at + toEye / d * 0.05f : at;   // a few cm in front of what was pressed, so it covers nothing behind
            m_AddonPrompt.transform.SetPositionAndRotation(p, Quaternion.LookRotation(p - eye, Vector3.up));   // faces the eyes, top leaning back
            m_AddonPromptFilm = id;
            m_AddonPromptSize = AddonSizeLine(CellModuleSku(id));
            m_AddonPromptNoticeAtOpen = m_ModuleNoticeNumber;
            m_AddonPromptUntil = Time.unscaledTime + PromptLife;
            m_AddonPrompt.gameObject.SetActive(true);
        }

        public void AddonPromptHide() { if (m_AddonPrompt != null) m_AddonPrompt.gameObject.SetActive(false); m_AddonPromptFilm = null; }

        /// <summary>Every frame: closes once the film is unlocked, or when it has been left alone for a while.</summary>
        void AddonPromptUpdate()
        {
            if (!AddonPromptShown) return;
            bool busy = ModulePicking || ModuleBusy || IapBusy || IapDownloading;
            if (busy) { m_AddonPromptUntil = Mathf.Max(m_AddonPromptUntil, Time.unscaledTime + 6f); return; }   // (the progress shows on it)
            if (!CellLocked(m_AddonPromptFilm) || Time.unscaledTime > m_AddonPromptUntil) AddonPromptHide();
        }

        /// <summary>The card under the ray, for every input loop (cube, body map, film).</summary>
        void AddonPromptRay(Ray ray, ref AnatomyCubeMenu.Button button, ref float menuDist, ref bool onPanel, ref AnatomyCubeMenu hitMenu)
        {
            if (!AddonPromptShown) return;
            if (m_AddonPrompt.Raycast(ray, out var b, out float d, out bool on) && on && (!onPanel || d < menuDist))
            {
                button = b; menuDist = d; onPanel = true; hitMenu = m_AddonPrompt;
                m_AddonPromptUntil = Mathf.Max(m_AddonPromptUntil, Time.unscaledTime + 6f);
            }
        }
    }
}
