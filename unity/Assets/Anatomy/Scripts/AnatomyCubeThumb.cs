using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Hands;

namespace Anatomy
{
    /// <summary>
    /// THUMB STICK (round 5, owner: "the joystick on the thumb ... on the index finger ... to rotate this
    /// remote cube using that joystick on the thumb"). A tracked hand's thumb tip laid on the side of
    /// its own index finger (the middle phalanx) becomes a joystick: where it first touches is the
    /// centre, sliding along the finger is up / down, rolling across it is left / right (about 1.2 cm
    /// is full deflection). It turns the viewer box (REMOTE or a zoomed sequence) - left / right spins
    /// it, up / down tilts it - and otherwise turns the body. A pinch (thumb to index TIP) never
    /// engages it, and lifting the thumb lets go. A small ring at the thumb tip shows it is held.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        static readonly XRHandJointID[] s_ThumbJoints =
        {
            XRHandJointID.ThumbTip, XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate,
            XRHandJointID.IndexDistal, XRHandJointID.IndexTip, XRHandJointID.Wrist, XRHandJointID.LittleProximal,
        };
        readonly Vector3[] m_ThumbPos = new Vector3[7];

        sealed class ThumbStick { public bool Held; public Vector2 Centre; public float Away; public Vector2 Value; }
        readonly ThumbStick[] m_Thumbs = { new ThumbStick(), new ThumbStick() };   // left, right
        LineRenderer m_ThumbRing, m_ThumbKnob;
        public Vector2 ThumbStickValue(bool right) => m_Thumbs[right ? 1 : 0].Value;
        public bool ThumbStickHeld(bool right) => m_Thumbs[right ? 1 : 0].Held;

        const float ThumbEngage = 0.016f, ThumbRelease = 0.028f, ThumbFull = 0.012f;

        /// <summary>Reads both hands; returns the thumb-tip world position of a held stick (for the ring).</summary>
        void UpdateThumbSticks(float dt)
        {
            // Off (round 8, owner: the enlarged cube "starts rotating by itself because it noisily gets the hand
            // input ... nobody has time to play, just make it obvious to grab it"): a held viewer now turns with
            // the hand that holds it (HoldViewer).
            if (!ShipThumb) { DrawThumbRing(false, default, default, default, default); return; }
            Vector3 ringAt = Vector3.zero, ringN = Vector3.up, ringA = Vector3.right, ringB = Vector3.forward, knobAt = Vector3.zero; bool ring = false;
            for (int h = 0; h < 2; h++)
            {
                var st = m_Thumbs[h];
                bool right = h == 1;
                if (!HandGestures.TryJoints(right, s_ThumbJoints, m_ThumbPos)) { st.Held = false; st.Value = Vector2.zero; continue; }
                Vector3 T = m_ThumbPos[0], P = m_ThumbPos[1], I = m_ThumbPos[2], D = m_ThumbPos[3], tip = m_ThumbPos[4], W = m_ThumbPos[5], L = m_ThumbPos[6];
                // The finger's frame: along the index finger, out of the palm, and across.
                Vector3 along = (D - P).normalized;
                Vector3 n = right ? Vector3.Cross(P - W, L - W) : Vector3.Cross(L - W, P - W);
                n = n.sqrMagnitude > 1e-8f ? n.normalized : Vector3.up;
                Vector3 across = Vector3.Cross(n, along).normalized;
                // Distance from the thumb tip to the middle phalanx (I..D).
                Vector3 seg = D - I; float t = Mathf.Clamp01(Vector3.Dot(T - I, seg) / Mathf.Max(seg.sqrMagnitude, 1e-8f));
                float d = Vector3.Distance(T, I + seg * t);
                bool pinching = Vector3.Distance(T, tip) < 0.03f;
                Vector2 local = new Vector2(Vector3.Dot(T - I, across), Vector3.Dot(T - I, along));
                if (!st.Held)
                {
                    if (d < ThumbEngage && !pinching) { st.Held = true; st.Centre = local; st.Away = 0f; }
                }
                else
                {
                    st.Away = d > ThumbRelease || pinching ? st.Away + dt : 0f;
                    if (st.Away > 0.15f) st.Held = false;
                }
                if (!st.Held) { st.Value = Vector2.zero; continue; }
                Vector2 v = (local - st.Centre) / ThumbFull;
                if (!right) v.x = -v.x;   // the same thumb roll means the same way on both hands
                v = Vector2.ClampMagnitude(v, 1f);
                st.Value = v.magnitude < 0.2f ? Vector2.zero : v;
                // The joystick drawn on the hand (round 7: "show the actual joystick there ... to see how it
                // moves"): its base where the thumb first touched, its knob where the thumb is now.
                Vector3 baseT = I + across * st.Centre.x + along * st.Centre.y;
                Vector3 W2(Vector3 q) => Hands != null ? Hands.ToWorld(q) : q;
                Vector3 D2(Vector3 q) => Hands != null && Hands.Space != null ? Hands.Space.TransformDirection(q) : q;
                ring = true; ringAt = W2(baseT); knobAt = W2(T);
                ringN = D2(n); ringA = D2(across).normalized; ringB = D2(along).normalized;
            }
            DrawThumbRing(ring, ringAt, ringA, ringB, knobAt);
            ApplyThumbSticks(dt);
        }

