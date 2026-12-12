using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using L = Anatomy.ImplantLandmarks;

namespace Anatomy
{
    /// <summary>
    /// IMPLANTS (0.2.44; 0.2.45 owner review: "the hip implant is wrongly placed ... the heart pump is at the wrong place, take
    /// a real heart ... it's anatomy, not cartoon ... the brain stimulation ... proper graphics and proper locations ... your
    /// Neuralink implant ... is just out in the air ... don't use made up stuff ... also explain spinal fixation ... a 15 cm
    /// rod ... use the tooth mesh for the crown").
    ///
    /// Every implant is placed from landmarks MEASURED on the atlas's own meshes (ImplantLandmarks, DataPipeline/cube/
    /// implant_landmarks.py): the femoral head's fitted centre and the femoral canal's centre line, each vertebra's pedicles
    /// and body, the molar's own long axis and its crown mesh, the veins' centre lines and the heart's chambers, the skull's
    /// inner and outer surface over the hand area of the motor cortex, the subthalamic nucleus from the thalami. Where a
    /// surgeon follows a convention (the hip cup's 42 degrees of inclination and 18 of anteversion, the DBS lead's 60 / 15
    /// degree trajectory) the convention is used. Parts appear part by part as the narration reaches them (a step's "state").
    ///   REPAIR:  hip, spine (L4-L5 fusion), spinefix (T9-L1 fixation of a T11 fracture), tooth, pacemaker, lvad, dbs.
    ///   ENHANCE: link (an N1-like brain-computer interface), chip (NFC chip in the hand web, fingertip magnet).
    /// </summary>
    public partial class AnatomyCubeSection
    {
        internal sealed partial class ImplantLab : VitalsLab
        {
            readonly string m_Kind;
            public ImplantLab(AnatomyCubeSection s, string kind) : base(s) { m_Kind = kind; }
            public override string Id => "implant-" + m_Kind;
            public override string Title => m_Title;
            public override string LiveHint => m_Live;
            public override bool MonitorHidden => true;   // the waveforms on request (hand menu: SHOW MONITOR); the side text explains
            string m_Title = "IMPLANT", m_Live = "", m_Card = "";
            string[] m_Stages = { "all" };

            static readonly Color Ti = new Color(0.66f, 0.68f, 0.72f, 1f), TiDark = new Color(0.45f, 0.47f, 0.5f, 1f), CoCr = new Color(0.8f, 0.82f, 0.86f, 1f), TiPorous = new Color(0.58f, 0.6f, 0.62f, 1f);
            static readonly Color Ceramic = new Color(0.96f, 0.94f, 0.88f, 1f), Poly = new Color(0.93f, 0.95f, 0.97f, 1f), Peek = new Color(0.82f, 0.7f, 0.5f, 1f);
            static readonly Color LeadInsul = new Color(0.82f, 0.86f, 0.9f, 1f), PtIr = new Color(0.92f, 0.88f, 0.74f, 1f), Graft = new Color(0.93f, 0.9f, 0.84f, 1f);

            sealed class Part { public VitProp P; public int Stage; public Vector3 Base, Slide; public float Shown = -1f; public bool Frame = true; public int Until = 99; }
            readonly List<Part> m_Parts = new List<Part>();
            int m_Stage = -1; bool m_WasLive;
            public bool Explode, Active = true;
            Vector3 m_Focus, m_Close = new Vector3(0.25f, 0.05f, 0.45f); float m_BoxSize = 0.16f;
            readonly List<Vector3[]> m_Lines = new List<Vector3[]>(); readonly List<int> m_LineStage = new List<int>(); readonly List<Color> m_LineCol = new List<Color>(); readonly List<float> m_LineW = new List<float>();
            TextMeshPro m_Label;
            Renderer m_Cursor, m_Target; Vector3 m_ScreenC; float m_ScreenS;
            Vector2 m_CursorPos, m_TargetPos = new Vector2(0.7f, 0f); float m_TargetT;

            void Add(Mesh mesh, int tris, Vector3 pos, Quaternion rot, int stage, Vector3 slide, bool frame = true, int until = 99)
            {
                if (mesh == null) return;
                var p = new VitProp { Name = m_Kind, Mesh = mesh, Tris = tris, Pos = pos, Rot = rot, InBoxes = true, Visible = false };
                Props.Add(p); m_Parts.Add(new Part { P = p, Stage = stage, Base = pos, Slide = slide, Frame = frame, Until = until });
            }
            Mesh Build(Action<VitMeshBuilder> make, out int tris) { var b = new VitMeshBuilder(); make(b); return b.Build("Implant " + m_Kind, out tris); }
            void Line(int stage, Color col, float w, params Vector3[] pts) { m_Lines.Add(pts); m_LineStage.Add(stage); m_LineCol.Add(col); m_LineW.Add(w); }
            static List<Vector3> Smooth(IList<Vector3> pts, int per = 6)
            {
                var o = new List<Vector3>();
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    Vector3 p0 = pts[Mathf.Max(i - 1, 0)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Mathf.Min(i + 2, pts.Count - 1)];
                    for (int k = 0; k < per; k++)
                    {
                        float t = k / (float)per, t2 = t * t, t3 = t2 * t;
                        o.Add(0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
                    }
                }
                o.Add(pts[pts.Count - 1]); return o;
            }
            Vector3 C(string name, Vector3 fallback) => S.Centroid(name, fallback);
            /// <summary>A point just under the skin near p (the skin's nearest point, depth metres in).</summary>
            Vector3 UnderSkin(Vector3 p, float depth, out Vector3 nOut) { var s = S.SkinNearest(p, out nOut); return s - nOut * depth; }

            void BuildKind()
            {
                SetVariants();
                switch (m_Kind)
                {
                    case "hip": BuildHip(); break;
                    case "spine": BuildSpine(new[] { "L4", "L5" }, null, "disc"); break;
                    case "spinefix": BuildSpine(m_Variant == 0 ? new[] { "T9", "T10", "T12", "L1" } : new[] { "T10", "T11", "T12" }, "T11", null); break;
                    case "tooth": BuildTooth(); break;
                    case "pacemaker": BuildPacemaker(); break;
                    case "lvad": BuildLvad(); break;
                    case "dbs": BuildDbs(); break;
                    case "link": BuildLink(); break;
                    case "chip": BuildChip(); break;
                    case "heal": BuildHeal(); break;
                    case "disc": BuildDisc(); break;
                    case "knee": BuildKnee(); break;
                    case "stent": BuildStent(); break;
                    case "lens": BuildLens(); break;
                }
                SetPages();
            }

            public override void Begin()
            {
                BuildKind();
                if (m_Kind == "link") ImageSize = new Vector2(0f, 0.12f);   // the decoded cursor's screen
                m_Label = MakeLabel("", 0.06f);
                bool active = m_Kind == "pacemaker" || m_Kind == "lvad" || m_Kind == "dbs" || m_Kind == "link";
                string onName = m_Kind == "pacemaker" ? "PACING" : m_Kind == "lvad" ? "PUMP" : m_Kind == "dbs" ? "STIMULATION" : "DECODER";
                if (active) Controls.Add(new LabControl { Label = () => onName + (Active ? " ON" : " OFF"), Click = () => { Active = !Active; if (!S.VitalsLive) S.SetVitalsLive(true); }, On = () => Active });
                Controls.Add(new LabControl { Label = () => "EXPLODE", Click = () => Explode = !Explode, On = () => Explode });
                // 0.2.47: the side text's pages (HOW IT WORKS, WHY HERE, HISTORY, KINDS, OTHER WAYS) and the device's real kinds.
                Controls.Add(new LabControl { Label = () => "PAGE: " + PageShort[m_Page], Click = NextPage, Tip = "The side text: how it works, why there, its history, its kinds, other ways." });
                if (m_Variants != null) Controls.Add(new LabControl { Label = () => Variant.Length <= 9 ? "KIND: " + Variant : Variant, Click = () => { m_Variant = (m_Variant + 1) % m_Variants.Length; Rebuild(); }, Tip = "Another real kind of this device, built in place." });
            }

            public override void End()
            {
                foreach (var p in m_Parts) if (p.P.Mesh != null) UnityEngine.Object.Destroy(p.P.Mesh);
                if (m_Label != null) UnityEngine.Object.Destroy(m_Label.gameObject);
            }

            // REPAIR ------------------------------------------------------------------------------------------------------

