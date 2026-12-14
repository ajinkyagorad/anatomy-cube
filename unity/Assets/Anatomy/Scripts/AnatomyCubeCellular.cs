using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// CELLULAR (0.3.0, owner: "the same engine moves into the Anatomy Cube Quest app"): the Krebs-cycle film inside the app,
    /// native (no WebView). One continuous true-scale zoom from the body to the matrix of one mitochondrion in the right
    /// vastus lateralis, inside a 60 cm specimen box in the room, with the web film's narration, timeline, sources and labels
    /// (krebs/site/app.html v18 is the reference; DESIGN.md holds the rules).
    ///
    /// This file: loading, the film's clock and camera, the per-frame draw. The scene itself is CellularFilm
    /// (AnatomyCubeCellularFilm / Sim / Audit); the box, panels, callouts, menu page and input are AnatomyCubeCellularUi.
    ///
    ///  - The film starts GUIDED (its own camera angles); turning by hand switches to EXPLORE: the box stays where you put it
    ///    and never turns by itself, the angle is yours, and the step's subject stays centred and framed. Nothing follows the gaze.
    ///  - Time and angle are separate axes (owner, 0.2.54 headset test). The view is a pure function of the narration time
    ///    (CellFilmView): turning, looking round or zooming by hand never pauses, slows or moves it. Only the TIME slider and
    ///    the sentence skips move the timeline; backward replays that stretch with its narration from the right word.
    ///  - A zoom by hand is a factor on the film's own distance (the narration's zoom carries on under it); it is given back,
    ///    eased, at the next sentence, skip or seek.
    ///  - Each sentence frames the whole subject the narration names (AnatomyCubeCellularView: CellFrameFilm).
    ///  - Drawing: every draw is GPU-instanced; instances outside the box are skipped on the CPU; a level that has faded out
    ///    costs nothing; a protein's atoms load only when you point at it.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public const int HandCellular = 6;
        public const float CellHalf = 0.3f;                       // the specimen box: 60 cm
        const float CellTan = 0.41421356f;                         // tan(45 deg / 2): the film's field of view fills the box
        public const string CellKrebs = "krebs";
        /// <summary>The films read from their own files (film.json and what it names), beside the Krebs cycle, which is built in code.</summary>
        public static readonly string[] CellDataFilms = { "glycolysis", "beta-oxidation", "urea-cycle", "pentose-phosphate" };
        /// <summary>The films the CELLULAR chooser lists (0.2.55): the five ported films and the generated films that passed the app's
        /// full self-test and the data team's review at the Krebs bar. Only these appear; the chooser's categories come from the
        /// staged catalogue (cellular/catalogue.json) and a category without one of these films is not shown.</summary>
        public static readonly string[] CellListed = { CellKrebs, "glycolysis", "beta-oxidation", "urea-cycle", "pentose-phosphate",
            "electron-transport-atp-synthase", "fatty-acid-synthesis-liver", "fructose-metabolism-liver", "heme-biosynthesis", "cholesterol-biosynthesis-liver",
            "lipolysis-adipocyte", "ketone-bodies-liver",
            "kidney-glucose-reabsorption",
            HaemoglobinPilot, AquaporinPilot,
            "acetylcholine-neuromuscular-junction", "striated-muscle-contraction", "sodium-potassium-pump-muscle", "cardiac-excitation-contraction",
            "insulin-secretion-beta-cell", "glut4-translocation-muscle", "glycogen-synthesis-liver", "glycogen-breakdown-muscle", "gluconeogenesis",
            "dna-replication-erythroblast", "human-chromatin-genome",
        };   // 0.2.57: the two films whose gaps batch F16 closed
        public static bool CellIsListed(string id) => Array.IndexOf(CellListed, id) >= 0;
        /// <summary>Generated films staged for testing (anatomycell); those in CellListed are in the chooser, the rest are not
        /// listed (striated-muscle-contraction: close, not yet at the bar). The self-test checks whichever of these are staged.</summary>
        public static readonly string[] CellGenFilms = { "electron-transport-atp-synthase", "fatty-acid-synthesis-liver", "fructose-metabolism-liver", "heme-biosynthesis", "cholesterol-biosynthesis-liver",
            "striated-muscle-contraction", "sodium-potassium-pump-muscle", "glut4-translocation-muscle", "acetylcholine-neuromuscular-junction",
            "glycogen-breakdown-muscle", "gluconeogenesis", "ketone-bodies-liver", "glycogen-synthesis-liver", "insulin-secretion-beta-cell",
            "lipolysis-adipocyte", "dna-replication-erythroblast", "kidney-glucose-reabsorption", "cardiac-excitation-contraction" };   // (two-state proteins, behaviours.states: staged in the film-player worktree for the self-test)
        public static List<string> CellGenFilmsStaged()
        {
            var l = new List<string>();
            foreach (var f in CellGenFilms) if (System.IO.File.Exists(System.IO.Path.Combine(Application.streamingAssetsPath, Folder, "cellular", f, "film.json"))) l.Add(f);
            return l;
        }
        static readonly string[] CellDataFiles = { "meshes.bin", "meshes-gen.bin", "film-data.bin", "proteins.json", "ligands.json", "img/images.json" };
        static readonly string[] CellDataOptional = { "meshes-lod.bin", "meshes-gen-lod.bin", "film-data-lod.bin", "diagram.json", "meshes-perf.bin", "meshes-gen-perf.bin", "perf.json" };   // (diagram.json: the side mechanism diagram; a film without one has none)
        readonly Dictionary<string, CellularFilm> m_CellFilms = new Dictionary<string, CellularFilm>();
        string m_CellFilmId = CellKrebs;
        public string CellFilmId => m_CellFilmId;
        static readonly float[] CellRates = { 0.75f, 1f, 1.25f, 1.5f, 2f, 3f, 4f };
        static readonly string[] CellRateTags = { "075", "100", "125", "150", "200", "300", "400" };
        static readonly string[] CellFiles = { "meshes.bin", "timeline-zoom.json", "body2.json", "vl-section.json", "membrane.json", "proteins.json", "ligands.json", "img/images.json" };

        CellularFilm m_Cell;
        bool m_CellLoading; string m_CellError;
        public bool CellularActive { get; private set; }
        public bool CellularReady => m_Cell != null;
        public CellularFilm CellFilm => m_Cell;

        // The film (narration position, speed, mode) and the view (target, distance, direction: film frame, doubles).
        public bool CellPlaying { get; private set; }
        public float CellTime { get; private set; }
        public bool CellGuided { get; private set; }
        public bool CellSubtitles { get; private set; } = true;
        // The view region (DESIGN 0.59): a sphere (default) or a cube; a soft edge (default) or a hard one; its outline shown or not.
        // The default is the app's own: a cube with a crisp edge (owner, alpha1 evening: "keep the Anatomy Cube identity").
        public bool CellSphere { get; private set; }
        public bool CellSoftEdge { get; private set; }
        public bool CellOutline { get; private set; } = true;
        public void CellToggleShape() { CellSphere = !CellSphere; }
        public void CellToggleSoftEdge() { CellSoftEdge = !CellSoftEdge; }
        public void CellToggleOutline() { CellOutline = !CellOutline; }
        public int CellRateIndex { get; private set; } = 1;
        public float CellRate => CellRates[CellRateIndex];
        int m_CellSeg = -1; float m_CellClock, m_CellAudioSeek, m_CellSyncHold;
        // The film's view at CellTime (framed, with the viewer's zoom factor): recomputed from the time every frame.
        CellV3 m_CellT; double m_CellD = 2.7; CellV3 m_CellDir = CellularFilm.ExploreDir;
        /// <summary>The cue camera on (default). Off only for the self-test's measures of the sentences' own framing (4f) and the
        /// stage pictures, which are of the base path.</summary>
        public bool CellCueCamOn = true;
        /// <summary>The viewer's own zoom: a factor on the film's distance (1 = none). It never stops or moves the narration.</summary>
        double m_CellZoom = 1.0;
        public double CellZoomFactor => m_CellZoom;
        /// <summary>The direction EXPLORE holds (taken from the view at the moment it was entered); the viewer's turn goes on top.</summary>
        CellV3 m_CellExploreDir = CellularFilm.ExploreDir;
        // What is drawn: the film's view, eased - a skip, a seek or the slider never jumps the picture (DESIGN 0.595); the view
        // glides to the new place in about a second, along the same log-scale path the narration's own zoom takes.
        CellV3 m_CellST; double m_CellSD = 2.7; CellV3 m_CellSDir = CellularFilm.ExploreDir;
        CellularFilm.Key m_CellEaseFrom; float m_CellEaseU = 1f;
        public const float CellEaseSeconds = 1.1f;
        public double CellDistance => m_CellSD;
        void CellBeginEase() { if (m_CellEaseU < 1f) return; m_CellEaseFrom = new CellularFilm.Key { T = m_CellST, D = m_CellSD, Dir = m_CellSDir }; m_CellEaseU = 0f; }
        void CellSettle() { m_CellEaseU = 1f; m_CellST = m_CellT; m_CellSD = m_CellD; m_CellSDir = m_CellDir; }
        void CellShowTick(float dt)
        {
            if (m_CellEaseU >= 1f) { m_CellST = m_CellT; m_CellSD = m_CellD; m_CellSDir = m_CellDir; return; }
            m_CellEaseU = Mathf.Min(1f, m_CellEaseU + dt / CellEaseSeconds);
            double e = CellEase(m_CellEaseU), lf = Math.Log(m_CellEaseFrom.D), lt = Math.Log(m_CellD), d = Math.Exp(lf + (lt - lf) * e);
            bool big = Math.Abs(lt - lf) > 0.7 && Math.Abs(m_CellD - m_CellEaseFrom.D) > 1e-30;
            double w = big ? (d - m_CellEaseFrom.D) / (m_CellD - m_CellEaseFrom.D) : e;
            m_CellST = CellV3.Lerp(m_CellEaseFrom.T, m_CellT, w); m_CellSD = d; m_CellSDir = CellV3.Lerp(m_CellEaseFrom.Dir, m_CellDir, e).Normalized;
        }

        // The box in the room, and the viewer's own turn of the model inside it.
        Vector3 m_CellBoxPos; Quaternion m_CellBoxRot = Quaternion.identity, m_CellUser = Quaternion.identity;
        bool m_CellPlaced;
        Matrix4x4[] m_CellLevelM = new Matrix4x4[4];      // level -> room
        Matrix4x4[] m_CellLevelBox = new Matrix4x4[4];    // level -> the box's own frame (for culling)
        double m_CellK = 1;                                        // room metres per film metre
        public double CellBoxRealSize => 2 * CellHalf / m_CellK;   // what the box edge is in reality

        Material m_CellOpaque, m_CellFade, m_CellFadeZ, m_CellAdd, m_CellLine, m_CellLineUi, m_CellAtomMat;
        Material m_CellOpaqueCull, m_CellFadeCull, m_CellFadeZCull;   // the same with the inside faces culled (closed surfaces)
        Material m_CellPre, m_CellPreCull;                            // depth only, drawn before the solid things (see CellZFirst)
        /// <summary>Solid things are laid into the depth buffer first, so each pixel is shaded once whatever lies behind it
        /// (owner, 16 Nov: never under 72 FPS; the fibre and matrix shots stack many solid layers). Off only to measure against.</summary>
        public bool CellZFirst = true;
        /// <summary>The most layers of the film that may be shaded per pixel of the view (checked every 2 s by the self-test): a
        /// guard against getting worse than what was measured on 16 Nov 2026 (2.21 in the solid levels with the depth-first pass,
        /// 2.96 without; 3.73 among the translucent membranes of the matrix, which the frame-time guard can shed).</summary>
        public const float CellLayerBudget = 1.2f, CellLayerBudgetMatrix = 2.4f;   // (measured 16 Nov, the film alone: 0.82 at most in the solid levels, 1.71 among the cristae; earlier figures counted the panels' glass colour as layers. Guards against regressions, not a headset frame rate)
        readonly float[] m_CellSortKeys = new float[1023];
        Material[] m_CellCountMats; Vector2[] m_CellCountBlend; bool m_CellCounting;
        /// <summary>Triangles sent a second time by the depth-first pass (not part of CellTriangles, which is what is in view).</summary>
        public int CellPreTriangles { get; private set; }
        /// <summary>The self-test's measure of pixel work: every shaded fragment of the film adds 1/32 to the picture.</summary>
        public void CellSetCount(bool on)
        {
            if (m_CellCountMats == null || on == m_CellCounting) return;
            m_CellCounting = on;
            Shader.SetGlobalFloat("_CellCount", on ? 1f : 0f);
            for (int i = 0; i < m_CellCountMats.Length; i++)
            {
                var m = m_CellCountMats[i];
                if (on) { m_CellCountBlend[i] = new Vector2(m.GetFloat("_SrcBlend"), m.GetFloat("_DstBlend")); m.SetFloat("_SrcBlend", (float)BlendMode.One); m.SetFloat("_DstBlend", (float)BlendMode.One); }
                else { m.SetFloat("_SrcBlend", m_CellCountBlend[i].x); m.SetFloat("_DstBlend", m_CellCountBlend[i].y); }
            }
        }
        /// <summary>The 0.3.0-alpha1 way of drawing (region cut only by discarding pixels, nothing culled): kept ONLY so the
        /// self-test can measure the new way against it.</summary>
        public static bool CellLegacyDraw;
        /// <summary>Frame rate, frame time, draws and triangles on the level line (so they can be read off in the headset).</summary>
        public bool CellPerfShown { get; private set; }
        public void CellTogglePerf()
        {
            CellPerfShown = !CellPerfShown;
            if (!CellPerfShown) CellFpsHidePanel();
            else if (CellFilmEnded) CellFpsShowPanel();
        }
        bool CellFilmEnded => CellularActive && m_Cell != null && !CellPlaying && CellTime >= m_Cell.Total;
        /// <summary>How much the film has shed to hold the frame rate: 0 nothing; 1 hard edge, no highlight bubbles; 2 also no
        /// translucent context and half the generic filler; 3 also no callouts and no molecules' trail.</summary>
        public int CellDetailShed => m_CellLod;
        public static readonly string[] CellShedNames = { "full detail", "hard edge, no bubbles", "+ no translucent context, half the filler", "+ no callouts" };
        readonly Matrix4x4[] m_CellScratch = new Matrix4x4[1023], m_CellScratch2 = new Matrix4x4[1023], m_CellScratch3 = new Matrix4x4[1023];
        /// <summary>The live LOD's light stand-ins of one draw (m_CellScratch3).</summary>
        void CellSubmitLod(RenderParams rp, RenderParams rpPre, bool zFirst, Mesh mesh, int n, int tris)
        {
            if (zFirst) { CellSubmit(rpPre, mesh, m_CellScratch3, n); CellDrawCalls++; CellPreTriangles += tris * n; CellVertices += mesh.vertexCount * n; }
            CellSubmit(rp, mesh, m_CellScratch3, n); CellDrawCalls++; CellInstances += n; CellTriangles += tris * n; CellVertices += mesh.vertexCount * n;
        }
        int m_CellClipFilm; AudioSource m_CellVoice; readonly AudioClip[] m_CellClips = new AudioClip[7]; readonly bool[] m_CellClipLoading = new bool[7];
        public int CellDrawCalls { get; private set; }
        public int CellTriangles { get; private set; }
        public int CellInstances { get; private set; }
        public int CellBlendedDraws { get; private set; }
        // Focus colour (owner, DESIGN 0.58): cyan-white 0x35e0ff for the glow, the rings and the tracked molecule - not green.
        static readonly Color CellGlowColour = new Color(0.208f, 0.878f, 1f);
        static readonly int CellMId = Shader.PropertyToID("_CellM"), CellColorId = Shader.PropertyToID("_Color"), CellEmisId = Shader.PropertyToID("_Emis"),
            CellGlowId = Shader.PropertyToID("_Glow"), CellFlagsId = Shader.PropertyToID("_Flags"), CellFlags2Id = Shader.PropertyToID("_Flags2"), CellTexId = Shader.PropertyToID("_MainTex"),
            CellHlId = Shader.PropertyToID("_CellHl"), CellHlPId = Shader.PropertyToID("_CellHlP");
        bool m_CellSavedSide; int m_CellLod;   // 0 full, 1 lighter (held by the frame time on the headset)

        string CellUri(string file) => Uri("cellular/" + m_CellFilmId + "/" + file);
        static string CellUri(string film, string file) => Uri("cellular/" + film + "/" + file);
        // data/films-ship/SHIP.md: "pack:<p>/<path>" -> cellular/packs/<p>/<path>; a path in film.json ship.files -> its pack reference.
        static string CellRef(string film, string r, Dictionary<string, object> shipFiles) => Uri(CellApkPath(CellRefPath(film, r, shipFiles)));
        /// <summary>The name a StreamingAssets file has where the player reads it. In an Android APK the Gradle asset merge
        /// gunzips every "*.gz" and drops the suffix (0.2.57/0.2.58: "meshes.bin.gz" ships as an inflated "meshes.bin"; no ".gz"
        /// entry is left in the APK), so on the device the ship form's "<name>.bin.gz" is read as "<name>.bin". The bytes are
        /// then plain; CellUnpack tells by the gzip magic, not by the name. CellApkNames: the self-test can switch the rule on
        /// in the editor against an APK listing.</summary>
        public static bool CellApkNames =
