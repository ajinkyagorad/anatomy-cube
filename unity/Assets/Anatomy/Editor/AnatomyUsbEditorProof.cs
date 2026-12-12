#if ANATOMY_USB_AUTOMATION && UNITY_EDITOR
using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace Anatomy.EditorTools
{
    [InitializeOnLoad] public static class AnatomyUsbEditorProof
    {
        static readonly string directory=Environment.GetEnvironmentVariable("ANATOMY_USB_EDITOR_PROOF_DIR");
        static readonly MethodInfo apply=typeof(XrHands).GetMethod("ApplyFrame",BindingFlags.Instance|BindingFlags.NonPublic);
        static double started=-1;static bool ready;
        static AnatomyUsbEditorProof(){if(!string.IsNullOrEmpty(directory))EditorApplication.update+=Tick;}
        public static void Run()
        {
            if(string.IsNullOrEmpty(directory)||!Directory.Exists(directory))throw new InvalidOperationException("Unique proof evidence directory required");
            if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANATOMY_USB_EDITOR_TOKEN")))throw new InvalidOperationException("Private Editor activation required");
            EditorSceneManager.OpenScene("Assets/Anatomy/Anatomy.unity",OpenSceneMode.Single);EditorApplication.isPlaying=true;
        }
        static void Tick()
        {
            if(!EditorApplication.isPlaying)return;
            if(started<0)started=EditorApplication.timeSinceStartup;
            var viewer=UnityEngine.Object.FindFirstObjectByType<AnatomyViewer>();
            var hands=viewer!=null?viewer.GetComponent<XrHands>():null;
            if(hands!=null)
            {
                hands.enabled=false;
                var neutral=new XrHands.HandState{Tracked=true,Source=HandSource.Controller,Position=new Vector3(0,1,.4f),AimOrigin=new Vector3(0,1,.4f),Rotation=Quaternion.identity,AimRotation=Quaternion.identity};
                apply.Invoke(hands,new object[]{neutral,neutral,true});
            }
            if(!ready&&viewer!=null&&viewer.Body!=null)
            {
                ready=true;File.WriteAllText(Path.Combine(directory,"EDITOR-READY.json"),"{\"ready\":true,\"synthetic_Editor_input\":true,\"physicalQuestTested\":false}");
            }
            string done=Path.Combine(directory,"CLIENT-RESULT.json");
            if(File.Exists(done))
            {
                bool passed=Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(done)).Value<bool>("passed");
                EditorApplication.update-=Tick;EditorApplication.Exit(passed?0:1);
            }
            else if(EditorApplication.timeSinceStartup-started>120)
            {
                File.WriteAllText(Path.Combine(directory,"EDITOR-TIMEOUT.json"),"{\"passed\":false,\"reason\":\"120secondboundedproof\",\"physicalQuestTested\":false}");
                EditorApplication.update-=Tick;EditorApplication.Exit(1);
            }
        }
    }
}
#endif