            void BuildHip()
            {
                m_Title = "HIP REPLACEMENT  -  REPAIR";
                m_Stages = new[] { "worn", "cup", "liner", "stem", "ball", "bone" };
                m_Card = "A worn hip (arthritis, a fracture) replaced by a new ball and socket.\n<b>Cup</b> titanium, its rough surface pressed into the pelvis; <b>liner</b> polyethylene; <b>stem</b> titanium down the thigh bone's hollow; <b>ball</b> ceramic, 32 mm.\nBone grows onto the titanium within weeks. About 9 in 10 still work after 15-20 years.\n<alpha=#BB>The atlas's own femoral head, shown as glass, is the part removed in surgery.";
                m_Live = "EXPLODE pulls the parts apart; everything sits where the atlas's right hip is";
                Vector3 head = L.HipHead;
                // The cup: at the hip's centre of rotation, set as surgeons aim it - 42 degrees of inclination, 18 of anteversion.
                float inc = 42f * Mathf.Deg2Rad, av = 18f * Mathf.Deg2Rad;
                Vector3 open = new Vector3(Mathf.Sin(inc) * Mathf.Cos(av), -Mathf.Cos(inc), Mathf.Sin(inc) * Mathf.Sin(av)).normalized;
                m_Focus = head + new Vector3(0.015f, -0.05f, 0f); m_Close = new Vector3(0.3f, -0.02f, 0.3f); m_BoxSize = 0.2f;
                float r = L.HipHeadR;
                // KIND: cementless (porous titanium cup, polyethylene liner, ceramic ball), cemented (an all-polyethylene cup and a
                // polished cobalt-chrome stem, each in a mantle of acrylic cement; a 28 mm metal ball) or ceramic on ceramic (36 mm).
                string hk = Variant; bool cemented = hk == "CEMENTED", cer = hk == "CERAMIC ON CERAMIC";
                float ballR = cemented ? 0.014f : cer ? 0.018f : 0.016f;
                if (cemented)
                {
                    Add(Build(b => b.Hemisphere(Vector3.zero, open, r + 0.0045f, r + 0.0025f, Cement, 24), out int tc0), tc0, head, Quaternion.identity, 1, -open * 0.07f);
                    Add(Build(b => b.Hemisphere(Vector3.zero, open, r + 0.0025f, ballR + 0.0001f, Poly, 24), out int tc1), tc1, head, Quaternion.identity, 2, open * 0.05f);
                }
                else
                {
                    Add(Build(b => b.Hemisphere(Vector3.zero, open, r + 0.0035f, r + 0.0005f, TiPorous, 24), out int t1), t1, head, Quaternion.identity, 1, -open * 0.07f);
                    Add(Build(b => b.Hemisphere(Vector3.zero, open, r + 0.0004f, ballR + 0.0001f, cer ? Ceramic : Poly, 22), out int t2), t2, head, Quaternion.identity, 2, open * 0.05f);
                }
                // The stem: the femoral canal's measured centre line, carried up to the greater trochanter's height; its neck
                // runs from there to the head's centre (the neck-shaft angle the atlas's own femur gives).
                var canal = L.HipCanal;
                Vector3 axis = (canal[4] - canal[1]).normalized;                   // down the shaft
                Vector3 top = canal[1] + (-axis) * ((0.836f - canal[1].y) / Mathf.Max(-axis.y, 0.1f));
                Vector3 tip = canal[1] + axis * ((canal[1].y - 0.672f) / Mathf.Max(-axis.y, 0.1f));
                Vector3 toHead = head - top;
                var stem = Build(b =>
                {
                    b.Cylinder(Vector3.zero, Quaternion.LookRotation(axis), 0.0105f, 0.0048f, 0f, Vector3.Distance(top, tip), cemented ? CoCr : Ti, 18, true);
                    if (cemented) b.Cylinder(axis * 0.025f, Quaternion.LookRotation(axis), 0.0118f, 0.0068f, 0f, Vector3.Distance(top, tip) - 0.022f, Cement, 18, true);   // the cement mantle
                    var sh = Quaternion.LookRotation(axis, Vector3.Cross(axis, toHead).normalized);
                    b.Box(axis * 0.014f + Vector3.ProjectOnPlane(toHead, axis).normalized * -0.003f, new Vector3(0.012f, 0.022f, 0.03f), sh, Ti);   // the shoulder
                    b.Cylinder(Vector3.zero, Quaternion.LookRotation(toHead.normalized), 0.0068f, 0.0058f, 0f, toHead.magnitude * 0.72f, Ti, 16, true);   // the neck
                    b.Cylinder(toHead * 0.72f, Quaternion.LookRotation(toHead.normalized), 0.0058f, 0.0052f, 0f, toHead.magnitude * 0.2f, CoCr, 14, true);  // the 12/14 taper
                }, out int t3);
                Add(stem, t3, top, Quaternion.identity, 3, -axis * 0.14f);
                Add(Build(b => b.Sphere(Vector3.zero, ballR, cemented ? CoCr : Ceramic, 18), out int t4), t4, head, Quaternion.identity, 4, open * 0.07f);
                if (cemented) m_Card = "A worn hip replaced, <b>cemented</b>: a polished cobalt-chrome stem and an all-polyethylene cup, each set in a 2 mm mantle of acrylic bone cement (PMMA) that grips the bone at once - for older, weaker bone. Ball 28 mm, cobalt-chrome.";
                else if (cer) m_Card = "A worn hip replaced, <b>ceramic on ceramic</b>: titanium cup and stem as in the cementless hip, but a ceramic liner and a 36 mm ceramic ball - the hardest-wearing pair, almost no wear debris; it can squeak.";
            }

            /// <summary>Pedicle screws (from each pedicle's measured entry, through its centre, into the body), rods through their
            /// heads on each side, and for a fusion the interbody cage at the disc; for a fixation the fractured level is skipped.</summary>
            void BuildSpine(string[] levels, string fractured, string disc)
            {
                bool fix = fractured != null;
                m_Title = fix ? "SPINAL FIXATION T9-L1  -  REPAIR" : "SPINAL FUSION L4-L5  -  REPAIR";
                m_Stages = fix ? new[] { "injury", "screws", "rods", "align", "heal" } : new[] { "disc", "screws", "rods", "cage", "fusion" };
                m_Card = fix
                    ? "A burst fracture of T11 after a fall or a crash: the broken vertebra can shift and press on the spinal cord.\n<b>FIXATION</b> holds the spine still while the bone heals: 8 titanium pedicle screws, 5.5 mm thick - 40 mm in T9 and T10, 35 mm in T12 and L1, each through its own pedicle angled 6-10 degrees in, never reaching the midline - and two contoured 15 cm rods.\nUnlike a fusion, nothing has to grow together; the rods can even come out after a year.\n<alpha=#BB>Screw paths measured on the atlas: each stays inside its pedicle and ends 80 % of the way to the front of the body. Discs and the spinal cord shown."
                    : "A worn, slipped or unstable L4-L5 disc pressing on the nerve roots.\n<b>FUSION</b> joins the two vertebrae for good: 4 titanium pedicle screws (6.5 x 40 mm, angled 15 degrees in at L4 and 22 at L5), 2 rods, and a PEEK cage packed with bone graft in the disc space.\nOver 6-12 months bone grows through the cage; the metal only holds things still meanwhile.\n<b>FIXATION</b> (see SPINE FIX) holds a broken spine while it heals, without joining it.";
                m_Live = fix ? "EXPLODE pulls the screws and rods apart; T11, between them, is the broken one" : "EXPLODE pulls the screws, rods and cage apart";
                if (fix && Variant.StartsWith("SHORT")) m_Card = "A burst fracture of T11 after a fall or a crash.\n<b>SHORT FIXATION</b>: screws one level above (T10) and below (T12), plus two shorter 'index' screws into the broken T11 itself, which help push its height back; two rods about 9 cm long. Less of the spine is held, more motion kept - for a fracture that is unstable but not badly crushed.\nThe metal holds while the bone heals, about 3 months; it can come out after a year.";
                Vector3 Lm(string name) { var f = typeof(ImplantLandmarks).GetField(name); return f != null ? (Vector3)f.GetValue(null) : Vector3.zero; }
                var heads = new List<Vector3>[2] { new List<Vector3>(), new List<Vector3>() };
                Vector3 centre = Vector3.zero;
                foreach (var lv in levels)
                {
                    Vector3 body = Lm("Body" + lv);
                    centre += body;
                    for (int s = 0; s < 2; s++)
                    {
                        string side = s == 0 ? "R" : "L";
                        // The measured corridor: in through the pedicle at the level's own medial angle, parallel to the
                        // endplates, ending 80 % of the way to the front of the body - a stock length, never across the midline.
                        Vector3 start = Lm("Entry" + lv + side), tipP = Lm("ScrewTip" + lv + side);
                        float len = Vector3.Distance(start, tipP);
                        float rad = lv.StartsWith("T") ? 0.00275f : 0.00325f;   // 5.5 mm thoracic, 6.5 mm lumbar
                        var rot = Quaternion.LookRotation((tipP - start).normalized);
                        Add(Build(b => b.Screw(Vector3.zero, rot, rad, len, 0.0055f, 0.011f, Ti, TiDark), out int t), t, start, Quaternion.identity, 1, -(tipP - start).normalized * 0.06f);
                        heads[s].Add(start - (tipP - start).normalized * 0.009f);
                    }
                }
                centre /= levels.Length;
                for (int s = 0; s < 2; s++)
                {
                    var h = heads[s]; h.Sort((a, b) => b.y.CompareTo(a.y));
                    var pts = new List<Vector3> { h[0] + (h[0] - h[1]).normalized * 0.008f };
                    pts.AddRange(h); pts.Add(h[h.Count - 1] + (h[h.Count - 1] - h[h.Count - 2]).normalized * 0.008f);
                    var path = Smooth(pts, 5);
                    Vector3 a = path[0];
                    for (int i = 0; i < path.Count; i++) path[i] -= a;
                    Add(Build(b => b.Tube(path, fix ? 0.00275f : 0.0028f, CoCr, 10), out int t), t, a, Quaternion.identity, 2, new Vector3(0f, 0f, -0.05f));
                }
                if (disc != null)
                {
                    var db = S.StructureBounds("Intervertebral disc L4-L5", new Vector3(0f, 0.998f, -0.01f), 0.03f);
                    Vector3 cs = new Vector3(db.size.x * 0.62f, db.size.y * 0.85f, db.size.z * 0.6f);
                    Color cage = Variant == "TITANIUM CAGE" ? TiPorous : Peek;
                    Add(Build(b => { b.Box(Vector3.zero, cs, Quaternion.identity, cage); b.Box(Vector3.zero, new Vector3(cs.x * 0.5f, cs.y * 1.02f, cs.z * 0.45f), Quaternion.identity, new Color(0.95f, 0.88f, 0.75f, 1f)); }, out int tc), tc,
                        db.center, Quaternion.identity, 3, new Vector3(0.05f, 0f, -0.04f));
                }
                m_Focus = centre + new Vector3(0f, 0f, -0.02f); m_Close = fix ? new Vector3(0.16f, 0.06f, -0.2f) : new Vector3(0.12f, 0.04f, -0.16f); m_BoxSize = fix ? 0.22f : 0.14f;
            }

