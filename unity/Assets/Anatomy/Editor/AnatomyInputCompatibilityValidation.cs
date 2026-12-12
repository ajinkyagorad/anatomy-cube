using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.XR;
using UnityEngine.XR.Hands;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;
using Object = UnityEngine.Object;

namespace Anatomy.EditorTools
{
    /// <summary>Synthetic input and configuration regressions, not physical-device certification.</summary>
    public static class AnatomyInputCompatibilityValidation
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        static int s_Checks;
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
            s_Checks++;
        }
        static object Call(object owner, string method, params object[] args) =>
            owner.GetType().GetMethod(method, Private).Invoke(owner, args);
        static XrHands.HandState Gesture(GestureHand gesture) => (XrHands.HandState)
            typeof(XrHands).GetMethod("FromGesture", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { default(XrHands.HandState), gesture });
        static XrHands.HandState Controller() => new XrHands.HandState {
            Tracked = true, Source = HandSource.Controller, Rotation = Quaternion.identity,
            AimRotation = Quaternion.identity, Position = new Vector3(0, 1, 0.5f) };

        public static void Run()
        {
            try
            {
                Check(!default(AnatomyViewer.RayPick).OnBody,"A missed ray is never structure zero");
                Manifest();
                Classification();
                Configuration();
                InputFrames();
                string dir = Environment.GetEnvironmentVariable("ANATOMY_VALIDATION_DIR") ?? "validation";
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "input-compatibility.json"),
                    "{\"passed\":true,\"synthetic_checks\":" + s_Checks + ",\"physical_device_tested\":false}");
                Debug.Log($"[AnatomyInput] PASS {s_Checks} input compatibility checks (synthetic; no headset)");
                EditorApplication.Exit(0);
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        static void Manifest()
        {
            var doc = new System.Xml.XmlDocument();
            doc.LoadXml("<manifest xmlns:android='http://schemas.android.com/apk/res/android'>" +
                "<uses-feature android:name='oculus.software.eye_tracking' android:required='true'/>" +
                "<uses-permission android:name='com.oculus.permission.EYE_TRACKING'/>" +
                "<application><meta-data android:name='com.oculus.supportedDevices' android:value='questpro'/></application></manifest>");
            AnatomyAndroidManifest.Apply(doc);
            Check(!doc.OuterXml.Contains("eye_tracking") && !doc.OuterXml.Contains("EYE_TRACKING"), "Merged eye requirements removed");
            Check(doc.OuterXml.Contains("HAND_TRACKING") && doc.OuterXml.Contains("oculus.software.handtracking"), "Hand capability and permission added");
            var ns = new System.Xml.XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("android", "http://schemas.android.com/apk/res/android");
            Check(doc.SelectSingleNode("/manifest/uses-feature[@android:name='oculus.software.handtracking']/@android:required", ns).Value == "false", "Controllers remain supported alongside hands");
            Check(doc.SelectSingleNode("/manifest/application/meta-data[@android:name='com.oculus.supportedDevices']/@android:value", ns).Value == "quest3", "Only Quest 3 is declared");
            string once = doc.OuterXml;
            AnatomyAndroidManifest.Apply(doc);
            Check(doc.OuterXml == once, "Manifest normalization is idempotent");
        }

        static void Classification()
        {
            var controller = InputDeviceCharacteristics.Controller | InputDeviceCharacteristics.TrackedDevice |
                InputDeviceCharacteristics.HeldInHand;
            Check(XrHands.IsController(controller | InputDeviceCharacteristics.Left, XRNode.LeftHand), "Left Touch accepted");
            Check(XrHands.IsController(controller | InputDeviceCharacteristics.Right, XRNode.RightHand), "Right Touch accepted");
            Check(!XrHands.IsController(controller | InputDeviceCharacteristics.Right, XRNode.LeftHand), "Wrong side rejected");
            Check(!XrHands.IsController(InputDeviceCharacteristics.TrackedDevice | InputDeviceCharacteristics.Left,
                XRNode.LeftHand), "Tracked node without controller characteristics rejected");
            Check(!XrHands.IsController(controller | InputDeviceCharacteristics.Left | InputDeviceCharacteristics.HandTracking,
                XRNode.LeftHand), "Hand-tracking controller emulation must use gestures");
            Check(!XrHands.IsController(InputDeviceCharacteristics.HandTracking | InputDeviceCharacteristics.TrackedDevice |
                InputDeviceCharacteristics.Right, XRNode.RightHand), "Meta aim hand is not Touch");
        }

        static void Configuration()
        {
            foreach (var group in new[] { BuildTargetGroup.Android, BuildTargetGroup.Standalone })
            {
                var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
                Check(settings != null, group + " OpenXR settings exist");
                Check(settings.GetFeature<OculusTouchControllerProfile>()?.enabled == true, group + " Touch profile enabled");
                Check(settings.GetFeature<MetaQuestTouchPlusControllerProfile>()?.enabled == true, group + " Touch Plus profile enabled");
                Check(settings.GetFeature<UnityEngine.XR.Hands.OpenXR.HandTracking>()?.enabled == true, group + " hand subsystem enabled");
                Check(settings.GetFeature<UnityEngine.XR.Hands.OpenXR.MetaHandTrackingAim>()?.enabled == true, group + " native hand aim enabled");
            }
            EditorSceneManager.OpenScene(AnatomySceneBuilder.ScenePath);
            var managers = Object.FindObjectsByType<UnityEngine.XR.Interaction.Toolkit.Inputs.InputActionManager>(FindObjectsSortMode.None);
            Check(managers.Length > 0, "Rig has an action manager");
            bool usable = false;
            foreach (var manager in managers)
            {
                if (!manager.isActiveAndEnabled) continue;
                foreach (var asset in manager.actionAssets)
                    if (asset != null && asset.actionMaps.Count > 0) usable = true;
            }
            Check(usable, "Active rig action manager references real action assets");
        }

        static void InputFrames()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var host = new GameObject("InputCompatibilityFixture");
            var hands = host.AddComponent<XrHands>();
            if (hands.RightAnchor == null) Call(hands, "Awake");
            var left = Controller(); var right = Controller();
            Call(hands, "ApplyFrame", left, right, true);
            Check(hands.Armed, "Neutral controllers arm");
            left.Primary = true; right.Trigger = 1; right.Grip = 1; right.Primary = true; right.Secondary = true;
            right.Stick = new Vector2(0.5f, -0.5f);
            Call(hands, "ApplyFrame", left, right, true);
            Check(hands.LeftPrimaryPressed, "X reaches panel-toggle edge");
            Check(hands.RightTriggerPressed && hands.RightGripPressed, "Trigger and grip reach interaction edges");
            Check(hands.RightPrimaryPressed && hands.RightSecondaryPressed, "A and B reach palette and label edges");
            Check(hands.Right.Stick == right.Stick, "Stick axes reach manipulation state");
            Call(hands, "ApplyFrame", left, right, true);
            Check(!hands.RightTriggerPressed && !hands.LeftPrimaryPressed, "Held controller input does not repeat press edges");
            Call(hands, "ApplyFrame", left, right, false);
            Check(!hands.Right.Tracked && !hands.RightTriggerPressed, "Focus loss suppresses input and representations");
            Call(hands, "ApplyFrame", left, right, true);
            Check(!hands.Armed, "Held controller on resume cannot activate");
            left = Controller(); right = Controller();
            Call(hands, "ApplyFrame", left, right, true);
            Check(hands.Armed, "Controller release recovers");

            var previous = MetaAimHand.right;
            var aim = MetaAimHand.CreateHand(InputDeviceCharacteristics.Right);
            try
            {
                Check(aim != null, "Meta hand input layout creates");
                MetaAimHand.right = aim;
                InputSystem.QueueDeltaStateEvent(aim.isTracked, true);
                InputSystem.Update();
                InputState.Change(aim.aimFlags, (int)(MetaAimFlags.Computed | MetaAimFlags.Valid));
                Vector3 origin = new Vector3(0.2f, 1.2f, 0.4f);
                Quaternion rotation = Quaternion.Euler(12, 25, 0);
                InputState.Change(aim.devicePosition, origin);
                InputState.Change(aim.deviceRotation, rotation);
                InputState.Change(aim.pinchStrengthIndex, 0f);
                InputState.Change(aim.pinchStrengthMiddle, 0f);
                var gesture = new GestureHand { Tracked = true, AimRotation = Quaternion.identity,
                    PinchPoint = origin, IndexTip = origin, PalmNormal = Vector3.up };
                HandGestures.ApplyNativeAim(true, ref gesture);
                Check(Vector3.Distance(gesture.AimOrigin, origin) < 0.0001f, "Runtime hand aim origin is used");
                Check(Quaternion.Angle(gesture.AimRotation, rotation) < 0.01f, "Runtime hand aim rotation is used");
                right = Gesture(gesture);
                Call(hands, "ApplyFrame", left, right, true);
                Check(hands.Right.Source == HandSource.Hand, "Hands reported as hands after source switch");
                InputState.Change(aim.pinchStrengthIndex, 1f);
                HandGestures.ApplyNativeAim(true, ref gesture);
                right = Gesture(gesture); Call(hands, "ApplyFrame", left, right, true);
                Check(hands.RightTriggerPressed, "Native index pinch reaches the same select edge as Touch trigger");
                InputState.Change(aim.pinchStrengthIndex, 0f);
                InputState.Change(aim.pinchStrengthMiddle, 1f);
                HandGestures.ApplyNativeAim(true, ref gesture);
                right = Gesture(gesture); Call(hands, "ApplyFrame", left, right, true);
                Check(hands.RightGripPressed && hands.RightTriggerReleased, "Middle pinch reaches grip independently of index");
                InputState.Change(aim.aimFlags, (int)(MetaAimFlags.Computed | MetaAimFlags.Valid | MetaAimFlags.SystemGesture));
                HandGestures.ApplyNativeAim(true, ref gesture);
                right = Gesture(gesture); Call(hands, "ApplyFrame", left, right, true);
                Check(hands.Right.Tracked && hands.Right.InputSuppressed && !hands.Right.GripHeld, "System gesture keeps hand pose but suppresses app input");
                InputState.Change(aim.aimFlags, (int)(MetaAimFlags.Computed | MetaAimFlags.Valid));
                HandGestures.ApplyNativeAim(true, ref gesture);
                right = Gesture(gesture); Call(hands, "ApplyFrame", left, right, true);
                Check(!hands.RightGripPressed && hands.Right.InputSuppressed, "Held pinch after system gesture cannot activate");
                InputState.Change(aim.pinchStrengthMiddle, 0f);
                HandGestures.ApplyNativeAim(true, ref gesture);
                right = Gesture(gesture); Call(hands, "ApplyFrame", left, right, true);
                Check(!hands.Right.InputSuppressed, "Open hand recovers after system gesture");
                InputState.Change(aim.pinchStrengthMiddle, 1f);
                HandGestures.ApplyNativeAim(true, ref gesture);
                right = Gesture(gesture); Call(hands, "ApplyFrame", left, right, true);
                Check(hands.RightGripPressed, "New pinch works after release");
                InputState.Change(aim.aimFlags, (int)MetaAimFlags.Computed);
                gesture.AimOrigin = Vector3.one;
                HandGestures.ApplyNativeAim(true, ref gesture);
                Check(gesture.AimOrigin == Vector3.one, "Invalid native aim retains joint fallback");
            }
            finally
            {
                MetaAimHand.right = previous;
                if (aim != null) InputSystem.RemoveDevice(aim);
                Object.DestroyImmediate(host);
            }
        }
    }
}
