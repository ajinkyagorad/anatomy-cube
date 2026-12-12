using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using K = Anatomy.SurgeryLandmarks;

namespace Anatomy
{
    /// <summary>
    /// SURGERY round 1 (0.2.52): keyhole (laparoscopic) and robot-assisted surgery, shown on the atlas's own abdomen.
    /// Text and numbers come from the fact-checked script "Surgery 3 - laparoscopic and robotic" (sources listed in the
    /// app, SOURCES page); the re-check and its eight wording changes are in surgery/ROUND1-PLAN.md.
    ///
    /// Everything stands on points MEASURED on the atlas (SurgeryLandmarks, surgery/tools/surgery_landmarks.py): the four
    /// port sites on the skin with the wall's layers under each, the gallbladder's centre line, the bile duct. Two things
    /// the atlas does not have - the common hepatic duct above the junction and the cystic artery - are drawn as thin
    /// lines and labelled "drawn, not an atlas mesh". The atlas's organs stay in their resting place: the wall lifted by
    /// the gas is a glowing grid in front of the atlas's own wall, and the pulls on the gallbladder are arrows.
    ///   keyhole      ports and trocars (the wall's layers under each port, a trocar's two seals)
    ///   co2          the gas dome, why CO2, what the anaesthetist watches
    ///   scope        the laparoscope (0 / 30 degrees) and the long tools: grab one, it pivots at its port
    ///   gallbladder  the hepatocystic triangle and the Critical View of Safety
    ///   robot        the fulcrum's limits, the arms and their remote centre, the wrist, 3 to 1 scaling
    ///   evidence     what trials found; the WHO checklist
    /// </summary>
    public partial class AnatomyCubeSection
    {
        internal sealed class SurgeryLab : VitalsLab
        {
            readonly string m_Kind;
            public SurgeryLab(AnatomyCubeSection s, string kind) : base(s) { m_Kind = kind; }
            public override string Id => "surgery-" + m_Kind;
            public override string Title => m_Title;
            public override string LiveHint => m_Live;
            public override bool MonitorHidden => true;
            string m_Title = "SURGERY", m_Live = "";
            string[] m_Stages = { "all" };
            string m_How = "", m_Numbers = "", m_Sources = "";
            int m_Page;
            static readonly string[] PageNames = { "HOW IT WORKS", "NUMBERS", "SOURCES" }, PageShort = { "HOW", "NUMBERS", "SOURCES" };
            const string NotAdvice = "\n<alpha=#99>Educational, not medical advice.<alpha=#FF>";

            static readonly Color Steel = new Color(0.72f, 0.74f, 0.78f, 1f), Dark = new Color(0.16f, 0.17f, 0.2f, 1f), Polymer = new Color(0.9f, 0.92f, 0.95f, 1f);
            static readonly Color Seal = new Color(0.95f, 0.55f, 0.2f, 1f), Valve = new Color(0.3f, 0.6f, 0.95f, 1f), Clip = new Color(0.95f, 0.85f, 0.35f, 1f);
            static readonly Color Gas = new Color(0.55f, 0.85f, 1f, 0.5f), Amber = new Color(1f, 0.75f, 0.25f, 0.9f), Green = new Color(0.45f, 1f, 0.6f, 0.9f), Red = new Color(1f, 0.35f, 0.3f, 0.9f);

            // Parts appear as the narration reaches them (a step's "state"); Mode 1 = straight tools only, 2 = robot only.
            sealed class Part { public VitProp P; public int Stage, Until = 99, Mode; public Vector3 Base, Slide; public float Shown = -1f; public bool Rides; public Tool T; }
            sealed class Tool { public VitProp P, Wrist; public int Port; public float Len; public bool Robot; public Vector3 Tip, Rest, GrabH, GrabTip; public Quaternion Roll = Quaternion.identity, WristRot = Quaternion.identity; public string What; }
            sealed class Tag { public TextMeshPro T; public Vector3 At; public int Stage, Until = 99, Mode; public Tool Follow; public bool Rides; }
            readonly List<Part> m_Parts = new List<Part>();
            readonly List<Tool> m_Tools = new List<Tool>();
            readonly List<Tag> m_Tags = new List<Tag>();
            readonly List<Vector4> m_Placed = new List<Vector4>();   // labels placed this frame: x, y, width, height as seen from the eye
            int m_Stage = -1;
            Bounds m_Frame = new Bounds(new Vector3(0.03f, 1.1f, 0.07f), Vector3.one * 0.34f);
            Vector3 m_Focus = new Vector3(0.03f, 1.1f, 0.09f), m_Close = new Vector3(0.22f, 0.02f, 0.5f);

            // State the controls change.
            float m_Pressure, m_PressureShown;          // mmHg asked for / drawn
            static readonly float[] Pressures = { 0f, 8f, 12f, 15f };
            int m_PressureIdx;
            bool m_VentAdjusted; float m_GasMin, m_Rise, m_Vent = 1f;   // model minutes with gas in, CO2 rise (fraction), ventilation factor
            int m_Port;                                 // keyhole: the port whose wall layers are read out
            bool m_Angled = true;                       // scope: 30 degree tip
            int m_Checks;                               // gallbladder: Critical View checks done (0-3)
            bool m_Robot;                               // robot: straight tools or the robot
            Tool m_Held; float m_HeldT; Vector3 m_HandMove, m_TipMove;

            // ---- geometry helpers --------------------------------------------------------------------------------------

            static float Amount(float mmHg) => mmHg <= 0f ? 0f : (1f - Mathf.Exp(-mmHg / 6f)) / (1f - Mathf.Exp(-15f / 6f));
            /// <summary>How far the wall is drawn lifted at (x, y): a drawing aid ("several centimetres"), not a measurement.</summary>
            float Lift(float x, float y)
            {
                float wx = Mathf.Cos(Mathf.Clamp01(Mathf.Abs(x) / 0.15f) * Mathf.PI * 0.5f); wx *= wx;
                float wy = Mathf.Pow(Mathf.Sin(Mathf.Clamp01((y - 0.86f) / 0.38f) * Mathf.PI), 0.8f);
                return 0.04f * Amount(m_PressureShown) * wx * wy;
            }
            Vector3 Lifted(Vector3 p) => p + Vector3.forward * Lift(p.x, p.y);
            static float SkinZ(float x, float y)
            {
                float fx = Mathf.Clamp((x - K.GridX0) / K.GridStep, 0f, K.GridW - 1.001f), fy = Mathf.Clamp((y - K.GridY0) / K.GridStep, 0f, K.GridH - 1.001f);
                int i = (int)fx, j = (int)fy; float u = fx - i, v = fy - j;
                float a = Mathf.Lerp(K.GridZ[j * K.GridW + i], K.GridZ[j * K.GridW + i + 1], u), b = Mathf.Lerp(K.GridZ[(j + 1) * K.GridW + i], K.GridZ[(j + 1) * K.GridW + i + 1], u);
                return Mathf.Lerp(a, b, v);
            }
            /// <summary>Where a tool pivots: the middle of the wall under port i, riding on the lifted wall.</summary>
            Vector3 Pivot(int i) => Lifted(K.PortSkin[i] - K.PortNormal[i] * (K.PortWall[i] * 0.5f));
            static float Hash(int n) { unchecked { uint h = (uint)n * 747796405u + 2891336453u; h = ((h >> (int)((h >> 28) + 4)) ^ h) * 277803737u; return ((h >> 22) ^ h) / 4294967295f; } }