            void BuildTooth()
            {
                m_Title = "DENTAL IMPLANT  -  REPAIR";
                m_Stages = new[] { "lost", "screw", "heal", "abutment", "crown" };
                m_Card = "A titanium root for a tooth lost to decay, gum disease or an accident - here the lower left first molar.\n<b>Screw</b> titanium, 4.6 x 11 mm, along the tooth's own axis; <b>abutment</b> a titanium post through the gum; <b>crown</b> ceramic, the molar's own shape.\nBone grows onto titanium in 3-6 months (osseointegration). The screw stays clear of the nerve canal below.\nAbout 95 % still in place after 10 years.";
                m_Live = "EXPLODE lifts the crown and abutment off the screw";
                Vector3 up = (L.ToothCrown - L.ToothRoot).normalized;
                Vector3 cerv = L.ToothRoot + up * ((L.ToothCervical - L.ToothRoot.y) / Mathf.Max(up.y, 0.2f));
                m_Focus = cerv; m_Close = new Vector3(-0.1f, 0.03f, 0.1f); m_BoxSize = 0.05f;
                var down = Quaternion.LookRotation(-up);
                bool zr = Variant == "ZIRCONIA";
                Add(Build(b => b.Screw(Vector3.zero, down, 0.0021f, 0.011f, 0.0024f, 0.0012f, zr ? Ceramic : Ti, zr ? Ceramic : Ti), out int t1), t1, cerv - up * 0.0008f, Quaternion.identity, 1, up * 0.03f);
                Add(Build(b => b.Cylinder(Vector3.zero, Quaternion.LookRotation(up), 0.0021f, 0.0016f, 0f, 0.004f, zr ? Ceramic : TiDark, 14, true), out int t2), t2, cerv, Quaternion.identity, zr ? 1 : 3, up * 0.025f);   // zirconia: one piece
                if (zr) m_Card = "A <b>zirconia</b> implant: white ceramic, root and post in one piece (no abutment screw), no metal - for thin gums where titanium would show grey, or a metal allergy. 4.5 x 11 mm, along the molar's own axis; bone bonds to zirconia almost as well as to titanium. Crown: the molar's own shape, in ceramic.";
                // The crown: the atlas's own molar crown (its triangles above the cervical line), in ceramic.
                float cy = L.ToothCervical;
                var crown = S.StructureMesh("Lower first molar tooth.l", p => p.y > cy + 0.0005f, Ceramic, out int tc);
                if (crown != null) Add(crown, tc, Vector3.zero, Quaternion.identity, 4, up * 0.03f);
            }

            Vector3 m_RaTip, m_RvTip; readonly float[] m_PaceLen = new float[2];
            void BuildPacemaker()
            {
                m_Title = "PACEMAKER  -  REPAIR";
                m_Stages = new[] { "block", "pocket", "leads", "pacing" };
                m_Card = "For a heart whose AV node no longer passes the beat on (complete heart block).\n<b>Generator</b> titanium, 4.5 cm, in a pocket under the skin below the left collarbone; <b>leads</b> through the axillary and subclavian veins, the brachiocephalic vein and the superior vena cava into the right atrium's appendage and the right ventricle's tip.\nIt senses every beat and paces only when needed: a 1 ms, 2-3 V pulse. Battery 8-12 years; the leads stay.\n<alpha=#BB>Leads 52 cm (atrium) and 58 cm (ventricle), the spare coiled under the generator.";
                m_Live = "PACING OFF shows the heart block it treats: atria and ventricles out of step";
                if (Variant == "LEADLESS")
                {
                    // A leadless pacemaker: a 25.9 x 6.7 mm capsule (Micra-like) up the femoral vein and IVC, through the tricuspid valve,
                    // fixed by four nitinol tines to the right ventricle's wall near the apex; it paces from its tip. No pocket, no leads.
                    m_Card = "A <b>leadless pacemaker</b>: the whole pacemaker in a 26 x 7 mm, 2 g capsule, pushed up a vein from the groin through the inferior vena cava and the tricuspid valve, and hooked by four flexible tines into the wall of the right ventricle. It senses and paces the ventricle from its tip; newer ones also feel the atria contract. No pocket, no leads to break or get infected; battery 8-13 years.";
                    m_Focus = new Vector3(-0.03f, 1.29f, 0.05f); m_Close = new Vector3(-0.15f, 0.04f, 0.3f); m_BoxSize = 0.12f;
                    m_RaTip = L.RaAppendage; m_RvTip = L.RvApex;
                    Vector3 d = (L.Tricuspid - L.RvApex).normalized, cap = L.RvApex + d * 0.0145f;
                    Add(Build(b => { b.Cylinder(Vector3.zero, Quaternion.LookRotation(d), 0.00335f, 0.00335f, -0.0112f, 0.0112f, Ti, 18, false); b.Sphere(d * 0.0112f, 0.00335f, Ti, 12); b.Sphere(-d * 0.0112f, 0.00335f, PtIr, 12); }, out int tcap), tcap, cap, Quaternion.identity, 2, d * 0.05f);
                    Vector3 e1 = Vector3.Cross(d, Vector3.up).normalized, e2 = Vector3.Cross(d, e1);
                    for (int k = 0; k < 4; k++) { float an = k * Mathf.PI * 0.5f; Vector3 o = e1 * Mathf.Cos(an) + e2 * Mathf.Sin(an); Vector3 b0 = cap - d * 0.0125f; Line(2, new Color(0.85f, 0.85f, 0.9f, 0.9f), 0.0003f, b0, b0 - d * 0.0015f + o * 0.002f, b0 - d * 0.0005f + o * 0.0035f); }
                    // Its route: from the groin up the inferior vena cava into the right atrium.
                    Line(1, new Color(0.6f, 0.8f, 1f, 0.45f), 0.0006f, new Vector3(0.03f, 1.05f, 0.0f), new Vector3(0.025f, 1.2f, 0.0f), L.RaCentre, L.Tricuspid);
                }
                else
                {
                var skin = S.SkinNearest(new Vector3(-0.08f, 1.363f, 0.12f), out var n);
                Vector3 gen = skin - n * 0.009f;
                var face = Quaternion.LookRotation(n, Vector3.ProjectOnPlane(Vector3.up + Vector3.right * 0.3f, n).normalized);
                m_Focus = new Vector3(-0.03f, 1.33f, 0.04f); m_Close = new Vector3(-0.2f, 0.07f, 0.45f); m_BoxSize = 0.2f;
                Add(Build(b =>
                {
                    b.Cylinder(Vector3.zero, Quaternion.identity, 0.022f, 0.022f, -0.003f, 0.003f, Ti, 32, true);
                    b.Box(new Vector3(0f, 0.024f, 0f), new Vector3(0.026f, 0.011f, 0.0062f), Quaternion.identity, new Color(0.82f, 0.9f, 0.95f, 1f));   // the header
                }, out int tg), tg, gen, face, 1, n * 0.05f);
                Vector3 port = gen + face * new Vector3(0f, 0.03f, 0f);
                m_RaTip = L.RaAppendage; m_RvTip = L.RvApex;
                Vector3 venousEntry = L.SubclavianLat + new Vector3(-0.012f, -0.004f, 0.006f);
                // Each lead is a stock length (atrial 52 cm, ventricular 58 cm); what the veins do not take is coiled in the pocket,
                // under the generator, as implanters leave it.
                var veins = new List<Vector3> { (gen + venousEntry) * 0.5f + n * 0.002f, venousEntry, L.SubclavianLat, L.SubclavianMed, L.BrachioL, (L.BrachioL + L.BrachioR) * 0.5f, L.BrachioR, L.SvcTop, L.SvcBottom, L.RaCentre };
                var raAfter = new List<Vector3>(veins) { (L.RaCentre + L.RaAppendage) * 0.5f + new Vector3(0f, -0.006f, 0f), L.RaAppendage };   // a J-curve up into the appendage
                var rvAfter = new List<Vector3>(veins) { L.Tricuspid, (L.Tricuspid + L.RvApex) * 0.5f, L.RvApex };
                Vector3 pocket = gen - n * 0.0055f;
                var ra = WithCoil(new List<Vector3> { port, port - n * 0.004f + face * new Vector3(0.003f, -0.01f, 0f) }, raAfter, pocket, n, 0.017f, 0.52f, out m_PaceLen[0]);
                var rv = WithCoil(new List<Vector3> { port, port - n * 0.004f - face * new Vector3(0.003f, 0.01f, 0f) }, rvAfter, pocket - n * 0.0025f, n, 0.014f, 0.58f, out m_PaceLen[1]);
                Add(Build(b => { b.Tube(ra, 0.0011f, LeadInsul, 6); b.Tube(rv, 0.0011f, LeadInsul, 6); b.Sphere(m_RaTip, 0.0016f, PtIr, 6); b.Sphere(m_RvTip, 0.0016f, PtIr, 6); }, out int tl), tl, Vector3.zero, Quaternion.identity, 2, Vector3.zero);
                }
                Scope.Window = 6.0;
                Scope.Add("ECG II", new Color(0.35f, 1f, 0.5f), -1.2f, 1.6f, t => PacedEcg(t), "mV");
                Scope.Add("PACER", new Color(1f, 0.85f, 0.3f), -0.1f, 1.1f, t => PacerPulses(t), "");
            }

