using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Anatomy.EditorTools
{
    /// <summary>Whole-body two-hand pose regressions. Synthetic Editor input, not headset validation.</summary>
    public static class AnatomyTwoHandValidation
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly List<string> Checks = new List<string>();
        static Report s_Report;
        static Fixture s_Fixture;

        [Serializable] sealed class Report
        {
            public bool passed, physicalDeviceTested;
            public string unityVersion, runtimeSha256, failure, timestampUtc;
            public string[] checks;
            public Vector3 lateralBefore, lateralExpected, lateralActual;
            public int passedChecks;
        }

        sealed class Fixture : IDisposable
        {
            public readonly GameObject Host, HeadObject, BodyObject;
            public readonly Camera Head;
            public readonly AnatomyViewer Viewer;
            public readonly AnatomyControls Controls;
            public readonly XrHands Hands;
            public Vector3 Midpoint = new Vector3(.10f, 1.25f, .45f);
            public Vector3 Axis = Vector3.right;
            public float Span = .30f;
            public HandSource Source = HandSource.Controller;

            public Fixture()
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                HeadObject = new GameObject("Two-hand fixture head");
                Head = HeadObject.AddComponent<Camera>();
                Head.tag = "MainCamera"; Head.depth = 100f;
                Head.transform.SetPositionAndRotation(new Vector3(.3f, 1.6f, -.2f),
                    Quaternion.Euler(12f, 31f, 4f));
                Host = new GameObject("Two-hand fixture controls");
                Viewer = Host.AddComponent<AnatomyViewer>();
                Hands = Host.AddComponent<XrHands>();
                if (Hands.LeftAnchor == null) Call(Hands, "Awake");
                Controls = Host.AddComponent<AnatomyControls>();
                Call(Controls, "Awake");
                BodyObject = new GameObject("Two-hand fixture body");
                Set(Viewer, "m_Root", BodyObject.transform);
                Set(Viewer, "m_AnchorFwd", HeadRig.FlatForward(Head.transform));
                Viewer.SetBodyHeight(.30f);
                Pose(Head.transform.position + HeadRig.FlatForward(Head.transform) * .65f -
                    Vector3.up * .18f, Quaternion.Euler(24f, 57f, -13f));
                Frame(0f, 0f);
                Check(Hands.Armed, "Neutral actual XrHands frame arms the controls");
            }

            public Transform Body => BodyObject.transform;
            public void Pose(Vector3 position, Quaternion rotation) => Viewer.SetBodyPose(position, rotation);
            public void Frame(float leftGrip, float rightGrip, bool focus = true,
                bool leftTracked = true, bool rightTracked = true, bool suppressed = false)
            {
                var left = State(Midpoint - Axis.normalized * Span * .5f, leftGrip, leftTracked, suppressed);
                var right = State(Midpoint + Axis.normalized * Span * .5f, rightGrip, rightTracked, suppressed);
                Call(Hands, "ApplyFrame", left, right, focus);
            }
            XrHands.HandState State(Vector3 position, float grip, bool tracked, bool suppressed) =>
                new XrHands.HandState {
                    Tracked = tracked, Source = Source, InputSuppressed = suppressed,
                    Position = position, Rotation = Quaternion.identity,
                    AimOrigin = position, AimRotation = Quaternion.identity, Grip = grip
                };
            public bool Gesture() => (bool)Call(Controls, "TwoHandedBody");
            public void Release()
            {
                Frame(0f, 0f); Check(!Gesture(), "Released grips end the body gesture");
            }
            public void Dispose()
            {
                Object.DestroyImmediate(BodyObject);
                Object.DestroyImmediate(Host);
                Object.DestroyImmediate(HeadObject);
            }
        }

        public static void Run()
        {
            string directory = Environment.GetEnvironmentVariable("ANATOMY_VALIDATION_DIR");
            if (string.IsNullOrEmpty(directory) || !Path.IsPathRooted(directory))
                throw new InvalidOperationException("Set absolute external ANATOMY_VALIDATION_DIR.");
            directory = Path.GetFullPath(directory);
            if (directory.StartsWith(Path.GetFullPath(Application.dataPath), StringComparison.Ordinal))
                throw new InvalidOperationException("Validation evidence must be outside Assets.");
            Directory.CreateDirectory(directory);
            string output = Path.Combine(directory, "two-hand-validation.json");
            if (File.Exists(output)) throw new InvalidOperationException("Use a fresh evidence directory.");
            Checks.Clear();
            s_Report = new Report {
                unityVersion = Application.unityVersion,
                runtimeSha256 = Hash(Path.Combine(Application.dataPath, "Anatomy/Scripts/AnatomyControls.cs")),
                timestampUtc = DateTime.UtcNow.ToString("O"), physicalDeviceTested = false
            };
            try
            {
                using (s_Fixture = new Fixture())
                {
                    LateralAndFreePose();
                    TranslationAndLimits();
                    RotationAndScale();
                    GatesAndReengagement();
                }
                s_Report.passed = true;
                Debug.Log("[AnatomyTwoHand] PASS " + Checks.Count + " synthetic whole-body checks");
            }
            catch (Exception error)
            {
                while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException;
                s_Report.failure = error.ToString();
                Debug.LogException(error);
            }
            finally
            {
                s_Fixture = null;
                s_Report.passedChecks = Checks.Count;
                s_Report.checks = Checks.ToArray();
                File.WriteAllText(output, JsonUtility.ToJson(s_Report, true));
            }
            EditorApplication.Exit(s_Report.passed ? 0 : 1);
        }

        static void LateralAndFreePose()
        {
            var f = s_Fixture;
            var original = f.Body.position; var rotation = f.Body.rotation;
            f.Frame(1f, 1f);
            Check(f.Gesture(), "Both tracked armed grips acquire whole-body gesture");
            SamePose(original, rotation, "Acquisition retains actual tilted free body pose");
            s_Report.lateralBefore = original;
            f.Midpoint += Vector3.right * .20f;
            f.Frame(1f, 1f);
            Check(f.Gesture(), "Both grips retain gesture during lateral hand movement");
            s_Report.lateralExpected = original + Vector3.right * .20f;
            s_Report.lateralActual = f.Body.position;
            Position(s_Report.lateralExpected, "Both hands moving 20cm sideways translate the body by 20cm");
            Check(Quaternion.Angle(rotation, f.Body.rotation) < .01f,
                "Equal lateral hand translation retains free-pose rotation");
            for (int i = 0; i < 10; i++)
            {
                f.Frame(1f, 1f); f.Gesture();
                SamePose(s_Report.lateralExpected, rotation, "Stationary repeated lateral sample does not compound " + i);
            }
            f.Release();
            SamePose(s_Report.lateralExpected, rotation, "Release retains translated tilted body pose");
        }

        static void TranslationAndLimits()
        {
            var f = s_Fixture;
            var original = f.Body.position; var rotation = f.Body.rotation;
            f.Frame(1f, 1f); f.Gesture();
            Vector3 delta = new Vector3(.13f, .12f, -.11f);
            f.Midpoint += delta; f.Frame(1f, 1f); f.Gesture();
            SamePose(original + delta, rotation, "Two hands translate full XYZ within actual pose bounds");
            f.Release();
            var forward = HeadRig.FlatForward(f.Head.transform);
            var origin = f.Head.transform.position;
            f.Pose(origin + forward * .50f - Vector3.up * .10f, rotation);
            f.Frame(1f, 1f); f.Gesture();
            f.Midpoint += forward * 5f; f.Frame(1f, 1f); f.Gesture();
            Check(Mathf.Abs(Vector3.Dot(f.Body.position - origin, forward) - f.Controls.DistanceRange.y) < .0001f,
                "Forward two-hand translation clamps actual body depth at far bound");
            f.Midpoint -= forward * 10f; f.Frame(1f, 1f); f.Gesture();
            Check(Mathf.Abs(Vector3.Dot(f.Body.position - origin, forward) - f.Controls.DistanceRange.x) < .0001f,
                "Backward two-hand translation clamps actual body depth at near bound");
            f.Release();
            f.Pose(origin + forward * .70f - Vector3.up * .10f, rotation);
            f.Frame(1f, 1f); f.Gesture();
            f.Midpoint += Vector3.up * 5f; f.Frame(1f, 1f); f.Gesture();
            Check(Mathf.Abs(origin.y - f.Body.position.y - f.Controls.DropRange.x) < .0001f,
                "Upward gesture clamps actual body drop at upper height bound");
            f.Midpoint -= Vector3.up * 10f; f.Frame(1f, 1f); f.Gesture();
            Check(Mathf.Abs(origin.y - f.Body.position.y - f.Controls.DropRange.y) < .0001f,
                "Downward gesture clamps actual body drop at lower height bound");
            f.Release();
            f.Pose(origin + forward * .75f - Vector3.up * .15f, rotation);
        }

        static void RotationAndScale()
        {
            var f = s_Fixture;
            f.Axis = Vector3.right; f.Span = .30f; f.Frame(0f, 0f);
            float height = f.Viewer.BodyHeight;
            var original = f.Body.position; var rotation = f.Body.rotation;
            f.Frame(1f, 1f); f.Gesture();
            f.Axis = Quaternion.AngleAxis(33f, Vector3.up) * Vector3.right;
            f.Frame(1f, 1f); f.Gesture();
            Check(Quaternion.Angle(f.Body.rotation, Quaternion.AngleAxis(33f, Vector3.up) * rotation) < .02f,
                "Hand-axis yaw rotates the actual starting tilted pose about world up");
            Position(original, "Turning hand axis does not translate body centre");
            f.Span = .45f; f.Frame(1f, 1f); f.Gesture();
            Check(Mathf.Abs(f.Viewer.BodyHeight - height * 1.5f) < .0001f,
                "Span scale uses initial physical anchors");
            var scaledRotation = f.Body.rotation;
            for (int i = 0; i < 10; i++)
            {
                f.Frame(1f, 1f); f.Gesture();
                Check(Mathf.Abs(f.Viewer.BodyHeight - height * 1.5f) < .0001f,
                    "Repeated span sample does not compound scale " + i);
                SamePose(original, scaledRotation, "Repeated scale sample retains free pose " + i);
            }
            f.Release();
            f.Axis = Vector3.right; f.Span = .01f; f.Viewer.SetBodyHeight(.30f);
            f.Frame(1f, 1f); f.Gesture();
            f.Span = .04f; f.Frame(1f, 1f); f.Gesture();
            Check(Mathf.Abs(f.Viewer.BodyHeight - .30f) < .0001f,
                "Sub-minimum span is stable rather than amplifying tiny motion");
            f.Span = .16f; f.Frame(1f, 1f); f.Gesture();
            Check(Mathf.Abs(f.Viewer.BodyHeight - .60f) < .0001f,
                "Opening from minimum-span baseline scales by the bounded initial span");
            f.Span = 10f; f.Frame(1f, 1f); f.Gesture();
            Check(Mathf.Abs(f.Viewer.BodyHeight - f.Controls.HeightRange.y) < .0001f,
                "Two-hand span retains maximum figure-height bound");
            f.Release();
            f.Span = .30f; f.Viewer.SetBodyHeight(.30f);
        }

        static void GatesAndReengagement()
        {
            var f = s_Fixture;
            var before = f.Body.position; var rotation = f.Body.rotation;
            f.Frame(1f, 0f);
            Check(!f.Gesture(), "One grip cannot acquire a two-hand body gesture");
            SamePose(before, rotation, "One-grip sample leaves body pose untouched");
            f.Frame(0f, 0f); f.Frame(1f, 1f); f.Gesture();
            f.Midpoint += Vector3.right * .07f; f.Frame(1f, 1f); f.Gesture();
            Position(before + Vector3.right * .07f, "Reengagement starts from current pose");
            before = f.Body.position;
            f.Frame(1f, 1f, false); Call(f.Controls, "Update");
            Check(!f.Hands.Armed && !(bool)Get(f.Controls, "m_TwoHanded"),
                "Focus loss releases actual two-hand control ownership");
            f.Midpoint += Vector3.right * .15f;
            f.Frame(1f, 1f);
            Check(!f.Hands.Armed && !f.Gesture(), "Held grips cannot reacquire on focus return");
            SamePose(before, rotation, "Focus-return held motion cannot move the body");
            f.Frame(0f, 0f); f.Frame(1f, 1f);
            Check(f.Gesture(), "Neutral then fresh grip rearms after focus loss");
            SamePose(before, rotation, "Rearming retains pose without a start jump");
            f.Release();
            f.Frame(1f, 1f, true, false, true);
            Check(!f.Gesture(), "An untracked side cannot own the two-hand gesture");
            f.Frame(1f, 1f);
            Check(!f.Hands.Armed && !f.Gesture(), "Held grips after tracking recovery stay disarmed");
            f.Frame(0f, 0f); f.Frame(1f, 1f); f.Gesture();
            f.Source = HandSource.Hand; f.Frame(1f, 1f);
            Check(!f.Hands.Armed && !f.Gesture(), "Controller-to-hand modality switch requires release");
            SamePose(before, rotation, "Held modality switch does not move the body");
            f.Frame(0f, 0f); f.Frame(1f, 1f);
            Check(f.Gesture(), "Fresh middle pinches acquire the same body gesture");
            SamePose(before, rotation, "Hand modality acquisition retains actual pose");
            f.Frame(1f, 1f, true, true, true, true);
            Check(!f.Gesture(), "System gesture suppression relinquishes two-hand movement");
            f.Frame(1f, 1f);
            Check(!f.Gesture(), "Held pinches remain suppressed after system gesture");
            f.Frame(0f, 0f); f.Frame(1f, 1f);
            Check(f.Gesture(), "Opening hands then new pinch recovers system-gesture gate");
            f.Midpoint += Vector3.right * .10f; f.Frame(1f, 1f); f.Gesture();
            Position(before + Vector3.right * .10f, "Tracked hands use the same full lateral motion");
            var placed = f.Body.position; var turned = f.Body.rotation;
            f.Release();
            f.Midpoint += new Vector3(.12f, .07f, .04f); f.Frame(0f, 0f); f.Frame(1f, 1f); f.Gesture();
            SamePose(placed, turned, "New session keeps fresh anchors without teleporting to hand midpoint");
            f.Release();
            f.Source = HandSource.Controller; f.Frame(0f, 0f);
            Check(f.Hands.Armed, "Neutral controller modality can recover");
        }

        static void SamePose(Vector3 expectedPosition, Quaternion expectedRotation, string message)
        {
            Check(Vector3.Distance(s_Fixture.Body.position, expectedPosition) < .0001f &&
                Quaternion.Angle(s_Fixture.Body.rotation, expectedRotation) < .02f, message);
        }
        static void Position(Vector3 expected, string message) =>
            Check(Vector3.Distance(s_Fixture.Body.position, expected) < .0001f,
                message + " (expected " + expected.ToString("F4") + ", actual " +
                s_Fixture.Body.position.ToString("F4") + ")");
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            Checks.Add(message);
        }
        static void Set(object owner, string name, object value)
        {
            var field = owner.GetType().GetField(name, Private);
            if (field == null) throw new MissingFieldException(owner.GetType().Name, name);
            field.SetValue(owner, value);
        }
        static object Get(object owner, string name) =>
            owner.GetType().GetField(name, Private).GetValue(owner);
        static object Call(object owner, string name, params object[] arguments)
        {
            var method = owner.GetType().GetMethod(name, Private);
            if (method == null) throw new MissingMethodException(owner.GetType().Name, name);
            return method.Invoke(owner, arguments);
        }
        static string Hash(string path)
        {
            using (var sha = SHA256.Create()) using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
    }
}