            Mesh Build(Action<VitMeshBuilder> make, out int tris) { var b = new VitMeshBuilder(); make(b); return b.Build("Surgery " + m_Kind, out tris); }
            Part Add(Mesh mesh, int tris, Vector3 pos, Quaternion rot, int stage, Vector3 slide, int until = 99, int mode = 0, bool rides = false, float scale = 1f)
            {
                var p = new VitProp { Name = "surgery", Mesh = mesh, Tris = tris, Pos = pos, Rot = rot, InBoxes = true, Visible = false, Scale = scale };
                Props.Add(p); var part = new Part { P = p, Stage = stage, Until = until, Mode = mode, Base = pos, Slide = slide, Rides = rides }; m_Parts.Add(part); return part;
            }
            Tag Label(string text, Vector3 at, int stage, int until = 99, int mode = 0, Tool follow = null, bool rides = false)
            {
                var t = new Tag { T = MakeLabel(text, 0.1f), At = at, Stage = stage, Until = until, Mode = mode, Follow = follow, Rides = rides };
                t.T.text = text; t.T.fontMaterial.renderQueue = 4500;   // after the see-through anatomy, or a label behind the liver comes out dim
                t.T.gameObject.SetActive(false); m_Tags.Add(t); return t;
            }

            /// <summary>A trocar: the sleeve through the wall (z = 0 at the skin, +z inward) under its valve housing.</summary>
            void TrocarMesh(VitMeshBuilder b, float mm, float inside, bool glass)
            {
                float r = mm * 0.0005f + 0.0008f, hr = 0.011f + mm * 0.0007f; Color body = glass ? new Color(0.8f, 0.9f, 1f, 0.28f) : Polymer;
                b.Cylinder(Vector3.zero, Quaternion.identity, r, r, inside - 0.1f, inside, glass ? body : Steel, 20, false);
                b.Cylinder(Vector3.zero, Quaternion.identity, hr, hr, inside - 0.14f, inside - 0.1f, body, 24, !glass);
                // the gas tap on the housing's side
                b.Cylinder(new Vector3(0f, hr, inside - 0.115f), Quaternion.LookRotation(Vector3.up), 0.003f, 0.003f, 0f, 0.016f, Polymer, 10);
                if (!glass) return;
                // inside the housing: the septum seal (a ring that hugs the tool) above the duckbill valve (two lips that close)
                b.Ring(Vector3.zero, Quaternion.identity, mm * 0.00042f, hr - 0.0015f, inside - 0.132f, inside - 0.129f, Seal, 32);
                for (int s = -1; s <= 1; s += 2)
                    b.Box(new Vector3(0f, s * hr * 0.3f, inside - 0.113f), new Vector3(hr * 1.5f, 0.0012f, 0.017f), Quaternion.AngleAxis(s * 24f, Vector3.right), Valve);
            }

            /// <summary>A straight tool: origin at the handle, +z down the shaft, tip at z = len.</summary>
            static void ToolMesh(VitMeshBuilder b, string what, float len)
            {
                if (what == "scope")
                {
                    b.Cylinder(Vector3.zero, Quaternion.identity, 0.005f, 0.005f, 0f, len, Steel, 20);
                    b.Cylinder(Vector3.zero, Quaternion.identity, 0.016f, 0.016f, -0.09f, -0.02f, Dark, 20);          // the camera head
                    b.Cylinder(Vector3.zero, Quaternion.identity, 0.009f, 0.009f, -0.02f, 0f, Steel, 16);            // eyepiece
                    b.Cylinder(new Vector3(0f, 0f, 0.02f), Quaternion.LookRotation(Vector3.up), 0.004f, 0.004f, 0f, 0.035f, Steel, 12);   // the light post
                    return;
                }
                if (what == "robot")
                {
                    b.Cylinder(Vector3.zero, Quaternion.identity, 0.004f, 0.004f, 0f, len, Dark, 16);                 // the 8 mm shaft
                    b.Box(new Vector3(0f, 0f, -0.04f), new Vector3(0.05f, 0.07f, 0.08f), Quaternion.identity, Polymer);   // the drive housing
                    return;
                }
                b.Cylinder(Vector3.zero, Quaternion.identity, 0.0025f, 0.0025f, 0f, len - 0.018f, Dark, 12);
                b.Cylinder(Vector3.zero, Quaternion.identity, 0.009f, 0.009f, -0.004f, 0.01f, Dark, 16);              // the wheel that turns the shaft
                b.Box(new Vector3(0f, -0.006f, -0.04f), new Vector3(0.012f, 0.03f, 0.075f), Quaternion.identity, Dark);
                for (int s = 0; s < 2; s++) b.Ring(new Vector3(0f, -0.04f - s * 0.012f, -0.035f - s * 0.035f), Quaternion.LookRotation(Vector3.right), 0.009f, 0.012f, -0.002f, 0.002f, Dark, 20);   // the finger rings
                float open = what == "clips" ? 14f : what == "shears" ? 9f : 11f; Color jaw = what == "clips" ? Clip : Steel;
                for (int s = -1; s <= 1; s += 2)
                    b.Box(new Vector3(0f, s * 0.0022f, len - 0.009f), new Vector3(0.003f, 0.0012f, 0.018f), Quaternion.AngleAxis(-s * open, Vector3.right), jaw);
            }

            Tool AddTool(string what, int port, Vector3 tip, int stage, int until = 99, int mode = 0, bool robot = false)
            {
                float len = robot ? 0.42f : 0.33f;
                var mesh = Build(b => ToolMesh(b, robot ? "robot" : what, len), out int tris);
                var part = Add(mesh, tris, tip, Quaternion.identity, stage, Vector3.zero, until, mode);
                part.P.Grabbable = true; part.P.GrabRadius = robot ? 0.06f : 0.05f; part.P.GrabCentre = new Vector3(0f, 0f, -0.04f);
                var t = new Tool { P = part.P, Port = port, Len = len, Robot = robot, Tip = tip, Rest = tip, What = what };
                if (robot && what != "scope")
                {
                    // the wrist: a joint and two jaws, 2 cm, turned by the hand itself
                    var wm = Build(b =>
                    {
                        b.Sphere(Vector3.zero, 0.0042f, Steel, 8);
                        for (int s = -1; s <= 1; s += 2) b.Box(new Vector3(0f, s * 0.0022f, 0.011f), new Vector3(0.003f, 0.0012f, 0.02f), Quaternion.AngleAxis(-s * 11f, Vector3.right), Steel);
                    }, out int wt);
                    t.Wrist = Add(wm, wt, tip, Quaternion.identity, stage, Vector3.zero, until, mode).P;
                }
                part.T = t; m_Tools.Add(t); return t;
            }

            /// <summary>Put a tool where its tip and its port say: the shaft always passes through the port.</summary>
            void Pose(Tool t, float inserted = 1f)
            {
                Vector3 piv = Pivot(t.Port), d = t.Tip - piv; float inside = d.magnitude; if (inside < 1e-4f) return; d /= inside;
                Vector3 tip = piv + d * Mathf.Lerp(-0.03f, inside, inserted);
                t.P.Rot = Quaternion.LookRotation(d, t.Roll * Vector3.up); t.P.Pos = tip - d * t.Len;
                if (t.Wrist != null) { t.Wrist.Pos = tip; t.Wrist.Rot = t.P.Held ? t.WristRot : t.P.Rot * Quaternion.AngleAxis(25f * Mathf.Sin(S.Now * 1.3f + t.Port), Vector3.right); }
            }

            // ---- grabbing a tool ---------------------------------------------------------------------------------------