            float PacedEcg(double t)
            {
                float v = 0f; const float ap = 0.8f;
                double tp = t - Math.Floor(t / ap) * ap;
                v += 0.18f * Mathf.Exp(-Mathf.Pow(((float)tp - 0.08f) / 0.025f, 2f));
                if (Active)
                {
                    float tv = (float)tp - 0.24f;
                    v += tv > 0f && tv < 0.002f ? 1.5f : 0f;
                    v += -0.9f * Mathf.Exp(-Mathf.Pow((tv - 0.04f) / 0.025f, 2f)) + 0.5f * Mathf.Exp(-Mathf.Pow((tv - 0.1f) / 0.03f, 2f));
                    v += 0.3f * Mathf.Exp(-Mathf.Pow((tv - 0.33f) / 0.06f, 2f));
                }
                else
                {
                    const float vp = 1.58f; double tv = t - Math.Floor(t / vp) * vp;
                    v += -0.8f * Mathf.Exp(-Mathf.Pow(((float)tv - 0.05f) / 0.03f, 2f)) + 0.45f * Mathf.Exp(-Mathf.Pow(((float)tv - 0.12f) / 0.035f, 2f)) + 0.25f * Mathf.Exp(-Mathf.Pow(((float)tv - 0.4f) / 0.07f, 2f));
                }
                return v;
            }
            float PacerPulses(double t) { if (!Active) return 0f; double tp = t - Math.Floor(t / 0.8) * 0.8; return tp > 0.24 && tp < 0.27 ? 1f : 0f; }

            Vector3 m_PumpC, m_PumpAxis; List<Vector3> m_FlowPath;
            /// <summary>A body of revolution about local +Z from a (radius, z) profile, as stacked frusta.</summary>
            static void Lathe(VitMeshBuilder b, Vector3 c, Quaternion r, Vector2[] prof, Color col, int seg = 36)
            {
                for (int i = 1; i < prof.Length; i++) b.Cylinder(c, r, prof[i - 1].x, prof[i].x, prof[i - 1].y, prof[i].y, col, seg, false);
                b.Disc(c + r * new Vector3(0f, 0f, prof[0].y), r * Quaternion.Euler(180f, 0f, 0f), prof[0].x, col, seg);
                b.Disc(c + r * new Vector3(0f, 0f, prof[prof.Length - 1].y), r, prof[prof.Length - 1].x, col, seg);
            }
            void BuildLvad()
            {
                m_Title = "HEART PUMP (LVAD)  -  REPAIR";
                m_Stages = new[] { "failing", "pump", "graft", "driveline", "flow" };
                m_Card = "A left ventricular assist device for a heart too weak to pump enough - drawn to the published size of today's commonest one (HeartMate 3).\n<b>Pump</b> a titanium disc 50 mm across and 34 mm high, 200 g, inside the pericardium. Its <b>inflow cannula</b> (22 mm, sintered titanium) goes through a hole cored in the left ventricle's apex, pointing at the mitral valve; a <b>sewing cuff</b> stitched to the apex holds it. A magnetically levitated rotor spins at 5000-6000 rpm.\n<b>Outflow graft</b> 14 mm woven polyester, a ribbed bend relief at the pump, around the lower right border of the heart to the right front of the ascending aorta.\n<b>Driveline</b> tunnelled out through the upper abdomen to a controller and two batteries. About 5 L/min, continuous: often almost no pulse.";
                m_Live = "the pump runs continuously: the pressure hardly rises and falls";
                Vector3 apex = L.LvApex;
                Vector3 mitral = C("Posterior leaflet of left atrioventricular valve", C("Left ventricle", new Vector3(-0.051f, 1.2746f, 0.0248f)));
                m_PumpAxis = (mitral - apex).normalized;         // the cannula points at the mitral valve
                Vector3 face = apex - m_PumpAxis * 0.0015f;      // the pump's top face against the apex, outside
                m_PumpC = face;
                // Turn the disc about its axis so the outflow joint points down and to the patient's right, toward the diaphragm.
                Vector3 outDir = Vector3.ProjectOnPlane(new Vector3(0.75f, -0.6f, 0.1f), m_PumpAxis).normalized;
                var rq = Quaternion.LookRotation(m_PumpAxis, Vector3.Cross(m_PumpAxis, outDir));   // local +X = outDir
                if (Vector3.Dot(rq * Vector3.right, outDir) < 0f) rq = Quaternion.LookRotation(m_PumpAxis, -Vector3.Cross(m_PumpAxis, outDir));
                Vector3 X = rq * Vector3.right, Y = rq * Vector3.up;
                m_Focus = (apex + L.AortaFront) * 0.5f; m_Close = new Vector3(-0.13f, -0.06f, 0.2f);
                // Housing (local mm -> m): 50.3 mm across, 33.8 mm from the top face (z 0) back; rounded rims, a flatter motor lid.
                var housing = new[] { new Vector2(0.0200f, 0f), new Vector2(0.0232f, -0.0012f), new Vector2(0.0249f, -0.0040f), new Vector2(0.02515f, -0.0080f),
                    new Vector2(0.02515f, -0.0230f), new Vector2(0.0245f, -0.0270f), new Vector2(0.0222f, -0.0310f), new Vector2(0.0170f, -0.0332f), new Vector2(0.0080f, -0.0338f) };
                Add(Build(b =>
                {
                    Lathe(b, Vector3.zero, rq, housing, Ti);
                    b.Cylinder(Vector3.zero, rq, 0.0182f, 0.0182f, -0.0346f, -0.0336f, TiDark, 32, true);                   // the motor cap
                    // The outflow joint: out of the volute tangentially, at mid-height, toward local +X; a screw ring holds the graft.
                    Vector3 j0 = X * 0.016f + Y * 0.012f + m_PumpAxis * -0.017f;
                    var jr = Quaternion.LookRotation((X * 0.6f - Y * 0.8f).normalized, m_PumpAxis);
                    b.Cylinder(j0, jr, 0.0085f, 0.0085f, 0f, 0.016f, Ti, 18, true);
                    b.Cylinder(j0, jr, 0.0098f, 0.0098f, 0.011f, 0.017f, TiDark, 18, true);
                    // The inflow cannula, 22 mm out of the top face into the ventricle (55.8 mm overall height), and its open end.
                    b.Cylinder(Vector3.zero, rq, 0.0098f, 0.0098f, 0f, 0.022f, TiPorous, 24, false);
                    b.Disc(rq * new Vector3(0f, 0f, 0.0221f), rq, 0.0082f, new Color(0.15f, 0.08f, 0.08f, 1f), 24);
                }, out int tp), tp, m_PumpC, Quaternion.identity, 1, -m_PumpAxis * 0.07f);
                // The apical sewing cuff: a polyester felt ring stitched to the epicardium, a titanium lock ring on it.
                Add(Build(b =>
                {
                    b.Cylinder(Vector3.zero, rq, 0.0215f, 0.0215f, 0.0012f, 0.0040f, Graft, 32, true);
                    b.Cylinder(Vector3.zero, rq, 0.0135f, 0.0135f, 0f, 0.0050f, TiDark, 28, true);
                    b.Box(rq * new Vector3(0.0145f, 0f, 0.0035f), new Vector3(0.006f, 0.004f, 0.003f), rq, TiDark);        // the lock lever
                }, out int tc), tc, m_PumpC, Quaternion.identity, 1, m_PumpAxis * 0.02f);
                // The outflow graft: from the joint, along the diaphragmatic surface and around the lower right border of the heart,
                // up beside the right atrium, into the right front of the ascending aorta at an angle (an end-to-side join).
                var rvB = S.StructureBounds("Right ventricle", new Vector3(-0.021f, 1.28f, 0.056f), 0.08f);
                var raB = S.StructureBounds("Right atrium", new Vector3(0.017f, 1.297f, 0.022f), 0.08f);
                Vector3 jEnd = m_PumpC + X * 0.016f + Y * 0.012f + m_PumpAxis * -0.017f + (X * 0.6f - Y * 0.8f).normalized * 0.017f;
                Vector3 jDir = (X * 0.6f - Y * 0.8f).normalized;
                Vector3 ao = L.AortaFront;
                var graft = Smooth(new[] { jEnd, jEnd + jDir * 0.02f,
                    new Vector3(rvB.center.x, rvB.min.y - 0.004f, rvB.center.z + 0.01f),
                    new Vector3(raB.max.x + 0.006f, raB.min.y + 0.006f, raB.center.z + 0.008f),
                    new Vector3(raB.max.x + 0.008f, raB.center.y + 0.01f, raB.center.z + 0.012f),
                    ao + new Vector3(0.016f, -0.018f, 0.012f), ao + new Vector3(0.004f, -0.004f, 0.003f) }, 8);
                Add(Build(b =>
                {
                    b.Tube(graft, 0.007f, Graft, 14);
                    // The bend relief: a ribbed sleeve over the first 7 cm, so the graft cannot kink.
                    float run = 0f;
                    for (int i = 1; i < graft.Count && run < 0.07f; i++)
                    {
                        float seg = Vector3.Distance(graft[i - 1], graft[i]);
                        for (float u = 0f; u < seg && run + u < 0.07f; u += 0.004f)
                            b.Cylinder(Vector3.Lerp(graft[i - 1], graft[i], u / seg), Quaternion.LookRotation((graft[i] - graft[i - 1]).normalized), 0.0088f, 0.0088f, -0.0013f, 0.0013f, new Color(0.88f, 0.9f, 0.93f, 1f), 14, true);
                        run += seg;
                    }
                }, out int tg), tg, Vector3.zero, Quaternion.identity, 2, Vector3.zero);
                m_FlowPath = new List<Vector3> { mitral, m_PumpC + m_PumpAxis * 0.022f, m_PumpC - m_PumpAxis * 0.012f };
                m_FlowPath.AddRange(graft);
                // The driveline: out of the housing's lower edge, through the abdominal wall at the upper right abdomen (usually),
                // to the controller and batteries worn outside.
                Vector3 d0 = m_PumpC - X * 0.02f - Y * 0.012f - m_PumpAxis * 0.03f;
                var exitIn = UnderSkin(new Vector3(0.05f, 1.12f, 0.13f), 0f, out var en);
                var drive = Smooth(new[] { d0, d0 + Vector3.down * 0.03f + Vector3.forward * 0.01f, new Vector3(0.0f, 1.16f, 0.09f), exitIn - en * 0.012f + Vector3.up * 0.015f, exitIn, exitIn + en * 0.04f + Vector3.down * 0.05f, exitIn + en * 0.05f + new Vector3(0.03f, -0.12f, 0f) }, 6);
                var driveN = en;
                Add(Build(b => { b.Tube(drive, 0.0025f, new Color(0.32f, 0.34f, 0.38f, 1f), 8); b.Box(drive[drive.Count - 1] + Vector3.down * 0.04f, new Vector3(0.05f, 0.08f, 0.025f), Quaternion.LookRotation(driveN), new Color(0.25f, 0.27f, 0.3f, 1f)); }, out int td), td, Vector3.zero, Quaternion.identity, 3, Vector3.zero, frame: false);
                Scope.Window = 6.0;
                Scope.Add("AORTA", new Color(1f, 0.4f, 0.4f), 40f, 120f, t => 78f + (Active ? 4f : 26f) * Beat(t) + (Active ? 0f : -20f), "mmHg");
                Scope.Add("PUMP FLOW", new Color(0.5f, 0.9f, 1f), 0f, 8f, t => Active ? 5f + 0.4f * Beat(t) : 0f, "L/min");
            }
            float Beat(double t) { float tb = (float)(t - Math.Floor(t / 0.83) * 0.83); return Mathf.Exp(-Mathf.Pow((tb - 0.3f) / 0.08f, 2f)); }

