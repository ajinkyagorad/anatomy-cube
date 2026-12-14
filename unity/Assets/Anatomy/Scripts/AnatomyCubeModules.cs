using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Networking;

namespace Anatomy
{
    /// <summary>
    /// ADD-ON MODULES (0.2.60, owner 24 Nov 2026: "the APK keeps the Krebs film; the other films ship in one add-on file",
    /// ADDONS.md 2b, 4, 6). A module is one file "<sku>-v<n>.acm" that is already on the headset: a ZIP with stored entries,
    /// "module.json" first, then the files under their StreamingAssets/anatomy-cube/ paths (tools/cellular_module.py packs it).
    /// No shop, purchase or download here: the app only finds, checks and mounts files someone put on the headset.
    ///
    ///  - Where: Application.persistentDataPath/AnatomyCubeModules (made at start, so the folder is there to copy into over USB:
    ///    Android/data/com.triton.zanatomyxr.cube/files/AnatomyCubeModules), /sdcard/Android/obb/<package>/ (where Meta puts an
    ///    add-on's asset file), /sdcard/Download/AnatomyCubeModules (tried; without a storage permission it is skipped, and none
    ///    is asked for) and, in the editor or batch, the folder after -cubeModules.
    ///  - What is read: module.json. A file with an unknown formatVersion, or one that needs a newer app (minAppCode above
    ///    CubeAppCode), is skipped with its reason in the log; of two files with the same sku the higher version wins.
    ///  - Mount = unpack once, on a worker thread, to persistentDataPath/modules/<sku>-v<version>/: every file is copied straight
    ///    out of the ZIP and its size and SHA-256 checked against module.json; the marker file is written last, and a folder
    ///    without a marker that matches this very file (its module.json hash, size and time) is unpacked again. Free space is
    ///    checked first. After a good mount the folders of older versions of the same sku go.
    ///  - Then Uri (AnatomyCubeSection.cs), the one place every loader makes its URL, answers "file://<unpacked file>" for every
    ///    path the module holds; everything else still comes from the APK.
    ///  - LOCKED: a film the chooser lists that is neither in the APK (cellular/apk-films.json, written by the build; no such
    ///    file = every listed film is there, as in the editor) nor in a mounted module. It stays in the chooser and on the body
    ///    map, greyed and marked ADD-ON; pressing it says so and never loads. A mount unlocks its films at once (no restart).
    /// The worker thread touches only files and its own fields; the maps, Notify and the UI change on the main thread.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        /// <summary>This app's version code, for a module's minAppCode (the same number as ServerBuild.CubeCode, which the
        /// build refuses to differ).</summary>
        public const int CubeAppCode = 20086;
        public static bool EmbeddedFilmsBuild
        {
            get
            {
#if ANATOMY_CUBE_EMBEDDED_FILMS
                return true;
#elif UNITY_EDITOR
                return HasArg("-cubeEmbeddedFilms");
#else
                return false;
#endif
            }
        }
        public static bool IncludedFilmsBuild
        {
            get
            {
#if ANATOMY_CUBE_INCLUDED_FILMS
                return true;
#else
                return EmbeddedFilmsBuild;
#endif
            }
        }
        static string IncludedFilmFile(string sku) => "anatomycube-included-" + sku + ".acm";
        const string MolecularPilotSku = "cell.molecular-pilots";
        const string HaemoglobinPilot = "haemoglobin-oxygen-binding", AquaporinPilot = "aquaporin-2-pore";
        static bool IsMolecularPilot(string id) => id == HaemoglobinPilot || id == AquaporinPilot;
        const string NerveMuscleSku = "cell.nerve-muscle-heart", InsulinGlucoseSku = "cell.insulin-glucose", DnaReplicationSku = "cell.dna-replication";

        public static string CellModuleSku(string filmId)
        {
            switch (filmId)
            {
                case HaemoglobinPilot: case AquaporinPilot: return CellAddonSku;
                case "acetylcholine-neuromuscular-junction": case "striated-muscle-contraction":
                case "sodium-potassium-pump-muscle": case "cardiac-excitation-contraction": return NerveMuscleSku;
                case "insulin-secretion-beta-cell": case "glut4-translocation-muscle": case "glycogen-synthesis-liver":
                case "glycogen-breakdown-muscle": case "gluconeogenesis": return InsulinGlucoseSku;
                case "dna-replication-erythroblast": case "human-chromatin-genome": return DnaReplicationSku;
                default: return filmId != CellKrebs && CellIsListed(filmId) ? CellAddonSku : null;
            }
        }

        public static string CellModuleTitle(string filmId)
        {
            return ModuleTitleForSku(CellModuleSku(filmId));
        }

