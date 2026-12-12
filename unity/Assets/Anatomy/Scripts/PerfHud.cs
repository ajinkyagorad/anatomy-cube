using System.Text;
using TMPro;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Frame rate and scene cost, parked low in the view.
    ///
    /// Worth having permanently in this module rather than behind a debug flag: the
    /// whole set is 3.65 M faces and switching a system on or off changes the cost by
    /// an order of magnitude. Without a number on screen the only feedback is "it feels
    /// worse", which is not something you can tune against while wearing the headset.
    ///
    /// Shows the worst frame as well as the average, because on a headset it is the stalls
    /// that are felt, not the mean — an app can average 72 and still be unpleasant.
    /// </summary>
    public class PerfHud : MonoBehaviour
    {
        [Tooltip("Seconds between readout updates. Too fast is unreadable.")]
        public float Interval = 0.5f;

        // Placement is no longer this component's business. It used to own a Distance
        // and a Drop, and so did the loading status and the exit countdown - three
        // head-anchored readouts choosing their own spot with no knowledge of each
        // other, ending up stacked down the middle of the view at the same depth as the
        // body they were describing. HeadHud owns the layout now.

        [Tooltip("Testing only: beep below 60 application FPS; no extra warning overlay.")]
        public bool BeepBelow60;
        readonly FrameRateAlarm m_Alarm = new FrameRateAlarm();
        XrHands m_Hands;
        AnatomyViewer m_Viewer;
        AnatomyCubeSection m_Cube;
        TextMeshPro m_Label;

        const int Window = 180;              // ~2.5 s of frames at 72 Hz
        readonly float[] m_Frames = new float[Window];
        int m_Count, m_Cursor;
        float m_Next;

        void Start()
        {
            m_Viewer = GetComponent<AnatomyViewer>();
            m_Hands = GetComponent<XrHands>();
            m_Cube = GetComponent<AnatomyCubeSection>();
        }

        /// <summary>
        /// Built on whichever frame the head camera first exists, not on the one frame
        /// Start happens to run.
        ///
        /// This used to give up silently if the rig's camera was not yet enabled, and
        /// the readout was then absent for the life of the scene - which is the same
        /// class of fault as the body being placed against a pose that had not arrived,
        /// with the added insult that the one instrument that could have reported the
        /// problem is the one that went missing.
        /// </summary>
        void TryBuild()
        {
            var head = HeadRig.FindHeadCamera();
            if (head == null) return;

            m_Label = HoloFactory.Label(
                head.transform, "",
                HeadHud.Slot(HeadHud.Row.Perf), HeadHud.SizeOf(HeadHud.Row.Perf),
                new Color(1f, 1f, 1f, 0.8f), TextAlignmentOptions.Right);
            m_Label.gameObject.name = "Perf HUD";
        }

        void Update()
        {
            if (m_Label == null) TryBuild();

            float dt = Time.unscaledDeltaTime;
            bool eligible=BeepBelow60 && m_Viewer!=null && m_Viewer.GeometryReady &&
                !m_Viewer.RegionLoading && m_Hands!=null && m_Hands.HasInputFocus;
            if (m_Alarm.Sample(dt,eligible)) AnatomySounds.LowFps();
            if (dt > 0f)
            {
                m_Frames[m_Cursor] = dt;
                m_Cursor = (m_Cursor + 1) % Window;
                if (m_Count < Window) m_Count++;
            }

            if (m_Label == null) return;
            bool show = m_Cube == null || !m_Cube.CellularActive || m_Cube.CellPerfShown;
            if (m_Label.enabled != show) m_Label.enabled = show;
            if (!show || Time.unscaledTime < m_Next) return;
            m_Next = Time.unscaledTime + Interval;

            m_Label.text = Compose();
        }

        string Compose()
        {
            float sum = 0f, worst = 0f;
            for (int i = 0; i < m_Count; i++)
            {
                sum += m_Frames[i];
                if (m_Frames[i] > worst) worst = m_Frames[i];
            }

            float avg = m_Count > 0 ? sum / m_Count : 0f;
            float fps = avg > 0f ? 1f / avg : 0f;
            float low = worst > 0f ? 1f / worst : 0f;

            // TextMeshPro's <alpha> is a one-way switch with no closing form: writing
            // </alpha> renders those seven characters literally, which is exactly what
            // a capture showed on screen. Reset with <alpha=#FF> instead.
            var sb = new StringBuilder();
            sb.Append($"{fps:0} FPS   <alpha=#88>worst {low:0}<alpha=#FF>");
            // The Guardian per room (AnatomyBoundary): "boundary: hidden (passthrough)" / "boundary: shown (VR room)".
            string boundary = AnatomyBoundary.Status;
            if (boundary.Length > 0) sb.Append($"\n<size=75%><alpha=#77>{boundary}<alpha=#FF></size>");

            if (m_Viewer != null && m_Viewer.Systems.Count > 0)
            {
                int visible = 0, tris = 0, structures = 0;
                for (int i = 0; i < m_Viewer.Systems.Count; i++)
                {
                    if (!m_Viewer.IsSystemVisible(i)) continue;
                    visible++;
                    tris += m_Viewer.Systems[i].FaceCount;
                    structures += m_Viewer.Systems[i].Structures.Count;
                }

                // "7 of 9 shown", not "7/9 systems".
                //
                // This row counts the layers currently DRAWN, because that is what the
                // triangle figure beside it is a cost for - but written as a bare
                // fraction, on a readout that appears while the app is still starting, it
                // reads as a progress bar that stopped at seven. It was reported as the
                // app failing to load two of its nine systems, which it never does: two
                // start switched off on purpose. The word carries the whole difference.
                sb.Append($"\n<size=75%><alpha=#77>{visible} of {m_Viewer.Systems.Count} shown - " +
                          $"{structures} parts - {tris / 1000}k tris<alpha=#FF></size>");
            }

            return sb.ToString();
        }
    }
}
