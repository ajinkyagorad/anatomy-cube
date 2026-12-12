using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using L = Anatomy.ImplantLandmarks;

namespace Anatomy
{
    /// <summary>
    /// DEVICES: IMAGING (0.2.50; owner: "in devices, you missed MRI, CT, XRAY (and what?)"). Five scanners at their real
    /// size round the life-size body, each making its picture from the atlas itself:
    ///
    /// The tissue: the whole atlas body voxelised offline at 3 mm into 25 tissue classes (DataPipeline/cube/imaging_volume.py:
    /// skin, fat, muscle, the organs, blood, urine, bone cortex and marrow, cartilage, lung, gas, grey and white matter, CSF).
    /// Each class carries its real physical numbers (Tissues): its CT number in Hounsfield units, for MRI its proton
    /// density and its T1 and T2 relaxation times at 1.5 tesla, for PET its typical FDG uptake (SUV, an hour after the
    /// injection), for DEXA its bone mineral. Every picture is computed from those numbers by the physics of the machine
    /// (Anatomy/CubeScan), not painted:
    ///   X-RAY: attenuation from the CT number and the tube voltage, summed along each ray from the focal spot to the
    ///          detector pixel (bone absorbs more at low voltage, so 55 kV for a hand, 120 kV for the chest); IMPLANTS adds
    ///          the metal of a pacemaker, a hip, a knee, brain stimulation leads and a dental implant (the ray's chord
    ///          through each part x its metal's attenuation), FLUORO makes it live;
    ///   CT: the slice's CT numbers through a window (soft tissue, lung, bone, brain), as the scanner's computer
    ///          reconstructs them from about a thousand projections a turn;
    ///   MRI: the spin-echo signal PD (1 - e^-TR/T1) e^-TE/T2 (FLAIR: inversion recovery that nulls the CSF), so T1 makes
    ///          fat bright and fluid dark, T2 makes fluid bright, with flowing blood black;
    ///   PET-CT: the whole-body maximum-intensity projection of the tracer (turning, as PET is read), or a slice of it
    ///          blurred to PET's ~5 mm in colour over the CT slice from the same ring;
    ///   DEXA: the bone mineral along each ray (what two X-ray energies separate from soft tissue), in g/cm2 over the
    ///          lumbar spine, the hip or the whole body, swept down by the scanning arm; fat thickness for body composition.
    /// The body stands, so the rings and the DEXA table stand round it upright (upright CT and MRI scanners exist; most
    /// scans are lying down) - drawn as tinted glass so the body stays visible. The picture shows on the monitor and, in
    /// the body, on the slice plane itself (CT, MRI, PET), on the detector (X-ray) or on the table behind (DEXA). Grab the
    /// ring, the magnet, the detector or the scanning arm to move what it images.
    /// Mammography is not here: the atlas body is male and has no breast gland to image.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        // Tissue classes (ids as imaging_volume.py writes them): name, CT number (HU), proton density, T1 and T2 (ms, 1.5 T).
        internal static readonly (string Name, float HU, float PD, float T1, float T2)[] Tissues =
        {
            ("air", -1000f, 0f, 1f, 1f), ("skin", 40f, 0.7f, 800f, 50f), ("fat", -100f, 0.9f, 260f, 120f), ("soft tissue", 40f, 0.75f, 900f, 60f),
            ("muscle", 50f, 0.75f, 870f, 47f), ("liver", 60f, 0.7f, 490f, 43f), ("spleen", 50f, 0.8f, 780f, 62f), ("kidney", 35f, 0.85f, 850f, 65f),
            ("pancreas", 40f, 0.75f, 580f, 46f), ("blood", 45f, 0.9f, 1440f, 250f), ("urine, bile", 5f, 1f, 3000f, 1500f), ("heart muscle", 45f, 0.75f, 1030f, 40f),
            ("bone", 1500f, 0.05f, 1000f, 1f), ("cartilage", 150f, 0.7f, 1000f, 40f), ("lung", -800f, 0.08f, 1200f, 30f), ("bowel gas", -1000f, 0f, 1f, 1f),
            ("bowel", 30f, 0.8f, 900f, 80f), ("nerve", 35f, 0.75f, 1000f, 75f), ("fascia", 60f, 0.3f, 600f, 20f), ("gland", 90f, 0.8f, 800f, 80f),
            ("lymph node", 40f, 0.85f, 800f, 85f), ("grey matter", 40f, 0.85f, 1100f, 95f), ("white matter", 28f, 0.7f, 650f, 75f), ("CSF", 8f, 1f, 4000f, 2000f),
            ("bone marrow", 300f, 0.85f, 400f, 100f),
        };
        // FDG uptake an hour after the injection, as a standardised uptake value (1 = the dose spread evenly through the body),
        // typical for a fasting adult: the brain's grey matter burns the most sugar; urine collects in the bladder (bile in the
        // gallbladder shares the class: told apart by height in the shader).
        internal static readonly float[] Suv =
        {
            0f, 0.8f, 0.35f, 0.8f, 0.7f, 2.2f, 1.8f, 3.0f, 1.4f, 1.7f, 20f, 3.5f,
            0.4f, 0.3f, 0.45f, 0f, 1.6f, 0.9f, 0.5f, 1.8f, 1.1f, 9f, 3f, 0.25f, 1.6f,
        };
        const float BileSuv = 1.2f, BladderTop = 1.0f;
        // Bone mineral (hydroxyapatite, g/cm3) per voxel class for DEXA: a 3 mm "bone" voxel is the atlas's cortical shell,
        // part cortex (~1.2) and part marrow, so about half; trabecular bone round the marrow about 0.15.
        const float CortexMineral = 0.6f, MarrowMineral = 0.15f, FatDensity = 0.9f, LeanDensity = 1.06f;
        const int Blood = 9, FatId = 2, BoneId = 12, MarrowId = 24;

        static Texture3D s_ImgVol; static byte[] s_ImgBytes; static Vector3Int s_ImgN; static Vector4 s_ImgOrigin;   // kept for the session (14 MB)

