using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// The WHAT HAPPENS player (round 3): a sequence plays once and ENDS (loop is a toggle, off by
    /// default), with play / pause, previous / next step, a timeline you can drag, replay, next
    /// sequence, mute, and a speed control (0.5x - 4x) that scales the animation and the
    /// narration together. Each speed has its own narration clips, time-stretched offline by
    /// exactly that factor (render_narration.py), so the warped timeline is the same at every
    /// speed and the voice can never drift from the highlights.
    ///
    /// Also here: captions BESIDE the model (never over it), callouts with leader lines, external
    /// stimuli (light rays, sound waves, particles), the focus move (bring a part to the viewer),
    /// and the x-ray / ghost overlay.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        // Round 4: 0.75x, 3x and 4x added (owner tests at 2.5-3x). Each speed has its own
        // time-stretched clips (render_narration.py), so voice and animation stay together.
        public static readonly float[] Speeds = { 0.5f, 0.75f, 1f, 1.5f, 2f, 2.5f, 3f, 4f };
        static readonly string[] SpeedTags = { "x050", "x075", "", "x150", "x200", "x250", "x300", "x400" };
        public static int SpeedIndex(float f) => Array.IndexOf(Speeds, f);
        // 0.2.48 (owner: "the speed ... needs to be a slider with 8 spots ... it's too difficult to go back to 1x after 2x"):
        // the speed as a slider with a stop for each speed; a tick in the hand at each stop.
        static readonly System.Collections.Generic.List<float> s_SpeedMarks = MakeSpeedMarks();
        static System.Collections.Generic.List<float> MakeSpeedMarks() { var l = new System.Collections.Generic.List<float>(); for (int i = 0; i < Speeds.Length; i++) l.Add(i / (Speeds.Length - 1f)); return l; }
        float SpeedFraction => m_SpeedIdx / (Speeds.Length - 1f);
        void SetSpeedFraction(float f)
        {
            int i = Mathf.Clamp(Mathf.RoundToInt(f * (Speeds.Length - 1)), 0, Speeds.Length - 1);
            if (i == m_SpeedIdx) return;
            SetSpeed(i); Hands.Impulse(UnityEngine.XR.XRNode.RightHand, 0.3f, 0.03f);
        }
        const string SpeedKey = "anatomycube.speed";
        int m_SpeedIdx = 2;
        bool m_Paused, m_VoiceLoading;
        AudioClip[] m_Clips;            // by step JSON index, for the current sequence and speed
        AnatomyCubeStory.Scenario m_ClipsFor; int m_ClipsSpeed = -1;
        int m_VoiceStep = -2; bool m_VoiceRestart;
        float m_HoldClock;              // how long the clock has waited for a sentence (safety valve)

        public float Speed => Speeds[m_SpeedIdx];
        public bool Paused => m_Paused;
        public bool StoryLoop { get => m_Story.Loop; set => m_Story.Loop = value; }

        // ---- controls -------------------------------------------------------------------------

        public void TogglePlay()
        {
            if (!m_StoryActive) { StartStory(m_LastStory >= 0 ? m_LastStory : 0); return; }
            if (m_Story.Ended) { Replay(); return; }
            m_Paused = !m_Paused;
            if (m_Voice != null) { if (m_Paused) m_Voice.Pause(); else m_Voice.UnPause(); }
            AnatomyCubeTts.Stop();
            if (!m_Paused) m_VoiceRestart = true;
        }

        public void Replay() { if (m_StoryActive) { m_Paused = false; SeekStory(0f); } else if (m_LastStory >= 0) StartStory(m_LastStory); }

        public void PrevStep()
        {
            if (!m_StoryActive) return;
            int k = m_Story.StepAt(m_Story.Clock);
            // Early in a step: go to the previous one; later: back to the start of this one.
            float into = m_Story.Clock - m_Story.StepStart(k);
            SeekStory(m_Story.StepStart(into < 1.0f * Speed ? Mathf.Max(k - 1, 0) : Mathf.Max(k, 0)));
        }

        public void NextStep()
        {
            if (!m_StoryActive) return;
            int k = m_Story.StepAt(m_Story.Clock);
            if (k + 1 >= m_Story.StepCount) { SeekStory(m_Story.Current.Period); return; }
            SeekStory(m_Story.StepStart(k + 1));
        }

        public void NextDemo()
        {
            if (m_Scenarios.Count == 0) return;
            int i = m_StorySource != null ? m_Scenarios.IndexOf(m_StorySource) : m_LastStory;
            if (TreatmentPlaying && m_Treatments.Count > 0) { PlayTreatment((m_TreatmentSlot + 1) % m_Treatments.Count); return; }
            if (HormonePlaying) { PlayHormone((m_HormoneSelection + 1) % m_Hormones.Count); return; }
            if ((m_Hormones.Count > 0 && i + 1 >= m_Hormones[0]) || (m_Treatments.Count > 0 && i + 1 >= m_Treatments[0])) { StartStory(0); return; }
            StartStory((i + 1 + m_Scenarios.Count) % m_Scenarios.Count);
        }

        public void SetSpeed(int idx)
        {
            m_SpeedIdx = Mathf.Clamp(idx, 0, Speeds.Length - 1);
            try { PlayerPrefs.SetFloat(SpeedKey, Speeds[m_SpeedIdx]); } catch (Exception) { }   // the next session starts at it
            Notify($"speed {Speeds[m_SpeedIdx]:0.##}x: narration and animation together", false);
            if (m_StoryActive) { StartCoroutine(LoadClips(m_StorySource, m_SpeedIdx)); m_VoiceRestart = true; }
        }

        /// <summary>Timeline: jump to a fraction of the sequence (the slider).</summary>
        public void SeekFraction(float f) { if (m_StoryActive) SeekStory(Mathf.Clamp01(f) * m_Story.Current.Period); }

        public void SeekStory(float t)
        {
            if (!m_StoryActive) return;
            m_Story.Seek(t);
            m_VoiceRestart = true; m_HoldClock = 0f;
            if (m_Voice != null) m_Voice.Stop();
            AnatomyCubeTts.Stop();
            Shader.SetGlobalFloat("_StoryClock", m_Story.Clock);
        }

        public float StoryFraction => m_StoryActive && m_Story.Current != null && m_Story.Current.Period > 0f ? m_Story.Clock / m_Story.Current.Period : 0f;

        // A fresh narrated scenario has its own retimed cue boundaries.
        // Keep their positions for the lifetime of that run.
        AnatomyCubeStory.Scenario m_TickSource;
        readonly List<float> m_Ticks = new List<float>();
        public List<float> StepMarks()
        {
            var current = m_StoryActive ? m_Story.Current : null;
            if (m_TickSource == current) return m_Ticks;
            m_TickSource = current;
            m_Ticks.Clear();
            if (current != null && current.Period > 0)
                for (int k = 0; k < m_Story.StepCount; k++) m_Ticks.Add(m_Story.StepStart(k) / current.Period);
            return m_Ticks;
        }

        public string PlayerLine
        {
            get
            {
                if (!m_StoryActive) return m_LastStory >= 0 ? "ended  -  REPLAY or pick another" : "pick a sequence above";
                if (VitalsLive) return $"LIVE   real time   {m_Lab?.Title}";
                int k = m_Story.StepAt(m_Story.Clock), n = m_Story.StepCount;
                string state = m_Story.Ended ? "END" : m_Paused ? "PAUSED" : m_VoiceLoading ? "loading voice" : "PLAYING";
                return $"{state}   step {Mathf.Max(k + 1, 0)} / {n}   {m_Story.Clock / Speed:F0} / {m_Story.Current.Period / Speed:F0} s   {Speed:0.#}x" + (StoryLoop ? "   LOOP" : "");
            }
        }

        // ---- narration ------------------------------------------------------------------------

        IEnumerator LoadClips(AnatomyCubeStory.Scenario sc, int speedIdx)
        {
            if (sc == null) yield break;
            if (m_ClipsFor == sc && m_ClipsSpeed == speedIdx) yield break;
            m_VoiceLoading = true;
            int count = 0; foreach (var b in sc.Beats) count = Mathf.Max(count, b.JsonIndex + 1);
            var clips = new AudioClip[count];
            string tag = SpeedTags[speedIdx];
            string baseUri = sc.VoiceBase ?? (string.IsNullOrEmpty(sc.Id) ? null : Uri("voice/" + sc.Id));
            if (baseUri != null)
                foreach (var b in sc.Beats)
                {
                    if (string.IsNullOrEmpty(b.Say)) continue;
                    string u = baseUri + "/" + (tag.Length > 0 ? tag + "/" : "") + b.JsonIndex + ".ogg";
                    using (var req = UnityWebRequestMultimedia.GetAudioClip(u, AudioType.OGGVORBIS))
                    {
                        yield return req.SendWebRequest();
                        if (req.result != UnityWebRequest.Result.Success) continue;
                        var clip = DownloadHandlerAudioClip.GetContent(req);
                        if (clip != null) { clip.name = $"{sc.Id}-{tag}-{b.JsonIndex}"; clips[b.JsonIndex] = clip; }
                    }
                }
            if (m_StorySource != sc) { foreach (var c in clips) if (c != null) Destroy(c); m_VoiceLoading = false; yield break; }
            if (m_Clips != null) foreach (var c in m_Clips) if (c != null) Destroy(c);
            m_Clips = clips; m_ClipsFor = sc; m_ClipsSpeed = speedIdx;
            m_VoiceLoading = false; m_VoiceRestart = true;
            int got = 0; foreach (var c in clips) if (c != null) got++;
            Debug.Log($"[CubeStory] voice {sc.Id} {Speeds[speedIdx]}x: {got} clips");
        }

        AudioClip ClipFor(AnatomyCubeStory.Beat b) =>
            b != null && m_Clips != null && m_ClipsSpeed == m_SpeedIdx && b.JsonIndex < m_Clips.Length ? m_Clips[b.JsonIndex] : null;

        /// <summary>Is the narrator still saying the current sentence?</summary>
        bool Speaking => (m_Voice != null && m_Voice.isPlaying) || AnatomyCubeTts.Speaking;

        /// <summary>Advance the clock: speed-scaled, held while paused, while the voice loads, and
        /// while a sentence is still being spoken at the start of the next narrated step.</summary>
        void PlayerTick(float dt)
        {
            float step = (m_Paused || m_VoiceLoading) ? 0f : dt * Speed;
            if (step > 0f && m_Narration && !m_Muted && !VoiceOff)
            {
                int k = m_Story.StepAt(m_Story.Clock);
                float next = m_Story.StepStart(k + 1);
                if (Speaking && m_Story.Clock + step >= next - 0.002f && k + 1 < m_Story.StepCount)
                {
                    m_HoldClock += dt;
                    if (m_HoldClock < 6f) step = Mathf.Max(0f, next - 0.002f - m_Story.Clock);
                }
                else m_HoldClock = 0f;
            }
            m_Story.Tick(step);
        }

        /// <summary>Speak the step the clock is in, from where the clock is in it (seeking lands mid-sentence).</summary>
        void Narrate()
        {
            if (!m_Narration || m_Voice == null || m_Paused || m_VoiceLoading) return;
            int k = m_Story.StepAt(m_Story.Clock);
            if (k == m_VoiceStep && !m_VoiceRestart) return;
            m_VoiceStep = k; m_VoiceRestart = false;
            m_Voice.Stop(); AnatomyCubeTts.Stop();
            var b = m_Story.StepBeat(k);
            if (b == null || m_Story.Ended) return;
            float into = (m_Story.Clock - b.Start) / Speed;   // story seconds -> clip seconds at this speed
            var clip = ClipFor(b);
            if (clip != null)
            {
                if (into < clip.length - 0.1f) { m_Voice.clip = clip; m_Voice.time = Mathf.Max(0f, into); m_Voice.Play(); }
            }
            else if (into < 0.6f && !m_Muted && !VoiceOff) AnatomyCubeTts.Speak(b.Say, Speed);   // AI sequences without clips
        }

        // ---- captions beside the model, callouts, stimuli -----------------------------------

        TextMeshPro[] m_Callouts;
        LineRenderer[] m_Leaders;
        LineRenderer[] m_Stim;
        Material m_AddMat;

        /// <summary>
        /// The caption column: to the viewer's side of the body, never over it. The column sits
        /// beyond the body's half width plus a margin, at head height, facing the viewer.
        /// </summary>
        Vector3 CaptionAnchor(out Quaternion facing, out Vector3 right)
        {
            var cam = Camera.main;
            Vector3 eye = cam != null ? cam.transform.position : new Vector3(0f, 1.6f, 0f);
            Vector3 centre = BodyCentre;
            Vector3 toBody = Vector3.ProjectOnPlane(centre - eye, Vector3.up);
            if (toBody.sqrMagnitude < 1e-4f) toBody = Vector3.forward;
            toBody.Normalize();
            right = Vector3.Cross(Vector3.up, toBody);
            float half = Mathf.Max(m_BodyMax.x - m_BodyMin.x, m_BodyMax.z - m_BodyMin.z) * 0.5f * BodyScale;
            Vector3 p = centre + right * (half + 0.32f) + Vector3.up * (0.35f * BodyScale);
            // Zoomed: the caption and the STEPS strip sit right of the viewer box, so the three never
            // land on each other (round 5: "when you spawn these, they should not be colliding").
            if (StoryZoomed && m_Viewer != null && m_Viewer.gameObject.activeInHierarchy)
            {
                // Round 11: the caption always sits right of box 3's place - shown or not - so nothing moves when the
                // number of boxes changes.
                Vector3 b3 = Box3Slot();
                Vector3 toB3 = Vector3.ProjectOnPlane(b3 - eye, Vector3.up).normalized;
                Vector3 vr = Vector3.Cross(Vector3.up, toB3);
                p = b3 + vr * (Box3Edge * 0.5f + BoxGap + StepW + 0.03f) + Vector3.up * (RemoteEdge * 0.5f);
                p.y = Mathf.Clamp(p.y, eye.y - 0.45f, eye.y + 0.1f);
                right = vr;
            }
            p.y = Mathf.Clamp(p.y, eye.y - 0.45f, eye.y + 0.1f);
            facing = Quaternion.LookRotation(p - eye, Vector3.up);
            return p;
        }

        void SetStoryLabel()
        {
            // Video export: the subtitles carry the words; only the stimuli stay in the world.
            if (m_VideoMode) { if (m_StoryLabel != null && m_StoryLabel.gameObject.activeSelf) m_StoryLabel.gameObject.SetActive(false); HideCallouts(); UpdateStimuli(); return; }
            if (m_StoryLabel == null)
            {
                var go = new GameObject("Story caption");
                m_StoryLabel = go.AddComponent<TextMeshPro>();
                m_StoryLabel.fontSize = 0.24f; m_StoryLabel.alignment = TextAlignmentOptions.TopLeft;
                m_StoryLabel.rectTransform.sizeDelta = new Vector2(0.62f, 0.6f);
                m_StoryLabel.rectTransform.pivot = new Vector2(0f, 1f);
                m_StoryLabel.textWrappingMode = TextWrappingModes.Normal; m_StoryLabel.richText = true;
                // Round 9 (owner: the text "is overlapping with another text ... vagus afferents also report ... not shown"):
                // long captions ran out of their 0.62 x 0.6 m box onto the labels below. Shrink to fit the box instead.
                m_StoryLabel.enableAutoSizing = true; m_StoryLabel.fontSizeMax = 0.24f; m_StoryLabel.fontSizeMin = 0.13f;
                m_StoryLabel.overflowMode = TextOverflowModes.Truncate;
                m_StoryLabel.color = new Color(.92f, .97f, 1f);
            }
            var sc = m_StorySource;
            m_StoryLabel.gameObject.SetActive(m_StoryActive && sc != null);
            if (!m_StoryActive || sc == null) { HideCallouts(); HideStimuli(); return; }
            var p = CaptionAnchor(out var facing, out _);
            // SENSORS / IMPLANTS (0.2.45): the side text carries the instrument's explanation and its live readings (owner: "make
            // it appear as a side text ... bigger"); LIVE has no step strip and no callouts (they flashed with every beat).
            if (m_Lab != null)
            {
                if (VitalsLive) { if (m_Steps != null) m_Steps.gameObject.SetActive(false); HideCallouts(); }
                else { if (StoryPointers) UpdateCallouts(p, facing); else HideCallouts(); UpdateSteps(p, facing); }
                UpdateStimuli();
                if (Time.unscaledTime < m_CaptionNext && m_Story.StepAt(m_Story.Clock) == m_CaptionStep) return;
                m_CaptionStep = m_Story.StepAt(m_Story.Clock); m_CaptionNext = Time.unscaledTime + 0.25f;
                string head = VitalsLive ? "<color=#7FFF9F>LIVE</color>  <size=70%>" + m_Lab.LiveHint + "</size>"
                    : $"<size=60%><alpha=#99>step {Mathf.Max(m_CaptionStep + 1, 0)} of {m_Story.StepCount}<alpha=#FF></size>\n<size=85%>{AnatomyLibrary.Ascii(m_Story.Caption, 220)}</size>";
                m_StoryLabel.text = $"<b>{sc.Title}</b>\n{head}\n<size=70%>{m_Lab.SideText()}</size>";
                return;
            }
            m_StoryLabel.transform.SetPositionAndRotation(p, facing);
            int k = m_Story.StepAt(m_Story.Clock);
            // Round 7 (FPS dips mid-sequence): the caption's rich text was rebuilt every frame (its real-time
            // clock changes each frame) - a long TextMeshPro rebuild on the Quest's CPU. Now at most 5 times a
            // second, and at once when the step changes.
            bool rebuild = k != m_CaptionStep || Time.unscaledTime >= m_CaptionNext || m_Story.Ended != m_CaptionEnded;
            if (!rebuild) { if (StoryPointers) UpdateCallouts(p, facing); else HideCallouts(); UpdateSteps(p, facing); UpdateStimuli(); return; }
            m_CaptionStep = k; m_CaptionNext = Time.unscaledTime + 0.2f; m_CaptionEnded = m_Story.Ended;
            string now = AnatomyLibrary.Ascii(string.Join(", ", m_Story.ActiveNames(5)), 160);
            string cat = sc.Category == "treatments" ? "\n<size=55%>TREATMENTS - educational examples only</size>" : sc.Category == "condition" ? "\n<size=55%><color=#FFB37A>CONDITION - educational only, not medical advice</color></size>" : "";
            string ai = sc.FromAi ? "\n<size=55%><color=#C9A6FF>AI-generated - may contain errors</color></size>" : "";
            string missing = m_Story.Missing.Count > 0 ? $"\n<size=52%><color=#FFC34D>not included in this app: {AnatomyLibrary.Ascii(string.Join(", ", m_Story.Missing), 160)}</color></size>" : "";
            string end = m_Story.Ended ? "\n<size=70%><color=#9FE8FF>END  -  REPLAY or NEXT on the panel</color></size>" : "";
            // Round 11 (owner: "ciliary muscles missing - flag missing assets visibly and list them"): what the atlas does not have
            // for this sequence, in amber near the top - the note's "not modelled" sentences and the running step's own remarks.
            string gaps = ModelGaps(sc);
            string gapLine = gaps.Length > 0 ? $"\n<size=58%><color=#FFC34D>NOT IN THE MODEL: {AnatomyLibrary.Ascii(gaps, 200)}</color></size>" : "";
            m_StoryLabel.text = $"<b>{sc.Title}</b>{cat}{ai}\n<size=60%><alpha=#99>step {Mathf.Max(k + 1, 0)} of {m_Story.StepCount}<alpha=#FF></size>" +
                                gapLine +
                                $"\n<size=82%>{AnatomyLibrary.Ascii(m_Story.Caption, 220)}</size>" +
                                (now.Length > 0 ? $"\n<size=58%><color=#FFFFFF>lit now: {now}</color></size>" : "") +
                                FlowGraph(k) +
                                $"\n<size=50%><alpha=#AA>{AnatomyLibrary.Ascii(sc.Note, 260)}</size>" + missing + end;
            if (StoryPointers) UpdateCallouts(p, facing); else HideCallouts();
            UpdateSteps(p, facing);
            UpdateStimuli();
        }

        int m_CaptionStep = -99; float m_CaptionNext; bool m_CaptionEnded;

        /// <summary>POINTERS (round 5): the yellow callouts with their leader lines to the lit parts; on by default.</summary>
        public bool StoryPointers = true;

        // ---- STEPS strip (round 5, owner: "if a person clicked on one of its steps, the video goes to that
        // step ... like a video, the multiple steps, and the person just selects that to continue from there") ----
        AnatomyCubeMenu m_Steps; AnatomyCubeStory.Scenario m_StepsFor;
        const float StepRowH = 0.026f, StepW = 0.17f;

        void UpdateSteps(Vector3 column, Quaternion facing)
        {
            var run = m_Story.Current;
            if (run == null || !m_StoryActive) { if (m_Steps != null) m_Steps.gameObject.SetActive(false); return; }
            if (m_StepsFor != run || m_Steps == null)
            {
                if (m_Steps != null) Destroy(m_Steps.gameObject);
                m_StepsFor = run;
                int n = m_Story.StepCount;
                float h = 0.03f + n * StepRowH;
                m_Steps = AnatomyCubeMenu.Create(StepW, h);
                m_Steps.gameObject.name = "Cube steps";
                m_Steps.LiveLine(() => "<b>STEPS</b>  <alpha=#88>press one to jump", h / 2 - 0.012f, 0.0068f, 0.018f, new Color(.75f, .9f, 1f));
                for (int k = 0; k < n; k++)
                {
                    int kk = k;
                    string name = StepName(m_Story.StepBeat(k));
                    var b = m_Steps.Add($"{k + 1}  {name}", 0f, h / 2 - 0.03f - k * StepRowH, StepW - 0.014f,
                        () => { SeekStory(m_Story.StepStart(kk) + 0.01f); if (m_Story.Ended || m_Paused) m_Paused = false; },
                        () => m_Story.StepAt(m_Story.Clock) == kk, null, StepRowH - 0.003f, AnatomyCubeMenu.Kind.Choice);
                    b.Tip = AnatomyLibrary.Ascii(m_Story.StepBeat(k)?.Say ?? name, 200);
                }
            }
            if (!m_Steps.gameObject.activeSelf) m_Steps.gameObject.SetActive(true);
            // Just left of the caption column, top aligned, facing the eyes.
            var cam = Camera.main; Vector3 eye = cam != null ? cam.transform.position : column - facing * Vector3.forward;
            Vector3 at = column + facing * new Vector3(-StepW * 0.5f - 0.03f, -m_Steps.Height * 0.5f, 0f);
            m_Steps.transform.SetPositionAndRotation(at, Quaternion.LookRotation(at - eye, Vector3.up));
        }

        static string StepName(AnatomyCubeStory.Beat bt)
        {
            if (bt == null) return "";
            if (!string.IsNullOrEmpty(bt.Callout)) return AnatomyLibrary.Ascii(bt.Callout, 22);
            if (bt.Match == null || bt.Match.Length == 0) return "";
            string n = bt.Match[0].TrimStart('~');
            int cut = n.IndexOf(" ("); if (cut > 0) n = n.Substring(0, cut);
            if (n.EndsWith(".r") || n.EndsWith(".l")) n = n.Substring(0, n.Length - 2);
            return AnatomyLibrary.Ascii(n, 22);
        }

        /// <summary>TIMING on: the real-time clock and the timing plot in the caption (round 4).</summary>
        public bool StoryTiming = true;

        public static string RealTime(float s) =>
            s < 0.01f ? $"{s * 1000f:0.0} ms" : s < 1f ? $"{s * 1000f:0} ms" : s < 120f ? $"{s:0.#} s" : s < 7200f ? $"{s / 60f:0.#} min" : $"{s / 3600f:0.#} h";

        /// <summary>
        /// Real time in the body now: interpolated between the real times of the stages around the
        /// story clock (each stage's real time is when it happens after the stimulus). -1 when none.
        /// </summary>
        public float RealNow()
        {
            var run = m_Story.Current; if (run == null) return -1f;
            float t = m_Story.Clock; int prev = -1, next = -1;
            for (int i = 0; i < run.Beats.Length; i++)
            {
                if (run.Beats[i].Real < 0f) continue;
                if (run.Beats[i].Start <= t) prev = i; else { next = i; break; }
            }
            if (prev < 0) return next >= 0 ? 0f : -1f;
            var a = run.Beats[prev];
            if (next < 0) return a.Real;
            var b = run.Beats[next];
            float f = Mathf.Clamp01((t - a.Start) / Mathf.Max(b.Start - a.Start, 1e-3f));
            return Mathf.Lerp(a.Real, b.Real, f);
        }

        /// <summary>
        /// The whole chain at a glance (round 4, owner: "show the flow graph ... very simple explanation"):
        /// each step as a short label, joined by arrows, the current one lit, past ones faded.
        /// </summary>
        string FlowGraph(int current)
        {
            var run = m_Story.Current; if (run == null) return "";
            bool timing = StoryTiming;
            float maxReal = 0f; foreach (var bt in run.Beats) maxReal = Mathf.Max(maxReal, bt.Real);
            timing &= maxReal > 0f;
            float now = timing ? RealNow() : -1f;
            var sb = new System.Text.StringBuilder(timing ? $"\n<size=62%><color=#7FE3FF><b>REAL TIME  {RealTime(Mathf.Max(0f, now))}</b> after the start  <alpha=#99>(approx.)</color></size>" : "");
            sb.Append(timing ? "\n<size=50%><b>FLOW  and when it happens</b>\n" : "\n<size=50%><b>FLOW</b>\n");
            string last = null; int shown = 0;
            for (int i = 0; i < run.Beats.Length; i++)
            {
                var m = run.Beats[i].Match; if (m == null || m.Length == 0) continue;
                string n = m[0].TrimStart('~');
                int cut = n.IndexOf(" ("); if (cut > 0) n = n.Substring(0, cut);
                if (n.EndsWith(".r") || n.EndsWith(".l")) n = n.Substring(0, n.Length - 2);
                if (m.Length > 1) n += " +";
                if (n.Length > 30) n = n.Substring(0, 28) + "..";
                if (n == last) continue;
                last = n;
                string col = i == current ? "<color=#FFFFFF>> " : i < current ? "<alpha=#77>" : "<alpha=#BB>";
                sb.Append(shown > 0 ? "  -> " : "     ").Append(col).Append(AnatomyLibrary.Ascii(n, 40));
                if (timing && run.Beats[i].Real >= 0f)
                {
                    // A small timing plot: a bar proportional to the stage's real time.
                    int bars = Mathf.Clamp(Mathf.RoundToInt(run.Beats[i].Real / maxReal * 12f), 0, 12);
                    sb.Append("  <alpha=#99>").Append(new string('|', bars)).Append(' ').Append(RealTime(run.Beats[i].Real));
                }
                sb.Append(i == current ? "</color>" : "<alpha=#FF>").Append('\n');
                shown++;
            }
            return sb.Append("</size>").ToString();
        }

        /// <summary>Callouts sit in the caption column below the caption, each with a leader line to its structure.</summary>
        readonly Rect[] m_StoryLabelAreas = new Rect[8];

        // Project the whole figure rather than offsetting a name slightly from its anatomical landmark.
        static Rect StoryProjectBox(Camera cam, Matrix4x4 matrix, Bounds bounds)
        {
            Vector2 min = new Vector2(float.PositiveInfinity, float.PositiveInfinity), max = -min;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? bounds.min.x : bounds.max.x,
                                         (i & 2) == 0 ? bounds.min.y : bounds.max.y,
                                         (i & 4) == 0 ? bounds.min.z : bounds.max.z);
                Vector3 v = cam.WorldToViewportPoint(matrix.MultiplyPoint3x4(corner));
                if (v.z <= cam.nearClipPlane) continue;
                min = Vector2.Min(min, v); max = Vector2.Max(max, v);
            }
            return min.x <= max.x ? Rect.MinMaxRect(min.x, min.y, max.x, max.y) : new Rect(-2f, -2f, 0f, 0f);
        }

        bool StoryPlaceName(Camera cam, Vector3 target, TextMeshPro text, int occupied, out Vector3 endpoint)
        {
            endpoint = target;
            Vector3 p = cam.WorldToViewportPoint(target);
            if (p.z <= cam.nearClipPlane || p.x < 0f || p.x > 1f || p.y < 0f || p.y > 1f) return false;
            const float gap = .012f;
            float width = Mathf.Min(.3f, text.preferredWidth + .007f);
            Vector3 projected = cam.WorldToViewportPoint(target + cam.transform.right * width + cam.transform.up * .052f);
            Vector2 size = new Vector2(Mathf.Abs(projected.x - p.x), Mathf.Abs(projected.y - p.y));
            if (size.x > .95f || size.y > .95f) return false;
            Vector2 best = default;
            float cost = float.PositiveInfinity;
            void Try(float x, float y)
            {
                var at = new Vector2(Mathf.Clamp(x, .018f + size.x / 2f, .982f - size.x / 2f),
                                     Mathf.Clamp(y, .018f + size.y / 2f, .982f - size.y / 2f));
                var rect = new Rect(at - size / 2f, size);
                for (int i = 0; i < occupied; i++) if (rect.Overlaps(m_StoryLabelAreas[i])) return;
                float c = (at - (Vector2)p).sqrMagnitude;
                if (c < cost) { cost = c; best = at; }
            }
            for (int i = 0; i < occupied; i++)
            {
                var rect = m_StoryLabelAreas[i];
                float left = rect.xMin - size.x / 2f - gap, right = rect.xMax + size.x / 2f + gap;
                for (int j=0;j<4;j++)
                {
                    float d=(j+.75f)*size.y;
                    Try(left,p.y+d); Try(right,p.y+d);
                    Try(left,p.y-d); Try(right,p.y-d);
                }
            }
            if (float.IsPositiveInfinity(cost)) return false;
            var placed = new Rect(best - size / 2f, size);
            m_StoryLabelAreas[occupied] = placed;
            text.transform.SetPositionAndRotation(cam.ViewportToWorldPoint(new Vector3(best.x, best.y, p.z)), cam.transform.rotation);
            endpoint = cam.ViewportToWorldPoint(new Vector3(Mathf.Clamp(p.x, placed.xMin, placed.xMax), best.y, p.z));
            return true;
        }

        void UpdateCallouts(Vector3 column, Quaternion facing)
        {
            if (m_Callouts == null)
            {
                m_Callouts = new TextMeshPro[3]; m_Leaders = new LineRenderer[3];
                for (int i = 0; i < 3; i++)
                {
                    var go = new GameObject("Callout " + i);
                    var t = go.AddComponent<TextMeshPro>();
                    t.fontSize = .20f; t.alignment = TextAlignmentOptions.Center; t.color = Color.white;
                    t.rectTransform.sizeDelta = new Vector2(.3f, .052f); t.rectTransform.pivot = new Vector2(.5f, .5f);
                    t.enableAutoSizing = true; t.fontSizeMin = .14f; t.fontSizeMax = .20f;
                    t.textWrappingMode = TextWrappingModes.Normal; t.overflowMode = TextOverflowModes.Ellipsis;
                    m_Callouts[i] = t;
                    m_Leaders[i] = NewLine("Callout leader " + i, 0.0012f);
                }
            }
            var cam = Camera.main;
            if (cam == null) { HideCallouts(); return; }
            int occupied = 0;
            m_StoryLabelAreas[occupied++] = StoryProjectBox(cam, BodyT.localToWorldMatrix, new Bounds((m_BodyMin + m_BodyMax) / 2f, m_BodyMax - m_BodyMin));
            if (StoryZoomed && m_Viewer != null)
                m_StoryLabelAreas[occupied++] = StoryProjectBox(cam, Matrix4x4.identity, new Bounds(m_Viewer.position, Vector3.one * RemoteEdge));
            if (SubCubeShown)
                m_StoryLabelAreas[occupied++] = StoryProjectBox(cam, Matrix4x4.identity, new Bounds(SubCubeCentre, Vector3.one * Box3Edge));
            m_StoryLabelAreas[occupied++] = StoryProjectBox(cam, Matrix4x4.TRS(column, facing, Vector3.one),
                new Bounds(new Vector3(.31f, -.3f, 0f), new Vector3(.62f, .6f, .001f)));
            int n = 0;
            foreach (int b in m_Story.Live)
            {
                var bt = m_Story.Current.Beats[b];
                if (bt.Circulation && (n>0 || m_Story.Clock>bt.Start+(bt.End-bt.Start)/1.12f)) continue;
                if (string.IsNullOrEmpty(bt.Callout) || m_Story.BeatIds(b).Count == 0 || m_Story.Clock > bt.End || n >= 3) continue;
                var t = m_Callouts[n];
                Vector3 target = bt.Circulation ? BodyT.TransformPoint(m_Story.BoundsOf(m_Story.BeatIds(b)[0]).center)
                    : StoryWorldBoxed(m_Story.BeatCentre(b));
                if (t.text != bt.Callout) t.text = bt.Callout;
                if (!StoryPlaceName(cam, target, t, occupied + n, out var end)) continue;
                t.gameObject.SetActive(true);
                var lr = m_Leaders[n]; lr.enabled = true;
                var gap=cam.transform.InverseTransformVector(end-target);
                float d=Mathf.Min(Mathf.Abs(gap.y),Mathf.Abs(gap.x)*.85f);
                var bend=target+cam.transform.TransformVector(new Vector3(Mathf.Sign(gap.x)*d,Mathf.Sign(gap.y)*d,0));
                lr.positionCount=4;
                lr.SetPosition(0,end);
                lr.SetPosition(1,bend+cam.transform.up*(gap.y-Mathf.Sign(gap.y)*d));
                lr.SetPosition(2,bend); lr.SetPosition(3,target);
                lr.startColor = new Color(1f, 1f, 1f, .85f); lr.endColor = new Color(1f, 1f, 1f, .3f);
                n++;
            }
            for (int i = n; i < 3; i++) { m_Callouts[i].gameObject.SetActive(false); m_Leaders[i].enabled = false; }
        }

        static readonly string[] GapWords = { "not modelled", "not modeled", "not in the model", "not shown", "not in this atlas" };

        /// <summary>The parts this sequence explains that the atlas does not have: the note's sentences that say so, and the
        /// running steps' callouts that say so.</summary>
        string ModelGaps(AnatomyCubeStory.Scenario sc)
        {
            var parts = new List<string>();
            foreach (var sentence in (sc.Note ?? "").Split('.'))
            {
                string t = sentence.Trim(); string l = t.ToLowerInvariant();
                foreach (var w in GapWords) if (l.Contains(w)) { parts.Add(t); break; }
            }
            foreach (int b in m_Story.Live)
            {
                string c = m_Story.Current.Beats[b].Callout; if (string.IsNullOrEmpty(c)) continue;
                string l = c.ToLowerInvariant();
                foreach (var w in GapWords) if (l.Contains(w) && !parts.Contains(c)) { parts.Add(c); break; }
            }
            return string.Join("; ", parts);
        }

        void HideCallouts()
        {
            if (m_Callouts == null) return;
            for (int i = 0; i < 3; i++) { m_Callouts[i].gameObject.SetActive(false); m_Leaders[i].enabled = false; }
        }

        LineRenderer NewLine(string name, float width)
        {
            if (m_AddMat == null) m_AddMat = new Material(Shader.Find("Sprites/Default")) { name = "Cube lines" };
            var go = new GameObject(name);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true; lr.positionCount = 2; lr.widthMultiplier = width; lr.numCapVertices = 1;
            lr.shadowCastingMode = ShadowCastingMode.Off; lr.receiveShadows = false; lr.sharedMaterial = m_AddMat;
            lr.enabled = false;
            return lr;
        }

        const int StimLines = 12;

        /// <summary>
        /// External stimuli, a dozen line renderers at most: light rays that bend at the lens and
        /// cross to an inverted image on the retina, sound wavefronts narrowing into the ear,
        /// particles landing on skin. Positions are a few vectors a frame; nothing per vertex.
        /// </summary>
        void UpdateStimuli()
        {
            if (m_Stim == null) { m_Stim = new LineRenderer[StimLines]; for (int i = 0; i < StimLines; i++) m_Stim[i] = NewLine("Stimulus " + i, 0.0016f); }
            int used = 0;
            foreach (int b in m_Story.Live)
            {
                var bt = m_Story.Current.Beats[b]; var st = bt.Stimulus;
                if (st == null || m_Story.Clock > bt.End + bt.Tail) continue;
                int to = m_Story.ResolveOne(st.To, bt.Side), via = m_Story.ResolveOne(st.Via, bt.Side);
                if (to == 0) continue;
                Vector3 pt = m_Story.CentroidOf(to, Vector3.zero), pv = via > 0 ? m_Story.CentroidOf(via, pt) : pt;
                Vector3 dir = st.From.sqrMagnitude > 1.5f ? st.From.normalized : st.From.normalized;
                float dist = st.From.sqrMagnitude > 1.5f ? st.From.magnitude : st.Distance;
                Vector3 p0 = pv + dir * dist;
                float t = (m_Story.Clock - bt.Start), fade = m_Story.Clock > bt.End ? Mathf.Clamp01(1f - (m_Story.Clock - bt.End) / Mathf.Max(bt.Tail, 0.01f)) : 1f;
                Vector3 side1 = Vector3.Cross(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up).normalized, side2 = Vector3.Cross(dir, side1);
                var c = st.Color;
                if (st.Kind == "rays")
                {
                    // Round 16: one 3D beam (AnatomyCubeBeam) - parallel to the lens, then focused on the back of the eye.
                    Vector3 axis = (pt - pv).sqrMagnitude > 1e-8f ? (pt - pv).normalized : -dir;
                    var rb = m_Story.BoundsOf(to); float far = 0f;
                    for (int i = 0; i < 8; i++)
                    {
                        var q = rb.center + Vector3.Scale(rb.extents, new Vector3((i & 1) * 2 - 1, ((i >> 1) & 1) * 2 - 1, ((i >> 2) & 1) * 2 - 1));
                        far = Mathf.Max(far, Vector3.Dot(q - pv, axis));
                    }
                    Vector3 focus = pv + axis * Mathf.Max(far * 0.9f, 0.004f);
                    float prog = Mathf.Clamp01(t * st.Speed / Mathf.Max(dist, 0.05f));
                    QueueBeam(p0, pv, focus, 0.0045f, prog, fade, c);
                    continue;
                }
                for (int k = 0; k < st.Count && used < StimLines; k++, used++)
                {
                    var lr = m_Stim[used]; lr.enabled = true;
                    float a = k * Mathf.PI * 2f / st.Count;
                    if (st.Kind == "rays")
                    {
                        // Parallel rays, bent at the lens, crossing to the opposite side of the retina.
                        Vector3 off = (side1 * Mathf.Cos(a) + side2 * Mathf.Sin(a)) * 0.011f * (k == 0 ? 0f : 1f);
                        float prog = Mathf.Clamp01(t * st.Speed / Mathf.Max(dist, 0.05f));
                        Vector3 A = p0 + off, B = pv + off * 0.9f, C = pt - off * 0.45f;
                        lr.positionCount = 3; lr.widthMultiplier = 0.0012f;
                        Vector3 head = prog < 0.8f ? Vector3.Lerp(A, B, prog / 0.8f) : Vector3.Lerp(B, C, (prog - 0.8f) / 0.2f);
                        lr.SetPosition(0, StoryWorld(A));
                        lr.SetPosition(1, StoryWorld(prog < 0.8f ? head : B));
                        lr.SetPosition(2, StoryWorld(prog < 0.8f ? head : head));
                        float pulse = 0.65f + 0.35f * Mathf.Sin(m_Story.Clock * 6f + k);
                        lr.startColor = new Color(c.r, c.g, c.b, 0.25f * fade); lr.endColor = new Color(c.r, c.g, c.b, 0.95f * fade * pulse);
                    }
                    else if (st.Kind == "wave")
                    {
                        // Wavefronts travelling in and narrowing into the canal.
                        float q = Mathf.Repeat(t * st.Speed / Mathf.Max(dist, 0.05f) + k / (float)st.Count, 1f);
                        Vector3 centre = Vector3.Lerp(p0, pt, q);
                        float r = Mathf.Lerp(0.06f, 0.006f, q);
                        const int seg = 20;
                        lr.positionCount = seg + 1; lr.widthMultiplier = 0.0014f;
                        for (int s = 0; s <= seg; s++)
                        {
                            float w = s * Mathf.PI * 2f / seg;
                            lr.SetPosition(s, StoryWorld(centre + (side1 * Mathf.Cos(w) + side2 * Mathf.Sin(w)) * r));
                        }
                        float al = Mathf.Sin(Mathf.PI * q) * fade;
                        lr.startColor = lr.endColor = new Color(c.r, c.g, c.b, al);
                    }
                    else
                    {
                        // Particles drifting in and landing.
                        float q = Mathf.Repeat(t * st.Speed / Mathf.Max(dist, 0.05f) + k / (float)st.Count, 1f);
                        Vector3 jit = (side1 * Mathf.Cos(a * 2.3f) + side2 * Mathf.Sin(a * 1.7f)) * 0.018f;
                        Vector3 pos = Vector3.Lerp(p0 + jit, pt + jit * 0.15f, q);
                        lr.positionCount = 2; lr.widthMultiplier = 0.004f;
                        lr.SetPosition(0, StoryWorld(pos)); lr.SetPosition(1, StoryWorld(pos - dir * 0.006f));
                        lr.startColor = lr.endColor = new Color(c.r, c.g, c.b, Mathf.Sin(Mathf.PI * q) * fade);
                    }
                }
            }
            for (int i = used; i < StimLines; i++) m_Stim[i].enabled = false;
        }

        void HideStimuli() { if (m_Stim != null) foreach (var l in m_Stim) l.enabled = false; ClearBeams(); }

        // ---- focus: bring a part to the viewer -----------------------------------------------

        bool m_FocusSaved; Vector3 m_SavedPos; Quaternion m_SavedRot; float m_SavedScale;
        Vector3 m_FocusPos; Quaternion m_FocusRot; float m_FocusScale; float m_FocusT = -1f;

        /// <summary>
        /// Turn the body so the part's outer side faces the viewer, scale it to Zoom x real size and
        /// bring it 0.6 m in front of the eyes. Eased over a second; undone when the sequence stops.
        /// </summary>
        void BeginFocus(AnatomyCubeStory.Beat b)
        {
            var f = b.Focus; if (f == null || m_Body == null) return;
            int id = m_Story.ResolveOne(f.Structure, b.Side);
            if (id == 0) return;
            if (!m_FocusSaved) { m_FocusSaved = true; m_SavedPos = m_Body.position; m_SavedRot = m_Body.rotation; m_SavedScale = m_Body.localScale.x; }
            var cam = Camera.main;
            Vector3 eye = cam != null ? cam.transform.position : new Vector3(0f, 1.6f, 0f);
            Vector3 fwd = cam != null ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized : Vector3.forward;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            Vector3 c = m_Story.CentroidOf(id, Vector3.zero);
            Vector3 outward = new Vector3(c.x, 0f, c.z - (m_BodyMin.z + m_BodyMax.z) * 0.5f);
            if (outward.magnitude < 0.03f) outward = Vector3.forward;
            outward.Normalize();
            // Body rotation R with R * outward = -fwd (toward the viewer).
            float yaw = Mathf.Atan2(outward.x, outward.z) * Mathf.Rad2Deg;
            m_FocusRot = Quaternion.LookRotation(-fwd, Vector3.up) * Quaternion.Euler(0f, -yaw, 0f);
            if (!float.IsNaN(b.Turn)) m_FocusRot = Quaternion.LookRotation(-fwd, Vector3.up) * Quaternion.Euler(0f, b.Turn, 0f);
            m_FocusScale = f.Zoom;
            Vector3 targetWorld = eye + fwd * 0.6f - Vector3.up * 0.12f;
            m_FocusPos = targetWorld - m_FocusRot * (c * m_FocusScale);
            m_FocusT = 0f;
        }

        void UpdateFocus(float dt)
        {
            if (m_FocusT < 0f || m_Body == null) return;
            m_FocusT = Mathf.Min(1f, m_FocusT + dt / 1.1f);
            float e = Mathf.SmoothStep(0f, 1f, m_FocusT);
            m_Body.SetPositionAndRotation(Vector3.Lerp(m_Body.position, m_FocusPos, e), Quaternion.Slerp(m_Body.rotation, m_FocusRot, e));
            m_Body.localScale = Vector3.one * Mathf.Lerp(m_Body.localScale.x, m_FocusScale, e);
            if (m_FocusT >= 1f) m_FocusT = -1f;
        }

        void EndFocus()
        {
            m_FocusT = -1f;
            if (!m_FocusSaved || m_Body == null) return;
            m_Body.SetPositionAndRotation(m_SavedPos, m_SavedRot); m_Body.localScale = Vector3.one * m_SavedScale;
            m_FocusSaved = false;
        }

        /// <summary>A step's lens: move the lens to the part, shape and style it, and draw the full-resolution anatomy in it.</summary>
        void BeginStoryLens(AnatomyCubeStory.Beat b)
        {
            var l = b.Lens; if (l == null) return;
            int sh = System.Array.IndexOf(ShapeNames, (l.Shape ?? "").ToUpperInvariant());
            if (sh >= 0) SetShape((Shape)sh);
            int st = System.Array.FindIndex(StyleNames, x => x.Replace("-", "") == (l.Style ?? "").ToUpperInvariant().Replace("-", ""));
            if (st >= 0) SetStyle(st);
            if (l.Size > 0.02f) { RequestedSize = Mathf.Clamp(l.Size, MinSize, MaxSize); m_Size = RequestedSize; }
            int id = m_Story.ResolveOne(l.Focus, b.Side);
            if (id > 0) m_Cube.position = BodyT.TransformPoint(m_Story.CentroidOf(id, Vector3.zero));
            m_StoryLens = true;
        }

        bool m_StoryLens;

        /// <summary>Per-step effects that act once, when the step starts: focus, lens, dimming target.</summary>
        void StoryStarts()
        {
            foreach (var b in m_Story.Started)
            {
                if (b.Focus != null) BeginFocus(b);
                if (b.Lens != null) BeginStoryLens(b);
            }
            // Dimming follows the narrated step (isolate = strong dim).
            var sb = m_Story.StepBeat(m_Story.StepAt(m_Story.Clock));
            float want = sb != null && sb.Dim >= 0f ? sb.Dim : sb != null && sb.Focus != null && sb.Focus.Isolate ? 0.92f : m_Story.Current.Dim;
            if (m_Story.Ended) want *= 0.6f;
            m_StoryDim = Mathf.MoveTowards(m_StoryDim, want, Time.unscaledDeltaTime * 1.5f);
            Shader.SetGlobalFloat("_StoryDim", m_StoryDim);
        }
        float m_StoryDim;

        /// <summary>A point ON a structure's mesh at fraction t along an axis (top-to-bottom for y,
        /// right-to-left for x, front-to-back for z): the mean of its vertices in that slab.</summary>
        Vector3 RegionPoint(int id, int axis, float t)
        {
            var bb = m_Story.BoundsOf(id);
            if (axis < 0) { var sz = bb.size; axis = sz.x >= sz.y && sz.x >= sz.z ? 0 : sz.y >= sz.z ? 1 : 2; }
            float hi = bb.max[axis], lo = bb.min[axis], target = Mathf.Lerp(hi, lo, Mathf.Clamp01(t)), slab = (hi - lo) * 0.04f + 0.002f;
            Vector3 sum = Vector3.zero; int n = 0;
            for (int s = 0; s < StorySystemCount; s++)
            {
                var sd = StoryDetail(s); var bytes = sd.Bytes;
                for (int i = 0; i < sd.Chunks.Length; i++)
                {
                    if (System.Array.IndexOf(sd.ChunkIds[i], (ushort)id) < 0) continue;
                    var c = sd.Chunks[i]; Vector3 ext = (c.Max - c.Min) / 65535f;
                    for (int v = 0; v < c.Verts; v++)
                    {
                        int o = (int)c.VertOff + v * Stride;
                        if ((bytes[o + 6] | (bytes[o + 7] << 8)) != id) continue;
                        var p = new Vector3(c.Min.x + (bytes[o] | (bytes[o + 1] << 8)) * ext.x, c.Min.y + (bytes[o + 2] | (bytes[o + 3] << 8)) * ext.y,
                                            c.Min.z + (bytes[o + 4] | (bytes[o + 5] << 8)) * ext.z);
                        if (Mathf.Abs(p[axis] - target) <= slab) { sum += p; n++; }
                    }
                }
            }
            return n > 0 ? sum / n : bb.center;
        }

        /// <summary>Fraction of a structure's vertices a step's region lights (mask > 0.5): the localisation test.</summary>
        public float RegionFraction(int id, Vector4 region, float falloff)
        {
            int inside = 0, total = 0;
            for (int s = 0; s < StorySystemCount; s++)
            {
                var sd = StoryDetail(s); var bytes = sd.Bytes;
                for (int i = 0; i < sd.Chunks.Length; i++)
                {
                    if (System.Array.IndexOf(sd.ChunkIds[i], (ushort)id) < 0) continue;
                    var c = sd.Chunks[i]; Vector3 ext = (c.Max - c.Min) / 65535f;
                    for (int v = 0; v < c.Verts; v++)
                    {
                        int o = (int)c.VertOff + v * Stride;
                        if ((bytes[o + 6] | (bytes[o + 7] << 8)) != id) continue;
                        var p = new Vector3(c.Min.x + (bytes[o] | (bytes[o + 1] << 8)) * ext.x, c.Min.y + (bytes[o + 2] | (bytes[o + 3] << 8)) * ext.y,
                                            c.Min.z + (bytes[o + 4] | (bytes[o + 5] << 8)) * ext.z);
                        total++;
                        float d = (p - (Vector3)region).magnitude;
                        // Same mask as the shader: 1 inside the radius, falling to 0 over the falloff.
                        float mask = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((d - region.w) / Mathf.Max(falloff, 1e-4f)));
                        if (mask > 0.5f) inside++;
                    }
                }
            }
            return total > 0 ? inside / (float)total : 0f;
        }
    }
}
