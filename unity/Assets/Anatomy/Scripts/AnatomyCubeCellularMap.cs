using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// CELLULAR BODY MAP (0.2.56; owner 17 Nov 2026, "Main menu for Cellular"): the main view of the CELLULAR tab. Pressing
    /// CELLULAR with no film playing shows the whole person in the view box - the films' own body context, framed exactly as
    /// every film's first key (h1: the whole body, 2.7 m away, from the front) - with a glowing dot at each site where a listed
    /// film happens (the data team's films[].site, staged in cellular/catalogue.json).
    ///
    ///  - Point at a dot (or its label): it grows white, its organ glows, a soft tick and a light buzz, as on every control.
    ///  - Trigger on a site with ONE listed film: that film plays from its start in the same box. A film's journey begins at
    ///    the whole body, and the map hands over its own view, so the film starts on the picture that was there.
    ///  - Trigger on a site with SEVERAL: big choice cards (picture, title, one line) fan out in front of the box, facing you.
    ///    Never more than three at once: up to three films are shown as films; more are grouped by the chooser's own
    ///    categories (ENERGY, SUGARS, FATS ...), a category with one film shown as that film, a category with several as one
    ///    card that opens its films; more than three categories go in pages of three (MORE). Two presses at most today.
    ///  - Dots and their leaders are drawn on top of the body (never hidden behind it) and the view turns with the sticks and
    ///    the right grip as in the films; the left grip moves the box.
    ///  - HOME (hand page, beside the player; and a HOME pill beside the film's subtitle strip in the room) stops the film and
    ///    comes back here. STOP still ends everything (back to the anatomy cube). The category chooser stays on the hand page.
    ///  - Sites are the data team's (films[].site, batch B1, data/body-map/README.md): one dot per site.key at site.dot (the
    ///    thigh capillary's dot sits on the muscle's real feeding artery, 4 cm from the thigh muscle's; a thin line goes to the
    ///    true site.pos where the two differ visibly), the 2-3 word site.name on its label, and site.mesh from the body-map pack
    ///    lit while the dot is pointed at. What lights up is said on the label: a marker ring is labelled as a marker, the belly
    ///    fat's mesh as the abdominal wall under the fat (the bank has no fat layer).
    ///  - Cost: the films' light body context (skeleton 28 k, muscles 37 k triangles) and the body-map pack's light organs (2-2.5 k
    ///    each), about 70 k triangles; all dots are one instanced draw (and one for their halos).
    /// </summary>
    public partial class AnatomyCubeSection
    {
        /// <summary>A place on the body where listed films happen (one dot).</summary>
        public sealed class CellSite
        {
            public string Key, Name, Label, Organ, Stage, DotWhy;   // the data team's films[].site (batch B1: key, name, dot, dotWhy, mesh)
            public Vector3 Pos;                    // body metres: the TRUE site.pos (averaged over the site's films: they differ by 0.3 mm at most)
            public Vector3 DotPos;                 // body metres: site.dot, the display position (one per key); site.pos when it has none
            public bool Offset;                    // the dot is not on the true point (a thin line to it, when the two differ visibly)
            public readonly List<string> Films = new List<string>();   // listed films only, in CellListed order
            public string MeshFile, MeshName, MeshKind = "anatomy", MeshLabel = "", MeshNote = "";   // site.mesh: what lights up (pack body-map)
            // per frame
            public Vector3 Room, Local; public bool InView; public int Side; public float LabelY = float.NaN;
            public Transform LabelRoot; public TextMeshPro LabelText; public Transform LabelGlass; public Vector2 LabelSize; public Vector3 LabelCentre;
        }
        sealed class CellMapMesh
        {
            public string File, Name, Kind = "anatomy"; public Color Colour = Color.white; public float Opacity = 1f, Inflate = 1f; public bool LitOnly;
            public Mesh Mesh; public CellSite Site; public MaterialPropertyBlock Mpb;
        }
        /// <summary>One choice card: a film, or a category of films at the site (it opens them).</summary>
        public sealed class CellMapItem { public string Film, Group, GroupLabel; public readonly List<string> Films = new List<string>(); }
        sealed class CellCardSlot
        {
            public Transform Root; public HoloPanel Glass; public Renderer Pic, PicA, PicB; public TextMeshPro Tag, Title, Line;
            public CellMapItem Item; public bool On; public float Hover; public Texture PicSet, PicASet, PicBSet;
        }
        sealed class CellPill { public Transform Root; public HoloPanel Glass; public TextMeshPro Text; public Vector2 Size; public bool On; public float Hover; }
        struct CellMapHit { public int Kind, Index; public float Dist; public int Code => Kind == 0 ? -1 : Kind * 1000 + Index; }
        const int CellMapHitDot = 1, CellMapHitCard = 2, CellMapHitPill = 3;

        public const int CellMapCardMax = 3;
        const float CellMapDotR = 0.004f, CellMapPickR = 0.02f, CellCardW = 0.15f, CellCardH = 0.2f, CellCardPitch = 0.165f, CellMapLabelX = 0.105f, CellMapLabelZ = -0.08f, CellMapLabelGap = 0.058f;

        readonly List<CellSite> m_CellSites = new List<CellSite>();
        readonly Dictionary<string, CellSite> m_CellSiteOf = new Dictionary<string, CellSite>();   // listed film -> its site
        readonly List<string> m_CellSitesHidden = new List<string>();                             // sites in the catalogue with no listed film
        readonly List<string> m_CellSitesMissing = new List<string>();                            // listed films without a site
        readonly List<CellMapMesh> m_CellMapMeshes = new List<CellMapMesh>();
        public IReadOnlyList<CellSite> CellSites => m_CellSites;
        public string CellSiteNote { get; private set; } = "";

        bool m_CellMapOn, m_CellMapLoading, m_CellMapMeshesDone, m_CellMapRead;
        /// <summary>The body map is the frame: the CELLULAR tab's main view is open and no film plays.</summary>
        public bool CellMapActive => m_CellMapOn && !CellularActive;
        /// <summary>Its body has been read (the dots need only the catalogue).</summary>
        public bool CellMapReady => m_CellMapMeshesDone;
        public int CellMapTriangles { get; private set; }
        public int CellMapDrawCalls { get; private set; }
        public int CellMapDotsShown { get; private set; }
        public int CellMapHoverTicks { get; private set; }
        public string CellMapHint { get; private set; } = "";

        // The view: the films' first key, turned by the viewer (yaw and pitch only: no roll, so a film's view takes over exactly).
        CellV3 m_CellMapT0 = new CellV3(0, 0.95, 0), m_CellMapDir0 = CellularFilm.Front; double m_CellMapD0 = 2.7;
        CellV3 m_CellMapDir = CellularFilm.Front; double m_CellMapZoom = 1.0;
        Matrix4x4 m_CellMapM = Matrix4x4.identity;
        double CellMapD => m_CellMapD0 * m_CellMapZoom;

        // The choices that are open: a site, inside it a category (or none), and a page.
        int m_CellMapSite = -1, m_CellMapPage; string m_CellMapGroup; readonly List<CellMapItem> m_CellMapItems = new List<CellMapItem>();
        public int CellMapOpenSite => m_CellMapSite;
        public string CellMapOpenGroup => m_CellMapGroup;
        public int CellMapPages => Mathf.Max(1, (m_CellMapItems.Count + CellMapCardMax - 1) / CellMapCardMax);
        int m_CellMapHoverCode = -1, m_CellMapHoverCodeNext = -1; string m_CellMapOpening;
        readonly Dictionary<HandCtl, int> m_CellMapPointed = new Dictionary<HandCtl, int>();
        float m_CellMapClock;

        Transform m_CellMapRoot, m_CellMapHintRoot, m_CellMapHeadRoot; TextMeshPro m_CellMapHintText, m_CellMapHeadText; string m_CellMapHintKey, m_CellMapHeadKey;
        readonly CellCardSlot[] m_CellCards = new CellCardSlot[CellMapCardMax];
        readonly CellPill[] m_CellMapPills = new CellPill[2];   // 0 BACK / CLOSE, 1 MORE
        CellPill m_CellMapAddonPill;                              // ADD-ON FROM FILE, right of the hint strip, while a film is locked (AnatomyCubeModulePick)
        const int CellMapAddonPillIndex = 2;
        CellPill m_CellDiagPill, m_CellReplayPill, m_CellChoosePill;
        void CellChooseAnotherFilm()
        {
            CellFpsHidePanel();
            CellStopAll();
            if (m_HandMenu == null) return;
            CellChipPage = 0;
            m_CellListVer++;
            SetHandPage(HandCellular);
            if (m_Menu == null) { HandOpen = true; return; }
            SetBigPanel(true);
            m_Menu.SetPage(MainPage);
            var head = CellHead;
            if (head != null)
            {
                Vector3 ahead = Vector3.ProjectOnPlane(head.forward, Vector3.up);
                if (ahead.sqrMagnitude < .0001f) ahead = Vector3.forward;
                Vector3 position = head.position + ahead.normalized * .72f - Vector3.up * .045f;
                CellFace(m_Menu.transform, position, head.position);
            }
            HandOpen = false;
        }

        bool CellEndHit(CellPill pill, HandCtl hand, Ray ray, bool pressed)
        {
            if (!CellFilmEnded || pill == null || !pill.Root.gameObject.activeInHierarchy ||
                !CellRectHit(pill.Root, pill.Size * 0.5f, Vector3.zero, ray, out _)) return false;
            if (pressed)
            {
                UiFeedback(true, pill.Root.position, hand);
                if (pill == m_CellReplayPill) CellPlay();
                else CellChooseAnotherFilm();
            }
            return true;
        }

        CellPill m_CellHomePill; readonly Dictionary<HandCtl, bool> m_CellHomeHover = new Dictionary<HandCtl, bool>();
        CellRibbons m_CellMapLines; Mesh m_CellMapDotMesh; Material m_CellMapDotMat, m_CellMapHaloMat, m_CellMapRingMat; MaterialPropertyBlock m_CellMapDotMpb;
        readonly Matrix4x4[] m_CellMapDotM = new Matrix4x4[128];
        bool m_CellMapLabelsBuilt;
        readonly List<CellSite> m_CellMapSide = new List<CellSite>();   // (one side's labels, reused every frame)
        int m_CellMapHeadHash = int.MinValue, m_CellMapPillHash = int.MinValue;

        // ---- the catalogue's sites ----------------------------------------------------------------------------------------

        static Color CellMapColour(string s, Color fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            try { return CellularFilm.Hex(Convert.ToInt32(s.TrimStart('#'), 16)); } catch (Exception) { return fallback; }
        }
        /// <summary>A catalogue file reference under StreamingAssets/anatomy-cube/: "pack:p/f" through the films' own pack resolver
        /// (CellRefPath, data/films-ship/SHIP.md), anything else relative to cellular/.</summary>
        static string CellMapPath(string file) => file.StartsWith("pack:", StringComparison.Ordinal) ? CellRefPath("", file, null) : "cellular/" + file;

        /// <summary>From the staged catalogue (CellReadCatalogue): every listed film's site, grouped by the site's label, and the
        /// body the map draws under them. A site holding no listed film gets no dot.</summary>
        void CellMapReadCatalogue(object j)
        {
            m_CellSites.Clear(); m_CellSiteOf.Clear(); m_CellSitesHidden.Clear(); m_CellSitesMissing.Clear(); m_CellMapMeshes.Clear();
            m_CellMapRead = true;
            CellV3 V3(object a) { var l = CellJson.Arr(a); return new CellV3(CellJson.Num(l[0]), CellJson.Num(l[1]), CellJson.Num(l[2])); }
            var bm = CellJson.Get(j, "bodyMap");
            var view = CellJson.Get(bm, "view");
            if (view != null)
            {
                try { m_CellMapT0 = V3(CellJson.Get(view, "t")); m_CellMapD0 = CellJson.Num(CellJson.Get(view, "d")); m_CellMapDir0 = V3(CellJson.Get(view, "dir")).Normalized; }
                catch (Exception e) { Debug.LogWarning("[Cellular] body map view: " + e.Message); m_CellMapT0 = new CellV3(0, 0.95, 0); m_CellMapD0 = 2.7; m_CellMapDir0 = CellularFilm.Front; }
                if (!(m_CellMapD0 > 0.1)) m_CellMapD0 = 2.7;
            }
            var meshes = CellJson.Get(bm, "meshes") as List<object>;
            if (meshes != null)
                foreach (var mo in meshes)
                    m_CellMapMeshes.Add(new CellMapMesh { File = CellJson.Str(CellJson.Get(mo, "file")), Name = CellJson.Str(CellJson.Get(mo, "mesh")),
                        Colour = CellMapColour(CellJson.Str(CellJson.Get(mo, "colour")), Color.white), Opacity = CellJson.Get(mo, "opacity") != null ? CellJson.F(CellJson.Get(mo, "opacity")) : 1f });
            else
            {
                // (a catalogue staged before the body map: the films' body context as every film has it)
                m_CellMapMeshes.Add(new CellMapMesh { File = "pack:body-context/meshes-lod.bin", Name = "body/skeleton|lod1", Colour = CellularFilm.Hex(0xe8e2d4) });
                m_CellMapMeshes.Add(new CellMapMesh { File = "pack:body-context/meshes-lod.bin", Name = "body/muscles_context|lod1", Colour = CellularFilm.Hex(0x9c4048), Opacity = 0.22f });
            }
            var sums = new Dictionary<CellSite, (Vector3 sum, int n)>();
            var hidden = new Dictionary<string, string>();   // key -> name: sites whose films are none of them listed
            foreach (var fo in CellJson.Get(j, "films") as List<object> ?? new List<object>())
            {
                string id = CellJson.Str(CellJson.Get(fo, "id"));
                var so = CellJson.Get(fo, "site");
                if (so == null) { if (CellIsListed(id)) m_CellSitesMissing.Add(id); continue; }
                string label = AnatomyLibrary.Ascii(CellJson.Str(CellJson.Get(so, "label")), 60);
                string name = AnatomyLibrary.Ascii(CellJson.Str(CellJson.Get(so, "name")), 30); if (name.Length == 0) name = label;
                string key = CellJson.Str(CellJson.Get(so, "key")); if (key.Length == 0) key = label.ToLowerInvariant();   // (a catalogue before B1: by its label)
                if (!CellIsListed(id)) { if (!hidden.ContainsKey(key)) hidden[key] = name; continue; }
                Vector3 pos;
                try { pos = V3(CellJson.Get(so, "pos")).ToVector3(); } catch (Exception) { m_CellSitesMissing.Add(id); continue; }
                var s = m_CellSites.Find(x => x.Key == key);
                if (s == null)
                {
                    s = new CellSite { Key = key, Name = name, Label = label, Organ = AnatomyLibrary.Ascii(CellJson.Str(CellJson.Get(so, "organ")), 60), Stage = AnatomyLibrary.Ascii(CellJson.Str(CellJson.Get(so, "stage")), 60),
                                       DotWhy = AnatomyLibrary.Ascii(CellJson.Str(CellJson.Get(so, "dotWhy")), 400) };
                    try { s.DotPos = V3(CellJson.Get(so, "dot")).ToVector3(); } catch (Exception) { s.DotPos = new Vector3(float.NaN, 0, 0); }   // (none: the true point)
                    var mo = CellJson.Get(so, "mesh");
                    if (mo != null)
                    {
                        s.MeshFile = CellJson.Str(CellJson.Get(mo, "file")); s.MeshName = CellJson.Str(CellJson.Get(mo, "mesh"));
                        string kind = CellJson.Str(CellJson.Get(mo, "kind")); s.MeshKind = kind.Length > 0 ? kind : s.MeshName.StartsWith("marker/", StringComparison.Ordinal) ? "marker" : "anatomy";
                        s.MeshLabel = AnatomyLibrary.Ascii(CellJson.Str(CellJson.Get(mo, "label")), 160); s.MeshNote = AnatomyLibrary.Ascii(CellJson.Str(CellJson.Get(mo, "note")), 48);
                        if (s.MeshNote.Length == 0 && s.MeshKind == "marker") s.MeshNote = "ring: a marker, not anatomy";   // (a marker is never shown as if it were anatomy)
                        if (s.MeshFile.Length > 0 && s.MeshName.Length > 0 && m_CellMapMeshes.Find(m => m.Name == s.MeshName) == null)
                        {
                            var op = CellJson.Get(mo, "opacity"); var inf = CellJson.Get(mo, "inflate");
                            m_CellMapMeshes.Add(new CellMapMesh { File = s.MeshFile, Name = s.MeshName, Kind = s.MeshKind, Site = s,
                                Colour = CellMapColour(CellJson.Str(CellJson.Get(mo, "colour")), s.MeshKind == "marker" ? Color.white : new Color(0.8f, 0.3f, 0.3f)),
                                Opacity = op != null ? CellJson.F(op) : 1f, Inflate = inf != null ? Mathf.Clamp(CellJson.F(inf), 1f, 1.1f) : 1f,
                                LitOnly = CellJson.Str(CellJson.Get(mo, "when")) == "lit" });
                        }
                    }
                    m_CellSites.Add(s); sums[s] = (Vector3.zero, 0);
                }
                if (s.Films.Contains(id)) continue;
                s.Films.Add(id); m_CellSiteOf[id] = s;
                var (sum, n) = sums[s]; sums[s] = (sum + pos, n + 1);
            }
            foreach (var s in m_CellSites)
            {
                s.Pos = sums[s].sum / Mathf.Max(1, sums[s].n);
                if (float.IsNaN(s.DotPos.x)) s.DotPos = s.Pos;
                s.Offset = (s.DotPos - s.Pos).magnitude > 0.012f;   // (more than 3 mm in the box at the map's scale: a line to the true point)
                s.Films.Sort((a, b) => Array.IndexOf(CellListed, a).CompareTo(Array.IndexOf(CellListed, b)));
            }
            foreach (var kv in hidden) if (m_CellSites.Find(x => x.Key == kv.Key) == null) m_CellSitesHidden.Add(kv.Value);
            // (one dot per key, and no two keys share one: the data team's rule. Said in the log if it is ever broken.)
            for (int a = 0; a < m_CellSites.Count; a++)
                for (int b = a + 1; b < m_CellSites.Count; b++)
                    if ((m_CellSites[a].DotPos - m_CellSites[b].DotPos).magnitude < 0.02f) Debug.LogWarning($"[Cellular] body map: the dots of {m_CellSites[a].Key} and {m_CellSites[b].Key} are under 2 cm apart");
            m_CellMapLabelsBuilt = false;
            CellSiteNote = $"{m_CellSites.Count} sites with listed films ({string.Join(", ", m_CellSites.ConvertAll(s => s.Key + " " + s.Films.Count + (s.Offset ? " (dot off its true point)" : "")))})"
                         + (m_CellSitesHidden.Count > 0 ? $"; no dot (no listed film): {string.Join(", ", m_CellSitesHidden)}" : "")
                         + (m_CellSitesMissing.Count > 0 ? $"; listed films without a site: {string.Join(", ", m_CellSitesMissing)}" : "");
            Debug.Log("[Cellular] body map: " + CellSiteNote);
        }

        /// <summary>The body under the dots: each mesh file read once, only the names the map draws taken from it.</summary>
        IEnumerator CellMapLoad()
        {
            if (m_CellMapLoading || m_CellMapMeshesDone) yield break;
            m_CellMapLoading = true;
            float until = Time.realtimeSinceStartup + 30f;
            while (!m_CellCatalogueDone && Time.realtimeSinceStartup < until) yield return null;
            if (!m_CellMapRead) CellMapReadCatalogue(new Dictionary<string, object>());   // (no catalogue: the body without dots)
            var files = new Dictionary<string, HashSet<string>>();
            foreach (var mm in m_CellMapMeshes) { if (!files.TryGetValue(mm.File, out var set)) files[mm.File] = set = new HashSet<string>(); set.Add(mm.Name); }
            var got = new Dictionary<string, Mesh>();
            foreach (var kv in files)
            {
                // (a ".gz" reference is inflated; the fallback "pack:body-context/meshes-lod.bin" is "meshes-lod.bin.gz" in a --gzip
                // ship form: tried second. The body-map pack itself is never compressed: SHIP.md "Size flags".)
                var tries = kv.Key.EndsWith(".bin", StringComparison.Ordinal) ? new[] { kv.Key, kv.Key + ".gz" } : new[] { kv.Key };
                string err = null;
                foreach (var f in tries)
                {
                    string uri = Uri(CellMapPath(f));
                    using (var req = UnityWebRequest.Get(uri))
                    {
                        yield return req.SendWebRequest();
                        if (req.result != UnityWebRequest.Result.Success) { err = err ?? req.error; continue; }
                        err = null;
                        try { CellularFilm.ReadMeshes(CellularFilm.CellUnpack(uri, req.downloadHandler.data), f, got, kv.Value); }
                        catch (Exception e) { Debug.LogWarning($"[Cellular] body map: {f}: {e.Message}"); }
                        break;
                    }
                }
                if (err != null) Debug.LogWarning($"[Cellular] body map: {kv.Key}: {err}");
            }
            int tris = 0;
            foreach (var mm in m_CellMapMeshes)
            {
                if (got.TryGetValue(mm.Name, out var m)) { mm.Mesh = m; tris += (int)(m.GetIndexCount(0) / 3); }
                else Debug.LogWarning("[Cellular] body map: mesh " + mm.Name + " not found in " + mm.File);
                mm.Mpb = new MaterialPropertyBlock();
            }
            m_CellMapLoading = false; m_CellMapMeshesDone = true;
            Debug.Log($"[Cellular] body map ready: {m_CellMapMeshes.Count} meshes, {tris} triangles, {m_CellSites.Count} sites");
        }

        // ---- open / close / home ------------------------------------------------------------------------------------------

        /// <summary>The CELLULAR tab was pressed (or HOME): its main view. With a film playing, only remembered (the film plays on;
        /// HOME or the film's end by HOME brings the map).</summary>
        public void CellMapOpen(bool keepBox = false)
        {
            BuildCellMaterials();
            bool was = m_CellMapOn; m_CellMapOn = true;
            if (!m_CellMapLoading && !m_CellMapMeshesDone) StartCoroutine(CellMapLoad());
            CellMapBuildUi();
            if (CellularActive || was) return;
            if (m_StoryActive) StopStory();
            if (MechActive) MechStop();
            StopMotion();
            if (Remote) ToggleEnlarge();
            m_LeftCtl.Mode = Hold.None; m_RightCtl.Mode = Hold.None; m_LeftCtl.Held = null; m_RightCtl.Held = null;
            m_CellGrabL.Active = false; m_CellGrabR.Active = false;
            LensSelected = false; ViewerActive = false;
            if (!keepBox) m_CellPlaced = false;
            CellMapResetTurn(); CellMapCloseCards(); m_CellMapOpening = null;
            Debug.Log("[Cellular] body map open");
        }

        public void CellMapClose()
        {
            if (!m_CellMapOn) return;
            m_CellMapOn = false; m_CellMapOpening = null;
            CellMapCloseCards();
            if (m_CellMapRoot != null) m_CellMapRoot.gameObject.SetActive(false);
            if (!CellularActive) { m_LeftCtl.Mode = Hold.None; m_RightCtl.Mode = Hold.None; m_CellGrabL.Active = false; m_CellGrabR.Active = false; ShowPlatform(); }
            Debug.Log("[Cellular] body map closed");
        }

        /// <summary>HOME: the film stops and the body map is back, in the same box.</summary>
        public void CellHome()
        {
            bool film = CellularActive;
            if (film) StopCellular();
            m_CellHomeHover.Clear();
            bool keep = film || m_CellMapOn;
            m_CellMapOn = false;
            CellMapOpen(keep);
            if (m_HandMenu != null && m_HandMenu.CurrentPage != HandCellular && m_HandMenu.CurrentPage != HandHelp) SetHandPage(HandCellular);
        }

        /// <summary>STOP on the CELLULAR page: the film and the map end; the anatomy cube draws again.</summary>
        public void CellStopAll() { StopCellular(); CellMapClose(); }

        public void CellMapResetTurn() { m_CellMapDir = m_CellMapDir0; m_CellMapZoom = 1.0; }
        /// <summary>RESET VIEW while the map shows: the box back in front of you, the body facing you, the choices closed.</summary>
        public void CellMapResetView() { m_CellPlaced = false; CellMapResetTurn(); CellMapCloseCards(); }

        /// <summary>A film chosen on the map starts from the map's own picture: the eased view of the film glides from it (same
        /// box, same body, same distance; only a turn by hand is given back, in about a second).</summary>
        void CellMapHandover()
        {
            m_CellMapOpening = null; CellMapCloseCards();
            var to = m_CellT; var dir = m_CellMapDir.Normalized;
            // (a view turned right round would ease through no direction at all: nudge it to one side)
            if (CellV3.Dot(dir, m_CellDir.Normalized) < -0.98) dir = (dir + CellV3.Cross(new CellV3(0, 1, 0), dir) * 0.3).Normalized;
            m_CellST = m_CellMapT0; m_CellSD = CellMapD; m_CellSDir = dir; m_CellEaseU = 1f;
            CellBeginEase();
            if ((to - m_CellMapT0).Length > 1e-6) Debug.Log("[Cellular] body map handover: the film's first key is not the map's centre (" + to.ToVector3() + ")");
        }

        // ---- the view -------------------------------------------------------------------------------------------------------

        /// <summary>Body -> room: the films' own floating-origin matrix for the body frame (CellUpdateMatrices), at the map's view.</summary>
        void CellMapMatrix()
        {
            double k = CellHalf / (CellMapD * CellTan);
            var fb = m_CellMapDir.Normalized; var fu = (new CellV3(0, 1, 0) - fb * fb.y).Normalized; var fr = CellV3.Cross(fu, fb);
            Vector3 Row(CellV3 c) => new Vector3((float)(k * CellV3.Dot(fr, c)), (float)(k * CellV3.Dot(fu, c)), (float)(-k * CellV3.Dot(fb, c)));
            Vector3 cx = Row(new CellV3(1, 0, 0)), cy = Row(new CellV3(0, 1, 0)), cz = Row(new CellV3(0, 0, 1)), ct = Row(new CellV3(0, 0, 0) - m_CellMapT0);
            var m = Matrix4x4.identity;
            m.SetColumn(0, new Vector4(cx.x, cx.y, cx.z, 0)); m.SetColumn(1, new Vector4(cy.x, cy.y, cy.z, 0)); m.SetColumn(2, new Vector4(cz.x, cz.y, cz.z, 0)); m.SetColumn(3, new Vector4(ct.x, ct.y, ct.z, 1));
            m_CellMapM = Matrix4x4.TRS(m_CellBoxPos, m_CellBoxRot, Vector3.one) * m;
        }

        /// <summary>Turns the body in the box as CellTurn turns a film (degrees about the box's up and right axes), held as a view
        /// direction with the body's up kept up: never a roll, and never over the head or under the feet.</summary>
        public void CellMapTurn(float yaw, float pitch) => CellMapTurnBy(Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(pitch, Vector3.right));
        void CellMapTurnBy(Quaternion u)
        {
            var fb = m_CellMapDir.Normalized; var fu = (new CellV3(0, 1, 0) - fb * fb.y).Normalized; var fr = CellV3.Cross(fu, fb);
            Vector3 w = Quaternion.Inverse(u) * new Vector3(0f, 0f, -1f);   // toward the viewer, in the box, before the turn
            var nd = (fr * w.x + fu * w.y - fb * w.z).Normalized;
            if (Math.Abs(nd.y) > 0.94) nd = new CellV3(nd.x, Math.Sign(nd.y) * 0.94, nd.z).Normalized;
            m_CellMapDir = nd;
        }
        public void CellMapZoomBy(float f) { m_CellMapZoom = Math.Min(1.0, Math.Max(0.45, m_CellMapZoom * f)); }

        // ---- the choices ----------------------------------------------------------------------------------------------------

        string CellCategoryOf(string film) => m_CellEntries.TryGetValue(film, out var e) ? e.Category : "";
        string CellCategoryLabel(string cat) { var c = m_CellCats.Find(x => x.Id == cat); return c != null ? c.Label : "FILMS"; }
        int CellCategoryOrder(string cat) { int k = m_CellCats.FindIndex(x => x.Id == cat); return k >= 0 ? k : 999; }

        /// <summary>What the cards of a site show (all pages): its films when three or fewer, else its films by category (a category of
        /// one shown as that film); inside a category, its films.</summary>
        public List<CellMapItem> CellMapLevel(CellSite s, string group)
        {
            var list = new List<CellMapItem>();
            if (group != null)
            {
                foreach (var f in s.Films) if (CellCategoryOf(f) == group) list.Add(new CellMapItem { Film = f, GroupLabel = CellCategoryLabel(group) });
                return list;
            }
            if (s.Films.Count <= CellMapCardMax) { foreach (var f in s.Films) list.Add(new CellMapItem { Film = f, GroupLabel = CellCategoryLabel(CellCategoryOf(f)) }); return list; }
            var cats = new List<string>();
            foreach (var f in s.Films) { string c = CellCategoryOf(f); if (!cats.Contains(c)) cats.Add(c); }
            cats.Sort((a, b) => CellCategoryOrder(a).CompareTo(CellCategoryOrder(b)));
            foreach (var c in cats)
            {
                var it = new CellMapItem { Group = c, GroupLabel = CellCategoryLabel(c) };
                foreach (var f in s.Films) if (CellCategoryOf(f) == c) it.Films.Add(f);
                if (it.Films.Count == 1) { it.Film = it.Films[0]; it.Group = null; }
                list.Add(it);
            }
            return list;
        }

        void CellMapShowCards(int site, string group, int page)
        {
            CellFpsHidePanel();   // (the last film's frame-rate summary stands where the cards fan out: it goes once you choose again)
            m_CellMapSite = site; m_CellMapGroup = group; m_CellMapItems.Clear();
            if (site >= 0 && site < m_CellSites.Count) m_CellMapItems.AddRange(CellMapLevel(m_CellSites[site], group));
            m_CellMapPage = Mathf.Clamp(page, 0, CellMapPages - 1);
            for (int i = 0; i < CellMapCardMax; i++)
            {
                var c = m_CellCards[i]; if (c == null) continue;
                int k = m_CellMapPage * CellMapCardMax + i;
                c.Item = site >= 0 && k < m_CellMapItems.Count ? m_CellMapItems[k] : null; c.On = c.Item != null; c.PicSet = c.PicASet = c.PicBSet = null; c.Hover = 0f;
                if (c.On) CellMapFillCard(c);
                c.Root.gameObject.SetActive(c.On);
            }
            m_CellMapHeadKey = null;
        }
        public void CellMapCloseCards() { if (m_CellMapSite < 0 && m_CellMapItems.Count == 0) return; m_CellMapSite = -1; m_CellMapGroup = null; m_CellMapItems.Clear(); for (int i = 0; i < CellMapCardMax; i++) if (m_CellCards[i] != null) { m_CellCards[i].On = false; m_CellCards[i].Item = null; m_CellCards[i].Root.gameObject.SetActive(false); } }
        /// <summary>The cards shown now (null where a slot is empty).</summary>
        public CellMapItem CellMapCard(int slot) => slot >= 0 && slot < CellMapCardMax && m_CellCards[slot] != null && m_CellCards[slot].On ? m_CellCards[slot].Item : null;
        public int CellMapCardsShown { get { int n = 0; for (int i = 0; i < CellMapCardMax; i++) if (CellMapCard(i) != null) n++; return n; } }
        public Transform CellMapCardTransform(int slot) => m_CellCards[slot]?.Root;
        public TextMeshPro CellMapCardTitle(int slot) => m_CellCards[slot]?.Title;

        void CellMapFillCard(CellCardSlot c)
        {
            var it = c.Item;
            if (it.Film != null && CellLocked(it.Film))
            {
                // ADD-ON MODULES: still shown, greyed; the trigger on it says which add-on holds it
                c.Tag.text = "ADD-ON";
                c.Title.text = "<color=#8C969E><b>" + CellFilmShort(it.Film) + "</b></color>";
                c.Line.text = "<color=#C9B07A>not installed</color>";
            }
            else if (it.Film != null)
            {
                c.Tag.text = it.GroupLabel ?? "";
                c.Title.text = "<b>" + CellFilmShort(it.Film) + "</b>";
                c.Line.text = m_CellEntries.TryGetValue(it.Film, out var e) ? e.One : "";
            }
            else
            {
                c.Tag.text = CellPlural(it.Films.Count, "film").ToUpperInvariant();
                c.Title.text = "<b>" + it.GroupLabel + "</b>";
                c.Line.text = string.Join(", ", it.Films.ConvertAll(CellFilmShort));
            }
            CellMapCardPictures(c);
        }

        /// <summary>A card's pictures (tile.jpg, once loaded): one for a film, two side by side for a category.</summary>
        void CellMapCardPictures(CellCardSlot c)
        {
            var it = c.Item; if (it == null) return;
            Texture Tex(string id) => id != null && m_CellTileTex.TryGetValue(id, out var t) ? t : null;
            if (it.Film != null)
            {
                var t = Tex(it.Film);
                if (t != c.PicSet) { c.PicSet = t; if (t != null) c.Pic.sharedMaterial.mainTexture = t; }
                c.Pic.enabled = t != null; c.PicA.enabled = false; c.PicB.enabled = false;
                // (no picture yet: the title moves up into the middle of the card)
                float ty = t != null ? -0.054f : 0.012f, ly = t != null ? -0.079f : -0.018f;
                if (Mathf.Abs(c.Title.transform.localPosition.y - ty) > 1e-4f) { c.Title.transform.localPosition = new Vector3(0, ty, -0.001f); c.Line.transform.localPosition = new Vector3(0, ly, -0.001f); }
            }
            else
            {
                Texture a = Tex(it.Films.Count > 0 ? it.Films[0] : null), b = Tex(it.Films.Count > 1 ? it.Films[1] : null);
                if (a != c.PicASet) { c.PicASet = a; if (a != null) c.PicA.sharedMaterial.mainTexture = a; }
                if (b != c.PicBSet) { c.PicBSet = b; if (b != null) c.PicB.sharedMaterial.mainTexture = b; }
                c.Pic.enabled = false; c.PicA.enabled = a != null; c.PicB.enabled = b != null;
                if (Mathf.Abs(c.Title.transform.localPosition.y + 0.054f) > 1e-4f) { c.Title.transform.localPosition = new Vector3(0, -0.054f, -0.001f); c.Line.transform.localPosition = new Vector3(0, -0.079f, -0.001f); }
            }
        }

        /// <summary>A film from the map: RECENT as from a tile, and it starts in the same box from the map's view.</summary>
        public void CellMapPlay(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (CellLocked(id)) { CellLockedPress(id); m_CellMapLockedSaid = id; m_CellMapLockedAt = Time.unscaledTime; return; }   // ADD-ON MODULES: never loads
            m_CellMapOpening = id; m_CellMapOpenAt = Time.unscaledTime;
            CellChoose(id);
        }

        void CellMapAct(CellMapHit hit)
        {
            if (hit.Kind == CellMapHitDot)
            {
                var s = m_CellSites[hit.Index];
                if (s.Films.Count == 1) { CellMapCloseCards(); CellMapPlay(s.Films[0]); }
                else if (m_CellMapSite == hit.Index && m_CellMapGroup == null) CellMapCloseCards();   // the same dot again: the choices close
                else CellMapShowCards(hit.Index, null, 0);
            }
            else if (hit.Kind == CellMapHitCard)
            {
                var it = CellMapCard(hit.Index); if (it == null) return;
                if (it.Film != null) CellMapPlay(it.Film);
                else CellMapShowCards(m_CellMapSite, it.Group, 0);
            }
            else if (hit.Kind == CellMapHitPill)
            {
                if (hit.Index == CellMapAddonPillIndex) AddonGetFor(FirstLockedFilm());   // (INSTALL ADD-ON: the one action of every such button, AnatomyCubeAddonCard)
                else if (hit.Index == 0) { if (m_CellMapGroup != null) CellMapShowCards(m_CellMapSite, null, 0); else CellMapCloseCards(); }
                else CellMapShowCards(m_CellMapSite, m_CellMapGroup, (m_CellMapPage + 1) % CellMapPages);
            }
        }

        // ---- picking ----------------------------------------------------------------------------------------------------------

        static bool CellRectHit(Transform t, Vector2 half, Vector3 centre, Ray ray, out float dist)
        {
            dist = float.MaxValue;
            var n = t.forward; float dn = Vector3.Dot(ray.direction, n);
            if (Mathf.Abs(dn) < 1e-5f) return false;
            Vector3 c = t.TransformPoint(centre);
            float d = Vector3.Dot(c - ray.origin, n) / dn;
            if (d <= 0f) return false;
            var p = Quaternion.Inverse(t.rotation) * (ray.GetPoint(d) - c);
            float s = t.lossyScale.x;
            if (Mathf.Abs(p.x) > half.x * s || Mathf.Abs(p.y) > half.y * s) return false;
            dist = d; return true;
        }

        /// <summary>What a ray points at on the map: a card or pill in front, else a dot (or its label), nearest along the ray.</summary>
        CellMapHit CellMapPick(Ray ray)
        {
            var best = new CellMapHit { Dist = float.MaxValue };
            for (int i = 0; i < CellMapCardMax; i++)
            {
                var c = m_CellCards[i];
                if (c == null || !c.On) continue;
                if (CellRectHit(c.Root, new Vector2(CellCardW, CellCardH) * 0.5f, Vector3.zero, ray, out float d) && d < best.Dist) best = new CellMapHit { Kind = CellMapHitCard, Index = i, Dist = d };
            }
            for (int i = 0; i < m_CellMapPills.Length; i++)
            {
                var p = m_CellMapPills[i];
                if (p == null || !p.On) continue;
                if (CellRectHit(p.Root, p.Size * 0.5f, Vector3.zero, ray, out float d) && d < best.Dist) best = new CellMapHit { Kind = CellMapHitPill, Index = i, Dist = d };
            }
            if (m_CellMapAddonPill != null && m_CellMapAddonPill.On && CellRectHit(m_CellMapAddonPill.Root, m_CellMapAddonPill.Size * 0.5f, Vector3.zero, ray, out float da) && da < best.Dist)
                best = new CellMapHit { Kind = CellMapHitPill, Index = CellMapAddonPillIndex, Dist = da };
            if (best.Kind != 0) return best;
            // dots: the one closest to the ray (two dots can be 2-3 cm apart: the nearest along the ray is not the one aimed at)
            float bestPerp = CellMapPickR * CellMapPickR;
            for (int i = 0; i < m_CellSites.Count; i++)
            {
                var s = m_CellSites[i]; if (!s.InView) continue;
                Vector3 v = s.Room - ray.origin; float t = Vector3.Dot(v, ray.direction), perp = (v - ray.direction * t).sqrMagnitude;
                if (t > 0f && perp < bestPerp) { bestPerp = perp; best = new CellMapHit { Kind = CellMapHitDot, Index = i, Dist = t }; }
            }
            if (best.Kind != 0) return best;
            // else a label (a bigger target than its dot)
            for (int i = 0; i < m_CellSites.Count; i++)
            {
                var s = m_CellSites[i];
                if (s.InView && s.LabelRoot != null && s.LabelRoot.gameObject.activeSelf && CellRectHit(s.LabelRoot, s.LabelSize * 0.5f, s.LabelCentre, ray, out float dl) && dl < best.Dist)
                    best = new CellMapHit { Kind = CellMapHitDot, Index = i, Dist = dl };
            }
            return best;
        }

        /// <summary>A trigger along this ray, exactly as a hand's trigger on the map (the self-test aims with it). True if it hit.</summary>
        public bool CellMapRayTrigger(Ray ray)
        {
            var hit = CellMapPick(ray);
            if (hit.Kind == 0) return false;
            UiFeedback(true, ray.GetPoint(hit.Dist), m_RightCtl);
            CellMapAct(hit);
            return true;
        }

        /// <summary>Hover along this ray (the self-test's stand-in for a pointing hand): the highlight, a soft tick and a light buzz
        /// when what is pointed at changes. True if something on the map is under it.</summary>
        public bool CellMapRayHover(Ray ray) { var hit = CellMapPick(ray); CellMapHoverFeedback(m_RightCtl, ray, hit); return hit.Kind != 0; }

        void CellMapHoverFeedback(HandCtl h, Ray ray, CellMapHit hit)
        {
            int code = hit.Code;
            int was = m_CellMapPointed.TryGetValue(h, out int w) ? w : -1;
            if (code >= 0 && code != was) { CellMapHoverTicks++; UiFeedback(false, ray.GetPoint(hit.Dist), h); }
            m_CellMapPointed[h] = code;
            if (code >= 0 && (m_CellMapHoverCodeNext < 0 || !h.Left)) m_CellMapHoverCodeNext = code;
        }

        // ---- input --------------------------------------------------------------------------------------------------------------

        /// <summary>All input while the map shows (called from HandleInput instead of the cube's own): the hand menu as always, the
        /// dots, cards and pills, the left grip moves the box, the right grip and the sticks turn the body, right stick up / down zooms.</summary>
        void CellMapInput(float dt)
        {
            var hands = Hands;
            UpdateTouch();
            m_CellMapHoverCodeNext = -1;
            CellMapHand(m_LeftCtl, m_CellGrabL, hands.Left, hands.LeftAim, hands.LeftAnchor, hands.LeftTriggerPressed, hands.LeftGripPressed);
            CellMapHand(m_RightCtl, m_CellGrabR, hands.Right, hands.RightAim, hands.RightAnchor, hands.RightTriggerPressed, hands.RightGripPressed);
            m_CellMapHoverCode = m_CellMapHoverCodeNext;
            var hover = m_RightCtl.Hover ?? m_LeftCtl.Hover;
            if (m_Menu != null) m_Menu.SetHover(hover);
            if (m_HandMenu != null) m_HandMenu.SetHover(hover);
            if (m_Watch != null) m_Watch.SetHover(hover);
            if (m_AddonPrompt != null) m_AddonPrompt.SetHover(hover);
            Vector2 l = new Vector2(Stick(hands.Left.Stick.x), Stick(hands.Left.Stick.y)), r = new Vector2(Stick(hands.Right.Stick.x), Stick(hands.Right.Stick.y));
            if (!m_CellGrabL.Active && (l.x != 0f || l.y != 0f)) CellMapTurn(l.x * dt * 80f, l.y * dt * 80f);
            if (!m_CellGrabR.Active && r.x != 0f) CellMapTurn(r.x * dt * 80f, 0f);
            if (!m_CellGrabR.Active && r.y != 0f) CellMapZoomBy(Mathf.Exp(-r.y * dt * 1.6f));
        }

        void CellMapHand(HandCtl h, CellGrab g, XrHands.HandState state, Transform aim, Transform grip, bool triggerPressed, bool gripPressed)
        {
            bool byHand = state.Source == HandSource.Hand;
            bool tracked = state.Tracked && aim != null;
            if (h.Ray == null) h.Ray = MakeRay(h.Left ? "Left cube ray" : "Right cube ray");
            if (!tracked) { h.Mode = Hold.None; g.Active = false; h.Ray.enabled = false; h.Hover = null; m_CellMapPointed[h] = -1; return; }
            var ray = new Ray(aim.position, aim.forward);
            AnatomyCubeMenu.Button button = null; float menuDist = float.MaxValue; bool onPanel = false; AnatomyCubeMenu hitMenu = null;
            if (m_Menu != null && m_Menu.Raycast(ray, out button, out float md, out onPanel)) { menuDist = md; if (onPanel) hitMenu = m_Menu; }
            if (HandMenuRayable(h) && m_HandMenu.Raycast(ray, out var hb, out float hd, out bool onHand) && onHand && (!onPanel || hd < menuDist))
            { button = hb; menuDist = hd; onPanel = true; hitMenu = m_HandMenu; }
            AddonPromptRay(ray, ref button, ref menuDist, ref onPanel, ref hitMenu);   // 0.2.63: the GET ADD-ON card
            if (!h.Left && m_Watch != null && m_Watch.gameObject.activeSelf && m_Watch.Raycast(ray, out var wb, out float wd, out bool onWatch) && onWatch && (!onPanel || wd < menuDist))
            { button = wb; menuDist = wd; onPanel = true; hitMenu = m_Watch; }
            if (!onPanel) button = null;
            float boxDist = CellBoxRay(ray);
            var hit = onPanel ? new CellMapHit { Dist = float.MaxValue } : CellMapPick(ray);

            if (h.Mode == Hold.Slider)
            {
                if (!state.TriggerHeld || h.Held == null) { h.Mode = Hold.None; h.Held = null; }
                else h.Held.Set?.Invoke((h.HeldMenu ?? m_HandMenu).SliderFraction(ray, h.Held));
            }
            else if (g.Active)
            {
                bool held = g.Turn ? state.GripHeld : (h.ByGrip ? state.GripHeld : state.TriggerHeld);
                if (!held || grip == null) { g.Active = false; h.Mode = Hold.None; }
                else if (g.Turn)
                {
                    // The right grip turns the body: the hand's turn since the last frame, in the box's own frame.
                    var dq = grip.rotation * Quaternion.Inverse(g.Q0); g.Q0 = grip.rotation;
                    CellMapTurnBy(Quaternion.Inverse(m_CellBoxRot) * dq * m_CellBoxRot);
                }
                else
                {
                    float dy = 0f;
                    if (!float.IsNaN(g.Yaw0) && CellYaw(grip, out float yaw)) dy = Mathf.DeltaAngle(g.Yaw0, yaw);
                    var q = Quaternion.AngleAxis(dy, Vector3.up);
                    m_CellBoxPos = grip.position + q * g.Off; m_CellBoxRot = q * g.Rot0;
                }
            }
            else
            {
                if (triggerPressed)
                {
                    if (onPanel && button != null)
                    {
                        UiFeedback(true, ray.GetPoint(menuDist), h);
                        if (button.Kind == AnatomyCubeMenu.Kind.Slider) { h.Mode = Hold.Slider; h.Held = button; h.HeldMenu = hitMenu; button.Set?.Invoke(hitMenu.SliderFraction(ray, button)); }
                        else button.Click?.Invoke();
                    }
                    else if (!onPanel && hit.Kind != 0) { UiFeedback(true, ray.GetPoint(hit.Dist), h); CellMapAct(hit); }
                    else if (!onPanel && m_CellMapSite >= 0) CellMapCloseCards();   // the trigger on nothing: the choices close
                    else if (!onPanel && byHand && boxDist < float.MaxValue && grip != null) { h.ByGrip = false; h.Mode = Hold.Viewer; CellBeginMove(g, grip); UiFeedback(true, m_CellBoxPos, h); }   // a hand's pinch takes the box
                }
                if (h.Mode == Hold.None && !g.Active && gripPressed && grip != null && !onPanel)
                {
                    h.ByGrip = true; h.Mode = Hold.Viewer;
                    if (h.Left) CellBeginMove(g, grip);
                    else { g.Active = true; g.Turn = true; g.Q0 = grip.rotation; }
                    UiFeedback(true, m_CellBoxPos, h);
                }
            }

            if (!onPanel && !g.Active && h.Mode == Hold.None) CellMapHoverFeedback(h, ray, hit); else m_CellMapPointed[h] = -1;

            float end = onPanel ? menuDist : hit.Kind != 0 ? hit.Dist : boxDist < float.MaxValue ? Mathf.Max(boxDist, 0.05f) + CellHalf : 1.2f;
            Color c = g.Active ? new Color(.3f, .9f, 1f, 1f) : onPanel || hit.Kind != 0 ? new Color(1f, 1f, 1f, .9f) : boxDist < float.MaxValue ? new Color(.3f, .9f, 1f, .7f) : new Color(.5f, .9f, 1f, .35f);
            h.Ray.enabled = true; h.Ray.SetPosition(0, ray.origin); h.Ray.SetPosition(1, ray.GetPoint(Mathf.Min(end, 2.5f)));
            h.Ray.startColor = c; h.Ray.endColor = new Color(c.r, c.g, c.b, c.a * 0.4f);
            var hoverNow = onPanel ? button : null;
            if (hoverNow != null && hoverNow != h.Hover && (hoverNow.Click != null || hoverNow.Kind == AnatomyCubeMenu.Kind.Slider)) UiFeedback(false, ray.GetPoint(menuDist), h);
            h.Hover = hoverNow; h.HoverMenu = onPanel ? hitMenu : null;
            UpdateTooltip(h, ray, menuDist);
        }

        /// <summary>The HOME pill beside the film's subtitle strip (CellHand, while a film plays): hover feedback, and the trigger
        /// brings the map back. True when the ray is on it (nothing else then takes the trigger).</summary>
        bool CellHomePill(HandCtl h, Ray ray, bool triggerPressed)
        {
            if (CellEndHit(m_CellReplayPill, h, ray, triggerPressed) || CellEndHit(m_CellChoosePill, h, ray, triggerPressed)) return true;
            var info = m_CellDiagPill;
            if (info != null && info.Root.gameObject.activeInHierarchy &&
                CellRectHit(info.Root, info.Size * 0.5f, Vector3.zero, ray, out _))
            {
                if (triggerPressed) { CellTogglePerf(); UiFeedback(true, info.Root.position, h); }
                return true;
            }
            if (m_CellCycleRoot != null && m_CellCycleRoot.gameObject.activeInHierarchy &&
                CellRectHit(m_CellCycleRoot, new Vector2(0.12f, 0.033f), new Vector3(0f, -0.146f, -0.009f), ray, out var barDist))
            {
                float localX = m_CellCycleRoot.InverseTransformPoint(ray.GetPoint(barDist)).x;
                m_CellFlowHovered = Mathf.Clamp(Mathf.FloorToInt(localX / 0.03f + 4f), 0, 7);
                m_CellFlowHoverFrame = Time.frameCount;
                return true;
            }
            var p = m_CellHomePill;
            bool on = p != null && p.On && p.Root.gameObject.activeInHierarchy && CellRectHit(p.Root, p.Size * 0.5f, Vector3.zero, ray, out float d);
            bool was = m_CellHomeHover.TryGetValue(h, out bool w) && w;
            m_CellHomeHover[h] = on;
            if (!on) return false;
            if (!was) UiFeedback(false, p.Root.position, h);
            if (triggerPressed) { UiFeedback(true, p.Root.position, h); CellHome(); }
            return true;
        }
        /// <summary>The trigger on the HOME pill along this ray (the self-test's stand-in for a hand).</summary>
        public bool CellHomePillRay(Ray ray) => CellHomePill(m_RightCtl, ray, true);
        public Transform CellHomePillTransform => m_CellHomePill?.Root;

        // The controller labels on the map.
        string CellMapGuideLabel(int side, int control)
        {
            switch (control)
            {
                case 0: return "A dot: its film  -  several: choose";
                case 1: return side == 0 ? "Move the box" : "Turn the body";
                case 2: return side == 0 ? "Turn the body" : "Zoom  -  < > turn";
                default: return "";
            }
        }
        string CellMapGuideWord(int side, int control)
        {
            switch (control) { case 0: return "CHOOSE"; case 1: return side == 0 ? "MOVE BOX" : "TURN"; case 2: return side == 0 ? "TURN" : "ZOOM / TURN"; default: return ""; }
        }
        string CellMapGuideIcon(int side, int control)
        {
            switch (control) { case 0: return "box"; case 1: return "hand"; case 2: return "cycle"; default: return ""; }
        }

        // ---- the objects ------------------------------------------------------------------------------------------------------

        CellPill CellMakePill(Transform parent, string name, Vector2 size, float text)
        {
            var p = new CellPill { Size = size };
            p.Root = new GameObject("Cellular " + name).transform; p.Root.SetParent(parent, false);
            p.Glass = CellGlass(p.Root, name + " back", new Vector3(0, 0, 0.002f), size).GetComponent<HoloPanel>();
            p.Text = CellText(p.Root, new Vector3(0, 0, -0.001f), text, TextAlignmentOptions.Center, size - new Vector2(0.008f, 0.004f));
            p.Text.enableAutoSizing = true; p.Text.fontSizeMin = 8f; p.Text.fontSizeMax = text * 1000f; p.Text.textWrappingMode = TextWrappingModes.Normal;
            return p;
        }

        void CellMapBuildUi()
        {
            if (m_CellMapRoot != null) return;
            m_CellMapRoot = new GameObject("Cellular body map").transform;
            m_CellMapLines = new CellRibbons();
            var b = new CellMesh.B(); CellMesh.Sphere(b, Vector3.zero, Vector3.one, 18, 12); m_CellMapDotMesh = b.Build("Cellular body map dot");
            // The dots and their halos: unlit, never clipped by the box, drawn over everything (no dot hides behind the body).
            m_CellMapDotMat = new Material(m_CellOpaque) { name = "Cellular body map dots", enableInstancing = true };
            m_CellMapDotMat.SetFloat("_ZTest", (float)CompareFunction.Always); m_CellMapDotMat.SetFloat("_ZWrite", 0f); m_CellMapDotMat.renderQueue = (int)RenderQueue.Transparent + 56;
            m_CellMapHaloMat = new Material(m_CellFade) { name = "Cellular body map halos", enableInstancing = true };
            m_CellMapHaloMat.SetFloat("_ZTest", (float)CompareFunction.Always); m_CellMapHaloMat.renderQueue = (int)RenderQueue.Transparent + 55;
            m_CellMapRingMat = new Material(m_CellFade) { name = "Cellular body map markers", enableInstancing = true };   // (a site's UI marker ring: over the dots)
            m_CellMapRingMat.SetFloat("_ZTest", (float)CompareFunction.Always); m_CellMapRingMat.renderQueue = (int)RenderQueue.Transparent + 57;
            m_CellMapDotMpb = new MaterialPropertyBlock();
            // Under the box: what to do (where the film's subtitles go).
            m_CellMapHintRoot = new GameObject("Cellular body map hint").transform; m_CellMapHintRoot.SetParent(m_CellMapRoot, false);
            CellGlass(m_CellMapHintRoot, "body map hint strip", Vector3.zero, new Vector2(0.64f, 0.078f));
            m_CellMapHintText = CellText(m_CellMapHintRoot, new Vector3(0, 0, -0.002f), 0.0195f, TextAlignmentOptions.Center, new Vector2(0.62f, 0.074f));
            m_CellMapHintText.textWrappingMode = TextWrappingModes.Normal; m_CellMapHintText.enableAutoSizing = true; m_CellMapHintText.fontSizeMin = 10f; m_CellMapHintText.fontSizeMax = 19.5f;
            // Over the cards: which site, which category.
            m_CellMapHeadRoot = new GameObject("Cellular body map choices heading").transform; m_CellMapHeadRoot.SetParent(m_CellMapRoot, false);
            CellGlass(m_CellMapHeadRoot, "choices heading strip", Vector3.zero, new Vector2(0.5f, 0.036f));
            m_CellMapHeadText = CellText(m_CellMapHeadRoot, new Vector3(0, 0, -0.002f), 0.0145f, TextAlignmentOptions.Center, new Vector2(0.48f, 0.032f));
            m_CellMapHeadText.enableAutoSizing = true; m_CellMapHeadText.fontSizeMin = 9f; m_CellMapHeadText.fontSizeMax = 14.5f; m_CellMapHeadText.textWrappingMode = TextWrappingModes.NoWrap;
            // The cards: big pictures and titles that read at arm's length.
            for (int i = 0; i < CellMapCardMax; i++)
            {
                var c = new CellCardSlot();
                c.Root = new GameObject("Cellular choice card " + i).transform; c.Root.SetParent(m_CellMapRoot, false);
                c.Glass = CellGlass(c.Root, "choice card back", new Vector3(0, 0, 0.002f), new Vector2(CellCardW, CellCardH)).GetComponent<HoloPanel>();
                c.Tag = CellText(c.Root, new Vector3(0, 0.087f, -0.001f), 0.0088f, TextAlignmentOptions.Center, new Vector2(0.14f, 0.014f));
                c.Tag.color = new Color(0.208f, 0.878f, 1f);
                c.Pic = CellQuad(c.Root, "choice card picture", new Vector3(0, 0.022f, -0.0005f), new Vector2(0.12f, 0.12f), Color.white);
                c.PicA = CellQuad(c.Root, "choice card picture a", new Vector3(-0.031f, 0.022f, -0.0005f), new Vector2(0.058f, 0.058f), Color.white);
                c.PicB = CellQuad(c.Root, "choice card picture b", new Vector3(0.031f, 0.022f, -0.0005f), new Vector2(0.058f, 0.058f), Color.white);
                c.Pic.enabled = c.PicA.enabled = c.PicB.enabled = false;
                c.Title = CellText(c.Root, new Vector3(0, -0.054f, -0.001f), 0.0165f, TextAlignmentOptions.Center, new Vector2(0.142f, 0.026f));
                c.Title.enableAutoSizing = true; c.Title.fontSizeMin = 11f; c.Title.fontSizeMax = 16.5f; c.Title.textWrappingMode = TextWrappingModes.NoWrap;
                c.Line = CellText(c.Root, new Vector3(0, -0.079f, -0.001f), 0.0098f, TextAlignmentOptions.Center, new Vector2(0.142f, 0.03f));
                c.Line.enableAutoSizing = true; c.Line.fontSizeMin = 7.5f; c.Line.fontSizeMax = 9.8f; c.Line.textWrappingMode = TextWrappingModes.Normal;
                c.Line.color = new Color(0.81f, 0.93f, 0.93f);
                c.Root.gameObject.SetActive(false);
                m_CellCards[i] = c;
            }
            m_CellMapPills[0] = CellMakePill(m_CellMapRoot, "choices back", new Vector2(0.11f, 0.042f), 0.0135f);
            m_CellMapPills[1] = CellMakePill(m_CellMapRoot, "choices more", new Vector2(0.11f, 0.042f), 0.0135f);
            foreach (var p in m_CellMapPills) p.Root.gameObject.SetActive(false);
            m_CellMapAddonPill = CellMakePill(m_CellMapRoot, "add-on from file", new Vector2(0.17f, 0.06f), 0.0145f);
            m_CellMapAddonPill.Root.gameObject.SetActive(false);
        }

        /// <summary>One label per site, once the sites are known: its name, and its film (one) or how many (several), on glass.</summary>
        void CellMapBuildLabels()
        {
            if (m_CellMapLabelsBuilt || m_CellMapRoot == null || !m_CellCatalogueDone) return;
            m_CellMapLabelsBuilt = true;
            foreach (var s in m_CellSites)
            {
                if (s.LabelRoot != null) continue;
                s.LabelRoot = new GameObject("Cellular site " + s.Key).transform; s.LabelRoot.SetParent(m_CellMapRoot, false);
                s.LabelGlass = CellGlass(s.LabelRoot, "site label back", new Vector3(0, 0, 0.002f), new Vector2(0.1f, 0.04f));
                s.LabelText = CellText(s.LabelRoot, Vector3.zero, 0.0155f, TextAlignmentOptions.Left, new Vector2(0.19f, 0.07f));
                s.LabelText.textWrappingMode = TextWrappingModes.Normal; s.LabelText.overflowMode = TextOverflowModes.Overflow;
                s.LabelText.text = CellMapLabelText(s);
                s.Side = 0;
            }
            m_CellMapLabelStamp = ModuleStamp;
        }

        /// <summary>A site's label: its name, its film (or how many), what lights up; ADD-ON where its films are not installed.</summary>
        string CellMapLabelText(CellSite s)
        {
            int locked = 0; foreach (var f in s.Films) if (CellLocked(f)) locked++;
            string what = s.Films.Count == 1 ? CellFilmShort(s.Films[0]) : s.Films.Count + " films";
            string col = locked == s.Films.Count ? "#9AA4AC" : "#9FE8FF";
            string tag = locked == 0 ? "" : locked == s.Films.Count ? "  -  ADD-ON" : $"  ({locked} ADD-ON)";
            return "<b>" + s.Name.ToUpperInvariant() + "</b>\n<size=78%><color=" + col + ">" + what + tag + "</color></size>"
                 + (s.MeshNote.Length > 0 ? "\n<size=64%><color=#B8C4CC>" + s.MeshNote + "</color></size>" : "");
        }
        /// <summary>Every film of the site is locked (its dot is drawn grey).</summary>
        bool CellSiteLocked(CellSite s) { if (s.Films.Count == 0) return false; foreach (var f in s.Films) if (!CellLocked(f)) return false; return true; }
        int m_CellMapLabelStamp = -1;
        /// <summary>ADD-ON MODULES: after a mount the labels and the open cards say what is open now.</summary>
        void CellMapModulesChanged()
        {
            if (!m_CellMapLabelsBuilt) return;
            m_CellMapLabelStamp = ModuleStamp; m_CellMapHintHash = int.MinValue;
            foreach (var s in m_CellSites) if (s.LabelText != null) { s.LabelText.text = CellMapLabelText(s); s.Side = 0; }
            for (int i = 0; i < CellMapCardMax; i++) if (m_CellCards[i] != null && m_CellCards[i].On) CellMapFillCard(m_CellCards[i]);
        }

        void CellMapSetLabelSide(CellSite s, int side)
        {
            if (s.Side == side) return;
            s.Side = side;
            var t = s.LabelText;
            t.alignment = side > 0 ? TextAlignmentOptions.Left : TextAlignmentOptions.Right;
            t.rectTransform.pivot = new Vector2(side > 0 ? 0f : 1f, 0.5f);
            t.ForceMeshUpdate();
            var bb = t.textBounds; float sc = t.transform.localScale.x;
            Vector2 size = new Vector2(bb.size.x * sc + 0.018f, bb.size.y * sc + 0.012f);
            if (!(size.x > 0.03f) || size.x > 0.3f) size = new Vector2(0.2f, 0.05f);
            Vector3 centre = new Vector3(bb.center.x * sc, bb.center.y * sc, 0.002f);
            s.LabelSize = size; s.LabelCentre = centre;
            s.LabelGlass.localPosition = centre;
            var quad = s.LabelGlass.Find("Glass"); if (quad != null) quad.localScale = new Vector3(size.x, size.y, 1f);
            var hp = s.LabelGlass.GetComponent<HoloPanel>(); if (hp != null) hp.GlassMaterial.SetFloat(HoloTheme.AspectId, size.x / size.y);
        }

        static void CellFace(Transform t, Vector3 pos, Vector3 eye) { t.position = pos; var f = pos - eye; if (f.sqrMagnitude > 1e-6f) t.rotation = Quaternion.LookRotation(f, Vector3.up); }
        static void CellGlassLit(HoloPanel p, float hover)
        {
            if (p == null) return;
            p.GlassMaterial.SetFloat(HoloTheme.EdgeIntensityId, Mathf.Lerp(0.3f, 1.4f, hover));
            p.GlassMaterial.SetFloat(HoloTheme.FillAlphaId, Mathf.Lerp(0.72f, 0.86f, hover));
        }

        // ---- per frame --------------------------------------------------------------------------------------------------------

        /// <summary>The whole frame while the map shows: called from Update instead of the body, the lens and the sequences.</summary>
        void CellMapFrame(float dt)
        {
            // Leaving the tab closes the map (as it ends a film).
            if (m_HandMenu != null && HandOpen && m_HandMenu.CurrentPage != HandCellular && m_HandMenu.CurrentPage != HandHelp) { CellMapClose(); return; }
            m_WireRenderer.enabled = false;
            if (m_Label != null && m_Label.gameObject.activeSelf) m_Label.gameObject.SetActive(false);
            if (m_StoryLabel != null && m_StoryLabel.gameObject.activeSelf) m_StoryLabel.gameObject.SetActive(false);
            if (m_SideL != null && m_SideL.gameObject.activeSelf) { m_SideL.gameObject.SetActive(false); m_SideR.gameObject.SetActive(false); }
            if (m_CellUi != null && m_CellUi.gameObject.activeSelf) m_CellUi.gameObject.SetActive(false);
            CellMapBuildUi(); CellMapBuildLabels();
            if (m_CellMapLabelsBuilt && m_CellMapLabelStamp != ModuleStamp) CellMapModulesChanged();
            if (!m_CellMapRoot.gameObject.activeSelf) m_CellMapRoot.gameObject.SetActive(true);
            if (!m_CellPlaced) CellPlaceBox();
            m_CellMapClock += dt;
            if (m_CellMapOpening != null && !m_CellLoading && !m_CellFilms.ContainsKey(m_CellMapOpening) && Time.unscaledTime - m_CellMapOpenAt > 2f) m_CellMapOpening = null;
            CellMapDrawCalls = 0; CellMapTriangles = 0;
            CellMapMatrix();
            var boxOnly = Matrix4x4.TRS(m_CellBoxPos, m_CellBoxRot, Vector3.one * (2 * CellHalf));
            Shader.SetGlobalMatrix("_CellBoxW2L", boxOnly.inverse);
            Shader.SetGlobalVector("_CellRegion", new Vector4(CellSphere ? 1f : 0f, 0f, 0f, 0f));
            Shader.SetGlobalVector("_CellCut", new Vector4(0, 0, 0, 1)); Shader.SetGlobalVector("_CellMito", new Vector4(0, 0, 0, 1));
            var head = CellHead;
            Vector3 eye = head != null ? head.position : m_CellBoxPos - m_CellBoxRot * Vector3.forward + Vector3.up * 0.05f;
            var invBox = Quaternion.Inverse(m_CellBoxRot);
            CellSite hoverSite = m_CellMapHoverCode >= 0 && m_CellMapHoverCode / 1000 == CellMapHitDot && m_CellMapHoverCode % 1000 < m_CellSites.Count ? m_CellSites[m_CellMapHoverCode % 1000] : null;
            CellSite openSite = m_CellMapSite >= 0 && m_CellMapSite < m_CellSites.Count ? m_CellSites[m_CellMapSite] : null;
            float pulse = 0.5f + 0.5f * Mathf.Sin(m_CellMapClock * 3.2f);

            // The body: the films' own materials (closed surfaces: outsides only), each organ with a site lit while its dot is pointed at.
            var bounds = new Bounds(m_CellBoxPos, Vector3.one * (2 * CellHalf * 1.8f));
            foreach (var mm in m_CellMapMeshes)
            {
                if (mm.Mesh == null) continue;
                bool lit = mm.Site != null && (mm.Site == hoverSite || mm.Site == openSite);
                if (mm.LitOnly && !lit) continue;   // (a part the body context already draws: shown only while its dot is pointed at)
                bool marker = mm.Kind == "marker", blend = mm.Opacity < 0.999f;
                var mat = marker ? m_CellMapRingMat : CellK(blend ? m_CellFadeCull : m_CellOpaqueCull, CellSphere);
                var mpb = mm.Mpb ?? (mm.Mpb = new MaterialPropertyBlock());
                mpb.SetMatrix(CellMId, m_CellMapM);
                var col = marker && lit ? new Color(0.208f, 0.878f, 1f) : mm.Colour; col.a = mm.Opacity; mpb.SetColor(CellColorId, col);
                mpb.SetColor(CellEmisId, Color.black);
                mpb.SetFloat(CellGlowId, lit && !marker ? 0.45f + 0.4f * pulse : 0f);
                mpb.SetVector(CellFlagsId, Vector4.zero); mpb.SetVector(CellFlags2Id, marker ? new Vector4(1, 0, 1, 0) : Vector4.zero);
                mpb.SetFloat(CellCountMeId, 0f);
                // Drawn larger about its own centre: a part the body already draws (no z-fight), or a marker ring (a UI ring, not
                // anatomy: a 12 mm ring is smaller than its dot at the map's scale, so it is drawn just round the dot, over everything).
                float f = mm.Inflate;
                var b0 = mm.Mesh.bounds;
                if (marker) { float r = Mathf.Max(b0.extents.x, b0.extents.y) * (float)(CellHalf / (CellMapD * CellTan)); f = r > 1e-6f ? CellMapDotR * 1.35f / r : 1f; }
                m_CellOne[0] = f == 1f ? Matrix4x4.identity : Matrix4x4.Translate(b0.center) * Matrix4x4.Scale(Vector3.one * f) * Matrix4x4.Translate(-b0.center);
                CellSubmit(new RenderParams(mat) { matProps = mpb, worldBounds = bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, mm.Mesh, m_CellOne, 1);
                m_CellOne[0] = Matrix4x4.identity;
                CellMapDrawCalls++; CellMapTriangles += (int)(mm.Mesh.GetIndexCount(0) / 3);
            }

            // Where each dot is, and whether it is inside the view.
            float H = CellHalf;
            CellMapDotsShown = 0;
            foreach (var s in m_CellSites)
            {
                s.Room = m_CellMapM.MultiplyPoint3x4(s.DotPos);
                s.Local = invBox * (s.Room - m_CellBoxPos);
                s.InView = Mathf.Abs(s.Local.x) < H - 0.008f && Mathf.Abs(s.Local.y) < H - 0.008f && Mathf.Abs(s.Local.z) < H - 0.008f;
                if (s.InView) CellMapDotsShown++;
            }

            // Labels: outside the body's outline, on the side its dot is on (kept until the dot is clearly across), stacked so none
            // overlap, all in one plane a little in front of the body, each turned to face you. Only the open site's while cards show.
            m_CellMapLines.Clear();
            var lineCol = (Color32)new Color(1f, 1f, 1f, 0.62f); var lineHot = (Color32)new Color(0.208f, 0.878f, 1f, 0.95f);
            for (int side = -1; side <= 1; side += 2)
            {
                var list = m_CellMapSide; list.Clear();
                foreach (var s in m_CellSites)
                {
                    if (s.LabelRoot == null) continue;
                    bool show = s.InView && (openSite == null || s == openSite);
                    if (s.LabelRoot.gameObject.activeSelf != show) s.LabelRoot.gameObject.SetActive(show);
                    if (!show) continue;
                    int want = s.Side == 0 ? (s.Local.x >= 0f ? 1 : -1) : (s.Side > 0 ? (s.Local.x < -0.02f ? -1 : 1) : (s.Local.x > 0.02f ? 1 : -1));
                    if (want == side) list.Add(s);
                }
                list.Sort((a, b) => b.Local.y.CompareTo(a.Local.y));
                float last = float.MaxValue;
                foreach (var s in list)
                {
                    CellMapSetLabelSide(s, side);
                    float y = Mathf.Clamp(s.Local.y, -H + 0.035f, H - 0.035f);
                    if (y > last - CellMapLabelGap) y = last - CellMapLabelGap;
                    last = y;
                    s.LabelY = float.IsNaN(s.LabelY) ? y : Mathf.Lerp(s.LabelY, y, 1f - Mathf.Exp(-dt * 10f));
                    float ax = side * Mathf.Max(CellMapLabelX, Mathf.Abs(s.Local.x) + 0.05f);
                    var lp = new Vector3(ax, s.LabelY, CellMapLabelZ);
                    var wp = m_CellBoxPos + m_CellBoxRot * lp;
                    CellFace(s.LabelRoot, wp, eye);
                    bool hot = s == hoverSite || s == openSite;
                    var tc = hot ? new Color(1f, 0.94f, 0.55f) : Color.white;
                    if (s.LabelText.color != tc) s.LabelText.color = tc;
                    // the leader: from the dot's edge to the label's near edge
                    Vector3 to = s.LabelRoot.TransformPoint(new Vector3(-side * 0.006f, 0f, 0f)), dir = (to - s.Room);
                    if (dir.sqrMagnitude > 1e-6f) m_CellMapLines.Seg(s.Room + dir.normalized * (CellMapDotR * 1.6f), to, 0.0012f, hot ? lineHot : lineCol, eye);
                }
            }
            // A dot off its true point (site.dot != site.pos): a thin line to the true point, if the two do not already touch.
            foreach (var s in m_CellSites)
                if (s.Offset && s.InView)
                {
                    Vector3 truePt = m_CellMapM.MultiplyPoint3x4(s.Pos), dir = truePt - s.Room;
                    if (dir.sqrMagnitude < 1e-8f) continue;
                    Vector3 u = dir.normalized, from = s.Room + u * CellMapDotR * 1.6f, to = truePt;
                    foreach (var o in m_CellSites) if (o != s && o.InView && (o.Room - truePt).sqrMagnitude < 4e-6f) { to = truePt - u * CellMapDotR * 1.6f; break; }   // (another site's dot on that point: stop at its edge)
                    if (Vector3.Dot(to - from, u) > 0.003f) m_CellMapLines.Seg(from, to, 0.0008f, (Color32)new Color(0.208f, 0.878f, 1f, 0.5f), eye);
                }

            // The dots: one instanced draw for all of them, one for their halos; the pointed one again, white and larger.
            {
                int n = 0, hotA = -1, hotB = -1, nLocked = 0;   // (the pointed site and the open one: drawn apart, white)
                for (int i = 0; i < m_CellSites.Count && n < m_CellMapDotM.Length; i++)
                {
                    var s = m_CellSites[i]; if (!s.InView) continue;
                    if (s == hoverSite || s == openSite) { if (hotA < 0) hotA = i; else hotB = i; continue; }
                    if (CellSiteLocked(s)) { nLocked++; continue; }   // (ADD-ON MODULES: drawn grey below, not pulsing)
                    m_CellMapDotM[n++] = Matrix4x4.TRS(s.Room, Quaternion.identity, Vector3.one * CellMapDotR * (1f + 0.12f * pulse));
                }
                void Dots(Material mat, Color col, Vector4 flags2, int count, float scale)
                {
                    if (count <= 0) return;
                    if (scale != 1f) for (int i = 0; i < count; i++) m_CellMapDotM[i] = Matrix4x4.TRS(m_CellMapDotM[i].GetColumn(3), Quaternion.identity, Vector3.one * m_CellMapDotM[i].GetColumn(0).magnitude * scale);
                    m_CellMapDotMpb.SetMatrix(CellMId, Matrix4x4.identity); m_CellMapDotMpb.SetColor(CellColorId, col); m_CellMapDotMpb.SetColor(CellEmisId, Color.black);
                    m_CellMapDotMpb.SetFloat(CellGlowId, 0f); m_CellMapDotMpb.SetVector(CellFlagsId, Vector4.zero); m_CellMapDotMpb.SetVector(CellFlags2Id, flags2); m_CellMapDotMpb.SetFloat(CellCountMeId, 0f);
                    var rp = new RenderParams(mat) { matProps = m_CellMapDotMpb, worldBounds = bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                    CellSubmit(rp, m_CellMapDotMesh, m_CellMapDotM, count);
                    CellMapDrawCalls++; CellMapTriangles += count * (int)(m_CellMapDotMesh.GetIndexCount(0) / 3);
                }
                var glow = new Color(0.208f, 0.878f, 1f);
                Dots(m_CellMapDotMat, glow, new Vector4(1, 0, 1, 0), n, 1f);
                Dots(m_CellMapHaloMat, new Color(glow.r, glow.g, glow.b, 0.55f), new Vector4(1, 0, 1, 1), n, 2.3f);
                if (nLocked > 0)
                {
                    int nl = 0;
                    for (int i = 0; i < m_CellSites.Count && nl < m_CellMapDotM.Length; i++)
                    {
                        var s = m_CellSites[i];
                        if (s.InView && s != hoverSite && s != openSite && CellSiteLocked(s)) m_CellMapDotM[nl++] = Matrix4x4.TRS(s.Room, Quaternion.identity, Vector3.one * CellMapDotR);
                    }
                    var grey = new Color(0.55f, 0.6f, 0.64f);
                    Dots(m_CellMapDotMat, grey, new Vector4(1, 0, 1, 0), nl, 1f);
                    Dots(m_CellMapHaloMat, new Color(grey.r, grey.g, grey.b, 0.3f), new Vector4(1, 0, 1, 1), nl, 2f);
                }
                int nh = 0;
                float hr = CellMapDotR * (1.45f + 0.15f * pulse);
                if (hotA >= 0) m_CellMapDotM[nh++] = Matrix4x4.TRS(m_CellSites[hotA].Room, Quaternion.identity, Vector3.one * hr);
                if (hotB >= 0) m_CellMapDotM[nh++] = Matrix4x4.TRS(m_CellSites[hotB].Room, Quaternion.identity, Vector3.one * hr);
                if (nh > 0)
                {
                    Dots(m_CellMapDotMat, Color.white, new Vector4(1, 0, 1, 0), nh, 1f);
                    Dots(m_CellMapHaloMat, new Color(1f, 1f, 1f, 0.7f), new Vector4(1, 0, 1, 1), nh, 2.2f);
                }
            }

            // The cards: a fan in front of the box at the dot's height, toward its side; each faces you.
            int shown = 0; for (int i = 0; i < CellMapCardMax; i++) if (m_CellCards[i] != null && m_CellCards[i].On) shown++;
            bool cards = openSite != null && shown > 0;
            Vector3 fanC = Vector3.zero;
            if (cards)
            {
                float cy = Mathf.Clamp(openSite.Local.y, -H + 0.13f, H - 0.13f), cx = Mathf.Clamp(openSite.Local.x * 0.6f, -0.1f, 0.1f);
                fanC = new Vector3(cx, cy, -H - 0.07f);
                int k = 0;
                for (int i = 0; i < CellMapCardMax; i++)
                {
                    var c = m_CellCards[i]; if (c == null || !c.On) continue;
                    float off = (k - (shown - 1) * 0.5f) * CellCardPitch; k++;
                    var wp = m_CellBoxPos + m_CellBoxRot * (fanC + new Vector3(off, 0f, Mathf.Abs(off) * 0.3f));
                    CellFace(c.Root, wp, eye);
                    bool hot = m_CellMapHoverCode == CellMapHitCard * 1000 + i;
                    c.Hover = Mathf.MoveTowards(c.Hover, hot ? 1f : 0f, dt * 8f);
                    c.Root.localScale = Vector3.one * (1f + 0.06f * c.Hover);
                    CellGlassLit(c.Glass, c.Hover);
                    CellMapCardPictures(c);
                }
                // the heading over them, the pills under them
                CellFace(m_CellMapHeadRoot, m_CellBoxPos + m_CellBoxRot * (fanC + new Vector3(0f, CellCardH * 0.5f + 0.03f, 0f)), eye);
                int headHash = (m_CellMapSite * 31 + (m_CellMapGroup ?? "").GetHashCode()) * 31 + m_CellMapItems.Count;
                if (headHash != m_CellMapHeadHash || m_CellMapHeadKey == null)
                {
                    m_CellMapHeadHash = headHash;
                    string group = m_CellMapGroup != null ? CellCategoryLabel(m_CellMapGroup) : null;
                    string head2 = group != null ? $"{openSite.Name.ToUpperInvariant()}  >  <b>{group}</b>  -  {CellPlural(m_CellMapItems.Count, "film")}: choose one"
                                                 : $"<b>{openSite.Name.ToUpperInvariant()}</b>  -  {CellPlural(openSite.Films.Count, "film")} here: choose" + (m_CellMapItems.Count < openSite.Films.Count ? " (by category)" : " one");
                    m_CellMapHeadKey = head2; m_CellMapHeadText.text = head2;
                }
                // the leader: from the dot to the fan
                Vector3 fanTop = m_CellMapHeadRoot.position - m_CellMapHeadRoot.up * 0.018f, d0 = fanTop - openSite.Room;
                if (d0.sqrMagnitude > 1e-6f) m_CellMapLines.Seg(openSite.Room + d0.normalized * CellMapDotR * 2f, fanTop, 0.0014f, lineHot, eye);
            }
            if (m_CellMapHeadRoot.gameObject.activeSelf != cards) m_CellMapHeadRoot.gameObject.SetActive(cards);
            int pillHash = (m_CellMapGroup != null ? 1 : 0) + 2 * m_CellMapPage + 64 * CellMapPages;
            bool pillText = pillHash != m_CellMapPillHash; m_CellMapPillHash = pillHash;
            for (int i = 0; i < m_CellMapPills.Length; i++)
            {
                var p = m_CellMapPills[i];
                bool on = cards && (i == 0 || CellMapPages > 1);
                p.On = on;
                if (p.Root.gameObject.activeSelf != on) p.Root.gameObject.SetActive(on);
                if (!on) continue;
                if (pillText || p.Text.text.Length == 0) p.Text.text = i == 0 ? (m_CellMapGroup != null ? "<b>BACK</b>" : "<b>CLOSE</b>") : $"<b>MORE</b>  {m_CellMapPage + 1}/{CellMapPages}";
                float px = CellMapPages > 1 ? (i == 0 ? -0.065f : 0.065f) : 0f;
                CellFace(p.Root, m_CellBoxPos + m_CellBoxRot * (fanC + new Vector3(px, -CellCardH * 0.5f - 0.035f, 0f)), eye);
                bool hot = m_CellMapHoverCode == CellMapHitPill * 1000 + i;
                p.Hover = Mathf.MoveTowards(p.Hover, hot ? 1f : 0f, dt * 8f);
                CellGlassLit(p.Glass, p.Hover);
            }

            // The box's outline (the app's own cube).
            if (CellOutline && !CellSphere)
            {
                var edge = (Color32)new Color(1f, 1f, 1f, 0.7f); var box = Matrix4x4.TRS(m_CellBoxPos, m_CellBoxRot, Vector3.one);
                for (int i = 0; i < 8; i++)
                    for (int bit = 1; bit < 8; bit <<= 1)
                        if ((i & bit) == 0)
                        {
                            Vector3 P(int q) => box.MultiplyPoint3x4(new Vector3((q & 1) == 0 ? -H : H, (q & 2) == 0 ? -H : H, (q & 4) == 0 ? -H : H));
                            m_CellMapLines.Seg(P(i), P(i | bit), 0.0014f, edge, eye);
                        }
            }
            var big = new Bounds(m_CellBoxPos, Vector3.one * 4f);
            m_CellMapLines.Apply(big);
            if (m_CellMapLines.Segments > 0)
            {
                m_CellOne[0] = Matrix4x4.identity;
                CellSubmit(new RenderParams(m_CellLineUi) { worldBounds = big, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, m_CellMapLines.Mesh, m_CellOne, 1);
                CellMapDrawCalls++; CellMapTriangles += m_CellMapLines.Segments * 2;
            }

            // The hint under the box: what to do here, in words.
            CellFace(m_CellMapHintRoot, m_CellBoxPos + m_CellBoxRot * new Vector3(0f, -H - 0.095f, -H - 0.02f), eye);
            string lockedHint = ModuleLine() ?? CellMapLockedHint(hoverSite);   // ADD-ON MODULES: a pick's progress and result, or a pointed (or just pressed) locked film, say so here
            // ADD-ON FROM FILE: right of the hint strip while a listed film is locked (as HOME sits left of the subtitles in a film).
            {
                var ap = m_CellMapAddonPill; bool on = ModulePickOffered;
                ap.On = on;
                if (ap.Root.gameObject.activeSelf != on) ap.Root.gameObject.SetActive(on);
                if (on)
                {
                    string t = "<b>" + AddonLabelFor(FirstLockedFilm()) + "</b>\n<size=70%>" + (ModuleBusy ? Mathf.RoundToInt(ModuleProgress * 100f) + " %" : ModulePicking ? "choose the file ..." : AddonStoreMode ? "Meta store" : "open in browser") + "</size>";
                    if (ap.Text.text != t) ap.Text.text = t;
                    CellFace(ap.Root, m_CellBoxPos + m_CellBoxRot * new Vector3(0.32f + 0.095f, -H - 0.095f, -H - 0.02f), eye);
                    bool hot = m_CellMapHoverCode == CellMapHitPill * 1000 + CellMapAddonPillIndex;
                    ap.Hover = Mathf.MoveTowards(ap.Hover, hot ? 1f : 0f, dt * 8f);
                    CellGlassLit(ap.Glass, ap.Hover);
                }
            }
            int hintHash = (m_CellMapOpening ?? "").GetHashCode() * 7 + (m_CellCatalogueDone ? 1 : 0) + (m_CellMapMeshesDone ? 2 : 0) + (m_CellMapLoading ? 4 : 0) + (cards ? 8 : 0) + 16 * m_CellSites.Count
                         + (lockedHint ?? "").GetHashCode() * 31;
            if (hintHash != m_CellMapHintHash) { m_CellMapHintHash = hintHash; CellMapHintText(cards, lockedHint); }
            m_SubmittedTris += CellMapTriangles; m_Draws += CellMapDrawCalls;
        }

        int m_CellMapHintHash = int.MinValue; float m_CellMapOpenAt, m_CellMapLockedAt; string m_CellMapLockedSaid;
        /// <summary>The words for a locked film under the ray (a dot whose films are all locked, or a locked card), or the one
        /// pressed in the last 4 s; null when there is none.</summary>
        string CellMapLockedHint(CellSite hoverSite)
        {
            string id = null;
            if (hoverSite != null && CellSiteLocked(hoverSite)) id = hoverSite.Films[0];
            else if (m_CellMapHoverCode >= 0 && m_CellMapHoverCode / 1000 == CellMapHitCard) { var it = CellMapCard(m_CellMapHoverCode % 1000); if (it?.Film != null && CellLocked(it.Film)) id = it.Film; }
            if (id == null && m_CellMapLockedSaid != null && Time.unscaledTime - m_CellMapLockedAt < 4f && CellLocked(m_CellMapLockedSaid)) id = m_CellMapLockedSaid;
            if (id == null) return null;
            if (IncludedFilmsBuild) return CellLockedText(id);
            string what = hoverSite != null && hoverSite.Films.Count > 1 && CellSiteLocked(hoverSite) ? $"<b>{hoverSite.Name.ToUpperInvariant()}</b>: {CellPlural(hoverSite.Films.Count, "film")}, all in the add-on \"{CellAddonTitle}\"" : null;
            return (what ?? "<b>ADD-ON</b>  " + CellLockedText(id)) + (AddonStoreMode ? "\n<size=80%>press GET ADD-ON (right): Meta's own checkout</size>" : "\n<size=80%>select the film to get its add-on or browse for a saved .acm</size>");
        }
        void CellMapHintText(bool cards, string lockedHint = null)
        {
            string hint;
            if (lockedHint != null) hint = lockedHint;
            else if (m_CellMapOpening != null) hint = $"<b>{CellFilmShort(m_CellMapOpening)}</b>  -  opening ...";
            else if (!m_CellCatalogueDone || (!m_CellMapMeshesDone && m_CellMapLoading)) hint = "<b>CELLULAR</b>  -  reading the body map ...";
            else if (m_CellSites.Count == 0) hint = "<b>CELLULAR</b>  -  no film has a site on the body yet: choose one by category on the hand menu";
            else if (cards) hint = "point at a card and pull the trigger: the film starts from the whole body\n<size=80%>the trigger anywhere else, or CLOSE: back to the dots</size>";
            else hint = "<b>CELLULAR</b>   point at a glowing dot and pull the trigger: its film starts there\n<size=80%>STICKS / RIGHT GRIP turn the body   LEFT GRIP move the box   HAND MENU: the films by category</size>";
            if (hint != m_CellMapHintKey) { m_CellMapHintKey = hint; m_CellMapHintText.text = hint; CellMapHint = hint; }
        }

        /// <summary>Each frame of a film (Update): the HOME pill beside the subtitle strip, facing you; and the map's own objects away.</summary>
        void CellMapFilmTick()
        {
            if (m_CellMapRoot != null && m_CellMapRoot.gameObject.activeSelf) m_CellMapRoot.gameObject.SetActive(false);
            if (m_CellUi == null) return;
            if (m_CellHomePill == null)
            {
                m_CellHomePill = CellMakePill(m_CellUi, "HOME pill", new Vector2(0.1f, 0.06f), 0.0145f);
                m_CellHomePill.Text.text = "<b>HOME</b>\n<size=70%>body map</size>";
                m_CellHomePill.On = true;
                m_CellReplayPill = CellMakePill(m_CellUi, "Replay film", new Vector2(.16f, .063f), .018f);
                m_CellReplayPill.Text.text = "<b>Replay</b>";
                m_CellChoosePill = CellMakePill(m_CellUi, "Choose another film", new Vector2(.27f, .063f), .018f);
                m_CellChoosePill.Text.text = "<b>Choose another film</b>";
                m_CellDiagPill = CellMakePill(m_CellUi, "diagnostics", new Vector2(0.070f, 0.045f), 0.011f);
                m_CellDiagPill.Text.text = "INFO";
                m_CellDiagPill.Glass.GlassMaterial.SetFloat(HoloTheme.FillAlphaId, 0.09f);
                m_CellDiagPill.Glass.GlassMaterial.SetFloat(HoloTheme.EdgeIntensityId, 0.32f);
            }
            var head = CellHead; float H = CellHalf;
            Vector3 eye = head != null ? head.position : m_CellBoxPos - m_CellBoxRot * Vector3.forward + Vector3.up * 0.05f;
            bool ended = CellFilmEnded;
            if (m_CellReplayPill.Root.gameObject.activeSelf != ended) m_CellReplayPill.Root.gameObject.SetActive(ended);
            if (m_CellChoosePill.Root.gameObject.activeSelf != ended) m_CellChoosePill.Root.gameObject.SetActive(ended);
            if (ended)
            {
                CellFace(m_CellReplayPill.Root, m_CellBoxPos + m_CellBoxRot * new Vector3(-.143f, -H - .095f, -H - .02f), eye);
                CellFace(m_CellChoosePill.Root, m_CellBoxPos + m_CellBoxRot * new Vector3(.088f, -H - .095f, -H - .02f), eye);
            }
            CellFace(m_CellDiagPill.Root, m_CellBoxPos + m_CellBoxRot * new Vector3(H + 0.046f, H, -H), eye);
            CellFace(m_CellHomePill.Root, m_CellBoxPos + m_CellBoxRot * new Vector3(-0.32f - 0.065f, -H - 0.095f, -H - 0.02f), eye);
            bool hot = false; foreach (var kv in m_CellHomeHover) hot |= kv.Value;
            m_CellHomePill.Hover = Mathf.MoveTowards(m_CellHomePill.Hover, hot ? 1f : 0f, Time.unscaledDeltaTime * 8f);
            CellGlassLit(m_CellHomePill.Glass, m_CellHomePill.Hover);
        }
    }
}