            Vector3[] m_Stn = new Vector3[2]; Vector3 m_Ipg; readonly float[] m_LeadLen = new float[2], m_ExtLen = new float[2];
            static float PathLen(IList<Vector3> p) { float l = 0f; for (int i = 1; i < p.Count; i++) l += Vector3.Distance(p[i - 1], p[i]); return l; }
            /// <summary>A flat coil (spare lead or extension) about c in the plane normal to n: turns of radius r, entering at
            /// the angle of 'from' and leaving toward 'to'; each turn stacked 1.2 mm along -n so the loops do not overlap.</summary>
            static List<Vector3> Coil(Vector3 c, Vector3 n, float r, float turns, Vector3 from)
            {
                Vector3 u = Vector3.ProjectOnPlane(from - c, n).normalized; if (u.sqrMagnitude < 0.5f) u = Vector3.Cross(n, Vector3.up).normalized;
                Vector3 v = Vector3.Cross(n, u);
                var o = new List<Vector3>(); int steps = Mathf.Max(2, Mathf.CeilToInt(turns * 24f));
                for (int i = 0; i <= steps; i++) { float a = turns * 2f * Mathf.PI * i / steps; o.Add(c + (u * Mathf.Cos(a) + v * Mathf.Sin(a)) * r - n * (0.0012f * a / (2f * Mathf.PI))); }
                return o;
            }
            /// <summary>Spare length taken up by a coil so that the whole path is exactly 'target' long (a stock length).</summary>
            static List<Vector3> WithCoil(List<Vector3> before, List<Vector3> after, Vector3 c, Vector3 n, float r, float target, out float total)
            {
                var a = Smooth(before, 5); var b = Smooth(after, 5);
                float rest = target - PathLen(a) - PathLen(b) - Vector3.Distance(a[a.Count - 1], c) - Vector3.Distance(c, b[0]);
                float turns = Mathf.Max(0f, rest / (2f * Mathf.PI * r));
                List<Vector3> o = null;
                for (int pass = 0; pass < 3; pass++)   // the joins to the coil are not exact: correct the turns twice
                {
                    var coil = Coil(c, n, r, turns, a[a.Count - 1]);
                    o = new List<Vector3>(a); o.AddRange(coil); o.AddRange(b);
                    turns = Mathf.Max(0f, turns + (target - PathLen(o)) / (2f * Mathf.PI * r));
                }
                total = PathLen(o); return o;
            }
            void BuildDbs()
            {
                m_Title = "DEEP BRAIN STIMULATION  -  REPAIR";
                m_Stages = new[] { "tremor", "burr", "leads", "ipg", "stim" };
                m_Live = "STIMULATION OFF brings the tremor and the beta rhythm back";
                m_Stn[0] = L.StnR; m_Stn[1] = L.StnL;
                Vector3[] dir = { L.DbsDirR, L.DbsDirL }, burr = { L.DbsBurrR, L.DbsBurrL };
                m_Focus = (L.StnR + L.StnL) * 0.5f + Vector3.up * 0.035f + Vector3.forward * 0.02f; m_Close = new Vector3(0.26f, 0.08f, 0.26f); m_BoxSize = 0.15f;
                var connector = new Vector3[2];
                Vector3 Scalp(Vector3 p, float depth = 0.003f) => UnderSkin(p, depth, out _);
                for (int s = 0; s < 2; s++)
                {
                    float sx = s == 0 ? 1f : -1f;
                    Vector3 d = dir[s], tip = m_Stn[s] - d * 0.0025f, outer = burr[s];
                    // Where the lead meets its extension: under the scalp above and behind the ear, over the parietal bone.
                    connector[s] = Scalp(new Vector3(0.062f * sx, 1.6f, -0.065f), 0.004f);
                    // The lead (40 cm, the usual length): from the target out through the burr-hole cap, clamped and turned back
                    // under the scalp; the spare is coiled flat on the skull behind the hole, then it runs to the connector.
                    var coilC = UnderSkin(outer + new Vector3(0.012f * sx, -0.004f, -0.03f), 0.003f, out var cn);
                    var before = new List<Vector3> { tip, outer + d * 0.001f, Scalp(outer + new Vector3(0.004f * sx, -0.002f, -0.01f)) };
                    var after = new List<Vector3> { Scalp(coilC + new Vector3(0.018f * sx, -0.012f, -0.012f)), Scalp((coilC + connector[s]) * 0.5f + new Vector3(0.01f * sx, 0f, 0f)), connector[s] };
                    var path = WithCoil(before, after, coilC, cn, 0.011f, 0.40f, out m_LeadLen[s]);
                    var lead = Build(b =>
                    {
                        b.Tube(path, 0.00064f, LeadInsul, 8);
                        for (int k = 0; k < 4; k++) b.Cylinder(tip + d * (0.0005f + k * 0.002f), Quaternion.LookRotation(d), 0.0007f, 0.0007f, 0f, 0.0015f, PtIr, 10, false);   // four contacts, 0.5 mm apart
                        b.Cylinder(outer, Quaternion.LookRotation(d), 0.007f, 0.0068f, -0.0015f, 0.0012f, new Color(0.35f, 0.38f, 0.42f, 1f), 24, true);   // the burr-hole cap
                    }, out int tl);
                    Add(lead, tl, Vector3.zero, Quaternion.identity, 2, Vector3.zero);
                }
                var ipgSkin = S.SkinNearest(new Vector3(0.08f, 1.363f, 0.12f), out var n);
                m_Ipg = ipgSkin - n * 0.011f;
                var face = Quaternion.LookRotation(n, Vector3.ProjectOnPlane(Vector3.up - Vector3.right * 0.3f, n).normalized);
                Add(Build(b => { b.Oval(Vector3.zero, Quaternion.identity, 0.034f, 0.0255f, -0.0055f, 0.0055f, Ti, 32); b.Box(new Vector3(0f, 0.027f, 0f), new Vector3(0.03f, 0.012f, 0.009f), Quaternion.identity, new Color(0.82f, 0.9f, 0.95f, 1f)); }, out int tgen), tgen, m_Ipg, face, 3, n * 0.05f, frame: false);
                Vector3 port = m_Ipg + face * new Vector3(0f, 0.032f, 0f);
                // The extensions (60 cm each): down behind the ear and the side of the neck, over the collarbone into the pocket;
                // the left one first crosses under the scalp behind the head. The spare is coiled under the generator.
                Vector3 Neck(Vector3 p) => UnderSkin(p, 0.004f, out _);
                Vector3 pocket = m_Ipg - n * 0.008f;
                var rightA = new List<Vector3> { connector[0], Neck(new Vector3(0.06f, 1.56f, -0.06f)), Neck(new Vector3(0.055f, 1.5f, -0.035f)), Neck(new Vector3(0.06f, 1.45f, 0.0f)), Neck(new Vector3(0.07f, 1.41f, 0.06f)), Neck(new Vector3(0.08f, 1.385f, 0.1f)) };
                var leftA = new List<Vector3> { connector[1], Neck(new Vector3(-0.02f, 1.64f, -0.095f)), Neck(new Vector3(0.03f, 1.62f, -0.09f)), Neck(new Vector3(0.062f, 1.565f, -0.058f)), Neck(new Vector3(0.058f, 1.5f, -0.032f)), Neck(new Vector3(0.063f, 1.45f, 0.004f)), Neck(new Vector3(0.073f, 1.41f, 0.064f)), Neck(new Vector3(0.083f, 1.385f, 0.1f)) };
                var extR = WithCoil(rightA, new List<Vector3> { port }, pocket, n, 0.02f, 0.60f, out m_ExtLen[0]);
                var extL = WithCoil(leftA, new List<Vector3> { port + face * new Vector3(0.006f, 0f, 0f) }, pocket - n * 0.003f, n, 0.017f, 0.60f, out m_ExtLen[1]);
                Add(Build(b =>
                {
                    b.Tube(extR, 0.0011f, LeadInsul, 6); b.Tube(extL, 0.0011f, LeadInsul, 6);
                    foreach (var c in connector) b.Cylinder(c, Quaternion.LookRotation(Vector3.down), 0.0028f, 0.0028f, -0.008f, 0.008f, new Color(0.7f, 0.74f, 0.8f, 1f), 12, true);
                }, out int te), te, Vector3.zero, Quaternion.identity, 3, Vector3.zero, frame: false);
                m_Card = "For Parkinson's tremor and stiffness. Two leads, one per side, to the subthalamic nucleus (STN), just below the thalamus.\n"
                    + "<b>1st operation</b> (awake, so the team can test the effect): the <b>leads</b>, 1.3 mm thick, 40 cm long, four platinum-iridium contacts 1.5 mm long at the tip, through 14 mm burr holes near the top of the skull, aimed about 60 degrees up and 15 out. The spare is coiled under the scalp.\n"
                    + "<b>2nd operation</b> (asleep, the same day or a week later): 60 cm <b>extensions</b> behind the ear and down the neck to the <b>generator</b> under the right collarbone; their spare coiled behind it.\n"
                    + $"<alpha=#BB>Drawn lengths: leads {m_LeadLen[0] * 100f:0} and {m_LeadLen[1] * 100f:0} cm, extensions {m_ExtLen[0] * 100f:0} and {m_ExtLen[1] * 100f:0} cm. The STN is too small for the atlas: the amber almond marks its place, measured from the thalami.";
                Scope.Window = 4.0;
                Scope.Add("HAND TREMOR", new Color(1f, 0.6f, 0.4f), -1.2f, 1.2f, t => (Active ? 0.08f : 1f) * Mathf.Sin((float)t * 2f * Mathf.PI * 5f) * (0.75f + 0.25f * Mathf.Sin((float)t * 1.3f)), "");
                Scope.Add("STN BETA", new Color(0.6f, 0.8f, 1f), -1.2f, 1.2f, t => (Active ? 0.15f : 0.9f) * Mathf.Sin((float)t * 2f * Mathf.PI * 21f) * (0.6f + 0.4f * Mathf.Sin((float)t * 2.7f)) + 0.12f * (Mathf.PerlinNoise((float)t * 40f, 1f) - 0.5f), "");
                Scope.Add("130 Hz", new Color(1f, 0.85f, 0.3f), -0.1f, 1.1f, t => Active && (t * 130.0 - Math.Floor(t * 130.0)) < 0.25 ? 1f : 0f, "");
            }

