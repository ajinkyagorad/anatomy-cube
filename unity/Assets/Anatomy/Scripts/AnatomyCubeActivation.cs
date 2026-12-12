using System;
using System.IO;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Round 3: the inbox is read only while AI ANSWERS is on (off by default), and an answer is
    /// an anatomy-sequence/1 script (DataPipeline/cube/phenomena/SCHEMA.md, capabilities.json).
    /// A sequence may bring its own narration: "voice": "&lt;folder in the inbox&gt;" holding
    /// &lt;k&gt;.ogg (and x050 ... x250/&lt;k&gt;.ogg, durations.json); without it the sentences are
    /// spoken by the headset's own speech engine, or shown as captions only. Anything the app
    /// cannot honour (a structure the atlas does not have, an unknown effect) is skipped, said
    /// in the side caption, and listed in result.json - never an error that stops the sequence.
    ///
    /// The standard activation API (design: Docs/ANATOMY-CUBE-AI-ACTIVATION.md). Anything that
    /// can write a file can drive the body: an AI that knows the structure names answers
    /// "show me what happens when..." with an anatomy-activation/1 script - the same format
    /// as the shipped demos - and drops it into the app's inbox:
    ///
    ///   adb push q.json /sdcard/Android/data/com.triton.zanatomyxr.cube/files/inbox/
    ///
    /// A script with steps runs as a demo. A command object controls the viewer instead:
    ///   {"schema":"anatomy-activation/1","command":"stop"}
    ///   {"schema":"anatomy-activation/1","command":"spotlight","match":["Femur.r"]}
    ///   {"schema":"anatomy-activation/1","command":"style","value":"X-RAY"}   (also tissue, shape, view)
    /// The outcome (structures matched, names that matched nothing) is written to
    /// inbox/result.json so the caller can correct itself. No network, no account: the app
    /// never talks to an AI; whatever produces the file pays for it.
    /// </summary>
    public sealed class AnatomyCubeActivation
    {
        [Serializable] sealed class CommandDto { public string schema; public string command; public string value; public string[] match; }

        readonly AnatomyCubeSection m_Cube;
        readonly string m_Inbox;
        float m_Clock;
        public string LastResult { get; private set; } = "";
        public string[] LastMissing = new string[0], LastWarnings = new string[0];

        public AnatomyCubeActivation(AnatomyCubeSection cube)
        {
            m_Cube = cube;
            try { m_Inbox = Path.Combine(Application.persistentDataPath, "inbox"); Directory.CreateDirectory(m_Inbox); }
            catch (Exception e) { m_Inbox = null; Debug.LogWarning("[CubeActivation] no inbox: " + e.Message); }
        }

        public bool Forced;   // the self-test reads the inbox with AI ANSWERS off

        public void Poll(float dt)
        {
            if (m_Inbox == null || !m_Cube.Ready || (!m_Cube.AiEnabled && !Forced)) return;
            m_Clock += dt;
            if (m_Clock < 1f) return;
            m_Clock = 0f;
            try
            {
                foreach (var f in Directory.GetFiles(m_Inbox, "*.json"))
                {
                    string fn = Path.GetFileName(f);
                    if (fn == "result.json" || fn == "status.json") continue;   // ours, and the harness's progress (ASK AI tab)
                    string json = File.ReadAllText(f);
                    string done = Path.Combine(m_Inbox, "done"); Directory.CreateDirectory(done);
                    File.Move(f, Path.Combine(done, DateTime.UtcNow.ToString("yyyyMMddTHHmmss") + "-" + Path.GetFileName(f)));
                    bool ok = Run(json, out string message, m_Inbox);
                    File.WriteAllText(Path.Combine(m_Inbox, "result.json"),
                        JsonUtility.ToJson(new ResultDto { ok = ok, file = Path.GetFileName(f), message = message, missing = LastMissing, warnings = LastWarnings }, true));
                    break;   // one per second is plenty, and keeps a burst from stalling a frame
                }
            }
            catch (Exception e) { Debug.LogWarning("[CubeActivation] " + e.Message); }
        }

        [Serializable] sealed class ResultDto { public bool ok; public string file; public string message; public string[] missing; public string[] warnings; }

        /// <summary>Run a script or a command. Also the entry point for an in-app caller.</summary>
        public bool Run(string json, out string message) => Run(json, out message, null);

        public bool Run(string json, out string message, string folder)
        {
            CommandDto cmd = null;
            try { cmd = JsonUtility.FromJson<CommandDto>(json); } catch { }
            if (cmd != null && !string.IsNullOrEmpty(cmd.command))
            {
                bool ok = Command(cmd, out message);
                Debug.Log($"[CubeActivation] command {cmd.command}: {message}");
                return ok;
            }
            var sc = AnatomyCubeStory.Parse(json, out string err);
            if (sc == null) { message = err; Debug.LogWarning("[CubeActivation] rejected: " + err); return false; }
            sc.FromAi = true;
            var warnings = new System.Collections.Generic.List<string>(AnatomyCubeStory.s_ParseWarnings);
            if (sc.VoiceBase != null && folder != null)
            {
                string dir = Path.GetFullPath(Path.Combine(folder, sc.VoiceBase));
                // Only inside the inbox: a sequence cannot point the player at other files.
                if (dir.StartsWith(Path.GetFullPath(folder), StringComparison.Ordinal) && Directory.Exists(dir)) sc.VoiceBase = "file://" + dir;
                else { sc.VoiceBase = null; warnings.Add("voice folder not found in the inbox: on-device speech or captions are used"); }
            }
            else sc.VoiceBase = null;
            bool run = m_Cube.RunScenario(sc);
            var story = m_Cube.Story;
            message = run ? $"running '{sc.Name}': {story.Ids.Count} structures, {story.StepCount} steps" + (story.Missing.Count > 0 ? "; not in this atlas (skipped): " + string.Join(" | ", story.Missing) : "")
                          : "not ready";
            LastMissing = run ? story.Missing.ToArray() : new string[0]; LastWarnings = warnings.ToArray();
            LastResult = message;
            if (run) m_Cube.AiAnswerArrived(sc.Name);
            Debug.Log("[CubeActivation] " + message);
            return run;
        }

        bool Command(CommandDto c, out string message)
        {
            string v = (c.value ?? "").ToUpperInvariant();
            switch (c.command.ToLowerInvariant())
            {
                case "stop": m_Cube.StopStory(); message = "stopped"; return true;
                case "spotlight":
                {
                    int id = c.match != null && c.match.Length > 0 ? m_Cube.FindStructure(c.match[0]) : 0;
                    m_Cube.SetSpot(id); message = id > 0 ? "spotlight " + m_Cube.StructureName(id) : "no structure named " + (c.match?.Length > 0 ? c.match[0] : "?");
                    return id > 0;
                }
                case "style": return Pick(AnatomyCubeSection.StyleNames, v, m_Cube.SetStyle, out message);
                case "colour": case "color": return Pick(AnatomyCubeSection.SegmentNames, v, m_Cube.SetSegment, out message);
                case "shape": return Pick(AnatomyCubeSection.ShapeNames, v, i => m_Cube.SetShape((AnatomyCubeSection.Shape)i), out message);
                case "view":
                    if (v == "FULL-LOD") { m_Cube.SetView(3); message = "FULL LOD (internal)"; return true; }
                    return Pick(AnatomyCubeSection.ViewNames, v, m_Cube.SetView, out message);
                case "remote": m_Cube.SetRemote(v != "OFF" && v != "LOCAL"); message = m_Cube.Remote ? "remote view" : "local view"; return true;
                case "sides": m_Cube.SetSideMode(v != "OFF"); message = "sides " + (m_Cube.SideMode ? "on" : "off"); return true;
                case "glass-bones": m_Cube.SetGlassBones(v != "OFF"); message = "glass bones " + (m_Cube.GlassBones ? "on" : "off"); return true;
                case "tissue":
                    for (int i = 0; i < AnatomyCubeSection.Lenses.Length; i++)
                        if (AnatomyCubeSection.Lenses[i].Name.StartsWith(v, StringComparison.Ordinal)) { m_Cube.SetLens(i); message = "tissue " + AnatomyCubeSection.Lenses[i].Name; return true; }
                    message = "unknown tissue " + v; return false;
            }
            message = "unknown command " + c.command; return false;
        }

        static bool Pick(string[] names, string v, Action<int> set, out string message)
        {
            for (int i = 0; i < names.Length; i++)
                if (names[i].StartsWith(v, StringComparison.Ordinal) && v.Length > 0) { set(i); message = names[i]; return true; }
            message = "unknown value " + v + " (one of " + string.Join(", ", names) + ")"; return false;
        }
    }
}
