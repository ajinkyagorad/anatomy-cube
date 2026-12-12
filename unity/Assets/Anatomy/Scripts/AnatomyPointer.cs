using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Draws the right hand's ray and the reticle at its end.
    ///
    /// This app had no pointer at all. Every verb in it - hover, extract, drag a layer,
    /// press a row on the wrist panel - is aimed with a ray that was completely invisible,
    /// so a mis-aimed ray could only be experienced as the app picking the wrong thing at
    /// random. It is also the only feedback that says anything at all on the hand-tracking
    /// path, where there are no haptics to fall back on.
    ///
    /// Two states, and they have to be told apart at a glance:
    ///   - free: a short cyan ray fading out, nothing under it
    ///   - on a target: the ray stops dead at the surface and a ring lands on it, amber
    ///     for a control (a wrist row, an extracted piece) and cyan for the body
    ///
    /// The ray stopping AT the hit is the important half. A ray that runs on through the
    /// figure gives no depth cue and looks identical whether it is on the near surface or
    /// three layers in.
    /// </summary>
    [RequireComponent(typeof(AnatomyViewer))]
    public class AnatomyPointer : MonoBehaviour
    {
        [Tooltip("How far the ray is drawn when it is not on anything.")]
        public float FreeLength = 0.6f;

        [Tooltip("Ray thickness in metres.")]
        public float Width = 0.004f;

        [Tooltip("Reticle diameter in metres, at one metre. Scaled with distance so it " +
                 "subtends a constant angle and stays visible across the room.")]
        public float ReticleSize = 0.02f;

        static readonly Color Free = new Color(0.35f, 0.75f, 1f, 1f);
        static readonly Color OnBody = new Color(0.55f, 0.9f, 1f, 1f);
        static readonly Color OnControl = new Color(1f, 0.72f, 0.3f, 1f);

        AnatomyViewer m_Viewer;
        XrHands m_Hands;

        LineRenderer m_Ray;
        Transform m_Reticle;
        MeshRenderer m_ReticleRing;
        Material m_RayMat, m_RingMat;

        void Awake()
        {
            m_Viewer = GetComponent<AnatomyViewer>();
            m_Hands = GetComponent<XrHands>();
            if (m_Hands == null) m_Hands = gameObject.AddComponent<XrHands>();
        }

        void Start()
        {
            MuteForeignRays();

            // Unparented and drawn in world space. Parenting it to the aim anchor would
            // be tidier and wrong: the anchor is deactivated the moment tracking drops,
            // which would take the ray's own enable state out of this component's hands.
            var root = new GameObject("Pointer");
            m_Ray = HoloFactory.Line(root.transform, "Ray", Free, Width, 1.8f, 0.6f);
            m_Ray.useWorldSpace = true;
            m_Ray.positionCount = 2;
            m_RayMat = m_Ray.sharedMaterial;

            m_ReticleRing = HoloFactory.RingGlow(root.transform, "Reticle", Vector3.zero,
                                                 ReticleSize, 0.22f, OnBody, 2.2f);
            m_Reticle = m_ReticleRing.transform;
            m_RingMat = m_ReticleRing.sharedMaterial;

            m_Ray.enabled = false;
            m_ReticleRing.enabled = false;
        }

        void LateUpdate()
        {
            // LateUpdate, so the ray is drawn from where the hand ended the frame rather
            // than from where it started it. Drawn a frame behind, a ray visibly lags the
            // hand during a sweep, which reads as the tracking being poor.
            if (m_Ray == null || m_Hands == null) return;

            var aim = m_Hands.InteractionAim;
            if (aim == null || !m_Hands.Interaction.Tracked)
            {
                m_Ray.enabled = false;
                m_ReticleRing.enabled = false;
                return;
            }

            var pick = m_Viewer.Pick;

            // Hands next to the wrist panel: the ray is for far buttons. Up close the
            // fingertip presses the row, and a ray crossing the palm is just noise.
            // Raycasts still run so pinch can reach the bottom rows the other hand covers.
            var menu = GetComponent<AnatomyWristMenu>();
            bool hideRay = m_Hands.Interaction.Source == HandSource.Hand &&
                           menu != null && menu.NearPanel(m_Hands.InteractionPokeWorld, 0.22f);
            if (hideRay)
            {
                m_Ray.enabled = false;
                m_ReticleRing.enabled = pick.WristRow;
                if (pick.WristRow)
                {
                    m_Reticle.position = pick.Point;
                    m_Reticle.rotation = Quaternion.LookRotation(aim.forward, Vector3.up);
                    m_Reticle.localScale = Vector3.one * (ReticleSize * 0.35f);
                    m_RingMat.SetColor(HoloTheme.BaseColorId, OnControl);
                }
                return;
            }

            Vector3 origin = aim.position;
            Vector3 dir = aim.forward;

            bool hit = pick.Distance > 0f;
            float length = hit ? pick.Distance : FreeLength;
            Vector3 end = hit ? pick.Point : origin + dir * FreeLength;

            var color = !hit ? Free : pick.OnBody ? OnBody : OnControl;

            m_Ray.enabled = true;
            m_Ray.SetPosition(0, origin);
            m_Ray.SetPosition(1, end);
            m_RayMat.SetColor(HoloTheme.BaseColorId, color);

            // Brighter with something under it, so the ray answers "am I on it" without
            // needing the reticle to be read.
            m_RayMat.SetFloat(HoloTheme.IntensityId, hit ? 2.6f : 1.4f);

            m_ReticleRing.enabled = hit;
            if (!hit) return;

            m_Reticle.position = end;

            // Facing the hand, not the head: the reticle marks a point on a surface that
            // the ray is arriving at, and turning it to the head makes it slide off that
            // surface at any oblique angle.
            m_Reticle.rotation = Quaternion.LookRotation(dir, Vector3.up);

            // Constant angular size. A fixed-metre reticle is a dot on the far side of
            // the room and a plate on a wrist panel 30 cm away.
            m_Reticle.localScale = Vector3.one * (ReticleSize * Mathf.Max(length, 0.25f));
            m_RingMat.SetColor(HoloTheme.BaseColorId, color);
        }

        void OnDestroy()
        {
            if (m_Ray != null) Destroy(m_Ray.transform.parent.gameObject);
        }

        /// <summary>
        /// The MR template ships its own ray visuals on both hands - an XRI line plus
        /// a pinch viz. Together with this pointer that is three rays, two of them
        /// from the same hand. Only this cyan/blue one should exist.
        ///
        /// Matched by type name so this file never has to compile against the template
        /// or XRI assemblies.
        /// </summary>
        static void MuteForeignRays()
        {
            string[] mute =
            {
                "XRInteractorLineVisual",
                "XRInteractorReticleVisual",
                "PinchVizController",
                "CurveVisualController",
            };

            int n = 0;
            foreach (var b in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
            {
                if (b == null) continue;
                string t = b.GetType().Name;
                for (int i = 0; i < mute.Length; i++)
                    if (t == mute[i]) { b.enabled = false; n++; break; }
            }

            if (n > 0) Debug.Log($"[Anatomy] muted {n} template ray visual(s).");
        }
    }
}