            Tool ToolOf(VitProp p) { foreach (var t in m_Tools) if (t.P == p) return t; return null; }
            public override void PropGrabbed(VitProp p)
            {
                var t = ToolOf(p); if (t == null) return;
                m_Held = t; t.GrabH = p.Pos; t.GrabTip = t.Tip; m_HeldT = S.Now; m_HandMove = m_TipMove = Vector3.zero;
            }
            public override void PropMoved(VitProp p)
            {
                var t = ToolOf(p); if (t == null) return;
                Vector3 hand = p.Pos, piv = Pivot(t.Port); Quaternion handRot = p.Rot;
                if (t.Robot)
                {
                    // The robot: the tip follows the hand, 3 to 1, smoothed (the tremor filter); the arm keeps the shaft through the port.
                    Vector3 want = t.GrabTip + (hand - t.GrabH) / 3f;
                    Vector3 d = want - piv; float inside = Mathf.Clamp(d.magnitude, 0.03f, t.Len - 0.1f); want = piv + d.normalized * inside;
                    float dt = Mathf.Clamp(S.Now - m_HeldT, 0f, 0.1f); m_HeldT = S.Now;
                    t.Tip = Vector3.Lerp(t.Tip, want, 1f - Mathf.Exp(-dt * 14f));
                    t.WristRot = handRot;
                }
                else
                {
                    // A straight tool: the hand holds the handle, the wall holds the shaft - so the tip goes the other way.
                    Vector3 d = piv - hand; float outside = Mathf.Clamp(d.magnitude, 0.05f, t.Len - 0.03f); d = d.normalized;
                    t.Tip = piv + d * (t.Len - outside);
                    Vector3 up = handRot * Vector3.up; up -= d * Vector3.Dot(up, d);
                    if (up.sqrMagnitude > 1e-4f) t.Roll = Quaternion.FromToRotation(Vector3.up, up.normalized);
                }
                m_HandMove = hand - t.GrabH; m_TipMove = t.Tip - t.GrabTip;
                Pose(t);
            }
            public override void PropReleased(VitProp p) { m_Held = null; }

            static string Way(Vector3 v)
            {
                float ax = Mathf.Abs(v.x), ay = Mathf.Abs(v.y), az = Mathf.Abs(v.z);
                string dir = ax >= ay && ax >= az ? (v.x > 0 ? "to the body's right" : "to the body's left") : ay >= az ? (v.y > 0 ? "up" : "down") : (v.z > 0 ? "forward" : "back");
                return $"{v.magnitude * 100f:0.0} cm {dir}";
            }

            // ---- the six sequences -------------------------------------------------------------------------------------

            public override void Begin()
            {
                switch (m_Kind)
                {
                    case "keyhole": BuildKeyhole(); break;
                    case "co2": BuildCo2(); break;
                    case "scope": BuildScope(); break;
                    case "gallbladder": BuildGallbladder(); break;
                    case "robot": BuildRobot(); break;
                    default: BuildEvidence(); break;
                }
                m_PressureShown = m_Pressure;
                foreach (var t in m_Tools) Pose(t);
                Controls.Add(new LabControl { Label = () => "PAGE: " + PageShort[m_Page], Click = () => m_Page = (m_Page + 1) % 3, Tip = "The side text: how it works, the numbers, the sources." });
            }

            void Trocars(int stage, bool tags)
            {
                for (int i = 0; i < 4; i++)
                {
                    int k = i; float inside = K.PortWall[i] + 0.015f;
                    var mesh = Build(b => TrocarMesh(b, K.PortMm[k], inside, false), out int tris);
                    Add(mesh, tris, K.PortSkin[i], Quaternion.LookRotation(-K.PortNormal[i]), stage, K.PortNormal[i] * 0.12f, 99, 0, true);
                    if (tags) Label($"{K.PortMm[i]:0} mm", K.PortSkin[i] + K.PortNormal[i] * 0.15f, stage, 99, 0, null, true);
                }
            }

            Vector3 TriangleCentre => (K.GallbladderNeckTip + K.DuctJunction + K.DrawnHepaticDuctEnd) / 3f;
            void Tools(int scopeStage, int toolStage, int mode, bool robot)
            {
                Vector3 look = TriangleCentre + new Vector3(0f, -0.01f, 0.01f), p0 = K.PortSkin[0];
                var sc = AddTool("scope", 0, p0 + (look - p0).normalized * 0.1f, scopeStage, 99, mode, robot);
                int n = K.GallbladderLine.Length;
                var a = AddTool(m_Kind == "gallbladder" ? "clips" : "dissector", 1, Vector3.Lerp(K.GallbladderNeckTip, K.DuctJunction, 0.5f) + new Vector3(0f, -0.004f, 0.008f), toolStage, 99, mode, robot);
                var g1 = AddTool("grasper", 2, K.GallbladderLine[n - 3] + new Vector3(0f, 0f, 0.006f), toolStage, 99, mode, robot);
                var g2 = AddTool("grasper", 3, K.GallbladderLine[0] + new Vector3(0.004f, -0.004f, 0.004f), toolStage, 99, mode, robot);
                if (m_Kind == "scope")
                {
                    Label("laparoscope 10 mm", Vector3.zero, scopeStage, 99, mode, sc);
                    Label("dissector 5 mm", Vector3.zero, toolStage, 99, mode, a); Label("grasper 5 mm", Vector3.zero, toolStage, 99, mode, g1); Label("grasper 5 mm", Vector3.zero, toolStage, 99, mode, g2);
                }
            }

            void BuildKeyhole()
            {
                m_Title = "KEYHOLE SURGERY  -  PORTS AND TROCARS";
                m_Stages = new[] { "open", "ports", "wall", "seals", "sealed" };
                m_Live = "PORT on the hand menu reads the wall's layers under each port";
                Trocars(1, true);
                // One trocar, three times its size, its housing shown as glass: the two seals.
                Vector3 at = new Vector3(0.3f, 1.16f, 0.2f);
                var mesh = Build(b => TrocarMesh(b, 12f, 0.1f, true), out int tris);
                Add(mesh, tris, at, Quaternion.LookRotation(new Vector3(0.25f, -1f, 0f)), 3, new Vector3(0.1f, 0f, 0f), 99, 0, false, 3f);
                Label("<color=#F29034>septum seal</color>  hugs the tool", at + new Vector3(0.06f, 0.1f, 0f), 3);
                Label("<color=#4D99F2>duckbill valve</color>  shuts when the tool is out", at + new Vector3(0.06f, 0.035f, 0f), 3);
                Label("trocar, shown 3 x its size", at + new Vector3(0.06f, -0.2f, 0f), 3);
                Label("open surgery: one cut, 10-20 cm", new Vector3(0.05f, 1.2f, 0.16f), 0, 0);
                m_How = "<b>Open surgery</b> reaches the organs through one cut 10 to 20 cm long, through skin, fat, fascia, muscle and the peritoneum. Repairing those layers is much of the pain afterwards.\n<b>Keyhole (laparoscopic) surgery</b> uses 3 or 4 openings of 5 to 12 mm. In each sits a <b>trocar</b>: a sleeve whose blunt cone tip parts the wall instead of cutting it. Here: four ports of a common layout for a gallbladder operation.\nIn its housing a <b>septum seal</b> hugs the tool and a <b>duckbill valve</b> shuts when the tool is out, so the abdomen stays gas-tight." + NotAdvice;
                m_Numbers = "Open cut: 10-20 cm.  Ports: 3 or 4, each 5-12 mm.\n<b>The wall under each port, measured on this atlas</b> (depth below the skin):\n"
                    + $"umbilical: {K.PortLayers[0]} - on the midline there is no muscle, only the linea alba\nepigastric: {K.PortLayers[1]}\nmidclavicular: {K.PortLayers[2]}\naxillary: {K.PortLayers[3]}\n<alpha=#99>The atlas has no peritoneum mesh and no fat layer; the patient lies on the back, head up - the atlas stands.<alpha=#FF>";
                m_Sources = "Sabiston Textbook of Surgery, 21st ed. (2021): minimally invasive surgery.\nSchwartz's Principles of Surgery, 11th ed. (2019): minimally invasive surgery.\nPort sites and wall layers: measured on the Z-Anatomy atlas meshes (CC BY-SA 4.0).\nScript: Surgery 3 - laparoscopic and robotic (fact-checked 8 Nov 2026).";
                Controls.Add(new LabControl { Label = () => "PORT: " + K.PortName[m_Port].ToUpperInvariant(), Click = () => m_Port = (m_Port + 1) % 4, Tip = "Which port's wall layers the side text reads out (measured on the atlas)." });
            }

