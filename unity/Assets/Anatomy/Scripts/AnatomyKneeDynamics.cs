using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// Educational, one-degree-of-freedom right-knee flexion model derived from OpenSim
    /// Gait10dof18musc (CC BY 3.0). SI units throughout; positive angle is knee flexion
    /// (qFlex = -knee_angle_r in [0, 115] deg) with pelvis, hip and ankle locked at zero.
    /// Uses Simbody pose-dependent effective inertia I(q) and spline centrifugal/Coriolis
    /// velocity coefficient C(q)*q_dot^2, active Gaussian force-length, a rigid tendon,
    /// constant pennation and branch-safe virtual-work moment arms across
    /// ConditionalPathPoint thresholds. Gravity, passive fiber force, force-velocity
    /// and tendon compliance are omitted in interactive default mode so zero excitation
    /// remains stationary at any selected inspection angle; exported Simbody gravity
    /// torque tau_g(q) remains available for reference and multibody verification.
    /// </summary>
    public sealed class AnatomyKneeDynamics
    {
        public const float DefaultResetAngleRad = 0.78539816f; // 45 degrees flexion.
        public const float Gait10MaxAngleRad = 2.00712864f; // 115 degrees flexion.
        const double FixedStepSeconds = 0.001;
        const double MaxElapsedSeconds = 0.1;
        const float DerivativeStepRad = 0.001f;

        public sealed class MuscleDefinition
        {
            public readonly string Name;
            public readonly float MaxForce, OptimalFiberLength, TendonSlackLength, Pennation, ConditionalThresholdRad;
            public readonly bool Flexor;
            public readonly Func<float, float> LengthAtAngle;

            public MuscleDefinition(string name, float maxForce, float optimalFiberLength,
                float tendonSlackLength, float pennation, bool flexor, Func<float, float> lengthAtAngle,
                float conditionalThresholdRad = -1f)
            {
                if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Muscle name is required.", nameof(name));
                RequirePositive(maxForce, nameof(maxForce));
                RequirePositive(optimalFiberLength, nameof(optimalFiberLength));
                RequireFinite(tendonSlackLength, nameof(tendonSlackLength));
                RequireFinite(pennation, nameof(pennation));
                RequireFinite(conditionalThresholdRad, nameof(conditionalThresholdRad));
                if (tendonSlackLength < 0) throw new ArgumentOutOfRangeException(nameof(tendonSlackLength));
                if (pennation < 0 || pennation >= Math.PI / 2) throw new ArgumentOutOfRangeException(nameof(pennation));
                Name = name; MaxForce = maxForce; OptimalFiberLength = optimalFiberLength;
                TendonSlackLength = tendonSlackLength; Pennation = pennation; Flexor = flexor;
                ConditionalThresholdRad = conditionalThresholdRad;
                LengthAtAngle = lengthAtAngle ?? throw new ArgumentNullException(nameof(lengthAtAngle));
            }
        }

        readonly MuscleDefinition[] muscles;
        readonly double[] pennationCos;
        readonly double baseInertia, damping, activationTime, deactivationTime, maxVelocity;
        readonly Func<float, float> inertiaCurve, coriolisCurve, gravityCurve;
        readonly bool includeGravity;
        double angle, velocity, accumulator, currentInertia, currentCoriolis, currentGravityTorque;
        float flexorExcitation, extensorExcitation;

        public float AngleRad => (float)angle;
        public float VelocityRad => (float)velocity;
        public float MinAngleRad { get; }
        public float MaxAngleRad { get; }
        public float Inertia => (float)currentInertia;
        public float BaseInertia => (float)baseInertia;
        public float CoriolisCoefficient => (float)currentCoriolis;
        public float CoriolisTorque { get; private set; }
        public float ReferenceGravityTorque => (float)currentGravityTorque;
        public bool IncludeGravity => includeGravity;
        public float FlexorExcitation => flexorExcitation;
        public float ExtensorExcitation => extensorExcitation;
        public float[] Activation { get; }
        public float[] Force { get; }
        public float[] Length { get; }
        public float[] MomentArm { get; }
        public float NetMuscleTorque { get; private set; }
        public float NetTorque { get; private set; }
        public float FlexorForce { get; private set; }
        public float ExtensorForce { get; private set; }
        public float FlexorTorque { get; private set; }
        public float ExtensorTorque { get; private set; }
        public double DroppedTimeSeconds { get; private set; }

        public AnatomyKneeDynamics(MuscleDefinition[] definitions, float inertia,
            float minAngleRad = 0, float maxAngleRad = Gait10MaxAngleRad, float damping = 1.5f,
            float activationTime = 0.01f, float deactivationTime = 0.04f,
            float maxVelocityRadPerSecond = 6f, Func<float, float> inertiaAtAngle = null,
            Func<float, float> coriolisAtAngle = null, Func<float, float> gravityTorqueAtAngle = null,
            bool includeGravity = false)
        {
            if (definitions == null || definitions.Length == 0) throw new ArgumentException("At least one muscle is required.", nameof(definitions));
            RequirePositive(inertia, nameof(inertia)); RequireFinite(damping, nameof(damping));
            RequireFinite(minAngleRad, nameof(minAngleRad)); RequireFinite(maxAngleRad, nameof(maxAngleRad));
            RequirePositive(activationTime, nameof(activationTime)); RequirePositive(deactivationTime, nameof(deactivationTime));
            RequirePositive(maxVelocityRadPerSecond, nameof(maxVelocityRadPerSecond));
            if (damping < 0) throw new ArgumentOutOfRangeException(nameof(damping));
            if (maxAngleRad - minAngleRad < 2 * DerivativeStepRad) throw new ArgumentException("Joint range is too small.");
            muscles = (MuscleDefinition[])definitions.Clone(); pennationCos = new double[muscles.Length];
            Activation = new float[muscles.Length]; Force = new float[muscles.Length];
            Length = new float[muscles.Length]; MomentArm = new float[muscles.Length];
            baseInertia = currentInertia = inertia; this.damping = damping;
            this.activationTime = activationTime; this.deactivationTime = deactivationTime;
            maxVelocity = maxVelocityRadPerSecond; MinAngleRad = minAngleRad; MaxAngleRad = maxAngleRad;
            inertiaCurve = inertiaAtAngle; coriolisCurve = coriolisAtAngle; gravityCurve = gravityTorqueAtAngle;
            this.includeGravity = includeGravity;
            for (int i = 0; i < muscles.Length; i++)
            {
                if (muscles[i] == null) throw new ArgumentException("Null muscle definition.", nameof(definitions));
                pennationCos[i] = Math.Cos(muscles[i].Pennation);
                PathLength(i, minAngleRad); PathLength(i, maxAngleRad);
                PathLength(i, (float)(((double)minAngleRad + maxAngleRad) / 2));
            }
            Reset();
        }

        public float EvaluateInstantaneousAcceleration(float angleRad, float velocityRadPerSec, float appliedTorqueNm, bool withGravity = false)
        {
            RequireFinite(angleRad, nameof(angleRad));
            RequireFinite(velocityRadPerSec, nameof(velocityRadPerSec));
            RequireFinite(appliedTorqueNm, nameof(appliedTorqueNm));
            float q = (float)Clamp(angleRad, MinAngleRad, MaxAngleRad);
            double effI = inertiaCurve != null ? inertiaCurve(q) : baseInertia;
            if (!IsFinite((float)effI) || effI <= 0) throw new InvalidOperationException("Invalid effective knee inertia.");
            double cCor = coriolisCurve != null ? coriolisCurve(q) : 0.0;
            double tauG = withGravity && gravityCurve != null ? gravityCurve(q) : 0.0;
            double w = velocityRadPerSec;
            return FiniteFloat((appliedTorqueNm + cCor * w * w + tauG) / effI);
        }

        public void SetGroupExcitation(float flexor, float extensor)
        {
            RequireExcitation(flexor, nameof(flexor)); RequireExcitation(extensor, nameof(extensor));
            flexorExcitation = flexor; extensorExcitation = extensor;
        }
        public void SetFlexorExcitation(float value)
        {
            RequireExcitation(value, nameof(value)); flexorExcitation = value;
        }
        public void SetExtensorExcitation(float value)
        {
            RequireExcitation(value, nameof(value)); extensorExcitation = value;
        }

        public void Reset(float angleRad = DefaultResetAngleRad)
        {
            RequireFinite(angleRad, nameof(angleRad));
            angle = Clamp(angleRad, MinAngleRad, MaxAngleRad); velocity = 0; accumulator = 0;
            flexorExcitation = extensorExcitation = 0; DroppedTimeSeconds = 0;
            Array.Clear(Activation, 0, Activation.Length);
            Evaluate();
        }

        public void Step(float seconds)
        {
            RequireFinite(seconds, nameof(seconds));
            if (seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            for (int i = 0; i < Activation.Length; i++) RequireExcitation(Activation[i], "Activation");
            double accepted = Math.Min(seconds, MaxElapsedSeconds);
            DroppedTimeSeconds += seconds - accepted; accumulator += accepted;
            while (accumulator + 1e-8 >= FixedStepSeconds)
            {
                for (int i = 0; i < muscles.Length; i++)
                {
                    double input = muscles[i].Flexor ? flexorExcitation : extensorExcitation;
                    double tau = input > Activation[i] ? activationTime : deactivationTime;
                    Activation[i] = (float)(input + (Activation[i] - input) * Math.Exp(-FixedStepSeconds / tau));
                }
                Evaluate();
                velocity = Clamp(velocity + NetTorque / currentInertia * FixedStepSeconds, -maxVelocity, maxVelocity);
                angle += velocity * FixedStepSeconds;
                if (angle <= MinAngleRad) { angle = MinAngleRad; if (velocity < 0) velocity = 0; }
                if (angle >= MaxAngleRad) { angle = MaxAngleRad; if (velocity > 0) velocity = 0; }
                accumulator = Math.Max(0, accumulator - FixedStepSeconds);
            }
            Evaluate();
        }

        void Evaluate()
        {
            double flexForce = 0, extForce = 0, flexTorque = 0, extTorque = 0;
            float q = (float)angle;
            if (inertiaCurve != null)
            {
                float evaluatedInertia = inertiaCurve(q);
                if (!IsFinite(evaluatedInertia) || evaluatedInertia <= 0)
                    throw new InvalidOperationException("Invalid effective knee inertia.");
                currentInertia = evaluatedInertia;
            }
            else currentInertia = baseInertia;

            if (coriolisCurve != null)
            {
                float evaluatedCoriolis = coriolisCurve(q);
                if (!IsFinite(evaluatedCoriolis))
                    throw new InvalidOperationException("Invalid knee Coriolis coefficient.");
                currentCoriolis = evaluatedCoriolis;
            }
            else currentCoriolis = 0;

            if (gravityCurve != null)
            {
                float evaluatedGravity = gravityCurve(q);
                if (!IsFinite(evaluatedGravity))
                    throw new InvalidOperationException("Invalid knee gravity torque.");
                currentGravityTorque = evaluatedGravity;
            }
            else currentGravityTorque = 0;

            for (int i = 0; i < muscles.Length; i++)
            {
                var m = muscles[i]; float length = PathLength(i, q);
                float lo = Math.Max(MinAngleRad, q - DerivativeStepRad);
                float hi = Math.Min(MaxAngleRad, q + DerivativeStepRad);
                float tc = m.ConditionalThresholdRad;
                if (tc > MinAngleRad && tc < MaxAngleRad)
                {
                    if (q < tc && hi >= tc)
                    {
                        hi = Math.Max(lo + 1e-5f, tc - 1e-5f);
                        lo = Math.Max(MinAngleRad, hi - 2f * DerivativeStepRad);
                    }
                    else if (q >= tc && lo < tc)
                    {
                        lo = Math.Min(hi - 1e-5f, tc + 1e-5f);
                        hi = Math.Min(MaxAngleRad, lo + 2f * DerivativeStepRad);
                    }
                }
                double arm = -((double)PathLength(i, hi) - PathLength(i, lo)) / (hi - lo);
                double availableLength = length - m.TendonSlackLength;
                double normalizedFiberLength = availableLength / (pennationCos[i] * m.OptimalFiberLength);
                double offset = (normalizedFiberLength - 1) / 0.45;
                double capacity = availableLength > 0 ? Math.Exp(-offset * offset) : 0;
                double force = Activation[i] * m.MaxForce * capacity * pennationCos[i];
                double torque = force * arm;
                Length[i] = length; Force[i] = FiniteFloat(force); MomentArm[i] = FiniteFloat(arm);
                if (m.Flexor) { flexForce += force; flexTorque += torque; }
                else { extForce += force; extTorque += torque; }
            }
            double coriolisTorque = currentCoriolis * velocity * velocity;
            double appliedGravity = includeGravity ? currentGravityTorque : 0.0;
            CoriolisTorque = FiniteFloat(coriolisTorque);
            FlexorForce = FiniteFloat(flexForce); ExtensorForce = FiniteFloat(extForce);
            FlexorTorque = FiniteFloat(flexTorque); ExtensorTorque = FiniteFloat(extTorque);
            NetMuscleTorque = FiniteFloat(flexTorque + extTorque);
            NetTorque = FiniteFloat(flexTorque + extTorque + coriolisTorque + appliedGravity - damping * velocity);
        }

        float PathLength(int index, float q)
        {
            float length = muscles[index].LengthAtAngle(q);
            if (!IsFinite(length) || length <= 0)
                throw new InvalidOperationException("Invalid path length for knee muscle " + muscles[index].Name + ".");
            return length;
        }
        static float FiniteFloat(double value)
        {
            float result = (float)value;
            if (!IsFinite(result)) throw new InvalidOperationException("Knee dynamics exceeded finite output range.");
            return result;
        }
        static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static void RequireFinite(float value, string name)
        {
            if (!IsFinite(value)) throw new ArgumentOutOfRangeException(name, "A finite value is required.");
        }
        static void RequirePositive(float value, string name)
        {
            RequireFinite(value, name); if (value <= 0) throw new ArgumentOutOfRangeException(name);
        }
        static void RequireExcitation(float value, string name)
        {
            RequireFinite(value, name); if (value < 0 || value > 1) throw new ArgumentOutOfRangeException(name, "Expected 0..1.");
        }
    }

    [Serializable]
    public sealed class KneeMuscleData
    {
        public string id, name;
        public bool flexor;
        public float maxForce, optimalFiberLength, tendonSlackLength, pennation;
        public float conditionalThresholdRad, conditionalLengthLeft, conditionalLengthRight, conditionalArmLeft, conditionalArmRight;
        public float[] lengths, momentArms, paths;
    }

    [Serializable]
    public sealed class KneePathData
    {
        public const string ExpectedSourceSha256 = "5131d69cd1fc934ab367bf5984b374acdb8a7d50e043ae21701019bab0f0222e";
        public int version, samples, pathPoints, coordinateSign;
        public string modelName, license, sourceSha256, coordinateName;
        public float maxAngle, defaultResetAngle, inertia, sourceMinAngleRad, sourceMaxAngleRad;
        public float[] hipOffset, kneePivot, ankleOffset, axis, tibiaOrigins, inertiaCurve, coriolisCurve, gravityTorqueCurve;
        public KneeMuscleData[] muscles;

        public static Vector3 Vector(float[] a) => new Vector3(a[0], a[1], a[2]);

        public float Length(int muscle, float q)
        {
            var m = muscles[muscle];
            var a = m.lengths;
            var r = m.momentArms;
            q = Mathf.Clamp(q, 0f, maxAngle);
            float step = maxAngle / (samples - 1);
            float at = Mathf.Clamp(q / step, 0f, samples - 1);
            int i = Mathf.Min(Mathf.FloorToInt(at), samples - 2);
            float q0 = i * step, q1 = (i + 1) * step;
            float tc = m.conditionalThresholdRad;
            float h, t, l0, l1, m0, m1;
            if (tc > 0f && q0 < tc && tc < q1)
            {
                if (q < tc)
                {
                    h = tc - q0;
                    t = h > 1e-7f ? (q - q0) / h : 0f;
                    l0 = a[i]; l1 = m.conditionalLengthLeft;
                    m0 = -r[i] * h; m1 = -m.conditionalArmLeft * h;
                }
                else
                {
                    h = q1 - tc;
                    t = h > 1e-7f ? (q - tc) / h : 0f;
                    l0 = m.conditionalLengthRight; l1 = a[i + 1];
                    m0 = -m.conditionalArmRight * h; m1 = -r[i + 1] * h;
                }
            }
            else
            {
                h = step;
                t = at - i;
                l0 = a[i]; l1 = a[i + 1];
                m0 = -r[i] * h; m1 = -r[i + 1] * h;
            }
            float t2 = t * t, t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * l0 + (t3 - 2f * t2 + t) * m0 + (-2f * t3 + 3f * t2) * l1 + (t3 - t2) * m1;
        }

        public Vector3 TibiaOrigin(float q)
        {
            float at = Mathf.Clamp(q / maxAngle * (samples - 1), 0f, samples - 1);
            int i = Mathf.Min(Mathf.FloorToInt(at), samples - 2);
            float t = at - i;
            int p = i * 3, n = p + 3;
            return new Vector3(
                Mathf.Lerp(tibiaOrigins[p], tibiaOrigins[n], t),
                Mathf.Lerp(tibiaOrigins[p + 1], tibiaOrigins[n + 1], t),
                Mathf.Lerp(tibiaOrigins[p + 2], tibiaOrigins[n + 2], t));
        }

        public float EffectiveInertia(float q)
        {
            if (inertiaCurve == null || inertiaCurve.Length != samples) return inertia;
            float at = Mathf.Clamp(q / maxAngle * (samples - 1), 0f, samples - 1);
            int i = Mathf.Min(Mathf.FloorToInt(at), samples - 2);
            float t = at - i;
            return Mathf.Lerp(inertiaCurve[i], inertiaCurve[i + 1], t);
        }

        public float CoriolisCoefficient(float q)
        {
            if (coriolisCurve == null || coriolisCurve.Length != samples) return 0f;
            float at = Mathf.Clamp(q / maxAngle * (samples - 1), 0f, samples - 1);
            int i = Mathf.Min(Mathf.FloorToInt(at), samples - 2);
            float t = at - i;
            return Mathf.Lerp(coriolisCurve[i], coriolisCurve[i + 1], t);
        }

        public float GravityTorque(float q)
        {
            if (gravityTorqueCurve == null || gravityTorqueCurve.Length != samples) return 0f;
            float at = Mathf.Clamp(q / maxAngle * (samples - 1), 0f, samples - 1);
            int i = Mathf.Min(Mathf.FloorToInt(at), samples - 2);
            float t = at - i;
            return Mathf.Lerp(gravityTorqueCurve[i], gravityTorqueCurve[i + 1], t);
        }

        public void Path(int muscle, float q, Vector3[] output)
        {
            float at = Mathf.Clamp(q / maxAngle * (samples - 1), 0f, samples - 1);
            int i = Mathf.Min(Mathf.FloorToInt(at), samples - 2);
            float t = at - i;
            var a = muscles[muscle].paths;
            for (int j = 0; j < pathPoints; j++)
            {
                int p = (i * pathPoints + j) * 3, n = p + pathPoints * 3;
                output[j] = new Vector3(
                    Mathf.Lerp(a[p], a[n], t),
                    Mathf.Lerp(a[p + 1], a[n + 1], t),
                    Mathf.Lerp(a[p + 2], a[n + 2], t));
            }
        }

        public void Validate()
        {
            if (version != 1 || samples != 261 || pathPoints != 32 || muscles?.Length != 5 || license != "CC-BY-3.0" ||
                sourceSha256 != ExpectedSourceSha256 || coordinateName != "knee_angle_r" || coordinateSign != -1 ||
                hipOffset?.Length != 3 || kneePivot?.Length != 3 || ankleOffset?.Length != 3 || axis?.Length != 3 ||
                tibiaOrigins?.Length != samples * 3 || inertiaCurve?.Length != samples ||
                coriolisCurve?.Length != samples || gravityTorqueCurve?.Length != samples ||
                inertia <= 0f || maxAngle < 2.00f || maxAngle > 2.02f)
                throw new InvalidOperationException("Unsupported knee movement model.");
            for (int i = 0; i < tibiaOrigins.Length; i++)
                if (!float.IsFinite(tibiaOrigins[i])) throw new InvalidOperationException("Nonfinite knee spline translation.");
            for (int i = 0; i < inertiaCurve.Length; i++)
                if (!float.IsFinite(inertiaCurve[i]) || inertiaCurve[i] <= 0f) throw new InvalidOperationException("Invalid knee effective inertia sample.");
            for (int i = 0; i < coriolisCurve.Length; i++)
                if (!float.IsFinite(coriolisCurve[i])) throw new InvalidOperationException("Nonfinite knee Coriolis coefficient sample.");
            for (int i = 0; i < gravityTorqueCurve.Length; i++)
                if (!float.IsFinite(gravityTorqueCurve[i])) throw new InvalidOperationException("Nonfinite knee gravity torque sample.");
            foreach (var m in muscles)
            {
                if (m.lengths?.Length != samples || m.paths?.Length != samples * pathPoints * 3 || m.momentArms?.Length != samples)
                    throw new InvalidOperationException("Knee path dimensions differ.");
                foreach (float v in m.paths) if (!float.IsFinite(v)) throw new InvalidOperationException("Nonfinite knee path.");
                foreach (float v in m.lengths) if (!float.IsFinite(v) || v <= 0f) throw new InvalidOperationException("Invalid knee muscle length.");
                for (int s = 0; s < samples; s++)
                {
                    float arm = m.momentArms[s];
                    if (!float.IsFinite(arm) || (m.flexor ? arm <= 0f : arm >= 0f))
                        throw new InvalidOperationException("Invalid knee moment-arm sign for " + m.id);
                }
            }
        }
    }

    /// <summary>
    /// BodyParts3D right lower-limb bones (right hip bone, femur, tibia, fibula) and
    /// five schematic muscle bellies driven by Gait10dof18musc custom-joint paths.
    /// </summary>
    public sealed class AnatomyKneeView : IDisposable
    {
        public readonly Transform Root;
        public readonly Bounds ReferenceBounds;
        public float ReferenceExtent => Mathf.Max(ReferenceBounds.size.x, Mathf.Max(ReferenceBounds.size.y, ReferenceBounds.size.z));
        readonly KneePathData data;
        readonly AnatomyKneeDynamics dynamics;
        readonly Transform shank;
        readonly Mesh[] muscles = new Mesh[5];
        readonly Material[] muscleMaterials = new Material[5];
        readonly Texture2D[] colors = new Texture2D[5];
        readonly MeshRenderer[] muscleRenderers = new MeshRenderer[5];
        readonly BoxCollider[] colliders = new BoxCollider[5];
        readonly LineRenderer[] paths = new LineRenderer[5];
        readonly Vector3[][] centers = new Vector3[5][], vertices = new Vector3[5][], normals = new Vector3[5][];
        readonly MeshRenderer[] bones;
        readonly List<Mesh> ownedMeshes = new List<Mesh>();
        readonly List<Material> ownedMaterials = new List<Material>();
        ColorMode style = (ColorMode)(-1);
        float opacity = -1f, lastAngle = -100f;
        readonly float[] lastActivation = new float[5];
        bool showBones = true, showMuscles = true, showPaths;
        int selected = 0;
        const int Sides = 10;
        readonly int boneTriangles;
        public int TriangleCount { get; private set; }
        public int VisibleTriangles =>
            (showBones ? boneTriangles : 0) +
            (showMuscles ? 5 * ((data.pathPoints - 1) * Sides * 2 + Sides * 2) : 0) +
            (showPaths ? 5 * (data.pathPoints - 1) * 2 : 0);
        public int VisibleRenderers => (showBones ? 4 : 0) + (showMuscles ? 5 : 0) + (showPaths ? 5 : 0);

        public AnatomyKneeView(Transform parent, KneePathData model, MovementBoneSet boneSet, AnatomyKneeDynamics solver)
        {
            data = model; dynamics = solver;
            Root = new GameObject("Movement - right knee").transform;
            Root.SetParent(parent, false);
            Root.gameObject.AddComponent<AnatomyMovementTarget>();
            Root.gameObject.SetActive(false);
            shank = new GameObject("Knee pivot").transform;
            shank.SetParent(Root, false);
            shank.localPosition = data.TibiaOrigin(solver.AngleRad);
            bones = new MeshRenderer[boneSet.meshes.Length];
            Bounds bounds = new Bounds(new Vector3(0f, -.4f, 0f), Vector3.zero);
            for (int i = 0; i < boneSet.meshes.Length; i++)
            {
                var b = boneSet.meshes[i];
                var mesh = new Mesh { name = b.name, indexFormat = IndexFormat.UInt32 };
                ownedMeshes.Add(mesh);
                var v = new Vector3[b.vertices.Length / 3];
                for (int j = 0; j < v.Length; j++) v[j] = new Vector3(b.vertices[j * 3], b.vertices[j * 3 + 1], b.vertices[j * 3 + 2]);
                var vertexColors = new Color[v.Length];
                var ids = new Vector2[v.Length];
                for (int j = 0; j < v.Length; j++) { vertexColors[j] = new Color(.88f, .83f, .69f, 1f); ids[j] = new Vector2(0f, 1f); }
                mesh.vertices = v; mesh.colors = vertexColors; mesh.uv2 = ids; mesh.triangles = b.indices;
                mesh.RecalculateNormals(); mesh.RecalculateBounds();
                var bone = new GameObject(b.name);
                bone.transform.SetParent(b.body == "tibia_r" ? shank : Root, false);
                bone.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mat = Material();
                bones[i] = bone.AddComponent<MeshRenderer>();
                bones[i].sharedMaterial = mat;
                Configure(bones[i]);
                foreach (var p in v) bounds.Encapsulate(b.body == "tibia_r" ? p + shank.localPosition : p);
                int tris = b.indices.Length / 3;
                boneTriangles += tris;
                TriangleCount += tris;
            }
            for (int i = 0; i < 5; i++)
            {
                centers[i] = new Vector3[data.pathPoints];
                vertices[i] = new Vector3[data.pathPoints * Sides + 2];
                normals[i] = new Vector3[vertices[i].Length];
                var mesh = new Mesh { name = data.muscles[i].name };
                mesh.MarkDynamic();
                muscles[i] = mesh;
                ownedMeshes.Add(mesh);
                var uv = new Vector2[vertices[i].Length];
                for (int j = 0; j < uv.Length; j++) uv[j] = new Vector2(0f, 1f);
                mesh.vertices = vertices[i];
                mesh.uv2 = uv;
                var triangles = new List<int>();
                for (int ring = 0; ring < data.pathPoints - 1; ring++)
                    for (int k = 0; k < Sides; k++)
                    {
                        int a = ring * Sides + k, b = ring * Sides + (k + 1) % Sides, c = a + Sides, d = b + Sides;
                        triangles.AddRange(new[] { a, b, c, b, d, c });
                    }
                int start = vertices[i].Length - 2, end = start + 1;
                for (int k = 0; k < Sides; k++)
                {
                    triangles.AddRange(new[] { start, (k + 1) % Sides, k });
                    int a = (data.pathPoints - 1) * Sides;
                    triangles.AddRange(new[] { end, a + k, a + (k + 1) % Sides });
                }
                mesh.triangles = triangles.ToArray();
                TriangleCount += triangles.Count / 3;
                var go = new GameObject(data.muscles[i].name);
                go.transform.SetParent(Root, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mat = Material();
                muscleMaterials[i] = mat;
                var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                colors[i] = tex;
                mat.SetTexture("_PaletteTex", tex);
                mat.SetFloat("_UsePalette", 1f);
                muscleRenderers[i] = go.AddComponent<MeshRenderer>();
                muscleRenderers[i].sharedMaterial = mat;
                Configure(muscleRenderers[i]);
                colliders[i] = go.AddComponent<BoxCollider>();
                colliders[i].enabled = false;
                var pathGo = new GameObject("Force path " + data.muscles[i].name);
                pathGo.transform.SetParent(Root, false);
                var line = pathGo.AddComponent<LineRenderer>();
                paths[i] = line;
                line.useWorldSpace = false;
                line.positionCount = data.pathPoints;
                line.widthMultiplier = .0016f;
                line.numCapVertices = 0;
                line.sharedMaterial = Material();
                line.startColor = line.endColor = new Color(.97f, .72f, .23f);
                Configure(line);
                for (int pose = 0; pose < data.samples; pose++)
                    for (int j = 0; j < data.pathPoints; j++)
                    {
                        int p = (pose * data.pathPoints + j) * 3;
                        bounds.Encapsulate(new Vector3(data.muscles[i].paths[p], data.muscles[i].paths[p + 1], data.muscles[i].paths[p + 2]));
                    }
            }
            ReferenceBounds = bounds;
            Refresh(true);
            Visibility(true, true, false);
        }

        public Transform DistalPivot => shank;

        Material Material()
        {
            var m = AnatomyStylePreview.Material(ColorMode.Solid);
            ownedMaterials.Add(m);
            m.SetFloat("_Cull", 0f);
            m.SetFloat("_UsePalette", 0f);
            return m;
        }

        static void Configure(Renderer renderer)
        {
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        public void ApplyStyle(ColorMode mode, float alpha)
        {
            if (style == mode && Mathf.Abs(opacity - alpha) < .001f) return;
            style = mode; opacity = alpha; bool solid = alpha >= .999f;
            foreach (var m in ownedMaterials)
            {
                m.SetFloat("_Alpha", alpha);
                m.SetFloat("_Solid", solid ? 1f : 0f);
                m.SetFloat("_ZWrite", solid ? 1f : 0f);
                m.SetFloat("_SrcBlend", solid ? 1f : 5f);
                m.SetFloat("_DstBlend", solid ? 0f : 10f);
                m.SetFloat("_RimStrength", mode == ColorMode.Anatomical ? .35f : .18f);
                m.renderQueue = solid ? 3001 : 3002;
            }
            Refresh(true);
        }

        public void Select(int index) { selected = Mathf.Clamp(index, 0, 4); Refresh(true); }

        public void Visibility(bool bone, bool muscle, bool path)
        {
            showBones = bone; showMuscles = muscle; showPaths = path;
            foreach (var r in bones) r.enabled = bone;
            for (int i = 0; i < 5; i++)
            {
                muscleRenderers[i].enabled = muscle;
                colliders[i].enabled = muscle && colliders[i].GetComponent<WristRowTag>() != null;
                paths[i].enabled = path;
            }
        }

        internal int MuscleTargetIndex(WristRowTag tag)
        {
            if (tag == null || !Root.gameObject.activeInHierarchy) return -1;
            for (int i = 0; i < colliders.Length; i++)
                if (colliders[i].enabled && tag.gameObject == colliders[i].gameObject) return i;
            return -1;
        }

        internal void BindTargets(WristRow[] rows)
        {
            for (int i = 0; i < 5 && i < rows.Length; i++)
            {
                var tag = colliders[i].GetComponent<WristRowTag>() ?? colliders[i].gameObject.AddComponent<WristRowTag>();
                tag.Row = rows[i];
                colliders[i].enabled = showMuscles;
            }
        }

        public void Refresh(bool force)
        {
            float q = dynamics.AngleRad;
            bool moved = force || Mathf.Abs(q - lastAngle) > .00005f;
            if (moved)
            {
                lastAngle = q;
                shank.localPosition = data.TibiaOrigin(q);
                shank.localRotation = Quaternion.AngleAxis(q * Mathf.Rad2Deg, KneePathData.Vector(data.axis));
            }
            for (int i = 0; i < 5; i++)
            {
                if (moved)
                {
                    var center = centers[i];
                    data.Path(i, q, center);
                    for (int j = 0; j < data.pathPoints; j++)
                    {
                        float t = j / (float)(data.pathPoints - 1);
                        var tangent = (center[Mathf.Min(j + 1, data.pathPoints - 1)] - center[Mathf.Max(j - 1, 0)]).normalized;
                        var radial = Vector3.Cross(tangent, Vector3.forward);
                        if (radial.sqrMagnitude < .01f) radial = Vector3.Cross(tangent, Vector3.right);
                        radial.Normalize();
                        var other = Vector3.Cross(tangent, radial).normalized;
                        float ratio = Mathf.Clamp(Mathf.Sqrt(data.muscles[i].lengths[100] / dynamics.Length[i]), .8f, 1.3f);
                        float radius = .0018f + Mathf.Pow(Mathf.Sin(Mathf.PI * t), 2f) * (.0095f + (i == 4 ? .0035f : 0f)) * ratio;
                        float separation = (i % 3 - 1) * .009f * Mathf.Sin(Mathf.PI * t);
                        for (int k = 0; k < Sides; k++)
                        {
                            float angle = k * Mathf.PI * 2f / Sides;
                            var n = radial * Mathf.Cos(angle) + other * Mathf.Sin(angle);
                            int v = j * Sides + k;
                            vertices[i][v] = center[j] + Vector3.forward * separation + n * radius;
                            normals[i][v] = n;
                        }
                    }
                    int a = vertices[i].Length - 2;
                    vertices[i][a] = center[0];
                    vertices[i][a + 1] = center[data.pathPoints - 1];
                    normals[i][a] = (center[0] - center[1]).normalized;
                    normals[i][a + 1] = (center[data.pathPoints - 1] - center[data.pathPoints - 2]).normalized;
                    muscles[i].vertices = vertices[i];
                    muscles[i].normals = normals[i];
                    muscles[i].RecalculateBounds();
                    var b = muscles[i].bounds;
                    colliders[i].center = b.center;
                    colliders[i].size = b.size + Vector3.one * .004f;
                    paths[i].SetPositions(center);
                }
                if (force || moved || Mathf.Abs(lastActivation[i] - dynamics.Activation[i]) > .015f)
                {
                    lastActivation[i] = dynamics.Activation[i];
                    var size = muscles[i].bounds.size;
                    float neutralLen = data.muscles[i].lengths[0];
                    float deltaLen = dynamics.Length[i] - neutralLen;
                    float shortenCue = Mathf.Clamp(-deltaLen / .035f, -1f, 1f);
                    Color passiveAnatomy = shortenCue >= 0f
                        ? Color.Lerp(new Color(.52f, .18f, .16f), new Color(.74f, .24f, .14f), shortenCue)
                        : Color.Lerp(new Color(.52f, .18f, .16f), new Color(.22f, .38f, .64f), -shortenCue);
                    Color baseColor = style == ColorMode.Vibrant ? AnatomyPalette.Vibrant(i, 3) :
                        style == ColorMode.Density ? AnatomyPalette.Density(640f / Mathf.Max(size.x * size.y * size.z, 1e-9f), 5, 8) :
                        passiveAnatomy;
                    float act = Mathf.Clamp01(dynamics.Activation[i]);
                    Color tint = Color.Lerp(baseColor, new Color(1f, .52f, .12f), Mathf.Sqrt(act));
                    colors[i].SetPixel(0, 0, tint);
                    colors[i].Apply(false);
                    Color pathColor = act > .02f
                        ? Color.Lerp(new Color(.97f, .72f, .23f), new Color(1f, .32f, .12f), Mathf.Sqrt(act))
                        : (shortenCue >= 0f
                            ? Color.Lerp(new Color(.97f, .72f, .23f), new Color(1f, .52f, .18f), shortenCue)
                            : Color.Lerp(new Color(.97f, .72f, .23f), new Color(.36f, .78f, .98f), -shortenCue));
                    paths[i].startColor = paths[i].endColor = pathColor;
                    muscleMaterials[i].SetFloat("_SelectedId", i == selected ? 0f : -1f);
                }
            }
        }

        public void Dispose()
        {
            if (Root != null) { Root.gameObject.SetActive(false); UnityEngine.Object.Destroy(Root.gameObject); }
            foreach (var mesh in ownedMeshes) if (mesh != null) UnityEngine.Object.Destroy(mesh);
            foreach (var material in ownedMaterials) if (material != null) UnityEngine.Object.Destroy(material);
            foreach (var tex in colors) if (tex != null) UnityEngine.Object.Destroy(tex);
        }
    }
}
