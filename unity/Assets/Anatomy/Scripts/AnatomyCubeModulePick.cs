using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// ADD-ON FROM FILE (0.2.61, owner 25 Nov 2026: "I download the add-on with the Quest's browser and cannot use USB").
    /// The browser puts the file in /sdcard/Download, which this app cannot read without a storage permission, and the store
    /// app asks for none. So the user picks the file with Android's own file picker (Storage Access Framework,
    /// ACTION_OPEN_DOCUMENT, any type, openable: Plugins/Android/AnatomyCubeFilePicker.java), which lets the app read that one
    /// document, and the app copies it into its own add-on folder and mounts it with the loader that is already there:
    ///  1. the picker returns a content:// Uri, its display name and size (OpenableColumns); cancelled = nothing happens;
    ///  2. free space: the file and its unpacked copy (about twice its size) must fit, else it says so and copies nothing;
    ///  3. the stream is copied on a worker thread (Java on the headset; a C# thread for the editor's -cubeModulePick &lt;file&gt;)
    ///     into &lt;persistentDataPath&gt;/AnatomyCubeModules/&lt;display name&gt;.acm.part, with "copying N %" on the hand menu
    ///     and the body map;
    ///  4. its module.json is read and judged exactly as the folder scan judges a file (not an add-on file, damaged, unknown
    ///     format, needs a newer app); refused = the part file goes and the reason is shown;
    ///  5. the part file takes its real name and the loader's own scan + mount runs on that folder (ModulesRun: every size and
    ///     SHA-256 checked while it unpacks); the films unlock at once and the loader's "ready" notice shows;
    ///  6. a file the mount refuses (damaged inside) is removed again: nothing is left behind in the folder.
    /// The folder scan at start (the app's folder, Meta's obb folder, Download/AnatomyCubeModules) is unchanged.
    /// No network, no permission.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        /// <summary>The picker is open, or a picked file is being copied, checked or mounted.</summary>
        public static bool ModulePicking { get; private set; }
        static bool s_ModuleCopying;
        /// <summary>A picked file has been copied in full and is now being checked or mounted (the ADD-ONS card's state).</summary>
        static bool s_ModulePickCopied;
        /// <summary>What the last pick came to, in words ("" before the first); the self-test reads it.</summary>
        public static string ModulePickLast { get; private set; } = "";
        /// <summary>The self-test's scratch folder for picked files (else -cubeModulePickDir, else the app's add-on folder) and,
        /// in the editor, the file the ADD-ON FROM FILE button "picks" (else -cubeModulePick).</summary>
        internal static string s_ModulePickDir, s_ModulePickFile;
        /// <summary>The self-test's stand-in for the free space (-1 = ask the platform).</summary>
        internal static long s_ModuleFreeTest = -1;
        static string ModulePickDir() => s_ModulePickDir ?? Arg("-cubeModulePickDir") ?? Path.Combine(Application.persistentDataPath, "AnatomyCubeModules");

        string m_ModuleNotice = ""; float m_ModuleNoticeUntil;
        int m_ModuleNoticeNumber;
        bool m_ModuleNoticeWarn;
        string m_ModuleNoticeSku;
        /// <summary>Notify, and keep the words for the CELLULAR page's status line and the body map's hint strip (the cube's
        /// own label is hidden there).</summary>
        void ModuleNotify(string text, bool warn, string sku = null)
        {
            m_ModuleNoticeNumber++;
            m_ModuleNoticeWarn = warn;
            m_ModuleNoticeSku = sku;
            Notify(text, warn);
            m_ModuleNotice = warn ? $"<color=#FFC34D>{text}</color>" : text;
            m_ModuleNoticeUntil = Time.unscaledTime + (warn ? 10f : 6f);
        }
        /// <summary>What the add-on code has to say now: its progress while busy, else its last notice for a few seconds; null = nothing.</summary>
        string ModuleLine()
        {
            if (ModuleBusy && ModuleStatus.Length > 0) return ModuleStatus;
            if (ModulePicking) return "INSTALL ADD-ON: choose the add-on file (.acm) in the file picker ...";
            if (IapDownloading) return $"ADD-ON {ModuleTitleForSku(s_IapActive?.Sku)}: downloading {IapPercent()} % ...";
            if (IapCheckingOut) return "ADD-ON: the Meta store's checkout is open ...";
            return Time.unscaledTime < m_ModuleNoticeUntil && m_ModuleNotice.Length > 0 ? m_ModuleNotice : null;
        }
        /// <summary>The ADD-ON FROM FILE button is offered: some listed film is locked (or a pick is running).</summary>
        bool ModulePickOffered => !IncludedFilmsBuild && (ModulePicking || IapBusy || IapDownloading || (s_ApkFilmsRead && CellLockedCount() > 0));

        const string ModulePickTip = "INSTALL ADD-ON: choose the add-on file (.acm) you downloaded with the headset's browser; Android's file picker opens "
                                   + "(look in Download). The file is copied into the app, checked and opened: the greyed films unlock, no restart.";

        /// <summary>The ADD-ON FROM FILE button (CELLULAR page, body map): opens the system file picker; in the editor, the
        /// file after -cubeModulePick goes the same way (there is no picker here).</summary>
        public void ModulePickStart()
        {
            if (AddonStoreMode) { ModuleNotify("ADD-ON from a file is available in the private distribution: this one gets the add-on from the Meta store", true); Debug.LogWarning("[Modules] ADD-ON FROM FILE refused: a store build (AddonStoreMode)"); return; }
            if (ModulePicking || ModuleBusy) { ModuleNotify(ModuleBusy ? ModuleStatus : "INSTALL ADD-ON: the file picker is already open", false); return; }
#if UNITY_ANDROID && !UNITY_EDITOR
            StartCoroutine(ModulePickAndroid());
#else
            string f = s_ModulePickFile ?? Arg("-cubeModulePick");
            if (!string.IsNullOrEmpty(f)) StartCoroutine(ModulePickFile(f));
            else ModuleNotify("INSTALL ADD-ON: the system file picker opens on the headset (here: start the editor with -cubeModulePick <file>)", false);
#endif
        }

        /// <summary>How a picked file's bytes reach the part file: started with its path (null = started, else why not), then
        /// polled from the main thread: 1 copying, 2 done, 4 failed; bytes so far; the error.</summary>
        sealed class PickCopy { public Func<string, string> Start; public Func<int> State; public Func<long> Copied; public Func<string> Error; }