            void BuildCo2()
            {
                m_Title = "KEYHOLE SURGERY  -  THE CO2 DOME";
                m_Stages = new[] { "flat", "inflate", "why", "blood", "vent", "dome" };
                m_Live = "PRESSURE lifts the wall; VENTILATOR answers the rising CO2";
                m_Frame = new Bounds(new Vector3(0f, 1.06f, 0.08f), Vector3.one * 0.4f);
                Trocars(0, false);
                Label("the wall, lifted by the gas", new Vector3(0.1f, 1.02f, 0.2f), 1);
                m_How = "The sealed trocars make the abdomen a closed chamber. An <b>insufflator</b> pumps carbon dioxide in through a trocar's side tap and holds the pressure at about 12 to 15 mmHg. The soft wall lifts off the organs into a dome: room to see and to work.\n<b>Why CO2?</b> It does not burn, so heat tools are safe inside. And it dissolves in blood over 20 times more readily than oxygen, about 40 times more than nitrogen, so it is carried away to the lungs and breathed out.\nThe glowing grid is the lifted wall; the atlas's own wall and organs stay in place. The lift is drawn, not measured." + NotAdvice;
                m_Numbers = "Pressure: about 12-15 mmHg. Lower (8-10 mmHg): a Cochrane review found only low-quality evidence of less shoulder pain; still debated.\nCO2 solubility in blood: over 20 x oxygen, about 40 x nitrogen.\nBreathed-out (end-tidal) CO2: normal about 35-45 mmHg. It rises about 15-25 % over the first 20-30 minutes <b>if the ventilator is left unchanged</b>, so the anaesthetist raises the breathing rate.\nOxygen saturation kept about 95-100 %; resting heart rate about 60-100 a minute.\n<alpha=#99>The readout here is a simple model of those ranges: 1 second = 1 minute.<alpha=#FF>";
                m_Sources = "Miller's Anesthesia, 10th ed. (2024): anesthesia for laparoscopic and robotic surgery.\nAtkinson et al., Circulation 2017;135:700-710.\nGurusamy et al., Cochrane Database Syst Rev 2014, CD006930.\nDoyle, Cooper: Physiology, Carbon Dioxide Transport. StatPearls (2023).";
                Controls.Add(new LabControl { Label = () => $"PRESSURE: {m_Pressure:0} mmHg", Click = () => { m_PressureIdx = (m_PressureIdx + 1) % Pressures.Length; m_Pressure = Pressures[m_PressureIdx]; if (!S.VitalsLive) S.SetVitalsLive(true); }, On = () => m_Pressure > 0f, Tip = "The gas pressure in the abdomen: 0, 8, 12 or 15 mmHg." });
                Controls.Add(new LabControl { Label = () => m_VentAdjusted ? "VENTILATOR: ADJUSTED" : "VENTILATOR: UNCHANGED", Click = () => { m_VentAdjusted = !m_VentAdjusted; if (!S.VitalsLive) S.SetVitalsLive(true); }, On = () => m_VentAdjusted, Tip = "Leave the breathing rate as it was, or raise it to breathe out the extra CO2." });
            }

            void BuildScope()
            {
                m_Title = "KEYHOLE SURGERY  -  SCOPE AND TOOLS";
                m_Stages = new[] { "scope", "angle", "tools", "fulcrum", "seal" };
                m_Live = "grab a tool by its handle: it pivots at its port. SCOPE switches 0 / 30 degrees";
                m_Pressure = 12f;
                Trocars(0, false); Tools(0, 2, 0, false);
                m_How = "Through the umbilical port goes the <b>laparoscope</b>: a rigid telescope 5 to 10 mm thick with its own light. The picture is shown magnified on the monitor, about 10 to 15 times close up.\nMany scopes look 30 degrees to the side. Turning the scope about its own axis then looks round a corner without sweeping the shaft.\nThe working tools are rigid rods about 30 cm long with 5 to 12 mm jaws: graspers, scissors, clip appliers, staplers. Vessels are sealed with bipolar jaws or ultrasonic shears, which heat and fuse the wall's collagen before cutting.\n<b>Grab a handle:</b> move it left and the tip goes right. The wall is the pivot." + NotAdvice;
                m_Numbers = "Laparoscope: 5-10 mm thick (here 10 mm, 33 cm).  Tools: about 30 cm long (here 5 mm, 33 cm), jaws 5-12 mm.\nTip angle: 0 or about 30 degrees.\nUltrasonic shears: about 55,500 vibrations a second.\nA straight tool has 4 freedoms: in and out, turning about its axis, and tilting two ways at the port.\n<alpha=#99>The atlas's organs stay in their resting place: in an operation the liver is lifted and the tools pass under it.<alpha=#FF>";
                m_Sources = "Schwartz's Principles of Surgery, 11th ed. (2019): minimally invasive surgery; surgical energy devices.\nSabiston Textbook of Surgery, 21st ed. (2021).";
                Controls.Add(new LabControl { Label = () => m_Angled ? "SCOPE: 30 DEGREES" : "SCOPE: 0 DEGREES", Click = () => m_Angled = !m_Angled, On = () => m_Angled, Tip = "A straight-ahead scope, or one that looks 30 degrees to the side. Grab and turn it." });
            }

