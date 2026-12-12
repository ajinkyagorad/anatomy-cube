using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Anatomy
{
    /// <summary>
    /// ASK AI talks to Claude directly from the headset (round 4, owner: "there would be no Python and
    /// ADB ... it should just directly send a request to AI with the context and give the response").
    ///
    /// - The user connects once with a Claude API key (console.anthropic.com): PASTE KEY reads it
    ///   from the clipboard (copy it in the Quest browser), or TYPE KEY. A Claude.ai subscription
    ///   login cannot be used: Anthropic offers no sign-in for third-party apps, only API keys.
    ///   The key is kept in this app's private storage on the headset and sent only to Anthropic.
    /// - The request is the harness's, unchanged: the same system prompt (skill file, capability
    ///   manifest, a reference sequence: StreamingAssets/anatomy-cube/ai-prompt.txt, written by
    ///   build_manifest.py), the same local retrieval of ~140 candidate structure names, what the
    ///   learner is looking at, and structured output against the anatomy-sequence/1 JSON Schema,
    ///   so the answer can only be a playable sequence. One repair round if it does not parse.
    /// - Raw HTTPS (UnityWebRequest): the official C# SDK needs a newer .NET than Unity's Android
    ///   runtime. API version 2026-10-21; model claude-sonnet-5-5 at effort medium (owner's choice).
    /// - The answer plays through the same path as every sequence (AnatomyCubeActivation.Run).
    ///   Narration: the headset's speech engine if it has one, otherwise captions.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public const string ClaudeModel = "claude-sonnet-5-5", ClaudeEffort = "medium", ClaudeApiVersion = "2026-10-21";
        const string KeyPref = "anatomycube.claude.key";
        string m_ApiKey;
        string m_AiPrompt, m_AiSchema;
        List<(string name, string side, string system, int verts)> m_AiStructs;
        bool m_ClaudeBusy;
        public bool ClaudeConnected => !string.IsNullOrEmpty(m_ApiKey);
        public string ClaudeLast { get; private set; } = "";   // tokens / errors of the last call
        TouchScreenKeyboard m_KeyKeyboard;

        void LoadKey()
        {
            try { m_ApiKey = PlayerPrefs.GetString(KeyPref, ""); } catch (Exception) { m_ApiKey = ""; }
        }

        string KeyHint => ClaudeConnected ? "..." + m_ApiKey.Substring(Math.Max(0, m_ApiKey.Length - 4)) : "";

        public bool SetKey(string key, bool persist = true)
        {
            key = (key ?? "").Trim();
            if (!key.StartsWith("sk-ant-", StringComparison.Ordinal) || key.Length < 40)
            {
                Notify("that is not a Claude API key (they start with sk-ant-)", true);
                return false;
            }
            m_ApiKey = key;
            if (persist) try { PlayerPrefs.SetString(KeyPref, key); PlayerPrefs.Save(); } catch (Exception) { }
            if (!AiEnabled) SetAi(true);
            Notify("CLAUDE CONNECTED (key " + KeyHint + ")", false);
            return true;
        }

        public void PasteKey()
        {
            string clip = "";
            try { clip = GUIUtility.systemCopyBuffer; } catch (Exception) { }
            if (string.IsNullOrEmpty(clip)) { Notify("the clipboard is empty: copy your key in the Quest browser first", true); return; }
            SetKey(clip);
        }

        public void TypeKey()
        {
            try { m_KeyKeyboard = TouchScreenKeyboard.Open("", TouchScreenKeyboardType.Default, false, false, true, false, "Claude API key (sk-ant-...)"); }
            catch (Exception e) { Debug.LogWarning("[CubeAI] keyboard: " + e.Message); }
            if (m_KeyKeyboard == null) Notify("no system keyboard here", true);
        }

        public void ForgetKey()
        {
            m_ApiKey = "";
            try { PlayerPrefs.DeleteKey(KeyPref); PlayerPrefs.Save(); } catch (Exception) { }
            Notify("Claude key removed from this headset", false);
        }

        void PollKeyKeyboard()
        {
            if (m_KeyKeyboard == null) return;
            if (m_KeyKeyboard.status == TouchScreenKeyboard.Status.Done) { SetKey(m_KeyKeyboard.text); m_KeyKeyboard = null; }
            else if (m_KeyKeyboard.status != TouchScreenKeyboard.Status.Visible) m_KeyKeyboard = null;
        }

        // ---- the request ------------------------------------------------------------------------

        IEnumerator LoadAiFiles()
        {
            if (m_AiPrompt != null) yield break;
            string root = System.IO.Path.Combine(Application.streamingAssetsPath, "anatomy-cube");
            string prompt = null, schema = null, tsv = null;
            yield return ReadStreaming(System.IO.Path.Combine(root, "ai-prompt.txt"), t => prompt = t);
            yield return ReadStreaming(System.IO.Path.Combine(root, "anatomy-sequence-1.schema.json"), t => schema = t);
            yield return ReadStreaming(System.IO.Path.Combine(root, "ai-structures.tsv"), t => tsv = t);
            if (prompt == null || schema == null || tsv == null) { Debug.LogWarning("[CubeAI] AI files missing from the build"); yield break; }
            var list = new List<(string, string, string, int)>();
            foreach (var line in tsv.Split('\n'))
            {
                var f = line.Split('\t');
                if (f.Length >= 4 && int.TryParse(f[3].Trim(), out int v)) list.Add((f[0], f[1], f[2], v));
            }
            m_AiStructs = list; m_AiSchema = schema; m_AiPrompt = prompt;
        }

        static IEnumerator ReadStreaming(string path, Action<string> done)
        {
            if (!path.Contains("://")) { done(System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : null); yield break; }
            using var rq = UnityWebRequest.Get(path);
            yield return rq.SendWebRequest();
            done(rq.result == UnityWebRequest.Result.Success ? rq.downloadHandler.text : null);
        }

        static readonly string[] StopWords = { "what", "when", "how", "does", "the", "and", "why", "happens", "show", "with", "where", "which", "from", "into", "this", "that", "my", "me" };
        static readonly (string key, string[] more)[] Synonyms =
        {
            ("touch", new[] { "median", "digital", "postcentral", "thalamus", "cuneate", "gracile", "plexus" }),
            ("heart", new[] { "ventricle", "atrium", "valve", "aorta", "coronary" }),
            ("breath", new[] { "lung", "diaphragm", "trachea", "bronch", "phrenic", "intercostal" }),
            ("see", new[] { "optic", "retina", "lens", "cornea", "geniculate", "calcarine" }),
            ("hear", new[] { "cochlea", "tympanic", "malleus", "incus", "stapes", "geniculate", "temporal" }),
            ("pain", new[] { "spinothalamic", "postcentral", "thalamus" }),
            ("move", new[] { "precentral", "corticospinal", "pyramid" }),
            ("pulse", new[] { "artery", "aorta", "radial" }),
            ("eat", new[] { "stomach", "oesophagus", "esophagus", "duodenum", "pharynx" }),
            ("chew", new[] { "masseter", "temporalis", "pterygoid", "trigeminal", "mandible" }),
            ("smil", new[] { "zygomaticus", "facial nerve", "orbicularis" }),
            ("swallow", new[] { "pharynx", "oesophagus", "esophagus", "hyoid", "larynx" }),
            ("walk", new[] { "gluteus", "quadriceps", "femoral", "sciatic", "gastrocnemius" }),
        };

        /// <summary>The harness's local retrieval (anatomy_ai.candidates): names sharing words with the question.</summary>
        public List<string> AiCandidates(string question, string extra, int k = 140)
        {
            var words = new HashSet<string>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches((question + " " + extra).ToLowerInvariant(), "[a-z]{3,}"))
                if (Array.IndexOf(StopWords, m.Value) < 0) words.Add(m.Value);
            foreach (var w in new List<string>(words))
                foreach (var (key, more) in Synonyms)
                    if (w.StartsWith(key.Substring(0, Math.Min(4, key.Length)), StringComparison.Ordinal)) foreach (var x in more) words.Add(x);
            var scored = new List<(int sc, int verts, string row)>();
            if (m_AiStructs != null)
                foreach (var (name, side, system, verts) in m_AiStructs)
                {
                    string n = name.ToLowerInvariant(); int sc = 0;
                    foreach (var w in words) if (n.Contains(w)) sc += n.StartsWith(w, StringComparison.Ordinal) ? 2 : 1;
                    if (sc > 0) scored.Add((sc, verts, $"{name} | {side} | {system} | {verts}"));
                }
            scored.Sort((a, b) => a.sc != b.sc ? b.sc.CompareTo(a.sc) : b.verts.CompareTo(a.verts));
            var r = new List<string>();
            for (int i = 0; i < scored.Count && i < k; i++) r.Add(scored[i].row);
            return r;
        }

        static string J(string s)
        {
            var b = new StringBuilder(s.Length + 16).Append('"');
            foreach (char c in s)
                switch (c)
                {
                    case '"': b.Append("\\\""); break;
                    case '\\': b.Append("\\\\"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    default: if (c < 0x20) b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c); break;
                }
            return b.Append('"').ToString();
        }

        /// <summary>What the learner is looking at, so "what is this?" has an answer.</summary>
        string AiContext()
        {
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(m_CentreName)) parts.Add("the lens is centred on " + m_CentreName);
            if (SpotId > 0) parts.Add("the spotlit structure is " + StructureName(SpotId));
            if (m_StorySource != null) parts.Add("the last sequence played was '" + m_StorySource.Name + "'");
            parts.Add("tissue shown in the lens: " + LensName);
            return string.Join("; ", parts);
        }

        /// <summary>The Messages API body (also checked by the self-test without sending it).</summary>
        public string ClaudeRequestBody(string question, string previous = null, string error = null)
        {
            var cands = AiCandidates(question, m_CentreName);
            string user = "Question from the learner: " + question + "\n\nWhat the learner is looking at: " + AiContext() +
                          "\n\nCandidate structures (name | side | system | verts) - use only names that exist in the atlas:\n" + string.Join("\n", cands);
            var msgs = new StringBuilder("[{\"role\":\"user\",\"content\":" + J(user) + "}");
            if (previous != null)
                msgs.Append(",{\"role\":\"assistant\",\"content\":" + J(previous) + "},{\"role\":\"user\",\"content\":" +
                            J("The app could not play it. Fix exactly this and return the whole corrected sequence:\n" + error) + "}");
            msgs.Append(']');
            return "{\"model\":" + J(ClaudeModel) + ",\"max_tokens\":16000,\"fallbacks\":\"default\"," +
                   "\"output_config\":{\"effort\":" + J(ClaudeEffort) + ",\"format\":{\"type\":\"json_schema\",\"schema\":" + m_AiSchema + "}}," +
                   "\"system\":[{\"type\":\"text\",\"text\":" + J(m_AiPrompt) + ",\"cache_control\":{\"type\":\"ephemeral\"}}]," +
                   "\"messages\":" + msgs + "}";
        }

        IEnumerator AskClaude(string question)
        {
            m_ClaudeBusy = true;
            yield return LoadAiFiles();
            if (m_AiPrompt == null) { ClaudeFailed("this build has no AI prompt files"); yield break; }
            string previous = null, error = null;
            for (int round = 0; round < 2; round++)
            {
                SetAiStage(round == 0 ? "asking" : "repairing", round == 0 ? ClaudeModel : error);
                using var rq = new UnityWebRequest("https://api.anthropic.com/v1/messages", "POST");
                rq.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(ClaudeRequestBody(question, previous, error))) { contentType = "application/json" };
                rq.downloadHandler = new DownloadHandlerBuffer();
                rq.SetRequestHeader("content-type", "application/json");
                rq.SetRequestHeader("x-api-key", m_ApiKey);
                rq.SetRequestHeader("anthropic-version", ClaudeApiVersion);
                rq.SetRequestHeader("anthropic-beta", "server-side-fallback-2026-07-01");
                rq.timeout = 240;
                yield return rq.SendWebRequest();
                string text = HandleClaudeResponse((int)rq.responseCode, rq.downloadHandler?.text, rq.error, out string fail);
                if (text == null) { ClaudeFailed(fail); yield break; }
                SetAiStage("checking", "");
                var sc = AnatomyCubeStory.Parse(text, out string err);
                if (sc != null)
                {
                    string msg = "the app is not ready";
                    bool ok = m_Activation != null && m_Activation.Run(text, out msg);
                    if (!ok) ClaudeFailed("the sequence could not play: " + msg);
                    m_ClaudeBusy = false;
                    yield break;
                }
                previous = text; error = err;
            }
            ClaudeFailed("Claude's answer did not parse twice: " + error);
        }

        [Serializable] sealed class Usage { public int input_tokens, output_tokens, cache_read_input_tokens; }
        [Serializable] sealed class ErrorBody { public ErrorInner error; }
        [Serializable] sealed class ErrorInner { public string type, message; }

        /// <summary>The sequence JSON from a Messages API response, or null with the reason (self-tested on canned bodies).</summary>
        public string HandleClaudeResponse(int code, string body, string netError, out string fail)
        {
            fail = null;
            if (code == 0 || body == null) { fail = "no connection to Anthropic (" + (netError ?? "network") + ") - is the headset online?"; return null; }
            if (code != 200)
            {
                string m = null;
                try { m = JsonUtility.FromJson<ErrorBody>(body)?.error?.message; } catch (Exception) { }
                fail = code == 401 ? "the API key was refused (401): PASTE KEY again" : code == 429 ? "rate limited (429): try again in a minute"
                     : code == 529 ? "Anthropic is overloaded (529): try again" : code == 400 && m != null && m.Contains("credit") ? "no API credit on this key: add credit at console.anthropic.com"
                     : $"error {code}: {m ?? "unknown"}";
                return null;
            }
            var root = MiniJson.Parse(body) as Dictionary<string, object>;
            if (root == null) { fail = "an unreadable response"; return null; }
            string stop = root.TryGetValue("stop_reason", out var sr) ? sr as string : null;
            if (stop == "refusal") { fail = "Claude declined this question"; return null; }
            if (stop == "max_tokens") { fail = "the answer was cut off (too long)"; return null; }
            string text = null;
            if (root.TryGetValue("content", out var c) && c is List<object> blocks)
                foreach (var o in blocks)
                    if (o is Dictionary<string, object> blk && blk.TryGetValue("type", out var t) && (t as string) == "text" && blk.TryGetValue("text", out var tx)) text = tx as string;
            if (root.TryGetValue("usage", out var u) && u is Dictionary<string, object> ud)
            {
                long Get(string k) => ud.TryGetValue(k, out var v) && v is double d ? (long)d : 0;
                ClaudeLast = $"{Get("input_tokens") + Get("cache_read_input_tokens") + Get("cache_creation_input_tokens")} in ({Get("cache_read_input_tokens")} cached), {Get("output_tokens")} out";
            }
            if (string.IsNullOrEmpty(text)) { fail = "the response had no sequence"; return null; }
            return text;
        }

        void ClaudeFailed(string why)
        {
            m_ClaudeBusy = false;
            SetAiStage("error", why);
            Debug.LogWarning("[CubeAI] " + why);
        }

        // ---- suggestions -----------------------------------------------------------------------

        /// <summary>
        /// Questions this model can actually SHOW (pathways, muscles, blood flow, organs on real
        /// structures), each kept only if the atlas has the structures it needs. Cell-level
        /// processes (fracture healing, infection) are left out: there is nothing to animate them on.
        /// </summary>
        static readonly (string q, string[] needs)[] IdeaPool =
        {
            ("How does a signal from my brain bend my elbow?", new[] { "Precentral gyrus", "Biceps brachii", "Musculocutaneous nerve" }),
            ("Which nerve tingles when I bump my funny bone?", new[] { "Ulnar nerve" }),
            ("Where does blood go after the left ventricle?", new[] { "Left ventricle", "Ascending aorta" }),
            ("How does blood get back from my foot to my heart?", new[] { "Great saphenous vein", "Inferior vena cava" }),
            ("Which muscles do I use to chew?", new[] { "Masseter", "Temporalis" }),
            ("How do I smile?", new[] { "Zygomaticus major", "Facial nerve" }),
            ("What straightens my knee when I stand up?", new[] { "Rectus femoris", "Vastus lateralis", "Femoral nerve" }),
            ("Where does the pain of a stubbed toe travel?", new[] { "Postcentral gyrus", "Thalamus" }),
            ("How does food move from the stomach to the colon?", new[] { "Stomach", "Duodenum" }),
            ("How do my eyes look to the left?", new[] { "Lateral rectus", "Medial rectus", "Abducens nerve" }),
            ("What makes my hand grip?", new[] { "Flexor digitorum superficialis", "Median nerve" }),
            ("How does the diaphragm make me breathe in?", new[] { "Diaphragm", "lung" }),
            ("Which muscles lift my arm sideways?", new[] { "Deltoid", "Supraspinatus", "Axillary nerve" }),
            ("How does the heart feed itself with blood?", new[] { "Right coronary artery" }),
        };

        readonly List<string> m_Ideas = new List<string>();
        int m_IdeaSeed;
        public IReadOnlyList<string> Ideas => m_Ideas;

        // The atlas names things its own way ("Biceps brachii muscle.r", "Abducens nerve (VI).l"):
        // an idea counts as showable when some structure's name contains each word group it needs.
        bool Has(string name)
        {
            foreach (var n in m_Names.Values) if (n != null && n.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>Six ideas: one or two about what the lens is on, the rest from the pool (MORE IDEAS turns the pool).</summary>
        public void RefreshIdeas()
        {
            m_Ideas.Clear();
            if (!m_IndexReady) return;
            string c = string.IsNullOrEmpty(m_CentreName) ? null : m_CentreName;
            if (c != null)
            {
                string bare = c.EndsWith(".r") || c.EndsWith(".l") ? c.Substring(0, c.Length - 2) : c;
                string lc = bare.ToLowerInvariant();
                string q = lc.Contains("nerve") ? $"Where do signals in the {bare} travel, and what do they do?"
                         : lc.Contains("artery") || lc.Contains("aorta") ? $"Where does the blood in the {bare} come from and go?"
                         : lc.Contains("vein") ? $"Where does the blood in the {bare} drain to?"
                         : lc.Contains("muscle") || lc.Contains("ceps") || lc.Contains("deltoid") || lc.Contains("gluteus") ? $"What does the {bare} move, and which nerve drives it?"
                         : lc.Contains("gyrus") || lc.Contains("cortex") || lc.Contains("lobe") ? $"What does the {bare} do?"
                         : lc.Contains("bone") || lc.Contains("femur") || lc.Contains("humerus") || lc.Contains("tibia") || lc.Contains("vertebra") ? $"Which muscles pull on the {bare}?"
                         : $"What does the {bare} do, step by step?";
                m_Ideas.Add(q);
            }
            var usable = new List<string>();
            foreach (var (q, needs) in IdeaPool) { bool ok = true; foreach (var n in needs) ok &= Has(n); if (ok) usable.Add(q); }
            for (int i = 0; m_Ideas.Count < 6 && i < usable.Count; i++) m_Ideas.Add(usable[(i + m_IdeaSeed) % usable.Count]);
            m_IdeaSeed += 5;
        }

        public void AskIdea(int k)
        {
            if (k < 0 || k >= m_Ideas.Count) return;
            Question = m_Ideas[k];
            SendQuestion(Question);
        }
    }

    /// <summary>A small JSON reader (objects, arrays, strings, numbers, true/false/null) for API responses.</summary>
    public static class MiniJson
    {
        public static object Parse(string s) { int i = 0; try { return Value(s, ref i); } catch (Exception) { return null; } }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Value(string s, ref int i)
        {
            Ws(s, ref i);
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>(); i++; Ws(s, ref i);
                if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    Ws(s, ref i); string k = Str(s, ref i); Ws(s, ref i); i++;   // ':'
                    d[k] = Value(s, ref i); Ws(s, ref i);
                    if (s[i++] == '}') return d;
                }
            }
            if (c == '[')
            {
                var l = new List<object>(); i++; Ws(s, ref i);
                if (s[i] == ']') { i++; return l; }
                while (true) { l.Add(Value(s, ref i)); Ws(s, ref i); if (s[i++] == ']') return l; }
            }
            if (c == '"') return Str(s, ref i);
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (s.Length - i >= 5 && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int st = i; while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            return double.Parse(s.Substring(st, i - st), CultureInfo.InvariantCulture);
        }

        static string Str(string s, ref int i)
        {
            var b = new StringBuilder(); i++;   // opening quote
            while (s[i] != '"')
            {
                char c = s[i++];
                if (c != '\\') { b.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case 'n': b.Append('\n'); break; case 't': b.Append('\t'); break; case 'r': b.Append('\r'); break;
                    case 'b': b.Append('\b'); break; case 'f': b.Append('\f'); break;
                    case 'u': b.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                    default: b.Append(e); break;
                }
            }
            i++;
            return b.ToString();
        }
    }
}