            // ENHANCE -----------------------------------------------------------------------------------------------------

            Vector3 m_LinkC, m_LinkN; readonly List<Vector3> m_ThreadEnds = new List<Vector3>();
            void BuildLink()
            {
                m_Title = "BRAIN-COMPUTER INTERFACE  -  ENHANCE";
                m_Stages = new[] { "paralysis", "robot", "threads", "chip", "decode" };
                m_Card = "Like the N1 implant: a 23 mm titanium coin set into the skull, flush with it, over the hand area of the left motor cortex.\n<b>64 threads</b> 5 um thick cross the 6 mm gap under the skull and enter the cortex 3-6 mm deep, carrying 1024 electrodes - sewn in by a robot that avoids the surface vessels.\nNeurons tuned to a direction fire more when that movement is intended; a decoder turns the pattern into cursor motion.\n<b>Why here:</b> the precentral gyrus (frontal lobe, just in front of the central sulcus) is the primary motor cortex, and its 'hand knob' commands the hand. Each side moves the opposite side of the body, so the <b>left</b> one serves the right hand, the one most people use. Its neurons still fire when a paralysed person imagines moving.\nOther lobes do other jobs: parietal - touch and body sense (research implants there give back feeling); occipital - vision (vision implants go there); temporal - hearing, speech understanding, memory.\n<alpha=#BB>Today it restores control after paralysis; enhancing healthy people is speculation.</alpha>";
                m_Live = "the person intends a movement toward the target; neurons tuned that way fire more; the decoder moves the cursor";
                m_LinkN = L.LinkDir.normalized;
                float thick = Mathf.Max(Vector3.Distance(L.LinkSkullOut, L.LinkSkullIn), 0.004f);
                m_LinkC = (L.LinkSkullOut + L.LinkSkullIn) * 0.5f;   // the coin replaces the disc of bone: as thick as the skull there
                m_Focus = L.LinkCortex; m_Close = m_LinkN * 0.2f + new Vector3(-0.04f, 0.04f, 0.1f); m_BoxSize = 0.07f;
                if (Variant == "UTAH ARRAY")
                {
                    // A Utah array: a 4 x 4 mm silicon bed of 10 x 10 needles (96 wired) 1.5 mm long, pressed into the hand knob; a
                    // gold wire bundle runs under the replaced bone flap to a titanium pedestal screwed to the skull, through the scalp.
                    m_Card = "A <b>Utah array</b> (BrainGate): a 4 x 4 mm bed of 96 silicon needles, 1.5 mm long, pressed into the hand area of the left motor cortex. A gold wire bundle leaves under the replaced bone flap to a <b>pedestal</b> screwed to the skull, which passes through the scalp to a connector for the cable to the decoder. Each needle tip hears 1-3 neurons; since 2004 it has moved cursors, robot arms and a person's own arm.";
                    Vector3 uu = Vector3.Cross(m_LinkN, Vector3.up).normalized, vv = Vector3.Cross(m_LinkN, uu);
                    Vector3 surf = L.LinkCortex + m_LinkN * 0.0004f;
                    Add(Build(b => b.Box(Vector3.zero, new Vector3(0.0042f, 0.0042f, 0.0004f), Quaternion.LookRotation(m_LinkN, vv), new Color(0.35f, 0.38f, 0.45f, 1f)), out int ta), ta, surf, Quaternion.identity, 2, m_LinkN * 0.02f);
                    for (int i = 0; i < 10; i++) for (int j = 0; j < 10; j++)
                    {
                        if ((i == 0 || i == 9) && (j == 0 || j == 9)) continue;
                        Vector3 top = surf + uu * ((i - 4.5f) * 0.0004f) + vv * ((j - 4.5f) * 0.0004f), end = top - m_LinkN * 0.0015f;
                        Line(2, new Color(0.85f, 0.75f, 1f, 0.7f), 0.00012f, top, end); m_ThreadEnds.Add(end);
                    }
                    var ps = S.SkinNearest(L.LinkSkullOut - vv * 0.03f + uu * 0.01f, out var sn);
                    Add(Build(b => { b.Cylinder(Vector3.zero, Quaternion.LookRotation(sn), 0.009f, 0.006f, -0.006f, 0.009f, Ti, 24, true); b.Cylinder(sn * 0.009f, Quaternion.LookRotation(sn), 0.0065f, 0.0065f, 0f, 0.003f, TiDark, 20, true); }, out int tpd), tpd, ps, Quaternion.identity, 3, sn * 0.03f);
                    var cab = Smooth(new[] { ps - sn * 0.006f, (ps - sn * 0.006f + L.LinkSkullOut) * 0.5f + m_LinkN * 0.002f, L.LinkSkullOut + vv * 0.004f, L.LinkSkullIn + vv * 0.003f, surf + vv * 0.0025f }, 5);
                    Add(Build(b => b.Tube(cab, 0.0006f, new Color(0.85f, 0.7f, 0.35f, 1f), 6), out int tcb), tcb, Vector3.zero, Quaternion.identity, 3, Vector3.zero);
                }
                else
                {
                Add(Build(b => { b.Cylinder(Vector3.zero, Quaternion.LookRotation(m_LinkN), 0.0115f, 0.0115f, -thick * 0.5f, thick * 0.5f, Ti, 32, true); b.Disc(m_LinkN * (thick * 0.5f + 0.0001f), Quaternion.LookRotation(m_LinkN), 0.0085f, new Color(0.28f, 0.3f, 0.34f, 1f), 24); }, out int tc), tc, m_LinkC, Quaternion.identity, 3, m_LinkN * 0.04f);
                var rnd = new System.Random(5);
                Vector3 u = Vector3.Cross(m_LinkN, Vector3.up).normalized, v = Vector3.Cross(m_LinkN, u);
                Vector3 under = L.LinkSkullIn - m_LinkN * 0.0005f;
                for (int k = 0; k < 64; k++)
                {
                    float a = (float)rnd.NextDouble() * 6.283f, r0 = (float)rnd.NextDouble() * 0.008f, r1 = 0.002f + (float)rnd.NextDouble() * 0.008f;
                    Vector3 o = u * Mathf.Cos(a) + v * Mathf.Sin(a);
                    Vector3 start = under + o * r0;
                    Vector3 entry = L.LinkCortex + o * r1 + m_LinkN * 0.0005f;     // on the cortex surface
                    Vector3 end = entry - m_LinkN * (0.003f + (float)rnd.NextDouble() * 0.003f);
                    Line(2, new Color(0.85f, 0.75f, 1f, 0.6f), 0.00022f, start, (start + entry) * 0.5f + o * 0.0008f, entry, end);
                    m_ThreadEnds.Add(end);
                }
                }
                Scope.Window = 3.0;
                for (int c = 0; c < 4; c++) { int cc = c; Scope.Add($"CH {c * 17 + 3}", new Color(0.8f, 0.7f, 1f), -1f, 1.2f, t => Spikes(cc, t), ""); }
            }

