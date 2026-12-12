using System;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Anatomy;
[InitializeOnLoad]
public static class ViewerPlayCheck
{
    const string Key = "CubeTest.Pending";
    static double deadline;
    static int step;
    static int frames;
    static bool only;
    static ViewerPlayCheck()
    {
        if (SessionState.GetBool(Key,false))
        {
            deadline = EditorApplication.timeSinceStartup + 120;
            only = Array.IndexOf(Environment.GetCommandLineArgs(), "-cubeBodyPartsOnly") >= 0;
            EditorApplication.update += Check;
        }
    }
    public static void Run()
    {
        ServerBuild.VerifyCubeAtlas();
        EditorSceneManager.OpenScene("Assets/Anatomy/AnatomyCube.unity");
        SessionState.SetBool(Key,true);
        EditorApplication.EnterPlaymode();
    }
    static void Check()
    {
        try {
            if (EditorApplication.timeSinceStartup > deadline) throw new Exception("viewer timeout "+step);
            if (!EditorApplication.isPlaying || EditorApplication.isCompiling) return;
            var cube = UnityEngine.Object.FindFirstObjectByType<AnatomyCubeSection>();
            if (cube==null || !cube.Ready || !cube.IndexReady || Time.frameCount<frames) return;
            if (AnatomyCubeSection.BodyPartsOnly!=only) throw new Exception("wrong atlas");
            if (step==0) {
                Debug.Log("PASS viewer startup, index, menus "+only);
                cube.SetView(1); step++; frames=Time.frameCount+4;
            } else if (step==1) {
                if(cube.View!=1 || cube.Skin!=1)throw new Exception("skin");
                cube.SetView(2);step++;frames=Time.frameCount+4;
            } else if (step==2) {
                if(cube.View!=2)throw new Exception("lens");
                cube.SetView(4);step++;frames=Time.frameCount+3;
            } else if (step==3) {
                if(only && cube.View!=2)throw new Exception("second atlas allowed in viewer");
                if(!only && cube.View!=4)return;
                Debug.Log("PASS BP3D mode "+cube.View);
                cube.SetView(0); step++; frames=Time.frameCount+7;
            } else {
                if(cube.View!=0) throw new Exception("failed to return");
                Debug.Log("PASS return to skeleton");
                Finish(0);
            }
        } catch(Exception e) { Debug.LogException(e); Finish(1); }
    }
    static void Finish(int code)
    {
        EditorApplication.update -= Check;
        SessionState.EraseBool(Key);
        EditorApplication.Exit(code);
    }
}
