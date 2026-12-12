using System;
using UnityEngine;

namespace Anatomy
{
    public sealed partial class CellularFilm
    {
        // Chain A ligand centroids in the shipped protein meshes' centred angstrom coordinates.
        // 2DFD LMR A3104 marks the MDH substrate pocket; 8ZVU CIT A501 marks the CS product pocket.
        // These are docking landmarks, not a measured MDH-CS complex or a measured trajectory.
        static readonly Vector3 DonorPocket = new Vector3(14.091f, -9.503f, 5.349f);
        static readonly Vector3 ReceiverPocket = new Vector3(-2.201f, 4.875f, -15.042f);
        // Outward directions with the least overlying material on the shipped 2,400-triangle surfaces.
        // Through the registered ligand centres these cross 1.14 nm of MDH and 1.49 nm of CS.
        static readonly Vector3 DonorView = new Vector3(.952246f, -.215f, .216802f);
        static readonly Vector3 ReceiverView = new Vector3(-.073645f, .995f, .067465f);
        public Draw HandoffDonor, HandoffReceiver, HandoffCargo;
        public float HandoffWeight, HandoffTravel;
        public Vector3 HandoffFrom, HandoffTo, HandoffPosition, HandoffCentre;
        public float HandoffWidth;
        public CellV3 HandoffDirection;
        Enzyme m_Donor, m_Receiver;
        Vector3 m_HandoffRight, m_HandoffFront, m_HandoffUp, m_DonorAt, m_ReceiverAt;
        Quaternion m_DonorPose, m_ReceiverPose;
        Mesh m_DonorCut, m_ReceiverCut;

        void BuildHandoff()
        {
            float best = float.PositiveInfinity;
            foreach (var donor in Enzymes)
            {
                if (donor.Key != "mdh") continue;
                foreach (var receiver in Enzymes)
                {
                    if (receiver.Key != "cs") continue;
                    float gap = (donor.Pos - receiver.Pos).sqrMagnitude;
                    if (gap >= best) continue;
                    best = gap; m_Donor = donor; m_Receiver = receiver;
                }
            }
            if (m_Donor == null || m_Receiver == null) return;
            var frame = Frames[FrameMito];
            HandoffDirection = Keys["s12"].Dir.Normalized;
            var up = (new CellV3(0, 1, 0) - HandoffDirection * HandoffDirection.y).Normalized;
            Vector3 LocalDirection(CellV3 axis) => new Vector3((float)CellV3.Dot(frame.X.Normalized, axis),
                (float)CellV3.Dot(frame.Y.Normalized, axis), (float)CellV3.Dot(frame.Z.Normalized, axis)).normalized;
            m_HandoffRight = LocalDirection(CellV3.Cross(up, HandoffDirection));
            m_HandoffFront = LocalDirection(HandoffDirection); m_HandoffUp = LocalDirection(up);
            HandoffCentre = (m_Donor.Pos + m_Receiver.Pos) * .5f;
            // Keep the membrane already present on this side of the matrix in the same shot.
            // Leave room for both soluble proteins on its matrix face.
            HandoffCentre.z = (HandoffCentre.z < 0f ? -1f : 1f) * (GZ - 7.5f);

            // Face both active sites toward one another and slightly toward the viewer. Support points
            // of the actual surfaces set the final separation, so even the closed end pose cannot overlap.
            HandoffDonor = Stage(m_Donor, DonorPocket, DonorView, 1f, out m_DonorPose, out m_DonorAt, out m_DonorCut, out float left);
            HandoffReceiver = Stage(m_Receiver, ReceiverPocket, ReceiverView, -1f, out m_ReceiverPose, out m_ReceiverAt, out m_ReceiverCut, out float right);
            float mid = (right - left) * .5f;
            HandoffCentre += m_HandoffRight * mid;
            HandoffWidth = Mathf.Max(left + right + 6.5f, 22f);
            HandoffCargo = Add("Illustrated oxaloacetate (CCD OAA)", FrameMito, FadeSlab, FullMolecule["OAA"], Color.white);
            HandoffCargo.VertexColour = true; HandoffCargo.Unlit = true;
            HandoffCargo.Count = 0; HandoffCargo.Moves = true; HandoffCargo.Radius = 1.8f;

            Draw Stage(Enzyme enzyme, Vector3 pocket, Vector3 sightline, float sign, out Quaternion orientation, out Vector3 origin, out Mesh cut, out float width)
            {
                var source = enzyme.Surface;
                var mesh = source.Mesh;
                var inward = Vector3.ProjectOnPlane(pocket - mesh.bounds.center, sightline).normalized;
                var localUp = Vector3.Cross(sightline, inward * sign);
                orientation = Quaternion.LookRotation(m_HandoffFront, m_HandoffUp) * Quaternion.Inverse(Quaternion.LookRotation(sightline, localUp));
                Vector3[] vertices = mesh.vertices;
                float high = float.NegativeInfinity, low = float.PositiveInfinity;
                foreach (Vector3 v in vertices)
                {
                    float x = Vector3.Dot(orientation * v * .1f, m_HandoffRight) * sign;
                    high = Mathf.Max(high, x); low = Mathf.Min(low, x);
                }
                width = high - low;
                origin = HandoffCentre - m_HandoffRight * (sign * (high + .06f));
                cut = PocketCut(mesh, pocket, Quaternion.Inverse(orientation) * m_HandoffFront);
                var draw = Add("Illustrated " + source.Name, FrameMito, FadeSlab, mesh, source.Color);
                draw.Moves = true; draw.Closed = true; draw.Count = 0; draw.Radius = source.Radius;
                return draw;
            }
        }

