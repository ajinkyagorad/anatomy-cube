using System;

namespace Anatomy
{
    /// <summary>
    /// Educational, one-degree-of-freedom elbow model. SI units throughout; positive
    /// angle is flexion. The caller supplies muscle paths with the shoulder locked.
    /// This uses active force-length, a rigid tendon and constant pennation. It omits
    /// tendon compliance, force-velocity, passive tissue and gravity; it is not the
    /// full OpenSim Hill model and is not a patient-specific biomechanical predictor.
    /// </summary>
    public sealed class AnatomyElbowDynamics
    {
        public const float DefaultResetAngleRad = 1.04719755f; // 60 degrees.
        public const float Arm26MaxAngleRad = 2.26892803f; // Source limit: 130 degrees.
        const double FixedStepSeconds = 0.001;
        const double MaxElapsedSeconds = 0.1; // Discard hitch time rather than jump.
        const float DerivativeStepRad = 0.001f;

        public sealed class MuscleDefinition
        {
            public readonly string Name;
            public readonly float MaxForce, OptimalFiberLength, TendonSlackLength, Pennation;
            public readonly bool Flexor;
            public readonly Func<float, float> LengthAtAngle;

            /// <param name="pennation">Constant pennation angle, in radians.</param>
            /// <param name="lengthAtAngle">Musculotendon path length in metres at elbow radians.</param>
            public MuscleDefinition(string name, float maxForce, float optimalFiberLength,
                float tendonSlackLength, float pennation, bool flexor, Func<float, float> lengthAtAngle)
            {
                if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Muscle name is required.", nameof(name));
                RequirePositive(maxForce, nameof(maxForce));
                RequirePositive(optimalFiberLength, nameof(optimalFiberLength));
                RequireFinite(tendonSlackLength, nameof(tendonSlackLength));
                RequireFinite(pennation, nameof(pennation));
                if (tendonSlackLength < 0) throw new ArgumentOutOfRangeException(nameof(tendonSlackLength));
                if (pennation < 0 || pennation >= Math.PI / 2) throw new ArgumentOutOfRangeException(nameof(pennation));
                Name = name; MaxForce = maxForce; OptimalFiberLength = optimalFiberLength;
                TendonSlackLength = tendonSlackLength; Pennation = pennation; Flexor = flexor;
                LengthAtAngle = lengthAtAngle ?? throw new ArgumentNullException(nameof(lengthAtAngle));
            }
        }

        readonly MuscleDefinition[] muscles;
        readonly double[] pennationCos;
        readonly double inertia, damping, activationTime, deactivationTime, maxVelocity;
        double angle, velocity, accumulator;
        float flexorExcitation, extensorExcitation;

        public float AngleRad => (float)angle;
        public float VelocityRad => (float)velocity;
        public float MinAngleRad { get; }
        public float MaxAngleRad { get; }
        public float Inertia => (float)inertia;
        public float FlexorExcitation => flexorExcitation;
        public float ExtensorExcitation => extensorExcitation;
        // These arrays are owned by the model. Consumers should only read them.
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

        /// <param name="inertia">Forearm/hand inertia about the elbow, in kg m squared.</param>
        /// <param name="damping">Viscous damping, in N m seconds per radian.</param>
        /// <param name="maxVelocityRadPerSecond">Numerical speed guard; not an angle target.</param>
        public AnatomyElbowDynamics(MuscleDefinition[] definitions, float inertia,
            float minAngleRad = 0, float maxAngleRad = Arm26MaxAngleRad, float damping = 0.15f,
            float activationTime = 0.01f, float deactivationTime = 0.04f,
            float maxVelocityRadPerSecond = 6f)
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
            this.inertia = inertia; this.damping = damping;
            this.activationTime = activationTime; this.deactivationTime = deactivationTime;
            maxVelocity = maxVelocityRadPerSecond; MinAngleRad = minAngleRad; MaxAngleRad = maxAngleRad;
            for (int i = 0; i < muscles.Length; i++)
            {
                if (muscles[i] == null) throw new ArgumentException("Null muscle definition.", nameof(definitions));
                pennationCos[i] = Math.Cos(muscles[i].Pennation);
                // Catch invalid callback outputs at the limits and centre immediately.
                PathLength(i, minAngleRad); PathLength(i, maxAngleRad);
                PathLength(i, (float)(((double)minAngleRad + maxAngleRad) / 2));
            }
            Reset();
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

