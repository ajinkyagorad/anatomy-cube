using System;
using System.Collections.Generic;
using TMPro;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// SENSORS: the non-contact THERMAL CAMERA that counts breaths from the nose (owner: "it looks at the nose area, and based on
    /// when the person breathes in and out it gives a signal ... down to how the air cools the nostrils, the angle the camera
    /// looks from, the air going into the lungs, the oxygen ... the diaphragm ... the brain, the autonomous breathing ... the
    /// same air ... is warm air now ... the user can place the thermal camera ... it will show what the camera is expected to
    /// see, the temperature change and drop at different angles").
    ///
    /// The chain, one breath (15 a minute, 4 s): the medulla's rhythm generator fires a ramp of activity (drive) for about
    /// 1.6 s -> the phrenic nerves -> the diaphragm contracts -> the lungs fill (volume, a smooth rise) -> air flows in through
    /// the nostrils at room temperature -> it takes heat from the skin of the nostril rims -> the drive stops, the lungs recoil
    /// -> air that the lungs warmed to 37 C, and the nose cooled a little on the way out, leaves at about 34.5 C -> the rims
    /// warm again. The rim temperature is a first-order heat balance with the air (stronger the faster it flows) and with the
    /// blood under the skin; its periodic steady state is solved per setting (rate, room, mouth, held breath).
    ///
    /// The camera is a real render: the face's skin chunks drawn from the camera's own pose into 160 x 120 pixels of apparent
    /// temperature (Anatomy/CubeThermalMeasure: skin temperature model, emissivity falling at grazing angles, the room it
    /// reflects, 50 mK noise). The signal is the mean of a box of pixels around the nostrils, read back from the GPU - so
    /// distance (pixels mixing nostril and cheek), angle (emissivity, and the nose tip hiding the rims from above) and the room
    /// all change it the way they would in life.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        internal sealed class BreathLab : VitalsLab
        {
            public BreathLab(AnatomyCubeSection s) : base(s) { }
            public override string Id => "thermal";
            public override string Title => "THERMAL CAMERA  -  BREATHING";
            public override float Cycle => 60f / Rate;
            public override string LiveHint => "grab the thermal camera (trigger or grip) and move it round the face: the yellow trace is what it measures";
            
            // ---- settings ----
            public float Rate = 15f;     // breaths a minute
            public float TRoom = 22f;
            public bool Hold, Mouth, SkinView = true; public int Palette;
            const float Ti = 0.4f;       // inspiration: 40 % of the breath (I:E about 1:1.5)
            const float Vt = 0.5f;       // tidal volume, litres
            const float TExhaled = 34.6f;   // breath at the nostrils on the way out
            float m_TRest;               // the rims with no airflow (the face model there)

            // ---- the face (body space) ----
            Vector3 m_NarL, m_NarR, m_NarC, m_NarDir, m_Lip, m_MouthPt;
            readonly Vector4[] m_Hot = new Vector4[12], m_HotR = new Vector4[12];
            int m_HotCount; Vector3 m_HairN; float m_HairW;
            Bounds m_FaceRegion;

            // ---- the periodic steady state over one breath ----
            const int LUT = 256;
            readonly float[] m_NoseT = new float[LUT], m_LipT = new float[LUT], m_MouthT = new float[LUT];
            float m_LutRate = -1f, m_LutRoom = -1f; bool m_LutHold, m_LutMouth;

            // ---- the camera ----
            public VitProp Cam;
            const int W = 160, H = 120; const float HFov = 57f, Netd = 0.05f;
            RenderTexture m_RT, m_DepthRT; CommandBuffer m_Cmd; Material m_Measure, m_SkinMat;
            readonly List<(Mesh mesh, Matrix4x4 m, int tris)> m_FaceChunks = new List<(Mesh, Matrix4x4, int)>();
            bool m_Pending; int m_Frame;
            RectInt m_Roi; bool m_RoiOk; string m_RoiWhy = "";
            float m_Measured = float.NaN, m_Angle, m_Dist;
            int m_RoiPx;
            readonly List<Vector2> m_History = new List<Vector2>();   // (phys t, measured) for the rate estimate
            float m_EstRate = float.NaN, m_P2P = float.NaN;
            Renderer[] m_RoiQuads; Vector3 m_ImgCentre; Vector2 m_ImgSize;
            VitTrace m_CamTrace;

            // ---- airflow ----
            readonly List<Vector3> m_PathA = new List<Vector3>();   // inside: nostril .. carina (shared)
            readonly List<Vector3>[] m_Lobes = new List<Vector3>[5];
            float m_PathLenA; readonly float[] m_LobeLen = new float[5];
            const int Particles = 300;
            TextMeshPro m_AlvLabel, m_RoiLabel;
            Vector3 m_AlvAt, m_LungR;

            public override void Begin()
            {
                Scope.Window = 10.0;
                // The face from the atlas: nostrils under the alar cartilages, snapped to the skin.
                var alarR = S.Centroid("Major alar cartilage.r", new Vector3(0.0078f, 1.5547f, 0.1002f));
                var alarL = S.Centroid("Major alar cartilage.l", new Vector3(-0.0078f, 1.5547f, 0.1002f));
                m_NarR = S.SkinNearest(alarR + new Vector3(0.002f, -0.008f, 0.004f), out _);
                m_NarL = S.SkinNearest(alarL + new Vector3(-0.002f, -0.008f, 0.004f), out _);
                m_NarC = (m_NarL + m_NarR) * 0.5f;
                m_NarDir = new Vector3(0f, -0.62f, 0.78f).normalized;   // the nostrils open down and forward
                m_Lip = S.SkinNearest(m_NarC + new Vector3(0f, -0.016f, 0.004f), out _);
                var mouth = S.Centroid("Orbicularis oris muscle.r", m_NarC + new Vector3(0f, -0.03f, -0.005f));
                m_MouthPt = S.SkinNearest(new Vector3(0f, mouth.y, mouth.z + 0.02f), out _);
                var eyeR = S.Centroid("Anterior segment of eyeball.r", new Vector3(0.031f, 1.591f, 0.0716f));
                var eyeL = S.Centroid("Anterior segment of eyeball.l", new Vector3(-0.031f, 1.591f, 0.0716f));
                var tip = S.SkinNearest(m_NarC + new Vector3(0f, 0.004f, 0.02f), out _);
                m_HotCount = 0;
                void Hot(Vector3 p, float dT, float r) { m_Hot[m_HotCount] = new Vector4(p.x, p.y, p.z, dT); m_HotR[m_HotCount] = new Vector4(r, 0, 0, 0); m_HotCount++; }
                // Inner corners of the eyes: the warmest skin of the face (blood close under thin skin).
                Hot(new Vector3(eyeR.x * 0.52f, eyeR.y - 0.002f, eyeR.z + 0.004f), 1.8f, 0.011f);
                Hot(new Vector3(eyeL.x * 0.52f, eyeL.y - 0.002f, eyeL.z + 0.004f), 1.8f, 0.011f);
                Hot(tip, -3.0f, 0.017f);                                                  // the nose tip: cool (it sticks out)
                Hot(new Vector3(0f, eyeR.y + 0.05f, eyeR.z + 0.02f), 0.4f, 0.04f);       // forehead
                Hot(new Vector3(eyeR.x * 1.5f, m_NarC.y - 0.005f, eyeR.z), -1.4f, 0.026f);   // cheeks
                Hot(new Vector3(eyeL.x * 1.5f, m_NarC.y - 0.005f, eyeL.z), -1.4f, 0.026f);
                Hot(new Vector3(0f, m_NarC.y - 0.1f, m_NarC.z - 0.06f), 0.6f, 0.035f);   // neck (large vessels)
                Hot(new Vector3(0.074f, eyeR.y - 0.012f, eyeR.z - 0.07f), -3.0f, 0.022f);  // ears: thin, far from the core, cool
                Hot(new Vector3(-0.074f, eyeL.y - 0.012f, eyeL.z - 0.07f), -3.0f, 0.022f);
                // The hairline: from the top of the forehead down to the nape. Above and behind it is hair.
                Vector3 hf = new Vector3(0f, eyeR.y + 0.075f, eyeR.z + 0.01f), hb = new Vector3(0f, eyeR.y - 0.05f, eyeR.z - 0.15f);
                Vector3 hd = hb - hf; m_HairN = new Vector3(0f, -hd.z, hd.y).normalized; if (m_HairN.y < 0f) m_HairN = -m_HairN;
                m_HairW = Vector3.Dot(hf, m_HairN);
                m_TRest = BaseTemp(m_NarC);
                m_FaceRegion = new Bounds(new Vector3(0f, 1.6f, 0.08f), new Vector3(0.2f, 0.32f, 0.16f));

                // The camera: 40 cm in front of the face and 12 cm below the nostrils, looking up at them.
                Cam = new VitProp { Name = "thermal camera", Grabbable = true, GrabRadius = 0.06f };
                Cam.Mesh = CameraMesh(out Cam.Tris);
                Props.Add(Cam);
                Preset("BELOW");

                // The picture: the sensor's pixels.
                m_RT = new RenderTexture(W, H, 0, RenderTextureFormat.RHalf) { name = "Thermal sensor", filterMode = FilterMode.Point };
                m_DepthRT = new RenderTexture(W, H, 24, RenderTextureFormat.Depth) { name = "Thermal depth" };
                m_RT.Create(); m_DepthRT.Create();
                m_Measure = new Material(Shader.Find("Anatomy/CubeThermalMeasure")) { name = "Thermal measure" };
                m_Cmd = new CommandBuffer { name = "Thermal camera" };
                ImageMat = new Material(Shader.Find("Anatomy/CubeVitalsImage")) { name = "Thermal image" };
                ImageMat.SetTexture("_MainTex", m_RT); ImageMat.SetFloat("_Mode", 0f);
                ImageSize = new Vector2(0.2f, 0.15f);
                m_SkinMat = new Material(Shader.Find("Anatomy/CubeVitalsSkin")) { name = "Thermal skin" };
                m_SkinMat.SetFloat("_Mode", 0f); m_SkinMat.SetFloat("_Alpha", 0.9f);

                // The traces: the chain from the brainstem to the camera, on one time base.
                m_CamTrace = Scope.Add("BREATHING\n<size=70%>both nostrils", new Color(1f, .9f, .3f), m_TRest - 2.6f, m_TRest + 0.8f, null, "C");
                m_NosTrace[0] = Scope.Add("L NOSTRIL", NosCol[0], m_TRest - 2.6f, m_TRest + 0.8f, null, "C");
                m_NosTrace[1] = Scope.Add("R NOSTRIL", NosCol[1], m_TRest - 2.6f, m_TRest + 0.8f, null, "C");
                BuildAirways();
                Solve();
                Controls.Add(new LabControl { Label = () => "VIEW " + (string.IsNullOrEmpty(m_Preset) ? "YOURS" : m_Preset), Click = () => Preset(Views[(Array.IndexOf(Views, m_Preset) + 1) % Views.Length]) });
                Controls.Add(new LabControl { Label = () => $"ROOM {TRoom:0} C", Click = () => TRoom = TRoom < 20f ? 22f : TRoom < 25f ? 28f : TRoom < 30f ? 33f : 18f });
                Controls.Add(new LabControl { Label = () => "HOLD BREATH", Click = () => Hold = !Hold, On = () => Hold });
                Controls.Add(new LabControl { Label = () => "THERMAL SKIN", Click = () => SkinView = !SkinView, On = () => SkinView });
            }

            public override void End()
            {
                if (m_RT != null) { m_RT.Release(); UnityEngine.Object.Destroy(m_RT); }
                if (m_DepthRT != null) { m_DepthRT.Release(); UnityEngine.Object.Destroy(m_DepthRT); }
                m_Cmd?.Release();
                foreach (var o in new UnityEngine.Object[] { m_Measure, m_SkinMat, ImageMat, Cam?.Mesh }) if (o != null) UnityEngine.Object.Destroy(o);
                if (m_AlvLabel != null) UnityEngine.Object.Destroy(m_AlvLabel.gameObject);
                if (m_RoiLabel != null) UnityEngine.Object.Destroy(m_RoiLabel.gameObject);
            }

            // ---- physiology of one breath (p = phase 0..1) -----------------------------------

            float PhaseOf(double t) => (float)(t / Cycle - Math.Floor(t / Cycle));

            /// <summary>The medulla's inspiratory drive: an augmenting ramp, a brief post-inspiratory tail, silence.</summary>
            public float Drive(float p)
            {
                if (Hold) return 0f;
                if (p < Ti) return 0.3f + 0.7f * Mathf.Pow(p / Ti, 0.8f);
                return 0.35f * Mathf.Exp(-(p - Ti) / 0.05f);
            }

            /// <summary>The diaphragm follows the drive (the phrenic nerve and the muscle's own twitch smooth it).</summary>
            public float Diaphragm(float p)
            {
                if (Hold) return 0.35f;   // held: the breath kept in by a steady contraction
                if (p < Ti) return Mathf.Pow(Mathf.Sin(p / Ti * Mathf.PI * 0.5f), 1.3f);
                return Mathf.Exp(-(p - Ti) / 0.09f);
            }

            /// <summary>Lung volume above the resting volume (litres): a smooth fill, then passive recoil.</summary>
            public float Volume(float p)
            {
                if (Hold) return Vt * 0.6f;
                if (p < Ti) return Vt * (1f - Mathf.Cos(Mathf.PI * p / Ti)) * 0.5f;
                float s = (p - Ti) / (1f - Ti);
                float g = Mathf.Exp(-Mathf.Pow(s / 0.32f, 1.6f)), g1 = Mathf.Exp(-Mathf.Pow(1f / 0.32f, 1.6f));
                return Vt * (g - g1) / (1f - g1);
            }

            /// <summary>Airflow through the airway, litres a second (in positive).</summary>
            public float Flow(float p)
            {
                const float dp = 0.002f;
                float a = Volume(Mathf.Repeat(p - dp, 1f)), b = Volume(Mathf.Repeat(p + dp, 1f));
                if (p < dp || Mathf.Abs(p - Ti) < dp) { a = Volume(Mathf.Max(p - dp, 0f)); b = Volume(Mathf.Min(p + dp, 0.9999f)); }
                return (b - a) / (2f * dp * Cycle);
            }

            float NasalFlow(float p) => Mouth ? 0f : Flow(p);

            /// <summary>
            /// The rim and lip temperatures over one breath, solved to their periodic steady state: each a heat balance
            /// between the air passing (rate proportional to the flow) and the blood under the skin (time constant 3 s).
            /// </summary>
            void Solve()
            {
                if (m_LutRate == Rate && m_LutRoom == TRoom && m_LutHold == Hold && m_LutMouth == Mouth) return;
                m_LutRate = Rate; m_LutRoom = TRoom; m_LutHold = Hold; m_LutMouth = Mouth;
                float T = Cycle, dt = T / LUT;
                float tn = m_TRest, tl = m_TRest, tm = 0f;
                const float kAir = 0.42f, tauBlood = 2.6f, kLip = 0.16f, tauLip = 4.0f;
                for (int cyc = 0; cyc < 12; cyc++)
                    for (int i = 0; i < LUT; i++)
                    {
                        float p = i / (float)LUT;
                        float q = NasalFlow(p), qm = Mouth ? Flow(p) : 0f;
                        float tAir = q > 0f ? TRoom : TExhaled;
                        tn += dt * ((tAir - tn) * kAir * Mathf.Abs(q) / 0.5f + (m_TRest - tn) / tauBlood);
                        tl += dt * ((TExhaled - tl) * kLip * Mathf.Max(-q, 0f) / 0.5f + (m_TRest - tl) / tauLip);
                        float tAirM = qm > 0f ? TRoom : TExhaled;
                        tm += dt * ((tAirM - m_TRest - tm) * kAir * Mathf.Abs(qm) / 0.5f - tm / tauBlood);
                        if (cyc == 11) { m_NoseT[i] = tn; m_LipT[i] = tl; m_MouthT[i] = tm; }
                    }
            }

            public float NoseAt(float p) => Lut(m_NoseT, p);
            float Lut(float[] a, float p) { float x = Mathf.Repeat(p, 1f) * LUT; int i = (int)x; float f = x - i; return Mathf.Lerp(a[i % LUT], a[(i + 1) % LUT], f); }

            // The face model on the CPU (the same sum as CubeVitals.hlsl, without the airflow terms).
            float BaseTemp(Vector3 p)
            {
                float t = 34.0f;
                for (int k = 0; k < m_HotCount; k++)
                {
                    Vector3 d = p - (Vector3)m_Hot[k]; float r = m_HotR[k].x;
                    t += m_Hot[k].w * Mathf.Exp(-d.sqrMagnitude / (r * r));
                }
                return t;
            }

            // ---- per frame --------------------------------------------------------------------

            public override void Tick(float dt, double t)
            {
                Solve();
                Scope.Window = 10.0;
                float p = PhaseOf(t);
                // The face uniforms (the thermal render, the skin in the world).
                Shader.SetGlobalVectorArray("_VitHot", m_Hot); Shader.SetGlobalVectorArray("_VitHotR", m_HotR);
                Shader.SetGlobalFloat("_VitHotCount", m_HotCount); Shader.SetGlobalFloat("_VitTBase", 34f);
                Shader.SetGlobalVector("_VitHair", new Vector4(m_HairN.x, m_HairN.y, m_HairN.z, m_HairW)); Shader.SetGlobalFloat("_VitTHair", Mathf.Lerp(TRoom, 34f, 0.45f));
                Shader.SetGlobalVectorArray("_VitNares", new[] { new Vector4(m_NarL.x, m_NarL.y, m_NarL.z, 0.0072f), new Vector4(m_NarR.x, m_NarR.y, m_NarR.z, 0.0072f) });
                Shader.SetGlobalFloat("_VitTNose", NoseAt(p)); Shader.SetGlobalFloat("_VitTNoseRest", m_TRest);
                Shader.SetGlobalVector("_VitLip", new Vector4(m_Lip.x, m_Lip.y, m_Lip.z, 0.009f)); Shader.SetGlobalFloat("_VitTLip", Lut(m_LipT, p));
                Shader.SetGlobalVector("_VitMouth", new Vector4(m_MouthPt.x, m_MouthPt.y, m_MouthPt.z, 0.012f)); Shader.SetGlobalFloat("_VitTMouth", Lut(m_MouthT, p));
                Shader.SetGlobalFloat("_VitTRoom", TRoom);
                float lo = Mathf.Clamp(TRoom + 6.5f, 28f, 32f), hi = 35.8f;   // auto range on a face, as the camera's own display would
                ImageMat.SetFloat("_TLow", lo); ImageMat.SetFloat("_THigh", hi); ImageMat.SetFloat("_Palette", Palette);
                m_SkinMat.SetFloat("_TLow", lo); m_SkinMat.SetFloat("_THigh", hi);
                // The sensor: 36 frames a second, read back without stalling.
                if ((m_Frame++ & 1) == 0) RenderCamera(t);
                Scope.RefreshText(tr => float.IsNaN(tr.Pushed) ? "<alpha=#88>--" : $"{tr.Pushed:0.0} C");
            }

            void RenderCamera(double t)
            {
                var body = S.BodyT;
                Matrix4x4 b2w = body.localToWorldMatrix;
                Vector3 camW = body.TransformPoint(Cam.Pos); Quaternion camR = body.rotation * Cam.Rot;
                var view = Matrix4x4.TRS(camW, camR, Vector3.one).inverse;
                view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * view;   // Unity view space looks down -Z
                var proj = Matrix4x4.Perspective(2f * Mathf.Atan(Mathf.Tan(HFov * 0.5f * Mathf.Deg2Rad) / ((float)W / H)) * Mathf.Rad2Deg, (float)W / H, 0.03f, 6f);
                var gpu = GL.GetGPUProjectionMatrix(proj, true);
                m_Measure.SetMatrix("_VitBodyToWorld", b2w);
                m_Measure.SetMatrix("_VitCamVP", gpu * view);
                m_Measure.SetVector("_VitCamPos", Cam.Pos);
                m_Measure.SetFloat("_VitFrame", Time.frameCount % 997); m_Measure.SetFloat("_VitNetd", Netd);
                S.VitSkinChunks(true, m_FaceRegion, m_FaceChunks);
                m_Cmd.Clear();
                m_Cmd.SetRenderTarget(new RenderTargetIdentifier(m_RT), new RenderTargetIdentifier(m_DepthRT));
                m_Cmd.ClearRenderTarget(true, true, new Color(-100f, 0, 0, 1));   // no skin: background
                foreach (var c in m_FaceChunks) m_Cmd.DrawMesh(c.mesh, c.m, m_Measure, 0, 0);
                Graphics.ExecuteCommandBuffer(m_Cmd);
                foreach (var c in m_FaceChunks) Tris += c.tris;

                // NOSTRIL DETECTOR: the face model says where each nostril should be; the software searches the picture around
                // that point for the opening - the coolest skin there - and reads a small box of pixels on it.
                var vp = proj * view;
                Vector3 toCam = Cam.Pos - m_NarC; m_Dist = toCam.magnitude * S.BodyScale;
                m_Angle = Vector3.Angle(m_NarDir, toCam);
                bool any = false;
                var expect = new Vector2[2]; var reach = new int[2];
                for (int n = 0; n < 2; n++)
                {
                    var c = n == 0 ? m_NarL : m_NarR;
                    Vector3 w = body.TransformPoint(c);
                    Vector4 h = vp * new Vector4(w.x, w.y, w.z, 1f);
                    expect[n] = new Vector2(-1f, -1f);
                    if (h.w <= 0.01f) continue;
                    float px = (h.x / h.w * 0.5f + 0.5f) * W, py = (h.y / h.w * 0.5f + 0.5f) * H;
                    if (px < 0f || py < 0f || px >= W || py >= H) continue;
                    expect[n] = new Vector2(px, py); any = true;
                    float mPx = 2f * Vector3.Distance(Cam.Pos, c) * S.BodyScale * Mathf.Tan(HFov * 0.5f * Mathf.Deg2Rad) / W;
                    reach[n] = Mathf.Clamp(Mathf.RoundToInt(0.005f / Mathf.Max(mPx, 1e-4f)), 1, 6);
                }
                m_MmPx = 2f * m_Dist * Mathf.Tan(HFov * 0.5f * Mathf.Deg2Rad) / W * 1000f;
                m_RoiOk = any;
                if (!any) { m_Found[0] = m_Found[1] = false; m_Measured = float.NaN; foreach (var tr in m_NosTrace) tr.Pushed = float.NaN; m_CamTrace.Pushed = float.NaN; PlaceMarkers(); return; }
                if (m_Pending || !SystemInfo.supportsAsyncGPUReadback) { if (!SystemInfo.supportsAsyncGPUReadback) ReadSync(t, expect, reach); return; }
                m_Pending = true; double at = t; int gen = m_Gen;
                AsyncGPUReadback.Request(m_RT, 0, r => { m_Pending = false; if (!r.hasError && m_RT != null && gen == m_Gen) Measure(r.GetData<ushort>(), expect, reach, at); });
            }

            Texture2D m_Sync;
            void ReadSync(double t, Vector2[] expect, int[] reach)
            {
                if (m_Sync == null) m_Sync = new Texture2D(W, H, TextureFormat.RHalf, false, true);
                var prev = RenderTexture.active; RenderTexture.active = m_RT;
                m_Sync.ReadPixels(new Rect(0, 0, W, H), 0, 0, false); m_Sync.Apply(false);
                RenderTexture.active = prev;
                Measure(m_Sync.GetPixelData<ushort>(0), expect, reach, t);
            }

            readonly bool[] m_Found = new bool[2]; readonly float[] m_Nos = { float.NaN, float.NaN };
            readonly Vector2Int[] m_Det = new Vector2Int[2]; readonly int[] m_Box = new int[2];
            readonly VitTrace[] m_NosTrace = new VitTrace[2];
            float m_MmPx;

            /// <summary>Find each nostril opening near where the face model expects it, and read its temperature.</summary>
            void Measure(NativeArray<ushort> px, Vector2[] expect, int[] reach, double t)
            {
                if (px.Length < W * H) return;
                bool top = SystemInfo.graphicsUVStartsAtTop;   // rows stored from the top on Vulkan / D3D / Metal
                float Px(int x, int y) { float v = Mathf.HalfToFloat(px[(top ? H - 1 - y : y) * W + x]); return v < -50f ? float.NaN : v + 30f; }
                int found = 0; float sum = 0f;
                for (int n = 0; n < 2; n++)
                {
                    m_Found[n] = false; m_Nos[n] = float.NaN;
                    if (expect[n].x < 0f) continue;
                    int ex = (int)expect[n].x, ey = (int)expect[n].y, r = reach[n];
                    float best = float.MaxValue; int bx = ex, by = ey;
                    for (int dy = -r; dy <= r; dy++)
                        for (int dx = -r; dx <= r; dx++)
                        {
                            int x = ex + dx, y = ey + dy; if (x < 0 || y < 0 || x >= W || y >= H) continue;
                            float v = Px(x, y); if (float.IsNaN(v)) continue;
                            if (x == 0 || y == 0 || x == W - 1 || y == H - 1 || float.IsNaN(Px(x - 1, y)) || float.IsNaN(Px(x + 1, y)) || float.IsNaN(Px(x, y - 1)) || float.IsNaN(Px(x, y + 1))) continue;   // the silhouette's edge
                            float score = v + 0.03f * (dx * dx + dy * dy) / r;   // the coolest spot, near where it should be
                            if (score < best) { best = score; bx = x; by = y; }
                        }
                    if (best == float.MaxValue) continue;
                    int b = r >= 3 ? 1 : 0; float s = 0f; int k = 0;
                    for (int dy = -b; dy <= b; dy++) for (int dx = -b; dx <= b; dx++)
                    {
                        int x = Mathf.Clamp(bx + dx, 0, W - 1), y = Mathf.Clamp(by + dy, 0, H - 1);
                        float v = Px(x, y); s += float.IsNaN(v) ? TRoom : v; k++;
                    }
                    m_Nos[n] = s / k; m_Found[n] = true; m_Det[n] = new Vector2Int(bx, by); m_Box[n] = 2 * b + 1;
                    found++; sum += m_Nos[n];
                }
                for (int n = 0; n < 2; n++) m_NosTrace[n].Pushed = m_Nos[n];
                m_Measured = found > 0 ? sum / found : float.NaN;
                m_CamTrace.Pushed = m_Measured;
                PlaceMarkers();
                if (found == 0) return;
                // Breathing rate from the camera alone: upward crossings of the signal's own mean.
                m_History.Add(new Vector2((float)t, m_Measured));
                while (m_History.Count > 0 && m_History[0].x < t - 4f * Cycle) m_History.RemoveAt(0);
                if (m_History.Count > 12 && m_History[m_History.Count - 1].x - m_History[0].x > 2.2f * Cycle)
                {
                    float mean = 0, mn = float.MaxValue, mx = float.MinValue;
                    foreach (var h in m_History) { mean += h.y; mn = Mathf.Min(mn, h.y); mx = Mathf.Max(mx, h.y); }
                    mean /= m_History.Count; m_P2P = mx - mn;
                    // A breath counts only when the signal goes clearly below and then clearly above its mean (hysteresis: noise
                    // and a slow trickle of samples cannot add breaths).
                    float first = -1f, last = -1f; int ups = 0; bool low = false; float band = 0.2f * m_P2P;
                    for (int i = 0; i < m_History.Count; i++)
                    {
                        float v = m_History[i].y;
                        if (v < mean - band) low = true;
                        else if (low && v > mean + band) { low = false; if (first < 0f) first = m_History[i].x; last = m_History[i].x; ups++; }
                    }
                    m_EstRate = m_P2P > 3f * Netd && ups >= 2 ? 60f * (ups - 1) / Mathf.Max(last - first, 1e-3f) : float.NaN;
                }
            }

            public override string Subtitle() => Throttled(1, () =>
                Hold ? "<color=#FFB37A>BREATH HELD: no airflow, the nostrils drift back to skin temperature</color>"
                     : $"160 x 120 px   |   {m_Dist:0.00} m: one pixel = {m_MmPx:0.0} mm   |   room {TRoom:0} C");
            public override string StatusText() => "";
            public override string SideText() => Throttled(7, () =>
            {
                string rate = float.IsNaN(m_EstRate) ? "--" : $"{m_EstRate:0}";
                string L = m_Found[0] ? $"{m_Nos[0]:0.0} C" : "not found", R = m_Found[1] ? $"{m_Nos[1]:0.0} C" : "not found";
                string why = !m_RoiOk ? "<color=#FF9966>the nostrils are out of the picture</color>" : m_Angle > 95f ? "<color=#FF9966>the nose hides the nostrils</color>" : m_Angle > 65f ? "<color=#FFE680>the nostrils are seen edge-on</color>" : m_MmPx > 9f ? "<color=#FFE680>a nostril is only a pixel or two</color>" : "<color=#9FFFB0>the nostrils are in view</color>";
                return $"<b>BREATHING  {rate}</b> a minute, from the camera alone\n<color=#73D9FF>left nostril {L}</color>   <color=#FF9E66>right nostril {R}</color>\n" +
                       $"camera {m_Dist:0.00} m away, {m_Angle:0} deg to the nostrils: {why}\n" +
                       (Hold ? "<color=#FFB37A>breath held: the nostrils drift back to skin temperature</color>\n" : "") +
                       $"<alpha=#BB>room {TRoom:0} C. The camera sees skin, not air: the nostril rims cool as room air rushes in and warm as the breath leaves.";
            });

            // ---- the monitor: the head as the camera sees it, the nostrils it found, the signal ----

            TextMeshPro m_Info; Renderer[,] m_Marks; TextMeshPro[] m_MarkLabels;
            public override void BuildImage(AnatomyCubeMenu m, float y)
            {
                float x = -MonW / 2 + 0.012f + ImageSize.x / 2;
                var q = m.Quad("Thermal picture", new Vector3(x, y, -0.0055f), ImageSize, Color.white);
                q.sharedMaterial = ImageMat;
                m_ImgCentre = new Vector3(x, y, -0.0062f); m_ImgSize = ImageSize;
                m_Marks = new Renderer[2, 4]; m_MarkLabels = new TextMeshPro[2];
                for (int n = 0; n < 2; n++)
                {
                    for (int i = 0; i < 4; i++) m_Marks[n, i] = m.Quad("Nostril mark", m_ImgCentre, new Vector2(0.001f, 0.001f), NosCol[n]);
                    m_MarkLabels[n] = HoloFactory.Label(m.transform, n == 0 ? "L" : "R", m_ImgCentre, 0.006f, NosCol[n], TextAlignmentOptions.Center, new Vector2(0.01f, 0.01f));
                }
                m_Info = HoloFactory.Label(m.transform, "", new Vector3(x + ImageSize.x / 2 + 0.012f + 0.12f, y, -0.006f), 0.016f, Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(0.24f, ImageSize.y));
                m_Info.enableAutoSizing = true; m_Info.fontSizeMin = 7f; m_Info.fontSizeMax = 16f; m_Info.richText = true; m_Info.textWrappingMode = TextWrappingModes.Normal;
                m_Info.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            }
            static readonly Color[] NosCol = { new Color(0.45f, 0.85f, 1f), new Color(1f, 0.62f, 0.4f) };

            /// <summary>The detector's boxes on the picture, and the readout beside it.</summary>
            void PlaceMarkers()
            {
                if (m_Marks == null) return;
                for (int n = 0; n < 2; n++)
                {
                    bool on = m_Found[n];
                    for (int i = 0; i < 4; i++) m_Marks[n, i].enabled = on;
                    m_MarkLabels[n].enabled = on;
                    if (!on) continue;
                    float half = Mathf.Max(m_Box[n], 2) * 0.5f + 0.5f;
                    float u0 = (m_Det[n].x + 0.5f - half) / W, u1 = (m_Det[n].x + 0.5f + half) / W, v0 = (m_Det[n].y + 0.5f - half) / H, v1 = (m_Det[n].y + 0.5f + half) / H;
                    Vector3 Pt(float u, float v) => m_ImgCentre + new Vector3((u - 0.5f) * m_ImgSize.x, (v - 0.5f) * m_ImgSize.y, 0f);
                    void Edge(Renderer r, Vector3 a, Vector3 b) { r.transform.localPosition = (a + b) * 0.5f; r.transform.localScale = new Vector3(Mathf.Max(Mathf.Abs(b.x - a.x), 0.0008f), Mathf.Max(Mathf.Abs(b.y - a.y), 0.0008f), 1f); }
                    Edge(m_Marks[n, 0], Pt(u0, v0), Pt(u1, v0)); Edge(m_Marks[n, 1], Pt(u0, v1), Pt(u1, v1));
                    Edge(m_Marks[n, 2], Pt(u0, v0), Pt(u0, v1)); Edge(m_Marks[n, 3], Pt(u1, v0), Pt(u1, v1));
                    // Labels outside the face: L to the picture's... body left, which the camera sees on its right.
                    float side = (m_Det[n].x < (m_Found[1 - n] ? m_Det[1 - n].x : W / 2f)) ? -1f : 1f;
                    m_MarkLabels[n].transform.localPosition = Pt((m_Det[n].x + 0.5f) / W, (m_Det[n].y + 0.5f) / H) + new Vector3(side * 0.008f, -0.006f, 0f);
                }
                if (m_Info != null)
                    m_Info.text = Throttled(3, () =>
                    {
                        string rate = float.IsNaN(m_EstRate) ? "<size=150%><b>--</b></size> <size=70%>breaths / min</size>" : $"<size=150%><b>{m_EstRate:0}</b></size> <size=70%>breaths / min</size>";
                        string L = m_Found[0] ? $"{m_Nos[0]:0.0} C" : "not found", R = m_Found[1] ? $"{m_Nos[1]:0.0} C" : "not found";
                        string why = !m_RoiOk ? "<color=#FF9966>nostrils out of view</color>" : m_Angle > 95f ? "<color=#FF9966>the nose hides the nostrils</color>" : m_Angle > 65f ? "<color=#FFE680>nostrils seen edge-on</color>" : m_MmPx > 9f ? "<color=#FFE680>nostrils only a pixel or two</color>" : "<color=#9FFFB0>nostrils in view</color>";
                        return $"{rate}\n<color=#73D9FF>L  {L}</color>\n<color=#FF9E66>R  {R}</color>";
                    });
            }

            static readonly string[] Views = { "BELOW", "FRONT", "SIDE", "ABOVE", "FAR", "CLOSE" };

            string m_Preset = "BELOW";

            /// <summary>Put the camera at a standard view of the nostrils (body space), looking at them.</summary>
            public void Preset(string name)
            {
                m_Preset = name;
                Vector3 at = m_NarC, p;
                switch (name)
                {
                    case "FRONT": p = at + new Vector3(0f, 0.0f, 0.40f); break;
                    case "SIDE": p = at + new Vector3(0.40f, 0.0f, 0.02f); break;
                    case "ABOVE": p = at + new Vector3(0f, 0.30f, 0.26f); break;
                    case "FAR": p = at + new Vector3(0f, -0.55f, 1.9f); break;
                    case "CLOSE": p = at + new Vector3(0f, -0.06f, 0.14f); break;
                    default: p = at + new Vector3(0f, -0.13f, 0.38f); break;
                }
                Cam.Pos = p; Cam.Rot = Quaternion.LookRotation(at - p, Vector3.up);
                m_History.Clear(); m_EstRate = float.NaN; m_P2P = float.NaN; m_Gen++;
            }

            public float P2P => m_P2P; public float EstRate => m_EstRate; public float Measured => m_Measured; public bool RoiOk => m_RoiOk;
            public float TrueSwing { get { float mn = float.MaxValue, mx = float.MinValue; foreach (var x in m_NoseT) { mn = Mathf.Min(mn, x); mx = Mathf.Max(mx, x); } return mx - mn; } }
            public override bool LiveBoxes(out Bounds b2, out Bounds b3, out bool show3)
            { b2 = new Bounds(m_NarC + new Vector3(0f, 0.015f, -0.03f), Vector3.one * 0.17f); b3 = new Bounds(m_NarC, Vector3.one * 0.035f); show3 = true; return true; }
            public override string[] ReviewPlaces() => new[] { "BELOW", "FRONT", "SIDE", "ABOVE", "FAR", "CLOSE" };
            public override void Place(string name) => Preset(name);
            public override Vector3 Focus() => m_NarC;
            public override Vector3 CloseView() => new Vector3(0.22f, 0.02f, 0.30f);
            public override string Report() => $"found L {m_Found[0]} {m_Nos[0]:F2} at {m_Det[0]} R {m_Found[1]} {m_Nos[1]:F2} at {m_Det[1]} measured {m_Measured:F2} true {NoseAt(PhaseOf(S.VitalsTime)):F2} rest {m_TRest:F2} " +
                $"angle {m_Angle:F0} dist {m_Dist:F2} p2p {m_P2P:F2} rate {m_EstRate:F1} nares {m_NarL} {m_NarR} lut {Min(m_NoseT):F2}..{Max(m_NoseT):F2}";
            static float Min(float[] a) { float m = float.MaxValue; foreach (var x in a) m = Mathf.Min(m, x); return m; }
            static float Max(float[] a) { float m = float.MinValue; foreach (var x in a) m = Mathf.Max(m, x); return m; }
            public override void PropGrabbed(VitProp p) { m_Preset = ""; }
            public override void PropMoved(VitProp p) { m_History.Clear(); m_P2P = float.NaN; m_Gen++; }
            int m_Gen;

            // ---- in the world --------------------------------------------------------------------

            public override void Draw(Matrix4x4 body2world)
            {
                float p = PhaseOf(S.VitalsTime);
                if (SkinView) Tris += S.VitDrawSkin(true, m_FaceRegion, m_SkinMat, body2world);
                DrawProps(body2world);
                Glow.Clear();
                // The camera's field of view to the face, and the box it measures.
                Vector3 c = Cam.Pos + Cam.Rot * new Vector3(0f, 0f, 0.035f);
                float dist = Mathf.Min(Mathf.Max(Vector3.Distance(c, m_NarC), 0.05f), 0.09f);   // a short cone: which way it looks
                float hx = Mathf.Tan(HFov * 0.5f * Mathf.Deg2Rad) * dist, hy = hx * H / W;
                var fc = new Color(0.4f, 0.9f, 1f, 0.22f);
                Vector3 Corner(float sx, float sy) => c + Cam.Rot * new Vector3(sx * hx, sy * hy, dist);
                Vector3 a = Corner(-1, -1), b = Corner(1, -1), d = Corner(1, 1), e = Corner(-1, 1);
                foreach (var q in new[] { a, b, d, e }) Glow.Line(c, q, fc, 0.0012f);
                Glow.Line(a, b, fc, 0.0012f); Glow.Line(b, d, fc, 0.0012f); Glow.Line(d, e, fc, 0.0012f); Glow.Line(e, a, fc, 0.0012f);
                Glow.Dot(m_NarL, new Color(0.45f, 0.85f, 1f, 0.55f), 0.0035f); Glow.Dot(m_NarR, new Color(1f, 0.62f, 0.4f, 0.55f), 0.0035f);
                // The air.
                DrawAir(p);
                DrawAlveolus(p);
                DrawGlow(body2world);
                PlaceLabels(body2world);
            }

            Color AirColour(float t) { float x = Mathf.InverseLerp(TRoom, 37f, t); return Color.Lerp(new Color(0.25f, 0.6f, 1f), new Color(1f, 0.35f, 0.15f), x); }

            void BuildAirways()
            {
                Vector3 C(string n, Vector3 f) => S.Centroid(n, f);
                var nasal = S.StructureBounds("Mucosa of nasal cavity", new Vector3(0f, 1.567f, 0.08f));
                var trachea = S.StructureBounds("Trachea", new Vector3(0f, 1.41f, 0f));
                m_PathA.Clear();
                m_PathA.Add(m_NarC);
                m_PathA.Add(new Vector3(0f, nasal.center.y - 0.004f, nasal.max.z - 0.012f));
                m_PathA.Add(new Vector3(0f, nasal.center.y, nasal.center.z));
                m_PathA.Add(new Vector3(0f, nasal.center.y, nasal.min.z + 0.01f));
                m_PathA.Add(C("Nasopharynx", new Vector3(0f, 1.567f, 0.027f)));
                m_PathA.Add(C("Oropharynx", new Vector3(0f, 1.535f, 0.034f)));
                m_PathA.Add(C("Laryngopharynx", new Vector3(0f, 1.483f, 0.015f)));
                m_PathA.Add(new Vector3(trachea.center.x, trachea.max.y, trachea.center.z + 0.004f));
                m_PathA.Add(new Vector3(trachea.center.x, trachea.min.y + 0.01f, trachea.center.z - 0.006f));
                m_PathLenA = Len(m_PathA);
                Vector3 carina = m_PathA[m_PathA.Count - 1];
                var rb = C("Right main bronchus", new Vector3(0.0066f, 1.36f, -0.014f)); var lb = C("Left main bronchus", new Vector3(-0.023f, 1.341f, -0.017f));
                string[] lobes = { "Superior lobe of right lung", "Middle lobe of right lung", "Inferior lobe of right lung", "Superior lobe of left lung", "Inferior lobe of left lung" };
                for (int k = 0; k < 5; k++)
                {
                    var l = new List<Vector3> { carina, k < 3 ? rb + new Vector3(0.012f, -0.006f, 0f) : lb };
                    var lc = C(lobes[k], carina + new Vector3(k < 3 ? 0.07f : -0.07f, -0.05f * (k % 3), 0f));
                    l.Add(Vector3.Lerp(l[1], lc, 0.5f)); l.Add(lc);
                    m_Lobes[k] = l; m_LobeLen[k] = Len(l);
                }
                m_LungR = C("Superior lobe of right lung", new Vector3(0.055f, 1.35f, 0f));
                m_AlvAt = new Vector3(0.36f, m_LungR.y - 0.01f, 0.04f);
            }

            static float Len(List<Vector3> l) { float s = 0f; for (int i = 1; i < l.Count; i++) s += Vector3.Distance(l[i - 1], l[i]); return s; }
            static Vector3 Along(List<Vector3> l, float len, float u)
            {
                float d = Mathf.Clamp01(u) * len;
                for (int i = 1; i < l.Count; i++)
                {
                    float seg = Vector3.Distance(l[i - 1], l[i]);
                    if (d <= seg || i == l.Count - 1) return Vector3.Lerp(l[i - 1], l[i], seg > 1e-5f ? Mathf.Clamp01(d / seg) : 0f);
                    d -= seg;
                }
                return l[l.Count - 1];
            }

            static float Hash(int i, int k) { uint h = (uint)(i * 374761393 + k * 668265263); h = (h ^ (h >> 13)) * 1274126177u; return (h ^ (h >> 16)) / 4294967295f; }

            /// <summary>
            /// The tidal air: particles strung along the airway that move with the lung volume (in during inspiration, out in
            /// expiration), coloured by the temperature they have: room air outside, warmed on the way in, 37 C in the lungs,
            /// cooled a little in the nose on the way out. Some never get further than the room (the air in front of the face).
            /// </summary>
            void DrawAir(float p)
            {
                float v = Volume(p) / Vt; bool exp = p >= Ti && !Hold;
                float q = Flow(p);
                Vector3 entry = Mouth ? m_MouthPt : m_NarC;
                Vector3 outDir = Mouth ? new Vector3(0f, -0.2f, 1f).normalized : m_NarDir;
                for (int i = 0; i < Particles; i++)
                {
                    float u = Mathf.Lerp(-0.45f, 1f, Hash(i, 1));
                    float s = u - 1f + v;                       // > 0: inside, along the airway; 0 the nostril
                    int lobe = Mathf.Min(4, (int)(Hash(i, 2) * 5f));
                    float jit = (Hash(i, 3) - 0.5f) * 2f, jit2 = (Hash(i, 4) - 0.5f) * 2f;
                    Vector3 pos; float temp;
                    float aEnd = 0.7f;                          // the shared airway is the first 70 % of the path
                    if (s < 0f)
                    {
                        // Outside: breathing in, room air drawn in from a wide cone; breathing out, a narrower warm jet.
                        float spread = exp ? 0.35f + (-s) * 0.4f : 0.6f + (-s) * 0.9f;
                        Vector3 side = Vector3.Cross(outDir, Vector3.right).normalized, side2 = Vector3.Cross(outDir, side);
                        pos = entry + outDir * (-s * 0.16f) + (side * jit + Vector3.right * jit2) * (-s * 0.16f) * spread * 0.5f + side2 * 0f;
                        bool wasIn = u > 0f;
                        temp = wasIn && (exp || v < 0.15f) ? Mathf.Lerp(TExhaled, TRoom, Mathf.Clamp01(-s * 1.6f)) : TRoom;
                    }
                    else if (s < aEnd)
                    {
                        float a = s / aEnd;
                        pos = Mouth && a < 0.35f ? Vector3.Lerp(m_MouthPt, m_PathA[5], a / 0.35f) : Along(m_PathA, m_PathLenA, a);
                        pos += new Vector3(jit, jit2, 0f) * 0.003f;
                        temp = exp ? Mathf.Lerp(TExhaled, 37f, Mathf.Clamp01(a / 0.5f)) : Mathf.Lerp(TRoom, 37f, Mathf.Pow(Mathf.Clamp01(a / 0.55f), 0.6f));
                    }
                    else
                    {
                        float a = (s - aEnd) / (1f - aEnd);
                        pos = Along(m_Lobes[lobe], m_LobeLen[lobe], a) + new Vector3(jit, jit2, Hash(i, 5) - 0.5f) * 0.02f * a;
                        temp = 37f;
                    }
                    float strength = 0.5f + 0.5f * Mathf.Clamp01(Mathf.Abs(q) / 0.4f);
                    var col = AirColour(temp); col.a = 0.55f * strength;
                    Glow.Dot(pos, col, s < 0f ? 0.0035f : 0.0028f);
                }
            }

            /// <summary>An alveolus beside the chest (schematic, about 1000x): it swells as the lungs fill; oxygen crosses into
            /// the capillary's blood, carbon dioxide comes out, red cells carry the oxygen away.</summary>
            void DrawAlveolus(float p)
            {
                float v = Volume(p) / Vt;
                float r = 0.026f * (1f + 0.12f * v);
                Vector3 c = m_AlvAt;
                var rim = new Color(0.65f, 0.85f, 1f, 0.45f);
                for (int k = 0; k < 5; k++)
                {
                    Vector3 cc = c + Quaternion.Euler(0, 0, k * 72f) * new Vector3(r * 0.9f, 0, 0) * (k == 0 ? 0f : 1f);
                    float rr = k == 0 ? r : r * 0.62f;
                    for (int s = 0; s < 20; s++)
                    {
                        float a0 = s * Mathf.PI / 10f, a1 = (s + 1) * Mathf.PI / 10f;
                        Glow.Line(cc + new Vector3(Mathf.Cos(a0), Mathf.Sin(a0), 0) * rr, cc + new Vector3(Mathf.Cos(a1), Mathf.Sin(a1), 0) * rr, rim, 0.0012f);
                    }
                }
                // The capillary wraps the sac; red cells flow along it (blue-dark arriving, bright red leaving).
                var cap = new List<Vector3>();
                for (int s = 0; s <= 24; s++) { float a = Mathf.Lerp(-2.2f, 2.2f, s / 24f); cap.Add(c + new Vector3(Mathf.Sin(a) * r * 1.35f, -Mathf.Cos(a) * r * 1.35f, 0.004f)); }
                for (int s = 1; s < cap.Count; s++) Glow.Line(cap[s - 1], cap[s], Color.Lerp(new Color(0.5f, 0.2f, 0.6f, 0.6f), new Color(1f, 0.2f, 0.2f, 0.7f), s / 24f), 0.004f);
                float clock = (float)S.VitalsTime;
                for (int k = 0; k < 10; k++)
                {
                    float u = Mathf.Repeat(k / 10f + clock * 0.12f, 1f);
                    int i = Mathf.Clamp((int)(u * 24f), 0, 23);
                    Glow.Dot(Vector3.Lerp(cap[i], cap[i + 1], u * 24f - i), Color.Lerp(new Color(0.55f, 0.2f, 0.5f, 0.8f), new Color(1f, 0.25f, 0.2f, 0.9f), u), 0.0035f);
                }
                // Gas crossing the wall: O2 (white-red) in toward the capillary, CO2 (grey-blue) out into the air.
                for (int k = 0; k < 14; k++)
                {
                    float u = Mathf.Repeat(k / 14f + clock * 0.35f, 1f);
                    float ang = Hash(k, 9) * 4f - 2f;
                    Vector3 inner = c + new Vector3(Mathf.Sin(ang), -Mathf.Cos(ang), 0) * r * 0.55f, outer = c + new Vector3(Mathf.Sin(ang), -Mathf.Cos(ang), 0) * r * 1.35f;
                    bool o2 = (k & 1) == 0;
                    Vector3 pos = o2 ? Vector3.Lerp(inner, outer, u) : Vector3.Lerp(outer, inner, u);
                    Glow.Dot(pos, o2 ? new Color(1f, 0.85f, 0.85f, 0.7f) : new Color(0.55f, 0.65f, 0.8f, 0.6f), 0.0022f);
                }
                // A leader to the lung it stands for.
                Glow.Line(c + new Vector3(-r * 1.4f, 0, 0), m_LungR + new Vector3(0.05f, 0f, 0.03f), new Color(1f, 1f, 1f, 0.2f), 0.0008f);
            }

            void PlaceLabels(Matrix4x4 body2world)
            {
                var cam = Camera.main; if (cam == null) return;
                if (m_AlvLabel == null) m_AlvLabel = MakeLabel("ALVEOLI  <size=70%>schematic, ~1000x\n<color=#FFD9D9>O2 into the blood</color>   <color=#B0C0D8>CO2 out into the air</color>");
                if (m_RoiLabel == null) m_RoiLabel = MakeLabel("");
                Vector3 a = body2world.MultiplyPoint3x4(m_AlvAt + new Vector3(0f, 0.045f, 0f));
                m_AlvLabel.transform.SetPositionAndRotation(a, Quaternion.LookRotation(a - cam.transform.position, Vector3.up));
                Vector3 n = body2world.MultiplyPoint3x4(m_NarC + new Vector3(0.05f, -0.035f, 0.03f));
                m_RoiLabel.transform.SetPositionAndRotation(n, Quaternion.LookRotation(n - cam.transform.position, Vector3.up));
                m_RoiLabel.gameObject.SetActive(false);
                m_RoiLabel.text = Throttled(4, () => $"<color=#9FFFB0>nostril rims {NoseAt(PhaseOf(S.VitalsTime)):0.0} C</color>\n<size=75%>{(Flow(PhaseOf(S.VitalsTime)) > 0.02f && !Hold && !Mouth ? "<color=#80C8FF>room air in: cooling</color>" : Flow(PhaseOf(S.VitalsTime)) < -0.02f && !Hold && !Mouth ? "<color=#FF9C70>warm breath out: warming</color>" : "<alpha=#99>no airflow")}");
            }

            static TextMeshPro MakeLabel(string text)
            {
                var go = new GameObject("Vitals label");
                var t = go.AddComponent<TextMeshPro>();
                t.fontSize = 0.06f; t.alignment = TextAlignmentOptions.Left; t.color = Color.white; t.richText = true; t.text = text;
                t.rectTransform.sizeDelta = new Vector2(0.4f, 0.06f); t.rectTransform.pivot = new Vector2(0f, 0.5f);
                t.textWrappingMode = TextWrappingModes.NoWrap; t.overflowMode = TextOverflowModes.Overflow;
                return t;
            }

            /// <summary>A small uncooled thermal camera: a dark body, a lens barrel with a germanium window, a status light.</summary>
            static Mesh CameraMesh(out int tris)
            {
                var b = new VitMeshBuilder();
                var body = new Color(0.16f, 0.17f, 0.19f, 1f);
                b.Box(new Vector3(0f, 0f, -0.012f), new Vector3(0.046f, 0.04f, 0.048f), Quaternion.identity, body);
                b.Box(new Vector3(0f, -0.03f, -0.02f), new Vector3(0.024f, 0.022f, 0.026f), Quaternion.identity, new Color(0.11f, 0.12f, 0.13f, 1f));   // grip
                b.Cylinder(new Vector3(0f, 0f, 0.012f), Quaternion.identity, 0.016f, 0.015f, 0f, 0.02f, new Color(0.08f, 0.08f, 0.09f, 1f), 24, true, new Color(0.18f, 0.12f, 0.24f, 0.75f));
                b.Disc(new Vector3(0.014f, 0.013f, 0.0125f), Quaternion.identity, 0.0025f, new Color(0.2f, 1f, 0.4f, 0.1f), 10);   // status LED
                return b.Build("Thermal camera", out tris);
            }
        }
    }
}
