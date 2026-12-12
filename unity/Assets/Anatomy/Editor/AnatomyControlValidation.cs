using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Anatomy.EditorTools
{
    /// <summary>Deterministic editor regressions; no headset or FPS certification.</summary>
    public static class AnatomyControlValidation
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        static int s_Checks;

        public static void Run()
        {
            try
            {
                s_Checks = 0;
                RefreshRates();
                ReleaseGates();
                FrameAlarm();
                ModelAlignment();
                SceneControls();
                Debug.Log($"[AnatomyValidation] PASS {s_Checks} controller/refresh checks");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        public static void CompileAndroidScripts()
        {
            var output = Environment.GetEnvironmentVariable("ANATOMY_SCRIPT_OUTPUT");
            if (string.IsNullOrEmpty(output)) throw new InvalidOperationException("Set ANATOMY_SCRIPT_OUTPUT outside Assets.");
            Directory.CreateDirectory(output);
            var settings = new ScriptCompilationSettings
            {
                group = BuildTargetGroup.Android,
                target = BuildTarget.Android,
                options = ScriptCompilationOptions.None,
            };
            var result = PlayerBuildInterface.CompilePlayerScripts(settings, output);
            if (result.assemblies == null || result.assemblies.Count == 0)
                throw new InvalidOperationException("Android script compilation produced no assemblies.");
            Debug.Log($"[AnatomyValidation] ANDROID_SCRIPTS_PASS {result.assemblies.Count} assemblies");
            EditorApplication.Exit(0);
        }

        static void Check(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException(message);
            s_Checks++;
        }

        static float Rate(params float[] rates)
        {
            float selected = 0f;
            foreach (float rate in rates) selected = XrFrameLock.PreferRate(selected, rate);
            return selected;
        }

        static void RefreshRates()
        {
            Check(Rate(60) == 0, "60 Hz must never be selected");
            Check(Rate(120, 60, 90, 72) == 72, "Prefer supported 72 Hz regardless of order");
            Check(Rate(120, 90) == 90, "Choose smallest supported rate above floor");
            Check(Rate() == 0, "No invented rate for empty capability list");
            Check(Rate(float.NaN, float.PositiveInfinity, -1, 60) == 0, "Reject invalid/low rates");
            Check(Rate(72, 72, 90) == 72, "Duplicate rates are harmless");
            Check(Rate(71.99f, 80) == 80, "Never round a below-floor rate up");
        }

        static XrHands.HandState Controller() => new XrHands.HandState
        {
            Tracked = true, Source = HandSource.Controller, Rotation = Quaternion.identity,
        };

        static void ReleaseGates()
        {
            var gate = new InputReleaseGate();
            var left = Controller();
            var right = Controller();
            right.Trigger = 1f;
            Check(!gate.Sample(left, right, true), "Held trigger at startup stays silent");
            right.Trigger = 0f;
            Check(gate.Sample(left, right, true), "Neutral input arms");
            right.Primary = true;
            Check(gate.Sample(left, right, true), "Normal press stays armed");
            Check(!gate.Sample(left, right, false), "Focus loss disarms");
            Check(!gate.Sample(left, right, true), "Held A on focus return stays silent");
            right.Primary = false;
            right.Stick = Vector2.right;
            Check(!gate.Sample(left, right, true), "Deflected stick prevents rearming");
            right.Stick = Vector2.zero;
            Check(gate.Sample(left, right, true), "Release restores input");
            right.Tracked = false;
            gate.Sample(left, right, true);
            right.Tracked = true;
            right.Grip = 1f;
            Check(!gate.Sample(left, right, true), "Held grip after tracking recovery stays silent");
            right.Grip = 0f;
            Check(gate.Sample(left, right, true), "Tracking recovery accepts neutral");
            right.Source = HandSource.Hand;
            right.Trigger = 1f;
            Check(!gate.Sample(left, right, true), "Pinch across modality switch stays silent");
            right.Trigger = 0f;
            Check(gate.Sample(left, right, true), "Hand release restores input");
            gate.Reset();
            left.Secondary = true;
            Check(!gate.Sample(left, right, true), "Held Y after disable stays silent");
            left.Secondary = false;
            Check(gate.Sample(left, right, true), "Both sides neutral rearm");
        }

        static void Set(object owner, string name, object value) =>
            owner.GetType().GetField(name, Private).SetValue(owner, value);
        static void Property(object owner, string name, object value) => Set(owner, "<" + name + ">k__BackingField", value);
        static object Get(object owner,string name) => owner.GetType().GetField(name,Private).GetValue(owner);

        static object Call(object owner, string name, params object[] args) =>
            owner.GetType().GetMethod(name, Private).Invoke(owner, args);

        static void FrameAlarm()
        {
            var alarm=new FrameRateAlarm();int beeps=0;
            for(int i=0;i<720;i++)if(alarm.Sample(1f/72,true))beeps++;
            Check(beeps==0,"72 FPS never beeps");
            for(int i=0;i<600;i++)if(alarm.Sample(1f/60,true))beeps++;
            Check(beeps==0,"60 FPS is not below threshold");
            alarm.Reset();for(int i=0;i<100;i++)if(alarm.Sample(1f/50,true))beeps++;
            Check(beeps==1,"Sustained 50 FPS gives one beep with cooldown");
            for(int i=0;i<100;i++)Check(!alarm.Sample(1f/30,false),"Loading, disabled or unfocused cannot beep");
            Check(!alarm.Sample(float.NaN,true)&&!alarm.Sample(float.PositiveInfinity,true),"Invalid frame samples ignored");
        }
        static void ModelAlignment()
        {
            // Same conversion as pinned Meta OVRInput._gripToVrapiOffsetInverse.
            var expected=Matrix4x4.TRS(new Vector3(0,-.03f,-.04f),new Quaternion(-.5f,0,0,.86603f),Vector3.one).inverse;
            for(int side=0;side<2;side++)
            {
                var grip=new GameObject("Grip fixture").transform;var model=new GameObject("Model fixture").transform;
                grip.SetPositionAndRotation(new Vector3(side==0?-.3f:.3f,1.1f,.5f),Quaternion.Euler(20,side==0?-35:35,12));
                var tracked=grip.localToWorldMatrix;
                AnatomyControllerGuide.AlignModel(model,grip);
                Check(Vector3.Distance(model.position,tracked.MultiplyPoint3x4(expected.GetPosition()))<.00001f,"Both controller origins match SDK pose conversion");
                Check(Quaternion.Angle(model.rotation,grip.rotation*expected.rotation)<.01f,"Both controller angles match SDK pose conversion");
                Check(grip.localToWorldMatrix==tracked,"Visual correction leaves input grip pose unchanged");
                Object.DestroyImmediate(grip.gameObject);
            }
        }
        static void SceneControls()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var host = new GameObject("ControlFixture");
            var viewer = host.AddComponent<AnatomyViewer>();
            var hands = host.AddComponent<XrHands>();
            if (hands.RightAnchor == null) Call(hands, "Awake");
            var grab = host.AddComponent<AnatomyGrab>();
            Call(grab, "Awake");
            var menu = host.AddComponent<AnatomyWristMenu>();
            Call(menu, "Awake");
            viewer.SetSurfaceMode(SurfaceMode.Opaque);
            Check(viewer.EffectiveOpacity == 1f, "Opaque mode reports 100 percent");
            viewer.AdjustOpacity(-.05f);
            Check(viewer.Surface == SurfaceMode.SeeThrough && Mathf.Abs(viewer.EffectiveOpacity-.95f)<.001f,
                "Opacity decreases continuously from opaque without a stale-value jump");
            viewer.AdjustOpacity(.05f);
            Check(viewer.Surface == SurfaceMode.Opaque && viewer.EffectiveOpacity == 1f,
                "100 percent opacity restores solid rendering");
            viewer.SetColorMode(ColorMode.Anatomical);
            // SetColorMode and README's 0.1.62 contract establish 65% when leaving 100% opacity.
            Check(viewer.Surface==SurfaceMode.SeeThrough && Mathf.Abs(viewer.EffectiveOpacity-.65f)<.001f,
                "Hologram selected from 100 percent establishes the documented 65 percent transparency");
            viewer.SetSurfaceOpacity(.20f);viewer.SetColorMode(ColorMode.Anatomical);
            Check(Mathf.Abs(viewer.EffectiveOpacity-.20f)<.001f,
                "Hologram retains an explicit lower opacity");
            viewer.SetColorMode(ColorMode.Solid);

            var left = Controller();
            var right = Controller();
            Property(hands, "Left", left);
            Property(hands, "Right", right);

            Property(hands, "LeftGripPressed", true);
            Set(menu, "m_Latched", false); // Exercise a deliberately hidden world panel.
            Check(!(bool)Call(menu, "PalmFacingUser"), "Grip press must not open controller menu");
            Property(hands, "LeftGripPressed", false);
            Property(hands, "LeftGripReleased", true);
            Check(!(bool)Call(menu, "PalmFacingUser"), "Grip release must not open controller menu");
            Property(hands, "LeftPrimaryPressed", true);
            Call(menu, "UpdateControllerToggle");
            Check((bool)Call(menu, "PalmFacingUser"), "X opens the existing panel");
            Set(menu, "m_Visible", true);
            Call(menu, "UpdateControllerToggle");
            Check(!(bool)Call(menu, "PalmFacingUser"), "X closes the existing panel");

            Set(menu,"m_Latched",true);Call(menu,"UpdatePalmRecall",false);Call(menu,"UpdatePalmRecall",true);
            Set(menu,"m_Latched",false);Call(menu,"UpdatePalmRecall",true);
            Check(!(bool)Get(menu,"m_Latched"),"Hide stays closed while an already-raised palm remains raised");
            Call(menu,"UpdatePalmRecall",false);Call(menu,"UpdatePalmRecall",true);
            Check((bool)Get(menu,"m_Latched"),"Lower then raise the palm explicitly recalls the static panel");

            var piece = new GameObject("FixturePiece").AddComponent<ExtractedPiece>();
            piece.transform.position = new Vector3(0f, 1f, 1f);
            piece.OriginalScale = Vector3.one * 0.5f;
            piece.transform.localScale = piece.OriginalScale;
            Set(grab, "m_Held", piece);
            Set(grab, "m_GrabLocalPos", piece.transform.position);
            Set(grab, "m_GrabLocalRot", piece.transform.rotation);
            grab.AdjustHeld(Vector2.zero, Vector2.right, 90, 0.6f, 0.5f, 0.6f, 1f);
            Check(Mathf.Abs(Mathf.DeltaAngle(piece.transform.eulerAngles.y, -90)) < 0.01f, "Right X rotates the held piece");
            Check(Vector3.Distance(piece.transform.localScale, piece.OriginalScale) < 0.0001f, "Right X does not scale the piece");
            grab.AdjustHeld(Vector2.right, Vector2.zero, 90, 0.6f, 0.5f, 0.6f, 1f);
            Check(Mathf.Abs(piece.transform.position.x-.6f)<.0001f && Mathf.Abs(piece.transform.localScale.x-.5f)<.0001f, "Left X translates without changing scale");
            grab.AdjustHeld(Vector2.up, Vector2.up, 90, 0.6f, 0.5f, 0.6f, 1f);
            Check(piece.transform.localScale.x>.5f, "Right Y scales the held piece");
            Vector3 placed = piece.transform.position;
            Quaternion turned = piece.transform.rotation;
            Check(Vector3.Distance(placed, new Vector3(.6f, 1f, 1.6f)) < 0.0001f, "Left Y changes depth; neither stick translates vertically");
            Call(grab, "UpdateHeld");
            Check(Vector3.Distance(piece.transform.position, placed) < 0.0001f, "Grab update preserves stick translation");
            Check(Quaternion.Angle(piece.transform.rotation, turned) < 0.01f, "Grab update preserves stick rotation");
            grab.AdjustHeld(Vector2.zero, Vector2.up, 90, 0.6f, 0.5f, 100, 1f);
            Check(Mathf.Abs(piece.transform.localScale.x / piece.OriginalScale.x - 6f) < 0.001f, "Piece scale stays within maximum");
            Set(grab, "m_TwoHanded", true);
            grab.AdjustHeld(Vector2.up, Vector2.up, 90, 0.6f, 0.5f, 0.6f, 1f);
            Check(Vector3.Distance(piece.transform.position, placed) < 0.0001f, "Two-hand gesture owns the transform");
            // Simulate a two-hand move, then release the left trigger. The right
            // hand must inherit the new pose instead of snapping back to its old offset.
            Vector3 releasedPose = placed + new Vector3(0.2f, 0.1f, -0.15f);
            Quaternion releasedRotation = Quaternion.Euler(20, 35, 10);
            piece.transform.SetPositionAndRotation(releasedPose, releasedRotation);
            Call(grab, "UpdateHeld");
            Check(Vector3.Distance(piece.transform.position, releasedPose) < 0.0001f,
                  "Two-hand release must preserve position");
            Check(Quaternion.Angle(piece.transform.rotation, releasedRotation) < 0.01f,
                  "Two-hand release must preserve rotation");
            Object.DestroyImmediate(piece.gameObject);
            grab.AbandonAll();
            var body = new GameObject("FixtureBody");
            Set(viewer, "m_Root", body.transform);
            var controls=host.AddComponent<AnatomyControls>();Call(controls,"Awake");
            viewer.SetBodyPose(new Vector3(0,1,1),Quaternion.identity);
            float size=viewer.BodyHeight;controls.ApplySticks(Vector2.right,Vector2.zero,1);
            Check(Vector3.Distance(body.transform.position,new Vector3(.6f,1,1))<.0001f,"Body left X translates laterally");
            Check(viewer.BodyHeight==size,"Left movement leaves scale unchanged");
            controls.ApplySticks(Vector2.down,Vector2.zero,1);
            Check(Mathf.Abs(body.transform.position.z-.4f)<.0001f,"Body left Y pulls closer from actual pose");
            controls.ApplySticks(Vector2.down,Vector2.zero,1);
            Check(Mathf.Abs(body.transform.position.z-.12f)<.0001f,"Near limit permits 12cm body-center distance");
            Vector3 stationary=body.transform.position;controls.ApplySticks(Vector2.zero,new Vector2(1,1),1);
            Check(Vector3.Distance(body.transform.position,stationary)<.0001f && viewer.BodyHeight>size,"Right stick turns/scales without translation");
            viewer.SetBodyPose(new Vector3(0, 1, 1), Quaternion.identity);
            right.Grip = 1f;
            Property(hands, "Right", right);
            Property(hands, "RightGripPressed", true);
            Set(viewer, "m_Pick", new AnatomyViewer.RayPick(null, null, 0, 0, body.transform,
                body.transform.position, 1f, 0));
            Set(viewer, "m_PickFrame", Time.frameCount);
            Call(grab, "UpdateSystemGrab");
            Check(grab.IsHoldingBody, "Grip on assembled anatomy starts a whole-region grab");
            Check(viewer.SuppressExplode, "Body grab suppresses the competing explode gesture");
            Property(hands, "RightGripPressed", false);
            hands.RightAnchor.position += new Vector3(.15f, .12f, -.1f);
            hands.RightAnchor.rotation = Quaternion.Euler(15, 25, 8);
            Call(grab, "UpdateSystemGrab");
            Vector3 bodyPose = body.transform.position;
            Quaternion bodyRotation = body.transform.rotation;
            Check(Vector3.Distance(bodyPose, new Vector3(0, 1, 1)) > .1f, "Held region follows controller translation");
            Check(Quaternion.Angle(bodyRotation, Quaternion.identity) > 10f, "Held region follows controller rotation");
            right.Grip = 0f;
            Property(hands, "Right", right);
            Call(grab, "UpdateSystemGrab");
            viewer.ApplyBodyTransform();
            Check(!grab.IsHoldingBody && !viewer.SuppressExplode, "Grip release clears the body grab");
            Check(Vector3.Distance(bodyPose, body.transform.position) < .0001f &&
                Quaternion.Angle(bodyRotation, body.transform.rotation) < .01f,
                "Body position and rotation persist after grip release");
            Object.DestroyImmediate(body);
            Object.DestroyImmediate(host);
        }
    }
}
