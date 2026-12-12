using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Anatomy.EditorTools
{
    /// <summary>Actual-resource/editor regressions. No physical Quest or biological certification.</summary>
    public static class AnatomyMovementValidation
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const float ArmTolerance = .00035f, LengthTolerance = .00001f;
        const string InspectionKey = "AnatomyXR.Inspection.v1";
        static Task run;
        static string directory;
        static readonly Report report = new Report();
        [Serializable] sealed class CheckRecord { public string name; public bool passed; }
        [Serializable] sealed class Metric { public string name, units; public float value; }
        [Serializable] sealed class Report
        {
            public bool passed, physicalQuestTested, hardwareFpsMeasured, fullOpenSimHillModel;
            public string error, sourceSha256;
            public string[] assumptions = { "Single elbow; shoulder locked at zero", "Active Gaussian force-length; rigid tendon; constant pennation", "No gravity, passive force, force-velocity or tendon compliance", "Display muscle thickness is schematic", "Editor synthetic input is not headset validation" };
            public List<CheckRecord> checks = new List<CheckRecord>();
            public List<Metric> metrics = new List<Metric>();
            public string[] captures = { "movement-elbow-front.png", "movement-elbow-side.png", "movement-glass-panel.png" };
        }
        [Serializable] sealed class Heldout { public string sourceSha256; public HeldoutSample[] samples; }
        [Serializable] sealed class HeldoutSample { public float angle; public float[] lengths, momentArms; }

        public static bool Tick(AnatomyViewer viewer)
        {
            if (viewer == null) return false;
            if (run == null) run = Run(viewer);
            if (!run.IsCompleted) return false;
            if (run.IsFaulted) { Debug.LogException(run.Exception); EditorApplication.Exit(1); }
            return true;
        }
        static void Check(bool value, string name)
        {
            report.checks.Add(new CheckRecord { name = name, passed = value });
            if (!value) throw new InvalidOperationException(name);
        }
        static void Measure(string name, float value, string units) => report.metrics.Add(new Metric { name = name, value = value, units = units });
        static object Get(object owner, string field) => owner.GetType().GetField(field, F).GetValue(owner);
        static void Set(object owner, string field, object value) => owner.GetType().GetField(field, F).SetValue(owner, value);
        static object Call(object owner, string method, params object[] args) => owner.GetType().GetMethod(method, F).Invoke(owner, args);
        static async Task Frames(int count) { for (int i = 0; i < count; i++) await Task.Yield(); }
        static async Task Ready(AnatomyViewer viewer)
        {
            float end = Time.realtimeSinceStartup + 120;
            do
            {
                await Task.Yield();
                if (Time.realtimeSinceStartup > end) throw new TimeoutException("Movement mode readiness");
            } while (viewer.RegionLoading || !viewer.GeometryReady || viewer.DevelopmentGenerating);
            await Frames(5);
        }
        static void ResetElbowFixture(AnatomyViewer viewer)
        {
            viewer.ResetMovement(); viewer.SetMovementMuscleLesson(true);
            viewer.GetComponent<AnatomyWristMenu>()?.ShowSources();
        }
        static async Task Motion(AnatomyViewer viewer, float start, bool flexion)
        {
            float end = Time.realtimeSinceStartup + 10;
            while (flexion ? viewer.MovementDynamics.AngleRad < start + .02f : viewer.MovementDynamics.AngleRad > start - .02f)
            {
                if (Time.realtimeSinceStartup > end) throw new TimeoutException("Viewer preset did not drive elbow motion");
                await Task.Yield();
            }
        }
        static AnatomyElbowDynamics Solver(MovementPathData data)
        {
            var definitions = new AnatomyElbowDynamics.MuscleDefinition[6];
            for (int i = 0; i < 6; i++)
            {
                int index = i; var m = data.muscles[i];
                definitions[i] = new AnatomyElbowDynamics.MuscleDefinition(m.name, m.maxForce, m.optimalFiberLength,
                    m.tendonSlackLength, m.pennation, m.flexor, q => data.Length(index, q));
            }
            return new AnatomyElbowDynamics(definitions, data.inertia, 0, data.maxAngle, damping: 1.5f);
        }
        static void Steps(AnatomyElbowDynamics solver, int count, float seconds = .01f)
        { for (int i = 0; i < count; i++) solver.Step(seconds); }
        static bool Finite(AnatomyElbowDynamics solver)
        {
            if (!float.IsFinite(solver.AngleRad) || !float.IsFinite(solver.VelocityRad) || !float.IsFinite(solver.NetTorque)) return false;
            for (int i = 0; i < 6; i++)
                if (!float.IsFinite(solver.Force[i]) || !float.IsFinite(solver.Activation[i]) || !float.IsFinite(solver.Length[i]) || !float.IsFinite(solver.MomentArm[i])) return false;
            return true;
        }
        static bool Rejected(Action action)
        { try { action(); return false; } catch (ArgumentException) { return true; } }
        static void Balance(MovementPathData data, AnatomyElbowDynamics solver)
        {
            double flex = 0, ext = 0;
            for (int i = 0; i < 6; i++)
            {
                var m = data.muscles[i]; double c = Math.Cos(m.pennation);
                double fiber = (solver.Length[i] - m.tendonSlackLength) / (c * m.optimalFiberLength);
                double strength = m.maxForce * Math.Exp(-Math.Pow((fiber - 1) / .45, 2)) * c * solver.MomentArm[i];
                if (m.flexor) flex += strength; else ext -= strength;
            }
            Check(flex > 0 && ext > 0, "Both actual source groups have opposing torque capacity");
            double common = Math.Min(flex, ext) * .12;
            solver.SetGroupExcitation((float)(common / flex), (float)(common / ext));
        }
        static void Dynamics(MovementPathData data)
        {
            var solver = Solver(data); float start = solver.AngleRad;
            Steps(solver, 50, .016f);
            Check(solver.AngleRad == start && solver.VelocityRad == 0 && solver.NetMuscleTorque == 0, "Actual source model: zero input produces no motion");
            solver.SetGroupExcitation(.12f, 0); Steps(solver, 30);
            Check(solver.AngleRad > start + .02f && solver.VelocityRad > 0, "Actual flexor excitation increases elbow angle");
            Measure("flexionAfter0.3Seconds", solver.AngleRad * Mathf.Rad2Deg, "degrees");
            solver.Reset(); solver.SetGroupExcitation(0, .12f); Steps(solver, 30);
            Check(solver.AngleRad < start - .02f && solver.VelocityRad < 0, "Actual extensor excitation decreases elbow angle");
            Measure("extensionAfter0.3Seconds", solver.AngleRad * Mathf.Rad2Deg, "degrees");
            solver.Reset(); solver.SetGroupExcitation(.12f, .12f); solver.Step(.01f);
            float expected = .12f * (1 - Mathf.Exp(-1));
            for (int i = 0; i < 6; i++) Check(Mathf.Abs(solver.Activation[i] - expected) < .000002f, "Source activation time constant .01 s: muscle " + i);
            float before = solver.Activation[0]; solver.SetGroupExcitation(0, 0); Steps(solver, 4);
            for (int i = 0; i < 6; i++) Check(Mathf.Abs(solver.Activation[i] - before * Mathf.Exp(-1)) < .000002f, "Source deactivation time constant .04 s: muscle " + i);
            solver.Reset(); Balance(data, solver); Steps(solver, 100);
            Check(Mathf.Abs(solver.AngleRad - start) < .002f && Mathf.Abs(solver.NetMuscleTorque) < .002f,
                "Torque-weighted actual coactivation balances at reset pose");
            Check(solver.FlexorForce > 0 && solver.ExtensorForce > 0, "Balanced coactivation retains both groups' force");
            var partitioned = Solver(data); var whole = Solver(data);
            partitioned.SetGroupExcitation(.08f, .04f); whole.SetGroupExcitation(.08f, .04f);
            for (int frame = 0; frame < 20; frame++) { whole.Step(.016f); Steps(partitioned, 4, .004f); }
            Check(Mathf.Abs(whole.AngleRad - partitioned.AngleRad) < .000002f && Mathf.Abs(whole.VelocityRad - partitioned.VelocityRad) < .000002f,
                "Fixed-step result is invariant under equivalent frame partitioning");
            for (int i = 0; i < 6; i++) Check(Mathf.Abs(whole.Activation[i] - partitioned.Activation[i]) < .000002f, "Fixed-step activation invariance: muscle " + i);
            var hitch = Solver(data); var accepted = Solver(data); hitch.SetGroupExcitation(.12f, 0); accepted.SetGroupExcitation(.12f, 0);
            hitch.Step(1); accepted.Step(.1f);
            Check(Mathf.Abs(hitch.AngleRad - accepted.AngleRad) < .000002f && Math.Abs(hitch.DroppedTimeSeconds - .9) < .000001,
                "One-second hitch accepts 100 ms and accounts for dropped time");
            bool bounded = true;
            for (int group = 0; group < 2; group++)
            {
                solver.Reset(); solver.SetGroupExcitation(group == 0 ? 1 : 0, group == 1 ? 1 : 0);
                for (int frame = 0; frame < 250; frame++)
                {
                    solver.Step(.01f);
                    bounded &= Finite(solver) && solver.AngleRad >= 0 && solver.AngleRad <= data.maxAngle && Mathf.Abs(solver.VelocityRad) <= 6.00001f;
                }
                Check(Mathf.Abs(solver.AngleRad - (group == 0 ? data.maxAngle : 0)) < .00001f && solver.VelocityRad == 0,
                    "Source model reaches and respects " + (group == 0 ? "flexion" : "extension") + " limit");
            }
            Check(bounded, "Long runs preserve finite state, source bounds and speed guard");
            solver.Step(.0004f); solver.Reset(); solver.SetGroupExcitation(.12f, 0); solver.Step(.0006f);
            Check(solver.AngleRad == start && solver.Activation[0] == 0 && solver.DroppedTimeSeconds == 0, "Reset clears carried time, activation and hitch accounting");
            solver.Reset(); Check(solver.FlexorExcitation == 0 && solver.ExtensorExcitation == 0 && solver.VelocityRad == 0, "Reset clears commands and velocity");
            Check(Rejected(() => solver.Step(float.NaN)) && Rejected(() => solver.Step(float.PositiveInfinity)) && Rejected(() => solver.Step(-1)), "Reject invalid elapsed time");
            Check(Rejected(() => solver.SetGroupExcitation(float.NaN, 0)) && Rejected(() => solver.SetExtensorExcitation(float.PositiveInfinity)) && Rejected(() => solver.Reset(float.NaN)), "Reject nonfinite command/reset values");
            solver.SetGroupExcitation(.08f, .03f);
            Check(Rejected(() => solver.SetGroupExcitation(.2f, 2)) && solver.FlexorExcitation == .08f && solver.ExtensorExcitation == .03f, "Invalid group update is atomic");
            solver.Reset(); solver.SetGroupExcitation(.08f, .04f); Steps(solver, 10);
            double torque = 0; for (int i = 0; i < 6; i++) torque += solver.Force[i] * solver.MomentArm[i];
            Check(Math.Abs(torque - solver.NetMuscleTorque) < .00001 && Mathf.Abs(solver.NetTorque - (solver.NetMuscleTorque - 1.5f * solver.VelocityRad)) < .00001f,
                "Reported force, signed moment arm, muscle torque and damping torque agree");
        }
        static void Paths(MovementPathData data)
        {
            var solver = Solver(data); float maxArm = 0, maxLength = 0;
            for (int sample = 0; sample < data.samples; sample++)
            {
                float q = data.maxAngle * sample / (data.samples - 1); solver.Reset(q);
                for (int i = 0; i < 6; i++)
                {
                    maxLength = Mathf.Max(maxLength, Mathf.Abs(solver.Length[i] - data.muscles[i].lengths[sample]));
                    maxArm = Mathf.Max(maxArm, Mathf.Abs(solver.MomentArm[i] - data.muscles[i].momentArms[sample]));
                    Check(data.muscles[i].flexor ? solver.MomentArm[i] > 0 : solver.MomentArm[i] < 0, "Source moment-arm sign: " + i + " at grid " + sample);
                }
            }
            Measure("sourceGridMaxLengthError", maxLength, "metres"); Measure("sourceGridMaxMomentArmError", maxArm, "metres");
            Check(maxLength < LengthTolerance && maxArm < ArmTolerance, "Actual solver agrees with source grid lengths and signed moment arms within interpolation tolerance");
            string path = Environment.GetEnvironmentVariable("ANATOMY_MOVEMENT_HELDOUT") ?? Path.Combine(Application.dataPath, "../Docs/Movement-2026-10-04/heldout-paths.json");
            Check(File.Exists(path), "Independent off-grid OpenSim held-out samples are present");
            var heldout = JsonUtility.FromJson<Heldout>(File.ReadAllText(path));
            Check(heldout.sourceSha256 == data.sourceSha256 && heldout.samples != null && heldout.samples.Length >= 20, "Held-out samples identify the same pinned Arm26 source");
            maxArm = maxLength = 0;
            foreach (var sample in heldout.samples)
            {
                Check(sample.lengths?.Length == 6 && sample.momentArms?.Length == 6 && sample.angle > 0 && sample.angle < data.maxAngle, "Held-out sample dimensions and angle");
                float grid = sample.angle / data.maxAngle * (data.samples - 1);
                Check(Mathf.Abs(grid - Mathf.Round(grid)) > .1f, "Held-out angle was not used to generate the resource grid");
                solver.Reset(sample.angle);
                for (int i = 0; i < 6; i++)
                {
                    maxLength = Mathf.Max(maxLength, Mathf.Abs(solver.Length[i] - sample.lengths[i]));
                    maxArm = Mathf.Max(maxArm, Mathf.Abs(solver.MomentArm[i] - sample.momentArms[i]));
                }
            }
            Measure("heldoutMaxLengthError", maxLength, "metres"); Measure("heldoutMaxMomentArmError", maxArm, "metres");
            Measure("momentArmTolerance", ArmTolerance, "metres"); Measure("lengthTolerance", LengthTolerance, "metres");
            Check(maxLength < LengthTolerance && maxArm < ArmTolerance, "Actual solver agrees with independent off-grid source lengths and signed moment arms");
        }
        static XrHands.HandState Neutral() => new XrHands.HandState { Tracked = true, Source = HandSource.Controller,
            Position = new Vector3(0, 1, .4f), AimOrigin = new Vector3(0, 1, .4f), Rotation = Quaternion.identity, AimRotation = Quaternion.identity };
        static void Frame(XrHands hands, XrHands.HandState left, XrHands.HandState right) => Call(hands, "ApplyFrame", left, right, true);
        static void Pick(AnatomyViewer viewer, WristRowTag tag)
        { Set(viewer, "m_Pick", new AnatomyViewer.RayPick(tag, null, -1, -1, null, tag.transform.position, .5f)); Set(viewer, "m_PickFrame", Time.frameCount); }
        static Transform Descendant(Transform parent, string name)
        { foreach (var child in parent.GetComponentsInChildren<Transform>(true)) if (child.name == name) return child; return null; }
        static IList Rows(AnatomyWristMenu menu) => (IList)Get(menu, "m_Rows");
        static object Row(AnatomyWristMenu menu, string text)
        { foreach (var row in Rows(menu)) if ((string)Get(row, "Text") == text) return row; throw new InvalidOperationException("Missing movement row: " + text); }
        static void Press(AnatomyViewer viewer, AnatomyWristMenu menu, XrHands hands, object row, bool left)
        {
            var l = Neutral(); var r = Neutral(); Frame(hands, l, r); hands.PreferInteractionHand(left);
            if (left) l.Trigger = 1; else r.Trigger = 1; Frame(hands, l, r);
            var chip = ((Component)Get(row, "Chip")).transform; var tag = chip.GetComponent<WristRowTag>();
            Check(tag != null, "Movement button carries the shared input row tag");
            Pick(viewer, tag); Call(menu, "Update"); Frame(hands, Neutral(), Neutral()); Set(viewer, "m_PickFrame", -1);
        }
        static void Accessible(Collider collider, Vector3 forward, string name)
        {
            Physics.SyncTransforms(); var ray = new Ray(collider.bounds.center - forward * .4f, forward);
            Check(collider.enabled && collider.gameObject.activeInHierarchy && collider.Raycast(ray, out var hit, .8f), "Accessible 3D movement target: " + name);
        }
        static void Controls(AnatomyViewer viewer, AnatomyWristMenu menu, XrHands hands)
        {
            foreach (string text in new[] { "FLEX", "EXTEND", "OPPOSE", "RELAX", "PLAY / PAUSE", "RESET", "BONES", "MUSCLES", "PATHS", "Flexor excitation", "Extensor excitation" }) Row(menu, text);
            var flex = Row(menu, "Flexor excitation"); var ext = Row(menu, "Extensor excitation");
            foreach (var item in new[] { flex, ext })
            {
                var chip = ((Component)Get(item, "Chip")).transform;
                ((Action<Vector3>)Get(item, "Drag"))(chip.TransformPoint(new Vector3(.10f, 0, 0)));
                Check(viewer.MovementDynamics.FlexorExcitation > .9f || viewer.MovementDynamics.ExtensorExcitation > .9f, "Excitation slider changes actual solver command");
                ((Action<Vector3>)Get(item, "Drag"))(chip.TransformPoint(new Vector3(-.10f, 0, 0)));
            }
            ResetElbowFixture(viewer); Press(viewer, menu, hands, Row(menu, "FLEX"), false);
            Check(!viewer.MovementPaused && viewer.MovementDynamics.FlexorExcitation > 0 && viewer.MovementDynamics.ExtensorExcitation == 0, "Synthetic right trigger activates FLEX through shared menu input");
            Press(viewer, menu, hands, Row(menu, "EXTEND"), true);
            Check(viewer.MovementDynamics.ExtensorExcitation > 0 && viewer.MovementDynamics.FlexorExcitation == 0, "Synthetic left trigger activates EXTEND through shared menu input");
            Press(viewer, menu, hands, Row(menu, "RESET"), false); Check(viewer.MovementPaused, "Synthetic reset pauses the actual viewer"); ResetElbowFixture(viewer);
            var view = (AnatomyMovementView)Get(viewer, "m_MovementView");
            for (int i = 0; i < 6; i++)
            {
                var icon = Descendant(menu.PanelTransform, "Movement muscle icon " + i); Check(icon != null, "Panel has muscle icon " + i);
                var iconTag = icon.GetComponent<WristRowTag>(); var row = Get(iconTag, "Row");
                Accessible((Collider)Get(row, "Volume"), menu.PanelTransform.forward, "muscle icon " + i);
                ((Action)Get(row, "Activate"))(); Check(viewer.SelectedMovementMuscle == i, "3D muscle icon selects source actuator " + i);
                var body = view.Root.Find(viewer.MovementData.muscles[i].name); var collider = body.GetComponent<BoxCollider>();
                Accessible(collider, viewer.Body.forward, "figure muscle " + i);
                var bodyTag = body.GetComponent<WristRowTag>();
                Check(bodyTag != null, "Figure muscle binds to a live shared menu row " + i);
                viewer.SelectMovementMuscle((i + 1) % 6);
                var leftFrame = Neutral(); var rightFrame = Neutral(); Frame(hands, leftFrame, rightFrame);
                rightFrame.Trigger = 1; Frame(hands, leftFrame, rightFrame); Pick(viewer, bodyTag); Call(menu, "Update");
                Frame(hands, Neutral(), Neutral()); Set(viewer, "m_PickFrame", -1);
                Check(viewer.SelectedMovementMuscle == i, "Synthetic trigger on figure selects actual source muscle " + i);
            }
            foreach (string name in new[] { "3D next anatomy", "3D previous anatomy" })
            { var arrow = menu.PanelTransform.Find(name); Check(arrow != null, "Learning mode arrow exists: " + name); Accessible((Collider)Get(Get(arrow.GetComponent<WristRowTag>(), "Row"), "Volume"), menu.PanelTransform.forward, name); }
            Frame(hands, Neutral(), Neutral()); var primary = Neutral(); primary.Primary = true;
            Frame(hands, Neutral(), primary); Call(menu, "Update"); Frame(hands, Neutral(), Neutral());
            var quick = (IList)Get(menu, "m_QuickRows");
            Check(menu.QuickPaletteVisible && quick.Count == 12, "Synthetic A opens twelve Movement hand-palette controls");
            for (int i = 0; i < 6; i++)
            {
                viewer.SelectMovementMuscle((i + 1) % 6); ((Action)Get(quick[i], "Activate"))();
                Check(viewer.SelectedMovementMuscle == i, "Movement hand palette selects muscle " + i);
            }
            ((Action)Get(quick[6], "Activate"))();
            Check(!viewer.MovementPaused && viewer.MovementDynamics.FlexorExcitation > 0, "Movement hand palette drives flexion");
            ((Action)Get(quick[11], "Activate"))(); Check(viewer.MovementPaused, "Movement hand palette reset pauses"); ResetElbowFixture(viewer);
            if(!menu.QuickPaletteVisible)
            {
                Frame(hands, Neutral(), Neutral()); Frame(hands, Neutral(), primary); Call(menu, "Update"); Frame(hands, Neutral(), Neutral());
                Check(menu.QuickPaletteVisible, "Synthetic A reopens the retained lesson palette after whole-body reset");
            }
            Frame(hands, Neutral(), primary); Call(menu, "Update"); Frame(hands, Neutral(), Neutral());
            Check(!menu.QuickPaletteVisible, "Synthetic A closes Movement hand palette");
            var grab = viewer.GetComponent<AnatomyGrab>(); var beforePosition = viewer.Body.position; var beforeRotation = viewer.Body.rotation;
            var muscleTag = view.Root.Find(viewer.MovementData.muscles[3].name).GetComponent<WristRowTag>();
            for (int side = 0; side < 2; side++)
            {
                var l = Neutral(); var r = Neutral(); Frame(hands, l, r); hands.PreferInteractionHand(side == 0);
                if (side == 0) l.Grip = 1; else r.Grip = 1; Frame(hands, l, r); Pick(viewer, muscleTag); Call(grab, "Update");
                Check(grab.IsHoldingBody, "Either grip on Movement figure acquires the body: " + side);
                Vector3 position = viewer.Body.position; var hand = side == 0 ? hands.LeftAnchor : hands.RightAnchor;
                hand.position += new Vector3(.04f, .03f, .02f); Call(grab, "Update");
                Check(Vector3.Distance(viewer.Body.position, position + new Vector3(.04f, .03f, .02f)) < .0002f, "Movement body follows the acquiring hand: " + side);
                Frame(hands, Neutral(), Neutral()); Call(grab, "Update"); Check(!grab.IsHoldingBody, "Grip release preserves Movement placement: " + side);
            }
            grab.AbandonAll(); viewer.SetBodyPose(beforePosition, beforeRotation); Set(viewer, "m_PickFrame", -1);
            var controls = viewer.GetComponent<AnatomyControls>(); float height = viewer.BodyHeight;
            controls.ApplySticks(Vector2.right, Vector2.zero, .05f);
            Check(Vector3.Distance(viewer.Body.position, beforePosition) > .005f && viewer.BodyHeight == height, "Existing left stick translates Movement without scaling");
            Vector3 placed = viewer.Body.position; Quaternion turned = viewer.Body.rotation;
            controls.ApplySticks(Vector2.zero, new Vector2(1, .5f), .05f);
            Check(Vector3.Distance(viewer.Body.position, placed) < .00001f && viewer.BodyHeight > height && Quaternion.Angle(turned, viewer.Body.rotation) > 1, "Existing right stick turns/scales Movement without translation");
            viewer.SetBodyPose(beforePosition, beforeRotation); viewer.SetBodyHeight(height);
        }
        static float ColorError(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);
        static void FiniteMesh(Mesh mesh, string name)
        {
            var vertices = mesh.vertices; var normals = mesh.normals; bool valid = vertices.Length > 0 && normals.Length == vertices.Length;
            for (int i = 0; i < vertices.Length; i++)
                valid &= float.IsFinite(vertices[i].x) && float.IsFinite(vertices[i].y) && float.IsFinite(vertices[i].z);
            for (int i = 0; i < normals.Length; i++)
                valid &= float.IsFinite(normals[i].x) && float.IsFinite(normals[i].y) && float.IsFinite(normals[i].z);
            Check(valid, "Finite vertices and normals, including endpoint rings: " + name);
        }
        static void StylePreviews(AnatomyViewer viewer, AnatomyWristMenu menu)
        {
            var previews = menu.PanelTransform.GetComponentsInChildren<AnatomyMovementStylePreview>();
            Check(previews.Length == 4, "Four actual Movement style previews are present");
            var cached = (Mesh)typeof(AnatomyWristMenu).GetMethod("MovementIconMesh", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { 3 });
            var colorsBefore = cached.colors; var verticesBefore = cached.vertices;
            for (int i = 0; i < 6; i++)
            {
                var sourceMesh = (Mesh)typeof(AnatomyWristMenu).GetMethod("MovementIconMesh", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { i });
                FiniteMesh(sourceMesh, "cached schematic muscle " + i);
            }
            var modes = new HashSet<ColorMode>(); var meshes = new HashSet<Mesh>();
            Color natural = default, vibrant = default, density = default;
            var view = (AnatomyMovementView)Get(viewer, "m_MovementView");
            var liveMesh = view.Root.Find(viewer.MovementData.muscles[3].name).GetComponent<MeshFilter>().sharedMesh;
            var size = liveMesh.bounds.size; float liveDensity = (liveMesh.triangles.Length / 3f) / Mathf.Max(size.x * size.y * size.z, 1e-9f);
            foreach (var preview in previews)
            {
                var mesh = preview.GetComponent<MeshFilter>().sharedMesh; var material = preview.GetComponent<MeshRenderer>().sharedMaterial;
                FiniteMesh(mesh, "actual " + preview.Mode + " style preview");
                Check(modes.Add(preview.Mode) && meshes.Add(mesh) && mesh != cached && mesh.vertexCount == cached.vertexCount,
                    "Style preview owns distinct source-shaped mesh: " + preview.Mode);
                Color expected = preview.Mode == ColorMode.Vibrant ? AnatomyPalette.Vibrant(3, 3) :
                    preview.Mode == ColorMode.Density ? AnatomyPalette.Density(preview.GeometryDensity, 5, 8) : new Color(.58f, .14f, .10f);
                Check(ColorError(preview.PreviewColor, expected) < .00001f, "Preview uses the actual Movement palette: " + preview.Mode);
                bool belly = false, tendon = false, valid = true;
                foreach (var color in mesh.colors)
                {
                    bool matches = ColorError(color, expected) < .00001f;
                    bool pale = ColorError(color, new Color(.91f, .83f, .66f)) < .00001f;
                    belly |= matches; tendon |= pale;
                    valid &= matches || ((preview.Mode == ColorMode.Solid || preview.Mode == ColorMode.Anatomical) && pale);
                }
                Check(belly && valid && (preview.Mode == ColorMode.Vibrant || preview.Mode == ColorMode.Density || tendon),
                    "Preview mesh colors contain real style palette and appropriate tendon colors: " + preview.Mode);
                bool solid = preview.Mode == ColorMode.Solid;
                Check(Mathf.Abs(material.GetFloat("_Solid") - (solid ? 1 : 0)) < .00001f && Mathf.Abs(material.GetFloat("_Alpha") - (solid ? 1 : .65f)) < .00001f,
                    "Preview opacity distinguishes solid and holographic styles: " + preview.Mode);
                if (preview.Mode == ColorMode.Solid) natural = preview.PreviewColor;
                if (preview.Mode == ColorMode.Vibrant) vibrant = preview.PreviewColor;
                if (preview.Mode == ColorMode.Density)
                {
                    density = preview.PreviewColor;
                    Check(float.IsFinite(preview.GeometryDensity) && preview.GeometryDensity > 0 && Mathf.Abs(preview.GeometryDensity - liveDensity) / liveDensity < .001f,
                        "Density preview derives from actual Biceps-long display geometry");
                    Measure("stylePreviewDensityRelativeError", Mathf.Abs(preview.GeometryDensity - liveDensity) / liveDensity, "fraction");
                }
            }
            Check(ColorError(natural, vibrant) > .08f && ColorError(natural, density) > .08f && ColorError(vibrant, density) > .08f,
                "Natural, Vibrant and Density Movement previews have visibly distinct real palettes");
            var probe = new GameObject("Movement preview ownership regression");
            try
            {
                probe.AddComponent<AnatomyMovementStylePreview>().Build(cached, ColorMode.Density, 3, liveDensity);
                FiniteMesh(probe.GetComponent<MeshFilter>().sharedMesh, "additional Density ownership probe");
                var after = cached.colors; var verticesAfter = cached.vertices;
                bool colorsPreserved = after.Length == colorsBefore.Length, verticesPreserved = verticesAfter.Length == verticesBefore.Length;
                for (int i = 0; i < after.Length && i < colorsBefore.Length; i++) colorsPreserved &= after[i] == colorsBefore[i];
                for (int i = 0; i < verticesAfter.Length && i < verticesBefore.Length; i++) verticesPreserved &= verticesAfter[i] == verticesBefore[i];
                Check(colorsPreserved, "Building another style preview preserves cached schematic colors");
                Check(verticesPreserved, "Building another style preview preserves cached schematic geometry");
                Check(probe.GetComponent<MeshFilter>().sharedMesh != cached, "Additional style preview owns its mesh independently of cached schematic");
            }
            finally { UnityEngine.Object.DestroyImmediate(probe); }
        }
        static void Materials(AnatomyViewer viewer, AnatomyMovementView view)
        {
            var color = viewer.Coloring; float opacity = viewer.EffectiveOpacity;
            float angle = viewer.MovementDynamics.AngleRad, flexor = viewer.MovementDynamics.FlexorExcitation, extensor = viewer.MovementDynamics.ExtensorExcitation;
            bool paused = viewer.MovementPaused, bones = viewer.MovementBonesVisible, muscles = viewer.MovementMusclesVisible, paths = viewer.MovementPathsVisible;
            int selection = viewer.SelectedMovementMuscle;
            try
            {
                viewer.SetColorMode(ColorMode.Solid); viewer.SetSurfaceOpacity(1);
                MaterialState(view, 1, 1, 1, "immediate opaque Solid");
                viewer.SetColorMode(ColorMode.Anatomical); viewer.SetSurfaceOpacity(.35f);
                MaterialState(view, 0, .35f, 0, "immediate hologram opacity .35");
                Check(viewer.MovementActive && viewer.LearningMode == AnatomyLearningMode.Movement && viewer.MovementPaused == paused &&
                    viewer.MovementDynamics.AngleRad == angle && viewer.MovementDynamics.FlexorExcitation == flexor && viewer.MovementDynamics.ExtensorExcitation == extensor &&
                    viewer.SelectedMovementMuscle == selection && viewer.MovementBonesVisible == bones && viewer.MovementMusclesVisible == muscles && viewer.MovementPathsVisible == paths,
                    "Material changes preserve Movement mode, simulation commands, pose, pause, selection and visibility");
            }
            finally { viewer.SetColorMode(color); viewer.SetSurfaceOpacity(opacity); }
            Check(viewer.Coloring == color && Mathf.Abs(viewer.EffectiveOpacity - opacity) < .00001f, "Material fixture restores prior appearance");
        }
        static void MaterialState(AnatomyMovementView view, float solid, float alpha, float zWrite, string state)
        {
            int count = 0;
            foreach (var renderer in view.Root.GetComponentsInChildren<MeshRenderer>())
            {
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                count++; var material = renderer.sharedMaterial;
                Check(material != null && material.HasProperty("_Solid") && material.HasProperty("_Alpha") && material.HasProperty("_ZWrite") &&
                    Mathf.Abs(material.GetFloat("_Solid") - solid) < .00001f && Mathf.Abs(material.GetFloat("_Alpha") - alpha) < .00001f &&
                    Mathf.Abs(material.GetFloat("_ZWrite") - zWrite) < .00001f,
                    state + " reaches visible bone/muscle material synchronously: " + renderer.name);
            }
            Check(count == 10, state + " checks all four source bones and six muscles");
        }
        static void Pose(AnatomyViewer viewer, Vector3 position, Quaternion rotation, float height, ColorMode color, float opacity, string mode)
        {
            Check(Vector3.Distance(viewer.Body.position, position) < .0001f && Quaternion.Angle(viewer.Body.rotation, rotation) < .01f, "Free placement/rotation preserved through " + mode);
            Check(Mathf.Abs(viewer.BodyHeight - height) < .0001f && viewer.Coloring == color && Mathf.Abs(viewer.EffectiveOpacity - opacity) < .0001f, "Scale/style/opacity preserved through " + mode);
        }
        static void Capture(AnatomyViewer viewer, AnatomyWristMenu menu)
        {
            Vector3 position = viewer.Body.position; Quaternion rotation = viewer.Body.rotation; float height = viewer.BodyHeight;
            var color = viewer.Coloring; float opacity = viewer.EffectiveOpacity;
            try
            {
                viewer.SetBodyHeight(.65f); viewer.SetColorMode(ColorMode.Solid); viewer.SetSurfaceOpacity(1);
                viewer.SetBodyPose(new Vector3(0, 1, 1), Quaternion.identity);
                AnatomyStoreCapture.Render(viewer, Path.Combine(directory, "movement-elbow-front.png"), 1400, 1400, false, false);
                viewer.SetBodyPose(new Vector3(0, 1, 1), Quaternion.Euler(0, 75, 0));
                AnatomyStoreCapture.Render(viewer, Path.Combine(directory, "movement-elbow-side.png"), 1400, 1400, false, false);
            }
            finally { viewer.SetBodyHeight(height); viewer.SetColorMode(color); viewer.SetSurfaceOpacity(opacity); viewer.SetBodyPose(position, rotation); }
            string previous = Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE");
            try { Environment.SetEnvironmentVariable("ANATOMY_REGION_EVIDENCE", directory); AnatomyUsabilityValidation.CapturePanel(menu.PanelTransform, "movement-glass-panel"); }
            finally { Environment.SetEnvironmentVariable("ANATOMY_REGION_EVIDENCE", previous); }
        }
        static async Task Run(AnatomyViewer viewer)
        {
            directory = Environment.GetEnvironmentVariable("ANATOMY_MOVEMENT_EVIDENCE") ?? Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE");
            if (string.IsNullOrWhiteSpace(directory)) throw new InvalidOperationException("Set ANATOMY_MOVEMENT_EVIDENCE or ANATOMY_REGION_EVIDENCE outside Assets.");
            Directory.CreateDirectory(directory); XrHands hands = null; bool handsEnabled = true;
            string saved = PlayerPrefs.HasKey(InspectionKey) ? PlayerPrefs.GetString(InspectionKey) : null;
            try
            {
                var resource = Resources.Load<TextAsset>("AnatomyMovementPaths"); Check(resource != null, "Actual packaged MovementPathData resource loads");
                var data = JsonUtility.FromJson<MovementPathData>(resource.text); data.Validate(); report.sourceSha256 = data.sourceSha256;
                Paths(data); Dynamics(data); await Ready(viewer);
                hands = viewer.GetComponent<XrHands>(); handsEnabled = hands.enabled; hands.enabled = false; Frame(hands, Neutral(), Neutral());
                await viewer.OpenMovementAsync(); await Ready(viewer); viewer.SetMovementMuscleLesson(true); await Frames(5);
                Check(viewer.MovementActive && viewer.LearningMode == AnatomyLearningMode.Movement && viewer.MovementDynamics != null, "OpenMovementAsync publishes actual Movement mode");
                ResetElbowFixture(viewer); float start = viewer.MovementDynamics.AngleRad; viewer.MovementPreset(0); await Motion(viewer, start, true);
                Check(!viewer.MovementPaused && viewer.MovementDynamics.FlexorForce > 0, "Viewer update integrates flexor preset");
                viewer.ToggleMovementPause(); float pausedAngle = viewer.MovementDynamics.AngleRad, pausedVelocity = viewer.MovementDynamics.VelocityRad;
                var pausedActivation = (float[])viewer.MovementDynamics.Activation.Clone(); await Frames(12);
                Check(viewer.MovementPaused && viewer.MovementDynamics.AngleRad == pausedAngle && viewer.MovementDynamics.VelocityRad == pausedVelocity, "Viewer pause freezes angle and velocity");
                for (int i = 0; i < 6; i++) Check(viewer.MovementDynamics.Activation[i] == pausedActivation[i], "Viewer pause freezes activation " + i);
                ResetElbowFixture(viewer); start = viewer.MovementDynamics.AngleRad; viewer.MovementPreset(1); await Motion(viewer, start, false);
                Check(viewer.MovementDynamics.ExtensorForce > 0, "Viewer update integrates extensor preset");
                ResetElbowFixture(viewer); viewer.MovementPreset(2); await Frames(30); viewer.ToggleMovementPause();
                Check(viewer.MovementDynamics.FlexorForce > 0 && viewer.MovementDynamics.ExtensorForce > 0 && Mathf.Abs(viewer.MovementDynamics.AngleRad - start) < .003f, "Viewer opposing preset balances actual source groups");
                var view = (AnatomyMovementView)Get(viewer, "m_MovementView");
                foreach (int layer in new[] { 0, 1, 2 })
                {
                    bool before = layer == 0 ? viewer.MovementBonesVisible : layer == 1 ? viewer.MovementMusclesVisible : viewer.MovementPathsVisible;
                    viewer.ToggleMovementVisibility(layer); int actual = 0; foreach (var renderer in view.Root.GetComponentsInChildren<Renderer>()) if (renderer.enabled) actual++;
                    Check(actual + (viewer.MovementBodyView?.VisibleRenderers ?? 0) == viewer.MovementRendererCount, "Visibility affects actual rendered Movement layer " + layer);
                    Check((layer == 0 ? viewer.MovementBonesVisible : layer == 1 ? viewer.MovementMusclesVisible : viewer.MovementPathsVisible) != before, "Movement visibility flag changes " + layer);
                    viewer.ToggleMovementVisibility(layer);
                }
                Materials(viewer, view);
                Vector3 position = new Vector3(.31f, 1.12f, -.47f); Quaternion rotation = Quaternion.Euler(23, 119, -17); const float height = .45f, opacity = .42f;
                viewer.SetBodyPose(position, rotation); viewer.SetBodyHeight(height); viewer.SetColorMode(ColorMode.Vibrant); viewer.SetSurfaceOpacity(opacity);
                foreach (var mode in new[] { AnatomyLearningMode.AdultAnatomy, AnatomyLearningMode.FetalBrain, AnatomyLearningMode.Movement })
                { await viewer.SelectLearningModeAsync(mode); await Ready(viewer); if(mode == AnatomyLearningMode.Movement){viewer.SetMovementMuscleLesson(true);await Frames(5);} Check(viewer.LearningMode == mode, "Requested learning mode opens: " + mode); Pose(viewer, position, rotation, height, ColorMode.Vibrant, opacity, mode.ToString()); }
                var menu = viewer.GetComponent<AnatomyWristMenu>(); menu.ShowSources(); menu.ForceVisible = true; await Frames(12);
                Check(menu.PanelTransform != null && menu.IsVisible, "Movement glass dashboard is visible"); StylePreviews(viewer, menu); Controls(viewer, menu, hands);
                ResetElbowFixture(viewer); viewer.SelectMovementMuscle(4); viewer.SetMovementExcitation(true, .08f); viewer.SetMovementExcitation(false, .03f); viewer.MovementDynamics.Step(.025f);
                viewer.ToggleMovementVisibility(0); viewer.ToggleMovementVisibility(2); float savedAngle = viewer.MovementDynamics.AngleRad; viewer.SaveInspection();
                await viewer.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy); await Ready(viewer); await viewer.RestoreInspectionAsync(); await Ready(viewer);
                Check(viewer.MovementActive && viewer.MovementPaused && Mathf.Abs(viewer.MovementDynamics.AngleRad - savedAngle) < .00001f, "Save/restore retains Movement angle and paused state");
                Check(viewer.SelectedMovementMuscle == 4 && !viewer.MovementBonesVisible && viewer.MovementMusclesVisible && viewer.MovementPathsVisible, "Save/restore retains muscle selection and visibility");
                Check(Mathf.Abs(viewer.MovementDynamics.FlexorExcitation - .08f) < .00001f && Mathf.Abs(viewer.MovementDynamics.ExtensorExcitation - .03f) < .00001f, "Save/restore retains Movement commands");
                Pose(viewer, position, rotation, height, ColorMode.Vibrant, opacity, "saved Movement inspection");
                viewer.ToggleMovementVisibility(0); viewer.ToggleMovementVisibility(2); ResetElbowFixture(viewer); menu.ShowSources(); await Frames(12); Capture(viewer, menu);
                report.passed = true; Debug.Log("[AnatomyMovementValidation] PASS " + report.checks.Count + " actual-source/editor checks");
            }
            catch (Exception error) { report.error = error.ToString(); throw; }
            finally
            {
                if (hands != null) { viewer.GetComponent<AnatomyGrab>()?.AbandonAll(); Frame(hands, Neutral(), Neutral()); hands.enabled = handsEnabled; Set(viewer, "m_PickFrame", -1); }
                if (saved == null) PlayerPrefs.DeleteKey(InspectionKey); else PlayerPrefs.SetString(InspectionKey, saved); PlayerPrefs.Save();
                File.WriteAllText(Path.Combine(directory, "movement-validation.json"), JsonUtility.ToJson(report, true));
            }
        }
    }
}