            static readonly float[] Pref = { 0f, 1.57f, 3.14f, 4.71f };
            Vector2 Intent => (m_TargetPos - m_CursorPos).sqrMagnitude > 1e-4f ? (m_TargetPos - m_CursorPos).normalized : Vector2.zero;
            float Rate(int c) { var d = Intent; float dot = d.x * Mathf.Cos(Pref[c]) + d.y * Mathf.Sin(Pref[c]); return Active ? 8f + 55f * Mathf.Max(0f, dot) : 8f; }
            float Spikes(int c, double t)
            {
                float rate = Rate(c); double bin = 0.004; long k = (long)Math.Floor(t / bin);
                float h = Hash01(k * 31 + c * 977); float v = 0.08f * (Mathf.PerlinNoise((float)t * 300f, c) - 0.5f);
                if (h < rate * (float)bin) { float ph = (float)((t - k * bin) / bin); v += ph < 0.4f ? -0.9f * ph / 0.4f : -0.9f + 1.4f * (ph - 0.4f) / 0.6f; }
                return v;
            }
            static float Hash01(long i) { unchecked { ulong h = (ulong)i * 0x9E3779B97F4A7C15UL; h ^= h >> 31; h *= 0xBF58476D1CE4E5B9UL; h ^= h >> 27; return (h & 0xFFFFFF) / 16777215f; } }

            Vector3 m_Chip, m_Magnet, m_Phone; Quaternion m_PhoneRot = Quaternion.identity;
            void BuildChip()
            {
                m_Title = "NFC CHIP + MAGNET  -  ENHANCE";
                m_Stages = new[] { "chip", "read", "magnet", "sense" };
                m_Card = "Body modification: implants for a new ability, not a repair.\n<b>NFC chip</b> a glass capsule 2 x 12 mm with a copper coil, about 3 mm under the skin on the back of the hand, in the web between the thumb's and the index finger's metacarpals, lying along them. No battery: a phone's 13.56 MHz field powers it from 1-3 cm and it answers by loading that field.\n<b>Magnet</b> a coated neodymium disc, 3 mm, in the pad of the ring finger beside the bone: magnetic fields tug it, and the touch nerves of the fingertip feel the buzz.";
                m_Live = "the phone on the back of the hand reads the chip; the fingertip magnet buzzes in the field";
                var m1 = S.StructureBounds("First metacarpal bone.l", new Vector3(-0.3032f, 0.8254f, 0.04f), 0.04f);
                var m2 = S.StructureBounds("Second metacarpal bone.l", new Vector3(-0.2863f, 0.8025f, 0.0298f), 0.07f);
                var p2 = C("Proximal phalanx of second finger of hand.l", m2.center + Vector3.down * 0.05f);
                Vector3 web = (m1.center + m2.center) * 0.5f;
                if (!S.SkinAlong(web, Vector3.back, out var dorsal, out var nOut, 0.006f, 0.05f)) dorsal = S.SkinNearest(web + Vector3.back * 0.015f, out nOut);
                m_Chip = dorsal - nOut * 0.003f;
                Vector3 axis = Vector3.ProjectOnPlane((p2 - m2.center).normalized, nOut).normalized;   // along the metacarpals, under the skin
                m_Focus = m_Chip + Vector3.down * 0.02f; m_Close = new Vector3(-0.12f, 0.02f, -0.14f); m_BoxSize = 0.12f;
                Add(Build(b => { b.Cylinder(Vector3.zero, Quaternion.LookRotation(axis), 0.001f, 0.001f, -0.006f, 0.006f, new Color(0.78f, 0.92f, 0.96f, 1f), 12, true); b.Cylinder(Vector3.zero, Quaternion.LookRotation(axis), 0.0007f, 0.0007f, -0.0045f, 0.0025f, new Color(0.85f, 0.55f, 0.25f, 1f), 8, true); b.Box(axis * 0.0038f, new Vector3(0.0012f, 0.0012f, 0.0016f), Quaternion.LookRotation(axis), new Color(0.15f, 0.15f, 0.18f, 1f)); }, out int t1), t1, m_Chip, Quaternion.identity, 0, nOut * 0.03f);
                // The phone held against the back of the hand, its NFC antenna (the upper back) over the chip.
                var pr = Quaternion.LookRotation(-nOut, axis);
                m_Phone = dorsal + nOut * 0.0065f + (pr * Vector3.up) * -0.045f;
                m_PhoneRot = pr;   // drawn as an outline (Draw): a real-size phone would hide the hand and the chip
                var tipB = S.StructureBounds("Distal phalanx of fourth finger of hand.l", new Vector3(-0.2579f, 0.7159f, 0.0873f), 0.015f);
                Vector3 palmar = new Vector3(0f, -0.3f, 1f).normalized;
                if (!S.SkinAlong(tipB.center, palmar, out var pad, out var n2, 0.005f, 0.03f)) pad = S.SkinNearest(tipB.center + palmar * 0.008f, out n2);
                m_Magnet = pad - n2 * 0.0028f;
                Add(Build(b => b.Cylinder(Vector3.zero, Quaternion.LookRotation(n2), 0.0015f, 0.0015f, -0.0007f, 0.0007f, new Color(0.75f, 0.78f, 0.82f, 1f), 14, true), out int t3), t3, m_Magnet, Quaternion.identity, 2, n2 * 0.02f);
                Scope.Window = 2.0;
                Scope.Add("PHONE FIELD", new Color(0.5f, 0.9f, 1f), -0.1f, 1.2f, t => Field(t), "");
                Scope.Add("CHIP ANSWER", new Color(1f, 0.85f, 0.3f), -0.1f, 1.2f, t => Field(t) > 0.5f && ((long)(t * 60.0) % 3 != 0) ? 1f : 0f, "");
            }
            float Field(double t) { double p = t - Math.Floor(t / 1.5) * 1.5; return p < 0.9 ? 1f : 0f; }

            // ---- per frame ----

            public override void Tick(float dt, double t)
            {
                int stage = S.VitalsLive ? m_Stages.Length : Mathf.Max(-1, Array.IndexOf(m_Stages, State));
                if (stage < 0 && !S.VitalsLive) stage = m_Stage;
                m_Stage = stage;
                float now = S.Now;
                foreach (var p in m_Parts)
                {
                    bool show = p.Stage <= m_Stage && m_Stage <= p.Until;
                    if (show && p.Shown < 0f) p.Shown = m_NoSlide ? now - 10f : now;
                    if (!show) p.Shown = -1f;
                    p.P.Visible = show;
                    float k = show ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((now - p.Shown) / 1.2f)) : 0f;
                    p.P.Pos = p.Base + p.Slide * (1f - k) + (Explode ? p.Slide * 0.9f : Vector3.zero);
                }
                if (S.VitalsLive && !m_WasLive) Active = true;
                m_WasLive = S.VitalsLive;
                if ((m_Kind == "pacemaker" || m_Kind == "lvad" || m_Kind == "dbs") && !S.VitalsLive) Active = m_Stage >= m_Stages.Length - 1;
                if (m_Kind == "link")
                {
                    if (Active && m_Stage >= 4) m_CursorPos += Intent * dt * 0.9f;
                    if ((m_TargetPos - m_CursorPos).magnitude < 0.08f || now - m_TargetT > 5f) { float a = Hash01((long)(now * 10f)) * 6.283f; m_TargetPos = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.7f; m_TargetT = now; }
                    PlaceCursor();
                }
                Scope.RefreshText(tr => tr.Label.StartsWith("AORTA") ? $"{tr.Last:0} mmHg" : tr.Label.StartsWith("PUMP") ? $"{tr.Last:0.0} L/min" : "");
            }

            public override string SideText() => Throttled(7, () =>
            {
                string state = m_Kind == "pacemaker" ? (Active ? "<color=#9FFFB0>PACING: every P wave followed by a paced beat, 75 a minute</color>" : "<color=#FFB37A>HEART BLOCK: atria 75 a minute, ventricles only 38</color>")
                    : m_Kind == "dbs" ? (Active ? "<color=#9FFFB0>STIMULATION ON: the tremor almost gone</color>" : "<color=#FFB37A>STIMULATION OFF: 5 Hz tremor, strong beta rhythm in the STN</color>")
                    : m_Kind == "lvad" ? (Active ? "<color=#9FFFB0>PUMP: about 5 L/min, continuous</color>" : "<color=#FFB37A>PUMP STOPPED: the failing heart alone</color>")
                    : m_Kind == "link" ? $"decoded intent: <b>{DirName(Intent)}</b>  ({Rate(0):0} / {Rate(1):0} / {Rate(2):0} / {Rate(3):0} spikes a second)" : "";
                string head = $"<b>{PageNames[m_Page]}</b>" + (m_Variants != null ? $"   <color=#9FD8FF>{Variant}</color>" : "") + $"   <alpha=#88><size=80%>page {PageIndex()} of {PageCount()} - PAGE on the hand menu<alpha=#FF></size>";
                return (state.Length > 0 ? state + "\n" : "") + head + "\n" + PageText(m_Page) + (Scope.Rows.Count > 0 && m_Page == 0 ? "\n<alpha=#99>SHOW MONITOR (hand menu) for the live traces." : "");
            });
            static string DirName(Vector2 d) => d == Vector2.zero ? "rest" : Mathf.Abs(d.x) > Mathf.Abs(d.y) ? (d.x > 0 ? "right" : "left") : (d.y > 0 ? "up" : "down");

