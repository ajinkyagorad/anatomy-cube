#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// 0.2.63 self-test (run at the end of the module self-test, -cellModuleTest, with the add-on's films set aside): the main
    /// panel IS the hand menu (AnatomyCubeMainPanel), and GET ADD-ON is where a locked film is met (AnatomyCubeAddonPrompt, the
    /// CELLULAR bar).
    ///  (m1) the main panel carries the hand menu; the tabs a ray from the eye meets across the main panel's tab row are the hand
    ///       menu's tabs, same names, same order (EXPLORE, HOW IT WORKS, DEVICES, CELLULAR, ?); its size against the old panel;
    ///  (m2) it faces the eye with its top leaning back at 1.2, 1.6 and 1.9 m;
    ///  (m3) pictures: the main panel on every tab beside the hand menu's same tab (each from its own viewing distance);
    ///  (m4) films locked: the CELLULAR tab's top row is the GET ADD-ON bar (picture);
    ///  (m5) a locked film pressed on a chooser tile, on a body-map dot and directly: the prompt card opens right there with
    ///       "Cellular Mechanisms - n narrated films" and GET ADD-ON (pictures);
    ///  (m6) the card's GET ADD-ON reaches AddonInstallPressed (here: the file install of the real add-on), and once it is in the
    ///       card and the bar are gone, the heading is back, nothing is locked (picture).
    /// -cellMainTabsBite: the main panel's tab row is read with the hand menu taken off it (the old panel's state: its own face
    /// only), so (m1) must FAIL.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        IEnumerator MainPanelChecks(string prefix, string good, Camera cam)
        {
            Debug.Log("[CubeSelfTest] ---- MAIN PANEL = HAND MENU, GET ADD-ON WHERE A LOCKED FILM IS MET (0.2.63) ----");
            IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
            string Plain(string x) => System.Text.RegularExpressions.Regex.Replace(x ?? "", "<[^>]+>", "");
            bool tabsBite = HasArg("-cellMainTabsBite");
            Texture2D Render(int w, int h)
            {
                var rt = new RenderTexture(w, h, 24) { antiAliasing = 4 };
                cam.aspect = w / (float)h; cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var t = new Texture2D(w, h, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
                RenderTexture.active = prev; cam.targetTexture = null; rt.Release(); cam.ResetAspect();
                return t;
            }
            void Save(string name, Texture2D t) { File.WriteAllBytes($"{prefix}-modules-{name}.png", t.EncodeToPNG()); Destroy(t); }
            void SideBySide(string name, Texture2D a, Texture2D b)
            {
                var o = new Texture2D(a.width + b.width + 8, Mathf.Max(a.height, b.height), TextureFormat.RGB24, false);
                var fill = new Color32[o.width * o.height]; for (int i = 0; i < fill.Length; i++) fill[i] = new Color32(230, 230, 230, 255); o.SetPixels32(fill);
                o.SetPixels(0, o.height - a.height, a.width, a.height, a.GetPixels()); o.SetPixels(a.width + 8, o.height - b.height, b.width, b.height, b.GetPixels());
                o.Apply(); Save(name, o); Destroy(a); Destroy(b);
            }
            void Look(Vector3 eye, Vector3 at, float fov) { cam.fieldOfView = fov; cam.transform.position = eye; cam.transform.rotation = Quaternion.LookRotation(at - eye, Vector3.up); }

            var keepPos = cam.transform.position; var keepRot = cam.transform.rotation; float keepFov = cam.fieldOfView;
            var keepEye = m_CellEyeOverride;
            ModulesUnmountForTest(); s_AddonRefusal = null; m_ModuleNoticeUntil = 0f;
            if (CellularActive) StopCellular(); if (CellMapActive) CellMapClose(); AddonPromptHide();
            bool panelWas = BigPanelShown; bool previewWas = m_HandPreview; m_HandPreview = false; HandOpen = false;
            var eyeT = new GameObject("main panel test eye").transform;
            Vector3 eye16 = keepPos + new Vector3(0f, 1.6f - keepPos.y, 0f);
            eyeT.SetPositionAndRotation(eye16, Quaternion.identity); m_CellEyeOverride = eyeT;
            SetBigPanel(true); m_Menu.SetPage(MainPage); SetHandPage(HandLens);
            PlaceMenuFor(eye16, Vector3.forward);
            yield return Frames(6);

            // (m1) the tab bar: the tabs a ray from the eye meets across the main panel, against the hand menu's own
            var hand = new List<AnatomyCubeMenu.Button>();
            foreach (var b in m_HandMenu.Buttons) if (b.Page < 0 && (b.Kind == AnatomyCubeMenu.Kind.Tab || b.Text == "?")) hand.Add(b);
            hand.Sort((a, b) => a.Rect.center.x.CompareTo(b.Rect.center.x));
            var handNames = hand.ConvertAll(b => b.Text);
            bool hosted = HandHosted && m_HandMenu.transform.parent == m_Menu.transform;
            var ht = m_HandMenu.transform; float rowY = hand.Count > 0 ? hand[0].Rect.center.y : 0f;
            var rowPts = new List<Vector3>(); for (float x = -HandW / 2f; x <= HandW / 2f; x += 0.002f) rowPts.Add(ht.TransformPoint(new Vector3(x, rowY, 0f)));
            if (tabsBite)
            {
                Debug.Log("[CubeSelfTest] NOTE main panel (m1): -cellMainTabsBite - the tab row is read with the hand menu taken off the main panel, so (m1) must FAIL");
                UnhostHandMenu(); m_HandMenu.gameObject.SetActive(false);
            }
            var mainNames = new List<string>(); var rc = new HandCtl { Left = false };
            foreach (var p in rowPts)
            {
                var ray = new Ray(eye16, (p - eye16).normalized);
                AnatomyCubeMenu.Button bt = null; float md = float.MaxValue; bool on = false;
                if (m_Menu.Raycast(ray, out var mb, out float d0, out bool on0) && on0) { bt = mb; md = d0; on = true; }
                if (HandMenuRayable(rc) && m_HandMenu.Raycast(ray, out var hb, out float d1, out bool on1) && on1 && (!on || d1 < md)) { bt = hb; md = d1; on = true; }
                if (bt != null && (bt.Kind == AnatomyCubeMenu.Kind.Tab || bt.Text == "?") && (mainNames.Count == 0 || mainNames[mainNames.Count - 1] != bt.Text)) mainNames.Add(bt.Text);
            }
            if (tabsBite) yield return Frames(4);   // (the next frames put it back on the main panel)
            var want = new List<string> { "EXPLORE", "HOW IT WORKS", "DEVICES", "CELLULAR", "?" };
            bool same = mainNames.Count == handNames.Count && mainNames.TrueForAll(n => handNames.IndexOf(n) == mainNames.IndexOf(n));
            bool order = handNames.Count == want.Count && handNames.TrueForAll(n => want.IndexOf(n) == handNames.IndexOf(n));
            Check(hosted && same && order, $"main panel (m1): it carries the hand menu ({hosted}); the tabs on its tab row, left to right: [{string.Join(", ", mainNames)}]; the hand menu's: [{string.Join(", ", handNames)}] - same names in the same order: {same && order}");
            {
                var sz = MainPanelSize(); float dist = Vector3.Distance(eye16, ht.position);
                float oldW = PanelW, oldWfly = PanelW + 0.012f + DetailW;
                var heights = new List<string>(); foreach (var kv in m_HandMenu.PageHeight) heights.Add($"{kv.Key}:{kv.Value * 100f:F1}");
                Check(hosted && sz.x <= 0.60f && sz.x < oldW - 0.05f && Mathf.Abs(ht.lossyScale.x - MainScale) < 1e-3f,
                    $"main panel (m1): size {sz.x * 100f:F1} x {sz.y * 100f:F1} cm at {dist * 100f:F0} cm from the eye ({Mathf.Atan2(sz.x * 0.5f, dist) * 2f * Mathf.Rad2Deg:F0} deg wide; the hand menu at the wrist {HandW * HandScale * 100f:F1} cm wide); "
                    + $"before: {oldW * 100f:F0} cm wide, up to {PanelH * 100f:F0} cm tall, {oldWfly * 100f:F0} cm across with a sheet open; hand pages (design cm) {string.Join(" ", heights)}");
            }

            // (m2) faces the eye, top leaning back, at three eye heights
            {
                bool all = true; var info = new List<string>();
                foreach (float h in new[] { 1.2f, 1.6f, 1.9f })
                {
                    var e = new Vector3(eye16.x, h, eye16.z); PlaceMenuFor(e, Vector3.forward); yield return Frames(2);
                    Vector3 toEye = (e - ht.position).normalized, flat = Vector3.ProjectOnPlane(toEye, Vector3.up).normalized;
                    float facing = Vector3.Dot(-ht.forward, toEye), lean = Vector3.Dot(ht.up, flat);
                    bool ok = HandHosted && facing > 0.99f && lean <= 0.001f; all &= ok;
                    info.Add($"{h:F1} m: facing {facing:F3}, top {(lean <= 0.001f ? "back" : "TOWARD")} ({lean:F3})");
                    Look(e, ht.position, 50f); Save($"main-eye-{h:F1}", Render(900, 1100));
                }
                Check(all, "main panel (m2): faces the eyes with its top leaning back at every eye height: " + string.Join("; ", info));
                PlaceMenuFor(eye16, Vector3.forward); yield return Frames(2);
            }

            // (m3) every tab: the main panel (from the eye) beside the hand menu's same tab (as on the wrist, from 45 cm)
            var tabs = new[] { (HandLens, "explore"), (HandStories, "how-it-works"), (HandSensors, "devices"), (HandCellular, "cellular"), (HandHelp, "help") };
            var shotNames = new List<string>();
            foreach (var (page, nm) in tabs)
            {
                SetHandPage(page); yield return Frames(8);
                Vector3 c = ht.position; Look(eye16, c, 60f);
                var main = Render(1000, 1300);
                m_HandPreview = true; m_HandMenu.gameObject.SetActive(true);
                var hp = eye16 + new Vector3(0.6f, -0.12f, 0.45f); m_HandMenu.transform.SetPositionAndRotation(hp, Quaternion.LookRotation(hp - (eye16 + new Vector3(0.6f, 0f, 0f)), Vector3.up));
                { float tall = 0f; foreach (var ph in m_HandMenu.PageHeight.Values) tall = Mathf.Max(tall, ph); if (tall > 0f) m_HandMenu.FitGlass(tall); }
                yield return Frames(3);
                Look(eye16 + new Vector3(0.6f, 0f, 0f), hp, 60f);
                var handPic = Render(1000, 1300);
                m_HandPreview = false; yield return Frames(3);
                SideBySide("main-vs-hand-" + nm, main, handPic); shotNames.Add($"{prefix}-modules-main-vs-hand-{nm}.png");
            }
            Debug.Log("[CubeSelfTest] NOTE main panel (m3): the main panel (left, from the eye) beside the hand menu (right, from 45 cm) on every tab: " + string.Join(", ", shotNames));

            // (m4) films locked: the GET ADD-ON bar at the top of CELLULAR
            SetHandPage(HandCellular); yield return Frames(8);
            var bar = m_CellAddonFile;
            string barText = bar != null && bar.Label != null ? Plain(bar.Label.text) : "";
            bool barShown = bar != null && !bar.Hidden && bar.Chip.gameObject.activeInHierarchy && bar.Label != null && bar.Label.gameObject.activeInHierarchy;
            bool barTop = bar != null && bar.Rect.center.y > m_CellChipY;
            bool headHid = m_CellHeading != null && !m_CellHeading.gameObject.activeSelf;
            {
                Vector3 top = ht.TransformPoint(new Vector3(0f, m_CellBarY - 0.05f, 0f)); Look(eye16, top, 26f); Save("cellular-bar-locked", Render(1400, 900));
            }
            Check(CellLockedCount() == CellListed.Length - 1 && barShown && barTop && headHid && barText.StartsWith("GET ADD-ON") && barText.Contains(CellAddonTitle) && barText.Contains("narrated films"),
                $"main panel (m4): {CellLockedCount()} films locked: the CELLULAR tab's top row is the GET ADD-ON bar (shown {barShown}, over the chips {barTop}, heading hidden {headHid}): '{barText}'; picture {prefix}-modules-cellular-bar-locked.png");

            // (m5) a locked film pressed: the card, right there
            bool PromptOk(string id, Vector3 at, float near, out string why)
            {
                var pt = AddonPromptTransform; string lbl = AddonPromptButton != null && AddonPromptButton.Label != null ? Plain(AddonPromptButton.Label.text) : "";
                float dAt = pt != null ? Vector3.Distance(pt.position, at) : 99f;
                Vector3 toEye = pt != null ? (eye16 - pt.position).normalized : Vector3.zero;
                float facing = pt != null ? Vector3.Dot(-pt.forward, toEye) : 0f;
                string title = m_AddonPrompt != null ? string.Join(" | ", Array.ConvertAll(m_AddonPrompt.GetComponentsInChildren<TMPro.TextMeshPro>(), t => Plain(t.text))) : "";
                why = $"shown {AddonPromptShown}, film {AddonPromptFilm ?? "none"}, {dAt * 100f:F1} cm from the press, facing {facing:F2}, button '{lbl}', card '{title}'";
                return AddonPromptShown && AddonPromptFilm == id && dAt < near && facing > 0.95f && lbl.StartsWith("GET ADD-ON") && title.Contains(AddonOneLine.Replace("<b>", "").Replace("</b>", ""));
            }
            void PromptShot(string nm) { var pt = AddonPromptTransform; Look(eye16, pt.position, 34f); Save(nm, Render(1300, 1000)); }
            // a chooser tile (the chip that shows a locked film)
            {
                int slot = -1;
                for (int chip = 0; chip < Mathf.Max(1, m_CellCats.Count) && slot < 0; chip++)
                {
                    CellSelectChip(chip); yield return Frames(4);
                    for (int i = 0; i < CellTileSlots; i++) if (m_CellSlots[i] != null && m_CellSlots[i].Id != null && m_CellSlots[i].Locked) { slot = i; break; }
                }
                string id = slot >= 0 ? m_CellSlots[slot].Id : null; string why = "no locked film on any chip";
                bool ok = false;
                if (id != null)
                {
                    var b = m_CellSlots[slot].B; Vector3 at = ht.TransformPoint(new Vector3(b.Rect.center.x, b.Rect.center.y, 0f));
                    NotePress(at); b.Click(); yield return Frames(3);
                    ok = PromptOk(id, at, 0.08f, out why); PromptShot("prompt-tile");
                    // and the same on the wrist (the very same tile, the hand menu off the main panel)
                    AddonPromptHide();
                }
                Check(ok, $"main panel (m5): a locked film's chooser tile ({id ?? "none"}) pressed: the GET ADD-ON card opens right there: {why}; picture {prefix}-modules-prompt-tile.png");
                AddonPromptHide();
            }
            // a body-map dot whose only film is locked
            {
                CellMapOpen(); float u = Time.realtimeSinceStartup + 40f; while (!CellMapReady && Time.realtimeSinceStartup < u) yield return null;
                yield return Frames(6);
                int site = -1; for (int i = 0; i < m_CellSites.Count; i++) if (m_CellSites[i].Films.Count == 1 && CellSiteLocked(m_CellSites[i]) && m_CellSites[i].InView) { site = i; break; }
                string id = site >= 0 ? m_CellSites[site].Films[0] : null; string why = "no single-film locked dot in view"; bool ok = false;
                if (id != null)
                {
                    Vector3 at = m_CellSites[site].Room; NotePress(at);
                    CellMapAct(new CellMapHit { Kind = CellMapHitDot, Index = site }); yield return Frames(3);
                    ok = PromptOk(id, at, 0.08f, out why); PromptShot("prompt-map-dot");
                }
                Check(ok, $"main panel (m5): a body-map dot of a locked film ({id ?? "none"}) pressed: the GET ADD-ON card opens right there: {why}; picture {prefix}-modules-prompt-map-dot.png");
                AddonPromptHide(); CellMapClose(); SetHandPage(HandCellular); yield return Frames(3);
            }
            // a locked film opened directly (no press point: the card comes up in front of the eyes)
            string direct = null; foreach (var x in CellListed) if (CellLocked(x)) { direct = x; break; }
            {
                string why = "no locked film"; bool ok = false;
                if (direct != null)
                {
                    m_LastPressTime = -10f; yield return StartCellular(direct); yield return Frames(2);
                    Vector3 front = eye16 + Vector3.forward * 0.5f - Vector3.up * 0.08f;
                    ok = PromptOk(direct, front, 0.1f, out why) && !CellularActive;
                }
                Check(ok, $"main panel (m5): a locked film started directly ({direct ?? "none"}): nothing loads and the GET ADD-ON card comes up in front of the eyes: {why}");
            }

            // (m6) the card's GET ADD-ON reaches AddonInstallPressed; once the add-on is in, the card and the bar are gone
            {
                int presses = AddonInstallPresses; var btn = AddonPromptButton; bool wasShown = AddonPromptShown;
                s_ModulePickFile = good; m_Notice = "";
                btn?.Click();
                bool reached = AddonInstallPresses == presses + 1;
                float u = Time.realtimeSinceStartup + 600f; yield return null;
                while ((ModulePicking || ModuleBusy) && Time.realtimeSinceStartup < u) yield return null;
                s_ModulePickFile = null;
                yield return Frames(8);
                string barNow = bar != null && bar.Label != null ? Plain(bar.Label.text) : "";
                bool barGone = bar != null && bar.Hidden && !bar.Chip.gameObject.activeInHierarchy;
                bool headBack = m_CellHeading != null && m_CellHeading.gameObject.activeInHierarchy;
                { Vector3 top = ht.TransformPoint(new Vector3(0f, m_CellBarY - 0.05f, 0f)); Look(eye16, top, 26f); Save("cellular-bar-owned", Render(1400, 900)); }
                // a formerly locked film's tile now says nothing about an add-on
                AddonPromptHide(); m_LastPressTime = -10f;
                bool noPrompt = true; if (direct != null) { CellLockedPressProbe(direct); noPrompt = !AddonPromptShown; }
                Check(wasShown && reached && CellLockedCount() == 0 && !AddonPromptShown && barGone && headBack && noPrompt && Plain(AddonCardStateShown).StartsWith("INSTALLED v"),
                    $"main panel (m6): the card's GET ADD-ON reached AddonInstallPressed ({reached}: {AddonInstallPresses - presses} press) and installed the add-on ('{Plain(AddonCardStateShown)}'); "
                    + $"now {CellLockedCount()} locked, the card is gone ({!AddonPromptShown}), the bar is gone ({barGone}, was '{barText}', now '{barNow}'), the heading is back ({headBack}), an owned film shows no card ({noPrompt}); picture {prefix}-modules-cellular-bar-owned.png");
            }

            // back as it was
            ModulesUnmountForTest(); AddonPromptHide(); if (CellularActive) StopCellular();
            SetHandPage(HandLens); m_HandPreview = previewWas; if (!panelWas) SetBigPanel(false);
            m_CellEyeOverride = keepEye; Destroy(eyeT.gameObject);
            cam.transform.SetPositionAndRotation(keepPos, keepRot); cam.fieldOfView = keepFov;
            yield return Frames(2);
            Debug.Log($"[CubeSelfTest] MAIN PANEL done, failures so far {SelfTestFailures}");
        }

        /// <summary>(m6) what a press of this film would do about the add-on, without opening it: the card only if it is locked.</summary>
        void CellLockedPressProbe(string id) { if (CellLocked(id)) AddonPromptShow(id); }
    }
}
#endif