            void BuildGallbladder()
            {
                m_Title = "KEYHOLE SURGERY  -  GALLBLADDER, THE CRITICAL VIEW";
                m_Stages = new[] { "organ", "retract", "clear", "plate", "two", "clips", "out" };
                m_Live = "CRITICAL VIEW ticks the three checks; the clips come only after all three";
                m_Pressure = 12f;
                m_Frame = new Bounds((K.GallbladderFundus + K.DuctJunction) * 0.5f + new Vector3(0f, 0.005f, 0f), Vector3.one * 0.13f);
                m_Focus = m_Frame.center; m_Close = new Vector3(0.1f, -0.06f, 0.3f);
                Trocars(1, false); Tools(1, 1, 0, false);
                // Clips: two on the cystic duct (the gallbladder's own narrow neck), two on the drawn cystic artery.
                int n = K.GallbladderLine.Length; Vector3 d0 = K.GallbladderLine[n - 1], d1 = K.GallbladderNeckTip, a0 = K.DrawnCysticArteryFrom, a1 = K.DrawnCysticArteryTo;
                var cm = Build(b =>
                {
                    for (int k = 0; k < 2; k++)
                    {
                        b.Box(Vector3.Lerp(d0, d1, 0.35f + 0.4f * k), new Vector3(0.0075f, 0.0012f, 0.0028f), Quaternion.LookRotation(d1 - d0), Clip);
                        b.Box(Vector3.Lerp(a0, a1, 0.35f + 0.3f * k), new Vector3(0.005f, 0.0012f, 0.0024f), Quaternion.LookRotation(a1 - a0), Clip);
                    }
                }, out int ct);
                Add(cm, ct, Vector3.zero, Quaternion.identity, 5, Vector3.zero);
                Label("<color=#FF5A4D>cystic artery</color> <size=75%>drawn - not an atlas mesh", Vector3.Lerp(a0, a1, 0.5f) + new Vector3(0.012f, 0.004f, 0.012f), 0);
                Label("<color=#73FF99>common hepatic duct</color> <size=75%>drawn - not an atlas mesh", K.DrawnHepaticDuctEnd + new Vector3(-0.07f, 0.008f, 0.012f), 0);
                Label("cystic duct <size=75%>the gallbladder's narrow neck", K.GallbladderNeckTip + new Vector3(0.012f, 0.012f, 0.01f), 0);
                m_How = "The gallbladder hangs under the right lobe of the liver. Its <b>cystic duct</b> joins the bile duct; the <b>cystic artery</b> feeds it.\nGraspers lift its top toward the right shoulder and pull its neck down and out. That opens the <b>hepatocystic triangle</b> (often called Calot's triangle): cystic duct, common hepatic duct, lower edge of the liver.\n<b>Critical View of Safety</b> (Strasberg) before any clip:\n1. the triangle cleared of fat and fibrous tissue;\n2. the lower third of the gallbladder freed from the liver bed;\n3. two and only two structures seen entering the gallbladder.\nThen clips on duct and artery, a cut between them, and the gallbladder leaves in a pouch through the umbilical port.\nThe atlas's organ stays in place: the arrows show the pulls." + NotAdvice;
                m_Numbers = "Keyhole against open removal: 38 randomised trials, 2,338 patients (Cochrane, Keus 2006): no difference in overall complications, hospital stay about 3 days shorter, back to normal activity about 3 weeks sooner.\nIf the Critical View cannot be reached (scarring, inflammation), the surgeon converts to an open operation: about 1-5 % of planned gallbladder operations. That is a safety decision, not a failure.\n<alpha=#99>On this atlas the gallbladder is 55 mm long. The atlas has no separate cystic duct, cystic artery or common hepatic duct mesh.<alpha=#FF>";
                m_Sources = "Strasberg, Hertl, Soper. J Am Coll Surg 1995;180:101-125.\nKeus et al., Cochrane Database Syst Rev 2006, CD006231.\nAsad, Wang, Jones: Laparoscopic Cholecystectomy. StatPearls (2023).\nSchwartz's Principles of Surgery, 11th ed. (2019): gallbladder and the extrahepatic biliary system.";
                Controls.Add(new LabControl { Label = () => $"CRITICAL VIEW: {m_Checks} OF 3", Click = () => { m_Checks = (m_Checks + 1) % 4; if (!S.VitalsLive) S.SetVitalsLive(true); }, On = () => m_Checks == 3, Tip = "Tick the three checks of the Critical View of Safety, one by one. Clips only after all three." });
            }

            void BuildRobot()
            {
                m_Title = "ROBOT-ASSISTED SURGERY";
                m_Stages = new[] { "fulcrum", "freedom", "arms", "centre", "wrist", "scale" };
                m_Live = "MODE: grab a straight tool, then the robot's - the tip follows the hand, 3 to 1";
                m_Pressure = 12f;
                m_Frame = new Bounds(new Vector3(0.04f, 1.12f, 0.1f), Vector3.one * 0.36f);
                Trocars(0, false); Tools(0, 0, 1, false); Tools(2, 2, 2, true);
                // The arms' common boom, above and in front of the abdomen (the cart and the surgeon's console are not drawn).
                var bm = Build(b => b.Box(Vector3.zero, new Vector3(0.4f, 0.028f, 0.035f), Quaternion.identity, Dark), out int bt);
                Add(bm, bt, Boom, Quaternion.identity, 2, new Vector3(0f, 0.15f, 0.2f), 99, 2);
                Label("remote centre: the arm pivots here", K.PortSkin[2] + new Vector3(0.05f, -0.03f, 0.06f), 3, 99, 2, null, true);
                m_How = "A straight tool pivots at the wall, so the tip moves opposite to the hand, and it has no wrist: sewing in a narrow space is awkward.\nIn a <b>robot-assisted system</b> the surgeon sits at a console; a cart beside the patient holds 3 or 4 arms; a computer links them. The surgeon controls every movement - the robot does nothing on its own, and the arms lock when the surgeon looks away.\nEach arm turns about a fixed point, the <b>remote centre</b>, where the sleeve crosses the wall: very little sideways force on the port.\nThe 8 mm tool ends in a cable-driven <b>wrist</b>. The computer undoes the mirror effect, filters hand tremor and scales motion, for example 3 to 1.\nGeneric arms; the cart and console are not drawn." + NotAdvice;
                m_Numbers = "Straight tool: 4 freedoms. Robot tool: about 7 counting the grip - in and out, turning, two tilts at the port, wrist pitch, wrist yaw, grip.\nTool shaft: 8 mm.\nHand tremor filtered: about 6-12 a second.\nScaling, for example 3 to 1: a 3 cm sweep of the hand moves the tip 1 cm.\nVision: two lenses side by side give each eye its own picture - depth.\nNo direct touch on most systems: the surgeon judges force by watching the tissue.";
                m_Sources = "Intuitive Surgical: da Vinci Xi / X system user manual and instrument guide (2024).\nSabiston Textbook of Surgery, 21st ed. (2021): robotics.\nAORN Guidelines for Perioperative Practice (2024): sterile technique, robotic draping.";
                Controls.Add(new LabControl { Label = () => m_Robot ? "MODE: ROBOT 3 TO 1" : "MODE: STRAIGHT TOOLS", Click = () => { m_Robot = !m_Robot; if (!S.VitalsLive) S.SetVitalsLive(true); }, On = () => m_Robot, Tip = "Straight tools (the tip mirrors the hand) or the robot (the tip follows the hand, three times smaller)." });
            }
            static readonly Vector3 Boom = new Vector3(0.05f, 1.42f, 0.5f);

            void BuildEvidence()
            {
                m_Title = "KEYHOLE AND ROBOT  -  WHAT TRIALS FOUND";
                m_Stages = new[] { "touch", "pelvis", "rectum", "gallbladder", "checklist" };
                m_Live = "PAGE on the hand menu: the numbers and the sources";
                m_Pressure = 12f;
                m_Frame = new Bounds(new Vector3(0.02f, 1.02f, 0.06f), Vector3.one * 0.44f);
                Trocars(0, false);
                Label("deep pelvis: where a wrist helps most", new Vector3(0.06f, 0.83f, 0.14f), 1, 2);
                Label("open upper abdomen: straight tools do well", new Vector3(0.1f, 1.16f, 0.16f), 3, 3);
                m_How = "Robot help is not better everywhere; it depends on the place.\n<b>Deep, narrow pelvis</b> (removing the prostate): a Cochrane review suggests shorter stays and fewer transfusions than open surgery; long-term function and cancer results are still debated.\n<b>Rectal cancer</b> (ROLARR trial): conversion to open surgery was similar with and without the robot.\n<b>Routine gallbladder removal</b>: in over a million patients, robot assistance was linked to more serious bile duct injuries than ordinary keyhole surgery.\nRobots also cost more and take longer to set up.\nOpen, keyhole or robot: every team runs the <b>WHO Surgical Safety Checklist</b> - Sign In, Time Out, Sign Out." + NotAdvice;
                m_Numbers = "ROLARR (2017): 471 patients; conversion to open 8.1 % with the robot, 12.2 % without - not a significant difference.\nKalata (2023): over 1 million Medicare patients; serious bile duct injury 0.7 % with the robot, 0.2 % without; overall complications similar.\nKeyhole against open gallbladder removal (Keus 2006): 38 trials, 2,338 patients; about 3 days less in hospital.\nWHO checklist: three pauses - Sign In, Time Out, Sign Out.";
                m_Sources = "Jayne et al., JAMA 2017;318:1569-1580 (ROLARR).\nKalata et al., JAMA Surg 2023;158:1303-1310.\nIlic et al., Cochrane Database Syst Rev 2017, CD009625.\nKeus et al., Cochrane Database Syst Rev 2006, CD006231.\nHaynes et al., N Engl J Med 2009;360:491-499 (WHO checklist).";
            }

