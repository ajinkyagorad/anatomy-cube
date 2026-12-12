using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    public enum MovementBodyRegion { WholeBody = 0, Neck = 1, Torso = 2, RightArm = 3, LeftArm = 4, RightLeg = 5, LeftLeg = 6 }

    /// <summary>Teaching ranges, not clinical reference ranges or physiological force data.</summary>
    public sealed class MovementMotionDefinition
    {
        public readonly string Id, Name, Description;
        public readonly MovementBodyRegion Region;
        public readonly float MinDegrees, MaxDegrees;
        public MovementMotionDefinition(string id, string name, MovementBodyRegion region, float min, float max, string description)
        { Id = id; Name = name; Region = region; MinDegrees = min; MaxDegrees = max; Description = description; }
    }

    /// <summary>
    /// One continuous, source-derived human surface, with an authored educational kinematic rig.
    /// It is not a full-body muscle solver. The separate Arm26 lesson supplies right-elbow forces.
    /// Mesh, weights, material, targets and rig are built once; changing a pose only rotates a cached joint.
    /// </summary>
    public sealed class AnatomyMovementBodyView : IDisposable
    {
        const int Pelvis = 0, Spine = 1, Chest = 2, Neck = 3, Head = 4;
        const int RShoulder = 5, RElbow = 6, RRoll = 7, RWrist = 8;
        const int LShoulder = 9, LElbow = 10, LRoll = 11, LWrist = 12;
        const int RHip = 13, RKnee = 14, RAnkle = 15, LHip = 16, LKnee = 17, LAnkle = 18;
        const int JointCount = 19;
        public const int RightElbowMotionIndex = 5;
        public const int RightKneeMotionIndex = 13;
        const string Kinematic = "Kinematic teaching demonstration; authored joint placement and skin weights, not measured physiology.";
        public static readonly MovementMotionDefinition[] Motions =
        {
            new MovementMotionDefinition("neck-turn", "Neck turn", MovementBodyRegion.Neck, -60, 60, Kinematic),
            new MovementMotionDefinition("neck-bend", "Neck bend", MovementBodyRegion.Neck, -25, 30, Kinematic),
            new MovementMotionDefinition("torso-bend", "Torso bend", MovementBodyRegion.Torso, -15, 35, Kinematic),
            new MovementMotionDefinition("torso-twist", "Torso twist", MovementBodyRegion.Torso, -40, 40, Kinematic),
            new MovementMotionDefinition("right-shoulder-raise", "Right shoulder raise", MovementBodyRegion.RightArm, 0, 120, Kinematic),
            new MovementMotionDefinition("right-elbow-bend", "Right elbow bend", MovementBodyRegion.RightArm, 0, 130,
                "Kinematic body pose. The separate six-actuator Arm26 elbow lesson provides the sourced simplified muscle dynamics."),
            new MovementMotionDefinition("right-forearm-turn", "Right forearm turn", MovementBodyRegion.RightArm, -75, 75, Kinematic),
            new MovementMotionDefinition("right-wrist-bend", "Right wrist bend", MovementBodyRegion.RightArm, -40, 45, Kinematic),
            new MovementMotionDefinition("left-shoulder-raise", "Left shoulder raise", MovementBodyRegion.LeftArm, 0, 120, Kinematic),
            new MovementMotionDefinition("left-elbow-bend", "Left elbow bend", MovementBodyRegion.LeftArm, 0, 130, Kinematic),
            new MovementMotionDefinition("left-forearm-turn", "Left forearm turn", MovementBodyRegion.LeftArm, -75, 75, Kinematic),
            new MovementMotionDefinition("left-wrist-bend", "Left wrist bend", MovementBodyRegion.LeftArm, -40, 45, Kinematic),
            new MovementMotionDefinition("right-hip-bend", "Right hip bend", MovementBodyRegion.RightLeg, -15, 95, Kinematic),
            new MovementMotionDefinition("right-knee-bend", "Right knee bend", MovementBodyRegion.RightLeg, 0, 115,
                "Kinematic body pose. The separate five-actuator Gait10dof18musc knee lesson provides the sourced simplified muscle dynamics."),
            new MovementMotionDefinition("right-ankle-bend", "Right ankle bend", MovementBodyRegion.RightLeg, -30, 20, Kinematic),
            new MovementMotionDefinition("left-hip-bend", "Left hip bend", MovementBodyRegion.LeftLeg, -15, 95, Kinematic),
            new MovementMotionDefinition("left-knee-bend", "Left knee bend", MovementBodyRegion.LeftLeg, 0, 115, Kinematic),
            new MovementMotionDefinition("left-ankle-bend", "Left ankle bend", MovementBodyRegion.LeftLeg, -30, 20, Kinematic)
        };
        static readonly int[] MotionJoints = { Neck, Neck, Spine, Spine, RShoulder, RElbow, RRoll, RWrist, LShoulder, LElbow, LRoll, LWrist, RHip, RKnee, RAnkle, LHip, LKnee, LAnkle };
        static readonly int AlphaId = Shader.PropertyToID("_Alpha"), SolidId = Shader.PropertyToID("_Solid"), ZWriteId = Shader.PropertyToID("_ZWrite");
        static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend"), DstBlendId = Shader.PropertyToID("_DstBlend"), SelectedId = Shader.PropertyToID("_SelectedId");
        static readonly int StateCountId = Shader.PropertyToID("_StateCount"), PaletteId = Shader.PropertyToID("_PaletteTex"), StateId = Shader.PropertyToID("_StateTex");
        public readonly Transform Root;
        public readonly Bounds ReferenceBounds;
        public float ReferenceExtent => Mathf.Max(ReferenceBounds.size.x, Mathf.Max(ReferenceBounds.size.y, ReferenceBounds.size.z));
        public int TriangleCount { get; private set; }
        public int VisibleTriangles => !disposed && renderer != null && renderer.enabled && Root.gameObject.activeInHierarchy ? (elbowDetailVisible ? elbowDetailTriangles.Length / 3 : kneeDetailVisible ? kneeDetailTriangles.Length / 3 : TriangleCount) : 0;
        public int VisibleRenderers => VisibleTriangles > 0 ? 1 : 0;
        public int BoneCount => bones.Length;
        public int WeightedVertexCount => vertices.Length;
        public SkinnedMeshRenderer Renderer => renderer;
        public Transform RightShoulderAnchor => bones[RShoulder];
        public Transform RightElbowAnchor => bones[RElbow];
        public Transform RightWristAnchor => bones[RWrist];
        public Transform RightHipAnchor => bones[RHip];
        public Transform RightKneeAnchor => bones[RKnee];
        public Transform RightAnkleAnchor => bones[RAnkle];
        public Transform RightArmLessonAnchor { get; private set; }
        public Transform RightLegLessonAnchor { get; private set; }
        public MovementBodyRegion SelectedRegion { get; private set; }
        public int MotionIndex { get; private set; } = -1;
        public float PoseDegrees { get; private set; }
        readonly Transform[] bones = new Transform[JointCount];
        readonly Vector3[] rest = new Vector3[JointCount];
        readonly Vector3[] axes = new Vector3[Motions.Length];
        readonly BoxCollider[] proxies = new BoxCollider[JointCount];
        readonly WristRowTag[] tags = new WristRowTag[JointCount];
        readonly int[] proxyCounts = new int[JointCount];
        readonly Bounds[] proxyBounds = new Bounds[JointCount];
        readonly int[] fullTriangles, elbowDetailTriangles, kneeDetailTriangles;
        readonly BoneWeight[] weights;
        readonly Vector3[] vertices;
        readonly Color[] paletteColors = new Color[7];
        readonly int[] regionTriangles = new int[7];
        readonly Bounds[] regionBounds = new Bounds[7];
        readonly int[] regionVertexCounts = new int[7];
        readonly Mesh mesh;
        readonly SkinnedMeshRenderer renderer;
        readonly Material material;
        readonly Texture2D palette, state;
        bool disposed, styled, elbowDetailVisible, kneeDetailVisible, arm26WristRegistered, kneeAnkleRegistered;
        Vector3 arm26DistalForearmPoint, arm26WristOffset, kneeDistalShankPoint, kneeAnkleOffset;
        KneePathData kneeData;
        Quaternion kneeRegistrationRotation = Quaternion.identity;
        float kneeRegistrationScale = 1f;
        readonly float[] shoulderWeights = new float[JointCount];
        ColorMode style;
        float opacity;

        public AnatomyMovementBodyView(Transform parent)
        {
            if (parent == null) throw new ArgumentNullException(nameof(parent));
            Root = new GameObject("Movement - complete source body").transform;
            Root.SetParent(parent, false);
            Root.gameObject.SetActive(false);
            Root.gameObject.AddComponent<AnatomyMovementTarget>();
            try
            {
                if (Shader.Find("Anatomy/Structure") == null) throw new InvalidOperationException("Anatomy body shader unavailable.");
                mesh = UnityEngine.Object.Instantiate(AnatomyUiMeshes.Body);
                mesh.name = "Source body with authored kinematic skin weights";
                vertices = mesh.vertices;
                var ids = mesh.uv2;
                var triangles = mesh.triangles;
                fullTriangles = triangles;
                if (vertices.Length == 0 || ids.Length != vertices.Length || triangles.Length != 90000)
                    throw new InvalidOperationException("Expected the complete 30000-triangle source body surface.");
                ReferenceBounds = mesh.bounds;
                TriangleCount = triangles.Length / 3;
                if (!Finite(ReferenceBounds.center) || !Finite(ReferenceBounds.size) || ReferenceBounds.size.y < .9f)
                    throw new InvalidOperationException("Invalid full-body reference bounds.");
                BuildRig();
                weights = new BoneWeight[vertices.Length];
                var weightByPosition = new Dictionary<Vector3, BoneWeight>(vertices.Length);
                for (int i = 0; i < vertices.Length; i++)
                {
                    if (!Finite(vertices[i])) throw new InvalidOperationException("Nonfinite source body vertex.");
                    int group = Mathf.RoundToInt(ids[i].x);
                    var region = RegionFromGuideKey(AnatomyUiMeshes.BodyName(group));
                    if (region == MovementBodyRegion.WholeBody) throw new InvalidOperationException("Unclassified source body region.");
                    if (!weightByPosition.TryGetValue(vertices[i], out var weight))
                    { weight = Weight(vertices[i], region); weightByPosition.Add(vertices[i], weight); }
                    weights[i] = weight;
                    ValidateWeight(weight, i, "authored_constructor");
                    int regionIndex = (int)region;
                    if (regionVertexCounts[regionIndex]++ == 0) regionBounds[regionIndex] = new Bounds(vertices[i], Vector3.zero);
                    else regionBounds[regionIndex].Encapsulate(vertices[i]);
                    AddProxyPoint(Dominant(weight), vertices[i]);
                    ids[i] = new Vector2(regionIndex, 1);
                }
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    for (int k = 0; k < 3; k++) if (triangles[t + k] < 0 || triangles[t + k] >= vertices.Length)
                        throw new InvalidOperationException("Source body triangle index outside vertex bank.");
                    regionTriangles[(int)ids[triangles[t]].x]++;
                }
                // A cached anatomical cutaway, enabled only for the explicit muscle lessons.
                // Keep the hand/shoulder and foot/hip surfaces so the complete body remains recognisable.
                var detail = new List<int>(triangles.Length);
                var kneeDetail = new List<int>(triangles.Length);
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    var center = (vertices[triangles[t]] + vertices[triangles[t + 1]] + vertices[triangles[t + 2]]) / 3f;
                    var sourceCenter = AnatomyUiMeshes.BodyToSource(center);
                    bool rightArm = (int)ids[triangles[t]].x == (int)MovementBodyRegion.RightArm;
                    bool armCutaway = rightArm && center.y > rest[RWrist].y + .009f && center.y < rest[RShoulder].y - .015f;
                    if (!armCutaway) { detail.Add(triangles[t]); detail.Add(triangles[t + 1]); detail.Add(triangles[t + 2]); }
                    bool rightLeg = (int)ids[triangles[t]].x == (int)MovementBodyRegion.RightLeg
                        || (int)ids[triangles[t + 1]].x == (int)MovementBodyRegion.RightLeg
                        || (int)ids[triangles[t + 2]].x == (int)MovementBodyRegion.RightLeg;
                    bool rightGroinFlap = ((int)ids[triangles[t]].x == (int)MovementBodyRegion.Torso
                        || (int)ids[triangles[t + 1]].x == (int)MovementBodyRegion.Torso
                        || (int)ids[triangles[t + 2]].x == (int)MovementBodyRegion.Torso)
                        && sourceCenter.x >= -.004f && center.y < rest[RHip].y - .015f;
                    bool legCutaway = (rightLeg || rightGroinFlap) && center.y > rest[RAnkle].y + .012f;
                    if (!legCutaway) { kneeDetail.Add(triangles[t]); kneeDetail.Add(triangles[t + 1]); kneeDetail.Add(triangles[t + 2]); }
                }
                elbowDetailTriangles = detail.ToArray();
                kneeDetailTriangles = kneeDetail.ToArray();
                if (elbowDetailTriangles.Length == 0 || elbowDetailTriangles.Length >= fullTriangles.Length)
                    throw new InvalidOperationException("Right-arm lesson cutaway does not retain complete-body context.");
                if (kneeDetailTriangles.Length == 0 || kneeDetailTriangles.Length >= fullTriangles.Length)
                    throw new InvalidOperationException("Right-leg lesson cutaway does not retain complete-body context.");
                var bindposes = new Matrix4x4[JointCount];
                for (int i = 0; i < JointCount; i++) bindposes[i] = bones[i].worldToLocalMatrix * Root.localToWorldMatrix;
                mesh.boneWeights = weights;
                mesh.bindposes = bindposes;
                mesh.uv2 = ids;
                var surface = new GameObject("Continuous anatomy surface");
                surface.transform.SetParent(Root, false);
                renderer = surface.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.bones = bones;
                renderer.rootBone = bones[Pelvis];
                renderer.quality = SkinQuality.Bone4;
                renderer.updateWhenOffscreen = false;
                // Bound the authored chains conservatively so limb poses cannot be culled by the neutral skin box.
                renderer.localBounds = new Bounds(ReferenceBounds.center, Vector3.one * ReferenceExtent * 3f);
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                material = AnatomyStylePreview.Material(ColorMode.Solid);
                palette = new Texture2D(7, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                state = new Texture2D(7, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                for (int i = 0; i < 7; i++) state.SetPixel(i, 0, Color.black);
                state.Apply(false, true);
                material.SetTexture(StateId, state);
                material.SetTexture(PaletteId, palette);
                material.SetFloat(StateCountId, 7);
                material.SetFloat("_UsePalette", 1);
                material.SetFloat("_PreviewLayers", 0);
                material.SetFloat("_Context", 0);
                renderer.sharedMaterial = material;
                BuildProxies();
                ValidateRig();
                SelectRegion(MovementBodyRegion.WholeBody);
                ApplyStyle(ColorMode.Solid, 1);
                Root.gameObject.SetActive(true);
            }
            catch { Dispose(); throw; }
        }

        // Metre-space authored landmarks fit the existing skin; they are not measured joint centres.
        // SourceToBody accepts the already X-mirrored source frame used by AnatomyUiMeshes.Body.
        void BuildRig()
        {
            AddBone(Pelvis, -1, "Pelvis", new Vector3(0, .94f, -.025f));
            AddBone(Spine, Pelvis, "Torso bend and twist", new Vector3(0, 1.015f, -.015f));
            AddBone(Chest, Spine, "Upper torso", new Vector3(0, 1.29f, -.025f));
            AddBone(Neck, Chest, "Neck", new Vector3(0, 1.44f, -.025f));
            AddBone(Head, Neck, "Head", new Vector3(0, 1.55f, -.025f));
            AddArm(true, RShoulder, RElbow, RRoll, RWrist);
            AddArm(false, LShoulder, LElbow, LRoll, LWrist);
            AddLeg(true, RHip, RKnee, RAnkle);
            AddLeg(false, LHip, LKnee, LAnkle);
            axes[0] = Vector3.up; axes[1] = Vector3.right;
            axes[2] = Vector3.right; axes[3] = Vector3.up;
            axes[4] = Vector3.forward; axes[5] = Vector3.left;
            axes[6] = (rest[RWrist] - rest[RElbow]).normalized; axes[7] = Vector3.left;
            axes[8] = Vector3.back; axes[9] = Vector3.left;
            axes[10] = (rest[LWrist] - rest[LElbow]).normalized; axes[11] = Vector3.left;
            axes[12] = Vector3.left; axes[13] = Vector3.right; axes[14] = Vector3.left;
            axes[15] = Vector3.left; axes[16] = Vector3.right; axes[17] = Vector3.left;
            RightArmLessonAnchor = new GameObject("Registered Arm26 lesson anchor").transform;
            RightArmLessonAnchor.SetParent(bones[RShoulder], false);
            RightLegLessonAnchor = new GameObject("Registered Gait10 knee lesson anchor").transform;
            RightLegLessonAnchor.SetParent(bones[RHip], false);
        }
        void AddBone(int index, int parent, string name, Vector3 sourcePosition)
        {
            rest[index] = AnatomyUiMeshes.SourceToBody(sourcePosition);
            var bone = new GameObject(name).transform;
            bone.SetParent(parent < 0 ? Root : bones[parent], false);
            bone.localPosition = rest[index] - (parent < 0 ? Vector3.zero : rest[parent]);
            bones[index] = bone;
        }
        void AddArm(bool right, int shoulder, int elbow, int roll, int wrist)
        {
            float side = right ? 1 : -1;
            string label = right ? "Right " : "Left ";
            AddBone(shoulder, Chest, label + "shoulder", new Vector3(side * .158f, 1.405f, -.025f));
            AddBone(elbow, shoulder, label + "elbow", new Vector3(side * .229f, 1.12f, -.035f));
            AddBone(roll, elbow, label + "forearm turn", new Vector3(side * .229f, 1.12f, -.035f));
            AddBone(wrist, roll, label + "wrist", new Vector3(side * .264f, .87f, .014f));
        }
        void AddLeg(bool right, int hip, int knee, int ankle)
        {
            float side = right ? 1 : -1;
            string label = right ? "Right " : "Left ";
            AddBone(hip, Pelvis, label + "hip", new Vector3(side * .088f, .875f, -.025f));
            AddBone(knee, hip, label + "knee", new Vector3(side * .081f, .445f, -.028f));
            AddBone(ankle, knee, label + "ankle", new Vector3(side * .088f, .103f, -.025f));
        }
        static float Blend(float value, float lower, float upper) => Mathf.Clamp01(Mathf.SmoothStep(0, 1, Mathf.InverseLerp(lower, upper, value)));
        BoneWeight Weight(Vector3 p, MovementBodyRegion region)
        {
            var original = RegionalWeight(p, region);
            var shoulderSmoothed = SmoothShoulderWeight(p, original);
            return SmoothHipWeight(p, shoulderSmoothed);
        }
        // Blend across source region boundaries, not only inside the arm's labelled patch.
        // Nearby collar/axilla skin must follow the shoulder too; otherwise attached triangles form a long membrane.
        BoneWeight SmoothShoulderWeight(Vector3 p, BoneWeight original)
        {
            var source = AnatomyUiMeshes.BodyToSource(p);
            float band = Blend(source.y, 1.10f, 1.22f) * (1 - Blend(source.y, 1.42f, 1.52f));
            if (band <= 0) return original;
            bool right = source.x >= 0;
            var arm = right ? MovementBodyRegion.RightArm : MovementBodyRegion.LeftArm;
            int shoulder = right ? RShoulder : LShoulder;
            Array.Clear(shoulderWeights, 0, shoulderWeights.Length);
            shoulderWeights[original.boneIndex0] += original.weight0;
            shoulderWeights[original.boneIndex1] += original.weight1;
            shoulderWeights[original.boneIndex2] += original.weight2;
            shoulderWeights[original.boneIndex3] += original.weight3;
            float armMass = 0;
            for (int i = 0; i < JointCount; i++) if (BoneRegion(i) == arm) armMass += shoulderWeights[i];
            armMass = Mathf.Clamp01(armMass);
            // A broad smooth lateral field crosses the actual chest/arm and collar/arm surface seams.
            float desired = Mathf.Clamp01(Mathf.Lerp(armMass, Blend(Mathf.Abs(source.x), .085f, .215f), band));
            for (int i = 0; i < JointCount; i++)
                shoulderWeights[i] *= BoneRegion(i) == arm ? (armMass > .000001f ? desired / armMass : 0) :
                    (armMass < .999999f ? (1 - desired) / (1 - armMass) : 0);
            if (armMass <= .000001f) shoulderWeights[shoulder] += desired;
            if (armMass >= .999999f) shoulderWeights[Chest] += 1 - desired;
            int a = -1, b = -1, c = -1, d = -1; float x = 0, y = 0, z = 0, w = 0;
            for (int i = 0; i < JointCount; i++)
            {
                float value = shoulderWeights[i];
                if (value > x) { d = c; w = z; c = b; z = y; b = a; y = x; a = i; x = value; }
                else if (value > y) { d = c; w = z; c = b; z = y; b = i; y = value; }
                else if (value > z) { d = c; w = z; c = i; z = value; }
                else if (value > w) { d = i; w = value; }
            }
            if (a < 0) throw new InvalidOperationException("Empty cross-region shoulder weights.");
            return Four(a, x, b < 0 ? a : b, y, c < 0 ? a : c, z, d < 0 ? a : d, w);
        }
        // Blend across pelvis-lower / pelvic-perineum / thigh boundaries so hip flexion has no seam spike.
        BoneWeight SmoothHipWeight(Vector3 p, BoneWeight original)
        {
            var source = AnatomyUiMeshes.BodyToSource(p);
            float band = Blend(source.y, .49f, .56f) * (1f - Blend(source.y, .91f, .97f));
            if (band <= 0f) return original;
            Array.Clear(shoulderWeights, 0, shoulderWeights.Length);
            shoulderWeights[original.boneIndex0] += original.weight0;
            shoulderWeights[original.boneIndex1] += original.weight1;
            shoulderWeights[original.boneIndex2] += original.weight2;
            shoulderWeights[original.boneIndex3] += original.weight3;
            float rightMass = 0f, leftMass = 0f, otherMass = 0f;
            for (int i = 0; i < JointCount; i++)
            {
                var r = BoneRegion(i);
                if (r == MovementBodyRegion.RightLeg) rightMass += shoulderWeights[i];
                else if (r == MovementBodyRegion.LeftLeg) leftMass += shoulderWeights[i];
                else otherMass += shoulderWeights[i];
            }
            rightMass = Mathf.Clamp01(rightMass);
            leftMass = Mathf.Clamp01(leftMass);
            otherMass = Mathf.Clamp01(otherMass);
            float pelvisBridge = Blend(source.y, .52f, .68f);
            float vy = 1f - Blend(source.y, .58f, .95f);
            float vxRight = Mathf.Lerp(source.x >= 0f ? 1f : 0f, Blend(source.x, -.08f, .09f), pelvisBridge);
            float vxLeft = Mathf.Lerp(source.x < 0f ? 1f : 0f, Blend(-source.x, -.08f, .09f), pelvisBridge);
            float desiredRight = Mathf.Clamp01(Mathf.Lerp(rightMass, vy * vxRight, band));
            float desiredLeft = Mathf.Clamp01(Mathf.Lerp(leftMass, vy * vxLeft, band));
            float totalLeg = desiredRight + desiredLeft;
            if (totalLeg > 1f) { desiredRight /= totalLeg; desiredLeft /= totalLeg; totalLeg = 1f; }
            float desiredOther = Mathf.Clamp01(1f - totalLeg);
            for (int i = 0; i < JointCount; i++)
            {
                var r = BoneRegion(i);
                if (r == MovementBodyRegion.RightLeg)
                    shoulderWeights[i] *= rightMass > .000001f ? desiredRight / rightMass : 0f;
                else if (r == MovementBodyRegion.LeftLeg)
                    shoulderWeights[i] *= leftMass > .000001f ? desiredLeft / leftMass : 0f;
                else
                    shoulderWeights[i] *= otherMass > .000001f ? desiredOther / otherMass : 0f;
            }
            if (rightMass <= .000001f && desiredRight > 0f) shoulderWeights[RHip] += desiredRight;
            if (leftMass <= .000001f && desiredLeft > 0f) shoulderWeights[LHip] += desiredLeft;
            if (otherMass <= .000001f && desiredOther > 0f) shoulderWeights[Pelvis] += desiredOther;
            int a = -1, b = -1, c = -1, d = -1; float x = 0f, y = 0f, z = 0f, w = 0f;
            for (int i = 0; i < JointCount; i++)
            {
                float value = shoulderWeights[i];
                if (value > x) { d = c; w = z; c = b; z = y; b = a; y = x; a = i; x = value; }
                else if (value > y) { d = c; w = z; c = b; z = y; b = i; y = value; }
                else if (value > z) { d = c; w = z; c = i; z = value; }
                else if (value > w) { d = i; w = value; }
            }
            if (a < 0) throw new InvalidOperationException("Empty cross-region hip weights.");
            return Four(a, x, b < 0 ? a : b, y, c < 0 ? a : c, z, d < 0 ? a : d, w);
        }
        BoneWeight RegionalWeight(Vector3 p, MovementBodyRegion region)
        {
            if (region == MovementBodyRegion.RightArm || region == MovementBodyRegion.LeftArm)
            {
                bool right = region == MovementBodyRegion.RightArm;
                int shoulder = right ? RShoulder : LShoulder, elbow = right ? RElbow : LElbow;
                int roll = right ? RRoll : LRoll, wrist = right ? RWrist : LWrist;
                var upper = (rest[elbow] - rest[shoulder]).normalized;
                var lower = (rest[wrist] - rest[elbow]).normalized;
                float start = Blend(Vector3.Dot(p - rest[shoulder], upper), -.025f, .04f);
                float bend = Blend(Vector3.Dot(p - rest[elbow], upper), -.050f, .050f);
                float hand = Blend(Vector3.Dot(p - rest[wrist], lower), -.025f, .025f);
                return Four(Chest, 1 - start, shoulder, start * (1 - bend), roll, start * bend * (1 - hand), wrist, start * bend * hand);
            }
            if (region == MovementBodyRegion.RightLeg || region == MovementBodyRegion.LeftLeg)
            {
                bool right = region == MovementBodyRegion.RightLeg;
                int hip = right ? RHip : LHip, knee = right ? RKnee : LKnee, ankle = right ? RAnkle : LAnkle;
                var thigh = (rest[knee] - rest[hip]).normalized;
                var calf = (rest[ankle] - rest[knee]).normalized;
                float start = Blend(Vector3.Dot(p - rest[hip], thigh), -.03f, .05f);
                float bend = Blend(Vector3.Dot(p - rest[knee], thigh), -.050f, .050f);
                float foot = Blend(Vector3.Dot(p - rest[ankle], calf), -.025f, .025f);
                return Four(Pelvis, 1 - start, hip, start * (1 - bend), knee, start * bend * (1 - foot), ankle, start * bend * foot);
            }
            float spine = Blend(p.y, rest[Spine].y - .035f, rest[Spine].y + .10f);
            float neck = Blend(p.y, rest[Neck].y - .035f, rest[Neck].y + .06f);
            float head = Blend(p.y, rest[Head].y - .045f, rest[Head].y + .03f);
            return Four(Pelvis, 1 - spine, Chest, spine * (1 - neck), Neck, spine * neck * (1 - head), Head, spine * neck * head);
        }
        static BoneWeight Four(int a, float x, int b, float y, int c, float z, int d, float w)
        {
            float sum = x + y + z + w;
            if (!float.IsFinite(sum) || sum <= 0) throw new InvalidOperationException("Invalid body skin influence sum.");
            // Legacy BoneWeight expects strongest influences first, including on reduced-quality devices.
            SortPair(ref a, ref x, ref b, ref y); SortPair(ref c, ref z, ref d, ref w);
            SortPair(ref a, ref x, ref c, ref z); SortPair(ref b, ref y, ref d, ref w);
            SortPair(ref b, ref y, ref c, ref z);
            return new BoneWeight { boneIndex0 = a, weight0 = x / sum, boneIndex1 = b, weight1 = y / sum, boneIndex2 = c, weight2 = z / sum, boneIndex3 = d, weight3 = w / sum };
        }
        static void SortPair(ref int a, ref float x, ref int b, ref float y)
        {
            if (x >= y) return;
            int index = a; a = b; b = index; float weight = x; x = y; y = weight;
        }
        static int Dominant(BoneWeight w)
        {
            int index = w.boneIndex0; float value = w.weight0;
            if (w.weight1 > value) { index = w.boneIndex1; value = w.weight1; }
            if (w.weight2 > value) { index = w.boneIndex2; value = w.weight2; }
            if (w.weight3 > value) index = w.boneIndex3;
            return index;
        }
        void AddProxyPoint(int bone, Vector3 p)
        {
            var local = p - rest[bone];
            if (proxyCounts[bone]++ == 0) proxyBounds[bone] = new Bounds(local, Vector3.zero);
            else proxyBounds[bone].Encapsulate(local);
        }
        void BuildProxies()
        {
            for (int i = 0; i < JointCount; i++)
            {
                var proxy = new GameObject("Hidden region target " + i);
                proxy.transform.SetParent(bones[i], false);
                proxies[i] = proxy.AddComponent<BoxCollider>();
                proxies[i].center = proxyBounds[i].center;
                proxies[i].size = Vector3.Max(proxyBounds[i].size, Vector3.one * .012f);
                proxies[i].enabled = false;
                tags[i] = proxy.AddComponent<WristRowTag>();
            }
        }
        static MovementBodyRegion BoneRegion(int index)
        {
            if (index >= RHip && index <= RAnkle) return MovementBodyRegion.RightLeg;
            if (index >= LHip) return MovementBodyRegion.LeftLeg;
            if (index >= RShoulder && index <= RWrist) return MovementBodyRegion.RightArm;
            if (index >= LShoulder && index <= LWrist) return MovementBodyRegion.LeftArm;
            return index >= Neck ? MovementBodyRegion.Neck : MovementBodyRegion.Torso;
        }
        // WristRow is internal in the existing UI assembly; public exposure would not compile.
        internal void BindRegionTargets(WristRow[] rows)
        {
            if (disposed) return;
            if (rows == null || rows.Length != 7) throw new ArgumentException("Expected seven body-region targets.", nameof(rows));
            for (int i = 0; i < JointCount; i++) tags[i].Row = rows[(int)BoneRegion(i)];
            RefreshRegionProxies();
        }
        void RefreshRegionProxies()
        {
            for (int i = 0; i < JointCount; i++)
                proxies[i].enabled = proxyCounts[i] > 0 && tags[i].Row != null &&
                    (!elbowDetailVisible || BoneRegion(i) != MovementBodyRegion.RightArm) &&
                    (!kneeDetailVisible || BoneRegion(i) != MovementBodyRegion.RightLeg);
        }
        // The viewer can route an armed body hit without relying on the current menu page's row list.
        internal bool TryGetRegionTarget(WristRowTag tag, out MovementBodyRegion region)
        {
            region = MovementBodyRegion.WholeBody;
            if (disposed || tag == null) return false;
            for (int i = 0; i < JointCount; i++)
            {
                if (tags[i] != tag) continue;
                if (!proxies[i].enabled || !proxies[i].gameObject.activeInHierarchy ||
                    (elbowDetailVisible && BoneRegion(i) == MovementBodyRegion.RightArm) ||
                    (kneeDetailVisible && BoneRegion(i) == MovementBodyRegion.RightLeg)) return false;
                region = BoneRegion(i); return true;
            }
            return false;
        }
        public static MovementBodyRegion RegionFromGuideKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return MovementBodyRegion.WholeBody;
            bool Has(string part) => key.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
            if (Has("neck") || Has("head") || Has("face") || Has("jaw")) return MovementBodyRegion.Neck;
            if (Has("torso") || Has("chest") || Has("abdomen") || Has("pelvis") || Has("pelvic")) return MovementBodyRegion.Torso;
            bool arm = Has("arm") || Has("elbow") || Has("wrist") || Has("hand") || Has("palm");
            bool leg = Has("leg") || Has("thigh") || Has("knee") || Has("ankle") || Has("foot");
            if (key.StartsWith("right", StringComparison.OrdinalIgnoreCase)) return arm ? MovementBodyRegion.RightArm : leg ? MovementBodyRegion.RightLeg : MovementBodyRegion.WholeBody;
            if (key.StartsWith("left", StringComparison.OrdinalIgnoreCase)) return arm ? MovementBodyRegion.LeftArm : leg ? MovementBodyRegion.LeftLeg : MovementBodyRegion.WholeBody;
            return MovementBodyRegion.WholeBody;
        }
        public void SelectRegion(MovementBodyRegion region)
        {
            if (disposed) return;
            if ((int)region < 0 || (int)region > 6) throw new ArgumentOutOfRangeException(nameof(region));
            SelectedRegion = region;
            material.SetFloat(SelectedId, region == MovementBodyRegion.WholeBody ? -1 : (int)region);
        }
        public void SetPose(int motionIndex, float degrees)
        {
            if (disposed || !float.IsFinite(degrees)) return;
            if (motionIndex < 0 || motionIndex >= Motions.Length) throw new ArgumentOutOfRangeException(nameof(motionIndex));
            degrees = Mathf.Clamp(degrees, Motions[motionIndex].MinDegrees, Motions[motionIndex].MaxDegrees);
            if (MotionIndex == motionIndex && Mathf.Abs(PoseDegrees - degrees) < .00001f) return;
            if (MotionIndex != motionIndex) for (int i = 0; i < JointCount; i++) bones[i].localRotation = Quaternion.identity;
            bones[MotionJoints[motionIndex]].localRotation = Quaternion.AngleAxis(degrees, axes[motionIndex]);
            MotionIndex = motionIndex; PoseDegrees = degrees;
        }
        /// <summary>Use after GetArm26Registration so both surfaces use the same registered source hinge axis.</summary>
        public void SetArm26Elbow(float angleDegrees) => SetPose(RightElbowMotionIndex, angleDegrees);
        /// <summary>Use after GetKneeRegistration so both surfaces share the registered Gait10 hinge axis and SimmSpline translation.</summary>
        public void SetGaitKnee(float angleDegrees)
        {
            SetPose(RightKneeMotionIndex, angleDegrees);
            UpdateLessonLegAnchors();
        }
        public bool GetMotionJointWorldPose(int motionIndex, out Vector3 pivotWorld, out Vector3 axisWorld, out Vector3 distalWorld)
        {
            pivotWorld = axisWorld = distalWorld = Vector3.zero;
            if (disposed || motionIndex < 0 || motionIndex >= Motions.Length) return false;
            int joint = MotionJoints[motionIndex];
            var bone = bones[joint];
            if (bone == null || bone.parent == null) return false;
            pivotWorld = bone.position;
            axisWorld = bone.parent.TransformDirection(axes[motionIndex]).normalized;
            distalWorld = joint switch
            {
                Neck => bones[Head].position,
                Spine => bones[Neck].position,
                RShoulder => bones[RElbow].position,
                RElbow or RRoll => bones[RWrist].position,
                RWrist => bones[RWrist].TransformPoint(Vector3.down * .06f),
                LShoulder => bones[LElbow].position,
                LElbow or LRoll => bones[LWrist].position,
                LWrist => bones[LWrist].TransformPoint(Vector3.down * .06f),
                RHip => bones[RKnee].position,
                RKnee => bones[RAnkle].position,
                RAnkle => bones[RAnkle].TransformPoint(Vector3.forward * .06f),
                LHip => bones[LKnee].position,
                LKnee => bones[LAnkle].position,
                LAnkle => bones[LAnkle].TransformPoint(Vector3.forward * .06f),
                _ => bone.position + bone.up * .08f,
            };
            return true;
        }
        public bool ElbowDetailVisible => elbowDetailVisible;
        public bool KneeDetailVisible => kneeDetailVisible;
        public bool Arm26WristRegistered => arm26WristRegistered;
        public bool KneeAnkleRegistered => kneeAnkleRegistered;
        /// <summary>Mean of the actual radius/ulna distal 6mm vertex-band centres, in source forearm metres.</summary>
        public Vector3 Arm26DistalForearmPoint => arm26DistalForearmPoint;
        /// <summary>Mean of the actual tibia/fibula distal 6mm vertex-band centres, in source shank metres.</summary>
        public Vector3 KneeDistalShankPoint => kneeDistalShankPoint;
        public Vector3 RegisteredLessonWristWorld => bones[RElbow].TransformPoint(arm26WristOffset);
        public Vector3 RegisteredLessonAnkleWorld => bones[RKnee].TransformPoint(kneeAnkleOffset);
        public Vector3 RestRightWristLocalOffset => rest[RWrist] - rest[RRoll];
        public Vector3 RestRightKneeLocalOffset => rest[RKnee] - rest[RHip];
        public Vector3 RestRightAnkleLocalOffset => rest[RAnkle] - rest[RKnee];
        /// <summary>Event-only opaque cutaway around the right elbow; no whole-body transparency or per-frame topology upload.</summary>
        public void SetElbowDetailVisible(bool visible)
        {
            if (disposed || elbowDetailVisible == visible) return;
            elbowDetailVisible = visible;
            if (visible) kneeDetailVisible = false;
            UpdateLessonWristAnchor();
            UpdateLessonLegAnchors();
            mesh.SetTriangles(elbowDetailVisible ? elbowDetailTriangles : kneeDetailVisible ? kneeDetailTriangles : fullTriangles, 0, false);
            // Coarse skin-region targets must not intercept the smaller visible Arm26 muscle targets.
            RefreshRegionProxies();
        }
        /// <summary>Event-only opaque cutaway around the right knee; preserves hip and foot skin context.</summary>
        public void SetKneeDetailVisible(bool visible)
        {
            if (disposed || kneeDetailVisible == visible) return;
            kneeDetailVisible = visible;
            if (visible) elbowDetailVisible = false;
            UpdateLessonWristAnchor();
            UpdateLessonLegAnchors();
            mesh.SetTriangles(elbowDetailVisible ? elbowDetailTriangles : kneeDetailVisible ? kneeDetailTriangles : fullTriangles, 0, false);
            RefreshRegionProxies();
        }
        public void ResetPose()
        {
            if (disposed) return;
            for (int i = 0; i < JointCount; i++) bones[i].localRotation = Quaternion.identity;
            MotionIndex = -1; PoseDegrees = 0;
            UpdateLessonWristAnchor();
            UpdateLessonLegAnchors();
        }
        /// <summary>Rest registration in Root-local coordinates. Arm26 starts at its humerus/shoulder origin.</summary>
        public Matrix4x4 GetArm26Registration(MovementPathData data)
        {
            Registration(data, out var rotation, out float scale);
            axes[RightElbowMotionIndex] = (rotation * MovementPathData.Vector(data.axis)).normalized;
            if (MotionIndex == RightElbowMotionIndex) bones[RElbow].localRotation = Quaternion.AngleAxis(PoseDegrees, axes[RightElbowMotionIndex]);
            return Matrix4x4.TRS(rest[RShoulder], rotation, Vector3.one * scale);
        }
        /// <summary>Register the skin hand against the ACTUAL unchanged display-bone geometry, not a guessed forearm length.</summary>
        public Matrix4x4 GetArm26Registration(MovementPathData data, MovementBoneSet boneSet)
        {
            var matrix = GetArm26Registration(data);
            if (boneSet?.meshes == null) throw new ArgumentException("Arm26 display bone geometry unavailable.", nameof(boneSet));
            Vector3 radius = default, ulna = default; bool haveRadius = false, haveUlna = false;
            foreach (var bone in boneSet.meshes)
            {
                if (bone.body != "r_ulna_radius_hand") continue;
                if (bone.name == "right_radius") { radius = DistalEndBand(bone); haveRadius = true; }
                if (bone.name == "right_ulna") { ulna = DistalEndBand(bone); haveUlna = true; }
            }
            if (!haveRadius || !haveUlna) throw new InvalidOperationException("Both actual distal forearm bones are required.");
            arm26DistalForearmPoint = (radius + ulna) * .5f;
            arm26WristOffset = matrix.MultiplyVector(arm26DistalForearmPoint);
            arm26WristRegistered = true;
            UpdateLessonWristAnchor();
            return matrix;
        }
        /// <summary>Rest registration in Root-local coordinates for the Gait10dof18musc right-knee lesson.</summary>
        public Matrix4x4 GetKneeRegistration(KneePathData data)
        {
            KneeRegistration(data, out var rotation, out float scale);
            kneeData = data;
            kneeRegistrationRotation = rotation;
            kneeRegistrationScale = scale;
            RightLegLessonAnchor.localPosition = Vector3.zero;
            RightLegLessonAnchor.localRotation = rotation;
            RightLegLessonAnchor.localScale = Vector3.one * scale;
            axes[RightKneeMotionIndex] = (rotation * KneePathData.Vector(data.axis)).normalized;
            if (MotionIndex == RightKneeMotionIndex) bones[RKnee].localRotation = Quaternion.AngleAxis(PoseDegrees, axes[RightKneeMotionIndex]);
            return Matrix4x4.TRS(rest[RHip], rotation, Vector3.one * scale);
        }
        /// <summary>Register the skin foot/ankle against the actual distal 6mm band of the BP3D tibia and fibula.</summary>
        public Matrix4x4 GetKneeRegistration(KneePathData data, MovementBoneSet boneSet)
        {
            var matrix = GetKneeRegistration(data);
            if (boneSet?.meshes == null) throw new ArgumentException("Knee display bone geometry unavailable.", nameof(boneSet));
            Vector3 tibia = default, fibula = default; bool haveTibia = false, haveFibula = false;
            foreach (var bone in boneSet.meshes)
            {
                if (bone.body != "tibia_r") continue;
                if (bone.name == "right_tibia") { tibia = DistalEndBand(bone); haveTibia = true; }
                if (bone.name == "right_fibula") { fibula = DistalEndBand(bone); haveFibula = true; }
            }
            if (!haveTibia || !haveFibula) throw new InvalidOperationException("Both actual distal shank bones are required.");
            kneeDistalShankPoint = (tibia + fibula) * .5f;
            kneeAnkleOffset = matrix.MultiplyVector(kneeDistalShankPoint);
            kneeAnkleRegistered = true;
            UpdateLessonLegAnchors();
            return matrix;
        }
        static Vector3 DistalEndBand(MovementBoneData bone)
        {
            if (bone.vertices == null || bone.vertices.Length < 9 || bone.vertices.Length % 3 != 0)
                throw new InvalidOperationException("Invalid registered forearm bone vertices.");
            float minimum = float.MaxValue, maximum = float.MinValue;
            for (int i = 0; i < bone.vertices.Length; i += 3)
            {
                var p = new Vector3(bone.vertices[i], bone.vertices[i + 1], bone.vertices[i + 2]);
                if (!Finite(p)) throw new InvalidOperationException("Nonfinite source bone landmark.");
                minimum = Mathf.Min(minimum, p.y); maximum = Mathf.Max(maximum, p.y);
            }
            if (maximum - minimum < .1f) throw new InvalidOperationException("Invalid registered distal forearm axis extent.");
            Vector3 sum = Vector3.zero; int count = 0;
            for (int i = 0; i < bone.vertices.Length; i += 3)
                if (bone.vertices[i + 1] <= minimum + .006f)
                { sum += new Vector3(bone.vertices[i], bone.vertices[i + 1], bone.vertices[i + 2]); count++; }
            if (count == 0) throw new InvalidOperationException("No distal bone surface samples.");
            return sum / count;
        }
        void UpdateLessonWristAnchor()
        {
            bones[RWrist].localPosition = elbowDetailVisible && arm26WristRegistered ? arm26WristOffset : rest[RWrist] - rest[RRoll];
        }
        void UpdateLessonLegAnchors()
        {
            if (kneeDetailVisible && kneeAnkleRegistered && kneeData != null)
            {
                float qRad = (MotionIndex == RightKneeMotionIndex ? PoseDegrees : 0f) * Mathf.Deg2Rad;
                bones[RKnee].localPosition = kneeRegistrationRotation * (kneeData.TibiaOrigin(qRad) * kneeRegistrationScale);
                bones[RAnkle].localPosition = kneeAnkleOffset;
            }
            else
            {
                bones[RKnee].localPosition = rest[RKnee] - rest[RHip];
                bones[RAnkle].localPosition = rest[RAnkle] - rest[RKnee];
            }
        }
        /// <summary>Attach the existing lesson to this cached anchor with zero local pose and unit local scale.
        /// Approximate skin/Arm26 registration is a visual adaptation, not measured joint-centre validation.</summary>
        public void RegisterArm26(MovementPathData data)
        {
            if (disposed) return;
            Registration(data, out var rotation, out float scale);
            RightArmLessonAnchor.localPosition = Vector3.zero;
            RightArmLessonAnchor.localRotation = rotation;
            RightArmLessonAnchor.localScale = Vector3.one * scale;
            axes[RightElbowMotionIndex] = (rotation * MovementPathData.Vector(data.axis)).normalized;
            if (MotionIndex == RightElbowMotionIndex) bones[RElbow].localRotation = Quaternion.AngleAxis(PoseDegrees, axes[RightElbowMotionIndex]);
        }
        void Registration(MovementPathData data, out Quaternion rotation, out float scale)
        {
            if (data == null || data.elbowPivot?.Length != 3 || data.axis?.Length != 3)
                throw new ArgumentException("Arm26 elbow frame unavailable.", nameof(data));
            var source = MovementPathData.Vector(data.elbowPivot);
            var sourceAxis = MovementPathData.Vector(data.axis);
            var target = rest[RElbow] - rest[RShoulder];
            if (!Finite(source) || !Finite(sourceAxis) || source.sqrMagnitude < .0001f || sourceAxis.sqrMagnitude < .5f)
                throw new ArgumentException("Invalid Arm26 registration frame.", nameof(data));
            var sourceLong = source.normalized;
            var sourceNormal = Vector3.ProjectOnPlane(sourceAxis, sourceLong).normalized;
            var targetLong = target.normalized;
            var targetNormal = Vector3.ProjectOnPlane(Vector3.left, targetLong).normalized;
            if (sourceNormal.sqrMagnitude < .5f || targetNormal.sqrMagnitude < .5f) throw new InvalidOperationException("Degenerate elbow registration basis.");
            rotation = Quaternion.LookRotation(targetNormal, targetLong) * Quaternion.Inverse(Quaternion.LookRotation(sourceNormal, sourceLong));
            scale = target.magnitude / source.magnitude;
            if (!float.IsFinite(scale) || scale <= 0) throw new InvalidOperationException("Invalid Arm26 registration scale.");
        }
        void KneeRegistration(KneePathData data, out Quaternion rotation, out float scale)
        {
            if (data == null || data.kneePivot?.Length != 3 || data.axis?.Length != 3)
                throw new ArgumentException("Gait10 knee frame unavailable.", nameof(data));
            var source = KneePathData.Vector(data.kneePivot);
            var sourceAxis = KneePathData.Vector(data.axis);
            var target = rest[RKnee] - rest[RHip];
            if (!Finite(source) || !Finite(sourceAxis) || source.sqrMagnitude < .0001f || sourceAxis.sqrMagnitude < .5f)
                throw new ArgumentException("Invalid Gait10 registration frame.", nameof(data));
            var sourceLong = source.normalized;
            var sourceNormal = Vector3.ProjectOnPlane(sourceAxis, sourceLong).normalized;
            var targetLong = target.normalized;
            var targetNormal = Vector3.ProjectOnPlane(Vector3.right, targetLong).normalized;
            if (sourceNormal.sqrMagnitude < .5f || targetNormal.sqrMagnitude < .5f) throw new InvalidOperationException("Degenerate knee registration basis.");
            rotation = Quaternion.LookRotation(targetNormal, targetLong) * Quaternion.Inverse(Quaternion.LookRotation(sourceNormal, sourceLong));
            scale = target.magnitude / source.magnitude;
            if (!float.IsFinite(scale) || scale <= 0) throw new InvalidOperationException("Invalid Gait10 registration scale.");
        }
        public void ApplyStyle(ColorMode mode, float alpha)
        {
            if (disposed || !float.IsFinite(alpha)) return;
            alpha = Mathf.Clamp01(alpha);
            if (styled && style == mode && Mathf.Abs(opacity - alpha) < .001f) return;
            styled = true; style = mode; opacity = alpha;
            bool solid = alpha >= .999f;
            material.SetFloat(AlphaId, alpha); material.SetFloat(SolidId, solid ? 1 : 0); material.SetFloat(ZWriteId, solid ? 1 : 0);
            material.SetFloat(SrcBlendId, solid ? 1 : 5); material.SetFloat(DstBlendId, solid ? 0 : 10);
            material.SetFloat("_Cull", solid ? 2 : 0); material.renderQueue = solid ? 3001 : 3002;
            for (int i = 0; i < paletteColors.Length; i++)
            {
                var b = regionBounds[i].size;
                float density = regionTriangles[i] / Mathf.Max(b.x * b.y * b.z, 1e-6f);
                paletteColors[i] = mode == ColorMode.Vibrant ? AnatomyPalette.Vibrant(i, 3) : mode == ColorMode.Density ? AnatomyPalette.Density(density, 4, 7) : new Color(.74f, .48f, .34f);
            }
            palette.SetPixels(paletteColors); palette.Apply(false);
        }
        static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        static void ValidateWeight(BoneWeight w, int vertex, string phase)
        {
            float sum = w.weight0 + w.weight1 + w.weight2 + w.weight3;
            if (!float.IsFinite(sum) || Mathf.Abs(sum - 1) > .00001f || w.weight0 < 0 || w.weight1 < 0 || w.weight2 < 0 || w.weight3 < 0 ||
                w.weight0 < w.weight1 || w.weight1 < w.weight2 || w.weight2 < w.weight3 ||
                w.boneIndex0 < 0 || w.boneIndex0 >= JointCount || w.boneIndex1 < 0 || w.boneIndex1 >= JointCount ||
                w.boneIndex2 < 0 || w.boneIndex2 >= JointCount || w.boneIndex3 < 0 || w.boneIndex3 >= JointCount)
            {
#if ANATOMY_USB_AUTOMATION
                // Only the first failing vertex is logged: construction stops immediately.
                // Keep the normal UI message and strict guard unchanged; never log debug tokens.
                string failed = "";
                if (!float.IsFinite(sum)) failed += "nonfinite_sum;";
                if (Mathf.Abs(sum - 1) > .00001f) failed += "sum;";
                if (w.weight0 < 0 || w.weight1 < 0 || w.weight2 < 0 || w.weight3 < 0) failed += "negative;";
                if (w.weight0 < w.weight1 || w.weight1 < w.weight2 || w.weight2 < w.weight3) failed += "order;";
                if (w.boneIndex0 < 0 || w.boneIndex0 >= JointCount || w.boneIndex1 < 0 || w.boneIndex1 >= JointCount ||
                    w.boneIndex2 < 0 || w.boneIndex2 >= JointCount || w.boneIndex3 < 0 || w.boneIndex3 >= JointCount) failed += "index;";
                Debug.LogError(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "[AnatomyMovementWeight] phase={0} vertex={1} failed={2} weights=[{3:R},{4:R},{5:R},{6:R}] indices=[{7},{8},{9},{10}] sum={11:R} min={12:R} max={13:R} bone_count={14}",
                    phase, vertex, failed, w.weight0, w.weight1, w.weight2, w.weight3,
                    w.boneIndex0, w.boneIndex1, w.boneIndex2, w.boneIndex3, sum,
                    Mathf.Min(Mathf.Min(w.weight0, w.weight1), Mathf.Min(w.weight2, w.weight3)),
                    Mathf.Max(Mathf.Max(w.weight0, w.weight1), Mathf.Max(w.weight2, w.weight3)), JointCount));
#endif
                throw new InvalidOperationException("Body skin weight or bone index invalid.");
            }
        }
        public void ValidateRig()
        {
            if (disposed) throw new ObjectDisposedException(nameof(AnatomyMovementBodyView));
            if (bones.Length != JointCount || weights.Length != vertices.Length || TriangleCount != 30000)
                throw new InvalidOperationException("Body rig dimensions differ.");
            for (int i = 0; i < JointCount; i++)
                if (bones[i] == null || !Finite(rest[i]) || !Finite(bones[i].localPosition)) throw new InvalidOperationException("Invalid authored body joint.");
            for (int i = 0; i < weights.Length; i++) ValidateWeight(weights[i], i, "cached_rig");
            for (int i = 1; i < 7; i++) if (regionVertexCounts[i] == 0) throw new InvalidOperationException("Missing full-body region coverage.");
            for (int i = 0; i < axes.Length; i++)
                if (!Finite(axes[i]) || Mathf.Abs(axes[i].sqrMagnitude - 1) > .0001f || Motions[i].MinDegrees > 0 || Motions[i].MaxDegrees < 0)
                    throw new InvalidOperationException("Invalid kinematic motion axis or range.");
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            if (Root != null) { Root.gameObject.SetActive(false); UnityEngine.Object.Destroy(Root.gameObject); }
            if (mesh != null) UnityEngine.Object.Destroy(mesh);
            if (material != null) UnityEngine.Object.Destroy(material);
            if (palette != null) UnityEngine.Object.Destroy(palette);
            if (state != null) UnityEngine.Object.Destroy(state);
        }
    }
}
