using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine;
using TMPro;
using Debug = UnityEngine.Debug;

namespace Anatomy.EditorTools
{
    /// <summary>Two-topic, save-migration and synthetic live-input regression checks. Never device/FPS certification.</summary>
    public static class AnatomyRetiredMotionValidation
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const string InspectionKey = "AnatomyXR.Inspection.v1";
        static Task running;
        static bool failureReported;
        [Serializable] sealed class CheckRow { public string name; public bool passed; }
        [Serializable] sealed class SourceRow { public string path, sha256; }
        [Serializable] sealed class DrawRow { public string context, kind, renderer; public int sortingLayer, sortingOrder, minimumQueue, maximumQueue, vertices; }
        [Serializable] sealed class PickSample
        {
            public int candidateTriangle, directTriangle = -1, directOwner = -1, pickedSystem = -1, pickedStructure = -1;
            public string directName, pickedName;
            public bool directHit, directOwnedTarget, pickedOnBody, pickedRow, aimMatches, armed;
            public float directDistance, pickedDistance;
            public Vector3 intendedOrigin, intendedDirection, actualOrigin, actualDirection;
        }
        [Serializable] sealed class Report
        {
            public int schemaVersion = 1, candidateVersionCode = 77, applicationVersionCode;
            public string candidateVersion = "0.1.77", startedUtc, completedUtc, applicationVersion, unityVersion, error;
            public bool passed, physicalQuestTested, hardwareFpsMeasured;
            public int selectedRegionDefaultVisibleTriangles, selectedRegionDefaultVisibleSystems;
            public int selectedRegionAllVisibleTriangles, selectedRegionAllVisibleSystems;
            public string exactPickScenario = "After independent ALL-layer availability/cost checks: user-visible Muscular-only layer view, fascia hidden, panel hidden; exact named long-head biceps identity, sampled over actual collider topology.";
            public int exactPickTargetSystem = -1, exactPickTargetStructure = -1, exactPickColliderTriangles, exactPickRenderTriangles, exactPickDirectTargetHits;
            public string exactPickTargetName;
            public int exactPickCandidateFaces, exactPickDegenerateFaces;
            public float exactPickMinimumCrossSquared = float.MaxValue, exactPickMaximumCrossSquared;
            public Vector3 exactPickMeshBoundsSize, exactPickWorldBoundsSize, exactPickWorldScale;
            public bool exactPickObjectActive;
            public bool exactPickColliderSameAsRender;
            public string inputEvidence = "Synthetic Controller and Hand frames through XrHands.ApplyFrame, real physics/global picking and existing Update handlers. No direct BeginDrag activation.";
            public List<CheckRow> checks = new List<CheckRow>();
            public List<SourceRow> sources = new List<SourceRow>();
            public List<DrawRow> panelDraws = new List<DrawRow>();
            public List<PickSample> exactPickSamples = new List<PickSample>();
            public List<string> limitations = new List<string> { "No physical headset alignment, comfort, haptics or sustained FPS evidence.", "Private USB entry checks run only if those methods are compiled; normal APK exclusion requires a separate binary audit." };
        }
        [Serializable] sealed class LegacyInspection
        {
            public bool movement = true, development, movementPaused, movementMuscleLesson, movementKneeLesson;
            public int movementFormat, movementRegion = 5, movementMotion = 13, movementSelection = 3, kneeSelection = 3;
            public string movementMotionId = "right-knee-bend", region = "movement-wholebody";
            public float movementDegrees = 95f, movementAngle = 1f, kneeAngle = 1.65f, movementFlexor = .7f, movementExtensor = .2f, kneeFlexor = .7f, kneeExtensor = .2f;
            public bool wholeParts;
            public int style, surface;
            public float opacity = 1f, height = .32f, explode;
            public Vector3 position = new Vector3(0f, -.1f, .8f);
            public Quaternion rotation = Quaternion.identity;
            public int[] layers = { 2, 2, 2, 2, 2, 2, 2, 2, 2 };
        }

        public static bool Tick(AnatomyViewer viewer)
        {
            if (viewer == null) return false;
            if (running == null) running = Run(viewer, Environment.GetEnvironmentVariable("ANATOMY_RETIRED_MOTION_EVIDENCE"));
            if (!running.IsCompleted) return false;
            if (running.IsFaulted || running.IsCanceled)
            {
                if (!failureReported)
                {
                    failureReported = true;
                    Debug.LogError("[AnatomyRetiredMotionValidation] FAILED " + (running.IsCanceled ? "Canceled" : running.Exception.ToString()));
                    UnityEditor.EditorApplication.Exit(1);
                }
                return false;
            }
            return true;
        }

