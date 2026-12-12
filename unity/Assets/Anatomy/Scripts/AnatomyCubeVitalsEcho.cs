using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;

namespace Anatomy
{
    /// <summary>
    /// SENSORS: ULTRASOUND (owner: "you can do ultrasound if that would be doable"; then "why does the ultrasound look like
    /// that? It's incomprehensible ... make it look as it should"; "from the simulated ultrasound ... recreate the hologram from
    /// the reconstruction ... how would the 3D look").
    ///
    /// A convex abdominal probe (3.5 MHz, a 60 degree fan 15 cm deep) on the skin. Its crystals send a short pulse of sound;
    /// each change of tissue reflects some of it back; the time each echo takes (13 microseconds per centimetre there and back,
    /// at 1540 m/s) is its depth, its strength its brightness.
    ///
    /// The tissue: the atlas's trunk voxelised offline into acoustic materials at 2.5 mm (DataPipeline/cube/echo_volume.py:
    /// skin, fat, muscle, the organs, blood in the vessels and the heart's chambers, urine, bone, lung and bowel gas). The
    /// picture (Anatomy/CubeEchoScan) follows every beam through it: losses, reflections at each interface, shadows behind
    /// bone and air, brightness behind fluid, speckle, A-lines under air - so it reads like a real scan. No triangles are
    /// drawn for it: the volume is a 3D texture, the picture one small render (256 x 256, 36 a second).
    ///
    /// 3D: every slice the fan sweeps is marked in a coverage volume, and the swept part is shown as a hologram above the
    /// monitor (Anatomy/CubeEchoHolo) - what a 3D probe reconstructs: tissue as a haze, bone bright, fluid (vessels, the
    /// chambers, the bladder) solid in colour. SWEEP rocks the probe to build it; moving it by hand adds to it.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        // Acoustic materials (ids as echo_volume.py writes them): echogenicity, intensity lost per metre (after the scanner's
        // gain compensation for ordinary soft tissue), impedance (MRayl), style (0 plain, 1 fibres, 2 air, 3 bright sheet, 4 fluid, 5 fat, 6 bowel).
        static readonly Vector4[] EchoMaterials =
        {
            new Vector4(0f, 3000f, 0.0004f, 2),  // 0 air (outside the body)
            new Vector4(0.6f, 10f, 1.62f, 3),    // 1 skin
            new Vector4(0.12f, 5f, 1.38f, 5),    // 2 fat
            new Vector4(0.24f, 5.5f, 1.58f, 0),  // 3 soft tissue
            new Vector4(0.20f, 8f, 1.70f, 1),    // 4 muscle
            new Vector4(0.46f, 6f, 1.65f, 0),    // 5 liver
            new Vector4(0.42f, 6f, 1.64f, 0),    // 6 spleen
            new Vector4(0.27f, 6f, 1.62f, 0),    // 7 kidney
            new Vector4(0.55f, 6f, 1.63f, 0),    // 8 pancreas
            new Vector4(0.01f, 0.8f, 1.61f, 4),  // 9 blood
            new Vector4(0f, 0.4f, 1.52f, 4),     // 10 urine, bile
            new Vector4(0.32f, 9f, 1.68f, 1),    // 11 heart wall
            new Vector4(1.0f, 110f, 7.8f, 3),    // 12 bone
            new Vector4(0.05f, 3f, 1.66f, 0),    // 13 cartilage
            new Vector4(0.9f, 450f, 0.0004f, 2), // 14 lung air
            new Vector4(0.75f, 320f, 0.0004f, 2),// 15 bowel gas
            new Vector4(0.3f, 7f, 1.60f, 6),     // 16 bowel and its contents
            new Vector4(0.42f, 6f, 1.62f, 1),    // 17 nerve
            new Vector4(0.78f, 8f, 1.75f, 3),    // 18 fascia, ligament, capsule, valve
            new Vector4(0.5f, 6f, 1.63f, 0),     // 19 gland
            new Vector4(0.08f, 6f, 1.60f, 0),    // 20 lymph node
            new Vector4(0.24f, 5.5f, 1.58f, 0), new Vector4(0.24f, 5.5f, 1.58f, 0), new Vector4(0.24f, 5.5f, 1.58f, 0),
        };
        static Texture3D s_EchoVol; static byte[] s_EchoBytes; static Vector3Int s_EchoN; static Vector4 s_EchoOrigin;   // kept for the session (10 MB)