        static string ModuleTitleForSku(string sku)
        {
            switch (sku)
            {
                case MolecularPilotSku: return "Molecular Pilots";
                case NerveMuscleSku: return "Nerve, Muscle and Heart";
                case InsulinGlucoseSku: return "Insulin and Glucose";
                case DnaReplicationSku: return "DNA Replication and Chromosome Organization";
                case CellAddonSku: return CellAddonTitle;
                default: return null;
            }
        }

        public static bool IsLocalFilmModule(string sku) =>
            sku == MolecularPilotSku || sku == NerveMuscleSku || sku == InsulinGlucoseSku || sku == DnaReplicationSku;

        /// <summary>The module file format this app reads (module.json formatVersion; tools/cellular_module.py FORMAT).</summary>
        public const int ModuleFormat = 1;
        public const string CellAddonSku = "cell.mechanisms", CellAddonTitleDefault = "Cellular Mechanisms";
        const string ModuleMarker = "mounted.txt";

        public sealed class ModuleFile { public string Path, Sha; public long Bytes, Offset, Stored; public int Method; }
        public sealed class CubeModule
        {
            public string Sku, Title, Source, Dir, HeaderSha; public int Version, MinAppCode, Format;
            public long Bytes, SourceBytes, SourceTicks; public readonly List<string> Items = new List<string>();
            public readonly List<ModuleFile> Files = new List<ModuleFile>();
            public bool Reused;   // the folder was already unpacked from this very file: nothing copied, nothing hashed this time
        }

        // Mounted: path under anatomy-cube/ -> the unpacked file; the films they hold; the modules.
        static readonly Dictionary<string, string> s_ModuleFiles = new Dictionary<string, string>();
        static readonly HashSet<string> s_ModuleFilms = new HashSet<string>();
        static readonly List<CubeModule> s_ModulesMounted = new List<CubeModule>();
        public static IReadOnlyList<CubeModule> ModulesMounted => s_ModulesMounted;
        /// <summary>One line per module file that was skipped or refused (and why), newest last.</summary>
        public static readonly List<string> ModuleNotes = new List<string>();
        /// <summary>For the UI: what the module loader does now ("" when idle and nothing to say), its progress 0..1 while it
        /// unpacks, whether it is busy, and a stamp that moves each time the mounted set changes.</summary>
        public static string ModuleStatus { get; private set; } = "";
        public static float ModuleProgress { get; private set; }
        public static bool ModuleBusy { get; private set; }
        public static int ModuleStamp { get; private set; }
        /// <summary>The self-test holds the start-up scan until it has checked the state without any module (-cellModuleTest).</summary>
        internal static bool s_ModulesHold;

        // The films the APK holds (cellular/apk-films.json); null = no such file: every listed film is in the APK.
        static HashSet<string> s_ApkFilms; static bool s_ApkFilmsRead, s_ApkFilmsReading;
        static string s_CellAddonTitle = CellAddonTitleDefault;
        public static string CellAddonTitle => AddonStoreMode ? s_CellAddonTitle : "Cellular Metabolism and Transport";
        /// <summary>The add-on's size in bytes as the build wrote it into apk-films.json (0 = not said); the ADD-ONS card shows it.</summary>
        static long s_CellAddonBytes;

        static bool ModuleHas(string path) => s_ModuleFiles.Count > 0 && s_ModuleFiles.ContainsKey(path);
        static string ModuleUri(string abs) => new System.Uri(abs).AbsoluteUri;   // file:///... (escaped: a folder name may hold a space)

        /// <summary>A listed film the user cannot open here: neither in the APK nor in a mounted module.</summary>
        public static bool CellLocked(string id) => id != null && CellIsListed(id) && s_ApkFilms != null && !s_ApkFilms.Contains(id) && !s_ModuleFilms.Contains(id);
        public static bool CellApkFilmsKnown => s_ApkFilmsRead;
        public static bool CellApkListsFilms => s_ApkFilms != null;
        public static int CellLockedCount() { int n = 0; foreach (var id in CellListed) if (CellLocked(id)) n++; return n; }

        /// <summary>What a locked film says on hover and on press: plain words, ASCII (the label font has no other glyphs).</summary>
        string CellLockedText(string id)
        {
            if (IncludedFilmsBuild) return ModulesStartDone
                ? "Included film files are unavailable. Check that the app finished installing, then reopen it."
                : "Preparing the included films. Try again shortly.";
            return $"{CellFilmShort(id)} is included in {CellModuleTitle(id)}.";
        }

        void CellLockedPress(string id)
        {
            Notify(CellLockedText(id), false);
            if (!IncludedFilmsBuild) AddonPromptShow(id);
        }