        /// <summary>Clear input, activation, velocity and carried time; clamp a finite reset angle to the joint limits.</summary>
        public void Reset(float angleRad = DefaultResetAngleRad)
        {
            RequireFinite(angleRad, nameof(angleRad));
            angle = Clamp(angleRad, MinAngleRad, MaxAngleRad); velocity = 0; accumulator = 0;
            flexorExcitation = extensorExcitation = 0; DroppedTimeSeconds = 0;
            Array.Clear(Activation, 0, Activation.Length);
            Evaluate();
        }

        /// <summary>
        /// Advance using fixed 1 ms semi-implicit steps. Call only while running;
        /// a paused UI must not call Step. Inputs stay constant through each call.
        /// Equal accepted elapsed time and input history produce the same steps.
        /// At most 100 ms is accepted per call; dropped hitch time is reported.
        /// </summary>
        public void Step(float seconds)
        {
            RequireFinite(seconds, nameof(seconds));
            if (seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            for (int i = 0; i < Activation.Length; i++) RequireExcitation(Activation[i], "Activation");
            double accepted = Math.Min(seconds, MaxElapsedSeconds);
            DroppedTimeSeconds += seconds - accepted; accumulator += accepted;
            // The public float dt can represent 10 ms a fraction of a nanosecond short.
            // Accept a 10 ns rounding margin so an exact nominal frame does not lose a step.
            while (accumulator + 1e-8 >= FixedStepSeconds)
            {
                for (int i = 0; i < muscles.Length; i++)
                {
                    double input = muscles[i].Flexor ? flexorExcitation : extensorExcitation;
                    double tau = input > Activation[i] ? activationTime : deactivationTime;
                    Activation[i] = (float)(input + (Activation[i] - input) * Math.Exp(-FixedStepSeconds / tau));
                }
                Evaluate();
                velocity = Clamp(velocity + NetTorque / inertia * FixedStepSeconds, -maxVelocity, maxVelocity);
                angle += velocity * FixedStepSeconds;
                if (angle <= MinAngleRad) { angle = MinAngleRad; if (velocity < 0) velocity = 0; }
                if (angle >= MaxAngleRad) { angle = MaxAngleRad; if (velocity > 0) velocity = 0; }
                accumulator = Math.Max(0, accumulator - FixedStepSeconds);
            }
            Evaluate(); // Values shown by the UI describe the current angle and velocity.
        }

        void Evaluate()
        {
            double flexForce = 0, extForce = 0, flexTorque = 0, extTorque = 0;
            float q = (float)angle;
            float lo = Math.Max(MinAngleRad, q - DerivativeStepRad);
            float hi = Math.Min(MaxAngleRad, q + DerivativeStepRad);
            for (int i = 0; i < muscles.Length; i++)
            {
                var m = muscles[i]; float length = PathLength(i, q);
                // Virtual work: tau = -F dL/dq. Flexor labels never override this sign.
                double arm = -((double)PathLength(i, hi) - PathLength(i, lo)) / (hi - lo);
                double availableLength = length - m.TendonSlackLength;
                double normalizedFiberLength = availableLength / (pennationCos[i] * m.OptimalFiberLength);
                double offset = (normalizedFiberLength - 1) / 0.45;
                // Gaussian active force-length; a slack path transmits no tendon force.
                double capacity = availableLength > 0 ? Math.Exp(-offset * offset) : 0;
                double force = Activation[i] * m.MaxForce * capacity * pennationCos[i];
                double torque = force * arm;
                Length[i] = length; Force[i] = FiniteFloat(force); MomentArm[i] = FiniteFloat(arm);
                if (m.Flexor) { flexForce += force; flexTorque += torque; }
                else { extForce += force; extTorque += torque; }
            }
            FlexorForce = FiniteFloat(flexForce); ExtensorForce = FiniteFloat(extForce);
            FlexorTorque = FiniteFloat(flexTorque); ExtensorTorque = FiniteFloat(extTorque);
            NetMuscleTorque = FiniteFloat(flexTorque + extTorque);
            NetTorque = FiniteFloat(flexTorque + extTorque - damping * velocity);
        }

        float PathLength(int index, float q)
        {
            float length = muscles[index].LengthAtAngle(q);
            if (!IsFinite(length) || length <= 0)
                throw new InvalidOperationException("Invalid path length for muscle " + muscles[index].Name + ".");
            return length;
        }
        static float FiniteFloat(double value)
        {
            float result = (float)value;
            if (!IsFinite(result)) throw new InvalidOperationException("Muscle dynamics exceeded finite output range.");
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
}