        // A continuous sectional surface in front of the marked ligand site. Keep the rear wall,
        // silhouette and triangle connectivity; only the nearest overlying vertices recede.
        // The soft shoulder joins the original surface to a shallow floor behind the ligand.
        static Mesh PocketCut(Mesh mesh, Vector3 site, Vector3 towardEye)
        {
            var vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 delta = vertices[i] - site;
                float depth = Vector3.Dot(delta, towardEye);
                if (depth <= -3f) continue;
                float radius = (delta - towardEye * depth).magnitude;
                if (radius >= 12f) continue;
                float shoulder = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4f, 12f, radius));
                vertices[i] -= towardEye * ((depth + 3f) * shoulder);
            }
            var result = UnityEngine.Object.Instantiate(mesh);
            result.name = mesh.name + " pocket cutaway"; result.vertices = vertices;
            result.RecalculateNormals();
            return result;
        }

        static float HandoffEase(float t, float a, float b) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t));

        public void SetHandoff(float t, bool guided)
        {
            if (HandoffCargo == null) return;
            HandoffWeight = guided ? HandoffEase(t, 177.75f, 179.413f) * (1f - HandoffEase(t, 187.05f, 189.65f)) : 0f;
            HandoffDonor.Count = HandoffReceiver.Count = HandoffWeight > 0f ? 1 : 0;
            HandoffCargo.Count = HandoffWeight > 0f && t >= 182.3f && t <= 187.65f ? 1 : 0;
            if (HandoffWeight <= 0f) return;
            float approach = 1.45f * (1f - HandoffEase(t, 182.30f, 183.39f));
            SetPose(HandoffDonor, m_Donor, m_DonorAt - m_HandoffRight * approach, m_DonorPose, m_DonorCut);
            SetPose(HandoffReceiver, m_Receiver, m_ReceiverAt + m_HandoffRight * approach, m_ReceiverPose, m_ReceiverCut);
            HandoffFrom = HandoffDonor.Local[0].MultiplyPoint3x4(DonorPocket);
            HandoffTo = HandoffReceiver.Local[0].MultiplyPoint3x4(ReceiverPocket);
            HandoffTravel = HandoffEase(t, 184.337f, 186.15f);
            float arc = 4f * HandoffTravel * (1f - HandoffTravel);
            HandoffPosition = Vector3.Lerp(HandoffFrom, HandoffTo, HandoffTravel) + arc * (m_HandoffFront * 3.15f + m_HandoffUp * .45f);
            // Show one complete ball-and-stick ligand. Its explanatory magnification is disclosed beside it.
            float scale = 2.5f * HandoffEase(t, 182.30f, 182.82f) * (1f - HandoffEase(t, 187.05f, 187.65f));
            Quaternion orientation = Quaternion.LookRotation(m_HandoffFront, m_HandoffUp) * Quaternion.Euler(12, 35f * HandoffTravel, -22);
            HandoffCargo.Local[0] = Matrix4x4.TRS(HandoffPosition, orientation, Vector3.one * Mathf.Max(.001f, scale));

            void SetPose(Draw draw, Enzyme enzyme, Vector3 at, Quaternion q, Mesh cut)
            {
                var original = enzyme.Surface.Local[enzyme.Instance];
                draw.Mesh = HandoffWeight > .85f ? cut : enzyme.Surface.Mesh;
                draw.Local[0] = Matrix4x4.TRS(Vector3.Lerp(original.GetColumn(3), at, HandoffWeight),
                    Quaternion.Slerp(original.rotation, q, HandoffWeight), Vector3.one * .1f);
            }
        }

        bool HandoffReplaces(Enzyme enzyme) => HandoffWeight > 0f && (enzyme == m_Donor || enzyme == m_Receiver);
        public float HandoffContext(Draw draw)
        {
            if (draw == HandoffCargo || draw == HandoffDonor || draw == HandoffReceiver || draw.Fade != FadeSlab ||
                draw.Name == "crista membranes") return 1f;
            // Keep the matrix populated. A little less competing contrast makes the pocket cutaways legible.
            return 1f - HandoffWeight * (draw.Met >= 0 || draw.Product != null ? .18f : .45f);
        }
    }

    public partial class AnatomyCubeSection
    {
        void CellHandoffView(int segment, ref CellV3 target, ref double distance, ref CellV3 direction)
        {
            var f = m_Cell;
            if (f.HandoffCargo == null) return;
            f.SetHandoff(CellTime, CellGuided && f.Segs[segment].Id == "s12");
            float w = f.HandoffWeight;
            if (w == 0f) return;
            var frame = f.Frames[CellularFilm.FrameMito];
            target = CellV3.Lerp(target, frame.Point(CellV3.From(f.HandoffCentre)), w);
            double hold = frame.UniformScale * f.HandoffWidth / (2 * CellTan);
            distance = Math.Exp(Math.Log(distance) * (1 - w) + Math.Log(hold) * w);
            direction = CellV3.Lerp(direction, f.HandoffDirection, w).Normalized;
        }
    }
}
