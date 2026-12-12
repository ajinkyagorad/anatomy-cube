using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Joint Action articulation, done the way a joint actually moves.
    ///
    /// Bones are rigid: the distal bones turn about the joint's own hinge. Each muscle
    /// that crosses the joint is found from the data, not from a hand-written list: the
    /// part of it that touches a moving bone is its insertion, the part that touches a
    /// fixed bone is its origin. The muscle then stays a straight line of action between
    /// those two anchors and changes LENGTH as the insertion turns with its bone: it gets
    /// shorter and fatter when it contracts and longer and thinner when it is stretched.
    /// Its two ends stay glued to their bones.
    ///
    /// The earlier version turned every muscle vertex about the joint by a fraction of the
    /// angle that grew along the muscle. That curls the muscle like a banana, swings its
    /// upper half through the bone, and never shortens it. It also rewrote and re-uploaded
    /// every vertex on the CPU each frame. Here the deformation runs in the vertex shader
    /// from nine texels per structure, so moving the joint costs a few hundred texels per
    /// frame. The CPU copy of the same maths only runs once the pose settles, for pointer
    /// picking and the wireframe overlay.
    /// </summary>
    public partial class AnatomyViewer
    {
        const int ArticRows = 9;
        const float ArticContact = .009f;          // metres: a muscle vertex this close to a bone touches it
        const float ArticBulgeGain = 1.5f;         // volume-keeping bulge, exaggerated slightly so it reads
        static readonly int ArticulateId = Shader.PropertyToID("_Articulate");
        static readonly int ArticTexId = Shader.PropertyToID("_ArticTex");
        static readonly int ArticPivotId = Shader.PropertyToID("_ArticPivot");
        static readonly int ArticLimbId = Shader.PropertyToID("_ArticLimb");

        enum ArticMode { Static = 0, Rigid = 1, Chord = 2, Sleeve = 3 }

        sealed class ArticStructure
        {
            public ArticMode Mode;
            public float Weight = 1f;       // fraction of the joint angle its moving end follows
            public Vector3 F, M, Axis;      // fixed anchor, moving anchor (rest), unit rest axis
            public float Length;
            public bool Muscle;
            // Applied this frame, for the CPU copy.
            public Quaternion Q = Quaternion.identity, R = Quaternion.identity;
            public float Stretch = 1f, Bulge;
        }

        sealed class ArticSlot
        {
            public SystemSlot Slot;
            public SystemMesh Source;
            public int Src;
            public ArticStructure[] Structures;
            public Texture2D Texture;
            public Color[] Texels;
            public Bounds RestBounds;
            public Mesh RestPick, Pick;
            public int PickRevision;
        }

        readonly List<ArticSlot> m_Artic = new List<ArticSlot>();
        BiomechanicsJointId m_ArticJoint = (BiomechanicsJointId)(-1);
        Vector3 m_ArticAxis = Vector3.right, m_ArticLimb = Vector3.down;
        float m_ArticSleeve = .015f;
        float m_ArticAppliedAngle;
        float m_ArticDirtySince = -1f, m_ArticWireframeAt;
        int m_ArticCommitGeneration;
        // The landmark pass recomputes name-based anchors; these are the articulation's own.
        Vector3 m_ArticPivot, m_ArticAgoF, m_ArticAgoM, m_ArticAntF, m_ArticAntM;
        bool m_ArticHasAgo, m_ArticHasAnt;

        public Vector3 BiomechanicsHingeAxisLocal => m_ArticAxis;

        /// <summary>Largest angle shown for each joint, within its normal range and
        /// short of where soft tissue would meet soft tissue (only bones and the two
        /// muscle groups are drawn, so deeper flexion would push muscle into bone).</summary>
        static float ArticMaxDegrees(BiomechanicsJointId joint) => joint switch
        {
            BiomechanicsJointId.Elbow => 105f,
            BiomechanicsJointId.Knee => 95f,
            BiomechanicsJointId.Shoulder => 80f,
            BiomechanicsJointId.Jaw => 24f,
            _ => 60f
        };

        /// <summary>Flexion, abduction or mouth opening in degrees for a phase. Zero is
        /// the anatomical position; the joint never bends the wrong way.</summary>
        float ArticAngleFor(float phase)
        {
            bool reversed = ActiveBiomechanicsJoint == BiomechanicsJointId.Knee || ActiveBiomechanicsJoint == BiomechanicsJointId.Jaw;
            float unit = reversed ? Mathf.InverseLerp(.88f, .12f, phase) : Mathf.InverseLerp(.12f, .88f, phase);
            return unit * ArticMaxDegrees(ActiveBiomechanicsJoint);
        }

        static bool Has(string name, string part) => name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        static readonly string[] HandBones = { "Scaphoid", "Lunate", "Triquetrum", "Pisiform", "Trapezium", "Trapezoid", "Capitate", "Hamate", "Metacarpal", "phalanx" };
        static readonly string[] FootBones = { "Talus", "Calcaneus", "Navicular", "Cuboid", "cuneiform", "Metatarsal", "phalanx" };

        /// <summary>How much of the joint angle a bone follows: 1 for the distal segment,
        /// 0 for the proximal one. The patella rides the femoral groove between the two.</summary>
        float DistalBoneWeight(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0f;
            bool hand = Array.Exists(HandBones, b => Has(name, b));
            switch (ActiveBiomechanicsJoint)
            {
                case BiomechanicsJointId.Elbow:
                    return Has(name, "Radius") || Has(name, "Ulna") || hand ? 1f : 0f;
                case BiomechanicsJointId.Knee:
                    if (Has(name, "Patella")) return .55f;
                    return Has(name, "Tibia") || Has(name, "Fibula") || Array.Exists(FootBones, b => Has(name, b)) ? 1f : 0f;
                case BiomechanicsJointId.Shoulder:
                    return Has(name, "Humerus") || Has(name, "Radius") || Has(name, "Ulna") || hand ? 1f : 0f;
                case BiomechanicsJointId.Jaw:
                    // The lower teeth are bones of their own and must open with the mandible.
                    return Has(name, "Mandible") || name.StartsWith("Lower ", StringComparison.OrdinalIgnoreCase) ? 1f : 0f;
                default:
                    return 0f;
            }
        }

        /// <summary>Nearest-point lookup over bone surfaces on a 1 cm hash grid.</summary>
        sealed class BonePoints
        {
            const float Cell = .01f;
            readonly Dictionary<long, List<int>> m_Cells = new Dictionary<long, List<int>>();
            readonly List<Vector3> m_Points = new List<Vector3>();
            readonly List<float> m_Weights = new List<float>();
            public int Count => m_Points.Count;
            static long Key(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
            public void Add(Vector3 p, float weight)
            {
                long key = Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell), Mathf.FloorToInt(p.z / Cell));
                if (!m_Cells.TryGetValue(key, out var list)) m_Cells.Add(key, list = new List<int>());
                list.Add(m_Points.Count); m_Points.Add(p); m_Weights.Add(weight);
            }
            public float Nearest(Vector3 p, out float weight)
            {
                weight = 0f; float best = float.PositiveInfinity;
                int cx = Mathf.FloorToInt(p.x / Cell), cy = Mathf.FloorToInt(p.y / Cell), cz = Mathf.FloorToInt(p.z / Cell);
                for (int x = cx - 1; x <= cx + 1; x++)
                for (int y = cy - 1; y <= cy + 1; y++)
                for (int z = cz - 1; z <= cz + 1; z++)
                {
                    if (!m_Cells.TryGetValue(Key(x, y, z), out var list)) continue;
                    foreach (int i in list)
                    {
                        float d = (m_Points[i] - p).sqrMagnitude;
                        if (d < best) { best = d; weight = m_Weights[i]; }
                    }
                }
                return Mathf.Sqrt(best);
            }
        }

        bool ArticulationCurrent()
        {
            if (m_ArticJoint != ActiveBiomechanicsJoint || m_Artic.Count == 0) return false;
            foreach (var a in m_Artic)
                if (a.Slot == null || a.Slot.Mesh != a.Source || !m_Slots.Contains(a.Slot) || a.Slot.Material == null) return false;
            return true;
        }

        /// <summary>Reads the loaded joint region and decides, structure by structure, how
        /// it moves. Runs once per joint opening.</summary>
        void BuildArticulation()
        {
            DisposeArticulation(restoreColliders: true);
            m_ArticJoint = ActiveBiomechanicsJoint;
            var moving = new BonePoints();
            var fixedBones = new BonePoints();
            Vector3 movingSum = Vector3.zero; int movingCount = 0;
            Vector3 proximalMin = Vector3.positiveInfinity, proximalMax = Vector3.negativeInfinity;
            var proximalVerts = new List<Vector3>();
            var mandible = new List<Vector3>();
            Vector3 lowerIncisors = Vector3.zero, hyoid = Vector3.zero; int incisorCount = 0, hyoidCount = 0;
            string proximalBone = ActiveBiomechanicsJoint switch
            {
                BiomechanicsJointId.Elbow => "Humerus", BiomechanicsJointId.Knee => "Femur", _ => null
            };

            foreach (var slot in m_Slots)
            {
                int src = AnatomyFunction.SourceIndex(slot.Mesh.SystemName);
                if (src < 1 || src > 4 || slot.Mesh.Mesh == null) continue;
                var a = new ArticSlot { Slot = slot, Source = slot.Mesh, Src = src, Structures = new ArticStructure[slot.Count] };
                for (int i = 0; i < a.Structures.Length; i++) a.Structures[i] = new ArticStructure();
                m_Artic.Add(a);
                if (src != 1) continue;
                var verts = slot.Mesh.Mesh.vertices; var ids = slot.Mesh.Mesh.uv2; var tris = slot.Mesh.Mesh.triangles;
                var weights = new float[slot.Count];
                for (int i = 0; i < weights.Length; i++)
                {
                    string name = slot.Mesh.Structures[i].name;
                    weights[i] = DistalBoneWeight(name);
                    a.Structures[i].Mode = weights[i] > 0f ? ArticMode.Rigid : ArticMode.Static;
                    a.Structures[i].Weight = weights[i];
                }
                for (int v = 0; v < verts.Length; v++)
                {
                    int id = Mathf.RoundToInt(ids[v].x); if (id < 0 || id >= weights.Length) continue;
                    var p = verts[v]; float w = weights[id];
                    if (w > 0f) moving.Add(p, w); else fixedBones.Add(p, 0f);
                    if (w >= .999f) { movingSum += p; movingCount++; }
                    string name = slot.Mesh.Structures[id].name;
                    if (proximalBone != null && Has(name, proximalBone)) proximalVerts.Add(p);
                    if (ActiveBiomechanicsJoint == BiomechanicsJointId.Jaw)
                    {
                        if (Has(name, "Mandible")) mandible.Add(p);
                        else if (Has(name, "Lower medial incisor")) { lowerIncisors += p; incisorCount++; }
                        else if (Has(name, "Hyoid")) { hyoid += p; hyoidCount++; }
                    }
                }
                // Triangle centroids roughly double the surface sampling of decimated bones.
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int id = Mathf.RoundToInt(ids[tris[t]].x); if (id < 0 || id >= weights.Length) continue;
                    var c = (verts[tris[t]] + verts[tris[t + 1]] + verts[tris[t + 2]]) / 3f;
                    if (weights[id] > 0f) moving.Add(c, weights[id]); else fixedBones.Add(c, 0f);
                }
            }

            // Pivot: the centre of the joint surface the distal bone turns on.
            Vector3 pivot = m_BioPivotMesh;
            if (proximalVerts.Count > 0)
            {
                // Distal humerus / femur: centre of the trochlea or condyles, one radius above their lowest point.
                float minY = float.PositiveInfinity; foreach (var p in proximalVerts) minY = Mathf.Min(minY, p.y);
                Vector3 c = Vector3.zero; int n = 0;
                float band = ActiveBiomechanicsJoint == BiomechanicsJointId.Knee ? .045f : .03f;
                foreach (var p in proximalVerts) if (p.y < minY + band) { c += p; n++; }
                if (n > 0) pivot = new Vector3(c.x / n, minY + (ActiveBiomechanicsJoint == BiomechanicsJointId.Knee ? .022f : .011f), c.z / n);
            }
            if (ActiveBiomechanicsJoint == BiomechanicsJointId.Jaw && mandible.Count > 0 && incisorCount > 0)
            {
                // Condylar heads: the highest, most posterior parts of the mandible. Both
                // sides are in the bone, so their centroid lies on the intercondylar axis.
                Vector3 mc = Vector3.zero; float maxY = float.NegativeInfinity;
                foreach (var p in mandible) { mc += p; maxY = Mathf.Max(maxY, p.y); }
                mc /= mandible.Count;
                Vector3 anterior = lowerIncisors / incisorCount - mc; anterior.y = 0f; anterior.Normalize();
                var top = mandible.FindAll(p => p.y > maxY - .015f);
                top.Sort((x, y) => Vector3.Dot(x - mc, anterior).CompareTo(Vector3.Dot(y - mc, anterior)));
                Vector3 c = Vector3.zero; int n = Mathf.Max(1, top.Count / 2);
                for (int i = 0; i < n; i++) c += top[i];
                pivot = c / n;
            }
            m_BioPivotMesh = m_ArticPivot = pivot;

            // Hinge axis from the data: perpendicular to the distal segment and to the side
            // it moves towards. Elbow flexion moves the forearm to the flexor side, knee
            // flexion moves the leg to the hamstring side, abduction moves the arm away from
            // the trunk muscles, and opening the mouth moves the chin towards the hyoid.
            Vector3 distal = movingCount > 0 ? movingSum / movingCount : pivot + Vector3.down * .1f;
            Vector3 limb = (distal - pivot).sqrMagnitude > 1e-6f ? (distal - pivot).normalized : Vector3.down;
            Vector3 side = ActiveBiomechanicsJoint switch
            {
                BiomechanicsJointId.Knee => m_BioAntBellyMesh - m_BioAgoBellyMesh,
                BiomechanicsJointId.Jaw => hyoidCount > 0 && incisorCount > 0 ? hyoid / hyoidCount - lowerIncisors / incisorCount : Vector3.down,
                _ => m_BioAgoBellyMesh - m_BioAntBellyMesh
            };
            side -= Vector3.Dot(side, limb) * limb;
            if (side.sqrMagnitude < 1e-8f) side = Vector3.Cross(limb, CurrentBiomechanicsSpec.LocalPivotAxis);
            side.Normalize();
            // Hinges (elbow, knee, jaw) turn about the body's left-right axis; only the sign
            // comes from the data. Muscle centroids lean medially or laterally, and a hinge
            // axis taken from them was off by up to 28 degrees, swinging the leg sideways.
            // The shoulder abducts in the scapular plane, so its axis stays data-driven.
            Vector3 axis = ActiveBiomechanicsJoint == BiomechanicsJointId.Shoulder
                ? Vector3.Cross(limb, side).normalized
                : CurrentBiomechanicsSpec.LocalPivotAxis.normalized;
            if (Vector3.Dot(Quaternion.AngleAxis(10f, axis) * limb - limb, side) < 0f) axis = -axis;
            m_ArticAxis = axis; m_ArticLimb = limb;

            // Everything that is not a bone: decide from bone contact how it moves.
            foreach (var a in m_Artic)
            {
                if (a.Src == 1) continue;
                var mesh = a.Slot.Mesh.Mesh;
                var verts = mesh.vertices; var ids = mesh.uv2;
                int count = a.Structures.Length;
                var moveSum = new Vector3[count]; var fixSum = new Vector3[count];
                var moveN = new int[count]; var fixN = new int[count]; var total = new int[count];
                var weightSum = new float[count];
                var active = new bool[count];
                for (int i = 0; i < count; i++)
                {
                    string name = a.Slot.Mesh.Structures[i].name;
                    if (a.Src == 4)
                    {
                        var role = ClassifyBiomechanicsStructure(a.Slot.Mesh.SystemName, name);
                        active[i] = role == BiomechanicsMuscleRole.Agonist || role == BiomechanicsMuscleRole.Antagonist;
                        a.Structures[i].Muscle = true;
                    }
                    else active[i] = true;
                }
                for (int v = 0; v < verts.Length; v++)
                {
                    int id = Mathf.RoundToInt(ids[v].x); if (id < 0 || id >= count || !active[id]) continue;
                    var p = verts[v]; total[id]++;
                    float w = 0f;
                    float dm = moving.Count > 0 ? moving.Nearest(p, out w) : float.PositiveInfinity;
                    float df = fixedBones.Count > 0 ? fixedBones.Nearest(p, out _) : float.PositiveInfinity;
                    if (dm < ArticContact && dm <= df) { moveSum[id] += p; moveN[id]++; weightSum[id] += w; }
                    else if (df < ArticContact && df < dm) { fixSum[id] += p; fixN[id]++; }
                }
                for (int i = 0; i < count; i++)
                {
                    var s = a.Structures[i];
                    if (!active[i] || total[i] == 0 || moveN[i] < 3) { s.Mode = ArticMode.Static; continue; }
                    s.Weight = weightSum[i] / moveN[i];
                    string name = a.Slot.Mesh.Structures[i].name;
                    float movingShare = moveN[i] / (float)total[i], fixedShare = fixN[i] / (float)total[i];
                    if (a.Src == 3 && Has(name, "capsule")) { s.Mode = ArticMode.Sleeve; continue; }
                    if (!s.Muscle && (fixN[i] < 3 || movingShare > .6f)) { s.Mode = ArticMode.Rigid; continue; }
                    if (!s.Muscle && fixedShare > .6f) { s.Mode = ArticMode.Static; continue; }
                    s.Mode = ArticMode.Chord;
                    s.M = moveSum[i] / moveN[i];
                    s.F = fixN[i] >= 3 ? fixSum[i] / fixN[i] : Vector3.positiveInfinity;
                }
                // Muscles whose origin bone is outside this region (the biceps' scapula, the
                // masseter's zygomatic arch): the origin is the end farthest from the insertion.
                var far = new float[count];
                for (int v = 0; v < verts.Length; v++)
                {
                    int id = Mathf.RoundToInt(ids[v].x); if (id < 0 || id >= count) continue;
                    var s = a.Structures[id]; if (s.Mode != ArticMode.Chord || !float.IsInfinity(s.F.x)) continue;
                    far[id] = Mathf.Max(far[id], (verts[v] - s.M).sqrMagnitude);
                }
                var farSum = new Vector3[count]; var farN = new int[count];
                for (int v = 0; v < verts.Length; v++)
                {
                    int id = Mathf.RoundToInt(ids[v].x); if (id < 0 || id >= count) continue;
                    var s = a.Structures[id]; if (s.Mode != ArticMode.Chord || !float.IsInfinity(s.F.x)) continue;
                    if ((verts[v] - s.M).sqrMagnitude >= far[id] * .72f) { farSum[id] += verts[v]; farN[id]++; }
                }
                for (int i = 0; i < count; i++)
                {
                    var s = a.Structures[i]; if (s.Mode != ArticMode.Chord) continue;
                    if (float.IsInfinity(s.F.x)) s.F = farN[i] > 0 ? farSum[i] / farN[i] : s.M;
                    var axisVec = s.M - s.F; s.Length = axisVec.magnitude;
                    if (s.Length < .01f) { s.Mode = ArticMode.Rigid; continue; }
                    s.Axis = axisVec / s.Length;
                }
            }

            // Tension-vector overlay: the real anchors, averaged over each muscle group.
            Vector3 agoF = Vector3.zero, agoM = Vector3.zero, antF = Vector3.zero, antM = Vector3.zero; int agoN = 0, antN = 0;
            foreach (var a in m_Artic)
            {
                if (a.Src != 4) continue;
                for (int i = 0; i < a.Structures.Length; i++)
                {
                    var s = a.Structures[i]; if (s.Mode != ArticMode.Chord) continue;
                    var role = ClassifyBiomechanicsStructure(a.Slot.Mesh.SystemName, a.Slot.Mesh.Structures[i].name);
                    if (role == BiomechanicsMuscleRole.Agonist) { agoF += s.F; agoM += s.M; agoN++; }
                    else if (role == BiomechanicsMuscleRole.Antagonist) { antF += s.F; antM += s.M; antN++; }
                }
            }
            m_ArticHasAgo = agoN > 0; m_ArticHasAnt = antN > 0;
            if (m_ArticHasAgo) { m_ArticAgoF = agoF / agoN; m_ArticAgoM = agoM / agoN; }
            if (m_ArticHasAnt) { m_ArticAntF = antF / antN; m_ArticAntM = antM / antN; }

            foreach (var a in m_Artic)
            {
                a.Texture = new Texture2D(Mathf.Max(1, a.Structures.Length), ArticRows, TextureFormat.RGBAFloat, false, true)
                    { name = "Joint articulation " + a.Slot.Mesh.SystemName, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                a.Texels = new Color[a.Texture.width * ArticRows];
                a.RestBounds = a.Slot.DisplayMesh != null ? a.Slot.DisplayMesh.bounds : a.Slot.Mesh.Mesh.bounds;
            }
            m_ArticSleeve = ActiveBiomechanicsJoint == BiomechanicsJointId.Jaw ? .01f : .015f;
            int chords = 0, rigid = 0;
            foreach (var a in m_Artic) foreach (var s in a.Structures) { if (s.Mode == ArticMode.Chord) chords++; else if (s.Mode == ArticMode.Rigid) rigid++; }
            Debug.Log($"[Anatomy] Joint articulation {ActiveBiomechanicsJoint}: pivot {pivot:F3}, axis {axis:F2}, " +
                      $"{chords} muscles/ligaments on lines of action, {rigid} rigid parts, {moving.Count + fixedBones.Count} bone samples");
        }

        static void WriteRow(Color[] texels, int width, int id, int row, Vector3 v, float w) =>
            texels[row * width + id] = new Color(v.x, v.y, v.z, w);
        static void WriteRotation(Color[] texels, int width, int id, int row, Quaternion q)
        {
            var m = Matrix4x4.Rotate(q);
            for (int r = 0; r < 3; r++) texels[(row + r) * width + id] = new Color(m[r, 0], m[r, 1], m[r, 2], 0f);
        }

        /// <summary>Per-frame: a few hundred texels per system, no vertex work.</summary>
        void UpdateArticulation(float angle)
        {
            if (!ArticulationCurrent()) BuildArticulation();
            m_ArticAppliedAngle = angle;
            m_BioPivotMesh = m_ArticPivot;
            if (m_ArticHasAgo) { m_BioAgoOrigMesh = m_ArticAgoF; m_BioAgoInsMesh = m_ArticAgoM; }
            if (m_ArticHasAnt) { m_BioAntOrigMesh = m_ArticAntF; m_BioAntInsMesh = m_ArticAntM; }
            Vector3 pivot = m_BioPivotMesh;
            foreach (var a in m_Artic)
            {
                int width = a.Texture.width;
                for (int i = 0; i < a.Structures.Length; i++)
                {
                    var s = a.Structures[i];
                    s.R = Quaternion.AngleAxis(angle * s.Weight, m_ArticAxis);
                    s.Q = Quaternion.identity; s.Stretch = 1f; s.Bulge = 0f;
                    if (s.Mode == ArticMode.Sleeve) s.R = Quaternion.AngleAxis(angle, m_ArticAxis);
                    if (s.Mode == ArticMode.Chord)
                    {
                        Vector3 moved = pivot + s.R * (s.M - pivot);
                        Vector3 chord = moved - s.F;
                        s.Stretch = chord.magnitude / s.Length;
                        s.Q = Quaternion.FromToRotation(s.Axis, chord);
                        if (s.Muscle) s.Bulge = Mathf.Clamp((1f / Mathf.Sqrt(Mathf.Max(s.Stretch, .2f)) - 1f) * ArticBulgeGain, -.2f, .35f);
                    }
                    WriteRow(a.Texels, width, i, 0, s.F, (float)s.Mode);
                    WriteRow(a.Texels, width, i, 1, s.Axis, s.Length);
                    a.Texels[2 * width + i] = new Color(s.Stretch, s.Bulge, 1f, 1f);
                    WriteRotation(a.Texels, width, i, 3, s.Q);
                    WriteRotation(a.Texels, width, i, 6, s.R);
                }
                a.Texture.SetPixels(a.Texels); a.Texture.Apply(false, false);
                var mat = a.Slot.Material;
                mat.SetTexture(ArticTexId, a.Texture);
                mat.SetVector(ArticPivotId, pivot);
                mat.SetVector(ArticLimbId, new Vector4(m_ArticLimb.x, m_ArticLimb.y, m_ArticLimb.z, m_ArticSleeve));
                mat.SetFloat(ArticulateId, angle > .01f ? 1f : 0f);
                if (a.Slot.DisplayMesh != null) a.Slot.DisplayMesh.bounds = ArticulatedBounds(a.RestBounds, angle);
            }
            m_ArticDirtySince = Time.unscaledTime;
        }

        Bounds ArticulatedBounds(Bounds rest, float angle)
        {
            // The union of the rest box and the same box turned about the hinge covers every
            // pose in between closely enough for culling.
            var b = rest; var q = Quaternion.AngleAxis(angle, m_ArticAxis); var pivot = m_BioPivotMesh;
            for (int x = -1; x <= 1; x += 2) for (int y = -1; y <= 1; y += 2) for (int z = -1; z <= 1; z += 2)
            {
                var corner = rest.center + Vector3.Scale(rest.extents, new Vector3(x, y, z));
                b.Encapsulate(pivot + q * (corner - pivot));
            }
            b.Expand(.02f);
            return b;
        }

        /// <summary>The same deformation as the shader, on the CPU.</summary>
        Vector3[] ArticulatedVertices(ArticSlot a, Vector3[] rest, Vector2[] ids)
        {
            var output = new Vector3[rest.Length];
            Vector3 pivot = m_BioPivotMesh;
            for (int v = 0; v < rest.Length; v++)
            {
                var p = rest[v];
                int id = Mathf.RoundToInt(ids[v].x);
                if (id < 0 || id >= a.Structures.Length) { output[v] = p; continue; }
                var s = a.Structures[id];
                Vector3 rigid = pivot + s.R * (p - pivot);
                switch (s.Mode)
                {
                    case ArticMode.Rigid: output[v] = rigid; break;
                    case ArticMode.Sleeve:
                        float w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-m_ArticSleeve, m_ArticSleeve, Vector3.Dot(p - pivot, m_ArticLimb)));
                        output[v] = Vector3.Lerp(p, rigid, w); break;
                    case ArticMode.Chord:
                        Vector3 d = p - s.F; float t = Vector3.Dot(d, s.Axis); Vector3 radial = d - t * s.Axis;
                        float u = t / s.Length;
                        float tc = u <= 0f ? t : u >= 1f ? t - s.Length + s.Length * s.Stretch : t * s.Stretch;
                        radial *= 1f + s.Bulge * Mathf.Sin(Mathf.PI * Mathf.Clamp01(u));
                        Vector3 chord = s.F + s.Q * (s.Axis * tc + radial);
                        float glueIns = Smooth(.82f, 1f, u), glueOrig = 1f - Smooth(0f, .18f, u);
                        output[v] = Vector3.Lerp(Vector3.Lerp(chord, rigid, glueIns), p, glueOrig); break;
                    default: output[v] = p; break;
                }
            }
            return output;
        }
        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }

        Vector3[] ComputeBiomechanicsVertices(SystemSlot slot)
        {
            if (!BiomechanicsActive || slot?.Mesh?.Mesh == null || !ArticulationCurrent()) return null;
            var a = m_Artic.Find(x => x.Slot == slot);
            if (a == null) return null;
            return ArticulatedVertices(a, slot.Mesh.Mesh.vertices, slot.Mesh.Mesh.uv2);
        }

        /// <summary>Once the pose has been still for a moment, move the colliders and the
        /// wireframe to it, so pointing at the bent forearm hits the forearm.</summary>
        void UpdateArticulationSettle()
        {
            if (m_ArticDirtySince < 0f || !ArticulationCurrent()) return;
            if (WireframeMode && Time.unscaledTime - m_ArticWireframeAt > .1f)
            {
                m_ArticWireframeAt = Time.unscaledTime;
                foreach (var a in m_Artic) ArticulateWireframe(a);
            }
            if (BiomechanicsPlaying || Time.unscaledTime - m_ArticDirtySince < .3f) return;
            m_ArticDirtySince = -1f;
            _ = CommitArticulatedPicking(++m_ArticCommitGeneration);
        }

        void ArticulateWireframe(ArticSlot a)
        {
            if (a.Slot.Root == null || !m_WireframeFilters.TryGetValue(a.Slot.Root, out var wf) || wf == null || wf.sharedMesh == null) return;
            var source = a.Slot.Mesh.Mesh;
            if (wf.sharedMesh.vertexCount != source.vertexCount) return;
            wf.sharedMesh.vertices = m_ArticAppliedAngle > .01f ? ArticulatedVertices(a, source.vertices, source.uv2) : source.vertices;
            wf.sharedMesh.bounds = ArticulatedBounds(source.bounds, m_ArticAppliedAngle);
        }

        async Task CommitArticulatedPicking(int generation)
        {
            foreach (var a in m_Artic)
            {
                var slot = a.Slot; var collider = slot.Collider;
                if (collider == null) continue;
                var current = collider.sharedMesh;
                if (current != null && current != a.Pick) a.RestPick = current;
                if (a.RestPick == null) continue;
                if (m_ArticAppliedAngle <= .01f) { if (collider.sharedMesh != a.RestPick) collider.sharedMesh = a.RestPick; continue; }
                if (a.Pick == null || a.Pick.vertexCount != a.RestPick.vertexCount || a.PickRevision != slot.AppliedGeometryRevision)
                {
                    if (a.Pick != null) Destroy(a.Pick);
                    a.Pick = Instantiate(a.RestPick); a.Pick.name = "Articulated pick " + slot.Mesh.SystemName;
                    a.PickRevision = slot.AppliedGeometryRevision;
                }
                a.Pick.vertices = ArticulatedVertices(a, a.RestPick.vertices, a.RestPick.uv2);
                a.Pick.RecalculateBounds();
                var id = a.Pick.GetEntityId();
                await Task.Run(() => Physics.BakeMesh(id, false));
                if (this == null || generation != m_ArticCommitGeneration || !BiomechanicsActive || !ArticulationCurrent()) return;
                if (collider != null && collider.sharedMesh == a.RestPick) collider.sharedMesh = a.Pick;
            }
            InvalidatePick();
        }

        /// <summary>A geometry rebuild (extraction, filtering) gives the slot a new display
        /// mesh at rest: re-apply the articulated bounds and re-commit picking.</summary>
        void ArticulationAfterRebuild(SystemSlot slot)
        {
            if (!BiomechanicsActive || !ArticulationCurrent()) return;
            var a = m_Artic.Find(x => x.Slot == slot);
            if (a == null || slot.DisplayMesh == null) return;
            a.RestBounds = slot.DisplayMesh.bounds;
            slot.DisplayMesh.bounds = ArticulatedBounds(a.RestBounds, m_ArticAppliedAngle);
            a.RestPick = null;
            m_ArticDirtySince = Time.unscaledTime;
        }

        void DisposeArticulation(bool restoreColliders)
        {
            m_ArticCommitGeneration++;
            foreach (var a in m_Artic)
            {
                if (a.Slot?.Material != null) { a.Slot.Material.SetFloat(ArticulateId, 0f); a.Slot.Material.SetTexture(ArticTexId, null); }
                if (restoreColliders && a.Slot?.Collider != null && a.Pick != null && a.Slot.Collider.sharedMesh == a.Pick)
                    a.Slot.Collider.sharedMesh = a.RestPick;
                if (a.Slot?.DisplayMesh != null) a.Slot.DisplayMesh.bounds = a.RestBounds;
                if (a.Pick != null) Destroy(a.Pick);
                if (a.Texture != null) Destroy(a.Texture);
            }
            m_Artic.Clear();
            m_ArticJoint = (BiomechanicsJointId)(-1);
            m_ArticAppliedAngle = 0f; m_ArticDirtySince = -1f;
        }
    }
}