        static object Get(object instance, string name)
        {
            var f = instance.GetType().GetField(name, Flags);
            if (f == null) throw new MissingFieldException(instance.GetType().Name, name);
            return f.GetValue(instance);
        }
        static object Call(object instance, string name, params object[] args)
        {
            var m = instance.GetType().GetMethod(name, Flags);
            if (m == null) throw new MissingMethodException(instance.GetType().Name, name);
            try { return m.Invoke(instance, args); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        }
        static void Check(Report report, bool condition, string name)
        {
            report.checks.Add(new CheckRow { name = name, passed = condition });
            if (!condition) throw new InvalidOperationException(name);
        }
        static async Task Frames(int count) { for (int i = 0; i < count; i++) await Task.Yield(); }
        static async Task Settled(AnatomyViewer viewer)
        {
            float deadline = Time.realtimeSinceStartup + 120f;
            while (viewer.NavigationBusy || viewer.DevelopmentGenerating || (!viewer.GeometryReady && !viewer.AdultSelectionPending))
            {
                if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("Retired-motion validation: viewer did not settle");
                await Task.Yield();
            }
            await Frames(3);
        }
        static void NoRig(Report report, AnatomyViewer viewer, string context)
        {
            Check(report, !viewer.MovementActive && viewer.MovementBodyView == null && viewer.KneeView == null, "No retired movement rig/view exists: " + context);
            Check(report, viewer.MovementData == null && viewer.KneeData == null, "Retired movement resources were not loaded into viewer models: " + context);
            Check(report, viewer.GetComponentsInChildren<AnatomyMovementTarget>(true).Length == 0, "No retired movement target remains in hierarchy: " + context);
        }
        static object FindRow(AnatomyWristMenu menu, Predicate<object> predicate)
        {
            foreach (var row in (IList)Get(menu, "m_Rows")) if (predicate(row)) return row;
            throw new InvalidOperationException("Required live dashboard row not found");
        }
        static object Row(AnatomyWristMenu menu, string text, bool prefix = false) => FindRow(menu, row => prefix
            ? ((string)Get(row, "Text")).StartsWith(text, StringComparison.OrdinalIgnoreCase)
            : string.Equals((string)Get(row, "Text"), text, StringComparison.OrdinalIgnoreCase));
        static object Header(AnatomyWristMenu menu) => FindRow(menu, row =>
            ReferenceEquals(Get(row, "Label"), Get(menu, "m_Title")) && Get(row, "Drag") != null && (bool)Get(row, "PinchGrab"));
        static Collider Volume(object row) => (Collider)Get(row, "Volume") ?? ((Component)Get(row, "Chip")).GetComponent<Collider>();
        static Vector3 Local(Transform parent, Vector3 world) => parent != null ? parent.InverseTransformPoint(world) : world;
        static Quaternion Local(Transform parent, Quaternion world) => parent != null ? Quaternion.Inverse(parent.rotation) * world : world;
        static XrHands.HandState State(XrHands hands, bool left, HandSource source, Vector3 origin, Quaternion rotation, Vector3 tip)
        {
            var anchor = left ? hands.LeftAnchor : hands.RightAnchor;
            var aim = left ? hands.LeftAim : hands.RightAim;
            return new XrHands.HandState { Tracked = true, Source = source, Position = Local(anchor.parent, origin), Rotation = Local(anchor.parent, rotation),
                AimOrigin = Local(aim.parent, origin), AimRotation = Local(aim.parent, rotation), PokePoint = Local(hands.Space, tip), PalmPosition = Local(hands.Space, origin), PalmNormal = Vector3.up };
        }
        static XrHands.HandState Neutral(HandSource source) => new XrHands.HandState { Tracked = true, Source = source, Position = new Vector3(0, 1, .3f), AimOrigin = new Vector3(0, 1, .3f),
            PokePoint = new Vector3(5, 5, 5), Rotation = Quaternion.identity, AimRotation = Quaternion.identity };
        static void Frame(XrHands hands, XrHands.HandState left, XrHands.HandState right, bool focus = true) => Call(hands, "ApplyFrame", left, right, focus);
        static void Pump(AnatomyViewer viewer, AnatomyWristMenu menu, AnatomyGrab grab, AnatomyControls controls)
        {
            viewer.InvalidatePick();
            if (grab != null) Call(grab, "Update");
            if (controls != null) Call(controls, "Update");
            Call(menu, "Update");
        }
        static void Rearm(XrHands hands, HandSource source)
        {
            Call(hands, "OnApplicationPause", false);
            Frame(hands, Neutral(source), Neutral(source));
            Frame(hands, Neutral(source), Neutral(source));
        }
        static XrHands.HandState AimAt(AnatomyWristMenu menu, XrHands hands, object row, bool left, HandSource source)
        {
            var collider = Volume(row);
            if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy) throw new InvalidOperationException("Live row collider unavailable: " + Get(row, "Text"));
            Physics.SyncTransforms();
            var direction = menu.PanelTransform.forward.normalized;
            var origin = collider.bounds.center - direction * .16f;
            if (!collider.Raycast(new Ray(origin, direction), out var hit, .32f)) throw new InvalidOperationException("Actual collider ray missed: " + Get(row, "Text"));
            return State(hands, left, source, origin, Quaternion.LookRotation(direction), source == HandSource.Hand ? collider.bounds.center : origin - direction);
        }
        static void Feed(XrHands hands, bool left, HandSource source, XrHands.HandState selected)
        {
            var l = Neutral(source); var r = Neutral(source);
            if (left) l = selected; else r = selected;
            hands.PreferInteractionHand(left);
            Frame(hands, l, r);
        }
        static void Hit(Report report, AnatomyViewer viewer, object row, string context) => Check(report,
            viewer.Pick.Row != null && ReferenceEquals(Get(viewer.Pick.Row, "Row"), row), "Actual global picker hits requested row: " + context);
        static void Press(Report report, AnatomyViewer viewer, AnatomyWristMenu menu, XrHands hands, AnatomyGrab grab, AnatomyControls controls, object row, bool left = false)
        {
            Rearm(hands, HandSource.Controller);
            var s = AimAt(menu, hands, row, left, HandSource.Controller);
            Feed(hands, left, HandSource.Controller, s); viewer.InvalidatePick(); Hit(report, viewer, row, (string)Get(row, "Text"));
            s.Trigger = 1f; Feed(hands, left, HandSource.Controller, s); Pump(viewer, menu, grab, controls);
            s.Trigger = 0f; Feed(hands, left, HandSource.Controller, s); Pump(viewer, menu, grab, controls);
        }