        /// <summary>Reads cellular/apk-films.json once (the films physically in this APK, written by the build).</summary>
        IEnumerator CellReadApkFilms()
        {
            if (EmbeddedFilmsBuild)
            {
                s_ApkFilms = null;
                s_ApkFilmsRead = true;
                yield break;
            }
            while (s_ApkFilmsReading) yield return null;
            if (s_ApkFilmsRead) yield break;
            s_ApkFilmsReading = true;
            using (var req = UnityWebRequest.Get(Uri("cellular/apk-films.json")))
            {
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    try
                    {
                        var j = CellJson.Parse(req.downloadHandler.text); var set = new HashSet<string>();
                        foreach (var f in CellJson.Get(j, "films") as List<object> ?? new List<object>()) set.Add(CellJson.Str(f));
                        string t = AnatomyLibrary.Ascii(CellJson.Str(CellJson.Get(CellJson.Get(j, "addon"), "title")), 40);
                        if (t.Length > 0) s_CellAddonTitle = t;
                        s_CellAddonBytes = (long)CellJson.Num(CellJson.Get(CellJson.Get(j, "addon"), "bytes"));   // (the ADD-ONS card's size; 0 = not said)
                        s_ApkFilms = set;
                        Debug.Log($"[Cellular] apk-films.json: {set.Count} films in the APK ({string.Join(", ", set)}); the other listed films need the add-on {s_CellAddonTitle}");
                    }
                    catch (Exception e) { s_ApkFilms = null; Debug.LogWarning("[Cellular] apk-films.json not read (" + e.Message + "): every listed film counts as in the APK"); }
                }
                // (no file: an editor or a build with every film; nothing to say)
            }
            s_ApkFilmsRead = true; s_ApkFilmsReading = false;
        }

        /// <summary>The folders searched for *.acm, in order.</summary>
#if UNITY_EDITOR
        /// <summary>Editor self-test only: the folders scanned instead (the store test's stand-in for Meta's obb folder).</summary>
        internal static List<string> s_ModuleFoldersTest;
