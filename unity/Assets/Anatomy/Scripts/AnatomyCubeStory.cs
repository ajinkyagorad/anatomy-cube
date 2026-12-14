using System;
using System.Collections.Generic;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Phenomenon demos for the cube viewer: not "what is this structure" but "what happens".
    /// Each demo is a loop of beats over real Z-Anatomy structures, matched by name. A beat
    /// lights its structures, can squeeze or swell them about their centroid (a chamber
    /// contracting, a lung filling), shift them (the diaphragm descending) and send a signal
    /// band along them (a nerve impulse, blood leaving the heart).
    ///
    /// The animation is ten texels per structure id in one small texture that the
    /// Anatomy/CubeSection vertex and fragment shaders read; nothing is re-meshed, so a demo
    /// costs a texture upload per frame plus the full-resolution chunks it names.
    /// </summary>
    public sealed class AnatomyCubeStory
    {
        // Round 14 (owner: "the flow is not proper along the veins ... it says the blood goes out from the heart, but it goes towards
        // the heart"): up / down follow only a structure's long axis, so a vessel that turns (the aorta rising, arching and falling)
        // ran backwards somewhere. Chain: the listed structures are one path, in order. From / To: away from / into a named structure.
        public enum Flow { Auto, Up, Down, Chain, From, To }
        public enum Side { Any, Left, Right }
        /// <summary>Activation styles (the shader's effect ids). Auto = each structure's group style.</summary>
        public enum Effect { Auto = -1, Glow, Spikes, Wave, Spark, Contract, Load, Flow, Pulse, Beat, Inflate, Drift, Rim, Shift, Xray, Hinge, Endocrine }
        public static readonly string[] EffectNames = { "glow", "spikes", "wave", "spark", "contract", "load", "flow", "pulse", "beat", "inflate", "drift", "rim", "shift", "xray", "hinge", "endocrine" };
        // Defaults per effect: rate, speed (m/s), amplitude, width (m).
        static readonly Vector4[] EffectDefaults =
        {
            new Vector4(0, 0, 1, 0), new Vector4(12, 0.8f, 4, 0), new Vector4(0, 0.6f, 1, 0.05f), new Vector4(5, 0, 1, 0),
            new Vector4(0, 0, 0.06f, 0), new Vector4(0.8f, 0, 1, 0), new Vector4(0, 0.25f, 1, 0.03f), new Vector4(1.2f, 0, 0.03f, 0),
            new Vector4(1.2f, 0, 0.08f, 0), new Vector4(0.25f, 0, 0.06f, 0), new Vector4(0, 0.03f, 1, 0), new Vector4(0.5f, 0, 1, 0),
            new Vector4(0, 0, 1, 0), new Vector4(0, 0, 1, 0),
            new Vector4(0, 0, 1, 0),   // hinge: the angle comes from the step's "hinge"
            new Vector4(0, 0, 1, 0),   // endocrine site contour
        };

        /// <summary>A local highlight: only the part of the structure within Radius (+ Falloff) of a point on it.</summary>
        public sealed class Region { public bool HasPoint; public Vector3 Point; public int Axis = -1; public float T = 0.5f; public float Radius = 0.02f, Falloff = 0.01f; }
        /// <summary>Bring a part to the viewer: turn and move the body so it faces you, at Zoom x real size.</summary>
        public sealed class Focus { public string Structure; public float Zoom = 1.5f; public bool Isolate = true; }
        public sealed class LensSpec { public string Shape, Style, Focus; public float Size; }
        public sealed class Stimulus { public string Kind, To, Via; public Vector3 From; public float Distance = 0.3f; public int Count = 7; public Color Color; public float Speed = 0.3f; }

        public sealed class Beat
        {
            public float Start, End;
            public string[] Match;       // exact names, or "~part" for "name contains part"
            public Color Color;
            public Color Color2;
            public Effect Effect = Effect.Auto;
            public float Rate = -1, Speed = -1, Amp = -1, Width = -1;   // -1: the effect's default
            public float Squeeze { set { if (value != 0f) { Effect = Effect.Contract; Amp = value; } } }
            public Vector3 Shift;        // metres in body space at the peak
            public bool Pulse { set { if (value && Effect == Effect.Auto) Effect = Effect.Wave; } }
            public Flow Direction;
            public string FlowRef;   // From / To: the structure the flow leaves or enters
            public string Caption;
            public float Tail = 0.6f;    // seconds the activation lingers after End
            public string Say;           // narration: spoken, and shown while the step runs
            public int SignalRole;
            public bool Circulation;
            public float VoiceLength;    // 1x narration length in seconds (0 = none or unknown)
            public float Dim = -1f;      // overrides the sequence's dimming while it runs
            public string Callout;
            public Side Side;
            public LensSpec Lens;
            public float Turn = float.NaN;
            public Stimulus Stimulus;
            public Region Region;
            public string Ghost = "auto";   // auto | on | off: draw this step's structures through whatever covers them
            public int JsonIndex;           // position in the file (voice/<id>/<JsonIndex>.ogg)
            public Focus Focus;
            // HINGE (round 4): the step's structures turn rigidly about a joint, e.g. the forearm bones
            // about the elbow, by Angle (radians) while the step runs, and back over its tail.
            public string HingePivot; public Vector3 HingeAxis = Vector3.right; public float HingeAngle;
            // REAL TIME (round 4): when this stage happens in the body, seconds after the stimulus (-1: not given).
            public float Real = -1f;
            // SENSORS (0.2.42): the instrument's cycle (breaths, heartbeats) at this step's start (-1: none), and a named state
            // the instrument takes while the step runs (EEG "eyes-closed", ultrasound "liver" ...).
            public float Phase = -1f;
            public string State;
            public Beat Clone() => (Beat)MemberwiseClone();
        }

        public sealed class Scenario
        {
            public string Id, Name, Title, Note, Icon = "cube";
            public float Period;
            public float Dim = 0.7f;
            public string Origin = "none";
            public string[] Context;     // shown dim the whole time
            public Beat[] Beats;
            public string VoiceBase;     // folder URI holding <k>.ogg, x150/<k>.ogg ... (null = StreamingAssets voice/<id>)
            public bool FromAi;
            public string Category = "normal";   // normal | condition
            /// <summary>Round 11 (owner: "the third level is not always needed (e.g. for the heart). Make it optional per scene"):
            /// box 3 only for sequences that ask for it ("zoom3": true) - the small senses, the airways.</summary>
            public bool Zoom3;
            /// <summary>SENSORS (0.2.42): the instrument this sequence explains (thermal | ecg | eeg | ppg | ultrasound), or null.
            /// EndPhase is the instrument's cycle at the end of the sequence (the last steps can run breaths at real speed).</summary>
            public string Instrument;
            public float EndPhase = -1f;
            public string Group;   // IMPLANTS: repair | enhance
            public object MemberwiseCloneScenario() => MemberwiseClone();
        }

        static readonly Color Signal = new Color(1f, 0.82f, 0.25f);
        static readonly Color NextGreen = new Color(0.3f, 0.95f, 0.5f);
        static readonly Color Muscle = new Color(1f, 0.35f, 0.22f);
        static readonly Color Cortex = new Color(0.55f, 0.75f, 1f);
        static readonly Color Blood = new Color(0.95f, 0.22f, 0.25f);
        static readonly Color Venous = new Color(0.45f, 0.5f, 1f);
        static readonly Color Air = new Color(0.55f, 0.9f, 1f);

        static Beat B(float s, float e, string caption, Color c, params string[] match) =>
            new Beat { Start = s, End = e, Caption = caption, Color = c, Match = match };

        public static readonly Scenario[] All =
        {
            new Scenario
            {
                Name = "TOUCH", Title = "Touch: from fingertip to feeling", Period = 8f,
                Note = "A touch on the right index finger. The signal crosses to the LEFT brain.",
                Beats = new[]
                {
                    Pulse(B(0.0f, 1.0f, "1  Touch receptors in the fingertip fire", Signal,
                        "Proper palmar digital branches of median nerve.r", "Common palmar digital branches of median nerve.r"), Flow.Up),
                    Pulse(B(0.9f, 2.4f, "2  The impulse runs up the median nerve", Signal, "Median nerve.r"), Flow.Up),
                    Pulse(B(2.3f, 3.1f, "3  ...through the brachial plexus", Signal, "~brachial plexus.r"), Flow.Auto),
                    Pulse(B(3.0f, 3.6f, "4  ...into the spinal cord by the posterior root", Signal, "Posterior root of spinal nerve.r"), Flow.Auto),
                    Pulse(B(3.5f, 4.6f, "5  It climbs the cuneate fasciculus", Signal, "Cuneate fasciculus"), Flow.Up),
                    B(4.5f, 5.2f, "6  ...crosses over in the medulla", Signal, "Medulla oblongata.r", "Medulla oblongata.l"),
                    B(5.1f, 5.9f, "7  ...relays in the left thalamus", Signal, "Thalamus.l"),
                    B(5.8f, 7.6f, "8  The left postcentral gyrus feels it: \"touch, right index finger\"", Cortex, "Postcentral gyrus.l"),
                },
            },
            new Scenario
            {
                Name = "HEARTBEAT", Title = "One heartbeat (slowed 3x)", Period = 2.5f,
                Note = "At rest this happens about 72 times a minute; here one beat takes 2.5 s.",
                Context = new[] { "Superior vena cava", "Inferior vena cava (thoracic part)", "Right coronary artery", "Left coronary artery" },
                Beats = new[]
                {
                    Squeeze(B(0.00f, 0.35f, "1  Atria contract and top up the ventricles", Blood, "Right atrium", "Left atrium"), 0.07f),
                    B(0.10f, 0.45f, "2  Mitral and tricuspid valves open", Color.white, "~atrioventricular valve"),
                    Squeeze(B(0.45f, 1.30f, "3  Ventricles contract (systole)", Blood, "Right ventricle", "Left ventricle"), 0.10f),
                    B(0.55f, 1.25f, "4  Aortic and pulmonary valves open", Color.white, "~of pulmonary valve", "~coronary leaflet"),
                    Pulse(B(0.60f, 1.40f, "5  Blood leaves into the aorta and the pulmonary trunk", Blood,
                        "Ascending aorta", "Pulmonary trunk", "Thoracic aorta", "Left pulmonary artery", "Right pulmonary artery"), Flow.Auto),
                    Pulse(B(1.40f, 2.40f, "6  Relaxation: veins refill the heart", Venous,
                        "Superior vena cava", "Inferior vena cava (thoracic part)", "~pulmonary vein"), Flow.Auto),
                },
            },
            new Scenario
            {
                Name = "BREATHING", Title = "Breathing in and out", Period = 5f,
                Note = "The diaphragm contracts and descends; the lungs follow it and fill.",
                Beats = new[]
                {
                    Shift(Squeeze(B(0f, 5f, "Inhale: the diaphragm flattens, then relaxes to exhale", Muscle, "Diaphragm"), 0f), new Vector3(0f, -0.025f, 0f)),
                    Squeeze(B(0f, 5f, "...the lungs expand", Air,
                        "Superior lobe of right lung", "Middle lobe of right lung", "Inferior lobe of right lung",
                        "Superior lobe of left lung", "Inferior lobe of left lung"), -0.06f),
                    B(0f, 2.4f, "External intercostals lift the ribs", Muscle, "External intercostal muscles.r", "External intercostal muscles.l"),
                    Pulse(B(0.1f, 2.3f, "Air flows down the trachea", Air, "Trachea"), Flow.Down),
                },
            },
            new Scenario
            {
                Name = "KNEE REFLEX", Title = "Knee-jerk reflex", Period = 4.5f,
                Note = "One synapse in the spinal cord: no brain involved, about 30 ms in life.",
                Context = new[] { "Rectus femoris muscle.r", "Vastus lateralis muscle.r", "Vastus medialis muscle.r", "Vastus intermedius muscle.r" },
                Beats = new[]
                {
                    B(0.0f, 0.4f, "1  The tendon below the kneecap is tapped", Color.white, "Patellar ligament.or", "Patellar ligament.er", "Quadriceps femoris muscle.er"),
                    Pulse(B(0.3f, 1.4f, "2  Stretch receptors fire up the femoral nerve", Signal, "Femoral nerve.r"), Flow.Up),
                    B(1.3f, 1.9f, "3  One synapse in the spinal cord", Signal, "Posterior horn of spinal cord", "Anterior horn of spinal cord"),
                    Pulse(B(1.8f, 2.9f, "4  A motor signal returns down the femoral nerve", Muscle, "Femoral nerve.r"), Flow.Down),
                    Squeeze(B(2.8f, 3.8f, "5  The quadriceps contracts: the leg kicks", Muscle,
                        "Rectus femoris muscle.r", "Vastus lateralis muscle.r", "Vastus medialis muscle.r", "Vastus intermedius muscle.r"), 0.04f),
                },
            },
            new Scenario
            {
                Name = "SEEING", Title = "Seeing: from eye to visual cortex", Period = 6f,
                Note = "Each half of the brain sees the opposite half of the world; the fibres cross at the chiasm.",
                Beats = new[]
                {
                    B(0.0f, 0.6f, "1  Light is focused by the cornea and lens", Color.white, "Cornea.r", "Cornea.l", "Lens.r", "Lens.l"),
                    B(0.5f, 1.1f, "2  The retina turns it into signals", Signal, "Retina.r", "Retina.l", "Posterior segment of eyeball.r", "Posterior segment of eyeball.l"),
                    Pulse(B(1.0f, 2.0f, "3  Signals leave by the optic nerves", Signal, "Optic nerve (II).r", "Optic nerve (II).l"), Flow.Auto),
                    B(1.9f, 2.4f, "4  Half the fibres cross at the optic chiasm", Signal, "Optic chiasm.r", "Optic chiasm.l"),
                    Pulse(B(2.3f, 3.2f, "5  ...continue along the optic tracts", Signal, "Optic tract.r", "Optic tract.l"), Flow.Auto),
                    B(3.1f, 3.6f, "6  ...relay in the lateral geniculate bodies", Signal, "Lateral geniculate body.r", "Lateral geniculate body.l"),
                    B(3.5f, 5.6f, "7  The visual cortex around the calcarine sulcus sees", Cortex,
                        "Cuneus.l", "Cuneus.r", "Lingual gyrus.l", "Lingual gyrus.r", "Calcarine sulcus.l", "Calcarine sulcus.r"),
                },
            },
        };

        // ---- anatomy-activation/1: the same scripts as data (DataPipeline/cube/phenomena) ----
        // The demos ship as JSON in StreamingAssets/anatomy-cube/phenomena, and the AI
        // activation layer (AnatomyCubeActivation) feeds scripts in the same format. The
        // C# array above is the fallback when the folder is missing.

        [Serializable] sealed class LensDto { public string shape; public string style; public string focus; public float size; }
        [Serializable] sealed class StimDto { public string kind; public string to; public string via; public float distance = 0.3f; public int count = 7; public string color = "light"; public float speed = 0.3f; }
        // 0.2.41: radius 0 = no region. JsonUtility never leaves a nested object null, so with the old 0.02 default EVERY step without a
        // "region" lit only a 2 cm sphere around its first structure (KIDNEY: one patch on the left kidney, the right one dark).
        [Serializable] sealed class RegionDto { public float[] point; public string axis; public float t = 0.5f; public float radius; public float falloff = 0.01f; }
        [Serializable] sealed class FocusDto { public string structure; public float zoom = 1.5f; public bool isolate = true; }
        [Serializable] sealed class HingeDto { public string pivot; public float[] axis; public float angle; }
        [Serializable] sealed class StepDto
        {
            public float at; public float @for; public string[] match; public string color; public string color2;
            public float squeeze; public float[] shift; public bool pulse; public string flow; public float tail = 0.6f; public string say;
            public string effect; public float rate = -1, speed = -1, amplitude = -999, width = -1, dim = -1, turn = -999;
            public string ghost; public string callout; public string side; public LensDto lens; public StimDto stimulus; public RegionDto region; public FocusDto focus; public HingeDto hinge; public float real = -1f;
            public float phase = -1f; public string state; public string signal;
        }
        [Serializable] sealed class ScriptDto { public string schema; public string id; public string name; public string icon; public string title; public string note; public float period; public float dim = 0.7f; public string origin; public string voice; public string category; public string[] context; public StepDto[] steps; public bool zoom3; public string instrument; public float endPhase = -1f; public string group; }

        public static Color NamedColor(string c)
        {
            switch ((c ?? "").ToLowerInvariant())
            {
                case "signal": return Signal;
                case "motor": return new Color(1f, 0.45f, 0.85f);
                case "muscle": return Muscle;
                case "cortex": return Cortex;
                case "blood": return Blood;
                case "venous": return Venous;
                case "air": return Air;
                case "bone": return new Color(0.95f, 0.92f, 0.82f);
                case "gland": return new Color(0.6f, 0.95f, 0.45f);
                case "white": return Color.white;
                case "pain": return new Color(1f, 0.35f, 0.1f);
                case "food": return new Color(0.85f, 0.62f, 0.25f);
                case "bile": return new Color(0.45f, 0.8f, 0.2f);
                case "sound": return new Color(0.72f, 0.5f, 1f);
                case "light": return new Color(0.75f, 0.97f, 1f);
            }
            return ColorUtility.TryParseHtmlString(c, out var col) ? col : Signal;
        }

        /// <summary>Parse one anatomy-sequence/1 (or older anatomy-activation/1) script. Null and a reason when it is not one.</summary>
        /// <summary>What the last Parse could not honour (unknown effects...): played without it, reported back.</summary>
        public static readonly List<string> s_ParseWarnings = new List<string>();

        public static Scenario Parse(string json, out string error)
        {
            error = null; s_ParseWarnings.Clear();
            ScriptDto d;
            try { d = JsonUtility.FromJson<ScriptDto>(json); }
            catch (Exception e) { error = "not JSON: " + e.Message; return null; }
            if (d == null || (d.schema != "anatomy-sequence/1" && d.schema != "anatomy-activation/1")) { error = "schema must be anatomy-sequence/1"; return null; }
            if (d.steps == null || d.steps.Length == 0) { error = "no steps"; return null; }
            string origin = d.origin == "left" || d.origin == "right" ? d.origin : "none";
            var beats = new List<Beat>();
            float end = 0f;
            int jsonIndex = -1;
            foreach (var st in d.steps)
            {
                jsonIndex++;
                if (st == null || st.match == null || st.match.Length == 0) continue;
                var b = new Beat
                {
                    Start = Mathf.Max(0f, st.at), End = Mathf.Max(0f, st.at) + Mathf.Max(0.05f, st.@for),
                    Match = st.match, Color = NamedColor(st.color),
                    Color2 = string.IsNullOrEmpty(st.color2) ? Color.black : NamedColor(st.color2),
                    Tail = Mathf.Clamp(st.tail, 0f, 5f),
                    Direction = st.flow == "up" ? Flow.Up : st.flow == "down" ? Flow.Down : st.flow == "chain" ? Flow.Chain
                              : st.flow != null && st.flow.StartsWith("from:") ? Flow.From : st.flow != null && st.flow.StartsWith("to:") ? Flow.To : Flow.Auto,
                    FlowRef = st.flow != null && (st.flow.StartsWith("from:") || st.flow.StartsWith("to:")) ? st.flow.Substring(st.flow.IndexOf(':') + 1) : null,
                    Say = AnatomyLibrary.Ascii(st.say ?? "", 200),
                    Callout = string.IsNullOrEmpty(st.callout) ? null : AnatomyLibrary.Ascii(st.callout, 48),
                    Side = ResolveSide(st.side, origin),
                    Rate = st.rate, Speed = st.speed, Width = st.width, Dim = st.dim,
                };
                b.JsonIndex = jsonIndex;
                b.SignalRole = st.signal == "sense" ? 1 : st.signal == "send" ? 2 :
                    st.signal == "act" ? 3 : st.signal == "return" ? 4 : 0;
                b.Ghost = st.ghost == "on" || st.ghost == "off" ? st.ghost : "auto";
                b.Squeeze = Mathf.Clamp(st.squeeze, -0.3f, 0.3f);
                b.Pulse = st.pulse;
                if (!string.IsNullOrEmpty(st.effect) && st.effect != "auto")
                {
                    int e = Array.IndexOf(EffectNames, st.effect.ToLowerInvariant());
                    if (e >= 0) b.Effect = (Effect)e;
                    else s_ParseWarnings.Add($"effect '{st.effect}' is not available here; the group style was used");
                }
                if (st.amplitude > -998f) b.Amp = Mathf.Clamp(st.amplitude, -0.3f, 8f);
                if (st.turn > -998f) b.Turn = st.turn;
                if (st.shift != null && st.shift.Length == 3)
                    b.Shift = Vector3.ClampMagnitude(new Vector3(st.shift[0], st.shift[1], st.shift[2]), 0.1f);
                if (st.lens != null && (!string.IsNullOrEmpty(st.lens.shape) || !string.IsNullOrEmpty(st.lens.focus)))
                    b.Lens = new LensSpec { Shape = st.lens.shape, Style = st.lens.style, Focus = st.lens.focus, Size = st.lens.size };
                if (st.stimulus != null && !string.IsNullOrEmpty(st.stimulus.to))
                    b.Stimulus = new Stimulus
                    {
                        Kind = st.stimulus.kind ?? "particles", To = st.stimulus.to, Via = st.stimulus.via,
                        From = StimulusFrom(json, beats.Count), Distance = Mathf.Clamp(st.stimulus.distance, 0.05f, 1f),
                        Count = Mathf.Clamp(st.stimulus.count, 1, 12), Color = NamedColor(st.stimulus.color), Speed = Mathf.Clamp(st.stimulus.speed, 0.02f, 3f),
                    };
                if (st.region != null && st.region.radius > 0f)   // a region names its radius (SCHEMA.md); centred on its point, or on the axis, or the structure
                {
                    var rg = new Region { Radius = Mathf.Clamp(st.region.radius, 0.003f, 0.3f), Falloff = Mathf.Clamp(st.region.falloff, 0.001f, 0.2f), T = Mathf.Clamp01(st.region.t) };
                    if (st.region.point != null && st.region.point.Length == 3) { rg.HasPoint = true; rg.Point = new Vector3(st.region.point[0], st.region.point[1], st.region.point[2]); }
                    rg.Axis = st.region.axis == "x" ? 0 : st.region.axis == "y" ? 1 : st.region.axis == "z" ? 2 : -1;
                    b.Region = rg;
                }
                if (st.hinge != null && !string.IsNullOrEmpty(st.hinge.pivot))
                {
                    b.Effect = Effect.Hinge; b.HingePivot = st.hinge.pivot;
                    if (st.hinge.axis != null && st.hinge.axis.Length == 3) b.HingeAxis = new Vector3(st.hinge.axis[0], st.hinge.axis[1], st.hinge.axis[2]).normalized;
                    b.HingeAngle = Mathf.Clamp(st.hinge.angle, -170f, 170f) * Mathf.Deg2Rad;
                }
                if (st.focus != null && !string.IsNullOrEmpty(st.focus.structure))
                    b.Focus = new Focus { Structure = st.focus.structure, Zoom = Mathf.Clamp(st.focus.zoom, 0.5f, 4f), Isolate = st.focus.isolate };
                b.Caption = b.Say;
                b.Real = st.real >= 0f ? st.real : -1f;
                b.Phase = st.phase; b.State = string.IsNullOrEmpty(st.state) ? null : st.state;
                beats.Add(b); end = Mathf.Max(end, b.End);
            }
            if (beats.Count == 0) { error = "no usable steps"; return null; }
            beats.Sort((x, y) => x.Start != y.Start ? x.Start.CompareTo(y.Start) : x.JsonIndex.CompareTo(y.JsonIndex));
            string name = AnatomyLibrary.Ascii(string.IsNullOrEmpty(d.name) ? d.id ?? "DEMO" : d.name, 40).ToUpperInvariant();
            return new Scenario
            {
                Id = d.id, Name = name.Substring(0, Math.Min(name.Length, d.category == "treatments" ? 20 : 12)), Icon = string.IsNullOrEmpty(d.icon) ? "cube" : d.icon,
                Title = AnatomyLibrary.Ascii(d.title ?? name, 80), Note = AnatomyLibrary.Ascii(d.note ?? "", 240),
                Period = Mathf.Max(d.period, end + 0.3f), Context = d.context, Beats = beats.ToArray(),
                Dim = Mathf.Clamp01(d.dim), Origin = origin, Category = d.category == "treatments" ? "treatments" : d.category == "hormones" ? "hormones" : d.category == "condition" ? "condition" : d.category == "senses" ? "senses" : d.category == "sensors" ? "sensors" : d.category == "implants" ? "implants" : d.category == "imaging" ? "imaging" : d.category == "surgery" ? "surgery" /* SURGERY */ : "normal", VoiceBase = string.IsNullOrEmpty(d.voice) ? null : d.voice, Zoom3 = d.zoom3,
                Instrument = string.IsNullOrEmpty(d.instrument) ? null : d.instrument, EndPhase = d.endPhase, Group = d.group,
            };
        }

        static Side ResolveSide(string side, string origin)
        {
            switch (side)
            {
                case "left": return Side.Left;
                case "right": return Side.Right;
                case "ipsilateral": return origin == "left" ? Side.Left : origin == "right" ? Side.Right : Side.Any;
                case "contralateral": return origin == "left" ? Side.Right : origin == "right" ? Side.Left : Side.Any;
            }
            return Side.Any;
        }

        /// <summary>
        /// The stimulus "from" of step k: a body direction word or [dx, dy, dz]. JsonUtility cannot
        /// read a field that is either a string or an array, so this finds it in the raw text.
        /// </summary>
        static Vector3 StimulusFrom(string json, int k)
        {
            int at = -1;
            for (int i = 0; i <= k; i++) { at = json.IndexOf("\"stimulus\"", at + 1, StringComparison.Ordinal); if (at < 0) return Vector3.forward; }
            int close = json.IndexOf('}', at);
            int f = json.IndexOf("\"from\"", at, StringComparison.Ordinal);
            if (f < 0 || f > close) return Vector3.forward;
            string rest = json.Substring(f + 6, Math.Min(80, json.Length - f - 6));
            if (rest.Contains("back")) return Vector3.back; if (rest.Contains("\"left")) return Vector3.left;
            if (rest.Contains("\"right")) return Vector3.right; if (rest.Contains("above")) return Vector3.up;
            if (rest.Contains("below")) return Vector3.down; if (rest.Contains("front")) return Vector3.forward;
            int lb = rest.IndexOf('['), rb = rest.IndexOf(']');
            if (lb >= 0 && rb > lb)
            {
                var parts = rest.Substring(lb + 1, rb - lb - 1).Split(',');
                if (parts.Length == 3 && float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x) &&
                    float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y) &&
                    float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z))
                    return new Vector3(x, y, z);
            }
            return Vector3.forward;
        }

        /// <summary>
        /// The same scenario with its timeline stretched so every spoken sentence finishes
        /// before the next narrated step starts. Time is warped piecewise-linearly between
        /// narrated step starts, so steps that run alongside keep their relative timing and
        /// every highlight still begins exactly as its sentence begins. Sentence lengths are the
        /// 1x clip lengths (durations.json); a step with no clip is given a reading time from its
        /// word count (about 2.6 words a second), so captions-only sequences (an AI answer on a
        /// device with no voice) still read at a sensible pace. The speed control scales the
        /// warped timeline as a whole, and the clips for each speed are stretched by exactly that
        /// factor, so the warp is the same at every speed.
        /// </summary>
        public static Scenario Narrated(Scenario s)
        {
            var anchors = new List<float>(); var lengths = new List<float>();
            foreach (var b in s.Beats)
            {
                if (string.IsNullOrEmpty(b.Say)) continue;
                float len = b.VoiceLength > 0f ? b.VoiceLength : ReadingTime(b.Say);
                anchors.Add(b.Start); lengths.Add(len);
            }
            if (anchors.Count == 0) return s;
            var src = new List<float> { 0f }; var dst = new List<float> { 0f };
            float last = 0f, lastW = 0f;
            for (int i = 0; i < anchors.Count; i++)
            {
                float a = anchors[i];
                if (a > last) { lastW += a - last; last = a; src.Add(a); dst.Add(lastW); }
                float next = i + 1 < anchors.Count ? anchors[i + 1] : s.Period;
                float span = Mathf.Max(next - a, 0f), need = lengths[i] + 0.35f;
                if (span >= need || next <= a) continue;
                src.Add(next); dst.Add(lastW + need); last = next; lastW += need;
            }
            float Map(float t)
            {
                for (int k = 1; k < src.Count; k++)
                    if (t <= src[k])
                    {
                        float u = (src[k] - src[k - 1]) > 1e-4f ? (t - src[k - 1]) / (src[k] - src[k - 1]) : 1f;
                        return Mathf.Lerp(dst[k - 1], dst[k], u);
                    }
                return dst[dst.Count - 1] + (t - src[src.Count - 1]);
            }
            var beats = new Beat[s.Beats.Length];
            for (int k = 0; k < beats.Length; k++)
            {
                var b = s.Beats[k].Clone();
                float len = string.IsNullOrEmpty(b.Say) ? 0f : b.VoiceLength > 0f ? b.VoiceLength : ReadingTime(b.Say);
                b.Start = Map(s.Beats[k].Start);
                b.End = Mathf.Max(Map(s.Beats[k].End), b.Start + len);
                beats[k] = b;
            }
            float period = Map(s.Period);
            foreach (var b in beats) period = Mathf.Max(period, b.End + 0.4f);
            var r = (Scenario)s.MemberwiseCloneScenario();
            r.Period = period; r.Beats = beats;
            return r;
        }

        public static float ReadingTime(string say) => string.IsNullOrEmpty(say) ? 0f : say.Split(' ').Length / 2.6f + 0.3f;

        static Beat Pulse(Beat b, Flow f) { b.Pulse = true; b.Direction = f; return b; }
        static Beat Squeeze(Beat b, float s) { b.Squeeze = s; return b; }
        static Beat Shift(Beat b, Vector3 s) { b.Shift = s; return b; }

        // ---- runtime ----------------------------------------------------------------------
        //
        // The player: a clock that runs from 0 to the sequence's end and STOPS there (looping is
        // a toggle, off by default), can be paused and sought, and is scaled by the speed control.
        // Each structure the sequence shows gets one column of parameter rows in a float texture
        // (layout in CubeSection.shader); a row is written only when the step that owns the
        // structure changes, so the per-frame CPU cost is a handful of comparisons and a clock.

        public const int Rows = 10;
        public Texture2D Texture { get; private set; }
        public Scenario Current { get; private set; }
        public string Caption { get; private set; } = "";
        /// <summary>Every structure id the running sequence shows.</summary>
        public readonly HashSet<int> Ids = new HashSet<int>();
        public readonly List<string> Missing = new List<string>();
        public bool Loop;
        public bool Ended { get; private set; }

        int m_Width;
        Color[] m_Pixels;
        float m_Clock;
        bool m_Dirty, m_First;
        List<int>[] m_BeatIds;
        Vector3[] m_BeatCentre;
        Vector3[][] m_BandO, m_BandD;   // per beat, per id: where the signal enters and its axis / length
        Vector4[] m_Region;             // per beat: highlight centre (body space) and radius (w <= 0: whole structure)
        float[] m_Falloff;
        int[] m_Owner;                  // per id: the beat that owns it now (-1: rest)
        readonly List<int> m_Live = new List<int>();
        long m_LiveKey = -1;
        readonly List<int> m_Narrated = new List<int>();   // beat indices with a sentence, by start
        // Per id (dense up to m_Width): body-space bounds from the chunk scan, the system, the side.
        Vector3[] m_Min, m_Max, m_Centroid;
        byte[] m_System, m_Side;
        IReadOnlyDictionary<int, string> m_Names;

        public void Bind(int width, Vector3[] min, Vector3[] max, Vector3[] centroid, byte[] system, IReadOnlyDictionary<int, string> names)
        {
            m_Width = width; m_Min = min; m_Max = max; m_Centroid = centroid; m_System = system; m_Names = names;
            Texture = new Texture2D(width, Rows, TextureFormat.RGBAFloat, false, true)
                { name = "Cube story", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            m_Pixels = new Color[width * Rows];
            m_Owner = new int[width];
            m_Side = new byte[width];
            for (int id = 0; id < width; id++) m_Side[id] = SideOf(id);
            Clear();
            Texture.SetPixels(m_Pixels); Texture.Apply(false, false);
        }

        /// <summary>
        /// left / right / midline from the atlas name, the same rules as build_catalog.py: .r / .l
        /// (and the muscle attachment suffixes .or .e2l ..., checked against the centroid), a
        /// Left / Right word, or an unsuffixed name whose mirror ".l" / ".r" exists.
        /// </summary>
        byte SideOf(int id)
        {
            if (m_Names == null || !m_Names.TryGetValue(id, out var n) || m_Centroid[id] == Vector3.zero) return 0;
            float cx = m_Centroid[id].x;
            if (n == "Cochlear nerve") return 2;
            string l = n.ToLowerInvariant();
            var m = System.Text.RegularExpressions.Regex.Match(l, @"\.([oe]\d*)?([rl])$");
            if (m.Success)
            {
                bool right = m.Groups[2].Value == "r";
                if (m.Groups[1].Success && m.Groups[1].Length > 0 && Mathf.Abs(cx) > 0.01f && (cx > 0f) != right) right = cx > 0f;
                return (byte)(right ? 2 : 1);
            }
            if (System.Text.RegularExpressions.Regex.IsMatch(l, @"\bright\b")) return 2;
            if (System.Text.RegularExpressions.Regex.IsMatch(l, @"\bleft\b")) return 1;
            if (Mathf.Abs(cx) > 0.01f && s_NameSet != null)
            {
                if (cx > 0f && s_NameSet.Contains(n + ".l")) return 2;
                if (cx < 0f && s_NameSet.Contains(n + ".r")) return 1;
            }
            return 0;
        }
        static HashSet<string> s_NameSet;
        public static void SetNameSet(IEnumerable<string> names) => s_NameSet = new HashSet<string>(names);

        /// <summary>The system file a structure is in (0 skeletal .. 7 visceral), 255 unknown.</summary>
        public byte SystemOfId(int id) => m_System != null && id > 0 && id < m_System.Length ? m_System[id] : (byte)255;
        public int IdWidth => m_Width;
        public byte SideOfId(int id) => m_Side != null && id > 0 && id < m_Width ? m_Side[id] : (byte)0;

        void Clear()
        {
            for (int i = 0; i < m_Width; i++)
            {
                for (int r = 0; r < Rows; r++) m_Pixels[r * m_Width + i] = new Color(0, 0, 0, 0);
                m_Pixels[i] = new Color(0, 0, 0, -1f);                               // R0: hidden
                m_Pixels[7 * m_Width + i] = new Color(m_Side != null ? m_Side[i] : 0, 0, 0, 0);   // R7: side
                if (m_Owner != null) m_Owner[i] = -1;
            }
        }

        // "~part": name contains part. Otherwise the exact name, which also matches its .r / .l
        // halves, so a script names a paired structure once and the step's side picks the half.
        static bool Matches(string name, string pattern) =>
            pattern.StartsWith("~") ? name.IndexOf(pattern.Substring(1), StringComparison.OrdinalIgnoreCase) >= 0
                                    : string.Equals(name, pattern, StringComparison.OrdinalIgnoreCase) ||
                                      (name.Length == pattern.Length + 2 && name[name.Length - 2] == '.' && (name[name.Length - 1] == 'r' || name[name.Length - 1] == 'l') &&
                                       name.StartsWith(pattern, StringComparison.OrdinalIgnoreCase));

        bool SideOk(int id, Side side) => side == Side.Any || m_Side[id] == 0 || (side == Side.Left ? m_Side[id] == 1 : m_Side[id] == 2);

        List<int> Resolve(IReadOnlyDictionary<int, string> names, string[] patterns, Side side = Side.Any, bool record = true)
        {
            var ids = new List<int>();
            if (patterns == null) return ids;
            foreach (var p in patterns)
            {
                int before = ids.Count;
                foreach (var kv in names)
                    if (kv.Key < m_Width && m_Centroid[kv.Key] != Vector3.zero && Matches(kv.Value, p) && SideOk(kv.Key, side) && !ids.Contains(kv.Key)) ids.Add(kv.Key);
                if (ids.Count == before && record) Missing.Add(p);
            }
            return ids;
        }

        /// <summary>First structure id a single pattern resolves to (stimulus targets, lens focus).</summary>
        public int ResolveOne(string pattern, Side side)
        {
            if (string.IsNullOrEmpty(pattern) || m_Names == null) return 0;
            var r = Resolve(m_Names, new[] { pattern }, side, false);
            return r.Count > 0 ? r[0] : 0;
        }

        /// <summary>Region centres: filled by the section, which can scan the structure's vertices.</summary>
        public Func<int, int, float, Vector3> RegionPoint;   // (id, axis, t) -> a point ON the mesh
        public Func<Vector3> EyeInBody;                       // the viewer, in body space (auto-ghosting)
        bool[] m_Ghost;
        Vector3[] m_Pivot;   // hinge steps: the joint centre, body space
        public int LiveVersion { get; private set; }
        public bool GhostLive { get; private set; }

        /// <summary>
        /// Auto-ghost: a step's structures are drawn through what covers them when another shown
        /// structure's bounds cross the line from the viewer to them (the heart behind the lungs).
        /// Decided when the step starts, so it follows where the viewer is standing.
        /// </summary>
        bool Occluded(int b)
        {
            if (EyeInBody == null || m_BeatIds[b].Count == 0) return false;
            Vector3 eye = EyeInBody(), c = m_BeatCentre[b], d = c - eye;
            float len = d.magnitude; if (len < 1e-3f) return false; d /= len;
            var mine = new HashSet<int>(m_BeatIds[b]);
            foreach (int id in Ids)
            {
                if (mine.Contains(id)) continue;
                var bb = new Bounds((m_Min[id] + m_Max[id]) * 0.5f, m_Max[id] - m_Min[id]);
                if (bb.Contains(c)) continue;   // a container (the skull around the brain) is context, not a cover
                if (bb.IntersectRay(new Ray(eye, d), out float t) && t < len * 0.97f && bb.size.magnitude > 0.02f) return true;
            }
            return false;
        }

        public void Begin(Scenario s, IReadOnlyDictionary<int, string> names)
        {
            Current = s; m_Clock = 0f; Ended = false; m_First = true; m_Dirty = true; m_LiveKey = -1;
            Ids.Clear(); Missing.Clear(); Clear(); Started.Clear(); m_Narrated.Clear(); m_Live.Clear();
            int n = s.Beats.Length;
            m_BeatIds = new List<int>[n]; m_BeatCentre = new Vector3[n];
            m_BandO = new Vector3[n][]; m_BandD = new Vector3[n][];
            m_Region = new Vector4[n]; m_Falloff = new float[n]; m_Ghost = new bool[n]; m_Pivot = new Vector3[n];
            foreach (int id in Resolve(names, s.Context)) Show(id);
            for (int b = 0; b < n; b++)
            {
                m_BeatIds[b] = Resolve(names, s.Beats[b].Match, s.Beats[b].Side);
                Vector3 c = Vector3.zero;
                foreach (int id in m_BeatIds[b]) { Show(id); c += m_Centroid[id]; }
                m_BeatCentre[b] = m_BeatIds[b].Count > 0 ? c / m_BeatIds[b].Count : Vector3.zero;
                if (!string.IsNullOrEmpty(s.Beats[b].Say)) m_Narrated.Add(b);
                if (s.Beats[b].Effect == Effect.Hinge)
                {
                    int pid = ResolveOne(s.Beats[b].HingePivot, s.Beats[b].Side);
                    m_Pivot[b] = pid > 0 ? m_Centroid[pid] : m_BeatCentre[b];
                    if (pid == 0) Missing.Add(s.Beats[b].HingePivot + " (hinge pivot)");
                }
                var rg = s.Beats[b].Region;
                if (rg != null && m_BeatIds[b].Count > 0)
                {
                    Vector3 p = rg.HasPoint ? rg.Point
                              : RegionPoint != null ? RegionPoint(m_BeatIds[b][0], rg.Axis, rg.T) : m_Centroid[m_BeatIds[b][0]];
                    m_Region[b] = new Vector4(p.x, p.y, p.z, Mathf.Max(rg.Radius, 0.003f));
                    m_Falloff[b] = Mathf.Max(rg.Falloff, 0.001f);
                }
            }
            ConfigureLessonMotion(s);
            m_Narrated.Sort((x, y) => s.Beats[x].Start.CompareTo(s.Beats[y].Start));
            for (int b = 0; b < n; b++)
            {
                Vector3 from = b > 0 ? m_BeatCentre[b - 1] : new Vector3(0f, 1.1f, 0f);
                var ids = m_BeatIds[b];
                m_BandO[b] = new Vector3[ids.Count]; m_BandD[b] = new Vector3[ids.Count];
                var beat = s.Beats[b];
                int refId = beat.FlowRef != null ? ResolveOne(beat.FlowRef, Side.Any) : 0;
                if (beat.FlowRef != null && refId <= 0) Missing.Add(beat.FlowRef + " (flow)");
                // A side-free reference ("to:Renal pelvis") is taken on each structure's own side, so the left calyces flow
                // into the left pelvis, not across the body into the right one.
                int refL = refId > 0 ? ResolveOne(beat.FlowRef, Side.Left) : 0, refR = refId > 0 ? ResolveOne(beat.FlowRef, Side.Right) : 0;
                for (int j = 0; j < ids.Count; j++)
                {
                    byte sj = SideOfId(ids[j]);
                    int refJ = sj == 1 && refL > 0 ? refL : sj == 2 && refR > 0 ? refR : refId;
                    if (beat.Direction == Flow.Chain || (refJ > 0 && ids[j] != refJ))
                    {
                        // Chain: the first structure starts at its end away from the second, the others at the end nearest the one
                        // before. From: the end nearest the reference. To: the end farthest from it.
                        Vector3 p = beat.Direction == Flow.Chain ? (j > 0 ? m_Centroid[ids[j - 1]] : ids.Count > 1 ? m_Centroid[ids[1]] : from) : m_Centroid[refJ];
                        bool farEnd = beat.Direction == Flow.To || (beat.Direction == Flow.Chain && j == 0 && ids.Count > 1);
                        BandFrom(ids[j], p, farEnd, out m_BandO[b][j], out m_BandD[b][j]);
                    }
                    else Band(ids[j], beat, from, b == 0, out m_BandO[b][j], out m_BandD[b][j]);
                }
            }
            Upload();
            if (Missing.Count > 0) Debug.LogWarning("[CubeStory] " + s.Name + ": no structure named " + string.Join(", ", Missing));
            Debug.Log($"[CubeStory] {s.Name}: {Ids.Count} structures, {m_Narrated.Count} narrated steps");
        }

        public void End() { Current = null; Ids.Clear(); m_Live.Clear(); Caption = ""; Clear(); Upload(); }

        // The one-cycle lessons have a single mechanical timeline independent of which
        // structure currently owns the spoken highlight. JsonIndex follows the source
        // step through Narrated() and its time remapping. No frame integration on seek.
        enum Lesson { None, Heart, Breath, Guided, Reflex }
        Lesson m_Lesson;
        readonly float[] m_CueTime = new float[15];
        readonly Dictionary<int, int> m_MotionRole = new Dictionary<int, int>();
        float m_Apex, m_Base;
        Vector3 m_Ventricles;

        void ConfigureLessonMotion(Scenario s)
        {
            m_Lesson = Lesson.None;
            m_MotionRole.Clear();
            if(s.Id=="knee-reflex")
            {
                // Both bones must move as one segment. Use the actual retimed leg
                // cue, even when playback speed or the narration length changes.
                for (int b=0;b<s.Beats.Length;++b)
                    if(m_BeatIds[b].Contains(154) && m_BeatIds[b].Contains(155))
                    {
                        m_Lesson=Lesson.Reflex;
                        m_CueTime[0]=s.Beats[b].Start;
                        m_CueTime[1]=s.Beats[b].End;
                        foreach(int id in m_BeatIds[b]) if(id==154 || id==155)m_MotionRole[id]=14;
                        break;
                    }
                return;
            }
            if ((s.Category == "hormones" || s.Category == "treatments") && (s.Beats.Length == 5 || (s.Beats.Length>5 && s.Beats[5].Circulation)))
            {
                m_Lesson = Lesson.Guided;
                for (int i=0; i<5; ++i) m_CueTime[i] = s.Beats[i].Start;
                m_CueTime[5] = s.Period;
                // The roles are assigned to atlas identities, never a screen object.
                // Keep the bronchial response after the narration moves into the lung.
                void Role(int step,int role)
                {
                    foreach (int id in m_BeatIds[step]) m_MotionRole[id] = role;
                }
                switch (s.Id)
                {
                    case "care-asthma": Role(0,7); Role(4,8); break;
                    case "care-cold": Role(0,9); break;
                    case "care-anxiety": Role(1,10); break;
                    case "care-knee": Role(1,11); Role(3,14); break;
                    case "care-diabetes": Role(1,11); break;
                    case "care-pressure": Role(1,12); break;
                    case "hormone-adrenaline": Role(2,13); break;
                    case "hormone-epo": Role(3,8); break;
                }
                return;
            }
            if (s.Id != "heartbeat" && s.Id != "breathing") return;
            int count = s.Id == "heartbeat" ? 15 : 14;
            if (s.Beats.Length != count) return;
            for (int i = 0; i < count; i++)
            {
                if (s.Beats[i].JsonIndex != i || (i > 0 && s.Beats[i].Start <= s.Beats[i-1].Start)) return;
                m_CueTime[i] = s.Beats[i].Start;
            }
            if (s.Id == "heartbeat")
            {
                if (s.Beats[2].Effect != Effect.Beat || s.Beats[7].Effect != Effect.Beat ||
                    s.Beats[14].Effect != Effect.Inflate) return;
                m_Lesson = Lesson.Heart;
                foreach (int id in m_BeatIds[2]) m_MotionRole[id] = 1;
                // Both ventricular meshes share a septum. Keep the papillary muscles
                // with them instead of shrinking each one about its individual centre.
                foreach (int id in m_BeatIds[7]) m_MotionRole[id] = 2;
                m_Ventricles = m_BeatCentre[7];
                foreach (int id in m_BeatIds[14]) if (!m_MotionRole.ContainsKey(id)) m_MotionRole[id] = 3;
            }
            else
            {
                if (s.Beats[3].Effect != Effect.Contract || s.Beats[6].Effect != Effect.Inflate || m_BeatIds[6].Count == 0) return;
                m_Lesson = Lesson.Breath;
                m_Apex = float.MinValue; m_Base = float.MaxValue;
                foreach (int id in m_BeatIds[6])
                {
                    m_MotionRole[id] = 4;
                    m_Apex = Mathf.Max(m_Apex, m_Max[id].y);
                    m_Base = Mathf.Min(m_Base, m_Min[id].y);
                }
                foreach (int id in m_BeatIds[3]) m_MotionRole[id] = 5;
                foreach (int id in m_BeatIds[5]) m_MotionRole[id] = 6;
            }
        }

        public Vector4 LessonMotion(float t)
        {
            float Ease(int a, int b) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(m_CueTime[a], m_CueTime[b], t));
            if(m_Lesson==Lesson.Reflex)
            {
                float u=Mathf.InverseLerp(m_CueTime[0],m_CueTime[1],t);
                float flex=Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,m_CueTime[0]*.1f,t));
                // Flex slightly before the tap. Extend to neutral, then settle.
                flex*=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.27f,u));
                float recoil=Mathf.Sin(Mathf.PI*Mathf.InverseLerp(.27f,1f,u));
                return new Vector4(flex+.32f*recoil*recoil,0,0,1);
            }
            if (m_Lesson == Lesson.Guided)
            {
                if (Current.Id == "care-knee")
                {
                    float bend = Mathf.Sin(Mathf.PI * Mathf.InverseLerp(m_CueTime[3],m_CueTime[4],t));
                    return new Vector4(bend*bend,Ease(1,2)*(1-Ease(2,3)),0,2);
                }
                float breathing = .5f - .5f * Mathf.Cos(t * 1.48f);
                float relax = Ease(2,3);
                float exertion = Ease(1,2) * (1f - Ease(3,4));
                // A faster rhythm begins during the adrenaline response. The
                // integrated phase avoids a jump at the change in frequency.
                float beat = t * 1.12f + (Current.Id == "hormone-adrenaline" ?
                    .48f * Mathf.Clamp(t - m_CueTime[2], 0, m_CueTime[4]-m_CueTime[2]) : 0);
                return new Vector4(relax,exertion,breathing,2 + Mathf.Repeat(beat,1));
            }
            if (m_Lesson == Lesson.Heart)
            {
                // No change in chamber size during closed-valve pressure rise or relaxation.
                float atria = Ease(2, 3) * (1f - Ease(3, 5));
                float filling = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(m_CueTime[14], Current.Beats[14].End, t));
                float vent = Ease(8, 12) * (1f - filling);
                return new Vector4(atria, vent, 0, 1);
            }
            if (m_Lesson == Lesson.Breath)
            {
                float inhale = (0.25f * Ease(3, 6) + 0.75f * Ease(6, 10)) * (1f - Ease(11, 13));
                return new Vector4(0, 0, inhale, 1);
            }
            return Vector4.zero;
        }

        void Upload()
        {
            // R7.zw are reserved for coordinated motion. Apply after Assign, including
            // resting and ghosted structures, so the pose survives a change of speaker cue.
            if (Current != null)
                foreach (var pair in m_MotionRole)
                {
                    int id = pair.Key;
                    m_Pixels[7 * m_Width + id].b = pair.Value;
                    if (pair.Value == 4)
                    {
                        m_Pixels[7 * m_Width + id].a = m_Apex;
                        m_Pixels[9 * m_Width + id].b = m_Base;
                    }
                    if (pair.Value == 14)
                    {
                        var pivot=ImplantLandmarks.TibiaPlateau;
                        m_Pixels[4*m_Width+id]=new Color(pivot.x,pivot.y,pivot.z,m_Pixels[4*m_Width+id].a);
                    }
                    if (pair.Value == 2)
                    {
                        int k = m_Width + id;
                        m_Pixels[k] = new Color(m_Ventricles.x, m_Ventricles.y, m_Ventricles.z, m_Pixels[k].a);
                    }
                }
            Texture.SetPixels(m_Pixels); Texture.Apply(false, false);
        }

        void Show(int id)
        {
            Ids.Add(id);
            var c = m_Centroid[id];
            m_Pixels[id] = new Color(0, 0, 0, 0f);
            m_Pixels[m_Width + id] = new Color(c.x, c.y, c.z, 0f);
        }

        /// <summary>A structure's band starting at its end nearest p (or, farEnd, the end farthest from p).</summary>
        void BandFrom(int id, Vector3 p, bool farEnd, out Vector3 origin, out Vector3 dirOverLen)
        {
            Vector3 size = m_Max[id] - m_Min[id];
            int axis = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            Vector3 dir = Vector3.zero; dir[axis] = 1f;
            float len = Mathf.Max(size[axis], 0.01f);
            Vector3 lo = m_Centroid[id] - dir * (m_Centroid[id][axis] - m_Min[id][axis]);
            Vector3 hi = lo + dir * len;
            bool startHigh = (hi - p).sqrMagnitude < (lo - p).sqrMagnitude;
            if (farEnd) startHigh = !startHigh;
            origin = startHigh ? hi : lo;
            dirOverLen = (startHigh ? -dir : dir) / len;
        }

        void Band(int id, Beat beat, Vector3 from, bool first, out Vector3 origin, out Vector3 dirOverLen)
        {
            Vector3 size = m_Max[id] - m_Min[id];
            int axis = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            Vector3 dir = Vector3.zero; dir[axis] = 1f;
            float len = Mathf.Max(size[axis], 0.01f);
            Vector3 lo = m_Centroid[id] - dir * (m_Centroid[id][axis] - m_Min[id][axis]);
            Vector3 hi = lo + dir * len;
            bool startHigh;
            if (beat.Direction == Flow.Up) startHigh = axis == 1 ? false : (hi - from).sqrMagnitude < (lo - from).sqrMagnitude;
            else if (beat.Direction == Flow.Down) startHigh = axis == 1 ? true : (hi - from).sqrMagnitude < (lo - from).sqrMagnitude;
            // The first step starts at the end farthest from the trunk (a fingertip).
            else startHigh = first ? (hi - from).sqrMagnitude > (lo - from).sqrMagnitude
                                   : (hi - from).sqrMagnitude < (lo - from).sqrMagnitude;
            origin = startHigh ? hi : lo;
            dirOverLen = (startHigh ? -dir : dir) / len;
        }

        /// <summary>The group style a structure gets when its step says "auto".</summary>
        Effect GroupEffect(int id)
        {
            string n = m_Names != null && m_Names.TryGetValue(id, out var nm) ? nm.ToLowerInvariant() : "";
            int sys = m_System != null ? m_System[id] : 255;
            bool Has(params string[] k) { foreach (var x in k) if (n.Contains(x)) return true; return false; }
            switch (sys)
            {
                case 0: case 2: return Effect.Load;
                case 1: case 3: return Effect.Contract;
                case 4: return Has("atrium", "ventricle", "auricle", "myocard", "heart") ? Effect.Beat : Effect.Flow;
                case 5: return Effect.Drift;
                case 6:
                    if (Has("ventricle", "aqueduct", "cistern", "canal")) return Effect.Drift;
                    if (Has("gyrus", "lobule", "nucleus", "nuclei", "thalamus", "cortex", "cuneus", "insula", "colliculus", "geniculate",
                            "cerebell", "pons", "medulla", "midbrain", "olive", "putamen", "caudate", "amygdala", "hippocamp", "retina", "cochlea", "precuneus", "sulcus"))
                        return Effect.Spark;
                    return Effect.Spikes;
                case 7: return Has("lung", "lobe of") ? Effect.Inflate : Effect.Glow;
            }
            return Effect.Glow;
        }

        /// <summary>Write the rows of one id for the beat that owns it now (-1: back to rest).</summary>
        void Assign(int id, int b, int j)
        {
            m_Owner[id] = b;
            int W = m_Width;
            if (b < 0)
            {
                var c0 = m_Centroid[id];
                m_Pixels[id] = new Color(0, 0, 0, 0f);
                m_Pixels[W + id] = new Color(c0.x, c0.y, c0.z, 0f);
                for (int r = 2; r < Rows; r++) if (r != 7) m_Pixels[r * W + id] = new Color(0, 0, 0, 0);
                m_Pixels[7 * W + id] = new Color(m_Side[id], 0, 0, 0);
                return;
            }
            var beat = Current.Beats[b];
            Effect e = beat.Effect == Effect.Auto ? GroupEffect(id) : beat.Effect;
            var def = EffectDefaults[(int)e];
            float rate = beat.Rate >= 0f ? beat.Rate : def.x, speed = beat.Speed > 0f ? beat.Speed : def.y;
            // Encode the authoring phase in the existing effect row. The same
            // data is read by the body, normal magnifier and close-up pass.
            if (e == Effect.Endocrine && Current.Category == "hormones")
                rate = beat.SignalRole;
            float amp = beat.Amp > -1f ? beat.Amp : def.z, width = beat.Width > 0f ? beat.Width : def.w;
            var c = m_Centroid[id]; var o = m_BandO[b][j]; var d = m_BandD[b][j];
            float len = 1f / Mathf.Max(d.magnitude, 1e-4f);
            m_Pixels[id] = new Color(beat.Color.r, beat.Color.g, beat.Color.b, 1f);
            m_Pixels[W + id] = new Color(c.x, c.y, c.z, e == Effect.Hinge ? beat.HingeAngle : amp);
            m_Pixels[2 * W + id] = new Color(o.x, o.y, o.z, beat.Start);
            m_Pixels[3 * W + id] = new Color(d.x, d.y, d.z, beat.End);
            m_Pixels[4 * W + id] = e == Effect.Hinge ? new Color(m_Pivot[b].x, m_Pivot[b].y, m_Pivot[b].z, beat.Tail)
                                                     : new Color(beat.Shift.x, beat.Shift.y, beat.Shift.z, beat.Tail);
            m_Pixels[5 * W + id] = new Color((int)e, rate, speed, width);
            m_Pixels[6 * W + id] = e == Effect.Hinge ? new Color(beat.HingeAxis.x, beat.HingeAxis.y, beat.HingeAxis.z, len)
                                                     : new Color(beat.Color2.r, beat.Color2.g, beat.Color2.b, len);
            m_Pixels[7 * W + id] = new Color(m_Side[id], e == Effect.Xray || m_Ghost[b] ? 1f : 0f, 0, 0);
            var rg = m_Region[b];
            m_Pixels[8 * W + id] = rg.w > 0f ? new Color(rg.x, rg.y, rg.z, rg.w) : new Color(0, 0, 0, 0);
            m_Pixels[9 * W + id] = new Color(m_Falloff[b], 0, 0, 0);
        }

        /// <summary>Re-own every shown id when the set of live steps changes. Later-starting steps win.</summary>
        readonly Dictionary<int, (int b, int j)> m_WantedBeats = new Dictionary<int, (int, int)>();
        readonly Dictionary<int, (float level, Color c)> m_ContextColours = new Dictionary<int, (float, Color)>();

        // A spoken step can begin at the source and end at a distant target.
        // Leave the selected anatomy at the source until the actual handoff.
        public int SpatialStep(float time)
        {
            int k=StepAt(time);
            if(Current==null || StepCount!=5 || k<0)return k;
            float f=Mathf.InverseLerp(StepStart(k),StepStart(k+1),time);
            float line=EndocrineClock.Read(Current.Id,k,f,out _);
            if(Current.Id=="hormone-insulin" && k==2 && line<17f)return 1;
            if(Current.Id=="hormone-vasopressin" && k==4 && line<30f)return 3;
            return k;
        }

        void Refresh()
        {
            var s = Current; float t = m_Clock;
            m_Live.Clear(); long key = 17;
            int spatial=SpatialStep(t);
            bool beforeTransfer=spatial>=0 && spatial!=StepAt(t);
            for (int b = 0; b < s.Beats.Length; b++)
            {
                var bt = s.Beats[b];
                bool visible=beforeTransfer && !bt.Circulation ? b==StepBeatIndex(spatial) : t>=bt.Start && t<=bt.End+bt.Tail;
                if (visible) { m_Live.Add(b); key = key * 31 + b + 1; }
            }
            if (key == m_LiveKey && !m_Dirty) return;
            m_LiveKey = key; m_Dirty = false; LiveVersion++;
            GhostLive = false;
            foreach (int b in m_Live)
            {
                var g = s.Beats[b].Ghost;
                m_Ghost[b] = g == "on" || (g == "auto" && t <= s.Beats[b].End && Occluded(b));
                GhostLive |= m_Ghost[b] || s.Beats[b].Effect == Effect.Xray;
            }
            var want = m_WantedBeats; want.Clear();
            foreach (int b in m_Live)   // sorted by start already (Parse sorts)
                for (int j = 0; j < m_BeatIds[b].Count; j++) want[m_BeatIds[b][j]] = (b, j);
            // Round 10 (owner: "when the next step comes the previous parts fade away. Keep context: show previous and next
            // parts"): the parts of the steps already done stay in a softer version of their own colour (the most recent
            // brightest), and the next step's parts glow faintly before it starts, so you see where it has been and where it goes.
            var ctx = m_ContextColours; ctx.Clear();
            int nextBeat = -1;
            for (int b = 0; b < s.Beats.Length; b++)
            {
                var bt = s.Beats[b];
                if (t < bt.Start) { if (nextBeat < 0 || bt.Start < s.Beats[nextBeat].Start) nextBeat = b; continue; }
                if (t <= bt.End + bt.Tail) continue;   // live
                float age = t - (bt.End + bt.Tail);
                float level = Mathf.Lerp(0.5f, 0.3f, Mathf.Clamp01(age / 6f));
                foreach (int id in m_BeatIds[b]) ctx[id] = (level, bt.Color);   // later steps win, as for ownership
            }
            // Round 11 (owner: "keep the violet/pink glow and add green"): done steps keep their own colour; what comes NEXT glows
            // green, so "coming" reads apart from "done".
            if (nextBeat >= 0) foreach (int id in m_BeatIds[nextBeat]) if (!ctx.ContainsKey(id)) ctx[id] = (0.24f, NextGreen);
            int W = m_Width;
            foreach (int id in Ids)
            {
                if (want.TryGetValue(id, out var bj)) { Assign(id, bj.b, bj.j); continue; }
                if (m_Owner[id] != -1) Assign(id, -1, 0);
                if (ctx.TryGetValue(id, out var cx)) { m_Pixels[id] = new Color(cx.c.r, cx.c.g, cx.c.b, 0f); m_Pixels[9 * W + id] = new Color(0f, cx.level, 0f, 0f); }
                else { m_Pixels[id] = new Color(0, 0, 0, 0f); m_Pixels[9 * W + id] = new Color(0, 0, 0, 0); }
            }
            Upload();
        }

        /// <summary>Body-space centroid of a structure from the chunk scan, or the fallback.</summary>
        public Vector3 CentroidOf(int id, Vector3 fallback) =>
            m_Centroid != null && id > 0 && id < m_Width && m_Centroid[id] != Vector3.zero ? m_Centroid[id] : fallback;

        public Bounds BoundsOf(int id) { var b = new Bounds(m_Centroid[id], Vector3.zero); b.Encapsulate(m_Min[id]); b.Encapsulate(m_Max[id]); return b; }

        /// <summary>Jump to a time (the timeline slider, previous / next, self-test captures).</summary>
        public void Seek(float t)
        {
            if (Current == null) return;
            m_Clock = Mathf.Clamp(t, 0f, Current.Period); Ended = false; m_Dirty = true; Started.Clear();
            Refresh();
        }

        /// <summary>Body-space bounds of everything the running sequence shows.</summary>
        /// <summary>Bounds (body space) of what the live steps light now; empty when none.</summary>
        public Bounds LiveBounds(out bool any)
        {
            var b = new Bounds(); any = false;
            foreach (int k in m_Live)
                foreach (int id in m_BeatIds[k])
                {
                    if (!any) { b = new Bounds(m_Centroid[id], Vector3.zero); any = true; }
                    b.Encapsulate(m_Min[id]); b.Encapsulate(m_Max[id]);
                }
            return b;
        }

        /// <summary>
        /// Round 10 (owner: "when a box is on the eye, focus ONE eye, very large"): what the boxes frame - the parts the steps
        /// RUNNING now light (not those fading out), on one side when both sides are lit (the side the sequence starts on,
        /// else the right). newestOnly: just the latest step's parts (the second box's close-up).
        /// </summary>
        public Bounds FocusBounds(out bool any, bool newestOnly = false)
        {
            var b = new Bounds(); any = false;
            if (Current == null) return b;
            var run = new List<int>();
            // Focus the actual transport step while a blood route is active.
            foreach (int k in m_Live) if (Current.Beats[k].Circulation && m_Clock<=Current.Beats[k].End) run.Add(k);
            if(run.Count==0)
                foreach (int k in m_Live) if (!Current.Beats[k].Circulation && m_Clock <= Current.Beats[k].End) run.Add(k);
            if (run.Count == 0) run.AddRange(m_Live);
            if (newestOnly && run.Count > 1) { int last = run[0]; foreach (int k in run) if (Current.Beats[k].Start >= Current.Beats[last].Start) last = k; run.Clear(); run.Add(last); }
            bool l = false, r = false;
            foreach (int k in run) foreach (int id in m_BeatIds[k]) { byte sd = SideOfId(id); l |= sd == 1; r |= sd == 2; }
            // Round 12 (owner: "why does it take only left or right side of it? ... it appears cropped"): one side is framed only
            // when every lit part is one of a left/right pair (the two eyes); a step with any unpaired part - the basilar artery,
            // the circle of Willis - frames both sides. (Until 0.2.30 any step lit on both sides framed only one of them.)
            bool central = false;
            foreach (int k in run) foreach (int id in m_BeatIds[k]) if (SideOfId(id) == 0) { central = true; break; }
            byte drop = l && r && !central ? (Current.Origin == "left" ? (byte)2 : (byte)1) : (byte)255;
            foreach (int k in run)
                foreach (int id in m_BeatIds[k])
                {
                    if (SideOfId(id) == drop) continue;
                    if (!any) { b = new Bounds(m_Centroid[id], Vector3.zero); any = true; }
                    b.Encapsulate(m_Min[id]); b.Encapsulate(m_Max[id]);
                }
            return b;
        }

        public Bounds ShownBounds()
        {
            var b = new Bounds(); bool any = false;
            foreach (int id in Ids)
            {
                if (!any) { b = new Bounds(m_Centroid[id], Vector3.zero); any = true; }
                b.Encapsulate(m_Min[id]); b.Encapsulate(m_Max[id]);
            }
            return b;
        }

        /// <summary>Names lit by the steps running now ("which part is active"), at most max.</summary>
        public List<string> ActiveNames(int max)
        {
            var names = new List<string>();
            if (Current == null) return names;
            foreach (int b in m_Live)
            {
                var bt = Current.Beats[b];
                if (m_Clock > bt.End) continue;
                foreach (var m in bt.Match)
                {
                    string n = m.StartsWith("~") ? m.Substring(1) : m;
                    if (!names.Contains(n)) names.Add(n);
                    if (names.Count >= max) return names;
                }
            }
            return names;
        }

        /// <summary>Steps live now (running or fading), for callouts, stimuli and the lens.</summary>
        public IReadOnlyList<int> Live => m_Live;
        public IReadOnlyList<int> BeatIds(int b) => m_BeatIds[b];
        public Vector3 BeatCentre(int b) => m_BeatCentre[b];

        // ---- steps (the narrated beats) ----
        public int StepCount => m_Narrated.Count;
        /// <summary>The narrated step the clock is in (-1 before the first).</summary>
        public int StepAt(float t)
        {
            int k = -1;
            for (int i = 0; i < m_Narrated.Count; i++) if (Current.Beats[m_Narrated[i]].Start <= t + 1e-4f) k = i;
            return k;
        }
        public Beat StepBeat(int k) => k >= 0 && k < m_Narrated.Count ? Current.Beats[m_Narrated[k]] : null;
        public int StepBeatIndex(int k) => k >= 0 && k < m_Narrated.Count ? m_Narrated[k] : -1;
        public float StepStart(int k) => k < 0 ? 0f : k >= m_Narrated.Count ? Current.Period : Current.Beats[m_Narrated[k]].Start;

        /// <summary>Beats whose start was crossed by the last Tick.</summary>
        public readonly List<Beat> Started = new List<Beat>();
        public float Clock => m_Clock;

        /// <summary>Advance by dt story seconds (the caller scales by the speed and holds it at 0 when paused).</summary>
        public bool Tick(float dt)
        {
            var s = Current;
            if (s == null) return false;
            float prev = m_Clock;
            Started.Clear();
            if (!Ended)
            {
                m_Clock += dt;
                if (m_Clock >= s.Period)
                {
                    if (Loop) { m_Clock = 0f; prev = -1f; m_Dirty = true; }
                    else { m_Clock = s.Period; Ended = true; }
                }
            }
            float t = m_Clock;
            foreach (var bt in s.Beats)
                if ((bt.Start > prev && bt.Start <= t) || (m_First && bt.Start <= 0f)) Started.Add(bt);
            m_First = false;
            Refresh();
            int k = StepAt(t);
            Caption = k >= 0 ? StepBeat(k).Caption : "";
            if(k>=0 && (s.Id=="hormone-insulin" || s.Id=="hormone-vasopressin"))
            {
                EndocrineClock.Read(s.Id,k,Mathf.InverseLerp(StepStart(k),StepStart(k+1),m_Clock),out string phrase);
                if(phrase!=null)Caption=phrase;
            }
            Shader.SetGlobalFloat("_StoryClock", t);
            return true;
        }
    }
}