        IEnumerator LoadImagingVolume()
        {
            if (s_ImgVol != null) yield break;
            using (var rq = UnityWebRequest.Get(Uri("imaging-volume.bin")))
            {
                yield return rq.SendWebRequest();
                if (rq.result != UnityWebRequest.Result.Success) { Debug.LogWarning("[CubeVitals] imaging-volume.bin: " + rq.error); yield break; }
                var b = rq.downloadHandler.data;
                if (b.Length < 36 || b[0] != 'A' || b[1] != 'I' || b[2] != 'M' || b[3] != 'G') { Debug.LogWarning("[CubeVitals] imaging-volume.bin: bad header"); yield break; }
                int nx = BitConverter.ToInt32(b, 8), ny = BitConverter.ToInt32(b, 12), nz = BitConverter.ToInt32(b, 16);
                var o = new Vector4(BitConverter.ToSingle(b, 20), BitConverter.ToSingle(b, 24), BitConverter.ToSingle(b, 28), BitConverter.ToSingle(b, 32));
                var data = new byte[nx * ny * nz]; Buffer.BlockCopy(b, 36, data, 0, data.Length);
                var tex = new Texture3D(nx, ny, nz, TextureFormat.R8, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Imaging tissue" };
                tex.SetPixelData(data, 0); tex.Apply(false, true);
                s_ImgBytes = data; s_ImgN = new Vector3Int(nx, ny, nz); s_ImgOrigin = o; s_ImgVol = tex;
                Debug.Log($"[CubeVitals] imaging volume {nx} x {ny} x {nz} at {o.w * 1000f:0.0} mm");
            }
        }

        internal sealed class ScanLab : VitalsLab
        {
            public enum Kind { Xray, Ct, Mri, Pet, Dexa }
            readonly Kind K;
            public ScanLab(AnatomyCubeSection s, Kind k) : base(s) { K = k; }
            public override string Id => K switch { Kind.Xray => "xray", Kind.Ct => "ct", Kind.Mri => "mri", Kind.Pet => "pet", _ => "dexa" };
            public override string Title => K switch
            {
                Kind.Xray => "X-RAY  -  SHADOWS OF DENSITY", Kind.Ct => "CT  -  SLICES FROM X-RAYS ALL ROUND", Kind.Mri => "MRI  -  THE BODY'S WATER IN A MAGNET",
                Kind.Pet => "PET-CT  -  WHERE THE SUGAR GOES", _ => "DEXA  -  HOW MUCH BONE",
            };
            public override string LiveHint => K switch
            {
                Kind.Xray => "grab the detector (trigger or grip) and slide it over the body: what it sees updates; VIEW picks a standard view, kV the tube voltage, IMPLANTS adds metal",
                Kind.Ct => "grab the ring and move it up or down the body: the slice follows; WINDOW picks what the greys are spent on",
                Kind.Mri => "grab the magnet and move it along the body: the slice follows; PLANE turns it, CONTRAST changes the sequence",
                Kind.Pet => "grab the ring and move it along the body: the fused slice follows; VIEW: fused, PET alone, CT alone; SPIN turns the whole-body picture",
                _ => "grab the scanning arm and move it up or down: it scans there; PLACE: spine, hip, whole body; VIEW: bone or fat",
            };

            const int OutN = 256;
            RenderTexture m_Out, m_Full;
            Material m_Scan, m_InBody, m_Ghost;
            Mesh m_Quad, m_MachineMesh, m_MovingMesh, m_TubeMesh, m_PanelMesh, m_TableMesh;
            int m_MachineTris, m_MovingTris, m_TableTris;
            public VitProp Machine, Panel, Tube;
            TextMeshPro m_Info, m_Label;
            bool m_Dirty = true; float m_NextLive; float m_Spin;
            public override Texture ReviewImage() => m_Out;
            bool Ready => s_ImgVol != null;

            // What is imaged: the image plane (centre, right and up directions, size); X-ray: the focal spot behind it.
            Vector3 m_C, m_U = Vector3.left, m_V = Vector3.up, m_Src; float m_W = 0.43f, m_H = 0.43f;
            Vector3 m_Beam = Vector3.forward; float m_Sid = 1.8f; Bounds m_Clip;
            float m_Lo = 0.3f, m_Hi = 6f, m_Gamma = 1f;
            string m_Place = "", m_PlaceName = "";
            int m_Kv = 3, m_DefKv = 3, m_Window, m_Plane, m_Seq, m_View;
            public bool Fluoro, Helical, Metal, Spin;
            bool m_Mip; float m_MipAngle;                       // PET: the whole-body projection, and its turn
            float m_Reveal = 1f, m_ScanTime = 5f; Rect m_Roi; string m_DexaText = "";   // DEXA: the sweep, the region measured

            static readonly int[] Kvs = { 55, 70, 80, 120 };
            static readonly float[] KvWater = { 26f, 23f, 21.5f, 18.5f }, KvBone = { 1.6f, 1.4f, 1.3f, 1.05f };   // attenuation of water (per metre) and bone's extra, by voltage
            static readonly string[] WinNames = { "SOFT TISSUE", "LUNG", "BONE", "BRAIN" };
            static readonly Vector2[] Windows = { new Vector2(40f, 400f), new Vector2(-600f, 1500f), new Vector2(400f, 1800f), new Vector2(40f, 80f) };   // level, width (HU)
            static readonly string[] PlaneNames = { "AXIAL", "CORONAL", "SAGITTAL" };
            static readonly string[] SeqNames = { "T1", "T2", "FLAIR", "PD" };
            static readonly Vector3[] Seqs = { new Vector3(500f, 15f, 0f), new Vector3(4000f, 100f, 0f), new Vector3(9000f, 120f, 2500f), new Vector3(3000f, 20f, 0f) };   // TR, TE, TI (ms)
            static readonly string[] PetViews = { "FUSED", "PET", "CT" };
            static readonly string[] DexaViews = { "BONE", "FAT" };

            static readonly string[] XPlaces = { "chest", "lateral", "skull", "hand", "knee", "pelvis" };
            static readonly string[] XNames = { "CHEST PA", "CHEST LATERAL", "SKULL LATERAL", "HAND", "KNEE AP", "PELVIS AP" };
            static readonly string[] CPlaces = { "head", "chest", "abdomen", "pelvis", "knee" };
            static readonly string[] CNames = { "HEAD", "CHEST", "ABDOMEN", "PELVIS", "KNEES" };
            static readonly string[] MPlaces = { "brain", "brain-t1", "brain-flair", "spine", "knee", "abdomen" };
            static readonly string[] MNames = { "BRAIN T2", "BRAIN T1 (MIDLINE)", "BRAIN FLAIR", "SPINE T2", "KNEE PD", "ABDOMEN T2" };
            static readonly string[] PPlaces = { "body", "brain", "heart", "abdomen", "pelvis" };
            static readonly string[] PNames = { "WHOLE BODY (MIP)", "BRAIN", "HEART", "LIVER", "BLADDER" };
            static readonly string[] DPlaces = { "spine", "hip", "body" };
            static readonly string[] DNames = { "LUMBAR SPINE L1-L4", "LEFT HIP", "WHOLE BODY" };
            string[] Places => K switch { Kind.Xray => XPlaces, Kind.Ct => CPlaces, Kind.Mri => MPlaces, Kind.Pet => PPlaces, _ => DPlaces };
            string[] Names => K switch { Kind.Xray => XNames, Kind.Ct => CNames, Kind.Mri => MNames, Kind.Pet => PNames, _ => DNames };
            const string WithImplants = "+implants";
            static string BasePlace(string name) => name != null && name.EndsWith(WithImplants) ? name.Substring(0, name.Length - WithImplants.Length) : name;
            const float PetOff = 0.2f;   // the PET ring's field of view is 45 cm further into the gantry than the CT's scan plane

            public override void Begin()
            {
                S.StartCoroutine(S.LoadImagingVolume());
                m_Out = new RenderTexture(OutN, OutN, 0, RenderTextureFormat.ARGB32) { name = "Scan picture", filterMode = FilterMode.Bilinear };
                m_Out.Create();
                if (K == Kind.Dexa) { m_Full = new RenderTexture(OutN, OutN, 0, RenderTextureFormat.ARGB32) { name = "DEXA full scan", filterMode = FilterMode.Bilinear }; m_Full.Create(); }
                m_Scan = new Material(Shader.Find("Anatomy/CubeScan")) { name = "Scan" };
                ImageMat = new Material(Shader.Find("Anatomy/CubeVitalsImage")) { name = "Scan image" };
                ImageMat.SetTexture("_MainTex", m_Out); ImageMat.SetFloat("_Mode", K == Kind.Pet ? 2f : 1f); ImageMat.SetVector("_Fan", Vector4.zero);
                m_InBody = new Material(ImageMat) { name = "Scan in the body" }; m_InBody.SetVector("_Fan", new Vector4(0, 0, 1, 0)); m_InBody.SetFloat("_Alpha", 0.95f);
                m_Ghost = new Material(Shader.Find("Anatomy/CubeVitalsGhost")) { name = "Scanner glass" };
                ImageSize = new Vector2(0.22f, 0.22f);
                m_Quad = QuadMesh();
                BuildMachine();
                m_Label = MakeLabel("", 0.06f);
                switch (K)
                {
                    case Kind.Xray:
                        Controls.Add(new LabControl { Label = () => "VIEW", Click = () => Place(Next(Places, BasePlace(m_Place)) + (Metal ? WithImplants : "")), Tip = "VIEW: the standard views - chest from behind and from the side, skull, hand, knee, pelvis." });
                        Controls.Add(new LabControl { Label = () => $"{Kvs[m_Kv]} kV", Click = () => { m_Kv = (m_Kv + 1) % Kvs.Length; m_Dirty = true; Beep(); }, Tip = "kV: the tube voltage. Low voltage: bone stands out (hands, 55 kV); high: it fades and the lungs show (chest, 120 kV)." });
                        Controls.Add(new LabControl { Label = () => "FLUORO", Click = () => Fluoro = !Fluoro, On = () => Fluoro, Tip = "FLUOROSCOPY: X-ray as a live video, 15 pictures a second at a small dose each - how stents and pacemaker leads are guided." });
                        Controls.Add(new LabControl { Label = () => "IMPLANTS", Click = () => { Metal = !Metal; m_Dirty = true; }, On = () => Metal, Tip = "IMPLANTS: metal as the X-ray sees it - a pacemaker and its leads, a hip and a knee replacement, brain stimulation leads, a dental implant. Their plastic parts barely show." });
                        break;
                    case Kind.Ct:
                        Controls.Add(new LabControl { Label = () => "PLACE", Click = () => Place(Next(Places, m_Place)), Tip = "PLACE: head, chest, abdomen, pelvis, knees." });
                        Controls.Add(new LabControl { Label = () => WinNames[m_Window], Click = () => { m_Window = (m_Window + 1) % Windows.Length; m_Dirty = true; }, Tip = "WINDOW: which CT numbers the greys are spent on - soft tissue, lung, bone or brain. Same data, different picture." });
                        Controls.Add(new LabControl { Label = () => "HELICAL", Click = () => Helical = !Helical, On = () => Helical, Tip = "HELICAL: the ring travels down the body while it turns - a spiral of data, every slice in seconds." });
                        break;
                    case Kind.Mri:
                        Controls.Add(new LabControl { Label = () => "PLACE", Click = () => Place(Next(Places, m_Place)), Tip = "PLACE: brain, spine, knee, abdomen - each with its usual sequence." });
                        Controls.Add(new LabControl { Label = () => PlaneNames[m_Plane], Click = () => { m_Plane = (m_Plane + 1) % 3; SetPlane(); }, Tip = "PLANE: axial (across), coronal (front view), sagittal (side view) - MRI can cut any way without moving you." });
                        Controls.Add(new LabControl { Label = () => SeqNames[m_Seq], Click = () => { m_Seq = (m_Seq + 1) % Seqs.Length; m_Dirty = true; }, Tip = "CONTRAST: T1 (fat bright, fluid dark), T2 (fluid bright), FLAIR (T2 with the CSF made dark), PD (proton density)." });
                        break;
                    case Kind.Pet:
                        Controls.Add(new LabControl { Label = () => "PLACE", Click = () => Place(Next(Places, m_Place)), Tip = "PLACE: the whole body as one projection, or a slice through the brain, the heart, the liver, the bladder." });
                        Controls.Add(new LabControl { Label = () => m_Mip ? "MIP" : PetViews[m_View], Click = () => { if (m_Mip) Place("brain"); else { m_View = (m_View + 1) % PetViews.Length; m_Dirty = true; } }, Tip = "VIEW: FUSED (the sugar in colour over the CT), PET alone (black on white, as it is read), CT alone." });
                        Controls.Add(new LabControl { Label = () => "SPIN", Click = () => { Spin = !Spin; if (Spin && !m_Mip) Place("body"); }, On = () => Spin, Tip = "SPIN: the whole-body projection turning, as PET is read - hot spots that overlap from the front come apart." });
                        break;
                    default:
                        Controls.Add(new LabControl { Label = () => "PLACE", Click = () => Place(Next(Places, m_Place)), Tip = "PLACE: the lumbar spine and the hip (where osteoporosis is measured), or the whole body (bone, fat and lean)." });
                        Controls.Add(new LabControl { Label = () => DexaViews[m_View], Click = () => { m_View = (m_View + 1) % DexaViews.Length; m_Dirty = true; m_Reveal = 1f; }, Tip = "VIEW: BONE (the mineral the two energies pick out) or FAT (the soft tissue split into fat and lean)." });
                        Controls.Add(new LabControl { Label = () => "SCAN", Click = () => { m_Reveal = 0f; m_Dirty = true; Beep(); }, Tip = "SCAN: the arm sweeps over the region again; the picture builds line by line." });
                        break;
                }
                Place(Places[0]);
            }

            static string Next(string[] list, string cur) => list[(Math.Max(0, Array.IndexOf(list, cur)) + 1) % list.Length];

            public override void End()
            {
                foreach (var rt in new[] { m_Out, m_Full }) if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); }
                foreach (var o in new UnityEngine.Object[] { m_Scan, ImageMat, m_InBody, m_Ghost, m_Quad, m_MachineMesh, m_MovingMesh, m_TubeMesh, m_PanelMesh, m_TableMesh }) if (o != null) UnityEngine.Object.Destroy(o);
                if (m_Label != null) UnityEngine.Object.Destroy(m_Label.gameObject);
                if (m_Sound != null) UnityEngine.Object.Destroy(m_Sound.gameObject);
            }

            // ---- the machines, at their real size ---------------------------------------------------------------

