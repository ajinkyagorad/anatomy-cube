// CELLULAR-MECH: the mechanism library in the app - every human Reactome pathway this build has, browsable on the hand
// menu (MECHANISMS page) and opened in place as a true-scale molecular scene in the same 60 cm box as the films.
//
// Hooks the app calls (added by the app's owner in // CELLULAR-MECH blocks):
//   AnatomyCubeHandMenu  : BuildHandMech(top);                       with the other pages
//   CELLULAR hand page   : a MECHANISMS button -> MechOpenBrowser()
//   AnatomyCubeSection.Update : if (MechActive) { Govern(dt); ...; DrawContext(); MechFrame(dt); UpdateHandMenu(dt); return; }
//   AnatomyCubeInput     : if (MechActive) { MechInput(dt); return; }
// Data: StreamingAssets/anatomy-cube/cellular/mech/ (index.json, packs/*.json, shapes.json, shapes/sNN.bin, atoms/aNN.bin).
// Rules (DESIGN.md 0, 0.598): true sizes; real structures, every one labelled with its source; nothing invented; text is
// ASCII, large, world-fixed beside the box (no new panels; the hand menu is the UI); 72 FPS: all molecules GPU-instanced,
// the atoms only of the one selected thing.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

namespace Anatomy
{
    public partial class AnatomyCubeSection
    {
        public const int HandMech = 9;
        const string MechFolder = "cellular/mech/";
        const int MechSlots = 8;

        MechIndex m_MechIndex; MechShapes m_MechShapes; bool m_MechIndexLoading; string m_MechError;
        readonly Dictionary<string, MechPack> m_MechPacks = new Dictionary<string, MechPack>();
        readonly Dictionary<int, byte[]> m_MechShapeBin = new Dictionary<int, byte[]>(), m_MechAtomBin = new Dictionary<int, byte[]>();
        readonly Dictionary<int, Dictionary<string, (int off, int len)>> m_MechShapeToc = new Dictionary<int, Dictionary<string, (int, int)>>(), m_MechAtomToc = new Dictionary<int, Dictionary<string, (int, int)>>();
        readonly Dictionary<string, Mesh> m_MechMeshes = new Dictionary<string, Mesh>();

        MechScene m_Mech; MechPack.Pathway m_MechPw; bool m_MechLoadingScene;
        // Compartment templates (optional; templates/templates.json + templates/<id>.bin): the real 3D surroundings of a scene -
        // a lipid bilayer, cristae, an ER sheet, a nuclear envelope with pores - built once to DESIGN.md standards, in nm, the
        // membrane plane at y = 0 with side A above. Without one the box shows the plain labelled bilayer slab.
        object m_MechTplInfo; readonly Dictionary<string, List<(Mesh mesh, Color col, bool fade)>> m_MechTplMeshes = new Dictionary<string, List<(Mesh, Color, bool)>>();
        List<(Mesh mesh, Color col, bool fade)> m_MechTpl; string m_MechTplLabel; readonly Dictionary<string, MechZones> m_MechTplZones = new Dictionary<string, MechZones>();
        public bool MechActive { get; private set; }
        public MechScene MechSceneNow => m_Mech;

        // Browser: a category, then pathways and their sub-pathways; 8 to a page.
        string m_MechCat, m_MechParent; int m_MechPageNo; string m_MechPick;
        readonly List<MechIndex.Entry> m_MechList = new List<MechIndex.Entry>();
        readonly Stack<(string cat, string parent, int page)> m_MechBack = new Stack<(string, string, int)>();

        // The box (same 60 cm specimen box as the films) and what its edge is in reality.
        Vector3 m_MechBoxPos; Quaternion m_MechBoxRot = Quaternion.identity, m_MechUser = Quaternion.identity; float m_MechViewNm = 60f;
        readonly CellGrab m_MechGrabL = new CellGrab(), m_MechGrabR = new CellGrab();
        public float MechViewNm => m_MechViewNm;

        Transform m_MechUi; TextMeshPro m_MechTitle, m_MechSide, m_MechEvents, m_MechScale, m_MechHover, m_MechNetTitle;
        Material m_MechSurf, m_MechShell, m_MechLines, m_MechNetMat;
        Mesh m_MechCrowd, m_MechSphere, m_MechBoxLines, m_MechNetEdges, m_MechSelMesh;
        MechScene.Item m_MechSel; string m_MechSelInfo; Vector3 m_MechHoverAt; int m_MechHoverFrame = -10;
        readonly List<(int node, Vector3 p, int sp)> m_MechNetNodes = new List<(int, Vector3, int)>();
        readonly Dictionary<int, Vector3> m_MechNetRx = new Dictionary<int, Vector3>();
        readonly Matrix4x4[] m_MechScratch = new Matrix4x4[1023];
        const float MechNetSize = 0.42f;
        const int MechTriBudget = 210000;   // molecules + proteins; the compartment template (up to 40k), network and texts come on top
        bool m_MechThinned;

        static string MechUri(string f) => Uri(MechFolder + f);

        // ---- browser ---------------------------------------------------------------------------------------------------------
        public void MechOpenBrowser()
        {
            SetHandPage(HandMech);
            if (m_MechIndex == null && !m_MechIndexLoading) StartCoroutine(MechLoadIndex());
        }

        IEnumerator MechLoadIndex()
        {
            m_MechIndexLoading = true; m_MechError = null; string idx = null, shp = null;
            using (var r = UnityWebRequest.Get(MechUri("index.json"))) { yield return r.SendWebRequest(); if (r.result == UnityWebRequest.Result.Success) idx = r.downloadHandler.text; else m_MechError = "index: " + r.error; }
            using (var r = UnityWebRequest.Get(MechUri("shapes.json"))) { yield return r.SendWebRequest(); if (r.result == UnityWebRequest.Result.Success) shp = r.downloadHandler.text; else m_MechError = "shapes: " + r.error; }
            using (var r = UnityWebRequest.Get(MechUri("templates/templates.json"))) { yield return r.SendWebRequest(); if (r.result == UnityWebRequest.Result.Success) { try { m_MechTplInfo = CellJson.Parse(r.downloadHandler.text); } catch (Exception e) { Debug.LogWarning("[Mech] templates.json: " + e.Message); } } }   // optional
            if (CellJson.Get(m_MechTplInfo, "templates") is Dictionary<string, object> tall)   // every template with the index (about 4 MB): each window then picks its own at once
                foreach (var kv in tall)
                {
                    using (var r = UnityWebRequest.Get(MechUri("templates/" + kv.Key + ".bin")))
                    {
                        yield return r.SendWebRequest();
                        if (r.result != UnityWebRequest.Result.Success) { Debug.LogWarning("[Mech] template " + kv.Key + ": " + r.error); continue; }
                        try { MechReadTemplate(kv.Key, kv.Value, r.downloadHandler.data); } catch (Exception e) { Debug.LogWarning("[Mech] template " + kv.Key + ": " + e.Message); }
                    }
                }
            try { if (idx != null) m_MechIndex = MechIndex.Parse(idx); if (shp != null) m_MechShapes = MechShapes.Parse(shp); }
            catch (Exception e) { m_MechError = e.Message; Debug.LogException(e); }
            m_MechIndexLoading = false;
            if (m_MechIndex != null) { Debug.Log($"[Mech] index: {m_MechIndex.Pw.Count} pathways in {m_MechIndex.Cats.Count} groups, {m_MechShapes?.All.Count ?? 0} shapes"); MechList(null, null, 0); }
            else Notify("MECHANISMS could not load: " + m_MechError, true);
        }

        // The top of the list: RECENT, FAVOURITES and BY ORGAN (kept on the headset), then the groups of the index.
        readonly List<MechIndex.Cat> m_MechTop = new List<MechIndex.Cat>();
        void MechBuildTop()
        {
            m_MechTop.Clear(); if (m_MechIndex == null) return;
            m_MechTop.Add(new MechIndex.Cat { Id = "@recent", Name = "Recently opened", Pack = "@", Pw = MechIds("mech.recent").Count });
            m_MechTop.Add(new MechIndex.Cat { Id = "@fav", Name = "Favourites", Pack = "@", Pw = MechIds("mech.fav").Count });
            var organs = new HashSet<string>(); foreach (var e in m_MechIndex.Pw.Values) if (!string.IsNullOrEmpty(e.Where)) organs.Add(e.Where);
            m_MechTop.Add(new MechIndex.Cat { Id = "@organs", Name = "By organ: where each one mainly runs", Pack = "@", Pw = organs.Count });
            m_MechTop.AddRange(m_MechIndex.Cats);
        }
        static List<string> MechIds(string key)
        {
            var r = new List<string>();
            try { var v = PlayerPrefs.GetString(key, ""); foreach (var x in v.Split(',')) if (x.Length > 0) r.Add(x); } catch (Exception) { }
            return r;
        }
        static void MechSaveIds(string key, List<string> ids) { try { PlayerPrefs.SetString(key, string.Join(",", ids)); PlayerPrefs.Save(); } catch (Exception) { } }
        void MechRemember(string pid) { var r = MechIds("mech.recent"); r.Remove(pid); r.Insert(0, pid); if (r.Count > 16) r.RemoveRange(16, r.Count - 16); MechSaveIds("mech.recent", r); MechBuildTop(); }
        public void MechToggleFavourite()
        {
            if (m_MechPick == null || m_MechPick.StartsWith("@")) { Notify("choose a pathway first", true); return; }
            var f = MechIds("mech.fav"); if (f.Contains(m_MechPick)) f.Remove(m_MechPick); else f.Insert(0, m_MechPick); MechSaveIds("mech.fav", f); MechBuildTop();
            if (m_MechCat == "@fav") MechList("@fav", null, 0);
        }
        bool MechIsFavourite => m_MechPick != null && MechIds("mech.fav").Contains(m_MechPick);

