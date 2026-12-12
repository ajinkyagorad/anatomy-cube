using System.Collections.Generic;
using UnityEngine;
using L = Anatomy.ImplantLandmarks;

namespace Anatomy
{
    /// <summary>
    /// IMPLANTS, 0.2.47 (owner: "give the history of implants ... different kinds ... not just titanium ... natural therapy ... it
    /// should be possible to heal the bone as an organic thing ... why that gyrus and why that hemisphere ... more diverse ... in
    /// correct form"). Every device now has five pages of side text - HOW IT WORKS, WHY HERE, HISTORY, KINDS, OTHER WAYS (the
    /// non-metal and biological alternatives) - chosen with PAGE on the hand menu, and where the device really comes in several
    /// forms a KIND switch rebuilds it (hip bearings, cage material, long or short fixation, zirconia tooth, leadless pacemaker,
    /// Utah array, cast / nail / plate). New, all placed from landmarks measured on the atlas (implant_landmarks.py):
    ///   heal   natural healing of a tibial shaft fracture - haematoma, soft callus, hard callus, remodelling - held by a cast,
    ///          an intramedullary nail or a plate;
    ///   disc   an artificial lumbar disc at L4-L5, in the disc's own measured plane;
    ///   knee   a total knee replacement whose femoral part is the atlas femur's own condyles, the tray at the measured plateau;
    ///   stent  a drug-eluting stent in the proximal LAD, on the artery's measured centre line;
    ///   lens   a cataract operation: the right eye's lens replaced by a 6 mm acrylic lens in its capsule.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        internal sealed partial class ImplantLab
        {
            string m_Why = "", m_History = "", m_Kinds = "", m_Other = "";
            string[] m_Variants; int m_Variant, m_Page;
            static readonly string[] PageNames = { "HOW IT WORKS", "WHY HERE", "HISTORY", "KINDS", "OTHER WAYS" };
            static readonly string[] PageShort = { "HOW", "WHY", "HISTORY", "KINDS", "OTHER" };
            string PageText(int i) => i == 0 ? m_Card : i == 1 ? m_Why : i == 2 ? m_History : i == 3 ? m_Kinds : m_Other;
            string Variant => m_Variants != null ? m_Variants[m_Variant] : "";
            static readonly Color Cement = new Color(0.93f, 0.9f, 0.78f, 1f), Acrylic = new Color(0.82f, 0.9f, 0.97f, 1f);

            public int LiveParts => m_Parts.FindAll(p => p.Until >= m_Stages.Length).Count;
            public int KindCount => m_Variants != null ? m_Variants.Length : 1;
            public int Pages => PageCount();
            public bool HasOutline => m_CastRings != null;
            void NextPage() { for (int k = 1; k <= 5; k++) { int p = (m_Page + k) % 5; if (PageText(p).Length > 0) { m_Page = p; return; } } }
            int PageCount() { int n = 0; for (int i = 0; i < 5; i++) if (PageText(i).Length > 0) n++; return n; }
            int PageIndex() { int n = 0; for (int i = 0; i <= m_Page; i++) if (PageText(i).Length > 0) n++; return n; }

            void Rebuild()
            {
                foreach (var p in m_Parts) { if (p.P.Mesh != null) Object.Destroy(p.P.Mesh); Props.Remove(p.P); }
                m_Parts.Clear(); m_Lines.Clear(); m_LineStage.Clear(); m_LineCol.Clear(); m_LineW.Clear(); m_ThreadEnds.Clear();
                m_CastRings = null; m_Cloud = null;
                int rows = Scope.Rows.Count;
                BuildKind();
                if (Scope.Rows.Count > rows) Scope.Rows.RemoveRange(rows, Scope.Rows.Count - rows);
                m_FrameSet = false;
            }

            // ---- the pages ----------------------------------------------------------------------------------------------

            void SetPages()
            {
                switch (m_Kind)
                {
                    case "hip":
                        m_Why = "The hip is a ball and socket that carries 3-5 times the body's weight with every step. When its cartilage wears through (osteoarthritis) or the femoral neck breaks in an older person, bone grinds on bone. Both surfaces are replaced where the old ones were - the cup in the old socket, the stem in the femur's own canal - so the hip keeps its centre of rotation and the leg its length.";
                        m_History = "1891 Themistocles Gluck: an ivory ball. 1938 Philip Wiles: the first stainless-steel hip. 1962 John Charnley: a small metal head on a polyethylene socket, both set in acrylic bone cement - the template still used. 1970s ceramic heads; 1980s cementless stems with porous surfaces that bone grows into; 2000s cross-linked polyethylene that hardly wears. Some metal-on-metal hips were recalled around 2010.";
                        m_Kinds = "<b>CEMENTLESS</b>: titanium stem and cup with a rough or porous surface; bone grows onto them (usual for younger bone).\n<b>CEMENTED</b>: a polished cobalt-chrome stem in acrylic bone cement (PMMA), often an all-polyethylene cup; firm at once, for weaker, older bone.\n<b>BEARINGS</b>: ceramic or metal ball on polyethylene, or <b>ceramic on ceramic</b> (hardest-wearing). <b>RESURFACING</b>: a metal cap on the head, no stem.\nKIND on the hand menu switches between them.";
                        m_Other = "Worn cartilage does not grow back. Before surgery: losing weight, strengthening the hip muscles, painkillers, a stick. Cartilage-cell and stem-cell treatments help small defects in young joints, not a worn-out hip - yet. A broken femoral neck in a younger person is often fixed with screws and left to heal itself, when its blood supply survives.";
                        break;
                    case "spine":
                        m_Why = "L4-L5 and L5-S1 carry the most load and bend the most, so their discs wear first. When a slipped vertebra or a collapsed disc squeezes the nerve roots and months of therapy have failed, fusing the level stops the painful motion and keeps the nerve openings wide. Screws go through the pedicles because they are the strongest bone of the vertebra and lead straight into its body.";
                        m_History = "1911 Russell Hibbs and Fred Albee: the first spinal fusions, with bone graft alone. 1960s Paul Harrington: steel rods for scoliosis. 1980s Roy-Camille, then Cotrel and Dubousset: screws through the pedicles joined by rods - the system used today. 1990s interbody cages; 2000s PEEK cages and screws placed through small cuts; 2004 the first artificial lumbar disc approved in the US.";
                        m_Kinds = "<b>SCREWS AND RODS</b>: titanium or cobalt-chrome.\n<b>CAGES</b>: PEEK (a plastic as stiff as bone, invisible on X-ray) or 3D-printed porous titanium that bone grows into - KIND switches them - filled with the patient's own bone or a substitute.\nApproaches: from the back (PLIF, TLIF), the side (XLIF) or the front (ALIF).";
                        m_Other = "Most disc pain settles in weeks with exercise and physiotherapy; surgery is for the few whose nerves stay squeezed. The fusion itself is biological: the patient's own bone, sometimes with growth proteins (BMP), bridges the vertebrae - the metal only holds them still meanwhile. To keep the motion instead: an ARTIFICIAL DISC (the DISC sequence). Research: cells and gels injected to rebuild a worn disc.";
                        break;
                    case "spinefix":
                        m_Why = "The junction of T11 to L1 is where the stiff, rib-braced chest spine meets the mobile lumbar spine, so falls and crashes break it more than anywhere else. A burst fracture that leaves the spine unstable or presses on the cord is held from the pedicles above and below it, where the bone is intact; the 15 cm rods of the long construct are one example - the length is cut to the patient at surgery.";
                        m_History = "Until the 1950s: months of bed rest in a plaster jacket. 1960s Harrington rods hooked onto the laminae. 1970s-80s Roy-Camille's plates, Magerl's external fixator, then Dick's internal fixator: pedicle screws and rods, short and strong. Since the 2000s screws often go in through small cuts in the skin, guided by X-ray or navigation.";
                        m_Kinds = "<b>LONG</b>: two levels above and below (T9-L1, rods about 15 cm).\n<b>SHORT</b>: one level each side plus 'index' screws in the broken vertebra itself (T10-T12, rods about 9 cm) - KIND switches them.\n<b>PERCUTANEOUS</b>: the same screws through small cuts, the rods slid under the skin and muscle.\nRods: titanium or cobalt-chrome, bent to the patient's own curve.";
                        m_Other = "Many burst fractures with an intact spinal cord and posterior ligaments heal with no metal at all: a rigid brace (TLSO) for 8-12 weeks while the bone knits by itself - the same healing as in BONE HEALING. Surgery is for an unstable spine, a squeezed cord, or a vertebra that keeps collapsing.";
                        break;
                    case "tooth":
                        m_Why = "A molar takes the heaviest chewing force; without it the neighbours tip into the gap and the jaw bone shrinks away. The implant goes where the root was, along the tooth's own axis, so the bite presses straight down the screw - and stays at least 2 mm above the canal of the inferior alveolar nerve, which gives feeling to the lip and chin.";
                        m_History = "Around 600 AD the Maya hammered pieces of shell into jaws as teeth - some grew in. 1952 Per-Ingvar Branemark found titanium fused to rabbit bone (osseointegration); in 1965 the first patient, Gosta Larsson, received implants that lasted 40 years. 1980s the method spread worldwide; 2000s zirconia implants and same-day crowns.";
                        m_Kinds = "<b>TITANIUM</b>: the standard, two pieces - screw and abutment.\n<b>ZIRCONIA</b>: white ceramic, one piece, no metal - for thin gums or a metal allergy. KIND switches them.\nSizes 3-6 mm wide, 6-16 mm long. Crowns: zirconia, porcelain on metal, glass ceramic. Without an implant: a bridge on the neighbours, or a removable denture.";
                        m_Other = "Adults do not grow a third set of teeth - yet: a drug that blocks the USAG-1 protein regrew teeth in mice and entered human trials in Japan in 2024. Tooth buds grown from stem cells work in animals. Today the best tooth is the natural one kept: brushing, fluoride and treating gum disease.";
                        break;
                    case "pacemaker":
                        m_Why = "The generator sits below the left collarbone (the right for left-handers and shooters) because the veins there - cephalic, axillary, subclavian - lead straight to the heart, and the pocket is out of the way. The leads go to the right side of the heart because veins reach it; the right atrial appendage holds the atrial lead, the right ventricle's apex or septum the ventricular one.";
                        m_History = "1958 Rune Elmqvist and Ake Senning implanted the first pacemaker, in Arne Larsson in Stockholm; it lasted hours. He lived to 86 and had 26 of them. 1960 Greatbatch and Chardack's long-lasting model; 1972 lithium batteries (10 years); 1980s dual-chamber pacing that follows the atria; 2016 leadless pacemakers.";
                        m_Kinds = "<b>DUAL CHAMBER</b> (two leads, as here) or single chamber. <b>BIVENTRICULAR</b> (CRT): a third lead in a vein of the left ventricle, to resynchronise a failing heart. <b>ICD</b>: also shocks a dangerous rhythm. <b>LEADLESS</b>: a 26 x 7 mm capsule pushed up a leg vein into the right ventricle - no pocket, no leads (KIND). <b>His-bundle pacing</b>: the lead in the conduction system itself.";
                        m_Other = "If a medicine, an infection or a salt imbalance caused the block, it can recover when the cause is treated. A damaged AV node does not grow back. Research: 'biological pacemakers' - a gene (TBX18) that turns ordinary heart-muscle cells into pacemaker cells, tested in pigs.";
                        break;
                    case "lvad":
                        m_Why = "The left ventricle does most of the heart's work - it pumps into the high-pressure aorta - and it is the one that fails. Its apex is thin, sits low and points straight at the mitral valve, so a cannula there draws blood freely; returning it to the ascending aorta sends it to the whole body, bypassing the weak muscle.";
                        m_History = "1963 Michael DeBakey's first assist pump; 1969 Denton Cooley's first total artificial heart; 1982 the Jarvik-7 in Barney Clark (112 days). 1994 the HeartMate (pulsatile) approved; 2008 HeartMate II (axial, continuous flow); 2017 HeartMate 3 (centrifugal, magnetically levitated rotor), the size drawn here.";
                        m_Kinds = "<b>BRIDGE</b> to a transplant, or <b>DESTINATION</b> (for life). Pulsatile (old, large) or continuous-flow: axial (HeartMate II) or centrifugal (HeartMate 3). Short-term: a catheter pump (Impella) through an artery, or ECMO. <b>TOTAL ARTIFICIAL HEART</b>: both ventricles replaced.";
                        m_Other = "Medicines (beta blockers, ARNI, SGLT2 inhibitors), a resynchronising pacemaker and rehabilitation help most failing hearts; some recover while an LVAD rests them, and the pump comes out. A heart transplant (first by Christiaan Barnard, 1967) is the other path. Research: patches of heart muscle grown from stem cells, gene therapy.";
                        break;
                    case "dbs":
                        m_Why = "In Parkinson's disease the dopamine cells die and the basal ganglia's loop locks into a slow beta rhythm. The subthalamic nucleus is the loop's small, central relay: stimulating it at 130 Hz breaks the rhythm. Each side of the brain controls the opposite side of the body, so both sides get a lead. Other targets: the globus pallidus (GPi), or the thalamus (Vim) for tremor alone.";
                        m_History = "1950s: surgeons destroyed a small spot of the pallidum or thalamus. 1987 Alim-Louis Benabid in Grenoble found that high-frequency stimulation did the same - reversibly. Approved for tremor in 1997, Parkinson's in 2002; now also dystonia, OCD, epilepsy. 2020s 'adaptive' DBS listens to the beta rhythm and stimulates only when it is needed.";
                        m_Kinds = "<b>TARGETS</b>: STN (here), GPi, Vim thalamus. <b>LEADS</b>: ring contacts, or directional (segmented) contacts that steer the current. <b>GENERATORS</b>: primary battery (3-5 years) or rechargeable (15 years); some also record brain signals.";
                        m_Other = "Levodopa (since the 1960s) replaces the missing dopamine; exercise slows the decline. Without an implant: <b>focused ultrasound</b> destroys a small spot of the thalamus through the closed skull, guided by MRI. Research: dopamine cells grown from stem cells and transplanted into the brain (first trials in 2023).";
                        break;
                    case "link":
                        m_Why = "The precentral gyrus (frontal lobe, just in front of the central sulcus) is the primary motor cortex; its 'hand knob' sends the commands for the hand. Each hemisphere moves the opposite side of the body, so the <b>left</b> one serves the right hand - the one most people use. After a spinal injury its neurons still fire when the person imagines moving.\nOther lobes do other jobs: <b>parietal</b> touch and body sense (implants there give back feeling); <b>occipital</b> vision (vision implants go there); <b>temporal</b> hearing, speech understanding, memory.";
                        m_History = "1998 Philip Kennedy: the first implant a locked-in man used to spell. 2004 BrainGate: Matthew Nagle moved a cursor with a Utah array. 2012 a woman fed herself with a robot arm by thought. 2019-22 the Stentrode, put in through a vein. 2023 speech decoders turned attempted speech into text at 60-80 words a minute. 2024 Neuralink's first patient played chess by thought.";
                        m_Kinds = "<b>THREADS</b> (N1-like): 1024 electrodes on flexible threads, wireless, under the skin.\n<b>UTAH ARRAY</b>: a 4 x 4 mm bed of 96 rigid needles 1.5 mm long, wired to a connector through the scalp - KIND switches them.\n<b>ECoG</b>: a sheet of electrodes on the brain's surface. <b>STENTRODE</b>: electrodes on a stent in the vein beside the motor cortex - no open skull. <b>EEG caps</b>: no surgery, much weaker signals.";
                        m_Other = "Eye-tracking, voice control and switches give many paralysed people a computer without surgery. After spinal-cord injury, rehabilitation and stimulation of the spinal cord below the injury let some walk again (from 2018; with a brain-spine 'digital bridge' in 2023). Research aims to regrow the cord itself.";
                        break;
                    case "chip":
                        m_Why = "The web between thumb and index finger is fleshy, clear of tendons and large vessels, and easy to hold to a reader; the capsule lies flat along the metacarpals. The magnet sits in a fingertip pad beside the bone, among the densest touch receptors so its buzz is felt - usually the ring finger, not the index finger used most.";
                        m_History = "1998 Kevin Warwick, a British professor, had an RFID chip implanted. 2004 the VeriChip was approved for medical ID (later withdrawn). From about 2005 body-modification artists implanted fingertip magnets; from 2013 hobby kits; in Sweden thousands use chips for doors and train tickets.";
                        m_Kinds = "<b>NFC</b> (13.56 MHz, phones) or <b>RFID</b> (125 kHz, door readers) in glass capsules 2 x 12 mm; larger flat 'flex' implants with bigger antennas; LED implants; magnets (neodymium in titanium or silicone). Not medical devices: no approval, fitted by piercers. Risks: infection, migration, broken glass.";
                        m_Other = "The same abilities without surgery: an NFC ring, a card or a watch. Magnetic 'sense' with a wristband that vibrates near a field.";
                        break;
                }
            }

            // ---- BONE HEALING: a tibial shaft fracture --------------------------------------------------------------------

            Vector3 m_HealC, m_HealAx; float m_HealR; Vector3[] m_HealLine; List<Vector3[]> m_CastRings; List<Vector3> m_Cloud;
            static Vector3 LineAt(Vector3[] line, float y)
            {
                if (y >= line[0].y) return line[0] + (line[0] - line[1]) * ((y - line[0].y) / Mathf.Max(line[0].y - line[1].y, 1e-4f));
                for (int i = 1; i < line.Length; i++)
                    if (y >= line[i].y) return Vector3.Lerp(line[i], line[i - 1], (y - line[i].y) / Mathf.Max(line[i - 1].y - line[i].y, 1e-4f));
                int n = line.Length - 1; return line[n] + (line[n] - line[n - 1]) * ((line[n].y - y) / Mathf.Max(line[n - 1].y - line[n].y, 1e-4f));
            }
            static Vector2[] Bulge(float r, float bulge, float len, int n = 11)
            {
                var p = new Vector2[n];
                for (int i = 0; i < n; i++) { float z = (i / (n - 1f) - 0.5f) * len; float t = Mathf.Max(0f, 1f - Mathf.Pow(2f * z / len, 2f)); p[i] = new Vector2(r + bulge * t, z); }
                return p;
            }

            void BuildHeal()
            {
                m_Title = "BONE HEALING  -  REPAIR";
                m_Stages = new[] { "break", "haematoma", "soft", "hard", "remodel" };
                m_Variants = new[] { "CAST", "NAIL", "PLATE" };
                string kind = Variant;
                m_Live = "the four phases of healing; KIND switches how the bone is held - cast, nail or plate";
                m_Card = "A broken tibia (shin bone), in the middle of the shaft. Bone is one of the few tissues that heals with the same tissue, not a scar.\n<b>1 Haematoma</b> (hours): blood clots in the gap; inflammation calls in repair cells.\n<b>2 Soft callus</b> (weeks 1-3): cartilage and fibrous tissue bridge the ends.\n<b>3 Hard callus</b> (weeks 3-12): woven bone replaces the cartilage - the bone is united.\n<b>4 Remodelling</b> (months to years): bone-eating and bone-making cells carve the callus back to the original shape.\n"
                    + (kind == "CAST" ? "Held by a <b>cast</b> (drawn as an outline so the bone shows): healing by a large callus, about 3-4 months." : kind == "NAIL" ? "Held by an <b>intramedullary nail</b>, titanium, 10 mm, down the bone's hollow from just below the knee, locked by screws above and below: walking in days; healing with callus." : "Held by a <b>plate</b> on the bone's flat inner face, with 6 locking screws: the ends pressed together heal almost without callus, bone directly to bone.");
                m_Why = "The tibia is the most often broken long bone: it lies just under the skin at the front of the shin, with no muscle over its inner face, and breaks in falls, sport and crashes. Holding the ends still is what lets healing happen: too much movement keeps the callus soft (a non-union), a little movement makes more callus.";
                m_History = "Ancient Egyptians splinted fractures with bark and linen. 1851 Antonius Mathijsen: plaster of Paris bandages. 1890s William Lane's steel plates. 1939 Gerhard Kuntscher's intramedullary nail. 1950s Gavriil Ilizarov's ring fixator, which can even grow new bone. 1958 the AO group wrote the rules for plates and screws still used.";
                m_Kinds = "<b>CAST</b>: holds from outside; no surgery.\n<b>NAIL</b>: a titanium rod down the canal, locked with screws - the usual for a tibial shaft.\n<b>PLATE</b>: a contoured titanium or steel plate with screws.\n<b>EXTERNAL FIXATOR</b>: pins and a frame outside the skin, for open wounds.\n<b>BIORESORBABLE</b> screws and pins (polylactic acid, magnesium) dissolve - for small bones and children. KIND switches cast, nail and plate.";
                m_Other = "This is the organic repair - the bone heals itself; metal only holds it still, and it can come out afterwards. Helping it: no smoking, enough protein, calcium and vitamin D. For slow healing: ultrasound or electrical stimulators, bone grafts, growth proteins (BMP); research grows bone from the patient's own stem cells on scaffolds.";
                var line = L.TibiaLine; Vector3 fc = L.TibiaFracture; float r = L.TibiaR;
                Vector3 ax = (line[0] - line[line.Length - 1]).normalized;
                Vector3 u = Vector3.Cross(ax, Vector3.forward).normalized, v = Vector3.Cross(ax, u);
                m_HealC = fc; m_HealAx = ax; m_HealR = r;
                m_Focus = fc + ax * 0.02f; m_Close = new Vector3(0.15f, 0.04f, 0.22f); m_BoxSize = 0.14f;
                // The fracture: an oblique, slightly jagged line round the shaft.
                var fl = new Vector3[49];
                for (int i = 0; i <= 48; i++) { float a = i / 48f * 2f * Mathf.PI; float j = (Hash01(i * 7 + 3) - 0.5f) * 0.0018f; fl[i] = fc + (u * Mathf.Cos(a) + v * Mathf.Sin(a)) * r * 1.05f + ax * (0.006f * Mathf.Sin(a) + j); }
                Line(0, new Color(1f, 0.35f, 0.25f, 0.95f), 0.0007f, fl);
                // The callus, by phase: soft (cartilage, bluish), hard (woven bone), remodelled (nearly the bone again). A plate's
                // rigid hold heals with very little callus; a cast's the most.
                float k = kind == "PLATE" ? 0.2f : kind == "NAIL" ? 0.75f : 1f;
                var rot = Quaternion.LookRotation(ax, u);
                Add(Build(b => Lathe(b, Vector3.zero, rot, Bulge(r * 1.02f, 0.0045f * k + 0.0008f, 0.032f), new Color(0.7f, 0.8f, 0.9f, 1f), 30), out int t1), t1, fc, Quaternion.identity, 2, Vector3.zero, until: 2);
                Add(Build(b => Lathe(b, Vector3.zero, rot, Bulge(r * 1.02f, 0.0058f * k + 0.001f, 0.038f), new Color(0.86f, 0.79f, 0.6f, 1f), 30), out int t2), t2, fc, Quaternion.identity, 3, Vector3.zero, until: 3);
                // Remodelled: the callus is gone; only a faint line in the bone remains (Draw).
                m_HealLine = fl;
                // The haematoma: a cloud of clotted blood round the gap (Draw).
                m_Cloud = new List<Vector3>();
                for (int i = 0; i < 160; i++)
                {
                    float a = Hash01(i * 3 + 1) * 6.283f, rr = r * (1.05f + 0.9f * Hash01(i * 3 + 2)), h = (Hash01(i * 3 + 7) - 0.5f) * 0.03f;
                    m_Cloud.Add(fc + (u * Mathf.Cos(a) + v * Mathf.Sin(a)) * rr + ax * h);
                }
                if (kind == "CAST")
                {
                    // The cast: rings round the leg 5 mm outside the skin, from above the knee to the ankle (drawn as an outline).
                    m_CastRings = new List<Vector3[]>();
                    float yTop = line[0].y + 0.06f, yBot = line[line.Length - 1].y - 0.02f;
                    for (int i = 0; i <= 14; i++)
                    {
                        float y = Mathf.Lerp(yTop, yBot, i / 14f);
                        Vector3 c = LineAt(line, y) + new Vector3(0f, 0f, -0.015f);
                        var ring = new Vector3[25];
                        for (int j = 0; j <= 24; j++)
                        {
                            float a = j / 24f * 2f * Mathf.PI; Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                            ring[j] = S.SkinAlong(c, d, out var sp, out _, 0.008f, 0.09f) ? sp + d * 0.005f : c + d * 0.05f;
                        }
                        m_CastRings.Add(ring);
                    }
                }
                else if (kind == "NAIL")
                {
                    var path = new List<Vector3> { L.TibiaNailEntry + ax * 0.004f };
                    for (int i = 1; i < line.Length; i++) path.Add(line[i]);
                    var sm = Smooth(path, 4);
                    Add(Build(b =>
                    {
                        b.Tube(sm, 0.0045f, Ti, 14);
                        // Locking screws: two at the top (one oblique), two at the bottom, from the inner side across the bone.
                        var at = new[] { (line[1], 0f), (Vector3.Lerp(line[1], line[2], 0.45f), 40f), (line[7], 0f), (Vector3.Lerp(line[7], line[8], 0.55f), 0f) };
                        foreach (var (pt, ang) in at)
                        {
                            Vector3 d = Quaternion.AngleAxis(ang, ax) * u;
                            b.Screw(pt - d * (r + 0.004f), Quaternion.LookRotation(d), 0.0022f, 2f * r + 0.008f, 0.0034f, 0.003f, TiDark, TiDark);
                        }
                    }, out int tn), tn, Vector3.zero, Quaternion.identity, 1, ax * 0.12f);
                }
                else
                {
                    var face = L.TibiaFace; var pts = new List<Vector3>(); var nrm = new List<Vector3>();
                    foreach (var f in face) { Vector3 c = LineAt(line, f.y); Vector3 n = Vector3.ProjectOnPlane(f - c, ax).normalized; pts.Add(f + n * 0.0022f); nrm.Add(n); }
                    var sp = Smooth(pts, 6);
                    Add(Build(b =>
                    {
                        for (int i = 0; i < sp.Count - 1; i++)
                        {
                            Vector3 d = sp[i + 1] - sp[i]; float t = (i + 0.5f) / (sp.Count - 1);
                            Vector3 n = Vector3.Lerp(nrm[Mathf.Min((int)(t * (nrm.Count - 1)), nrm.Count - 2)], nrm[Mathf.Min((int)(t * (nrm.Count - 1)) + 1, nrm.Count - 1)], t * (nrm.Count - 1) % 1f).normalized;
                            b.Box((sp[i] + sp[i + 1]) * 0.5f, new Vector3(0.012f, 0.0035f, d.magnitude * 1.04f), Quaternion.LookRotation(d.normalized, n), Ti);
                        }
                        foreach (float t in new[] { 0.06f, 0.2f, 0.34f, 0.66f, 0.8f, 0.94f })
                        {
                            int i = Mathf.Clamp(Mathf.RoundToInt(t * (sp.Count - 1)), 0, sp.Count - 1);
                            Vector3 n = nrm[Mathf.Clamp(Mathf.RoundToInt(t * (nrm.Count - 1)), 0, nrm.Count - 1)];
                            b.Screw(sp[i] + n * 0.0018f, Quaternion.LookRotation(-n), 0.0022f, 2f * r + 0.003f, 0.0032f, 0.0016f, TiDark, TiDark);
                        }
                    }, out int tp), tp, Vector3.zero, Quaternion.identity, 1, nrm[2] * 0.04f);
                }
            }

            // ---- ARTIFICIAL DISC L4-L5 ----------------------------------------------------------------------------------

            void BuildDisc()
            {
                m_Title = "ARTIFICIAL DISC L4-L5  -  REPAIR";
                m_Stages = new[] { "worn", "approach", "plates", "core", "motion" };
                m_Live = "the joint keeps the level moving - unlike a fusion (SPINE FUSE)";
                m_Card = "A worn L4-L5 disc replaced by a joint that keeps the level moving - the alternative to fusing it.\n<b>Endplates</b> cobalt-chrome, 34 x 27 mm, each with a central keel cut into the vertebra and a rough titanium-sprayed face that bone grows onto.\n<b>Core</b> polyethylene, a dome the upper plate rocks and turns on.\nPut in from the front, through the belly, with the aorta, the vena cava and the iliac vessels held aside; the worn disc is removed first.";
                m_Why = "Fusion stops the painful motion but loads the levels next to it, which can wear sooner. For a worn disc with healthy facet joints and no slip, a disc replacement keeps the motion. Reaching the disc from the front avoids the nerves and the back muscles - the price is moving the big vessels that lie on the spine.";
                m_History = "1966 Ulf Fernstrom's steel balls sank into the bone. 1984 the SB Charite disc in Berlin (Schellnack and Buttner-Janz), approved in the US in 2004, then ProDisc-L in 2006. Cervical (neck) discs followed in 2007 and are now used more than lumbar ones.";
                m_Kinds = "<b>LUMBAR</b> (here) and <b>CERVICAL</b> (through a small cut at the front of the neck). Cores: fixed to the lower plate (as here), mobile between both plates (Charite), or one elastic piece. Plates: cobalt-chrome or titanium. Compared with fusion: similar pain relief, more motion, in some studies fewer operations next door.";
                m_Other = "Exercise and physiotherapy first - most disc pain settles. FUSION is the established alternative (SPINE FUSE). Research: cells from the patient's own disc or stem cells, or gels, injected to rebuild the nucleus - in trials.";
                Vector3 c = L.DiscC, n = L.DiscN.normalized, lat = L.DiscMajor.normalized;
                Vector3 ap = Vector3.Cross(lat, n).normalized; if (ap.z < 0f) ap = -ap;
                var q = Quaternion.LookRotation(n, ap);   // local +Z up the spine, +Y to the front
                float gap = Mathf.Clamp(L.DiscSize.z * 0.32f, 0.0035f, 0.0055f), plate = 0.002f, rx = 0.017f, ry = 0.0135f;
                m_Focus = c; m_Close = new Vector3(0.12f, 0.03f, 0.16f); m_BoxSize = 0.09f;
                Vector3 belly = S.SkinAlong(c + ap * 0.03f, ap, out var bp, out _, 0.012f, 0.25f) ? bp : c + ap * 0.12f;
                Line(1, new Color(0.6f, 0.9f, 1f, 0.6f), 0.0006f, belly, c + ap * 0.05f, c + ap * 0.02f);   // the route, from the front   // the route, from the front
                Add(Build(b => { b.Oval(Vector3.zero, q, rx, ry, -gap - plate, -gap, CoCr, 40); b.Box(q * new Vector3(0f, -0.001f, -gap - plate - 0.003f), new Vector3(0.003f, 0.022f, 0.006f), q, CoCr); }, out int t1), t1, c, Quaternion.identity, 2, ap * 0.06f - n * 0.01f);
                Add(Build(b => { b.Oval(Vector3.zero, q, rx, ry, gap, gap + plate, CoCr, 40); b.Box(q * new Vector3(0f, -0.001f, gap + plate + 0.003f), new Vector3(0.003f, 0.022f, 0.006f), q, CoCr); }, out int t2), t2, c, Quaternion.identity, 2, ap * 0.06f + n * 0.01f);
                // The core: a spherical cap from the lower plate up to just under the upper one.
                float a = 0.012f, H = 2f * gap - 0.0005f, R = (a * a + H * H) / (2f * H), zc = gap - 0.0005f - R;
                var prof = new Vector2[10];
                for (int i = 0; i < 10; i++) { float z = Mathf.Lerp(-gap, gap - 0.0005f, i / 9f); prof[i] = new Vector2(Mathf.Sqrt(Mathf.Max(R * R - (z - zc) * (z - zc), 0f)), z); }
                Add(Build(b => Lathe(b, Vector3.zero, q, prof, Poly, 32), out int t3), t3, c, Quaternion.identity, 3, ap * 0.07f);
            }

            // ---- KNEE REPLACEMENT -----------------------------------------------------------------------------------------

            void BuildKnee()
            {
                m_Title = "KNEE REPLACEMENT  -  REPAIR";
                m_Stages = new[] { "worn", "femur", "tibia", "insert", "patella", "walk" };
                m_Live = "EXPLODE pulls the four parts apart";
                m_Card = "A worn right knee resurfaced: about 9 mm of bone is cut from the end of the femur and the top of the tibia, shaped to fit.\n<b>Femoral component</b> cobalt-chrome, the shape of the condyles (here the atlas's own); <b>tibial tray</b> titanium with a short stem; <b>insert</b> polyethylene, the new cartilage; <b>patella button</b> polyethylene.\nThe menisci and often the cruciate ligaments are removed; the collateral ligaments keep the knee stable. 9 in 10 still work after 20 years.";
                m_Why = "The knee carries the body's weight on two thin layers of cartilage and is the joint most often replaced; arthritis usually wears its inner (medial) side first. The cuts are aligned to the leg's mechanical axis - hip centre, knee, ankle - so the load passes through the middle of the new joint.";
                m_History = "1890s Gluck's ivory hinge. 1950s-60s metal hinges (Walldius). 1968 Frank Gunston's first surface knee. 1973 the Total Condylar knee (John Insall), the ancestor of today's. 1980s cementless and mobile-bearing knees; 2010s robot-assisted and custom-cut guides.";
                m_Kinds = "<b>TOTAL</b> (here) or <b>PARTIAL</b> (only the worn half). <b>CEMENTED</b> (most) or cementless. <b>Cruciate-retaining</b> or <b>posterior-stabilised</b> (a post and cam replace the PCL). Fixed or mobile insert. Materials: cobalt-chrome; oxidised zirconium for a nickel allergy.";
                m_Other = "Weight loss, strengthening the thigh muscles, physiotherapy, braces, injections. For a young knee with a local defect: microfracture, cartilage plugs, or the patient's own cartilage cells grown and put back (ACI). An osteotomy (re-angling the tibia) moves the load to the healthy side and keeps the knee.";
                float low = L.FemurLow; Vector3 cc = L.FemurCondyles;
                var fem = S.StructureMesh("Femur.r", p => p.y < low + 0.024f || (p.z > cc.z + 0.012f && p.y < low + 0.042f), CoCr, out int tf, p => cc + (p - cc) * 1.035f);
                if (fem != null) Add(fem, tf, Vector3.zero, Quaternion.identity, 1, Vector3.up * 0.05f);
                Vector3 pl = L.TibiaPlateau, ps = L.TibiaPlateauSize;
                float trayY = low - 0.0125f, insTop = cc.y - (cc.y - low) * 1.035f - 0.0004f;
                var q = Quaternion.LookRotation(Vector3.up, Vector3.forward);
                Vector3 tc = new Vector3(pl.x, trayY, pl.z);
                Add(Build(b =>
                {
                    b.Oval(Vector3.zero, q, ps.x * 0.46f, ps.z * 0.44f, -0.003f, 0f, Ti, 40);
                    b.Cylinder(Vector3.zero, Quaternion.LookRotation(Vector3.down), 0.0075f, 0.0055f, 0.003f, 0.042f, Ti, 18, true);   // the stem
                    b.Box(new Vector3(0f, -0.011f, 0f), new Vector3(0.032f, 0.016f, 0.004f), Quaternion.identity, Ti);                // the keel
                }, out int tt), tt, tc, Quaternion.identity, 2, Vector3.down * 0.05f);
                Add(Build(b => b.Oval(Vector3.zero, q, ps.x * 0.45f, ps.z * 0.43f, 0f, insTop - trayY, Poly, 40), out int ti), ti, tc, Quaternion.identity, 3, Vector3.forward * 0.06f);
                // The patella button: a polyethylene dome on the back of the kneecap, facing the femoral groove.
                float pa = 0.0145f, pH = 0.0065f, pR = (pa * pa + pH * pH) / (2f * pH);
                var pp = new Vector2[8];
                for (int i = 0; i < 8; i++) { float z = Mathf.Lerp(0f, pH, i / 7f); pp[i] = new Vector2(Mathf.Sqrt(Mathf.Max(pR * pR - (z - (pH - pR)) * (z - (pH - pR)), 0f)), z); }
                Add(Build(b => Lathe(b, Vector3.zero, Quaternion.LookRotation(Vector3.back), pp, Poly, 28), out int tb), tb, L.PatellaBack + Vector3.forward * 0.001f, Quaternion.identity, 4, Vector3.back * 0.03f);
                m_Focus = (cc + pl) * 0.5f; m_Close = new Vector3(0.17f, 0.04f, 0.24f); m_BoxSize = 0.14f;
            }

            // ---- CORONARY STENT -------------------------------------------------------------------------------------------

            List<Vector3> m_Cor; float m_CorR, m_S0 = 0.015f, m_S1 = 0.033f;
            Vector3 CorAt(float s) { var cl = L.CoronaryLine; float f = s / 0.003f; int i = Mathf.Clamp((int)f, 0, cl.Length - 2); return Vector3.Lerp(cl[i], cl[i + 1], Mathf.Clamp01(f - i)); }
            Vector3 CorDir(float s) => (CorAt(s + 0.0015f) - CorAt(Mathf.Max(s - 0.0015f, 0f))).normalized;

            void BuildStent()
            {
                m_Title = "CORONARY STENT  -  REPAIR";
                m_Stages = new[] { "plaque", "wire", "balloon", "stent", "flow" };
                m_Live = "blood flows freely through the stented artery";
                m_Card = "A narrowed coronary artery opened from inside - no open chest.\nA catheter goes up from the wrist to the root of the aorta; a <b>guidewire</b> 0.36 mm thick crosses the narrowing; a <b>balloon</b> 3 mm wide is inflated at 10-16 atmospheres, pressing the plaque into the wall; the <b>stent</b> on it - a cobalt-chrome mesh 3 x 18 mm, struts 0.08 mm thick (drawn thicker), coated with a drug - stays as a scaffold.\nWithin months the artery's lining grows over it.";
                m_Why = "The left anterior descending artery (LAD) feeds the front of the left ventricle and most of the septum - the largest share of heart muscle - so a blockage in its first part is the most dangerous (the 'widowmaker'). Fatty plaque builds where blood flow divides and slows, as here just after the left main artery branches.";
                m_History = "1964 Charles Dotter opened a leg artery with catheters. 1977 Andreas Gruentzig: the first coronary balloon angioplasty, in Zurich. 1986 Jacques Puel and Ulrich Sigwart: the first coronary stents. 2002-03 drug-eluting stents stopped most re-narrowing. Today most go in through the wrist.";
                m_Kinds = "<b>BARE METAL</b> (steel, then cobalt-chrome, platinum-chrome). <b>DRUG-ELUTING</b> (here): a thin polymer releasing everolimus or zotarolimus for months. <b>BIORESORBABLE</b> scaffolds (polylactic acid, magnesium) dissolve in 2-3 years - early ones clotted more and were withdrawn. <b>DRUG-COATED BALLOONS</b>: nothing left behind.";
                m_Other = "For stable chest pain, medicines and lifestyle first: statins (they shrink and steady plaque), aspirin, blood-pressure control, stopping smoking, exercise. For many blocked arteries or diabetes: bypass surgery with the patient's own internal thoracic artery or a leg vein. The heart itself grows collateral vessels round slow blockages.";
                m_CorR = Mathf.Min(L.CoronaryR * 0.75f, 0.0017f);
                m_Cor = new List<Vector3>(L.CoronaryLine);
                m_Focus = CorAt(0.024f); m_Close = new Vector3(-0.07f, 0.02f, 0.1f); m_BoxSize = 0.06f;
                // The guide catheter, down the aorta into the left coronary's opening.
                Vector3 ao = C("Ascending aorta", new Vector3(0.005f, 1.35f, 0.02f));
                Add(Build(b => b.Tube(Smooth(new[] { ao + Vector3.up * 0.05f + Vector3.right * 0.01f, ao + Vector3.up * 0.01f, (ao + m_Cor[0]) * 0.5f, m_Cor[0] }, 6), 0.001f, new Color(0.3f, 0.32f, 0.36f, 1f), 8), out int tcat), tcat, Vector3.zero, Quaternion.identity, 1, Vector3.zero, frame: false);
                var wire = new List<Vector3>(); for (float s = 0f; s <= 0.05f; s += 0.002f) wire.Add(CorAt(s));
                Line(1, new Color(0.9f, 0.95f, 1f, 0.9f), 0.00025f, wire.ToArray());
                var bal = new List<Vector3>(); for (float s = m_S0 - 0.002f; s <= m_S1 + 0.002f; s += 0.0015f) bal.Add(CorAt(s));
                Add(Build(b => b.Tube(bal, m_CorR * 0.97f, new Color(0.55f, 0.75f, 1f, 1f), 14), out int tbal), tbal, Vector3.zero, Quaternion.identity, 2, Vector3.zero, until: 2);
                Add(Build(b =>
                {
                    const int rings = 10, crowns = 8; var prev = new List<Vector3>();
                    for (int k = 0; k < rings; k++)
                    {
                        float s = Mathf.Lerp(m_S0, m_S1, k / (rings - 1f)); Vector3 c = CorAt(s), d = CorDir(s);
                        Vector3 e1 = Vector3.Cross(d, Vector3.up).normalized, e2 = Vector3.Cross(d, e1);
                        var ring = new List<Vector3>();
                        for (int j = 0; j <= crowns * 2; j++) { float a = j * Mathf.PI / crowns; ring.Add(c + (e1 * Mathf.Cos(a) + e2 * Mathf.Sin(a)) * m_CorR + d * ((j % 2 == 0 ? 1f : -1f) * 0.0007f)); }
                        b.Tube(ring, 0.0001f, CoCr, 4);
                        if (k > 0) for (int j = 0; j < crowns * 2; j += 4) b.Tube(new[] { prev[j], ring[j] }, 0.00009f, CoCr, 4);
                        prev = ring;
                    }
                }, out int tst), tst, Vector3.zero, Quaternion.identity, 3, Vector3.zero);
            }

            // ---- CATARACT LENS --------------------------------------------------------------------------------------------

            Vector3 m_LensC, m_LensAx, m_Incision;
            void BuildLens()
            {
                m_Title = "CATARACT LENS  -  REPAIR";
                m_Stages = new[] { "cloudy", "incision", "phaco", "iol", "see" };
                m_Live = "light passes the clear new lens and focuses on the retina again";
                m_Card = "A clouded lens (cataract) replaced by a clear plastic one, in 15-20 minutes under eye drops - the world's most common operation.\nA 2.2 mm cut at the edge of the cornea; a round opening in the front of the lens capsule; ultrasound (<b>phacoemulsification</b>) breaks up the cloudy lens and it is sucked out; the folded new lens unfolds inside the empty capsule.\n<b>Intraocular lens</b> acrylic: a 6 mm optic and two spring loops that centre it, 13 mm across.";
                m_Why = "With age, UV light, diabetes or steroids the lens's proteins clump and it clouds - colours fade, lights glare. The new lens goes into the same capsule the old one grew in, behind the iris, so it sits on the eye's own optical axis; its power is chosen from the eye's measured length so the image lands on the retina.";
                m_History = "For millennia 'couching' pushed the cloudy lens back into the eye. 1747 Jacques Daviel removed it. 1949 Harold Ridley implanted the first artificial lens, after noticing that splinters of Perspex canopy lay quietly in RAF pilots' eyes. 1967 Charles Kelman's phacoemulsification; 1980s foldable lenses through small cuts.";
                m_Kinds = "<b>MONOFOCAL</b> (sharp at one distance; glasses for reading), <b>TORIC</b> (also corrects astigmatism), <b>MULTIFOCAL</b> or extended depth of focus (near and far, with some halos). Materials: hydrophobic acrylic (here), hydrophilic acrylic, silicone; rigid PMMA in older lenses. A femtosecond laser can make the cuts.";
                m_Other = "No eye drop dissolves a cataract yet (lanosterol drops cleared cataracts in dogs in 2015, not in human lenses). Early on: stronger glasses, brighter light, anti-glare lenses. Sunglasses, not smoking and controlled diabetes slow it.";
                Vector3 c = L.LensC, ax = L.LensAxis.normalized;
                m_LensC = c; m_LensAx = ax;
                Vector3 e1 = Vector3.ProjectOnPlane(Vector3.right, ax).normalized, e2 = Vector3.Cross(ax, e1);
                m_Incision = c + ax * 0.0032f + e1 * 0.0056f;   // the temporal edge of the cornea (the right eye's outer side)
                m_Focus = c - ax * 0.004f; m_Close = new Vector3(0.035f, 0.012f, 0.075f); m_BoxSize = 0.04f;
                var q = Quaternion.LookRotation(ax, e2);
                var optic = new Vector2[11];
                for (int i = 0; i < 11; i++) { float a = Mathf.Lerp(-90f, 90f, i / 10f) * Mathf.Deg2Rad; optic[i] = new Vector2(0.003f * Mathf.Cos(a), 0.00045f * Mathf.Sin(a)); }
                Add(Build(b =>
                {
                    Lathe(b, Vector3.zero, q, optic, Acrylic, 32);
                    for (int h = 0; h < 2; h++)
                    {
                        var hp = new List<Vector3>();
                        for (int i = 0; i <= 14; i++)
                        {
                            float t = i / 14f, th = 0.35f + t * 2.1f + h * Mathf.PI, rad = Mathf.Lerp(0.0029f, 0.0057f, Mathf.Sin(t * Mathf.PI * 0.5f)) - 0.0004f * t * t;
                            hp.Add((e1 * Mathf.Cos(th) + e2 * Mathf.Sin(th)) * rad);
                        }
                        b.Tube(hp, 0.00011f, Acrylic, 5);
                    }
                }, out int tl), tl, c - ax * 0.0006f, Quaternion.identity, 3, (m_Incision - c) * 1.2f);
                // The phaco probe: in through the cut to the lens (only while it works).
                Add(Build(b => b.Tube(new[] { m_Incision + (m_Incision - c).normalized * 0.02f + ax * 0.004f, m_Incision, c + ax * 0.0008f }, 0.00045f, new Color(0.7f, 0.72f, 0.76f, 1f), 8), out int tp), tp, Vector3.zero, Quaternion.identity, 2, Vector3.zero, until: 2, frame: false);
            }

            // ---- drawing the new ones -------------------------------------------------------------------------------------

            void DrawMore(float time)
            {
                switch (m_Kind)
                {
                    case "heal":
                        if (m_HealLine != null && m_Stage >= 4) for (int i = 1; i < m_HealLine.Length; i++) Glow.Line(m_HealLine[i - 1], m_HealLine[i], new Color(0.95f, 0.88f, 0.65f, 0.35f), 0.0005f);
                        if (m_Cloud != null && (m_Stage == 1 || m_Stage == 2))
                            foreach (var p in m_Cloud) Glow.Dot(p, new Color(0.85f, 0.12f, 0.1f, m_Stage == 1 ? 0.45f : 0.15f), 0.0022f);
                        if (m_CastRings != null && m_Stage >= 1)
                        {
                            var col = new Color(0.95f, 0.95f, 0.9f, 0.5f);
                            for (int i = 0; i < m_CastRings.Count; i++)
                            {
                                var r = m_CastRings[i];
                                if (i % 2 == 0) for (int j = 1; j < r.Length; j++) Glow.Line(r[j - 1], r[j], col, 0.0007f);
                                if (i > 0) for (int j = 0; j < r.Length - 1; j += 3) Glow.Line(m_CastRings[i - 1][j], r[j], col, 0.0006f);
                            }
                        }
                        break;
                    case "disc":
                        if (m_Stage >= 4)   // the motion it keeps: a small arc of flexion and extension over the core
                        {
                            Vector3 n = L.DiscN.normalized, lat = L.DiscMajor.normalized, ap = Vector3.Cross(lat, n).normalized; if (ap.z < 0f) ap = -ap;
                            for (int k = -6; k <= 6; k++) { float a = k * 1.2f * Mathf.Deg2Rad; Glow.Dot(L.DiscC + (n * Mathf.Cos(a) + ap * Mathf.Sin(a)) * 0.03f, new Color(0.6f, 0.9f, 1f, 0.5f + 0.4f * Mathf.Sin(time * 2f + k * 0.4f)), 0.0012f); }
                        }
                        break;
                    case "stent":
                        if (m_Cor == null) break;
                        // The plaque: a yellow cuff narrowing the lumen; once stented, pressed flat into the wall.
                        for (int i = 0; i < 90; i++)
                        {
                            float s = Mathf.Lerp(m_S0 + 0.002f, m_S1 - 0.002f, Hash01(i * 5 + 1)), a = Hash01(i * 5 + 2) * 6.283f;
                            Vector3 c = CorAt(s), d = CorDir(s), e1 = Vector3.Cross(d, Vector3.up).normalized, e2 = Vector3.Cross(d, e1);
                            float squeeze = Mathf.Sin(Mathf.InverseLerp(m_S0, m_S1, s) * Mathf.PI);
                            float rr = m_Stage >= 3 ? m_CorR * 1.1f : m_CorR * (1f - 0.55f * squeeze * Hash01(i * 5 + 3));
                            Glow.Dot(c + (e1 * Mathf.Cos(a) + e2 * Mathf.Sin(a)) * rr, new Color(1f, 0.85f, 0.3f, m_Stage >= 3 ? 0.25f : 0.7f), 0.0007f);
                        }
                        if (m_Stage >= 4)
                            for (int k = 0; k < 30; k++)
                            {
                                float s = Mathf.Repeat(time * 0.04f + k / 30f, 1f) * 0.057f;
                                Glow.Dot(CorAt(s), new Color(1f, 0.25f, 0.2f, 0.85f), 0.0011f);
                            }
                        break;
                    case "lens":
                        {
                            Vector3 c = m_LensC, ax = m_LensAx, e1 = Vector3.ProjectOnPlane(Vector3.right, ax).normalized, e2 = Vector3.Cross(ax, e1);
                            if (m_Stage <= 2)   // the cloudy lens: grey-white haze through its volume, thinning as it is broken up
                            {
                                float keep = m_Stage == 2 ? 0.35f + 0.3f * Mathf.Sin(time * 3f) : 1f;
                                for (int i = 0; i < 140; i++)
                                {
                                    if (Hash01(i * 11 + 5) > keep) continue;
                                    float a = Hash01(i * 11 + 1) * 6.283f, rr = Mathf.Sqrt(Hash01(i * 11 + 2)) * 0.0046f, h = (Hash01(i * 11 + 3) - 0.5f) * 0.004f * (1f - rr / 0.0052f);
                                    Glow.Dot(c + (e1 * Mathf.Cos(a) + e2 * Mathf.Sin(a)) * rr + ax * h, new Color(0.85f, 0.85f, 0.8f, 0.55f), 0.0007f);
                                }
                            }
                            if (m_Stage >= 1) Glow.Line(m_Incision - e2 * 0.0011f, m_Incision + e2 * 0.0011f, new Color(1f, 0.5f, 0.4f, 0.9f), 0.0004f);
                            // Light: five rays from in front; with a clear lens they meet on the retina, through a cloudy one they scatter.
                            Vector3 retina = c - ax * 0.0165f;
                            for (int k = -2; k <= 2; k++)
                            {
                                Vector3 off = e2 * (k * 0.0011f), front = c + ax * 0.03f + off, cornea = c + ax * 0.0036f + off * 1.05f, atLens = c + off * 0.95f;
                                var col = new Color(1f, 0.95f, 0.6f, 0.75f);
                                Glow.Line(front, cornea, col, 0.0003f); Glow.Line(cornea, atLens, col, 0.0003f);
                                if (m_Stage >= 4) Glow.Line(atLens, retina, col, 0.0003f);
                                else if (m_Stage == 0) Glow.Line(atLens, atLens - ax * 0.006f + (e1 * Hash01(k + 9) - e2 * Hash01(k + 19)) * 0.004f, new Color(1f, 0.95f, 0.6f, 0.3f), 0.0003f);
                            }
                            if (m_Stage >= 4) Glow.Dot(retina, new Color(1f, 0.95f, 0.6f, 0.9f), 0.0012f);
                        }
                        break;
                }
            }

            /// <summary>The KIND variants of the original devices (0.2.47): what changes in their build.</summary>
            void SetVariants()
            {
                switch (m_Kind)
                {
                    case "hip": m_Variants ??= new[] { "CEMENTLESS", "CEMENTED", "CERAMIC ON CERAMIC" }; break;
                    case "spine": m_Variants ??= new[] { "PEEK CAGE", "TITANIUM CAGE" }; break;
                    case "spinefix": m_Variants ??= new[] { "LONG T9-L1", "SHORT T10-T12" }; break;
                    case "tooth": m_Variants ??= new[] { "TITANIUM", "ZIRCONIA" }; break;
                    case "pacemaker": m_Variants ??= new[] { "DUAL CHAMBER", "LEADLESS" }; break;
                    case "link": m_Variants ??= new[] { "THREADS", "UTAH ARRAY" }; break;
                }
            }
        }
    }
}