            public override void End()
            {
                foreach (var p in m_Parts) if (p.P.Mesh != null) UnityEngine.Object.Destroy(p.P.Mesh);
                foreach (var t in m_Tags) if (t.T != null) UnityEngine.Object.Destroy(t.T.gameObject);
            }

            // ---- running -----------------------------------------------------------------------------------------------

            bool ModeOk(int mode) => mode == 0 || (mode == 2) == m_Robot;
            int St(string name) => Array.IndexOf(m_Stages, name);

            public override void Tick(float dt, double t)
            {
                bool live = S.VitalsLive;
                int stage = live ? m_Stages.Length : Array.IndexOf(m_Stages, State);
                if (stage < 0 && !live) stage = m_Stage;
                m_Stage = stage;
                if (!live)
                {
                    // the narration drives what the controls drive when live
                    if (m_Kind == "co2") { m_Pressure = stage >= 1 ? 12f : 0f; m_VentAdjusted = stage >= St("vent"); }
                    if (m_Kind == "gallbladder") m_Checks = Mathf.Clamp(stage - 1, 0, 3);
                    if (m_Kind == "robot") m_Robot = stage >= St("arms");
                }
                m_PressureShown = Mathf.MoveTowards(m_PressureShown, m_Pressure, dt * 6f);
                // The CO2 the blood carries (a simple model of the script's ranges; 1 s = 1 min).
                if (m_Pressure > 0f) m_GasMin += dt; else m_GasMin = Mathf.Max(0f, m_GasMin - dt * 3f);
                m_Rise = 0.2f * (1f - Mathf.Exp(-m_GasMin / 10f));
                m_Vent = Mathf.MoveTowards(m_Vent, m_VentAdjusted ? 1f + m_Rise : 1f, dt * 0.04f);

                float now = S.Now; bool clips = m_Kind != "gallbladder" || m_Checks >= 3;
                foreach (var p in m_Parts)
                {
                    bool show = p.Stage <= m_Stage && m_Stage <= p.Until && ModeOk(p.Mode);
                    if (m_Kind == "gallbladder" && p.Stage == 5) show = clips && (live || m_Stage >= 5);
                    if (show && p.Shown < 0f) p.Shown = now;
                    if (!show) p.Shown = -1f;
                    p.P.Visible = show;
                    float k = show ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((now - p.Shown) / 1.2f)) : 0f;
                    if (p.T != null) { if (!p.P.Held) Pose(p.T, k); if (p.T.Wrist != null) p.T.Wrist.Visible = show; }
                    else if (p.P != null && !IsWrist(p.P)) p.P.Pos = (p.Rides ? Lifted(p.Base) : p.Base) + p.Slide * (1f - k);
                }
            }
            bool IsWrist(VitProp p) { foreach (var t in m_Tools) if (t.Wrist == p) return true; return false; }

            float EtCo2 => 40f * (1f + m_Rise) / m_Vent;

            public override string SideText() => Throttled(7, () =>
            {
                string state = "";
                switch (m_Kind)
                {
                    case "keyhole": state = $"<color=#9FD8FF>{K.PortName[m_Port]} port, {K.PortMm[m_Port]:0} mm: {K.PortLayers[m_Port]}</color>"; break;
                    case "co2":
                        state = $"<color=#9FD8FF>abdomen {m_PressureShown:0} mmHg</color>   end-tidal CO2 <color={(EtCo2 > 45.5f ? "#FFB37A" : "#9FFFB0")}>{EtCo2:0} mmHg</color>   breathing rate x {m_Vent:0.00}"
                            + (m_GasMin > 0.5f ? $"   <alpha=#99>{m_GasMin:0} min of gas<alpha=#FF>" : ""); break;
                    case "scope": case "robot":
                        if (m_Held != null && m_HandMove.magnitude > 0.004f)
                            state = m_Held.Robot ? $"<color=#9FFFB0>hand {Way(m_HandMove)}  ->  tip {Way(m_TipMove)}: same way, 3 to 1</color>"
                                : $"<color=#FFB37A>hand {Way(m_HandMove)}  ->  tip {Way(m_TipMove)}: the wall is the pivot</color>";
                        else state = m_Kind == "robot" ? (m_Robot ? "<color=#9FFFB0>ROBOT: grab a tool's housing</color>" : "<color=#FFB37A>STRAIGHT TOOLS: grab a handle</color>") : $"<color=#9FD8FF>scope tip: {(m_Angled ? "30" : "0")} degrees</color>";
                        break;
                    case "gallbladder":
                        string Tick(int i, string s) => (m_Checks > i ? "<color=#9FFFB0>[x] " : "<color=#FFB37A>[ ] ") + s + "</color>";
                        state = Tick(0, "triangle cleared") + "   " + Tick(1, "lower third off the liver bed") + "   " + Tick(2, "two structures only") + (m_Checks >= 3 ? "\n<color=#9FFFB0>Critical View reached: clips on</color>" : "\n<color=#FFB37A>no clips yet</color>"); break;
                }
                string head = $"<b>{PageNames[m_Page]}</b>   <alpha=#88><size=80%>page {m_Page + 1} of 3 - PAGE on the hand menu<alpha=#FF></size>";
                return (state.Length > 0 ? state + "\n" : "") + head + "\n" + (m_Page == 0 ? m_How : m_Page == 1 ? m_Numbers : m_Sources);
            });

            public override Vector3 Focus() => m_Focus;
            public override Vector3 CloseView() => m_Close;
            public override bool BoxesAlways => true;
            public override bool LiveBoxes(out Bounds b2, out Bounds b3, out bool show3) { b2 = m_Frame; b3 = default; show3 = false; return true; }
            public override string[] ReviewPlaces() => m_Kind == "co2" ? new[] { "default", "p0", "p15" } : m_Kind == "robot" ? new[] { "default", "straight" } : m_Kind == "scope" ? new[] { "default", "0deg" } : m_Kind == "gallbladder" ? new[] { "default", "unchecked" } : new[] { "default" };
            public override void Place(string name)
            {
                m_Pressure = name == "p0" ? 0f : name == "p15" ? 15f : m_Kind == "keyhole" ? 0f : 12f; m_PressureShown = m_Pressure;
                m_Robot = m_Kind == "robot" && name != "straight"; m_Angled = name != "0deg"; m_Checks = name == "unchecked" ? 0 : 3;
            }
            public override string Report() => $"surgery {m_Kind} stage {m_Stage}/{m_Stages.Length} pressure {m_PressureShown:0.0} lift@umbilicus {Lift(K.PortSkin[0].x, K.PortSkin[0].y) * 1000f:0} mm etco2 {EtCo2:0.0} checks {m_Checks} robot {m_Robot} parts {m_Parts.Count} tools {m_Tools.Count}";

