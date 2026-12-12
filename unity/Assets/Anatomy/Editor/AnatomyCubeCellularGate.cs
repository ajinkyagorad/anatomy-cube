using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Anatomy.EditorTools
{
    /// <summary>
    /// CELLULAR (0.3.0): the build gate of DESIGN.md 0.6 - "the size audit is mandatory before every build; any FAIL blocks a
    /// release". Builds the Krebs film from the staged StreamingAssets exactly as the app does, measures every key model and
    /// refuses the build when one is off (ServerBuild.BuildCubeAndroid calls Check). Also keeps the two instanced materials
    /// in Resources, so the player build keeps the GPU-instancing variants of the Cellular shaders.
    ///   cellular_unity.sh method Anatomy.EditorTools.AnatomyCubeCellularGate.Run
    /// </summary>
    public static class AnatomyCubeCellularGate
    {
        static string DataDir => Path.Combine(Application.streamingAssetsPath, "anatomy-cube", "cellular", "krebs");

        public static bool Check(out string report)
        {
            var sb = new StringBuilder(); int fails = 0;
            try
            {
                if (!Directory.Exists(DataDir)) { report = "StreamingAssets/anatomy-cube/cellular/krebs is not staged (tools/cellular_data.sh)"; return false; }
                var film = CellularFilm.Build(f => File.ReadAllBytes(Path.Combine(DataDir, f)));
                foreach (var r in film.SizeAudit())
                {
                    if (!r.Ok) fails++;
                    string line = $"{(r.Warn ? "NOTE" : r.Ok ? "OK" : "FAIL")}\t{r.What}\t{r.Measured}\t{r.Reference}\t{r.Source}";
                    sb.AppendLine(line); Debug.Log("[CellularAudit] " + line.Replace('\t', ' '));
                }
                foreach (string k in new[] { "cs", "aco", "idh", "ogdh", "scs", "sdh", "fh", "mdh", "c1", "c3", "c4", "atpase-stator", "atpase-rotor" })
                    if (!File.Exists(Path.Combine(DataDir, "atoms", k + ".bin"))) { fails++; sb.AppendLine("FAIL\tatoms/" + k + ".bin missing"); }
                foreach (string tag in new[] { "075", "100", "125", "150", "200", "300", "400" })
                    if (!File.Exists(Path.Combine(DataDir, "voice", "narration-x" + tag + ".ogg"))) { fails++; sb.AppendLine("FAIL\tvoice/narration-x" + tag + ".ogg missing"); }
                foreach (var p in film.Pictures.Values)
                    if (!File.Exists(Path.Combine(DataDir, "img", p.Key + ".jpg"))) { fails++; sb.AppendLine("FAIL\timg/" + p.Key + ".jpg missing"); }
                if (Resources.Load<Material>("AnatomyCellularInstanced") == null || Resources.Load<Material>("AnatomyCellularAtomsInstanced") == null) { fails++; sb.AppendLine("FAIL\tinstanced materials missing (run AnatomyCubeCellularGate.EnsureMaterials)"); }
            }
            catch (Exception e) { fails++; sb.AppendLine("FAIL\t" + e.GetType().Name + ": " + e.Message); Debug.LogException(e); }
            sb.AppendLine($"RESULT\t{(fails == 0 ? "PASS" : "FAIL")}\t{fails} failing");
            report = sb.ToString();
            try { Directory.CreateDirectory(Path.Combine(Application.dataPath, "..", "Logs")); File.WriteAllText(Path.Combine(Application.dataPath, "..", "Logs", "cellular-size-audit.tsv"), report); } catch (Exception) { }
            Debug.Log($"[CellularAudit] {(fails == 0 ? "PASS" : "FAIL")}: {fails} failing");
            return fails == 0;
        }

        /// <summary>The materials that keep the instancing variants in a build ("Strip unused" drops them for shaders that only
        /// code refers to). Idempotent.</summary>
        [MenuItem("Anatomy/Cellular: instanced materials")]
        public static void EnsureMaterials()
        {
            foreach (var (shader, file) in new[] { ("Anatomy/Cellular", "AnatomyCellularInstanced"), ("Anatomy/CellularAtoms", "AnatomyCellularAtomsInstanced") })
            {
                string path = "Assets/Anatomy/Resources/" + file + ".mat";
                var sh = Shader.Find(shader);
                if (sh == null) { Debug.LogError("[CellularAudit] shader not found: " + shader); continue; }
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null) { m = new Material(sh) { name = file, enableInstancing = true }; AssetDatabase.CreateAsset(m, path); Debug.Log("[CellularAudit] created " + path); }
                else if (m.shader != sh || !m.enableInstancing) { m.shader = sh; m.enableInstancing = true; EditorUtility.SetDirty(m); }
            }
            AssetDatabase.SaveAssets();
        }

        /// <summary>Headless: make the materials, run the gate, exit 0 (pass) or 8 (fail).</summary>
        public static void Run()
        {
            EnsureMaterials();
            bool ok = Check(out _);
            EditorApplication.Exit(ok ? 0 : 8);
        }
    }
}