            void BuildMachine()
            {
                var b = new VitMeshBuilder();
                Color shell = new Color(0.86f, 0.9f, 0.96f, 1f), trim = new Color(0.45f, 0.7f, 1f, 1f);
                var up = Quaternion.LookRotation(Vector3.up, Vector3.forward);
                switch (K)
                {
                    case Kind.Ct:
                    {
                        // A 70 cm bore, 84 cm deep, the scan plane 25 cm in from the front cover (Siemens SOMATOM go.Top datasheet);
                        // the housing about 2 m square. Local y is the ring's axis, the scan plane at y = 0, the front cover below.
                        b.Ring(Vector3.zero, up, 0.35f, 0.975f, -0.25f, 0.59f, shell, 64, true);
                        b.Ring(Vector3.zero, up, 0.352f, 0.40f, -0.012f, 0.012f, trim, 48);   // the scan plane's mark round the bore
                        m_MachineMesh = b.Build("CT gantry", out m_MachineTris);
                        // Inside it, turning: the X-ray tube 59.5 cm from the centre and the curved detector opposite (source to
                        // detector 108.5 cm), one turn in a third of a second in the real thing.
                        var r = new VitMeshBuilder();
                        r.Box(new Vector3(0f, 0f, 0.66f), new Vector3(0.34f, 0.2f, 0.16f), Quaternion.identity, new Color(0.55f, 0.58f, 0.62f, 1f));
                        r.Box(new Vector3(0f, 0f, 0.585f), new Vector3(0.08f, 0.05f, 0.03f), Quaternion.identity, new Color(1f, 0.8f, 0.4f, 0.3f));   // the window, glowing
                        for (int i = -12; i < 12; i++)
                        {
                            float a0 = i * 2.1f * Mathf.Deg2Rad, a1 = (i + 1) * 2.1f * Mathf.Deg2Rad;   // the detector's arc is centred on the focal spot
                            Vector3 f = new Vector3(0f, 0f, 0.595f);
                            Vector3 p0 = f + new Vector3(Mathf.Sin(a0), 0f, -Mathf.Cos(a0)) * 1.085f, p1 = f + new Vector3(Mathf.Sin(a1), 0f, -Mathf.Cos(a1)) * 1.085f;
                            r.Box((p0 + p1) * 0.5f, new Vector3((p1 - p0).magnitude * 1.02f, 0.06f, 0.05f), Quaternion.LookRotation(Vector3.Cross(p1 - p0, Vector3.up), Vector3.up), new Color(0.3f, 0.32f, 0.36f, 1f));
                        }
                        m_MovingMesh = r.Build("CT tube and detector", out m_MovingTris);
                        Machine = new VitProp { Name = "CT gantry", Grabbable = true, GrabRadius = 0.22f, GrabCentre = new Vector3(0f, 0f, 0.62f) };
                        Props.Add(Machine);
                        break;
                    }
                    case Kind.Mri:
                        // A 1.5 tesla magnet: 70 cm bore, 157 cm cover to cover (Siemens MAGNETOM Sola), about 2 m across. The
                        // field runs along the bore; the slice is chosen by the gradient coils, anywhere inside.
                        b.Ring(Vector3.zero, up, 0.35f, 1.0f, -0.785f, 0.785f, shell, 64);
                        b.Ring(Vector3.zero, up, 0.352f, 0.37f, -0.785f, -0.70f, trim, 48);
                        b.Ring(Vector3.zero, up, 0.352f, 0.37f, 0.70f, 0.785f, trim, 48);
                        m_MachineMesh = b.Build("MRI magnet", out m_MachineTris);
                        Machine = new VitProp { Name = "MRI magnet", Grabbable = true, GrabRadius = 0.25f, GrabCentre = new Vector3(0f, 0f, 0.68f) };
                        Props.Add(Machine);
                        break;
                    case Kind.Pet:
                        // A PET-CT (Siemens Biograph Vision): 78 cm bore, 136 cm tunnel, about 2.3 m wide and 2 m high. The CT's scan
                        // plane near the front, the PET detector rings (26.3 cm of field along the body) deeper in; the patient
                        // goes through both. Local y = 0 is the middle of the PET field.
                        b.Ring(Vector3.zero, up, 0.39f, 1.02f, -0.88f, 0.48f, shell, 64, true);
                        b.Ring(Vector3.zero, up, 0.392f, 0.43f, -0.132f, -0.124f, new Color(1f, 0.6f, 0.3f, 1f), 48);   // the PET field's ends
                        b.Ring(Vector3.zero, up, 0.392f, 0.43f, 0.124f, 0.132f, new Color(1f, 0.6f, 0.3f, 1f), 48);
                        b.Ring(Vector3.zero, up, 0.392f, 0.43f, -PetOff - 0.457f, -PetOff - 0.445f, trim, 48);   // the CT's scan plane
                        m_MachineMesh = b.Build("PET-CT gantry", out m_MachineTris);
                        Machine = new VitProp { Name = "PET-CT gantry", Grabbable = true, GrabRadius = 0.24f, GrabCentre = new Vector3(0f, 0f, 0.7f) };
                        Props.Add(Machine);
                        break;
                    case Kind.Dexa:
                    {
                        // A DEXA scanner (Hologic Horizon): the patient lies on a table (here upright, behind the body) with the X-ray
                        // source under it; the C-arm carries the detector 61 cm above the table top and sweeps along up to 163 cm.
                        var t = new VitMeshBuilder();
                        t.Box(new Vector3(0f, 0.9f, -0.19f), new Vector3(0.66f, 2.0f, 0.04f), Quaternion.identity, shell);
                        m_TableMesh = t.Build("DEXA table", out m_TableTris);
                        b.Box(new Vector3(0f, 0f, -0.29f), new Vector3(0.22f, 0.1f, 0.14f), Quaternion.identity, new Color(0.7f, 0.72f, 0.76f, 1f));   // the source, under the table
                        b.Box(new Vector3(0.42f, 0f, 0.1f), new Vector3(0.08f, 0.1f, 0.86f), Quaternion.identity, shell);                               // the C-arm's column
                        b.Box(new Vector3(0.12f, 0f, 0.49f), new Vector3(0.66f, 0.1f, 0.1f), Quaternion.identity, shell);                               // the detector arm
                        b.Box(new Vector3(0f, 0f, 0.438f), new Vector3(0.2f, 0.03f, 0.004f), Quaternion.identity, new Color(1f, 0.9f, 0.6f, 0.5f));    // the detector's face
                        m_MachineMesh = b.Build("DEXA arm", out m_MachineTris);
                        Machine = new VitProp { Name = "DEXA arm", Grabbable = true, GrabRadius = 0.2f, GrabCentre = new Vector3(0.12f, 0f, 0.49f) };
                        Props.Add(Machine);
                        break;
                    }
                    default:
                    {
                        // The tube head (housing and collimator) and a flat-panel detector, 43 x 43 cm, 1.5 cm thick.
                        var t = new VitMeshBuilder();
                        t.Cylinder(new Vector3(0f, 0f, -0.06f), Quaternion.Euler(0f, 90f, 0f), 0.09f, 0.09f, -0.2f, 0.2f, new Color(0.8f, 0.82f, 0.86f, 1f), 24);
                        t.Box(new Vector3(0f, 0f, 0.07f), new Vector3(0.2f, 0.2f, 0.12f), Quaternion.identity, new Color(0.7f, 0.72f, 0.76f, 1f));
                        t.Box(new Vector3(0f, 0f, 0.135f), new Vector3(0.12f, 0.12f, 0.01f), Quaternion.identity, new Color(1f, 0.9f, 0.6f, 0.4f));   // the light field window
                        m_TubeMesh = t.Build("X-ray tube", out int tt);
                        Tube = new VitProp { Name = "X-ray tube", Mesh = m_TubeMesh, Tris = tt };
                        Props.Add(Tube);
                        var p = new VitMeshBuilder();
                        p.Box(new Vector3(0f, 0f, 0.0075f), new Vector3(0.46f, 0.46f, 0.015f), Quaternion.identity, new Color(0.3f, 0.32f, 0.36f, 1f));
                        m_PanelMesh = p.Build("X-ray detector", out int pt);
                        Panel = new VitProp { Name = "X-ray detector", Mesh = m_PanelMesh, Tris = pt, Grabbable = true, GrabRadius = 0.16f };
                        Props.Add(Panel);
                        break;
                    }
                }
            }

            // ---- where it looks ------------------------------------------------------------------------------------

            public override string[] ReviewPlaces() => K == Kind.Xray ? new[] { "chest", "lateral", "skull", "hand", "knee", "pelvis", "chest" + WithImplants, "pelvis" + WithImplants, "knee" + WithImplants } : Places;

            public override void Place(string name)
            {
                string bp = BasePlace(name);
                int k = Array.IndexOf(Places, bp); if (k < 0) return;
                if (K == Kind.Xray) Metal = bp != name;   // a view named with +implants shows the metal; VIEW keeps the switch
                State = m_Place = name; m_PlaceName = Names[k] + (bp != name ? " + IMPLANTS" : ""); Helical = false; m_Dirty = true;
                switch (K)
                {
                    case Kind.Xray: PlaceXray(bp); break;
                    case Kind.Ct: PlaceCt(bp); break;
                    case Kind.Mri: PlaceMri(bp); break;
                    case Kind.Pet: PlacePet(bp); break;
                    default: PlaceDexa(bp); break;
                }
            }