            // ---- drawing -----------------------------------------------------------------------------------------------

            void Arrow(Vector3 a, Vector3 b, Color c, float w)
            {
                Glow.Line(a, b, c, w);
                Vector3 d = (b - a).normalized, side = Vector3.Cross(d, Vector3.forward); if (side.sqrMagnitude < 0.01f) side = Vector3.Cross(d, Vector3.up); side.Normalize();
                float h = Mathf.Min(0.012f, (b - a).magnitude * 0.35f);
                Glow.Line(b, b - d * h + side * h * 0.5f, c, w); Glow.Line(b, b - d * h - side * h * 0.5f, c, w);
            }
            void Path(IList<Vector3> pts, Color c, float w) { for (int i = 1; i < pts.Count; i++) Glow.Line(pts[i - 1], pts[i], c, w); }

            public override void Draw(Matrix4x4 body2world)
            {
                DrawProps(body2world);
                Glow.Clear();
                float time = S.Now; bool live = S.VitalsLive;

                // The wall lifted by the gas: a grid riding in front of the atlas's own skin.
                float amount = Amount(m_PressureShown);
                if (amount > 0.01f)
                {
                    Vector3 P(int i, int j) { float x = K.GridX0 + i * K.GridStep, y = K.GridY0 + j * K.GridStep; return new Vector3(x, y, K.GridZ[j * K.GridW + i] + 0.002f + Lift(x, y)); }
                    for (int j = 0; j < K.GridH; j++)
                        for (int i = 0; i < K.GridW; i++)
                        {
                            float x = K.GridX0 + i * K.GridStep, y = K.GridY0 + j * K.GridStep, l = Lift(x, y);
                            if (l < 0.0015f) continue;
                            var c = new Color(Gas.r, Gas.g, Gas.b, Mathf.Clamp01(l / 0.02f) * 0.42f);
                            if (i + 1 < K.GridW) Glow.Line(P(i, j), P(i + 1, j), c, 0.0012f);
                            if (j + 1 < K.GridH) Glow.Line(P(i, j), P(i, j + 1), c, 0.0012f);
                        }
                    if (m_Kind == "co2")
                    {
                        // The gas itself, between the organs and the lifted wall; from "blood" on, some of it drifts inward (dissolving).
                        bool absorb = live || m_Stage >= St("blood");
                        for (int k = 0; k < 70; k++)
                        {
                            float x = (Hash(k * 3) - 0.5f) * 0.24f, y = 0.92f + Hash(k * 3 + 1) * 0.26f, l = Lift(x, y); if (l < 0.004f) continue;
                            float ph = Mathf.Repeat(time * 0.12f + Hash(k * 3 + 2), 1f);
                            float z = SkinZ(x, y) - 0.022f + l * (absorb && k % 3 == 0 ? 1f - ph : 0.15f + 0.8f * Hash(k * 7 + (int)(time * 0.5f + k)));
                            Glow.Dot(new Vector3(x, y, z), new Color(Gas.r, Gas.g, Gas.b, absorb && k % 3 == 0 ? 0.75f * (1f - ph) : 0.5f), 0.0028f);
                        }
                    }
                }

                switch (m_Kind)
                {
                    case "keyhole":
                        if (m_Stage == 0) Glow.Line(new Vector3(0.002f, 1.06f, SkinZ(0f, 1.06f) + 0.004f), new Vector3(0.002f, 1.21f, SkinZ(0f, 1.21f) + 0.004f), Red, 0.0022f);   // an upper midline cut, 15 cm
                        if (m_Stage >= 2)
                        {
                            // the chosen port's way through the wall, and where each measured layer ends
                            Vector3 s = K.PortSkin[m_Port], n = K.PortNormal[m_Port];
                            Glow.Line(s + n * 0.02f, s - n * K.PortWall[m_Port], Amber, 0.0016f);
                            Glow.Dot(s, Amber, 0.006f); Glow.Dot(s - n * K.PortWall[m_Port], Green, 0.006f);
                        }
                        break;
                    case "scope":
                        if (m_Tools.Count > 0 && m_Tools[0].P.Visible && (live || m_Stage >= 1))
                        {
                            // what the scope sees: a cone from its tip, straight ahead or 30 degrees away from the light post
                            var sc = m_Tools[0]; Vector3 tip = sc.P.Pos + sc.P.Rot * new Vector3(0f, 0f, sc.Len);
                            Quaternion look = sc.P.Rot * Quaternion.AngleAxis(m_Angled ? 30f : 0f, Vector3.right);
                            for (int k = 0; k < 10; k++)
                            {
                                Quaternion q = look * Quaternion.AngleAxis(k * 36f, Vector3.forward) * Quaternion.AngleAxis(32f, Vector3.right);
                                Vector3 e = tip + q * Vector3.forward * 0.075f, e2 = tip + look * Quaternion.AngleAxis((k + 1) * 36f, Vector3.forward) * Quaternion.AngleAxis(32f, Vector3.right) * Vector3.forward * 0.075f;
                                Glow.Line(tip, e, new Color(1f, 0.95f, 0.7f, 0.35f), new Color(1f, 0.95f, 0.7f, 0.05f), 0.0012f); Glow.Line(e, e2, new Color(1f, 0.95f, 0.7f, 0.25f), 0.0008f);
                            }
                            Glow.Line(tip, tip + look * Vector3.forward * 0.085f, new Color(1f, 0.95f, 0.7f, 0.6f), 0.0012f);
                        }
                        if (!live && m_Stage == St("seal") && m_Tools.Count > 1)
                        {
                            var sh = m_Tools[1]; Vector3 tip = sh.P.Pos + sh.P.Rot * new Vector3(0f, 0f, sh.Len);
                            Glow.Dot(tip, new Color(1f, 0.85f, 0.4f, 0.5f + 0.4f * Mathf.Abs(Mathf.Sin(time * 30f))), 0.006f);
                        }
                        Pivots(live || m_Stage >= St("fulcrum"), false);
                        break;
                    case "gallbladder": DrawTriangle(time, live); break;
                    case "robot":
                        Pivots(true, m_Robot && (live || m_Stage >= St("centre")));
                        if (m_Robot)
                            foreach (var t in m_Tools)
                            {
                                if (!t.Robot || !t.P.Visible) continue;
                                // the arm: boom, elbow, tool housing (generic; drawn as lines)
                                Vector3 h = t.P.Pos + t.P.Rot * new Vector3(0f, 0f, -0.06f), b = Boom + new Vector3((t.Port - 1.5f) * 0.12f, -0.025f, 0f), el = (h + b) * 0.5f + new Vector3(0f, 0.04f, 0.1f);
                                var c = new Color(0.85f, 0.88f, 0.92f, 0.55f);
                                Glow.Line(b, el, c, 0.006f); Glow.Line(el, h, c, 0.006f); Glow.Dot(el, c, 0.008f);
                            }
                        else if (!live && m_Stage == St("freedom") && m_Tools.Count > 1)
                        {
                            // a straight tool's four freedoms, on the upper working tool
                            var t = m_Tools[1]; Vector3 hd = t.P.Pos, ax = t.P.Rot * Vector3.forward, up = t.P.Rot * Vector3.up, rt = t.P.Rot * Vector3.right;
                            Arrow(hd - ax * 0.02f, hd - ax * 0.07f, Green, 0.0016f); Arrow(hd + up * 0.03f, hd + up * 0.08f, Amber, 0.0016f); Arrow(hd + rt * 0.03f, hd + rt * 0.08f, Amber, 0.0016f);
                            for (int k = 0; k < 8; k++) { float a0 = k * 0.6f, a1 = a0 + 0.6f; Glow.Line(hd + ax * 0.04f + (up * Mathf.Cos(a0) + rt * Mathf.Sin(a0)) * 0.02f, hd + ax * 0.04f + (up * Mathf.Cos(a1) + rt * Mathf.Sin(a1)) * 0.02f, Gas, 0.0014f); }
                        }
                        if (m_Robot && !live && m_Stage == St("scale"))
                        {
                            // 3 to 1: a 3 cm sweep of the hand (with its tremor), 1 cm at the tip (steady)
                            Vector3 o = new Vector3(0.24f, 1.2f, 0.2f); Vector3 prevH = o, prevT = o + Vector3.down * 0.04f;
                            for (int k = 1; k <= 30; k++)
                            {
                                float u = k / 30f; Vector3 hp = o + new Vector3(u * 0.03f, Mathf.Sin(u * 55f + time * 50f) * 0.0012f, 0f), tp = o + Vector3.down * 0.04f + new Vector3(u * 0.01f, 0f, 0f);
                                Glow.Line(prevH, hp, Amber, 0.0012f); Glow.Line(prevT, tp, Green, 0.0012f); prevH = hp; prevT = tp;
                            }
                        }
                        break;
                    case "evidence":
                        if (!live && (m_Stage == 1 || m_Stage == 2)) Glow.Dot(new Vector3(0f, 0.83f, 0f), new Color(1f, 0.75f, 0.25f, 0.3f), 0.05f);
                        if (!live && m_Stage == 3) Glow.Dot(K.GallbladderLine[K.GallbladderLine.Length / 2], new Color(0.45f, 1f, 0.6f, 0.3f), 0.04f);
                        break;
                }
                DrawGlow(body2world);

                var cam = Camera.main; float scale = S.BodyScale; m_Placed.Clear();
                foreach (var tg in m_Tags)
                {
                    bool show = cam != null && tg.Stage <= m_Stage && m_Stage <= tg.Until && ModeOk(tg.Mode) && (tg.Follow == null || tg.Follow.P.Visible);
                    if (tg.T.gameObject.activeSelf != show) tg.T.gameObject.SetActive(show);
                    if (!show) continue;
                    Vector3 at = tg.Follow != null ? tg.Follow.P.Pos + tg.Follow.P.Rot * new Vector3(0f, 0.03f, -0.02f) : tg.Rides ? Lifted(tg.At) : tg.At;
                    Vector3 lp = body2world.MultiplyPoint3x4(at);
                    // No label over another: as seen from the eye, a label that would cover an earlier one moves up or down clear of it.
                    Vector3 cp = cam.transform.position, cr = cam.transform.right, cu = cam.transform.up, cf = cam.transform.forward;
                    Vector2 pv = tg.T.GetPreferredValues();   // measured now: the cached preferred size is zero until the text has been drawn once
                    float z = Mathf.Max(0.05f, Vector3.Dot(lp - cp, cf)), w = Mathf.Clamp(pv.x, tg.T.fontSize * 0.3f, tg.T.fontSize * 6f) * scale / z, h = Mathf.Clamp(pv.y, tg.T.fontSize * 0.28f, tg.T.fontSize * 0.36f) * scale / z;   // measured in a render: a drawn line is about 0.28 of the font size tall
                    float x = Vector3.Dot(lp - cp, cr) / z, y = Vector3.Dot(lp - cp, cu) / z, y0 = y;
                    for (int pass = 0; pass < 3; pass++)
                        foreach (var q in m_Placed)
                        {
                            if (x > q.x + q.z || q.x > x + w) continue;
                            float need = (h + q.w) * 0.5f, dy = y - q.y;
                            if (Mathf.Abs(dy) < need) y = q.y + (dy >= 0f ? need : -need);
                        }
                    m_Placed.Add(new Vector4(x, y, w, h));
                    lp += cu * ((y - y0) * z);
                    tg.T.transform.SetPositionAndRotation(lp, Quaternion.LookRotation(lp - cam.transform.position, Vector3.up));
                    tg.T.transform.localScale = Vector3.one * scale;
                }
            }

