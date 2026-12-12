using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// SENSORS (0.2.42, owner 4 Nov 2026: "add how the vitals and monitoring work ... the functioning of sensors. ECG, EEG, PPG,
    /// and also a non-contact thermal infrared camera which looks at the nose ... show everything, simulate everything ...
    /// where does the signal come from ... the user can place the thermal camera ... it will show the output ... also
    /// ultrasound ... a bit more level of detail ... all running 72 fps").
    ///
    /// Each sensor is a narrated sequence on the real anatomy (category "sensors", phenomena/sensor-*.json) with an INSTRUMENT
    /// beside it: the device itself (a thermal camera, electrodes, a finger clip, a probe), what it measures simulated from the
    /// physiology the sequence explains, and a MONITOR that sweeps the signals the way a bedside monitor does - so every bump
    /// on the trace lines up with the step lighting the part that makes it.
    ///
    /// Time: a breath or a heartbeat is one CYCLE. Steps carry "phase" (where in the cycle the body is when the step starts),
    /// so however the narration stretches the timeline, the trace and the lit anatomy stay together. When the sequence ends,
    /// or with LIVE, the instrument runs at real speed and the body follows it: the highlights keep pace with every breath or
    /// beat, and the props can be moved while the signal changes.
    ///
    /// Cost: the instruments draw a few thousand triangles of props, one skin region (the face, the chest or the scalp) with a
    /// field painted on it, a small off-screen picture (thermal 160 x 120, ultrasound 256 x 256, at 30 Hz) and one dynamic
    /// mesh of glows. Their triangles are counted in the frame budget, so the governor trims the anatomy around them.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public const int HandSensors = 5;
        VitalsLab m_Lab;
        public bool VitalsOn => m_Lab != null;
        public string VitalsInstrument => m_Lab?.Id;
        internal VitalsLab Lab => m_Lab;
        /// <summary>LIVE: the instrument at real speed, the body following it (otherwise the narration leads).</summary>
        public bool VitalsLive { get; private set; }
        AnatomyCubeMenu m_Monitor; bool m_MonitorMoved; Vector3 m_MonitorPos; bool m_MonitorPlaced;
        readonly List<Vector2> m_Anchors = new List<Vector2>();   // (story clock, cycle phase) of the running sequence
        double m_PhysT;                                           // the instrument's time: seconds of physiology
        public double VitalsTime => m_PhysT;
        public int VitalsTris { get; private set; }
        static readonly string[] SensorIds = { "thermal", "ecg", "ppg", "eeg", "ultrasound" };

        // ---- start / stop ------------------------------------------------------------------

        void BeginVitals(AnatomyCubeStory.Scenario sc)
        {
            EndVitals();
            if (sc == null || string.IsNullOrEmpty(sc.Instrument)) return;
            switch (sc.Instrument)
            {
                case "thermal": m_Lab = new BreathLab(this); break;
                case "ecg": m_Lab = new EcgLab(this); break;
                case "ppg": m_Lab = new PpgLab(this); break;
                case "eeg": m_Lab = new EegLab(this); break;
                case "ultrasound": m_Lab = new EchoLab(this); break;
                case "xray": m_Lab = new ScanLab(this, ScanLab.Kind.Xray); break;
                case "ct": m_Lab = new ScanLab(this, ScanLab.Kind.Ct); break;
                case "mri": m_Lab = new ScanLab(this, ScanLab.Kind.Mri); break;
                case "pet": m_Lab = new ScanLab(this, ScanLab.Kind.Pet); break;
                case "dexa": m_Lab = new ScanLab(this, ScanLab.Kind.Dexa); break;
                case var imp when imp.StartsWith("implant-"): m_Lab = new ImplantLab(this, imp.Substring(8)); break;
                case var su when su.StartsWith("surgery-"): m_Lab = new SurgeryLab(this, su.Substring(8)); break;   // SURGERY
                default: Debug.LogWarning("[CubeVitals] unknown instrument " + sc.Instrument); return;
            }
            VitalsLive = false; m_MonitorMoved = false; m_MonitorPlaced = false;
            BuildAnchors();
            m_PhysT = m_Lab.Cycle > 0f ? PhaseAt(0f) * m_Lab.Cycle : 0.0;
            try { m_Lab.Begin(); }
            catch (Exception e) { Debug.LogError("[CubeVitals] " + sc.Instrument + " failed to start: " + e); m_Lab = null; return; }
            BuildMonitor();
            Debug.Log($"[CubeVitals] {m_Lab.Id}: {m_Anchors.Count} phase anchors, cycle {m_Lab.Cycle:F2} s, {m_Lab.Props.Count} props");
        }

        void EndVitals()
        {
            if (m_Lab == null) return;
            try { m_Lab.End(); } catch (Exception e) { Debug.LogWarning("[CubeVitals] end: " + e.Message); }
            m_Lab = null; VitalsLive = false; VitalsTris = 0;
            if (m_Monitor != null) { Destroy(m_Monitor.gameObject); m_Monitor = null; }
            foreach (var h in new[] { m_LeftCtl, m_RightCtl }) if (h != null && (h.Mode == Hold.Prop || h.Mode == Hold.Monitor)) { h.Mode = Hold.None; h.Prop = null; }
        }

        /// <summary>LIVE on / off. On: real speed, no narration, the body follows the instrument.</summary>
        public void SetVitalsLive(bool on)
        {
            if (m_Lab == null) return;
            VitalsLive = on;
            if (on)
            {
                if (m_Voice != null) m_Voice.Stop();
                AnatomyCubeTts.Stop();
                m_Paused = false;
                Notify("LIVE: " + m_Lab.LiveHint, false);
            }
            else { SeekStory(0f); Notify("narrated again from the start", false); }
        }

        // ---- the cycle: story clock <-> phase ---------------------------------------------

        void BuildAnchors()
        {
            m_Anchors.Clear();
            var run = m_Story.Current; if (run == null) return;
            foreach (var b in run.Beats) if (b.Phase >= 0f) m_Anchors.Add(new Vector2(b.Start, b.Phase));
            m_Anchors.Sort((a, b) => a.x.CompareTo(b.x));
            if (m_Anchors.Count == 0 || m_Anchors[0].x > 0.001f) m_Anchors.Insert(0, new Vector2(0f, m_Anchors.Count > 0 ? m_Anchors[0].y : 0f));
            float last = m_Anchors[m_Anchors.Count - 1].y;
            m_Anchors.Add(new Vector2(Mathf.Max(run.Period, m_Anchors[m_Anchors.Count - 1].x + 0.01f), run.EndPhase >= last ? run.EndPhase : last));
            for (int i = 1; i < m_Anchors.Count; i++)
                if (m_Anchors[i].y < m_Anchors[i - 1].y) m_Anchors[i] = new Vector2(m_Anchors[i].x, m_Anchors[i - 1].y);
        }

        /// <summary>The cycle at a story time (piecewise linear between the steps' phases).</summary>
        public float PhaseAt(float clock)
        {
            if (m_Anchors.Count == 0) return 0f;
            if (clock <= m_Anchors[0].x) return m_Anchors[0].y;
            for (int i = 1; i < m_Anchors.Count; i++)
                if (clock <= m_Anchors[i].x)
                {
                    var a = m_Anchors[i - 1]; var b = m_Anchors[i];
                    return Mathf.Lerp(a.y, b.y, (clock - a.x) / Mathf.Max(b.x - a.x, 1e-4f));
                }
            return m_Anchors[m_Anchors.Count - 1].y;
        }

        /// <summary>The story time that shows a phase of the FIRST cycle (LIVE: the body follows the instrument).</summary>
        float ClockForPhase(float p)
        {
            p = Mathf.Repeat(p, 1f);
            for (int i = 1; i < m_Anchors.Count; i++)
            {
                var a = m_Anchors[i - 1]; var b = m_Anchors[i];
                if (b.y > a.y && p >= a.y && p <= b.y) return Mathf.Lerp(a.x, b.x, (p - a.y) / (b.y - a.y));
            }
            return m_Anchors.Count > 0 ? m_Anchors[m_Anchors.Count - 1].x * p : 0f;
        }

        /// <summary>The step that starts the lab's live state (EEG "eyes-closed" ...), or -1.</summary>
        int StepForState(string state)
        {
            if (string.IsNullOrEmpty(state)) return -1;
            for (int k = 0; k < m_Story.StepCount; k++) if (m_Story.StepBeat(k)?.State == state) return k;
            return -1;
        }

        /// <summary>The state of the narrated step the clock is in (carried forward from earlier steps).</summary>
        string StateAtClock()
        {
            string s = null; var run = m_Story.Current; if (run == null) return null;
            foreach (var b in run.Beats) if (b.Start <= m_Story.Clock + 1e-4f && !string.IsNullOrEmpty(b.State)) s = b.State;
            return s;
        }

        /// <summary>LIVE: drive the story clock from the instrument (instead of the player).</summary>
        void VitalsDriveStory(float dt)
        {
            float target;
            if (m_Lab.Cycle > 0f) target = ClockForPhase((float)(m_PhysT / m_Lab.Cycle));
            else
            {
                int k = StepForState(m_Lab.State);
                if (k < 0) { k = Mathf.Max(0, m_Story.StepCount - 1); }
                float a = m_Story.StepStart(k), b = Mathf.Max(m_Story.StepStart(k + 1), a + 0.5f);
                target = a + Mathf.Repeat((float)m_PhysT, b - a);
            }
            target = Mathf.Clamp(target, 0f, m_Story.Current.Period - 0.01f);
            float d = target - m_Story.Clock;
            if (!m_Story.Ended && d >= 0f && d < 1f) m_Story.Tick(d); else m_Story.Seek(target);
            Shader.SetGlobalFloat("_StoryClock", m_Story.Clock);
        }

        // ---- per frame (story branch of Update, after the sequence has drawn) ---------------

        void UpdateVitals(float dt)
        {
            if (m_Lab == null) return;
            // Narrated sequences that reach their end go LIVE (the instrument keeps running at real speed).
            if (!VitalsLive && m_Story.Ended) { VitalsLive = true; Notify("LIVE: " + m_Lab.LiveHint, false); }
            if (VitalsLive)
            {
                if (!m_Paused) m_PhysT += dt;
            }
            else if (m_Lab.Cycle > 0f) m_PhysT = PhaseAt(m_Story.Clock) * m_Lab.Cycle;
            else if (!m_Paused && !m_VoiceLoading) m_PhysT += dt;
            if (!VitalsLive) m_Lab.State = StateAtClock() ?? m_Lab.State;
            m_Lab.Tris = 0;
            m_Lab.Tick(dt, m_PhysT);
            m_Lab.Scope.Advance(m_PhysT);
            VitalsTris = 0;
            var body = BodyT.localToWorldMatrix;
            m_Lab.Draw(body);
            VitalsTris = m_Lab.Tris;
            m_SubmittedTris += VitalsTris;
            PlaceMonitor(dt);
        }

        // ---- the monitor --------------------------------------------------------------------

        public const float MonW = 0.52f;

        void BuildMonitor()
        {
            if (m_Monitor != null) Destroy(m_Monitor.gameObject);
            // 0.2.45 (owner: "I don't want those panels with very small text ... make it appear as a side text ... the panel will
            // usually not be required; for the waveforms it should be reachable"): the monitor shows only what needs a screen -
            // the instrument's picture and its waveforms, in large type. The explanation is in the side text; the controls are
            // on the hand menu (DEVICES). Implants keep their monitor hidden until asked for; with nothing to show there is none.
            var lab = m_Lab;
            float imgH = lab.ImageSize.y;
            int rows = lab.Scope.Rows.Count;
            if (imgH <= 0f && rows == 0) { m_Monitor = null; return; }
            float h = 0.05f + (imgH > 0f ? imgH + 0.012f : 0f) + rows * TraceRowH + 0.03f;
            m_Monitor = AnatomyCubeMenu.Create(MonW, h);
            m_Monitor.gameObject.name = "Cube vitals monitor";
            float y = h / 2 - 0.02f;
            m_Monitor.LiveLine(() => lab.ShortTitle + (VitalsLive ? "   <color=#7FFF9F>LIVE</color>" : ""), y, 0.015f, 0.03f, Color.white);
            y -= 0.028f;
            if (imgH > 0f)
            {
                y -= imgH / 2 + 0.004f;
                lab.BuildImage(m_Monitor, y);
                y -= imgH / 2 + 0.008f;
            }
            lab.Scope.Build(m_Monitor, ref y);
            m_Monitor.FitGlass(h);
            m_Monitor.BakeIcons(-1);
            PlaceMonitor(0f, true);
            if (lab.MonitorHidden) m_Monitor.gameObject.SetActive(false);
        }

        public const float TraceRowH = 0.05f;

        /// <summary>Left of the body as you face it (the boxes and the caption are on the right), chest high, facing the eyes.</summary>
        void PlaceMonitor(float dt, bool snap = false)
        {
            if (m_Monitor == null || m_MonitorMoved) { if (m_Monitor != null) FaceMonitor(); return; }
            var cam = Camera.main;
            Vector3 eye = cam != null ? cam.transform.position : new Vector3(0f, 1.6f, 0f);
            Vector3 centre = BodyCentre;
            Vector3 toBody = Vector3.ProjectOnPlane(centre - eye, Vector3.up); if (toBody.sqrMagnitude < 1e-4f) toBody = Vector3.forward;
            toBody.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, toBody);
            float half = Mathf.Max(m_BodyMax.x - m_BodyMin.x, m_BodyMax.z - m_BodyMin.z) * 0.5f * BodyScale;
            Vector3 p = centre - right * (half + 0.30f) - toBody * 0.22f + Vector3.up * (0.16f * BodyScale);
            p.y = Mathf.Clamp(p.y, eye.y - 0.42f, eye.y - 0.06f);
            if (!m_MonitorPlaced || snap) { m_MonitorPos = p; m_MonitorPlaced = true; }
            else m_MonitorPos = Vector3.Lerp(m_MonitorPos, p, 1f - Mathf.Exp(-dt * 3f));
            m_Monitor.transform.position = m_MonitorPos;
            FaceMonitor();
        }

        void FaceMonitor()
        {
            var cam = Camera.main; if (cam == null) return;
            m_Monitor.transform.rotation = Quaternion.LookRotation(m_Monitor.transform.position - cam.transform.position, Vector3.up);
        }

        public AnatomyCubeMenu VitalsMonitor => m_Monitor;

        // ---- grabbing the instruments -------------------------------------------------------

        /// <summary>Distance along the ray to a prop that can be picked up (MaxValue: none), and which.</summary>
        float VitalsPropRay(Ray ray, out VitProp prop)
        {
            prop = null;
            if (m_Lab == null) return float.MaxValue;
            float best = float.MaxValue; var body = BodyT;
            foreach (var p in m_Lab.Props)
            {
                if (!p.Grabbable || !p.Visible) continue;
                Vector3 c = body.TransformPoint(p.Pos + p.Rot * p.GrabCentre);
                float r = p.GrabRadius * BodyScale;
                Vector3 oc = ray.origin - c; float b = Vector3.Dot(oc, ray.direction), cc = Vector3.Dot(oc, oc) - r * r;
                float disc = b * b - cc; if (disc < 0f) continue;
                float t = -b - Mathf.Sqrt(disc); if (t < 0f) t = 0f;
                if (t < best) { best = t; prop = p; }
            }
            return best;
        }

        /// <summary>Start carrying a prop with this hand: its pose is kept relative to the aim (body space).</summary>
        void GrabProp(HandCtl h, VitProp p, Transform aim)
        {
            var body = BodyT;
            Vector3 wp = body.TransformPoint(p.Pos); Quaternion wr = body.rotation * p.Rot;
            h.Local = Quaternion.Inverse(aim.rotation) * (wp - aim.position);
            h.RotLocal = Quaternion.Inverse(aim.rotation) * wr;
            h.Prop = p; h.Mode = Hold.Prop;
            p.Held = true; p.HeldLeft = h.Left;
            m_Lab?.PropGrabbed(p);
        }

        void CarryProp(HandCtl h, Transform aim, Vector2 stick, float dt)
        {
            var p = h.Prop; if (p == null || m_Lab == null) { h.Mode = Hold.None; return; }
            if (Mathf.Abs(stick.y) > 0.25f) h.Local *= Mathf.Clamp(1f + stick.y * 1.2f * dt, 0.5f, 1.5f);   // push / pull along the ray
            if (h.Local.magnitude < 0.04f) h.Local = h.Local.normalized * 0.04f;
            var body = BodyT;
            Vector3 wp = aim.position + aim.rotation * h.Local; Quaternion wr = aim.rotation * h.RotLocal;
            p.Pos = body.InverseTransformPoint(wp); p.Rot = Quaternion.Inverse(body.rotation) * wr;
            m_Lab.PropMoved(p);
        }

        void DropProp(HandCtl h)
        {
            if (h.Prop != null) { h.Prop.Held = false; m_Lab?.PropReleased(h.Prop); }
            h.Prop = null; h.Mode = Hold.None;
        }

        // ---- the hand menu: SENSORS ---------------------------------------------------------

        bool m_HandSensorsBuilt;
        readonly List<AnatomyCubeMenu.Button> m_CtlSlots = new List<AnatomyCubeMenu.Button>();
        int m_CtlShown = -1;

        /// <summary>Only the running device's own controls are shown; unused slots vanish (owner: "the 4 buttons are just the
        /// placeholders").</summary>
        void UpdateCtlSlots()
        {
            if (m_HandMenu == null || m_CtlSlots.Count == 0) return;
            int n = m_Lab != null ? m_Lab.Controls.Count : 0;
            bool page = m_HandMenu.CurrentPage == HandSensors;
            for (int i = 0; i < m_CtlSlots.Count; i++)
            {
                var b = m_CtlSlots[i]; bool on = i < n;
                b.Hidden = !on;
                if (n != m_CtlShown) b.Tip = on ? (m_Lab.Controls[i].Tip ?? "The running device's controls.") : "A control of the running device appears here.";   // never null: every button says what it does
                bool vis = on && page;
                if (b.Chip != null && b.Chip.gameObject.activeSelf != vis) b.Chip.gameObject.SetActive(vis);
                if (b.Label != null && b.Label.gameObject.activeSelf != vis) b.Label.gameObject.SetActive(vis);
                if (b.Led != null && b.Led.gameObject.activeSelf != vis) b.Led.gameObject.SetActive(vis);
            }
            m_CtlShown = n;
        }

        void BuildHandSensors()
        {
            if (m_HandMenu == null || m_HandSensorsBuilt || m_Scenarios.Count == 0) return;
            var sensors = m_Scenarios.FindAll(s => s.Category == "sensors");
            var implants = m_Scenarios.FindAll(s => s.Category == "implants");
            var imaging = m_Scenarios.FindAll(s => s.Category == "imaging");
            var surgery = m_Scenarios.FindAll(s => s.Category == "surgery");   // SURGERY
            if (sensors.Count + implants.Count + imaging.Count + surgery.Count == 0) return;
            m_HandSensorsBuilt = true;
            int saved = m_HandMenu.AddPage; m_HandMenu.AddPage = HandSensors;
            float y = m_HandStoriesTop;
            void Group(string heading, List<AnatomyCubeStory.Scenario> list, string tip)
            {
                if (list.Count == 0) return;
                m_HandMenu.Heading(heading, y + 0.002f, 0f, HandW - 0.04f);
                y -= 0.021f;
                int col = 0;
                foreach (var sc0 in list)
                {
                    var sc = sc0; int k = m_Scenarios.IndexOf(sc);
                    var bt = m_HandMenu.Add(sc.Name, (col - 1) * 0.106f, y, 0.102f, () => ToggleStory(k), () => m_StoryActive && m_StorySource == sc, null, 0.029f, AnatomyCubeMenu.Kind.Demo, sc.Icon);
                    bt.Tip = sc.Title + tip;
                    if (++col == 3) { col = 0; y -= 0.031f; }
                }
                if (col != 0) y -= 0.031f;
                y -= 0.004f;
            }
            Group("SENSORS  -  how each signal is made, from the body to the screen", sensors, ". Narrated on the real anatomy, with the instrument and its monitor beside the body.");
            Group("IMAGING  -  seeing inside without opening", imaging, ". The machine at its real size round the body; the picture computed from the atlas's tissues.");
            Group("IMPLANTS  -  REPAIR: after wear, disease or an accident", implants.FindAll(s => s.Group != "enhance"), ". Built in the body part by part, with what it is made of and how it stays.");
            Group("IMPLANTS  -  ENHANCE: adding an ability", implants.FindAll(s => s.Group == "enhance"), ". Built in the body part by part, with what it does.");
            Group("SURGERY  -  how it works (educational, not medical advice)", surgery, ". Narrated on the real anatomy; the instruments pivot at their ports and can be moved by hand.");   // SURGERY
            y -= 0.004f;
            var R = AnatomyCubeMenu.Kind.Round;
            T(m_HandMenu.Slider(0f, y, HandW - 0.04f, 0.009f, () => StoryFraction, f => { if (VitalsLive) SetVitalsLive(false); SeekFraction(f); }, StepMarks),
              "TIME: point and drag to move through the explanation; the marks are its steps.");
            y -= 0.024f;
            T(m_HandMenu.Add("", -0.15f, y, 0.03f, () => { if (VitalsLive) SetVitalsLive(false); PrevStep(); }, null, null, 0.03f, R, "prev"), "Previous step.");
            T(m_HandMenu.SwapButton(-0.115f, y, 0.03f, TogglePlay, () => m_StoryActive && !m_Paused && (!m_Story.Ended || VitalsLive), "play", "pause"), "PLAY / PAUSE (in LIVE it freezes the instrument).");
            T(m_HandMenu.Add("", -0.08f, y, 0.03f, () => { if (VitalsLive) SetVitalsLive(false); NextStep(); }, null, null, 0.03f, R, "next"), "Next step.");
            T(m_HandMenu.Add("STOP", -0.033f, y, 0.05f, StopStory, null, null, 0.029f), "Stop: the instrument and its monitor go away.");
            T(m_HandMenu.SwapButton(0.012f, y, 0.03f, ToggleVoice, () => VoiceOff, "speaker", "speaker-muted"), "MUTE: the narrator off / on (the captions stay).");
            // 0.2.48 (owner: "it was supposed to replace the number button ... keep it minimal"): the speed IS a small slider, in
            // the old button's place - a stop for each of the 8 speeds, the speed written over it.
            T(m_HandMenu.Slider(0.07f, y - 0.005f, 0.064f, 0.0065f, () => SpeedFraction, SetSpeedFraction, () => s_SpeedMarks),
              "SPEED: slide to any of the 8 speeds, 0.5x to 4x - narration and animation together. 1x is the third stop.");
            m_HandMenu.LiveLabel(() => "SPEED <b>" + Speeds[m_SpeedIdx].ToString("0.##") + "x</b>", 0.07f, y + 0.008f, 0.066f);
            T(m_HandMenu.Add("LIVE", 0.14f, y, 0.05f, () => SetVitalsLive(!VitalsLive), () => VitalsLive, null, 0.029f, AnatomyCubeMenu.Kind.Toggle),
              "LIVE: the instrument at real speed, the body following every breath or beat. Move the sensor and watch the signal change.");
            // 0.2.47 (owner: "in the devices options there is no cube control ... easy access"): the zoom boxes, as in HOW IT WORKS.
            y -= 0.034f;
            ZoomIcons(m_HandMenu, -0.06f, 0.14f, y);
            y -= 0.026f;
            T(m_HandMenu.Slider(0.04f, y, 0.2f, 0.008f, () => StoryZoomMode == 0 ? 0.5f : (StoryZoomMode - 1) / 2f,
                f => { int m = 1 + Mathf.Clamp(Mathf.RoundToInt(f * 2f), 0, 2); if (m != StoryZoomMode) { StoryZoomMode = m; ApplyZoomMode(); Hands.Impulse(UnityEngine.XR.XRNode.RightHand, 0.35f + 0.15f * m, 0.04f); } }, () => s_BoxMarks),
              "BOXES: BODY ONLY, ONE BOX, TWO BOXES - the device's region magnified beside the body.");
            y -= 0.022f;
            m_HandMenu.LiveLine(() => "BOXES  <b>" + (StoryZoomMode == 0 ? "AUTO" : StoryZoomMode == 1 ? "BODY ONLY" : StoryZoomMode == 2 ? "ONE BOX" : "TWO BOXES") + "</b>",
                y, 0.0068f, 0.016f, AnatomyCubeMenu.CubeGlass.SubInk);
            y -= 0.026f;
            var help = m_HandMenu.LiveLine(() => m_Lab != null ? "<b>" + m_Lab.Title + "</b>  " + m_Lab.LiveHint
                : "Pick a sensor or a device. Each sensor explains its chain - brain, muscle, blood, air - and ends LIVE: point at the sensor and grab it (trigger or grip) to move it.",
                y, 0.0064f, 0.032f, AnatomyCubeMenu.CubeGlass.SubInk);
            help.textWrappingMode = TextWrappingModes.Normal;
            y -= 0.036f;
            m_HandMenu.LiveLine(() => m_Lab != null && m_Lab.Controls.Count > 0 ? "<b>CONTROLS</b>  " + m_Lab.ShortTitle : "", y + 0.002f, 0.0072f, 0.016f, AnatomyCubeMenu.CubeGlass.SubInk);
            y -= 0.022f;
            for (int i = 0; i < 4; i++)
            {
                int slot = i; float x = (i - 1.5f) * 0.079f;
                LabControl C() => m_Lab != null && slot < m_Lab.Controls.Count ? m_Lab.Controls[slot] : null;
                var b = m_HandMenu.Add("", x, y, 0.075f, () => { var c = C(); c?.Click?.Invoke(); }, () => { var c = C(); return c?.On != null && c.On(); },
                    () => { var c = C(); return c == null ? "" : c.Label(); }, 0.03f, AnatomyCubeMenu.Kind.Cycler);
                b.Tip = "The running instrument's controls.";
                m_CtlSlots.Add(b);
            }
            y -= 0.036f;
            T(m_HandMenu.Add("SHOW / HIDE MONITOR", 0f, y, 0.31f, () => { if (m_Monitor != null) m_Monitor.gameObject.SetActive(!m_Monitor.gameObject.activeSelf); }, null,
                () => "MONITOR: " + (m_Monitor == null ? "(no sensor running)" : m_Monitor.gameObject.activeSelf ? "SHOWN" : "HIDDEN") + (m_MonitorMoved ? "  (moved: grip it to move again)" : ""),
                0.028f, AnatomyCubeMenu.Kind.Cycler), "The monitor beside the body: grip it to move it anywhere.");
            y -= 0.03f;
            AnatomyCubePanel_FitHand(HandSensors, y);
            m_HandMenu.BakeIcons(HandSensors);
            m_HandMenu.AddPage = saved;
            m_HandMenu.SetPage(m_HandMenu.CurrentPage);
        }

        // ---- shared drawing -----------------------------------------------------------------

        static Material s_VitGlow, s_VitSolid;
        internal static Material VitGlowMat => s_VitGlow != null ? s_VitGlow : (s_VitGlow = new Material(Shader.Find("Anatomy/CubeVitalsGlow")) { name = "Vitals glow" });
        internal static Material VitSolidMat => s_VitSolid != null ? s_VitSolid : (s_VitSolid = new Material(Shader.Find("Anatomy/CubeVitalsSolid")) { name = "Vitals solid" });

        internal void VitRender(Material mat, Mesh mesh, Matrix4x4 m, MaterialPropertyBlock mpb = null)
        {
            if (mat == null || mesh == null) return;
            Graphics.RenderMesh(new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer, matProps = mpb }, mesh, 0, m);
        }

        /// <summary>The story's boxes this frame (after DrawStory): matrices for drawing a body-space overlay inside them.</summary>
        internal int VitBoxes(Matrix4x4[] m, Matrix4x4[] clip)
        {
            int n = 0;
            if (m_Box2Drawn) { m[n] = m_Box2M; clip[n] = m_Box2Clip; n++; }
            if (m_Box3Drawn) { m[n] = m_Box3M; clip[n] = m_Box3Clip; n++; }
            return n;
        }

        /// <summary>Draw the skin of a body-space region with a material (the field overlays). Returns the triangles drawn.</summary>
        internal int VitDrawSkin(bool fine, Bounds region, Material mat, Matrix4x4 body2world, MaterialPropertyBlock mpb = null)
        {
            var sd = fine && m_LensSkin != null ? m_LensSkin : m_StorySkin ?? (m_Shells.Count > 1 ? m_Shells[1] : null);
            if (sd == null || sd.Chunks == null) return 0;
            int tris = 0;
            for (int i = 0; i < sd.Chunks.Length; i++)
            {
                ref var c = ref sd.Chunks[i];
                if (c.Max.x < region.min.x || c.Min.x > region.max.x || c.Max.y < region.min.y || c.Min.y > region.max.y || c.Max.z < region.min.z || c.Min.z > region.max.z) continue;
                if (c.Mesh == null) c.Mesh = BuildMesh(sd.Bytes, in c);
                c.LastUsed = m_Frame;
                VitRender(mat, c.Mesh, body2world * ChunkMatrix(in c), mpb);
                tris += c.Tris;
            }
            return tris;
        }

        /// <summary>The skin chunks of a region as (mesh, body matrix) pairs (for drawing into an instrument's own picture).</summary>
        internal void VitSkinChunks(bool fine, Bounds region, List<(Mesh mesh, Matrix4x4 m, int tris)> into)
        {
            into.Clear();
            var sd = fine && m_LensSkin != null ? m_LensSkin : m_StorySkin ?? (m_Shells.Count > 1 ? m_Shells[1] : null);
            if (sd == null || sd.Chunks == null) return;
            for (int i = 0; i < sd.Chunks.Length; i++)
            {
                ref var c = ref sd.Chunks[i];
                if (c.Max.x < region.min.x || c.Min.x > region.max.x || c.Max.y < region.min.y || c.Min.y > region.max.y || c.Max.z < region.min.z || c.Min.z > region.max.z) continue;
                if (c.Mesh == null) c.Mesh = BuildMesh(sd.Bytes, in c);
                c.LastUsed = m_Frame;
                into.Add((c.Mesh, ChunkMatrix(in c), c.Tris));
            }
        }

        // ---- the skin as points (where electrodes sit) -----------------------------------------

        Vector3[] m_SkinPts, m_SkinNrm;

        void EnsureSkinPoints()
        {
            if (m_SkinPts != null) return;
            var sd = m_LensSkin ?? m_StorySkin ?? (m_Shells.Count > 1 ? m_Shells[1] : null);   // the fine skin: electrodes and implants sit on it to the millimetre
            if (sd == null || sd.Chunks == null) { m_SkinPts = new Vector3[0]; m_SkinNrm = new Vector3[0]; return; }
            int n = 0; foreach (var c in sd.Chunks) n += c.Verts;
            m_SkinPts = new Vector3[n]; m_SkinNrm = new Vector3[n];
            int k = 0; var b = sd.Bytes;
            foreach (var c in sd.Chunks)
            {
                Vector3 ext = c.Max - c.Min;
                for (int v = 0; v < c.Verts; v++)
                {
                    int o = (int)c.VertOff + v * Stride;
                    float x = BitConverter.ToUInt16(b, o) / 65535f, y = BitConverter.ToUInt16(b, o + 2) / 65535f, z = BitConverter.ToUInt16(b, o + 4) / 65535f;
                    m_SkinPts[k] = c.Min + Vector3.Scale(new Vector3(x, y, z), ext);
                    m_SkinNrm[k] = new Vector3((sbyte)b[o + 8], (sbyte)b[o + 9], (sbyte)b[o + 10]).normalized;
                    k++;
                }
            }
        }

        /// <summary>
        /// Where a line from inside the body (origin) going out along dir leaves the skin: the outermost skin point within
        /// `reach` of the line. Body space. False when the line misses the skin.
        /// </summary>
        internal bool SkinAlong(Vector3 origin, Vector3 dir, out Vector3 point, out Vector3 normal, float reach = 0.012f, float maxDist = 10f)
        {
            EnsureSkinPoints();
            dir.Normalize(); point = origin; normal = dir;
            float bestT = -1f; float r2 = reach * reach;
            for (int i = 0; i < m_SkinPts.Length; i++)
            {
                Vector3 d = m_SkinPts[i] - origin;
                float t = Vector3.Dot(d, dir);
                if (t <= 0f || t < bestT || t > maxDist) continue;
                if ((d - dir * t).sqrMagnitude > r2) continue;
                bestT = t; point = m_SkinPts[i]; normal = m_SkinNrm[i];
            }
            if (bestT < 0f) return false;
            if (Vector3.Dot(normal, dir) < 0f) normal = -normal;
            return true;
        }

        /// <summary>The skin point nearest a body-space point (and its outward normal).</summary>
        internal Vector3 SkinNearest(Vector3 p, out Vector3 normal)
        {
            EnsureSkinPoints();
            float best = float.MaxValue; int bi = -1;
            for (int i = 0; i < m_SkinPts.Length; i++) { float d = (m_SkinPts[i] - p).sqrMagnitude; if (d < best) { best = d; bi = i; } }
            normal = bi >= 0 ? m_SkinNrm[bi] : Vector3.forward;
            return bi >= 0 ? m_SkinPts[bi] : p;
        }

        /// <summary>
        /// The atlas's own mesh of one structure (full resolution), in body space, the triangles whose centroid passes keep -
        /// e.g. a tooth's crown for a dental implant's crown (owner: "use the tooth mesh ... don't use made up stuff").
        /// </summary>
        internal Mesh StructureMesh(string name, Func<Vector3, bool> keep, Color col, out int tris, Func<Vector3, Vector3> map = null)
        {
            tris = 0;
            int id = m_Story.ResolveOne(name, AnatomyCubeStory.Side.Any); if (id <= 0) return null;
            byte sys = m_Story.SystemOfId(id); if (sys >= m_Systems.Count) return null;
            var sd = m_Systems[sys]; var bb = m_Story.BoundsOf(id);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var ix = new List<int>();
            var b = sd.Bytes;
            foreach (var ch in sd.Chunks)
            {
                if (ch.Max.x < bb.min.x || ch.Min.x > bb.max.x || ch.Max.y < bb.min.y || ch.Min.y > bb.max.y || ch.Max.z < bb.min.z || ch.Min.z > bb.max.z) continue;
                Vector3 ext = ch.Max - ch.Min;
                Vector3 P(int k) { int o = (int)ch.VertOff + k * Stride; return ch.Min + Vector3.Scale(new Vector3(BitConverter.ToUInt16(b, o) / 65535f, BitConverter.ToUInt16(b, o + 2) / 65535f, BitConverter.ToUInt16(b, o + 4) / 65535f), ext); }
                int Id(int k) => BitConverter.ToUInt16(b, (int)ch.VertOff + k * Stride + 6);
                Vector3 Nm(int k) { int o = (int)ch.VertOff + k * Stride + 8; return new Vector3((sbyte)b[o], (sbyte)b[o + 1], (sbyte)b[o + 2]).normalized; }
                for (int t = 0; t < ch.Tris; t++)
                {
                    int o = (int)ch.IdxOff + t * 6;
                    int i0 = BitConverter.ToUInt16(b, o), i1 = BitConverter.ToUInt16(b, o + 2), i2 = BitConverter.ToUInt16(b, o + 4);
                    if (Id(i0) != id) continue;
                    Vector3 a = P(i0), bq = P(i1), cq = P(i2);
                    if (keep != null && !keep((a + bq + cq) / 3f)) continue;
                    if (map != null) { a = map(a); bq = map(bq); cq = map(cq); }
                    int bse = v.Count; v.Add(a); v.Add(bq); v.Add(cq); n.Add(Nm(i0)); n.Add(Nm(i1)); n.Add(Nm(i2)); c.Add(col); c.Add(col); c.Add(col);
                    ix.Add(bse); ix.Add(bse + 1); ix.Add(bse + 2);
                }
            }
            if (ix.Count == 0) return null;
            var m = new Mesh { name = "Atlas " + name, indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(v); m.SetNormals(n); m.SetColors(c); m.SetTriangles(ix, 0); m.RecalculateBounds();
            tris = ix.Count / 3; return m;
        }

        /// <summary>A structure's body-space centroid by exact name (Vector3.zero fallback marks it missing).</summary>
        internal Vector3 Centroid(string name, Vector3 fallback)
        {
            int id = m_Story.ResolveOne(name, AnatomyCubeStory.Side.Any);
            return id > 0 ? m_Story.CentroidOf(id, fallback) : fallback;
        }

        internal Bounds StructureBounds(string name, Vector3 fallback, float size = 0.05f)
        {
            int id = m_Story.ResolveOne(name, AnatomyCubeStory.Side.Any);
            return id > 0 ? m_Story.BoundsOf(id) : new Bounds(fallback, Vector3.one * size);
        }

        // ================================================================================================
        // The instrument base, its monitor scope and its props.
        // ================================================================================================

        internal abstract class VitalsLab
        {
            protected readonly AnatomyCubeSection S;
            protected VitalsLab(AnatomyCubeSection s) { S = s; }
            public abstract string Id { get; }
            public abstract string Title { get; }
            public virtual string Subtitle() => "";
            public virtual string StatusText() => "";
            /// <summary>The side text (the caption column): what the instrument is and what it shows now - large, beside the body.</summary>
            public virtual string SideText() => "";
            public virtual string ShortTitle => Title.Split(new[] { "  -  " }, StringSplitOptions.None)[0];
            public virtual bool MonitorHidden => false;
            /// <summary>The instrument's controls, shown on the hand menu (DEVICES) while it runs.</summary>
            public readonly List<LabControl> Controls = new List<LabControl>();
            public virtual string LiveHint => "move the sensor and watch the monitor";
            /// <summary>Seconds of a breath or a heartbeat (0: a state-driven instrument, real time throughout).</summary>
            public virtual float Cycle => 0f;
            public string State;
            public readonly VitScope Scope = new VitScope();
            public readonly List<VitProp> Props = new List<VitProp>();
            public Material ImageMat; public Vector2 ImageSize;
            public virtual int ControlRows => 0;
            public int Tris;
            public virtual void Begin() { }
            public virtual void End() { }
            public virtual void Tick(float dt, double t) { }
            public virtual void Draw(Matrix4x4 body2world) { }
            public virtual void BuildImage(AnatomyCubeMenu m, float y) { }
            public virtual void BuildControls(AnatomyCubeMenu m, ref float y) { }
            // Review renders (AnatomyCubeVitalsReview): where to put the instrument, what to look at, a line of what it measured.
            /// <summary>LIVE: the fixed regions (body space) box 2 and box 3 show; false = no boxes while live.</summary>
            public virtual bool LiveBoxes(out Bounds box2, out Bounds box3, out bool show3) { box2 = box3 = default; show3 = false; return false; }
            /// <summary>True: the lab's boxes (LiveBoxes) also hold during the narration, not only live (implants: the device's own region).</summary>
            public virtual bool BoxesAlways => false;
            public virtual string[] ReviewPlaces() => new[] { "default" };
            public virtual void Place(string name) { }
            public virtual Vector3 Focus() => new Vector3(0f, 1.2f, 0.1f);
            public virtual Vector3 CloseView() => new Vector3(0.25f, 0.05f, 0.45f);
            public virtual string Report() => "";
            public virtual Texture ReviewImage() => null;
            public virtual void PropGrabbed(VitProp p) { }
            public virtual void PropMoved(VitProp p) { }
            public virtual void PropReleased(VitProp p) { }

            // Live readouts are rebuilt five times a second (a TextMeshPro rebuild every frame costs the Quest's CPU).
            readonly Dictionary<int, (float next, string text)> m_TextCache = new Dictionary<int, (float, string)>();
            protected string Throttled(int key, Func<string> make)
            {
                float now = S.Now;
                if (m_TextCache.TryGetValue(key, out var c) && now < c.next) return c.text;
                string s = make(); m_TextCache[key] = (now + 0.2f, s); return s;
            }

            // Drawing helpers shared by the instruments.
            protected readonly VitGlowBatch Glow = new VitGlowBatch();
            static readonly Matrix4x4[] s_BoxM = new Matrix4x4[2], s_BoxClip = new Matrix4x4[2];
            static MaterialPropertyBlock s_ClipOff, s_ClipOn;

            /// <summary>Draw a body-space mesh in the body, and again in every box the sequence shows (clipped to it).</summary>
            protected void DrawEverywhere(Material mat, Mesh mesh, Matrix4x4 body2world, Matrix4x4 local, bool boxes = true)
            {
                if (s_ClipOff == null) { s_ClipOff = new MaterialPropertyBlock(); s_ClipOff.SetFloat("_ClipOn", 0f); s_ClipOn = new MaterialPropertyBlock(); }
                S.VitRender(mat, mesh, body2world * local, s_ClipOff);
                if (!boxes) return;
                int n = S.VitBoxes(s_BoxM, s_BoxClip);
                for (int i = 0; i < n; i++)
                {
                    s_ClipOn.SetFloat("_ClipOn", 1f); s_ClipOn.SetMatrix("_Clip", s_BoxClip[i]);
                    S.VitRender(mat, mesh, s_BoxM[i] * body2world * local, s_ClipOn);
                }
            }

            protected void DrawProps(Matrix4x4 body2world)
            {
                foreach (var p in Props)
                {
                    if (!p.Visible || p.Mesh == null) continue;
                    DrawEverywhere(VitSolidMat, p.Mesh, body2world, Matrix4x4.TRS(p.Pos, p.Rot, Vector3.one * p.Scale), p.InBoxes);
                    Tris += p.Tris;
                }
            }

            protected void DrawGlow(Matrix4x4 body2world, bool boxes = true)
            {
                var mesh = Glow.Bake();
                if (mesh != null) { DrawEverywhere(VitGlowMat, mesh, body2world, Matrix4x4.identity, boxes); Tris += Glow.Count * 2; }
            }
        }

        internal sealed class LabControl { public Func<string> Label; public Action Click; public Func<bool> On; public string Tip; }

        /// <summary>Something the instrument puts in the world: drawn in body space, and maybe picked up.</summary>
        internal sealed class VitProp
        {
            public string Name;
            public Mesh Mesh; public int Tris;
            public Vector3 Pos; public Quaternion Rot = Quaternion.identity; public float Scale = 1f;   // body space
            public Vector3 GrabCentre; public float GrabRadius = 0.05f;
            public bool Grabbable, Visible = true, Held, InBoxes;
            public bool HeldLeft;   // which hand holds it (for that hand's haptics)
        }

        /// <summary>
        /// The monitor's traces: one shared time base (seconds of physiology across the strip), a sweep that writes each
        /// column as the time passes it, and a float texture the trace shader draws. A function trace is evaluated at every
        /// column it crosses (crisp at any frame rate); a pushed trace (a measurement) holds its last value.
        /// </summary>
        internal sealed class VitScope
        {
            public const int N = 480;
            public double Window = 8.0;
            public readonly List<VitTrace> Rows = new List<VitTrace>();
            float[] m_Data; Texture2D m_Tex; readonly List<Material> m_Mats = new List<Material>();
            double m_LastT = double.NaN; int m_LastCol = -1;
            public float Head => m_LastCol < 0 ? 0f : m_LastCol / (float)N;

            public VitTrace Add(string label, Color col, float lo, float hi, Func<double, float> f, string unit = "")
            {
                var t = new VitTrace { Label = label, Col = col, Lo = lo, Hi = hi, F = f, Unit = unit, Row = Rows.Count };
                Rows.Add(t); return t;
            }

            int ColOf(double t) => (int)(Repeat01(t / Window) * N) % N;
            static double Repeat01(double x) => x - Math.Floor(x);

            public void Clear()
            {
                if (m_Data == null) return;
                for (int i = 0; i < m_Data.Length; i++) m_Data[i] = -1f;
                m_LastT = double.NaN; m_LastCol = -1;
            }

            public void Advance(double t)
            {
                if (Rows.Count == 0) return;
                if (m_Data == null || m_Data.Length != N * Rows.Count) { m_Data = new float[N * Rows.Count]; Clear(); }
                if (double.IsNaN(m_LastT) || t < m_LastT - 1e-6 || t - m_LastT > Window * 0.5) { Clear(); m_LastT = t; m_LastCol = ColOf(t); Write(m_LastCol, t); Upload(); return; }
                int c1 = ColOf(t);
                int steps = (c1 - m_LastCol + N) % N;
                for (int s = 1; s <= steps; s++)
                {
                    int c = (m_LastCol + s) % N;
                    double tc = m_LastT + (t - m_LastT) * s / steps;
                    Write(c, tc);
                }
                m_LastT = t; m_LastCol = c1;
                Upload();
            }

            void Write(int c, double t)
            {
                for (int r = 0; r < Rows.Count; r++)
                {
                    var tr = Rows[r];
                    float v = tr.F != null ? tr.F(t) : tr.Pushed;
                    if (float.IsNaN(v)) { m_Data[r * N + c] = -1f; continue; }
                    tr.Last = v;
                    m_Data[r * N + c] = Mathf.Clamp((v - tr.Lo) / Mathf.Max(tr.Hi - tr.Lo, 1e-6f), -0.15f, 1.15f);
                }
            }

            void Upload()
            {
                if (m_Tex == null)
                {
                    m_Tex = new Texture2D(N, Rows.Count, TextureFormat.RFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Vitals traces" };
                    foreach (var m in m_Mats) m.SetTexture("_Samples", m_Tex);
                }
                m_Tex.SetPixelData(m_Data, 0); m_Tex.Apply(false, false);
                float head = Head;
                foreach (var m in m_Mats) m.SetFloat("_Head", head);
            }

            /// <summary>One row per trace on the monitor: its name, the sweep, its value now.</summary>
            public void Build(AnatomyCubeMenu menu, ref float y)
            {
                var sh = Shader.Find("Anatomy/CubeTrace");
                float x0 = -MonW / 2 + 0.01f, labelW = 0.1f, valueW = 0.1f;
                float tw = MonW - 0.02f - labelW - valueW - 0.01f;
                for (int r = 0; r < Rows.Count; r++)
                {
                    var tr = Rows[r];
                    float yc = y - TraceRowH / 2;
                    var lab = HoloFactory.Label(menu.transform, tr.Label, new Vector3(x0 + labelW / 2, yc, -0.006f), 0.0115f, tr.Col, TextAlignmentOptions.MidlineLeft, new Vector2(labelW, TraceRowH));
                    lab.enableAutoSizing = true; lab.fontSizeMin = 6f; lab.fontSizeMax = 11.5f; lab.textWrappingMode = TextWrappingModes.Normal; lab.richText = true;
                    var back = menu.Quad("Trace back " + tr.Label, new Vector3(x0 + labelW + 0.005f + tw / 2, yc, -0.0045f), new Vector2(tw, TraceRowH - 0.004f), new Color(0f, 0.02f, 0.03f, 0.75f));
                    var q = menu.Quad("Trace " + tr.Label, new Vector3(x0 + labelW + 0.005f + tw / 2, yc, -0.0055f), new Vector2(tw, TraceRowH - 0.004f), Color.white);
                    if (sh != null)
                    {
                        var m = new Material(sh) { name = "Trace " + tr.Label };
                        m.SetColor("_Color", tr.Col); m.SetFloat("_Row", (r + 0.5f) / Rows.Count); m.SetFloat("_Count", N);
                        m.SetFloat("_Width", 0.045f);
                        if (m_Tex != null) m.SetTexture("_Samples", m_Tex);
                        q.sharedMaterial = m; m_Mats.Add(m);
                    }
                    var trc = tr;
                    var val = HoloFactory.Label(menu.transform, "", new Vector3(MonW / 2 - 0.01f - valueW / 2, yc, -0.006f), 0.014f, tr.Col, TextAlignmentOptions.MidlineRight, new Vector2(valueW, TraceRowH));
                    val.enableAutoSizing = true; val.fontSizeMin = 7f; val.fontSizeMax = 14f; val.richText = true;
                    tr.ValueLabel = val;
                    y -= TraceRowH;
                }
                // The time scale under the strips.
                if (Rows.Count == 0) return;
                var scale = HoloFactory.Label(menu.transform, "", new Vector3(x0 + labelW + 0.005f + tw / 2, y - 0.008f, -0.006f), 0.009f, AnatomyCubeMenu.CubeGlass.SubInk, TextAlignmentOptions.Center, new Vector2(tw, 0.016f));
                scale.enableAutoSizing = true; scale.fontSizeMin = 5f; scale.fontSizeMax = 9f;
                m_Scale = scale;
                y -= 0.016f;
            }
            TextMeshPro m_Scale; float m_NextText;

            /// <summary>The values beside the traces, five times a second.</summary>
            public void RefreshText(Func<VitTrace, string> fmt)
            {
                if (Time.unscaledTime < m_NextText) return;
                m_NextText = Time.unscaledTime + 0.2f;
                foreach (var tr in Rows) if (tr.ValueLabel != null) tr.ValueLabel.text = fmt != null ? fmt(tr) : tr.ValueText();
                if (m_Scale != null) m_Scale.text = $"<- {Window:0.#} s ->";
            }
        }

        internal sealed class VitTrace
        {
            public string Label, Unit; public Color Col; public float Lo, Hi; public Func<double, float> F;
            public int Row; public float Last = float.NaN, Pushed = float.NaN; public TextMeshPro ValueLabel;
            public Func<string> Value;
            public string ValueText() => Value != null ? Value() : float.IsNaN(Last) ? "--" : Last.ToString(Mathf.Abs(Hi - Lo) < 5f ? "0.00" : "0") + (string.IsNullOrEmpty(Unit) ? "" : " <size=70%>" + Unit);
        }

        /// <summary>
        /// One dynamic mesh of glows (billboards) and ribbons (lines with width), rebuilt each frame in body space.
        /// </summary>
        internal sealed class VitGlowBatch
        {
            readonly List<Vector3> m_P = new List<Vector3>(); readonly List<Color> m_C = new List<Color>();
            readonly List<Vector4> m_U = new List<Vector4>(); readonly List<Vector3> m_D = new List<Vector3>();
            readonly List<int> m_I = new List<int>();
            Mesh m_Mesh;
            public int Count => m_I.Count / 3;

            public void Clear() { m_P.Clear(); m_C.Clear(); m_U.Clear(); m_D.Clear(); m_I.Clear(); }

            /// <summary>A soft round glow of radius size (metres) at p.</summary>
            public void Dot(Vector3 p, Color c, float size)
            {
                int b = m_P.Count;
                for (int k = 0; k < 4; k++) { m_P.Add(p); m_C.Add(c); m_D.Add(Vector3.zero); }
                m_U.Add(new Vector4(-1, -1, size, 0)); m_U.Add(new Vector4(1, -1, size, 0)); m_U.Add(new Vector4(1, 1, size, 0)); m_U.Add(new Vector4(-1, 1, size, 0));
                m_I.Add(b); m_I.Add(b + 1); m_I.Add(b + 2); m_I.Add(b); m_I.Add(b + 2); m_I.Add(b + 3);
            }

            /// <summary>A line from a to b, width w (metres), facing the eye.</summary>
            public void Line(Vector3 a, Vector3 b, Color ca, Color cb, float w)
            {
                Vector3 d = b - a; if (d.sqrMagnitude < 1e-10f) return;
                int i = m_P.Count;
                m_P.Add(a); m_P.Add(a); m_P.Add(b); m_P.Add(b);
                m_C.Add(ca); m_C.Add(ca); m_C.Add(cb); m_C.Add(cb);
                m_U.Add(new Vector4(0, -1, w, 1)); m_U.Add(new Vector4(0, 1, w, 1)); m_U.Add(new Vector4(0, 1, w, 1)); m_U.Add(new Vector4(0, -1, w, 1));
                for (int k = 0; k < 4; k++) m_D.Add(d);
                m_I.Add(i); m_I.Add(i + 1); m_I.Add(i + 2); m_I.Add(i); m_I.Add(i + 2); m_I.Add(i + 3);
            }
            public void Line(Vector3 a, Vector3 b, Color c, float w) => Line(a, b, c, c, w);

            public Mesh Bake()
            {
                if (m_P.Count == 0) return null;
                if (m_Mesh == null) { m_Mesh = new Mesh { name = "Vitals glow", indexFormat = IndexFormat.UInt32 }; m_Mesh.MarkDynamic(); }
                m_Mesh.Clear();
                m_Mesh.SetVertices(m_P); m_Mesh.SetColors(m_C); m_Mesh.SetUVs(0, m_U); m_Mesh.SetUVs(1, m_D); m_Mesh.SetTriangles(m_I, 0, false);
                m_Mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100f);
                return m_Mesh;
            }
        }

        // ================================================================================================
        // Procedural meshes for the props (vertex colours; alpha < 1 glows).
        // ================================================================================================

        internal sealed class VitMeshBuilder
        {
            readonly List<Vector3> m_V = new List<Vector3>(); readonly List<Vector3> m_N = new List<Vector3>();
            readonly List<Color> m_C = new List<Color>(); readonly List<int> m_I = new List<int>();

            public void Box(Vector3 c, Vector3 size, Quaternion r, Color col)
            {
                Vector3 h = size * 0.5f;
                Vector3[] n = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
                foreach (var f in n)
                {
                    Vector3 u = Mathf.Abs(f.y) > 0.5f ? Vector3.right : Vector3.up, v = Vector3.Cross(f, u);
                    int b = m_V.Count;
                    for (int k = 0; k < 4; k++)
                    {
                        float su = (k == 0 || k == 3) ? -1 : 1, sv = k < 2 ? -1 : 1;
                        Vector3 p = Vector3.Scale(f + u * su + v * sv, h);
                        m_V.Add(c + r * p); m_N.Add(r * f); m_C.Add(col);
                    }
                    m_I.Add(b); m_I.Add(b + 2); m_I.Add(b + 1); m_I.Add(b); m_I.Add(b + 3); m_I.Add(b + 2);
                }
            }

            /// <summary>A cylinder along local +Z from z0 to z1 (radius r0 at z0, r1 at z1), capped.</summary>
            public void Cylinder(Vector3 c, Quaternion r, float r0, float r1, float z0, float z1, Color col, int seg = 20, bool caps = true, Color? capCol = null)
            {
                int b = m_V.Count;
                for (int s = 0; s <= seg; s++)
                {
                    float a = s * Mathf.PI * 2f / seg; Vector3 o = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                    Vector3 nn = (o + new Vector3(0, 0, (r0 - r1) / Mathf.Max(z1 - z0, 1e-4f))).normalized;
                    m_V.Add(c + r * (o * r0 + Vector3.forward * z0)); m_N.Add(r * nn); m_C.Add(col);
                    m_V.Add(c + r * (o * r1 + Vector3.forward * z1)); m_N.Add(r * nn); m_C.Add(col);
                }
                for (int s = 0; s < seg; s++) { int i = b + s * 2; m_I.Add(i); m_I.Add(i + 1); m_I.Add(i + 2); m_I.Add(i + 1); m_I.Add(i + 3); m_I.Add(i + 2); }
                if (!caps) return;
                Disc(c + r * (Vector3.forward * z1), r * Quaternion.identity, r1, capCol ?? col, seg, false);
                Disc(c + r * (Vector3.forward * z0), r * Quaternion.Euler(180f, 0f, 0f), r0, col, seg, false);
            }

            /// <summary>An oval slab (rounded rectangle-like pulse generator) along local +Z, radii rx by ry, capped.</summary>
            public void Oval(Vector3 c, Quaternion r, float rx, float ry, float z0, float z1, Color col, int seg = 32)
            {
                int b = m_V.Count;
                for (int s = 0; s <= seg; s++)
                {
                    float a = s * Mathf.PI * 2f / seg; Vector3 o = new Vector3(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry, 0f), nn = new Vector3(Mathf.Cos(a) / rx, Mathf.Sin(a) / ry, 0f).normalized;
                    m_V.Add(c + r * (o + Vector3.forward * z0)); m_N.Add(r * nn); m_C.Add(col);
                    m_V.Add(c + r * (o + Vector3.forward * z1)); m_N.Add(r * nn); m_C.Add(col);
                }
                for (int s = 0; s < seg; s++) { int i = b + s * 2; m_I.Add(i); m_I.Add(i + 1); m_I.Add(i + 2); m_I.Add(i + 1); m_I.Add(i + 3); m_I.Add(i + 2); }
                foreach (float z in new[] { z0, z1 })
                {
                    int cb = m_V.Count; Vector3 fn = r * (z == z1 ? Vector3.forward : Vector3.back);
                    m_V.Add(c + r * (Vector3.forward * z)); m_N.Add(fn); m_C.Add(col);
                    for (int s = 0; s <= seg; s++) { float a = s * Mathf.PI * 2f / seg; m_V.Add(c + r * new Vector3(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry, z)); m_N.Add(fn); m_C.Add(col); }
                    for (int s = 0; s < seg; s++) { m_I.Add(cb); m_I.Add(cb + 1 + s); m_I.Add(cb + 2 + s); }
                }
            }

            /// <summary>A disc facing local +Z (of rotation r).</summary>
            public void Disc(Vector3 c, Quaternion r, float rad, Color col, int seg = 20, bool _ = false)
            {
                int b = m_V.Count;
                m_V.Add(c); m_N.Add(r * Vector3.forward); m_C.Add(col);
                for (int s = 0; s <= seg; s++)
                {
                    float a = s * Mathf.PI * 2f / seg;
                    m_V.Add(c + r * new Vector3(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad, 0f)); m_N.Add(r * Vector3.forward); m_C.Add(col);
                }
                for (int s = 0; s < seg; s++) { m_I.Add(b); m_I.Add(b + 1 + s); m_I.Add(b + 2 + s); }
            }

            public void Sphere(Vector3 c, float rad, Color col, int seg = 12)
            {
                int b = m_V.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float th = Mathf.PI * i / seg;
                    for (int j = 0; j <= seg * 2; j++)
                    {
                        float ph = Mathf.PI * j / seg;
                        Vector3 n = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                        m_V.Add(c + n * rad); m_N.Add(n); m_C.Add(col);
                    }
                }
                int w = seg * 2 + 1;
                for (int i = 0; i < seg; i++) for (int j = 0; j < seg * 2; j++)
                {
                    int a = b + i * w + j;
                    m_I.Add(a); m_I.Add(a + 1); m_I.Add(a + w); m_I.Add(a + 1); m_I.Add(a + w + 1); m_I.Add(a + w);
                }
            }

            /// <summary>A hemispherical shell (outer and inner surface, rim), opening along +axis.</summary>
            public void Hemisphere(Vector3 c, Vector3 axis, float rOut, float rIn, Color col, int seg = 16)
            {
                var q = Quaternion.FromToRotation(Vector3.up, -axis.normalized);   // the dome bulges away from the opening
                foreach (var (r, flip) in new[] { (rOut, false), (rIn, true) })
                {
                    int b = m_V.Count;
                    for (int i = 0; i <= seg / 2; i++)
                    {
                        float th = Mathf.PI * 0.5f * i / (seg / 2);
                        for (int j = 0; j <= seg; j++)
                        {
                            float ph = Mathf.PI * 2f * j / seg;
                            Vector3 n = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                            m_V.Add(c + q * n * r); m_N.Add(q * (flip ? -n : n)); m_C.Add(col);
                        }
                    }
                    int w = seg + 1;
                    for (int i = 0; i < seg / 2; i++) for (int j = 0; j < seg; j++)
                    {
                        int a = b + i * w + j;
                        m_I.Add(a); m_I.Add(a + 1); m_I.Add(a + w); m_I.Add(a + 1); m_I.Add(a + w + 1); m_I.Add(a + w);
                    }
                }
            }

            /// <summary>A round tube through the points (leads, grafts, rods), closed at both ends.</summary>
            public void Tube(IList<Vector3> pts, float r, Color col, int seg = 8)
            {
                if (pts.Count < 2) return;
                Vector3 prevSide = Vector3.zero;
                int b0 = m_V.Count;
                for (int i = 0; i < pts.Count; i++)
                {
                    Vector3 t = (pts[Mathf.Min(i + 1, pts.Count - 1)] - pts[Mathf.Max(i - 1, 0)]).normalized;
                    Vector3 side = prevSide.sqrMagnitude < 0.5f ? Vector3.Cross(t, Mathf.Abs(t.y) < 0.9f ? Vector3.up : Vector3.right).normalized : Vector3.ProjectOnPlane(prevSide, t).normalized;
                    Vector3 up = Vector3.Cross(t, side); prevSide = side;
                    for (int s = 0; s <= seg; s++)
                    {
                        float a = s * Mathf.PI * 2f / seg; Vector3 n = side * Mathf.Cos(a) + up * Mathf.Sin(a);
                        m_V.Add(pts[i] + n * r); m_N.Add(n); m_C.Add(col);
                    }
                }
                for (int i = 0; i < pts.Count - 1; i++) for (int s = 0; s < seg; s++)
                {
                    int a = b0 + i * (seg + 1) + s, b = a + seg + 1;
                    m_I.Add(a); m_I.Add(b); m_I.Add(a + 1); m_I.Add(a + 1); m_I.Add(b); m_I.Add(b + 1);
                }
                Sphere(pts[0], r, col, 6); Sphere(pts[pts.Count - 1], r, col, 6);
            }

            /// <summary>A thick ring along local +Z from z0 to z1 (a scanner's bore and housing): inner and outer walls and
            /// both faces. square: the outside a rounded square (a CT gantry's cover), the bore round.</summary>
            public void Ring(Vector3 c, Quaternion r, float rIn, float rOut, float z0, float z1, Color col, int seg = 48, bool square = false)
            {
                Vector3 Out(float a)
                {
                    float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                    float k = square ? 1f / Mathf.Pow(Mathf.Pow(Mathf.Abs(ca), 6f) + Mathf.Pow(Mathf.Abs(sa), 6f), 1f / 6f) : 1f;
                    return new Vector3(ca, sa, 0f) * rOut * k;
                }
                for (int s = 0; s < seg; s++)
                {
                    float a0 = s * Mathf.PI * 2f / seg, a1 = (s + 1) * Mathf.PI * 2f / seg;
                    Vector3 i0 = new Vector3(Mathf.Cos(a0), Mathf.Sin(a0), 0f) * rIn, i1 = new Vector3(Mathf.Cos(a1), Mathf.Sin(a1), 0f) * rIn;
                    Vector3 o0 = Out(a0), o1 = Out(a1);
                    Vector3 zA = Vector3.forward * z0, zB = Vector3.forward * z1;
                    Quad(c, r, o0 + zA, o1 + zA, o1 + zB, o0 + zB, ((o0 + o1) * 0.5f).normalized, col);        // outside
                    Quad(c, r, i1 + zA, i0 + zA, i0 + zB, i1 + zB, -((i0 + i1) * 0.5f).normalized, col);       // the bore
                    Quad(c, r, i0 + zB, o0 + zB, o1 + zB, i1 + zB, Vector3.forward, col);                     // the faces
                    Quad(c, r, i1 + zA, o1 + zA, o0 + zA, i0 + zA, Vector3.back, col);
                }
            }

            void Quad(Vector3 c, Quaternion r, Vector3 a, Vector3 b, Vector3 cc, Vector3 d, Vector3 n, Color col)
            {
                int k = m_V.Count;
                foreach (var p in new[] { a, b, cc, d }) { m_V.Add(c + r * p); m_N.Add(r * n); m_C.Add(col); }
                m_I.Add(k); m_I.Add(k + 1); m_I.Add(k + 2); m_I.Add(k); m_I.Add(k + 2); m_I.Add(k + 3);
            }

            /// <summary>A screw along local +Z of rot from c: shaft with thread ridges, and a head at the start.</summary>
            public void Screw(Vector3 c, Quaternion rot, float r, float len, float headR, float headLen, Color col, Color headCol)
            {
                int rings = Mathf.Max(3, Mathf.RoundToInt(len / (r * 1.1f)));
                for (int k = 0; k < rings; k++)
                {
                    float z0 = len * k / rings, z1 = len * (k + 0.5f) / rings, z2 = len * (k + 1f) / rings;
                    float tip = k == rings - 1 ? 0.35f : 1f;
                    Cylinder(c, rot, r * 1.18f, r * 1.18f * (k == rings - 1 ? 0.6f : 1f), z0, z1, col, 10, false);
                    Cylinder(c, rot, r * 0.9f, r * 0.9f * tip, z1, z2, col * 0.85f, 10, k == rings - 1);
                }
                Cylinder(c, rot, headR, headR, -headLen, 0f, headCol, 14, true);
            }

            public Mesh Build(string name, out int tris)
            {
                var m = new Mesh { name = name, indexFormat = m_V.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                m.SetVertices(m_V); m.SetNormals(m_N); m.SetColors(m_C); m.SetTriangles(m_I, 0); m.RecalculateBounds();
                tris = m_I.Count / 3;
                return m;
            }
        }
    }
}