#if UNITY_ANDROID && !UNITY_EDITOR
        const string PickerClass = "com.triton.anatomycube.AnatomyCubeFilePicker";
        IEnumerator ModulePickAndroid()
        {
            ModulePicking = true; AndroidJavaClass jc = null; bool started = false; string err = null;
            try
            {
                jc = new AndroidJavaClass(PickerClass);
                using (var up = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var act = up.GetStatic<AndroidJavaObject>("currentActivity"))
                    started = jc.CallStatic<bool>("pick", act);
            }
            catch (Exception e) { err = e.Message; }
            if (!started)
            {
                ModulePicking = false; jc?.Dispose();
                s_AddonRefusal = "the file picker did not open" + (err != null ? " (" + AnatomyLibrary.Ascii(err, 120) + ")" : "");
                ModuleNotify("INSTALL ADD-ON: " + s_AddonRefusal, true);
                yield break;
            }
            Debug.Log("[Modules] ADD-ON FROM FILE: system file picker opened (ACTION_OPEN_DOCUMENT)");
            int st; float next = 0f;
            while (true)
            {
                if (Time.unscaledTime >= next) { st = jc.CallStatic<int>("state"); if (st != 1) break; next = Time.unscaledTime + 0.1f; }
                yield return null;
            }
            if (st == 3) { jc.CallStatic("reset"); jc.Dispose(); ModulePicking = false; ModulePickLast = "cancelled"; ModuleNotify("No add-on selected.", false, CellModuleSku(m_AddonPromptFilm)); Debug.Log("[Modules] ADD-ON FROM FILE: picker cancelled, nothing done"); yield break; }
            if (st != 2)
            {
                string why = jc.CallStatic<string>("error"); jc.CallStatic("reset"); jc.Dispose(); ModulePicking = false; ModulePickLast = "picker failed: " + why;
                s_AddonRefusal = "the file picker failed: " + AnatomyLibrary.Ascii(why, 160);
                ModuleNotify("INSTALL ADD-ON: " + AnatomyLibrary.Ascii(why, 160), true);
                yield break;
            }
            string uri = jc.CallStatic<string>("uri"), name = jc.CallStatic<string>("name"); long size = jc.CallStatic<long>("size");
            jc.CallStatic("reset");
            Debug.Log($"[Modules] ADD-ON FROM FILE: picked '{name}' ({(size >= 0 ? size + " bytes" : "size unknown")}) {uri}");
            var copy = new PickCopy
            {
                Start = part => jc.CallStatic<bool>("copy", uri, part) ? null : "the copy did not start",
                State = () => jc.CallStatic<int>("copyState"), Copied = () => jc.CallStatic<long>("copied"), Error = () => jc.CallStatic<string>("copyError")
            };
            yield return ModuleInstallPicked(name, size, copy);
            jc.CallStatic("reset"); jc.Dispose();
        }
