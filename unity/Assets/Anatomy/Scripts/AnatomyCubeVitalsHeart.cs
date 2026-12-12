using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// SENSORS: ECG and PPG, both driven by one heart.
    ///
    /// ECG (owner: "for ECG there will be electrodes you would show"). The heart's electrical activity at any instant is,
    /// seen from a distance, one current DIPOLE - an arrow from the cells still resting toward the cells already excited.
    /// It is built here from the conduction sequence the narration lights: the SA node fires, the atria depolarise (a
    /// small arrow down and to the left: P), the AV node holds the signal (no arrow: the flat PR segment), the septum
    /// depolarises left to right (q), the ventricle walls from inside out (the big arrow down-left: R), the last basal parts
    /// (up and back: S), every cell depolarised (no arrow: ST), and the ventricles repolarise (T). Each electrode on the skin
    /// sits in that dipole's field; a LEAD is the voltage between two electrodes (or one and the average of the limbs): the
    /// arrow's shadow on the line joining them. The arms and the leg act as wires - a wrist electrode reads what the
    /// shoulder reads. A softened dipole kernel stands in for the torso's bounded volume.
    ///
    /// PPG (owner: "take a finger ... put it on the finger and zoom it and show the finger details and how ... this affects
    /// the signal"). The same beat sends a pressure pulse down the arteries (about a quarter of a second to the fingertip);
    /// it swells the fingertip's arteries by a few percent. A clip shines red (660 nm) and infrared (940 nm) light through
    /// the fingertip to a photodiode; blood absorbs, so each pulse dims the light a little (the AC part, 1-2 %) on top of the
    /// large steady absorption by skin, bone and venous blood (DC). Oxygen-rich blood absorbs less red than oxygen-poor
    /// blood: the ratio of the red and infrared pulses gives SpO2.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        /// <summary>One heartbeat's electrical and mechanical timeline (seconds from the SA node firing).</summary>
        internal sealed class HeartModel
        {
            public float Rate = 72f;
            public float RR => 60f / Rate;
            float QtScale => Mathf.Sqrt(RR / 0.8333f);
            // Dipole components in the anatomical frame (x to the body's LEFT, y DOWN, z FORWARD), mV-ish.
            struct Wave { public float T, S1, S2, A; public Vector3 U; }
            static readonly Wave[] s_Waves =
            {
                new Wave { T = 0.065f, S1 = 0.022f, S2 = 0.022f, A = 0.20f, U = new Vector3(0.55f, 0.75f, 0.35f) },   // P: atria
                new Wave { T = 0.192f, S1 = 0.006f, S2 = 0.006f, A = 0.16f, U = new Vector3(-0.50f, 0.15f, 0.85f) },  // q: septum, left to right
                new Wave { T = 0.215f, S1 = 0.010f, S2 = 0.009f, A = 1.55f, U = new Vector3(0.58f, 0.76f, -0.22f) },  // R: the ventricle walls
                new Wave { T = 0.238f, S1 = 0.008f, S2 = 0.008f, A = 0.38f, U = new Vector3(-0.35f, -0.60f, -0.70f) },// S: the base, last
                new Wave { T = 0.445f, S1 = 0.052f, S2 = 0.036f, A = 0.42f, U = new Vector3(0.65f, 0.60f, 0.25f) },   // T: repolarisation
            };
            public const float RPeak = 0.215f;

            /// <summary>The dipole in BODY space (x right, y up, z front) at t seconds into the beat.</summary>
            public Vector3 Dipole(float t)
            {
                Vector3 d = Vector3.zero;
                for (int i = 0; i < s_Waves.Length; i++)
                {
                    var w = s_Waves[i];
                    float c = i == 4 ? 0.215f + (w.T - 0.215f) * QtScale : w.T;   // the T wave moves with the rate (QT)
                    float s = (t < c ? w.S1 : w.S2) * (i == 4 ? QtScale : 1f);
                    float g = Mathf.Exp(-0.5f * (t - c) * (t - c) / (s * s));
                    Vector3 u = w.U.normalized;
                    d += new Vector3(-u.x, -u.y, u.z) * (w.A * g);
                }
                return d;
            }

            /// <summary>The dipole at a time of the running clock (beats repeat every RR).</summary>
            public Vector3 DipoleAt(double t) { float tb = (float)(t - Math.Floor(t / RR) * RR); return Dipole(tb); }

            public static string Stage(float t)
            {
                if (t < 0.02f) return "SA node fires";
                if (t < 0.11f) return "P: the atria depolarise";
                if (t < 0.175f) return "PR: the AV node holds the signal";
                if (t < 0.2f) return "q: the septum, left to right";
                if (t < 0.228f) return "R: the ventricle walls";
                if (t < 0.26f) return "S: the base of the ventricles";
                if (t < 0.36f) return "ST: all excited, the ventricles squeeze";
                if (t < 0.52f) return "T: the ventricles recover";
                return "diastole: the heart refills";
            }
        }

        // ================================================================================================
        // ECG
        // ================================================================================================

        internal sealed class EcgLab : VitalsLab
        {
            public EcgLab(AnatomyCubeSection s) : base(s) { }
            public override string Id => "ecg";
            public override string Title => "ECG  -  THE HEART'S ELECTRICITY";
            public override float Cycle => Heart.RR;
            public override string LiveHint => "real speed: pick a lead (SHOW LEAD) to see the heart's arrow cast its shadow on that lead's line";
                        public readonly HeartModel Heart = new HeartModel();
            public int Artefact;   // 0 none, 1 muscle tremor, 2 mains hum, 3 breathing wander, 4 arms swapped
            static readonly string[] ArtefactNames = { "NO ARTEFACT", "MUSCLE TREMOR", "MAINS HUM", "BASELINE WANDER", "RA / LA SWAPPED" };
            public int ShowLead = 1;
            static readonly string[] LeadNames = { "I", "II", "III", "aVR", "aVL", "aVF", "V1", "V2", "V3", "V4", "V5", "V6" };
            public bool FieldOn = true;

            // Electrodes (body space): 0 RA 1 LA 2 LL 3 RL 4..9 V1..V6.
            static readonly string[] EName = { "RA", "LA", "LL", "RL", "V1", "V2", "V3", "V4", "V5", "V6" };
            readonly Vector3[] m_E = new Vector3[10], m_EN = new Vector3[10];
            Vector3 m_RootRA, m_RootLA, m_RootLL, m_Heart;
            float m_K = 1f;
            Material m_FieldMat; Bounds m_Torso;
            readonly List<LineRenderer> m_Cables = new List<LineRenderer>();
            readonly List<TextMeshPro> m_Labels = new List<TextMeshPro>();
            Mesh m_Electrode; int m_ElectrodeTris;
            TextMeshPro m_StageLabel;

            public override void Begin()
            {
                // The heart's electrical centre: between the four chambers.
                m_Heart = (S.Centroid("Right atrium", new Vector3(0.017f, 1.297f, 0.022f)) + S.Centroid("Left atrium", new Vector3(-0.02f, 1.308f, -0.004f))
                         + S.Centroid("Right ventricle", new Vector3(-0.021f, 1.28f, 0.056f)) + S.Centroid("Left ventricle", new Vector3(-0.051f, 1.275f, 0.025f))) * 0.25f;
                var radR = S.StructureBounds("Radius.r", new Vector3(0.257f, 0.967f, -0.005f), 0.24f);
                var radL = S.StructureBounds("Radius.l", new Vector3(-0.257f, 0.967f, -0.005f), 0.24f);
                var tibR = S.StructureBounds("Tibia.r", new Vector3(0.075f, 0.29f, -0.034f), 0.36f);
                var tibL = S.StructureBounds("Tibia.l", new Vector3(-0.075f, 0.29f, -0.034f), 0.36f);
                var sternum = S.StructureBounds("Body of sternum", new Vector3(0f, 1.293f, 0.093f), 0.12f);
                var clavR = S.StructureBounds("Clavicle.r", new Vector3(0.087f, 1.41f, 0f), 0.14f);
                var clavL = S.StructureBounds("Clavicle.l", new Vector3(-0.087f, 1.41f, 0f), 0.14f);
                Vector3 Skin(int i, Vector3 o, Vector3 d, float max = 1f) { if (!S.SkinAlong(o, d, out var p, out var n, 0.012f, max)) { p = o + d.normalized * 0.05f; n = d.normalized; } m_EN[i] = n; return p; }
                m_E[0] = Skin(0, new Vector3(radR.center.x, radR.min.y + 0.03f, radR.center.z), Vector3.forward);
                m_E[1] = Skin(1, new Vector3(radL.center.x, radL.min.y + 0.03f, radL.center.z), Vector3.forward);
                m_E[2] = Skin(2, new Vector3(tibL.center.x, tibL.min.y + 0.07f, tibL.center.z), Vector3.forward);
                m_E[3] = Skin(3, new Vector3(tibR.center.x, tibR.min.y + 0.07f, tibR.center.z), Vector3.forward);
                float y4 = sternum.max.y - 0.075f, y5 = sternum.max.y - 0.10f;   // 4th and 5th intercostal spaces
                float mcl = (clavL.min.x + clavL.max.x) * 0.5f;                   // the left midclavicular line
                m_E[4] = Skin(4, new Vector3(0.026f, y4, 0.02f), Vector3.forward);
                m_E[5] = Skin(5, new Vector3(-0.026f, y4, 0.02f), Vector3.forward);
                m_E[7] = Skin(7, new Vector3(mcl, y5, 0.02f), Vector3.forward);
                m_E[6] = Skin(6, (new Vector3(-0.026f, y4, 0.02f) + new Vector3(mcl, y5, 0.02f)) * 0.5f, Vector3.forward);
                // V5 and V6 on the side of the chest - not on the arm hanging beside it (the first skin out, within the chest's width).
                m_E[8] = S.SkinNearest(new Vector3(-0.125f, y5, 0.075f), out m_EN[8]);
                m_E[9] = S.SkinNearest(new Vector3(-0.145f, y5, 0.0f), out m_EN[9]);
                // The limbs carry the shoulder's and the hip's potential to the wrist and the ankle.
                m_RootRA = new Vector3(clavR.max.x - 0.01f, clavR.center.y - 0.03f, clavR.center.z);
                m_RootLA = new Vector3(clavL.min.x + 0.01f, clavL.center.y - 0.03f, clavL.center.z);
                m_RootLL = new Vector3(-0.085f, 0.93f, 0.02f);
                // Scale so lead II's R wave is about 1.3 mV.
                m_K = 1f; float peak = 0f;
                for (int i = 0; i < 200; i++) { float t = 0.18f + i * 0.0005f; peak = Mathf.Max(peak, Mathf.Abs(Lead(1, Heart.Dipole(t)))); }
                m_K = peak > 1e-9f ? 1.3f / peak : 1f;

                m_FieldMat = new Material(Shader.Find("Anatomy/CubeVitalsSkin")) { name = "ECG field" };
                m_FieldMat.SetFloat("_Mode", 1f); m_FieldMat.SetFloat("_Alpha", 0.75f);
                m_Torso = new Bounds(new Vector3(0f, 1.2f, 0f), new Vector3(0.5f, 0.55f, 0.4f));
                // The electrodes: a foam disc, a gel pad, a metal snap.
                var b = new VitMeshBuilder();
                b.Cylinder(Vector3.zero, Quaternion.identity, 0.016f, 0.016f, 0f, 0.0018f, new Color(0.93f, 0.93f, 0.9f, 1f), 24, true);
                b.Cylinder(Vector3.zero, Quaternion.identity, 0.0055f, 0.0045f, 0.0018f, 0.0058f, new Color(0.72f, 0.74f, 0.78f, 1f), 14, true, new Color(0.85f, 0.86f, 0.9f, 1f));
                m_Electrode = b.Build("ECG electrode", out m_ElectrodeTris);
                for (int i = 0; i < 10; i++)
                {
                    var p = new VitProp { Name = EName[i], Mesh = m_Electrode, Tris = m_ElectrodeTris, Pos = m_E[i] + m_EN[i] * 0.001f, Rot = Quaternion.LookRotation(m_EN[i], Vector3.up), InBoxes = false };
                    Props.Add(p);
                }
                for (int i = 0; i <= 10; i++)
                {
                    var go = new GameObject("ECG cable " + (i < 10 ? EName[i] : "trunk"));
                    var lr = go.AddComponent<LineRenderer>(); lr.positionCount = 12; lr.useWorldSpace = true;
                    lr.widthMultiplier = i < 4 ? 0.0035f : 0.0025f;
                    lr.sharedMaterial = CableMat; lr.startColor = lr.endColor = i < 4 ? LimbColour(i) : i == 10 ? new Color(0.3f, 0.3f, 0.33f) : new Color(0.75f, 0.75f, 0.78f);
                    if (i == 10) lr.widthMultiplier = 0.006f;
                    lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    m_Cables.Add(lr);
                    if (i < 10) m_Labels.Add(MakeLabel(EName[i], 0.07f));
                }
                m_StageLabel = MakeLabel("", 0.11f);
                Controls.Add(new LabControl { Label = () => $"{Heart.Rate:0} / MIN", Click = () => Heart.Rate = Heart.Rate < 65f ? 72f : Heart.Rate < 90f ? 110f : Heart.Rate < 130f ? 150f : 55f });
                Controls.Add(new LabControl { Label = () => "LEAD " + LeadNames[ShowLead], Click = () => ShowLead = (ShowLead + 1) % LeadNames.Length });
                Controls.Add(new LabControl { Label = () => Artefact == 0 ? "ARTEFACT" : ArtefactNames[Artefact], Click = () => Artefact = (Artefact + 1) % ArtefactNames.Length, On = () => Artefact > 0 });
                Controls.Add(new LabControl { Label = () => "FIELD", Click = () => FieldOn = !FieldOn, On = () => FieldOn });

                Scope.Window = 3f * Heart.RR;
                Color c = new Color(0.35f, 1f, 0.5f);
                Scope.Add("LEAD II", c, -0.6f, 1.6f, t => LeadAt(1, t), "mV");
                Scope.Add("LEAD I", c * 0.9f, -0.6f, 1.4f, t => LeadAt(0, t), "mV");
                Scope.Add("LEAD III", c * 0.9f, -0.6f, 1.4f, t => LeadAt(2, t), "mV");
                Scope.Add("aVF", c * 0.85f, -0.6f, 1.4f, t => LeadAt(5, t), "mV");
                Scope.Add("V1", new Color(0.5f, 0.95f, 1f), -2.2f, 1.2f, t => LeadAt(6, t), "mV");
                Scope.Add("V5", new Color(0.5f, 0.95f, 1f), -0.8f, 2.6f, t => LeadAt(10, t), "mV");
                Debug.Log($"[CubeVitals] ECG: heart {m_Heart}, K {m_K:E2}, V1 {m_E[4]} V6 {m_E[9]} RA {m_E[0]} LL {m_E[2]}; R amplitudes " +
                          string.Join(" ", Array.ConvertAll(LeadNames, n => n + "=" + Peak(Array.IndexOf(LeadNames, n)).ToString("F2"))));
            }

            static Material s_Cable;
            static Material CableMat => s_Cable != null ? s_Cable : (s_Cable = new Material(Shader.Find("Sprites/Default")) { name = "Vitals cable" });
            static Color LimbColour(int i) => i == 0 ? new Color(0.95f, 0.95f, 0.95f) : i == 1 ? new Color(0.15f, 0.15f, 0.15f) : i == 2 ? new Color(0.9f, 0.25f, 0.2f) : new Color(0.25f, 0.75f, 0.3f);

            public float Peak(int lead) { float m = 0f; for (int i = 0; i < 400; i++) { float v = Lead(lead, Heart.Dipole(0.17f + i * 0.0003f)); if (Mathf.Abs(v) > Mathf.Abs(m)) m = v; } return m; }

            public override void End()
            {
                foreach (var l in m_Cables) if (l != null) UnityEngine.Object.Destroy(l.gameObject);
                foreach (var l in m_Labels) if (l != null) UnityEngine.Object.Destroy(l.gameObject);
                if (m_StageLabel != null) UnityEngine.Object.Destroy(m_StageLabel.gameObject);
                if (m_FieldMat != null) UnityEngine.Object.Destroy(m_FieldMat);
                if (m_Electrode != null) UnityEngine.Object.Destroy(m_Electrode);
            }

            /// <summary>The potential a point on the skin sees from the dipole (mV): a softened point dipole.</summary>
            float Phi(Vector3 r, Vector3 d)
            {
                Vector3 x = r - m_Heart; const float soft = 0.07f;
                float q = x.sqrMagnitude + soft * soft;
                return m_K * Vector3.Dot(d, x) / (q * Mathf.Sqrt(q));
            }

            /// <summary>The twelve leads from the dipole (with the artefacts the setting adds).</summary>
            public float Lead(int k, Vector3 d)
            {
                float ra = Phi(m_RootRA, d), la = Phi(m_RootLA, d), ll = Phi(m_RootLL, d);
                if (Artefact == 4) { float t = ra; ra = la; la = t; }
                float wct = (ra + la + ll) / 3f;
                switch (k)
                {
                    case 0: return la - ra;
                    case 1: return ll - ra;
                    case 2: return ll - la;
                    case 3: return ra - (la + ll) * 0.5f;
                    case 4: return la - (ra + ll) * 0.5f;
                    case 5: return ll - (ra + la) * 0.5f;
                    default: return Phi(m_E[k - 2], d) - wct;
                }
            }

            float LeadAt(int k, double t)
            {
                float v = Lead(k, Heart.DipoleAt(t));
                float ft = (float)t;
                switch (Artefact)
                {
                    case 1: if (k <= 5) v += 0.06f * (Mathf.PerlinNoise(ft * 70f, k * 3.1f) - 0.5f) + 0.04f * (Mathf.PerlinNoise(ft * 160f, k * 7.3f) - 0.5f); break;
                    case 2: v += 0.09f * Mathf.Sin(ft * 2f * Mathf.PI * 50f + k); break;
                    case 3: v += 0.22f * Mathf.Sin(ft * 2f * Mathf.PI * 0.25f + k * 0.4f); break;
                }
                return v;
            }

            public override void Tick(float dt, double t)
            {
                Scope.Window = 3f * Heart.RR;
                var d = Heart.DipoleAt(t);
                Shader.SetGlobalVectorArray("_VitDipPos", new[] { new Vector4(m_Heart.x, m_Heart.y, m_Heart.z, 0), Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero });
                Shader.SetGlobalVectorArray("_VitDipMom", new[] { new Vector4(d.x, d.y, d.z, 0), Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero });
                Shader.SetGlobalFloat("_VitDipCount", 1f); Shader.SetGlobalFloat("_VitPotScale", m_K); Shader.SetGlobalFloat("_VitPotRef", 0f);
                Shader.SetGlobalFloat("_VitPotRange", 1.2f); Shader.SetGlobalFloat("_VitPotSoft", 0.07f);
                Scope.RefreshText(null);
            }

            float BeatTime => (float)(S.VitalsTime - Math.Floor(S.VitalsTime / Heart.RR) * Heart.RR);

            public override string Subtitle() => Throttled(1, () => $"{Heart.Rate:0} beats / min   |   now: <b>{HeartModel.Stage(BeatTime)}</b>   |   " +
                (Artefact > 0 ? "<color=#FFB37A>" + ArtefactNames[Artefact] + "</color>" : "10 electrodes, 12 leads (6 shown)"));
            public override string SideText() => Throttled(7, () => $"<b>{Heart.Rate:0}</b> beats a minute.  Now: <b>{HeartModel.Stage(BeatTime)}</b>\n" + StatusText() +
                "\n<alpha=#BB>Yellow arrow: the heart's electrical dipole now. Each lead reads its shadow on the line between two electrodes (green bar)." +
                (Artefact > 0 ? $"\n<color=#FFB37A>{ArtefactNames[Artefact]}</color>" : ""));
            public override string StatusText() => Throttled(2, () =>
            {
                var d = Heart.DipoleAt(S.VitalsTime);
                float v = Lead(ShowLead, d);
                return $"<color=#FFE680>the heart's arrow {d.magnitude:0.00} mV</color>   lead {LeadNames[ShowLead]} = its shadow on that lead's line = <b>{v:+0.00;-0.00} mV</b>" +
                       (Artefact == 4 ? "   <color=#FFB37A>arm leads swapped: lead I upside down, II and III trade places</color>" : "");
            });


            public override bool LiveBoxes(out Bounds b2, out Bounds b3, out bool show3) { b2 = new Bounds(m_Heart, Vector3.one * 0.17f); b3 = default; show3 = false; return true; }
            public override string[] ReviewPlaces() => new[] { "II", "V1", "I" };
            public override void Place(string name) { ShowLead = Array.IndexOf(LeadNames, name) >= 0 ? Array.IndexOf(LeadNames, name) : 1; }
            public override Vector3 Focus() => m_Heart;
            public override Vector3 CloseView() => new Vector3(-0.25f, 0.12f, 0.55f);
            public override string Report() => $"beat {BeatTime:F3} stage {HeartModel.Stage(BeatTime)} dipole {Heart.DipoleAt(S.VitalsTime)} II {Lead(1, Heart.DipoleAt(S.VitalsTime)):F2}";

            public override void Draw(Matrix4x4 body2world)
            {
                if (FieldOn) Tris += S.VitDrawSkin(false, m_Torso, m_FieldMat, body2world);
                DrawProps(body2world);
                Glow.Clear();
                // The heart's arrow, and the loop its tip has drawn this beat (P, QRS and T loops).
                const float scale = 0.05f;   // metres per mV
                var d = Heart.DipoleAt(S.VitalsTime);
                Vector3 tip = m_Heart + d * scale;
                var yellow = new Color(1f, 0.85f, 0.25f, 1f);
                Glow.Line(m_Heart, tip, yellow, 0.0035f);
                if (d.magnitude > 0.05f)
                {
                    Vector3 dir = d.normalized, side = Vector3.Cross(dir, Vector3.forward).normalized * 0.009f;
                    if (side.sqrMagnitude < 1e-8f) side = Vector3.Cross(dir, Vector3.up).normalized * 0.009f;
                    Glow.Line(tip, tip - dir * 0.014f + side, yellow, 0.003f); Glow.Line(tip, tip - dir * 0.014f - side, yellow, 0.003f);
                }
                Glow.Dot(m_Heart, new Color(1f, 0.9f, 0.5f, 0.6f), 0.008f);
                float tb = BeatTime; Vector3 prev = m_Heart;
                for (int i = 1; i <= 80; i++)
                {
                    float t = tb * i / 80f;
                    Vector3 p = m_Heart + Heart.Dipole(t) * scale;
                    float age = 1f - (tb - t) / Mathf.Max(Heart.RR, 0.1f);
                    Glow.Line(prev, p, new Color(1f, 0.6f, 0.2f, 0.25f + 0.5f * age), 0.0015f);
                    prev = p;
                }
                // The chosen lead: its line, and the arrow's shadow on it (green toward +, red toward -).
                LeadAxis(ShowLead, out var a, out var b);
                Vector3 ax = (b - a).normalized;
                Glow.Line(a, b, new Color(0.6f, 1f, 0.7f, 0.25f), 0.0012f);
                Vector3 foot = a + ax * Vector3.Dot(m_Heart - a, ax);
                float v = Lead(ShowLead, d);
                Glow.Line(foot, foot + ax * Mathf.Clamp(v, -2.5f, 2.5f) * scale, v >= 0f ? new Color(0.3f, 1f, 0.45f, 1f) : new Color(1f, 0.35f, 0.3f, 1f), 0.005f);
                Glow.Line(tip, foot + ax * Vector3.Dot(tip - foot, ax), new Color(1f, 1f, 1f, 0.15f), 0.0008f);
                // The electrodes of that lead glow.
                foreach (int e in LeadElectrodes(ShowLead)) Glow.Dot(m_E[e] + m_EN[e] * 0.006f, new Color(0.4f, 1f, 0.6f, 0.8f), 0.012f);
                DrawGlow(body2world);
                PlaceCablesAndLabels(body2world);
            }

            /// <summary>A lead's line in the body: from its negative to its positive pole (limb leads through the limb roots).</summary>
            void LeadAxis(int k, out Vector3 a, out Vector3 b)
            {
                Vector3 ra = m_RootRA, la = m_RootLA, ll = m_RootLL, wct = (ra + la + ll) / 3f;
                switch (k)
                {
                    case 0: a = ra; b = la; return;
                    case 1: a = ra; b = ll; return;
                    case 2: a = la; b = ll; return;
                    case 3: a = (la + ll) * 0.5f; b = ra; return;
                    case 4: a = (ra + ll) * 0.5f; b = la; return;
                    case 5: a = (ra + la) * 0.5f; b = ll; return;
                    default: a = m_Heart - (m_E[k - 2] - m_Heart) * 0.6f; b = m_E[k - 2]; return;
                }
            }

            static int[] LeadElectrodes(int k) => k == 0 ? new[] { 0, 1 } : k == 1 ? new[] { 0, 2 } : k == 2 ? new[] { 1, 2 } : k <= 5 ? new[] { 0, 1, 2 } : new[] { k - 2 };

            void PlaceCablesAndLabels(Matrix4x4 b2w)
            {
                var cam = Camera.main;
                Vector3 junctionB = new Vector3(-0.06f, 1.02f, 0.2f);
                Vector3 junction = b2w.MultiplyPoint3x4(junctionB);
                Vector3 mon = S.VitalsMonitor != null ? S.VitalsMonitor.transform.position + S.VitalsMonitor.transform.rotation * new Vector3(-MonW * 0.3f, -S.VitalsMonitor.Height * 0.5f, 0f) : junction;
                for (int i = 0; i < m_Cables.Count; i++)
                {
                    var lr = m_Cables[i];
                    Vector3 a, c1, c2, end = junction;
                    if (i == 10) { a = junction; c1 = junction + Vector3.down * 0.25f; c2 = mon + Vector3.down * 0.3f; end = mon; }
                    else
                    {
                        // Out from the electrode, sagging, to the lead box in front of the belly; the trunk goes on to the monitor.
                        a = b2w.MultiplyPoint3x4(m_E[i] + m_EN[i] * 0.005f);
                        c1 = a + b2w.MultiplyVector(m_EN[i]) * 0.05f + Vector3.down * 0.05f;
                        c2 = junction + Vector3.down * 0.05f;
                    }
                    for (int k = 0; k < 12; k++)
                    {
                        float u = k / 11f;
                        Vector3 p = (1 - u) * (1 - u) * (1 - u) * a + 3 * (1 - u) * (1 - u) * u * c1 + 3 * (1 - u) * u * u * c2 + u * u * u * end;
                        lr.SetPosition(k, p);
                    }
                    if (cam != null && i < 10)
                    {
                        Vector3 lp = b2w.MultiplyPoint3x4(m_E[i] + m_EN[i] * 0.03f + Vector3.up * 0.012f);
                        m_Labels[i].transform.SetPositionAndRotation(lp, Quaternion.LookRotation(lp - cam.transform.position, Vector3.up));
                        m_Labels[i].color = Array.IndexOf(LeadElectrodes(ShowLead), i) >= 0 ? new Color(0.5f, 1f, 0.65f) : new Color(1f, 1f, 1f, 0.8f);
                    }
                }
                if (cam != null && m_StageLabel != null)
                {
                    Vector3 sp = b2w.MultiplyPoint3x4(m_Heart + new Vector3(0.12f, 0.1f, 0.12f));
                    m_StageLabel.transform.SetPositionAndRotation(sp, Quaternion.LookRotation(sp - cam.transform.position, Vector3.up));
                    m_StageLabel.text = Throttled(5, () => $"<color=#FFE07A>{HeartModel.Stage(BeatTime)}</color>\n<size=70%>yellow arrow: the heart's dipole now\ngreen bar: its shadow on lead {LeadNames[ShowLead]}");
                }
            }
        }

        static TextMeshPro MakeLabel(string text, float size)
        {
            var go = new GameObject("Vitals label " + text);
            var t = go.AddComponent<TextMeshPro>();
            t.fontSize = size; t.alignment = TextAlignmentOptions.Left; t.color = Color.white; t.richText = true; t.text = text;
            t.rectTransform.sizeDelta = new Vector2(0.4f, 0.06f); t.rectTransform.pivot = new Vector2(0f, 0.5f);
            t.textWrappingMode = TextWrappingModes.NoWrap; t.overflowMode = TextOverflowModes.Overflow;
            return t;
        }

        // ================================================================================================
        // PPG
        // ================================================================================================

        internal sealed class PpgLab : VitalsLab
        {
            public PpgLab(AnatomyCubeSection s) : base(s) { }
            public override string Id => "ppg";
            public override string Title => "PULSE OXIMETER  -  PPG ON THE FINGER";
            public override float Cycle => Heart.RR;
            public override string LiveHint => "real speed: try COLD (small pulses), MOVE (motion noise) or a lower SpO2, and watch the red and infrared pulses";
                        public readonly HeartModel Heart = new HeartModel();
            public float SpO2 = 98f; public bool Cold, Moving;
            const float Ptt = 0.22f;   // the pulse's travel from the heart to the fingertip, after the R wave

            Vector3 m_Tip, m_Axis, m_Palmar, m_Side;   // the fingertip (distal phalanx), its long axis, toward the pad, across
            VitProp m_Clip;
            readonly List<Vector3[]> m_Paths = new List<Vector3[]>();
            Vector3 m_Led, m_Det;
            TextMeshPro m_Label;
            Mesh m_ClipMesh;

            public override void Begin()
            {
                var dist = S.Centroid("Distal phalanx of second finger of hand.l", new Vector3(-0.3167f, 0.7162f, 0.0777f));
                var mid = S.Centroid("Middle phalanx of second finger of hand.l", new Vector3(-0.3128f, 0.7279f, 0.0625f));
                m_Axis = (dist - mid).normalized;   // toward the fingertip
                m_Palmar = Vector3.ProjectOnPlane(Vector3.forward, m_Axis).normalized;   // the palm faces forward (anatomical position)
                m_Side = Vector3.Cross(m_Axis, m_Palmar).normalized;
                m_Tip = dist + m_Axis * 0.002f + m_Palmar * 0.002f;
                m_Led = m_Tip - m_Palmar * 0.0085f;   // on the nail
                m_Det = m_Tip + m_Palmar * 0.0095f;   // under the pad
                // Light paths: random walks from the LED through the fingertip to the photodiode (transmission mode).
                var rnd = new System.Random(7);
                for (int k = 0; k < 14; k++)
                {
                    var path = new Vector3[8];
                    for (int i = 0; i < 8; i++)
                    {
                        float u = i / 7f;
                        Vector3 p = Vector3.Lerp(m_Led, m_Det, u);
                        float wob = Mathf.Sin(u * Mathf.PI) * 0.0065f;
                        p += (m_Side * ((float)rnd.NextDouble() - 0.5f) * 2f + m_Axis * ((float)rnd.NextDouble() - 0.5f) * 1.6f) * wob;
                        path[i] = p;
                    }
                    m_Paths.Add(path);
                }
                TraceArteries(mid, dist);
                m_ClipMesh = ClipMesh(out int tris);
                m_Clip = new VitProp { Name = "finger clip", Mesh = m_ClipMesh, Tris = tris, Pos = m_Tip, Rot = Quaternion.LookRotation(m_Axis, -m_Palmar), InBoxes = false };   // solid in the body; an outline in the boxes
                Props.Add(m_Clip);
                m_Label = MakeLabel("", 0.06f);
                Controls.Add(new LabControl { Label = () => $"{Heart.Rate:0} / MIN", Click = () => Heart.Rate = Heart.Rate < 65f ? 72f : Heart.Rate < 90f ? 110f : 55f });
                Controls.Add(new LabControl { Label = () => $"SpO2 {SpO2:0} %", Click = () => SpO2 = SpO2 > 95f ? 90f : SpO2 > 85f ? 80f : 98f });
                Controls.Add(new LabControl { Label = () => "COLD", Click = () => Cold = !Cold, On = () => Cold });
                Controls.Add(new LabControl { Label = () => "MOVE", Click = () => Moving = !Moving, On = () => Moving });

                Scope.Window = 4f * Heart.RR;
                Scope.Add("ECG II\n<size=70%>the beat", new Color(0.35f, 1f, 0.5f), -0.5f, 1.5f, t => EcgII(t), "mV");
                Scope.Add("FINGER\n<size=70%>arterial pulse", new Color(1f, 0.4f, 0.4f), -0.05f, 1.15f, t => Pulse(t), "");
                Scope.Add("LIGHT IR\n<size=70%>at the detector", new Color(0.85f, 0.55f, 1f), 0.965f, 1.002f, t => Light(t, false), "");
                Scope.Add("PPG IR\n<size=70%>pleth (AC)", new Color(0.85f, 0.55f, 1f), -0.4f, 1.3f, t => Pleth(t, false), "");
                Scope.Add("PPG RED", new Color(1f, 0.3f, 0.3f), -0.4f, 1.3f, t => Pleth(t, true), "");
            }

            public override void End()
            {
                if (m_Label != null) UnityEngine.Object.Destroy(m_Label.gameObject);
                if (m_ClipMesh != null) UnityEngine.Object.Destroy(m_ClipMesh);
            }

            // 0.2.48 (owner: "for the pulse oximeter I think you are using the bone as the vessel ... use other meshes if you
            // need"): the pulsing arteries are the atlas's own - the index finger's two proper palmar digital arteries, traced
            // from their mesh (the vertices within 9.5 mm of the finger's axis, split by side, averaged in 2.5 mm steps along
            // it) - not two lines placed beside the bone. Their pulse is drawn over them.
            readonly List<Vector3>[] m_Art = { new List<Vector3>(), new List<Vector3>() };
            void TraceArteries(Vector3 mid, Vector3 dist)
            {
                float len = Vector3.Distance(mid, dist);
                var mesh = S.StructureMesh("Proper palmar digital arteries.l", p =>
                {
                    Vector3 d = p - mid; float t = Vector3.Dot(d, m_Axis);
                    return t > -0.03f && t < len + 0.012f && Vector3.ProjectOnPlane(d, m_Axis).magnitude < 0.0095f;   // the index finger only (the next finger's artery is ~13 mm away)
                }, Color.white, out _);
                if (mesh == null) return;
                var v = mesh.vertices; UnityEngine.Object.Destroy(mesh);
                const float step = 0.0025f; int bins = Mathf.CeilToInt((len + 0.042f) / step);
                var sum = new Vector3[2, bins]; var cnt = new int[2, bins];
                foreach (var p in v)
                {
                    Vector3 d = p - mid; int b = Mathf.FloorToInt((Vector3.Dot(d, m_Axis) + 0.03f) / step); if (b < 0 || b >= bins) continue;
                    int side = Vector3.Dot(d, m_Side) >= 0f ? 0 : 1;
                    sum[side, b] += p; cnt[side, b]++;
                }
                for (int s2 = 0; s2 < 2; s2++) for (int b = 0; b < bins; b++) if (cnt[s2, b] > 2) m_Art[s2].Add(sum[s2, b] / cnt[s2, b]);
                Debug.Log($"[CubeVitals] ppg digital arteries traced: {m_Art[0].Count} + {m_Art[1].Count} points from {v.Length} vertices" + (m_Art[0].Count > 1 ? $", radial side {m_Art[0][0]} -> {m_Art[0][m_Art[0].Count - 1]}" : ""));
            }

            // ---- the signal ----
            float EcgII(double t)
            {
                // Lead II from the dipole's leftward-downward component (enough for timing).
                var d = Heart.DipoleAt(t); return Vector3.Dot(d, new Vector3(-0.5f, -0.86f, 0f)) * 0.95f;
            }

            /// <summary>The arterial pulse at the fingertip, 0..1 (systolic peak, the dicrotic notch, the diastolic run-off).</summary>
            public float Pulse(double t)
            {
                float rr = Heart.RR, s = 0f;
                for (int k = 0; k < 3; k++)
                {
                    float tau = (float)(t - Math.Floor(t / rr) * rr) - (HeartModel.RPeak + Ptt) + k * rr;
                    if (tau < -0.1f) continue;
                    float up = Mathf.Exp(-Mathf.Pow((tau - 0.11f) / 0.065f, 2f));
                    float refl = 0.34f * Mathf.Exp(-Mathf.Pow((tau - 0.33f) / 0.085f, 2f));
                    float runoff = tau > 0.11f ? 0.42f * Mathf.Exp(-(tau - 0.11f) / 0.38f) : 0.42f * Mathf.Exp(-Mathf.Pow((tau - 0.11f) / 0.065f, 2f));
                    s += Mathf.Max(up, runoff) + refl;
                }
                return Mathf.Clamp01(s * 0.85f - 0.12f);
            }

            float PerfusionIndex => Cold ? 0.004f : 0.02f;   // AC/DC, infrared
            float RatioR => Mathf.Clamp((110f - SpO2) / 25f, 0.3f, 3f);

            /// <summary>Light reaching the photodiode, relative to the no-pulse level (DC = 1).</summary>
            public float Light(double t, bool red)
            {
                float ac = PerfusionIndex * (red ? RatioR : 1f);
                float breath = 1f + 0.004f * Mathf.Sin((float)t * 2f * Mathf.PI * 0.25f);
                float motion = Moving ? 0.012f * (Mathf.PerlinNoise((float)t * 2.3f, red ? 1.3f : 0.7f) - 0.5f) + 0.006f * (Mathf.PerlinNoise((float)t * 9f, 3.3f) - 0.5f) : 0f;
                return breath * (1f - ac * Pulse(t)) + motion;
            }

            /// <summary>What the monitor draws: the light's pulsatile part, inverted (more blood up), normalised.</summary>
            public float Pleth(double t, bool red)
            {
                float ac = PerfusionIndex * (red ? RatioR : 1f);
                return (1f - Light(t, red)) / Mathf.Max(0.02f * (red ? RatioR : 1f), 1e-4f) * (Cold ? 5f : 1f);
            }

            public override void Tick(float dt, double t)
            {
                Scope.Window = 4f * Heart.RR;
                Scope.RefreshText(tr => tr.Label.StartsWith("ECG") ? $"{Heart.Rate:0} bpm" : tr.Label.StartsWith("FINGER") ? $"{Pulse(t) * 100f:0} %" :
                    tr.Label.StartsWith("LIGHT") ? $"{Light(t, false) * 100f:0.0} %" : "");
            }

            public override string Subtitle() => Throttled(1, () => $"red 660 nm and infrared 940 nm through the fingertip   |   pulse {Ptt * 1000f:0} ms after the ECG's R wave   |   " +
                (Cold ? "<color=#80C8FF>COLD: the vessels narrow, tiny pulses</color>" : Moving ? "<color=#FFB37A>MOVING: the light path changes, noise swamps the pulse</color>" : "about 2 % of the light pulses with the blood"));
            public override string SideText() => Throttled(7, () => Subtitle() + "\n" + StatusText() +
                "\n<alpha=#BB>The pulse wave reaches the fingertip a quarter of a second after the heart's beat; the arteries swell, a little less light gets through.");
            public override string StatusText() => Throttled(2, () =>
                $"<color=#7FFFFF><b>SpO2 {SpO2:0} %</b></color>  (ratio R = {RatioR:0.00}: red pulse / infrared pulse)    " +
                $"<color=#FF8080>PR {Heart.Rate:0}</color>    PI {PerfusionIndex * 100f:0.0} %" + (Moving ? "   <color=#FFB37A>reading unreliable</color>" : ""));


            public override bool LiveBoxes(out Bounds b2, out Bounds b3, out bool show3)
            { b2 = new Bounds(m_Tip - m_Axis * 0.05f, Vector3.one * 0.16f); b3 = new Bounds(m_Tip, Vector3.one * 0.035f); show3 = true; return true; }
            public override string[] ReviewPlaces() => new[] { "normal", "low", "cold" };
            public override void Place(string name) { SpO2 = name == "low" ? 80f : 98f; Cold = name == "cold"; Moving = false; }
            public override Vector3 Focus() => m_Tip;
            public override Vector3 CloseView() => new Vector3(-0.09f, 0.03f, 0.13f);
            public override string Report() => $"pulse {Pulse(S.VitalsTime):F2} lightIR {Light(S.VitalsTime, false):F4} R {RatioR:F2} tip {m_Tip} axis {m_Axis}";

            public override void Draw(Matrix4x4 body2world)
            {
                DrawProps(body2world);
                Glow.Clear();
                double t = S.VitalsTime;
                float pulse = Pulse(t), lightIr = Light(t, false), lightRed = Light(t, true);
                // The clip as an outline (the magnified boxes see the fingertip inside it): the two shells and the hinge.
                var wire = new Color(0.45f, 0.7f, 1f, 0.5f);
                void WireBox(Vector3 c, Vector3 size)
                {
                    Vector3 h = size * 0.5f; var q = m_Clip.Rot;
                    Vector3 P(int i) => m_Clip.Pos + q * (c + Vector3.Scale(new Vector3((i & 1) * 2 - 1, ((i >> 1) & 1) * 2 - 1, ((i >> 2) & 1) * 2 - 1), h));
                    for (int i = 0; i < 8; i++) for (int bit = 0; bit < 3; bit++) if ((i & (1 << bit)) == 0) Glow.Line(P(i), P(i | (1 << bit)), wire, 0.0004f);
                }
                WireBox(new Vector3(0f, 0.0125f, -0.002f), new Vector3(0.022f, 0.004f, 0.03f));
                WireBox(new Vector3(0f, -0.0135f, -0.002f), new Vector3(0.022f, 0.004f, 0.03f));
                // The fingertip's two digital arteries (the atlas's own, traced above), swelling with the pulse - the wave running
                // toward the tip; cold narrows them and the pulse almost vanishes.
                {
                    float w = (Cold ? 0.0007f : 0.0011f) * (1f + (Cold ? 0.05f : 0.25f) * pulse);
                    for (int s = 0; s < 2; s++)
                    {
                        var a = m_Art[s];
                        if (a.Count < 2)   // no mesh near the fingertip: the old approximation
                        {
                            float sg = s == 0 ? 1f : -1f;
                            Glow.Line(m_Tip - m_Axis * 0.02f + m_Side * (0.0058f * sg) + m_Palmar * 0.0028f, m_Tip + m_Axis * 0.006f + m_Side * (0.0045f * sg) + m_Palmar * 0.0032f, new Color(1f, 0.15f + 0.2f * pulse, 0.15f, 0.55f + 0.45f * pulse), w);
                            continue;
                        }
                        for (int i = 1; i < a.Count; i++)
                        {
                            float wave = Mathf.Clamp01(Pulse(t - 0.004 * (a.Count - i)));   // a few ms later toward the tip
                            Glow.Line(a[i - 1], a[i], new Color(1f, 0.15f + 0.2f * wave, 0.15f, 0.45f + 0.5f * wave), w * (0.85f + 0.3f * wave));
                        }
                    }
                }
                // The LEDs (red and infrared - shown purple) and the photodiode, lit by what reaches it.
                bool redOn = Mathf.Repeat((float)t * 4f, 1f) < 0.5f;   // they flash in turn (hundreds of times a second in life)
                Glow.Dot(m_Led, redOn ? new Color(1f, 0.2f, 0.15f, 1f) : new Color(0.7f, 0.35f, 1f, 1f), 0.0035f);
                float got = redOn ? (lightRed - 0.9f) * 10f : (lightIr - 0.9f) * 10f;
                Glow.Dot(m_Det, new Color(0.9f, 0.95f, 1f, Mathf.Clamp01(got)), 0.004f);
                // Photons along their paths; those crossing the arteries' level fade when the arteries are full.
                for (int k = 0; k < m_Paths.Count; k++)
                {
                    var path = m_Paths[k];
                    for (int j = 0; j < 3; j++)
                    {
                        float u = Mathf.Repeat((float)t * 0.9f + k * 0.137f + j / 3f, 1f);
                        float x = u * (path.Length - 1); int i = Mathf.Min((int)x, path.Length - 2);
                        Vector3 p = Vector3.Lerp(path[i], path[i + 1], x - i);
                        float absorbed = u > 0.55f ? (u - 0.55f) * 2.2f * (0.35f + (Cold ? 0.1f : 0.65f) * pulse) : 0f;
                        var c = redOn ? new Color(1f, 0.25f, 0.2f, 0.7f * (1f - absorbed)) : new Color(0.7f, 0.35f, 1f, 0.7f * (1f - absorbed));
                        Glow.Dot(p, c, 0.0012f);
                    }
                }
                DrawGlow(body2world);
                var cam = Camera.main;
                if (cam != null && m_Label != null)
                {
                    Vector3 lp = body2world.MultiplyPoint3x4(m_Tip + m_Side * 0.03f + m_Palmar * 0.015f);
                    m_Label.transform.SetPositionAndRotation(lp, Quaternion.LookRotation(lp - cam.transform.position, Vector3.up));
                    m_Label.text = Throttled(5, () => $"<color=#FF8080>LED red</color> / <color=#C59CFF>infrared</color> on the nail\nphotodiode under the pad\n<color=#FF6060>arteries {(pulse > 0.5f ? "full: less light through" : "between beats")}</color>");
                }
            }

            /// <summary>The clip: two shells on a hinge (open at the sides, so the fingertip inside stays visible).</summary>
            static Mesh ClipMesh(out int tris)
            {
                var b = new VitMeshBuilder();
                var shell = new Color(0.2f, 0.45f, 0.75f, 1f); var pad = new Color(0.85f, 0.87f, 0.9f, 1f);
                // Local +Z along the finger, +Y toward the nail.
                b.Box(new Vector3(0f, 0.0125f, -0.002f), new Vector3(0.022f, 0.004f, 0.03f), Quaternion.identity, shell);    // top shell (LEDs)
                b.Box(new Vector3(0f, -0.0135f, -0.002f), new Vector3(0.022f, 0.004f, 0.03f), Quaternion.identity, shell);   // bottom shell (detector)
                b.Box(new Vector3(0f, 0f, -0.019f), new Vector3(0.014f, 0.03f, 0.005f), Quaternion.identity, new Color(0.15f, 0.3f, 0.55f, 1f));   // hinge
                b.Box(new Vector3(0f, 0.0098f, 0f), new Vector3(0.016f, 0.0012f, 0.02f), Quaternion.identity, pad);    // soft pads
                b.Box(new Vector3(0f, -0.0108f, 0f), new Vector3(0.016f, 0.0012f, 0.02f), Quaternion.identity, pad);
                b.Box(new Vector3(0f, -0.0145f, -0.028f), new Vector3(0.006f, 0.003f, 0.03f), Quaternion.identity, new Color(0.12f, 0.12f, 0.13f, 1f));   // the cable
                return b.Build("Finger clip", out tris);
            }
        }
    }
}