        static async Task RetiredRoutes(Report report, AnatomyViewer viewer)
        {
            Check(report, (int)AnatomyLearningMode.AdultAnatomy == 0 && (int)AnatomyLearningMode.FetalBrain == 1 && (int)AnatomyLearningMode.Movement == 2, "Serialized Adult0/Fetal1/retired2 identities remain stable");
            Check(report, AnatomyViewer.IsLearningModeAvailable(AnatomyLearningMode.AdultAnatomy) && AnatomyViewer.IsLearningModeAvailable(AnatomyLearningMode.FetalBrain)
                && !AnatomyViewer.IsLearningModeAvailable(AnatomyLearningMode.Movement), "Only genuine adult/fetal topics are available");
            foreach (var origin in new[] { AnatomyLearningMode.AdultAnatomy, AnatomyLearningMode.FetalBrain, AnatomyLearningMode.Movement })
                foreach (int direction in new[] { -1, 0, 1 })
                    Check(report, AnatomyViewer.IsLearningModeAvailable(AnatomyViewer.AdjacentLearningMode(origin, direction)), "Topic cycle cannot return retired2: " + origin + "/" + direction);
            await viewer.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy); await Settled(viewer);
            await viewer.OpenRegionAsync("right-elbow"); await Settled(viewer);
            var root = viewer.Body; var position = root.position; var rotation = root.rotation; string region = viewer.RegionKey;
            await viewer.SelectLearningModeAsync(AnatomyLearningMode.Movement); await Settled(viewer);
            Check(report, viewer.LearningMode == AnatomyLearningMode.AdultAnatomy && viewer.RegionKey == region && Vector3.Distance(root.position, position) < 1e-5f && Quaternion.Angle(root.rotation, rotation) < .001f, "Retired public topic request preserves genuine selected anatomy and pose");
            var open = viewer.OpenMovementAsync();
            Check(report, open.IsCompleted, "Retired direct open rejects immediately without starting resource I/O");
            await open; await Settled(viewer); NoRig(report, viewer, "direct OpenMovementAsync");
            foreach (var action in new Action[] { () => viewer.SelectMovementMotion(3), () => viewer.SetMovementManualPoseDegrees(90f), () => viewer.SetMovementMuscleLesson(true), () => viewer.SetMovementKneeLesson(true), () => viewer.ToggleMovementPause() }) action();
            for (int i = 0; i < 8; i++) Call(viewer, "UpdateMovement");
            NoRig(report, viewer, "old joint/lesson/update APIs");
            Check(report, viewer.RegionKey == region && Vector3.Distance(root.position, position) < 1e-5f && Quaternion.Angle(root.rotation, rotation) < .001f, "Old joint APIs cannot move selected adult anatomy");
            var valid = viewer.SelectLearningModeAsync(AnatomyLearningMode.FetalBrain);
            bool observedBusy = viewer.NavigationBusy;
            var rejected = viewer.SelectLearningModeAsync(AnatomyLearningMode.Movement);
            Check(report, viewer.RequestedLearningMode == AnatomyLearningMode.FetalBrain || viewer.LearningMode == AnatomyLearningMode.FetalBrain, "Retired request does not replace valid queued Fetal target");
            await Task.WhenAll(valid, rejected); await Settled(viewer);
            Check(report, viewer.DevelopmentActive && viewer.LearningMode == AnatomyLearningMode.FetalBrain, "Genuine fetal load succeeds across retired request");
            Check(report, observedBusy, "Queued rejection exercised during a real valid load"); NoRig(report, viewer, "Fetal transition");
            var usbMotion = typeof(AnatomyViewer).GetMethod("UsbMotion", Flags);
            if (usbMotion != null)
            {
                bool denied = false;
                try { usbMotion.Invoke(viewer, new object[] { 0, false, 0f }); } catch (TargetInvocationException e) { denied = e.InnerException is InvalidOperationException; }
                Check(report, denied, "Compiled private USB motion route rejects retired module"); NoRig(report, viewer, "private USB rejection");
            }
        }
        static async Task LegacySaves(Report report, AnatomyViewer viewer)
        {
            foreach (int format in new[] { 0, 2 })
            {
                var data = new LegacyInspection { movementFormat = format, movementMuscleLesson = format == 0, movementKneeLesson = format == 2 };
                string raw = JsonUtility.ToJson(data);
                PlayerPrefs.SetString(InspectionKey, raw);
                await viewer.RestoreInspectionAsync(); await Settled(viewer);
                Check(report, viewer.LearningMode == AnatomyLearningMode.AdultAnatomy && viewer.AdultSelectionPending && viewer.RegionKey == "overview", "Legacy movement format" + format + " migrates to unselected genuine anatomy overview");
                Check(report, PlayerPrefs.GetString(InspectionKey) == raw, "Legacy movement format" + format + " original save bytes remain preserved"); NoRig(report, viewer, "legacy format" + format);
            }
            viewer.SaveInspection();
            string current = PlayerPrefs.GetString(InspectionKey);
            Check(report, current.Contains("\"movement\":false") && current.Contains("\"movementFormat\""), "New genuine inspection preserves legacy schema while recording movement inactive");
        }
        static async Task GenuineBrain(Report report, AnatomyViewer viewer)
        {
            await viewer.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy); await Settled(viewer);
            await viewer.OpenRegionAsync("brain-complete"); await Settled(viewer);
            Check(report, viewer.LearningMode == AnatomyLearningMode.AdultAnatomy && viewer.RegionKey == "brain-complete" && viewer.SystemCount > 0, "Dedicated complete brain loads genuine adult anatomy");
            var slots = (IList)Get(viewer, "m_Slots"); int vertices = 0;
            for (int i = 0; i < viewer.SystemCount; i++)
            {
                Check(report, viewer.LayerState(i) == AnatomyLayerState.Active, "Complete brain retains every available primary system active: " + viewer.SystemAt(i).SystemName);
                var filter = (MeshFilter)Get(slots[i], "Filter");
                if (filter.sharedMesh != null) vertices += filter.sharedMesh.vertexCount;
            }
            Check(report, vertices > 0, "Dedicated complete brain has genuine nonempty displayed geometry");
            NoRig(report, viewer, "complete brain");
        }
        static async Task GenuineAnatomy(Report report, AnatomyViewer viewer, AnatomyWristMenu menu, XrHands hands, AnatomyGrab grab, AnatomyControls controls)
        {
            await viewer.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy); await Settled(viewer);
            await viewer.OpenRegionAsync("right-elbow"); await Settled(viewer);
            for (int i = 0; i < viewer.SystemCount; i++)
            {
                string name = viewer.SystemAt(i).SystemName;
                bool expected = name.StartsWith("1:", StringComparison.Ordinal) || name.StartsWith("3:", StringComparison.Ordinal);
                Check(report, viewer.LayerState(i) == (expected ? AnatomyLayerState.Active : AnatomyLayerState.Hidden), "Selected anatomy initial layer budget: " + name);
            }
            report.selectedRegionDefaultVisibleTriangles = viewer.VisibleTriangleCount;
            report.selectedRegionDefaultVisibleSystems = viewer.VisibleSystemCount;
            var slots = (IList)Get(viewer, "m_Slots"); var before = new int[slots.Count];
            for (int i = 0; i < before.Length; i++) before[i] = (int)Get(slots[i], "GeometryRevision");
            Call(viewer, "ApplyFunctionalFilter");
            for (int i = 0; i < before.Length; i++) Check(report, before[i] == (int)Get(slots[i], "GeometryRevision"), "Unchanged functional filter preserves geometry revision: " + i);
            for (int i = 0; i < viewer.SystemCount; i++) viewer.SetLayerState(i, AnatomyLayerState.Active);
            await Settled(viewer);
            for (int i = 0; i < viewer.SystemCount; i++) Check(report, viewer.LayerState(i) == AnatomyLayerState.Active, "User can enable retained genuine system: " + viewer.SystemAt(i).SystemName);
            report.selectedRegionAllVisibleTriangles = viewer.VisibleTriangleCount;
            report.selectedRegionAllVisibleSystems = viewer.VisibleSystemCount;
            viewer.SetCoveringFasciaVisible(false); await Settled(viewer);
            menu.ForceVisible = false; Call(menu, "SetVisible", false);
            int system = -1, target = -1;
            for (int i = 0; i < viewer.SystemCount; i++) if (viewer.SystemAt(i).SystemName.StartsWith("4:", StringComparison.Ordinal)) system = i;
            Check(report, system >= 0, "Genuine muscular anatomy is retained");
            // ALL-layer availability above is intentionally separate from a clear muscle-picking scenario.
            // These are the same public layer controls available to users; no fake pick or hidden geometry rewrite.
            for (int i = 0; i < viewer.SystemCount; i++) viewer.SetLayerState(i, i == system ? AnatomyLayerState.Active : AnatomyLayerState.Hidden);
            await Settled(viewer);
            Check(report, viewer.VisibleSystemCount == 1, "Exact-identity pick scenario is explicit Muscular-only view");
            var meshData = viewer.SystemAt(system);
            for (int i = 0; i < meshData.Structures.Count; i++) if (meshData.Structures[i].name.IndexOf("Long head of biceps brachii", StringComparison.OrdinalIgnoreCase) >= 0) { target = i; break; }
            Check(report, target >= 0, "Exact named biceps target exists in selected source anatomy");
            var filter = (MeshFilter)Get(slots[system], "Filter"); var collider = (MeshCollider)Get(slots[system], "Collider");
            var pickIds = (int[])Get(slots[system], "PickIds"); var mesh = collider.sharedMesh;
            Check(report, collider.enabled && mesh != null, "Muscular collider is live for exact-identity scenario");
            report.exactPickObjectActive = collider.gameObject.activeInHierarchy;
            report.exactPickMeshBoundsSize = mesh.bounds.size; report.exactPickWorldBoundsSize = collider.bounds.size;
            report.exactPickWorldScale = collider.transform.lossyScale;
            Check(report, report.exactPickObjectActive, "Muscular collider object is active in scene hierarchy");
            var vertices = mesh.vertices; var triangles = mesh.triangles; bool exact = false, allAimsMatch = true;
            report.exactPickTargetSystem = system; report.exactPickTargetStructure = target; report.exactPickTargetName = meshData.Structures[target].name;
            report.exactPickColliderTriangles = triangles.Length / 3; report.exactPickRenderTriangles = filter.sharedMesh.triangles.Length / 3;
            report.exactPickColliderSameAsRender = ReferenceEquals(mesh, filter.sharedMesh);
            Check(report, pickIds.Length == triangles.Length / 3, "Exact-identity candidate faces use collider topology and its matching owner map");
            var candidates = new List<int>(); for (int t = 0; t < pickIds.Length; t++) if (pickIds[t] == target) candidates.Add(t);
            Check(report, candidates.Count > 0, "Exact biceps owns actual collider faces");
            Rearm(hands, HandSource.Controller); Physics.SyncTransforms();
            int samples = Mathf.Min(64, candidates.Count);
            for (int sample = 0; sample < samples && !exact; sample++)
            {
                int t = candidates[(int)((long)sample * (candidates.Count - 1) / Mathf.Max(1, samples - 1))];
                int a = triangles[t * 3], b = triangles[t * 3 + 1], c = triangles[t * 3 + 2];
                var wa = collider.transform.TransformPoint(vertices[a]); var wb = collider.transform.TransformPoint(vertices[b]); var wc = collider.transform.TransformPoint(vertices[c]);
                var center = (wa + wb + wc) / 3f; var cross = Vector3.Cross(wb - wa, wc - wa);
                float crossSquared = cross.sqrMagnitude; report.exactPickCandidateFaces++;
                report.exactPickMinimumCrossSquared = Mathf.Min(report.exactPickMinimumCrossSquared, crossSquared);
                report.exactPickMaximumCrossSquared = Mathf.Max(report.exactPickMaximumCrossSquared, crossSquared);
                // Vector3.normalized zeros small valid world-space triangle areas on miniature anatomy.
                // Normalize explicitly, rejecting only numerically degenerate faces rather than all tiny faces.
                if (!(crossSquared > 1e-24f) || float.IsInfinity(crossSquared)) { report.exactPickDegenerateFaces++; continue; }
                var normal = cross / Mathf.Sqrt(crossSquared);
                // Distributed faces and both geometric-normal sides avoid assuming the first source faces are exposed.
                for (int side = 0; side < 2 && !exact; side++)
                {
                    var direction = side == 0 ? -normal : normal; var origin = center - direction * .08f;
                    var s = State(hands, false, HandSource.Controller, origin, Quaternion.LookRotation(direction), origin - direction);
                    Feed(hands, false, HandSource.Controller, s); viewer.InvalidatePick(); var picked = viewer.Pick;
                    var actualOrigin = hands.InteractionAim.position; var actualDirection = hands.InteractionAim.forward.normalized;
                    bool direct = collider.Raycast(new Ray(actualOrigin, actualDirection), out var directHit, 3f);
                    int directOwner = direct && directHit.triangleIndex >= 0 && directHit.triangleIndex < pickIds.Length ? pickIds[directHit.triangleIndex] : -1;
                    bool aimMatches = Vector3.Distance(origin, actualOrigin) < 1e-5f && Vector3.Dot(direction, actualDirection) > .99999f;
                    allAimsMatch &= aimMatches; if (directOwner == target) report.exactPickDirectTargetHits++;
                    string pickedName = picked.OnBody && picked.System < viewer.SystemCount && picked.Structure < viewer.SystemAt(picked.System).Structures.Count ? viewer.SystemAt(picked.System).Structures[picked.Structure].name : null;
                    report.exactPickSamples.Add(new PickSample { candidateTriangle = t, directHit = direct, directTriangle = direct ? directHit.triangleIndex : -1,
                        directOwner = directOwner, directName = directOwner >= 0 && directOwner < meshData.Structures.Count ? meshData.Structures[directOwner].name : null,
                        directOwnedTarget = directOwner == target, directDistance = direct ? directHit.distance : 0f,
                        pickedOnBody = picked.OnBody, pickedRow = picked.Row != null, pickedSystem = picked.System, pickedStructure = picked.Structure,
                        pickedName = pickedName, pickedDistance = picked.Distance, intendedOrigin = origin, intendedDirection = direction,
                        actualOrigin = actualOrigin, actualDirection = actualDirection, aimMatches = aimMatches, armed = hands.Armed });
                    exact = picked.OnBody && picked.System == system && picked.Structure == target;
                }
            }
            Check(report, report.exactPickSamples.Count > 0, "At least one nondegenerate candidate casts a recorded actual ray");
            Check(report, allAimsMatch, "Controlled XrHands pose produces the intended actual global aim ray");
            Check(report, report.exactPickDirectTargetHits > 0, "At least one sampled actual muscular collider ray directly reaches the exact named biceps target");
            Check(report, exact, "Actual global picker resolves the exact requested biceps structure ID, not merely any muscle");
            Check(report, viewer.FindAndSelectStructure("biceps", isolate: false, pin: true) && viewer.IsHighlighted && viewer.LabelPinned && viewer.PointedEntry != null && viewer.PointedEntry.name.IndexOf("biceps", StringComparison.OrdinalIgnoreCase) >= 0, "Centroid structure search selects and pins matching structure");
            Check(report, viewer.StepStructure(1, pin: true) && viewer.IsHighlighted && viewer.LabelPinned, "Centroid structure stepping advances to next visible structure");
            if (viewer.LabelPinned) viewer.TogglePin();
            viewer.ClearFocus();
            viewer.SetCoveringFasciaVisible(true); await Settled(viewer);
            menu.ForceVisible = true; menu.ShowSources(); Call(menu, "Update"); Call(menu, "RefreshStates");
        }
        static async Task BiomechanicsValidation(Report report, AnatomyViewer viewer, AnatomyWristMenu menu, XrHands hands, AnatomyGrab grab, AnatomyControls controls, string evidenceDirectory)
        {
            menu.ForceVisible = true; menu.ShowSources(); Call(menu, "Update"); await Frames(3);
            Press(report, viewer, menu, hands, grab, controls, Row(menu, "JOINT ACTION"));
            await Settled(viewer);
            Check(report, viewer.BiomechanicsActive && Get(menu, "m_Page").ToString() == "Biomechanics", "Dashboard JOINT ACTION row opens real Z-Anatomy Biomechanics Action Mode");

            foreach (var joint in new[] { BiomechanicsJointId.Elbow, BiomechanicsJointId.Knee, BiomechanicsJointId.Shoulder, BiomechanicsJointId.Jaw })
            {
                var spec = AnatomyViewer.BiomechanicsCatalog[(int)joint];
                Press(report, viewer, menu, hands, grab, controls, Row(menu, spec.ShortTitle));
                await Settled(viewer);
                Call(menu, "Update"); Call(menu, "RefreshStates");
                Check(report, viewer.BiomechanicsActive && viewer.ActiveBiomechanicsJoint == joint && viewer.RegionKey == spec.RegionKey,
                    "Biomechanics joint selector opens genuine Z-Anatomy region: " + spec.ShortTitle + " -> " + spec.RegionKey);
                NoRig(report, viewer, "biomechanics " + spec.ShortTitle);
                Check(report, viewer.BiomechanicsMatchedAgonistCount > 0 && viewer.BiomechanicsMatchedAntagonistCount > 0,
                    "Real Z-Anatomy agonist and antagonist muscle meshes matched for " + spec.ShortTitle);
                Check(report, viewer.BiomechanicsMatchedOriginCount > 0 && viewer.BiomechanicsMatchedInsertionCount > 0,
                    "Real Z-Anatomy Origin (.or) and Insertion (.er) bony attachment meshes matched for " + spec.ShortTitle);
                Check(report, Vector3.Distance(viewer.BiomechanicsAgonistOriginLocal, viewer.BiomechanicsAgonistInsertionLocal) > 0.01f &&
                              Vector3.Distance(viewer.BiomechanicsAntagonistOriginLocal, viewer.BiomechanicsAntagonistInsertionLocal) > 0.01f,
                    "Origin-Insertion 3D tension vectors have non-degenerate anatomical span for " + spec.ShortTitle);

                Press(report, viewer, menu, hands, grab, controls, Row(menu, "AGONIST: " + spec.PrimaryActionName.ToUpperInvariant()));
                Vector3 agoInsPos = viewer.BiomechanicsAgonistInsertionLocal;
                Check(report, viewer.BiomechanicsPhase > 0.7f && viewer.BiomechanicsAgonistActivation > viewer.BiomechanicsAntagonistActivation,
                    "Agonist action trigger activates concentric agonist state for " + spec.ShortTitle);

                Press(report, viewer, menu, hands, grab, controls, Row(menu, "ANTAGONIST: " + spec.SecondaryActionName.ToUpperInvariant()));
                Vector3 antInsPos = viewer.BiomechanicsAgonistInsertionLocal;
                Check(report, viewer.BiomechanicsPhase < 0.3f && viewer.BiomechanicsAntagonistActivation > viewer.BiomechanicsAgonistActivation,
                    "Antagonist action trigger activates reciprocal antagonist state for " + spec.ShortTitle);
                Check(report, Vector3.Distance(agoInsPos, antInsPos) > 0.005f,
                    "Real-time 3D joint articulation rotates distal insertion arc between agonist and antagonist poses for " + spec.ShortTitle);

                for (int step = 0; step < 4; step++)
                {
                    viewer.SetBiomechanicsLessonStep(step);
                    Check(report, viewer.BiomechanicsLessonStep == step, "Explanatory lesson sequence step " + (step + 1) + "/4 reachable for " + spec.ShortTitle);
                }
                for (int role = 0; role < 4; role++)
                {
                    Check(report, viewer.FocusBiomechanicsRole(role) && viewer.IsHighlighted && viewer.LabelPinned,
                        "3D centroid focus selects and pins role " + role + " for " + spec.ShortTitle);
                }
                if (viewer.LabelPinned) viewer.TogglePin();
                viewer.ClearFocus();
            }

            // Validate that no 3D floating text labels obstruct the 3D joint view
            var bioOverlay = (Transform)Get(viewer, "m_BiomechanicsOverlayRoot");
            Check(report, bioOverlay != null && bioOverlay.GetComponentsInChildren<TMP_Text>(true).Length == 0,
                "Biomechanics 3D overlay has zero obstructing floating 3D text labels over the joint");

            // Validate transparent RGBA splash emblem & Clinical Holographic Scan Intro (1.5s then Destroy)
            Check(report, viewer.SplashEmblemTexture != null && viewer.SplashEmblemTexture.width >= 512 && viewer.SplashEmblemTexture.GetPixel(0, 0).a < 0.02f,
                "Transparent RGBA splash emblem (Assets/Resources/splash.png) loads with true corner alpha transparency");
            viewer.TriggerClinicalScanSweep(showEmblem: true, duration: 0.6f);
            Check(report, viewer.ClinicalScanActive, "Clinical Holographic Scan Intro activates horizontal scanner sweep");
            await Frames(4);
            Check(report, viewer.ClinicalScanProgress > 0f, "Clinical Holographic Scan Intro advances vertical sweep progress");
            viewer.StopClinicalScanSweep();
            Check(report, !viewer.ClinicalScanActive && Get(viewer, "m_SplashEmblemRenderer") == null,
                "Clinical Holographic Scan Intro stops and destroys splash emblem GameObject cleanly");

            // Capture settled evidence on Elbow Flexion/Extension in Step 3 (Agonist Concentric Contraction)
            Press(report, viewer, menu, hands, grab, controls, Row(menu, "ELBOW"));
            await Settled(viewer);
            viewer.SetBiomechanicsLessonStep(2);
            Call(menu, "Update"); Call(menu, "RefreshStates");
            await AnatomyCandidateCapture.CaptureSettledAsync(viewer, menu, evidenceDirectory, "biomechanics-origin-insertion");
            PanelTextOrder(report, menu, "biomechanics-origin-insertion");

            // Validate grabbing/extracting a muscle in Joint Action and restoring via RestoreAllAnatomy
            int muscSys = -1, muscStruct = -1;
            for (int s = 0; s < viewer.SystemCount; s++)
            {
                if (!viewer.SystemAt(s).SystemName.StartsWith("4:", StringComparison.Ordinal)) continue;
                muscSys = s;
                for (int i = 0; i < viewer.SystemAt(s).Structures.Count; i++)
                {
                    if (viewer.SystemAt(s).Structures[i].name.IndexOf("biceps", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        muscStruct = i;
                        break;
                    }
                }
            }
            var extractedGo = viewer.ExtractFromBody(muscSys, muscStruct);
            Check(report, extractedGo != null && viewer.ExtractedCount == 1, "Muscle mesh can be extracted in Joint Action mode for 3D inspection");
            viewer.RestoreAllAnatomy();
            await Settled(viewer);
            Check(report, viewer.ExtractedCount == 0 && viewer.BiomechanicsActive, "RestoreAllAnatomy snaps extracted muscle back into joint while preserving Joint Action mode");

            Press(report, viewer, menu, hands, grab, controls, Row(menu, "ATLAS VIEW"));
            await Settled(viewer);
            Call(menu, "Update"); Call(menu, "RefreshStates");
            Check(report, !viewer.BiomechanicsActive && Get(menu, "m_Page").ToString() == "Sources", "ATLAS VIEW exits Biomechanics mode and returns to main dashboard");

            // Validate High-Detail Macro 3D Organ Focus Presets (EYE 3D) & Wireframe Mode
            Press(report, viewer, menu, hands, grab, controls, Row(menu, "EYE 3D"));
            await Settled(viewer);
            Call(menu, "Update"); Call(menu, "RefreshStates");
            Check(report, viewer.MacroOrganFocusActive && viewer.ActiveMacroOrgan == MacroOrganId.Eye && viewer.Body.localScale.x > 4f,
                "Macro 3D Organ Focus Preset (EYE 3D) isolates ocular anatomy and scales to macro inspection size");
            await AnatomyCandidateCapture.CaptureSettledAsync(viewer, menu, evidenceDirectory, "eye-macro-3d");
            PanelTextOrder(report, menu, "eye-macro-3d");

            Press(report, viewer, menu, hands, grab, controls, Row(menu, "Wireframe"));
            await Frames(3);
            Call(menu, "Update"); Call(menu, "RefreshStates");
            var wfMat = (Material)Get(viewer, "m_WireframeMaterial");
            Check(report, viewer.WireframeMode && wfMat != null &&
                wfMat.color.r >= 0.80f && wfMat.color.g >= 0.80f && wfMat.color.b >= 0.80f &&
                Mathf.Abs(wfMat.color.r - wfMat.color.b) < 0.06f && wfMat.color.a <= 0.45f,
                "Wireframe render mode button activates translucent gray-white MeshTopology.Lines medical wireframe overlay (no cyan-blue)");
            await AnatomyCandidateCapture.CaptureSettledAsync(viewer, menu, evidenceDirectory, "wireframe-mode");
            PanelTextOrder(report, menu, "wireframe-mode");

            viewer.SetWireframeMode(false);
            viewer.ClearMacroOrganFocus();
            await viewer.OpenRegionAsync("right-elbow");
            await Settled(viewer);
            menu.ShowSources(); Call(menu, "Update"); Call(menu, "RefreshStates");
        }

        static async Task TopicInput(Report report, AnatomyViewer viewer, AnatomyWristMenu menu, XrHands hands, AnatomyGrab grab, AnatomyControls controls)
        {
            menu.ForceVisible = true; menu.ShowSources(); Call(menu, "Update"); await Frames(3);
            foreach (var row in (IList)Get(menu, "m_Rows")) Check(report, ((string)Get(row, "Text")).IndexOf("MUSCULOSKELETAL", StringComparison.OrdinalIgnoreCase) < 0, "No retired motion dashboard row: " + Get(row, "Text"));
            foreach (string topic in new[] { "Fetal brain", "Human anatomy" })
            {
                Press(report, viewer, menu, hands, grab, controls, Row(menu, topic)); await Settled(viewer);
                Check(report, topic == "Fetal brain" ? viewer.DevelopmentActive : viewer.LearningMode == AnatomyLearningMode.AdultAnatomy, "Real topic row input dispatch reaches " + topic); NoRig(report, viewer, topic);
                menu.ShowSources(); Call(menu, "Update");
            }
            for (int i = 0; i < 4; i++)
            {
                var before = viewer.LearningMode;
                Press(report, viewer, menu, hands, grab, controls, Row(menu, i < 2 ? "Next topic:" : "Previous topic:", true), i % 2 != 0); await Settled(viewer);
                Check(report, viewer.LearningMode != before && AnatomyViewer.IsLearningModeAvailable(viewer.LearningMode), "Actual arrow dispatch cycles only genuine topics: " + i); NoRig(report, viewer, "arrow" + i);
                menu.ShowSources(); Call(menu, "Update");
            }
        }
        static void PanelInput(Report report, AnatomyViewer viewer, AnatomyWristMenu menu, XrHands hands, AnatomyGrab grab, AnatomyControls controls)
        {
            foreach (var source in new[] { HandSource.Controller, HandSource.Hand })
            {
                menu.ForceVisible = true; menu.ShowSources(); Call(menu, "Update"); var row = Header(menu);
                Check(report, ((string)Get(row, "Text")).IndexOf("ABOUT", StringComparison.OrdinalIgnoreCase) < 0, "Main grab header has no About action/text: " + source);
                Rearm(hands, source); var s = AimAt(menu, hands, row, false, source);
                Feed(hands, false, source, s); viewer.InvalidatePick(); Hit(report, viewer, row, "grab header " + source);
                if (source == HandSource.Controller) s.Grip = 1f; else s.Trigger = 1f;
                var originalBody = viewer.Body.position; var originalPanel = menu.PanelTransform.position;
                Feed(hands, false, source, s); Pump(viewer, menu, grab, controls);
                Check(report, menu.IsMovingPanel && menu.IsInteractingWithPanel, "Actual " + source + " header input acquires panel capture");
                var delta = new Vector3(.07f, .04f, -.03f); var anchor = hands.RightAnchor;
                s.Position += anchor.parent != null ? anchor.parent.InverseTransformVector(delta) : delta;
                Feed(hands, false, source, s); Pump(viewer, menu, grab, controls);
                Check(report, Vector3.Distance(menu.PanelTransform.position, originalPanel) > .035f, "Held " + source + " header input moves actual panel");
                Check(report, Vector3.Distance(viewer.Body.position, originalBody) < 1e-5f && !grab.IsHoldingBody && !grab.IsDraggingJoint, "Panel capture excludes body/joint manipulation: " + source);
                s.Grip = s.Trigger = 0f; Feed(hands, false, source, s); Pump(viewer, menu, grab, controls);
                Check(report, !menu.IsMovingPanel && Get(menu, "m_Page").ToString() == "Sources", "Header release stays on dashboard: " + source);
                // Start through the same real input path, then test lifecycle cancellation.
                row = Header(menu); s = AimAt(menu, hands, row, false, source); Rearm(hands, source);
                if (source == HandSource.Controller) s.Grip = 1f; else s.Trigger = 1f;
                Feed(hands, false, source, s); Pump(viewer, menu, grab, controls);
                Check(report, menu.IsMovingPanel, "Header reacquires before focus loss: " + source);
                Call(hands, "OnApplicationPause", true); Frame(hands, Neutral(source), Neutral(source), false); Pump(viewer, menu, grab, controls);
                Check(report, !menu.IsMovingPanel && !menu.IsInteractingWithPanel, "Focus loss releases panel capture: " + source);
                Call(hands, "OnApplicationPause", false); Feed(hands, false, source, s); Pump(viewer, menu, grab, controls);
                Check(report, !menu.IsMovingPanel && !hands.Armed, "Held input on focus return cannot reacquire: " + source);
                Rearm(hands, source); menu.ForceVisible = true; menu.ShowSources(); Call(menu, "Update");
                row = Header(menu); s = AimAt(menu, hands, row, false, source);
                if (source == HandSource.Controller) s.Grip = 1f; else s.Trigger = 1f;
                Feed(hands, false, source, s); Pump(viewer, menu, grab, controls); menu.RecenterPanel();
                Check(report, !menu.IsMovingPanel, "Recenter cancels active panel capture: " + source);
                Rearm(hands, source); Pump(viewer, menu, grab, controls);
            }
            Rearm(hands, HandSource.Controller); menu.ShowControls(); Call(menu, "Update");
            float scale = menu.PanelScale;
            Press(report, viewer, menu, hands, grab, controls, Row(menu, "PANEL +"));
            Check(report, menu.PanelScale > scale && menu.PanelScale <= AnatomyWristMenu.MaxPanelScale, "Actual resize row dispatch increases panel scale");
            for (int i = 0; i < 8; i++) Press(report, viewer, menu, hands, grab, controls, Row(menu, "PANEL +"));
            Check(report, Mathf.Abs(menu.PanelScale - AnatomyWristMenu.MaxPanelScale) < 1e-4f, "Repeated real resize input clamps maximum");
            for (int i = 0; i < 12; i++) Press(report, viewer, menu, hands, grab, controls, Row(menu, "PANEL -"));
            Check(report, Mathf.Abs(menu.PanelScale - AnatomyWristMenu.MinPanelScale) < 1e-4f, "Repeated real resize input clamps minimum");
            menu.ShowSources(); Call(menu, "Update"); NoRig(report, viewer, "panel input regression");
        }

        static void PanelTextOrder(Report report, AnatomyWristMenu menu, string context)
        {
            var root = menu.PanelTransform; var title = (TMP_Text)Get(menu, "m_Title");
            bool headerGlyphs = false;
            if (title.textInfo != null) for (int i = 0; i < title.textInfo.characterCount; i++) headerGlyphs |= title.textInfo.characterInfo[i].isVisible;
            Check(report, root.gameObject.activeInHierarchy && title.gameObject.activeInHierarchy && title.enabled && headerGlyphs,
                "Settled actual header has visible glyph geometry: " + context);
            var fontMaterials = new HashSet<Material>(); var glassShaders = new HashSet<Shader>();
            foreach (var text in root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (text.fontSharedMaterial != null) fontMaterials.Add(text.fontSharedMaterial);
                if (text.textInfo != null) foreach (var info in text.textInfo.meshInfo) if (info.material != null) fontMaterials.Add(info.material);
            }
            foreach (var panel in root.GetComponentsInChildren<HoloPanel>(true)) if (panel.GlassMaterial != null) glassShaders.Add(panel.GlassMaterial.shader);
            var fonts = new List<DrawRow>(); var glass = new List<DrawRow>();
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var filter = renderer.GetComponent<MeshFilter>();
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy || filter == null || filter.sharedMesh == null || filter.sharedMesh.vertexCount == 0) continue;
                bool isFont = false, isGlass = false; int minimum = int.MaxValue, maximum = int.MinValue;
                foreach (var material in renderer.sharedMaterials)
                {
                    if (material == null) continue;
                    isFont |= fontMaterials.Contains(material); isGlass |= glassShaders.Contains(material.shader);
                    minimum = Mathf.Min(minimum, material.renderQueue); maximum = Mathf.Max(maximum, material.renderQueue);
                }
                if (!isFont && !isGlass) continue;
                var row = new DrawRow { context = context, kind = isFont ? "font" : "glass", renderer = renderer.name,
                    sortingLayer = SortingLayer.GetLayerValueFromID(renderer.sortingLayerID), sortingOrder = renderer.sortingOrder,
                    minimumQueue = minimum, maximumQueue = maximum, vertices = filter.sharedMesh.vertexCount };
                report.panelDraws.Add(row); if (isFont) fonts.Add(row); else glass.Add(row);
            }
            Check(report, fonts.Count > 0 && glass.Count > 0, "Settled panel has actual nonempty enabled font and glass draws: " + context);
            foreach (var font in fonts) foreach (var surface in glass)
                Check(report, font.minimumQueue >= surface.maximumQueue &&
                    (font.sortingLayer > surface.sortingLayer || (font.sortingLayer == surface.sortingLayer && font.sortingOrder > surface.sortingOrder)),
                    "Actual font draw sorts after glass without relying on camera distance: " + context + "/" + font.renderer + "/" + surface.renderer);
        }

        public static async Task Run(AnatomyViewer viewer, string evidenceDirectory)
        {
            if (string.IsNullOrWhiteSpace(evidenceDirectory)) throw new InvalidOperationException("Unique ANATOMY_RETIRED_MOTION_EVIDENCE directory is required");
            Directory.CreateDirectory(evidenceDirectory);
            var report = new Report { startedUtc = DateTime.UtcNow.ToString("O"), applicationVersion = Application.version,
                applicationVersionCode = UnityEditor.PlayerSettings.Android.bundleVersionCode, unityVersion = Application.unityVersion };
            string output = Path.Combine(evidenceDirectory, "retired-motion-validation-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffffffZ") + ".json");
            bool hadSave = PlayerPrefs.HasKey(InspectionKey); string saved = PlayerPrefs.GetString(InspectionKey, "");
            bool hadTheme = PlayerPrefs.HasKey("AnatomyXR.LightPanel"); int theme = PlayerPrefs.GetInt("AnatomyXR.LightPanel");
            bool hadScale = PlayerPrefs.HasKey("AnatomyXR.PanelScale"); float storedScale = PlayerPrefs.GetFloat("AnatomyXR.PanelScale");
            var hands = viewer.GetComponent<XrHands>(); var menu = viewer.GetComponent<AnatomyWristMenu>(); var grab = viewer.GetComponent<AnatomyGrab>(); var controls = viewer.GetComponent<AnatomyControls>();
            bool handsEnabled = hands.enabled, menuEnabled = menu.enabled, grabEnabled = grab.enabled, controlsEnabled = controls.enabled;
            bool originalVisible = menu.ForceVisible, fascia = viewer.CoveringFasciaVisible; float panelScale = menu.PanelScale;
            var originalLeft = hands.Left; var originalRight = hands.Right;
            try
            {
                foreach (string relative in new[] { "Assets/Anatomy/Editor/AnatomyRetiredMotionValidation.cs", "Assets/Anatomy/Editor/AnatomyCompleteStructureValidation.cs", "Assets/Anatomy/Editor/AnatomyCandidateCapture.cs", "Assets/Anatomy/Core/XrHands.cs", "Assets/Anatomy/Scripts/AnatomyMovement.cs", "Assets/Anatomy/Scripts/AnatomyMovementDashboard.cs", "Assets/Anatomy/Scripts/AnatomyRegions.cs", "Assets/Anatomy/Scripts/AnatomyLearningNavigation.cs", "Assets/Anatomy/Scripts/AnatomySavedInspection.cs", "Assets/Anatomy/Scripts/AnatomyGrab.cs", "Assets/Anatomy/Scripts/AnatomyDashboard.cs", "Assets/Anatomy/Scripts/AnatomyWristMenu.cs", "Assets/Anatomy/Scripts/AnatomyPanelBatch.cs", "Assets/Anatomy/Scripts/AnatomyPresentation.cs", "Assets/Anatomy/Scripts/AnatomyViewer.cs" })
                {
                    string full = Path.Combine(Directory.GetCurrentDirectory(), relative);
                    using (var sha = SHA256.Create()) report.sources.Add(new SourceRow { path = full, sha256 = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(full))).Replace("-", "").ToLowerInvariant() });
                }
                await Settled(viewer);
                // Preserve provider state and use the existing handler methods deterministically; no fake viewer.Pick injection.
                hands.enabled = false; menu.enabled = false; grab.enabled = false; controls.enabled = false;
                Rearm(hands, HandSource.Controller);
                await RetiredRoutes(report, viewer);
                await LegacySaves(report, viewer);
                await AnatomyCompleteStructureValidation.Run(evidenceDirectory);
                Check(report, true, "Actual shared-loader complete-structure geometry, identities, normals and topology checks pass with legacy-cut negative control; see unique companion report");
                await GenuineBrain(report, viewer);
                await GenuineAnatomy(report, viewer, menu, hands, grab, controls);
                Call(menu, "RefreshStates");
                await AnatomyCandidateCapture.CaptureSettledAsync(viewer, menu, evidenceDirectory, "adult-regression");
                PanelTextOrder(report, menu, "adult-regression");
                await BiomechanicsValidation(report, viewer, menu, hands, grab, controls, evidenceDirectory);
                await TopicInput(report, viewer, menu, hands, grab, controls);
                PanelInput(report, viewer, menu, hands, grab, controls);
                await AnatomyCandidateCapture.CaptureSettledAsync(viewer, menu, evidenceDirectory, "panel-regression");
                PanelTextOrder(report, menu, "panel-regression");
                string storeCoverDir = Environment.GetEnvironmentVariable("ANATOMY_STORE_COVER_DIR");
                if (!string.IsNullOrEmpty(storeCoverDir))
                {
                    Directory.CreateDirectory(storeCoverDir);
                    AnatomyStoreCapture.Render(viewer, Path.Combine(storeCoverDir, "cover-landscape.png"), 2560, 1440, true, false);
                    AnatomyStoreCapture.Render(viewer, Path.Combine(storeCoverDir, "cover-square.png"), 1440, 1440, true, false);
                    AnatomyStoreCapture.Render(viewer, Path.Combine(storeCoverDir, "cover-portrait.png"), 1008, 1440, true, false);
                    AnatomyStoreCapture.Render(viewer, Path.Combine(storeCoverDir, "hero.png"), 3000, 900, true, false);
                    AnatomyStoreCapture.Render(viewer, Path.Combine(storeCoverDir, "mini-landscape.png"), 1080, 360, true, false);
                    AnatomyStoreCapture.Render(viewer, Path.Combine(storeCoverDir, "icon.png"), 512, 512, true, false);
                    AnatomyStoreCapture.Render(viewer, Path.Combine(storeCoverDir, "logo.png"), 1800, 500, true, true);
                }
                report.passed = true;
                Debug.Log("[AnatomyRetiredMotionValidation] PASS " + report.checks.Count + " checks; synthetic input only; " + output);
            }
            catch (Exception error) { report.error = error.ToString(); throw; }
            finally
            {
                try
                {
                    Call(menu, "CancelDrag"); grab.AbandonAll(); Call(hands, "OnApplicationPause", false);
                    viewer.SetCoveringFasciaVisible(fascia); menu.SetPanelScale(panelScale); menu.ForceVisible = originalVisible;
                    Frame(hands, originalLeft, originalRight); hands.enabled = handsEnabled; menu.enabled = menuEnabled; grab.enabled = grabEnabled; controls.enabled = controlsEnabled;
                }
                finally
                {
                    if (hadSave) PlayerPrefs.SetString(InspectionKey, saved); else PlayerPrefs.DeleteKey(InspectionKey);
                    if (hadTheme) PlayerPrefs.SetInt("AnatomyXR.LightPanel", theme); else PlayerPrefs.DeleteKey("AnatomyXR.LightPanel");
                    if (hadScale) PlayerPrefs.SetFloat("AnatomyXR.PanelScale", storedScale); else PlayerPrefs.DeleteKey("AnatomyXR.PanelScale");
                    PlayerPrefs.Save(); report.completedUtc = DateTime.UtcNow.ToString("O"); File.WriteAllText(output, JsonUtility.ToJson(report, true));
                }
            }
        }
    }
}