            /// <summary>Each port's pivot: a dot where the wall holds the shaft; for the robot, a ring - the remote centre.</summary>
            void Pivots(bool show, bool rings)
            {
                if (!show) return;
                for (int i = 0; i < 4; i++)
                {
                    Vector3 p = Pivot(i); Glow.Dot(p, Amber, 0.007f);
                    if (!rings) continue;
                    Vector3 n = K.PortNormal[i], u = Vector3.Cross(n, Vector3.up).normalized, v = Vector3.Cross(n, u);
                    for (int k = 0; k < 16; k++) { float a0 = k * Mathf.PI / 8f, a1 = a0 + Mathf.PI / 8f; Glow.Line(p + (u * Mathf.Cos(a0) + v * Mathf.Sin(a0)) * 0.014f, p + (u * Mathf.Cos(a1) + v * Mathf.Sin(a1)) * 0.014f, Amber, 0.0012f); }
                }
            }

            void DrawTriangle(float time, bool live)
            {
                int n = K.GallbladderLine.Length;
                // What the atlas lacks, drawn thin: the common hepatic duct above the junction, the cystic artery.
                Glow.Line(K.DuctJunction, K.DrawnHepaticDuctEnd, Green, 0.0028f);
                Glow.Line(K.DrawnCysticArteryFrom, K.DrawnCysticArteryTo, Red, 0.0016f);
                if (live || m_Stage >= 1)
                {
                    // the two pulls: the top toward the right shoulder, the neck down and out (the atlas's organ stays put)
                    Arrow(K.GallbladderLine[0], K.GallbladderLine[0] + new Vector3(0.03f, 0.045f, -0.01f), Amber, 0.0018f);
                    Arrow(K.GallbladderLine[n - 3], K.GallbladderLine[n - 3] + new Vector3(0.03f, -0.025f, 0.012f), Amber, 0.0018f);
                }
                int checks = m_Checks; float pulse = 0.55f + 0.35f * Mathf.Abs(Mathf.Sin(time * 2.5f));
                // 1. the hepatocystic triangle: cystic duct, common hepatic duct, the liver's lower edge
                if (live || m_Stage >= 2)
                {
                    var c = checks >= 1 ? Green : new Color(Amber.r, Amber.g, Amber.b, pulse);
                    Vector3 a = K.DuctJunction, b = K.GallbladderLine[n - 2], top = K.DrawnHepaticDuctEnd, edge = b + (top - a);
                    Glow.Line(a, b, c, 0.0014f); Glow.Line(a, top, c, 0.0014f); Glow.Line(top, edge, c, 0.0014f); Glow.Line(edge, b, c, 0.0014f);
                }
                // 2. the lower third of the gallbladder, off the liver bed
                if (live || m_Stage >= 3)
                {
                    var c = checks >= 2 ? Green : new Color(Amber.r, Amber.g, Amber.b, pulse);
                    for (int i = n * 2 / 3; i < n; i++) Glow.Dot(K.GallbladderLine[i] + new Vector3(-0.004f, 0.006f, -0.004f) * (K.GallbladderRadius[i] / 0.008f), c, 0.004f);
                }
                // 3. two and only two structures entering the gallbladder
                if (live || m_Stage >= 4)
                {
                    var c = checks >= 3 ? Green : new Color(Amber.r, Amber.g, Amber.b, pulse);
                    Glow.Dot(K.GallbladderLine[n - 1], c, 0.006f); Glow.Dot(K.DrawnCysticArteryTo, c, 0.006f);
                }
            }
        }
    }
}