#if UNITY_ANDROID && !UNITY_EDITOR
            true;
#else
            false;
#endif
        public static string CellApkPath(string p) => CellApkNames && p.EndsWith(".gz", StringComparison.Ordinal) ? p.Substring(0, p.Length - 3) : p;
        /// <summary>The other name of a StreamingAssets file: without its ".gz", or with one added.</summary>
        static string CellOtherName(string p) => p.EndsWith(".gz", StringComparison.Ordinal) ? p.Substring(0, p.Length - 3) : p + ".gz";
        /// <summary>Fetches a file under StreamingAssets/anatomy-cube/ (a CellRefPath) on any platform: first by the name the player
        /// has it under (CellApkPath), then by its other name (CellOtherName), so a build that did or did not unpack "*.gz" both
        /// load. The bytes come back inflated if they are gzip (CellUnpack: by the magic bytes). done(bytes, null) or done(null, error).</summary>
        /// An add-on module keeps the names as staged ("meshes.bin.gz"), so when a mounted module holds only the other name, that
        /// one is asked first: a film from a module costs no failed request (CellFetchMisses counts the ones that still happen).
        IEnumerator CellFetch(string path, Action<byte[], string> done)
        {
            string first = CellApkPath(path), second = CellOtherName(first), err = null;
            if (!ModuleHas(first) && ModuleHas(second)) { var t = first; first = second; second = t; }
            bool missed = false;
            foreach (var p in new[] { first, second })
            {
                using (var req = UnityWebRequest.Get(Uri(p)))
                {
                    yield return req.SendWebRequest();
                    if (req.result != UnityWebRequest.Result.Success) { err = err ?? req.error; missed = true; continue; }
                    if (missed) CellFetchMisses++;
                    byte[] b = null; string bad = null;
                    try { b = CellularFilm.CellUnpack(p, req.downloadHandler.data); } catch (Exception e) { bad = e.Message; }
                    done(b, bad); yield break;
                }
            }
            done(null, err);
        }
        /// <summary>Fetches that found their file only under its second name (one failed request each).</summary>
        public int CellFetchMisses { get; private set; }
        /// <summary>Every file LoadCellular fetches and needs for a data film (its film.json text given), as paths under
        /// StreamingAssets/anatomy-cube/ after CellApkPath: what the post-build APK check looks for.</summary>
        public static List<string> CellRequiredPaths(string film, string filmJson)
        {
            var need = new List<string> { "cellular/" + film + "/film.json" };
            var files = new List<string>(CellDataFiles); Dictionary<string, object> ship = null;
            var j = CellJson.Parse(filmJson);
            if (CellJson.Get(j, "textures") is List<object> tl) foreach (var t in tl) files.Insert(0, CellJson.Str(CellJson.Get(t, "file")));
            var sj = CellJson.Get(j, "ship");
            if (sj != null)
            {
                ship = CellJson.Get(sj, "files") as Dictionary<string, object>;
                foreach (var k in new[] { "meshFiles", "dataFiles" })
                    if (CellJson.Get(sj, k) is List<object> sl) foreach (var s in sl) { string n = CellJson.Str(s); if (!files.Contains(n)) files.Add(n); }
            }
            var seen = new HashSet<string>();
            foreach (var f in files) { if (!seen.Add(CellularFilm.CellKey(f))) continue; need.Add(CellApkPath(CellRefPath(film, f, ship))); }
            return need;
        }
        /// <summary>The same as CellRef, as a path under StreamingAssets/anatomy-cube/ (the self-test checks that it exists).</summary>
        public static string CellRefPath(string film, string r, Dictionary<string, object> shipFiles)
        {
            if (shipFiles != null && shipFiles.TryGetValue(r, out var to)) r = CellJson.Str(to);   // once: the value is a pack reference or (--gzip) the film's own "<name>.bin.gz"
            return r.StartsWith("pack:", StringComparison.Ordinal) ? "cellular/packs/" + r.Substring(5) : "cellular/" + film + "/" + r;
        }
        /// <summary>A film's ship.files map (null: no ship form, or Krebs, or not loaded): what CellRef needs for its atoms and pictures.</summary>
        Dictionary<string, object> CellShipFiles(string film) => m_CellFilms.TryGetValue(film, out var f) ? f.ShipFiles : null;

        /// <summary>Loads the film's data (once) and builds the scene. Small files, about 6 MB; the atoms and pictures stay on disk.</summary>
        /// <summary>What the last film load took (the "[Cellular] load timing" line).</summary>
        double m_CellLoadFetchMs, m_CellLoadBuildMs, m_CellLoadBuildWorst, m_CellLoadParseMs; int m_CellLoadFetchFrames, m_CellLoadBuildFrames; long m_CellLoadBytes; readonly System.Text.StringBuilder m_CellLoadNote = new System.Text.StringBuilder();
        static double CellMsSince(long t0) => (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        IEnumerator LoadCellular(string id = CellKrebs)
        {
            if (m_CellFilms.ContainsKey(id) || m_CellLoading) yield break;
            m_CellLoading = true; m_CellError = null;
            string sourceUri = CellUri(id, "film.json");
            bool krebs = id == CellKrebs;
            long lt0 = System.Diagnostics.Stopwatch.GetTimestamp(); int lf0 = Time.frameCount; long fetchBytes = 0; m_CellLoadNote.Clear();
            var data = new Dictionary<string, byte[]>();
            var files = new List<string>(krebs ? CellFiles : CellDataFiles); int needed = files.Count;
            Dictionary<string, object> shipFiles = null;   // film.json ship.files (data/films-ship/SHIP.md); null = a film as it was
            if (!krebs)
            {
                // film.json first: it names the textures.
                using (var req = UnityWebRequest.Get(sourceUri))
                {
                    yield return req.SendWebRequest();
                    if (req.result != UnityWebRequest.Result.Success) m_CellError = "film.json: " + req.error;
                    else
                    {
                        data["film.json"] = req.downloadHandler.data;
                        try
                        {
                            var j = CellJson.Parse(System.Text.Encoding.UTF8.GetString(data["film.json"]));
                            if (CellJson.Get(j, "textures") is List<object> tl) foreach (var t in tl) files.Insert(0, CellJson.Str(CellJson.Get(t, "file")));
                            // The ship form: every mesh file and every block file it names (own files or "pack:" references), each
                            // stored under its own string, so the readers keep calling read(name) unchanged.
                            var ship = CellJson.Get(j, "ship");
                            if (ship != null)
                            {
                                shipFiles = CellJson.Get(ship, "files") as Dictionary<string, object>;
                                foreach (var k in new[] { "meshFiles", "dataFiles" })
                                    if (CellJson.Get(ship, k) is List<object> sl) foreach (var s in sl) { string n = CellJson.Str(s); if (!files.Contains(n)) files.Add(n); }
                            }
                            needed = files.Count;
                            foreach (var n in CellDataOptional) if (!files.Contains(n)) files.Add(n);
                        }
                        catch (Exception e) { m_CellError = "film.json: " + e.Message; }
                    }
                }
            }
            if (krebs) { files.Add("film.json"); files.Add("meshes-lod.bin"); }   // (meshes-lod.bin: the body's light meshes, optional: CellularFilm.KrebsL2)   // the Krebs film is built by its own code; its exported description gives the stages
            // The ship form's --gzip (SHIP.md "Size flags"): gzip bytes are inflated as soon as they arrive (the compressed buffer is
            // dropped), and stored under the name without ".gz": "meshes.bin" (ship.files sends it to "meshes.bin.gz") and
            // "meshes.bin.gz" (ship.meshFiles) are one file, fetched once; block offsets are in the inflated bytes. On the Quest the
            // APK holds that file inflated as "meshes.bin" (CellApkPath; CellFetch tries both names everywhere).
            for (int i = 0; i < files.Count && m_CellError == null; i++)
            {
                string key = CellularFilm.CellKey(files[i]); if (data.ContainsKey(key)) continue;
                byte[] got = null; string err = null;
                long ft = System.Diagnostics.Stopwatch.GetTimestamp();
                yield return CellFetch(CellRefPath(id, files[i], shipFiles), (b, e) => { got = b; err = e; });
                if (got != null) { data[key] = got; fetchBytes += got.Length; m_CellLoadNote.Append(' ').Append(files[i]).Append(' ').Append(got.Length / 1024).Append(" KB ").Append(CellMsSince(ft).ToString("0", System.Globalization.CultureInfo.InvariantCulture)).Append(" ms;"); }
                else if (i < needed) m_CellError = files[i] + ": " + err;   // (an optional file: CellDataOptional, may be absent)
            }
            CellularFilm film = null;
            if (m_CellError == null)
            {
                CellularFilm.Reader read = f => data[CellularFilm.CellKey(f)];
                m_CellLoadFetchMs = CellMsSince(lt0); m_CellLoadFetchFrames = Time.frameCount - lf0; m_CellLoadBytes = fetchBytes;
                long bt = System.Diagnostics.Stopwatch.GetTimestamp(); double worst = 0; m_CellLoadBuildFrames = 0;
                if (krebs)
                {
                    // the Krebs film is built in parts, one per frame (CellularFilm.BuildSteps)
                    var steps = CellularFilm.BuildSteps(read, f => film = f);
                    while (true)
                    {
                        long s0 = System.Diagnostics.Stopwatch.GetTimestamp(); bool more;
                        try { more = steps.MoveNext(); }
                        catch (Exception e) { m_CellError = e.Message; Debug.LogException(e); film = null; break; }
                        worst = Math.Max(worst, CellMsSince(s0));
                        if (!more) break;
                        m_CellLoadBuildFrames++; yield return null;
                    }
                    if (film != null) film.ShipFiles = shipFiles;
                }
                else
                {
                    try { film = CellularFilm.Load(read, id); film.ShipFiles = shipFiles; }
                    catch (Exception e) { m_CellError = e.Message; Debug.LogException(e); }
                    worst = CellMsSince(bt);
                    if (film != null)
                    {
                        // packed bundles (AnatomyCubeCellularBundle.cs), one mesh per frame while the film opens
                        var pb = film.PrepBundlesSteps();
                        while (true)
                        {
                            long s0 = System.Diagnostics.Stopwatch.GetTimestamp(); bool more;
                            try { more = pb.MoveNext(); }
                            catch (Exception e) { Debug.LogException(e); break; }
                            worst = Math.Max(worst, CellMsSince(s0));
                            if (!more) break;
                            m_CellLoadBuildFrames++; yield return null;
                        }
                    }
                }
                m_CellLoadBuildMs = CellMsSince(bt); m_CellLoadBuildWorst = worst;
            }
            long pt = System.Diagnostics.Stopwatch.GetTimestamp();
            m_CellLoading = false;
            if (film == null) { Debug.LogError($"[Cellular] {id} not loaded: {m_CellError}"); Notify("CELLULAR: the film " + id.Replace('-', ' ').ToUpperInvariant() + " could not be opened (" + m_CellError + ")", true); yield break; }
            object kj = null;
            if (krebs && data.TryGetValue("film.json", out var fj))
            {
                try { kj = CellJson.Parse(System.Text.Encoding.UTF8.GetString(fj)); film.Stages = CellularFilm.ParseStages(kj); }
                catch (Exception e) { Debug.LogWarning("[Cellular] krebs stages: " + e.Message); }
            }
            // The narration cues, the cue camera and the motion truth (film.json cues / sync / behaviours.motion, SYNC.md)
            try
            {
                film.ParseSync(krebs ? kj : film.Json);
                CellBindSubtitleTiming(id, film);
                if (film.Sim != null) film.Sim.Show = film.Show;
                if (film.SyncNote.Length > 0) Debug.LogWarning("[Cellular] " + id + " cues:" + film.SyncNote);
            }
            catch (Exception e) { Debug.LogWarning("[Cellular] " + id + ": cues / motion not read: " + e.Message); }
            film.SourceUri = sourceUri;
            m_CellFilms[id] = film;
            BuildCellMaterials();
            m_CellLoadParseMs = CellMsSince(pt);
            int tris = 0; foreach (var d in film.Draws) tris += (int)(d.Mesh.GetIndexCount(0) / 3) * d.Local.Length;
            Debug.Log($"[Cellular] film ready: {id}, {film.Segs.Length} sentences, {film.Total:F1} s, {film.Draws.Count} draws, {film.Picks.Count} proteins to point at, {tris} triangles in all levels together");
        }

        Material CellMaterial(string name, Material source, bool blend, bool zwrite, bool additive, int queue)
        {
            var m = new Material(source) { name = name };
            m.enableInstancing = true;
            m.SetFloat("_SrcBlend", (float)(blend ? BlendMode.SrcAlpha : BlendMode.One));
            m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : blend ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
            m.SetFloat("_ZWrite", zwrite ? 1f : 0f);
            m.renderQueue = queue;
            return m;
        }

        Material m_CellBackdrop;
        Mesh m_CellBackdropBox, m_CellBackdropSphere;

        // Only the far faces of the specimen volume tint the room. A foreground hand
        // or an opaque structure still wins the depth test, and translucent tissue
        // draws afterwards. The room selection and skybox are shared with Explore.
        void CellDrawBackdrop(Bounds bounds)
        {
            var mesh = CellSphere ? m_CellBackdropSphere : m_CellBackdropBox;
            if (mesh == null) return;
            var rp = new RenderParams(m_CellBackdrop)
            {
                worldBounds = bounds, layer = gameObject.layer,
                shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false
            };
            Graphics.RenderMesh(rp, mesh, 0, m_CellBoxOnly);
            CellDrawCalls++; CellBlendedDraws++; CellInstances++;
            CellTriangles += (int)mesh.GetIndexCount(0) / 3; CellVertices += mesh.vertexCount;
        }

        void BuildCellMaterials()
        {
            if (m_CellOpaque != null) return;
            // The two materials in Resources carry "GPU instancing" so the build keeps the instancing variants (they are stripped
            // from shaders that only code refers to); every material here is a copy of one of them.
            var src = Resources.Load<Material>("AnatomyCellularInstanced");
            if (src == null) { var sh = Shader.Find("Anatomy/Cellular"); src = new Material(sh); Debug.LogWarning("[Cellular] AnatomyCellularInstanced.mat missing: instancing variant may be stripped in a build"); }
            m_CellOpaque = CellMaterial("Cellular opaque", src, false, true, false, (int)RenderQueue.Geometry);
            m_CellBackdrop = CellMaterial("Cellular specimen backing", src, true, false, false, 2501);
            m_CellBackdrop.SetFloat("_Cull", (float)CullMode.Front);
            m_CellBackdrop.SetVector("_Flags2", new Vector4(1, 0, 1, 0));
            m_CellBackdrop.SetColor("_Color", new Color(0.040f, 0.053f, 0.071f, 0.84f));
            m_CellBackdrop.SetMatrix("_CellM", Matrix4x4.identity);
            m_CellBackdrop.EnableKeyword("CELL_NOKILL");
            m_CellBackdropBox = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            m_CellBackdropSphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            m_CellFadeZ = CellMaterial("Cellular fading", src, true, true, false, (int)RenderQueue.Transparent);
            m_CellFade = CellMaterial("Cellular translucent", src, true, false, false, (int)RenderQueue.Transparent);
            m_CellAdd = CellMaterial("Cellular flash", src, true, false, true, (int)RenderQueue.Transparent + 40);
            // The film's frame is right-handed and turned into the room by one mirror, so the faces Unity calls "front" are the
            // insides: culling those (Cull Front) leaves each closed surface's outside only.
            m_CellOpaqueCull = new Material(m_CellOpaque) { name = "Cellular opaque, closed" }; m_CellOpaqueCull.SetFloat("_Cull", (float)CullMode.Front);
            m_CellFadeZCull = new Material(m_CellFadeZ) { name = "Cellular fading, closed" }; m_CellFadeZCull.SetFloat("_Cull", (float)CullMode.Front);
            m_CellFadeCull = new Material(m_CellFade) { name = "Cellular translucent, closed" }; m_CellFadeCull.SetFloat("_Cull", (float)CullMode.Front);
            m_CellPre = CellMaterial("Cellular depth first", src, false, true, false, (int)RenderQueue.Geometry - 20);
            m_CellPre.SetFloat("_ColorMask", 0f); m_CellPre.SetFloat("_Pre", 1f);
            m_CellPreCull = new Material(m_CellPre) { name = "Cellular depth first, closed" }; m_CellPreCull.SetFloat("_Cull", (float)CullMode.Front);
            m_CellCountMats = new[] { m_CellOpaque, m_CellFadeZ, m_CellFade, m_CellAdd, m_CellOpaqueCull, m_CellFadeZCull, m_CellFadeCull };
            m_CellCountBlend = new Vector2[m_CellCountMats.Length];
            m_CellLine = CellMaterial("Cellular lines", src, true, false, false, (int)RenderQueue.Transparent + 50);
            m_CellLine.SetVector("_Flags", new Vector4(0, 0, 0, 1)); m_CellLine.SetVector("_Flags2", new Vector4(1, 0, 0, 0)); m_CellLine.SetMatrix("_CellM", Matrix4x4.identity);
            m_CellLineUi = CellMaterial("Cellular box lines", src, true, false, false, (int)RenderQueue.Transparent + 60);
            m_CellLineUi.SetVector("_Flags", new Vector4(0, 0, 0, 1)); m_CellLineUi.SetVector("_Flags2", new Vector4(1, 0, 1, 0)); m_CellLineUi.SetMatrix("_CellM", Matrix4x4.identity);
            m_CellLineUi.SetFloat("_ZTest", (float)CompareFunction.Always);
            var asrc = Resources.Load<Material>("AnatomyCellularAtomsInstanced");
            m_CellAtomMat = asrc != null ? new Material(asrc) : new Material(Shader.Find("Anatomy/CellularAtoms"));
            m_CellAtomMat.name = "Cellular atoms"; m_CellAtomMat.enableInstancing = true;
            Shader.SetGlobalColor("_CellGlowCol", CellGlowColour);
            CellBuildFastMaterials(src);   // (AnatomyCubeCellularFps.cs: the discard-free variants and the faint-level materials)
        }

        // ---- start / stop ---------------------------------------------------------------------------------------------

        /// <summary>The KREBS CYCLE entry of the CELLULAR tab: starts the film in its box (at the body, narration 0:00), or stops it.</summary>
        public void ToggleCellular() { if (CellularActive) StopCellular(); else StartCoroutine(StartCellular()); }
        /// <summary>Starts a film by its id (stops the one that plays, if it is another).</summary>
        public void OpenCellFilm(string id) { if (CellularActive && id == m_CellFilmId) return; StartCoroutine(StartCellular(id)); }

        /// <summary>The film asked for last: a press while another film loads waits for that load, then opens this one (the
        /// last press wins; it was dropped without a word before 0.2.59).</summary>
        string m_CellWant;

        public IEnumerator StartCellular(string id = CellKrebs)
        {
            if (CellularActive && id == m_CellFilmId) yield break;
            // ADD-ON MODULES: a film whose add-on is not installed is never loaded (it says so; AnatomyCubeModules).
            if (!s_ApkFilmsRead) yield return CellReadApkFilms();
            if (CellLocked(id)) { CellLockedPress(id); yield break; }
            m_CellWant = id;
            if (m_CellLoading) Notify("CELLULAR: " + id.Replace('-', ' ') + " opens when the film loading now is ready ...", false);
            while (m_CellLoading) yield return null;
            if (m_CellWant != id) yield break;   // (pressed again since, for another film: that press opens)
            // A replacement add-on may have mounted since this film was last played.
            if (m_CellFilms.TryGetValue(id, out var cached) && cached.SourceUri != CellUri(id, "film.json"))
                m_CellFilms.Remove(id);
            long st0 = System.Diagnostics.Stopwatch.GetTimestamp(); int sf0 = Time.frameCount; bool loaded = !m_CellFilms.ContainsKey(id);
            if (loaded) { m_CellLoadBuildMs = m_CellLoadParseMs = m_CellLoadFetchMs = 0; m_CellLoadFetchFrames = 0; m_CellLoadBytes = 0; m_CellLoadNote.Clear(); }
            if (!m_CellFilms.ContainsKey(id)) { Notify("CELLULAR: loading " + id.Replace('-', ' ') + " ...", false); yield return LoadCellular(id); }
            if (m_CellWant != id) yield break;
            if (!m_CellFilms.TryGetValue(id, out var next)) yield break;   // (LoadCellular has said why)
            bool fromMap = CellMapActive;   // BODY MAP: chosen on the map, the film starts in the same box from the map's view (AnatomyCubeCellularMap)
            if (CellularActive) StopCellular();
            if (m_Cell != next)
            {
                // Another film: its own voice, its own frames, its own panels.
                if (m_CellVoice != null) { m_CellVoice.Stop(); m_CellVoice.clip = null; }
                for (int i = 0; i < m_CellClips.Length; i++) { if (m_CellClips[i] != null) Destroy(m_CellClips[i]); m_CellClips[i] = null; }
                m_CellClipFilm++;
                m_Cell = next; m_CellFilmId = id;
                m_CellLevelM = new Matrix4x4[m_Cell.Frames.Length]; m_CellLevelBox = new Matrix4x4[m_Cell.Frames.Length];
                CellFilmChanged();
            }
            long pre0 = System.Diagnostics.Stopwatch.GetTimestamp(); double dec0 = CellLoadMsTotal; int pf0 = Time.frameCount;
            yield return CellPreload();   // (frame budget: no decode or upload in the film's own frames)
            double msPre = CellMsSince(pre0), msDecode = CellLoadMsTotal - dec0; int framesPre = Time.frameCount - pf0; long ui0 = System.Diagnostics.Stopwatch.GetTimestamp();
            CellProbeInstancing();
            if (m_StoryActive) StopStory();
            StopMotion();
            if (Remote) ToggleEnlarge();
            m_CellSavedSide = SideMode;
            m_LeftCtl.Mode = Hold.None; m_RightCtl.Mode = Hold.None; m_LeftCtl.Held = null; m_RightCtl.Held = null;
            LensSelected = false; ViewerActive = false;
            CellularActive = true;
            // The film's own camera angles from the start (owner, alpha1: "the zoom does not focus on the target"): every level is
            // framed as the film frames it. Turning by hand switches to EXPLORE; nothing ever follows the gaze.
            m_CellPlaced = fromMap && m_CellPlaced; m_CellUser = Quaternion.identity; CellGuided = true; m_CellZoom = 1.0; m_CellLod = 0;
            CellFrameFilm();
            m_CellExploreDir = m_Cell.Keys[m_Cell.Segs[0].Id].Dir;
            BuildCellUi();
            BuildCellChapterMarks();
            m_CellUi.gameObject.SetActive(true);
            m_CellShortOpening = CellOpeningTime(m_Cell);
            m_CellShortText=m_CellShortOpening>0 ? m_Cell.Segs[0].Text.Substring(70) : null;
            CellSeek(m_CellShortOpening); CellSettle(); if (fromMap) CellMapHandover();
            double msUi = CellMsSince(ui0);
            // every pipeline the film will draw with, built now (AnatomyCubeCellularWarm.cs: no first use in a step change; the
            // film's time and view, the map's glide included, are put back exactly)
            yield return CellWarmFilm(m_Cell);
            if (!CellularActive || m_Cell != next) yield break;
            long cards0 = System.Diagnostics.Stopwatch.GetTimestamp();
            yield return CellPrepareCards();   // (frame budget: the side panel's cards laid out before the film plays)
            double msCards = CellMsSince(cards0);
            if (!CellularActive || m_Cell != next) yield break;
            CellPlay();
            CellFpsBegin();
            Notify(m_Cell.Title.ToUpperInvariant() + ": one zoom from the body to single molecules.", false);   // (the grips are named once: on the controllers and on the CELLULAR page)
            Debug.Log("[Cellular] film started: " + m_CellFilmId);
            // where the wait went, from the press to the first frame of the film (main-thread blocks marked "blocking")
            if (loaded) Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[Cellular] load timing {0}: {1:F0} ms, {2} frames from the press to play; files {3:F0} ms over {4} frames ({5} KB:{6}); build {7:F0} ms over {8} frames (longest {9:F0} ms blocking); parse + materials {10:F0} ms blocking; " +
                "preload {11:F0} ms over {12} frames (decode of voice + pictures {13:F0} ms blocking); panels built {14:F0} ms blocking; cards {15:F0} ms; pipelines warmed {16} in {17:F0} ms over {18} frames",
                id, CellMsSince(st0), Time.frameCount - sf0, m_CellLoadFetchMs, m_CellLoadFetchFrames, m_CellLoadBytes / 1024, m_CellLoadNote, m_CellLoadBuildMs, m_CellLoadBuildFrames + 1, m_CellLoadBuildWorst, m_CellLoadParseMs,
                msPre, framesPre, msDecode, msUi, msCards, CellWarmPipelines, CellWarmMs, m_CellWarmFrames));
            else Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture, "[Cellular] load timing {0} (already loaded): {1:F0} ms, {2} frames from the press to play; preload {3:F0} ms; panels {4:F0} ms; cards {5:F0} ms",
                id, CellMsSince(st0), Time.frameCount - sf0, msPre, msUi, msCards));
        }

        /// <summary>
        /// Before the film shows (frame budget, owner 17 Nov evening: "body min 6 FPS"): the 0.2.58 film decoded its narration
        /// (about 200 ms of main thread in the editor), its stage pictures and its first micrograph, and uploaded about 18 MB of
        /// meshes, all in its first second. Now the meshes go to the GPU in a loading frame, and the voice at the chosen speed,
        /// the stage pictures and every micrograph of the film are decoded before the first frame of the film.
        /// </summary>
        readonly HashSet<CellularFilm> m_CellUploaded = new HashSet<CellularFilm>();
        IEnumerator CellPreload()
        {
            var film = m_Cell; if (film == null) yield break;
            yield return null; yield return null;
            // Every mesh the film may draw goes to the GPU now, a few MB a frame: a mesh is uploaded the first time it is drawn, and
            // the glide of a scrub drew some for the first time (0.5-1.7 MB in one frame in the frame budget's scrubs).
            if (m_CellUploaded.Add(film))
            {
                var seen = new HashSet<Mesh>(); long bytes = 0;
                void Add(Mesh m) { if (m != null) seen.Add(m); }
                foreach (var m in film.Meshes.Values) Add(m);
                foreach (var d in film.Draws)
                {
                    Add(d.Mesh); Add(d.Thin); Add(d.Full);
                    if (d.Perf == null) continue;
                    var vs = new List<CellularFilm.PerfVariant>(d.Perf.Lods); if (d.Perf.Base != null) vs.Add(d.Perf.Base); if (d.Perf.ThinBase != null) vs.Add(d.Perf.ThinBase);
                    foreach (var v in vs) { Add(v.Mesh); if (v.ChunkMesh != null) foreach (var m in v.ChunkMesh) Add(m); if (v.GroupMesh != null) foreach (var m in v.GroupMesh) Add(m); }
                }
                foreach (var ps in film.Points) foreach (var part in ps.Parts) Add(part.mesh);
                foreach (var m in seen)
                {
                    if (!m.isReadable) continue;   // (made with UploadMeshData(true): on the GPU already)
                    m.UploadMeshData(false); bytes += (long)m.vertexCount * 36 + (long)m.GetIndexCount(0) * 2;
                    if (bytes > 3_000_000) { bytes = 0; yield return null; if (film != m_Cell) yield break; }
                }
            }
            int r = CellRateIndex;
            if (m_CellClips[r] == null) { if (!m_CellClipLoading[r]) yield return LoadCellClip(r); else { float until = Time.realtimeSinceStartup + 20f; while (m_CellClipLoading[r] && Time.realtimeSinceStartup < until) yield return null; } }
            if (film != m_Cell) yield break;
            foreach (var pic in film.Pictures.Values)
            {
                string key = CellPicKey(pic);
                if (!m_CellPics.ContainsKey(key) && !m_CellPicLoading.Contains(key)) yield return LoadCellPicture(pic.Key);
                if (film != m_Cell) yield break;
            }
            // (the first film of a session: the stage row is made after this, so its pictures were never asked for here and this
            //  waited out its whole 10 s - "Krebs takes a while to load", 0.2.60. They are asked for now.)
            CellStagePicturesRequest();
            { float until = Time.realtimeSinceStartup + 10f; while (!CellStagePicturesIn() && Time.realtimeSinceStartup < until) yield return null; }
        }

        public void StopCellular()
        {
            if (!CellularActive) return;
            CellFpsFinish("stopped");
            CellPause();
            CellClearSelection();
            CellularActive = false;
            if (m_CellUi != null) m_CellUi.gameObject.SetActive(false);
            CellCardsHide(); m_CellSideText = m_CellSideProto; m_CellSideKey = null;   // (the side card is not under the UI root)
            CellHideCallouts(); CellHideCues();
            m_LeftCtl.Mode = Hold.None; m_RightCtl.Mode = Hold.None;
            ShowPlatform();
            Debug.Log("[Cellular] film stopped");
        }

        // ---- the film's clock -------------------------------------------------------------------------------------------

        const string IntroSeenKey="cell.anatomicalOpening.v1";
        float m_CellShortOpening;
        string m_CellShortText;
        const string CountsSeenKey="cell.diffusionExplanation.v1";
        bool m_SawCounts;
        float m_CellSkipCountsAt=float.PositiveInfinity;
        string m_CellScienceText;
        const string CountPhrase="shown are chosen so that you can follow them";
        static bool CountingAside(string text) => text.Contains(CountPhrase);
        // Keep any new science in the introduction to a counting disclaimer.
        // Word times are relative to Speech in data/films-port/words.
        static float CountsTail(string id) => id switch
        {
            "s9"=>11.375f, "ce8"=>11.45f, "dr7"=>14.825f,
            "kg9"=>12.425f, "mc9"=>13.725f, "f7"=>12.325f, _=>0f
        };
        // Only automatic playback skips repeated lines. Seeking into a section
        // still plays the original track, with its complete subtitles.
        void CellSkipRepeat()
        {
            if (m_CellWarming || m_CellSeg<0 || !CellPlaying || m_CellSeg+1>=m_Cell.Segs.Length) return;
            var next=m_Cell.Segs[m_CellSeg+1];
            if (CellTime>=m_CellSkipCountsAt)
            {
                CellSeek(next.Start);
                return;
            }
            if (CellTime<next.Start || m_CellSeg+2>=m_Cell.Segs.Length || !CountingAside(next.Text) ||
                !(m_SawCounts || PlayerPrefs.GetInt(CountsSeenKey,0)==1)) return;
            float tail=CountsTail(next.Id);
            if(tail==0) CellSeek(m_Cell.Segs[m_CellSeg+2].Start);
        }
        bool m_SawOpening;
        internal static float CellOpeningTime(CellularFilm film)
        {
            // Keep film-specific narration and independent molecular pilots intact.
            var segs=film.Segs;
            if (segs.Length<2 || segs[0].Scene!="body" ||
                !segs[0].Text.StartsWith("This is a human body in the standard anatomical position",StringComparison.Ordinal) ||
                PlayerPrefs.GetInt(IntroSeenKey,0)!=1) return 0f;
            // Word boundaries from data/films-port/words. Retain the unique
            // introduction, the original clock and every authored camera key.
            switch(film.Id)
            {
                case "acetylcholine-neuromuscular-junction": return segs[0].Speech + 4.9187f;
                case "cardiac-excitation-contraction": return segs[0].Speech + 4.8250f;
                case "cholesterol-biosynthesis-liver": return segs[0].Speech + 4.5563f;
                case "dna-replication-erythroblast": return segs[0].Speech + 4.8063f;
                case "electron-transport-atp-synthase": return segs[0].Speech + 4.7063f;
                case "fatty-acid-synthesis-liver": return segs[0].Speech + 4.9062f;
                case "fructose-metabolism-liver": return segs[0].Speech + 4.8562f;
                case "glut4-translocation-muscle": return segs[0].Speech + 4.7812f;
                case "glycogen-breakdown-muscle": return segs[0].Speech + 4.7250f;
                case "glycogen-synthesis-liver": return segs[0].Speech + 5.0500f;
                case "glycolysis": return segs[0].Speech + 4.8250f;
                case "heme-biosynthesis": return segs[0].Speech + 4.7312f;
                case "insulin-secretion-beta-cell": return segs[0].Speech + 4.8500f;
                case "ketone-bodies-liver": return segs[0].Speech + 4.5000f;
                case "kidney-glucose-reabsorption": return segs[0].Speech + 4.5813f;
                case "krebs": return segs[0].Speech + 4.8750f;
                case "lipolysis-adipocyte": return segs[0].Speech + 4.6750f;
                case "sodium-potassium-pump-muscle": return segs[0].Speech + 4.6500f;
                case "striated-muscle-contraction": return segs[0].Speech + 5.0000f;
                default: return 0f;
            }
        }

        public void CellPlay()
        {
            if (m_Cell == null) return;
            if (CellTime >= m_Cell.Total - 0.05f) CellSeek(CellOpeningTime(m_Cell));
            CellPlaying = true;
            CellStartVoice();
        }
        public void CellPause() { CellPlaying = false; if (m_CellVoice != null) m_CellVoice.Pause(); }
        public void CellTogglePlay() { if (CellPlaying) CellPause(); else CellPlay(); }

        /// <summary>Next / previous sentence: the voice starts at once (at the sentence's first word).</summary>
        public void CellJump(int k)
        {
            if (m_Cell == null) return;
            int i = Mathf.Clamp(m_Cell.SegAt(CellTime) + k, 0, m_Cell.Segs.Length - 1);
            CellSeek(m_Cell.Segs[i].Speech - 0.05f); CellPlay();
        }

        /// <summary>The speed slider of the hand menu: 0..1 over the seven speeds.</summary>
        public float CellRateFraction => CellRateIndex / (float)(CellRates.Length - 1);
        public void CellSetRateFraction(float f) => CellSetRate(Mathf.Clamp(Mathf.RoundToInt(f * (CellRates.Length - 1)), 0, CellRates.Length - 1) - CellRateIndex);

        public void CellSetRate(int dir)
        {
            int i = Mathf.Clamp(CellRateIndex + dir, 0, CellRates.Length - 1);
            if (i == CellRateIndex) return;
            CellRateIndex = i;
            if (CellPlaying) CellStartVoice();
        }

        /// <summary>GUIDED: the film's own camera angles. EXPLORE: the angle is the viewer's (held from the moment it was entered,
        /// plus the viewer's turn). Either way the time, the zoom and the framing of the subject follow the narration.</summary>
        public void CellSetGuided(bool guided)
        {
            CellBeginEase();
            if (!guided && CellGuided) m_CellExploreDir = m_CellSDir;   // EXPLORE starts from what is shown: no jump
            CellGuided = guided;
            if (guided) { m_CellUser = Quaternion.identity; m_CellZoom=1.0; }
            if (m_Cell != null) CellFilmView();
        }

        public void CellToggleSubtitles() { CellSubtitles = !CellSubtitles; }

        /// <summary>Narration position, 0..1 (the hand menu's timeline).</summary>
        public float CellFraction => m_Cell == null ? 0f : Mathf.Clamp01(CellTime / m_Cell.Total);
        public void CellSeekFraction(float f) { if (m_Cell != null) CellSeek(f * m_Cell.Total); }

        /// <summary>The TIME control: the narration and the picture go to t together, playing or paused. Backward replays that
        /// stretch with its narration from the right word, as often as wanted, and then carries on in sync.</summary>
        int m_CellSeekN;
        public void CellSeek(float t)
        {
            if (m_Cell == null) return;
            if (CellFpsPanelShown) CellFpsHidePanel();
            CellBeginEase();
            CellTime = Mathf.Clamp(t, 0f, m_Cell.Total - 0.01f); m_CellSeekN++; m_CellHlSeekAt = CellTime;   // (a seek shows its time on the level line at once)
            m_CellSeg = -1;   // Preserve the user’s magnification across seeks.
            CellFilmView();
            CellVoiceTo(CellTime);
        }

        /// <summary>The voice to film time t at once (and playing again if the film plays and it had run out or stopped).</summary>
        void CellVoiceTo(float t)
        {
            if (m_CellVoice == null || m_CellVoice.clip == null) return;
            if (CellPlaying && !m_CellVoice.isPlaying) { CellStartVoice(); m_CellSyncHold = Time.unscaledTime + 0.3f; return; }
            float want = Mathf.Clamp(t / CellRate, 0f, m_CellVoice.clip.length - 0.02f);
            // (while the slider is dragged a step at a time, the voice is put back only when it is really elsewhere: no stutter)
            if (Mathf.Abs(m_CellVoice.time - want) > 0.12f) { try { m_CellVoice.time = want; } catch (Exception) { } m_CellSyncHold = Time.unscaledTime + 0.3f; }
        }

        void CellEnterSeg(int i)
        {
            var s = m_Cell.Segs[i];
            if (!m_SawOpening && !m_CellWarming && CellPlaying && m_CellSeg==0 && i==1 &&
                m_Cell.Segs[0].Text.StartsWith("This is a human body in the standard anatomical position",StringComparison.Ordinal))
            {
                m_SawOpening=true;
                PlayerPrefs.SetInt(IntroSeenKey,1);
            }
            if (!m_SawCounts && !m_CellWarming && CellPlaying && m_CellSeg>=0 && i==m_CellSeg+1 &&
                CountingAside(m_Cell.Segs[m_CellSeg].Text))
            {
                m_SawCounts=true;
                PlayerPrefs.SetInt(CountsSeenKey,1);
            }
            m_CellSkipCountsAt=float.PositiveInfinity;
            m_CellScienceText=null;
            if (m_CellSeg>=0 && i==m_CellSeg+1 && CellPlaying && !m_CellWarming &&
                CountingAside(s.Text) && (m_SawCounts || PlayerPrefs.GetInt(CountsSeenKey,0)==1))
            {
                float tail=CountsTail(s.Id);
                int end=s.Text.IndexOf("The numbers shown",StringComparison.Ordinal);
                if (end<0) end=s.Text.IndexOf("The numbers of molecules shown",StringComparison.Ordinal);
                if (tail>0 && end>0)
                {
                    m_CellSkipCountsAt=s.Speech+tail;
                    m_CellScienceText=s.Text.Substring(0,end).TrimEnd();
                }
            }
            m_CellSeg = i;
            m_Cell.Microseconds = m_Cell.MicrosecondsAt(s.Id);
            (m_Cell.Sim as CellFilmSimGeneric)?.SetSegment(s.Id);
            m_CellSubKey = null;
        }

        static double CellEase(double x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);

        /// <summary>
        /// The film's view at CellTime, from nothing but the time: the framed key of the sentence before and of this one,
        /// eased over the first 82 % of the sentence along one log-scale path (the target moves with the distance on a big
        /// zoom). GUIDED takes the film's angle; EXPLORE holds its own. Then the viewer's zoom factor. No state is carried
        /// from frame to frame, so a seek lands exactly where the film is at that word, and turning cannot drag anything.
        /// Then the cue camera (film.json cues, SYNC.md: perf_model.mjs viewAt "guided+cues"): where the narration names something
        /// the sentence's own view does not frame, the view eases to the cue's target and distance and back (EXPLORE: the same
        /// framing with the viewer's own angle, AnatomyCubeCellularCues.cs CellCamExplore). Still a pure function of the time.
        /// </summary>
        void CellFilmView()
        {
            var film = m_Cell; int i = film.SegAt(CellTime);
            CellBaseAt(i, CellTime, CellGuided, out var T, out double d, out var dir);
            if (CellGuided && CellCueCamOn) CellAdvanceNarratedScale(i, CellTime, ref T, ref d, ref dir);
            if (CellCueCamOn) CellCueView(CellGuided ? film.CamGuided : CellCamExplore(), i, CellTime, CellGuided, ref T, ref d);
            CellHandoffView(i, ref T, ref d, ref dir);
            m_CellT = T;
            m_CellD = Math.Min(3.0, Math.Max(2e-9, d * m_CellZoom));
            m_CellDir = CellGuided ? dir : m_CellExploreDir;
        }

        void CellFilmTick()
        {
            CellSkipRepeat();
            int i = m_Cell.SegAt(CellTime);
            if (i != m_CellSeg) CellEnterSeg(i);
            CellFilmView();
            if (CellTime >= m_Cell.Total) { CellTime = m_Cell.Total; if (CellPlaying) CellFpsFinish("end of film"); CellPause(); }
        }

        // ---- the voice: the same track at every speed (tempo changed, pitch kept) ------------------------------------------

        void CellStartVoice()
        {
            if (m_CellVoice == null)
            {
                var go = new GameObject("Cellular narration"); go.transform.SetParent(transform, false);
                m_CellVoice = go.AddComponent<AudioSource>(); m_CellVoice.playOnAwake = false; m_CellVoice.spatialBlend = 0f; m_CellVoice.volume = 0.95f;
            }
            int r = CellRateIndex;
            if (m_CellClips[r] == null) { if (!m_CellClipLoading[r]) StartCoroutine(LoadCellClip(r)); m_CellVoice.Stop(); return; }
            if (m_CellVoice.clip != m_CellClips[r]) { m_CellVoice.Stop(); m_CellVoice.clip = m_CellClips[r]; }
            m_CellVoice.mute = m_Muted || VoiceOff;
            m_CellVoice.time = Mathf.Clamp(CellTime / CellRate, 0f, m_CellVoice.clip.length - 0.02f);
            if (CellPlaying) m_CellVoice.Play();
        }

        IEnumerator LoadCellClip(int r)
        {
            m_CellClipLoading[r] = true; int film = m_CellClipFilm;
            using (var req = UnityWebRequestMultimedia.GetAudioClip(CellUri(m_Cell.VoiceBase + "-x" + CellRateTags[r] + ".ogg"), AudioType.OGGVORBIS))
            {
                yield return req.SendWebRequest();
                if (film != m_CellClipFilm) { m_CellClipLoading[r] = false; yield break; }   // another film was opened meanwhile
                if (req.result == UnityWebRequest.Result.Success) m_CellClips[r] = CellTimedLoad(() => DownloadHandlerAudioClip.GetContent(req));
                else Debug.LogWarning("[Cellular] narration " + CellRateTags[r] + ": " + req.error);
            }
            m_CellClipLoading[r] = false;
            if (CellularActive && CellPlaying && r == CellRateIndex && m_CellClips[r] != null) CellStartVoice();
        }

        /// <summary>The voice leads: the film's clock is pulled onto the audio (by real time, not by frames: the same at 30 FPS as at
        /// 72), or the audio is put back when they are far apart. Just after a seek the audio's own clock is left to settle.</summary>
        void CellSyncVoice(float dt)
        {
            if (m_CellVoice == null || m_CellVoice.clip == null) return;
            m_CellVoice.mute = m_Muted || VoiceOff;
            if (!m_CellVoice.isPlaying) { if (CellPlaying && CellTime < m_Cell.Total - 0.3f && Time.unscaledTime - m_CellAudioSeek > 1.2f) { m_CellAudioSeek = Time.unscaledTime; CellStartVoice(); } return; }
            if (Time.unscaledTime < m_CellSyncHold) return;
            float d = m_CellVoice.time * CellRate - CellTime;
            if (Mathf.Abs(d) < 0.6f * CellRate) CellTime += d * (1f - Mathf.Exp(-Mathf.Min(dt, 0.25f) * 8f));
            else if (Time.unscaledTime - m_CellAudioSeek > 1.2f)
            {
                m_CellAudioSeek = Time.unscaledTime; m_CellSyncHold = Time.unscaledTime + 0.3f;
                try { m_CellVoice.time = Mathf.Clamp(CellTime / CellRate, 0f, m_CellVoice.clip.length - 0.02f); } catch (Exception) { }
            }
        }
        /// <summary>Where the voice is, in film seconds (-1: no voice playing).</summary>
        public float CellVoiceTime => m_CellVoice != null && m_CellVoice.clip != null && m_CellVoice.isPlaying ? m_CellVoice.time * CellRate : -1f;

        // ---- per frame ----------------------------------------------------------------------------------------------------

        Transform m_CellEyeOverride;   // the self-test's camera stands in for the head
        Transform CellHead { get { if (m_CellEyeOverride != null) return m_CellEyeOverride; var c = Camera.main; return c != null ? c.transform : null; } }

        /// <summary>The box is put in front of the viewer once, when the film starts: 1 m ahead, its centre 5 cm under the eyes
        /// (so the subtitle strip under it sits about 30 degrees below eye level), square to the viewer. It then stays there.</summary>
        void CellPlaceBox()
        {
            var head = CellHead;
            Vector3 eye = head != null ? head.position : new Vector3(0, 1.5f, 0);
            Vector3 f = head != null ? Vector3.ProjectOnPlane(head.forward, Vector3.up) : Vector3.forward;
            f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
            m_CellBoxPos = eye + f * 1.0f + Vector3.down * 0.05f;
            m_CellBoxRot = Quaternion.LookRotation(f, Vector3.up);
            m_CellPlaced = true;
        }

        /// <summary>Level -> room, for each of the four frames: the floating origin. Everything large or tiny cancels in doubles;
        /// what is left is box-sized.</summary>
        void CellUpdateMatrices()
        {
            m_CellK = CellHalf / (m_CellSD * CellTan);
            var fb = m_CellSDir.Normalized;
            var fu = (new CellV3(0, 1, 0) - fb * fb.y).Normalized;
            var fr = CellV3.Cross(fu, fb);
            var box = Matrix4x4.TRS(m_CellBoxPos, m_CellBoxRot * m_CellUser, Vector3.one);
            var turn = Matrix4x4.Rotate(m_CellUser);
            for (int i = 0; i < m_Cell.Frames.Length; i++)
            {
                var L = m_Cell.Frames[i];
                // view = (right, up, toward the viewer); the box's frame has z AWAY from the viewer: the one change of handedness.
                Vector3 Row(CellV3 c) => new Vector3((float)(m_CellK * CellV3.Dot(fr, c)), (float)(m_CellK * CellV3.Dot(fu, c)), (float)(-m_CellK * CellV3.Dot(fb, c)));
                Vector3 cx = Row(L.X), cy = Row(L.Y), cz = Row(L.Z), ct = Row(L.T - m_CellST);
                var m = Matrix4x4.identity;
                m.SetColumn(0, new Vector4(cx.x, cx.y, cx.z, 0)); m.SetColumn(1, new Vector4(cy.x, cy.y, cy.z, 0)); m.SetColumn(2, new Vector4(cz.x, cz.y, cz.z, 0)); m.SetColumn(3, new Vector4(ct.x, ct.y, ct.z, 1));
                m_CellLevelBox[i] = turn * m;
                m_CellLevelM[i] = box * m;
            }
            var boxOnly = Matrix4x4.TRS(m_CellBoxPos, m_CellBoxRot, Vector3.one * (2 * CellHalf)); m_CellBoxOnly = boxOnly;
            Shader.SetGlobalMatrix("_CellBoxW2L", boxOnly.inverse);
            Shader.SetGlobalVector("_CellRegion", new Vector4(CellSphere ? 1f : 0f, CellSoftEdge && (m_CellLod < 1 || CellLegacyDraw) ? 0.15f : 0f, CellLegacyDraw ? 1f : 0f, 0f));   // soft: the outer 9 cm of the 30 cm
        }

        /// <summary>A plane of a level (point and normal in level units) as a room-space plane: keep dot(n, p) + d >= 0.</summary>
        Vector4 CellPlane(int frame, Vector3 point, Vector3 normal)
        {
            Vector3 p = m_CellLevelM[frame].MultiplyPoint3x4(point), n = m_CellLevelM[frame].MultiplyVector(normal).normalized;
            return new Vector4(n.x, n.y, n.z, -Vector3.Dot(n, p));
        }

        /// <summary>The whole frame of the film: called from Update instead of the body, the lens and the sequences.</summary>
        void CellularFrame(float dt)
        {
            m_WireRenderer.enabled = false;
            if (m_Label != null && m_Label.gameObject.activeSelf) m_Label.gameObject.SetActive(false);
            if (m_StoryLabel != null && m_StoryLabel.gameObject.activeSelf) m_StoryLabel.gameObject.SetActive(false);
            if (m_SideL != null && m_SideL.gameObject.activeSelf) { m_SideL.gameObject.SetActive(false); m_SideR.gameObject.SetActive(false); }

            if (!m_CellPlaced) CellPlaceBox();
            if (m_CellFreeze) dt = 0f;   // (the self-test holds the films' clocks while it compares pictures)

            // The narration clock runs on real time (a long frame is not lost: at 20-30 FPS with spikes the old 50 ms cap let the
            // picture fall behind the voice); the animation steps keep their cap, so one long frame never jumps a simulation.
            float fdt = Mathf.Min(dt, 0.05f) * (CellPlaying ? CellRate : 1f);
            m_CellClock += fdt;
            if (CellPlaying) { CellTime += Mathf.Min(dt, 0.25f) * CellRate; CellSyncVoice(dt); }
            CellFilmTick();
            CellShowTick(Mathf.Min(dt, 0.05f));
            CellUpdateMatrices();
            var film = m_Cell;
            film.ApplyFades(m_CellSD, CellTime);
            var slab = film.Levels[film.SlabLevel];
            CellMotionApply();   // how the molecules are drawn at this time scale (behaviours.motion; the simulations are not touched)
            CellProf(2);
            film.Show.FilmDt = fdt;   // (film seconds of this frame: products walking, proton markers)
            if (film.Data)
            {
                if (film.RbcDraw != null && film.Levels[film.RbcDraw.Fade].Vis) film.MoveRedCellsData(m_CellClock);
                film.TickBehaviours(m_CellSD, m_CellSeg >= 0 ? film.Segs[m_CellSeg].Id : "", Mathf.Min(dt, 0.05f));
                // (the simulation's Draw also sets which state each copy of a two-state protein is drawn in; without it: state A)
                if (slab.Vis && film.Sim != null) { film.Sim.Step(fdt, film.Microseconds); film.Sim.Draw(m_CellClock, Mathf.Min(dt, 0.05f)); }
                else { film.StatesToA(); if (!slab.Vis && m_CellSel != null) CellClearSelection(); }
            }
            else
            {
                if (film.Levels[film.TissueLevel].Vis) film.MoveRedCells(m_CellClock);
                if (slab.Vis)
                {
                    film.SimStep(fdt); film.DrawSim(m_CellClock, Mathf.Min(dt, 0.05f));
                    // about 100 turns per second of real time (approximate, labelled so), at the film's time scale; it turns only
                    // in a sentence that speaks of it (behaviours.motion.perSeg: only what the narration is about moves)
                    if (film.RotorMoves) film.RotorAngle += fdt * 2f * Mathf.PI * 100f * (film.Microseconds ? 1e-6f : 1e-3f);
                    film.TurnRotors();
                }
                else if (m_CellSel != null) CellClearSelection();
            }

            CellProf(3);
            // The anatomical cut: zoomed into the organ, it is clipped at the zoom plane, so you look onto the real
            // cross-section (one flat face). The mitochondrion is cut open along its length.
            var none = new Vector4(0, 0, 0, 1);
            Shader.SetGlobalVector("_CellCut", !film.HasCut || m_CellSD > film.CutBelow ? none : CellPlane(film.CutFrame, film.CutPoint, film.CutNormal));
            Shader.SetGlobalVector("_CellMito", film.HasMitoClip ? CellPlane(film.MitoClipFrame, film.MitoClipPoint, film.MitoClipNormal) : none);

            CellGlowTick();
            CellCueTick();   // the narration cues spoken now: their steady glow (AnatomyCubeCellularCues.cs)
            CellLodTick(dt); CellProf(4);
            CellDrawAll();
            CellDrawBackdrop(new Bounds(m_CellBoxPos, Vector3.one * (2 * CellHalf * 1.8f))); CellProf(5);
            CellDrawPoints();
            CellDrawAtoms(); CellProf(6);
            if (GpuProfRunning)
            {
                m_GpFilmTris = CellTriangles + CellPreTriangles;
                m_GpFilmVerts = CellVertices;
                m_GpFilmDraws = CellDrawCalls;
            }
            CellUpdateUi(dt); CellProf(16);
            CellFpsTick(dt); CellProf(17);
            m_SubmittedTris += CellTriangles; m_Draws += CellDrawCalls;
        }

        /// <summary>Whatever the sentence explains glows cyan-white, steadily (priority 1-3 sets the strength). It used to pulse at
        /// 0.6 / 1.1 / 2 Hz, which on a protein under a 1 µs clock read as vibration (SYNC.md section 6); the narration cues add
        /// their own, brighter glow (CellCueTick).</summary>
        void CellGlowTick()
        {
            foreach (var d in m_Cell.Draws) { d.GlowNow = 0f; d.HlMask = null; d.HlRank = 0; d.HlPulse = 0f; }
            if (m_CellSeg < 0 || !m_Cell.Focus.TryGetValue(m_Cell.Segs[m_CellSeg].Id, out var focus)) return;
            // (owner, 24 Nov 2026: the thing itself, in its own shape - where the group has a ring, only what the ring held is lit:
            //  CellularFilm.FocusLit; a short, weaker attention pulse as the sentence starts)
            float pulse = CellHlPulse(CellHlSince(m_Cell.Segs[m_CellSeg].Start, m_Cell.Segs[m_CellSeg].Start + m_Cell.Segs[m_CellSeg].Dur)) * 0.6f;
            foreach (var (group, pr) in focus)
            {
                float k = Mathf.Min(1f, 0.6f * (0.5f + 0.2f * pr)) * 0.75f;
                if (CellHlLegacy)
                {
                    if (m_Cell.GlowGroups.TryGetValue(group, out var list)) foreach (var d in list) d.GlowNow = Mathf.Max(d.GlowNow, k);
                    continue;
                }
                var lit = m_Cell.FocusLit(group);
                for (int i = 0; i < lit.Draws.Length; i++)
                {
                    var d = lit.Draws[i];
                    if (d.HlRank == 0) { d.HlRank = 1; d.HlMask = lit.Mask[i]; d.HlPulse = pulse; }
                    else if (lit.Mask[i] == null) d.HlMask = null;   // (lit whole by one of the sentence's groups: whole)
                    d.GlowNow = Mathf.Max(d.GlowNow, k);
                }
            }
        }

        /// <summary>The highlights as 0.2.59 drew them (a bubble round the thing, the plain tint): only for the self-test's
        /// before / after pictures and to show that its "no bubble" check fails on them (-cellHlLegacy).</summary>
        public static bool CellHlLegacy;
        /// <summary>The self-test's switch: nothing glows (the picture without the highlight, to see what a highlight changes).</summary>
        public static bool CellHlOff;
        /// <summary>The film time of the last seek: a highlight the user scrubs onto pulses again from there.</summary>
        float m_CellHlSeekAt = -1f;
        /// <summary>Film seconds since a highlight began (its start, or the seek that landed inside it). Film time only: a paused
        /// film draws the same picture frame after frame.</summary>
        float CellHlSince(float start, float end) => CellTime - (m_CellHlSeekAt > start && m_CellHlSeekAt < end ? m_CellHlSeekAt : start);
        /// <summary>The attention pulse (owner, 24 Nov 2026): three eased swells of 0.45 s each as a highlight begins, then calm.
        /// 0..1; it only brightens the glow and widens its rim (the shader) - nothing moves, so it cannot read as vibration.</summary>
        public const float CellHlPulseS = 0.45f; public const int CellHlPulses = 3;
        public static float CellHlPulse(float since)
        {
            if (since < 0f || since >= CellHlPulseS * CellHlPulses) return 0f;
            float s = Mathf.Sin(Mathf.PI * Mathf.Repeat(since / CellHlPulseS, 1f));
            return s * s;
        }

        /// <summary>
        /// The film's shed rungs (owner, alpha1): 1 the soft edge and the highlight bubbles; 2 the translucent context and half the
        /// generic filler; 3 the callouts. The measured structures themselves are never dropped. 0.2.66: they are the third stage
        /// of the app's one frame guard (AnatomyFrameGuard.cs), after foveation and the eye viewport scale, and before MSAA; the
        /// guard decides on the runtime's app GPU time and gives them back first. (Until 0.2.65 the film ran its own timer on the
        /// frame time beside the app's governor, and its rungs did not cut the per-pixel cost.)
        /// </summary>
        /// <summary>-cellGuard, read once (reading the command line allocates its whole array: it ran every frame in the editor).</summary>
        static bool CellGuardArg => s_CellGuardArg ??= HasArg("-cellGuard");
        static bool? s_CellGuardArg;
        void CellLodTick(float dt)
        {
            if (!CellGuardOn) return;
            int s = Mathf.Clamp(m_Guard.Shed, 0, 3);
            if (s > m_CellLod) Notify("Holding 72 FPS: " + CellShedNames[s], true);
            m_CellLod = s;
        }
        /// <summary>For the self-test: set what is shed directly.</summary>
        public void CellSetShed(int level) { m_CellLod = Mathf.Clamp(level, 0, 3); }

        /// <summary>The film's draws sent this frame with a highlight on them (for the self-test).</summary>
        public int CellHlDrawsLit { get; private set; }
        void CellDrawAll()
        {
            CellDrawCalls = 0; CellTriangles = 0; CellInstances = 0; CellBlendedDraws = 0; CellPreTriangles = 0; CellVertices = 0; int oneFaces = 0;
            CellTissueQTick();   // 0.2.67: the tissue level (AnatomyFrameGuard.cs): proactive quality, and the tissue drawn one layer per pixel
            bool tq = CellTissueQ && !CellLegacyDraw;
            var bounds = new Bounds(m_CellBoxPos, Vector3.one * (2 * CellHalf * 1.8f));
            float lim = CellHalf;
            bool softNow = CellSoftEdge && (m_CellLod < 1 || CellLegacyDraw);
            var headT = CellHead; Vector3 eyeB = headT != null ? Quaternion.Inverse(m_CellBoxRot) * (headT.position - m_CellBoxPos) : new Vector3(0, 0, -1f);
            float eyeDist = eyeB.magnitude;
            CellCostFrameBegin(); CellL2TrianglesSkipped = 0; CellTinySkipped = 0; CellProxyDraws = 0; CellHlDrawsLit = 0; CellLatOrderMs = CellLatSubmitMs = 0;
            // (the pipeline warm-up's dry run, AnatomyCubeCellularWarm.cs: each draw also at the alpha of each kind of fade, with
            //  what changes from frame to frame - counts, two-state copies, opacity - taken as present; nothing is submitted)
            bool collect = m_PsoCollect; int reps = collect ? s_CellWarmAlphas.Length : 1;
            float[] alphaKeep = null; if (collect) { alphaKeep = new float[m_Cell.Levels.Length]; for (int i = 0; i < alphaKeep.Length; i++) alphaKeep[i] = m_Cell.Levels[i].Alpha; }
            for (int it = 0; it < m_Cell.Draws.Count * reps; it++)
            {
                int di = it / reps;
                var d = m_Cell.Draws[di];
                if (d.Retired) continue;                                                   // (0.2.65: replaced by the fascicle bodies)
                if (m_GpHide != 0 && !collect && GpuProfHides(d)) continue;               // PROFILE GPU: this case hides it (AnatomyCubeCellularGpuProfile.cs)
                RasDraw(d);
                if (d.FibCap && (softNow || CellLegacyDraw || m_Cell.Fib == null)) continue;   // (the cut faces: not with the soft edge, whose cut is see-through)
                // (nor once the view region is no wider than one fibre: it is then inside a cell, which the next level shows - its cut
                //  faces would only veil it while the tissue fades out)
                if (d.FibCap && !collect && (CellSphere || CellBoxRealSize < 2.0 * m_Cell.Fib.RMed * m_Cell.Frames[d.Frame].UniformScale || !m_Cell.Levels[d.Fade].Vis || !CellFibCapUpdate(d))) continue;
                var lv = m_Cell.Levels[d.Fade];
                if (collect) { float wa = s_CellWarmAlphas[it % reps]; lv.Alpha = wa < 0f ? alphaKeep[d.Fade] : wa; if (d.Local == null || d.Local.Length == 0 || d.Mesh == null) continue; }
                if (!lv.Vis || d.Count == 0 && !collect) continue;
                if (d.StateHide != null && d.StateShown <= 0 && !collect) continue;      // a two-state protein: no copy in this draw's state now
                float context = !collect && m_Cell.HandoffWeight > 0f ? m_Cell.HandoffContext(d) : 1f;
                float a = lv.Alpha * d.Opacity * context;
                if (a < 0.02f && !collect) continue;                                      // nothing to see: not drawn at all
                if (m_CellLod >= 1 && d.Bubble && !CellLegacyDraw) continue;              // shed: highlight and reaction bubbles
                if (m_CellLod >= 2 && d.Context && !CellLegacyDraw) continue;             // shed: translucent context
                if (tq && d.Context && !collect) continue;                               // 0.2.67 tissue level: no translucent body / thigh shell over the box
                if (!collect && CellL2OverlayInBase(d)) continue;                         // L2: drawn in its base's pass (overlayOf)
                bool transparent = d.Transparent && !CellL2OpaqueNow(d, di, a);              // L2: opacity 1 at full level alpha = opaque (opaqueOk)
                // Fades are real alpha blends. A level fading in or out, and - with the soft edge on - whatever reaches into the
                // outer part of the view region, is drawn blended (with depth writing, so it still sorts against the rest);
                // everything else stays opaque.
                bool soft = softNow && !d.Unlit;
                bool blend = transparent || context < .999f || lv.Alpha < 0.999f || (soft && d.NoCull);
                bool cull = d.Closed && !CellLegacyDraw;
                // a closed translucent surface nothing stands inside: one face of each crossing, at the alpha of two (CellOneFace)
                bool oneFace = transparent && CellOneFace && !CellLegacyDraw && !d.Closed && CellOneFaceOk(d);
                if (oneFace) { cull = true; oneFaces++; }
                var mat = d.Additive ? m_CellAdd : !blend ? (cull ? m_CellOpaqueCull : m_CellOpaque)
                        : (!transparent && lv.Alpha > 0.6f) ? (cull ? m_CellFadeZCull : m_CellFadeZ) : (cull ? m_CellFadeCull : m_CellFade);
                // A solid level still faint as it fades in or out: its own nearest surface, laid into depth just before it and drawn
                // after everything else, instead of every layer of it stacked (CellFadeDepth). Discards only where needed (CellNoKill).
                // (only what is large in the box - the fibre block, membranes: their stacked layers were the cost; for small faint
                // things a second pass would cost vertices and save nothing)
                float rNow = d.Radius * m_CellLevelBox[d.Frame].GetColumn(0).magnitude;
                bool fadeSolid = CellFadeSolid(d, blend, lv.Alpha) && (d.NoCull || d.Lattice != null || rNow > lim * 0.5f) || CellCtxNearest && CellIsShell(d) && transparent && !CellLegacyDraw, kill = CellNeedsKill(d, softNow);
                // 0.2.67 tissue level: whatever fades (the level crossing in or out) shows only its own nearest surface, at any alpha and any
                // size - never its layers stacked; a translucent sheet (perimysium, outlines, capillaries) writes depth and goes nearest
                // first, so at most its nearest layer blends over the opaque tissue
                bool tqSheet = false;
                if (tq && !collect && blend && !transparent && !d.Additive && !d.Bubble && CellFadeDepth) fadeSolid = true;
                else if (tq && !collect && transparent && !d.Additive && !d.Bubble && !oneFace) { mat = cull ? m_CellFadeZCull : m_CellFadeZ; tqSheet = true; }
                if (fadeSolid) mat = cull ? m_CellFadeLateCull : m_CellFadeLate;
                mat = CellOffsetMat(CellK(mat, kill), d.PolyOffset);
                // the fascicle bodies (AnatomyCubeCellularFascicles.cs): closed and wound outward - their front faces only, one opaque layer
                Material fibPre = null;
                if (d.FibBody && !softNow && !CellLegacyDraw && !transparent && (!blend || fadeSolid)) CellBundleMats(d, fadeSolid, kill, out mat, out fibPre, out _, out _);
                // a packed block's pieces (Draw.Lattice): those the block hides are not sent, those whose inside cannot be seen go
                // without their back faces. Not while the level fades through blended layers that can be seen through: kept for
                // the faint fade that shows its own nearest surface (fadeSolid) and for a fade over 0.6, drawn nearest first with
                // depth written (three layers behind at 0.6 would add at most 6 % - and the proof's pictures include such a fade).
                var lat = CellLatticeHide && !CellLegacyDraw && !d.Additive && !transparent && (!blend || fadeSolid || lv.Alpha > 0.6f) ? d.Lattice : null;
                bool latCull = lat != null && CellLatticeCull && !cull && !softNow;
                Material matB = null;
                // a packed bundle (AnatomyCubeCellularBundle.cs): front faces, then the back faces of only the parts an eye may look into
                bool bundle = d.Bundle && CellBundleCull && !CellLegacyDraw && !softNow && lat == null && !d.Additive && !transparent && (!blend || fadeSolid);
                Material bunA = null, bunAPre = null, bunB = null, bunBPre = null;
                if (bundle) { CellBundleMats(d, fadeSolid, kill, out bunA, out bunAPre, out bunB, out bunBPre); mat = bunA; }
                // (0.2.65: a bundle whose every part lies inside the view region, with the eye outside its bounds, has no part an eye can
                //  look into: its back-face pass would send every vertex again for nothing - it is not sent)
                bool bunClosed = CellLodOn && bundle && !collect && d.Count == 1 && CellBundleShut(m_CellLevelBox[d.Frame] * d.Local[0], d.Mesh.bounds, lim, eyeB);
                // (a bundle of open tubes: no part is closed, both faces stay; only the depth-first pass goes - it doubled what is rasterised)
                bool bundleNoPre = !CellBundlePre && (bundle || d.BundleOpen && CellBundleCull && !CellLegacyDraw && !softNow && lat == null && !d.Additive && !transparent && !blend);
                if (latCull) matB = CellOffsetMat(CellK(fadeSolid ? m_CellFadeLateCull : !blend ? m_CellOpaqueCull : lv.Alpha > 0.6f ? m_CellFadeZCull : m_CellFadeCull, kill), d.PolyOffset);
                if (blend || d.Additive) CellBlendedDraws++;
                var mpb = d.Mpb;
                mpb.SetFloat(CellCountMeId, di == m_CellCountDraw ? 1f : 0f);
                mpb.SetMatrix(CellMId, m_CellLevelM[d.Frame]);
                if (d.FibBody || d.FibCap) CellFibParams(d, mpb);
                var c = d.Color; c.a = oneFace ? 1f - (1f - a) * (1f - a) : a; mpb.SetColor(CellColorId, c);
                mpb.SetColor(CellEmisId, d.Emissive);
                mpb.SetFloat(CellGlowId, CellHlOff ? 0f : d.GlowNow);
                {
                    // the highlight in the draw's own pass: the lit part (room) and the pulse (AnatomyCellular.shader _CellHl, _CellHlP)
                    Vector4 hl = default;
                    if (d.HlMask != null && d.GlowNow > 0f)
                    {
                        var hm = m_CellLevelM[d.HlMask.Frame]; Vector3 hc = hm.MultiplyPoint3x4(d.HlMask.Pos);
                        hl = new Vector4(hc.x, hc.y, hc.z, Mathf.Max(1e-6f, d.HlMask.R * hm.GetColumn(0).magnitude * 1.14f));   // (the soft edge lies outside the thing)
                    }
                    mpb.SetVector(CellHlId, hl); mpb.SetVector(CellHlPId, new Vector4(d.HlPulse, CellHlLegacy ? 0f : 1f, 0f, 0f));
                    if (d.GlowNow > 0f && !CellHlOff) CellHlDrawsLit++;
                }
                mpb.SetVector(CellFlagsId, new Vector4(d.Tex != null ? 1 : 0, d.Cut ? 1 : 0, d.MitoClip ? 1 : 0, d.VertexColour ? 1 : 0));
                mpb.SetVector(CellFlags2Id, new Vector4(d.Unlit ? 1 : 0, d.HoleR, d.FibCap ? 1 : 0, d.Bubble ? 1 : 0));   // (the cut faces lie on the region's surface: not clipped by it)
                if (d.Tex != null) mpb.SetTexture(CellTexId, d.Tex);
                CellL2OverlayParams(d, mpb, blend || d.Additive);
                var rp = new RenderParams(mat) { matProps = mpb, worldBounds = bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, rendererPriority = d.Order };
                // Only what reaches into the box is sent: an instance whose bounding sphere is outside is skipped here.
                var toBox = m_CellLevelBox[d.Frame];
                float scale = toBox.GetColumn(0).magnitude, r = d.Radius * scale;
                var mesh = m_CellLod >= 2 && d.Thin != null && !CellLegacyDraw ? d.Thin : d.Mesh;
                var l2 = CellL2Variant(d, di, mesh); if (l2 != null) mesh = l2.Mesh;           // L2: lodN by the box's size, chunked meshes
                if ((d.BoundsCull || CellLodOn && d.NoCull && !d.FibCap && d.Lattice == null) && !collect && d.Count == 1 && CellBoundsMiss(toBox * d.Local[0], d.Mesh.bounds, lim)) { CellCostNote(di, 0, 0, mat, false, kill, fadeSolid, mesh); continue; }
                int n = 0, n2 = 0, tris = (int)(mesh.GetIndexCount(0) / 3);
                // Whatever writes depth goes nearest first, so what is hidden behind it is rejected before it is shaded; fully
                // solid draws are laid into the depth buffer first as well (CellZFirst).
                bool nearFirst = (!transparent || tqSheet) && !d.Additive && !CellLegacyDraw;
                // (only what is large in the box: fibres, myofibrils, membranes. Small things hide little, and would only be sent twice.)
                bool zFirst = fadeSolid || CellZFirst && !blend && !d.Additive && !CellLegacyDraw && !(d.NoPre && CellLatticeHide) && (d.NoCull || r > lim * 0.5f) && !bundleNoPre && !d.FibBody && !d.FibCap;
                var rpPre = rp; if (zFirst) rpPre.material = bundle ? bunAPre : fibPre != null ? fibPre : CellOffsetMat(CellK(fadeSolid ? (cull ? m_CellPreLateCull : m_CellPreLate) : cull ? m_CellPreCull : m_CellPre, kill), d.PolyOffset);
                m_CellBundleNow = bundle && !bunClosed && !m_GpNoBack;   // (PROFILE GPU: the back-face pass off)
                if (bundle) { m_CellBundleRp = rp; m_CellBundleRp.material = bunB; m_CellBundleRpPre = rp; m_CellBundleRpPre.material = bunBPre; }
                int inst0 = CellInstances, nA = 0, nB = 0;
                RenderParams rpB = rp, rpPreB = rpPre; Vector3 eyeL = default, axB = default, eyeL2 = default;
                // a packed block: the vertex shader leaves out, for each eye, the pieces the block hides (AnatomyCellular.shader
                // CellLatHidden); here only the order (nearest rods first) and which pieces may go without their back faces
                if (d.Lattice != null)
                {
                    var L = d.Lattice; mpb.SetVector(CellLat2Id, new Vector4(L.Half, L.Hide, L.R, lat != null ? 1f : 0f));
                    if (lat != null) { mpb.SetVector(CellLatId, new Vector4(L.X, L.Y0, L.Rt, L.Z)); mpb.SetMatrix(CellLatInvId, m_CellLevelM[d.Frame].inverse); }
                }
                if (collect)
                {
                    // every material this draw may be sent with now: colour, depth-first, the bundle's back faces, the block's closed
                    // pieces, the soft edge's blended batch - on every mesh it may draw (lighter variants, chunk pieces)
                    var ms = m_PsoScratch; ms.Clear(); ms.Add(mat); if (zFirst) ms.Add(rpPre.material);
                    if (bundle) { ms.Add(bunB); if (zFirst) ms.Add(bunBPre); }
                    if (lat != null && latCull) { ms.Add(matB); if (zFirst) ms.Add(CellOffsetMat(CellK(fadeSolid ? m_CellPreLateCull : m_CellPreCull, kill), d.PolyOffset)); }
                    if (soft && !blend && !d.NoCull) ms.Add(CellOffsetMat(CellK(cull ? m_CellFadeZCull : m_CellFadeZ, kill), d.PolyOffset));
                    PsoNoteDraw(d, ms);
                    m_CellBundleNow = false;
                    continue;
                }
                // (0.2.65, owner: "why 127k triangles at the fascicles?") copies of a small thing each under two eye pixels across
                // even leaning in (40 cm) - the red cells at the fascicle step, 224 triangles each - are not sent: nothing of them can
                // be seen. Never what the narration lights, never a molecule or protein (picked, counted by the film's checks).
                // The live LOD (0.2.65), per copy and per frame: its size on this eye NOW (its diameter over its distance from the
                // eye, in Quest 3 eye pixels of 0.76 mrad) as the film zooms and the head moves; under CellProxyPx its light stand-in
                // (made at load), under CellTinyPx not sent; 20 % hysteresis each way, so nothing flips back and forth.
                bool lodLive = CellLodOn && d.Count > 1 && !d.NoCull && d.Lattice == null && d.GlowNow <= 0f && !(soft && !blend);
                Mesh lodMesh = lodLive ? CellularFilm.LodProxyOf(mesh) : null; int lodTris = lodMesh != null ? (int)(lodMesh.GetIndexCount(0) / 3) : 0, n3 = 0;
                if (lodLive && (d.LodStates == null || d.LodStates.Length < d.Count)) d.LodStates = new byte[Math.Max(d.Count, d.Local.Length)];
                long latT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                if (lat != null)
                {
                    var toL = toBox.inverse; eyeL = toL.MultiplyPoint3x4(eyeB);
                    // (the frame budget counts from its lean-in eye too, in the same frame: what may be opened from either is sent so)
                    if (CellBudMeasuring) { var eyeB2 = eyeB - eyeB.normalized * Mathf.Min(eyeB.magnitude, 1f - BudLeanIn); eyeL2 = toL.MultiplyPoint3x4(eyeB2); }
                    axB = toBox.MultiplyVector(new Vector3(0f, 0f, lat.Half));
                    if (latCull) { rpB.material = matB; if (zFirst) rpPreB.material = CellOffsetMat(CellK(fadeSolid ? m_CellPreLateCull : m_CellPreCull, kill), d.PolyOffset); }
                    if (m_CellLatA.Length < d.Count) { m_CellLatA = new Matrix4x4[d.Count]; m_CellLatB = new Matrix4x4[d.Count]; }
                    int per = Mathf.Max(1, lat.PerRod), rods = d.Count / per;
                    if (!(soft && !blend) && rods * per == d.Count && d.HiddenInstance < 0 && d.StateHide == null)
                    {
                        if (m_CellRodKey.Length < rods) { m_CellRodKey = new float[rods]; m_CellRodIdx = new int[rods]; m_CellRodU = new float[rods]; m_CellRodPb = new Vector3[rods]; }
                        // (plain floats, no Vector3 operators or matrix copies: this runs for every rod and piece in every frame)
                        float b00 = toBox.m00, b01 = toBox.m01, b02 = toBox.m02, b03 = toBox.m03, b10 = toBox.m10, b11 = toBox.m11, b12 = toBox.m12, b13 = toBox.m13, b20 = toBox.m20, b21 = toBox.m21, b22 = toBox.m22, b23 = toBox.m23;
                        float sx = axB.x * 2f, sy = axB.y * 2f, sz = axB.z * 2f, st2 = Mathf.Max(1e-20f, sx * sx + sy * sy + sz * sz), m = lim + r, mm = m * m;
                        float ex = eyeB.x, ey = eyeB.y, ez = eyeB.z, last = per - 1; int nr = 0;
                        bool sph = CellSphere; var loc = d.Local;
                        // All rods run along local Z. R bounds their largest transverse scale and rotation.
                        // Project the whole cylinder on each cube axis once per batch, including a roundoff margin.
                        Vector3 outer = Vector3.one * m;
                        if (!sph)
                        {
                            float extent(float x, float y, float halfAxis) =>
                                lim + Mathf.Abs(halfAxis) + lat.R * Mathf.Sqrt(x * x + y * y) + 1e-5f;
                            outer = new Vector3(extent(b00, b01, axB.x), extent(b10, b11, axB.y), extent(b20, b21, axB.z));
                        }
                        for (int j = 0; j < rods; j++)
                        {
                            ref var M0 = ref loc[j * per]; float px = M0.m03, py = M0.m13, pz = M0.m23;
                            float ax0 = b00 * px + b01 * py + b02 * pz + b03, ay0 = b10 * px + b11 * py + b12 * pz + b13, az0 = b20 * px + b21 * py + b22 * pz + b23;
                            float ax1 = ax0 + sx * last, ay1 = ay0 + sy * last, az1 = az0 + sz * last;
                            // the rod's centres outside the region on one side: none of its pieces reaches in
                            if ((ax0 > outer.x && ax1 > outer.x) || (ax0 < -outer.x && ax1 < -outer.x) || (ay0 > outer.y && ay1 > outer.y) || (ay0 < -outer.y && ay1 < -outer.y) || (az0 > outer.z && az1 > outer.z) || (az0 < -outer.z && az1 < -outer.z)) continue;
                            if (per == 1) { if (!sph || ax0 * ax0 + ay0 * ay0 + az0 * az0 <= mm) m_CellLatA[nA++] = M0; continue; }   // (a rod's end: one small piece, both faces, in rod order)
                            float u = ((ex - ax0) * sx + (ey - ay0) * sy + (ez - az0) * sz) / st2; u = u < 0f ? 0f : u > last ? last : u;
                            float kx = ax0 + sx * u - ex, ky = ay0 + sy * u - ey, kz = az0 + sz * u - ez;
                            m_CellRodKey[nr] = kx * kx + ky * ky + kz * kz; m_CellRodU[j] = u; m_CellRodPb[j] = new Vector3(ax0, ay0, az0); m_CellRodIdx[nr++] = j;
                        }
                        if (nearFirst && nr > 1) CellShellSort(m_CellRodKey, m_CellRodIdx, nr);   // (Array.Sort's generic comparer was most of this loop's time in the editor)
                        // Per rod, not per piece: every piece of a rod lies on one axis line p(u) = pb0 + u * axB / Half (u in level
                        // units, piece k at u = 2 Half k). Which are sent (their centre within the region + their radius), and which may
                        // go without their back faces, are each one stretch of that line, so a rod is at most three runs of pieces,
                        // copied as runs. Can the INSIDE of a rod be seen (the rods are hollow tubes)? Only where the view region cuts
                        // it open: at a piece within its radius of the region's surface, or along the rod from where the line leaves the
                        // region as far as the eye's line can look down the tube: reach = one piece + the length along the rod over
                        // which the line crosses the tube's diameter (its largest over the rod's pieces, for each eye), plus the length
                        // a slanted cut opens. A rod whose end (its cap) is inside the region is closed at that end.
                        float h2 = lat.Half * 2f, invH = 1f / lat.Half, R2 = 2f * lat.R, reach0 = lat.Half * 2f, zEnd = lat.Z + lat.Half; bool two = CellBudMeasuring;
                        var a1 = new Vector3(axB.x * invH, axB.y * invH, axB.z * invH); float ul = a1.magnitude;
                        for (int q = 0; q < nr; q++)
                        {
                            int j = m_CellRodIdx[q], i0 = j * per; Vector3 pb0 = m_CellRodPb[j];
                            ref var M0 = ref loc[i0]; float px = M0.m03, py = M0.m13, pz0 = M0.m23;
                            // the rod's line in the region (half lim), in the region grown by a piece (m: what is sent) and shrunk by
                            // one (lim - r: what is not cut open): for a cube, three slabs per axis from one division each
                            float uS0, uS1, uE0 = 1f, uE1 = 0f, uMin = 0f, uMax = 0f, csMin = 1f, csMax = 1f; bool cutOk;
                            if (sph)
                            {
                                if (!CellLineIn(pb0, a1, m, true, out uS0, out uS1, out _, out _)) continue;
                                cutOk = latCull && CellLineIn(pb0, a1, lim - r, true, out uE0, out uE1, out _, out _);
                                if (cutOk) CellLineIn(pb0, a1, lim, true, out uMin, out uMax, out csMin, out csMax);
                            }
                            else
                            {
                                uS0 = uE0 = uMin = -1e30f; uS1 = uE1 = uMax = 1e30f; bool miss = false;
                                for (int ax = 0; ax < 3; ax++)
                                {
                                    float ak = ax == 0 ? a1.x : ax == 1 ? a1.y : a1.z, pk = ax == 0 ? pb0.x : ax == 1 ? pb0.y : pb0.z;
                                    float bound = outer[ax];
                                    if (ak > -1e-12f && ak < 1e-12f) { if (pk > bound || pk < -bound) miss = true; if (pk > lim - r || pk < r - lim) uE1 = -1e30f; continue; }
                                    float inv = 1f / ak, c0 = -pk * inv, w = inv < 0f ? -inv : inv, cs = (ak < 0f ? -ak : ak) / ul;
                                    float lo = c0 - bound * w, hi = c0 + bound * w; if (lo > uS0) uS0 = lo; if (hi < uS1) uS1 = hi;
                                    lo = c0 - (lim - r) * w; hi = c0 + (lim - r) * w; if (lo > uE0) uE0 = lo; if (hi < uE1) uE1 = hi;
                                    lo = c0 - lim * w; hi = c0 + lim * w; if (lo > uMin) { uMin = lo; csMin = cs; } if (hi < uMax) { uMax = hi; csMax = cs; }
                                }
                                if (miss || uS0 > uS1) continue;
                                cutOk = latCull && lim - r > 0f && uE0 <= uE1;
                            }
                            int k0 = Mathf.Max(0, (int)Math.Ceiling(uS0 / h2 - 1e-4f)), k1 = Mathf.Min(per - 1, (int)Math.Floor(uS1 / h2 + 1e-4f));
                            if (k0 > k1) continue;
                            int cLo = k1 + 1, cHi = k1;   // (the closed run; empty: all open)
                            if (cutOk)
                            {
                                float spanMin = lat.R * Mathf.Sqrt(Mathf.Max(0f, 1f - csMin * csMin)) / Mathf.Max(0.05f, csMin);
                                float spanMax = lat.R * Mathf.Sqrt(Mathf.Max(0f, 1f - csMax * csMax)) / Mathf.Max(0.05f, csMax);
                                float za = pz0 + h2 * k0, zb = pz0 + h2 * k1;
                                float dx = px - eyeL.x, dy = py - eyeL.y, reach = reach0 + Mathf.Max(Mathf.Abs(za - eyeL.z), Mathf.Abs(zb - eyeL.z)) * R2 / Mathf.Max(1e-6f, Mathf.Sqrt(dx * dx + dy * dy));
                                if (two) { dx = px - eyeL2.x; dy = py - eyeL2.y; reach = Mathf.Max(reach, reach0 + Mathf.Max(Mathf.Abs(za - eyeL2.z), Mathf.Abs(zb - eyeL2.z)) * R2 / Mathf.Max(1e-6f, Mathf.Sqrt(dx * dx + dy * dy))); }
                                int openFwdFrom = uMax <= zEnd - pz0 ? (int)Math.Ceiling((uMax - reach - spanMax) / h2 - 1e-4f) : per;
                                int openBackTo = -uMin <= zEnd + pz0 ? (int)Math.Floor((uMin + reach + spanMin) / h2 + 1e-4f) : -1;
                                cLo = Mathf.Max(Mathf.Max(k0, (int)Math.Ceiling(uE0 / h2 - 1e-4f)), openBackTo + 1);
                                cHi = Mathf.Min(Mathf.Min(k1, (int)Math.Floor(uE1 / h2 + 1e-4f)), openFwdFrom - 1);
                            }
                            // (runs of at most a dozen: copied in a loop, Array.Copy's checks cost more than the copy)
                            if (cLo > cHi) cLo = cHi = k1 + 1;
                            var la = m_CellLatA; var lb = m_CellLatB;
                            for (int k = k0; k <= k1; k++) { if (k >= cLo && k <= cHi) lb[nB++] = loc[i0 + k]; else la[nA++] = loc[i0 + k]; }
                        }
                        if (nA + nB > 0 && d.GlowNow > 0f && !CellHlOff) d.HlFrame = m_Frame;
                        long latT1 = System.Diagnostics.Stopwatch.GetTimestamp();
                        // the pieces cut open by the region first (they are the front), then the closed ones
                        if (nA > 0) CellSubmitSorted(rp, rpPre, zFirst, false, mesh, m_CellLatA, null, nA, tris);
                        if (nB > 0) CellSubmitSorted(rpB, rpPreB, zFirst, false, mesh, m_CellLatB, null, nB, tris);
                        long latT2 = System.Diagnostics.Stopwatch.GetTimestamp();
                        CellLatOrderMs += (latT1 - latT0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; CellLatSubmitMs += (latT2 - latT1) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                        CellCostNote(di, CellInstances - inst0, tris, mat, zFirst, kill, fadeSolid, mesh);
                        continue;
                    }
                }
                // L2 chunks: only the ranges of a one-mesh draw that can reach into the view region (none: not sent at all)
                int runs = d.Count == 1 && d.HiddenInstance != 0 && (d.StateHide == null || !d.StateHide[0]) ? CellL2Runs(d, di, l2) : -1;
                if (runs >= 0)
                {
                    if (runs > 0 && d.GlowNow > 0f && !CellHlOff) d.HlFrame = m_Frame;   // (lit and really sent: CueLitDrawn)
                    if (runs > 0) CellSubmitRuns(rp, rpPre, zFirst, d.Perf, mesh, runs, d.Local[0], d.KeepOrder && blend);
                    int runTris = 0; for (int r2 = 0; r2 < runs; r2++) runTris += d.Perf.DrawTris[r2];   // (what was sent, not the whole mesh: the per-draw tables)
                    CellCostNote(di, CellInstances - inst0, runTris, mat, zFirst, kill, fadeSolid, mesh);
                    m_CellBundleNow = false;
                    continue;
                }
                for (int i = 0; i < d.Count; i++)
                {
                    if (i == d.HiddenInstance || (d.StateHide != null && d.StateHide[i])) continue;   // (a two-state protein's copy in the other state)
                    if (!d.NoCull)
                    {
                        Vector3 p = toBox.MultiplyPoint3x4(d.Local[i].GetColumn(3));
                        if (Mathf.Abs(p.x) > lim + r || Mathf.Abs(p.y) > lim + r || Mathf.Abs(p.z) > lim + r) continue;
                    }
                    if (d.GlowNow > 0f && !CellHlOff) d.HlFrame = m_Frame;   // (a lit copy that reaches into the box)
                    if (soft && !blend && !d.NoCull)
                    {
                        // this one reaches into the soft edge: it goes to the blended batch
                        Vector3 pc = toBox.MultiplyPoint3x4(d.Local[i].GetColumn(3));
                        float reachOut = (CellSphere ? pc.magnitude : Mathf.Max(Mathf.Abs(pc.x), Mathf.Max(Mathf.Abs(pc.y), Mathf.Abs(pc.z)))) + r;
                        if (reachOut > lim * 0.7f)
                        {
                            m_CellScratch2[n2++] = d.Local[i];
                            if (n2 == 1023) { CellSubmitSoft(rp, cull, kill, d, mesh, n2, tris); n2 = 0; }   // (a full batch is sent, never dropped)
                            continue;
                        }
                    }
                    if (lodLive)
                    {
                        float dist = (toBox.MultiplyPoint3x4(d.Local[i].GetColumn(3)) - eyeB).magnitude, px = 2f * r / (Mathf.Max(0.05f, dist) * CellPxRad);
                        int st = d.LodStates[i];
                        if (st == 0 && px < CellProxyPx * 0.9f) st = 1; else if (st == 1 && px > CellProxyPx * 1.1f) st = 0;
                        if (st == 1 && px < CellTinyPx * 0.9f) st = 2; else if (st == 2 && px > CellTinyPx * 1.1f) st = px > CellProxyPx * 1.1f ? 0 : 1;
                        d.LodStates[i] = (byte)st;
                        if (st == 2) { CellTinySkipped++; continue; }
                        if (st == 1 && lodMesh != null)
                        {
                            m_CellScratch3[n3++] = d.Local[i]; CellProxyDraws++;
                            if (n3 == 1023) { CellSubmitLod(rp, rpPre, zFirst, lodMesh, n3, lodTris); n3 = 0; }
                            continue;
                        }
                    }
                    if (nearFirst) m_CellSortKeys[n] = (toBox.MultiplyPoint3x4(d.Local[i].GetColumn(3)) - eyeB).sqrMagnitude;
                    m_CellScratch[n++] = d.Local[i];
                    if (n == 1023) { CellSubmitSolid(rp, rpPre, zFirst, nearFirst, mesh, n, tris); n = 0; }
                }
                if (n > 0) CellSubmitSolid(rp, rpPre, zFirst, nearFirst, mesh, n, tris);
                if (n3 > 0) CellSubmitLod(rp, rpPre, zFirst, lodMesh, n3, lodTris);
                if (n2 > 0) CellSubmitSoft(rp, cull, kill, d, mesh, n2, tris);
                CellCostNote(di, CellInstances - inst0, tris, mat, zFirst, kill, fadeSolid, mesh);
                m_CellBundleNow = false;
            }
            if (collect) for (int i = 0; i < alphaKeep.Length; i++) m_Cell.Levels[i].Alpha = alphaKeep[i];
            CellOneFaceDraws = oneFaces;
        }

        /// <summary>The dot clouds of a film (one dot = one cell far away, or one molecule): discs of their real size, only the
        /// parts of the cloud that reach into the view region. Opaque, so they are shown once their level is more than half in.</summary>
        public int CellDots { get; private set; }
        MaterialPropertyBlock m_CellDotMpb;
        void CellDrawPoints()
        {
            CellDots = 0; m_CellDotDraws = 0;
            if (m_Cell.Points.Count == 0 || (m_GpHide & GpHAll) != 0) return;
            if (m_CellDotMpb == null) m_CellDotMpb = new MaterialPropertyBlock();
            var bounds = new Bounds(m_CellBoxPos, Vector3.one * (2 * CellHalf * 1.8f));
            foreach (var ps in m_Cell.Points)
            {
                var lv = m_Cell.Levels[ps.Fade]; if (!lv.Vis || lv.Alpha < 0.5f) continue;
                var toBox = m_CellLevelBox[ps.Frame]; float scale = toBox.GetColumn(0).magnitude;
                if (ps.Diameter * scale < 0.0004f) continue;   // under 0.4 mm in the room: nothing to see
                m_CellDotMpb.SetMatrix(CellMId, m_CellLevelM[ps.Frame]);
                m_CellDotMpb.SetFloat("_Radius", ps.Diameter * 0.5f); m_CellDotMpb.SetFloat("_NoClip", 0f);
                m_CellDotMpb.SetFloat(CellCountMeId, m_CellCountDraw == CellCountDots ? 1f : 0f);   // (the self-test's per-draw cost)
                var rp = new RenderParams(m_CellAtomMat) { matProps = m_CellDotMpb, worldBounds = bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                foreach (var part in ps.Parts)
                {
                    Vector3 p = toBox.MultiplyPoint3x4(part.centre); float r = part.radius * scale, lim = CellHalf + r;
                    if (Mathf.Abs(p.x) > lim || Mathf.Abs(p.y) > lim || Mathf.Abs(p.z) > lim) continue;
                    m_CellOne[0] = Matrix4x4.identity;
                    CellSubmit(rp, part.mesh, m_CellOne, 1);
                    CellDrawCalls++; CellTriangles += part.count * 2; CellVertices += part.count * 4; CellDots += part.count; m_CellDotDraws++;
                }
            }
        }

        /// <summary>GPU instancing for every draw (default). Off: one draw per instance, the path the rest of the app uses - kept so
        /// the self-test can prove on any graphics device which of the two reaches the picture (-cellNoInstancing forces it).</summary>
        public static bool CellInstancing = true;

        static bool s_CellProbed;
        public static string CellRenderPath => !s_CellProbed ? "not probed" : CellInstancing ? "GPU instancing" : "one draw per instance";

        /// <summary>
        /// Asks the graphics device itself, once, before the first frame of the film: one small instanced draw into a 64 x 64
        /// picture - did it arrive? If not, the film draws one mesh per instance instead (everything that stands still is one
        /// merged mesh per kind anyway). So the film never depends on something no picture has shown working: the editor's
        /// pictures and the headset each take the path that draws on them.
        /// </summary>
        void CellProbeInstancing()
        {
            if (s_CellProbed) return;
            s_CellProbed = true;
            if (HasArg("-cellNoInstancing") || !SystemInfo.supportsInstancing) { CellInstancing = false; Debug.Log("[Cellular] render path: one draw per instance (forced or no instancing support)"); return; }
            GameObject go = null; RenderTexture rt = null; Texture2D tex = null;
            try
            {
                go = new GameObject("Cellular render probe"); var cam = go.AddComponent<Camera>();
                cam.enabled = false; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black; cam.stereoTargetEye = StereoTargetEyeMask.None;
                cam.nearClipPlane = 0.05f; cam.farClipPlane = 5f; cam.fieldOfView = 40f; cam.allowHDR = false; cam.allowMSAA = false;
                go.transform.SetPositionAndRotation(new Vector3(0f, -300f, 0f), Quaternion.identity);
                rt = new RenderTexture(64, 64, 16); cam.targetTexture = rt;
                var mpb = new MaterialPropertyBlock(); mpb.SetMatrix(CellMId, Matrix4x4.identity); mpb.SetColor(CellColorId, Color.white);
                mpb.SetVector(CellFlagsId, Vector4.zero); mpb.SetVector(CellFlags2Id, new Vector4(1, 0, 1, 0));   // unlit, not clipped by the view region
                var one = new[] { Matrix4x4.TRS(go.transform.position + Vector3.forward, Quaternion.Euler(20f, 30f, 0f), Vector3.one * 0.5f) };
                Graphics.RenderMeshInstanced(new RenderParams(m_CellOpaque) { matProps = mpb, worldBounds = new Bounds(go.transform.position, Vector3.one * 6f), layer = gameObject.layer,
                    shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, HoloFactory.Cube, 0, one, 1);
                cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                tex = new Texture2D(64, 64, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 64, 64), 0, 0); tex.Apply(); RenderTexture.active = prev;
                int lit = 0; foreach (var c in tex.GetPixels32()) if (c.r > 100) lit++;
                CellInstancing = lit > 64 * 64 / 20;
                Debug.Log($"[Cellular] render path: {(CellInstancing ? "GPU instancing" : "one draw per instance")} (probe: {lit} of 4096 pixels drawn by an instanced draw, device {SystemInfo.graphicsDeviceType})");
            }
            catch (Exception e) { CellInstancing = false; Debug.LogWarning("[Cellular] render probe failed, drawing one mesh per instance: " + e.Message); }
            finally { if (tex != null) Destroy(tex); if (go != null) Destroy(go); if (rt != null) rt.Release(); }
        }

        /// <summary>Pieces of a packed block (CellularFilm.Lattice) that the block itself hides are not sent (default). Off
        /// (-cellNoLatticeHide): every piece, laid into depth first - for the self-test's proof that the picture is the same.
        /// CellLatticeCull: pieces whose inside cannot be seen are drawn without their back faces.</summary>
        public static bool CellLatticeHide = true, CellLatticeCull = true;
        /// <summary>A packed block's pieces as sent this frame: cut open by the region (A, both faces) and closed (B), as long as
        /// the largest such draw; its rods' distances and order (made when a film's block is first drawn, never per frame).</summary>
        Matrix4x4[] m_CellLatA = new Matrix4x4[0], m_CellLatB = new Matrix4x4[0]; float[] m_CellRodKey = new float[0], m_CellRodU = new float[0]; int[] m_CellRodIdx = new int[0]; Vector3[] m_CellRodPb = new Vector3[0];
        /// <summary>This frame's main-thread time of the packed blocks: ordering their pieces, and handing them to Unity (ms).</summary>
        public double CellLatOrderMs { get; private set; }
        public double CellLatSubmitMs { get; private set; }
        static readonly int CellLatId = Shader.PropertyToID("_CellLat"), CellLat2Id = Shader.PropertyToID("_CellLat2"), CellLatInvId = Shader.PropertyToID("_CellLatInv");

        // (Can the INSIDE of a piece's rod be seen - the rods are hollow tubes? Only where the view region cuts the rod open: at
        //  this piece, or farther along it as far as the eye's line can look down the tube: reach = one piece + the length along
        //  the rod over which the line crosses the tube's diameter, plus the length a slanted cut opens. Otherwise the piece is
        //  drawn without its back faces. Worked out per rod in CellDrawAll.)

        /// <summary>The line p0 + u a inside the cube of half h (or the ball of radius h): [u0, u1], and the cosine of the angle
        /// between the line and the surface's normal where it enters (cs0) and leaves (cs1). False: it misses.</summary>
        static readonly int[] s_CellGaps = { 701, 301, 132, 57, 23, 10, 4, 1 };
        /// <summary>Shell sort of keys with their items, ascending (no comparer, no allocation).</summary>
        static void CellShellSort(float[] k, int[] v, int n)
        {
            foreach (int g in s_CellGaps)
                for (int i = g; i < n; i++)
                {
                    float kk = k[i]; int vv = v[i]; int j = i;
                    for (; j >= g && k[j - g] > kk; j -= g) { k[j] = k[j - g]; v[j] = v[j - g]; }
                    k[j] = kk; v[j] = vv;
                }
        }

        static bool CellLineIn(Vector3 p0, Vector3 a, float h, bool ball, out float u0, out float u1, out float cs0, out float cs1)
        {
            u0 = -1e30f; u1 = 1e30f; cs0 = cs1 = 1f;
            if (h <= 0f) return false;
            float px = p0.x, py = p0.y, pz = p0.z, ax = a.x, ay = a.y, az = a.z, aa = ax * ax + ay * ay + az * az;
            if (aa < 1e-30f) return false;
            float al = Mathf.Sqrt(aa);
            if (ball)
            {
                float b = px * ax + py * ay + pz * az, c = px * px + py * py + pz * pz - h * h, disc = b * b - aa * c;
                if (disc <= 0f) return false;
                float sq = Mathf.Sqrt(disc); u0 = (-b - sq) / aa; u1 = (-b + sq) / aa;
                float d0 = b + u0 * aa, d1 = b + u1 * aa; cs0 = (d0 < 0f ? -d0 : d0) / (h * al); cs1 = (d1 < 0f ? -d1 : d1) / (h * al);
                return true;
            }
            return CellSlabU(px, ax, h, al, ref u0, ref u1, ref cs0, ref cs1) && CellSlabU(py, ay, h, al, ref u0, ref u1, ref cs0, ref cs1) && CellSlabU(pz, az, h, al, ref u0, ref u1, ref cs0, ref cs1);
        }
        static bool CellSlabU(float pk, float ak, float h, float al, ref float u0, ref float u1, ref float cs0, ref float cs1)
        {
            if (ak > -1e-12f && ak < 1e-12f) return pk >= -h && pk <= h;
            float inv = 1f / ak, ta = (-h - pk) * inv, tb = (h - pk) * inv, cs = (ak < 0f ? -ak : ak) / al;
            if (ta > tb) { float t = ta; ta = tb; tb = t; }
            if (ta > u0) { u0 = ta; cs0 = cs; }
            if (tb < u1) { u1 = tb; cs1 = cs; }
            return u0 <= u1;
        }

        /// <summary>A mesh's bounds (level units, placed by m: level -> box) wholly outside the view region (the cube of half lim,
        /// grown by 2 %, which holds the ball too): nothing of it can be drawn.</summary>
        static bool CellBoundsMiss(Matrix4x4 m, Bounds b, float lim)
        {
            Vector3 c = m.MultiplyPoint3x4(b.center), e = b.extents; float l = lim * 1.02f;
            float ex = Mathf.Abs(m.m00) * e.x + Mathf.Abs(m.m01) * e.y + Mathf.Abs(m.m02) * e.z;
            float ey = Mathf.Abs(m.m10) * e.x + Mathf.Abs(m.m11) * e.y + Mathf.Abs(m.m12) * e.z;
            float ez = Mathf.Abs(m.m20) * e.x + Mathf.Abs(m.m21) * e.y + Mathf.Abs(m.m22) * e.z;
            return Mathf.Abs(c.x) > l + ex || Mathf.Abs(c.y) > l + ey || Mathf.Abs(c.z) > l + ez;
        }

        void CellSubmitSolid(RenderParams rp, RenderParams rpPre, bool zFirst, bool nearFirst, Mesh mesh, int n, int tris)
        {
            if (nearFirst && n > 1) System.Array.Sort(m_CellSortKeys, m_CellScratch, 0, n);
            if (zFirst) { CellSubmit(rpPre, mesh, m_CellScratch, n); CellDrawCalls++; CellPreTriangles += tris * n; CellVertices += mesh.vertexCount * n; }
            CellSubmit(rp, mesh, m_CellScratch, n); CellDrawCalls++; CellInstances += n; CellTriangles += tris * n; CellVertices += mesh.vertexCount * n;
            if (m_CellBundleNow) CellSubmitBundleB(zFirst, mesh, m_CellScratch, n, tris);
        }

        /// <summary>Copies under this size in the room (m) are not sent: two Quest 3 eye pixels at 40 cm (0.3 mm a pixel there).</summary>
        /// <summary>The live LOD (0.2.65, owner: "when you zoom, then your level of detail changes"): copies of a small thing under
        /// CellProxyPx eye pixels across are drawn as their light stand-in (CellularFilm.LodProxyOf, made at film load), under
        /// CellTinyPx not at all. -cellNoLod: every copy whole, as until 0.2.64.</summary>
        public const float CellProxyPx = 10f, CellTinyPx = 2f, CellPxRad = 0.00076f;
        public static bool CellLodOn = true;
        /// <summary>Draws left out this frame as too small to see, and drawn as stand-ins.</summary>
        public int CellTinySkipped, CellProxyDraws;
        /// <summary>The view region's unit cube -> room (the fascicles' cut faces are drawn on it).</summary>
        Matrix4x4 m_CellBoxOnly = Matrix4x4.identity;
        static readonly int FibMapId = Shader.PropertyToID("_FibMap"), FibInvId = Shader.PropertyToID("_FibInv"), FibId = Shader.PropertyToID("_Fib"), FibKId = Shader.PropertyToID("_FibK"),
            FibSTId = Shader.PropertyToID("_FibST"), FibEndoId = Shader.PropertyToID("_FibEndo"), FibPeriId = Shader.PropertyToID("_FibPeri"), FibCapCId = Shader.PropertyToID("_FibCapC");
        /// <summary>The fibre map and its numbers for a fascicle body or cut-face draw (AnatomyCubeCellularFascicles.cs).</summary>
        void CellFibParams(CellularFilm.Draw d, MaterialPropertyBlock mpb)
        {
            var f = m_Cell.Fib; if (f == null) return;
            mpb.SetTexture(FibMapId, f.Tex); mpb.SetMatrix(FibInvId, m_CellLevelM[d.Frame].inverse);
            mpb.SetVector(FibId, new Vector4(1f, f.Inset, f.HalfZ, d.FibCap ? 1f : 0f)); mpb.SetVector(FibKId, new Vector4(f.Range, f.CapRange, f.MidZ, 0f)); mpb.SetVector(FibSTId, f.ST);
            var e = f.Endomysium; e.a = f.Endo; mpb.SetColor(FibEndoId, e); var p = f.Perimysium; p.a = f.Limit; mpb.SetColor(FibPeriId, p); mpb.SetColor(FibCapCId, f.Capillary);
        }

        /// <summary>A mesh (placed by m: level -> box, metres about the box centre) wholly inside the cube region shrunk by 1 %, and the
        /// eye more than 5 cm outside its bounds: none of its closed parts is cut open, so none can be looked into.</summary>
        bool CellBundleShut(Matrix4x4 m, Bounds b, float lim, Vector3 eyeB)
        {
            if (CellSphere) return false;
            Vector3 c = m.MultiplyPoint3x4(b.center), e = b.extents;
            float ex = Mathf.Abs(m.m00) * e.x + Mathf.Abs(m.m01) * e.y + Mathf.Abs(m.m02) * e.z;
            float ey = Mathf.Abs(m.m10) * e.x + Mathf.Abs(m.m11) * e.y + Mathf.Abs(m.m12) * e.z;
            float ez = Mathf.Abs(m.m20) * e.x + Mathf.Abs(m.m21) * e.y + Mathf.Abs(m.m22) * e.z;
            float l = lim * 0.99f;
            if (Mathf.Abs(c.x) + ex > l || Mathf.Abs(c.y) + ey > l || Mathf.Abs(c.z) + ez > l) return false;
            return Mathf.Abs(eyeB.x - c.x) > ex + 0.05f || Mathf.Abs(eyeB.y - c.y) > ey + 0.05f || Mathf.Abs(eyeB.z - c.z) > ez + 0.05f;
        }

        /// <summary>A packed bundle's second pass: the same instances, back faces only (AnatomyCubeCellularBundle.cs).</summary>
        RenderParams m_CellBundleRp, m_CellBundleRpPre; bool m_CellBundleNow;
        void CellSubmitBundleB(bool zFirst, Mesh mesh, Matrix4x4[] ms, int n, int tris)
        {
            if (zFirst) { CellSubmit(m_CellBundleRpPre, mesh, ms, n); CellDrawCalls++; CellPreTriangles += tris * n; CellVertices += mesh.vertexCount * n; }
            CellSubmit(m_CellBundleRp, mesh, ms, n); CellDrawCalls++; CellTriangles += tris * n; CellVertices += mesh.vertexCount * n;
        }

        /// <summary>A list longer than one batch: sorted nearest first as a whole, then sent 1023 at a time.</summary>
        void CellSubmitSorted(RenderParams rp, RenderParams rpPre, bool zFirst, bool nearFirst, Mesh mesh, Matrix4x4[] ms, float[] keys, int n, int tris)
        {
            if (nearFirst && keys != null && n > 1) System.Array.Sort(keys, ms, 0, n);
            for (int s = 0; s < n; s += 1023)
            {
                int c = Math.Min(1023, n - s);
                if (zFirst) { CellSubmit(rpPre, mesh, ms, c, 0, s); CellDrawCalls++; CellPreTriangles += tris * c; CellVertices += mesh.vertexCount * c; }
                CellSubmit(rp, mesh, ms, c, 0, s); CellDrawCalls++; CellInstances += c; CellTriangles += tris * c; CellVertices += mesh.vertexCount * c;
            }
        }

        /// <summary>The soft edge's blended batch (m_CellScratch2).</summary>
        void CellSubmitSoft(RenderParams rp, bool cull, bool kill, CellularFilm.Draw d, Mesh mesh, int n2, int tris)
        {
            var rp2 = rp; rp2.material = CellOffsetMat(CellK(cull ? m_CellFadeZCull : m_CellFadeZ, kill), d.PolyOffset);
            CellSubmit(rp2, mesh, m_CellScratch2, n2); CellDrawCalls++; CellBlendedDraws++; CellInstances += n2; CellTriangles += tris * n2; CellVertices += mesh.vertexCount * n2;
        }

        void CellSubmit(RenderParams rp, Mesh mesh, Matrix4x4[] ms, int n, int submesh = 0, int start = 0)
        {
            if (m_PsoCollect) { PsoNote(rp.material, mesh); return; }   // (the warm-up's dry run: noted, not drawn)
            if (CellBudMeasuring)
            {
                // (the frame budget: a pipeline not warmed at load is counted - the measure's own allocations are not the film's)
                long a0 = CellAllocBytes(); PsoUse(rp.material, mesh); long dA = CellAllocBytes() - a0;
                if (dA > 0) { m_CellEditorOnly += dA; m_CellProfA += dA; }
            }
            if (m_CellBudCollect) m_CellBudMats.Add(rp.material);
            if (m_RasRec != null) RasNote(rp, mesh, ms, n, submesh, start);   // (-cellRasterOnly: what the rasteriser is handed)
            if (CellInstancing) { Graphics.RenderMeshInstanced(rp, mesh, submesh, ms, n, start); return; }
            for (int i = start; i < start + n; i++) Graphics.RenderMesh(rp, mesh, submesh, ms[i]);
            CellDrawCalls += n - 1;   // (the callers count one call per batch: without instancing each instance is one)
        }

        double m_CellNoteMs = double.NaN; string m_CellNoteReact;
        /// <summary>Which level's panel applies at this zoom, and its time note (only moving things get a clock, DESIGN 0.56).</summary>
        public string CellTimeNote(string levelName)
        {
            var slab = m_Cell.Levels[m_Cell.SlabLevel];
            if (m_Cell.Data && m_Cell.Sim == null) return m_Cell.RbcDraw != null && m_Cell.Levels[m_Cell.RbcDraw.Fade].Vis ? "red cells: about real speed - the rest is static" : "static structure: no time axis";
            // the molecules' clock: behaviours.motion.modes[mode].clock, the data's own words for what is shown and what is held
            if (slab.Vis && slab.Alpha > 0.5f) { string mc = CellMotionClock(); if (mc != null) return mc; }
            if (slab.Vis && slab.Alpha > 0.5f && m_Cell.Sim is CellFilmSimGeneric g && g.LevelLine.Length > 0) return g.LevelLine;
            if (slab.Vis && slab.Alpha > 0.5f)
            {
                if (m_Cell.Microseconds) return "molecules: 1 µs of real time per second";
                double msps = m_Cell.Data ? m_Cell.MsPerSecond : 1.0;   // (made once per value: the level line asks up to four times a second)
                if (msps != m_CellNoteMs || m_CellNoteReact == null) { m_CellNoteMs = msps; m_CellNoteReact = $"reactions: {msps:0.##} ms per second - molecules held still, shown where they react"; }
                return m_CellNoteReact;
            }
            if (levelName == "Muscle fibres" || levelName == "Fascicles") return "red cells: about real speed - the rest is static";
            return "static structure: no time axis";
        }
    }
}