        void MechList(string cat, string parent, int page)
        {
            m_MechCat = cat; m_MechParent = parent; m_MechPageNo = page; m_MechList.Clear();
            if (m_MechIndex == null) return;
            if (m_MechTop.Count == 0) MechBuildTop();
            if (cat == null) return;   // the groups themselves are listed
            if (cat == "films") { foreach (var e in m_MechIndex.Pw.Values) if (e.Film != null) m_MechList.Add(e); m_MechList.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name)); return; }
            if (cat == "@recent" || cat == "@fav") { foreach (var id in MechIds(cat == "@fav" ? "mech.fav" : "mech.recent")) if (m_MechIndex.Pw.TryGetValue(id, out var e)) m_MechList.Add(e); return; }
            if (cat == "@organs")
            {
                var n = new Dictionary<string, int>(); foreach (var e in m_MechIndex.Pw.Values) if (!string.IsNullOrEmpty(e.Where) && !e.Id.StartsWith("physgrp:")) n[e.Where] = (n.TryGetValue(e.Where, out int c) ? c : 0) + 1;
                foreach (var kv in n) m_MechList.Add(new MechIndex.Entry { Id = "@organ:" + kv.Key, Name = kv.Key, Pack = "@organ", Rx = kv.Value, Top = new string[0] });
                m_MechList.Sort((a, b) => b.Rx != a.Rx ? b.Rx - a.Rx : string.CompareOrdinal(a.Name, b.Name)); return;
            }
            if (cat.StartsWith("@organ:"))
            {
                string o = cat.Substring(7); foreach (var e in m_MechIndex.Pw.Values) if (e.Where == o && !e.Id.StartsWith("physgrp:")) m_MechList.Add(e);
                m_MechList.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name)); return;
            }
            m_MechList.AddRange(m_MechIndex.Children(parent ?? cat));
        }

        int MechCount => m_MechCat == null ? m_MechTop.Count : m_MechList.Count;
        int MechPages => Mathf.Max(1, (MechCount + MechSlots - 1) / MechSlots);

        string MechSlotText(int i)
        {
            if (m_MechIndex == null) return i == 0 ? (m_MechIndexLoading ? "loading ..." : m_MechError ?? "") : "";
            int k = m_MechPageNo * MechSlots + i;
            if (m_MechCat == null)
            {
                if (m_MechTop.Count == 0) MechBuildTop();
                if (k >= m_MechTop.Count) return "";
                var c = m_MechTop[k];
                if (c.Pack == "@") return "<b>" + c.Name + "</b>\n<size=75%>" + (c.Id == "@organs" ? c.Pw + " organs and tissues" : c.Pw + " saved on this headset") + "</size>";
                return "<b>" + c.Name + "</b>\n<size=75%>" + c.Pw + (c.Pack == "phys" ? " mechanisms" : " pathways, " + c.Rx + " reactions") + "</size>";
            }
            if (k >= m_MechList.Count) return "";
            var e = m_MechList[k]; bool sub = m_MechIndex.Tree.ContainsKey(e.Id);
            if (e.Pack == "@organ") return "<b>" + MechShort(e.Name, 46) + "</b>\n<size=75%>" + e.Rx + " pathways and mechanisms run mainly here</size>";
            if (e.Pack == "phys") return "<b>" + MechShort(e.Name, 46) + "</b>\n<size=75%>model checked against its published figures  -  " + e.Where + "</size>";
            string tag = e.Film != null ? "FILM  " : e.Tier == "A" ? "A  " : "";
            return "<b>" + MechShort(e.Name, 46) + "</b>\n<size=75%>" + tag + e.Rx + " reactions" + (sub ? "  +  sub-pathways" : "") + (string.IsNullOrEmpty(e.Where) ? "" : "  -  " + e.Where) + "</size>";
        }

        static string MechShort(string s, int n) => s == null ? "" : s.Length <= n ? s : s.Substring(0, n - 3) + "...";

        void MechSlotClick(int i)
        {
            if (m_MechIndex == null) return;
            int k = m_MechPageNo * MechSlots + i;
            if (m_MechCat == null)
            {
                if (m_MechTop.Count == 0) MechBuildTop();
                if (k >= m_MechTop.Count) return;
                m_MechBack.Push((m_MechCat, m_MechParent, m_MechPageNo)); var c = m_MechTop[k]; MechList(c.Pack == "films" ? "films" : c.Id, null, 0); m_MechPick = null; return;
            }
            if (k >= m_MechList.Count) return;
            var e = m_MechList[k];
            if (e.Pack == "@organ") { m_MechBack.Push((m_MechCat, m_MechParent, m_MechPageNo)); MechList("@organ:" + e.Name, null, 0); m_MechPick = null; return; }
            if (m_MechPick == e.Id && m_MechIndex.Tree.ContainsKey(e.Id)) { m_MechBack.Push((m_MechCat, m_MechParent, m_MechPageNo)); MechList(m_MechCat, e.Id, 0); m_MechPick = null; return; }   // second press: into it
            m_MechPick = e.Id;
        }

        void MechGoBack()
        {
            if (m_MechBack.Count == 0) { MechList(null, null, 0); m_MechPick = null; return; }
            var b = m_MechBack.Pop(); MechList(b.cat, b.parent, b.page); m_MechPick = null;
        }

        string MechPathLine()
        {
            if (m_MechIndex == null) return m_MechIndexLoading ? "loading the library ..." : m_MechError ?? "";
            var sb = new StringBuilder();
            if (m_MechCat == null) sb.Append("<b>ALL</b>  -  " + m_MechIndex.Pw.Count + " pathways from Reactome " + m_MechIndex.Release);
            else
            {
                string cn = m_MechCat == "films" ? "Films" : m_MechCat.StartsWith("@organ:") ? "Mainly in: " + m_MechCat.Substring(7) : m_MechIndex.Pw.TryGetValue(m_MechCat, out var ce) ? ce.Name : m_MechCat;
                foreach (var c in m_MechTop) if (c.Id == m_MechCat || (m_MechCat == "films" && c.Pack == "films")) cn = c.Name;
                sb.Append("<b>" + cn + "</b>");
                if (m_MechParent != null && m_MechIndex.Pw.TryGetValue(m_MechParent, out var pe)) sb.Append("  >  " + MechShort(pe.Name, 40));
            }
            sb.Append("   (page " + (m_MechPageNo + 1) + " / " + MechPages + ")");
            return sb.ToString();
        }

        string MechPickLine()
        {
            if (m_MechIndex == null || m_MechPick == null || !m_MechIndex.Pw.TryGetValue(m_MechPick, out var e)) return "Point at a pathway to choose it; press it again to see its sub-pathways.";
            if (e.Pack == "phys") return "<b>" + e.Name + "</b>\na body mechanism (not in Reactome): a published model run in the app, at true scale - " + e.Where;
            return "<b>" + MechShort(e.Name, 60) + "</b>  (" + e.Id + ")\n" + e.Rx + " reactions; proteins: " + e.Exp + " experimental, " + e.Pred + " predicted, " + e.Ph + " placeholder; " +
                   e.Small3d + " of " + e.Small + " small molecules in 3D; mainly in " + (string.IsNullOrEmpty(e.Where) ? "-" : e.Where);
        }

        void BuildHandMech(float top)
        {
            var R = AnatomyCubeMenu.Kind.Round; var Tg = AnatomyCubeMenu.Kind.Toggle; var K = AnatomyCubeMenu.Kind.Choice;
            int saved = m_HandMenu.AddPage; m_HandMenu.AddPage = HandMech; float y = top;
            m_HandMenu.Heading("MECHANISMS  -  every human pathway in Reactome, in place, at true scale", y + 0.002f, 0f, HandW - 0.04f); y -= 0.019f;
            T(m_HandMenu.Add("BACK", -0.13f, y, 0.06f, MechGoBack, null, null, 0.028f), "One level up in the list (sub-pathways -> pathways -> groups).");
            T(m_HandMenu.Add("", -0.085f, y, 0.028f, () => { if (m_MechPageNo > 0) m_MechPageNo--; }, null, null, 0.028f, R, "prev"), "Previous page of the list.");
            T(m_HandMenu.Add("", -0.052f, y, 0.028f, () => { if (m_MechPageNo < MechPages - 1) m_MechPageNo++; }, null, null, 0.028f, R, "next"), "Next page of the list.");
            m_HandMenu.LiveLabel(MechPathLine, 0.06f, y, 0.19f, 0.0062f);
            y -= 0.03f;
            // The list: 8 slots, two across. A press chooses; a second press on a pathway with sub-pathways goes into it.
            for (int i = 0; i < MechSlots; i++)
            {
                int ii = i; float x = (i % 2 == 0) ? -0.0775f : 0.0775f, yy = y - (i / 2) * 0.037f;
                T(m_HandMenu.Add("", x, yy, 0.151f, () => MechSlotClick(ii), () => m_MechIndex != null && m_MechCat != null && m_MechPageNo * MechSlots + ii < m_MechList.Count && m_MechList[m_MechPageNo * MechSlots + ii].Id == m_MechPick,
                    () => MechSlotText(ii), 0.033f, K), "A group or a pathway: press to choose it; press a chosen pathway again for its sub-pathways.");
            }
            y -= 4 * 0.037f + 0.004f;
            m_HandMenu.LiveLine(MechPickLine, y, 0.0062f, 0.03f, AnatomyCubeMenu.CubeGlass.SubInk);
            y -= 0.032f;
            T(m_HandMenu.Add("OPEN IN PLACE", -0.1f, y, 0.13f, () => { if (m_MechPick != null) MechOpen(m_MechPick); else Notify("choose a pathway first", true); }, null, null, 0.03f, AnatomyCubeMenu.Kind.Demo, "cycle"),
              "Opens the chosen pathway in the box in front of you: its real enzymes and molecules at true size, reacting by chance.");
            T(m_HandMenu.Add("STOP", 0.0f, y, 0.06f, MechStop, null, null, 0.03f), "Close the mechanism: back to the anatomy cube.");
            T(m_HandMenu.Add("REACTIONS", 0.085f, y, 0.09f, () => { if (m_Mech != null) m_Mech.Reactions = !m_Mech.Reactions; }, () => m_Mech != null && m_Mech.Reactions, null, 0.03f, Tg),
              "Time scale. REACTIONS: 100 ms of real time per second - turnovers at kcat, the drift between them slowed for the eye. Off: DIFFUSION, 1 us per second at real diffusion speed.");
            y -= 0.036f;
            T(m_HandMenu.Add("SLOWER", -0.12f, y, 0.07f, () => { if (m_Mech != null) m_Mech.Rate = Mathf.Max(0.25f, m_Mech.Rate / 2f); else if (m_Phys != null) m_Phys.Speed /= 2f; }, null, null, 0.028f), "Half the speed.");
            T(m_HandMenu.Add("FASTER", -0.045f, y, 0.07f, () => { if (m_Mech != null) m_Mech.Rate = Mathf.Min(8f, m_Mech.Rate * 2f); else if (m_Phys != null) m_Phys.Speed *= 2f; }, null, null, 0.028f), "Twice the speed.");
            T(m_HandMenu.Add("RESET VIEW", 0.045f, y, 0.09f, MechResetBox, null, null, 0.028f), "The box back in front of you, the model's turn undone, the zoom back to the whole box.");
            T(m_HandMenu.Add("FPS", 0.125f, y, 0.05f, CellTogglePerf, () => CellPerfShown, null, 0.028f, Tg), "Frame rate, draws and triangles on the title line.");
            y -= 0.032f;
            T(m_HandMenu.Add("FAVOURITE", -0.1f, y, 0.11f, MechToggleFavourite, () => MechIsFavourite, null, 0.028f, Tg), "FAVOURITE: keep the chosen pathway in FAVOURITES on this headset (press again to remove it).");
            y -= 0.034f;
            T(m_HandMenu.Add("", -0.15f, y, 0.028f, () => MechStep(-1), null, null, 0.028f, R, "prev"), "STEPS: the previous reactions (a large pathway is shown a window at a time, for the frame rate).");
            T(m_HandMenu.Add("", -0.117f, y, 0.028f, () => MechStep(1), null, null, 0.028f, R, "next"), "STEPS: the next reactions of the pathway.");
            m_HandMenu.LiveLabel(MechWindowLine, 0.03f, y, 0.25f, 0.0062f);
            y -= 0.032f;
            var help = m_HandMenu.LiveLine(() => "<b>LEFT GRIP</b> move the box   <b>RIGHT GRIP</b> turn the model   <b>RIGHT STICK</b> zoom\n<b>TRIGGER</b> on a protein or molecule: what it is, its atoms", y, 0.0062f, 0.03f, AnatomyCubeMenu.CubeGlass.SubInk);
            help.textWrappingMode = TextWrappingModes.Normal;
            y -= 0.034f;
            AnatomyCubePanel_FitHand(HandMech, y);
            m_HandMenu.BakeIcons(HandMech);
            m_HandMenu.AddPage = saved;
        }

        // ---- open / stop -----------------------------------------------------------------------------------------------------
        public void MechOpen(string pid)
        {
            if (m_MechLoadingScene) return;
            if (CellularActive) StopCellular();
            StartCoroutine(pid.StartsWith("phys:") ? PhysOpenRoutine(pid) : MechOpenRoutine(pid));
        }

        IEnumerator MechOpenRoutine(string pid)
        {
            m_MechLoadingScene = true;
            if (m_MechIndex == null) { yield return MechLoadIndex(); if (m_MechIndex == null) { m_MechLoadingScene = false; yield break; } }
            if (!m_MechIndex.Pw.TryGetValue(pid, out var e)) { Notify("not in this build: " + pid, true); m_MechLoadingScene = false; yield break; }
            if (!m_MechPacks.TryGetValue(e.Pack, out var pack))
            {
                Notify("loading " + e.Pack + " ...", false); string txt = null;
                using (var r = UnityWebRequest.Get(MechUri("packs/" + e.Pack + ".json"))) { yield return r.SendWebRequest(); if (r.result == UnityWebRequest.Result.Success) txt = r.downloadHandler.text; else Notify("pack " + e.Pack + ": " + r.error, true); }
                if (txt == null) { m_MechLoadingScene = false; yield break; }
                try { pack = MechPack.Parse(txt); m_MechPacks[e.Pack] = pack; }
                catch (Exception ex) { Debug.LogException(ex); Notify("pack " + e.Pack + " unreadable", true); m_MechLoadingScene = false; yield break; }
            }
            if (!pack.Pw.TryGetValue(pid, out var pw)) { Notify("not in its pack: " + pid, true); m_MechLoadingScene = false; yield break; }
            // The shape buckets this pathway needs.
            var need = new HashSet<int>();
            foreach (int r in pw.Rx)
                if (pack.Rx.TryGetValue(r, out var rx))
                {
                    void Add(int[] ids) { foreach (int i in ids) if (pack.Sp.TryGetValue(i, out var sp) && m_MechShapes.All.TryGetValue(sp.Shape, out var inf)) need.Add(inf.Bucket); }
                    Add(rx.In); Add(rx.Out); Add(rx.Cat);
                }
            foreach (int b in need)
            {
                if (m_MechShapeBin.ContainsKey(b)) continue;
                using (var r = UnityWebRequest.Get(MechUri(MechShapes.ShapeFile(b))))
                {
                    yield return r.SendWebRequest();
                    if (r.result == UnityWebRequest.Result.Success) { m_MechShapeBin[b] = r.downloadHandler.data; m_MechShapeToc[b] = MechShapes.Toc(m_MechShapeBin[b]); }
                    else Debug.LogWarning("[Mech] shapes bucket " + b + ": " + r.error);
                }
            }
            BuildCellMaterials(); CellProbeInstancing(); MechMaterials();
            MechStopScene();
            try
            {
                m_Mech = MechScene.Build(pack, pw, m_MechShapes, MechSurface, MechMolecule, m_MechCrowd, m_MechSphere, pid.GetHashCode(), 0, MechHasTemplate, MechZonesOf); MechApplyTemplate();
                m_MechPw = pw; m_MechViewNm = m_Mech.BoxNm; m_MechUser = Quaternion.identity; m_MechSel = null; m_MechSelInfo = null;
                MechPlaceBox(); MechBuildUi(); MechBuildNetwork();
                MechActive = true; MechRemember(pid);
                int tris = 0; foreach (var k in m_Mech.Kinds) if (k.Mesh != null) tris += (int)(k.Mesh.GetIndexCount(0) / 3) * k.Items.Count;
                Debug.Log($"[Mech] {pid} {pw.Name}: {m_Mech.Kinds.Count} kinds, {m_Mech.Enzymes.Count} enzyme copies, box {m_Mech.BoxNm:F0} nm, {tris} triangles");
            }
            catch (Exception ex) { Debug.LogException(ex); Notify("could not open " + pid + ": " + ex.Message, true); MechStopScene(); }
            m_MechLoadingScene = false;
        }

        public void MechStop() { MechStopScene(); }

        bool MechHasTemplate(string id) => id != null && m_MechTplMeshes.ContainsKey(id);
        MechZones MechZonesOf(string id) => id != null && m_MechTplZones.TryGetValue(id, out var z) ? z : null;

        /// <summary>The template the current window shows (its membrane's own, or the one bounding its lumen), with its label.</summary>
        void MechApplyTemplate()
        {
            string id = m_Mech != null ? m_Mech.TemplateNow : null; m_MechTpl = null; m_MechTplLabel = null;
            if (id != null && m_MechTplMeshes.TryGetValue(id, out var tl)) { m_MechTpl = tl; m_MechTplLabel = CellJson.Get(CellJson.Get(CellJson.Get(m_MechTplInfo, "templates"), id), "label") as string; }
        }

        void MechReadTemplate(string id, object tinfo, byte[] bin)
        {
            var list = new List<(Mesh, Color, bool)>(); var toc = MechShapes.Toc(bin); var parts = CellJson.Get(tinfo, "parts") as Dictionary<string, object>;
            foreach (var kv in toc)
            {
                var pi = parts != null && parts.TryGetValue(kv.Key, out var o) ? o : null; var col = CellJson.Arr(CellJson.Get(pi, "colour"));
                var c = col != null && col.Count >= 3 ? new Color(CellJson.F(col[0]), CellJson.F(col[1]), CellJson.F(col[2]), col.Count > 3 ? CellJson.F(col[3]) : 1f) : new Color(0.9f, 0.8f, 0.65f);
                list.Add((MechShapes.Surface(bin, kv.Value.off, id + "/" + kv.Key), c, c.a < 0.99f));
            }
            m_MechTplMeshes[id] = list;
            // zones (batch T2): ranges from the surface, the surface grid, the keep-out boxes - the template's frame is glTF (z negated here)
            var zz = CellJson.Get(tinfo, "zones"); var f = CellJson.Get(zz, "follow");
            if (f == null) return;
            var mz = new MechZones(); float foot = CellJson.F(CellJson.Get(zz, "footprint_nm")); if (foot > 0f) mz.Foot = foot;
            foreach (var (key, zi) in new[] { ("side_a", 1), ("side_b", 2), ("membrane", 3) })
            {
                var l = new List<Vector2>();
                if (CellJson.Get(f, key) is List<object> rr) foreach (var g in rr) { var a = CellJson.Arr(g); if (a != null && a.Count == 2) l.Add(new Vector2(CellJson.F(a[0]), CellJson.F(a[1]))); }
                if (l.Count > 0) mz.Follow[zi] = l;
            }
            var sf = CellJson.Get(f, "surface");
            if (CellJson.Get(sf, "h") is List<object> hl && hl.Count > 1)
            {
                int n = hl.Count, m = CellJson.Arr(hl[0]).Count; mz.H = new float[n, m];
                for (int i = 0; i < n; i++) { var row = CellJson.Arr(hl[i]); for (int k = 0; k < m && k < row.Count; k++) mz.H[i, k] = CellJson.F(row[k]); }
                mz.X0 = CellJson.F(CellJson.Get(sf, "x0")); mz.Z0 = CellJson.F(CellJson.Get(sf, "z0")); float st = CellJson.F(CellJson.Get(sf, "step")); if (st > 0f) mz.Step = st;
            }
            if (CellJson.Get(zz, "keep_out") is List<object> ko)
                foreach (var b in ko)
                {
                    var a = CellJson.Arr(b); if (a == null || a.Count != 3) continue;
                    var x = CellJson.Arr(a[0]); var y = CellJson.Arr(a[1]); var z = CellJson.Arr(a[2]);
                    var bb = new Bounds(); bb.SetMinMax(new Vector3(CellJson.F(x[0]), CellJson.F(y[0]), -CellJson.F(z[1])), new Vector3(CellJson.F(x[1]), CellJson.F(y[1]), -CellJson.F(z[0])));
                    mz.KeepOut.Add(bb);
                }
            m_MechTplZones[id] = mz;
        }

        /// <summary>A large pathway is shown a window of reactions at a time (the frame budget): the next or previous window.</summary>
        public void MechStep(int dir)
        {
            if (m_Mech == null) return; var pw = m_MechPw; var pack = m_Mech.Pack; int start;
            if (dir > 0) { if (m_Mech.WindowEnd >= pw.Rx.Length) return; start = m_Mech.WindowEnd; }
            else
            {
                if (m_Mech.WindowStart <= 0) return; start = 0;
                if (pw.Windows.Count > 0) { foreach (var w in pw.Windows) if (w.E <= m_Mech.WindowStart) start = w.S; }
                else for (int s = 0; s < m_Mech.WindowStart;) { MechScene.Window(pack, pw, s, out int e); if (e >= m_Mech.WindowStart) { start = s; break; } start = s; s = e; }
            }
            var keepView = m_MechViewNm; bool reactions = m_Mech.Reactions; float rate = m_Mech.Rate;
            m_MechSel = null; m_MechSelInfo = null; if (m_MechSelMesh != null) { Destroy(m_MechSelMesh); m_MechSelMesh = null; }
            m_Mech = MechScene.Build(pack, pw, m_MechShapes, MechSurface, MechMolecule, m_MechCrowd, m_MechSphere, pw.Id.GetHashCode() + start, start, MechHasTemplate, MechZonesOf); MechApplyTemplate();
            m_Mech.Reactions = reactions; m_Mech.Rate = rate; m_MechViewNm = Mathf.Min(keepView, m_Mech.BoxNm);
        }

        string MechWindowLine() => m_Mech == null ? "STEPS: open a pathway" : !m_Mech.Windowed ? "all " + m_MechPw.Rx.Length + " reactions in the box" :
            "reactions <b>" + (m_Mech.WindowStart + 1) + "-" + m_Mech.WindowEnd + "</b> of " + m_MechPw.Rx.Length + " (" + MechScene.MaxEnzymeKinds + " enzymes at a time)";

        void MechStopScene()
        {
            MechActive = false; m_Mech = null; m_MechPw = null; m_MechSel = null; PhysStop();
            if (m_MechUi != null) { Destroy(m_MechUi.gameObject); m_MechUi = null; }
            if (m_MechSelMesh != null) { Destroy(m_MechSelMesh); m_MechSelMesh = null; }
            if (m_MechNetEdges != null) { Destroy(m_MechNetEdges); m_MechNetEdges = null; }
        }

        Mesh MechSurface(string key)
        {
            if (m_MechMeshes.TryGetValue(key, out var m)) return m;
            if (!m_MechShapes.All.TryGetValue(key, out var inf) || !m_MechShapeToc.TryGetValue(inf.Bucket, out var toc) || !toc.TryGetValue(key, out var at)) return null;
            m = MechShapes.Surface(m_MechShapeBin[inf.Bucket], at.off, key); m_MechMeshes[key] = m; return m;
        }

        Mesh MechMolecule(string key)
        {
            if (m_MechMeshes.TryGetValue(key, out var m)) return m;
            if (!m_MechShapes.All.TryGetValue(key, out var inf) || !m_MechShapeToc.TryGetValue(inf.Bucket, out var toc) || !toc.TryGetValue(key, out var at)) return null;
            m = MechShapes.BallStick(MechShapes.Mol(m_MechShapeBin[inf.Bucket], at.off), true, key); m_MechMeshes[key] = m; return m;
        }

        void MechMaterials()
        {
            if (m_MechSurf != null) return;
            m_MechSurf = new Material(m_CellOpaque) { name = "Mech surfaces" }; m_MechSurf.SetFloat("_Cull", (float)CullMode.Back);   // converted to Unity's frame: front faces are outside
            m_MechShell = new Material(m_CellFade) { name = "Mech placeholder shells" };
            m_MechLines = new Material(m_CellLine) { name = "Mech lines" };
            m_MechNetMat = new Material(m_CellOpaque) { name = "Mech network nodes" }; m_MechNetMat.SetFloat("_Cull", (float)CullMode.Back);
            m_MechSphere = MechIcoSphere(1); m_MechCrowd = MechIcoSphere(1);
            // The box's twelve edges (unit cube), drawn in the room.
            var v = new List<Vector3>(); var idx = new List<int>();
            for (int a = 0; a < 3; a++) for (int s1 = -1; s1 <= 1; s1 += 2) for (int s2 = -1; s2 <= 1; s2 += 2)
            {
                var p = new Vector3(); p[(a + 1) % 3] = s1 * 0.5f; p[(a + 2) % 3] = s2 * 0.5f; var q = p; p[a] = -0.5f; q[a] = 0.5f;
                idx.Add(v.Count); v.Add(p); idx.Add(v.Count); v.Add(q);
            }
            m_MechBoxLines = new Mesh { name = "Mech box edges" }; m_MechBoxLines.SetVertices(v); var cols = new Color[v.Count]; for (int i = 0; i < cols.Length; i++) cols[i] = new Color(1, 1, 1, 0.5f);
            m_MechBoxLines.colors = cols; m_MechBoxLines.SetIndices(idx, MeshTopology.Lines, 0);
        }

        static Mesh MechIcoSphere(int sub)
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var v = new List<Vector3> { new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0), new Vector3(0, -1, t), new Vector3(0, 1, t),
                                         new Vector3(0, -1, -t), new Vector3(0, 1, -t), new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1) };
            var f = new List<int> { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
            for (int s = 0; s < sub; s++)
            {
                var mid = new Dictionary<long, int>(); var nf = new List<int>();
                int Mid(int a, int b) { long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a; if (mid.TryGetValue(key, out int m)) return m; v.Add((v[a] + v[b]) * 0.5f); return mid[key] = v.Count - 1; }
                for (int i = 0; i < f.Count; i += 3) { int a = f[i], b = f[i + 1], c = f[i + 2], ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a); nf.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca }); }
                f = nf;
            }
            for (int i = 0; i < v.Count; i++) v[i] = v[i].normalized;
            var m = new Mesh { name = "Mech sphere" }; m.SetVertices(v); m.SetNormals(v); m.SetTriangles(f, 0); m.RecalculateBounds(); return m;
        }

        void MechPlaceBox()
        {
            var head = CellHead; Vector3 eye = head != null ? head.position : new Vector3(0, 1.5f, 0);
            var f = head != null ? Vector3.ProjectOnPlane(head.forward, Vector3.up) : Vector3.forward; f = f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
            m_MechBoxPos = eye + f * 0.85f + Vector3.down * 0.12f; m_MechBoxRot = Quaternion.LookRotation(f, Vector3.up);
        }

        public void MechResetBox() { if (m_Mech == null && m_Phys == null) return; MechPlaceBox(); m_MechUser = Quaternion.identity; if (m_Mech != null) m_MechViewNm = m_Mech.BoxNm; if (m_Phys != null) m_Phys.Zoom = 1f; if (m_MechUi != null) MechLayoutUi(); if (m_Phys != null) PhysRelayout(); }

        // ---- the texts beside the box (world-fixed, large, ASCII) -----------------------------------------------------------
        void MechBuildUi()
        {
            if (m_MechUi != null) Destroy(m_MechUi.gameObject);
            m_MechUi = new GameObject("Mechanism texts").transform;
            m_MechTitle = CellText(m_MechUi, Vector3.zero, 0.018f, TextAlignmentOptions.Center, new Vector2(0.9f, 0.08f)); m_MechTitle.textWrappingMode = TextWrappingModes.Normal;
            m_MechSide = CellText(m_MechUi, Vector3.zero, 0.015f, TextAlignmentOptions.TopRight, new Vector2(0.4f, 0.8f));   // 40 cm wide so it stays in view (v0252a picture) m_MechSide.textWrappingMode = TextWrappingModes.Normal;   // owner: larger text (alpha1 test; v0251c picture)
            m_MechEvents = CellText(m_MechUi, Vector3.zero, 0.016f, TextAlignmentOptions.Top, new Vector2(1.0f, 0.14f)); m_MechEvents.textWrappingMode = TextWrappingModes.Normal;
            m_MechScale = CellText(m_MechUi, Vector3.zero, 0.012f, TextAlignmentOptions.Left, new Vector2(0.4f, 0.03f));
            m_MechHover = CellText(m_MechUi, Vector3.zero, 0.011f, TextAlignmentOptions.Left, new Vector2(0.3f, 0.06f)); m_MechHover.textWrappingMode = TextWrappingModes.Normal;
            m_MechNetTitle = CellText(m_MechUi, Vector3.zero, 0.0105f, TextAlignmentOptions.Top, new Vector2(MechNetSize, 0.07f)); m_MechNetTitle.textWrappingMode = TextWrappingModes.Normal;
            MechLayoutUi();
        }

        void MechLayoutUi()
        {
            var r = m_MechBoxRot; float H = CellHalf;
            void At(TextMeshPro t, Vector3 local) { t.transform.SetPositionAndRotation(m_MechBoxPos + r * local, r); }
            At(m_MechTitle, new Vector3(0, H + 0.06f, -H)); At(m_MechSide, new Vector3(-H - 0.23f, 0.06f, -H)); At(m_MechEvents, new Vector3(0, -H - 0.075f, -H));
            At(m_MechScale, new Vector3(-H + 0.15f, -H - 0.018f, -H)); At(m_MechNetTitle, new Vector3(H + 0.06f + MechNetSize / 2f, MechNetSize / 2f + 0.06f, -H));
            m_MechNetTitle.text = "<b>THE PATHWAY</b>\n<size=80%>" + MechShort(m_MechPw?.Layout ?? "", 90) + "</size>";
        }

        string MechSideText()
        {
            var p = m_MechPw; var s = m_Mech; if (p == null || s == null) return "";
            var sb = new StringBuilder();
            if (m_MechSelInfo != null) { sb.Append(m_MechSelInfo); sb.Append("\n\n<alpha=#AA>trigger elsewhere: back to the pathway<alpha=#FF>"); return sb.ToString(); }
            sb.Append("<b>WHERE</b>  ");
            if (p.Where != null) { sb.Append(p.Where.Organ != null ? p.Where.Organ + ", " + p.Where.TissueName + ", " + p.Where.Cell : p.Where.TissueName); if (!string.IsNullOrEmpty(p.Where.ShownIn)) sb.Append(" (shown in a " + p.Where.ShownIn + ")"); }
            sb.Append("\n<size=80%><alpha=#BB>" + MechShort(p.Where?.Basis, 150) + "<alpha=#FF></size>\n");
            if (s.Windowed) sb.Append("<b>STEP</b>  reactions " + (s.WindowStart + 1) + "-" + s.WindowEnd + " of " + p.Rx.Length + " (a window at a time: the frame budget)\n");
            var tp = s.Tpl ?? p.Tpl;
            sb.Append("<b>IN THE BOX</b>  " + (tp.Membrane != null ? tp.SideA + " (top), " + tp.Membrane + ", " + tp.SideB + " (bottom)" : tp.Main ?? "cytosol") + "\n");
            if (m_MechTplLabel != null) sb.Append("<size=80%><alpha=#BB>" + MechShort(m_MechTplLabel, 160) + "<alpha=#FF></size>\n");
            sb.Append("<b>SHOWN</b>  proteins: real structures (" + p.CovExp + " experimental, " + p.CovPred + " PREDICTED" + (p.CovCl > 0 ? ", " + p.CovCl + " complexes as their parts side by side" : "") + (p.CovPh > 0 ? ", " + p.CovPh + " PLACEHOLDER" : "") + "); molecules: 3D models (" + p.CovSmall3d + " of " + p.CovSmall + ")\n");
            sb.Append("<size=80%><alpha=#BB>SIMULATED: places, copy numbers, crowding (faint shells). Water and protons not drawn. Rate: kcat " + s.Pack.KcatDefault.ToString("0") + "/s for every enzyme (median of about 1,900 enzymes, Bar-Even 2011).<alpha=#FF></size>\n");
            if (s.HasSites) sb.Append("<size=80%><alpha=#BB>Steps without an enzyme (binding, transport) run at an illustrative pace, about one every 3 s: Reactome gives no rate for them.<alpha=#FF></size>\n");
            if (!string.IsNullOrEmpty(s.NotShown)) sb.Append("<size=80%>" + MechShort(s.NotShown, 160) + "</size>\n");
            sb.Append("\n<b>TIME</b>  " + (s.Reactions ? "REACTIONS: 100 ms of real time per second; drift slowed for the eye" : "DIFFUSION: 1 us of real time per second, real diffusion speed") + (s.Rate != 1f ? "  x" + s.Rate.ToString("0.##") : "") + "\n");
            sb.Append(s.Turnovers + " turnovers in " + (s.SimSeconds < 1e-3f ? (s.SimSeconds * 1e6f).ToString("0") + " us" : s.SimSeconds < 1f ? (s.SimSeconds * 1e3f).ToString("0") + " ms" : s.SimSeconds.ToString("0.0") + " s") + " of simulated time\n");
            sb.Append("\n<size=85%>" + MechShort(p.Summary, 220) + "</size>\n<size=75%><alpha=#99>" + p.Src + "<alpha=#FF></size>");
            return sb.ToString();
        }

        void MechSelect(MechScene.Item it)
        {
            m_MechSel = it; if (m_MechSelMesh != null) { Destroy(m_MechSelMesh); m_MechSelMesh = null; }
            if (it == null) { m_MechSelInfo = null; return; }
            var k = it.K; var sb = new StringBuilder();
            MechPack.Species sp = null; m_Mech.Pack.Sp.TryGetValue(k.Sp, out sp);
            sb.Append("<b>" + MechShort(k.Name, 60) + "</b>\n");
            if (sp != null && !string.IsNullOrEmpty(sp.Full) && sp.Full != k.Name) sb.Append(MechShort(sp.Full, 80) + "\n");
            if (sp != null && sp.Genes.Length > 0) sb.Append("genes: " + string.Join(", ", sp.Genes) + (sp.Set ? "  (one of a set; this one shown)" : "") + "\n");
            if (sp != null && sp.Missing.Length > 0) sb.Append("<size=80%>not in the structure: " + string.Join(", ", sp.Missing) + "</size>\n");
            sb.Append("<size=85%>" + (k.Lab ?? "") + "\n" + MechShort(k.Src, 200) + "</size>\n");
            if (sp != null) sb.Append("compartment: " + sp.Comp + "\n");
            if (m_MechShapes.All.TryGetValue(k.Key ?? "", out var inf) && inf.Ext > 0) sb.Append("size: " + inf.Ext.ToString(inf.Ext < 2 ? "0.0" : "0") + " nm across" + (inf.Atoms > 0 ? ", " + inf.Atoms.ToString("N0") + " atoms" : "") + "\n");
            // What it does here.
            int n = 0;
            foreach (int r in m_MechPw.Rx)
                if (m_Mech.Pack.Rx.TryGetValue(r, out var rx) && (Array.IndexOf(rx.Cat, k.Sp) >= 0 || Array.IndexOf(rx.In, k.Sp) >= 0 || Array.IndexOf(rx.Out, k.Sp) >= 0))
                { if (n++ < 4) sb.Append("<size=80%>- " + MechShort(rx.Name, 90) + "</size>\n"); }
            if (n > 4) sb.Append("<size=80%>... and " + (n - 4) + " more reactions</size>\n");
            m_MechSelInfo = sb.ToString();
            if (k.Protein && !k.Placeholder) StartCoroutine(MechLoadAtoms(it));
            else if (k.Molecule && !k.Placeholder && m_MechShapes.All.TryGetValue(k.Key, out var mi) && m_MechShapeToc.TryGetValue(mi.Bucket, out var toc) && toc.TryGetValue(k.Key, out var at))
                m_MechSelMesh = MechShapes.BallStick(MechShapes.Mol(m_MechShapeBin[mi.Bucket], at.off), false, k.Key + " (all atoms)");
        }

        IEnumerator MechLoadAtoms(MechScene.Item it)
        {
            if (!m_MechShapes.All.TryGetValue(it.K.Key, out var inf)) yield break;
            if (!m_MechAtomBin.ContainsKey(inf.Bucket))
            {
                using (var r = UnityWebRequest.Get(MechUri(MechShapes.AtomFile(inf.Bucket))))
                {
                    yield return r.SendWebRequest();
                    if (r.result != UnityWebRequest.Result.Success) { Debug.LogWarning("[Mech] atoms bucket: " + r.error); yield break; }
                    m_MechAtomBin[inf.Bucket] = r.downloadHandler.data; m_MechAtomToc[inf.Bucket] = MechShapes.Toc(m_MechAtomBin[inf.Bucket]);
                }
            }
            if (m_MechSel != it || !m_MechAtomToc[inf.Bucket].TryGetValue(it.K.Key, out var at)) yield break;
            m_MechSelMesh = MechShapes.AtomBalls(MechShapes.AtomsOf(m_MechAtomBin[inf.Bucket], at.off), it.K.Key + " atoms");
        }

        // ---- the pathway network beside the box (Reactome's own diagram layout where there is one) --------------------------
        void MechBuildNetwork()
        {
            m_MechNetNodes.Clear(); m_MechNetRx.Clear(); var p = m_MechPw;
            var v = new List<Vector3>(); var c = new List<Color>(); var idx = new List<int>();
            var nodeAt = new Dictionary<int, Vector3>();
            foreach (var n in p.NetN) { var q = new Vector3(n.P.x, n.P.y, 0f) * MechNetSize; nodeAt[n.Node] = q; m_MechNetNodes.Add((n.Node, q, n.Sp)); }
            foreach (var kv in p.NetR) m_MechNetRx[kv.Key] = new Vector3(kv.Value.x, kv.Value.y, 0f) * MechNetSize;
            foreach (var e in p.NetE)
            {
                if (!m_MechNetRx.TryGetValue(e.Rx, out var a) || !nodeAt.TryGetValue(e.Node, out var b)) continue;
                var col = e.Role == "cat" ? new Color(0.35f, 0.88f, 1f, 0.6f) : e.Role == "inh" ? new Color(1f, 0.5f, 0.45f, 0.6f) : new Color(1f, 1f, 1f, 0.45f);
                idx.Add(v.Count); v.Add(b); c.Add(col); idx.Add(v.Count); v.Add(a); c.Add(col);
            }
            m_MechNetEdges = new Mesh { name = "Mech network edges", indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m_MechNetEdges.SetVertices(v); m_MechNetEdges.SetColors(c); m_MechNetEdges.SetIndices(idx, MeshTopology.Lines, 0); m_MechNetEdges.RecalculateBounds();
        }

        Matrix4x4 MechNetMatrix => Matrix4x4.TRS(m_MechBoxPos + m_MechBoxRot * new Vector3(CellHalf + 0.06f + MechNetSize / 2f, 0f, -CellHalf), m_MechBoxRot, Vector3.one);

        // ---- per frame ---------------------------------------------------------------------------------------------------------
        void MechFrame(float dt)
        {
            if (m_Phys != null) { PhysFrame(dt); return; }
            if (m_Mech == null) return;
            m_MechFramed = Time.frameCount;
            m_Mech.Tick(Mathf.Min(dt, 0.05f));
            float k = 2f * CellHalf / m_MechViewNm;                                         // room metres per nm
            var level = Matrix4x4.TRS(m_MechBoxPos, m_MechBoxRot * m_MechUser, Vector3.one * k);
            var boxOnly = Matrix4x4.TRS(m_MechBoxPos, m_MechBoxRot, Vector3.one * (2 * CellHalf));
            Shader.SetGlobalMatrix("_CellBoxW2L", boxOnly.inverse);
            Shader.SetGlobalVector("_CellRegion", new Vector4(0f, 0f, 0f, 0f));
            Shader.SetGlobalVector("_CellCut", new Vector4(0, 0, 0, 1)); Shader.SetGlobalVector("_CellMito", new Vector4(0, 0, 0, 1));
            var bounds = new Bounds(m_MechBoxPos, Vector3.one * 3f);
            int draws = 0, tris = 0;
            // Hard frame budget (72 FPS): at most MechTriBudget triangles of molecules and proteins; if a busy moment would pass it,
            // the cofactors' copies are drawn fewer first, then the others (said on the title line). Proteins are never dropped.
            int want = 0; foreach (var kind in m_Mech.Kinds) if (kind.Mesh != null) want += (int)(kind.Mesh.GetIndexCount(0) / 3) * m_Mech.CountLive(kind);
            float thin = want > MechTriBudget ? (float)MechTriBudget / want : 1f; m_MechThinned = thin < 1f;
            foreach (var kind in m_Mech.Kinds)
            {
                if (kind.Mesh == null) continue;
                int n = 0, maxN = kind.Enzyme || kind.Crowd ? int.MaxValue : kind.Protein ? (thin < 1f ? 1 : int.MaxValue) : Mathf.Max(1, Mathf.FloorToInt(m_Mech.CountLive(kind) * (kind.Currency ? thin * thin : thin)));   // enzymes always; protein participants down to one copy
                foreach (var it in kind.Items)
                {
                    if (it.Hidden || (it == m_MechSel && m_MechSelMesh != null)) continue;
                    if (n >= maxN) break;
                    if (n == m_MechScratch.Length) { MechSubmit(kind, level, bounds, n); draws++; n = 0; }
                    m_MechScratch[n++] = Matrix4x4.TRS(it.P, it.Q, Vector3.one * (kind.Placeholder ? kind.RadiusNm : kind.Crowd ? kind.RadiusNm : 1f));
                }
                if (n > 0) { MechSubmit(kind, level, bounds, n); draws++; tris += (int)(kind.Mesh.GetIndexCount(0) / 3) * n; }
            }
            if (m_MechSel != null && m_MechSelMesh != null && !m_MechSel.Hidden)
            {
                var mpb = new MaterialPropertyBlock(); mpb.SetMatrix(CellMId, level); mpb.SetColor(CellColorId, Color.white); mpb.SetVector(CellFlagsId, new Vector4(0, 0, 0, 1)); mpb.SetVector(CellFlags2Id, Vector4.zero); mpb.SetFloat(CellGlowId, 0f);
                m_MechScratch[0] = Matrix4x4.TRS(m_MechSel.P, m_MechSel.Q, Vector3.one);
                CellSubmit(new RenderParams(m_MechSurf) { matProps = mpb, worldBounds = bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, m_MechSelMesh, m_MechScratch, 1);
                draws++; tris += (int)(m_MechSelMesh.GetIndexCount(0) / 3);
            }
            // The box edges and the membrane plane's outline.
            {
                var mpb = new MaterialPropertyBlock(); mpb.SetMatrix(CellMId, Matrix4x4.identity); mpb.SetColor(CellColorId, Color.white); mpb.SetVector(CellFlagsId, new Vector4(0, 0, 0, 1)); mpb.SetVector(CellFlags2Id, new Vector4(1, 0, 1, 0));
                Graphics.RenderMesh(new RenderParams(m_MechLines) { matProps = mpb, worldBounds = bounds, layer = gameObject.layer }, m_MechBoxLines, 0, boxOnly); draws++;
                if (m_MechTpl != null)
                {
                    foreach (var part in m_MechTpl)
                    {
                        var mp3 = new MaterialPropertyBlock(); mp3.SetMatrix(CellMId, level); mp3.SetColor(CellColorId, part.col); mp3.SetVector(CellFlagsId, Vector4.zero); mp3.SetVector(CellFlags2Id, Vector4.zero); mp3.SetFloat(CellGlowId, 0f);
                        m_MechScratch[0] = Matrix4x4.identity; CellSubmit(new RenderParams(part.fade ? m_MechShell : m_MechSurf) { matProps = mp3, worldBounds = bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, part.mesh, m_MechScratch, 1);
                        draws++; tris += (int)(part.mesh.GetIndexCount(0) / 3);
                    }
                }
                else if (m_Mech.HasMembrane)
                {
                    var slab = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(m_Mech.BoxNm * 1.5f, MechScene.BilayerNm, m_Mech.BoxNm * 1.5f));
                    var mp2 = new MaterialPropertyBlock(); mp2.SetMatrix(CellMId, level); mp2.SetColor(CellColorId, new Color(0.95f, 0.78f, 0.55f, 0.32f)); mp2.SetVector(CellFlagsId, Vector4.zero); mp2.SetVector(CellFlags2Id, Vector4.zero); mp2.SetFloat(CellGlowId, 0f);
                    m_MechScratch[0] = slab; CellSubmit(new RenderParams(m_MechShell) { matProps = mp2, worldBounds = bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, HoloFactory.Cube, m_MechScratch, 1); draws++;
                }
            }
            MechDrawNetwork(ref draws, ref tris);
            m_MechLastTris = tris; m_MechLastDraws = draws;
            // Texts.
            if (m_MechUi != null)
            {
                m_MechTitle.text = "<b>" + MechShort(m_MechPw.Name, 70) + "</b>" + (CellPerfShown ? "\n<size=65%>" + Mathf.RoundToInt(1f / Mathf.Max(1e-3f, Time.smoothDeltaTime)) + " FPS   " + draws + " draws   " + (tris / 1000) + "k triangles" + (m_MechThinned ? "   (fewer molecule copies drawn: frame budget)" : "") + "</size>" : "");
                m_MechSide.text = MechSideText();
                var sb = new StringBuilder();
                for (int i = Mathf.Max(0, m_Mech.Events.Count - 3); i < m_Mech.Events.Count; i++) { var ev = m_Mech.Events[i]; sb.Append("<alpha=#" + ((int)Mathf.Lerp(255, 90, ev.Age / 3.5f)).ToString("X2") + ">" + MechShort(ev.Text, 110) + "\n"); }
                if (m_Mech.Events.Count == 0) sb.Append(m_Mech.Reactions ? "<alpha=#AA>waiting for an enzyme to turn over (by chance, at kcat)" : "<alpha=#AA>DIFFUSION: at 1 us per second a turnover takes about a day to see - switch REACTIONS on");
                m_MechEvents.text = sb.ToString();
                float bar = MechNiceBar(m_MechViewNm * 0.25f); m_MechScale.text = "|---| " + (bar >= 1f ? bar.ToString("0") : bar.ToString("0.0")) + " nm    box edge " + m_MechViewNm.ToString("0") + " nm  (x" + (k * 1e9f).ToString("N0") + ")";
                m_MechHover.gameObject.SetActive(m_MechHoverFrame >= m_Frame - 1);
                if (m_MechHover.gameObject.activeSelf) m_MechHover.transform.SetPositionAndRotation(m_MechHoverAt + m_MechBoxRot * new Vector3(0.02f, 0.02f, -0.01f), m_MechBoxRot);
            }
        }

        static float MechNiceBar(float x) { float p = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(Mathf.Max(1e-3f, x)))); float m = x / p; return (m >= 5 ? 5 : m >= 2 ? 2 : 1) * p; }

        void MechSubmit(MechScene.Kind kind, Matrix4x4 level, Bounds bounds, int n)
        {
            var mpb = new MaterialPropertyBlock(); mpb.SetMatrix(CellMId, level);
            var col = kind.Colour; if (kind.Placeholder) col.a = kind.Crowd ? 0.22f : 0.35f;   // placeholders and crowding: faint fresnel shells, never solid objects
            mpb.SetColor(CellColorId, col); mpb.SetVector(CellFlagsId, new Vector4(0, 0, 0, kind.Molecule && !kind.Placeholder ? 1 : 0));
            mpb.SetVector(CellFlags2Id, new Vector4(0, 0, 0, kind.Placeholder ? 1 : 0)); mpb.SetFloat(CellGlowId, kind.Glow * 0.8f);
            mpb.SetColor(CellEmisId, kind.Currency ? new Color(0, 0, 0, 1) : new Color(0.03f, 0.03f, 0.03f, 1));
            var mat = kind.Placeholder ? m_MechShell : m_MechSurf;
            CellSubmit(new RenderParams(mat) { matProps = mpb, worldBounds = bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, kind.Mesh, m_MechScratch, n);
        }

        void MechDrawNetwork(ref int drawsOut, ref int trisOut)
        {
            int draws = 0, tris = 0;
            if (m_MechNetEdges == null) return;
            var M = MechNetMatrix; var bounds = new Bounds(M.MultiplyPoint3x4(Vector3.zero), Vector3.one * 2f);
            var mpb = new MaterialPropertyBlock(); mpb.SetMatrix(CellMId, Matrix4x4.identity); mpb.SetColor(CellColorId, Color.white); mpb.SetVector(CellFlagsId, new Vector4(0, 0, 0, 1)); mpb.SetVector(CellFlags2Id, new Vector4(1, 0, 1, 0));
            Graphics.RenderMesh(new RenderParams(m_MechLines) { matProps = mpb, worldBounds = bounds, layer = gameObject.layer }, m_MechNetEdges, 0, M); draws++;
            // Nodes: molecules (white; cofactors grey), the reactions as small cyan points; what just reacted glows.
            void Nodes(Color col, float r, Func<int, bool> which, bool rx)
            {
                int n = 0; var src = rx ? null : m_MechNetNodes;
                if (rx) { foreach (var kv in m_MechNetRx) if (which(kv.Key) && n < m_MechScratch.Length) m_MechScratch[n++] = M * Matrix4x4.TRS(kv.Value, Quaternion.identity, Vector3.one * r); }
                else foreach (var nd in m_MechNetNodes) if (which(nd.sp) && n < m_MechScratch.Length) m_MechScratch[n++] = M * Matrix4x4.TRS(nd.p, Quaternion.identity, Vector3.one * r);
                if (n == 0) return;
                var mp = new MaterialPropertyBlock(); mp.SetMatrix(CellMId, Matrix4x4.identity); mp.SetColor(CellColorId, col); mp.SetVector(CellFlagsId, Vector4.zero); mp.SetVector(CellFlags2Id, new Vector4(0, 0, 1, 0)); mp.SetFloat(CellGlowId, 0f);
                CellSubmit(new RenderParams(m_MechNetMat) { matProps = mp, worldBounds = bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, m_MechSphere, m_MechScratch, n);
                draws++; tris += 80 * n;
            }
            bool Cur(int sp) => m_Mech.Pack.Sp.TryGetValue(sp, out var s) && (s.Cur || s.Kind != "small");
            var live = new HashSet<int>(); foreach (var ev in m_Mech.Events) if (ev.Age < 1.5f) live.Add(ev.Rx.Id);
            Nodes(new Color(0.92f, 0.94f, 0.96f), 0.0045f, sp => !Cur(sp), false);
            Nodes(new Color(0.5f, 0.52f, 0.55f), 0.003f, sp => Cur(sp), false);
            var win = new HashSet<int>(m_Mech.WindowRx);
            Nodes(new Color(0.21f, 0.88f, 1f), 0.0028f, r => !live.Contains(r) && win.Contains(r), true);
            Nodes(new Color(0.35f, 0.42f, 0.48f), 0.0018f, r => !live.Contains(r) && !win.Contains(r), true);
            Nodes(new Color(1f, 1f, 1f), 0.007f, r => live.Contains(r), true);
            drawsOut += draws; trisOut += tris;
        }

        // ---- input (the films' controls: left grip moves the box, right grip turns the model, right stick zooms) -------------
        void MechInput(float dt)
        {
            var hands = Hands;
            UpdateTouch();
            MechHand(m_LeftCtl, m_MechGrabL, hands.Left, hands.LeftAim, hands.LeftAnchor, hands.LeftTriggerPressed, hands.LeftGripPressed);
            MechHand(m_RightCtl, m_MechGrabR, hands.Right, hands.RightAim, hands.RightAnchor, hands.RightTriggerPressed, hands.RightGripPressed);
            var hover = m_RightCtl.Hover ?? m_LeftCtl.Hover;
            if (m_Menu != null) m_Menu.SetHover(hover);
            if (m_HandMenu != null) m_HandMenu.SetHover(hover);
            if (m_Watch != null) m_Watch.SetHover(hover);
            if (m_Phys != null)
            {
                float zy = Stick(hands.Right.Stick.y);
                if (zy != 0f && !m_MechGrabR.Active) m_Phys.Zoom = Mathf.Clamp(m_Phys.Zoom * Mathf.Exp(zy * dt * 1.6f), 0.4f, 4f);
                if (hands.LeftPrimaryPressed) { m_Phys.Playing = !m_Phys.Playing; StepFeedback(0); }
                return;
            }
            if (m_Mech == null) return;
            float ry = Stick(hands.Right.Stick.y);
            if (ry != 0f && !m_MechGrabR.Active) m_MechViewNm = Mathf.Clamp(m_MechViewNm * Mathf.Exp(-ry * dt * 1.6f), 4f, m_Mech.BoxNm);   // zoom into the box (true size kept: the edge says what it is)
            float lx = Stick(hands.Left.Stick.x), ly = Stick(hands.Left.Stick.y);
            if ((lx != 0f || ly != 0f) && !m_MechGrabL.Active) m_MechUser = Quaternion.AngleAxis(lx * dt * 80f, Vector3.up) * Quaternion.AngleAxis(ly * dt * 80f, Vector3.right) * m_MechUser;
            if (hands.LeftPrimaryPressed) { m_Mech.Reactions = !m_Mech.Reactions; StepFeedback(0); }
        }

        float MechBoxRay(Ray ray)
        {
            Vector3 o = Quaternion.Inverse(m_MechBoxRot) * (ray.origin - m_MechBoxPos), d = Quaternion.Inverse(m_MechBoxRot) * ray.direction;
            float tmin = 0f, tmax = 100f;
            for (int k = 0; k < 3; k++)
            {
                if (Mathf.Abs(d[k]) < 1e-6f) { if (Mathf.Abs(o[k]) > CellHalf) return float.MaxValue; continue; }
                float t0 = (-CellHalf - o[k]) / d[k], t1 = (CellHalf - o[k]) / d[k];
                if (t0 > t1) { var tt = t0; t0 = t1; t1 = tt; }
                tmin = Mathf.Max(tmin, t0); tmax = Mathf.Min(tmax, t1);
                if (tmin > tmax) return float.MaxValue;
            }
            return tmin;
        }

        /// <summary>The ray in the scene's own frame (nm), and the protein or molecule it meets.</summary>
        MechScene.Item MechTargetAt(Ray ray)
        {
            if (m_Mech == null) return null;
            float k = 2f * CellHalf / m_MechViewNm; var inv = Matrix4x4.TRS(m_MechBoxPos, m_MechBoxRot * m_MechUser, Vector3.one * k).inverse;
            var o = inv.MultiplyPoint3x4(ray.origin); var d = inv.MultiplyVector(ray.direction).normalized;
            return m_Mech.Pick(new Ray(o, d), 0.012f / k);
        }

        void MechHand(HandCtl h, CellGrab g, XrHands.HandState state, Transform aim, Transform grip, bool triggerPressed, bool gripPressed)
        {
            if (h.Ray == null) h.Ray = MakeRay(h.Left ? "Left cube ray" : "Right cube ray");
            if (!(state.Tracked && aim != null)) { h.Mode = Hold.None; g.Active = false; h.Ray.enabled = false; h.Hover = null; return; }
            var ray = new Ray(aim.position, aim.forward);
            AnatomyCubeMenu.Button button = null; float menuDist = float.MaxValue; bool onPanel = false; AnatomyCubeMenu hitMenu = null;
            if (m_Menu != null && m_Menu.Raycast(ray, out button, out float md, out onPanel)) { menuDist = md; if (onPanel) hitMenu = m_Menu; }
            if (!h.Left && HandMenuShown && m_HandMenu.Raycast(ray, out var hb, out float hd, out bool onHand) && onHand && (!onPanel || hd < menuDist)) { button = hb; menuDist = hd; onPanel = true; hitMenu = m_HandMenu; }
            if (!h.Left && m_Watch != null && m_Watch.gameObject.activeSelf && m_Watch.Raycast(ray, out var wb, out float wd, out bool onWatch) && onWatch && (!onPanel || wd < menuDist)) { button = wb; menuDist = wd; onPanel = true; hitMenu = m_Watch; }
            if (!onPanel) button = null;
            float boxDist = MechBoxRay(ray);
            if (h.Mode == Hold.Slider)
            {
                if (!state.TriggerHeld || h.Held == null) { h.Mode = Hold.None; h.Held = null; }
                else h.Held.Set?.Invoke((h.HeldMenu ?? m_HandMenu).SliderFraction(ray, h.Held));
            }
            else if (g.Active)
            {
                bool held = g.Turn ? state.GripHeld : (h.ByGrip ? state.GripHeld : state.TriggerHeld);
                if (!held || grip == null) { g.Active = false; h.Mode = Hold.None; }
                else if (g.Turn) { var dq = grip.rotation * Quaternion.Inverse(g.Q0); m_MechUser = Quaternion.Inverse(m_MechBoxRot) * dq * m_MechBoxRot * g.User0; }
                else
                {
                    float dy = 0f; if (!float.IsNaN(g.Yaw0) && CellYaw(grip, out float yaw)) dy = Mathf.DeltaAngle(g.Yaw0, yaw);
                    var q = Quaternion.AngleAxis(dy, Vector3.up); m_MechBoxPos = grip.position + q * g.Off; m_MechBoxRot = q * g.Rot0; if (m_MechUi != null) MechLayoutUi(); if (m_Phys != null) PhysRelayout();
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
                    else if (!onPanel && m_Mech != null)
                    {
                        var t = MechTargetAt(ray);
                        if (t != null) { MechSelect(t); UiFeedback(true, ray.GetPoint(Mathf.Min(boxDist, 2f)), h); Hands.Impulse(h.Left ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand, 0.25f, 0.025f); }
                        else if (m_MechSel != null) MechSelect(null);
                    }
                }
                if (h.Mode == Hold.None && !g.Active && gripPressed && grip != null && !onPanel)
                {
                    h.ByGrip = true; h.Mode = Hold.Viewer;
                    if (h.Left) { g.Active = true; g.Turn = false; g.Off = m_MechBoxPos - grip.position; g.Rot0 = m_MechBoxRot; if (!CellYaw(grip, out g.Yaw0)) g.Yaw0 = float.NaN; }
                    else { g.Active = true; g.Turn = true; g.Q0 = grip.rotation; g.User0 = m_MechUser; }
                    UiFeedback(true, m_MechBoxPos, h);
                }
            }
            // Hover: the name of what is under the ray, a soft tick when it changes.
            if (!onPanel && !g.Active && h.Mode == Hold.None && m_Mech != null && m_MechHover != null)
            {
                var t = MechTargetAt(ray);
                if (t != null)
                {
                    float k = 2f * CellHalf / m_MechViewNm; m_MechHoverAt = Matrix4x4.TRS(m_MechBoxPos, m_MechBoxRot * m_MechUser, Vector3.one * k).MultiplyPoint3x4(t.P); m_MechHoverFrame = m_Frame;
                    m_MechHover.text = "<b>" + MechShort(t.K.Name, 40) + "</b>" + (t.K.Placeholder ? "  (PLACEHOLDER)" : t.K.Lab != null && t.K.Lab.StartsWith("PREDICTED") ? "  (PREDICTED)" : "");
                }
            }
            float end = onPanel ? menuDist : boxDist < float.MaxValue ? Mathf.Max(boxDist, 0.05f) + CellHalf : 1.2f;
            Color c = g.Active ? new Color(.3f, .9f, 1f, 1f) : onPanel ? new Color(1f, 1f, 1f, .9f) : boxDist < float.MaxValue ? new Color(.3f, .9f, 1f, .7f) : new Color(.5f, .9f, 1f, .35f);
            h.Ray.enabled = true; h.Ray.SetPosition(0, ray.origin); h.Ray.SetPosition(1, ray.GetPoint(Mathf.Min(end, 2.5f)));
            h.Ray.startColor = c; h.Ray.endColor = new Color(c.r, c.g, c.b, c.a * 0.4f);
            var hoverNow = onPanel ? button : null;
            if (hoverNow != null && hoverNow != h.Hover && (hoverNow.Click != null || hoverNow.Kind == AnatomyCubeMenu.Kind.Slider)) UiFeedback(false, ray.GetPoint(menuDist), h);
            h.Hover = hoverNow; h.HoverMenu = onPanel ? hitMenu : null;
            UpdateTooltip(h, ray, menuDist);
        }
    }
}
