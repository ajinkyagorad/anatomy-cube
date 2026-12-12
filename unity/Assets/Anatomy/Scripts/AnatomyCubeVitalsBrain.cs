using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// SENSORS: EEG (owner: "there will be already electrodes placed, and you should show how the activity in the brain affects
    /// it"). Nineteen electrodes at the international 10-20 positions, found on the scalp of the atlas's skin. The signals come
    /// from patches of cortex where thousands of pyramidal neurons, lined up side by side, receive synaptic input in step:
    /// their currents add into a dipole pointing out of (or into) the cortex. One patch alone is far too small to see; only
    /// synchronised activity over square centimetres reaches the scalp, smeared by the skull, at tens of microvolts.
    ///
    /// Sources (body space, on the atlas's gyri): visual cortex left and right (alpha, 8-12 Hz, strong with the eyes closed
    /// and blocked when they open), sensorimotor cortex left and right (mu, about 10 Hz at rest, suppressed over the opposite
    /// hemisphere when a hand moves), frontal midline (theta during mental arithmetic, everywhere when drowsy), frontal beta,
    /// temporal background - and two things that are not the brain: the eyes (each a battery, cornea positive: a blink rolls
    /// them up and the frontal electrodes swing by 100 uV and more) and the jaw muscles (EMG: fast noise at the temples).
    /// The scalp potential is the lead field of each source (a softened dipole) summed, against the average reference.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        internal sealed class EegLab : VitalsLab
        {
            public EegLab(AnatomyCubeSection s) : base(s) { }
            public override string Id => "eeg";
            public override string Title => "EEG  -  THE BRAIN'S ELECTRICITY ON THE SCALP";
            public override string LiveHint => "real time: pick a state - eyes closed, move the right hand, mental arithmetic, a blink, clench the jaw, drowsy";
            
            static readonly string[] EName = { "Fp1", "Fp2", "F7", "F3", "Fz", "F4", "F8", "T3", "C3", "Cz", "C4", "T4", "T5", "P3", "Pz", "P4", "T6", "O1", "O2" };
            // Spherical positions: azimuth from the nose toward the LEFT ear, elevation above the nasion-inion plane (degrees).
            static readonly Vector2[] ESph =
            {
                new Vector2(18, -2), new Vector2(-18, -2), new Vector2(54, -2), new Vector2(39, 41), new Vector2(0, 46), new Vector2(-39, 41), new Vector2(-54, -2),
                new Vector2(90, -2), new Vector2(90, 44), new Vector2(0, 90), new Vector2(-90, 44), new Vector2(-90, -2),
                new Vector2(126, -2), new Vector2(141, 41), new Vector2(180, 46), new Vector2(-141, 41), new Vector2(-126, -2), new Vector2(162, -2), new Vector2(-162, -2),
            };
            static readonly int[] Shown = { 0, 1, 3, 8, 10, 11, 17, 18 };   // Fp1 Fp2 F3 C3 C4 T4 O1 O2
            readonly Vector3[] m_E = new Vector3[19], m_EN = new Vector3[19];
            Vector3 m_HeadC;

            // Sources: 0/1 visual L/R, 2/3 sensorimotor L/R, 4 frontal midline, 5/6 frontal L/R, 7/8 temporal L/R, 9 eyes, 10/11 jaw muscles L/R.
            const int NS = 12;
            static readonly string[] SName = { "visual cortex L", "visual cortex R", "motor cortex L", "motor cortex R", "frontal midline", "frontal L", "frontal R", "temporal L", "temporal R", "eyes", "jaw muscle L", "jaw muscle R" };
            readonly Vector3[] m_SP = new Vector3[NS], m_SU = new Vector3[NS];
            readonly float[,] m_L = new float[19, NS];
            readonly float[] m_Amp = new float[NS * 5];       // per source: alpha, mu/beta, theta, background, special (smoothed)
            readonly float[] m_Target = new float[NS * 5];
            readonly float[] m_Phase = new float[NS * 12];
            Material m_FieldMat; Bounds m_Head;
            Mesh m_Cup; int m_CupTris;
            readonly List<TextMeshPro> m_Labels = new List<TextMeshPro>();
            readonly List<LineRenderer> m_Wires = new List<LineRenderer>();
            TextMeshPro m_SrcLabel;
            readonly Vector4[] m_DipPos = new Vector4[12], m_DipMom = new Vector4[12];

            public override void Begin()
            {
                State = "eyes-open";
                // The head: the sphere the 10-20 system is laid on, centred between the ears at the eyes' level.
                var occ = S.StructureBounds("Occipital bone", new Vector3(0f, 1.591f, -0.053f), 0.11f);
                var front = S.StructureBounds("Frontal bone", new Vector3(0f, 1.632f, 0.051f), 0.11f);
                var eyeR = S.Centroid("Posterior segment of eyeball.r", new Vector3(0.0305f, 1.5906f, 0.0616f));
                var eyeL = S.Centroid("Posterior segment of eyeball.l", new Vector3(-0.0305f, 1.5906f, 0.0616f));
                m_HeadC = new Vector3(0f, (eyeR.y + eyeL.y) * 0.5f + 0.012f, (occ.min.z + front.max.z) * 0.5f);
                for (int i = 0; i < 19; i++)
                {
                    float az = ESph[i].x * Mathf.Deg2Rad, el = ESph[i].y * Mathf.Deg2Rad;
                    Vector3 dir = new Vector3(-Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el));
                    if (!S.SkinAlong(m_HeadC, dir, out m_E[i], out m_EN[i], 0.014f)) { m_E[i] = m_HeadC + dir * 0.1f; m_EN[i] = dir; }
                }
                // The sources, on the atlas's own gyri (fallbacks where a name is missing).
                Vector3 Avg(string a, string b, Vector3 f) => (S.Centroid(a, f) + S.Centroid(b, f)) * 0.5f;
                m_SP[0] = Avg("Cuneus.l", "Lateral occipital gyrus (Middle occipital gyrus*).l", new Vector3(-0.025f, 1.62f, -0.085f));
                m_SP[1] = Avg("Cuneus.r", "Lateral occipital gyrus (Middle occipital gyrus*).r", new Vector3(0.025f, 1.62f, -0.085f));
                m_SP[2] = Avg("Precentral gyrus.l", "Postcentral gyrus.l", new Vector3(-0.045f, 1.67f, -0.01f));
                m_SP[3] = Avg("Precentral gyrus.r", "Postcentral gyrus.r", new Vector3(0.045f, 1.67f, -0.01f));
                m_SP[4] = Avg("Superior frontal gyrus.l", "Superior frontal gyrus.r", new Vector3(0f, 1.672f, 0.027f));
                m_SP[5] = S.Centroid("Middle frontal gyrus.l", new Vector3(-0.04f, 1.655f, 0.045f));
                m_SP[6] = S.Centroid("Middle frontal gyrus.r", new Vector3(0.04f, 1.655f, 0.045f));
                m_SP[7] = S.Centroid("Middle temporal gyrus.l", new Vector3(-0.065f, 1.6f, 0.0f));
                m_SP[8] = S.Centroid("Middle temporal gyrus.r", new Vector3(0.065f, 1.6f, 0.0f));
                m_SP[9] = (eyeR + eyeL) * 0.5f;
                m_SP[10] = S.Centroid("Temporalis muscle.l", new Vector3(-0.06f, 1.613f, 0.017f));
                m_SP[11] = S.Centroid("Temporalis muscle.r", new Vector3(0.06f, 1.613f, 0.017f));
                for (int k = 0; k < NS; k++) m_SU[k] = (m_SP[k] - m_HeadC).normalized;   // radial: out of the cortex
                m_SU[9] = Vector3.up;                                                    // the eyes' dipole as it rolls up in a blink
                // Lead field: each source's potential at each electrode, average-referenced, scaled so the nearest electrode reads 1.
                for (int k = 0; k < NS; k++)
                {
                    float mean = 0f;
                    for (int e = 0; e < 19; e++) { m_L[e, k] = Raw(m_E[e], k); mean += m_L[e, k]; }
                    mean /= 19f; float mx = 1e-9f;
                    for (int e = 0; e < 19; e++) { m_L[e, k] -= mean; mx = Mathf.Max(mx, Mathf.Abs(m_L[e, k])); }
                    m_Norm[k] = 1f / mx;
                    for (int e = 0; e < 19; e++) m_L[e, k] /= mx;
                }
                var rnd = new System.Random(11);
                for (int i = 0; i < m_Phase.Length; i++) m_Phase[i] = (float)rnd.NextDouble() * 6.2832f;
                ApplyState(true);

                m_FieldMat = new Material(Shader.Find("Anatomy/CubeVitalsSkin")) { name = "EEG field" };
                m_FieldMat.SetFloat("_Mode", 1f); m_FieldMat.SetFloat("_Alpha", 0.8f);
                m_Head = new Bounds(new Vector3(0f, 1.64f, 0f), new Vector3(0.24f, 0.24f, 0.26f));
                var b = new VitMeshBuilder();
                b.Cylinder(Vector3.zero, Quaternion.identity, 0.0055f, 0.0045f, 0f, 0.0035f, new Color(0.85f, 0.72f, 0.35f, 1f), 14, true, new Color(0.95f, 0.85f, 0.5f, 1f));
                m_Cup = b.Build("EEG cup", out m_CupTris);
                for (int i = 0; i < 19; i++)
                {
                    Props.Add(new VitProp { Name = EName[i], Mesh = m_Cup, Tris = m_CupTris, Pos = m_E[i] + m_EN[i] * 0.0012f, Rot = Quaternion.LookRotation(m_EN[i], Vector3.up) });
                    bool shown = Array.IndexOf(Shown, i) >= 0;
                    m_Labels.Add(MakeLabel(EName[i], shown ? 0.055f : 0.04f));
                    var go = new GameObject("EEG wire " + EName[i]);
                    var lr = go.AddComponent<LineRenderer>(); lr.positionCount = 10; lr.useWorldSpace = true; lr.widthMultiplier = 0.0012f;
                    lr.sharedMaterial = WireMat; lr.startColor = lr.endColor = new Color(0.55f, 0.6f, 0.7f, 0.85f);
                    lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    m_Wires.Add(lr);
                }
                m_SrcLabel = MakeLabel("", 0.08f);
                Controls.Add(new LabControl { Label = () => StateNames[Math.Max(0, Array.IndexOf(States, State))], Click = () => { State = States[(Array.IndexOf(States, State) + 1) % States.Length]; if (!S.VitalsLive) S.SetVitalsLive(true); } });

                Scope.Window = 5.0;
                for (int j = 0; j < Shown.Length; j++)
                {
                    int e = Shown[j];
                    var col = e >= 17 ? new Color(0.55f, 0.8f, 1f) : e == 8 || e == 10 ? new Color(0.6f, 1f, 0.6f) : e <= 1 ? new Color(1f, 0.85f, 0.45f) : e == 11 ? new Color(1f, 0.6f, 0.5f) : new Color(0.85f, 0.85f, 0.9f);
                    Scope.Add(EName[e], col, -60f, 60f, t => Channel(e, t), "uV");
                }
            }

            readonly float[] m_Norm = new float[NS];
            float Raw(Vector3 r, int k) { Vector3 x = r - m_SP[k]; const float soft = 0.035f; float q = x.sqrMagnitude + soft * soft; return Vector3.Dot(m_SU[k], x) / (q * Mathf.Sqrt(q)); }

            static Material s_Wire;
            static Material WireMat => s_Wire != null ? s_Wire : (s_Wire = new Material(Shader.Find("Sprites/Default")) { name = "EEG wire" });

            public override void End()
            {
                foreach (var l in m_Labels) if (l != null) UnityEngine.Object.Destroy(l.gameObject);
                foreach (var l in m_Wires) if (l != null) UnityEngine.Object.Destroy(l.gameObject);
                if (m_SrcLabel != null) UnityEngine.Object.Destroy(m_SrcLabel.gameObject);
                if (m_FieldMat != null) UnityEngine.Object.Destroy(m_FieldMat);
                if (m_Cup != null) UnityEngine.Object.Destroy(m_Cup);
            }

            // ---- the brain's states ----
            string m_Applied;
            void ApplyState(bool snap)
            {
                m_Applied = State;
                Array.Clear(m_Target, 0, m_Target.Length);
                void Set(int k, float alpha, float mu, float theta, float bg, float special = 0f) { m_Target[k * 5] = alpha; m_Target[k * 5 + 1] = mu; m_Target[k * 5 + 2] = theta; m_Target[k * 5 + 3] = bg; m_Target[k * 5 + 4] = special; }
                bool closed = State == "eyes-closed", drowsy = State == "drowsy", math = State == "mental-math", move = State == "move-right-hand";
                float alpha = closed ? 42f : drowsy ? 12f : math ? 3f : 7f;
                Set(0, alpha, 0, drowsy ? 10f : 2f, 6f); Set(1, alpha * 1.1f, 0, drowsy ? 10f : 2f, 6f);
                Set(2, 0, move ? 2f : 11f, drowsy ? 9f : 1.5f, 6f);           // left motor cortex: the right hand
                Set(3, 0, 11f, drowsy ? 9f : 1.5f, 6f);
                Set(4, 0, math ? 6f : 3f, math ? 16f : drowsy ? 14f : 2f, 5f);
                Set(5, 0, math ? 8f : 4f, drowsy ? 8f : 1f, 5f); Set(6, 0, math ? 8f : 4f, drowsy ? 8f : 1f, 5f);
                Set(7, 0, 2f, drowsy ? 8f : 1f, 7f); Set(8, 0, 2f, drowsy ? 8f : 1f, 7f);
                Set(9, 0, 0, 0, 0, closed ? 0f : 1f);                           // the eyes: blinks while open
                float jaw = State == "jaw" ? 1f : 0f; Set(10, 0, 0, 0, 0, jaw); Set(11, 0, 0, 0, 0, jaw);
                if (snap) Array.Copy(m_Target, m_Amp, m_Amp.Length);
            }

            static float Hash(int i) { uint h = (uint)i * 2654435761u; h ^= h >> 13; h *= 1274126177u; return (h ^ (h >> 16)) / 4294967295f; }
            static float Noise(double t, float rate, float seed) => Mathf.PerlinNoise((float)(t * rate % 10000.0), seed) * 2f - 1f;

            /// <summary>Blinks: 0.3 s, every 3-5 s while the eyes are open (each one a fixed random time), or every 1.2 s in BLINK.</summary>
            float Blink(double t)
            {
                bool fast = State == "blink";
                double period = fast ? 1.2 : 4.0;
                long n = (long)Math.Floor(t / period); float s = 0f;
                for (long k = n - 1; k <= n; k++)
                {
                    double at = k * period + (fast ? 0.2 : 0.5 + Hash((int)k) * 2.5);
                    float d = (float)(t - at);
                    s += Mathf.Exp(-d * d / (2f * 0.08f * 0.08f)) * (d > 0f ? 1f : 1f);
                }
                return s;
            }

            /// <summary>One source's activity (uV at the scalp electrode nearest it) at time t.</summary>
            float Source(int k, double t)
            {
                float alpha = m_Amp[k * 5], mu = m_Amp[k * 5 + 1], theta = m_Amp[k * 5 + 2], bg = m_Amp[k * 5 + 3], sp = m_Amp[k * 5 + 4];
                float ft = (float)(t % 1000.0), v = 0f;
                if (k == 9) return sp * 140f * Blink(t) + (State == "drowsy" ? 40f * Mathf.Sin(ft * 2f * Mathf.PI * 0.3f) : 0f);
                if (k >= 10) return sp * 55f * (Noise(t, 90f, k) * 0.6f + Noise(t, 190f, k + 9) * 0.4f) * (0.6f + 0.4f * Mathf.Max(0f, Mathf.Sin(ft * 2f)));
                if (alpha > 0f)
                {
                    float env = 0.65f + 0.35f * Mathf.Sin(ft * 2f * Mathf.PI * 0.35f + m_Phase[k * 12]);
                    v += alpha * env * (0.55f * Mathf.Sin(ft * 2f * Mathf.PI * 9.7f + m_Phase[k * 12 + 1]) + 0.3f * Mathf.Sin(ft * 2f * Mathf.PI * 10.3f + m_Phase[k * 12 + 2]) + 0.15f * Mathf.Sin(ft * 2f * Mathf.PI * 10.9f + m_Phase[k * 12 + 3]));
                }
                if (mu > 0f)
                {
                    float env = 0.6f + 0.4f * Mathf.Sin(ft * 2f * Mathf.PI * 0.5f + m_Phase[k * 12 + 4]);
                    v += mu * env * (0.7f * Mathf.Sin(ft * 2f * Mathf.PI * 10.8f + m_Phase[k * 12 + 5]) + 0.3f * Mathf.Sin(ft * 2f * Mathf.PI * 21.0f + m_Phase[k * 12 + 6]));
                }
                if (theta > 0f) v += theta * (0.6f * Mathf.Sin(ft * 2f * Mathf.PI * 5.8f + m_Phase[k * 12 + 7]) + 0.4f * Mathf.Sin(ft * 2f * Mathf.PI * 6.6f + m_Phase[k * 12 + 8]));
                // Background: roughly 1/f.
                v += bg * (0.55f * Noise(t, 2.2f, k * 1.7f) + 0.3f * Noise(t, 6f, k * 2.3f + 5f) + 0.18f * Noise(t, 17f, k * 3.1f + 9f) + 0.1f * Noise(t, 41f, k * 4.7f + 13f));
                return v;
            }

            /// <summary>RMS of one electrode over the next seconds at the current state (self-test).</summary>
            public float Rms(string electrode, double t0, float seconds = 2f)
            {
                int e = Array.IndexOf(EName, electrode); if (e < 0) return float.NaN;
                double s = 0; int n = (int)(seconds * 256f);
                for (int i = 0; i < n; i++) { float v = Channel(e, t0 + i / 256.0); s += v * v; }
                return Mathf.Sqrt((float)(s / n));
            }
            float Channel(int e, double t)
            {
                float v = 0f;
                for (int k = 0; k < NS; k++) v += m_L[e, k] * Source(k, t);
                return v;
            }

            public override void Tick(float dt, double t)
            {
                if (State != m_Applied) ApplyState(false);
                float a = 1f - Mathf.Exp(-dt / 0.35f);
                for (int i = 0; i < m_Amp.Length; i++) m_Amp[i] = Mathf.Lerp(m_Amp[i], m_Target[i], a);
                // The scalp map: each source's dipole now (moments scaled so its nearest electrode reads its uV).
                float refv = 0f;
                for (int k = 0; k < NS; k++)
                {
                    float s = Source(k, t);
                    m_DipPos[k] = new Vector4(m_SP[k].x, m_SP[k].y, m_SP[k].z, 0);
                    Vector3 m = m_SU[k] * (s * m_Norm[k]);
                    m_DipMom[k] = new Vector4(m.x, m.y, m.z, 0);
                }
                // The average reference, as the CPU computes it for the electrodes.
                for (int e = 0; e < 19; e++) for (int k = 0; k < NS; k++) refv += Raw(m_E[e], k) * m_DipMom[k].magnitude * Mathf.Sign(Vector3.Dot(m_SU[k], m_DipMom[k]));
                Shader.SetGlobalVectorArray("_VitDipPos", m_DipPos); Shader.SetGlobalVectorArray("_VitDipMom", m_DipMom);
                Shader.SetGlobalFloat("_VitDipCount", NS); Shader.SetGlobalFloat("_VitPotScale", 1f); Shader.SetGlobalFloat("_VitPotRef", refv / 19f);
                Shader.SetGlobalFloat("_VitPotRange", 28f); Shader.SetGlobalFloat("_VitPotSoft", 0.035f);
                Scope.RefreshText(tr => $"{tr.Last:+0;-0} uV");
            }

            public override string Subtitle() => Throttled(1, () =>
                State switch
                {
                    "eyes-closed" => "EYES CLOSED: the visual cortex idles in step - a 10 Hz ALPHA rhythm at the back of the head (O1, O2)",
                    "move-right-hand" => "MOVING THE RIGHT HAND: the LEFT motor cortex gets busy and its 10 Hz MU rhythm stops (C3 flattens, C4 keeps it)",
                    "mental-math" => "MENTAL ARITHMETIC: alpha is blocked, a 6 Hz THETA rhythm rises over the frontal midline (F3, Fz)",
                    "blink" => "BLINKING: not the brain - each eye is a battery (cornea +); a blink rolls them up and Fp1 / Fp2 swing by 100 uV",
                    "jaw" => "CLENCHING THE JAW: not the brain - the temporal muscles' electricity (EMG), fast noise at T3 / T4",
                    "drowsy" => "DROWSY: alpha fades, slow THETA spreads, the eyes roll slowly (Fp1, Fp2)",
                    _ => "EYES OPEN, AWAKE: small, fast, mixed activity; alpha mostly blocked, the occasional blink at the front",
                });

            public override string SideText() => Throttled(7, () => Subtitle() + "\n" + StatusText() + "\n<alpha=#BB>Glows: patches of cortex firing in step (red +, blue -). Scalp colours: the field the electrodes sample.");
            public override string StatusText() => Throttled(2, () =>
            {
                float aO = Mathf.Abs(m_Amp[0]) + Mathf.Abs(m_Amp[1]);
                return $"alpha at the back {aO * 0.5f:0} uV   mu over C3 {m_Amp[2 * 5 + 1]:0} / C4 {m_Amp[3 * 5 + 1]:0} uV   theta frontal {m_Amp[4 * 5 + 2]:0} uV   <alpha=#AA>10-20 system, 19 electrodes, average reference";
            });

            static readonly string[] States = { "eyes-open", "eyes-closed", "move-right-hand", "mental-math", "blink", "jaw", "drowsy" };
            static readonly string[] StateNames = { "EYES OPEN", "EYES CLOSED", "MOVE R HAND", "ARITHMETIC", "BLINK", "CLENCH JAW", "DROWSY" };


            public override bool LiveBoxes(out Bounds b2, out Bounds b3, out bool show3) { b2 = new Bounds(m_HeadC + new Vector3(0f, 0.04f, 0f), Vector3.one * 0.22f); b3 = default; show3 = false; return true; }
            public override string[] ReviewPlaces() => new[] { "eyes-closed", "move-right-hand", "blink", "jaw" };
            public override void Place(string name) { State = name; }
            public override Vector3 Focus() => m_HeadC + new Vector3(0f, 0.04f, 0f);
            public override Vector3 CloseView() => new Vector3(-0.28f, 0.14f, 0.32f);
            public override string Report()
            {
                double t = S.VitalsTime;
                return $"state {State} O1 {Channel(17, t):F1} C3 {Channel(8, t):F1} Fp1 {Channel(0, t):F1} T4 {Channel(11, t):F1} amp alpha {m_Amp[0]:F1} mu C3 {m_Amp[11]:F1} head {m_HeadC} Fp1 {m_E[0]} O1 {m_E[17]} Cz {m_E[9]}";
            }

            public override void Draw(Matrix4x4 body2world)
            {
                Tris += S.VitDrawSkin(false, m_Head, m_FieldMat, body2world);
                DrawProps(body2world);
                Glow.Clear();
                double t = S.VitalsTime;
                // Each source: a glow on the cortex sized by its activity now, and its dipole (out of the cortex when positive).
                int top = -1; float topA = 0f;
                for (int k = 0; k < NS; k++)
                {
                    float s = Source(k, t), a = Mathf.Clamp01(Mathf.Abs(s) / 40f);
                    if (k < 9 && a > topA) { topA = a; top = k; }
                    var col = k == 9 ? new Color(1f, 0.85f, 0.4f, a) : k >= 10 ? new Color(1f, 0.45f, 0.35f, a) : s >= 0f ? new Color(1f, 0.4f, 0.3f, 0.25f + 0.75f * a) : new Color(0.3f, 0.55f, 1f, 0.25f + 0.75f * a);
                    Glow.Dot(m_SP[k], col, 0.006f + 0.012f * a);
                    if (k < 10) Glow.Line(m_SP[k], m_SP[k] + m_SU[k] * (s / 60f) * 0.03f, new Color(col.r, col.g, col.b, 0.9f), 0.0018f);
                }
                DrawGlow(body2world);
                var cam = Camera.main; if (cam == null) return;
                Vector3 back = body2world.MultiplyPoint3x4(new Vector3(0f, 1.5f, -0.12f));
                for (int i = 0; i < 19; i++)
                {
                    Vector3 lp = body2world.MultiplyPoint3x4(m_E[i] + m_EN[i] * 0.014f);
                    m_Labels[i].transform.SetPositionAndRotation(lp, Quaternion.LookRotation(lp - cam.transform.position, Vector3.up));
                    var w = m_Wires[i];
                    Vector3 a = body2world.MultiplyPoint3x4(m_E[i] + m_EN[i] * 0.004f), c1 = body2world.MultiplyPoint3x4(m_E[i] + m_EN[i] * 0.02f);
                    for (int k = 0; k < 10; k++)
                    {
                        float u = k / 9f;
                        w.SetPosition(k, (1 - u) * (1 - u) * a + 2 * (1 - u) * u * c1 + u * u * back);
                    }
                }
                if (m_SrcLabel != null && top >= 0)
                {
                    Vector3 sp = body2world.MultiplyPoint3x4(m_HeadC + new Vector3(0.11f, 0.12f, 0.06f));
                    m_SrcLabel.transform.SetPositionAndRotation(sp, Quaternion.LookRotation(sp - cam.transform.position, Vector3.up));
                    m_SrcLabel.text = Throttled(5, () => $"strongest now: <color=#FFC080>{SName[top]}</color>\n<size=70%>glows: cortex patches in step (red +, blue -)\nscalp colours: the field the electrodes sample");
                }
            }
        }
    }
}