#endif
        static List<string> ModuleFolders()
        {
#if UNITY_EDITOR
            if (s_ModuleFoldersTest != null) return new List<string>(s_ModuleFoldersTest);
#endif
            string installedAssets = "/sdcard/Android/obb/" + Application.identifier;
            if (IncludedFilmsBuild)
            {
                var included = new List<string>();
                foreach (string sku in s_IapPacks.Keys) included.Add(Path.Combine(installedAssets, IncludedFilmFile(sku)));
                return included;
            }
            var l = new List<string> { Path.Combine(Application.persistentDataPath, "AnatomyCubeModules"), installedAssets, "/sdcard/Download/AnatomyCubeModules" };
            string a = Arg("-cubeModules"); if (!string.IsNullOrEmpty(a)) l.Add(a);
            return l;
        }
        static string ModulesData() => Arg("-cubeModulesData") ?? Path.Combine(Application.persistentDataPath, IncludedFilmsBuild ? "included-films" : "modules");

        /// <summary>At start (after the films' list is known): finds and mounts the module files on the headset.</summary>
        IEnumerator ModulesStart()
        {
            // An upgrade may still have 0.2.81 content files on disk.
            // Never scan or mount those over the signed, embedded library.
            if (EmbeddedFilmsBuild)
            {
                s_ModuleFiles.Clear();
                s_ModuleFilms.Clear();
                s_ModulesMounted.Clear();
                yield return CellReadApkFilms();
                ModulesStartDone = true;
                yield break;
            }
            try { Directory.CreateDirectory(Path.Combine(Application.persistentDataPath, "AnatomyCubeModules")); }
            catch (Exception e) { Debug.LogWarning("[Modules] could not make the AnatomyCubeModules folder: " + e.Message); }
            yield return CellReadApkFilms();
            while (s_ModulesHold) yield return null;
            yield return ModulesRun(ModuleFolders(), ModulesData());
            ModulesStartDone = true;
            // ADD-ON FROM FILE in the editor or batch (no picker there): -cubeModulePick <file> goes the picker's way (AnatomyCubeModulePick)
            string pick = Arg("-cubeModulePick");
            if (!string.IsNullOrEmpty(pick) && !HasArg("-cellModuleTest") && !AddonStoreMode) yield return ModulePickFile(pick);   // (development only)
        }
        /// <summary>The start-up scan has finished (whatever it found).</summary>
        public static bool ModulesStartDone { get; private set; }

        /// <summary>Scans the folders, picks one file per sku, and mounts each (one at a time). Also the self-test's entry.</summary>
        public IEnumerator ModulesRun(List<string> folders, string dataRoot)
        {
            while (ModuleBusy) yield return null;
            ModuleBusy = true; ModuleProgress = 0f; ModuleStatus = IncludedFilmsBuild ? "Preparing included films ..." : "looking for add-on files ...";
            // 1. Find the files and read their module.json (worker thread: a folder may be slow or refuse us).
            List<CubeModule> found = null; var notes = new List<string>(); bool done = false;
            var scan = new Thread(() =>
            {
                try { found = ModuleScan(folders, notes); }
                catch (Exception e) { notes.Add("scan failed: " + e.Message); found = new List<CubeModule>(); }
                done = true;
            }) { IsBackground = true, Name = "AnatomyCube module scan" };
            scan.Start();
            while (!done) yield return null;
            foreach (var n in notes) ModuleNote(n);
            // 2. Mount each, the sku's highest version.
            foreach (var m in found)
            {
                if (s_ModulesMounted.Exists(x => x.Sku == m.Sku && x.Version >= m.Version)) continue;   // (already mounted, this run or before)
                // 0.2.62: in a store build a paid add-on mounts only while the viewer owns it (AnatomyCubeAddonStore); held = not unpacked
                string gate = IncludedFilmsBuild ? null : AddonGate(m.Sku);
                if (gate != null) { ModuleHold(m, gate); continue; }
                try { Directory.CreateDirectory(dataRoot); }
                catch (Exception e) { Refuse(m, "the folder for unpacked add-ons cannot be made (" + e.Message + ")"); continue; }
                m.Dir = Path.Combine(dataRoot, m.Sku + "-v" + m.Version);
                bool reuse = ModuleMarkerMatches(m);
                if (!reuse)
                {
                    long free = FreeBytes(dataRoot), need = m.Bytes + 32L * 1048576;
                    if (free >= 0 && free < need)
                    {
                        Refuse(m, $"not enough free space to unpack it: it needs {need / 1048576} MB, {free / 1048576} MB are free. Free some space and start the app again");
                        continue;
                    }
                    if (free < 0) Debug.Log("[Modules] free space unknown here: unpacking without the check");
                }
                string title = m.Title; string err = null; long copied = 0; done = false;
                var work = new Thread(() =>
                {
                    try { if (!reuse) ModuleUnpack(m, b => Interlocked.Exchange(ref copied, b)); else m.Reused = true; }
                    catch (Exception e) { err = e.Message; }
                    done = true;
                }) { IsBackground = true, Name = "AnatomyCube module unpack" };
                work.Start();
                float nextNote = 0f;
                while (!done)
                {
                    ModuleProgress = m.Bytes > 0 ? Mathf.Clamp01(Interlocked.Read(ref copied) / (float)m.Bytes) : 0f;
                    ModuleStatus = IncludedFilmsBuild ? $"Preparing {title} ({Mathf.RoundToInt(ModuleProgress * 100f)}%)"
                        : $"ADD-ON {title}: unpacking {Mathf.RoundToInt(ModuleProgress * 100f)} % ...";
                    if (!reuse && Time.unscaledTime >= nextNote) { Notify(ModuleStatus, false); nextNote = Time.unscaledTime + 1f; }
                    yield return null;
                }
                if (err != null) { Refuse(m, err); continue; }
                ModuleMount(m);
                ModuleRemoveOlder(m, dataRoot);
            }
            ModuleBusy = false; ModuleProgress = 0f;
            ModuleStatus = s_ModulesMounted.Count > 0 ? "add-ons: " + string.Join(", ", s_ModulesMounted.ConvertAll(x => x.Title + " v" + x.Version)) : "";
        }

        void ModuleNote(string n) { ModuleNotes.Add(n); Debug.Log("[Modules] " + n); }
        void Refuse(CubeModule m, string why)
        {
            string n = $"{Path.GetFileName(m.Source)} refused: {why}";
            ModuleNotes.Add(n); Debug.LogWarning("[Modules] " + n);
            if (m.Sku == CellAddonSku) s_AddonRefusal = why;   // (the ? page's ADD-ONS card shows it: AnatomyCubeAddonCard)
            ModuleNotify($"ADD-ON {AnatomyLibrary.Ascii(m.Title, 40)} not installed: {AnatomyLibrary.Ascii(why, 160)}", true);
        }

        /// <summary>Main thread, after a good unpack: the paths and films become the module's, and the UI is told.</summary>
        void ModuleMount(CubeModule m)
        {
            s_ModulesMounted.RemoveAll(previous => previous.Sku == m.Sku);
            // The former pilot archive and the combined transport pack can coexist
            // after an upgrade. Prefer the combined pack regardless of scan order.
            if (m.Sku == MolecularPilotSku) s_ModulesMounted.Insert(0, m);
            else s_ModulesMounted.Add(m);
            s_ModuleFiles.Clear();
            s_ModuleFilms.Clear();
            foreach (var mounted in s_ModulesMounted)
            {
                foreach (var file in mounted.Files) s_ModuleFiles[file.Path] = Path.Combine(mounted.Dir, file.Path);
                foreach (var id in mounted.Items) s_ModuleFilms.Add(id);
            }
            ModuleStamp++;
            if (m.Sku == CellAddonSku && m.Title.Length > 0) s_CellAddonTitle = m.Title;
            if (m.Sku == CellAddonSku) s_AddonRefusal = null;
            int films = 0; foreach (var id in m.Items) if (CellIsListed(id)) films++;
            Debug.Log($"[Modules] mounted {m.Sku} v{m.Version} ({m.Title}) from {m.Source}: {m.Files.Count} files, {m.Bytes / 1048576f:F1} MB in {m.Dir}"
                      + (m.Reused ? " (already unpacked from this file)" : ", every size and SHA-256 checked") + $"; {films} listed films unlocked");
            if (!IncludedFilmsBuild) ModuleNotify($"ADD-ON {m.Title} ready: {CellPlural(films, "film")} unlocked", false);
            CellModulesChanged();
        }

        /// <summary>The chooser, its tiles and the body map show the new state (called after a mount).</summary>
        void CellModulesChanged()
        {
            m_CellListVer++;
            CellMapModulesChanged();
        }

        // ---- worker thread: files only -----------------------------------------------------------------------------------

        static List<CubeModule> ModuleScan(List<string> folders, List<string> notes)
        {
            var all = new List<CubeModule>(); var seen = new HashSet<string>();
            foreach (var dir in folders)
            {
                string[] files;
                try
                {
                    if (File.Exists(dir)) files = new[] { dir };   // (0.2.62: the store's own path of the add-on's asset file, whatever its name)
                    else if (!Directory.Exists(dir)) continue;
                    else files = Directory.GetFiles(dir, "*.acm");
                }
                catch (Exception e) { notes.Add($"{dir}: not readable ({e.GetType().Name}); skipped"); continue; }   // (Download without a storage permission)
                Array.Sort(files, StringComparer.Ordinal);
                foreach (var f in files)
                {
                    string full; try { full = Path.GetFullPath(f); } catch (Exception) { full = f; }
                    if (!seen.Add(full)) continue;
                    try
                    {
                        var m = ModuleHeader(full); string skip = ModuleSkipReason(m);
                        if (skip != null) { notes.Add($"{Path.GetFileName(f)} skipped: {skip}"); continue; }
                        all.Add(m);
                    }
                    catch (Exception e) { notes.Add($"{Path.GetFileName(f)} refused: {e.Message}"); }
                }
            }
            // One per sku: the highest version (the first found of equal ones).
            var best = new Dictionary<string, CubeModule>();
            foreach (var m in all)
            {
                if (!best.TryGetValue(m.Sku, out var b)) { best[m.Sku] = m; continue; }
                var keep = m.Version > b.Version ? m : b; var drop = keep == m ? b : m; best[m.Sku] = keep;
                notes.Add($"{Path.GetFileName(drop.Source)} skipped: {drop.Sku} v{drop.Version}, the newer v{keep.Version} is in {Path.GetFileName(keep.Source)}");
            }
            return new List<CubeModule>(best.Values);
        }

        /// <summary>Why this app does not read a module whose module.json it could read (null = it does): the folder scan and
        /// ADD-ON FROM FILE say the same words.</summary>
        static string ModuleSkipReason(CubeModule m)
        {
            if (IncludedFilmsBuild && (!s_IapPacks.ContainsKey(m.Sku) || Path.GetFileName(m.Source) != IncludedFilmFile(m.Sku)))
                return "not one of the files included with this app";
            if (m.Sku != CellAddonSku && !IsLocalFilmModule(m.Sku)) return "unrecognized film add-on: " + m.Sku;
            if (AddonStoreMode && m.Sku == MolecularPilotSku) return "this add-on requires the local-file distribution of Anatomy Cube";
            if (m.Format != ModuleFormat) return $"module format {m.Format} is not known to this app (it reads format {ModuleFormat})";
            if (m.MinAppCode > CubeAppCode) return $"{m.Sku} v{m.Version} needs app version code {m.MinAppCode} or newer (this app is {CubeAppCode}): update the app";
            return null;
        }

        /// <summary>Reads a module file's ZIP directory and module.json; every file module.json lists must be a stored entry of
        /// the stated size, at a safe relative path.</summary>
        static CubeModule ModuleHeader(string file)
        {
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
            {
                var index = ZipIndex(fs);
                if (!index.TryGetValue("module.json", out var mj)) throw new Exception("not an add-on file (no module.json in it)");
                if (mj.Method != 0 || mj.Stored > 16L * 1048576) throw new Exception("module.json is compressed or too large");
                var bytes = new byte[mj.Stored]; fs.Position = mj.Offset; ReadFully(fs, bytes);
                object j;
                try { j = CellJson.Parse(Encoding.UTF8.GetString(bytes)); }
                catch (Exception e) { throw new Exception("module.json is damaged (" + e.Message + ")"); }
                var m = new CubeModule
                {
                    Source = file, Sku = CellJson.Str(CellJson.Get(j, "sku")), Title = AnatomyLibrary.Ascii(CellJson.Str(CellJson.Get(j, "title")), 60),
                    Version = (int)CellJson.Num(CellJson.Get(j, "version")), MinAppCode = (int)CellJson.Num(CellJson.Get(j, "minAppCode")),
                    Format = (int)CellJson.Num(CellJson.Get(j, "formatVersion")), SourceBytes = fs.Length, SourceTicks = File.GetLastWriteTimeUtc(file).Ticks
                };
                using (var sha = SHA256.Create()) m.HeaderSha = Hex(sha.ComputeHash(bytes));
                if (m.Format != ModuleFormat || m.MinAppCode > CubeAppCode) return m;   // (the caller says why it is skipped)
                if (m.Sku.Length == 0 || m.Sku.Length > 40 || !SafeName(m.Sku)) throw new Exception("module.json has no usable sku");
                if (m.Version < 1) throw new Exception("module.json has no version");
                if (m.Title.Length == 0) m.Title = m.Sku;
                foreach (var it in CellJson.Get(j, "items") as List<object> ?? new List<object>()) m.Items.Add(CellJson.Str(it));
                foreach (var fo in CellJson.Get(j, "files") as List<object> ?? new List<object>())
                {
                    var f = new ModuleFile { Path = CellJson.Str(CellJson.Get(fo, "path")), Bytes = (long)CellJson.Num(CellJson.Get(fo, "bytes")), Sha = CellJson.Str(CellJson.Get(fo, "sha256")).ToLowerInvariant() };
                    if (!SafePath(f.Path)) throw new Exception("module.json names an unsafe path: " + AnatomyLibrary.Ascii(f.Path, 80));
                    if (f.Sha.Length != 64) throw new Exception("module.json has no SHA-256 for " + f.Path);
                    if (!index.TryGetValue(f.Path, out var e)) throw new Exception("damaged: " + f.Path + " is listed but not in the file");
                    if (e.Method != 0) throw new Exception(f.Path + " is compressed in the file (add-on files are stored)");
                    if (e.Stored != f.Bytes) throw new Exception($"damaged: {f.Path} has {e.Stored} bytes, module.json says {f.Bytes}");
                    f.Offset = e.Offset; f.Stored = e.Stored; f.Method = e.Method;
                    m.Files.Add(f); m.Bytes += f.Bytes;
                }
                if (m.Files.Count == 0) throw new Exception("module.json lists no files");
                // Only the owning module can supply a listed film or mark it unlocked.
                // New groups have private shared paths; the original mechanisms pack keeps its legacy layout.
                var items = new HashSet<string>();
                foreach (string id in m.Items)
                    if ((CellModuleSku(id) != m.Sku && !(m.Sku == MolecularPilotSku && IsMolecularPilot(id))) || !items.Add(id) || !index.ContainsKey("cellular/" + id + "/film.json"))
                        throw new Exception("film does not belong to this module, is duplicated, or is missing: " + id);
                if (items.Count == 0) throw new Exception("module.json lists no films");
                var includesFilms = new HashSet<string>();
                var names = new HashSet<string>();
                foreach (var f in m.Files)
                {
                    if (!names.Add(f.Path)) throw new Exception("module.json repeats " + f.Path);
                    string[] parts = f.Path.Split('/');
                    if (parts.Length < 3 || parts[0] != "cellular") throw new Exception("unexpected film module path: " + f.Path);
                    if (parts[1] == "packs")
                    {
                        bool allowed = parts.Length >= 4 && (m.Sku == CellAddonSku
                            ? !IsLocalFilmModule(parts[2]) : parts[2] == m.Sku);
                        if (!allowed) throw new Exception("shared file belongs to another module: " + f.Path);
                    }
                    else if (!items.Contains(parts[1])) throw new Exception("file is outside this module's films: " + f.Path);
                    else if (parts.Length == 3 && parts[2] == "film.json") includesFilms.Add(parts[1]);
                }
                if (!includesFilms.SetEquals(items)) throw new Exception("module.json omits a film's manifest from its file list");
                return m;
            }
        }

        static bool SafeName(string s) { foreach (char c in s) if (!(char.IsLetterOrDigit(c) && c < 128 || c == '.' || c == '-' || c == '_')) return false; return s[0] != '.'; }
        static bool SafePath(string p)
        {
            if (string.IsNullOrEmpty(p) || p.Length > 300 || p[0] == '/' || p.IndexOf('\\') >= 0 || p.IndexOf(':') >= 0 || p.IndexOf('\0') >= 0) return false;
            foreach (var part in p.Split('/')) if (part.Length == 0 || part == "." || part == "..") return false;
            return p.StartsWith("cellular/", StringComparison.Ordinal) || p.StartsWith("voice/", StringComparison.Ordinal);   // (ADDONS.md 4: the folders a module may carry)
        }

        /// <summary>The marker's text: which file this folder was unpacked from (module.json's hash, the file's size and time).</summary>
        static string MarkerText(CubeModule m) => $"{m.Sku} v{m.Version} {m.HeaderSha} {m.SourceBytes} {m.SourceTicks}";
        static bool ModuleMarkerMatches(CubeModule m)
        {
            try { string p = Path.Combine(m.Dir, ModuleMarker); return File.Exists(p) && File.ReadAllText(p).Trim() == MarkerText(m); }
            catch (Exception) { return false; }
        }

        /// <summary>Unpacks into "<dir>.part", checking each file's size and SHA-256 as it is copied; the marker last; then the
        /// folder takes its real name. On any fault the part folder goes and the exception says what was wrong.</summary>
        static void ModuleUnpack(CubeModule m, Action<long> progress)
        {
            string part = m.Dir + ".part";
            try
            {
                if (Directory.Exists(part)) Directory.Delete(part, true);
                Directory.CreateDirectory(part);
                var buf = new byte[1 << 20]; long total = 0;
                using (var src = new FileStream(m.Source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
                using (var sha = SHA256.Create())
                {
                    if (src.Length != m.SourceBytes) throw new Exception("the file changed while it was read");
                    foreach (var f in m.Files)
                    {
                        string to = Path.Combine(part, f.Path);
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        sha.Initialize(); src.Position = f.Offset; long left = f.Stored, wrote = 0;
                        using (var dst = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                        {
                            while (left > 0)
                            {
                                int n = src.Read(buf, 0, (int)Math.Min(buf.Length, left));
                                if (n <= 0) throw new Exception($"damaged: the file ends inside {f.Path}");
                                sha.TransformBlock(buf, 0, n, null, 0); dst.Write(buf, 0, n);
                                left -= n; wrote += n; total += n; progress(total);
                            }
                        }
                        sha.TransformFinalBlock(buf, 0, 0);
                        if (wrote != f.Bytes || new FileInfo(to).Length != f.Bytes) throw new Exception($"damaged: {f.Path} unpacked to a different size");
                        if (Hex(sha.Hash) != f.Sha) throw new Exception($"damaged: {f.Path} does not match its SHA-256 (copy the add-on file again)");
                    }
                }
                File.WriteAllText(Path.Combine(part, ModuleMarker), MarkerText(m) + "\n");
                if (Directory.Exists(m.Dir)) Directory.Delete(m.Dir, true);   // (our own earlier unpack, from another file or unfinished)
                Directory.Move(part, m.Dir);
            }
            catch (Exception)
            {
                try { if (Directory.Exists(part)) Directory.Delete(part, true); } catch (Exception) { }
                throw;
            }
        }

        /// <summary>After a good mount: the unpacked folders of older versions of the same sku (and unfinished ones) go.</summary>
        static void ModuleRemoveOlder(CubeModule m, string root)
        {
            try
            {
                foreach (var d in Directory.GetDirectories(root, m.Sku + "-v*"))
                {
                    string n = Path.GetFileName(d), v = n.Substring(m.Sku.Length + 2); bool partDir = v.EndsWith(".part", StringComparison.Ordinal);
                    if (partDir) v = v.Substring(0, v.Length - 5);
                    if (!int.TryParse(v, out int ver) || (ver >= m.Version && !partDir) || (partDir && ver > m.Version)) continue;
                    Directory.Delete(d, true); Debug.Log("[Modules] removed the older unpacked " + n);
                }
            }
            catch (Exception e) { Debug.LogWarning("[Modules] older unpacked versions not removed: " + e.Message); }
        }

        /// <summary>Free bytes where the modules are unpacked; -1 when this platform does not say.</summary>
        static long FreeBytes(string path)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try { using (var st = new AndroidJavaObject("android.os.StatFs", path)) return st.Call<long>("getAvailableBytes"); }
            catch (Exception) { return -1; }
#else
            try
            {
                string full = Path.GetFullPath(path); DriveInfo best = null;
                foreach (var d in DriveInfo.GetDrives())
                    try { if (full.StartsWith(d.Name, StringComparison.Ordinal) && (best == null || d.Name.Length > best.Name.Length) && d.IsReady) best = d; }
                    catch (Exception) { }   // (a mount that cannot be asked)
                return best != null ? best.AvailableFreeSpace : -1;
            }
            catch (Exception) { return -1; }
#endif
        }

        static string Hex(byte[] h) { var sb = new StringBuilder(h.Length * 2); foreach (var b in h) sb.Append(b.ToString("x2")); return sb.ToString(); }
        static void ReadFully(Stream s, byte[] b) { int o = 0; while (o < b.Length) { int n = s.Read(b, o, b.Length - o); if (n <= 0) throw new Exception("damaged: the file ends early"); o += n; } }

        public struct ZipEntry { public long Offset, Stored; public int Method; }
        /// <summary>A ZIP's central directory (with ZIP64), each entry's data offset found from its local header. Only what a
        /// stored add-on file needs; anything it cannot read is a clear "damaged".</summary>
        public static Dictionary<string, ZipEntry> ZipIndex(FileStream fs)
        {
            long len = fs.Length; if (len < 22) throw new Exception("damaged: too short to be an add-on file");
            int tail = (int)Math.Min(len, 22 + 65535 + 20); var t = new byte[tail]; fs.Position = len - tail; ReadFully(fs, t);
            int e = -1; for (int i = tail - 22; i >= 0; i--) if (U32(t, i) == 0x06054b50) { e = i; break; }
            if (e < 0) throw new Exception("damaged: no ZIP directory (not an add-on file, or cut short)");
            long count = U16(t, e + 10), cdSize = U32(t, e + 12), cdOff = U32(t, e + 16);
            if (count == 0xFFFF || cdSize == 0xFFFFFFFF || cdOff == 0xFFFFFFFF)
            {
                if (e < 20 || U32(t, e - 20) != 0x07064b50) throw new Exception("damaged: ZIP64 locator missing");
                long z = (long)U64(t, e - 20 + 8); var zb = new byte[56]; fs.Position = z; ReadFully(fs, zb);
                if (U32(zb, 0) != 0x06064b50) throw new Exception("damaged: ZIP64 directory missing");
                count = (long)U64(zb, 32); cdSize = (long)U64(zb, 40); cdOff = (long)U64(zb, 48);
            }
            if (cdOff < 0 || cdSize < 0 || cdOff + cdSize > len || cdSize > 64L * 1048576) throw new Exception("damaged: ZIP directory out of range");
            var cd = new byte[cdSize]; fs.Position = cdOff; ReadFully(fs, cd);
            var r = new Dictionary<string, ZipEntry>(); int p = 0; var lh = new byte[30];
            for (long k = 0; k < count; k++)
            {
                if (p + 46 > cd.Length || U32(cd, p) != 0x02014b50) throw new Exception("damaged: ZIP directory entry " + k);
                int method = U16(cd, p + 10), nl = U16(cd, p + 28), xl = U16(cd, p + 30), cl = U16(cd, p + 32);
                long csize = U32(cd, p + 20), usize = U32(cd, p + 24), off = U32(cd, p + 42);
                if (p + 46 + nl + xl > cd.Length) throw new Exception("damaged: ZIP directory entry " + k);
                string name = Encoding.UTF8.GetString(cd, p + 46, nl);
                for (int x = p + 46 + nl, xe = x + xl; x + 4 <= xe;)
                {
                    int id = U16(cd, x), sz = U16(cd, x + 2), q = x + 4;
                    if (id == 1)
                    {
                        if (usize == 0xFFFFFFFF && q + 8 <= x + 4 + sz) { usize = (long)U64(cd, q); q += 8; }
                        if (csize == 0xFFFFFFFF && q + 8 <= x + 4 + sz) { csize = (long)U64(cd, q); q += 8; }
                        if (off == 0xFFFFFFFF && q + 8 <= x + 4 + sz) { off = (long)U64(cd, q); }
                    }
                    x += 4 + sz;
                }
                if (off < 0 || off + 30 > len) throw new Exception("damaged: " + name + " out of range");
                fs.Position = off; ReadFully(fs, lh);
                if (U32(lh, 0) != 0x04034b50) throw new Exception("damaged: " + name + " has no local header");
                long data = off + 30 + U16(lh, 26) + U16(lh, 28);
                if (data + csize > len) throw new Exception("damaged: " + name + " runs past the end of the file");
                if (method == 0 && csize != usize) throw new Exception("damaged: " + name + " has two sizes");
                r[name] = new ZipEntry { Offset = data, Stored = csize, Method = method };
                p += 46 + nl + xl + cl;
            }
            return r;
        }
        static int U16(byte[] b, int i) => b[i] | b[i + 1] << 8;
        static long U32(byte[] b, int i) => (uint)(b[i] | b[i + 1] << 8 | b[i + 2] << 16 | b[i + 3] << 24);
        static ulong U64(byte[] b, int i) => (ulong)U32(b, i) | (ulong)U32(b, i + 4) << 32;
    }
}
