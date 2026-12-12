using System;
using System.Collections.Generic;
using System.IO;
using Anatomy;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

public static class AnatomyControllerGuideValidation
{
    [Serializable] sealed class Report { public bool passed,physicalQuestTested=false; public string error; public List<string> checks=new(); }

    // Can be called from the integration fixture without opening a scene or exiting Unity.
    public static List<string> Validate()
    {
        var checks=new List<string>();
        void Check(bool passed,string text){if(!passed)throw new Exception(text);checks.Add(text);}
        var root=new GameObject("Controller guide validation");
        try
        {
            var guide=root.AddComponent<AnatomyControllerGuide>();
            Check(!guide.HelpVisible,"Controller and hand help default off");
            guide.SetHelpVisible(true);Check(guide.HelpVisible,"Explicit help enables preference");
            guide.SetHelpVisible(false);Check(!guide.HelpVisible,"Explicit help disables preference");
            Check(root.GetComponentsInChildren<LineRenderer>(true).Length==0,"Guide adds no leader lines");
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.meta.xr.sdk.core/Prefabs/OVRControllerPrefab.prefab");
            Check(prefab!=null,"Installed official controller prefab exists");
            var helper=prefab.GetComponent<OVRControllerHelper>();
            string[] parameters={"Button 1","Button 2","Button 3","Trigger","Grip","Joy X","Joy Y"};
            for(int side=0;side<2;side++)
            {
                var model=Object.Instantiate(side==0?helper.m_modelMetaTouchPlusLeftController:helper.m_modelMetaTouchPlusRightController,root.transform);
                model.SetActive(true);
                var animator=model.GetComponentInChildren<Animator>(true);
                Check(animator!=null&&animator.runtimeAnimatorController!=null,"Official Animator bound on side "+side);
                animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;animator.Rebind();
                foreach(string parameter in parameters)
                    Check(Array.Exists(animator.parameters,p=>p.name==parameter&&p.type==AnimatorControllerParameterType.Float),"Official float "+side+" / "+parameter);
                AnatomyControllerGuide.Animate(animator,default);animator.Update(.1f);
                var bones=new Transform[5];var positions=new Vector3[5];var rotations=new Quaternion[5];
                for(int control=0;control<5;control++)
                {
                    bones[control]=AnatomyControllerGuide.FindControl(model.transform,side,control);
                    Check(bones[control]!=null,"Actual control anchor "+side+" / "+control);
                    positions[control]=bones[control].localPosition;rotations[control]=bones[control].localRotation;
                }
                // Input animation must remain operative while the public help preference is off.
                AnatomyControllerGuide.Animate(animator,new XrHands.HandState { Primary=true, Secondary=true, Trigger=1, Grip=.65f, Stick=new Vector2(.7f,-.45f) });animator.Update(.1f);
                float[] expected={1,1,0,1,.65f,.7f,-.45f};
                for(int i=0;i<parameters.Length;i++)Check(Mathf.Abs(animator.GetFloat(parameters[i])-expected[i])<.0001f,"Simultaneous input "+side+" / "+parameters[i]);
                for(int control=0;control<5;control++)
                    Check(Vector3.Distance(positions[control],bones[control].localPosition)>.000001f||Quaternion.Angle(rotations[control],bones[control].localRotation)>.001f,"Physical control movement with help off "+side+" / "+control);
                AnatomyControllerGuide.Animate(animator,default);animator.Update(.1f);
                foreach(string parameter in parameters)Check(Mathf.Abs(animator.GetFloat(parameter))<.0001f,"Neutral parameter "+side+" / "+parameter);
                for(int control=0;control<5;control++)
                    Check(Vector3.Distance(positions[control],bones[control].localPosition)<.00001f&&Quaternion.Angle(rotations[control],bones[control].localRotation)<.01f,"Released control returns to neutral "+side+" / "+control);
                model.SetActive(false);
                int inactiveWarnings=0;
                Application.LogCallback onLog=(message,stack,type)=>
                {
                    if(type==LogType.Warning||type==LogType.Error||type==LogType.Exception)inactiveWarnings++;
                };
                Application.logMessageReceived+=onLog;
                try
                {
                    for(int frame=0;frame<60;frame++)
                        AnatomyControllerGuide.Animate(animator,new XrHands.HandState{Trigger=1,Primary=true});
                }
                finally{Application.logMessageReceived-=onLog;}
                Check(inactiveWarnings==0,"Hidden controller causes no per-frame Animator warnings on side "+side);
                model.SetActive(true);animator.Rebind();animator.Update(0);
                AnatomyControllerGuide.Animate(animator,new XrHands.HandState{Trigger=.75f});animator.Update(.1f);
                Check(Mathf.Abs(animator.GetFloat("Trigger")-.75f)<.0001f,"Reactivated controller resumes input on side "+side);
                AnatomyControllerGuide.Animate(animator,default);animator.Update(.1f);
                Check(Mathf.Abs(animator.GetFloat("Trigger"))<.0001f,"Reactivated controller returns to neutral on side "+side);
                Object.DestroyImmediate(model);
            }
            return checks;
        }
        finally{Object.DestroyImmediate(root);}
    }

    public static void Run()
    {
        var report=new Report();
        try{report.checks=Validate();report.passed=true;}
        catch(Exception exception){report.error=exception.ToString();Debug.LogException(exception);}
        var output=Environment.GetEnvironmentVariable("ANATOMY_VALIDATION_DIR") ?? "validation";
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output,"controller-guide.json"),JsonUtility.ToJson(report,true));
        EditorApplication.Exit(report.passed?0:1);
    }
}