            void PlaceXray(string name)
            {
                Vector3 c; float sid = 1.0f, w = 0.24f, h = 0.30f; int kv = 1;
                m_Clip = new Bounds(Vector3.zero, Vector3.one * 10f);
                Vector3 beam = Vector3.back;   // AP: from the front through to a detector behind
                Vector3 U = Vector3.left;      // as seen facing the patient: their right on the left of the picture
                switch (name)
                {
                    case "lateral": c = new Vector3(0f, 1.3f, 0f); beam = Vector3.left; U = Vector3.back; sid = 1.8f; w = h = 0.43f; kv = 3;
                        m_Clip = new Bounds(new Vector3(0f, 1f, 0f), new Vector3(0.38f, 2.2f, 1f)); m_Lo = 0.3f; m_Hi = 8f; m_Gamma = 1f; break;   // arms raised out of the beam
                    case "skull": c = S.Centroid("Corpus callosum", new Vector3(0f, 1.638f, -0.005f)) + new Vector3(0f, -0.02f, 0.01f); beam = Vector3.left; U = Vector3.back; kv = 1; m_Lo = 0.3f; m_Hi = 6.5f; m_Gamma = 1f; break;
                    case "hand": c = S.Centroid("Third metacarpal bone.r", new Vector3(0.271f, 0.803f, 0.026f)) + new Vector3(0f, -0.02f, 0f); kv = 0; m_Lo = 0.05f; m_Hi = 2.0f; m_Gamma = 0.9f; break;
                    case "knee": c = S.Centroid("Patella.r", new Vector3(0.086f, 0.442f, 0.007f)) + new Vector3(-0.005f, -0.01f, -0.035f); kv = 1; m_Lo = 0.3f; m_Hi = 4.5f; m_Gamma = 1f; break;
                    case "pelvis": c = new Vector3(0f, 0.95f, 0f); w = 0.43f; h = 0.35f; kv = 2; m_Lo = 0.3f; m_Hi = 7f; m_Gamma = 1f; break;
                    default: c = new Vector3(0f, 1.3f, 0f); beam = Vector3.forward; sid = 1.8f; w = h = 0.43f; kv = 3; m_Lo = 0.3f; m_Hi = 6f; m_Gamma = 1f; break;   // PA: from behind, the detector at the chest
                }
                m_Beam = beam; m_U = U; m_V = Vector3.up; m_W = w; m_H = h; m_Sid = sid; m_Kv = m_DefKv = kv;
                float out_ = Ready ? TissueExtent(c, beam) : 0.16f;
                m_C = c + beam * (out_ + 0.015f);
                AimXray();
            }

            void AimXray()
            {
                m_Src = m_C - m_Beam * m_Sid;
                Panel.Pos = m_C; Panel.Rot = Quaternion.LookRotation(m_Beam, m_V);
                Tube.Pos = m_Src; Tube.Rot = Quaternion.LookRotation(m_Beam, m_V);
            }

            void PlaceCt(string name)
            {
                float y; float fov = 0.5f;
                switch (name)
                {
                    case "head": y = S.Centroid("Lateral ventricle.r", new Vector3(0f, 1.629f, 0f)).y; fov = 0.25f; m_Window = 3; break;
                    case "chest": y = 1.30f; m_Window = 1; break;
                    case "abdomen": y = S.Centroid("Vertebra L1", new Vector3(0f, 1.11f, 0f)).y; m_Window = 0; break;
                    case "pelvis": y = 0.93f; m_Window = 0; break;
                    default: y = S.Centroid("Patella.r", new Vector3(0.086f, 0.442f, 0f)).y; fov = 0.4f; m_Window = 2; break;
                }
                m_W = m_H = fov;
                SetSliceY(y);
            }

            void SetSliceY(float y)
            {
                y = Mathf.Clamp(y, 0.03f, 1.73f);
                Vector3 c = Ready ? SliceCentre(y) : new Vector3(0f, y, 0f);
                m_C = c; m_U = Vector3.left; m_V = Vector3.forward;   // seen from the feet: the patient's right on the left, the front up
                Machine.Pos = new Vector3(0f, y, 0f); Machine.Rot = Quaternion.identity;
                m_Dirty = true;
            }

            void PlaceMri(string name)
            {
                Vector3 head = S.Centroid("Lateral ventricle.r", new Vector3(0.017f, 1.629f, -0.008f)); head.x = 0f;
                switch (name)
                {
                    case "brain-t1": m_C = head + new Vector3(0f, 0.0f, 0.01f); m_Plane = 2; m_Seq = 0; m_W = m_H = 0.25f; break;
                    case "brain-flair": m_C = head; m_Plane = 0; m_Seq = 2; m_W = m_H = 0.23f; break;
                    case "spine": m_C = new Vector3(0f, 1.12f, -0.03f); m_Plane = 2; m_Seq = 1; m_W = m_H = 0.48f; break;
                    case "knee": m_C = S.Centroid("Patella.r", new Vector3(0.086f, 0.442f, 0.007f)) + new Vector3(0.005f, 0f, -0.035f); m_Plane = 2; m_Seq = 3; m_W = m_H = 0.17f; break;
                    case "abdomen": m_C = new Vector3(0f, 1.08f, 0f); m_Plane = 1; m_Seq = 1; m_W = m_H = 0.46f; break;
                    default: m_C = head; m_Plane = 0; m_Seq = 1; m_W = m_H = 0.23f; break;
                }
                SetPlane();
            }

            void SetPlane()
            {
                // Radiological conventions: axial seen from the feet, coronal from the front, sagittal with the front on the left.
                if (m_Plane == 0) { m_U = Vector3.left; m_V = Vector3.forward; }
                else if (m_Plane == 1) { m_U = Vector3.left; m_V = Vector3.up; }
                else { m_U = Vector3.back; m_V = Vector3.up; }
                Machine.Pos = new Vector3(0f, m_C.y, 0f); Machine.Rot = Quaternion.identity;
                m_Dirty = true;
            }

            void PlacePet(string name)
            {
                m_Mip = name == "body";
                if (m_Mip)
                {
                    // The whole body in one picture, 1.86 m square: the PET's standard first look.
                    m_C = new Vector3(0f, 0.87f, 0f); m_W = m_H = 1.86f; m_U = Vector3.left; m_V = Vector3.up;
                    Machine.Pos = new Vector3(0f, 1.25f, 0f); Machine.Rot = Quaternion.identity;
                    m_Dirty = true;
                    return;
                }
                Spin = false;
                float y; float fov = 0.5f;
                switch (name)
                {
                    case "brain": y = S.Centroid("Lateral ventricle.r", new Vector3(0f, 1.629f, 0f)).y; fov = 0.25f; break;
                    case "heart": y = (L.LvApex.y + L.RaCentre.y) * 0.5f + 0.01f; break;
                    case "abdomen": y = S.Centroid("Liver", new Vector3(0.06f, 1.17f, 0.02f)).y; break;
                    default: y = S.Centroid("Urinary bladder", new Vector3(0f, 0.9f, 0.04f)).y; fov = 0.45f; break;
                }
                m_W = m_H = fov;
                SetPetSlice(y);
            }

            void SetPetSlice(float y)
            {
                m_Mip = false;
                y = Mathf.Clamp(y, 0.03f, 1.73f);
                m_C = Ready ? SliceCentre(y) : new Vector3(0f, y, 0f); m_U = Vector3.left; m_V = Vector3.forward;
                Machine.Pos = new Vector3(0f, y, 0f); Machine.Rot = Quaternion.identity;
                m_Dirty = true;
            }

            void PlaceDexa(string name)
            {
                // The picture as the detector sees it from the front (the patient's right on the left); the beam goes from the
                // source behind the body to the detector in front. Measured regions as DEXA software places them.
                m_U = Vector3.left; m_V = Vector3.up; m_Beam = Vector3.forward;
                switch (name)
                {
                    case "hip":
                    {
                        Vector3 neck = (L.HipHead + L.HipNeckBase) * 0.5f; neck.x = -neck.x;   // the left hip: the atlas is symmetric
                        m_C = new Vector3(-0.1f, 0.83f, 0f); m_W = m_H = 0.2f; m_ScanTime = 5f;
                        m_Roi = new Rect(neck.x - 0.008f, neck.y - 0.009f, 0.016f, 0.018f);
                        break;
                    }
                    case "body": m_C = new Vector3(0f, 0.87f, 0f); m_W = m_H = 1.86f; m_ScanTime = 10f; m_Roi = new Rect(0f, 0f, 0f, 0f); break;
                    default:
                    {
                        float top = S.Centroid("Vertebra L1", new Vector3(0f, 1.11f, -0.03f)).y + 0.014f, bot = S.Centroid("Vertebra L4", new Vector3(0f, 1.02f, -0.02f)).y - 0.014f;
                        m_C = new Vector3(0f, (top + bot) * 0.5f, 0f); m_W = m_H = 0.24f; m_ScanTime = 5f;
                        m_Roi = new Rect(-0.024f, bot, 0.048f, top - bot);
                        break;
                    }
                }
                m_C.z = 0.2f;   // the plane the parallel rays end on: in front of all tissue
                m_Src = m_C - m_Beam * 50f;
                m_Reveal = 0f; m_DexaText = "";
                Machine.Pos = new Vector3(0f, m_C.y + m_H * 0.5f, 0f); Machine.Rot = Quaternion.identity;
                m_Dirty = true;
            }

            /// <summary>How far along dir from a point inside the body the last tissue is (the skin on that side).</summary>
            static float TissueExtent(Vector3 from, Vector3 dir)
            {
                float last = 0f, step = s_ImgOrigin.w * 0.5f;
                for (float t = 0f; t < 0.6f; t += step) if (TissueAt(from + dir * t) != 0) last = t;
                return last;
            }

            static int TissueAt(Vector3 pb)
            {
                if (s_ImgBytes == null) return 3;
                Vector3 g = (pb - (Vector3)s_ImgOrigin) / s_ImgOrigin.w;
                int x = Mathf.FloorToInt(g.x), y = Mathf.FloorToInt(g.y), z = Mathf.FloorToInt(g.z);
                if (x < 0 || y < 0 || z < 0 || x >= s_ImgN.x || y >= s_ImgN.y || z >= s_ImgN.z) return 0;
                return s_ImgBytes[(z * s_ImgN.y + y) * s_ImgN.x + x];
            }

            /// <summary>The middle of the body's cross-section at a height (the ring is centred on it).</summary>
            static Vector3 SliceCentre(float y)
            {
                int j = Mathf.Clamp(Mathf.FloorToInt((y - s_ImgOrigin.y) / s_ImgOrigin.w), 0, s_ImgN.y - 1);
                double sx = 0, sz = 0; int n = 0;
                for (int z = 0; z < s_ImgN.z; z++) for (int x = 0; x < s_ImgN.x; x++)
                    if (s_ImgBytes[(z * s_ImgN.y + j) * s_ImgN.x + x] != 0) { sx += x; sz += z; n++; }
                if (n == 0) return new Vector3(0f, y, 0f);
                return new Vector3(s_ImgOrigin.x + (float)(sx / n + 0.5) * s_ImgOrigin.w, y, s_ImgOrigin.z + (float)(sz / n + 0.5) * s_ImgOrigin.w);
            }

            static float Mineral(int id) => id == BoneId ? CortexMineral : id == MarrowId ? MarrowMineral : 0f;