#endif

        /// <summary>A file on disk through the same copy, check and mount as a picked document (the editor's -cubeModulePick
        /// and the self-test; the headset uses the picker).</summary>
        IEnumerator ModulePickFile(string path)
        {
            ModulePicking = true;
            long size = -1; try { if (File.Exists(path)) using (var fs = File.OpenRead(path)) size = fs.Length; } catch (Exception) { }   // (a link: its target's size)
            if (size < 0) { ModulePicking = false; ModulePickLast = "not found"; ModuleNotify("INSTALL ADD-ON: " + AnatomyLibrary.Ascii(Path.GetFileName(path), 80) + " not found", true); yield break; }
            Debug.Log($"[Modules] ADD-ON FROM FILE: picked {path} ({size} bytes) (-cubeModulePick / self-test: no picker here)");
            int state = 0; long copied = 0; string err = null;
            var copy = new PickCopy
            {
                Start = part =>
                {
                    Interlocked.Exchange(ref state, 1);
                    new Thread(() =>
                    {
                        try
                        {
                            var buf = new byte[1 << 20]; long total = 0;
                            using (var src = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
                            using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                            {
                                for (int n; (n = src.Read(buf, 0, buf.Length)) > 0;) { dst.Write(buf, 0, n); total += n; Interlocked.Exchange(ref copied, total); }
                                dst.Flush(true);
                            }
                            Interlocked.Exchange(ref state, 2);
                        }
                        catch (Exception e) { err = e.Message; Interlocked.Exchange(ref state, 4); }
                    }) { IsBackground = true, Name = "AnatomyCube add-on copy" }.Start();
                    return null;
                },
                State = () => Volatile.Read(ref state), Copied = () => Interlocked.Read(ref copied), Error = () => err
            };
            yield return ModuleInstallPicked(Path.GetFileName(path), size, copy);
        }

        /// <summary>A file name of ours for a picked document: its display name, plain characters, ending in .acm.</summary>
        static string ModulePickName(string display)
        {
            string n = (display ?? "").Replace('\\', '/'); int k = n.LastIndexOf('/'); if (k >= 0) n = n.Substring(k + 1);
            var sb = new System.Text.StringBuilder();
            foreach (char c in n) sb.Append(c < 128 && (char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_') ? c : '_');
            n = sb.ToString().TrimStart('.');
            if (n.EndsWith(".acm", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
            if (n.Length > 100) n = n.Substring(0, 100);
            if (n.Length == 0) n = "addon";
            return n + ".acm";
        }

        static void DeleteQuiet(string f) { try { if (File.Exists(f)) File.Delete(f); } catch (Exception e) { Debug.LogWarning("[Modules] " + f + " not removed: " + e.Message); } }

        /// <summary>Steps 2-6 above, for a picked document of the given display name and size (-1 = unknown).</summary>
        IEnumerator ModuleInstallPicked(string display, long size, PickCopy copy)
        {
            ModulePicking = true; s_ModulePickCopied = false;
            while (ModuleBusy) yield return null;   // (the start-up scan, or an unpack, finishes first)
            string dir = ModulePickDir(), name = ModulePickName(display);
            string part = Path.Combine(dir, "incoming-" + Guid.NewGuid().ToString("N") + ".part");
            void Fail(string why)
            {
                ModuleNote($"{name} (picked) refused: {why}");
                ModuleNotify($"ADD-ON file {AnatomyLibrary.Ascii(name, 60)} not installed: {AnatomyLibrary.Ascii(why, 160)}", true);
                ModulePickLast = "refused: " + why; ModulePicking = false; s_AddonRefusal = why;   // (the ? page's ADD-ONS card shows it: AnatomyCubeAddonCard)
            }
            try { Directory.CreateDirectory(dir); }
            catch (Exception e) { Fail("the app's add-on folder cannot be made (" + e.Message + ")"); yield break; }
            // 2. Free space: the copy and, after it, the unpacked files (the same storage on the headset).
            if (size > 0)
            {
                long free = s_ModuleFreeTest >= 0 ? s_ModuleFreeTest : FreeBytes(dir), need = 2 * size + 64L * 1048576;
                if (free >= 0 && free < need) { Fail($"not enough free space: the file and its unpacked copy need {need / 1048576} MB, {free / 1048576} MB are free. Free some space and try again"); yield break; }
                if (free < 0) Debug.Log("[Modules] free space unknown here: copying without the check");
            }
            else Debug.Log("[Modules] the picked file's size is unknown: copying without the free-space check (the unpack checks again)");
            // 3. The copy, to the part file.
            DeleteQuiet(part);
            string startErr = copy.Start(part);
            if (startErr != null) { DeleteQuiet(part); Fail(startErr); yield break; }
            ModuleBusy = true; s_ModuleCopying = true; ModuleProgress = 0f; float nextNote = 0f;
            int st;
            while ((st = copy.State()) == 1)
            {
                long got = copy.Copied();
                ModuleProgress = size > 0 ? Mathf.Clamp01(got / (float)size) : 0f;
                ModuleStatus = size > 0 ? $"INSTALL ADD-ON: copying {name} {Mathf.RoundToInt(ModuleProgress * 100f)} % ({got / 1048576} of {size / 1048576} MB) ..."
                                        : $"INSTALL ADD-ON: copying {name} ({got / 1048576} MB) ...";
                if (Time.unscaledTime >= nextNote) { Notify(ModuleStatus, false); nextNote = Time.unscaledTime + 1f; }
                yield return null;
            }
            long bytes = copy.Copied();
            ModuleBusy = false; s_ModuleCopying = false; ModuleProgress = 0f; ModuleStatus = "";
            if (st != 2) { DeleteQuiet(part); Fail("the file could not be copied (" + (copy.Error() ?? "unknown error") + ")"); yield break; }
            long onDisk = -1; try { onDisk = new FileInfo(part).Length; } catch (Exception) { }
            if (onDisk != bytes || (size > 0 && onDisk != size)) { DeleteQuiet(part); Fail($"the copy is incomplete ({onDisk} of {(size > 0 ? size : bytes)} bytes)"); yield break; }
            Debug.Log($"[Modules] ADD-ON FROM FILE: copied {bytes} bytes to {part}");
            s_ModulePickCopied = true;
            // 4. Its module.json, judged as the folder scan judges a file.
            CubeModule head = null; string bad = null; bool done = false;
            new Thread(() =>
            {
                try { head = ModuleHeader(part); bad = ModuleSkipReason(head); }
                catch (Exception e) { bad = e.Message; }
                done = true;
            }) { IsBackground = true, Name = "AnatomyCube add-on check" }.Start();
            while (!done) yield return null;
            if (bad != null) { DeleteQuiet(part); Fail(bad); yield break; }
            var have = s_ModulesMounted.Find(x => x.Sku == head.Sku && x.Version >= head.Version);
            if (have != null)
            {
                DeleteQuiet(part); ModulePicking = false; ModulePickLast = "already installed";
                ModuleNotify($"ADD-ON {have.Title} v{have.Version} is already installed: nothing changed", false);
                yield break;
            }
            // The archive name belongs to its verified manifest. Never replace another install by its browser display name.
            string stem = head.Sku + "-v" + head.Version;
            string dest = Path.Combine(dir, stem + ".acm");
            if (File.Exists(dest)) dest = Path.Combine(dir, stem + "-" + Guid.NewGuid().ToString("N") + ".acm");
            try { File.Move(part, dest); }
            catch (Exception e) { DeleteQuiet(part); Fail("the copy could not be renamed (" + e.Message + ")"); yield break; }
            yield return ModulesRun(new List<string> { dest }, ModulesData());
            // 6. Not mounted from it (refused while unpacking): it goes again.
            string full = dest; try { full = Path.GetFullPath(dest); } catch (Exception) { }
            bool mounted = s_ModulesMounted.Exists(x => x.Source == full);
            if (!mounted)
            {
                DeleteQuiet(dest);
                bool other = s_ModulesMounted.Exists(x => x.Sku == head.Sku && x.Version >= head.Version);
                ModulePickLast = other ? "mounted from another file of the same version" : "refused: " + (ModuleNotes.Count > 0 ? ModuleNotes[ModuleNotes.Count - 1] : "not mounted");
                Debug.Log("[Modules] ADD-ON FROM FILE: " + name + " not mounted (" + ModulePickLast + "); the copy is removed");
            }
            else { ModulePickLast = "mounted"; Debug.Log($"[Modules] ADD-ON FROM FILE: {name} mounted ({head.Sku} v{head.Version}); kept in {dir}"); }
            ModulePicking = false;
            if (mounted) ModuleNotify("Installed " + head.Title + ". Its films are available now.", false);
            else ModuleNotify(ModulePickLast, true);
        }

        /// <summary>The self-test: back to no module mounted (the unpacked folders stay), so a pick can mount again.</summary>
        internal void ModulesUnmountForTest()
        {
            s_ModuleFiles.Clear(); s_ModuleFilms.Clear(); s_ModulesMounted.Clear(); ModuleStamp++;
            CellModulesChanged();
        }
    }
}
