using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Anatomy
{
    public partial class AnatomyCubeSection
    {
        public const string AddonInstallLabel = "GET ADD-ON";
        const string AddonCoverResource = "AnatomyCubeAddonCellular";
        public const string AddonHowToFile = "Get Add-on opens the download in your browser. Sign in if asked. Then choose Browse local add-on and select the .acm in Downloads.";
        public const string AddonHowToStore = "Buy it with the button above in Meta's own checkout; it then downloads and opens by itself. Bought already? It downloads here too.";
        /// <summary>The card's line of how (0.2.62: a store build buys through Meta; a development build picks the file).</summary>
        public static string AddonHowTo => AddonStoreMode ? AddonHowToStore : AddonHowToFile;

        /// <summary>The last reason the add-on was not installed (a picked file refused, the picker failing, the folder scan
        /// refusing the file); null after a good mount.</summary>
        static string s_AddonRefusal;
        AnatomyCubeMenu.Button m_AddonCardButton;
        TextMeshPro m_AddonCardState; Renderer m_AddonCover;
        /// <summary>The card's state line as last drawn (rich text), and whether its cover picture was found (self-test).</summary>
        public string AddonCardStateShown => m_AddonCardState != null ? m_AddonCardState.text : "";
        public bool AddonCoverShown => m_AddonCover != null && m_AddonCover.enabled && m_AddonCover.sharedMaterial != null && m_AddonCover.sharedMaterial.mainTexture != null;

        static Dictionary<string, object> s_AddonDownloads;
        public static string AddonDownloadUrl(string sku)
        {
            if (s_AddonDownloads == null)
            {
                var config = Resources.Load<TextAsset>("AnatomyCubeAddonDownloads");
                s_AddonDownloads = config == null ? new Dictionary<string, object>() : CellJson.Obj(CellJson.Parse(config.text));
            }
            if (sku == null || !s_AddonDownloads.TryGetValue(sku, out var value)) return null;
            return System.Uri.TryCreate(value as string, System.UriKind.Absolute, out var uri) && uri.Scheme == "https" ? uri.AbsoluteUri : null;
        }

        string FirstLockedFilm()
        {
            foreach (string id in CellListed) if (CellLocked(id)) return id;
            return null;
        }

        public int AddonInstallPresses { get; private set; }
        public void AddonInstallPressed() => AddonGetFor(null);
        void AddonGetFor(string film)
        {
            AddonInstallPresses++;
            string sku = film == null ? CellAddonSku : CellModuleSku(film);
            if (ModulePicking || ModuleBusy || IapBusy) { ModuleNotify("An add-on action is already in progress.", false); return; }
            if (AddonStoreMode)
            {
                if (sku != null && s_IapPacks.TryGetValue(sku, out var pack)) StartCoroutine(IapPressed(pack));
                return;
            }
            var url = AddonDownloadUrl(sku);
            if (url == null) { ModuleNotify("Download unavailable. Use Browse local add-on to choose an .acm file.", true); return; }
            try
            {
                Application.OpenURL(url);
                ModuleNotify("Download opened in your browser. After downloading, choose Browse local add-on.", false, sku);
            }
            catch (System.Exception e) { ModuleNotify("Could not open the browser: " + e.Message, true); }
        }

        public string AddonGetLabel() => AddonLabelFor(null);
        string AddonLabelFor(string film)
        {
            string sku = film == null ? CellAddonSku : CellModuleSku(film);
            if (AddonStoreMode && sku != null && s_IapPacks.TryGetValue(sku, out var pack))
            {
                string label = AddonActionLabel(pack);
                return label.StartsWith("BUY ADD-ON") ? "GET ADD-ON" + label.Substring(10) : label;
            }
            return "GET ADD-ON";
        }

        AnatomyCubeMenu.Button AddBrowseButton(AnatomyCubeMenu menu, float x, float y, float width, float height)
        {
            var button = menu.Add("BROWSE LOCAL ADD-ON", x, y, width, ModulePickStart, () => ModulePicking || ModuleBusy,
                null, height, AnatomyCubeMenu.Kind.Action);
            button.Tip = ModulePickTip;
            button.NoGhost = true;
            return button;
        }

        /// <summary>"Cellular Mechanisms - 12 narrated films": the add-on in one line (the prompt card's title, the CELLULAR bar).</summary>
        public string AddonOneLine { get { AddonRefresh(); return m_AddonOneLine; } }
        string m_AddonOneLine = "";

        static CubeModule CellAddonMounted(string sku = CellAddonSku) { foreach (var m in s_ModulesMounted) if (m.Sku == sku) return m; return null; }

        /// <summary>The listed films the add-on holds: the mounted module's own list; else the listed films not in the APK
        /// (apk-films.json); else (a build with every film) all listed films but Krebs, as packed (ADDONS.md 2c).</summary>
        List<string> AddonFilms()
        {
            var r = new List<string>();
            foreach (var id in CellListed)
                if (CellModuleSku(id) == CellAddonSku && (s_ApkFilms == null || !s_ApkFilms.Contains(id))) r.Add(id);
            return r;
        }

        // The card's lines change only when the add-on's state does: built then, not every frame.
        int m_AddonKey = int.MinValue; string m_AddonFilmsText = "", m_AddonSizeText = "", m_AddonStateText = "", m_AddonStateRich = "", m_AddonTip = "";
        int m_AddonPointerN = -1; string m_AddonPointerText;

        void AddonRefresh()
        {
            int pct = ModuleBusy ? Mathf.RoundToInt(ModuleProgress * 100f) : -1;
            int key = (((ModuleStamp * 31 + pct) * 31 + (ModuleBusy ? 1 : 0) + (s_ModuleCopying ? 2 : 0) + (ModulePicking ? 4 : 0) + (s_ApkFilmsRead ? 8 : 0) + (s_ModulePickCopied ? 32 : 0) + (m_CellCatalogueDone ? 16 : 0)) * 31
                      + (s_AddonRefusal ?? "").GetHashCode()) * 31 + (ModuleStatus ?? "").Length
                      + (AddonStoreMode ? (IapStamp * 7 + (IapDownloading ? IapPercent() : -1)) * 1000003 : 0);
            if (key == m_AddonKey) return;
            m_AddonKey = key;
            var films = AddonFilms(); var m = CellAddonMounted();
            var names = new List<string>(); foreach (var id in films) names.Add(CellFilmShort(id).ToLowerInvariant());
            m_AddonFilmsText = $"<b>{CellPlural(films.Count, "narrated film")}:</b> " + string.Join(", ", names);
            m_AddonOneLine = CellAddonTitle + "  -  " + CellPlural(films.Count, "narrated film");
            m_AddonTip = AddonStoreMode
                ? $"{AddonActionLabel()}: {CellAddonTitle} - {CellPlural(films.Count, "narrated film")}, each from the whole body down to molecules: {string.Join(", ", names)}. "
                  + "Meta's own checkout opens (the price is the store's); the file then downloads, is checked and opened; the films unlock at once, no restart."
                : AddonHowToFile;
            long mb = 1048576;
            if (!AddonStoreMode) m_AddonSizeText = AddonSizeLine(CellAddonSku);
            else if (m != null) m_AddonSizeText = $"SIZE  {m.SourceBytes / mb} MB file, {m.Bytes / mb} MB installed";
            else if (s_CellAddonBytes > 0) m_AddonSizeText = $"SIZE  about {s_CellAddonBytes / mb} MB  (needs {(2 * s_CellAddonBytes + 64 * mb) / mb} MB free to install)";
            else m_AddonSizeText = AddonStoreMode ? "SIZE  as shown in the Meta store" : "SIZE  as on the build page";
            // The state, in the loader's own terms.
            string st; string col;
            if (ModuleBusy && s_ModuleCopying) { st = $"COPYING {Mathf.Max(0, pct)} %"; col = "#FFFFFF"; }
            else if (ModuleBusy && (ModuleStatus ?? "").Contains("unpacking")) { st = $"CHECKING + UNPACKING {Mathf.Max(0, pct)} %"; col = "#FFFFFF"; }
            else if (ModulePicking) { st = ModuleBusy || s_ModulePickCopied ? "CHECKING THE FILE ..." : "CHOOSE THE FILE IN THE FILE PICKER ..."; col = "#FFFFFF"; }
            else if (m != null)
            {
                int n = 0; foreach (var id in m.Items) if (CellIsListed(id)) n++;
                st = $"INSTALLED v{m.Version}  -  {CellPlural(n, "film")} unlocked"; col = "#9BE7A8";
            }
            else if (AddonStoreMode && (IapDownloading || IapCheckingOut)) st = IapCardState(out col);   // (a download or checkout now says more than an old refusal)
            else if (s_AddonRefusal != null) { st = "NOT INSTALLED: " + AnatomyLibrary.Ascii(s_AddonRefusal, 170); col = "#FFC34D"; }
            else if (AddonStoreMode) st = IapCardState(out col);   // 0.2.62: BUY ADD-ON <price> / DOWNLOADING n % / OWNED ... (AnatomyCubeAddonStore)
            else if (s_ApkFilmsRead && s_ApkFilms == null) { st = "NOT INSTALLED  -  this build already holds every film"; col = "#C9B07A"; }
            else { st = "NOT INSTALLED"; col = "#C9B07A"; }
            m_AddonStateText = st; m_AddonStateRich = $"<color={col}><b>{st}</b></color>";
            if (m_AddonCardButton != null) m_AddonCardButton.Tip = m_AddonTip;
            if (m_CellAddonFile != null) m_CellAddonFile.Tip = AddonStoreMode ? AddonStoreTip : AddonHowToFile;
        }

        /// <summary>The card's state in plain words (what AddonCardStateShown draws, without its colour).</summary>
        public string AddonCardState() { AddonRefresh(); return m_AddonStateText; }

        /// <summary>The CELLULAR page's status line while listed films are locked (and the add-on code has nothing else to say):
        /// where to install them. null = nothing locked.</summary>
        string AddonPointerLine()
        {
            if (!s_ApkFilmsRead || ModulePicking) return null;
            int n = CellLockedCount();
            if (n == 0) return null;
            if (IncludedFilmsBuild) return ModulesStartDone
                ? "Some included film files are unavailable. Check that the app finished installing."
                : "Preparing included films ...";
            if (n != m_AddonPointerN)
            {
                m_AddonPointerN = n;
                m_AddonPointerText = $"{CellPlural(n, "locked film")}. Select a film for its add-on.";
            }
            return m_AddonPointerText;
        }

        /// <summary>The ADD-ONS card, top down from y (the heading's line). Returns the y of the next row.</summary>
        float BuildAddonCard(AnatomyCubeMenu menu, float y)
        {
            menu.Heading("ADD-ONS", y + 0.002f); y -= 0.022f;
            const float cardW = 0.31f, cardH = 0.084f, picW = 0.128f, picH = 0.072f;   // the cover is 16:9 (512 x 288)
            float cy = y - cardH * 0.5f;
            menu.Quad("Add-on card", new Vector3(0f, cy, -0.0045f), new Vector2(cardW, cardH), new Color(1f, 1f, 1f, 0.06f));
            float picX = -cardW * 0.5f + 0.006f + picW * 0.5f;
            m_AddonCover = menu.Quad("Add-on cover", new Vector3(picX, cy, -0.0052f), new Vector2(picW, picH), Color.white);
            var tex = Resources.Load<Texture2D>(AddonCoverResource);
            if (tex != null) { tex.wrapMode = TextureWrapMode.Clamp; m_AddonCover.material.mainTexture = tex; }
            else { m_AddonCover.enabled = false; Debug.LogWarning("[Modules] the add-on cover Resources/" + AddonCoverResource + " is missing: the card shows no picture"); }
            float colL = picX + picW * 0.5f + 0.008f, colR = cardW * 0.5f - 0.006f, colW = colR - colL, colX = (colL + colR) * 0.5f;
            TextMeshPro Left(TextMeshPro l, float h, bool wrap, float min)
            {
                l.alignment = wrap ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;   // (the box stays centred at colX)
                l.rectTransform.sizeDelta = new Vector2(colW * 100f, h * 100f);
                l.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
                l.overflowMode = TextOverflowModes.Ellipsis; l.fontSizeMin = min;
                return l;
            }
            Left(menu.LiveLabel(() => "<b>" + CellAddonTitle + "</b>", colX, cy + 0.029f, colW, 0.0098f, AnatomyCubeMenu.CubeGlass.Ink), 0.021f, false, 7f);
            Left(menu.LiveLabel(() => { AddonRefresh(); return m_AddonFilmsText; }, colX, cy + 0.003f, colW, 0.0064f, AnatomyCubeMenu.CubeGlass.SubInk), 0.03f, true, 5.4f);
            Left(menu.LiveLabel(() => { AddonRefresh(); return m_AddonSizeText; }, colX, cy - 0.027f, colW, 0.0062f, AnatomyCubeMenu.CubeGlass.SubInk), 0.014f, false, 5f);
            y -= cardH + 0.004f;
            // The state, full width (a refusal is long: two lines).
            m_AddonCardState = menu.LiveLine(() => { AddonRefresh(); return ModuleLine() ?? m_AddonStateRich; }, y - 0.010f, 0.0085f, 0.021f, AnatomyCubeMenu.CubeGlass.Ink);
            m_AddonCardState.textWrappingMode = TextWrappingModes.Normal; m_AddonCardState.fontSizeMin = 5.5f;
            y -= 0.022f + 0.02f;
            m_AddonCardButton = menu.Add(AddonInstallLabel, AddonStoreMode ? 0f : -0.079f, y, AddonStoreMode ? cardW : 0.152f, AddonInstallPressed, () => ModulePicking || IapBusy, AddonGetLabel, 0.036f, AnatomyCubeMenu.Kind.Action);
            if (!AddonStoreMode) AddBrowseButton(menu, 0.079f, y, 0.152f, 0.036f);
            m_AddonCardButton.NoGhost = true; m_AddonCardButton.Tip = AddonStoreMode ? AddonStoreTip : ModulePickTip;
            if (m_AddonCardButton.Label != null) { m_AddonCardButton.Label.fontStyle = FontStyles.Bold; m_AddonCardButton.Label.fontSizeMax = 12f; }
            m_AddonKey = int.MinValue; AddonRefresh();   // (the button's tip: the films by name)
            y -= 0.018f + 0.016f;
            var how = menu.LiveLine(() => AddonHowTo, y, 0.0068f, 0.026f, AnatomyCubeMenu.CubeGlass.SubInk);
            how.textWrappingMode = TextWrappingModes.Normal;
            return y - 0.036f;
        }
    }
}
