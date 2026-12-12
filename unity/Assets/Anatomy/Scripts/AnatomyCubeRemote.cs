using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// REMOTE view (round 3): the lens still moves through the body, but what it cuts out is drawn
    /// magnified in a viewer cube beside the body, and the in-body lens is only a pulsing outline
    /// joined to the viewer by a thin line. Each lens chunk is drawn ONCE, at the viewer (the remote
    /// matrix is folded into its draw matrix, so culling and the triangle budget count only that),
    /// and the shader clips and styles it by where it came from (_RemoteToSource). The body is not
    /// cut while remote. The viewer can be grabbed (trigger on its outline), turned and resized
    /// with the stick while held, locked, or set to follow the gaze.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public bool Remote { get; private set; }
        public bool RemoteLocked, RemoteFollow;
        public float RemoteEdge = 0.5f;            // the viewer cube's edge, metres
        Transform m_Viewer;                        // position + rotation of the viewer (its scale is 1)
        MeshFilter m_ViewerWire; MeshRenderer m_ViewerRenderer;
        LineRenderer m_ViewerLink;
        Quaternion m_ViewerSpin = Quaternion.identity;   // the content's own turn, independent of the body

        /// <summary>World matrix that takes the lens region to the viewer, magnified.</summary>
        public Matrix4x4 RemoteMatrix
        {
            get
            {
                float k = RemoteEdge / Mathf.Max(m_Size, 0.02f);
                var src = Matrix4x4.TRS(m_Cube.position, m_Cube.rotation, Vector3.one);
                var dst = Matrix4x4.TRS(m_Viewer.position, m_Viewer.rotation * m_ViewerSpin, Vector3.one * k);
                return dst * src.inverse;
            }
        }

        public float RemoteMagnification => RemoteEdge / Mathf.Max(m_Size, 0.02f);

        /// <summary>Round 9 (owner: "once I press enlarge, it disrupts the what-happens session ... enlarge should just not
        /// work there"): while a sequence plays, ENLARGE and BRING BACK leave it alone and say why.</summary>
        void ToggleEnlarge()
        {
            if (m_StoryActive) { Notify("ENLARGE is for the lens; the sequence opens its own boxes", false); return; }
            SetRemote(!Remote);
        }

        void BringBack()
        {
            if (m_StoryActive) { Notify("BRING BACK is for the enlarged lens box, outside the sequences", false); return; }
            if (!Remote) SetRemote(true);
            PlaceViewer();
        }

        public void SetRemote(bool on)
        {
            Remote = on;
            if (on && m_Viewer == null) BuildViewer();
            if (on) PlaceViewer();
            if (m_Viewer != null) m_Viewer.gameObject.SetActive(on);
            if (!on && !StoryZoomed) ViewerActive = false;
            Notify(on ? $"ENLARGED: the lens region is shown {RemoteMagnification:F1}x in the box - grab it to move and turn it" : "ENLARGE off: the lens cuts the body again", false);
        }

        void BuildViewer()
        {
            var go = new GameObject("Remote viewer");
            m_Viewer = go.transform;
            var wire = new GameObject("Remote viewer outline");
            wire.transform.SetParent(m_Viewer, false);
            m_ViewerWire = wire.AddComponent<MeshFilter>();
            m_ViewerRenderer = wire.AddComponent<MeshRenderer>();
            m_ViewerRenderer.sharedMaterial = new Material(Shader.Find("Sprites/Default")) { name = "Remote viewer wire", color = new Color(1f, 1f, 1f, 0.9f) };
            m_ViewerRenderer.shadowCastingMode = ShadowCastingMode.Off;
            m_ViewerLink = NewLine("Remote link", 0.0012f);
        }

        /// <summary>Beside the body, on the side away from the panel, at chest height, facing the viewer.</summary>
        public void PlaceViewer()
        {
            if (m_Viewer == null) return;
            var cam = Camera.main;
            Vector3 eye = cam != null ? cam.transform.position : new Vector3(0f, 1.6f, 0f);
            Vector3 centre = BodyCentre;
            Vector3 toBody = Vector3.ProjectOnPlane(centre - eye, Vector3.up); if (toBody.sqrMagnitude < 1e-4f) toBody = Vector3.forward; toBody.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, toBody);
            // The panel is placed to the user's left, so the viewer goes right (unless the panel was moved there).
            float side = m_Menu != null && Vector3.Dot(m_Menu.transform.position - eye, right) > 0.1f ? -1f : 1f;
            float half = Mathf.Max(m_BodyMax.x - m_BodyMin.x, m_BodyMax.z - m_BodyMin.z) * 0.5f * BodyScale;
            Vector3 p = centre + right * side * (half + RemoteEdge * 0.75f + 0.1f);
            p.y = Mathf.Clamp(eye.y - 0.2f, 0.6f, 2.2f);
            m_Viewer.position = p;
            m_Viewer.rotation = m_Body != null ? m_Body.rotation : Quaternion.identity;
            m_ViewerSpin = Quaternion.identity;
        }

        void UpdateRemote(float dt)
        {
            Shader.SetGlobalFloat("_RemoteMode", Remote ? 1f : 0f);
            if (!Remote || m_Viewer == null) { if (m_ViewerLink != null) m_ViewerLink.enabled = false; return; }
            var cam0 = Camera.main;
            bool held = m_LeftCtl.Mode == Hold.Viewer || m_RightCtl.Mode == Hold.Viewer;
            if (RemoteFollow && !RemoteLocked && cam0 != null && !held)
            {
                // Round 4 (owner: a big viewer following the head "obstructs everything and I can't
                // even see the menu"): it follows on the side AWAY from the panel, further out the
                // bigger it is, and while following it is never larger than 60 cm.
                RemoteEdge = Mathf.Min(RemoteEdge, 0.6f);
                Vector3 f = Vector3.ProjectOnPlane(cam0.transform.forward, Vector3.up).normalized;
                Vector3 r = Vector3.Cross(Vector3.up, f);
                float side = m_Menu != null && Vector3.Dot(m_Menu.transform.position - cam0.transform.position, r) > 0f ? -1f : 1f;
                Vector3 want = cam0.transform.position + f * (0.7f + RemoteEdge * 0.5f) + r * side * (0.25f + RemoteEdge * 0.6f) - Vector3.up * 0.15f;
                m_Viewer.position = Vector3.Lerp(m_Viewer.position, want, 1f - Mathf.Exp(-dt * 2f));
            }
            // Never between the eyes and the panel: step aside, away from it.
            if (cam0 != null && m_Menu != null && !held)
            {
                Vector3 eye = cam0.transform.position, to = m_Menu.transform.position - eye;
                var bb = new Bounds(m_Viewer.position, Vector3.one * RemoteEdge * 1.1f);
                if (bb.IntersectRay(new Ray(eye, to.normalized), out float t) && t < to.magnitude)
                {
                    Vector3 away = Vector3.ProjectOnPlane(m_Viewer.position - m_Menu.transform.position, to).normalized;
                    if (away.sqrMagnitude < 1e-4f) away = Vector3.Cross(Vector3.up, to.normalized);
                    m_Viewer.position += away * Mathf.Min(0.6f * dt + 0.01f, RemoteEdge);
                }
            }
            var M = RemoteMatrix;
            Shader.SetGlobalMatrix("_RemoteMatrix", M);
            Shader.SetGlobalMatrix("_RemoteToSource", M.inverse);
            // The outline: the lens shape at the viewer's size, same budget colour as the lens.
            m_ViewerWire.sharedMesh = m_WireFilter.sharedMesh;
            m_ViewerWire.transform.localRotation = m_ViewerSpin;
            m_ViewerWire.transform.localScale = Vector3.one * RemoteEdge;
            var zone = AnatomyCubeMenu.Zone(BudgetUsed, LensLimited);
            // White box, white edges (round 4: "I want white colored cube ... white edges").
            m_ViewerRenderer.sharedMaterial.color = ViewerWireColour();
            m_ViewerLink.enabled = true;
            m_ViewerLink.SetPosition(0, m_Cube.position); m_ViewerLink.SetPosition(1, m_Viewer.position);
            m_ViewerLink.startColor = new Color(zone.r, zone.g, zone.b, 0.6f); m_ViewerLink.endColor = new Color(zone.r, zone.g, zone.b, 0.25f);
        }

        /// <summary>The box's outline: pulsing white while it is the active box (round 10), dimmer while the lens is, grey when locked.</summary>
        Color ViewerWireColour() => RemoteLocked ? new Color(0.7f, 0.7f, 0.7f, 0.9f)
            : ViewerActive ? Color.Lerp(Color.white, new Color(0.75f, 0.75f, 0.75f), 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f))
            : new Color(1f, 1f, 1f, LensSelected ? 0.45f : 0.85f);

        /// <summary>Ray against the viewer cube (world metres along the ray), MaxValue if missed.</summary>
        float ViewerRay(Ray ray)
        {
            if ((!Remote && !StoryZoomed) || m_Viewer == null || RemoteLocked) return float.MaxValue;
            var b = new Bounds(m_Viewer.position, Vector3.one * RemoteEdge * 1.05f);
            float best = b.IntersectRay(ray, out float t) ? t : float.MaxValue;
            // Round 11 (owner: "I cannot touch/interact with the level-3 box"): box 3 takes the ray too; holding it moves
            // the row (box 3 keeps its place right of box 2).
            // Box 3 wins when the ray is on it (round 11, owner: "the second box's hit area blocks the third").
            if (SubCubeShown && new Bounds(SubCubeCentre, Vector3.one * Box3Edge * 1.05f).IntersectRay(ray, out float t3)) best = t3;
            return best;
        }

        /// <summary>
        /// While the viewer is held it moves with the ray and its content turns with the HAND, like a box held in it
        /// (round 8, owner: "the user can just rotate their hand in 3D space after grabbing that cube, to hold it
        /// naturally"). Stick Y still resizes it on a controller.
        /// </summary>
        void HoldViewer(Transform aim, Vector3 local, Quaternion frame, Quaternion rotLocal, Vector2 stick, float dt)
        {
            m_Viewer.position = aim.position + aim.rotation * local;
            ViewerTurnTo(frame, rotLocal, 1f - Mathf.Exp(-dt * 25f));   // a little smoothing against tracking jitter
            if (Mathf.Abs(stick.y) > 0.25f) RemoteEdge = Mathf.Clamp(RemoteEdge * (1f + stick.y * 0.9f * dt), 0.2f, 1.2f);
        }

        void ViewerTurnTo(Quaternion frame, Quaternion rotLocal, float k)
            => ViewerContentRotation = Quaternion.Slerp(ViewerContentRotation, frame * rotLocal, k);

        /// <summary>World rotation of what the viewer shows (remote: the viewer's frame and its spin; zoom: the spin on the body's).</summary>
        Quaternion ViewerContentRotation
        {
            get => StoryZoomed || m_Viewer == null ? m_ViewerSpin * BodyT.rotation : m_Viewer.rotation * m_ViewerSpin;
            set => m_ViewerSpin = StoryZoomed || m_Viewer == null ? value * Quaternion.Inverse(BodyT.rotation) : Quaternion.Inverse(m_Viewer.rotation) * value;
        }

        /// <summary>The holding hand's own orientation: a tracked hand's wrist-to-knuckles and back-of-hand axes (its aim ray
        /// runs from the shoulder through the pinch and does not turn with the wrist); a controller's grip pose.</summary>
        Quaternion HoldFrame(XrHands.HandState state, Transform grip, Transform aim)
        {
            if (state.Source == HandSource.Hand && state.PalmForward.sqrMagnitude > 0.5f && state.PalmNormal.sqrMagnitude > 0.5f)
            {
                var sp = Hands != null ? Hands.Space : null;
                Vector3 f = sp != null ? sp.TransformDirection(state.PalmForward) : state.PalmForward;
                Vector3 back = -(sp != null ? sp.TransformDirection(state.PalmNormal) : state.PalmNormal);
                return Quaternion.LookRotation(f, back);
            }
            return grip != null ? grip.rotation : aim.rotation;
        }

        public Vector3 ViewerPosition => m_Viewer != null ? m_Viewer.position : Vector3.zero;
    }
}