            /// <summary>DEXA's areal bone mineral density over a region of the front view: the mineral in each column front to
            /// back (g/cm2), averaged over the columns.</summary>
            static float AreaBmd(Rect r)
            {
                float vs = s_ImgOrigin.w;
                int x0 = Mathf.Clamp(Mathf.FloorToInt((r.xMin - s_ImgOrigin.x) / vs), 0, s_ImgN.x - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((r.xMax - s_ImgOrigin.x) / vs), 0, s_ImgN.x);
                int y0 = Mathf.Clamp(Mathf.FloorToInt((r.yMin - s_ImgOrigin.y) / vs), 0, s_ImgN.y - 1), y1 = Mathf.Clamp(Mathf.CeilToInt((r.yMax - s_ImgOrigin.y) / vs), 0, s_ImgN.y);
                double sum = 0; int cols = 0;
                for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++)
                {
                    double c = 0;
                    for (int z = 0; z < s_ImgN.z; z++) c += Mineral(s_ImgBytes[(z * s_ImgN.y + y) * s_ImgN.x + x]);
                    sum += c; cols++;
                }
                return cols == 0 ? 0f : (float)(sum / cols * vs * 100.0);
            }

            static string s_BodyComp;
            /// <summary>Whole-body DEXA: bone mineral, fat and lean mass of the atlas body (once a session).</summary>
            static string BodyComposition()
            {
                if (s_BodyComp != null) return s_BodyComp;
                long fat = 0, lean = 0; double mineral = 0;
                foreach (byte id in s_ImgBytes)
                {
                    if (id == 0 || id == 15) continue;
                    if (id == FatId) fat++;
                    else if (id == BoneId || id == MarrowId) mineral += Mineral(id);
                    else if (id != 14) lean++;
                }
                double cm3 = Math.Pow(s_ImgOrigin.w * 100.0, 3);
                double fatKg = fat * cm3 * FatDensity / 1000.0, leanKg = lean * cm3 * LeanDensity / 1000.0, bmcKg = mineral * cm3 / 1000.0;
                double total = fatKg + leanKg + bmcKg;
                return s_BodyComp = $"bone mineral {bmcKg:0.0} kg\nfat {fatKg:0} kg ({100.0 * fatKg / Math.Max(total, 1.0):0} %)\nlean {leanKg:0} kg";
            }

            // ---- grabbing -------------------------------------------------------------------------------------------

            public override void PropGrabbed(VitProp p) { Helical = false; Spin = false; }

            public override void PropMoved(VitProp p)
            {
                if (K == Kind.Xray && p == Panel)
                {
                    // The detector slides in its own plane; the tube follows it, so the beam stays square to it.
                    Vector3 d = p.Pos - m_C; d -= m_Beam * Vector3.Dot(d, m_Beam);
                    m_C += d; m_C.y = Mathf.Clamp(m_C.y, 0.1f, 1.75f);
                    AimXray(); m_Place = ""; State = ""; m_Dirty = true;
                }
                else if (p == Machine)
                {
                    float y = Mathf.Clamp(p.Pos.y, 0.03f, 1.73f);
                    if (K == Kind.Ct) SetSliceY(y);
                    else if (K == Kind.Pet)
                    {
                        if (m_Mip) { m_W = m_H = 0.5f; }
                        SetPetSlice(y);
                    }
                    else if (K == Kind.Dexa)
                    {
                        // The arm is where it scans: the region follows it, the picture at once (no sweep while held).
                        if (m_W > 1f) m_W = m_H = 0.4f;
                        m_C.y = y; m_Src = m_C - m_Beam * 50f; m_Roi = new Rect(0f, 0f, 0f, 0f); m_Reveal = 1f; m_DexaText = "";
                        Machine.Pos = new Vector3(0f, y, 0f); m_Dirty = true;
                    }
                    else { m_C.y = y; SetPlane(); }
                    m_Place = ""; State = "";
                }
            }
            public override void PropReleased(VitProp p) { PropMoved(p); }

            // ---- metal: the implants as the X-ray sees them ----------------------------------------------------------

            // Each part a capsule (a cylinder a-b of radius r, a sphere if a = b) or a hemispherical shell, with its metal's
            // attenuation as a multiple of water's at the same voltage (approximately: titanium 9, cobalt-chrome 35,
            // platinum-iridium 90, a coiled lead conductor 20, ceramic 8); placed where the IMPLANTS tab puts them.
            readonly List<(Vector3 a, Vector3 b, float r, float mu, Vector4 cup)> m_Metal = new List<(Vector3, Vector3, float, float, Vector4)>();
            readonly Vector4[] m_MetA = new Vector4[40], m_MetB = new Vector4[40], m_MetC = new Vector4[40];
            const float Ti = 9f, CoCr = 35f, PtIr = 90f, Coil = 20f, Ceramic = 8f;

            void Part(Vector3 a, Vector3 b, float r, float mu) => m_Metal.Add((a, b, r, mu, Vector4.zero));
            void Disc(Vector3 a, Vector3 b, float r, float mu) => m_Metal.Add((a, b, r, mu, new Vector4(0f, 0f, 0f, -1f)));   // flat-ended
            void Wire(IList<Vector3> pts, float r, float mu) { for (int i = 0; i + 1 < pts.Count; i++) Part(pts[i], pts[i + 1], r, mu); }

            void BuildMetal()
            {
                if (m_Metal.Count > 0) return;
                // Pacemaker (dual chamber): the titanium can under the skin below the left collarbone, its leads down the veins
                // into the right atrium's appendage and the right ventricle's tip (platinum-iridium electrodes).
                var skin = S.SkinNearest(new Vector3(-0.08f, 1.363f, 0.12f), out var n);
                Vector3 gen = skin - n * 0.009f;
                Vector3 fu = Vector3.ProjectOnPlane(Vector3.up + Vector3.right * 0.3f, n).normalized, fr = Vector3.Cross(n, fu);
                Disc(gen - n * 0.003f, gen + n * 0.003f, 0.022f, Ti);
                Part(gen + fu * 0.024f - fr * 0.01f, gen + fu * 0.024f + fr * 0.01f, 0.0022f, CoCr);   // the connector block in the header
                Vector3 entry = L.SubclavianLat + new Vector3(-0.012f, -0.004f, 0.006f);
                Wire(new[] { gen + fu * 0.03f, (gen + entry) * 0.5f + n * 0.002f, entry, L.SubclavianLat, L.SubclavianMed, L.BrachioL, L.BrachioR, L.SvcTop, L.SvcBottom, L.RaCentre }, 0.0016f, Coil);
                Wire(new[] { L.RaCentre, (L.RaCentre + L.RaAppendage) * 0.5f + new Vector3(0f, -0.006f, 0f), L.RaAppendage }, 0.0011f, Coil);
                Wire(new[] { L.RaCentre, L.Tricuspid, (L.Tricuspid + L.RvApex) * 0.5f, L.RvApex }, 0.0011f, Coil);
                Part(L.RaAppendage, L.RaAppendage, 0.0018f, PtIr); Part(L.RvApex, L.RvApex, 0.0018f, PtIr);
                // Hip replacement (cementless, right): titanium cup at 42 degrees inclination and 18 anteversion, ceramic ball,
                // titanium stem down the femoral canal, the neck to the ball. The polyethylene liner does not show.
                float inc = 42f * Mathf.Deg2Rad, av = 18f * Mathf.Deg2Rad;
                Vector3 open = new Vector3(Mathf.Sin(inc) * Mathf.Cos(av), -Mathf.Cos(inc), Mathf.Sin(inc) * Mathf.Sin(av)).normalized;
                m_Metal.Add((L.HipHead, L.HipHead, L.HipHeadR + 0.0035f, Ti, new Vector4(open.x, open.y, open.z, L.HipHeadR + 0.0005f)));
                Part(L.HipHead, L.HipHead, 0.016f, Ceramic);
                var canal = L.HipCanal; Vector3 axis = (canal[4] - canal[1]).normalized;
                Vector3 top = canal[1] + (-axis) * ((0.836f - canal[1].y) / Mathf.Max(-axis.y, 0.1f)), tip = canal[1] + axis * ((canal[1].y - 0.672f) / Mathf.Max(-axis.y, 0.1f));
                Vector3 toHead = L.HipHead - top;
                Part(top, (top + tip) * 0.5f, 0.0095f, Ti); Part((top + tip) * 0.5f, tip, 0.0062f, Ti);
                Part(top, top + toHead * 0.72f, 0.0063f, Ti);
                // Knee replacement (right): the cobalt-chrome femoral component over both condyles and up the front, the titanium
                // tibial tray and its keel. The polyethylene insert between them is invisible: the gap is the "joint space".
                Vector3 fc = L.FemurCondyles; float fy = L.FemurLow + 0.009f;
                // each condyle's runner: a curved strip seen end-on from the side, a band across the joint from the front
                foreach (float dx in new[] { -0.021f, 0.021f }) Disc(new Vector3(fc.x + dx - 0.013f, fy + 0.012f, fc.z - 0.004f), new Vector3(fc.x + dx + 0.013f, fy + 0.012f, fc.z - 0.004f), 0.021f, CoCr);
                Disc(new Vector3(fc.x - 0.03f, fy + 0.032f, fc.z + 0.028f), new Vector3(fc.x + 0.03f, fy + 0.032f, fc.z + 0.028f), 0.004f, CoCr);   // the anterior flange
                Vector3 tp = L.TibiaPlateau;
                Disc(tp + new Vector3(0f, -0.012f, 0f), tp + new Vector3(0f, -0.008f, 0f), 0.031f, Ti);   // below the 8 mm polyethylene insert
                Part(tp + new Vector3(0f, -0.012f, 0f), tp + new Vector3(0f, -0.055f, 0f), 0.006f, Ti);
                // Deep brain stimulation: a lead each side from the burr hole to the subthalamic nucleus, four contacts at the tip.
                foreach (var (stn, burr) in new[] { (L.StnR, L.DbsBurrR), (L.StnL, L.DbsBurrL) })
                {
                    Vector3 d = (burr - stn).normalized;
                    Part(stn + d * 0.0105f, burr, 0.00065f, Coil * 2f);
                    Part(stn, stn + d * 0.0105f, 0.00065f, PtIr);
                    Disc(burr, burr + d * 0.003f, 0.007f, Ti * 0.5f);   // the burr-hole cap
                }
                // A dental implant (lower left first molar): the titanium screw and its abutment.
                Vector3 tu = (L.ToothCrown - L.ToothRoot).normalized;
                Vector3 cerv = L.ToothRoot + tu * ((L.ToothCervical - L.ToothRoot.y) / Mathf.Max(tu.y, 0.2f));
                Part(cerv - tu * 0.011f, cerv, 0.0021f, Ti); Part(cerv, cerv + tu * 0.004f, 0.0019f, Ti);
            }

            void SetMetal(float mw)
            {
                int n = 0;
                if (Metal)
                {
                    BuildMetal();
                    foreach (var m in m_Metal)
                    {
                        if (n >= m_MetA.Length) break;
                        // Thinner than a pixel: widened to one, its metal thinned to match (the same shadow, not lost between pixels).
                        float px = Mathf.Max(m_W, m_H) / OutN * 0.6f, r = m.cup.w != 0f ? m.r : Mathf.Max(m.r, px), mu = m.mu * mw * (m.r / r) * (m.r / r);
                        m_MetA[n] = new Vector4(m.a.x, m.a.y, m.a.z, r); m_MetB[n] = new Vector4(m.b.x, m.b.y, m.b.z, mu); m_MetC[n] = m.cup; n++;
                    }
                }
                m_Scan.SetVectorArray("_MetA", m_MetA); m_Scan.SetVectorArray("_MetB", m_MetB); m_Scan.SetVectorArray("_MetC", m_MetC);
                m_Scan.SetFloat("_MetN", n);
            }

            // ---- the picture -----------------------------------------------------------------------------------------

            readonly float[] m_Val = new float[32], m_Val2 = new float[32];

            Matrix4x4 ImgToBody()
            {
                var m = Matrix4x4.identity;
                m.SetColumn(0, m_U * m_W); m.SetColumn(1, m_V * m_H); m.SetColumn(2, Vector3.Cross(m_U, m_V)); m.SetColumn(3, new Vector4(m_C.x, m_C.y, m_C.z, 1f));
                return m;
            }

            void Render()
            {
                m_Scan.SetTexture("_Vol", s_ImgVol);
                m_Scan.SetVector("_VolOrigin", s_ImgOrigin); m_Scan.SetVector("_VolSize", new Vector4(s_ImgN.x, s_ImgN.y, s_ImgN.z, 0));
                Array.Clear(m_Val, 0, m_Val.Length); Array.Clear(m_Val2, 0, m_Val2.Length);
                m_Scan.SetVector("_ClipMin", new Vector4(-10f, -10f, -10f, 0f)); m_Scan.SetVector("_ClipMax", new Vector4(10f, 10f, 10f, 0f));
                m_Scan.SetFloat("_MetN", 0f); m_Scan.SetFloat("_Circle", 0f);
                var img = ImgToBody();
                switch (K)
                {
                    case Kind.Xray:
                    {
                        float mw = KvWater[m_Kv], bb = KvBone[m_Kv];
                        for (int i = 0; i < Tissues.Length; i++) m_Val[i] = mw * Mathf.Max(0f, 1f + Tissues[i].HU / 1000f) * (Tissues[i].HU >= 150f ? bb : 1f);
                        float rel = KvWater[m_DefKv] / mw;   // the exposure set for the view's own voltage
                        m_Scan.SetFloat("_Mode", 0f);
                        m_Scan.SetVector("_Src", m_Src);
                        m_Scan.SetVector("_ClipMin", m_Clip.min); m_Scan.SetVector("_ClipMax", m_Clip.max);
                        m_Scan.SetVector("_Map", new Vector4(rel / (m_Hi - m_Lo), -m_Lo / (m_Hi - m_Lo), m_Gamma, Fluoro ? 0.05f : 0.015f));
                        SetMetal(mw);
                        break;
                    }
                    case Kind.Ct:
                    {
                        for (int i = 0; i < Tissues.Length; i++) m_Val[i] = Tissues[i].HU;
                        var w = Windows[m_Window];
                        m_Scan.SetFloat("_Mode", 1f); m_Scan.SetFloat("_Circle", 1f);
                        m_Scan.SetVector("_Map", new Vector4(1f / w.y, -(w.x - w.y / 2f) / w.y, 1f, 9f / w.y));
                        break;
                    }
                    case Kind.Mri:
                    {
                        var q = Seqs[m_Seq]; float max = 1e-4f;
                        for (int i = 0; i < Tissues.Length; i++)
                        {
                            var t = Tissues[i];
                            float pd = t.PD * (i == Blood ? 0.12f : 1f);   // flowing blood leaves the slice before its echo: black
                            float mz = q.z > 0f ? Mathf.Abs(1f - 2f * Mathf.Exp(-q.z / t.T1) + Mathf.Exp(-q.x / t.T1)) : 1f - Mathf.Exp(-q.x / t.T1);
                            m_Val[i] = pd * mz * Mathf.Exp(-q.y / t.T2);
                            if (i > 0) max = Mathf.Max(max, m_Val[i]);
                        }
                        m_Scan.SetFloat("_Mode", 1f);
                        m_Scan.SetVector("_Map", new Vector4(1f / max, 0f, 0.85f, 0.025f));
                        break;
                    }
                    case Kind.Pet:
                    {
                        for (int i = 0; i < Tissues.Length; i++) { m_Val[i] = Tissues[i].HU; m_Val2[i] = Suv[i]; }
                        m_Scan.SetVector("_Split", new Vector4(BladderTop, BileSuv, 0f, 0f));
                        if (m_Mip)
                        {
                            // Turned about the body's long axis: the rays go front to back at angle 0.
                            var rot = Quaternion.Euler(0f, m_MipAngle, 0f);
                            m_U = rot * Vector3.left; m_V = Vector3.up; img = ImgToBody();
                            m_Scan.SetFloat("_Mode", 2f); m_Scan.SetVector("_Dir", rot * Vector3.back);
                            m_Scan.SetVector("_Map", new Vector4(1f / 5f, 0f, 0.7f, 0.12f));   // SUV 0..5 from white to black
                        }
                        else
                        {
                            var w = Windows[0];
                            m_Scan.SetFloat("_Mode", 3f); m_Scan.SetFloat("_Circle", 1f); m_Scan.SetFloat("_View", m_View);
                            m_Scan.SetVector("_Map", new Vector4(1f / w.y, -(w.x - w.y / 2f) / w.y, 1f, 0.05f));
                            m_Scan.SetVector("_Map2", new Vector4(1f / 7f, 0f, 0f, 0f));   // SUV 0..7 over the colour scale
                        }
                        break;
                    }
                    default:
                    {
                        // DEXA: what the two energies separate. BONE: the mineral (g/cm3 x 100 per metre: the sum is g/cm2);
                        // FAT: the fat's thickness along the ray.
                        if (m_View == 0) { for (int i = 0; i < Tissues.Length; i++) m_Val[i] = Mineral(i) * 100f; }
                        else m_Val[FatId] = 1f;
                        m_Scan.SetFloat("_Mode", 0f); m_Scan.SetVector("_Src", m_Src);
                        m_Scan.SetVector("_Map", m_View == 0 ? new Vector4(1f / 1.7f, 0f, 0.75f, 0.01f) : new Vector4(1f / 0.09f, 0f, 0.8f, 0.01f));
                        break;
                    }
                }
                m_Scan.SetMatrix("_ImgToBody", img);
                m_Scan.SetFloatArray("_Val", m_Val); m_Scan.SetFloatArray("_Val2", m_Val2);
                Graphics.Blit(null, K == Kind.Dexa ? m_Full : m_Out, m_Scan);
                if (K == Kind.Dexa)
                {
                    if (m_Roi.width > 0f) m_DexaText = $"{(m_Place == "hip" ? "femoral neck" : "L1-L4")}  <b>{AreaBmd(m_Roi):0.00} g/cm2</b>";
                    else if (m_Place == "body") m_DexaText = BodyComposition();
                    Reveal();
                }
                m_Dirty = false;
                m_Seen2 = Throttled(5, CentreText);
            }
            string m_Seen2 = "";

            void Reveal()
            {
                m_Scan.SetFloat("_Mode", 9f); m_Scan.SetFloat("_Reveal", m_Reveal);
                Graphics.Blit(m_Full, m_Out, m_Scan);
            }

            /// <summary>The tissues on the picture's centre lines (for the status line and the self-test).</summary>
            string CentreText()
            {
                var seen = new List<string>(); int last = -1;
                for (float a = -0.5f; a <= 0.5f; a += 0.01f)
                {
                    Vector3 p = m_C + m_U * (a * m_W);
                    if (K == Kind.Xray) p = m_C - m_Beam * 0.15f + m_U * (a * m_W);
                    if (K == Kind.Dexa || (K == Kind.Pet && m_Mip)) p = new Vector3(p.x, p.y, 0f);
                    int id = TissueAt(p);
                    if (id == last || id <= 3 || id == 18) { last = id; continue; }
                    last = id; string nm = Tissues[id].Name;
                    if (!seen.Contains(nm) && seen.Count < 6) seen.Add(nm);
                }
                return seen.Count == 0 ? "soft tissue" : string.Join(", ", seen);
            }

            // ---- each frame ------------------------------------------------------------------------------------------

            public override void Tick(float dt, double t)
            {
                bool held = (Machine?.Held ?? false) || (Panel?.Held ?? false);
                if (!string.IsNullOrEmpty(State) && State != m_Place && Array.IndexOf(Places, BasePlace(State)) >= 0 && !held) Place(State);
                if (Ready && !m_ReadyPlaced) { m_ReadyPlaced = true; if (!string.IsNullOrEmpty(m_Place)) Place(m_Place); }   // the skin and the slice centres need the volume
                m_Spin += dt * 360f / 1.5f;
                if (K == Kind.Ct && Helical && !held)
                {
                    float y = m_C.y - dt * 0.06f; if (y < 0.05f) y = 1.72f;   // 6 cm a second down the body (shown slower than real: a whole body takes about 10 s)
                    SetSliceY(y);
                }
                bool live = (K == Kind.Xray && (Fluoro || (Panel?.Held ?? false))) || (K == Kind.Pet && m_Mip && Spin);
                if (K == Kind.Pet && m_Mip && Spin) m_MipAngle = (m_MipAngle + dt * 36f) % 360f;   // a turn in 10 s
                if (K == Kind.Pet && m_Mip && !Spin && m_MipAngle != 0f) { m_MipAngle = 0f; m_Dirty = true; }
                if (Ready && (m_Dirty || (live && S.Now >= m_NextLive)))
                {
                    if ((K == Kind.Xray || K == Kind.Dexa) && m_Dirty && !live && !m_FirstShot) Beep();
                    m_FirstShot = false;
                    Render(); m_NextLive = S.Now + (K == Kind.Pet ? 1f / 12f : 1f / 15f);
                }
                if (K == Kind.Dexa && Ready && !m_FirstShot)
                {
                    // The arm sweeps down over the region, the picture building behind it; then it rests over the middle.
                    if (m_Reveal < 1f && !held)
                    {
                        m_Reveal = Mathf.Min(1f, m_Reveal + dt / m_ScanTime);
                        Reveal();
                        Machine.Pos = new Vector3(0f, m_C.y + (0.5f - m_Reveal) * m_H, 0f);
                    }
                    else if (!held) Machine.Pos = Vector3.Lerp(Machine.Pos, new Vector3(0f, m_C.y, 0f), 1f - Mathf.Exp(-dt * 3f));
                }
                Sound(dt);
            }
            bool m_FirstShot = true, m_ReadyPlaced;
            bool Scanning => K == Kind.Dexa && m_Reveal < 1f;

            // ---- sound: the exposure tone, the CT's hum, the MRI's gradient knocking ---------------------------------

            static AudioClip s_Expose, s_CtHum, s_MriKnock;
            AudioSource m_Sound, m_Loop;
            void Beep()
            {
                if (S.m_Muted) return;
                EnsureSound();
                m_Sound.PlayOneShot(s_Expose, K == Kind.Dexa ? 0.25f : 0.5f);
            }
            void EnsureSound()
            {
                if (s_Expose == null)
                {
                    s_Expose = Tone("X-ray exposure", 0.35f, t => 0.35f * Mathf.Sin(2f * Mathf.PI * 1180f * t) * Mathf.Clamp01(t / 0.01f) * Mathf.Clamp01((0.35f - t) / 0.02f));
                    var rng = new System.Random(5); float lp = 0f;
                    s_CtHum = Tone("CT hum", 1.5f, t => { lp += 0.02f * (((float)rng.NextDouble() * 2f - 1f) - lp); return 0.25f * Mathf.Sin(2f * Mathf.PI * 50f * t) + 0.15f * Mathf.Sin(2f * Mathf.PI * 100f * t) + 1.6f * lp * (1f + 0.6f * Mathf.Sin(2f * Mathf.PI * t / 1.5f * 4f)); });
                    s_MriKnock = Tone("MRI gradients", 2.0f, t =>
                    {
                        // Gradient pulses: a hard knock every 0.25 s and a buzzing readout between (the sound of an MRI).
                        float ph = t % 0.25f, knock = Mathf.Exp(-ph / 0.006f) * Mathf.Sin(2f * Mathf.PI * 700f * ph);
                        float buzz = ph > 0.06f && ph < 0.14f ? 0.25f * Mathf.Sign(Mathf.Sin(2f * Mathf.PI * 960f * t)) : 0f;
                        return 0.55f * knock + buzz;
                    });
                }
                if (m_Sound == null)
                {
                    var go = new GameObject("Scanner sound"); m_Sound = go.AddComponent<AudioSource>();
                    m_Sound.playOnAwake = false; m_Sound.spatialBlend = 0.7f; m_Sound.minDistance = 0.5f; m_Sound.maxDistance = 5f;
                    m_Loop = go.AddComponent<AudioSource>(); m_Loop.loop = true; m_Loop.spatialBlend = 0.7f; m_Loop.minDistance = 0.5f; m_Loop.maxDistance = 5f; m_Loop.volume = 0f;
                }
            }
            void Sound(float dt)
            {
                if (K == Kind.Xray && !Fluoro) { if (m_Loop != null) m_Loop.volume = 0f; return; }
                EnsureSound();
                var clip = K == Kind.Mri ? s_MriKnock : s_CtHum;
                if (m_Loop.clip != clip) { m_Loop.clip = clip; m_Loop.Play(); }
                if (!m_Loop.isPlaying) m_Loop.Play();
                m_Loop.transform.position = S.BodyT.TransformPoint(K == Kind.Xray ? m_Src : K == Kind.Dexa ? Machine.Pos : m_C);
                // The PET itself is silent (it only listens); its CT and the DEXA arm's motor hum quietly.
                float want = S.m_Muted ? 0f : K switch { Kind.Mri => 0.22f, Kind.Pet => 0.05f, Kind.Dexa => Scanning ? 0.06f : 0f, _ => 0.12f };
                m_Loop.volume = Mathf.Lerp(m_Loop.volume, want, 1f - Mathf.Exp(-dt * 4f));
            }

            // ---- drawing ---------------------------------------------------------------------------------------------

            void Outline(Vector3 c, Vector3 u, Vector3 v, Color col, float w)
            {
                for (int i = 0; i < 4; i++)
                {
                    int a = new[] { 0, 1, 3, 2 }[i], bq = new[] { 1, 3, 2, 0 }[i];
                    Vector3 ca = c + u * ((a & 1) - 0.5f) + v * ((a >> 1) - 0.5f), cb = c + u * ((bq & 1) - 0.5f) + v * ((bq >> 1) - 0.5f);
                    Glow.Line(ca, cb, col, w);
                }
            }

            public override void Draw(Matrix4x4 body2world)
            {
                if (m_Info != null) m_Info.text = Throttled(3, InfoText);
                DrawProps(body2world);
                var img = ImgToBody();
                Glow.Clear();
                switch (K)
                {
                    case Kind.Xray:
                    {
                        // The picture on the detector's face, and the beam: lines from the focal spot to the field's corners.
                        // (on both faces: the one towards the tube shows through a hand or a knee in front of it)
                        if (Ready && !m_FirstShot)
                            foreach (float off in new[] { -0.002f, 0.017f })
                            {
                                var f = img; Vector3 c = m_C + m_Beam * off; f.SetColumn(3, new Vector4(c.x, c.y, c.z, 1f));
                                S.VitRender(m_InBody, m_Quad, body2world * f); Tris += 2;
                            }
                        var beamCol = new Color(1f, 0.85f, 0.45f, Fluoro ? 0.35f : 0.18f);
                        for (int i = 0; i < 4; i++)
                        {
                            Vector3 corner = m_C + m_U * (((i & 1) - 0.5f) * m_W) + m_V * (((i >> 1) - 0.5f) * m_H);
                            Glow.Line(m_Src, corner, beamCol, 0.0018f);
                        }
                        Outline(m_C, m_U * m_W, m_V * m_H, new Color(1f, 0.9f, 0.6f, 0.5f), 0.0025f);
                        break;
                    }
                    case Kind.Dexa:
                    {
                        // The picture on the table behind the body, the region measured outlined on it; the arm with the
                        // fan beam from the source under the table up to the detector, across the line being scanned.
                        if (Ready && !m_FirstShot)
                        {
                            var f = img; f.SetColumn(3, new Vector4(m_C.x, m_C.y, -0.168f, 1f));
                            S.VitRender(m_InBody, m_Quad, body2world * f); Tris += 2;
                        }
                        if (m_Roi.width > 0f && m_Reveal >= 1f)
                            Outline(new Vector3(m_Roi.center.x, m_Roi.center.y, -0.166f), Vector3.right * m_Roi.width, Vector3.up * m_Roi.height, new Color(0.5f, 1f, 0.6f, 0.8f), 0.0012f);
                        S.VitRender(m_Ghost, m_TableMesh, body2world); Tris += m_TableTris;
                        S.VitRender(m_Ghost, m_MachineMesh, body2world * Matrix4x4.TRS(Machine.Pos, Quaternion.identity, Vector3.one)); Tris += m_MachineTris;
                        if (Scanning)
                        {
                            float y = Machine.Pos.y;
                            for (int i = -2; i <= 2; i++)
                                Glow.Line(new Vector3(0f, y, -0.23f), new Vector3(i * 0.05f, y, 0.435f), new Color(1f, 0.85f, 0.45f, 0.22f), 0.0015f);
                        }
                        break;
                    }
                    default:
                    {
                        // The slice in the body, then the machine round it (glass), the CT's tube and detector turning inside.
                        if (Ready && !(K == Kind.Pet && m_Mip)) { S.VitRender(m_InBody, m_Quad, body2world * img); Tris += 2; }
                        var mm = body2world * Matrix4x4.TRS(Machine.Pos, Machine.Rot, Vector3.one);
                        if (K == Kind.Ct && m_MovingMesh != null)
                        {
                            var rot = Matrix4x4.TRS(Machine.Pos, Quaternion.Euler(0f, m_Spin, 0f), Vector3.one);
                            S.VitRender(VitSolidMat, m_MovingMesh, body2world * rot); Tris += m_MovingTris;
                            // The fan beam: from the focal spot through the body to the detector.
                            Vector3 f = rot.MultiplyPoint3x4(new Vector3(0f, 0f, 0.595f));
                            for (int i = -3; i <= 3; i++)
                            {
                                float a = i * 8.3f * Mathf.Deg2Rad;
                                Glow.Line(f, rot.MultiplyPoint3x4(new Vector3(0f, 0f, 0.595f) + new Vector3(Mathf.Sin(a), 0f, -Mathf.Cos(a)) * 1.06f), new Color(1f, 0.85f, 0.45f, 0.16f), 0.0015f);
                            }
                        }
                        S.VitRender(m_Ghost, m_MachineMesh, mm); Tris += m_MachineTris;
                        if (K == Kind.Mri) Outline(m_C, m_U * m_W, m_V * m_H, new Color(0.55f, 0.85f, 1f, 0.6f), 0.002f);   // where the gradients pick out the protons that answer
                        if (K == Kind.Pet)
                        {
                            // Lines of response: pairs of gamma rays flying apart from a decay, caught on opposite sides of the ring.
                            var rng = new System.Random((int)(S.Now * 8f));
                            for (int i = 0; i < 5; i++)
                            {
                                float a = (float)rng.NextDouble() * Mathf.PI * 2f, rr = (float)rng.NextDouble() * 0.12f, b = (float)rng.NextDouble() * Mathf.PI;
                                Vector3 o = Machine.Pos + new Vector3(Mathf.Cos(a) * rr, ((float)rng.NextDouble() - 0.5f) * 0.2f, Mathf.Sin(a) * rr);
                                Vector3 d = new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b));
                                Glow.Line(o - d * 0.39f, o + d * 0.39f, new Color(1f, 0.55f, 0.25f, 0.28f), 0.0012f);
                            }
                        }
                        break;
                    }
                }
                DrawGlow(body2world, false);
                var cam = Camera.main;
                if (cam != null && m_Label != null)
                {
                    Vector3 at = K switch
                    {
                        Kind.Xray => m_C + m_V * (m_H * 0.5f + 0.03f) - m_U * (m_W * 0.5f),
                        Kind.Dexa => Machine.Pos + new Vector3(0.45f, 0.08f, 0.5f),
                        _ => Machine.Pos + new Vector3(0.45f, K == Kind.Mri ? 0.82f : K == Kind.Pet ? 0.55f : 0.62f, 0.55f),
                    };
                    Vector3 lp = body2world.MultiplyPoint3x4(at);
                    m_Label.transform.SetPositionAndRotation(lp, Quaternion.LookRotation(lp - cam.transform.position, Vector3.up));
                    m_Label.text = K switch
                    {
                        Kind.Xray => "<color=#FFE2A0>DETECTOR</color>  <size=75%>grab to slide it",
                        Kind.Ct => "<color=#BFE8FF>CT RING</color>  <size=75%>grab to move the slice",
                        Kind.Mri => "<color=#BFE8FF>MAGNET 1.5 T</color>  <size=75%>grab to move the slice",
                        Kind.Pet => "<color=#FFC080>PET-CT</color>  <size=75%>grab to move the slice",
                        _ => "<color=#FFE2A0>SCAN ARM</color>  <size=75%>grab to scan there",
                    };
                }
            }

            public override void BuildImage(AnatomyCubeMenu m, float y)
            {
                float x0 = -MonW / 2 + 0.012f + ImageSize.x / 2;
                m.Quad("Scan back", new Vector3(x0, y, -0.0048f), ImageSize, new Color(0f, 0f, 0f, 0.95f));
                var q = m.Quad("Scan picture", new Vector3(x0, y, -0.0055f), ImageSize, Color.white);
                q.sharedMaterial = ImageMat;
                float x = -MonW / 2 + 0.012f + ImageSize.x + 0.012f + 0.125f;
                m_Info = HoloFactory.Label(m.transform, "", new Vector3(x, y, -0.006f), 0.015f, Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(0.25f, ImageSize.y));
                m_Info.enableAutoSizing = true; m_Info.fontSizeMin = 7f; m_Info.fontSizeMax = 15f; m_Info.richText = true; m_Info.textWrappingMode = TextWrappingModes.Normal;
                m_Info.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            }

            string InfoText()
            {
                string where = string.IsNullOrEmpty(m_Place) ? "<b>MOVED BY HAND</b>" : "<b>" + m_PlaceName + "</b>";
                if (!Ready) return where + "\nloading the tissue volume";
                switch (K)
                {
                    case Kind.Xray: return where + $"\n{Kvs[m_Kv]} kV, {m_Sid * 100f:0} cm to the detector" + (Fluoro ? "\n<color=#FFD080>FLUOROSCOPY  15 / s</color>" : "") + (Metal ? "\n<color=#BFE8FF>IMPLANTS: metal white</color>" : "") + "\n<size=80%>white: bone   grey: soft tissue   black: air";
                    case Kind.Ct: return where + $"\nWINDOW {WinNames[m_Window]}\nlevel {Windows[m_Window].x:0} HU, width {Windows[m_Window].y:0} HU\nslice at {m_C.y * 100f:0} cm" + (Helical ? "\n<color=#9FE8FF>HELICAL</color>" : "");
                    case Kind.Mri:
                    {
                        var q = Seqs[m_Seq];
                        return where + $"\n{PlaneNames[m_Plane]}  {SeqNames[m_Seq]}\nTR {q.x:0} ms  TE {q.y:0} ms" + (q.z > 0f ? $"  TI {q.z:0}" : "") + $"\nslice at {m_C.y * 100f:0} cm";
                    }
                    case Kind.Pet:
                        return m_Mip ? where + "\nFDG, 1 hour after the injection" + (Spin ? "\n<color=#FFC080>TURNING</color>" : "") + "\n<size=80%>black: most sugar used - brain, heart, bladder (normal)"
                            : where + $"\n{PetViews[m_View]}   SUV 0 - 7\nslice at {m_C.y * 100f:0} cm\n<size=80%>" + (m_View == 0 ? "yellow-white: the most sugar used" : m_View == 1 ? "black: the most sugar used" : "the CT under the PET");
                    default:
                        if (Scanning) return where + $"\n<color=#FFD080>SCANNING  {m_Reveal * 100f:0} %</color>";
                        return where + "\n" + DexaViews[m_View] + (m_DexaText.Length > 0 ? "\n" + m_DexaText : "") + "\n<size=75%><alpha=#AA>from the atlas model, not a measurement";
                }
            }

            public override string Subtitle() => Throttled(1, () => K switch
            {
                Kind.Xray => "X-rays: photons of 30 to 120 keV   |   a chest X-ray: about 0.02 mSv, a few days of natural background",
                Kind.Ct => "the tube and detector turn round you 3 times a second   |   an abdomen CT: about 8 mSv, three years of background",
                Kind.Mri => "1.5 tesla, 30 000 times the Earth's field   |   radio waves, no ionising radiation   |   loud: the gradient coils knock",
                Kind.Pet => "a sugar carrying radioactive fluorine-18 (half-life 110 min)   |   about 7 mSv for the PET, more with the CT",
                _ => "two X-ray energies tell bone from soft tissue   |   about 0.001 - 0.01 mSv, less than a day of background",
            });

            public override string StatusText() => Throttled(2, () => (Ready ? "<color=#9FFFB0>" + (string.IsNullOrEmpty(m_Place) ? "MOVED BY HAND" : m_PlaceName) + "</color>" : "<color=#FFD080>loading</color>") + "   in the picture: " + m_Seen2);

            public override string SideText() => Throttled(7, () => StatusText() + "\n" + (K switch
            {
                Kind.Xray => "<b>X-RAY</b>: a shadow picture. Dense tissue stops more of the beam: <b>bone white</b>, soft tissue grey, <b>air black</b>. Everything along each ray is added up - front and back overlap." +
                    "\nLow voltage (55 kV) for fine bones; high (120 kV) for the chest, so the ribs fade and the lungs show." +
                    (Metal ? "\n<b>IMPLANTS</b>: metal stops almost all of the beam - titanium, cobalt-chrome, the platinum tips of leads show brightest. Plastic (a hip's liner, a knee's insert) barely shows." : ""),
                Kind.Ct => "<b>CT</b>: the X-ray tube and detector spin round the body; from about a thousand views a turn the computer rebuilds each slice without overlap." +
                    "\nEvery point gets a CT number: water 0, fat -100, bone up to +1500, air -1000. The <b>WINDOW</b> picks which numbers get the greys.",
                Kind.Mri => "<b>MRI</b>: the strong field lines up the body's hydrogen; a radio pulse tips it, and its echo is the picture. Gradient coils choose the slice." +
                    "\n<b>T1</b>: fat bright, fluid dark.  <b>T2</b>: fluid bright.  <b>FLAIR</b>: T2 with the CSF made dark.  Flowing blood is black." +
                    "\nThe magnet is always on: no metal near it.",
                Kind.Pet => "<b>PET</b>: a sugar carrying radioactive fluorine (FDG) is injected; an hour later it is where cells burn the most sugar - the <b>brain</b>, the <b>heart</b>, and the <b>kidneys</b> and <b>bladder</b> as it is cleared. Fast-growing cancers burn sugar too, and light up." +
                    "\nEach positron meets an electron: two gamma rays fly apart, and the ring catches both. The CT in the same ring adds the anatomy under the colour.",
                _ => "<b>DEXA</b>: two X-ray energies at once. Bone and soft tissue absorb them in different ratios, so the scanner separates them: the <b>bone mineral</b> along each ray, in g/cm2." +
                    "\nMeasured at the lumbar spine and the hip, it is compared with a young adult's (the T-score): -2.5 or lower is osteoporosis. The whole body splits into bone, fat and lean.",
            }) +
                "\n<size=80%><alpha=#AA>Computed from the atlas at 3 mm with real tissue values" + (K == Kind.Pet ? " (a typical uptake per tissue; no tumour is simulated)" : K == Kind.Dexa ? " (the bone's 3 mm shell part cortex, part marrow: a model, so no T-score)" : "") +
                "; real scanners resolve " + (K == Kind.Pet ? "about 4 mm" : "below 1 mm") + ". The body stands, so the machine stands round it (most scans are lying down).");

            public override Vector3 Focus() => K == Kind.Dexa || (K == Kind.Pet && m_Mip) ? new Vector3(m_C.x, m_C.y, 0f) : m_C;
            public override Vector3 CloseView() => K switch
            {
                Kind.Xray => -m_Beam * 0.9f + Vector3.up * 0.15f + Vector3.right * 0.25f,
                Kind.Dexa => new Vector3(0.5f, 0.2f, 1.1f),
                Kind.Pet when m_Mip => new Vector3(0.5f, 0.2f, 2.2f),
                _ => new Vector3(0.6f, 0.35f, 1.2f),
            };
            public override string Report() => $"{Id} place {m_Place} centre {m_C} " + K switch
            {
                Kind.Xray => $"kv {Kvs[m_Kv]} src {m_Src} metal {(Metal ? m_Metal.Count : 0)}",
                Kind.Ct => $"window {WinNames[m_Window]}",
                Kind.Mri => $"{PlaneNames[m_Plane]} {SeqNames[m_Seq]}",
                Kind.Pet => m_Mip ? $"MIP angle {m_MipAngle:0}" : PetViews[m_View],
                _ => $"{DexaViews[m_View]} reveal {m_Reveal:0.00} {m_DexaText.Replace("\n", "; ")}",
            } + $" seen {m_Seen2}";
            public bool PictureReady => Ready && !m_Dirty && !m_FirstShot && !Scanning;

            static Mesh QuadMesh()
            {
                var m = new Mesh { name = "Scan quad" };
                m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) };
                m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
                m.triangles = new[] { 0, 2, 1, 1, 2, 3 };
                m.RecalculateBounds(); return m;
            }
        }
    }
}
