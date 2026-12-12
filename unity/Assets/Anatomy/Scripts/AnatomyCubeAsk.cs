using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// The ASK AI tab (round 4, owner on 0.2.4: "how to enable it, how to ask ... I don't know where
    /// the microphone is ... there's no textbox showing what I'm asking ... it should also show the
    /// response times and when it comes back").
    ///
    /// The headset still has no AI: it writes the question to files/outbox/question.json and plays
    /// the sequence the user's own harness (DataPipeline/cube/ai/anatomy_ai.py --watch, on a computer
    /// with adb and a Claude API key) pushes back. What is new is that every step is visible here:
    ///  - the question box shows the words live while you speak (Android speech-to-text, partial
    ///    results) or type (the Quest system keyboard, whose microphone key also dictates);
    ///  - HARNESS: connected / not found, from the heartbeat the harness writes to inbox/status.json;
    ///  - asked at hh:mm:ss, picked up after n s, asking Claude n s, voice, ANSWER ARRIVED after n s;
    ///  - the last questions with their response times; the setup steps.
    /// 0.2.4 shipped with the Quest system keyboard switched off in the OpenXR settings, so ASK AI
    /// could open nothing; it is on from 0.2.5.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public const int AskPage = 4;
        public bool AiEnabled { get; private set; }
        public string Question { get; private set; } = "";
        TouchScreenKeyboard m_Keyboard;

        // The question in flight, timed on the headset's own clock.
        string m_AskedText = "", m_AskedStamp = "";
        float m_AskedAt = -1f, m_PickedUpAt = -1f, m_AnsweredAt = -1f;
        string m_AnswerName = "";
        // The harness, from inbox/status.json.
        int m_HarnessBeat = -1; float m_HarnessSeenAt = -100f, m_StatusClock;
        string m_HarnessStage = "", m_HarnessDetail = "", m_HarnessQuestion = "";
        readonly Dictionary<string, float> m_StageAt = new Dictionary<string, float>();
        readonly List<string> m_AskLog = new List<string>();

        public bool HarnessConnected => Time.unscaledTime - m_HarnessSeenAt < 10f;

        public void SetAi(bool on)
        {
            AiEnabled = on;
            Notify(on ? "AI ANSWERS ON: press SPEAK or TYPE, then SEND" : "AI ANSWERS OFF: nothing is read or written", false);
        }

        void BuildAsk(float top)
        {
            LoadKey();
            float y = top;
            var tg = m_Menu.Add("AI ANSWERS", -0.1f, y, 0.13f, () => SetAi(!AiEnabled), () => AiEnabled, null, 0.03f, AnatomyCubeMenu.Kind.Toggle, "ai");
            T(tg, "AI ANSWERS: OFF by default. When ON, your question goes to Claude and comes back as a narrated sequence on this body, never as text.");
            T(m_Menu.Add("PASTE KEY", 0.03f, y, 0.085f, PasteKey), "Connect Claude: copy your API key (console.anthropic.com, in the Quest browser), then press this. Kept on this headset only.");
            // Round 7 (owner: "a button that takes you to sign in ... no API key typing"): the browser opens the
            // Claude console, where you sign in (Google works there) and copy a key; back here, PASTE KEY.
            T(m_Menu.Add("GET KEY", 0.105f, y, 0.06f, () => { Application.OpenURL("https://console.anthropic.com/settings/keys"); Notify("browser: sign in, create a key, copy it - then PASTE KEY here", false); }),
              "GET KEY: opens the Claude console in the browser. Sign in (Google works), create a key, copy it, come back and press PASTE KEY.");
            T(m_Menu.Add("FORGET", 0.152f, y, 0.032f, ForgetKey, null, null, 0.03f, AnatomyCubeMenu.Kind.Round), "Remove the Claude key from this headset.");
            y -= 0.027f;
            m_Menu.LiveLine(ClaudeLine, y, 0.0072f, 0.02f);
            y -= 0.04f;
            m_Menu.Box(0f, y, PanelW - 0.03f, 0.05f, new Color(.45f, .9f, 1f, .8f));
            var q = m_Menu.LiveLine(QuestionLine, y, 0.0092f, 0.046f, Color.white);
            q.textWrappingMode = TMPro.TextWrappingModes.Normal; q.alignment = TMPro.TextAlignmentOptions.Center;
            m_Menu.Heading("YOUR QUESTION  (appears live as you speak or type)", y + 0.033f, 0f, 0f);
            y -= 0.043f;
            var R = AnatomyCubeMenu.Kind.Action;
            T(m_Menu.Add("SPEAK", -0.12f, y, 0.08f, Speak, () => AnatomyCubeSpeech.Listening, null, 0.032f, R, "mic"),
              "SPEAK: talk, and your words appear in the box as you say them. Stops when you pause. (Asks for the microphone the first time.)");
            T(m_Menu.Add("TYPE", -0.038f, y, 0.075f, TypeQuestion, () => m_Keyboard != null, null, 0.032f, R, "keyboard"),
              "TYPE: opens the Quest keyboard. Its microphone key dictates too. Enter sends.");
            T(m_Menu.Add("SEND", 0.045f, y, 0.075f, () => SendQuestion(Question), null, null, 0.032f, R, "send"),
              "SEND: Claude answers with a narrated sequence on this body (usually 20-60 s).");
            T(m_Menu.Add("CLEAR", 0.125f, y, 0.07f, () => { Question = ""; AnatomyCubeSpeech.Stop(); }), "Clear the question box.");
            y -= 0.03f;
            var st = m_Menu.LiveLine(AskStatus, y - 0.016f, 0.0074f, 0.05f, new Color(.92f, .96f, 1f));
            st.alignment = TMPro.TextAlignmentOptions.TopLeft; st.textWrappingMode = TMPro.TextWrappingModes.Normal;
            y -= 0.058f;
            m_Menu.Heading("IDEAS  -  what this body can show. Point and click to ask.", y, 0f, 0f);
            y -= 0.022f;
            for (int k = 0; k < 6; k++)
            {
                int i = k;
                var b = m_Menu.Add("idea", (k % 2 == 0 ? -0.0815f : 0.0815f), y, 0.158f, () => AskIdea(i), null,
                    () => i < m_Ideas.Count ? m_Ideas[i] : "", 0.031f, AnatomyCubeMenu.Kind.Demo);
                b.Tip = "Ask this. Claude answers by animating the real structures, with narration.";
                if (b.Label != null) { b.Label.textWrappingMode = TMPro.TextWrappingModes.Normal; b.Label.fontSizeMax = 7.5f; }
                if (k % 2 == 1) y -= 0.033f;
            }
            T(m_Menu.Add("MORE IDEAS", -0.105f, y, 0.11f, RefreshIdeas, null, null, 0.028f, AnatomyCubeMenu.Kind.Action), "Show other questions (the first one is about what the lens is on).");
            m_Menu.LiveLine(() => "<alpha=#AA>Pathways, muscles, blood flow and organs can be shown.\nCell-level processes (healing, infection) cannot.", y, 0.0062f, 0.026f)
                .transform.localPosition = new Vector3(0.06f, y, -0.006f);
            y -= 0.032f;
            var hist = m_Menu.LiveLine(() => m_AskLog.Count == 0 ? "" : "<b>RECENT</b>  " + string.Join("\n", m_AskLog),
                y - 0.008f, 0.0064f, 0.034f, new Color(.8f, .86f, .9f));
            hist.alignment = TMPro.TextAlignmentOptions.TopLeft; hist.textWrappingMode = TMPro.TextWrappingModes.Normal;
            m_Menu.BakeIcons(AskPage);
        }

        string ClaudeLine() => ClaudeConnected
            ? $"<color=#5CF27A>CLAUDE: connected</color> (key {KeyHint}, {ClaudeModel})" + (ClaudeLast.Length > 0 ? $"  <alpha=#99>last: {ClaudeLast}" : "")
            : "<color=#FFD54A>CLAUDE: not connected</color>: copy an API key from console.anthropic.com in the Quest browser, then PASTE KEY";

        string QuestionLine()
        {
            string cursor = (m_Keyboard != null || AnatomyCubeSpeech.Listening) && Mathf.Repeat(Time.unscaledTime, 1f) < 0.5f ? "<color=#9FE8FF>|</color>" : "";
            if (string.IsNullOrEmpty(Question))
                return AnatomyCubeSpeech.Listening ? "<color=#9FE8FF>listening... say your question</color>" + cursor
                     : "<alpha=#77>e.g. What happens when I touch something hot?" + cursor;
            return Question + cursor;
        }

        string AskStatus()
        {
            float now = Time.unscaledTime;
            // The developer harness (adb) only shows when one has been seen; normally Claude is asked directly.
            string harness = m_HarnessBeat < 0 ? (ClaudeConnected ? "" : "Connect Claude above to ask.")
                : HarnessConnected ? $"<color=#5CF27A>HARNESS: connected</color> (heartbeat {now - m_HarnessSeenAt:F0} s ago)"
                : $"<color=#FFD54A>HARNESS: lost</color> (last heartbeat {now - m_HarnessSeenAt:F0} s ago)";
            if (!string.IsNullOrEmpty(AnatomyCubeSpeech.Error)) harness += "\n<color=#FFD54A>speech: " + AnatomyCubeSpeech.Error + "</color>";
            if (m_AskedAt < 0f) return (harness.Length > 0 ? harness + "\n" : "") + (AiEnabled ? "Ask something: SPEAK, TYPE or pick an idea below." : "Pick an idea, or SPEAK / TYPE and SEND (turns AI ANSWERS on).");
            string line = $"ASKED {m_AskedStamp}: \"{Trim(m_AskedText, 60)}\"\n";
            if (m_AnsweredAt >= 0f) line += $"<color=#5CF27A>ANSWER ARRIVED after {m_AnsweredAt - m_AskedAt:F1} s</color>: playing '{m_AnswerName}'";
            else if (m_PickedUpAt < 0f) line += $"waiting {now - m_AskedAt:F0} s for the harness to pick it up";
            else
            {
                string stage = m_HarnessStage == "asking" ? "Claude is writing the sequence" : m_HarnessStage == "checking" ? "checking it" : m_HarnessStage == "repairing" ? "fixing the answer" : m_HarnessStage == "voice" ? "recording the narration"
                             : m_HarnessStage == "pushing" ? "sending it to the headset" : m_HarnessStage == "error" ? "<color=#FF8A7A>ERROR: " + Trim(m_HarnessDetail, 80) + "</color>" : m_HarnessStage;
                float since = m_StageAt.TryGetValue(m_HarnessStage, out var t0) ? now - t0 : 0f;
                line += m_Direct ? $"{stage} {since:F0} s  (total {now - m_AskedAt:F0} s)"
                                 : $"picked up after {m_PickedUpAt - m_AskedAt:F1} s  >  {stage} {since:F0} s  (total {now - m_AskedAt:F0} s)";
            }
            return (harness.Length > 0 ? harness + "\n" : "") + line;
        }

        bool m_Direct;   // the question in flight went straight to Claude (not via a harness)

        void SetAiStage(string stage, string detail)
        {
            float now = Time.unscaledTime;
            if (m_PickedUpAt < 0f) m_PickedUpAt = now;
            if (stage != m_HarnessStage) { m_HarnessStage = stage; m_StageAt[stage] = now; }
            m_HarnessDetail = detail ?? "";
            if (stage == "error") Log($"{m_AskedStamp}  \"{Trim(m_AskedText, 40)}\"  ERROR after {now - m_AskedAt:F0} s");
        }

        static string Trim(string s, int n) => string.IsNullOrEmpty(s) || s.Length <= n ? s : s.Substring(0, n - 3) + "...";

        public void Speak()
        {
            if (!AiEnabled) SetAi(true);
            if (AnatomyCubeSpeech.Listening) { AnatomyCubeSpeech.Stop(); return; }
            if (AnatomyCubeSpeech.Available) { Question = ""; AnatomyCubeSpeech.Start(); return; }
            // No speech service on this headset: the keyboard's own microphone key dictates.
            Notify("no speech service here: use the keyboard's microphone key", true);
            TypeQuestion();
        }

        public void TypeQuestion()
        {
            if (!AiEnabled) SetAi(true);
            try { m_Keyboard = TouchScreenKeyboard.Open(Question, TouchScreenKeyboardType.Default, false, false, false, false, "Ask: what happens when...?"); }
            catch (Exception e) { Debug.LogWarning("[CubeAI] keyboard: " + e.Message); m_Keyboard = null; }
            if (m_Keyboard == null) Notify("no system keyboard here (editor): write outbox/question.json instead", true);
        }

        /// <summary>Per frame: mirror the keyboard / speech text live, read the harness status twice a second.</summary>
        void PollAsk(float dt)
        {
            PollKeyKeyboard();
            if (m_Ideas.Count == 0 && m_IndexReady) RefreshIdeas();
            if (m_Keyboard != null)
            {
                string t = null;
                try { t = m_Keyboard.text; } catch (Exception) { }
                if (t != null) Question = t;
                if (m_Keyboard.status == TouchScreenKeyboard.Status.Done) { m_Keyboard = null; SendQuestion(Question); }
                else if (m_Keyboard.status != TouchScreenKeyboard.Status.Visible) m_Keyboard = null;
            }
            if (AnatomyCubeSpeech.Listening || AnatomyCubeSpeech.HasNew)
            {
                string t = AnatomyCubeSpeech.Take(out bool final);
                if (!string.IsNullOrEmpty(t)) Question = t;
                if (final && !string.IsNullOrEmpty(Question)) Notify("heard: \"" + Trim(Question, 60) + "\" - press SEND", false);
            }
            m_StatusClock -= dt;
            if (m_StatusClock > 0f || !AiEnabled) return;
            m_StatusClock = 0.5f;
            ReadHarnessStatus();
        }

        [Serializable] sealed class StatusDto { public string schema; public int beat; public string question_time; public string stage; public string detail; public float seconds; }

        void ReadHarnessStatus()
        {
            string path;
            try { path = Path.Combine(Application.persistentDataPath, "inbox", "status.json"); if (!File.Exists(path)) return; }
            catch (Exception) { return; }
            StatusDto st = null;
            try { st = JsonUtility.FromJson<StatusDto>(File.ReadAllText(path)); } catch (Exception) { }
            if (st == null || st.schema != "anatomy-ai-status/1") return;
            ApplyHarnessStatus(st.beat, st.question_time, st.stage, st.detail);
        }

        /// <summary>A status from the harness (also the self-test's entry point).</summary>
        public void ApplyHarnessStatus(int beat, string questionTime, string stage, string detail)
        {
            float now = Time.unscaledTime;
            if (beat != m_HarnessBeat) { m_HarnessBeat = beat; m_HarnessSeenAt = now; }
            bool ours = !string.IsNullOrEmpty(m_AskedStamp) && questionTime == m_AskedIso;
            if (!ours) return;
            if (m_PickedUpAt < 0f) m_PickedUpAt = now;
            if (stage != m_HarnessStage) { m_HarnessStage = stage; m_StageAt[stage] = now; }
            m_HarnessDetail = detail ?? ""; m_HarnessQuestion = questionTime;
            if (stage == "error") Log($"{m_AskedStamp}  \"{Trim(m_AskedText, 40)}\"  ERROR after {now - m_AskedAt:F0} s");
        }

        string m_AskedIso = "";

        [Serializable] sealed class QuestionDto { public string schema = "anatomy-question/1"; public string question; public string time; public string manifest = "capabilities.json"; }

        public string SendQuestion(string q)
        {
            q = AnatomyLibrary.Ascii((q ?? "").Trim(), 400);
            if (q.Length == 0) { Notify("the question box is empty: SPEAK or TYPE first", true); return null; }
            if (!ClaudeConnected && !HarnessConnected) { Notify("connect Claude first: PASTE KEY (copy a key from console.anthropic.com)", true); return null; }
            if (m_ClaudeBusy) { Notify("Claude is still answering the last question", true); return null; }
            if (!AiEnabled) SetAi(true);
            AnatomyCubeSpeech.Stop();
            string path = null;
            try
            {
                string dir = Path.Combine(Application.persistentDataPath, "outbox");
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, "question.json");
                m_AskedIso = DateTime.UtcNow.ToString("o");
                File.WriteAllText(path, JsonUtility.ToJson(new QuestionDto { question = q, time = m_AskedIso }, true));
            }
            catch (Exception e) { Notify("could not write the question: " + e.Message, true); return null; }
            m_AskedText = q; m_AskedStamp = DateTime.Now.ToString("HH:mm:ss");
            m_AskedAt = Time.unscaledTime; m_PickedUpAt = -1f; m_AnsweredAt = -1f; m_AnswerName = ""; m_HarnessStage = ""; m_StageAt.Clear();
            m_Direct = ClaudeConnected;
            if (m_Direct) StartCoroutine(AskClaude(q));
            Notify("asked: \"" + Trim(q, 60) + "\"" + (m_Direct ? " - Claude is answering" : " - your harness is picking it up"), false);
            Debug.Log("[CubeAI] question written: " + path);
            return path;
        }

        /// <summary>The activation inbox played a sequence from the AI (called by AnatomyCubeActivation).</summary>
        public void AiAnswerArrived(string name)
        {
            if (m_AskedAt < 0f || m_AnsweredAt >= 0f) return;
            m_AnsweredAt = Time.unscaledTime; m_AnswerName = name;
            m_ClaudeBusy = false;
            Log($"{m_AskedStamp}  \"{Trim(m_AskedText, 40)}\"  answered in {m_AnsweredAt - m_AskedAt:F1} s" + (m_Direct && ClaudeLast.Length > 0 ? $" ({ClaudeLast} tokens)" : ""));
        }

        void Log(string line) { m_AskLog.Insert(0, line); if (m_AskLog.Count > 3) m_AskLog.RemoveAt(3); }

        // Kept for the self-test and older callers.
        public void AskAi() => TypeQuestion();
        public string WriteQuestion(string q) => SendQuestion(q);
    }

    /// <summary>
    /// On-device speech-to-text: Android's SpeechRecognizer with partial results, so the words
    /// appear in the question box while you speak. Unverified on a Quest: if the headset has no
    /// recognition service, Available is false and SPEAK opens the system keyboard instead (its
    /// microphone key dictates). Nothing here records or stores audio.
    /// </summary>
    public static class AnatomyCubeSpeech
    {
        static readonly object s_Lock = new object();
        static string s_Text = ""; static bool s_Final, s_New;
        public static bool Listening { get; private set; }
        public static string Error { get; private set; } = "";
        public static bool HasNew { get { lock (s_Lock) return s_New; } }

        /// <summary>The latest words (partial or final) since the last call.</summary>
        public static string Take(out bool final)
        {
            lock (s_Lock) { s_New = false; final = s_Final; s_Final = false; return s_Text; }
        }

        static void Put(string text, bool final)
        {
            lock (s_Lock) { s_Text = text ?? ""; s_Final = final; s_New = true; }
        }

        /// <summary>For the self-test: feed words as the recogniser would.</summary>
        public static void Simulate(string text, bool final) { Put(text, final); Listening = !final; }

#if UNITY_ANDROID && !UNITY_EDITOR
        static AndroidJavaObject s_Rec, s_Activity;
        static bool? s_Available;

        static AndroidJavaObject Activity => s_Activity ??= new AndroidJavaClass("com.unity3d.player.UnityPlayer").GetStatic<AndroidJavaObject>("currentActivity");

        public static bool Available
        {
            get
            {
                if (s_Available == null)
                {
                    try { s_Available = new AndroidJavaClass("android.speech.SpeechRecognizer").CallStatic<bool>("isRecognitionAvailable", Activity); }
                    catch (Exception e) { s_Available = false; Error = "no speech service (" + e.Message + ")"; }
                    Debug.Log("[CubeSpeech] recognition available: " + s_Available);
                }
                return s_Available.Value;
            }
        }

        sealed class Listener : AndroidJavaProxy
        {
            public Listener() : base("android.speech.RecognitionListener") { }
            public void onReadyForSpeech(AndroidJavaObject p) { Listening = true; Error = ""; }
            public void onBeginningOfSpeech() { }
            public void onRmsChanged(float db) { }
            public void onBufferReceived(AndroidJavaObject b) { }
            public void onEndOfSpeech() { }
            public void onError(int code)
            {
                Listening = false;
                Error = code == 7 ? "did not catch that - press SPEAK and try again" : code == 9 ? "microphone permission denied" : "speech error " + code;
            }
            public void onResults(AndroidJavaObject bundle) { Listening = false; Put(First(bundle), true); }
            public void onPartialResults(AndroidJavaObject bundle) { string t = First(bundle); if (!string.IsNullOrEmpty(t)) Put(t, false); }
            public void onEvent(int type, AndroidJavaObject p) { }
            static string First(AndroidJavaObject bundle)
            {
                try
                {
                    using var list = bundle.Call<AndroidJavaObject>("getStringArrayList", "results_recognition");
                    return list != null && list.Call<int>("size") > 0 ? list.Call<string>("get", 0) : "";
                }
                catch (Exception) { return ""; }
            }
        }

        public static void Start()
        {
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone))
            {
                UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Microphone);
                Error = "allow the microphone, then press SPEAK again";
                return;
            }
            Error = ""; Put("", false); Listening = true;
            Activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                try
                {
                    if (s_Rec == null)
                    {
                        s_Rec = new AndroidJavaClass("android.speech.SpeechRecognizer").CallStatic<AndroidJavaObject>("createSpeechRecognizer", Activity);
                        s_Rec.Call("setRecognitionListener", new Listener());
                    }
                    var intent = new AndroidJavaObject("android.content.Intent", "android.speech.action.RECOGNIZE_SPEECH");
                    intent.Call<AndroidJavaObject>("putExtra", "android.speech.extra.LANGUAGE_MODEL", "free_form");
                    intent.Call<AndroidJavaObject>("putExtra", "android.speech.extra.PARTIAL_RESULTS", true);
                    s_Rec.Call("startListening", intent);
                }
                catch (Exception e) { Listening = false; Error = "speech failed: " + e.Message; }
            }));
        }

        public static void Stop()
        {
            if (s_Rec == null || !Listening) { Listening = false; return; }
            Listening = false;
            Activity.Call("runOnUiThread", new AndroidJavaRunnable(() => { try { s_Rec.Call("stopListening"); } catch (Exception) { } }));
        }
#else
        public static bool Available => false;
        public static void Start() { Error = "speech-to-text runs on the headset only"; }
        public static void Stop() { Listening = false; }
#endif
    }
}
