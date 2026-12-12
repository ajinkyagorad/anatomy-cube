using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// CELLULAR (0.3.0): the film's checks in the batch self-test (-cubeSelfTest; alone with -cubeCellularOnly).
    /// The SIZE AUDIT first (any FAIL blocks a build), then the rules of DESIGN.md that can be tested without a headset:
    /// the levels and their fades along the narration, explore never turning the model or moving the box, a zoom by hand
    /// never moving the narration, the grab keeping its offset, the two time scales, atoms only on demand, and what a frame
    /// costs at each level (triangles, draw calls, main-thread time). Editor numbers say nothing about the headset's GPU;
    /// they are written down as what they are.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        /// <summary>9f: the share of a film's counter values that must fall inside the page's (widened) 10-seed range.</summary>
        const double CellSimKeyPassShare = 0.95;

        IEnumerator CellularChecks(string prefix)
        {
            Debug.Log("[CubeSelfTest] ---- CELLULAR ----");
            var cam = new GameObject("CellularTestCam").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.07f, 0.08f, 0.1f);
            cam.nearClipPlane = 0.02f; cam.fieldOfView = 72f; cam.enabled = false;
            cam.transform.position = new Vector3(6f, 1.5f, 0f); cam.transform.rotation = Quaternion.identity;   // away from the body and the panels
            void Shot(string name, int w = 1900, int h = 1100)
            {
                // The eye stays level (it is the "head" the box was placed for); the picture looks 9 degrees down, to take in the subtitles.
                var eyeRot = cam.transform.rotation; bool tilt = !name.StartsWith("hand-");
                if (tilt) cam.transform.rotation = eyeRot * Quaternion.Euler(9f, 0f, 0f);
                var rt = new RenderTexture(w, h, 24) { antiAliasing = 4 };
                cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var t = new Texture2D(w, h, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
                RenderTexture.active = prev; cam.targetTexture = null;
                File.WriteAllBytes($"{prefix}-cellular-{name}.png", t.EncodeToPNG()); Destroy(t); rt.Release();
                if (tilt) cam.transform.rotation = eyeRot;
            }
            IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
            // What one picture of the film costs to draw here: the time of a 1280 x 720 render of what the film submitted this
            // frame, best of three. The editor on this server renders in software (llvmpipe), so this is NOT a headset time; it
            // is a like-for-like measure of how much is rasterised and shaded, to compare one way of drawing with another.
            double RenderMs()
            {
                var rt = new RenderTexture(1280, 720, 24); var one = new Texture2D(1, 1, TextureFormat.RGB24, false); double best = 1e9;
                var rot = cam.transform.rotation; cam.transform.rotation = rot * Quaternion.Euler(9f, 0f, 0f); cam.targetTexture = rt;
                for (int k = 0; k < 3; k++)
                {
                    long a = System.Diagnostics.Stopwatch.GetTimestamp();
                    cam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt; one.ReadPixels(new Rect(640, 360, 1, 1), 0, 0); RenderTexture.active = prev;   // waits for the picture
                    best = Math.Min(best, (System.Diagnostics.Stopwatch.GetTimestamp() - a) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                }
                cam.targetTexture = null; cam.transform.rotation = rot; Destroy(one); rt.Release();
                return best;
            }
            void Seek(float t) { CellSeek(t); CellSettle(); }   // the checks look at where the view arrives; the glide itself has its own check
            // How much of the picture is not background, in the middle third (where the box is): the geometry really reaches the eye.
            float Coverage()
            {
                const int W = 480, Hh = 270;
                var rt = new RenderTexture(W, Hh, 24); cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var t = new Texture2D(W, Hh, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, W, Hh), 0, 0); t.Apply();
                RenderTexture.active = prev; cam.targetTexture = null;
                var px = t.GetPixels32(); Color32 bg = cam.backgroundColor; int hit = 0, all = 0;
                for (int y = Hh / 4; y < Hh * 3 / 4; y++)
                    for (int x = W * 3 / 8; x < W * 5 / 8; x++) { var c = px[y * W + x]; all++; if (Mathf.Abs(c.r - bg.r) + Mathf.Abs(c.g - bg.g) + Mathf.Abs(c.b - bg.b) > 24) hit++; }
                Destroy(t); rt.Release();
                return hit / (float)all;
            }
            // The render path, before anything else: which way of drawing reaches a camera on this graphics device.
            {
                BuildCellMaterials();
                var cube = HoloFactory.Cube; var at = Matrix4x4.TRS(cam.transform.position + cam.transform.forward * 1f, Quaternion.Euler(20f, 30f, 0f), Vector3.one * 0.25f);
                Shader.SetGlobalMatrix("_CellBoxW2L", Matrix4x4.TRS(cam.transform.position + cam.transform.forward * 1f, Quaternion.identity, Vector3.one * 0.6f).inverse);
                var big = new Bounds(cam.transform.position + cam.transform.forward, Vector3.one * 4f);
                var mpb = new MaterialPropertyBlock(); mpb.SetMatrix(CellMId, Matrix4x4.identity); mpb.SetColor(CellColorId, Color.white);
                var one = new[] { at };
                float c0 = Coverage();
                Graphics.RenderMesh(new RenderParams(m_CellOpaque) { matProps = mpb, worldBounds = big, layer = gameObject.layer }, cube, 0, at);
                float c1 = Coverage(); yield return null;
                Graphics.RenderMeshInstanced(new RenderParams(m_CellOpaque) { matProps = mpb, worldBounds = big, layer = gameObject.layer }, cube, 0, one, 1);
                float c2 = Coverage(); yield return null;
                Graphics.DrawMeshInstanced(cube, 0, m_CellOpaque, one, 1, mpb, UnityEngine.Rendering.ShadowCastingMode.Off, false, gameObject.layer);
                float c3 = Coverage(); yield return null;
                var unlit = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { enableInstancing = true };
                Graphics.RenderMeshInstanced(new RenderParams(unlit) { worldBounds = big, layer = gameObject.layer }, cube, 0, one, 1);
                float c4 = Coverage(); yield return null;
                Graphics.RenderMesh(new RenderParams(unlit) { worldBounds = big, layer = gameObject.layer }, cube, 0, at);
                float c5 = Coverage(); yield return null;
                Debug.Log($"[CellularDiag] device {SystemInfo.graphicsDeviceType}, instancing {SystemInfo.supportsInstancing}; coverage: nothing {c0:F3}, Cellular RenderMesh {c1:F3}, Cellular RenderMeshInstanced {c2:F3}, Cellular DrawMeshInstanced {c3:F3}, URP Unlit instanced {c4:F3}, URP Unlit RenderMesh {c5:F3}");
                Check(c1 > 0.05f, $"render path: a Cellular draw reaches the camera (coverage {c1:F3})");
                // (the myofibrils as until 0.2.61, for the frame budget's proof on the old drawing; the lattice switches, for comparisons)
                if (HasArg("-cellMyoWhole")) CellularFilm.MyoWhole = true;
                if (HasArg("-cellNoLatticeHide")) CellLatticeHide = false;
                if (HasArg("-cellNoLatticeCull")) CellLatticeCull = false;
                if (HasArg("-cellNoBundle")) { CellularFilm.BundleOff = true; CellBundleCull = false; }   // (the packed bundles as until 0.2.62)
                if (HasArg("-cellBundlePre")) CellBundlePre = true;
                if (HasArg("-cellNoWarm")) CellWarmOff = true;   
                if (HasArg("-cellKrebsOwnRuns")) CellularFilm.KrebsOwnRuns = true;
                if (HasArg("-cellKrebsOneRing")) CellularFilm.KrebsOneRing = true;   // (no pipeline warm-up at film load: the 0.2.63 way, for the bite)
                if (HasArg("-cellFasciclesOld")) CellularFilm.FasciclesOld = true;   // (the fibres as geometry: the default)
                if (HasArg("-cellFasciclesNew")) CellularFilm.FasciclesOld = false;   // (0.2.65: fascicle bodies, fibres in the shader - not the default)
                if (HasArg("-cellNoLod")) CellLodOn = false;   // (0.2.65: every small copy whole and every context mesh sent, as until 0.2.64)
                // (the bite: every closed part's back faces left out, even where the eye looks into it - the proof pictures must fail)
                Shader.SetGlobalFloat("_CellBundleBite", HasArg("-cellBundleBite") ? 1f : 0f);
                if (float.TryParse(Arg("-cellMyoHide") ?? "", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float myoHide)) CellularFilm.MyoHideUm = myoHide;
                if (HasArg("-cellNoInstancing")) CellInstancing = false;
                else if (c2 <= 0.05f && c1 > 0.05f)
                {
                    // Instanced draws do not reach a camera rendered by hand on this graphics device (the editor's software OpenGL):
                    // the pictures are then taken with one draw per instance. Said plainly, because it is not the headset's path.
                    CellInstancing = false;
                    Debug.Log("[CubeSelfTest] NOTE instanced draws do not reach this camera on this device; the self-test's pictures use one draw per instance (the headset build uses instancing)");
                }
                else Check(c2 > 0.05f, $"render path: an instanced Cellular draw reaches the camera (coverage {c2:F3})");
            }

            // The raster work at the fascicle steps alone (-cellRasterOnly, AnatomyCubeCellularRaster.cs), with pictures
            if (HasArg("-cellRasterOnly"))
            {
                bool wasOpenR = HandOpen; HandOpen = false;
                bool panelWasR = m_Menu != null && m_Menu.gameObject.activeSelf; if (m_Menu != null) m_Menu.gameObject.SetActive(false);
                m_CellEyeOverride = cam.transform;
                yield return CellRasterAll(prefix, cam);
                if (CellularActive) StopCellular();
                HandOpen = wasOpenR; if (m_Menu != null) m_Menu.gameObject.SetActive(panelWasR);
                m_CellEyeOverride = null; Destroy(cam.gameObject);
                yield break;
            }

            // The frame budget alone (-cellBudgetOnly, AnatomyCubeCellularBudget.cs): every step of every listed film against the
            // Quest 3 model, and the pictures of the Krebs stops for a before / after comparison.
            if (HasArg("-cellBudgetOnly"))
            {
                bool wasOpenB = HandOpen; HandOpen = false;
                bool panelWasB = m_Menu != null && m_Menu.gameObject.activeSelf; if (m_Menu != null) m_Menu.gameObject.SetActive(false);
                m_CellEyeOverride = cam.transform;
                yield return CellBudgetAll(prefix, cam);
                if (CellularActive) StopCellular();
                yield return StartCellular();
                if (m_Cell != null && m_Cell.Id == CellKrebs)
                {
                    CellSetGuided(true);
                    foreach (var (sid, pic) in new[] { ("s1", "01-body"), ("s2", "02-vastus"), ("s3", "03-fascicles"), ("s4", "04-fibres"), ("s5", "05-cell"), ("s7", "07-mitochondrion"), ("s8", "08-enzymes"), ("s9", "09-diffusion-us"), ("s11", "11-reactions-ms"), ("s15", "15-atp-synthase") })
                    {
                        int si = Array.FindIndex(m_Cell.Segs, s => s.Id == sid); var seg = m_Cell.Segs[si];
                        CellSeek(seg.Start + seg.Dur * 0.9f); CellSettle(); CellPause();
                        if (sid == "s11") { CellPlay(); yield return Frames(90); CellPause(); }
                        yield return Frames(4); Shot(pic);
                    }
                }
                StopCellular(); HandOpen = wasOpenB; if (m_Menu != null) m_Menu.gameObject.SetActive(panelWasB);
                m_CellEyeOverride = null; Destroy(cam.gameObject);
                yield break;
            }


            // The highlights alone (-cellHlOnly film,film ...): every cue of each listed film - what it lights, that no bubble
            // is drawn, the pulse - and pictures of them (-cellHlLegacy: as 0.2.59 drew them, for the "before" pictures; the
            // "no bubble" check then fails, which is how it is known to work). -cellCristae: the Krebs cristae with and
            // without their chunks from several sides (-cellCristaeOld: cut spatially as in 0.2.59).
            if (HasArg("-cellHlLegacy")) CellHlLegacy = true;
            if (HasArg("-cellHlOnly"))
            {
                bool wasOpenH = HandOpen; HandOpen = false;
                bool panelWasH = m_Menu != null && m_Menu.gameObject.activeSelf; if (m_Menu != null) m_Menu.gameObject.SetActive(false);
                m_CellEyeOverride = cam.transform; CellularFilm.L2ReorderAll = HasArg("-cellCristaeOld");
                foreach (string fid in (Arg("-cellHlOnly") ?? "").Split(','))
                {
                    if (CellularActive) StopCellular();
                    yield return StartCellular(fid);
                    bool up = CellularActive && m_Cell != null && m_Cell.Id == fid;
                    Check(up, $"film '{fid}' loads and starts" + (m_CellError != null ? " (" + m_CellError + ")" : ""));
                    if (!up) continue;
                    bool labelsWas = CellLabels; if (!labelsWas) CellToggleLabels();
                    CellSetGuided(true); m_CellUser = Quaternion.identity;
                    yield return HlCheck(fid, HasArg("-cellHlFew") ? 4 : 40);
                    if (fid == CellKrebs && HasArg("-cellCristae")) yield return CristaeProbe();
                    m_CellFreeze = false; if (!labelsWas) CellToggleLabels();
                }
                if (CellularActive) StopCellular();
                HandOpen = wasOpenH; if (m_Menu != null) m_Menu.gameObject.SetActive(panelWasH);
                m_CellEyeOverride = null; CellularFilm.L2ReorderAll = false; Destroy(cam.gameObject);
                yield break;
            }

            void SavePic(string name, Color32[] p)
            {
                var t = new Texture2D(CellCostW, CellCostH, TextureFormat.RGB24, false); t.SetPixels32(p); t.Apply();
                File.WriteAllBytes($"{prefix}-cellular-{name}.png", t.EncodeToPNG()); Destroy(t);
            }
            // The Krebs cristae at s8, 35 % (where 0.2.59's whole-app run failed the picture check): the film with its chunks
            // and without, from seven sides; the pictures and their difference (x8) for each.
            IEnumerator CristaeProbe()
            {
                var f = m_Cell; int si = Array.FindIndex(f.Segs, s => s.Id == "s8"); if (si < 0) yield break;
                var sg = f.Segs[si]; var userWas = m_CellUser; bool l2Was = CellL2;
                CellSeek(sg.Start + 0.01f); CellSettle(); CellPause(); m_CellSeg = -1; CellTime = sg.Start + sg.Dur * 0.35f; CellFilmTick(); CellSettle();
                var kd = f.Draws.Find(d => d.Name == "cristae");
                yield return Frames(90);   // (the zoom ladder and the lines beside the box finish moving first)
                foreach (float yaw in new[] { 0f, -8f, -4f, 4f, 8f, 25f, 60f })
                {
                    m_CellUser = Quaternion.Euler(0f, yaw, 0f); CellL2 = true; CellSettle(); yield return Frames(20);   // (the lines beside the box settle: they are in the picture)
                    float boxPx = CellBoxPixels(cam); int trisOn = CellTriangles; var on = CellColourShot(cam);
                    CellL2 = false; yield return null; yield return null;
                    int trisOff = CellTriangles; var off = CellColourShot(cam);
                    CellPictureDiff(on, off, cam, boxPx, out double mean, out double big);
                    var df = new Color32[on.Length];
                    for (int i = 0; i < on.Length; i++) df[i] = new Color32((byte)Math.Min(255, Math.Abs(on[i].r - off[i].r) * 8), (byte)Math.Min(255, Math.Abs(on[i].g - off[i].g) * 8), (byte)Math.Min(255, Math.Abs(on[i].b - off[i].b) * 8), 255);
                    string tag = (CellularFilm.L2ReorderAll ? "hl-cristae-old" : "hl-cristae-new") + $"-yaw{yaw:0}";
                    SavePic(tag + "-chunks", on); SavePic(tag + "-whole", off); SavePic(tag + "-diffx8", df);
                    Debug.Log($"[CubeSelfTest] NOTE cristae probe ({(CellularFilm.L2ReorderAll ? "cut spatially, triangles reordered (0.2.59)" : "own triangle order")}; cristae chunks {(kd?.Perf != null ? kd.Perf.Chunks : 0)}) krebs s8 at 35 %, turned {yaw:0} deg: chunks against whole mean {mean:F3} of 255, {big:F3} % off by more than 40; triangles {trisOn} with, {trisOff} without");
                }
                m_CellUser = userWas; CellL2 = l2Was; yield return null;
            }
            // The highlights (owner, 24 Nov 2026): the object itself glows in its own shape, pulses three times, then is calm; no
            // sphere, ring or box round it. Every cue of the film: (1) what it lights, as a table; (2) no bubble is drawn from a
            // cue or a sentence's focus at any of them; (3) every cue with something to light has a draw lit at its time;
            // (4) the pulse: up in the first 0.45 s, 0 after 1.35 s, again after a seek onto the cue, the same while paused;
            // (5) pictures: the highlight changes the picture (against the same frame with the glow off).
            IEnumerator HlCheck(string fid, int maxShots)
            {
                var f = m_Cell; if (f == null || f.Id != fid) { Check(false, $"{fid}: highlight check: the film is not the one playing"); yield break; }
                if (f.Cues.Length == 0) yield break;
                f.ResolveCues();
                // Explore retains the full authored set, including simultaneous cues.
                bool guidedBeforeHighlights = CellGuided;
                CellSetGuided(false);
                var kindN = new int[CellularFilm.LitKindNames.Length]; int own = 0, byData = 0, box = 0, panel = 0; var words = new List<string>();
                foreach (var c in f.Cues)
                {
                    if (c.ScreenOnly) byData++; else if (c.Box) box++; else if (c.Panel) panel++;
                    else if (c.GlowDraws != null) { own++; kindN[c.LitKind]++; }
                    else words.Add($"{c.Id} '{c.Says}' ({c.Highlight})");
                }
                string row = $"{fid}\t{f.Cues.Length}\t{own}\t{kindN[CellularFilm.LitWhole]}\t{kindN[CellularFilm.LitPart]}\t{kindN[CellularFilm.LitPlace]}\t{kindN[CellularFilm.LitGroupWide]}\t{kindN[CellularFilm.LitName]}\t{byData}\t{box}\t{panel}\t{words.Count}\t{string.Join("; ", words)}";
                Debug.Log("[CubeSelfTest] HLTABLE " + row);
                string tsv = $"{prefix}-cellular-hl-table.tsv";
                if (!File.Exists(tsv)) File.WriteAllText(tsv, "film\tcues\tglow_own_shape\twhole_draws\tpart_in_ring\tat_its_place\twhole_group\tnamed_piece\twords_only_by_data\tbox_edge\tcounter_panel\twords_only_nothing_drawn\twhich\n");
                File.AppendAllText(tsv, row + "\n");
                var detail = new StringBuilder();

                bool freezeWas = m_CellFreeze; m_CellFreeze = true;
                int b0 = CellBubblesCue + CellBubblesSentence, n = 0, litOk = 0, litN = 0, pulseN = 0, pulseOk = 0, picN = 0, picOk = 0, shots = 0; string bubbleAt = null, litBad = null, pulseBad = null, picBad = null;
                var seen = new HashSet<string>(); int picEvery = Math.Max(1, own / 12), ownAt = 0;
                foreach (var c in f.Cues)
                {
                    if (c.ScreenOnly || c.Box || c.Panel) continue;
                    float t0 = Mathf.Max(c.T, c.VisFrom); if (t0 >= c.Until - 0.1f) continue;
                    bool full = c.Until - t0 > 0.3f; float ts = full ? t0 + CellHlPulseS * 0.5f : (t0 + c.Until) * 0.5f;
                    Seek(ts); m_CellHlSeekAt = -1f; CellPause(); yield return null; yield return null; n++;   // (as played to here: a seek alone would start the pulse again)
                    if (bubbleAt == null && CellBubblesCue + CellBubblesSentence != b0) bubbleAt = $"{c.Id} '{c.Says}'";
                    if (c.GlowDraws == null) continue;
                    litN++; int lit = 0, masked = 0; float pulse = 0f;
                    foreach (var d in c.GlowDraws) if (d.GlowNow > 0f) { lit++; if (d.HlMask != null) masked++; pulse = Mathf.Max(pulse, d.HlPulse); }
                    bool onScreen = lit > 0 && CellularFilm.CueLitDrawn(c, m_Frame);
                    if (!onScreen && c.Highlight != "label" && !c.HasArrow) { for (int w = 0; w < CellularFilm.CueWordsAfter + 4 && c.WordsFrame < m_Frame - 1; w++) yield return null; onScreen = lit > 0 && CellularFilm.CueLitDrawn(c, m_Frame); }   // (its words stand in after a moment of nothing)
                    // (a label cue's highlight is its label; a cue whose draws are not on screen now puts its words beside the subtitle)
                    if (onScreen || c.WordsFrame >= m_Frame - 1 || c.Highlight == "label" || c.HasArrow) litOk++; else litBad = litBad ?? $"{c.Id} '{c.Says}'";
                    if (full && !CellHlLegacy) { pulseN++; if (pulse > 0.9f) pulseOk++; else pulseBad = pulseBad ?? $"{c.Id} '{c.Says}': pulse {pulse:F2} at {ts - t0:F2} s"; }
                    int fade = c.Ring != null ? c.Ring.Fade : c.FilmLabel != null ? c.FilmLabel.Fade : c.GlowDraws[0].Fade;
                    var lv = f.Levels[fade]; bool levelShown = lv.Vis && lv.Alpha >= 0.5f;
                    bool shoot = shots < maxShots && levelShown && onScreen && seen.Add(c.Says + "/" + c.Highlight), pic = shoot || ownAt++ % picEvery == 0;
                    int changed = -1;
                    if (pic && levelShown && onScreen)
                    {
                        var on = CellColourShot(cam); if (shoot) { shots++; Shot($"{(CellHlLegacy ? "hlold" : "hl")}-{fid}-{c.Id}-pulse", 1280, 740); }
                        CellHlOff = true; yield return null; yield return null;
                        var off = CellColourShot(cam); CellHlOff = false; yield return null;
                        changed = 0; for (int i = 0; i < on.Length; i++) if (Math.Abs(on[i].r - off[i].r) > 24 || Math.Abs(on[i].g - off[i].g) > 24 || Math.Abs(on[i].b - off[i].b) > 24) changed++;
                        picN++; if (changed >= 30) picOk++; else picBad = (picBad == null ? "" : picBad + "; ") + $"{c.Id} '{c.Says}' {changed} px";
                        if (shoot && c.Until - t0 > 1.7f) { Seek(t0 + 1.6f); m_CellHlSeekAt = -1f; CellPause(); yield return null; yield return null; Shot($"{(CellHlLegacy ? "hlold" : "hl")}-{fid}-{c.Id}-calm", 1280, 740); }
                    }
                    detail.Append($"{fid}\t{c.Id}\t{c.Says}\t{c.Highlight}\t{CellularFilm.LitKindNames[c.LitKind]}\t{c.GlowDraws.Length}\t{lit}\t{masked}\t{(levelShown ? 1 : 0)}\t{changed}\t{string.Join(", ", Array.ConvertAll(c.GlowDraws, d => d.Name))}\n");
                }
                // the pulse over one cue: calm after three pulses; a seek onto it starts it again; paused, it stands still
                string timing = "no cue of 3 s with a draw to light";
                foreach (var c in f.Cues)
                {
                    if (CellHlLegacy || c.ScreenOnly || c.GlowDraws == null) continue;
                    float t0 = Mathf.Max(c.T, c.VisFrom); if (c.Until - t0 < 3f) continue;
                    float P() { float p = 0f; foreach (var d in c.GlowDraws) if (d.GlowNow > 0f) p = Mathf.Max(p, d.HlPulse); return p; }
                    Seek(t0 + 2f); m_CellHlSeekAt = -1f; CellPause(); yield return null; yield return null; float calm = P();
                    Seek(t0 + 2f); CellPause(); yield return null; yield return null; float atSeek = P();
                    CellTime = t0 + 2f + CellHlPulseS * 0.5f; yield return null; yield return null; float after = P();
                    yield return null; yield return null; yield return null; float paused = P();
                    bool okT = calm == 0f && atSeek == 0f && after > 0.9f && paused == after;
                    timing = $"{c.Id}: 2 s in {calm:F2} (calm), on a seek to there {atSeek:F2}, {CellHlPulseS * 0.5f:F3} s of film later {after:F2}, three paused frames later {paused:F2}";
                    Check(okT, $"{fid}: highlight pulse runs on the film's time, restarts on a seek onto the cue and stands still while paused ({timing})");
                    break;
                }
                File.AppendAllText($"{prefix}-cellular-hl-cues.tsv", (File.Exists($"{prefix}-cellular-hl-cues.tsv") ? "" : "film\tcue\tsays\thighlight\thow\tdraws\tlit_at_its_time\tpart_only\tlevel_shown\tpixels_changed_by_glow\twhich\n") + detail);
                int bub = CellBubblesCue + CellBubblesSentence - b0;
                Check(bub == 0, $"{fid}: no highlight draws a bubble: {bub} bubbles from a cue or a sentence's focus over {n} cues (the thing itself glows in its own shape){(bubbleAt != null ? "; first at " + bubbleAt : "")}");
                Check(litOk == litN, $"{fid}: every cue with something to light has a draw of its own lit on screen at its time, or its words beside the subtitle: {litOk} of {litN} ({own} of {f.Cues.Length} cues glow in their own shape; {words.Count} have nothing drawn and show words only; {byData} are words by the data){(litBad != null ? "; first without: " + litBad : "")}");
                if (!CellHlLegacy) Check(pulseOk == pulseN, $"{fid}: every highlight pulses as its word is said: {pulseOk} of {pulseN} at the top of the first pulse ({CellHlPulses} pulses of {CellHlPulseS:F2} s, then calm){(pulseBad != null ? "; first: " + pulseBad : "")}");
                // (not every one: a species named while none of it is in the box, a thing behind another - those are listed)
                Check(picOk * 2 >= picN, $"{fid}: the highlight shows in the picture: {picOk} of {picN} looked-at cues whose draws are on screen change at least 30 pixels of 640 x 360 against the same frame with the glow off (at least half must; the rest are small or hidden in this view and are listed){(picBad != null ? "; not: " + picBad : "")}");
                m_CellFreeze = freezeWas; m_CellHlSeekAt = -1f;
                CellSetGuided(guidedBeforeHighlights);
            }

            m_CellEyeOverride = cam.transform;
            bool wasOpen = HandOpen; HandOpen = false;
            bool panelWas = m_Menu != null && m_Menu.gameObject.activeSelf; if (m_Menu != null) m_Menu.gameObject.SetActive(false);   // the big panel stays out of the rays and the shots
            int missingGlyphs = 0; string firstMissing = null;
            void OnLog(string msg, string st, LogType ty) { if (msg.Contains("was not found in the [") && msg.Contains("font asset")) { missingGlyphs++; if (firstMissing == null) firstMissing = msg; } }
            Application.logMessageReceived += OnLog;
            yield return StartCellular();
            Check(CellularActive && m_Cell != null, "CELLULAR: the Krebs film loads from StreamingAssets and starts" + (m_CellError != null ? " (" + m_CellError + ")" : ""));
            if (m_Cell == null) { m_CellEyeOverride = null; Destroy(cam.gameObject); yield break; }
            var film = m_Cell;
            Debug.Log("[CubeSelfTest] NOTE the film's render path on this graphics device, by its own probe: " + CellRenderPath);
            yield return Frames(3);

            // 1. The size audit: every model measured as built, against its reference. Any FAIL blocks the build.
            var audit = film.SizeAudit(); int auditFails = 0; var sb = new StringBuilder();
            foreach (var r in audit)
            {
                if (!r.Ok) auditFails++;
                Check(r.Ok, $"size audit: {r.What} = {r.Measured} (ref {r.Reference}; {r.Source}){(r.Warn ? "  NOTE" : "")}");
                sb.AppendLine($"{(r.Warn ? "NOTE" : r.Ok ? "OK" : "FAIL")}\t{r.What}\t{r.Measured}\t{r.Reference}\t{r.Source}");
            }
            File.WriteAllText($"{prefix}-cellular-size-audit.tsv", sb.ToString());
            Check(auditFails == 0, $"size audit: {audit.Count} rows, {auditFails} FAIL");

            // 2. Data: the same film as the page - 16 sentences, every key, every protein with its source.
            bool keys = true; foreach (var s in film.Segs) keys &= film.Keys.ContainsKey(s.Id);
            var lastSeg = film.Segs[film.Segs.Length - 1];
            Check(film.Segs.Length == 16 && keys && Mathf.Abs(film.Total - (lastSeg.Start + lastSeg.Dur)) < 0.05f && film.Total > 200f, $"the web film's timeline: {film.Segs.Length} sentences, {film.Total:F3} s, a camera key for each");
            Debug.Log(film.NarrationNeedsCorrection ? "[CubeSelfTest] NOTE the staged narration still says 'less than one molecule' (sentence 13): corrected on screen, audio to be re-recorded"
                                                   : "[CubeSelfTest] NOTE the staged narration carries no known wrong figure");
            int sourced = 0; foreach (var p in film.Picks) if (film.Proteins.TryGetValue(p.Key, out var pr) && pr.Pdb.Length == 4) sourced++;
            Check(film.Picks.Count == 33 && sourced == film.Picks.Count, $"{film.Picks.Count} proteins can be pointed at (21 enzymes, 8 respiratory complexes, 4 ATP synthases), each with its PDB entry ({sourced})");
            Check(film.Mols.Count == 96 && film.Ligands.Count >= 12, $"{film.Mols.Count} metabolites as real CCD structures ({film.Ligands.Count} ligands; citrate {film.Ligands["CIT"].Pos.Length} heavy atoms)");

            // 3. The box is placed once in front of the viewer and then never follows the gaze or turns by itself (EXPLORE is the default).
            Vector3 box0 = m_CellBoxPos; Quaternion rot0 = m_CellBoxRot; Vector3 eye0 = cam.transform.position;
            Quaternion look0 = cam.transform.rotation;
            Check(CellGuided && Vector3.Distance(box0, eye0 + Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized * 1f + Vector3.down * 0.05f) < 1e-3f, "the film starts GUIDED (its own camera angles frame each level), in a 60 cm view region 1 m in front of the viewer");
            Check(!CellSphere && !CellSoftEdge && film.Draws.Exists(d => d.Name.StartsWith("skeleton")) && film.Keys["s1"].D > 2.0, "one cube, one body: the journey starts from the whole person inside the view cube (no cube on the app's body, which is not drawn)");
            CellSetGuided(false); CellSettle();
            var dir0 = m_CellDir;
            cam.transform.position += new Vector3(0.4f, 0.1f, -0.2f); cam.transform.rotation = Quaternion.Euler(10f, 35f, 0f);
            Seek(film.Segs[2].Start); CellPlay();
            yield return Frames(40);
            bool still = m_CellBoxPos == box0 && m_CellBoxRot == rot0 && m_CellUser == Quaternion.identity;
            bool sameDir = (m_CellDir - dir0).Length < 1e-9;
            Check(still && sameDir && m_CellD < 2.7, $"EXPLORE: while the narration zooms (view {CellularFilm.UnitStr(2 * m_CellD * CellTan)} tall) the box stays put with the head moved and turned, and the model never turns by itself");
            cam.transform.position = eye0; cam.transform.rotation = look0;
            CellSetGuided(true); Seek(film.Segs[2].Start + film.Segs[2].Dur * 0.9f); yield return Frames(3);
            Check((m_CellDir - dir0).Length > 0.05 && m_CellBoxPos == box0 && m_CellBoxRot == rot0, "GUIDED: the film's camera angle is applied; the box still does not move");
            CellSetGuided(false);

            // 4. Narration time is its own axis: a zoom by hand is a factor on the film's own distance. It never moves or stops the
            //    narration, the film's own zoom carries on under it while it plays, and it is given back at the next skip.
            CellPause(); Seek(film.Segs[3].Start + 2f); yield return Frames(2);
            float t0 = CellTime; double d0 = m_CellD;
            CellZoom(0.25f); yield return Frames(5);
            bool held = Math.Abs(m_CellD - d0 * 0.25) < d0 * 1e-6 && Mathf.Abs(CellTime - t0) < 1e-4f;
            CellPlay(); yield return Frames(20);
            bool heldPlaying = Math.Abs(CellZoomFactor - 0.25) < 1e-9 && CellTime > t0 + 0.05f && CellPlaying && Math.Abs(m_CellD / CellZoomFactor - d0) > d0 * 1e-4;
            CellJump(1); yield return Frames(3);
            Check(held && heldPlaying && CellZoomFactor == 1.0, $"a zoom by hand does not move or stop the narration ({CellTime - t0:F2} s on), the film's own zoom carries on under it, and it is given back at the next skip");
            CellPause();

            // 4b. Motion is smooth: a skip across eight orders of magnitude glides, it never jumps.
            {
                Seek(film.Segs[0].Start + 1f); CellPause(); yield return Frames(2);
                double before = Math.Log(CellDistance); int si9 = Array.FindIndex(film.Segs, s => s.Id == "s9");
                CellSeek(film.Segs[si9].Start + film.Segs[si9].Dur * 0.9f);
                double maxStep = 0, last = before; int frames = 0; float until0 = Time.realtimeSinceStartup + 20f;
                while (m_CellEaseU < 1f && Time.realtimeSinceStartup < until0) { yield return null; double l = Math.Log(CellDistance); maxStep = Math.Max(maxStep, Math.Abs(l - last)); last = l; frames++; }
                yield return null;
                double total = Math.Abs(Math.Log(CellDistance) - before);
                Check(total > 12 && frames >= 5 && maxStep < total * 0.5 && Math.Abs(Math.Log(CellDistance) - Math.Log(m_CellD)) < 1e-6,
                    $"a skip from the body to the matrix glides: {total / Math.Log(10):F1} orders of magnitude over {frames} frames, the largest single step {maxStep / Math.Log(10):F2} (no jump), and it arrives");
            }

            // 4c. Angle is not time (owner, 0.2.54: "rotating takes control of the animation; the visuals lag behind the narration"):
            //     turning with both sticks (and zooming) during playback leaves the film clock and the voice advancing at the same
            //     rate as without, and together.
            {
                int li = 0; for (int i = 1; i < film.Segs.Length; i++) if (film.Segs[i].Dur > film.Segs[li].Dur) li = i;
                var sg = film.Segs[li];
                CellSetGuided(true); Seek(sg.Start + 0.5f); CellPlay();
                float until = Time.realtimeSinceStartup + 20f;
                while (CellVoiceTime < 0f && Time.realtimeSinceStartup < until) yield return null;
                bool voice = CellVoiceTime >= 0f;
                var calm = new float[3]; var turning = new float[3];
                // the same stretch of the sentence both times (it must not reach the next sentence, which gives the zoom back)
                float window = Mathf.Min(8f, sg.Dur * 0.4f) * CellRate;
                IEnumerator Measure(bool turn, float[] o)
                {
                    Seek(sg.Start + 0.5f); if (!CellPlaying) CellPlay();
                    void Sticks() { if (turn) CellSticks(new Vector2(0.9f, 0.35f), new Vector2(0.8f, 0.4f), Time.unscaledDeltaTime); }
                    for (int i = 0; i < 15 && CellTime < sg.Start + 1.5f; i++) { Sticks(); yield return null; }   // (the voice settles after the seek)
                    float a0 = CellTime, v0 = CellVoiceTime, r0 = Time.realtimeSinceStartup;
                    for (int i = 0; i < 400 && (i < 10 || CellTime < a0 + window); i++) { Sticks(); yield return null; }
                    float span = Mathf.Max(1e-3f, Time.realtimeSinceStartup - r0), v1 = CellVoiceTime;
                    o[0] = (CellTime - a0) / span; o[1] = v0 >= 0f && v1 >= 0f ? (v1 - v0) / span : -1f; o[2] = v1 >= 0f ? Mathf.Abs(v1 - CellTime) : -1f;
                }
                yield return Measure(false, calm);
                Quaternion user0 = m_CellUser;
                yield return Measure(true, turning);
                float turned = Quaternion.Angle(user0, m_CellUser);
                bool sameRate = Mathf.Abs(turning[0] - calm[0]) <= 0.08f * Mathf.Max(calm[0], 0.1f) && calm[0] > 0f;
                bool inSync = !voice || (turning[2] >= 0f && turning[2] < 0.25f && calm[2] < 0.25f && Mathf.Abs(turning[1] - turning[0]) <= 0.08f * Mathf.Max(turning[0], 0.1f));
                if (!voice) Debug.Log("[CubeSelfTest] NOTE the narration does not play on this device: angle versus time is checked on the film clock alone");
                Check(sameRate && inSync && turned > 20f && !CellGuided && CellPlaying && CellZoomFactor < 1.0,
                    $"turning by stick during playback (both sticks, {turned:F0} deg, and a zoom x{1.0 / CellZoomFactor:0.#}) leaves the film clock at {turning[0]:F3} s/s against {calm[0]:F3} without turning" +
                    (voice ? $"; the voice at {turning[1]:F3} s/s, {turning[2] * 1000f:F0} ms from the picture (still: {calm[2] * 1000f:F0} ms)" : "") + "; it switches to EXPLORE and never pauses");
                CellPause(); CellSetGuided(true);
            }

            // 4d. Only the TIME control moves the timeline: a backward scrub (the slider, playing) replays from there with the voice
            //     at that word and plays on in sync, again and again; scrubbing while paused moves both, and play resumes there.
            {
                CellSetGuided(true); int sBack = Mathf.Min(5, film.Segs.Length - 2), sf = Mathf.Min(9, film.Segs.Length - 1);
                Seek(film.Segs[sf].Start + 3f); CellPlay(); yield return Frames(20);
                float back = film.Segs[sBack].Speech + 0.4f; int good = 0; string why = "";
                for (int rep = 0; rep < 2; rep++)
                {
                    CellSeekFraction(back / film.Total); yield return Frames(2);
                    float t1 = CellTime, v1 = CellVoiceTime;
                    bool at = t1 >= back - 0.01f && t1 < back + 1f && film.SegAt(t1) == sBack && m_CellSeg == sBack;
                    string sub = CellSubtitleShown.Replace("\"", "").Split('\n')[0].Trim();
                    bool words = sub.Length > 0 && CellularFilm.Say(film.Segs[sBack].Text).Contains(sub);
                    bool vAt = v1 < 0f || Mathf.Abs(v1 - t1) < 0.25f;
                    yield return Frames(40);
                    float v2 = CellVoiceTime;
                    bool on = CellPlaying && CellTime > t1 + 0.05f && (v2 < 0f || Mathf.Abs(v2 - CellTime) < 0.25f);
                    if (at && words && vAt && on) good++; else why += $" [rep {rep}: at {t1:F2} seg {m_CellSeg}, voice {v1:F2} then {v2:F2} / film {CellTime:F2}, subtitle '{sub}']";
                }
                CellPause(); CellSeek(back - 1f); yield return Frames(3);
                bool pausedAt = Mathf.Abs(CellTime - (back - 1f)) < 1e-3f && (m_CellVoice == null || m_CellVoice.clip == null || Mathf.Abs(m_CellVoice.time * CellRate - CellTime) < 0.25f);
                CellPlay(); yield return Frames(30);
                bool resumes = CellPlaying && CellTime > back - 1f + 0.05f && (CellVoiceTime < 0f || Mathf.Abs(CellVoiceTime - CellTime) < 0.25f);
                Check(good == 2 && pausedAt && resumes, $"a backward scrub replays: twice from {CellularFilm.Clock(back)} while playing, the voice at the film's time and the subtitle that sentence's, then it plays on in sync; scrubbing while paused moves the voice too, and play resumes there{why}");
                CellPause();
            }

            // 4e. The time readout: time / total on the line over the view (the hand menu's is checked with the menu, 9).
            {
                Seek(film.Segs[2].Start + 1f); CellPause(); yield return Frames(3);
                string ro = CellTimeReadout;
                bool form = System.Text.RegularExpressions.Regex.IsMatch(ro, @"^\d+:\d\d / \d+:\d\d$") && ro.EndsWith(CellularFilm.Clock(film.Total));
                Check(form && CellTopLineShown.Contains(ro), $"the time readout '{ro}' (time / total) is on the line over the view");
            }

            // 4f. Framing: every sentence's subject fits inside the view region, GUIDED and in EXPLORE at five angles (where it stays
            //     at the centre), with its "in focus" text shown.
            IEnumerator FramingCheck(string fid)
            {
                var f = m_Cell; int subjects = 0, badG = 0, badE = 0, unlabelled = 0, backed = 0, shifted = 0; string firstBad = null; float worstG = 0f, worstE = 0f, worstOff = 0f;
                CellCueCamOn = false;   // (the sentences' own framing; the cue camera has its own check, 4g)
                var angles = new[] { Quaternion.identity, Quaternion.Euler(0f, 90f, 0f), Quaternion.Euler(35f, 180f, 0f), Quaternion.Euler(-60f, -50f, 0f), Quaternion.Euler(75f, 30f, 20f) };
                bool labels = CellLabels; if (!labels) CellToggleLabels();
                for (int i = 0; i < f.Segs.Length; i++)
                {
                    var s = CellSubjectOf(i); if (s == null) continue;
                    subjects++; if (s.Backed) backed++; if (s.Shifted) shifted++;
                    bool hasText = false; foreach (var g in s.Groups) if (f.FocusTexts.ContainsKey(g)) hasText = true;
                    float at = f.Segs[i].Start + f.Segs[i].Dur * 0.9f;
                    CellSetGuided(true); Seek(at); CellPause(); CellUpdateMatrices();
                    var (fg, _) = CellSubjectFit(i); worstG = Mathf.Max(worstG, fg);
                    if (fg > 1f) { badG++; firstBad = firstBad ?? $"{f.Segs[i].Id} GUIDED fills {fg:F2} of the half-view"; }
                    CellSetGuided(false);
                    foreach (var q in angles)
                    {
                        m_CellUser = q; Seek(at); CellUpdateMatrices();
                        var (fe, off) = CellSubjectFit(i); worstE = Mathf.Max(worstE, fe); worstOff = Mathf.Max(worstOff, off);
                        if (fe > 1f || off > 0.05f) { badE++; firstBad = firstBad ?? $"{f.Segs[i].Id} EXPLORE {q.eulerAngles}: fills {fe:F2}, {off:F2} off centre"; }
                    }
                    yield return null;   // one frame drawn at the last angle: the focus text
                    if (hasText && CellFocusTextsShown == 0) { unlabelled++; firstBad = firstBad ?? $"{f.Segs[i].Id}: no 'in focus' text at {m_CellUser.eulerAngles}"; }
                }
                m_CellUser = Quaternion.identity; CellCueCamOn = true; CellSetGuided(true); if (!labels) CellToggleLabels();
                Check(subjects > 0 && badG == 0 && badE == 0 && unlabelled == 0,
                    $"{fid}: framing: {subjects} of {f.Segs.Length} sentences name a subject ({backed} keys moved back, {shifted} also over to it); all of it inside the view region at every one - GUIDED at most {worstG:F2} of the half-view, EXPLORE at 5 angles at most {worstE:F2} and {worstOff:F2} off centre - with its 'in focus' text{(firstBad != null ? "; first miss: " + firstBad : "")}");
            }
            yield return FramingCheck(CellKrebs);

            // 4g. Narration-visual sync (SYNC.md; film.json cues / sync / behaviours.motion), for every staged film with cues:
            //  (a) the cue camera, every cue, no frames drawn: each ringed thing (ring, arrow) is framed between its cue and its end -
            //      GUIDED within 0.87 of the half-view (perf_model.mjs viewAt "guided+cues"), EXPLORE inside the view (the fill is a
            //      sphere round the target, so this holds at every angle of the viewer's);
            //  (b) the highlights, a bounded sample of the cues (one frame each): its ring on its ring's place, its glow, its callout,
            //      its tag beside the subtitle, or "..., ahead" before its level shows and its ring once it does;
            //  (c) the clock text over the view at every molecule sentence is behaviours.motion's own, never "drift slowed";
            //  (d) motion: in a held time scale nothing drifts and nothing tumbles; at 1 µs the small molecules walk and do not tumble.
            IEnumerator CueCheck(string fid)
            {
                var f = m_Cell; if (f == null || f.Id != fid) { Check(false, $"{fid}: cue check: the film is not the one playing"); yield break; }
                if (f.Cues.Length == 0) { Debug.Log($"[CubeSelfTest] NOTE {fid}: no narration cues in its film.json (cues are checked where the data has them)"); yield break; }
                var sw = System.Diagnostics.Stopwatch.StartNew(); int framesUsed = 0;
                f.ResolveCues();
                bool labelsWas = CellLabels; if (!labelsWas) CellToggleLabels();
                bool guidedWas = CellGuided, freezeWas = m_CellFreeze; var userWas = m_CellUser; m_CellUser = Quaternion.identity;
                const double FillG = 0.875, FillE = 1.0;
                // (a) the cue camera. Checked: every ring / arrow cue on a thing (sync_check.mjs round 2b frames them all, from the word or
                // from visible.from); Krebs cues on a ring that the port draws on its own geometry are counted and named, not failed.
                int camN = 0, gBad = 0, eBad = 0, reframes = 0, late = 0, extraN = 0, extraBad = 0; string firstG = null, firstE = null, extraFirst = null; double worstG = 0, worstE = 0, lagSum = 0;
                var explore = CellCamExplore();
                foreach (var c in f.Cues)
                {
                    if (c.CamMode == 1) reframes++;
                    if (c.ScreenOnly || (c.Highlight != "ring" && c.Highlight != "arrow") || c.Ring == null || !CellCueSphere(c)) continue;
                    // (sync round 2b: the data frame every ring and arrow cue - halo, own ring, from visible.from - so all are checked; but
                    // a Krebs cue whose exported ring is a halo the port places on its own geometry (PortRing: s5.6) is only noted)
                    bool core = !c.PortRing;
                    var s = f.Segs[c.SegIndex]; float t0 = Mathf.Max(c.T, c.VisFrom), t1 = Mathf.Min(c.Until, s.Start + s.Dur - 0.002f);
                    if (t1 <= t0) continue;
                    if (core) camN++; else extraN++;
                    double bestG = 1e9, bestE = 1e9; float at = -1f;
                    for (float t = t0; ; t = Mathf.Min(t1, t + 0.1f))
                    {
                        double fg = CellCueFillAt(f.CamGuided, c.SegIndex, t, true, c, out double dg), fe = CellCueFillAt(explore, c.SegIndex, t, false, c, out double de);
                        // (as sync_check.mjs: only while its level is at least half shown)
                        if (CellularFilm.AlphaOf(f.Levels[c.Ring.Fade], dg) >= 0.5f) { if (fg < bestG) bestG = fg; if (at < 0f && fg <= FillG) at = t; }
                        if (CellularFilm.AlphaOf(f.Levels[c.Ring.Fade], de) >= 0.5f && fe < bestE) bestE = fe;
                        if (t >= t1) break;
                    }
                    if (!core) { if (bestG > FillG) { extraBad++; extraFirst = extraFirst ?? $"{c.Id} '{c.Says}' (the port's own ring, not the exported one): at best {bestG:F2}"; } continue; }
                    if (at >= 0f) { lagSum += at - c.T; if (at - c.T > 3f) late++; }
                    if (bestG > FillG) { gBad++; worstG = Math.Max(worstG, bestG); firstG = firstG ?? $"{c.Id} '{c.Says}' {c.Highlight}: at best {bestG:F2} of the half-view GUIDED"; }
                    if (bestE > FillE) { eBad++; worstE = Math.Max(worstE, bestE); firstE = firstE ?? $"{c.Id} '{c.Says}': at best {bestE:F2} EXPLORE"; }
                }
                Check(gBad == 0, $"{fid}: cue camera GUIDED (viewAt guided+cues): {camN} ringed cues, every one framed within 0.87 of the half-view between its word and its end ({reframes} reframes; framed on average {(camN > 0 ? lagSum / Math.Max(1, camN - gBad) : 0):F2} s after the word, {late} more than 3 s after){(gBad > 0 ? $"; {gBad} NOT framed, worst {worstG:F2}, first: {firstG}" : "")}");
                Check(eBad == 0, $"{fid}: cue camera EXPLORE: the same {camN} cues inside the view at every angle (the viewer's own){(eBad > 0 ? $"; {eBad} outside, worst {worstE:F2}, first: {firstE}" : "")}");
                if (extraN > 0) Debug.Log($"[CubeSelfTest] NOTE {fid}: {extraN} ringed cues on a ring the port places on its own geometry - {extraBad} not framed by the data's cue camera{(extraFirst != null ? ", first: " + extraFirst : "")} (the data must use the port's ring: not checked)");

                // (b) the highlights, one frame per sampled cue (at most 30 a film: every kind first, up to 8 "ahead" ones, then evenly)
                var pick = new List<int>(); var kinds = new HashSet<string>();
                for (int k = 0; k < f.Cues.Length; k++) { var c = f.Cues[k]; string kd = c.Highlight + (c.ScreenOnly ? "/screen" : c.VisFrom >= 0 ? "/ahead" : c.Box ? "/box" : c.Panel ? "/panel" : c.FilmLabel != null ? "/label" : ""); if (kinds.Add(kd)) pick.Add(k); }
                for (int k = 0, na = 0; k < f.Cues.Length && na < 8; k++) if (f.Cues[k].VisFrom >= 0 && !pick.Contains(k)) { pick.Add(k); na++; }
                int stride = Math.Max(1, f.Cues.Length / Math.Max(1, 30 - pick.Count));
                for (int k = 0; k < f.Cues.Length && pick.Count < 30; k += stride) if (!pick.Contains(k)) pick.Add(k);
                pick.Sort();
                int sampled = 0, ok = 0, aheadOk = 0, aheadN = 0, ringOk = 0, screenOk = 0, glowOk = 0, labelOk = 0, arrowOk = 0, heldTags = 0, shots = 0; var bad = new StringBuilder();
                CellSetGuided(true);
                // At each sampled spoken word the guided presentation selects one semantic cue,
                // including after seeking backward. A cue may identify two forms named together.
                foreach (int k in pick)
                {
                    var c = f.Cues[k];
                    float atWord = c.T + Mathf.Min(0.01f, (c.Until - c.T) * 0.5f);
                    Seek(atWord); CellPause(); yield return null; yield return null;
                    int active = m_CueActiveN == 1 ? m_CueActive[0] : -1;
                    bool spoken = active >= 0 && f.Cues[active].T <= atWord && f.Cues[active].Until > atWord;
                    if (fid == CellKrebs && c.Id == "s12.5")
                        Check(m_CueActiveN == 0 && !m_CuePanelNow && f.HandoffWeight < 1f,
                            "S12 returns to the moving matrix during the narration about statistical flow");
                    else
                        Check(spoken && CellCuesShownCount > 0, $"{fid}: guided cue at {atWord:F3}s has a single active subject with a visible indication");
                }
                if (fid == CellKrebs)
                {
                    Seek(184.337f); CellPause(); yield return null;
                    var release = f.HandoffPosition;
                    bool atDonor = f.HandoffCargo.Count == 1 && (release - f.HandoffFrom).sqrMagnitude < 0.0001f;
                    Seek(185.25f); CellPause(); yield return null;
                    bool moving = f.HandoffTravel > 0.2f && f.HandoffTravel < 0.8f &&
                        f.HandoffDonor.Count == 1 && f.HandoffReceiver.Count == 1 && (f.HandoffPosition - release).sqrMagnitude > 0.1f;
                    Seek(186.45f); CellPause(); yield return null;
                    Check(atDonor && moving && f.HandoffCargo.Count == 1 && (f.HandoffPosition - f.HandoffTo).sqrMagnitude < 0.0001f,
                        "S12 shows one oxaloacetate releasing, moving between both visible enzymes, and arriving at citrate synthase");
                }
                CellSetGuided(false);
                bool Shown(int k, int how, out CellCueShown e) { for (int i = 0; i < CellCuesShownCount; i++) if (CellCuesShown[i].Cue == k && CellCuesShown[i].How == how) { e = CellCuesShown[i]; return true; } e = default; return false; }
                bool Any(int k) { for (int i = 0; i < CellCuesShownCount; i++) if (CellCuesShown[i].Cue == k) return true; return false; }
                bool ScreenTagShows(string text) { foreach (var t in m_CueScreens) if (t != null && t.gameObject.activeInHierarchy && t.text == text) return true; return false; }
                foreach (int k in pick)
                {
                    var c = f.Cues[k]; sampled++;
                    bool ahead = c.VisFrom >= 0f && c.VisFrom > c.T + 0.05f;
                    float ts = ahead ? c.T + 0.05f : c.T + Mathf.Min(0.35f, (c.Until - c.T) * 0.5f);
                    m_CellFreeze = true; Seek(ts); CellPause(); yield return null; yield return null; framesUsed += 2;
                    bool good; string why = "";
                    int fade = c.Ring != null ? c.Ring.Fade : c.FilmLabel != null ? c.FilmLabel.Fade : -1;
                    var lv = fade >= 0 ? f.Levels[fade] : null; bool levelShown = lv != null && lv.Vis && lv.Alpha >= 0.5f;
                    if (c.ScreenOnly) { good = Shown(k, CueScreen, out var e) && e.Text == c.ScreenText && ScreenTagShows(c.ScreenText); if (good) screenOk++; why = $"screen tag '{c.ScreenText}'"; }
                    else if (ahead && !levelShown)
                    {
                        aheadN++; good = Shown(k, CueAhead, out var e) && ScreenTagShows(c.AheadTag); why = $"'{c.AheadTag}' beside the subtitle";
                        // ... and its ring (or glow, label) once its level is shown
                        if (good && c.VisFrom + 0.15f < c.Until)
                        {
                            Seek(Mathf.Min(c.Until - 0.05f, c.VisFrom + 0.3f)); CellPause(); yield return null; yield return null; framesUsed += 2;
                            bool after = Any(k) && !Shown(k, CueAhead, out _);
                            if (!after) { good = false; why += ", then NOT replaced by its highlight once its level shows"; } else aheadOk++;
                        }
                        else if (good) aheadOk++;
                    }
                    else if (c.Box) { good = Shown(k, CueBox, out _); why = "the box edge lit"; }
                    else if (c.Panel) { good = Shown(k, CuePanel, out _); why = "the counter panel lit"; }
                    else if (c.FilmLabel != null && (c.Highlight == "label" || c.Ring == null))
                    { good = Shown(k, CueCallout, out _) || (Shown(k, CueScreen, out var e) && ScreenTagShows(c.TagLine)); if (good) labelOk++; why = $"its callout '{c.FilmLabel.Text}' lit (or its words beside the subtitle)"; }
                    else if (c.Ring != null && levelShown)
                    {
                        var M = m_CellLevelM[c.Ring.Frame]; Vector3 want = M.MultiplyPoint3x4(c.Ring.Pos);
                        bool ring = Shown(k, CueRing, out var e) && (e.At - want).magnitude < 1e-3f;
                        bool glow = Shown(k, CueGlow, out var g2) && (g2.At - want).magnitude < 1e-3f;
                        bool tag = Shown(k, CueTag, out var t2) && (t2.At - want).magnitude < 1e-3f;
                        bool screen = Shown(k, CueScreen, out _);   // (outside the view at this moment: the words beside the subtitle)
                        good = ring || glow || tag || screen;
                        if (ring) ringOk++; else if (glow) glowOk++; else if (tag) labelOk++; else if (screen) screenOk++;
                        if (c.HasArrow && f.Levels[f.SlabLevel].Vis) { if (Shown(k, CueArrow, out _)) arrowOk++; else if (!screen) { good = false; why = "its arrow"; } }
                        if (c.GlowDraws != null && c.Highlight == "glow") { bool lit = true; foreach (var d in c.GlowDraws) lit &= d.GlowNow >= 0.99f; if (!lit) { good = false; why += " (its draws not lit)"; } }
                        if (string.IsNullOrEmpty(why)) why = $"its ring on '{c.Ring.Frame}/{c.Ring.Pos}'";
                        foreach (var tt in m_CueTags) if (tt != null && tt.gameObject.activeInHierarchy && tt.text.Contains("held still")) { heldTags++; break; }
                        if (shots < 3 && ring) { shots++; Shot($"{fid}-cue-{c.Id}", 1280, 740); }
                    }
                    else { good = Any(k); if (c.GlowDraws != null) { bool lit = true; foreach (var d in c.GlowDraws) lit &= d.GlowNow >= 0.99f; good &= lit || c.Highlight != "glow"; if (lit) glowOk++; } why = "its glow / tag"; }
                    if (good) ok++; else bad.Append($" [{c.Id} '{c.Says}' {c.Highlight} at {ts:F2}: wanted {why}; shown {CellCuesShownCount}]");
                }
                Check(ok == sampled, $"{fid}: cue highlights: {ok} of {sampled} sampled cues (of {f.Cues.Length}) shown on their target at their time: {ringOk} rings, {glowOk} glows, {labelOk} labels, {arrowOk} arrows, {screenOk} tags beside the subtitle, {aheadOk} of {aheadN} named ahead of their level then ringed; {heldTags} protein tags say held still{(bad.Length > 0 ? ";" + bad : "")}");

                yield return HlCheck(fid, 2);   // (b2) the highlights are the things themselves: no bubble, a draw lit, the pulse, the picture
                CellSetGuided(true);

                // (c) the clock text (behaviours.motion) at every molecule sentence
                bool detailWasShown = CellPerfShown;
                if (!detailWasShown) CellTogglePerf();
                int clockN = 0, clockOk = 0, modeMismatch = 0; string clockBad = null;
                for (int i = 0; i < f.Segs.Length; i++)
                {
                    var s = f.Segs[i]; float t = s.Start + s.Dur * 0.85f;
                    if (CellularFilm.AlphaOf(f.Levels[f.SlabLevel], CellKeyOf(i, true).D) < 0.5f) continue;   // (no molecules at this sentence's key: no frame spent)
                    var sl = f.Levels[f.SlabLevel]; Seek(t); CellPause(); yield return null; framesUsed++;
                    if (!(sl.Vis && sl.Alpha > 0.5f)) continue;
                    clockN++; var mm = f.MotionNow; string top = CellTopLineShown;
                    bool okc = mm != null && mm.Clock.Length > 0 && top.Contains(mm.Clock) && !top.Contains("drift slowed");
                    if (f.MotionSegs != null && f.MotionSegs[i].Mode.Length > 0 && f.MotionSegs[i].Mode != f.MotionKey) modeMismatch++;
                    if (okc) clockOk++; else clockBad = clockBad ?? $"{s.Id}: '{top.Replace("\n", " / ")}' (mode {f.MotionKey})";
                }
                Check(clockN == 0 || clockOk == clockN, $"{fid}: the molecules' clock over the view is behaviours.motion's own at {clockOk} of {clockN} molecule sentences (never 'drift slowed'); the simulation's time scale differs from perSeg's at {modeMismatch}{(clockBad != null ? "; first miss: " + clockBad : "")}");

                if (!detailWasShown) CellTogglePerf();

                // (d) motion: step the film's own simulation headless (as CellularFrame does), the matrices read as drawn
                var mdraws = new List<CellularFilm.Draw>();
                if (f.Data) { foreach (var dp in f.DataPicks) if (dp.Ligand != null && !mdraws.Contains(dp.D)) mdraws.Add(dp.D); }
                else { if (f.MetDraws != null) mdraws.AddRange(f.MetDraws); mdraws.AddRange(f.ProductDraws.Values); }
                IEnumerator Motion(bool held, string[] res)
                {
                    int si = -1;
                    for (int i = 0; i < f.Segs.Length && si < 0; i++)
                    {
                        // (by the data first, without a frame: the molecules shown at the key, the time scale's rule)
                        if (CellularFilm.AlphaOf(f.Levels[f.SlabLevel], CellKeyOf(i, true).D) < 0.5f || f.MotionSegs == null || !f.MotionModes.TryGetValue(f.MotionSegs[i].Mode, out var want) || want.Held != held) continue;
                        var s = f.Segs[i]; Seek(s.Start + s.Dur * 0.6f); CellPause(); yield return null; framesUsed++;
                        var sl = f.Levels[f.SlabLevel]; var mm = f.MotionNow;
                        if (sl.Vis && sl.Alpha > 0.5f && mm != null && mm.Held == held && (f.Sim != null || !f.Data)) si = i;
                    }
                    if (si < 0) { res[0] = null; yield break; }
                    var prevP = new Dictionary<CellularFilm.Draw, Vector3[]>(); var prevR = new Dictionary<CellularFilm.Draw, Vector4[]>(); var prevN = new Dictionary<CellularFilm.Draw, int>();
                    int drift = 0, tumble = 0, moved = 0, pairs = 0; double sum2 = 0; bool tumbleSeg = f.MotionSegs != null && f.MotionSegs[si].Tumble;
                    float clock = 0f, dt = 1f / 72f;
                    for (int fr = 0; fr < 37; fr++)
                    {
                        CellMotionApply(); f.Show.FilmDt = dt; clock += dt;
                        if (f.Data) { f.Sim.Step(dt, f.Microseconds); f.Sim.Draw(clock, dt); } else { f.SimStep(dt); f.DrawSim(clock, dt); }
                        foreach (var d in mdraws)
                        {
                            int n = Mathf.Min(d.Count, d.Local.Length);
                            if (!prevP.TryGetValue(d, out var pp)) { prevP[d] = pp = new Vector3[d.Local.Length]; prevR[d] = new Vector4[d.Local.Length]; prevN[d] = 0; }
                            var pr = prevR[d]; int pn = prevN[d];
                            for (int i = 0; i < n; i++)
                            {
                                Vector3 p = d.Local[i].GetColumn(3); Vector4 r = d.Local[i].GetColumn(0) + d.Local[i].GetColumn(1) * 3f;
                                if (fr > 0 && i < pn)
                                {
                                    float dp = (p - pp[i]).magnitude; bool turned = (r - pr[i]).magnitude > 1e-4f; pairs++;
                                    if (held) { if (dp > 0f && dp < 1.0f) drift++; if (dp == 0f && turned && !tumbleSeg) tumble++; }
                                    else { if (dp > 0f) { moved++; sum2 += dp * dp; } if (dp < 8f && turned && !tumbleSeg) tumble++; }
                                }
                                pp[i] = p; pr[i] = r;
                            }
                            prevN[d] = n;
                        }
                    }
                    res[0] = f.Segs[si].Id; res[1] = $"{pairs} instance-steps, {drift} small drift steps, {tumble} turned in place, {moved} moved (rms {(moved > 0 ? Math.Sqrt(sum2 / moved) : 0):F2} nm per frame)";
                    // (instances are compared slot by slot: a molecule made or gone shifts the slots, so a stray pair is allowed - 0.5 % held,
                    // 2 % walking; before this change every molecule turned every frame and every held one drifted)
                    res[2] = (held ? drift * 200 <= pairs && tumble * 200 <= pairs : tumble * 50 <= pairs && moved > pairs / 2) && pairs > 0 ? "ok" : "bad";
                }
                var rh = new string[3]; var rw = new string[3];
                yield return Motion(true, rh); yield return Motion(false, rw);
                if (rh[0] != null) Check(rh[2] == "ok", $"{fid}: held time scale ({rh[0]}, '{f.MotionNow?.Key}'): nothing drifts, nothing tumbles - {rh[1]}");
                if (rw[0] != null) Check(rw[2] == "ok", $"{fid}: 1 µs per film second ({rw[0]}): the small molecules walk truly and do not tumble - {rw[1]}");
                if (rh[0] == null && rw[0] == null) Debug.Log($"[CubeSelfTest] NOTE {fid}: no molecule sentence to test the motion at");

                m_CellFreeze = freezeWas; m_CellUser = userWas; CellSetGuided(guidedWas); if (!labelsWas) CellToggleLabels();
                Debug.Log($"[CubeSelfTest] NOTE {fid}: cue check took {sw.Elapsed.TotalSeconds:F1} s ({framesUsed} frames drawn; {f.Cues.Length} cues, {sampled} drawn and checked, {camN} camera-checked)");
            }
            yield return CueCheck(CellKrebs);

            // 8b. Pointing at proteins and small molecules with the controller (owner, 0.2.54: "hovering proteins/molecules with the
            //     controller no longer shows them"). The SIMULATED right controller (XrHands.SimulateRightHand, the app's own input
            //     loop: CellularInput -> CellHand) is aimed at a known protein copy at a molecule sentence: the hover target is set
            //     with its tick and buzz; the trigger opens its card with every atom loaded (the surface steps aside) and the
            //     enlarged structure; then the same for a small molecule (its ball-and-stick structure on the card); then again
            //     after a turn by stick (EXPLORE). The clocks are held (molecules still) while it aims. One picture: <film>-pick.
            IEnumerator PickCheck(string fid)
            {
                var f = m_Cell; if (f == null || f.Id != fid) { Check(false, $"{fid}: pick check: the film is not the one playing"); yield break; }
                bool freezeWas = m_CellFreeze, guidedWas = CellGuided; var userWas = m_CellUser; m_CellFreeze = true;
                var eye = cam.transform;
                Vector3 HandPos() => eye.position + eye.right * 0.14f - Vector3.up * 0.22f + Vector3.ProjectOnPlane(eye.forward, Vector3.up).normalized * 0.12f;
                // The candidates: (world point, what CellTargetAt must return for it, key), nearest the box's centre first.
                var cands = new List<(float d, Vector3 w, Func<CellTarget, bool> isIt, string key)>();
                void Collect(bool protein)
                {
                    cands.Clear();
                    void Add(int frame, Vector3 lp, Func<CellTarget, bool> isIt, string key)
                    {
                        var b = m_CellLevelBox[frame].MultiplyPoint3x4(lp);
                        if (Mathf.Abs(b.x) > CellHalf * 0.9f || Mathf.Abs(b.y) > CellHalf * 0.9f || Mathf.Abs(b.z) > CellHalf * 0.9f) return;
                        cands.Add((b.magnitude, m_CellLevelM[frame].MultiplyPoint3x4(lp), isIt, key));
                    }
                    if (!f.Data)
                    {
                        if (protein) foreach (var p in f.Picks) { var pp = p; Add(f.SimFrame, p.Pos, t => t.Protein == pp, p.Key); }
                        else foreach (var m in f.Mols) { var mm = m; Add(f.SimFrame, m.P, t => t.Mol == mm, CellularFilm.Ccd[m.T]); }
                    }
                    else
                        foreach (var dp in f.DataPicks)
                        {
                            if ((dp.Protein != null) != protein) continue;
                            var d = dp.D; var dd = dp; int n = Mathf.Min(d.Count, d.Local.Length);
                            for (int i = 0; i < n; i++)
                            {
                                int ii = i; Vector3 lp = protein ? d.Local[i].MultiplyPoint3x4(d.Mesh.bounds.center) : (Vector3)d.Local[i].GetColumn(3);
                                Add(d.Frame, lp, t => t.Data == dd && t.Instance == ii, dp.Protein ?? dp.Ligand);
                            }
                        }
                    cands.Sort((a, b) => a.d.CompareTo(b.d));
                }
                // The first candidate the ray from the hand really reaches (nothing else nearer on the way).
                bool Find(bool protein, out Vector3 w, out string key)
                {
                    Collect(protein); w = default; key = null; var hp = HandPos(); int tries = 0;
                    foreach (var c in cands)
                    {
                        if (++tries > 400) break;
                        var t = CellTargetAt(new Ray(hp, (c.w - hp).normalized), 0.014f);
                        if (t != null && c.isIt(t)) { w = c.w; key = c.key; return true; }
                    }
                    return false;
                }
                IEnumerator Aim(Vector3 at)
                {
                    var hp = HandPos();
                    Hands.SimulateRightHand(hp, Quaternion.LookRotation(Vector3.up, -eye.forward)); yield return Frames(3);   // first away (a fresh hover)
                    Hands.SimulateRightHand(hp, Quaternion.LookRotation((at - hp).normalized, Vector3.up)); yield return Frames(4);
                }
                void Trigger() { var st = Hands.Right; st.Trigger = 1f; CellHand(m_RightCtl, m_CellGrabR, st, Hands.RightAim, Hands.RightAnchor, true, false); }
                // A sentence as the viewer sees it after a moment there: the simulation runs a few frames (its molecules are out),
                // what the film eases by sentence is at its value (the pentose film's haemoglobin crowd thins from 95 % to 14 %
                // opacity: held mid-ease by the frozen clock, it hid every sugar - films21), then the clocks are held for aiming.
                IEnumerator At(int i)
                {
                    m_CellFreeze = false; Seek(f.Segs[i].Start + f.Segs[i].Dur * 0.85f); CellPause(); f.CrowdNow = -1f;
                    yield return Frames(3); m_CellFreeze = true; yield return Frames(1);
                }

                // A molecule sentence with a protein and a small molecule both reachable in the view region.
                CellSetGuided(true); CellClearSelection();
                int seg = -1, segProtein = -1;
                for (int i = 0; i < f.Segs.Length; i++)
                {
                    yield return At(i);
                    var sl = f.Levels[f.SlabLevel]; if (!sl.Vis || sl.Alpha < 0.9f || !Find(true, out _, out _)) continue;
                    if (segProtein < 0) segProtein = i;
                    if (Find(false, out _, out _)) { seg = i; break; }
                }
                if (seg < 0) seg = segProtein;
                if (seg >= 0) yield return At(seg);
                string pickable = f.Data ? $"{f.DataPickProteins} protein draws and {f.DataPickMolecules} molecule draws pointable" : $"{f.Picks.Count} proteins and {f.Mols.Count} molecules pointable";
                if (seg < 0) { Check(false, $"{fid}: pick check: no molecule sentence with a protein reachable from the hand ({pickable})"); m_CellFreeze = freezeWas; m_CellUser = userWas; CellSetGuided(guidedWas); yield break; }
                string at = f.Segs[seg].Id;

                // The protein.
                for (int pass = 0; pass < 2; pass++)
                {
                    if (pass == 1)
                    {
                        // A turn by stick (left stick right and a little up): EXPLORE, the model turned; the same rules must hold.
                        CellClearSelection(); CellSticks(new Vector2(1f, 0.3f), Vector2.zero, 0.5f); CellSettle(); yield return Frames(3);
                    }
                    string when = pass == 0 ? "" : $" after a turn by stick ({(CellGuided ? "still GUIDED" : "EXPLORE")}, turned {Quaternion.Angle(Quaternion.identity, m_CellUser):F0} deg)";
                    if (!Find(true, out var pw, out var pkey)) { Check(false, $"{fid} {at}: pick check{when}: no protein reachable from the hand ({pickable})"); continue; }
                    int ticks0 = CellHoverTicks, buzz0 = CellHoverBuzzes, snd0 = CellHoverSounds, picks0 = CellPicks;
                    yield return Aim(pw);
                    bool hover = m_RightCtl.CellPointed != null && CellHoverWhat == pkey && CellHoverTicks > ticks0 && CellHoverBuzzes > buzz0 && (m_Muted || CellHoverSounds > snd0);
                    string hoverWas = $"pointed '{m_RightCtl.CellPointed ?? "nothing"}' ({CellHoverWhat}), ticks +{CellHoverTicks - ticks0}, buzz +{CellHoverBuzzes - buzz0}, sound +{CellHoverSounds - snd0}{(m_Muted ? " (muted)" : "")}";
                    Trigger();
                    float until = Time.realtimeSinceStartup + 25f; while (!CellAtomsShown && m_CellSel != null && Time.realtimeSinceStartup < until) yield return null;
                    yield return Frames(3);
                    string card = m_CellInfo ?? "";
                    bool opened = m_CellSel != null && m_CellSel.Pick.Key == pkey && CellPicks > picks0 && CellAtomsShown && CellAtomCount > 50 && m_CellSel.Pick.D.HiddenInstance == m_CellSel.Pick.Instance
                                  && (card.Contains("PDB") || card.Contains("AlphaFold")) && card.Contains("Source:") && card.Contains("Real size") && CellModelShown && m_CellSideRoot.gameObject.activeSelf;
                    Check(hover && opened, $"{fid} {at}: the controller pointed at the protein '{pkey}'{when}: hover {(hover ? "fires" : "MISSING")} ({hoverWas}); the trigger {(opened ? "opens" : "does NOT open")} its card with {CellAtomCount:N0} atoms loaded, the surface stepped aside, the enlarged structure beside it ('{card.Split('\n')[0]}')");
                    if (pass == 0)
                    {
                        var r0 = cam.transform.rotation; float fov0 = cam.fieldOfView;
                        cam.fieldOfView = 84f; cam.transform.rotation = r0 * Quaternion.Euler(0f, 24f, 0f); yield return Frames(2);
                        Shot($"{fid}-pick"); cam.transform.rotation = r0; cam.fieldOfView = fov0;
                    }
                }

                // A small molecule.
                CellClearSelection(); m_CellUser = Quaternion.identity; CellSetGuided(true); yield return At(seg);
                bool molFound = Find(false, out var mw, out var mkey);
                // (the simulation moves the molecules between two visits to a sentence: the one found above can have drifted out of
                //  reach by now (pentose q6: films29, v0258). Look again there, then in the later sentences; one must still be found.)
                for (int i = seg; !molFound && i < f.Segs.Length; i++)
                {
                    yield return At(i);
                    var sl = f.Levels[f.SlabLevel]; if (!sl.Vis || sl.Alpha < 0.9f) continue;
                    molFound = Find(false, out mw, out mkey); if (molFound) { seg = i; at = f.Segs[i].Id; }
                }
                if (!molFound) Check(false, $"{fid} {at}: pick check: no small molecule reachable from the hand ({pickable})");
                else
                {
                    int ticks0 = CellHoverTicks, buzz0 = CellHoverBuzzes, picks0 = CellPicks;
                    // As a hand aims (owner, 0.2.58: small molecules could not be selected on the headset; the exact ray above
                    // always could): 1.2 degrees off the molecule (beyond the old 0.8 / 0.4 deg rule), held 4 frames, then a
                    // tremor of up to 0.4 deg every frame for 32 frames while the simulation moves the molecules (the sentence
                    // held: no wall clock decides where the film is), and the trigger then. The aim follows the molecule (as an
                    // eye and hand do), so how far it drifts per frame does not matter; the offset side is one where, the clock
                    // held, nothing else is nearer the ray (a crowd may rightly win the hover; that is not what is tested).
                    var hp0 = HandPos(); var rnd = new System.Random(fid.GetHashCode());
                    CellularFilm.DataPick tdp = null; CellularFilm.Molecule tmol = null; Vector3 last = mw;
                    Vector3 MolNow()
                    {
                        if (tmol != null) return last = m_CellLevelM[f.SimFrame].MultiplyPoint3x4(tmol.P);
                        if (tdp == null) return last;
                        var d = tdp.D; var M = m_CellLevelM[d.Frame]; float bd = float.MaxValue; Vector3 bw = last; int n = Mathf.Min(d.Count, d.Local.Length);
                        for (int i = 0; i < n; i++) { Vector3 w = M.MultiplyPoint3x4(d.Local[i].GetColumn(3)); float dd = (w - last).sqrMagnitude; if (dd < bd) { bd = dd; bw = w; } }
                        return last = bw;   // (the nearest copy of the same molecule to where it was: copies are rewritten every frame)
                    }
                    Vector3 Off(Vector3 to, Vector3 side, float deg) { var a = (to - hp0).normalized; return Quaternion.AngleAxis(deg, Vector3.Cross(a, side).normalized) * a; }
                    // (Find left the molecule candidates in cands, nearest the box's centre first: the first the exact ray reaches
                    //  and that also wins from 1.2 deg off on one side, with nothing else nearer that ray)
                    Vector3 offSide = Vector3.right; bool sideFree = false; int sideTries = 0;
                    foreach (var c in cands)
                    {
                        if (++sideTries > 400) break;
                        var te = CellTargetAt(new Ray(hp0, (c.w - hp0).normalized), 0.014f); if (te == null || !c.isIt(te)) continue;
                        var tdpC = te.Data; var tmolC = te.Mol;
                        Vector3 a0 = (c.w - hp0).normalized, ex = Vector3.Cross(a0, Vector3.up).normalized, ey = Vector3.Cross(ex, a0).normalized;
                        foreach (var sd in new[] { ex, -ex, ey, -ey })
                        {
                            var tt = CellTargetAt(new Ray(hp0, Off(c.w, sd, 1.2f)), CellMolCone);
                            if (tt == null || !c.isIt(tt)) continue;
                            // (m2, 18 Nov: and at the tremor's eight extremes round that aim, a hand that held it keeps it - the app's own
                            //  rule, its x1.8 stickiness included. Where another molecule is clearly nearer one of those rays, the app is
                            //  right to take it: that side is not one where "nothing else is nearer", which is what this check needs.)
                            Vector3 dc = Off(c.w, sd, 1.2f), px = Vector3.Cross(dc, Vector3.up).normalized; bool holds = true;
                            for (int q = 0; q < 8 && holds; q++)
                            {
                                CellForgetStick(1); CellTargetAt(new Ray(hp0, dc), CellMolCone, 1);
                                var dq = Quaternion.AngleAxis(0.4f, Quaternion.AngleAxis(q * 45f, dc) * px) * dc;
                                var tq = CellTargetAt(new Ray(hp0, dq), CellMolCone, 1); holds = tq != null && c.isIt(tq);
                            }
                            CellForgetStick(1);
                            if (holds) { offSide = sd; sideFree = true; break; }
                        }
                        if (sideFree) { mw = c.w; mkey = c.key; last = mw; tdp = tdpC; tmol = tmolC; break; }
                    }
                    Hands.SimulateRightHand(hp0, Quaternion.LookRotation(Vector3.up, -eye.forward)); yield return Frames(3);   // first away (a fresh hover)
                    // (m1/m2, 18 Nov: with the clocks running the molecules walk, and a walking molecule passes behind a protein's
                    //  middle, where the app rightly gives the ray to the protein - 15 of 32 frames at pentose q6, 42 of 44 at et6 - so
                    //  "kept while moving" failed on what was hidden, not on the hand. The clocks are now held while the hand trembles:
                    //  what is proven is the hand - 1.2 deg off, a fresh 0.4 deg tremor every frame, 32 frames, the side chosen so that
                    //  no other molecule is clearly nearer any ray of that tremor - not the molecules' walk.)
                    m_CellFreeze = true; int hoverFrames = 0; bool hoverLast = false; var lost = new List<string>();
                    for (int k = 0; k < 36; k++)
                    {
                        Vector3 at3 = MolNow(), dirK = Off(at3, offSide, 1.2f);
                        if (k >= 4) { var perp = Quaternion.AngleAxis((float)rnd.NextDouble() * 360f, dirK) * Vector3.Cross(dirK, Vector3.up).normalized; dirK = Quaternion.AngleAxis((float)rnd.NextDouble() * 0.4f, perp) * dirK; }
                        Hands.SimulateRightHand(hp0, Quaternion.LookRotation(dirK, Vector3.up)); yield return null;
                        if (k < 4) continue;
                        hoverLast = CellHoverWhat == mkey && m_RightCtl.CellPointed != null; if (hoverLast) hoverFrames++; else if (lost.Count < 3) lost.Add($"frame {k}: '{CellHoverWhat}'");
                    }
                    m_CellFreeze = true;
                    bool hover = hoverLast && CellHoverWhat == mkey && CellHoverTicks > ticks0 && CellHoverBuzzes > buzz0 && !string.IsNullOrEmpty(CellHoverName);
                    {   // the hover ring and its name on the molecule, before the trigger (the -pick-molecule picture is after it)
                        var r0 = cam.transform.rotation; float fov0 = cam.fieldOfView;
                        cam.fieldOfView = 84f; cam.transform.rotation = r0 * Quaternion.Euler(0f, 24f, 0f); yield return Frames(1);
                        Shot($"{fid}-pick-hover"); cam.transform.rotation = r0; cam.fieldOfView = fov0; yield return Frames(1);
                        // and close: the eye turned to the molecule, a narrow view (the ring and its name, readable)
                        cam.transform.rotation = Quaternion.LookRotation((MolNow() - cam.transform.position).normalized, Vector3.up) * Quaternion.Euler(-9f, 0f, 0f); cam.fieldOfView = 20f; yield return Frames(1);   // (Shot looks 9 deg down)
                        Shot($"{fid}-pick-hover-close", 1280, 740); cam.transform.rotation = r0; cam.fieldOfView = fov0; yield return Frames(1);
                    }
                    Check(hoverFrames >= 29 && hoverLast && sideFree, $"{fid} {at}: the small molecule '{mkey}' keeps its hover ring and name ('{CellHoverName}') with the hand 1.2 deg off and a fresh 0.4 deg tremor every frame (clocks held): {hoverFrames} of 32 frames (29 wanted, and the last){(lost.Count > 0 ? "; lost: " + string.Join(", ", lost) : "")}{(sideFree ? "" : "; no side 1.2 deg off it (and 0.4 deg round that) was free of nearer molecules")}");
                    Trigger(); yield return Frames(3);
                    string card = m_CellInfo ?? "";
                    bool opened = CellPickedLigand == mkey && CellPicks > picks0 && CellModelShown && card.Contains("small molecule") && card.Contains("heavy atoms") && card.Contains("Source:");
                    Check(hover && opened, $"{fid} {at}: the controller pointed at the small molecule '{mkey}': hover {(hover ? "fires" : "MISSING")}; the trigger {(opened ? "shows" : "does NOT show")} its ball-and-stick structure with its card ('{card.Split('\n')[0]}')");
                    if (opened) { var r0 = cam.transform.rotation; cam.transform.rotation = r0 * Quaternion.Euler(0f, 24f, 0f); float fov0 = cam.fieldOfView; cam.fieldOfView = 84f; yield return Frames(2); Shot($"{fid}-pick-molecule"); cam.transform.rotation = r0; cam.fieldOfView = fov0; }
                }
                Hands.SimulateRightHand(HandPos(), Quaternion.LookRotation(Vector3.up, -eye.forward)); yield return Frames(2);
                Hands.StopSimulateRight(); CellClearSelection(); m_CellUser = userWas; CellSetGuided(guidedWas); m_CellFreeze = freezeWas; yield return Frames(2);
            }

            // 5. The grab: the box keeps its offset to the hand, turns with the hand's yaw, never snaps; the right grip turns the model only.
            {
                var grip = new GameObject("cell grip").transform; grip.position = m_CellBoxPos + new Vector3(-0.5f, -0.2f, -0.6f); grip.rotation = Quaternion.Euler(20f, 10f, 0f);
                var hs = new XrHands.HandState { Tracked = true, Grip = 1f }; var hc = new HandCtl { Left = true }; var g = new CellGrab();
                Vector3 b0 = m_CellBoxPos; Quaternion r0 = m_CellBoxRot;
                CellHand(hc, g, hs, grip, grip, false, true);
                bool noSnap = m_CellBoxPos == b0 && m_CellBoxRot == r0 && g.Active;
                grip.position += new Vector3(0.2f, 0.1f, 0.05f); CellHand(hc, g, hs, grip, grip, false, false);
                float moved = Vector3.Distance(m_CellBoxPos, b0 + new Vector3(0.2f, 0.1f, 0.05f));
                grip.rotation = Quaternion.Euler(20f, 40f, 0f); CellHand(hc, g, hs, grip, grip, false, false);
                float yaw = Mathf.DeltaAngle(r0.eulerAngles.y, m_CellBoxRot.eulerAngles.y);
                float offKept = Mathf.Abs(Vector3.Distance(m_CellBoxPos, grip.position) - Vector3.Distance(b0, grip.position - new Vector3(0.2f, 0.1f, 0.05f)));
                hs.Grip = 0f; CellHand(hc, g, hs, grip, grip, false, false);
                Check(noSnap && moved < 1e-4f && Mathf.Abs(yaw - 30f) < 0.5f && offKept < 1e-4f && !g.Active,
                    $"left grip: no snap on grab, the box follows the hand 1:1 ({moved * 1000f:F2} mm off), turns with its yaw ({yaw:F1} deg for 30) and keeps its offset");
                var hr = new HandCtl(); var gr = new CellGrab(); hs.Grip = 1f; Vector3 b1 = m_CellBoxPos; Quaternion r1 = m_CellBoxRot;
                CellHand(hr, gr, hs, grip, grip, false, true);
                grip.rotation = Quaternion.Euler(20f, 100f, 0f); CellHand(hr, gr, hs, grip, grip, false, false);
                float turned = Quaternion.Angle(Quaternion.identity, m_CellUser);
                hs.Grip = 0f; CellHand(hr, gr, hs, grip, grip, false, false);
                Check(turned > 30f && m_CellBoxPos == b1 && m_CellBoxRot == r1, $"right grip: turns the model ({turned:F0} deg), the box stays");
                foreach (var c in new[] { hc, hr }) if (c.Ray != null) Destroy(c.Ray.gameObject);
                Destroy(grip.gameObject);
                CellResetBox(); yield return Frames(2);
            }

            // 6. Along the narration: each level in its box, with its subtitle, callouts, focus ring and cost. Shots from the eye.
            //    GUIDED: the film's own angles (films10: the stops had run in EXPLORE, holding whatever angle the checks before left).
            CellSetGuided(true);
            int cutAnchors = 0; string firstCut = null;
            void CountCutAnchors(string where)
            {
                foreach (var (text, at) in CellCalloutAnchors)
                {
                    var lb = m_Cell.Labels.Find(x => x.Text == text);
                    if (lb != null && CellCutAway(at, lb.Frame, lb.Fade)) { cutAnchors++; firstCut = firstCut ?? $"'{text}' at {where}"; }
                }
            }
            (string id, string level, string name)[] stops =
            {
                ("s1", "Body", "01-body"), ("s2", "Body", "02-vastus"), ("s3", "Fascicles", "03-fascicles"), ("s4", "Muscle fibres", "04-fibres"),
                ("s5", "Inside the fibre", "05-cell"), ("s7", "Mitochondrion", "07-mitochondrion"), ("s8", "Matrix & crista membrane", "08-enzymes"),
                ("s9", "Matrix & crista membrane", "09-diffusion-us"), ("s11", "Matrix & crista membrane", "11-reactions-ms"), ("s15", "Matrix & crista membrane", "15-atp-synthase"),
            };
            var bench = new StringBuilder("level\tsentence\tbox_real\ttriangles\tdraws\tinstances\tblended_draws\tfilm_main_thread_ms\trender_ms_alpha1_way\trender_ms_now\trender_ms_shed1\trender_ms_shed2\trender_ms_shed3\n");
            double empty = RenderMs();   // (the film paused on its first frame is measured below; this is the camera with nothing of the film's 3D in front of it)
            double worstRatio = 0, sumOld = 0, sumNew = 0;
            foreach (var (id, level, name) in stops)
            {
                int si = Array.FindIndex(film.Segs, s => s.Id == id); var seg = film.Segs[si];
                Seek(seg.Start + seg.Dur * 0.9f); CellPause();
                yield return Frames(4);
                CountCutAnchors(id);
                if (id == "s11") { CellPlay(); yield return Frames(90); CellPause(); }   // let some reactions happen
                // main-thread cost of the film's own frame, and the editor's whole frame (not a headset number)
                double ms = 0; float frame = 0; const int N = 30;
                for (int i = 0; i < N; i++)
                {
                    yield return null;
                    long a = System.Diagnostics.Stopwatch.GetTimestamp(); CellularFrame(1f / 72f); long b = System.Diagnostics.Stopwatch.GetTimestamp();
                    ms += (b - a) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; frame += Time.unscaledDeltaTime * 1000f;
                }
                ms /= N; frame /= N;
                var lv = film.InfoAt(m_CellSD);
                int tris = CellTriangles, draws = CellDrawCalls, inst = CellInstances, blended = CellBlendedDraws;
                // the same view drawn the alpha1 way and now, and with each step of detail shed
                // (measured in turn, three times, best of each: the machine's other work drifts between two single measurements)
                double msOld = 1e9, msNew = 1e9;
                for (int rep = 0; rep < 5; rep++)   // (best of 5: this machine is shared and busy; 3 let one slow old-way sample pass for its time, films17)
                {
                    CellLegacyDraw = true; yield return null; yield return null; msOld = Math.Min(msOld, RenderMs());
                    CellLegacyDraw = false; yield return null; yield return null; msNew = Math.Min(msNew, RenderMs());
                }
                if (msNew > msOld * 1.45 + 3)
                {
                    // where the difference comes from (a NOTE): the same picture with the faint-level depth pass off, with batch L2 off
                    bool fd = CellFadeDepth, l2w = CellL2; double noFade = 1e9, noL2 = 1e9, old2 = 1e9, new2 = 1e9;
                    for (int rep = 0; rep < 3; rep++)
                    {
                        CellFadeDepth = false; yield return null; yield return null; noFade = Math.Min(noFade, RenderMs()); CellFadeDepth = fd;
                        CellL2 = false; yield return null; yield return null; noL2 = Math.Min(noL2, RenderMs()); CellL2 = l2w;
                        CellLegacyDraw = true; yield return null; yield return null; old2 = Math.Min(old2, RenderMs()); CellLegacyDraw = false;
                        yield return null; yield return null; new2 = Math.Min(new2, RenderMs());
                    }
                    Debug.Log($"[CubeSelfTest] NOTE {id}: software render again {new2:F0} ms now, {old2:F0} ms the alpha1 way; {noFade:F0} ms with the faint-level depth pass off, {noL2:F0} ms with batch L2 off (spatial chunks)");
                }
                double[] shed = new double[3];
                for (int k = 1; k <= 3; k++) { CellSetShed(k); yield return null; yield return null; shed[k - 1] = RenderMs(); }
                CellSetShed(0); yield return null;
                sumOld += msOld; sumNew += msNew; worstRatio = Math.Max(worstRatio, msNew / Math.Max(msOld, 1e-3));
                bench.Append($"{lv.Name}\t{id}\t{CellularFilm.UnitStr(CellBoxRealSize)}\t{tris}\t{draws}\t{inst}\t{blended}\t{ms:F2}\t{msOld:F0}\t{msNew:F0}\t{shed[0]:F0}\t{shed[1]:F0}\t{shed[2]:F0}\n");
                Debug.Log($"[CellularBench] {id} {lv.Name}: view = {CellularFilm.UnitStr(CellBoxRealSize)}, {tris} triangles, {draws} draws ({blended} blended), {inst} instances, film main thread {ms:F2} ms; " +
                          $"software render of one 1280 x 720 picture: {msOld:F0} ms the alpha1 way, {msNew:F0} ms now, {shed[0]:F0} / {shed[1]:F0} / {shed[2]:F0} ms with detail shed 1 / 2 / 3 (camera alone {empty:F0} ms; editor, not a headset)");
                // (the depth-first pass sends the large solids twice: vertex work this software renderer charges in full, a headset's GPU hardly)
                Check(msNew <= msOld * 1.45 + 3, $"{id}: one picture costs little more to draw than the alpha1 way even where it saves nothing ({msNew:F0} ms against {msOld:F0} ms, software renderer)");
                yield return null; float cover = Coverage();
                Check(cover > 0.02f, $"{id}: the level is really drawn inside the box ({cover * 100f:F0} % of the box's middle is not background)");
                Check(lv.Name == level && CellTriangles > 500 && CellTriangles < 330000 && CellSubtitleShown.Length > 0,
                    $"{id}: level '{lv.Name}', box = {CellularFilm.UnitStr(CellBoxRealSize)} in reality, {CellTriangles / 1000}k triangles in {CellDrawCalls} draw calls, {CellCalloutsShown} callouts, {CellRingsShown} focus rings, subtitle '{CellSubtitleShown.Replace("\n", " / ")}'");
                yield return null; Shot(name);
            }
            // The row of stage cubes in Krebs too (owner, 0.2.58: "a square zooming on mitochondria while the whole human is shown";
            // the data films' check, 9-, has no Krebs): every sentence, in order and again after a seek from the deepest one - the
            // row at the sentence's stage, no cube of a deeper stage beside it, the square into the box the stage just above it.
            // Pictures with the row at s1, s3, s8 and the last sentence (the return to the body).
            {
                var wrongK = new List<string>(); int stopsK = 0, deepK = 0;
                for (int i = 1; i < film.Segs.Length; i++)
                    if (film.Keys.TryGetValue(film.Segs[i].Id, out var ki) && film.Keys.TryGetValue(film.Segs[deepK].Id, out var kd) && ki.D < kd.D) deepK = i;
                for (int pass = 0; pass < 2; pass++)
                    for (int i = 0; i < film.Segs.Length; i++)
                    {
                        var sg = film.Segs[i];
                        if (pass == 1) { Seek(film.Segs[deepK].Start + film.Segs[deepK].Dur * 0.85f); CellPause(); yield return Frames(2); }
                        Seek(sg.Start + sg.Dur * 0.85f); CellPause(); CellStageSnap = true; yield return Frames(3); stopsK++;
                        int st = film.StageOf(sg.Id); string why = null;
                        if (st >= 0 && CellStageNow != st) why = $"the row is at stage {CellStageNow}, the sentence at {st}";
                        else if ((CellStageMask >> Mathf.Max(0, CellStageNow)) != 0) why = $"a cube of a deeper stage stands beside it (mask {CellStageMask}, stage {CellStageNow})";
                        else if (CellStageIntoBox >= 0 && CellStageIntoBox != CellStageNow - 1) why = $"the square of stage {CellStageIntoBox} is wired into the box at stage {CellStageNow}";
                        if (why != null && wrongK.Count < 6) wrongK.Add($"{sg.Id}{(pass == 1 ? " after a seek from " + film.Segs[deepK].Id : "")} (box {CellularFilm.UnitStr(CellBoxRealSize)}): {why}");
                        if (pass == 0 && (sg.Id == "s1" || sg.Id == "s3" || sg.Id == "s8" || i == film.Segs.Length - 1))
                        {
                            var r0 = cam.transform.rotation; float fov0 = cam.fieldOfView;
                            cam.fieldOfView = 80f; cam.transform.rotation = r0 * Quaternion.Euler(-12f, 0f, 0f); yield return Frames(1);
                            Shot($"krebs-row-{sg.Id}", 960, 900); cam.transform.rotation = r0; cam.fieldOfView = fov0;
                        }
                    }
                Seek(film.Segs[film.Segs.Length - 1].Start + film.Segs[film.Segs.Length - 1].Dur * 0.85f); CellPause(); CellStageSnap = true; yield return Frames(3);
                bool bodyAlone = film.StageOf(film.Segs[film.Segs.Length - 1].Id) != 0 || CellStagesShown == 0 && CellStageIntoBox < 0;
                Check(film.Stages.Length >= 3 && wrongK.Count == 0 && bodyAlone, $"krebs: the row of stage cubes is at the narration's scale at all {stopsK} stops (every sentence, in order and after a seek from {film.Segs[deepK].Id}; {film.Stages.Length} stages); back at the body at {film.Segs[film.Segs.Length - 1].Id} the box stands alone ({CellStagesShown} cubes)" + (wrongK.Count > 0 ? "; WRONG: " + string.Join("; ", wrongK) : ""));
                Seek(film.Segs[0].Start + 0.2f); CellPause(); yield return Frames(3);
            }
            // A label never points at what is cut away: at the mitochondrion (opened along its length) from five angles, and at
            // every stop above. "outer membrane" stands on the kept half.
            {
                int si7 = Array.FindIndex(film.Segs, s => s.Id == "s7"); float at7 = film.Segs[si7].Start + film.Segs[si7].Dur * 0.9f;
                int outerShown = 0, views = 0;
                foreach (var q in new[] { Quaternion.identity, Quaternion.Euler(0f, 90f, 0f), Quaternion.Euler(0f, 180f, 0f), Quaternion.Euler(60f, 0f, 0f), Quaternion.Euler(-70f, 40f, 0f) })
                {
                    if (q != Quaternion.identity) { CellSetGuided(false); m_CellUser = q; }
                    Seek(at7); CellPause(); yield return Frames(3); views++;
                    CountCutAnchors("s7 " + (q == Quaternion.identity ? "GUIDED" : "EXPLORE " + q.eulerAngles));
                    foreach (var (text, _) in CellCalloutAnchors) if (text == "outer membrane") outerShown++;
                }
                m_CellUser = Quaternion.identity; CellSetGuided(true);
                Check(cutAnchors == 0 && outerShown > 0, $"no callout points into a cut-away part (the opened half of the mitochondrion, the organ in front of the cut): {cutAnchors} at the ten stops and {views} views of the mitochondrion; 'outer membrane' shown in {outerShown} of them{(firstCut != null ? "; first: " + firstCut : "")}");
            }
            // Pixel work along the whole film (owner, 16 Nov: "FPS must never go below 72", 40-50 seen about 50-55 s in): every 2 s,
            // how many layers of the film are SHADED per pixel of the picture, with the depth-first pass and without it. This is a
            // device-independent measure of fill work; it is not a headset frame rate.
            {
                var prof = new StringBuilder("t_s\tlevel\ttriangles\tdraws\tblended_draws\tlayers_per_pixel\tlayers_without_depth_first\tsoftware_render_ms\n");
                double Layers()
                {
                    const int W = 480, Hh = 270;
                    var rt = new RenderTexture(W, Hh, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear); var bg0 = cam.backgroundColor;   // (linear: an sRGB target read 1 layer as 6, 4 as 12 - films12) cam.backgroundColor = Color.black;
                    // The film alone: the panels, pictures and label text beside it are drawn with ordinary shaders, whose own colour
                    // (a green micrograph, a stage picture) would be read here as dozens of layers. They are hidden for this one render.
                    bool uiWas = m_CellUi != null && m_CellUi.gameObject.activeSelf; if (uiWas) m_CellUi.gameObject.SetActive(false); bool cardWas = CellCardsHide();
                    var calloutsOn = new List<GameObject>(); foreach (var c in m_CellCallouts) if (c != null && c.gameObject.activeSelf) { calloutsOn.Add(c.gameObject); c.gameObject.SetActive(false); }
                    foreach (var c in m_CellFocusTexts) if (c != null && c.gameObject.activeSelf) { calloutsOn.Add(c.gameObject); c.gameObject.SetActive(false); }
                    CellSetCount(true); cam.targetTexture = rt; cam.Render(); CellSetCount(false);
                    if (uiWas) m_CellUi.gameObject.SetActive(true); foreach (var g in calloutsOn) g.SetActive(true); CellCardsRestore(cardWas);
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    var t = new Texture2D(W, Hh, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, W, Hh), 0, 0); t.Apply();
                    RenderTexture.active = prev; cam.targetTexture = null; cam.backgroundColor = bg0;
                    var px = t.GetPixels32(); long sum = 0; foreach (var c in px) sum += c.g;
                    Destroy(t); rt.Release(); Destroy(rt);
                    return sum / 255.0 * 32.0 / px.Length;
                }
                double worstL = 0, worstOff = 0, worstM = 0; float worstT = 0; string worstLv = "";
                for (float tt = 1f; tt < film.Total; tt += 2f)
                {
                    Seek(tt); CellPause(); yield return null; yield return null;
                    double on = Layers(); CellZFirst = false; yield return null; double off = Layers(); CellZFirst = true; yield return null;
                    double rms = RenderMs(); var lvp = film.InfoAt(m_CellSD);
                    prof.Append($"{tt:F0}\t{lvp.Name}\t{CellTriangles}\t{CellDrawCalls}\t{CellBlendedDraws}\t{on:F2}\t{off:F2}\t{rms:F0}\n");
                    var slabLv = film.Levels[CellularFilm.FadeSlab];
                    if (slabLv.Vis && slabLv.Alpha > 0.02f) worstM = Math.Max(worstM, on);   // (the cross-fade into the matrix already draws its membranes)
                    else if (on > worstL) { worstL = on; worstT = tt; worstLv = lvp.Name; }
                    worstOff = Math.Max(worstOff, off);
                }
                File.WriteAllText($"{prefix}-cellular-profile.tsv", prof.ToString());
                Debug.Log($"[CellularBench] pixel work along the film: worst {worstL:F2} shaded layers per pixel at {worstT:F0} s ({worstLv}), {worstOff:F2} anywhere without the depth-first pass; among the matrix's membranes {worstM:F2}");
                Check(worstL <= CellLayerBudget && worstM <= CellLayerBudgetMatrix, $"pixel work along the whole film: at most {worstL:F2} shaded layers per pixel in the solid levels (limit {CellLayerBudget:F1}; at {worstT:F0} s, {worstLv}) and {worstM:F2} among the matrix's membranes (limit {CellLayerBudgetMatrix:F1}); a fill measure, not a headset frame rate");
                Seek(0f);
            }
            // The same pixel measure as the films read from data, per sentence and through the zooms (AnatomyCubeCellularCost.cs).
            { CellSetGuided(true); var sr = new CellShadeResult(); yield return CellShadeMeasure(prefix, cam, HasArg("-cellDrawCost"), sr, HasArg("-cellShadeDense")); CellShadeCheck(CellKrebs, sr); CellSetGuided(false); Seek(0f); }
            bench.Append($"camera alone (nothing of the film in view)\t-\t-\t0\t0\t0\t0\t0\t{empty:F0}\t{empty:F0}\t\t\t\n");
            File.WriteAllText($"{prefix}-cellular-bench.tsv", bench.ToString());
            Check(sumNew < sumOld * 0.8, $"over the ten stops the pictures cost {sumNew:F0} ms to draw against {sumOld:F0} ms the alpha1 way ({100 * (1 - sumNew / sumOld):F0} % less; software renderer, like for like)");
            // The guard: shedding really removes work, in steps.
            {
                int si8 = Array.FindIndex(film.Segs, s => s.Id == "s8"); Seek(film.Segs[si8].Start + film.Segs[si8].Dur * 0.9f); CellPause(); yield return Frames(3);
                int d0s = CellDrawCalls, t0s = CellTriangles; CellSetShed(2); yield return Frames(2); int d2s = CellDrawCalls, t2s = CellTriangles; CellSetShed(3); yield return Frames(2); int c3 = CellCalloutsShown; CellSetShed(0); yield return Frames(2);
                Check(d2s < d0s && t2s < t0s && c3 == 0, $"the 72 FPS guard can shed detail: {d0s} draws / {t0s / 1000}k triangles at full detail, {d2s} / {t2s / 1000}k with bubbles, soft edge, translucent context and half the filler shed; callouts go at step 3");
            }

            // 7. Two honest time scales: microseconds = diffusion (about 30 nm per microsecond), milliseconds = catalysis.
            {
                film.Microseconds = true; var before = new List<Vector3>(); foreach (var m in film.Mols) before.Add(m.P);
                foreach (var m in film.Mols) { m.Bound = 0; }
                for (int i = 0; i < 72; i++) film.SimStep(1f / 72f);   // one second of film = one microsecond
                double sum = 0; int n = 0; for (int i = 0; i < film.Mols.Count; i++) { sum += (film.Mols[i].P - before[i]).sqrMagnitude; n++; }
                double rms = Math.Sqrt(sum / n);
                Check(rms > 15 && rms < 36, $"1 microsecond per second: metabolites drift {rms:F0} nm rms in a microsecond (free diffusion 30 nm; the box walls reflect)");
                film.Microseconds = false; int ev0 = film.Events;
                for (int i = 0; i < 72 * 30; i++) film.SimStep(1f / 72f);   // thirty seconds of film = thirty milliseconds
                int total = 0; foreach (var m in film.Mols) total++;
                Check(film.Events - ev0 > 5 && film.Events - ev0 < 400 && total == 96, $"1 millisecond per second: {film.Events - ev0} reactions in 30 ms among 21 enzymes (kcat 150-280 /s, substrate-limited); molecules conserved ({total})");
                Check(film.Tracked != null && film.TrackSteps > 0 && film.Labels.Contains(film.TrackLabel),
                    $"one tracked molecule (same rules, taken half the time when free - disclosed): {film.TrackSteps} steps, {film.TrackLaps} laps in those 30 ms, now {CellularFilm.Met[film.Tracked.T]}");
                var comp = CellularFilm.CompositionAt("Matrix & crista membrane");
                Check(comp != null && comp.Rows[0].value > 1.0e7 && comp.Rows[0].value < 1.2e7 && comp.Rows[1].value > 70 && comp.Rows[1].value < 90 && CellularFilm.CompositionAt("Inside the fibre") != null && CellularFilm.CompositionAt("Body") == null,
                    $"composition card: the matrix box holds {comp.Rows[0].value / 1e6:F1} million water molecules and about {comp.Rows[1].value:F0} Krebs intermediates at the tissue average; muscle 75 / 20 / 1 / 4 % by weight; none where nothing is sourced");
                film.Microseconds = CellularFilm.MicrosecondsIn(film.Segs[m_CellSeg].Id);
            }

            // 8. A protein's atoms only when asked for.
            {
                int si = Array.FindIndex(film.Segs, s => s.Id == "s10"); CellSetGuided(true); Seek(film.Segs[si].Start + film.Segs[si].Dur * 0.9f); CellPause();
                yield return Frames(4);
                bool none = m_CellAtomCache.Count == 0 && !CellAtomsShown;
                var pick = film.Picks.Find(p => p.Key == "cs");
                // pointed at from the eye, as the trigger does
                Vector3 world = m_CellLevelM[CellularFilm.FrameMito].MultiplyPoint3x4(pick.Pos);
                Vector3 inBox = m_CellLevelBox[CellularFilm.FrameMito].MultiplyPoint3x4(pick.Pos);
                bool reachable = Mathf.Abs(inBox.x) <= CellHalf && Mathf.Abs(inBox.y) <= CellHalf && Mathf.Abs(inBox.z) <= CellHalf;
                bool hitRay = reachable && CellPickRay(new Ray(cam.transform.position, (world - cam.transform.position).normalized));
                if (m_CellSel == null) CellSelect(pick);
                float until = Time.realtimeSinceStartup + 20f;
                while (!CellAtomsShown && Time.realtimeSinceStartup < until) yield return null;
                yield return Frames(3);
                int nAtoms = CellAtomCount; string sel = m_CellSel != null ? m_CellSel.Pick.Key : "none";
                Check(none && CellAtomsShown && nAtoms > 3000 && m_CellSel.Pick.D.HiddenInstance == m_CellSel.Pick.Instance && m_CellInfo != null && m_CellInfo.Contains("PDB"),
                    $"atoms on demand: none loaded before; pointing at a protein ({sel}{(hitRay ? ", by ray" : "")}) loads all {nAtoms:N0} heavy atoms, hides its surface and shows its card (source, method, resolution, citation)");
                Shot("10-atoms-on-demand");
                var atp = film.Picks.Find(p => p.Key == "atpase"); CellSelect(atp);
                until = Time.realtimeSinceStartup + 30f; while ((m_CellSel == null || m_CellSel.A == null || m_CellSel.B == null) && Time.realtimeSinceStartup < until) yield return null;
                Check(CellAtomsShown && m_CellSel != null && m_CellSel.B != null && CellAtomCount > 35000, $"ATP synthase: stator and rotor atoms together ({CellAtomCount:N0})");
                CellClearSelection(); yield return null;
                Check(!CellAtomsShown && atp.D.HiddenInstance < 0 && m_CellInfo == null, "selecting again (or pointing at empty space) puts the surface back");
                CellSetGuided(false);
            }
            yield return PickCheck(CellKrebs);   // (after 8: that one starts with no atoms loaded)

            // 9. The panels and the hand menu page.
            {
                int si = Array.FindIndex(film.Segs, s => s.Id == "s7"); Seek(film.Segs[si].Start + film.Segs[si].Dur * 0.9f); CellPause();
                float until = Time.realtimeSinceStartup + 10f; while (!m_CellObsRoot.gameObject.activeSelf && Time.realtimeSinceStartup < until) yield return null;
                Check(m_CellObsRoot.gameObject.activeSelf && m_CellObsText.text.Contains("OBSERVED"), "an observed micrograph (open licence, tissue and author named) shows beside the box at the mitochondrion: " + m_CellObsText.text.Replace("\n", " / "));
                CellSetSidePanel(3); if (CellSidePanel != 3) CellSetSidePanel(3); yield return Frames(3); Shot("panel-size-check");
                Check(m_CellSideText.text.Contains("SIZE CHECK") && !m_CellSideText.text.Contains("FAIL"), "SIZE CHECK panel lists every measured model, none failing");
                CellSetSidePanel(2); yield return Frames(3); Shot("panel-facts");
                CellSetSidePanel(1); yield return Frames(3);
                Check(m_CellSideText.text.Contains("ASSETS") && m_CellSideText.text.Contains("RECONSTRUCTED"), "ASSETS panel names what is OBSERVED, RECONSTRUCTED, SIMULATED or PLACEHOLDER at this level");
                int icons = 0, tips = 0; foreach (var b in m_HandMenu.Buttons) if (b.Page == HandCellular) { icons++; if (!string.IsNullOrEmpty(b.Tip)) tips++; }
                Check(icons >= 16 && tips == icons, $"hand menu CELLULAR page: {icons} controls (film, time slider, 8 icons, panels), each with its tooltip");
                m_HandPreview = true; m_HandMenu.gameObject.SetActive(true); SetHandPage(HandCellular);
                var ht = m_HandMenu.transform; ht.position = cam.transform.position + new Vector3(0f, 0.2f, -3f); ht.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
                var keepPos = cam.transform.position; var keepRot = cam.transform.rotation; float keepFov = cam.fieldOfView;
                var eyeHold = new GameObject("cell eye hold").transform; eyeHold.SetPositionAndRotation(keepPos, keepRot); m_CellEyeOverride = eyeHold;
                cam.fieldOfView = 40f; cam.transform.position = ht.position - ht.forward * 0.45f + Vector3.up * 0.13f; cam.transform.rotation = Quaternion.LookRotation(ht.forward, Vector3.up);
                for (int i = 0; i < 20; i++) yield return null;
                Shot("hand-menu", 1200, 1200);
                Check(CellTimeLabelShown.Contains(CellTimeReadout) && CellTimeReadout.Contains(" / "), $"hand menu player: the time readout '{CellTimeLabelShown}' (time / total) over the TIME slider");
                // hover: a soft tick (and a light buzz on a controller) when the ray enters a button
                int sounds0 = UiSounds; var hov = new HandCtl(); var ray = new GameObject("cell hover aim").transform;
                AnatomyCubeMenu.Button play = null; foreach (var b in m_HandMenu.Buttons) if (b.Page == HandCellular && b.Tip == "Play / pause") play = b;
                if (play != null)
                {
                    ray.position = ht.TransformPoint(new Vector3(play.Rect.center.x, play.Rect.center.y, -0.3f)); ray.rotation = Quaternion.LookRotation(ht.forward, Vector3.up);
                    bool wasPlaying = CellPlaying;
                    CellHand(hov, new CellGrab(), new XrHands.HandState { Tracked = true }, ray, ray, false, false);
                    bool hovered = hov.Hover == play && UiSounds == sounds0 + 1 && CellPlaying == wasPlaying;
                    CellHand(hov, new CellGrab(), new XrHands.HandState { Tracked = true, Trigger = 1f }, ray, ray, true, false);
                    Check(hovered && CellPlaying != wasPlaying && UiSounds == sounds0 + 2, "hand menu: hovering an icon gives the soft tick without pressing it; the trigger presses it (play / pause toggled, the firmer click)");
                    CellPause();
                }
                var track = m_CellTimeline.Rect;
                Vector3 OnTrack(float fraction) => ht.TransformPoint(new Vector3(track.xMin + track.width * fraction, track.center.y, 0f));
                var finger = new HandCtl();
                Vector3 outward = -ht.forward;
                var eye = OnTrack(0.5f) + outward * 0.4f;
                TouchStep(m_HandMenu, false, OnTrack(0.2f) + outward * 0.03f, eye, finger);
                int initialPresses = TouchPresses;
                TouchStep(m_HandMenu, false, OnTrack(0.2f), eye, finger);
                bool touched = Mathf.Abs(CellFraction - 0.2f) < 0.002f;
                TouchStep(m_HandMenu, false, OnTrack(0.7f), eye, finger);
                TouchStep(m_HandMenu, false, OnTrack(0.1f) + outward * 0.03f, eye, finger);
                Check(touched && Mathf.Abs(CellFraction - 0.7f) < 0.002f && !finger.TouchTimeline && TouchPresses == initialPresses + 1,
                    "film timeline: one fingertip press scrubs continuously, then releases without seeking again");
                var pinching = new XrHands.HandState { Source = HandSource.Hand, Tracked = true, Trigger = 1f };
                ray.SetPositionAndRotation(OnTrack(0.3f) + outward * 0.15f, Quaternion.LookRotation(ht.forward, ht.up));
                var grab = new CellGrab();
                CellHand(hov, grab, pinching, ray, ray, true, false);
                bool pinched = hov.Mode == Hold.Slider && Mathf.Abs(CellFraction - 0.3f) < 0.002f;
                ray.position = OnTrack(0.6f) + outward * 0.15f;
                CellHand(hov, grab, pinching, ray, ray, false, false);
                pinching.Trigger = 0f;
                CellHand(hov, grab, pinching, ray, ray, false, false);
                Check(pinched && hov.Mode == Hold.None && Mathf.Abs(CellFraction - 0.6f) < 0.002f, "film timeline: a hand ray pinches, drags and releases");
                int firstChapter = Array.FindIndex(film.Segs, s => s.Id == "s2");
                CellSeek(0f); CellJumpSection(1);
                bool advanced = firstChapter >= 0 && Mathf.Abs(CellTime - film.Segs[firstChapter].Start) < 0.01f;
                CellJumpSection(-1);
                Check(advanced && CellTime < 0.01f && !CellPlaying, "film sections: next and previous follow chapter marks while paused");
                if (hov.Ray != null) Destroy(hov.Ray.gameObject); Destroy(ray.gameObject);
                m_HandMenu.gameObject.SetActive(false); m_HandPreview = false;
                cam.transform.SetPositionAndRotation(keepPos, keepRot); cam.fieldOfView = keepFov; m_CellEyeOverride = cam.transform; Destroy(eyeHold.gameObject);
            }

            // 9c. The side mechanism diagram (data/diagrams/SCHEMA.md, staged as <film>/diagram.json): for a film that has one, it
            //     loads with the film, draws every node, edge and arrow of the file, every key it reads is a counter the film's
            //     simulation answers, an arrow lights while the molecule sentences play, and it stands on screen beside the view
            //     without covering the view region, the micrograph, the counter panel, the ASSETS / FACTS card, the subtitles, the
            //     stage cubes, the line over the view or any callout (their outlines as this eye sees them). One picture per film.
            IEnumerator DiagramCheck(string fid)
            {
                var df = m_Cell; string dpath = Path.Combine(Application.streamingAssetsPath, Folder, "cellular", fid, "diagram.json");
                if (!File.Exists(dpath)) { Debug.Log($"[CubeSelfTest] NOTE {fid}: no diagram.json staged: no side mechanism diagram (the counter panel only)"); yield break; }
                int fn = -1, fe = -1, fa = -1; string perr = null;
                try { var fj = CellJson.Parse(File.ReadAllText(dpath)); int Count(string k) => (CellJson.Get(fj, k) as List<object>)?.Count ?? 0; fn = Count("nodes"); fe = Count("edges"); fa = Count("arrows"); }
                catch (Exception e) { perr = e.Message; }
                var dg = df.Diagram;
                Check(dg != null && df.Sim != null && perr == null, $"{fid}: its diagram.json ('{dg?.Title}') loads with the film through its own file path{(perr != null ? " (" + perr + ")" : "")}{(df.Sim == null ? "; the film has no simulation to drive it" : "")}");
                if (dg == null || df.Sim == null) yield break;
                var keys = dg.Keys(); int bad = 0; string firstBad = null;
                foreach (var k in keys) if (!df.Sim.TryCounter(k, out _)) { bad++; firstBad = firstBad ?? k; }
                Check(keys.Count > 0 && bad == 0, $"{fid}: diagram: all {keys.Count} light and counter keys resolve through the simulation's TryCounter ({bad} do not{(firstBad != null ? ", first '" + firstBad + "'" : "")})");
                bool diagWas = CellDiagramOn, labelsWas = CellLabels, picsWas = CellPictures; int sideWas = CellSidePanel;
                if (!diagWas) CellToggleDiagram(); if (!labelsWas) CellToggleLabels(); if (!picsWas) CellTogglePictures();
                if (CellSidePanel == 0) CellSetSidePanel(1);
                CellSetGuided(true);
                int first = -1;
                for (int i = 0; i < df.Segs.Length && first < 0; i++) { Seek(df.Segs[i].Start + df.Segs[i].Dur * 0.5f); CellPause(); yield return Frames(3); if (CellDiagramShown) first = i; }
                Check(first >= 0, $"{fid}: the diagram stands beside the view at the molecules (first at {(first >= 0 ? df.Segs[first].Id : "no sentence")})");
                if (first >= 0)
                {
                    var pn = m_CellDiag;
                    Check(pn != null && pn.NodesBuilt == fn && pn.EdgesBuilt == fe && pn.ArrowsBuilt == fa,
                        $"{fid}: diagram drawn as the file says: {pn?.NodesBuilt} of {fn} nodes, {pn?.EdgesBuilt} of {fe} edges, {pn?.ArrowsBuilt} of {fa} arrows ({pn?.Texts} labels, {pn?.W * 100f:F0} x {pn?.Hh * 100f:F0} cm)");
                    // The region fills drawn by the panel's glass in the same pixel (one blended layer, CellDiagGlassFill) must give the
                    // picture the drawing's own fills gave over the glass (two layers): the panel squarely in view from 0.6 m, built
                    // both ways, clocks held; held to batch L2's limits (mean difference, share of pixels off by more than 40).
                    if (pn != null)
                    {
                        bool fz = m_CellFreeze; m_CellFreeze = true;
                        var kp = cam.transform.position; var kr = cam.transform.rotation; float kf = cam.fieldOfView;
                        var rt = new RenderTexture(560, 560, 24) { antiAliasing = 4 }; var tx = new Texture2D(560, 560, TextureFormat.RGB24, false);
                        Color32[] Grab()
                        {
                            var root = m_CellDiag.Root; cam.transform.SetPositionAndRotation(root.position - root.forward * 0.6f, Quaternion.LookRotation(root.forward, root.up));
                            cam.fieldOfView = 2f * Mathf.Atan(Mathf.Max(m_CellDiag.W, m_CellDiag.Hh) * 0.55f / 0.6f) * Mathf.Rad2Deg;
                            var bgc = cam.backgroundColor; var fl = cam.clearFlags; cam.backgroundColor = Color.black; cam.clearFlags = CameraClearFlags.SolidColor;
                            cam.targetTexture = rt; cam.Render(); cam.targetTexture = null; cam.backgroundColor = bgc; cam.clearFlags = fl;
                            var prevA = RenderTexture.active; RenderTexture.active = rt; tx.ReadPixels(new Rect(0, 0, 560, 560), 0, 0); tx.Apply(); RenderTexture.active = prevA;
                            return tx.GetPixels32();
                        }
                        CellDiagGlassFill = true; CellDiagRebuild(); yield return Frames(4); bool inGlass = m_CellDiag != null && m_CellDiag.FillsInGlass; var one = m_CellDiag != null ? Grab() : null;
                        CellDiagGlassFill = false; CellDiagRebuild(); yield return Frames(4); var two = m_CellDiag != null ? Grab() : null;
                        CellDiagGlassFill = true; CellDiagRebuild(); yield return Frames(4);
                        cam.transform.SetPositionAndRotation(kp, kr); cam.fieldOfView = kf; m_CellFreeze = fz; pn = m_CellDiag;
                        double dm = 999, db = 999;
                        if (one != null && two != null)
                        {
                            long sum = 0; int big = 0;
                            for (int i = 0; i < one.Length; i++) { int qr = Math.Abs(one[i].r - two[i].r), qg = Math.Abs(one[i].g - two[i].g), qb = Math.Abs(one[i].b - two[i].b); sum += qr + qg + qb; if (Math.Max(qr, Math.Max(qg, qb)) > 40) big++; }
                            dm = sum / (3.0 * one.Length); db = 100.0 * big / one.Length;
                            if (m_CellDiagShots++ < 4)
                            {
                                tx.SetPixels32(one); File.WriteAllBytes($"{prefix}-cellular-{fid}-diagram-fills-in-glass.png", tx.EncodeToPNG());
                                tx.SetPixels32(two); File.WriteAllBytes($"{prefix}-cellular-{fid}-diagram-fills-as-layer.png", tx.EncodeToPNG());
                            }
                        }
                        Destroy(rt); Destroy(tx);
                        Check(inGlass && dm <= CellL2MeanDiffMax && db <= CellL2BigDiffPctMax, $"{fid}: diagram: its region fills drawn by the glass in one layer give the picture of the fills drawn over it ({(inGlass ? "in the glass" : "NOT in the glass")}): mean difference {dm:F3} of 255 over the panel (limit {CellL2MeanDiffMax}), {db:F3} % of pixels off by more than 40 (limit {CellL2BigDiffPctMax})");
                    }
                    // play the molecule sentences until an arrow lights (the simulation fires a reaction the diagram draws)
                    int l0 = CellDiagramLights; Seek(df.Segs[first].Start + 0.2f); CellPlay();
                    float until = Time.realtimeSinceStartup + 60f; int frames = 0;
                    while (CellDiagramLights == l0 && Time.realtimeSinceStartup < until && CellTime < df.Total - 0.5f) { yield return null; frames++; }
                    CellPause(); yield return Frames(2);
                    int litNow = 0; if (pn != null) foreach (var lv in pn.Lit) if (lv > 0f) litNow++;
                    Check(CellDiagramLights > l0, $"{fid}: diagram: an arrow lights while the molecule sentences play ({CellDiagramLights - l0} lights in {frames} frames from {df.Segs[first].Id}, now at {df.Segs[df.SegAt(CellTime)].Id}; {litNow} lit at the picture)");
                    if (!CellDiagramShown) { Seek(df.Segs[first].Start + df.Segs[first].Dur * 0.5f); CellPause(); yield return Frames(3); }
                    // where it stands: on screen (in the picture's view), and over nothing else (outlines as the eye sees them)
                    // Every outline in the one camera pose and frame of the picture Shot takes: its 9 degree tilt and its 1900 x 1100
                    // render target's aspect (the camera's own aspect is the batch screen's: without this the picture's sides were
                    // measured too narrow, and the diagram, projected tilted against the others projected level, overlapped
                    // things it clears in the picture; films13).
                    var eyeRot = cam.transform.rotation; cam.transform.rotation = eyeRot * Quaternion.Euler(9f, 0f, 0f); cam.aspect = 1900f / 1100f;
                    var mine = CellScreenHull(cam, CellQuadCorners(pn.Glass.Find("Glass")));
                    float margin = mine.Count >= 3 ? 1f : -1f; foreach (var q in mine) margin = Mathf.Min(margin, Mathf.Min(Mathf.Min(q.x, 1f - q.x), Mathf.Min(q.y, 1f - q.y)));
                    bool onScreen = margin >= 0f;
                    var others = new List<(string what, List<Vector2> hull)>();
                    var boxPts = new List<Vector3>(); for (int c = 0; c < 8; c++) boxPts.Add(m_CellBoxPos + m_CellBoxRot * new Vector3((c & 1) != 0 ? CellHalf : -CellHalf, (c & 2) != 0 ? CellHalf : -CellHalf, (c & 4) != 0 ? CellHalf : -CellHalf));
                    others.Add(("the view region", CellScreenHull(cam, boxPts)));
                    void Panel(string what, Transform root, string glass) { if (root != null && root.gameObject.activeInHierarchy) { var g = root.Find(glass); if (g != null) others.Add((what, CellScreenHull(cam, CellQuadCorners(g)))); } }
                    Panel("the micrograph", m_CellObsRoot, "micrograph back/Glass");
                    Panel("the counter panel", m_CellCountRoot, "counters back/Glass");
                    Panel("the ASSETS / FACTS card", m_CellSideRoot, "panel back/Glass");
                    Panel("the subtitles", m_CellSubRoot, "subtitle strip/Glass");
                    for (int i = 0; i < CellStageMax; i++) if (m_CellStageCube[i] != null && m_CellStageCube[i].gameObject.activeInHierarchy)
                    {
                        var c = m_CellStageCube[i]; float h = CellStageSize * 0.5f;
                        others.Add(($"stage cube {i}", CellScreenHull(cam, new[] { c.TransformPoint(-h, -h, 0f), c.TransformPoint(h, -h, 0f), c.TransformPoint(h, h, 0f), c.TransformPoint(-h, h, 0f) })));
                        others.Add(($"stage title {i}", CellScreenHull(cam, CellTextCorners(m_CellStageText[i]))));
                    }
                    if (m_CellTopText != null && m_CellTopText.text.Length > 0) others.Add(("the line over the view", CellScreenHull(cam, CellTextCorners(m_CellTopText))));
                    int callouts = 0;
                    foreach (var t in m_CellCallouts) if (t != null && t.gameObject.activeInHierarchy) { callouts++; others.Add(($"callout '{t.text.Replace("\n", " ")}'", CellScreenHull(cam, CellTextCorners(t)))); }
                    cam.transform.rotation = eyeRot; cam.ResetAspect();
                    var hits = new List<string>(); float nearest = float.MaxValue; string nearestWhat = "";
                    foreach (var (what, hull) in others)
                    {
                        float gap = CellHullGap(mine, hull);
                        if (gap <= 0f) hits.Add(what); else if (gap < nearest) { nearest = gap; nearestWhat = what; }
                    }
                    Check(onScreen && hits.Count == 0, $"{fid}: diagram on screen beside the view ({(onScreen ? "inside" : "NOT inside")} the picture, {margin * 100f:F1} % of it to spare) over none of {others.Count} other outlines ({callouts} callouts)" +
                        $"{(nearestWhat.Length > 0 ? $"; nearest {nearestWhat}, {nearest * 100f:F1} % of the picture away" : "")}{(hits.Count > 0 ? "; overlaps " + string.Join(", ", hits) : "")}");
                    Shot($"{fid}-diagram");
                }
                if (!diagWas) CellToggleDiagram(); if (!labelsWas) CellToggleLabels(); if (!picsWas) CellTogglePictures();
                if (CellSidePanel != sideWas) CellSetSidePanel(sideWas == 0 ? CellSidePanel : sideWas);
            }

            // Two real structures of one protein (film.json behaviours.states; CellularFilm.StatePair): the state-B draws are hidden
            // at build; at the molecules a copy goes into B while it is busy and holdFilmSeconds after it fired, and back to A; no
            // copy is ever drawn in both states (the flags, and what the draw path really sent: CellCostNote's instances per draw);
            // the state each copy shows is the engine's rule; away from the molecules every copy is in A.
            IEnumerator StatesCheck(CellularFilm df)
            {
                string fid = df.Id; var pairs = df.StatePairs; var g = df.Sim as CellFilmSimGeneric;
                int[] ia = new int[pairs.Length], ib = new int[pairs.Length], toB0 = new int[pairs.Length], toA0 = new int[pairs.Length], sentBFrames = new int[pairs.Length];
                for (int k = 0; k < pairs.Length; k++) { ia[k] = df.Draws.IndexOf(pairs[k].A); ib[k] = df.Draws.IndexOf(pairs[k].B); toB0[k] = pairs[k].ToB; toA0[k] = pairs[k].ToA; }
                long both = 0, neither = 0, overSent = 0, ruleMiss = 0, frames = 0; int sentences = 0; bool shot = false; var segsUsed = new List<string>();
                // done = every pair switched both ways AND a state-B draw was really sent in some frame: a film whose steps fire rarely (muscle
                // contraction: one troponin copy) can switch once while that copy is outside the view, so keep watching for a drawn one
                bool Done() { int drawn = 0; for (int k = 0; k < pairs.Length; k++) { if (pairs[k].ToB - toB0[k] < 1 || pairs[k].ToA - toA0[k] < 1) return false; drawn += sentBFrames[k]; } return drawn > 0; }
                float until = Time.realtimeSinceStartup + 90f;
                for (int si = 0; si < df.Segs.Length && !Done() && Time.realtimeSinceStartup < until; si++)
                {
                    var sg = df.Segs[si]; Seek(sg.Start + sg.Dur * 0.5f); CellPause(); yield return Frames(3);
                    if (!df.Levels[df.SlabLevel].Vis || df.Sim == null) continue;
                    sentences++; segsUsed.Add(sg.Id);
                    // paused, the molecules still run (CellularFrame steps the simulation whenever the stage is in view)
                    for (int f = 0; f < 600 && !Done() && Time.realtimeSinceStartup < until; f++)
                    {
                        yield return null; frames++;
                        for (int k = 0; k < pairs.Length; k++)
                        {
                            var p = pairs[k];
                            for (int i = 0; i < p.Copies; i++) { bool a = !p.A.StateHide[i], b = !p.B.StateHide[i]; if (a && b) both++; if (!a && !b) neither++; }
                            int sa = ia[k] >= 0 && ia[k] < m_CellCostInst.Length ? m_CellCostInst[ia[k]] : 0, sb = ib[k] >= 0 && ib[k] < m_CellCostInst.Length ? m_CellCostInst[ib[k]] : 0;
                            if (sa > p.A.StateShown || sb > p.B.StateShown || sa + sb > p.Copies) overSent++;
                            if (sb > 0) { sentBFrames[k]++; if (!shot && df.Levels[df.SlabLevel].Alpha > 0.9f) { shot = true; Shot($"{fid}-state-b-{p.Protein}", 1280, 740); } }
                        }
                        if (g != null) for (int s = 0; s < g.StateSiteCount; s++)
                        {
                            var p = Array.Find(pairs, x => x.Protein == g.StateSiteProtein(s));
                            bool rule = g.StateSiteBusy(s) || g.Now - g.StateSiteFiredAt(s) < g.StateHold; if (p != null && p.InB[g.StateSiteCopy(s)] != rule) ruleMiss++;
                        }
                    }
                }
                var sbd = new StringBuilder();
                for (int k = 0; k < pairs.Length; k++)
                    sbd.Append($"{pairs[k].Protein} ({pairs[k].Copies} copies, {pairs[k].A.Name} / {pairs[k].B.Name}): {pairs[k].ToB - toB0[k]} into B, {pairs[k].ToA - toA0[k]} back to A, B drawn in {sentBFrames[k]} frames; ");
                bool switched = true; int bDrawn = 0; for (int k = 0; k < pairs.Length; k++) { if (pairs[k].ToB - toB0[k] < 1 || pairs[k].ToA - toA0[k] < 1) switched = false; bDrawn += sentBFrames[k]; }
                Check(switched && bDrawn > 0 && ruleMiss == 0, $"{fid}: two-state proteins at the molecules ({sentences} sentences {string.Join(",", segsUsed)}, {frames} frames): {sbd}state shown != the engine's rule (busy or fired < {df.StateHoldFilmSeconds} s ago) in {ruleMiss} copy-frames" +
                    $"{(g != null ? "; bound " + g.StatesBound : "; NOT the generic engine")}");
                Check(both == 0 && neither == 0 && overSent == 0, $"{fid}: two-state proteins: no copy drawn in both states ({both} copy-frames), none in neither ({neither}), the draw path never sent a copy of the other state ({overSent} frames)");
                Seek(0.2f); CellPause(); yield return Frames(4);
                int inB = 0; foreach (var p in pairs) { inB += p.B.StateShown; foreach (bool b in p.InB) if (b) inB++; }
                if (df.Levels[df.SlabLevel].Vis) Debug.Log($"[CubeSelfTest] NOTE {fid}: the molecules are in view at the first sentence; state A away from them not checked");
                else Check(inB == 0, $"{fid}: away from the molecules every copy of a two-state protein is in state A ({inB} in B at the first sentence)");
            }

            // 9d. The films that come as data (glycolysis, beta-oxidation, urea cycle, pentose phosphate): each loads, and every
            // sentence of each is drawn inside the box, within the triangle budget, with its subtitle. One picture per sentence.
            var renderFilms = new List<string>(CellDataFilms); renderFilms.AddRange(CellGenFilmsStaged());   // (generated films: every staged one, listed or not)
            foreach (string fid in renderFilms)
            {
                yield return StartCellular(fid);
                bool up = CellularActive && m_Cell != null && m_Cell.Id == fid;
                Check(up, $"film '{fid}' loads from StreamingAssets and starts" + (m_CellError != null ? " (" + m_CellError + ")" : ""));
                if (!up) continue;
                var df = m_Cell;
                if (df.StatePairs.Length > 0 || CellJson.Get(CellJson.Get(df.Json, "behaviours"), "states") != null)
                {
                    int bShown = 0, aHidden = 0; var names = new List<string>();
                    foreach (var p in df.StatePairs) { names.Add($"{p.Protein} {p.A.Name} / {p.B.Name} x{p.Copies}"); bShown += p.B.StateShown; aHidden += p.A.Local.Length - p.A.StateShown; }
                    Check(df.StatePairs.Length > 0 && df.StatesHiddenAtBuild && df.StatesNote.Length == 0 && bShown == 0 && aHidden == 0,
                        $"{fid}: two-state proteins (behaviours.states): {string.Join("; ", names)}; every state-B draw hidden at build ({df.StatesHiddenAtBuild}), now at the film's start {bShown} B instances drawn, {aHidden} A instances hidden{(df.StatesNote.Length > 0 ? "; " + df.StatesNote : "")}");
                }
                // The ship form (data/films-ship/SHIP.md), only where the staged film has one: every "pack:" reference anywhere
                // in its film.json, and every path ship.files sends to a pack, names a listed pack and a file that is there;
                // every meshPick name was loaded.
                var shipJ = CellJson.Get(df.Json, "ship");
                if (shipJ != null)
                {
                    var refs = new SortedSet<string>(StringComparer.Ordinal); var packs = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var p in CellJson.Get(shipJ, "packs") as List<object> ?? new List<object>()) packs.Add(CellJson.Str(p));
                    void Walk(object o)
                    {
                        if (o is string s) { if (s.StartsWith("pack:", StringComparison.Ordinal)) refs.Add(s); }
                        else if (o is List<object> l) foreach (var x in l) Walk(x);
                        else if (o is Dictionary<string, object> d) foreach (var kv in d) { Walk(kv.Key); Walk(kv.Value); }
                    }
                    Walk(df.Json);
                    int missing = 0, unlisted = 0; string firstBad = null;
                    foreach (string r in refs)
                    {
                        string rest = r.Substring(5); int slash = rest.IndexOf('/');
                        if (slash <= 0 || !packs.Contains(rest.Substring(0, slash)) || rest.Contains("..")) { unlisted++; firstBad = firstBad ?? r; continue; }
                        using (var req = UnityEngine.Networking.UnityWebRequest.Get(CellRef(fid, r, null)))
                        {
                            yield return req.SendWebRequest();
                            if (req.result != UnityEngine.Networking.UnityWebRequest.Result.Success) { missing++; firstBad = firstBad ?? r + " (" + req.error + ")"; }
                        }
                    }
                    int picks = 0, notLoaded = 0;
                    if (CellJson.Get(shipJ, "meshPick") is Dictionary<string, object> mp)
                        foreach (var kv in mp) foreach (var nm in CellJson.Arr(kv.Value)) { picks++; if (!df.Meshes.ContainsKey(CellJson.Str(nm))) notLoaded++; }
                    Check(missing == 0 && unlisted == 0 && notLoaded == 0 && df.ShipFiles != null,
                        $"{fid}: the ship form loads from its packs ({string.Join(", ", packs)}): {refs.Count} pack references, {missing} missing, {unlisted} naming no listed pack; {picks} picked meshes, {notLoaded} not loaded{(firstBad != null ? "; first bad: " + firstBad : "")}");

                    // The size flags (SHIP.md "Size flags"): every ".gz" file the film.json names (its own and its packs') inflates to
                    // exactly its trailer's size, and every mesh file it reads (ship.meshFiles, the perf files) parses to the last
                    // byte, CMQ1 records included. Each file read whole, every record decoded; the meshes made here are destroyed.
                    var zFiles = new SortedSet<string>(StringComparer.Ordinal);
                    void ZWalk(object o)
                    {
                        if (o is string s) { if (s.EndsWith(".gz", StringComparison.Ordinal)) zFiles.Add(s); }
                        else if (o is List<object> l) foreach (var x in l) ZWalk(x);
                        else if (o is Dictionary<string, object> d) foreach (var kv in d) { ZWalk(kv.Key); ZWalk(kv.Value); }
                    }
                    ZWalk(df.Json);
                    foreach (var mf in CellJson.Get(shipJ, "meshFiles") as List<object> ?? new List<object>()) zFiles.Add(CellJson.Str(mf));
                    int zGz = 0, zMeshFiles = 0, zQ1Files = 0, zRecords = 0, zBad = 0; long zPacked = 0, zInflated = 0; string zFirstBad = null; double zMs = 0;
                    foreach (string zf in zFiles)
                    {
                        string zUri = CellRef(fid, zf, null);
                        using (var req = UnityEngine.Networking.UnityWebRequest.Get(zUri))
                        {
                            yield return req.SendWebRequest();
                            if (req.result != UnityEngine.Networking.UnityWebRequest.Result.Success) { zBad++; zFirstBad = zFirstBad ?? zf + " (" + req.error + ")"; continue; }
                            var zb = req.downloadHandler.data;
                            try
                            {
                                var zt = System.Diagnostics.Stopwatch.StartNew();
                                var raw = CellularFilm.CellUnpack(zUri, zb);
                                if (raw != zb) { zGz++; zPacked += zb.Length; zInflated += raw.Length; zMs += zt.Elapsed.TotalMilliseconds; }
                                if (raw.Length >= 4 && raw[0] == 'C' && raw[1] == 'M' && (raw[2] == 'Q' || raw[2] == 'S'))
                                {
                                    var got = new Dictionary<string, Mesh>();
                                    try { CellularFilm.ReadMeshes(raw, zf, got); }
                                    finally { zRecords += got.Count; foreach (var m in got.Values) Destroy(m); }
                                    zMeshFiles++; if (raw[2] == 'Q') zQ1Files++;
                                }
                            }
                            catch (Exception e) { zBad++; zFirstBad = zFirstBad ?? zf + " (" + e.Message + ")"; }
                        }
                    }
                    Check(zBad == 0, $"{fid}: size flags: {zGz} .gz files inflate ({zPacked / 1e6:F1} -> {zInflated / 1e6:F1} MB, {zMs:F0} ms), {zMeshFiles} mesh files ({zQ1Files} CMQ1) parse to the last byte, {zRecords} records decoded" +
                        $"{(zFirstBad != null ? "; " + zBad + " bad, first: " + zFirstBad : "")}");
                }
                CellSetGuided(true); yield return Frames(3);
                // The narration: this film's own baked voice is loaded and covers the film; MUTE silences it, and a second press restores it.
                { CellPlay(); float until = Time.realtimeSinceStartup + 20f; while ((m_CellVoice == null || m_CellVoice.clip == null) && Time.realtimeSinceStartup < until) yield return null;
                  var clip = m_CellVoice != null ? m_CellVoice.clip : null; float want = df.Total / CellRate;
                  Check(clip != null && clip.length > want * 0.97f && clip.length < want * 1.03f + 2f,
                      $"{fid}: its narration loads ({(clip != null ? clip.name : "none")}, {(clip != null ? clip.length : 0f):F1} s for a {want:F1} s film at x{CellRate:0.##})");
                  bool was = VoiceOff; if (!was) ToggleVoice(); yield return Frames(2);
                  bool silenced = m_CellVoice != null && m_CellVoice.mute; ToggleVoice(); yield return Frames(2);
                  bool back = m_CellVoice != null && !m_CellVoice.mute; if (was) ToggleVoice();
                  Check(silenced && back, $"{fid}: MUTE silences the narrator and a second press brings it back ({silenced}/{back})");
                  CellPause(); }
                var tsv = new StringBuilder("sentence\tlevel\tbox\ttriangles\tdraws\tinstances\tblended\tdots\tcoverage\tsoftware ms\n");
                int worst = 0; string worstAt = ""; int n = 0; bool simSeen = false; string counters = null;
                foreach (var sg in df.Segs)
                {
                    Seek(sg.Start + sg.Dur * 0.85f); CellPause(); CellStageSnap = true; yield return Frames(4);   // (the row of stage cubes settled, as 0.4 s after a seek)
                    float cover = Coverage(); double ms = RenderMs(); int tris = CellTriangles;
                    if (tris > worst) { worst = tris; worstAt = sg.Id; }
                    tsv.Append($"{sg.Id}\t{df.InfoAt(m_CellSD).Name}\t{CellularFilm.UnitStr(CellBoxRealSize)}\t{tris}\t{CellDrawCalls}\t{CellInstances}\t{CellBlendedDraws}\t{CellDots}\t{cover:F3}\t{ms:F0}\n");
                    Check(cover > 0.02f && tris > 200 && tris < 200000 && CellSubtitleShown.Length > 0,
                        $"{fid} {sg.Id}: '{df.InfoAt(m_CellSD).Name}', box = {CellularFilm.UnitStr(CellBoxRealSize)}, {tris / 1000}k triangles in {CellDrawCalls} draws, {cover * 100f:F0} % of the box's middle drawn, subtitle '{CellSubtitleShown.Replace("\n", " / ")}'");
                    if (df.Sim != null && df.Levels[df.SlabLevel].Vis) simSeen = true;
                    if (CellCounters != null) counters = CellCounters;
                    Shot($"{fid}-{++n:00}-{sg.Id}", 1280, 740);
                }
                File.WriteAllText($"{prefix}-cellular-{fid}-bench.tsv", tsv.ToString());
                if (df.StatePairs.Length > 0) yield return StatesCheck(df);
                yield return FramingCheck(fid);
                yield return CueCheck(fid);   // 4g: the narration cues, the cue camera and the motion truth
                // The pixel work of every sentence, zooms included, the new way and the old (AnatomyCubeCellularCost.cs); the guard.
                // (the staged generated films only with -cellDrawCost: about 40 s a film here)
                if (Array.IndexOf(CellDataFilms, fid) >= 0 || HasArg("-cellDrawCost")) { var sr = new CellShadeResult(); yield return CellShadeMeasure(prefix, cam, HasArg("-cellDrawCost"), sr, HasArg("-cellShadeDense")); CellShadeCheck(fid, sr); }
                yield return DiagramCheck(fid);
                if (CellIsListed(fid)) yield return PickCheck(fid);   // every listed film: pointing at its proteins and molecules
                Check(df.Sim != null && simSeen && counters != null, $"{fid}: its simulation runs at the molecules and its counters are on the left panel ('{(counters ?? "").Replace("\n", " | ")}')");
                Check(df.Stages.Length >= 3, $"{fid}: the journey has {df.Stages.Length} scale stages for the row of cubes");
                // Every sentence, reached in order and again by a seek from the deepest one: the box (its "box = ..." line) at the
                // narration's scale (film.json keys[seg].box), the row's live stage the sentence's (film.json stages), no cube of
                // a deeper stage beside it, and the square wired into the box the stage just above it (owner, 0.2.58: "a square
                // zooming on mitochondria while the whole human is shown"; this check used to REQUIRE every stage at the end).
                {
                    var filmJ = CellJson.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, Folder, "cellular", fid, "film.json")));
                    var keysJ = CellJson.Get(filmJ, "keys");
                    double BoxOf(string id) { var k = CellJson.Get(keysJ, id); return k != null ? CellJson.Num(CellJson.Get(k, "box")) : 0; }
                    // (m1, 18 Nov: within a sentence the narration's own camera cues reframe the box to what is being said - gluconeogenesis
                    //  s4 "lobule" to 1.7 mm, insulin is5c to 230 nm, dna dr12 to 130 nm - and film.json gives each reframe its box. The
                    //  scale at a moment is the last camera cue of the sentence spoken by then (a reframe: its box; "base": the sentence's
                    //  key), the sentence's key before any; while a cue eases in (1.2 s) either end counts.)
                    var camCues = new List<(string seg, double at, double box)>();
                    if (CellJson.Get(filmJ, "cues") is List<object> cuesJ)
                        foreach (var c in cuesJ)
                        {
                            var cm = CellJson.Get(c, "camera"); string mode = CellJson.Str(CellJson.Get(cm, "mode"));
                            if (!(CellJson.Get(cm, "at") is double cat)) continue;
                            if (mode == "reframe" && CellJson.Get(cm, "tWorld") != null && CellJson.Get(cm, "box") is double cb) camCues.Add((CellJson.Str(CellJson.Get(c, "seg")), cat, cb));
                            else if (mode == "base") camCues.Add((CellJson.Str(CellJson.Get(c, "seg")), cat, -1));
                        }
                    camCues.Sort((x, y) => x.at.CompareTo(y.at));
                    // the boxes the narration may show at time t of sentence id: (now, before the ease that is still running, or the same)
                    (double now, double before) BoxAt(string id, double t)
                    {
                        double now = BoxOf(id), before = now, at = double.NegativeInfinity;
                        foreach (var c in camCues) { if (c.seg != id || c.at > t) continue; before = now; now = c.box > 0 ? c.box : BoxOf(id); at = c.at; }
                        return (now, t - at < CellularFilm.CueEaseS ? before : now);
                    }
                    bool Near(double real, double want) => want <= 0 || Math.Abs(Math.Log10(real / want)) <= 0.3;
                    int deepSeg = 0; for (int i = 1; i < df.Segs.Length; i++) { double b = BoxOf(df.Segs[i].Id); if (b > 0 && b < BoxOf(df.Segs[deepSeg].Id)) deepSeg = i; }
                    var wrong = new List<string>(); int stageStops = 0, rowShotStage = -2;
                    for (int pass = 0; pass < 2; pass++)
                        for (int i = 0; i < df.Segs.Length; i++)
                        {
                            var sg = df.Segs[i];
                            if (pass == 1) { Seek(df.Segs[deepSeg].Start + df.Segs[deepSeg].Dur * 0.85f); CellPause(); yield return Frames(2); }
                            Seek(sg.Start + sg.Dur * 0.85f); CellPause(); CellStageSnap = true; yield return Frames(3); stageStops++;
                            // a picture of the box with the row above it, at each sentence where the box's stage changes and at the last
                            // (pass 0), to see with one's own eyes what the check reads
                            if (pass == 0 && (CellStageNow != rowShotStage || i == df.Segs.Length - 1))
                            {
                                rowShotStage = CellStageNow; var r0 = cam.transform.rotation; float fov0 = cam.fieldOfView;
                                cam.fieldOfView = 80f; cam.transform.rotation = r0 * Quaternion.Euler(-12f, 0f, 0f); yield return Frames(1);
                                Shot($"{fid}-row-{sg.Id}", 960, 900); cam.transform.rotation = r0; cam.fieldOfView = fov0;
                            }
                            var (want, wantBefore) = BoxAt(sg.Id, sg.Start + sg.Dur * 0.85f); int st = df.StageOf(sg.Id); string why = null;
                            if (!Near(CellBoxRealSize, want) && !Near(CellBoxRealSize, wantBefore)) why = $"box = {CellularFilm.UnitStr(CellBoxRealSize)}, film.json {CellularFilm.UnitStr(want)}{(want != BoxOf(sg.Id) ? " (its camera cue; the sentence's key " + CellularFilm.UnitStr(BoxOf(sg.Id)) + ")" : "")}";
                            else if (st >= 0 && CellStageNow != st) why = $"the row is at stage {CellStageNow}, the sentence at {st}";
                            else if ((CellStageMask >> Mathf.Max(0, CellStageNow)) != 0) why = $"a cube of a deeper stage stands beside it (mask {CellStageMask}, stage {CellStageNow})";
                            else if (CellStageIntoBox >= 0 && CellStageIntoBox != CellStageNow - 1) why = $"the square of stage {CellStageIntoBox} is wired into the box at stage {CellStageNow}";
                            if (why != null && wrong.Count < 6) wrong.Add($"{sg.Id}{(pass == 1 ? " after a seek from " + df.Segs[deepSeg].Id : "")}: {why}");
                        }
                    Check(wrong.Count == 0, $"{fid}: the box, its 'box = ...' line and the row of stage cubes are at the narration's scale at all {stageStops} stops (every sentence, in order and after a seek from {df.Segs[deepSeg].Id}; {camCues.Count} camera cues)" + (wrong.Count > 0 ? "; WRONG: " + string.Join("; ", wrong) : ""));
                }
                Seek(df.Total - 0.5f); CellPause(); yield return Frames(4);
                int stLast = df.StageOf(df.Segs[df.Segs.Length - 1].Id);
                Check(CellStageNow == stLast && (stLast != 0 || CellStagesShown == 0 && CellStageIntoBox < 0), $"{fid}: at the last sentence the row is at its stage ({CellStageNow + 1} of {df.Stages.Length}); back at the body the box stands alone ({CellStagesShown} stage cubes)");
                Seek(0.2f); CellPause(); yield return Frames(30);
                Check(CellStagesShown == 0, $"{fid}: the film starts with one cube ({CellStagesShown} stage cubes shown at the first sentence)");
                Debug.Log($"[CubeSelfTest] NOTE {fid}: {df.Segs.Length} sentences, {df.Total:F1} s, {df.Draws.Count} draws, heaviest sentence {worstAt} with {worst} triangles");
            }

            // 9e. The pictures for the row of stage cubes: each film's own render of each stage, the box alone, square; and each film's
            // chooser tile: its deepest stage, 256 px, as the ported films' tile.jpg.
            // (They are staged as <film>/stages/<n>.jpg and <film>/tile.jpg after review; a film whose pictures are not staged yet
            // shows the cubes' frames and titles only, and a title tile without a picture in the chooser.)
            var stageFilms = new List<string>(CellDataFilms); stageFilms.Add(CellKrebs);
            foreach (var f in CellGenFilmsStaged()) stageFilms.Add(f);   // every staged generated film: its pictures are reviewed before it is listed
            foreach (string fid in stageFilms)
            {
                yield return StartCellular(fid);
                if (!(CellularActive && m_Cell != null && m_Cell.Id == fid)) continue;
                var df = m_Cell; CellSetGuided(true); CellCueCamOn = false; yield return Frames(3);   // (the stage pictures: each stage's own view, not a cue's)
                int shots = 0;
                for (int i = 0; i < df.Stages.Length; i++)
                {
                    int k = Array.FindIndex(df.Segs, x => x.Id == df.Stages[i].Seg);
                    if (k < 0) { Check(false, $"{fid}: stage {i} names sentence '{df.Stages[i].Seg}', which the film does not have"); continue; }
                    Seek(df.Segs[k].Start + df.Segs[k].Dur * 0.85f); CellPause(); yield return Frames(4);
                    StageShot($"{fid}-stage-{i}"); shots++;
                    if (i == df.Stages.Length - 1) StageShot($"{fid}-tile", 256);   // the deepest stage: the chooser's tile
                }
                CellCueCamOn = true;
                Check(shots == df.Stages.Length && File.Exists($"{prefix}-cellular-{fid}-tile.jpg"),
                    $"{fid}: {shots} of {df.Stages.Length} stage pictures and its 256 px tile (the deepest stage) written for review ({prefix}-cellular-{fid}-stage-<i>.jpg, -tile.jpg)");
            }
            void StageShot(string name, int px = 512)
            {
                var eyePos = cam.transform.position; var eyeRot = cam.transform.rotation; float fov = cam.fieldOfView;
                float d = Vector3.Distance(eyePos, m_CellBoxPos);
                cam.transform.rotation = Quaternion.LookRotation(m_CellBoxPos - eyePos, Vector3.up);
                cam.fieldOfView = 2f * Mathf.Atan(CellHalf / Mathf.Max(0.2f, d - CellHalf)) * Mathf.Rad2Deg;
                bool ui = m_CellUi.gameObject.activeSelf; m_CellUi.gameObject.SetActive(false); bool cardWas = CellCardsHide();
                var rt = new RenderTexture(px, px, 24) { antiAliasing = 4 };
                cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var t = new Texture2D(px, px, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, px, px), 0, 0); t.Apply();
                RenderTexture.active = prev; cam.targetTexture = null;
                File.WriteAllBytes($"{prefix}-cellular-{name}.jpg", t.EncodeToJPG(88)); Destroy(t); rt.Release();
                m_CellUi.gameObject.SetActive(ui); CellCardsRestore(cardWas); cam.fieldOfView = fov; cam.transform.rotation = eyeRot;
            }

            // 9f. Each film's simulation against the page's own numbers (data/films-port/<film>/sim-keys.json: the page's sim over
            // 10 seeds, its counters at every segment start, camera key and the film's end). A fresh copy of the film is loaded
            // exactly as the app loads it (CellularFilm.Load: CellFilmSims.Make, Init), stepped headless at 1/72 s through the film
            // seconds the page's sim ran in each time scale, and every counter compared (CellSimKeyCheck). Nothing is drawn.
            // The keys live beside the project (../data from unity/), not in the build: without them the comparison is skipped.
            {
                var keepJson = CellFilmSimGlycolysis.FilmJson;
                // the ported films against their pages; the generated films (every staged one, listed or not) against data/films-gen's sim_ref
                var simFilms = new List<(string fid, bool gen)>(); foreach (var f in CellDataFilms) simFilms.Add((f, false)); foreach (var f in CellGenFilmsStaged()) simFilms.Add((f, true));
                foreach (var (fid, gen) in simFilms)
                {
                    // the keys staged with the film (its ship form carries them: the same snapshot as its data); else the source folder
                    string keysPath = Path.Combine(Application.streamingAssetsPath, Folder, "cellular", fid, "sim-keys.json");
                    if (!File.Exists(keysPath)) keysPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "data", gen ? "films-gen" : "films-port", fid, "sim-keys.json"));
                    if (!File.Exists(keysPath)) { Debug.Log($"[CubeSelfTest] NOTE {fid}: {keysPath} is not there; its simulation is not compared with the reference numbers (skipped)"); continue; }
                    // read as the app reads: "pack:<pack>/<path>" resolves into cellular/packs (CellRefPath)
                    string root = Path.Combine(Application.streamingAssetsPath, Folder);
                    CellularFilm sf = null; object kj = null; string err = null;
                    try
                    {
                        kj = CellJson.Parse(File.ReadAllText(keysPath));
                        var ship = CellJson.Get(CellJson.Parse(File.ReadAllText(Path.Combine(root, "cellular", fid, "film.json"))), "ship");
                        var shipFiles = CellJson.Get(ship, "files") as Dictionary<string, object>;   // atoms, pictures: ship.files maps them into packs
                        var readCache = new Dictionary<string, byte[]>();   // (as LoadCellular: one inflated copy per name without ".gz")
                        sf = CellularFilm.Load(f =>
                        {
                            string key = CellularFilm.CellKey(f);
                            if (!readCache.TryGetValue(key, out var b)) { string p = Path.Combine(root, CellRefPath(fid, f, shipFiles)); readCache[key] = b = CellularFilm.CellUnpack(p, File.ReadAllBytes(p)); }
                            return b;
                        }, fid);
                    }
                    catch (Exception e) { err = e.Message; }
                    if (sf == null || sf.Sim == null) { Check(false, $"{fid}: simulation against the reference numbers: the film or its keys did not load ({err ?? "no simulation"})"); continue; }
                    if (gen)
                    {
                        var g = sf.Sim as CellFilmSimGeneric;
                        var res = CellSimKeyCheck.RunFilm(fid, sf.Sim, sid => g?.SetSegment(sid), sf.Json, kj, 0);
                        Check(g != null && res.Total > 0 && res.Unmapped.Count == 0 && res.Pass >= res.Total * CellSimKeyPassShare, $"generated film, simulation against sim_ref: {res.Summary} (need {CellSimKeyPassShare * 100:F0} %)");
                    }
                    else
                    {
                        var res = CellSimKeyCheck.Run(fid, sf.Sim, kj);
                        Check(res.Total > 0 && res.Unmapped.Count == 0 && res.Pass >= res.Total * CellSimKeyPassShare, $"simulation against the page: {res.Summary} (need {CellSimKeyPassShare * 100:F0} %)");
                    }
                    // the copy's meshes and textures go (the app's own copy of the film is untouched)
                    var gone = new HashSet<UnityEngine.Object>();
                    foreach (var m in sf.Meshes.Values) gone.Add(m);
                    foreach (var d in sf.Draws) { gone.Add(d.Mesh); gone.Add(d.Full); gone.Add(d.Thin); gone.Add(d.Tex); if (d.Perf != null) { foreach (var v in d.Perf.Lods.Count > 0 ? new List<CellularFilm.PerfVariant>(d.Perf.Lods) { d.Perf.Base } : new List<CellularFilm.PerfVariant> { d.Perf.Base }) { if (v == null) continue; gone.Add(v.Mesh); if (v.ChunkMesh != null) foreach (var m in v.ChunkMesh) gone.Add(m); if (v.GroupMesh != null) foreach (var m in v.GroupMesh) gone.Add(m); } } }
                    foreach (var ps in sf.Points) foreach (var part in ps.Parts) gone.Add(part.mesh);
                    foreach (var o in gone) if (o != null) Destroy(o);
                    yield return null;
                }
                CellFilmSimGlycolysis.FilmJson = CellFilmSimPentose.FilmJson = CellFilmSimBetaOxidation.FilmJson = CellFilmSimUrea.FilmJson = CellFilmSimGeneric.FilmJson = keepJson;
            }

            // 9g. The frame-rate record (AnatomyCubeCellularFps.cs): the steps seen here have rows; the end of a run makes the summary
            // panel (the three slowest steps) and appends the CSV the headset writes to its own persistentDataPath.
            if (m_Cell != null && m_CellFps != null)
            {
                // (a step is in the summary after half a second of it: the stage pictures above may leave every step shorter than that
                // when the editor's frames are quick - the film plays one sentence for 0.8 s of real time first)
                { var s0 = m_Cell.Segs[0]; Seek(s0.Start + 0.1f); CellPlay(); float until = Time.realtimeSinceStartup + 0.8f; while (Time.realtimeSinceStartup < until) yield return null; CellPause(); }
                int rows = 0; foreach (var r in m_CellFps) if (r.Frames > 0) rows++;
                bool perfWas = CellPerfShown;
                if (perfWas) CellTogglePerf();
                m_CellFpsDone = false; CellFpsFinish("self-test", true); yield return Frames(3);
                Check(!CellFpsPanelShown, "finishing with diagnostics off keeps the per-step report hidden");
                CellTogglePerf(); CellFpsShowPanel();
                bool csv = File.Exists(CellFpsCsvPath);
                Check(rows > 0 && CellFpsSummary != null && CellFpsSummary.Contains("FRAME RATE BY STEP") && CellFpsPanelShown && csv,
                    $"per-step frame rate: {rows} steps recorded; the summary panel shows the slowest ('{(CellFpsSummary ?? "none").Replace("\n", " | ")}'); CSV {(csv ? CellFpsCsvPath : "not written")}");
                Shot("fps-summary"); CellFpsHidePanel(); if (!perfWas) CellTogglePerf();
            }


            // 9h. The film chooser (0.2.55, owner standard points 7 and 8): the staged catalogue's categories hold every listed film
            //     exactly once, no category shown is empty, every listed film is staged, a page never shows more tiles than fit,
            //     titles read at arm's length, a film without a picture is a title tile (no empty quad), RECENT and FAVOURITES work
            //     through the real buttons (PlayerPrefs put back after), and one picture of each chooser page.
            // 9g2. The frame budget of every step of every listed film (Quest 3 model; AnatomyCubeCellularBudget.cs).
            yield return CellBudgetAll(prefix, cam);
            m_CellEyeOverride = cam.transform;
            // 9g3. The frame guard in the film (0.2.66, AnatomyFrameGuard.cs; after the frame budget, which measures the film as it was): a modelled GPU (18 ms at full quality, the 0.2.65
            //      headset reading in the fascicles) stands in for Meta's app GPU time, the guard runs as on the headset, at a step
            //      inside the muscle: it must bring the frame to <= 13 ms with its levers, the film's shed level must be the
            //      guard's, the FPS line must say what the guard does, and everything is put back after.
            if (m_Cell != null)
            {
                int deep = -1;
                for (int k = 0; k < m_Cell.Segs.Length; k++) { Seek(m_Cell.Segs[k].Start + 0.1f); if (CellBoxRealSize < 0.01) { deep = k; break; } }
                if (deep < 0) deep = m_Cell.Segs.Length / 2;
                if (m_CellFilmId == CellKrebs)
                    for (int k = 0; k < m_Cell.Segs.Length; k++) if (m_Cell.Segs[k].Id == "s3") { deep = k; break; }
                Seek(m_Cell.Segs[deep].Start + (m_CellFilmId == CellKrebs ? m_Cell.Segs[deep].Dur * 0.5f : 0.1f)); CellPlay();
                m_Guard.Reset(); m_GuardSetFov = -1f; GuardFakeLoadMs = 18f;
                yield return Frames(150);   // 150 headset frames: about 2 s
                CellPause(); yield return Frames(2);
                float ms = AnatomyFrameGuard.ModelMs(18f, m_Guard);
                string top = m_CellTopShown.ToString(); int at = top.IndexOf("guard:", StringComparison.Ordinal);
                string phrase = at >= 0 ? top.Substring(at, Math.Min(40, top.Length - at)).Split('<')[0].Split('\n')[0] : "(none)";
                bool box = CellBoxRealSize < 0.5;
                Check(ms <= 13f && m_CellLod == m_Guard.Shed && at >= 0 && (box ? m_Guard.Scale < 0.99f : m_Guard.Scale >= 0.999f) && GuardSource == "test model",
                    $"frame guard in the film ({m_Cell.Segs[deep].Id}, box {CellularFilm.UnitStr(CellBoxRealSize)}): modelled 18 ms brought to {ms:0.0} ms (<= 13) by res {m_Guard.Scale * 100f:0} %, fov step {m_Guard.FovStep}, shed {m_Guard.Shed} (film shed level {m_CellLod}), MSAA {(m_Guard.MsaaLow ? 2 : 4)}x, effort {m_Guard.Effort:0.00}; source '{GuardSource}'; FPS line: '{phrase}'");
                GuardFakeLoadMs = -1f; m_Guard.Reset(); m_CellLod = 0; m_GuardSetFov = -1f; XrFrameLock.FoveationOverride = CubeFoveation;
                yield return Frames(2);
            }

            // 9g4. The tissue level's proactive quality (0.2.67, AnatomyFrameGuard.cs CellTissueQTick / GuardApply): in the Krebs film, at
            //      the fascicles (s3 and s4 at 85 %) the app asks for foveation high, render scale 0.8 and MSAA 2x before anything is
            //      measured, and draws the tissue one layer per pixel; at s1 and s2 (the body) none of it - full resolution, the body
            //      stays sharp. A sustained overload carries guard effort across each seek.
            if (m_Cell != null)
            {
                if (m_CellFilmId != CellKrebs) yield return StartCellular(CellKrebs);
                var seen = new System.Text.StringBuilder(); bool ok = m_Cell != null;
                foreach (var (sid, want) in new[] { ("s1", false), ("s2", false), ("s3", true), ("s4", true), ("s5", false), ("s6", false), ("s7", false), ("s13", false), ("s3", true), ("s1", false) })
                {
                    int k = -1; for (int i = 0; i < m_Cell.Segs.Length; i++) if (m_Cell.Segs[i].Id == sid) { k = i; break; }
                    if (k < 0) { ok = false; seen.Append(sid).Append(" missing; "); continue; }
                    var sg = m_Cell.Segs[k];
                    Seek(sg.Start + sg.Dur * 0.85f); GuardFakeLoadMs = 32f;
                    yield return Frames(40);
                    bool on = CellTissueQ, full = QualityViewport == 1f && QualityRenderScale >= 0.999f && QualityMsaa >= 4 && QualityFoveation < 0.3f;
                    bool tq = QualityRenderScale <= TissueRenderScale + 0.001f && QualityRenderScale >= m_Guard.MinScale - 0.001f && QualityMsaa <= 2 && QualityFoveation >= 0.999f;
                    bool pass = want ? on && tq : !on && full;
                    ok &= pass;
                    seen.Append(sid).Append(" (box ").Append(CellularFilm.UnitStr(CellBoxRealSize)).Append(", ").Append(m_Cell.InfoAt(CellDistance).Name).Append("): ")
                        .Append(on ? "tissue Q" : "full").Append(", render ").Append((QualityRenderScale * 100f).ToString("0")).Append(" %, MSAA ").Append(QualityMsaa)
                        .Append("x, fov ").Append(QualityFoveation.ToString("0.00")).Append(pass ? "" : " WRONG").Append("; ");
                }
                string top = m_CellTopShown.ToString(); bool line = top.Contains("render ") && top.Contains("MSAA ") && top.Contains("FFR ") && top.Contains("app GPU ") && top.Contains("(guard: ");
                Check(ok && line, $"tissue level quality (Krebs): {seen}FPS line has eye/render/viewport/MSAA/FFR/app GPU/guard source: {line}");
                GuardFakeLoadMs = -1f; m_Guard.Reset(); m_CellLod = 0; m_GuardSetFov = -1f; XrFrameLock.FoveationOverride = CubeFoveation;
                yield return Frames(2);
            }

            // 9g5. PROFILE GPU (0.2.68, AnatomyCubeCellularGpuProfile.cs): at the Krebs fascicles (s3 at 85 %, paused) with a modelled
            //      GPU (GuardFakeLoadMs) the sweep runs every case, applies and restores each, and shows the table; afterwards the scene
            //      is exactly as before: the same renderers on, render scale, MSAA, foveation, nothing of the film hidden.
            if (m_Cell != null)
            {
                if (m_CellFilmId != CellKrebs) yield return StartCellular(CellKrebs);
                int k3 = -1; for (int i = 0; i < m_Cell.Segs.Length; i++) if (m_Cell.Segs[i].Id == "s3") { k3 = i; break; }
                if (k3 >= 0) { var sg = m_Cell.Segs[k3]; Seek(sg.Start + sg.Dur * 0.85f); }
                if (CellPlaying) CellPause();
                m_Guard.Reset(); m_GuardSetFov = -1f; GuardFakeLoadMs = 6f;
                yield return Frames(20);
                var urpT = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
                var on0 = new HashSet<Renderer>();
                foreach (var r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) if (r.enabled && r.gameObject.activeInHierarchy && !r.name.StartsWith("gpu profile")) on0.Add(r);
                float rs0 = urpT != null ? urpT.renderScale : -1f, fov0 = XrFrameLock.FoveationOverride; int msaa0 = urpT != null ? urpT.msaaSampleCount : -1; int draws0 = CellDrawCalls;
                GpuProfPress();
                float gpT0 = Time.realtimeSinceStartup;
                yield return null;
                while (GpuProfRunning && Time.realtimeSinceStartup - gpT0 < 120f) yield return null;
                bool shown = GpuProfShown && GpuProfTable != null && GpuProfTable.Contains("baseline") && GpuProfTable.Contains("% of base");
                var on1 = new HashSet<Renderer>();
                foreach (var r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (r.enabled && r.gameObject.activeInHierarchy && !(m_GpPanel != null && r.transform.IsChildOf(m_GpPanel))) on1.Add(r);
                bool same = on0.SetEquals(on1);
                float rs1 = urpT != null ? urpT.renderScale : -1f, fov1 = XrFrameLock.FoveationOverride; int msaa1 = urpT != null ? urpT.msaaSampleCount : -1;
                bool quality = Mathf.Abs(rs0 - rs1) < 1e-4f && msaa0 == msaa1 && fov0 == fov1;
                bool filmOk = m_GpHide == 0 && !m_GpNoBack && !CellHlOff && m_GpOff.Count == 0 && !m_GpSkyHeld && !CellPlaying;
                bool all = GpuProfCases >= 10 && GpuProfApplied == GpuProfCases && GpuProfRestored == GpuProfCases;
                GpuProfCase("baseline", out float gB, out int tB, out _, out _);
                GpuProfCase("render scale 0.5", out _, out _, out float rsH, out _);
                GpuProfCase("MSAA off", out _, out _, out _, out int mOff);
                GpuProfCase("all film geometry hidden", out float gA, out int tA, out _, out _);
                bool cases = gB > 0f && tB > 0 && Mathf.Abs(rsH - 0.5f) < 0.01f && mOff == 1 && tA == 0 && gA < gB;
                bool csv = System.IO.File.Exists(GpuProfCsvPath) && System.IO.File.ReadAllText(GpuProfCsvPath).Contains("all film geometry hidden");
                yield return Frames(2);
                GpuProfPress();   // closes the table
                bool closed = !GpuProfShown;
                Check(shown && same && quality && filmOk && all && cases && csv && closed,
                      $"PROFILE GPU sweep (Krebs s3, modelled GPU): {GpuProfCases} cases, applied {GpuProfApplied}, restored {GpuProfRestored}; table shown {shown}; " +
                      $"renderers on before/after {on0.Count}/{on1.Count} same {same}; render scale {rs0:0.00}/{rs1:0.00} MSAA {msaa0}/{msaa1} fov {fov0:0.00}/{fov1:0.00} restored {quality}; film unhidden {filmOk}; " +
                      $"baseline {gB:0.0} ms {tB} tris, render 0.5 case at {rsH:0.00}, MSAA off case {mOff}x, all hidden {gA:0.0} ms {tA} tris: {cases}; csv {csv}; closed {closed}; draws {draws0}/{CellDrawCalls}");
                if (!shown || !cases) Debug.Log("[GpuProfile] table:\n" + GpuProfTable);
                GuardFakeLoadMs = -1f; m_Guard.Reset(); m_CellLod = 0; m_GuardSetFov = -1f; XrFrameLock.FoveationOverride = CubeFoveation;
                yield return Frames(2);
            }

            yield return CellChooserChecks(prefix, cam);

            // 9i. The body map (0.2.56, owner 17 Nov: the CELLULAR main menu): shown when CELLULAR opens with no film, every listed
            //     film reachable from exactly one site, every dot in the view and never hidden (front, side, back), hover feedback,
            //     a single-film dot plays its film in the same box from the map's view, a multi-film dot fans out 2-3 cards facing
            //     the user at three eye heights and choosing one plays it, HOME (hand page and the pill by the subtitles) returns,
            //     RESET VIEW and STOP still behave; pictures of the map and of the thigh's choices.
            yield return CellMapChecks(prefix, cam);

            // 10. Stop: the anatomy cube is back.
            StopCellular(); SetHandPage(HandLens); HandOpen = wasOpen;
            yield return Frames(3);
            Check(!CellularActive && !m_CellUi.gameObject.activeSelf && CellCalloutsShown >= 0, "STOP ends the film: its box, panels and labels are gone and the anatomy cube draws again");
            // 11. Every tab of the hand menu, for the text-overlap pass (owner, alpha1), and the panel's one height on all of them.
            {
                m_HandPreview = true; m_HandMenu.gameObject.SetActive(true);
                var ht = m_HandMenu.transform; ht.position = new Vector3(6f, 1.7f, -3f); ht.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
                cam.fieldOfView = 40f; cam.transform.position = ht.position - ht.forward * 0.45f + Vector3.up * 0.13f; cam.transform.rotation = Quaternion.LookRotation(ht.forward, Vector3.up);
                float hMin = 1e9f, hMax = 0f;
                foreach (var (page, tab) in new[] { (HandLens, "explore"), (HandStories, "how-it-works"), (HandSensors, "devices"), (HandHelp, "help"), (HandCellular, "cellular") })
                {
                    SetHandPage(page); for (int i = 0; i < 12; i++) yield return null;
                    // the test moves the panel itself, so the wrist code's fit is repeated here as it runs in the headset
                    float tall = 0f; foreach (var ph in m_HandMenu.PageHeight.Values) tall = Mathf.Max(tall, ph);
                    if (tall > 0f) m_HandMenu.FitGlass(tall);
                    yield return null;
                    hMin = Mathf.Min(hMin, m_HandMenu.GlassHeight); hMax = Mathf.Max(hMax, m_HandMenu.GlassHeight);
                    Shot("hand-tab-" + tab, 1200, 1200);
                }
                Check(hMax - hMin < 1e-4f, $"the hand panel has one height on every tab ({hMax * 100f:F1} cm)");
                // ... and CELLULAR is not what sets it: its page fits inside the tallest other tab (the chooser never grows the panel).
                float others = 0f; foreach (var kv in m_HandMenu.PageHeight) if (kv.Key != HandCellular) others = Mathf.Max(others, kv.Value);
                float mine = m_HandMenu.PageHeight.TryGetValue(HandCellular, out float ch) ? ch : 0f;
                Check(mine > 0f && mine <= others + 1e-4f, $"the CELLULAR page ({mine * 100f:F1} cm, with the film chooser) fits inside the tallest other tab ({others * 100f:F1} cm): {(others - mine) * 100f:F1} cm to spare");
                SetHandPage(HandLens); m_HandMenu.gameObject.SetActive(false); m_HandPreview = false;
            }
            if (m_Menu != null) m_Menu.gameObject.SetActive(panelWas);
            Application.logMessageReceived -= OnLog;
            Check(missingGlyphs == 0, $"every character drawn exists in the font ({missingGlyphs} missing{(firstMissing != null ? ": " + firstMissing.Substring(0, Mathf.Min(140, firstMissing.Length)) : "")})");
            m_CellEyeOverride = null; Destroy(cam.gameObject);
            Debug.Log($"[CubeSelfTest] CELLULAR done, failures so far {SelfTestFailures}");
        }

        /// <summary>9h: the CELLULAR film chooser (AnatomyCubeCellularUi, "the film chooser").</summary>
        IEnumerator CellChooserChecks(string prefix, Camera cam)
        {
            IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
            void Shot(string name)
            {
                var rt = new RenderTexture(1200, 1200, 24) { antiAliasing = 4 };
                cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var t = new Texture2D(1200, 1200, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, 1200, 1200), 0, 0); t.Apply();
                RenderTexture.active = prev; cam.targetTexture = null;
                File.WriteAllBytes($"{prefix}-cellular-{name}.png", t.EncodeToPNG()); Destroy(t); rt.Release();
            }
            float until = Time.realtimeSinceStartup + 20f;
            while (!m_CellCatalogueDone && Time.realtimeSinceStartup < until) yield return null;
            Check(m_CellCatalogueDone && CellCatalogueLoaded && m_CellChipsBuilt && m_CellChipButtons.Count == m_CellCats.Count,
                $"chooser: the staged catalogue (cellular/catalogue.json) is read and its chips are made ({m_CellChipButtons.Count}): {CellCatalogueNote}");

            // a. Every listed film is in exactly one category: in the staged browse tree, and on the chips.
            var inTree = new Dictionary<string, int>(); string perr = null;
            try
            {
                void Walk(object node)
                {
                    foreach (var f in CellJson.Get(node, "films") as List<object> ?? new List<object>()) { string id = CellJson.Str(f); inTree[id] = (inTree.TryGetValue(id, out int k) ? k : 0) + 1; }
                    if (CellJson.Get(node, "children") is Dictionary<string, object> ch) foreach (var kv in ch) Walk(kv.Value);
                }
                var cj = CellJson.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, Folder, "cellular", "catalogue.json")));
                if (CellJson.Get(cj, "browse") is Dictionary<string, object> browse) foreach (var kv in browse) Walk(kv.Value);
            }
            catch (Exception e) { perr = e.Message; }
            var bad = new List<string>();
            foreach (var id in CellListed)
            {
                int tree = inTree.TryGetValue(id, out int r) ? r : 0, chips = 0;
                foreach (var c in m_CellCats) foreach (var f in c.Films) if (f == id) chips++;
                if (tree != 1 || chips != 1) bad.Add($"{id} ({tree} in the tree, {chips} on the chips)");
            }
            Check(perr == null && bad.Count == 0, $"chooser: each of the {CellListed.Length} listed films is in exactly one category, in the staged browse tree and on the chips" +
                (perr != null ? " (catalogue: " + perr + ")" : "") + (bad.Count > 0 ? "; not: " + string.Join(", ", bad) : ""));

            // b. No category shown is empty; the catalogue's categories without a listed film are not shown.
            var sb = new StringBuilder(); int empty = 0, unlisted = 0;
            foreach (var c in m_CellCats) { sb.Append($"{c.Label} ({c.System}{(c.System.Length > 0 ? " > " : "")}{c.About}): {string.Join(", ", c.Films)}; "); if (c.Films.Count == 0) empty++; foreach (var f in c.Films) if (!CellIsListed(f)) unlisted++; }
            Check(m_CellCats.Count > 0 && empty == 0 && unlisted == 0,
                $"chooser: {m_CellCats.Count} categories, none empty, only listed films: {sb}not shown (no listed film): {(m_CellCatsHidden.Count > 0 ? string.Join(", ", m_CellCatsHidden) : "none")}");

            // c. Every listed film is staged.
            var missing = new List<string>(); var noTile = new List<string>();
            foreach (var id in CellListed)
            {
                string dir = Path.Combine(Application.streamingAssetsPath, Folder, "cellular", id);
                if (!File.Exists(Path.Combine(dir, "film.json"))) missing.Add(id);
                if (!File.Exists(Path.Combine(Application.streamingAssetsPath, Folder, "cellular", "previews", id + ".jpg"))) noTile.Add(id);
            }
            Check(missing.Count == 0, $"chooser: every listed film's folder is staged (cellular/<film>/film.json, {CellListed.Length} films){(missing.Count > 0 ? "; missing: " + string.Join(", ", missing) : "")}");
            Check(noTile.Count == 0, $"chooser: every listed film has base APK preview artwork; missing [{string.Join(", ", noTile)}]");

            // The hand menu on CELLULAR, framed as in 9.
            bool menuWas = m_HandMenu.gameObject.activeSelf; int pageWas = m_HandMenu.CurrentPage, chipWas = CellChip;
            m_HandPreview = true; m_HandMenu.gameObject.SetActive(true); SetHandPage(HandCellular);
            var ht = m_HandMenu.transform; ht.position = cam.transform.position + new Vector3(0f, 0.2f, -3f); ht.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
            var keepPos = cam.transform.position; var keepRot = cam.transform.rotation; float keepFov = cam.fieldOfView;
            var eyeHold = new GameObject("cell chooser eye hold").transform; eyeHold.SetPositionAndRotation(keepPos, keepRot); m_CellEyeOverride = eyeHold;
            cam.fieldOfView = 40f; cam.transform.position = ht.position - ht.forward * 0.45f + Vector3.up * 0.13f; cam.transform.rotation = Quaternion.LookRotation(ht.forward, Vector3.up);
            yield return Frames(6);

            // What the tiles show now: their films, and whether anything is wrong with how they show them.
            string Tiles(out int shown, out int problems, out float minFont)
            {
                shown = 0; problems = 0; minFont = 99f; var d = new List<string>();
                for (int i = 0; i < CellTileSlots; i++)
                {
                    var s = m_CellSlots[i];
                    if (s.Id == null) { if (s.B.Chip.gameObject.activeSelf || !s.B.Hidden || s.Pic.enabled || s.TitleText.Length > 0) { problems++; d.Add($"tile {i}: unused but still there"); } continue; }
                    shown++;
                    bool tex = m_CellTileTex.TryGetValue(s.Id, out var tx) && tx != null;
                    if (tex && !(s.Pic.enabled && s.PicMat.mainTexture == tx)) { problems++; d.Add($"{s.Id}: its picture is not on its tile"); }
                    if (!tex) { problems++; d.Add($"{s.Id}: missing preview texture"); }
                    if (s.B.Hidden || !s.B.Chip.gameObject.activeSelf) { problems++; d.Add($"{s.Id}: its tile cannot be pressed"); }
                    s.Title.ForceMeshUpdate();
                    minFont = Mathf.Min(minFont, s.Title.fontSize);
                    if (s.Title.fontSize < CellTileTitleMin - 0.01f || s.Title.isTextTruncated) { problems++; d.Add($"{s.Id}: title '{s.Title.text}' at {s.Title.fontSize:F1}{(s.Title.isTextTruncated ? ", cut" : "")}"); }
                    d.Add(s.Id + (tex ? " (picture)" : " (title tile)"));
                }
                return string.Join(", ", d);
            }

            // d. Each category, through its own chip: its films on the tiles (never more than fit), one picture each.
            for (int ci = 0; ci < m_CellCats.Count && ci < m_CellChipButtons.Count; ci++)
            {
                var c = m_CellCats[ci];
                if (CellChip != ci) m_CellChipButtons[ci].Click(); while (CellChipPage != 0) CellNextPage();
                yield return Frames(4);
                string tiles = Tiles(out int shown, out int problems, out float minFont);
                int want = Mathf.Min(CellTileSlots, c.Films.Count); bool order = true;
                for (int i = 0; i < want; i++) if (m_CellSlots[i].Id != c.Films[i]) order = false;
                Check(CellChip == ci && shown == want && order && problems == 0 && m_CellChooserText.text.Contains(c.Label),
                    $"chooser {c.Label}: {shown} of its {c.Films.Count} films on the tiles ({tiles}); titles at {minFont:F1} pt or more (at least {CellTileTitleMin}); line '{m_CellChooserText.text}'");
                Shot("hand-chooser-" + c.Label.ToLowerInvariant());
            }

            // e. RECENT and FAVOURITES, through the real buttons; PlayerPrefs put back after.
            string recentWas = PlayerPrefs.HasKey("cell.recent") ? PlayerPrefs.GetString("cell.recent") : null, favWas = PlayerPrefs.HasKey("cell.fav") ? PlayerPrefs.GetString("cell.fav") : null;
            PlayerPrefs.SetString("cell.recent", ""); PlayerPrefs.SetString("cell.fav", ""); m_CellRecent = null; m_CellFav = null; m_CellListVer++;
            AnatomyCubeMenu.Button Btn(string text) { foreach (var b in m_HandMenu.Buttons) if (b.Page == HandCellular && b.Text == text) return b; return null; }
            var recentB = Btn("RECENT"); var favsB = Btn("FAVOURITES"); var favB = Btn("FAVOURITE");
            if (recentB == null || favsB == null || favB == null) Check(false, "chooser: RECENT, FAVOURITES and FAVOURITE are on the CELLULAR page");
            else
            {
                if (CellChip != CellChipRecent) recentB.Click(); yield return Frames(4);
                Tiles(out int shown0, out int p0, out _);
                bool emptyOk = CellChip == CellChipRecent && shown0 == 0 && p0 == 0 && m_CellChooserText.text.Contains("none yet");
                // open a film from its tile in its category
                string pick = CellIsListed("urea-cycle") ? "urea-cycle" : CellListed[0], other = pick == "glycolysis" ? CellKrebs : "glycolysis";
                int pc = m_CellCats.FindIndex(c => c.Films.Contains(pick));
                if (pc >= 0 && CellChip != pc) m_CellChipButtons[pc].Click();
                for (int p = 0; p < CellChipPages() && CellPageFilms().IndexOf(pick) < 0; p++) CellNextPage();   // (MORE, if it is on a later page)
                yield return Frames(4);
                if (CellularActive && m_CellFilmId == pick) { StopCellular(); yield return Frames(2); }
                var slot = Array.Find(m_CellSlots, s => s.Id == pick);
                if (slot != null) slot.B.Click?.Invoke();
                until = Time.realtimeSinceStartup + 60f; while (!(CellularActive && m_CellFilmId == pick) && Time.realtimeSinceStartup < until) yield return null;
                recentB.Click(); yield return Frames(4);
                bool recentOk = slot != null && CellularActive && m_CellFilmId == pick && m_CellSlots[0].Id == pick && PlayerPrefs.GetString("cell.recent", "").StartsWith(pick, StringComparison.Ordinal);
                Check(emptyOk && recentOk, $"chooser RECENT: empty at first ('{(emptyOk ? "none yet" : "NOT empty")}'); after pressing the {pick} tile the film plays and RECENT shows it first ({m_CellSlots[0].Id ?? "nothing"}), saved in PlayerPrefs ('{PlayerPrefs.GetString("cell.recent", "")}')");
                Shot("hand-chooser-recent");
                // FAVOURITE marks the film that is playing; a second film marked as the app marks it
                favB.Click(); CellToggleFavourite(other); if (CellChip != CellChipFavourites) favsB.Click(); yield return Frames(4);
                string tiles = Tiles(out int shown1, out int p1, out _);
                bool favOk = favB.On() && shown1 == 2 && p1 == 0 && m_CellSlots[0].Id == pick && m_CellSlots[1].Id == other && m_CellSlots[0].TitleText.Contains("FFE066")
                          && PlayerPrefs.GetString("cell.fav", "") == pick + "," + other;
                Shot("hand-chooser-favourites");
                favB.Click(); CellToggleFavourite(other); yield return Frames(4);
                Tiles(out int shown2, out int p2, out _);
                bool unfavOk = !favB.On() && shown2 == 0 && p2 == 0 && m_CellChooserText.text.Contains("none yet") && PlayerPrefs.GetString("cell.fav", "") == "";
                Check(favOk && unfavOk, $"chooser FAVOURITES: FAVOURITE on the playing {pick} and {other} marked: FAVOURITES shows {tiles} with gold titles, saved ('{pick},{other}'); unmarked again, FAVOURITES is empty ({shown2} tiles)");
            }
            // put PlayerPrefs back as they were
            if (recentWas == null) PlayerPrefs.DeleteKey("cell.recent"); else PlayerPrefs.SetString("cell.recent", recentWas);
            if (favWas == null) PlayerPrefs.DeleteKey("cell.fav"); else PlayerPrefs.SetString("cell.fav", favWas);
            PlayerPrefs.Save(); m_CellRecent = null; m_CellFav = null; m_CellListVer++;
            Check(PlayerPrefs.HasKey("cell.recent") == (recentWas != null) && PlayerPrefs.GetString("cell.recent", "") == (recentWas ?? "") && PlayerPrefs.HasKey("cell.fav") == (favWas != null) && PlayerPrefs.GetString("cell.fav", "") == (favWas ?? ""),
                "chooser: RECENT and FAVOURITES in PlayerPrefs put back as they were before the test");
            if (chipWas >= 0 && chipWas < m_CellCats.Count && CellChip != chipWas) m_CellChipButtons[chipWas].Click();

            m_HandMenu.gameObject.SetActive(menuWas); m_HandPreview = false; SetHandPage(pageWas);
            cam.transform.SetPositionAndRotation(keepPos, keepRot); cam.fieldOfView = keepFov; m_CellEyeOverride = cam.transform; Destroy(eyeHold.gameObject);
        }

        /// <summary>v0258: every data film loaded in the editor and failed on the Quest - the APK holds "meshes.bin" where
        /// StreamingAssets holds "meshes.bin.gz", and the editor never reads the APK. With CELL_APK=<path to the APK> (the
        /// build chain sets it after BuildCubeAndroid) every file each listed film needs is looked up in the APK itself, by the
        /// name the device asks for. Without it: the same rule against StreamingAssets ("x.gz" there must ship as "x").</summary>
        void CellApkNameCheck()
        {
            // ADD-ON MODULES (0.2.60): an APK that lists its own films (cellular/apk-films.json) is checked for those only; every
            // other listed film must then be in the add-on file CELL_ACM (the chain packs it), under its staged name or without ".gz".
            string apk = Environment.GetEnvironmentVariable("CELL_APK"), acm = Environment.GetEnvironmentVariable("CELL_ACM");
            var bad = new List<string>(); int n = 0, nApk = 0, nAcm = 0; bool was = CellApkNames; CellApkNames = true;
            HashSet<string> apkFilms = null;
            try
            {
                HashSet<string> inApk = null, inAcm = null;
                if (!string.IsNullOrEmpty(apk) && File.Exists(apk))
                {
                    inApk = new HashSet<string>();
                    using (var z = System.IO.Compression.ZipFile.OpenRead(apk))
                        foreach (var e in z.Entries)
                        {
                            inApk.Add(e.FullName);
                            if (e.FullName == "assets/" + Folder + "/cellular/apk-films.json")
                                using (var r = new StreamReader(e.Open())) { apkFilms = new HashSet<string>(); foreach (var f in CellJson.Get(CellJson.Parse(r.ReadToEnd()), "films") as List<object> ?? new List<object>()) apkFilms.Add(CellJson.Str(f)); }
                        }
                }
                if (apkFilms != null && !string.IsNullOrEmpty(acm) && File.Exists(acm))
                    using (var fs = new FileStream(acm, FileMode.Open, FileAccess.Read)) inAcm = new HashSet<string>(ZipIndex(fs).Keys);
                if (apkFilms != null && inAcm == null) bad.Add("the APK lists its own films but no add-on file was given (CELL_ACM=" + (acm ?? "") + ")");
                foreach (var id in CellListed)
                {
                    if (id == CellKrebs) continue;
                    string root = Path.Combine(Application.streamingAssetsPath, Folder);
                    bool inModule = apkFilms != null && !apkFilms.Contains(id);
                    foreach (var p in CellRequiredPaths(id, File.ReadAllText(Path.Combine(root, "cellular", id, "film.json"))))
                    {
                        n++; if (inModule) nAcm++; else nApk++;
                        bool ok = inModule ? inAcm != null && (inAcm.Contains(p) || inAcm.Contains(p + ".gz"))
                                : inApk != null ? inApk.Contains("assets/" + Folder + "/" + p) : File.Exists(Path.Combine(root, p)) || File.Exists(Path.Combine(root, p + ".gz"));
                        if (!ok && bad.Count < 6) bad.Add(id + (inModule ? " (add-on)" : "") + ": " + p);
                    }
                }
            }
            catch (Exception e) { bad.Add(e.GetType().Name + ": " + e.Message); }
            finally { CellApkNames = was; }
            Check(bad.Count == 0, $"device file names: the {n} files the {CellListed.Length - 1} data films fetch on the Quest (\".gz\" read without it) are " +
                (string.IsNullOrEmpty(apk) ? "staged (no CELL_APK given: the APK itself was not read)"
                 : apkFilms != null ? $"{nApk} in {Path.GetFileName(apk)} (its films: {string.Join(", ", apkFilms)}) and {nAcm} in the add-on {Path.GetFileName(acm ?? "")}" : "in " + Path.GetFileName(apk))
                + (bad.Count > 0 ? "; MISSING: " + string.Join(", ", bad) : ""));
        }

        /// <summary>9i: the CELLULAR body map (AnatomyCubeCellularMap). The test camera is the head the box is placed for.</summary>
        IEnumerator CellMapChecks(string prefix, Camera cam)
        {
            CellApkNameCheck();
            Debug.Log("[CubeSelfTest] ---- CELLULAR BODY MAP ----");
            IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
            var keepPos = cam.transform.position; var keepRot = cam.transform.rotation;
            // A picture as the eye sees it (the camera level, as the box was placed for it); the shots look 9 degrees down, as 9's.
            Texture2D Render(int w, int h)
            {
                var rt = new RenderTexture(w, h, 24) { antiAliasing = 4 };
                cam.aspect = w / (float)h; cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var t = new Texture2D(w, h, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
                RenderTexture.active = prev; cam.targetTexture = null; rt.Release();
                return t;
            }
            void Shot(string name)
            {
                var rot = cam.transform.rotation; cam.transform.rotation = rot * Quaternion.Euler(9f, 0f, 0f);
                var t = Render(1900, 1100); File.WriteAllBytes($"{prefix}-cellular-{name}.png", t.EncodeToPNG()); Destroy(t);
                cam.transform.rotation = rot; cam.ResetAspect();
            }
            Ray RayTo(Vector3 p) => new Ray(cam.transform.position, (p - cam.transform.position).normalized);
            bool Faces(Transform t, out float worst)
            {
                worst = Vector3.Dot(t.forward, (t.position - cam.transform.position).normalized);
                return worst > 0.985f;
            }
            string recentWas = PlayerPrefs.HasKey("cell.recent") ? PlayerPrefs.GetString("cell.recent") : null;
            if (CellularActive) StopCellular();
            CellMapClose(); yield return Frames(2);

            AnatomyCubeMenu.Button tab = null, home = null, stop = null, reset = null;
            foreach (var b in m_HandMenu.Buttons)
            {
                if (b.Kind == AnatomyCubeMenu.Kind.Tab && b.Text == "CELLULAR") tab = b;
                if (b.Page == HandCellular && b.Text == "HOME") home = b;
                if (b.Page == HandCellular && b.Text == "STOP") stop = b;
                if (b.Page == HandCellular && b.Text == "RESET VIEW") reset = b;
            }
            Check(tab != null && home != null && stop != null && reset != null, "body map: the CELLULAR tab, HOME (beside the player), STOP and RESET VIEW are on the hand menu");
            if (tab == null || home == null || stop == null || reset == null) yield break;

            // a. Pressing CELLULAR with no film: the body map.
            tab.Click();
            float until = Time.realtimeSinceStartup + 40f;
            while (!(CellMapReady && m_CellCatalogueDone) && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(4);
            Check(CellMapActive && !CellularActive && CellMapReady && CellMapTriangles > 20000 && m_CellSites.Count > 0 && CellMapDotsShown == m_CellSites.Count && m_HandMenu.CurrentPage == HandCellular
                  && m_CellMapRoot != null && m_CellMapRoot.gameObject.activeSelf,
                $"body map: pressing CELLULAR with no film shows the whole body in the view box ({CellMapTriangles} triangles, {CellMapDrawCalls} draws) and {CellMapDotsShown} of {m_CellSites.Count} dots; hint '{CellMapHint.Replace("\n", " | ")}'; {CellSiteNote}");

            // b. Every listed film reachable from exactly one site, through the cards as they open (each category, each page); a
            //    site with no listed film has no dot; no level ever shows more than three cards at once.
            var reach = new Dictionary<string, int>(); var tree = new StringBuilder(); int tooMany = 0;
            void Reach(string f) => reach[f] = (reach.TryGetValue(f, out int k) ? k : 0) + 1;
            foreach (var s in m_CellSites)
            {
                tree.Append(s.Key).Append(" [");
                if (s.Films.Count == 1) { Reach(s.Films[0]); tree.Append(s.Films[0]).Append(": plays at once"); }
                else
                {
                    var top = CellMapLevel(s, null);
                    if (top.Count > CellMapCardMax) tooMany++;   // (paged: allowed, but not today)
                    foreach (var it in top)
                    {
                        if (it.Film != null) { Reach(it.Film); tree.Append(it.Film).Append(" (").Append(it.GroupLabel).Append("), "); continue; }
                        var sub = CellMapLevel(s, it.Group); if (sub.Count > CellMapCardMax) tooMany++;
                        tree.Append(it.GroupLabel).Append(" > {");
                        foreach (var f2 in sub) { Reach(f2.Film); tree.Append(f2.Film).Append(' '); }
                        tree.Append("}, ");
                    }
                }
                tree.Append("]; ");
            }
            var notOnce = new List<string>();
            foreach (var id in CellListed) { int n = reach.TryGetValue(id, out int k) ? k : 0; if (n != 1) notOnce.Add($"{id} ({n})"); }
            int strays = 0; foreach (var kv in reach) if (!CellIsListed(kv.Key)) strays++;
            bool emptySite = m_CellSites.Exists(s => s.Films.Count == 0);
            Check(notOnce.Count == 0 && strays == 0 && !emptySite && tooMany == 0,
                $"body map: each of the {CellListed.Length} listed films is reachable from exactly one site, at most 3 cards per step: {tree}" +
                $"no dot (no listed film): {(m_CellSitesHidden.Count > 0 ? string.Join(", ", m_CellSitesHidden) : "none")}" + (notOnce.Count > 0 ? "; NOT once: " + string.Join(", ", notOnce) : ""));
            // ... and every listed film begins on the map's own picture (its first key is the map's view), so the start is seamless.
            var offKey = new List<string>();
            foreach (var id in CellListed)
            {
                try
                {
                    var fj = CellJson.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, Folder, "cellular", id, "film.json")));
                    var seg0 = CellJson.Str(CellJson.Get(CellJson.Arr(CellJson.Get(fj, "segs"))[0], "id"));
                    var key = CellJson.Get(CellJson.Get(fj, "keys"), seg0);
                    var tl = CellJson.Arr(CellJson.Get(key, "t")); var dl = CellJson.Arr(CellJson.Get(key, "dir"));
                    var t = new CellV3(CellJson.Num(tl[0]), CellJson.Num(tl[1]), CellJson.Num(tl[2])); var dir = new CellV3(CellJson.Num(dl[0]), CellJson.Num(dl[1]), CellJson.Num(dl[2])).Normalized;
                    double d = CellJson.Num(CellJson.Get(key, "d"));
                    if ((t - m_CellMapT0).Length > 1e-3 || Math.Abs(d - m_CellMapD0) > 1e-3 || CellV3.Dot(dir, m_CellMapDir0) < 0.9999) offKey.Add($"{id} (t {t.ToVector3()}, d {d:0.###})");
                }
                catch (Exception e) { offKey.Add(id + ": " + e.Message); }
            }
            Check(offKey.Count == 0, $"body map: every listed film's first key is the map's view (the whole body, {m_CellMapD0:0.##} m, front): a film chosen on the map starts on the same picture" + (offKey.Count > 0 ? "; not: " + string.Join(", ", offKey) : ""));
            // ... and the data team's sites as they gave them (batch B1): one site per site.key, each dot at site.dot (site.pos stays the
            //     true point, with a thin line to it where the two differ visibly), each highlight mesh read from the body-map pack through
            //     the pack resolver (no film's own mesh file is read), and a marker labelled as a marker, never as anatomy.
            {
                var bad = new List<string>(); var notes = new List<string>();
                try
                {
                    var cj = CellJson.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, Folder, "cellular", "catalogue.json")));
                    foreach (var fo in CellJson.Get(cj, "films") as List<object> ?? new List<object>())
                    {
                        string id = CellJson.Str(CellJson.Get(fo, "id")); if (!CellIsListed(id)) continue;
                        var so = CellJson.Get(fo, "site"); string key = CellJson.Str(CellJson.Get(so, "key"));
                        if (!m_CellSiteOf.TryGetValue(id, out var site)) { bad.Add(id + ": no site"); continue; }
                        if (site.Key != key) bad.Add($"{id}: on {site.Key}, catalogue says {key}");
                        var dl = CellJson.Arr(CellJson.Get(so, "dot"));
                        if (dl == null || (site.DotPos - new Vector3(CellJson.F(dl[0]), CellJson.F(dl[1]), CellJson.F(dl[2]))).magnitude > 1e-4f) bad.Add($"{id}: dot {site.DotPos} is not site.dot");
                        string mesh = CellJson.Str(CellJson.Get(CellJson.Get(so, "mesh"), "mesh"));
                        var mm = m_CellMapMeshes.Find(x => x.Name == mesh);
                        if (mm == null || mm.Mesh == null || !mm.File.StartsWith("pack:body-map/", StringComparison.Ordinal)) bad.Add($"{id}: highlight {mesh} not loaded from the body-map pack");
                    }
                }
                catch (Exception e) { bad.Add("catalogue: " + e.Message); }
                foreach (var mm in m_CellMapMeshes) if (!mm.File.StartsWith("pack:", StringComparison.Ordinal)) bad.Add($"{mm.Name} read from {mm.File}, not a pack");
                foreach (var s in m_CellSites)
                {
                    string text = s.LabelText != null ? s.LabelText.text : "";
                    if (s.MeshKind == "marker" && !text.Contains("not anatomy")) bad.Add($"{s.Key}: its marker is not labelled as a marker ('{text}')");
                    notes.Add($"{s.Key} ({s.Name}, {s.Films.Count}): dot {(s.Offset ? $"{(s.DotPos - s.Pos).magnitude * 100f:0.0} cm off its true point (a line to it when not touching another dot)" : "on its true point")}, lights {s.MeshName} ({s.MeshKind})");
                }
                for (int a = 0; a < m_CellSites.Count; a++)
                    for (int b = a + 1; b < m_CellSites.Count; b++)
                    {
                        float sep = (m_CellSites[a].Local - m_CellSites[b].Local).magnitude;
                        if (sep < 2.3f * CellMapDotR) bad.Add($"{m_CellSites[a].Key} and {m_CellSites[b].Key} dots overlap in the box ({sep * 1000f:0.0} mm apart)");
                    }
                Check(bad.Count == 0, $"body map: the data team's sites (B1): {string.Join("; ", notes)}" + (bad.Count > 0 ? "; WRONG: " + string.Join("; ", bad) : ""));
            }

            // c. Each dot projects inside the view and is not hidden behind the body: in a picture from the front, the side and the
            //    back, the pixel at each dot is the dot's own glow (they are drawn over everything).
            var dotNotes = new List<string>(); bool dotsOk = true;
            foreach (float yaw in new[] { 0f, 90f, 180f, 270f })
            {
                CellMapResetTurn(); CellMapTurn(yaw, 0f); yield return Frames(3);
                const int W = 1920, Hh = 1080;   // (dots are 9 mm across: about 7 pixels here)
                var tex = Render(W, Hh);
                int inside = 0, seen = 0; var miss = new List<string>();
                foreach (var s in m_CellSites)
                {
                    var vp = cam.WorldToViewportPoint(s.Room);
                    bool inV = s.InView && vp.z > 0f && vp.x > 0.03f && vp.x < 0.97f && vp.y > 0.03f && vp.y < 0.97f;
                    if (inV) inside++;
                    bool glow = false;
                    if (inV)
                        for (int dy = -2; dy <= 2 && !glow; dy++)
                            for (int dx = -2; dx <= 2 && !glow; dx++)
                            {
                                var c = tex.GetPixel(Mathf.RoundToInt(vp.x * W) + dx, Mathf.RoundToInt(vp.y * Hh) + dy);
                                glow = c.b > 0.58f && c.g > 0.45f && c.r < 0.6f && c.b - c.r > 0.25f;
                            }
                    if (glow) seen++; else miss.Add(s.Key + (inV ? " (covered)" : " (outside)"));
                }
                Destroy(tex); cam.ResetAspect();
                dotsOk &= inside == m_CellSites.Count && seen == m_CellSites.Count;
                dotNotes.Add($"{yaw:0} deg: {inside} inside, {seen} seen" + (miss.Count > 0 ? " - not: " + string.Join(", ", miss) : ""));
            }
            Check(dotsOk, $"body map: every dot projects inside the view and shows its own glow (never hidden by the body) from four sides: {string.Join("; ", dotNotes)}");
            CellMapResetTurn(); yield return Frames(3);
            Shot("bodymap");

            // d. Pointing at a dot: the highlight, a soft tick and a light buzz, as on every control.
            var multi = m_CellSites.Find(s => s.Key == "thigh-muscle" && s.Films.Count > 1);
            if (multi == null) { multi = m_CellSites[0]; foreach (var s in m_CellSites) if (s.Films.Count > multi.Films.Count) multi = s; }
            int multiIdx = m_CellSites.IndexOf(multi);
            var single = m_CellSites.Find(s => s.Key == "hip-marrow" && s.Films.Count == 1) ?? m_CellSites.Find(s => s.Films.Count == 1);
            {
                int ticks0 = CellMapHoverTicks, sounds0 = UiSounds;
                bool hov = CellMapRayHover(RayTo(multi.Room));
                bool again = CellMapRayHover(RayTo(multi.Room));   // the same thing again: no second tick
                int ticks1 = CellMapHoverTicks;
                CellMapRayHover(new Ray(cam.transform.position, Vector3.up));   // off it
                Check(hov && again && ticks1 == ticks0 + 1 && (m_Muted || UiSounds == sounds0 + 1),
                    $"body map: pointing at the {multi.Key} dot gives one hover tick ({ticks1 - ticks0}) with its sound ({UiSounds - sounds0} played{(m_Muted ? ", muted" : "")}) and buzz, as the other controls");
            }

            // e. A site with one listed film: the trigger plays it in the same box, the view gliding from the map's own.
            Vector3 boxAt = m_CellBoxPos; Quaternion boxRot = m_CellBoxRot;
            if (single == null) Check(false, "body map: a site with a single listed film to test with");
            else
            {
                string fid = single.Films[0];
                CellMapTurn(30f, 0f); yield return Frames(2);
                var mapDir = m_CellMapDir;
                bool trig = CellMapRayTrigger(RayTo(single.Room));
                until = Time.realtimeSinceStartup + 120f;
                while (!(CellularActive && m_CellFilmId == fid) && Time.realtimeSinceStartup < until) yield return null;
                bool started = CellularActive && m_CellFilmId == fid;
                bool sameBox = (m_CellBoxPos - boxAt).magnitude < 1e-4f && Quaternion.Angle(m_CellBoxRot, boxRot) < 0.01f;
                bool glide = m_CellEaseU < 1f && CellV3.Dot(m_CellEaseFrom.Dir.Normalized, mapDir.Normalized) > 0.999 && Math.Abs(m_CellEaseFrom.D - m_CellMapD0) < 1e-3;
                Check(trig && started && sameBox && glide && CellTime < 3f && !CellMapActive,
                    $"body map: the trigger on the {single.Key} dot (one listed film) plays {fid} from its start ({CellTime:0.0} s) in the same box ({(sameBox ? "unmoved" : "MOVED")}), the view gliding from the map's ({(glide ? "yes" : "no")}, eased {m_CellEaseU:0.00})");
                yield return Frames(3);

                // f. HOME beside the player: the film stops and the map is back, in the same box.
                home.Click(); yield return Frames(3);
                Check(!CellularActive && CellMapActive && (m_CellBoxPos - boxAt).magnitude < 1e-4f && CellMapOpenSite < 0 && CellMapDotsShown == m_CellSites.Count && CellV3.Dot(m_CellMapDir, m_CellMapDir0) > 0.9999,
                    $"HOME (hand page, beside the player): {fid} stops and the body map is back in the same box, facing you, {CellMapDotsShown} dots");
            }

            // g. A site with several films: the trigger fans out 2-3 cards facing you, at three eye heights; then one is chosen.
            {
                CellMapResetTurn(); yield return Frames(2);
                bool t2 = CellMapRayTrigger(RayTo(multi.Room)); yield return Frames(4);
                int n = CellMapCardsShown; var desc = new List<string>(); bool readable = true, facing = true; float worst = 1f;
                for (int i = 0; i < CellMapCardMax; i++)
                {
                    var it = CellMapCard(i); if (it == null) continue;
                    var tt = CellMapCardTitle(i); tt.ForceMeshUpdate();
                    if (tt.fontSize < 10.99f || tt.isTextTruncated) readable = false;
                    facing &= Faces(CellMapCardTransform(i), out float w); worst = Mathf.Min(worst, w);
                    desc.Add((it.Film != null ? it.Film : it.GroupLabel + " (" + string.Join(" + ", it.Films) + ")") + $" {tt.fontSize:0.#} pt");
                }
                Check(t2 && CellMapOpenSite == multiIdx && n >= 2 && n <= CellMapCardMax && readable && facing,
                    $"body map: the trigger on the {multi.Key} dot ({multi.Films.Count} films) fans out {n} cards ({string.Join(", ", desc)}), titles at 11 pt or more, every card facing the eye (worst {worst:0.000})");
                Shot("bodymap-thigh-choices");

                // the same at three eye heights: the cards, their heading, the pills and the label all face the eye
                var heights = new List<string>(); bool allFace = true;
                foreach (float eyeY in new[] { 1.2f, 1.6f, 1.9f })
                {
                    cam.transform.position = new Vector3(keepPos.x, eyeY, keepPos.z);
                    CellMapResetView(); yield return Frames(2);
                    CellMapRayTrigger(RayTo(multi.Room)); yield return Frames(3);
                    float w0 = 1f; bool ok = CellMapCardsShown >= 2;
                    for (int i = 0; i < CellMapCardMax; i++) if (CellMapCard(i) != null) { ok &= Faces(CellMapCardTransform(i), out float w); w0 = Mathf.Min(w0, w); }
                    ok &= Faces(m_CellMapHeadRoot, out float wh); ok &= Faces(m_CellMapPills[0].Root, out float wp); ok &= multi.LabelRoot != null && Faces(multi.LabelRoot, out float wl);
                    allFace &= ok; heights.Add($"{eyeY:0.0} m: {(ok ? "faces" : "NOT")} (worst card {w0:0.000})");
                }
                cam.transform.SetPositionAndRotation(keepPos, keepRot);
                CellMapResetView(); yield return Frames(2);
                Check(allFace, $"body map: cards, heading, CLOSE and the site label face the eye at three eye heights ({string.Join("; ", heights)})");

                // choosing: a category card opens its films; a film card plays it from the map
                CellMapRayTrigger(RayTo(multi.Room)); yield return Frames(3);
                int g = -1; for (int i = 0; i < CellMapCardMax; i++) if (CellMapCard(i) != null && CellMapCard(i).Group != null) { g = i; break; }
                string groupNote = "no category card at this site";
                if (g >= 0)
                {
                    var gi = CellMapCard(g);
                    CellMapRayTrigger(RayTo(CellMapCardTransform(g).position)); yield return Frames(3);
                    bool opened = CellMapOpenGroup == gi.Group && CellMapCardsShown == gi.Films.Count && m_CellMapPills[0].On && m_CellMapPills[0].Text.text.Contains("BACK");
                    groupNote = $"{gi.GroupLabel} opens its {CellMapCardsShown} films with BACK ({(opened ? "yes" : "NO")})";
                    if (!opened) Check(false, "body map: a category card opens its films: " + groupNote);
                }
                var pick = CellMapCard(0);
                string want = pick != null ? pick.Film : null;
                bool t3 = want != null && CellMapRayTrigger(RayTo(CellMapCardTransform(0).position));
                until = Time.realtimeSinceStartup + 120f;
                while (want != null && !(CellularActive && m_CellFilmId == want) && Time.realtimeSinceStartup < until) yield return null;
                Check(t3 && CellularActive && m_CellFilmId == want && (m_CellBoxPos - boxAt).magnitude < 0.05f && CellTime < 3f,
                    $"body map: choosing a card plays its film: {groupNote}; {want ?? "nothing"} plays from its start ({CellTime:0.0} s) in the map's box");
                yield return Frames(3);
            }

            // h. The HOME pill beside the film's subtitle strip (reachable with the hand menu closed) brings the map back too.
            {
                var pill = CellHomePillTransform;
                bool shown = pill != null && pill.gameObject.activeInHierarchy && Faces(pill, out _);
                bool hit = shown && CellHomePillRay(RayTo(pill.position));
                yield return Frames(3);
                Check(shown && hit && !CellularActive && CellMapActive, $"HOME pill beside the subtitle strip: shown while a film plays, facing you ({(shown ? "yes" : "no")}); the trigger on it stops the film and the body map is back ({(CellMapActive ? "yes" : "no")})");
            }

            // i. RESET VIEW on the map: the body facing you again, the box back in front, the choices closed.
            {
                CellMapTurn(70f, 25f); CellMapZoomBy(0.6f); yield return Frames(2); CellMapRayTrigger(RayTo(multi.Room)); yield return Frames(2);
                reset.Click(); yield return Frames(3);
                Check(CellV3.Dot(m_CellMapDir, m_CellMapDir0) > 0.9999 && Math.Abs(m_CellMapZoom - 1.0) < 1e-6 && CellMapOpenSite < 0 && m_CellPlaced && CellMapActive,
                    "RESET VIEW on the body map: the body faces you again at its own distance, the box in front of you, the choices closed");
            }

            // j. What the map costs (editor counts: the headset's frame time is measured there, not here).
            Check(CellMapTriangles < 120000 && CellMapDrawCalls <= 12,
                $"body map cost: {CellMapTriangles} triangles in {CellMapDrawCalls} draws (the body's meshes, one instanced draw for all {m_CellSites.Count} dots and one for their halos, the lines) - under the films' own whole-body step");

            // k. STOP on the map: back to the anatomy cube (the map closes; the film chooser stays on the page).
            stop.Click(); yield return Frames(3);
            Check(!CellMapActive && !CellularActive && !m_CellMapRoot.gameObject.activeSelf, "STOP on the body map: the map closes and the anatomy cube draws again");

            if (recentWas == null) PlayerPrefs.DeleteKey("cell.recent"); else PlayerPrefs.SetString("cell.recent", recentWas);
            PlayerPrefs.Save(); m_CellRecent = null; m_CellListVer++;
            cam.transform.SetPositionAndRotation(keepPos, keepRot); cam.ResetAspect();
        }
        /// <summary>ADD-ON MODULES (0.2.60, AnatomyCubeModules) alone: -cellModuleTest, with the module's films set aside
        /// (tools/cellular_release_films.sh addon), -cubeModules &lt;folder with the packed .acm&gt; and -cubeModulesData &lt;a scratch
        /// folder for the unpacked files&gt;. The start-up scan is held until (b), (d) and (c) have run:
        ///  (b) no module: Krebs opens; every other listed film is locked; pressing one (tile, map, direct) loads nothing and logs
        ///      no warning or error; it says which add-on holds it, in ASCII;
        ///  (d) a copy whose module.json needs a newer app is skipped, nothing unpacked;
        ///  (c) a copy with one byte flipped inside a film file is refused with a clear message, nothing mounted or left behind;
        ///  (a) the start-up scan mounts the real file: every size and SHA-256 checked, every film of it opens (with the device's
        ///      file names, no failed request) and reaches its first stage; Krebs still opens from StreamingAssets; nothing locked.
        /// -cellModuleBite: (c)'s copy is NOT corrupted, so (c) must FAIL (run in the normal state, (b) fails too): the checks bite.
        /// ADD-ON FROM FILE (0.2.61, AnatomyCubeModulePick), through the same copy + check + mount as a file from the picker:
        ///  (e) before (a): picked with too little free space, a picked file that is not an add-on, and a picked copy with one byte
        ///      flipped (pressed on the CELLULAR page's button): each refused with the loader's words, nothing left in the folder,
        ///      nothing mounted, still locked;
        ///  (f) after (a), with the module unmounted again: the real file picked from the body map's button is copied (progress
        ///      shown), mounted, and every film unlocks without a restart.
        /// -cellModulePickBite: (e)'s picked copy is NOT damaged, so (e) must FAIL (and (a) then finds the module already mounted).</summary>
        string ModulePickLastSeen = "";   // (e), (f): the last "copying" status seen while a pick ran
        IEnumerator CellModuleChecks(string prefix)
        {
            Debug.Log("[CubeSelfTest] ---- ADD-ON MODULES ----");
            IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
            bool bite = HasArg("-cellModuleBite");
            string dataRoot = Arg("-cubeModulesData"), modDir = Arg("-cubeModules"), good = null;
            try { if (modDir != null) { var l = Directory.GetFiles(modDir, "*.acm"); Array.Sort(l, StringComparer.Ordinal); if (l.Length > 0) good = Path.GetFullPath(l[0]); } } catch (Exception) { }
            Check(good != null && dataRoot != null, $"modules: a packed module in -cubeModules ({good ?? "none"}) and a scratch folder -cubeModulesData ({dataRoot ?? "none"})");
            if (good == null || dataRoot == null) { s_ModulesHold = false; yield break; }
            try { if (Directory.Exists(dataRoot)) Directory.Delete(dataRoot, true); } catch (Exception e) { Debug.Log("[CubeSelfTest] NOTE modules: scratch folder not cleared: " + e.Message); }   // (the test's own scratch)
            float until = Time.realtimeSinceStartup + 40f;
            while (!(m_CellCatalogueDone && s_ApkFilmsRead) && Time.realtimeSinceStartup < until) yield return null;
            var cam = new GameObject("ModuleTestCam").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.07f, 0.08f, 0.1f);
            cam.nearClipPlane = 0.02f; cam.fieldOfView = 72f; cam.enabled = false;
            cam.transform.position = new Vector3(6f, 1.5f, 0f); cam.transform.rotation = Quaternion.identity;
            m_CellEyeOverride = cam.transform;
            void Shot(string name, int w = 1600, int h = 1000)
            {
                var rt = new RenderTexture(w, h, 24) { antiAliasing = 4 };
                cam.aspect = w / (float)h; cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var t = new Texture2D(w, h, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
                RenderTexture.active = prev; cam.targetTexture = null; rt.Release(); cam.ResetAspect();
                File.WriteAllBytes($"{prefix}-modules-{name}.png", t.EncodeToPNG()); Destroy(t);
            }
            bool Ascii(string x) { foreach (char c in x) if (c > 126 || (c < 32 && c != '\n')) return false; return true; }
            // The CELLULAR page and the body map, as the hand sees them: the locked films greyed (pictures for review).
            IEnumerator Pictures(string tag)
            {
                var keepPos = cam.transform.position; var keepRot = cam.transform.rotation; float keepFov = cam.fieldOfView;
                AnatomyCubeMenu.Button tab = null; foreach (var b in m_HandMenu.Buttons) if (b.Kind == AnatomyCubeMenu.Kind.Tab && b.Text == "CELLULAR") tab = b;
                if (CellularActive) StopCellular();
                if (tab != null)
                {
                    m_CellPlaced = false; tab.Click();
                    float u = Time.realtimeSinceStartup + 40f; while (!(CellMapReady && m_CellCatalogueDone) && Time.realtimeSinceStartup < u) yield return null;
                    yield return Frames(6);
                    if (CellMapActive) { cam.transform.rotation = keepRot * Quaternion.Euler(9f, 0f, 0f); Shot("map-" + tag); cam.transform.rotation = keepRot; }
                }
                bool menuWas = m_HandMenu.gameObject.activeSelf;
                m_HandPreview = true; m_HandMenu.gameObject.SetActive(true); SetHandPage(HandCellular);
                var ht = m_HandMenu.transform; ht.position = keepPos + new Vector3(0f, 0.2f, -3f); ht.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
                var eyeHold = new GameObject("module test eye hold").transform; eyeHold.SetPositionAndRotation(keepPos, keepRot); m_CellEyeOverride = eyeHold;
                cam.fieldOfView = 40f; cam.transform.position = ht.position - ht.forward * 0.45f + Vector3.up * 0.13f; cam.transform.rotation = Quaternion.LookRotation(ht.forward, Vector3.up);
                yield return Frames(6);
                Shot("chooser-" + tag, 1200, 1200);
                string tiles = ""; for (int i = 0; i < CellTileSlots; i++) if (m_CellSlots[i] != null && m_CellSlots[i].Id != null) tiles += $"{m_CellSlots[i].Id}{(m_CellSlots[i].Locked ? " (ADD-ON)" : "")}; ";
                Debug.Log($"[CubeSelfTest] NOTE modules ({tag}): chooser tiles shown: {tiles}pictures {prefix}-modules-map-{tag}.png, -chooser-{tag}.png");
                m_HandPreview = false; m_HandMenu.gameObject.SetActive(menuWas);
                CellMapClose(); m_CellEyeOverride = cam.transform; Destroy(eyeHold.gameObject);
                cam.transform.SetPositionAndRotation(keepPos, keepRot); cam.fieldOfView = keepFov;
                yield return Frames(2);
            }
            IEnumerator OpenFilm(string id, Action<bool, string> done)
            {
                yield return StartCellular(id);
                bool open = CellularActive && m_Cell != null && m_Cell.Id == id; string why = open ? "" : "not opened";
                if (open)
                {
                    float u = Time.realtimeSinceStartup + 20f;
                    while (CellularActive && m_Cell.Stages.Length > 0 && CellStageNow < 0 && Time.realtimeSinceStartup < u) yield return null;
                    yield return Frames(3);
                    if (!CellularActive || m_Cell.Id != id) { open = false; why = "closed by itself"; }
                    else if (m_Cell.Stages.Length > 0 && CellStageNow < 0) { open = false; why = "no stage reached"; }
                    else why = m_Cell.Stages.Length > 0 ? $"stage {CellStageNow} '{m_Cell.Stages[Mathf.Clamp(CellStageNow, 0, m_Cell.Stages.Length - 1)].Title}'" : "no stages in its data (playing)";
                }
                if (CellularActive) StopCellular();
                yield return Frames(2);
                done(open, why);
            }

            // (b) No module mounted (the start-up scan is held).
            Check(s_ModulesHold && ModulesMounted.Count == 0, $"modules (b): no module mounted before the scan ({ModulesMounted.Count})");
            Check(CellApkListsFilms, "modules (b): the APK's own film list is read (cellular/apk-films.json, written by tools/cellular_release_films.sh addon)" + (CellApkListsFilms ? ": " + string.Join(", ", s_ApkFilms) : ": NOT THERE - every listed film counts as in the APK"));
            var locked = new List<string>(); var open0 = new List<string>();
            foreach (var id in CellListed) if (id != CellKrebs) (CellLocked(id) ? locked : open0).Add(id);
            Check(!CellLocked(CellKrebs) && open0.Count == 0 && locked.Count == CellListed.Length - 1,
                $"modules (b): Krebs is open, the other {CellListed.Length - 1} listed films are locked ({locked.Count} locked{(open0.Count > 0 ? "; NOT locked: " + string.Join(", ", open0) : "")})");
            {
                bool kFromApk = !ModuleHas("cellular/" + CellKrebs + "/film.json") && Uri("cellular/" + CellKrebs + "/film.json").Contains(Application.streamingAssetsPath);
                bool ok = false; string why = null; yield return OpenFilm(CellKrebs, (o, w) => { ok = o; why = w; });
                Check(kFromApk && ok, $"modules (b): Krebs opens from StreamingAssets with no module ({why}; from the APK: {kFromApk})");
            }
            {
                int errs = 0; string firstErr = null;
                // (the editor has no AR provider: AR Foundation's "No active ...Subsystem is available" when the passthrough session
                //  is switched back on is the editor's, not the app's; on the headset the subsystems exist. Since Krebs opens in
                //  1.5 s, not 11.5, that switch lands inside this window.)
                void OnLog(string c, string st, LogType t) { if (t != LogType.Log && !(Application.isEditor && c.StartsWith("No active UnityEngine.XR.ARSubsystems."))) { errs++; if (firstErr == null) firstErr = c; } }
                Application.logMessageReceived += OnLog;
                int fetch0 = CellFetchMisses; var badSay = new List<string>(); var badTip = new List<string>(); bool loadingSeen = false;
                foreach (var id in locked)
                {
                    m_Notice = "";
                    CellChoose(id); if (m_CellLoading) loadingSeen = true;
                    if (!(m_Notice.Contains("not installed") && m_Notice.Contains(CellAddonTitle) && Ascii(m_Notice))) badSay.Add(id + ": '" + m_Notice + "'");
                    CellMapPlay(id); StartCoroutine(StartCellular(id)); if (m_CellLoading) loadingSeen = true;
                    string tip = CellFilmTip(id); if (!(tip.Contains("ADD-ON") && tip.Contains("not installed") && Ascii(tip))) badTip.Add(id + ": '" + tip + "'");
                    yield return Frames(2); if (m_CellLoading) loadingSeen = true;
                }
                yield return Frames(30);
                Application.logMessageReceived -= OnLog;
                var loaded = locked.FindAll(id => m_CellFilms.ContainsKey(id));
                Check(locked.Count > 0 && loaded.Count == 0 && !loadingSeen && !CellularActive && m_CellMapOpening == null && errs == 0 && badSay.Count == 0,
                    $"modules (b): pressing each of the {locked.Count} locked films (tile, body map, direct) loads nothing ({loaded.Count} loaded, loading seen: {loadingSeen}), logs no warning or error ({errs}{(firstErr != null ? ": " + firstErr : "")}), and says which add-on holds it" +
                    (badSay.Count > 0 ? "; NOT said: " + string.Join(", ", badSay.GetRange(0, Mathf.Min(2, badSay.Count))) : ": '" + CellLockedText(locked.Count > 0 ? locked[0] : CellKrebs) + "'"));
                Check(badTip.Count == 0, $"modules (b): each locked film's hover tip says ADD-ON and not installed, in ASCII{(badTip.Count > 0 ? "; not: " + string.Join(", ", badTip.GetRange(0, Mathf.Min(2, badTip.Count))) : "")}");
                int lockedSites = 0, labelled = 0; foreach (var st in m_CellSites) if (CellSiteLocked(st)) { lockedSites++; if (CellMapLabelText(st).Contains("ADD-ON")) labelled++; }
                Check(m_CellSites.Count > 0 && lockedSites > 0 && labelled == lockedSites, $"modules (b): the body map keeps every site ({m_CellSites.Count}); {lockedSites} with only locked films, greyed and labelled ADD-ON ({labelled})");
            }
            yield return Pictures("locked");

            // (d) A module that needs a newer app: skipped, nothing unpacked.
            {
                string dir = prefix + "-mod-newer"; string why = null; bool patched = false;
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    Directory.CreateDirectory(dir); string f = Path.Combine(dir, "newer-app.acm"); File.Copy(good, f, true);
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.ReadWrite))
                    {
                        var e = ZipIndex(fs)["module.json"]; var b = new byte[e.Stored]; fs.Position = e.Offset; ReadFully(fs, b);
                        string js = Encoding.UTF8.GetString(b); var m = System.Text.RegularExpressions.Regex.Match(js, "\"minAppCode\": *([0-9]+)");
                        if (m.Success)
                        {
                            string to = new string('9', m.Groups[1].Length);   // (same length: the ZIP's offsets stay; 99999 > this app's code)
                            var nb = Encoding.UTF8.GetBytes(js.Substring(0, m.Groups[1].Index) + to + js.Substring(m.Groups[1].Index + m.Groups[1].Length));
                            if (nb.Length == b.Length && int.Parse(to) > CubeAppCode) { fs.Position = e.Offset; fs.Write(nb, 0, nb.Length); patched = true; }
                        }
                    }
                }
                catch (Exception e) { why = e.Message; }
                int n0 = ModuleNotes.Count;
                if (patched) yield return ModulesRun(new List<string> { dir }, dataRoot);
                string note = ModuleNotes.Count > n0 ? ModuleNotes[ModuleNotes.Count - 1] : "(nothing said)";
                bool nothing = ModulesMounted.Count == 0 && !Directory.Exists(Path.Combine(dataRoot, CellAddonSku + "-v1")) && !Directory.Exists(Path.Combine(dataRoot, CellAddonSku + "-v1.part"));
                Check(patched && nothing && note.Contains("needs app version code") && CellLockedCount() == CellListed.Length - 1,
                    $"modules (d): a copy whose minAppCode is above this app's ({CubeAppCode}) is skipped and nothing is unpacked: {note}{(why != null ? " (copy: " + why + ")" : "")}");
            }

            // (c) A copy with one byte flipped in a film file: refused, nothing mounted or left behind.
            {
                string dir = prefix + "-mod-damaged"; string why = null, victim = null; bool flipped = false;
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    Directory.CreateDirectory(dir); string f = Path.Combine(dir, "damaged.acm"); File.Copy(good, f, true);
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.ReadWrite))
                    {
                        ZipEntry big = default;
                        foreach (var kv in ZipIndex(fs)) if (kv.Key != "module.json" && kv.Value.Stored > big.Stored) { big = kv.Value; victim = kv.Key; }
                        if (victim != null && !bite)
                        {
                            long at = big.Offset + big.Stored / 2; fs.Position = at; int b = fs.ReadByte();
                            fs.Position = at; fs.WriteByte((byte)(b ^ 0x5A)); flipped = true;
                        }
                    }
                }
                catch (Exception e) { why = e.Message; }
                if (bite) Debug.Log("[CubeSelfTest] NOTE modules (c): -cellModuleBite - the copy is NOT damaged, so (c) must FAIL");
                int n0 = ModuleNotes.Count; m_Notice = "";
                yield return ModulesRun(new List<string> { dir }, dataRoot);
                string note = ModuleNotes.Count > n0 ? ModuleNotes[ModuleNotes.Count - 1] : "(nothing said)";
                bool nothing = ModulesMounted.Count == 0 && !Directory.Exists(Path.Combine(dataRoot, CellAddonSku + "-v1")) && !Directory.Exists(Path.Combine(dataRoot, CellAddonSku + "-v1.part"));
                Check((flipped || bite) && nothing && note.Contains("refused") && note.Contains("damaged") && note.Contains("SHA-256") && m_Notice.Contains("not installed") && CellLockedCount() == CellListed.Length - 1,
                    $"modules (c): a copy with one byte flipped in {victim} is refused with a clear message and nothing is mounted or left unpacked: {note}; on screen: '{m_Notice}'{(why != null ? " (copy: " + why + ")" : "")}");
                if (bite && ModulesMounted.Count > 0) Debug.Log("[CubeSelfTest] NOTE modules (c): the undamaged copy was mounted, as -cellModuleBite expects");
            }

            // (e) ADD-ON FROM FILE, refused: nothing is left in the folder, nothing mounted, still locked.
            string pickDir = prefix + "-mod-picked"; bool pickBite = HasArg("-cellModulePickBite");
            try { if (Directory.Exists(pickDir)) Directory.Delete(pickDir, true); } catch (Exception) { }
            s_ModulePickDir = pickDir;
            int LeftInPick() { try { return Directory.Exists(pickDir) ? Directory.GetFileSystemEntries(pickDir).Length : 0; } catch (Exception) { return -1; } }
            bool NothingUnpacked() => ModulesMounted.Count == 0 && !Directory.Exists(Path.Combine(dataRoot, CellAddonSku + "-v1")) && !Directory.Exists(Path.Combine(dataRoot, CellAddonSku + "-v1.part"));
            IEnumerator Pick(string file, Action start = null)
            {
                s_ModulePickFile = file; m_Notice = ""; ModulePickLastSeen = "";
                if (start != null) start(); else StartCoroutine(ModulePickFile(file));
                float u = Time.realtimeSinceStartup + 600f;
                yield return null;
                while (ModulePicking && Time.realtimeSinceStartup < u) { if (ModuleStatus.Contains("copying")) ModulePickLastSeen = ModuleStatus; yield return null; }
                s_ModulePickFile = null;
            }
            {
                // free space too small (the platform's answer replaced): refused before anything is copied
                s_ModuleFreeTest = 1048576; yield return Pick(good); s_ModuleFreeTest = -1;
                string onScreen = m_Notice;
                Check(ModulePickLast.Contains("not enough free space") && onScreen.Contains("not installed") && LeftInPick() == 0 && NothingUnpacked() && ModulePickLastSeen.Length == 0 && CellLockedCount() == CellListed.Length - 1,
                    $"modules (e): ADD-ON FROM FILE with 1 MB free refuses before copying: '{ModulePickLast}'; on screen '{onScreen}'; left in the folder: {LeftInPick()}");
                // not an add-on file (a picture): the loader's own words, nothing left
                string png = $"{prefix}-modules-chooser-locked.png", notAcm = prefix + "-mod-notacm.acm";
                try { File.Copy(File.Exists(png) ? png : good.Replace(".acm", ".notes.txt"), notAcm, true); } catch (Exception) { }
                yield return Pick(notAcm);
                onScreen = m_Notice;
                Check(File.Exists(notAcm) && ModulePickLast.StartsWith("refused") && (ModulePickLast.Contains("not an add-on file") || ModulePickLast.Contains("damaged")) && onScreen.Contains("not installed") && LeftInPick() == 0 && NothingUnpacked() && CellLockedCount() == CellListed.Length - 1,
                    $"modules (e): ADD-ON FROM FILE of a file that is not an add-on is refused with the loader's words and leaves nothing: '{ModulePickLast}'; on screen '{onScreen}'; left in the folder: {LeftInPick()}");
                // one byte flipped in a film file, pressed on the CELLULAR page's button
                string dmg = prefix + "-mod-pick-damaged.acm"; string victim = null; bool flipped = false;
                try
                {
                    File.Copy(good, dmg, true);
                    using (var fs = new FileStream(dmg, FileMode.Open, FileAccess.ReadWrite))
                    {
                        ZipEntry big = default;
                        foreach (var kv in ZipIndex(fs)) if (kv.Key != "module.json" && kv.Value.Stored > big.Stored) { big = kv.Value; victim = kv.Key; }
                        if (victim != null && !pickBite) { long at = big.Offset + big.Stored / 3; fs.Position = at; int b = fs.ReadByte(); fs.Position = at; fs.WriteByte((byte)(b ^ 0xA5)); flipped = true; }
                    }
                }
                catch (Exception e) { Debug.Log("[CubeSelfTest] NOTE modules (e): damaged copy not made: " + e.Message); }
                if (pickBite) Debug.Log("[CubeSelfTest] NOTE modules (e): -cellModulePickBite - the picked copy is NOT damaged, so (e) must FAIL");
                AnatomyCubeMenu.Button btn = m_CellAddonFile; bool shown = btn != null && !btn.Hidden && btn.Tip == ModulePickTip;
                yield return Pick(dmg, () => btn?.Click());
                onScreen = m_Notice;
                Check((flipped || pickBite) && shown && ModulePickLast.StartsWith("refused") && ModulePickLast.Contains("damaged") && ModulePickLast.Contains("SHA-256") && onScreen.Contains("not installed")
                      && ModulePickLastSeen.Contains("copying") && LeftInPick() == 0 && NothingUnpacked() && CellLockedCount() == CellListed.Length - 1,
                    $"modules (e): ADD-ON FROM FILE (the CELLULAR page's button, shown: {shown}) of a copy with one byte flipped in {victim}: copied ('{ModulePickLastSeen}'), refused, nothing left in the folder ({LeftInPick()}) or unpacked, still locked ({CellLockedCount()}): '{ModulePickLast}'; on screen '{onScreen}'");
                try { File.Delete(dmg); File.Delete(notAcm); } catch (Exception) { }
            }

            // (a) The start-up scan, released: the real file from -cubeModules.
            s_ModulesHold = false;
            until = Time.realtimeSinceStartup + 900f;
            while (!ModulesStartDone && Time.realtimeSinceStartup < until) yield return null;
            var mod = ((List<CubeModule>)s_ModulesMounted).Find(x => x.Sku == CellAddonSku);
            {
                bool marker = mod != null && File.Exists(Path.Combine(mod.Dir, ModuleMarker)) && !Directory.Exists(mod.Dir + ".part");
                Check(ModulesStartDone && mod != null && mod.Source == good && !mod.Reused && marker,
                    mod == null ? $"modules (a): the start-up scan mounts {Path.GetFileName(good)} (NOT mounted; notes: {string.Join(" | ", ModuleNotes)})"
                                : $"modules (a): the start-up scan mounts {Path.GetFileName(mod.Source)}: {mod.Sku} v{mod.Version} '{mod.Title}', {mod.Files.Count} files, {mod.Bytes / 1048576f:F1} MB unpacked to {mod.Dir}, every size and SHA-256 checked, marker written last (from -cubeModules: {mod.Source == good}, unpacked now: {!mod.Reused})");
            }
            if (mod != null)
            {
                bool was = CellApkNames; CellApkNames = true;   // the device's names ("x.gz" asked for as "x" first)
                int miss0 = CellFetchMisses; var bad = new List<string>(); var fine = new List<string>(); int n = 0;
                foreach (var id in mod.Items)
                {
                    if (!CellIsListed(id)) continue; n++;
                    bool fromMod = ModuleHas("cellular/" + id + "/film.json") && !CellLocked(id);
                    bool ok = false; string why = null; yield return OpenFilm(id, (o, w) => { ok = o; why = w; });
                    if (ok && fromMod) fine.Add(id + " (" + why + ")"); else bad.Add(id + ": " + (fromMod ? why : "not from the module"));
                }
                CellApkNames = was;
                Check(n == CellListed.Length - 1 && bad.Count == 0, $"modules (a): every one of the module's {n} listed films opens from the module and reaches its first stage{(bad.Count > 0 ? "; NOT: " + string.Join(", ", bad) : ": " + string.Join(", ", fine))}");
                Check(CellFetchMisses == miss0, $"modules (a): with the device's file names the module's films load with no failed request ({CellFetchMisses - miss0} files found only under their second name)");
                bool kFromApk = !ModuleHas("cellular/" + CellKrebs + "/film.json") && Uri("cellular/" + CellKrebs + "/film.json").Contains(Application.streamingAssetsPath);
                bool kOk = false; string kWhy = null; yield return OpenFilm(CellKrebs, (o, w) => { kOk = o; kWhy = w; });
                Check(kFromApk && kOk, $"modules (a): Krebs still opens from StreamingAssets with the module mounted ({kWhy})");
                var still = new List<string>(); foreach (var id in CellListed) if (CellLocked(id) || CellFilmTip(id).Contains("not installed")) still.Add(id);
                Check(still.Count == 0, $"modules (a): after the mount no film is locked and no tip says ADD-ON, without a restart{(still.Count > 0 ? "; still: " + string.Join(", ", still) : "")}");
                yield return Pictures("unlocked");
            }

            // (f) ADD-ON FROM FILE, accepted: the module unmounted again, the real file picked from the body map's button.
            {
                ModulesUnmountForTest(); yield return Frames(2);
                int lockedAgain = CellLockedCount();
                bool pillOn = false;
                if (CellularActive) StopCellular();
                CellMapOpen(); float u = Time.realtimeSinceStartup + 30f; while (!CellMapReady && Time.realtimeSinceStartup < u) yield return null;
                yield return Frames(4);
                pillOn = m_CellMapAddonPill != null && m_CellMapAddonPill.On && m_CellMapAddonPill.Root.gameObject.activeSelf;
                yield return Pick(good, () => CellMapAct(new CellMapHit { Kind = CellMapHitPill, Index = CellMapAddonPillIndex }));
                string onScreen = m_Notice, hint = CellMapHint ?? "";
                string dest = Path.GetFullPath(Path.Combine(pickDir, Path.GetFileName(good)));
                var pm = ((List<CubeModule>)s_ModulesMounted).Find(x => x.Sku == CellAddonSku);
                long len = File.Exists(dest) ? new FileInfo(dest).Length : -1, want = -2; try { using (var gs = File.OpenRead(good)) want = gs.Length; } catch (Exception) { }   // (good may be a link)
                bool parts = Directory.Exists(pickDir) && Directory.GetFiles(pickDir, "*.part").Length > 0;
                var still = new List<string>(); foreach (var id in CellListed) if (CellLocked(id) || CellFilmTip(id).Contains("not installed")) still.Add(id);
                Check(lockedAgain == CellListed.Length - 1 && pillOn && ModulePickLast == "mounted" && pm != null && pm.Source == dest && len == want && !parts && LeftInPick() == 1
                      && ModulePickLastSeen.Contains("copying") && onScreen.Contains("ready") && still.Count == 0 && CellLockedCount() == 0,
                    $"modules (f): ADD-ON FROM FILE (the body map's button, shown: {pillOn}; {lockedAgain} locked before) of the real file: copied ('{ModulePickLastSeen}') to {dest} ({len} of {want} bytes, no part file: {!parts}), mounted from it ({(pm != null ? pm.Source : "NOT mounted")}), "
                    + $"every film unlocked without a restart{(still.Count > 0 ? "; still locked: " + string.Join(", ", still) : "")}; '{ModulePickLast}'; on screen '{onScreen}'; hint '{hint.Replace("\n", " | ")}'");
                // one of its films opens from the copy's unpacked files
                string one = null; foreach (var id in CellListed) if (id != CellKrebs) { one = id; break; }
                bool ok = false; string why = null;
                if (one != null && pm != null) { bool was = CellApkNames; CellApkNames = true; yield return OpenFilm(one, (o, w) => { ok = o; why = w; }); CellApkNames = was; }
                Check(ok && ModuleHas("cellular/" + one + "/film.json"), $"modules (f): after ADD-ON FROM FILE, {one} opens from the module ({why})");
                CellMapClose();
            }

            // (g) The ADD-ONS card on the ? page (0.2.61, owner on 0.2.60: "On my hand panel I don't see anything to install add-on";
            //     AnatomyCubeAddonCard): the module unmounted again, the card says NOT INSTALLED with its cover, title, films and size,
            //     and the CELLULAR page's status line points at INSTALL ADD-ON; the card's own button pressed, through the same path
            //     as the editor's -cubeModulePick (s_ModulePickFile), copies and mounts the real file, and the card then says
            //     INSTALLED v1 with the films unlocked. Pictures of the card (and the whole ? page) in both states.
            //     -cellAddonCardBite: the state expected before the press is "INSTALLED v" (wrong), so that check must FAIL.
            {
                bool cardBite = HasArg("-cellAddonCardBite");
                string Plain(string x) => System.Text.RegularExpressions.Regex.Replace(x ?? "", "<[^>]+>", "");
                ModulesUnmountForTest(); s_AddonRefusal = null; m_ModuleNoticeUntil = 0f;
                if (CellularActive) StopCellular();
                yield return Frames(2);
                var keepPos = cam.transform.position; var keepRot = cam.transform.rotation; float keepFov = cam.fieldOfView;
                bool menuWas = m_HandMenu.gameObject.activeSelf;
                m_HandPreview = true; m_HandMenu.gameObject.SetActive(true); SetHandPage(HandHelp);
                var ht = m_HandMenu.transform; ht.position = keepPos + new Vector3(0f, 0.2f, -3f); ht.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
                { float tall = 0f; foreach (var ph in m_HandMenu.PageHeight.Values) tall = Mathf.Max(tall, ph); if (tall > 0f) m_HandMenu.FitGlass(tall); }   // (as on the wrist: one height on every tab)
                // the whole ? page, then the card close up (as the eye sees it from about 30 cm, a little above)
                void CardShots(string state)
                {
                    cam.fieldOfView = 60f; cam.transform.position = ht.position - ht.forward * 0.5f; cam.transform.rotation = Quaternion.LookRotation(ht.forward, Vector3.up);
                    Shot("addon-help-page-" + state, 1000, 1200);
                    Vector3 card = m_AddonCover != null ? m_AddonCover.transform.position + ht.right * 0.035f + Vector3.down * 0.03f : ht.position;
                    cam.fieldOfView = 40f; cam.transform.position = card - ht.forward * 0.36f + Vector3.up * 0.05f;
                    cam.transform.rotation = Quaternion.LookRotation(card - cam.transform.position, Vector3.up);
                    Shot("addon-card-" + state, 1200, 900);
                }
                yield return Frames(8);
                string before = Plain(AddonCardStateShown), filmsText = Plain(m_AddonFilmsText), sizeText = m_AddonSizeText;
                int nFilms = AddonFilms().Count;
                string coverName = AddonCoverShown ? m_AddonCover.sharedMaterial.mainTexture.name + " " + m_AddonCover.sharedMaterial.mainTexture.width + "x" + m_AddonCover.sharedMaterial.mainTexture.height : "none";
                var cb = m_AddonCardButton;
                bool btnOk = cb != null && !cb.Hidden && cb.Text == AddonInstallLabel && cb.Page == HandHelp && cb.Label != null && cb.Label.gameObject.activeInHierarchy && cb.Chip.gameObject.activeInHierarchy;
                string expect = cardBite ? "INSTALLED v" : "NOT INSTALLED";
                if (cardBite) Debug.Log("[CubeSelfTest] NOTE modules (g): -cellAddonCardBite - the card is expected to say INSTALLED before the press, so the next check must FAIL");
                CardShots("not-installed");
                Check(before.StartsWith(expect) && !before.StartsWith("NOT INSTALLED:") && CellLockedCount() == CellListed.Length - 1 && AddonCoverShown && btnOk
                      && nFilms == CellListed.Length - 1 && filmsText.StartsWith(nFilms + " narrated films:") && sizeText.Contains(" MB") && Ascii(before + filmsText + sizeText + AddonHowTo + (cb?.Tip ?? "")),
                    $"modules (g): the ? page's ADD-ONS card before INSTALL ADD-ON says '{before}' (expected: starts with '{expect}'); cover {coverName}; title '{CellAddonTitle}'; '{filmsText}'; '{sizeText}'; "
                    + $"its INSTALL ADD-ON button on the ? page: {btnOk}; {CellLockedCount()} films locked; pictures {prefix}-modules-addon-card-not-installed.png, -addon-help-page-not-installed.png");
                string pointer = Plain(CellStatusLine());
                bool cellBtn = m_CellAddonFile != null && m_CellAddonFile.Text == AddonInstallLabel && ModulePickOffered;
                Check(pointer.Contains(AddonGetLabel()) && pointer.Contains("? > ADD-ONS") && cellBtn,   // (0.2.63: the GET ADD-ON bar at the top of the page)
                    $"modules (g): while films are locked the CELLULAR page's status line points at the button: '{pointer}'; its INSTALL ADD-ON button is offered: {cellBtn}");
                // the card's button, the -cubeModulePick way (the editor has no picker; s_ModulePickFile stands for -cubeModulePick)
                var kinds = new List<string>(); int maxPct = -1; float u = Time.realtimeSinceStartup + 600f;
                s_ModulePickFile = good; m_Notice = "";
                cb?.Click();
                yield return null;
                while (ModulePicking && Time.realtimeSinceStartup < u)
                {
                    string s = Plain(AddonCardStateShown), k = System.Text.RegularExpressions.Regex.Replace(s, "[0-9]+ %", "n %");
                    var mp = System.Text.RegularExpressions.Regex.Match(s, "COPYING ([0-9]+) %"); if (mp.Success) maxPct = Mathf.Max(maxPct, int.Parse(mp.Groups[1].Value));
                    if (kinds.Count == 0 || kinds[kinds.Count - 1] != k) kinds.Add(k);
                    yield return null;
                }
                s_ModulePickFile = null;
                yield return Frames(4);
                string after = Plain(AddonCardStateShown);
                var gm = ((List<CubeModule>)s_ModulesMounted).Find(x => x.Sku == CellAddonSku);
                bool viaPick = gm != null && gm.Source == Path.GetFullPath(Path.Combine(pickDir, Path.GetFileName(good)));
                CardShots("installed");
                Check(after.StartsWith("INSTALLED v1") && after.Contains((CellListed.Length - 1) + " films unlocked") && ModulePickLast == "mounted" && viaPick && CellLockedCount() == 0
                      && kinds.Exists(x => x.StartsWith("COPYING")) && maxPct >= 0 && AddonPointerLine() == null && m_AddonSizeText.Contains("installed"),
                    $"modules (g): INSTALL ADD-ON on the card (the -cubeModulePick path) copied and mounted {Path.GetFileName(good)} ({(viaPick ? "from the app's add-on folder" : "NOT from the picked copy")}): the card went '{string.Join("' > '", kinds)}' (copying up to {maxPct} %) "
                    + $"and now says '{after}', '{m_AddonSizeText}'; {CellLockedCount()} films locked; '{ModulePickLast}'; pictures {prefix}-modules-addon-card-installed.png, -addon-help-page-installed.png");
                m_HandPreview = false; m_HandMenu.gameObject.SetActive(menuWas); SetHandPage(HandLens);
                cam.transform.SetPositionAndRotation(keepPos, keepRot); cam.fieldOfView = keepFov;
            }
#if UNITY_EDITOR
            yield return CellStoreChecks(prefix, good, dataRoot, cam);   // 0.2.62: the add-on through the store, platform answers faked (AnatomyCubeAddonStoreTest)
#endif
#if UNITY_EDITOR
            yield return MainPanelChecks(prefix, good, cam);   // 0.2.63: the main panel = the hand menu; GET ADD-ON where a locked film is met (AnatomyCubeMainPanelTest)
#endif
            s_ModulePickDir = null;
            m_CellEyeOverride = null; Destroy(cam.gameObject);
            Debug.Log($"[CubeSelfTest] ADD-ON MODULES done, failures so far {SelfTestFailures}");
        }
    }
}