        IEnumerator LoadEchoVolume()
        {
            if (s_EchoVol != null) yield break;
            using (var rq = UnityWebRequest.Get(Uri("echo-volume.bin")))
            {
                yield return rq.SendWebRequest();
                if (rq.result != UnityWebRequest.Result.Success) { Debug.LogWarning("[CubeVitals] echo-volume.bin: " + rq.error); yield break; }
                var b = rq.downloadHandler.data;
                if (b.Length < 36 || b[0] != 'A' || b[1] != 'E' || b[2] != 'V' || b[3] != 'L') { Debug.LogWarning("[CubeVitals] echo-volume.bin: bad header"); yield break; }
                int nx = BitConverter.ToInt32(b, 8), ny = BitConverter.ToInt32(b, 12), nz = BitConverter.ToInt32(b, 16);
                var o = new Vector4(BitConverter.ToSingle(b, 20), BitConverter.ToSingle(b, 24), BitConverter.ToSingle(b, 28), BitConverter.ToSingle(b, 32));
                var data = new byte[nx * ny * nz * 2]; Buffer.BlockCopy(b, 36, data, 0, data.Length);
                var tex = new Texture3D(nx, ny, nz, TextureFormat.RG16, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Echo tissue" };
                tex.SetPixelData(data, 0); tex.Apply(false, true);
                s_EchoBytes = data; s_EchoN = new Vector3Int(nx, ny, nz); s_EchoOrigin = o; s_EchoVol = tex;
                Debug.Log($"[CubeVitals] echo volume {nx} x {ny} x {nz} at {o.w * 1000f:0.0} mm");
            }
        }

        internal sealed class EchoLab : VitalsLab
        {
            public EchoLab(AnatomyCubeSection s) : base(s) { }
            public override string Id => "ultrasound";
            public override string Title => "ULTRASOUND  -  ECHOES FROM INSIDE";
            public override string LiveHint => "grab the probe (trigger or grip) and slide it over the body; 3D SWEEP rocks it and builds the hologram of what it has seen";
            
            const float Rc = 0.04f, Half = 0.5236f, Depth = 0.15f;
            const int OutN = 256;
            public VitProp Probe;
            bool m_Contact = true;
            RenderTexture m_Out;
            Material m_Scan, m_FanMat, m_HoloMat;
            Mesh m_Fan, m_ProbeMesh, m_Cube;
            int m_Frame;
            public override Texture ReviewImage() => m_Out;
            TextMeshPro m_Label, m_HoloLabel;
            string m_Seen = "";
            public float Gain = 1f;
            public bool FanInBody = true;
            public bool DebugKinds;   // review: the material map instead of the echo picture

            // 3D: coverage at 5 mm (half the tissue grid), its bounds, the sweep.
            public bool Record = true, Sweep;
            Texture3D m_Cov; byte[] m_CovBytes; Vector3Int m_CovN; bool m_CovDirty; int m_Covered;
            Vector3Int m_CovMin, m_CovMax; Quaternion m_SweepBase; float m_SweepT;

            public override void Begin()
            {
                State = "liver";
                S.StartCoroutine(S.LoadEchoVolume());
                m_Out = new RenderTexture(OutN, OutN, 0, RenderTextureFormat.ARGB32) { name = "Echo B-mode", filterMode = FilterMode.Bilinear };
                m_Out.Create();
                m_Scan = new Material(Shader.Find("Anatomy/CubeEchoScan")) { name = "Echo scan" };
                ImageMat = new Material(Shader.Find("Anatomy/CubeVitalsImage")) { name = "Echo image" };
                ImageMat.SetTexture("_MainTex", m_Out); ImageMat.SetFloat("_Mode", 1f); ImageMat.SetVector("_Fan", Vector4.zero);
                ImageSize = new Vector2(0.22f, 0.22f * (Depth + Rc * (1f - Mathf.Cos(Half))) / (2f * (Rc + Depth) * Mathf.Sin(Half)));
                m_FanMat = new Material(ImageMat) { name = "Echo fan" }; m_FanMat.SetVector("_Fan", new Vector4(0, 0, 1, 0)); m_FanMat.SetFloat("_Alpha", 0.92f);
                m_HoloMat = new Material(Shader.Find("Anatomy/CubeEchoHolo")) { name = "Echo hologram" };
                m_Fan = FanMesh(); m_Cube = CubeMesh();
                m_ProbeMesh = ProbeMesh(out int pt);
                Probe = new VitProp { Name = "ultrasound probe", Mesh = m_ProbeMesh, Tris = pt, Grabbable = true, GrabRadius = 0.05f, GrabCentre = new Vector3(0f, 0f, -0.06f) };
                Props.Add(Probe);
                Place("liver");
                m_Label = MakeLabel("", 0.07f); m_HoloLabel = MakeLabel("", 0.06f);
                Controls.Add(new LabControl { Label = () => Array.IndexOf(Places, State) >= 0 ? PlaceNames[Array.IndexOf(Places, State)] : "PLACE", Click = () => Place(Places[(Math.Max(0, Array.IndexOf(Places, State)) + 1) % Places.Length]) });
                Controls.Add(new LabControl { Label = () => "3D SWEEP", Click = () => { Sweep = !Sweep; m_SweepBase = Probe.Rot; m_SweepT = 0f; Record = true; }, On = () => Sweep });
                Controls.Add(new LabControl { Label = () => "CLEAR 3D", Click = ClearCoverage });
                Controls.Add(new LabControl { Label = () => $"GAIN {Gain:0.0}x", Click = () => Gain = Gain < 0.8f ? 1f : Gain < 1.3f ? 1.6f : 0.6f });
                Shader.SetGlobalVectorArray("_Mat", EchoMaterials);
            }

            public override void End()
            {
                if (m_Out != null) { m_Out.Release(); UnityEngine.Object.Destroy(m_Out); }
                foreach (var o in new UnityEngine.Object[] { m_Scan, ImageMat, m_FanMat, m_HoloMat, m_Fan, m_Cube, m_ProbeMesh, m_Cov }) if (o != null) UnityEngine.Object.Destroy(o);
                if (m_Label != null) UnityEngine.Object.Destroy(m_Label.gameObject);
                if (m_Gel != null) UnityEngine.Object.Destroy(m_Gel.gameObject);
                if (m_HoloLabel != null) UnityEngine.Object.Destroy(m_HoloLabel.gameObject);
            }

            bool Ready => s_EchoVol != null;

            /// <summary>The material at a body point (CPU copy of the volume); 0 (air) outside it.</summary>
            static int MaterialAt(Vector3 pb)
            {
                if (s_EchoBytes == null) return 3;
                Vector3 g = (pb - (Vector3)s_EchoOrigin) / s_EchoOrigin.w;
                int x = Mathf.FloorToInt(g.x), y = Mathf.FloorToInt(g.y), z = Mathf.FloorToInt(g.z);
                if (x < 0 || y < 0 || z < 0 || x >= s_EchoN.x || y >= s_EchoN.y || z >= s_EchoN.z) return 0;   // off the trunk: air for contact
                return s_EchoBytes[((z * s_EchoN.y + y) * s_EchoN.x + x) * 2];
            }

            // ---- presets: where a sonographer would put the probe ----
            static readonly string[] Places = { "liver", "aorta", "bladder", "lung", "heart" };
            static readonly string[] PlaceNames = { "LIVER", "AORTA", "BLADDER", "LUNG", "HEART" };

            public override void Place(string name)
            {
                if (name == "sweep") { Place("liver"); ClearCoverage(); Sweep = true; m_SweepT = 0f; Record = true; State = m_Placed = "sweep"; return; }
                State = name; m_Placed = name; Sweep = false;
                // (a point inside, the beam's direction into the body, the scan plane's lateral direction)
                Vector3 o, inward, lateral;
                switch (name)
                {
                    case "aorta": o = new Vector3(0f, 1.09f, 0.0f); inward = new Vector3(0f, 0f, -1f); lateral = Vector3.right; break;   // epigastric, transverse
                    case "bladder": o = new Vector3(0f, 0.87f, 0.0f); inward = new Vector3(0f, -0.35f, -1f); lateral = Vector3.right; break;   // suprapubic, transverse
                    case "lung": o = new Vector3(0.07f, 1.33f, 0.0f); inward = new Vector3(-0.1f, 0f, -1f); lateral = Vector3.up; break;   // between the ribs, longitudinal
                    case "heart": o = S.Centroid("Left ventricle", new Vector3(-0.051f, 1.275f, 0.025f)) * 0.5f + S.Centroid("Right atrium", new Vector3(0.017f, 1.297f, 0.022f)) * 0.5f;
                        inward = new Vector3(-0.17f, 0.58f, -0.79f); lateral = Vector3.right; break;   // subcostal four-chamber: from under the sternum, up through the liver into the heart
                    default: o = new Vector3(0.075f, 1.17f, 0.0f); inward = new Vector3(0.05f, 0.6f, -1f); lateral = Vector3.right; break;   // right subcostal, up under the ribs into the liver
                }
                inward.Normalize();
                if (!S.SkinAlong(o, -inward, out var skin, out _, 0.02f)) skin = o - inward * 0.12f;
                Vector3 lat = Vector3.ProjectOnPlane(lateral, inward).normalized;
                Probe.Pos = skin; Probe.Rot = Quaternion.LookRotation(inward, Vector3.Cross(inward, lat));
                m_SweepBase = Probe.Rot;
            }

            public override void PropGrabbed(VitProp p) { Sweep = false; }

            public override void PropMoved(VitProp p)
            {
                // The probe keeps to the skin: its face snaps onto the nearest skin when within 2.5 cm and pointing in.
                var skin = S.SkinNearest(p.Pos, out var n);
                if (Vector3.Distance(p.Pos, skin) * S.BodyScale < 0.025f && Vector3.Dot(p.Rot * Vector3.forward, -n) > 0.3f) p.Pos = skin;
                State = ""; m_SweepBase = p.Rot;
            }
            public override void PropReleased(VitProp p) { PropMoved(p); }

            // 0.2.48 (owner: "a soft touch noise of the sensor touching the skin ... and haptic feedback on the controller ... the
            // skin of the person, not other parts"): when the held probe's face meets tissue (the contact test below - the
            // tissue volume, so only the body's skin counts) a soft gel "touch" sounds from the probe and the holding hand gets
            // a gentle bump; lifting off, a lighter one. Sliding on the skin, a faint gel hiss and a fine buzz that grow with
            // the speed of the stroke. SOUND OFF silences it; tracked hands have no motor, so the sound carries it.
            static AudioClip s_Touch, s_Lift, s_Slide;
            AudioSource m_Gel, m_GelLoop;
            Vector3 m_LastProbe; bool m_HadProbe;
            void Touch(bool was, float dt)
            {
                if (!Probe.Held) { m_HadProbe = false; if (m_GelLoop != null) m_GelLoop.volume = 0f; return; }
                if (s_Touch == null)
                {
                    var rng = new System.Random(11); float lp = 0f, lp2 = 0f;
                    // touch: a damped low thump with a short soft (low-passed) noise - the gel meeting the skin
                    s_Touch = Tone("Probe touch", 0.12f, t => { lp += 0.08f * (((float)rng.NextDouble() * 2f - 1f) - lp); return 0.5f * Mathf.Sin(2f * Mathf.PI * 140f * t) * Mathf.Exp(-t / 0.025f) + 0.9f * lp * Mathf.Exp(-t / 0.03f); });
                    s_Lift = Tone("Probe lift", 0.07f, t => { lp2 += 0.15f * (((float)rng.NextDouble() * 2f - 1f) - lp2); return 0.6f * lp2 * Mathf.Exp(-t / 0.015f) + 0.15f * Mathf.Sin(2f * Mathf.PI * 420f * t) * Mathf.Exp(-t / 0.01f); });
                    float l3 = 0f; s_Slide = Tone("Probe slide", 1.0f, t => { l3 += 0.05f * (((float)rng.NextDouble() * 2f - 1f) - l3); return 0.8f * l3 * (1f + 0.3f * Mathf.Sin(2f * Mathf.PI * 7f * t)); });
                }
                if (m_Gel == null)
                {
                    var go = new GameObject("Probe sound"); m_Gel = go.AddComponent<AudioSource>();
                    m_Gel.playOnAwake = false; m_Gel.spatialBlend = 0.8f; m_Gel.minDistance = 0.2f; m_Gel.maxDistance = 3f;
                    m_GelLoop = go.AddComponent<AudioSource>();
                    m_GelLoop.clip = s_Slide; m_GelLoop.loop = true; m_GelLoop.volume = 0f; m_GelLoop.spatialBlend = 0.8f; m_GelLoop.minDistance = 0.2f; m_GelLoop.maxDistance = 3f; m_GelLoop.Play();
                }
                var node = Probe.HeldLeft ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand;
                Vector3 world = S.BodyT.TransformPoint(Probe.Pos);
                m_Gel.transform.position = world;
                bool sound = !S.m_Muted;
                if (m_Contact && !was) { if (sound) m_Gel.PlayOneShot(s_Touch, 0.9f); S.Hands?.Impulse(node, 0.35f, 0.045f); }
                else if (!m_Contact && was) { if (sound) m_Gel.PlayOneShot(s_Lift, 0.5f); S.Hands?.Impulse(node, 0.12f, 0.02f); }
                float speed = m_HadProbe && dt > 0f ? Vector3.Distance(Probe.Pos, m_LastProbe) * S.BodyScale / dt : 0f;   // metres a second, as felt
                m_LastProbe = Probe.Pos; m_HadProbe = true;
                float slide = m_Contact ? Mathf.Clamp01(speed / 0.25f) : 0f;
                m_GelLoop.volume = sound ? Mathf.Lerp(m_GelLoop.volume, 0.35f * slide, 0.3f) : 0f;
                if (slide > 0.05f) S.Hands?.Impulse(node, 0.05f + 0.15f * slide, 0.03f);
            }

            /// <summary>On the skin when what lies 4 mm in front of the face is tissue, not air.</summary>
            void UpdateContact()
            {
                Vector3 f = Probe.Pos + Probe.Rot * new Vector3(0f, 0f, 0.004f);
                m_Contact = Ready ? MaterialAt(f) != 0 : true;
            }

            public override void Tick(float dt, double t)
            {
                if (!string.IsNullOrEmpty(State) && State != m_Placed && (Array.IndexOf(Places, State) >= 0 || State == "sweep") && !Probe.Held) Place(State);
                if (Sweep && !Probe.Held)
                {
                    // Rock the probe about its own long edge: the fan sweeps through 50 degrees, slice after slice.
                    m_SweepT += dt;
                    Probe.Rot = m_SweepBase * Quaternion.AngleAxis(25f * Mathf.Sin(m_SweepT * 2f * Mathf.PI / 6f), Vector3.right);
                }
                bool was = m_Contact;
                UpdateContact();
                Touch(was, dt);
                if (Record && m_Contact && Ready) Cover();
                if ((m_Frame++ & 1) == 0 && Ready) Render();
                if (m_CovDirty && (m_Frame & 3) == 0 && m_Cov != null) { m_Cov.SetPixelData(m_CovBytes, 0); m_Cov.Apply(false, false); m_CovDirty = false; }
                if (!Ready) m_Seen = "loading the tissue volume";
            }
            string m_Placed = "liver";

            void Render()
            {
                var probeToBody = Matrix4x4.TRS(Probe.Pos, Probe.Rot, Vector3.one);
                m_Scan.SetTexture("_Vol", s_EchoVol);
                m_Scan.SetVector("_VolOrigin", s_EchoOrigin); m_Scan.SetVector("_VolSize", new Vector4(s_EchoN.x, s_EchoN.y, s_EchoN.z, 0));
                m_Scan.SetFloat("_Rc", Rc); m_Scan.SetFloat("_Half", Half); m_Scan.SetFloat("_Depth", Depth);
                m_Scan.SetFloat("_Contact", m_Contact ? 1f : 0f); m_Scan.SetFloat("_Gain", Gain); m_Scan.SetFloat("_Debug", DebugKinds ? 1f : 0f);
                m_Scan.SetMatrix("_EchoProbeToBody", probeToBody);
                Graphics.Blit(null, m_Out, m_Scan);
                m_Seen = Throttled(6, Seen);
            }

            /// <summary>Mark the voxels (5 mm) the fan passes through this frame, a slice 5 mm thick.</summary>
            void Cover()
            {
                if (m_Cov == null)
                {
                    m_CovN = new Vector3Int((s_EchoN.x + 1) / 2, (s_EchoN.y + 1) / 2, (s_EchoN.z + 1) / 2);
                    m_CovBytes = new byte[m_CovN.x * m_CovN.y * m_CovN.z];
                    m_Cov = new Texture3D(m_CovN.x, m_CovN.y, m_CovN.z, TextureFormat.R8, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Echo coverage" };
                    m_CovMin = new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue); m_CovMax = new Vector3Int(int.MinValue, int.MinValue, int.MinValue);
                }
                float cell = s_EchoOrigin.w * 2f;
                for (float r = Rc; r <= Rc + Depth; r += 0.004f)
                {
                    float dth = 0.004f / r;
                    for (float th = -Half; th <= Half; th += dth)
                        for (int e = -1; e <= 1; e++)
                        {
                            Vector3 pl = new Vector3(Mathf.Sin(th) * r, e * 0.0022f, Mathf.Cos(th) * r - Rc);
                            Vector3 g = (Probe.Pos + Probe.Rot * pl - (Vector3)s_EchoOrigin) / cell;
                            int x = Mathf.FloorToInt(g.x), y = Mathf.FloorToInt(g.y), z = Mathf.FloorToInt(g.z);
                            if (x < 0 || y < 0 || z < 0 || x >= m_CovN.x || y >= m_CovN.y || z >= m_CovN.z) continue;
                            int i = (z * m_CovN.y + y) * m_CovN.x + x;
                            if (m_CovBytes[i] != 0) continue;
                            m_CovBytes[i] = 255; m_CovDirty = true; m_Covered++;
                            m_CovMin = Vector3Int.Min(m_CovMin, new Vector3Int(x, y, z)); m_CovMax = Vector3Int.Max(m_CovMax, new Vector3Int(x, y, z));
                        }
                }
            }

            public void ClearCoverage()
            {
                if (m_CovBytes == null) return;
                Array.Clear(m_CovBytes, 0, m_CovBytes.Length); m_CovDirty = true; m_Covered = 0;
                m_CovMin = new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue); m_CovMax = new Vector3Int(int.MinValue, int.MinValue, int.MinValue);
            }
            public int Covered => m_Covered;

            /// <summary>What lies under the probe (from the volume, along its centre line), for the status line.</summary>
            string Seen()
            {
                if (!m_Contact) return "no contact: put the probe back on the skin";
                string[] names = { "air", "skin", "fat", "soft tissue", "muscle", "liver", "spleen", "kidney", "pancreas", "blood", "urine", "heart wall", "bone", "cartilage", "lung", "bowel gas", "bowel", "nerve", "fascia", "gland", "lymph node" };
                var seen = new List<string>(); int last = -1;
                for (float d = 0.01f; d < Depth; d += 0.004f)
                {
                    int m = MaterialAt(Probe.Pos + Probe.Rot * new Vector3(0f, 0f, d));
                    if (m == last || m <= 4 || m == 18) { last = m; continue; }
                    last = m; string n = $"{names[Mathf.Clamp(m, 0, names.Length - 1)]} {d * 100f:0} cm";
                    if (seen.Count < 4) seen.Add(n);
                }
                return seen.Count == 0 ? "skin, fat and muscle" : string.Join(", ", seen);
            }

            public override void BuildImage(AnatomyCubeMenu m, float y)
            {
                var back = m.Quad("Ultrasound back", new Vector3(-MonW / 2 + 0.012f + ImageSize.x / 2, y, -0.0048f), ImageSize, new Color(0f, 0f, 0f, 0.92f));
                var q = m.Quad("Ultrasound picture", new Vector3(-MonW / 2 + 0.012f + ImageSize.x / 2, y, -0.0055f), ImageSize, Color.white);
                q.sharedMaterial = ImageMat;
                float x = -MonW / 2 + 0.012f + ImageSize.x + 0.012f + 0.125f;
                m_Info = HoloFactory.Label(m.transform, "", new Vector3(x, y, -0.006f), 0.015f, Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(0.25f, ImageSize.y));
                m_Info.enableAutoSizing = true; m_Info.fontSizeMin = 7f; m_Info.fontSizeMax = 15f; m_Info.richText = true; m_Info.textWrappingMode = TextWrappingModes.Normal;
                m_Info.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                for (int k = 0; k <= 3; k++)   // depth marks every 5 cm
                {
                    float frac = (k * 0.05f + Rc * (1f - Mathf.Cos(Half))) / (Depth + Rc * (1f - Mathf.Cos(Half)));
                    HoloFactory.Label(m.transform, $"{k * 5}", new Vector3(-MonW / 2 + 0.006f, y + ImageSize.y / 2 - frac * ImageSize.y, -0.006f), 0.005f, new Color(.7f, .8f, .9f), TextAlignmentOptions.Center, new Vector2(0.01f, 0.01f));
                }
            }
            TextMeshPro m_Info;

            public override string Subtitle() => Throttled(1, () => "3.5 MHz convex probe, 15 cm deep   |   an echo from 10 cm returns after 0.13 ms   |   about 30 pictures a second");
            public override string SideText() => Throttled(7, () => StatusText() +
                "\n<b>B-MODE</b>: brightness is echo strength. White: bone, air, fibrous sheets. Grey: organs and muscle. Black: blood and urine." +
                "\nBehind bone or air a shadow; behind fluid brighter; under air repeating lines." +
                (m_Covered > 0 ? $"\n<color=#9FE8FF>3D: {m_Covered * 0.125f:0} ml swept - the hologram above the monitor</color>" : ""));
            public override string StatusText() => Throttled(2, () => (m_Contact ? "<color=#9FFFB0>ON THE SKIN</color>" : "<color=#FF9966>NO CONTACT: air under the probe - sound cannot cross it</color>") + "   below it: " + m_Seen);


            public override string[] ReviewPlaces() => new[] { "liver", "aorta", "bladder", "lung", "heart", "sweep" };
            public override Vector3 Focus() => Probe.Pos + Probe.Rot * new Vector3(0f, 0f, 0.06f);
            public override Vector3 CloseView() => Probe.Rot * new Vector3(0f, 0.34f, -0.12f) + new Vector3(0f, 0.08f, 0f);
            public override string Report() => $"state {State} contact {m_Contact} covered {m_Covered} probe {Probe.Pos} fwd {Probe.Rot * Vector3.forward} seen {m_Seen}";
            public bool Contact => m_Contact; public RenderTexture Picture => m_Out;

            public override void Draw(Matrix4x4 body2world)
            {
                if (m_Info != null) m_Info.text = Throttled(3, () => (m_Contact ? "<color=#9FFFB0>ON THE SKIN</color>" : "<color=#FF9966>NO CONTACT</color>") +
                    (m_Covered > 0 ? $"\n<color=#9FE8FF>3D  {m_Covered * 0.125f:0} ml</color>" : ""));
                DrawProps(body2world);
                var m = body2world * Matrix4x4.TRS(Probe.Pos, Probe.Rot, Vector3.one);
                if (FanInBody && m_Contact && Ready) { S.VitRender(m_FanMat, m_Fan, m); Tris += 400; }
                DrawHologram(body2world);
                Glow.Clear();
                if (m_Contact)
                {
                    // The sound pulse: an arc running out through the fan.
                    float u = Mathf.Repeat((float)S.VitalsTime * 2.2f, 1f), r = Rc + u * Depth;
                    for (int s = 0; s < 16; s++)
                    {
                        float a0 = Mathf.Lerp(-Half, Half, s / 16f), a1 = Mathf.Lerp(-Half, Half, (s + 1) / 16f);
                        Glow.Line(Probe.Pos + Probe.Rot * new Vector3(Mathf.Sin(a0) * r, 0f, Mathf.Cos(a0) * r - Rc), Probe.Pos + Probe.Rot * new Vector3(Mathf.Sin(a1) * r, 0f, Mathf.Cos(a1) * r - Rc), new Color(0.6f, 0.9f, 1f, 0.3f * (1f - u)), 0.0015f);
                    }
                }
                DrawGlow(body2world, false);
                var cam = Camera.main;
                if (cam != null && m_Label != null)
                {
                    Vector3 lp = body2world.MultiplyPoint3x4(Probe.Pos + Probe.Rot * new Vector3(0.06f, 0.0f, -0.08f));
                    m_Label.transform.SetPositionAndRotation(lp, Quaternion.LookRotation(lp - cam.transform.position, Vector3.up));
                    m_Label.text = "<color=#BFE8FF>PROBE</color>  <size=75%>grab to slide it on the skin";
                }
            }

            /// <summary>The swept volume as a hologram above the monitor, turning slowly, 1.5x life size.</summary>
            void DrawHologram(Matrix4x4 body2world)
            {
                var mon = S.VitalsMonitor;
                bool show = m_Cov != null && m_Covered > 20 && mon != null && Ready;
                if (m_HoloLabel != null) m_HoloLabel.gameObject.SetActive(show);
                if (!show) return;
                Vector3 a = new Vector3(m_CovMin.x, m_CovMin.y, m_CovMin.z), b = new Vector3(m_CovMax.x + 1, m_CovMax.y + 1, m_CovMax.z + 1);
                Vector3 n = new Vector3(m_CovN.x, m_CovN.y, m_CovN.z);
                Vector3 uMin = new Vector3(a.x / n.x, a.y / n.y, a.z / n.z), uMax = new Vector3(b.x / n.x, b.y / n.y, b.z / n.z);
                Vector3 sizeM = Vector3.Scale(b - a, Vector3.one * s_EchoOrigin.w * 2f) * 1.5f * S.BodyScale;
                float big = Mathf.Max(sizeM.x, Mathf.Max(sizeM.y, sizeM.z)); if (big > 0.32f) sizeM *= 0.32f / big;
                Vector3 at = mon.transform.position + Vector3.up * (mon.GlassHeight * 0.5f + Mathf.Max(sizeM.y, 0.08f) * 0.5f + 0.06f);
                Quaternion rot = S.BodyT.rotation * Quaternion.Euler(0f, Mathf.Sin(S.Now * 0.35f) * 35f, 0f);
                m_HoloMat.SetTexture("_Vol", s_EchoVol); m_HoloMat.SetTexture("_Cov", m_Cov);
                m_HoloMat.SetVector("_VolSize", new Vector4(s_EchoN.x, s_EchoN.y, s_EchoN.z, 0)); m_HoloMat.SetVector("_CovSize", new Vector4(m_CovN.x, m_CovN.y, m_CovN.z, 0));
                m_HoloMat.SetVector("_RegionMin", uMin); m_HoloMat.SetVector("_RegionMax", uMax);
                S.VitRender(m_HoloMat, m_Cube, Matrix4x4.TRS(at, rot, sizeM));
                Tris += 12;
                // Its frame: the box's edges, faint.
                Glow.Clear();
                var cam = Camera.main;
                if (cam != null)
                {
                    Vector3 lp = at + Vector3.up * (sizeM.y * 0.5f + 0.03f) - cam.transform.right * 0.08f;
                    m_HoloLabel.transform.SetPositionAndRotation(lp, Quaternion.LookRotation(lp - cam.transform.position, Vector3.up));
                    m_HoloLabel.text = $"<color=#9FE8FF>3D FROM THE SWEEP</color>  <size=75%>{m_Covered * 0.125f:0} ml\n<color=#FF6060>blood</color>  <color=#FFD040>urine, bile</color>  <color=#FFFFFF>bone</color>  <alpha=#AA>tissue haze";
                }
            }

            /// <summary>The fan in probe space (x across, z down), its picture mapped as the scan converter writes it.</summary>
            static Mesh FanMesh()
            {
                const int A = 24, R = 8;
                var v = new List<Vector3>(); var uv = new List<Vector2>(); var idx = new List<int>();
                float wImg = 2f * (Rc + Depth) * Mathf.Sin(Half), zTop = -Rc * (1f - Mathf.Cos(Half));
                for (int i = 0; i <= R; i++)
                    for (int j = 0; j <= A; j++)
                    {
                        float r = Rc + Depth * i / R, th = Mathf.Lerp(-Half, Half, j / (float)A);
                        float x = Mathf.Sin(th) * r, z = Mathf.Cos(th) * r - Rc;
                        v.Add(new Vector3(x, 0f, z)); uv.Add(new Vector2(x / wImg + 0.5f, 1f - (z - zTop) / (Depth - zTop)));
                    }
                for (int i = 0; i < R; i++) for (int j = 0; j < A; j++)
                {
                    int a = i * (A + 1) + j, b = a + A + 1;
                    idx.Add(a); idx.Add(b); idx.Add(a + 1); idx.Add(a + 1); idx.Add(b); idx.Add(b + 1);
                }
                var m = new Mesh { name = "Echo fan" }; m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(idx, 0); m.RecalculateBounds(); return m;
            }

            static Mesh CubeMesh()
            {
                var v = new Vector3[8]; for (int i = 0; i < 8; i++) v[i] = new Vector3((i & 1) - 0.5f, ((i >> 1) & 1) - 0.5f, ((i >> 2) & 1) - 0.5f);
                int[] t = { 0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5 };
                var m = new Mesh { name = "Hologram box" }; m.vertices = v; m.triangles = t; m.bounds = new Bounds(Vector3.zero, Vector3.one); return m;
            }

            static Mesh ProbeMesh(out int tris)
            {
                var b = new VitMeshBuilder();
                var body = new Color(0.82f, 0.84f, 0.88f, 1f);
                b.Box(new Vector3(0f, 0f, -0.075f), new Vector3(0.032f, 0.02f, 0.09f), Quaternion.identity, body);   // handle
                b.Box(new Vector3(0f, 0f, -0.018f), new Vector3(0.056f, 0.024f, 0.03f), Quaternion.identity, body);   // head
                b.Box(new Vector3(0f, 0f, -0.002f), new Vector3(0.052f, 0.02f, 0.006f), Quaternion.identity, new Color(0.25f, 0.27f, 0.3f, 1f));   // the transducer face
                b.Box(new Vector3(0f, 0f, -0.125f), new Vector3(0.01f, 0.01f, 0.02f), Quaternion.identity, new Color(0.2f, 0.2f, 0.22f, 1f));   // cable
                return b.Build("Ultrasound probe", out tris);
            }
        }
    }
}