            public override void BuildImage(AnatomyCubeMenu m, float y)
            {
                if (m_Kind != "link") return;
                m_ScreenS = 0.11f; m_ScreenC = new Vector3(0f, y, -0.0055f);
                m.Quad("Cursor screen", m_ScreenC, new Vector2(m_ScreenS, m_ScreenS), new Color(0.02f, 0.03f, 0.06f, 0.95f));
                m_Target = m.Quad("Cursor target", m_ScreenC, new Vector2(0.012f, 0.012f), new Color(0.3f, 1f, 0.5f, 1f));
                m_Cursor = m.Quad("Cursor", m_ScreenC, new Vector2(0.007f, 0.007f), Color.white);
            }
            void PlaceCursor()
            {
                if (m_Cursor == null) return;
                m_CursorPos = Vector2.ClampMagnitude(m_CursorPos, 0.95f);
                m_Cursor.transform.localPosition = m_ScreenC + new Vector3(m_CursorPos.x, m_CursorPos.y, 0f) * (m_ScreenS * 0.45f) + new Vector3(0, 0, -0.0005f);
                m_Target.transform.localPosition = m_ScreenC + new Vector3(m_TargetPos.x, m_TargetPos.y, 0f) * (m_ScreenS * 0.45f) + new Vector3(0, 0, -0.0003f);
            }

            public override Vector3 Focus() => m_Focus;
            public override Vector3 CloseView() => m_Close;
            public override string[] ReviewPlaces()
            {
                var l = new List<string> { "assembled", "exploded" };
                if (m_Variants != null) for (int i = 1; i < m_Variants.Length; i++) l.Add("kind" + i);
                return l.ToArray();
            }
            bool m_NoSlide;
            public override void Place(string name)
            {
                Explode = name == "exploded";
                int v = name.StartsWith("kind") ? int.Parse(name.Substring(4)) : 0;
                if (m_Variants != null && v != m_Variant) { m_Variant = v; Rebuild(); m_NoSlide = true; }
            }
            public override string Report() => (m_Kind == "pacemaker" ? $"leads {m_PaceLen[0]:0.000}/{m_PaceLen[1]:0.000} m " : "") + (m_Kind == "dbs" ? $"lead {m_LeadLen[0]:0.000}/{m_LeadLen[1]:0.000} m ext {m_ExtLen[0]:0.000}/{m_ExtLen[1]:0.000} m " : "") + $"kind {m_Kind} stage {m_Stage}/{m_Stages.Length} parts {m_Parts.Count} visible {m_Parts.FindAll(p => p.P.Visible).Count} active {Active} focus {m_Focus}";
            /// <summary>The zoom box holds the whole implant (owner 0.2.45: "the cube thing cut a part of it"): the bounds of every
            /// framed part, assembled, plus a margin, as a cube - and it stays put through the narration as well as live.</summary>
            public override bool BoxesAlways => true;
            Bounds m_Frame; bool m_FrameSet;
            public override bool LiveBoxes(out Bounds b2, out Bounds b3, out bool show3)
            {
                if (!m_FrameSet)
                {
                    m_FrameSet = true; bool any = false; var fb = new Bounds(m_Focus, Vector3.zero);
                    foreach (var p in m_Parts)
                    {
                        if (!p.Frame || p.P.Mesh == null) continue;
                        var mb = p.P.Mesh.bounds;
                        for (int c = 0; c < 8; c++)
                        {
                            Vector3 q = p.Base + p.P.Rot * new Vector3((c & 1) == 0 ? mb.min.x : mb.max.x, (c & 2) == 0 ? mb.min.y : mb.max.y, (c & 4) == 0 ? mb.min.z : mb.max.z);
                            if (!any) { fb = new Bounds(q, Vector3.zero); any = true; } else fb.Encapsulate(q);
                        }
                    }
                    if (m_Kind == "link") foreach (var line in m_Lines) foreach (var q in line) fb.Encapsulate(q);   // the threads; other lines are routes
                    float side = Mathf.Max(fb.size.x, Mathf.Max(fb.size.y, fb.size.z)) + 0.03f;
                    m_Frame = new Bounds(fb.center, Vector3.one * Mathf.Max(side, m_BoxSize * 0.5f));
                }
                b2 = m_Frame; b3 = default; show3 = false; return true;
            }

            public override void Draw(Matrix4x4 body2world)
            {
                DrawProps(body2world);
                Glow.Clear();
                float time = (float)S.VitalsTime;
                for (int i = 0; i < m_Lines.Count; i++)
                {
                    if (m_LineStage[i] > m_Stage) continue;
                    var p = m_Lines[i];
                    for (int k = 1; k < p.Length; k++) Glow.Line(p[k - 1], p[k], m_LineCol[i], m_LineW[i]);
                }
                switch (m_Kind)
                {
                    case "pacemaker":
                        if (m_Stage >= 2)
                        {
                            float tp = Mathf.Repeat(time, 0.8f);
                            if (Active && tp > 0.24f && tp < 0.3f) Glow.Dot(m_RvTip, new Color(1f, 0.9f, 0.4f, 1f), 0.007f);
                            if (tp < 0.06f) Glow.Dot(m_RaTip, new Color(0.6f, 0.9f, 1f, 0.6f), 0.005f);
                        }
                        break;
                    case "dbs":
                        // The STN's place: an almond about 9 x 6 x 4 mm, amber; pulsing while stimulated.
                        foreach (var s in m_Stn)
                            for (int k = -2; k <= 2; k++)
                            {
                                Vector3 q = s + new Vector3(0.0018f * k * Mathf.Sign(s.x), -0.0008f * k, 0.0018f * k);
                                Glow.Dot(q, new Color(1f, 0.7f, 0.25f, (Active && m_Stage >= 4 ? 0.45f + 0.35f * Mathf.Abs(Mathf.Sin(time * 40f)) : 0.35f)), 0.0028f);
                            }
                        break;
                    case "lvad":
                        if (m_Stage >= 4 && Active && m_FlowPath != null)
                            for (int k = 0; k < 24; k++)
                            {
                                float u = Mathf.Repeat(time * 0.35f + k / 24f, 1f) * (m_FlowPath.Count - 1);
                                int i0 = Mathf.Min((int)u, m_FlowPath.Count - 2);
                                Glow.Dot(Vector3.Lerp(m_FlowPath[i0], m_FlowPath[i0 + 1], u - i0), new Color(1f, 0.25f, 0.2f, 0.85f), 0.0028f);
                            }
                        break;
                    case "link":
                        if (m_Stage >= 2)
                            for (int k = 0; k < m_ThreadEnds.Count; k++)
                            {
                                int c = k % 4; float h = Hash01((long)(time * 60f) * 131 + k);
                                if (h < Rate(c) / 60f * 0.5f) Glow.Dot(m_ThreadEnds[k], new Color(1f, 0.9f, 0.5f, 0.9f), 0.0011f);
                            }
                        break;
                    case "chip":
                        if (m_Stage >= 1)
                        {
                            var pc = new Color(0.6f, 0.8f, 1f, 0.55f); Vector3 h = new Vector3(0.036f, 0.075f, 0.004f);
                            Vector3 P(int i) => m_Phone + m_PhoneRot * Vector3.Scale(new Vector3((i & 1) * 2 - 1, ((i >> 1) & 1) * 2 - 1, ((i >> 2) & 1) * 2 - 1), h);
                            for (int i = 0; i < 8; i++) for (int bit = 0; bit < 3; bit++) if ((i & (1 << bit)) == 0) Glow.Line(P(i), P(i | (1 << bit)), pc, 0.0006f);
                            Glow.Dot(m_Phone + m_PhoneRot * new Vector3(0f, 0.045f, 0f), new Color(0.4f, 0.8f, 1f, 0.35f), 0.008f);   // its NFC antenna
                        }
                        if (m_Stage >= 1 && Field(time) > 0.5f)
                        {
                            for (int r = 0; r < 3; r++) { float rr = 0.004f + Mathf.Repeat(time * 0.03f + r * 0.005f, 0.015f); Glow.Dot(m_Chip, new Color(0.4f, 0.8f, 1f, 0.2f * (1f - rr / 0.02f)), rr); }
                            Glow.Dot(m_Chip, new Color(1f, 0.85f, 0.3f, 0.8f), 0.0022f);
                        }
                        if (m_Stage >= 3) Glow.Dot(m_Magnet, new Color(0.7f, 0.8f, 1f, 0.35f + 0.35f * Mathf.Abs(Mathf.Sin(time * 50f))), 0.0025f);
                        break;
                }
                DrawMore(time);
                DrawGlow(body2world);
                var cam = Camera.main;
                if (cam != null && m_Label != null)
                {
                    Vector3 lp = body2world.MultiplyPoint3x4((m_Kind == "dbs" ? L.StnR : m_Focus) + new Vector3(0.03f, 0.005f, 0.03f));
                    m_Label.transform.SetPositionAndRotation(lp, Quaternion.LookRotation(lp - cam.transform.position, Vector3.up));
                    m_Label.text = m_Kind == "dbs" ? "<color=#FFC060>STN</color> <size=70%>(its place, not in the atlas)" : "";
                }
            }
        }
    }
}
