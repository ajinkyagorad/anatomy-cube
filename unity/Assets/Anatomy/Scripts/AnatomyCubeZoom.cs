using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// ZOOMED sequences (round 4, owner: "if it's very localized animation, it's better to have it big
    /// size so the user can understand, like for ear ... have an option to show it separately as a
    /// zoomed in version of it, or show it in the body itself").
    ///
    /// SHOW: AUTO / IN BODY / ZOOMED. AUTO zooms when the sequence's structures span less than 30 cm
    /// (an ear, an eye, the heart) and stays in the body when they run through it (touch: fingertip to
    /// cortex). Zoomed, the sequence's meshes are drawn ONCE, magnified to about 40 cm beside the
    /// body at a comfortable distance, or into the REMOTE viewer cube at its size when REMOTE is on
    /// (no extra triangles); a box in the body marks where the region
    /// is, joined to the zoomed copy by a line. Stimuli and callouts follow the zoom.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public int StoryZoomMode;   // 0 AUTO, 1 BODY, 2 ZOOM (one box), 3 ZOOM 2 BOXES (plus the sub-cube)
        static readonly string[] ZoomModeNames = { "AUTO", "BODY", "ZOOM", "ZOOM 2 BOXES" };   // short (round 4: the long labels confused)
        public const float ZoomBelow = 0.30f, ZoomSize = 0.40f;
        /// <summary>ZOOM never magnifies more than this (round 5: "zoom selects the full body, and it's just wrong").</summary>
        public const float ZoomMax = 0.65f;
        /// <summary>The region box is this much bigger than what the sequence shows; the viewer replicates exactly that box.</summary>
        const float ZoomPad = 1.1f;
        public bool StoryZoomed { get; private set; }
        public float StoryZoomFactor { get; private set; } = 1f;
        Matrix4x4 m_ZoomMatrix = Matrix4x4.identity;
        Vector3 m_ZoomCentre, m_ZoomTarget; float m_ZoomExtent;
        /// <summary>Round 11 (owner: "the second box ... does not need to be a cube: it can be a cuboid ... size and focus it
        /// properly"): box 2's region per body axis (world metres, unpadded); m_ZoomExtent is its largest side.</summary>
        Vector3 m_ZoomSize = Vector3.one * 0.1f;
        Material m_ZoomWireMat; LineRenderer m_ZoomLine;

        /// <summary>The BOXES slider moved: re-frame the running sequence for the new number of boxes.</summary>
        void ApplyZoomMode()
        {
            if (m_StoryActive) BeginZoom(true);   // round 11: the row stays where it is when the box count changes
            Notify(StoryZoomMode == 1 ? "BODY ONLY: nothing magnified" : StoryZoomMode == 2 ? "ONE BOX: the local system magnified beside the body"
                : "TWO BOXES: the local system, and a close-up of the part being explained", false);
        }

        public void CycleZoomMode()
        {
            StoryZoomMode = (StoryZoomMode + 1) % 4;
            if (m_StoryActive) BeginZoom(true);
            Notify("SHOW " + ZoomModeNames[StoryZoomMode] + (StoryZoomMode == 0 ? ": small regions zoomed, pathways in the body" : ""), false);
        }

        Vector3 m_ZoomCentreBody;

        /// <summary>
        /// At the start of a sequence (and when the mode changes): zoom or not. Zoomed, the sequence
        /// plays INSIDE the viewer box (the same box as REMOTE): grip it to move and turn it, the right stick
        /// or both hands to resize it. The region follows the body (round 4).
        /// Round 10 (owner: "with one or two boxes nothing changes visually ... focus ONE eye, very large ... script zoom
        /// levels so all components are visible and sized"): the box frames what the RUNNING step lights, on one side
        /// (FocusBounds), at least 3 cm, and follows the steps smoothly - not the whole sequence's extent, which for the
        /// senses was the whole head and left the eye a few centimetres big inside a 40 cm box.
        /// </summary>
        public const float ZoomMinRegion = 0.03f;
        bool m_ZoomPlaced;

        void BeginZoom(bool keepPlace = false)
        {
            if (!keepPlace) m_ZoomPlaced = false;
            if (StoryZoomed) HideZoom();
            StoryZoomFactor = 1f;
            if (!m_StoryActive) return;
            ZoomFollow(0f, true);
        }

        /// <summary>
        /// Round 16 (owner, 3 Nov: "the first is the whole body, the second is local, and the third is sub-local ... the second
        /// cube is just missing the eyes and the entire system pathway"): box 2 frames the sequence's LOCAL SYSTEM - everything
        /// it shows (its context and every step: for SEEING the eyes, the optic pathway and the cortex in the skull) when that
        /// fits a local region (the head, the heart and lungs: under LocalMax, so box 2 magnifies it). A sequence that runs through the body (blood,
        /// touch from the fingertip) keeps its whole path in the body, and box 2 frames the running step's neighbourhood (at
        /// least LocalMin). Box 3 is the running step's part, only when it is clearly smaller than box 2 (Box3Ratio).
        /// Until 0.2.35 box 2 framed the running step itself, so it showed what box 3 shows and none of the system around it.
        /// </summary>
        public const float LocalMax = 0.32f, LocalMin = 0.2f, Box3Ratio = 0.5f;   // LocalMax: box 2 must magnify (>= ~1.2x at its 0.4 m edge), or it only doubles the cost

        /// <summary>Does the whole sequence fit one local box (its shown bounds, body space)?</summary>
        bool StoryIsLocal(out Bounds sb)
        {
            sb = m_Story.ShownBounds();
            float whole = Mathf.Max(sb.size.x, Mathf.Max(sb.size.y, sb.size.z)) * BodyScale;
            return whole > 0.005f && whole < LocalMax;
        }

        /// <summary>Per frame: is a box wanted for what runs now, and what does it frame.</summary>
        void ZoomFollow(float dt, bool snap)
        {
            if (!m_StoryActive || StoryZoomMode == 1) { if (StoryZoomed) HideZoom(); return; }
            bool local, want; Bounds fb;
            // SENSORS LIVE (0.2.42, owner: "the cubes just appear and jump and disappear for every pulse ... dancing"): the body
            // replays the whole chain every beat or breath, so following the running step re-framed the boxes each time. Live,
            // the boxes hold the instrument's own region - the fingertip, the face, the heart - and never move.
            if (m_Lab != null && (VitalsLive || m_Lab.BoxesAlways))
            {
                if (!m_Lab.LiveBoxes(out fb, out _, out _)) { if (StoryZoomed) HideZoom(); return; }
                local = want = true; m_ZoomLocal = true;
            }
            else
            {
            local = StoryIsLocal(out fb) && !FullDetailLesson;
            m_ZoomLocal = local;
            want = local;
            }
            if (!local)
            {
                fb = m_Story.FocusBounds(out bool any);
                if (m_Story.Current.Id=="care-knee") { fb=new Bounds(ImplantLandmarks.TibiaPlateau,Vector3.one*.175f); any=true; }
                if (!any) return;   // between steps: keep framing the last one
                float ext = Mathf.Max(fb.size.x, Mathf.Max(fb.size.y, fb.size.z)) * BodyScale;
                want = FullDetailLesson || ext < ZoomBelow;   // round 16: a long step (a spinal tract, the leg arteries) magnified ~1x was a near-empty box: it stays in the body
                fb.size = Vector3.Max(fb.size, Vector3.one * (LocalMin / Mathf.Max(BodyScale, 1e-3f)));   // the neighbourhood
            }
            if (!want)
            {
                if (StoryZoomed) HideZoom();
                if (StoryZoomMode >= 2 && !m_ZoomWideNoted) { m_ZoomWideNoted = true; Notify("this step runs through the body: shown in the body, the box comes back for smaller parts", false); }
                return;
            }
            Vector3 size = Vector3.Max(fb.size * BodyScale, Vector3.one * 0.012f);
            float big = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            if (big < ZoomMinRegion) size *= ZoomMinRegion / big;
            // Round 12 (a thin step - a venous sinus - made box 2 a flat empty slab): every side at least 40 % of the longest.
            big = Mathf.Max(size.x, Mathf.Max(size.y, size.z)); size = Vector3.Max(size, Vector3.one * big * 0.4f);
            if (!StoryZoomed) { ShowZoom(fb.center); snap = true; }
            float k = snap ? 1f : 1f - Mathf.Exp(-dt * 4f);
            m_ZoomCentreBody = Vector3.Lerp(m_ZoomCentreBody, fb.center, k);
            m_ZoomSize = Vector3.Lerp(m_ZoomSize, size, k);
            if(CirculationLesson)
            {
                // Include every visible branch of the pulse, including the tail of
                // the preceding step. A moving centre must never crop the vessel.
                var coverage=new Bounds();
                bool routed=false;
                foreach(int beat in m_Story.Live)
                {
                    if(!m_Story.Current.Beats[beat].Circulation)continue;
                    foreach(int part in m_Story.BeatIds(beat))
                    {
                        var bounds=m_Story.BoundsOf(part);
                        if(!routed)coverage=bounds; else coverage.Encapsulate(bounds);
                        routed=true;
                    }
                }
                if(routed)
                {
                    Vector3 delta=coverage.center-m_ZoomCentreBody;
                    Vector3 margin=new Vector3(Mathf.Abs(delta.x),Mathf.Abs(delta.y),Mathf.Abs(delta.z));
                    m_ZoomSize=Vector3.Max(m_ZoomSize,(coverage.size+margin*2)*BodyScale);
                }
            }
            m_ZoomExtent = Mathf.Max(m_ZoomSize.x, Mathf.Max(m_ZoomSize.y, m_ZoomSize.z));
        }
        bool m_ZoomWideNoted;
        /// <summary>Box 2 holds the sequence's whole local system (it then gets most of the frame budget: DrawStory).</summary>
        bool m_ZoomLocal;

        /// <summary>
        /// Round 16 (owner: "the cubes seem to spawn in the body itself ... where the body is, the cube must be to the side"):
        /// a place for a box of the given half width just clear of the body's right side AS SEEN FROM THE EYE, nearer than the
        /// body, at a comfortable height. The body's right edge is measured from its bounds, so a turned or resized body is
        /// cleared too.
        /// </summary>
        Vector3 BesideBody(float halfWidth, float regionY)
        {
            var cam = Camera.main;
            Vector3 eye = cam != null ? cam.transform.position : new Vector3(0f, 1.6f, 0f);
            Vector3 c = BodyCentre;
            Vector3 to = Vector3.ProjectOnPlane(c - eye, Vector3.up);
            if (to.sqrMagnitude < 0.04f) to = cam != null ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up) : Vector3.forward;
            float d = Mathf.Max(to.magnitude, 0.3f); to.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, to);
            // The body's right edge and its nearest face, seen from the eye.
            float edge = 0f, near = d;
            for (int i = 0; i < 8; i++)
            {
                var q = new Vector3((i & 1) == 0 ? m_BodyMin.x : m_BodyMax.x, (i & 2) == 0 ? m_BodyMin.y : m_BodyMax.y, (i & 4) == 0 ? m_BodyMin.z : m_BodyMax.z);
                var w = BodyT.TransformPoint(q) - eye;
                float f = Vector3.Dot(w, to);
                if (f > 0.1f) edge = Mathf.Max(edge, Vector3.Dot(w, right) / f);   // tangent of the angle to that corner
                near = Mathf.Min(near, Mathf.Max(f, 0.3f));
            }
            float depth = Mathf.Clamp(Mathf.Min(d * 0.85f, near), 0.55f, 1.1f);
            float lateral = Mathf.Min(depth * edge + halfWidth + 0.06f, depth * 1.4f);
            float y = Mathf.Clamp(regionY, eye.y - 0.5f, eye.y - 0.08f);
            var p = eye + to * depth + right * lateral; p.y = y;
            return p;
        }

        void ShowZoom(Vector3 centreBody)
        {
            if (m_Viewer == null) BuildViewer();
            m_ZoomCentreBody = centreBody;
            if (!Remote && !m_ZoomPlaced)
            {
                // Round 11 (owner: "the three levels must ALWAYS sit to the RIGHT of each other, exactly placed"): one row,
                // seen from where you stand - the body, box 2 to its right (round 16: clear of the body, not in it), box 3 to
                // the right of box 2. Same height, fixed gaps. Placed once per sequence; grabbing box 2 (or 3) moves the row.
                RemoteEdge = Mathf.Clamp(RemoteEdge, 0.36f, 0.42f);
                m_Viewer.position = BesideBody(RemoteEdge * 0.6f, BodyT.TransformPoint(centreBody).y);
                m_Viewer.rotation = m_Body != null ? m_Body.rotation : Quaternion.identity;
                m_ViewerSpin = Quaternion.identity; m_Box3Offset = Vector3.zero;
                m_ZoomPlaced = true;
            }
            m_Viewer.gameObject.SetActive(true);
            StoryZoomed = true;
        }

        void HideZoom()
        {
            StoryZoomed = false; StoryZoomFactor = 1f;
            Shader.SetGlobalFloat("_StoryZoom", 0f);
            if (m_Box2Label != null) m_Box2Label.gameObject.SetActive(false);
            if (m_ZoomLine != null) m_ZoomLine.enabled = false; m_ZoomEnds.on = false;
            if (!Remote && m_Viewer != null) m_Viewer.gameObject.SetActive(false);
        }

        void EndZoom()
        {
            ClearBoxFull();
            StoryZoomed = false; if (!Remote) ViewerActive = false; m_ZoomWideNoted = false;
            Shader.SetGlobalFloat("_StoryZoom", 0f);
            if (m_ZoomLine != null) m_ZoomLine.enabled = false; m_ZoomEnds.on = false;
            HideBox3(); if (m_Box2Label != null) m_Box2Label.gameObject.SetActive(false);
            if (!Remote && m_Viewer != null) m_Viewer.gameObject.SetActive(false);
        }

        /// <summary>
        /// The world matrix the sequence's meshes are drawn with. Round 11 (owner: "content comes OUTSIDE the box. Must not
        /// happen"): the body (level 1) always shows the whole sequence at life size; each box redraws only the chunks in its
        /// region, clipped exactly to the box (DrawZoomBox, DrawSubCube). Before, the whole sequence was drawn magnified at
        /// the box, so a 12x eye box spilled the whole skull around it.
        /// </summary>
        Matrix4x4 StoryBodyToWorld => BodyT.localToWorldMatrix;

        /// <summary>A body-space point of the sequence, in the body (stimuli).</summary>
        Vector3 StoryWorld(Vector3 bodyPoint) => BodyT.TransformPoint(bodyPoint);

        /// <summary>Where a body-space point is best named: in box 2 when it lies in its region, else in the body (callouts).</summary>
        Vector3 StoryWorldBoxed(Vector3 bodyPoint)
        {
            var w = BodyT.TransformPoint(bodyPoint);
            if (!StoryZoomed) return w;
            var d = bodyPoint - m_ZoomCentreBody; var h = ZoomHalfBody;
            return Mathf.Abs(d.x) <= h.x && Mathf.Abs(d.y) <= h.y && Mathf.Abs(d.z) <= h.z ? m_ZoomMatrix.MultiplyPoint3x4(w) : w;
        }

        /// <summary>Box 2's region, half size per body axis, in body space (padded).</summary>
        Vector3 ZoomHalfBody => m_ZoomSize * (ZoomPad * 0.5f / Mathf.Max(BodyScale, 1e-3f));

        public const float BoxGap = 0.05f;
        /// <summary>Box 3's edge: three quarters of box 2's, so the row reads as one family.</summary>
        float Box3Edge => RemoteEdge * 0.75f;
        /// <summary>Box 3's place, right of box 2 at the same height (fixed whether it shows or not).</summary>
        Vector3 Box3Slot()
        {
            var cam = Camera.main; Vector3 eye = cam != null ? cam.transform.position : new Vector3(0f, 1.6f, 0f);
            Vector3 v = m_Viewer != null ? m_Viewer.position : BodyCentre;
            Vector3 f = Vector3.ProjectOnPlane(v - eye, Vector3.up); if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
            return v + Vector3.Cross(Vector3.up, f.normalized) * (RemoteEdge * 0.5f + BoxGap + Box3Edge * 0.5f) + m_Box3Offset;
        }
        /// <summary>Round 16d (owner: "hard to separate the smaller cube from the larger; when I grab it both move"): box 3 grabbed on
        /// its own moves away from its place beside box 2 by this much (reset when a sequence starts).</summary>
        Vector3 m_Box3Offset;
        public void MoveBox3To(Vector3 world) { m_Box3Offset += world - Box3Slot(); }
        /// <summary>Is the ray on box 3 (and nearer than box 2)?</summary>
        public bool RayOnBox3(Ray ray)
        {
            if (!SubCubeShown || !new Bounds(SubCubeCentre, Vector3.one * Box3Edge * 1.05f).IntersectRay(ray, out float t3)) return false;
            return !(m_Viewer != null && new Bounds(m_Viewer.position, Vector3.one * RemoteEdge * 1.05f).IntersectRay(ray, out float t2) && t2 < t3 - 0.02f);
        }
        /// <summary>Box 3's outline: a cooler white, so it reads as the next step out from box 2 (round 11).</summary>
        static readonly Color Box3Shade = new Color(1f, 1f, 1f, 0.8f);   // round 16d: white like box 2 (the bluish shade read as a fault)
        Material m_Box3WireMat;
        MaterialPropertyBlock m_ZoomProps;

        /// <summary>Box 2: the story chunks in its region, magnified into the viewer and clipped to its box.</summary>
        int DrawZoomBox(float limit)
        {
            if (!StoryZoomed || m_Viewer == null || m_StoryMeshes.Count == 0) return 0;
            if (m_ZoomProps == null) m_ZoomProps = new MaterialPropertyBlock();
            m_ZoomProps.SetFloat("_StoryZoom", 1f);
            m_ZoomProps.SetMatrix("_ZoomMatrix", m_ZoomMatrix); m_ZoomProps.SetMatrix("_ZoomToSource", m_ZoomMatrix.inverse);
            m_ZoomProps.SetMatrix("_SubWorldToBox", Matrix4x4.TRS(m_ZoomCentre, BodyT.rotation, m_ZoomSize * ZoomPad).inverse);
            m_Box2Drawn = true; m_Box2M = m_ZoomMatrix;   // the light beams are drawn here too, clipped to the box (round 16)
            m_Box2Clip = Matrix4x4.TRS(m_ZoomCentre, BodyT.rotation, m_ZoomSize * ZoomPad).inverse * m_ZoomMatrix.inverse;
            // Keep the source around the expanding section while changing scale.
            float opening = molecularScene ? endocrine.Opening : tissueTarget!=0 && FullDetailLesson ? 1f : 0f;
            m_ZoomProps.SetFloat("_SpecimenOpening", opening*.72f);
            if (opening>=.999f) return 0;
            if (CirculationLesson && StoryGroupsReady)
            {
                // In a blood route a single spatial chunk may contain many unrelated
                // vessels. Reuse the complete isolated structures from the body pass.
                bool transit=false;
                foreach(int beat in m_Story.Live) if(m_Story.Current.Beats[beat].Circulation) transit=true;
                bool Include(int k)
                {
                    if(!m_GroupLive[k] || m_StoryGroups[k].Mesh==null)return false;
                    if(!transit)return true;
                    foreach(int beat in m_Story.Live)
                        if(m_Story.Current.Beats[beat].Circulation && m_Story.BeatIds(beat).Contains(m_StoryGroups[k].Vessel))return true;
                    return false;
                }
                int cost=0;
                foreach(int k in m_GroupOrder) if(Include(k))cost+=m_StoryGroups[k].Tris;
                if(StorySeeThrough)cost+=cost/4;
                m_BoxNeed+=cost;
                if(cost>limit){m_BoxSkipped+=cost;return 0;}
                foreach(int k in m_GroupOrder) if(Include(k))
                {
                    var g=m_StoryGroups[k];
                    var world=m_ZoomMatrix*BodyT.localToWorldMatrix*g.Local;
                    var system=m_Systems[g.System];
                    Graphics.RenderMesh(new RenderParams(system.Sub){shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false,layer=gameObject.layer,matProps=m_ZoomProps},g.Mesh,0,world);
                    if(StorySeeThrough && system.SubGhost!=null)
                        Graphics.RenderMesh(new RenderParams(system.SubGhost){shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false,layer=gameObject.layer,matProps=m_ZoomProps},g.Mesh,0,world);
                }
                return cost;
            }
            if (PrepareBoxFull(m_Box2Full, m_ZoomCentreBody, ZoomHalfBody) && m_Box2Full.Tris * (StorySeeThrough ? 1.25f : 1f) <= limit)
            { m_BoxNeed += m_Box2Full.Tris; return DrawBoxFull(m_Box2Full, m_ZoomMatrix, m_ZoomProps); }
            return DrawRegion(m_ZoomCentreBody, ZoomHalfBody, m_ZoomMatrix, m_ZoomProps, limit);
        }

        /// <summary>
        /// Every story chunk whose bounds touch the body-space box (centre, half edge), drawn with M and the clip props, inside
        /// a triangle limit (the boxes share the sequence's frame budget): chunks holding a lit part first, then the rest.
        /// </summary>
        /// <summary>
        /// Round 14 (owner: "the eyeballs use poor meshes when you zoom in ... the eye and delicate organs"): a box that frames a
        /// small region (under BoxFullMax of anatomy) draws it from the FULL-resolution chunks, filtered to the sequence's
        /// structures and built a few per frame when the region changes; until they are built, or when they would not fit the
        /// box's share of the budget, the box draws the mid tier as before.
        /// </summary>
        sealed class BoxFull
        {
            public Vector3 C, H; public bool Valid; public object Run;
            public readonly List<(int s, int i)> Chunks = new List<(int, int)>();
            public readonly List<(int s, int i, Mesh mesh, int tris)> Meshes = new List<(int, int, Mesh, int)>();
            public int Built, Tris;
            public bool Ready => Valid && Built >= Chunks.Count;
            public void Clear() { foreach (var m in Meshes) if (m.mesh != null) Object.Destroy(m.mesh); Meshes.Clear(); Chunks.Clear(); Built = 0; Tris = 0; Valid = false; Run = null; }
        }
        readonly BoxFull m_Box2Full = new BoxFull(), m_Box3Full = new BoxFull();
        public const float BoxFullMax = 0.12f;   // body metres: a larger region keeps the mid tier

        void ClearBoxFull() { m_Box2Full.Clear(); m_Box3Full.Clear(); }

        /// <summary>Keep the cache on the region (c, h); build a few full-resolution meshes per frame. True when all are built.</summary>
        bool PrepareBoxFull(BoxFull bf, Vector3 c, Vector3 h)
        {
            float big = Mathf.Max(h.x, Mathf.Max(h.y, h.z)) * 2f;
            if (big > BoxFullMax || m_StoryIdSet == null) { if (bf.Valid) bf.Clear(); return false; }
            float tol = 0.15f * Mathf.Max(bf.H.x, Mathf.Max(bf.H.y, bf.H.z)) * 2f;
            bool same = bf.Valid && bf.Run == (object)m_StoryIdSet && (c - bf.C).magnitude < tol && (h - bf.H).magnitude < tol;
            if (!same)
            {
                bf.Clear(); bf.Valid = true; bf.Run = m_StoryIdSet; bf.C = c; bf.H = h;
                // Both centre and extent can drift by tol before this cache is renewed.
                h += Vector3.one * (.6f * Mathf.Max(h.x, Mathf.Max(h.y,h.z)));
                for (int s = 0; s < StorySystemCount; s++)
                {
                    var sd = StoryDetail(s); if (sd.ChunkIds == null) continue;
                    for (int i = 0; i < sd.Chunks.Length; i++)
                    {
                        ref var ch = ref sd.Chunks[i];
                        if (ch.Min.x > c.x + h.x || ch.Max.x < c.x - h.x || ch.Min.y > c.y + h.y || ch.Max.y < c.y - h.y || ch.Min.z > c.z + h.z || ch.Max.z < c.z - h.z) continue;
                        foreach (var id in sd.ChunkIds[i]) if (m_StoryIdSet.Contains(id)) { bf.Chunks.Add((s, i)); break; }
                    }
                }
            }
            for (int n = 0; n < 6 && bf.Built < bf.Chunks.Count; n++, bf.Built++)
            {
                var (s, i) = bf.Chunks[bf.Built];
                var mesh = BuildFilteredMesh(StoryDetail(s).Bytes, in StoryDetail(s).Chunks[i], m_StoryIdSet, out int tris);
                if (mesh != null) { bf.Meshes.Add((s, i, mesh, tris)); bf.Tris += tris; }
            }
            return bf.Ready;
        }

        /// <summary>Draw a ready full-resolution region (solid explained parts, glass for the rest), as DrawRegion does.</summary>
        int DrawBoxFull(BoxFull bf, Matrix4x4 M, MaterialPropertyBlock props)
        {
            var body = BodyT.localToWorldMatrix; int tris = 0;
            foreach (var (s, i, mesh, t) in bf.Meshes)
            {
                var m = M * body * ChunkMatrix(in StoryDetail(s).Chunks[i]);
                Graphics.RenderMesh(new RenderParams(m_Systems[s].Sub) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer, matProps = props }, mesh, 0, m);
                tris += t;
                if (StorySeeThrough && m_Systems[s].SubGhost != null)
                {
                    Graphics.RenderMesh(new RenderParams(m_Systems[s].SubGhost) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer, matProps = props }, mesh, 0, m);
                    tris += t / 4;
                }
            }
            return tris;
        }
        public int BoxFullTris => (m_Box2Full.Ready ? m_Box2Full.Tris : 0) + (m_Box3Full.Ready ? m_Box3Full.Tris : 0);

        /// <summary>Triangles the boxes wanted / left out this frame (diagnostics, art-meta).</summary>
        public int m_BoxNeed, m_BoxSkipped;
        int DrawRegion(Vector3 c, Vector3 h, Matrix4x4 M, MaterialPropertyBlock props, float limit)
        {
            var body = BodyT.localToWorldMatrix; int tris = 0;
            // Budget whole layers before submitting anything. Never drop an arbitrary
            // spatial chunk through the middle of the selected structure.
            int active=0, context=0;
            for (int pass=0; pass<2; ++pass)
                for (int k=0; k<m_StoryMeshes.Count; ++k)
                {
                    var (s, i, mesh, t) = m_StoryMeshes[k];
                    ref var ch = ref Geo(s).Chunks[i];
                    if (ch.Min.x > c.x + h.x || ch.Max.x < c.x - h.x || ch.Min.y > c.y + h.y || ch.Max.y < c.y - h.y || ch.Min.z > c.z + h.z || ch.Max.z < c.z - h.z) continue;
                    bool live = k < m_StoryLiveChunk.Length && m_StoryLiveChunk[k];
                    if (pass==0)
                    {
                        int cost=t+(StorySeeThrough && m_Systems[s].SubGhost!=null ? t/4 : 0);
                        if(live) active+=cost; else context+=cost;
                        m_BoxNeed+=cost;
                        continue;
                    }
                    if (active > limit || (!live && active+context>limit)) { m_BoxSkipped+=t; continue; }
                    var rp = new RenderParams(m_Systems[s].Sub) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer, matProps = props };
                    var m = M * body * ChunkMatrix(in ch);
                    Graphics.RenderMesh(rp, mesh, 0, m);
                    tris += t;
                    // The resting parts as glass around the explained ones (each triangle drawn by one of the two passes).
                    if (StorySeeThrough && m_Systems[s].SubGhost != null)
                    {
                        Graphics.RenderMesh(new RenderParams(m_Systems[s].SubGhost) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer, matProps = props }, mesh, 0, m);
                        tris += t / 4;
                    }
                }
            return tris;
        }

        static readonly Color ZoomWhite = new Color(1f, 1f, 1f, 0.9f);

        /// <summary>Per frame: the region (following the body) magnified into the viewer box, white outlines.</summary>
        void UpdateZoom()
        {
            ZoomFollow(Time.unscaledDeltaTime, false);
            Shader.SetGlobalFloat("_StoryZoom", 0f);   // the body draws at life size; the boxes set it per draw
            if (!StoryZoomed || m_Viewer == null) { if (m_ZoomLine != null && m_ZoomLine.enabled) m_ZoomLine.enabled = false; m_ZoomEnds.on = false; return; }
            m_ZoomCentre = BodyT.TransformPoint(m_ZoomCentreBody);
            m_ZoomTarget = m_Viewer.position;
            // The viewer box replicates the region box exactly (round 5: "the cube it shows is actually not the cube there").
            StoryZoomFactor = Mathf.Clamp(RemoteEdge / (Mathf.Max(m_ZoomExtent, 0.01f) * ZoomPad), CirculationLesson ? .12f : 1f, 12f);
            m_ZoomMatrix = Matrix4x4.Translate(m_ZoomTarget) * Matrix4x4.Rotate(m_ViewerSpin) * Matrix4x4.Scale(Vector3.one * StoryZoomFactor) * Matrix4x4.Translate(-m_ZoomCentre);
            // The viewer box (white) and the region in the body (white), joined by a white line.
            m_ViewerWire.sharedMesh = m_Wires[0];
            m_ViewerWire.transform.rotation = m_ViewerSpin * BodyT.rotation;   // turns with what it shows
            Vector3 shown = m_ZoomSize * ZoomPad * StoryZoomFactor;   // a cuboid: the region's own proportions, its longest side RemoteEdge
            bool detail=FullDetailLesson && tissueTarget!=0;
            if(detail)shown=Vector3.one*RemoteEdge;
            m_ViewerWire.transform.localScale = shown;
            m_ViewerRenderer.sharedMaterial.color = ViewerWireColour();
            if (m_ZoomWireMat == null)
                m_ZoomWireMat = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Hidden/InternalErrorShader")) { name = "Zoom region", color = ZoomWhite };
            Vector3 region = m_ZoomSize * ZoomPad;
            var box = Matrix4x4.TRS(m_ZoomCentre, BodyT.rotation, region);
            Graphics.RenderMesh(new RenderParams(m_ZoomWireMat) { shadowCastingMode = ShadowCastingMode.Off, layer = gameObject.layer }, m_Wires[0], 0, box);
            if (m_ZoomLine == null) m_ZoomLine = LinkLine("Zoom link");
            m_ZoomLine.enabled = true;
            // Box to box, the nearest corners (round 5: "from the edge of the cube to the other edge ...
            // you don't need to point at the centre of the object, it interferes with the visual").
            // Round 8: "smooth, continuous from edge to edge ... it can slide along the edge": the closest points of
            // the two boxes' edges, eased so a change of box slides the ends instead of jumping.
            var (a, b) = NearestCorners(m_ZoomCentre, BodyT.rotation, region, m_ZoomTarget, m_ViewerSpin * BodyT.rotation, shown);
            SlideLine(m_ZoomLine, a, b, ref m_ZoomEnds);
            var labelAt = detail ? m_ZoomTarget+Vector3.up*(RemoteEdge*.5f+.075f) : CornerLabelAt(b, m_ZoomTarget);
            BoxLabel(ref m_Box2Label, labelAt, detail ? tissueCaption : StoryZoomFactor < 1.05f ? "" : $"x{StoryZoomFactor:F1}", ZoomWhite);
        }

        LineRenderer LinkLine(string name)
        {
            if (m_ZoomWireMat == null)
                m_ZoomWireMat = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Hidden/InternalErrorShader")) { name = "Zoom region", color = ZoomWhite };
            var lr = new GameObject(name).AddComponent<LineRenderer>();
            lr.useWorldSpace = true; lr.positionCount = 2; lr.widthMultiplier = 0.0015f;
            lr.sharedMaterial = m_ZoomWireMat; lr.shadowCastingMode = ShadowCastingMode.Off;
            return lr;
        }

        (Vector3 a, Vector3 b, bool on) m_ZoomEnds, m_SubEnds;

        /// <summary>Ease a link's two ends toward where they should be (a fresh line starts in place).</summary>
        /// <summary>Round 9 (owner: the line "floats while I move the cube, as if there is lag ... go with a corner line"):
        /// set every frame where the boxes are, no easing, attached.</summary>
        static void SlideLine(LineRenderer lr, Vector3 a, Vector3 b, ref (Vector3 a, Vector3 b, bool on) ends)
        {
            ends = (a, b, true);
            var cam=Camera.main;
            if(cam==null){lr.positionCount=2;lr.SetPosition(0,a);lr.SetPosition(1,b);return;}
            var eye=cam.transform;
            var diff=eye.InverseTransformVector(b-a);
            float run=Mathf.Min(Mathf.Abs(diff.x),Mathf.Abs(diff.y));
            var bend=eye.TransformVector(new Vector3(Mathf.Sign(diff.x)*run,Mathf.Sign(diff.y)*run,
                diff.z*run/Mathf.Max(.001f,Mathf.Max(Mathf.Abs(diff.x),Mathf.Abs(diff.y)))));
            lr.positionCount=3;
            lr.SetPosition(0,a);lr.SetPosition(1,a+bend);lr.SetPosition(2,b);
        }


        /// <summary>The closest pair of points on the edges of two boxes (centre, rotation, edge length).</summary>
        public static (Vector3, Vector3) NearestEdgePoints(Vector3 ca, Quaternion ra, float ea, Vector3 cb, Quaternion rb, float eb)
        {
            float best = float.MaxValue; Vector3 pa = ca, pb = cb;
            for (int i = 0; i < 8; i++)
                for (int bit = 1; bit < 8; bit <<= 1)
                {
                    if ((i & bit) != 0) continue;
                    Vector3 a0 = ca + ra * (s_Corners[i] * (ea * 0.5f)), a1 = ca + ra * (s_Corners[i | bit] * (ea * 0.5f));
                    for (int j = 0; j < 8; j++)
                        for (int bt = 1; bt < 8; bt <<= 1)
                        {
                            if ((j & bt) != 0) continue;
                            Vector3 b0 = cb + rb * (s_Corners[j] * (eb * 0.5f)), b1 = cb + rb * (s_Corners[j | bt] * (eb * 0.5f));
                            ClosestOnSegments(a0, a1, b0, b1, out var x, out var y);
                            float d = (x - y).sqrMagnitude;
                            if (d < best) { best = d; pa = x; pb = y; }
                        }
                }
            return (pa, pb);
        }

        /// <summary>Closest points between segments p0-p1 and q0-q1 (Ericson, Real-Time Collision Detection 5.1.9).</summary>
        static void ClosestOnSegments(Vector3 p0, Vector3 p1, Vector3 q0, Vector3 q1, out Vector3 c1, out Vector3 c2)
        {
            Vector3 d1 = p1 - p0, d2 = q1 - q0, r = p0 - q0;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            float s, t;
            if (a <= 1e-10f && e <= 1e-10f) { c1 = p0; c2 = q0; return; }
            if (a <= 1e-10f) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= 1e-10f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float b = Vector3.Dot(d1, d2), den = a * e - b * b;
                    s = den > 1e-10f ? Mathf.Clamp01((b * f - c * e) / den) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }
            c1 = p0 + d1 * s; c2 = q0 + d2 * t;
        }

        static readonly Vector3[] s_Corners =
        {
            new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(-1, 1, -1), new Vector3(1, 1, -1),
            new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(-1, 1, 1), new Vector3(1, 1, 1),
        };

        /// <summary>The closest pair of corners of two boxes (centre, rotation, edge): where a link between them runs.</summary>
        public static (Vector3, Vector3) NearestCorners(Vector3 ca, Quaternion ra, float ea, Vector3 cb, Quaternion rb, float eb)
            => NearestCorners(ca, ra, Vector3.one * ea, cb, rb, Vector3.one * eb);

        /// <summary>The same for cuboids (size per axis).</summary>
        public static (Vector3, Vector3) NearestCorners(Vector3 ca, Quaternion ra, Vector3 sa, Vector3 cb, Quaternion rb, Vector3 sb)
        {
            float best = float.MaxValue; Vector3 pa = ca, pb = cb;
            foreach (var u in s_Corners)
            {
                var a = ca + ra * Vector3.Scale(u, sa * 0.5f);
                foreach (var v in s_Corners)
                {
                    var b = cb + rb * Vector3.Scale(v, sb * 0.5f);
                    float d = (a - b).sqrMagnitude;
                    if (d < best) { best = d; pa = a; pb = b; }
                }
            }
            return (pa, pb);
        }

        // ---- SUB-CUBE (round 4, owner: "create a subcube out of a cube for bronchi ... even for an ear ...
        // eardrums are very small ... we are cubing it twice") ----
        public const float SubBelow = 0.05f, SubSize = 0.22f;
        public bool SubCubeShown { get; private set; }
        public Vector3 SubCubeCentre { get; private set; }
        MaterialPropertyBlock m_SubProps;
        LineRenderer m_SubLine;

        /// <summary>
        /// Box 3 (the SUB-CUBE): the newest running step's part magnified again (TWO BOXES: always, at twice box 2's
        /// magnification; AUTO: parts under 5 cm), every story chunk in its region redrawn and clipped exactly to the box.
        /// Round 11: it sits in its fixed place right of box 2 (Box3Slot), turned like box 2, outlined in a cooler white,
        /// and the region it shows is marked inside box 2 in the same shade. Returns the triangles it drew.
        /// </summary>
        int DrawSubCube(float limit)
        {
            SubCubeShown = false;
            bool off = CirculationLesson || (FullDetailLesson && tissueTarget!=0) || !m_StoryActive || Remote || StoryZoomMode == 1 || StoryZoomMode == 2;
            Bounds lb = default; bool any = false;
            if (!off && m_Lab != null && (VitalsLive || m_Lab.BoxesAlways)) any = m_Lab.LiveBoxes(out _, out lb, out bool show3) && show3;   // fixed while live
            else if (!off) lb = m_Story.FocusBounds(out any, true);
            float ext = any ? Mathf.Max(lb.size.x, Mathf.Max(lb.size.y, lb.size.z)) * BodyScale : 0f;
            // Round 16: box 3 is the running step's part, shown only when it is clearly smaller than what box 2 frames (else it
            // would repeat box 2), and without box 2 only for a small part (under SubBelow).
            bool two = StoryZoomed;
            bool small = two ? ext * 1.2f < m_ZoomExtent * ZoomPad * Box3Ratio : ext < SubBelow;
            if (off || !any || ext <= 0.002f || !small) { HideBox3(); return 0; }
            Vector3 src = BodyT.TransformPoint(lb.center);
            float first = StoryZoomed ? StoryZoomFactor : 1f, edge = Box3Edge;
            float region = Mathf.Clamp(ext * 1.2f, 0.006f, two ? edge / (2f * first) : float.MaxValue);
            // Without box 2, box 3 takes box 2's place beside the body (round 16: never in it).
            Vector3 at = StoryZoomed ? Box3Slot() : BesideBody(edge * 0.6f, src.y);
            SubCubeCentre = at;
            var rot = m_ViewerSpin * BodyT.rotation;
            float k = edge / region;
            var M = Matrix4x4.Translate(at) * Matrix4x4.Rotate(m_ViewerSpin) * Matrix4x4.Scale(Vector3.one * k) * Matrix4x4.Translate(-src);
            if (m_SubProps == null) m_SubProps = new MaterialPropertyBlock();
            m_SubProps.SetFloat("_StoryZoom", 1f);
            m_SubProps.SetMatrix("_ZoomMatrix", M); m_SubProps.SetMatrix("_ZoomToSource", M.inverse);
            m_SubProps.SetMatrix("_SubWorldToBox", Matrix4x4.TRS(src, BodyT.rotation, Vector3.one * region).inverse);
            Vector3 h3 = Vector3.one * (region / Mathf.Max(BodyScale, 1e-3f) * 0.5f);
            int tris = PrepareBoxFull(m_Box3Full, lb.center, h3) && m_Box3Full.Tris * (StorySeeThrough ? 1.25f : 1f) <= limit
                ? DrawBoxFull(m_Box3Full, M, m_SubProps) : DrawRegion(lb.center, h3, M, m_SubProps, limit);
            // Nothing of the part drawn (not loaded, or outside every chunk): no empty box (round 8).
            if (tris == 0) { HideBox3(); return 0; }
            m_Box3Drawn = true; m_Box3M = M; m_Box3Clip = Matrix4x4.TRS(src, BodyT.rotation, Vector3.one * region).inverse * M.inverse;
            if (m_Box3WireMat == null)
                m_Box3WireMat = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Hidden/InternalErrorShader")) { name = "Box 3", color = Box3Shade };
            var wp = new RenderParams(m_Box3WireMat) { shadowCastingMode = ShadowCastingMode.Off, layer = gameObject.layer };
            Graphics.RenderMesh(wp, m_Wires[0], 0, Matrix4x4.TRS(at, rot, Vector3.one * edge));
            // Where box 3's region is, inside box 2 (or in the body), in box 3's shade.
            Vector3 shownAt = StoryZoomed ? m_ZoomMatrix.MultiplyPoint3x4(src) : src;
            var shownRot = StoryZoomed ? rot : BodyT.rotation;
            float shownSize = region * first;
            Graphics.RenderMesh(wp, m_Wires[0], 0, Matrix4x4.TRS(shownAt, shownRot, Vector3.one * shownSize));
            if (m_SubLine == null) { m_SubLine = LinkLine("Box 3 link"); m_SubLine.sharedMaterial = m_Box3WireMat; }
            var (p0, p1) = NearestCorners(shownAt, shownRot, shownSize, at, rot, edge);
            SlideLine(m_SubLine, p0, p1, ref m_SubEnds); m_SubLine.enabled = true;
            SubCubeShown = true;
            var nm = m_Story.ActiveNames(1);
            string part = nm.Count > 0 ? AnatomyLibrary.Ascii(System.Text.RegularExpressions.Regex.Replace(nm[0].TrimStart('~'), @"\.(r|l)$", ""), 28) : "";
            BoxLabel(ref m_Box3Label, CornerLabelAt(p1, at), (part.Length > 0 ? part + "  " : "") + $"x{k:F0}", Box3Shade);
            return tris;
        }

        void HideBox3()
        {
            if (m_SubLine != null) m_SubLine.enabled = false; m_SubEnds.on = false;
            if (m_Box3Label != null) m_Box3Label.gameObject.SetActive(false);
        }

        // Round 16 (owner: "I don't know what the third cube is"): each box says how much it magnifies (box 3 also the part it shows).
        // Round 16d (owner: "don't call that local and detail x2 ... don't put the text on the top face; on the edge where the arrow comes
        // in"): small type just outside the corner where the link line arrives, facing you.
        static Vector3 CornerLabelAt(Vector3 corner, Vector3 boxCentre)
        {
            Vector3 o = corner - boxCentre; o.y = Mathf.Min(o.y, 0f) - 0.012f;
            return corner + new Vector3(o.x, 0f, o.z).normalized * 0.01f + Vector3.up * (o.y < 0f ? -0.012f : 0f);
        }
        TMPro.TextMeshPro m_Box2Label, m_Box3Label;
        void BoxLabel(ref TMPro.TextMeshPro l, Vector3 at, string text, Color c)
        {
            if (l == null)
            {
                l = HoloFactory.Label(null, "", Vector3.zero, 0.011f, Color.white, TMPro.TextAlignmentOptions.Center, new Vector2(0.3f, 0.03f));
                l.name = "Box label"; l.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            }
            if (m_VideoMode) { l.gameObject.SetActive(false); return; }
            l.gameObject.SetActive(true);
            if (l.text != text) l.text = text;
            l.fontSize = text.Length>12 ? 14f : 9f;
            l.color = new Color(c.r, c.g, c.b, 0.9f);
            l.transform.position = at;
            var cam = Camera.main;
            if (cam != null) l.transform.rotation = Quaternion.LookRotation(at - cam.transform.position, Vector3.up);
        }
    }
}