        void ApplyThumbSticks(float dt)
        {
            Vector2 v = m_Thumbs[0].Value + m_Thumbs[1].Value;
            if (v == Vector2.zero) return;
            v = Vector2.ClampMagnitude(v, 1f);
            bool viewer = m_Viewer != null && m_Viewer.gameObject.activeInHierarchy && (Remote || StoryZoomed);
            if (viewer)
            {
                var cam = Camera.main;
                Vector3 r = cam != null ? cam.transform.right : Vector3.right;
                m_ViewerSpin = Quaternion.AngleAxis(-v.x * 90f * dt, Vector3.up) * Quaternion.AngleAxis(v.y * 60f * dt, r) * m_ViewerSpin;
            }
            else if (Mathf.Abs(v.x) > 0f) TurnBody(-v.x * 60f * dt);
        }

        LineRenderer ThumbLine(string name, int n, float width)
        {
            var lr = new GameObject(name).AddComponent<LineRenderer>();
            lr.useWorldSpace = true; lr.loop = true; lr.positionCount = n; lr.widthMultiplier = width;
            lr.sharedMaterial = new Material(Shader.Find("Sprites/Default")) { name = name, color = new Color(0.5f, 0.95f, 1f, 0.9f) };
            lr.shadowCastingMode = ShadowCastingMode.Off;
            return lr;
        }

        /// <summary>The base ring (full deflection at its edge) and the knob, on the side of the index finger.</summary>
        void DrawThumbRing(bool on, Vector3 at, Vector3 a, Vector3 b, Vector3 knob)
        {
            if (m_ThumbRing == null) { if (!on) return; m_ThumbRing = ThumbLine("Thumb stick base", 28, 0.0012f); m_ThumbKnob = ThumbLine("Thumb stick knob", 14, 0.0022f); }
            m_ThumbRing.enabled = m_ThumbKnob.enabled = on;
            if (!on) return;
            // The knob stays on the base's plane, clamped to its rim.
            Vector3 d = knob - at; Vector3 k = at + Vector3.ClampMagnitude(a * Vector3.Dot(d, a) + b * Vector3.Dot(d, b), ThumbFull);
            for (int i = 0; i < 28; i++) { float t = Mathf.PI * 2f * i / 28; m_ThumbRing.SetPosition(i, at + (a * Mathf.Cos(t) + b * Mathf.Sin(t)) * ThumbFull); }
            for (int i = 0; i < 14; i++) { float t = Mathf.PI * 2f * i / 14; m_ThumbKnob.SetPosition(i, k + (a * Mathf.Cos(t) + b * Mathf.Sin(t)) * 0.004f); }
        }
    }
}
