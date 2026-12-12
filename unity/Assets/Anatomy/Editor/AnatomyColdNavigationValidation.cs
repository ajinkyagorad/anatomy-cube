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
 public static class AnatomyColdNavigationValidation
 {
  const BindingFlags F=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
  static Task task;static string dir;static readonly Report report=new Report();
  [Serializable]sealed class Item{public string name;public bool passed;}
  [Serializable]sealed class Report{public bool passed,physicalQuestTested,hardwareFpsMeasured;public string error,scope="Actual zero-slot startup, shared nonalloc picker and armed input while imports busy, latest topic queue, live Movement and explicit manifest delay/failure fixtures";public List<Item> checks=new List<Item>();}
  static object Get(object o,string n)=>o.GetType().GetField(n,F).GetValue(o);
  static void Set(object o,string n,object value)=>o.GetType().GetField(n,F).SetValue(o,value);
  static object Call(object o,string n,params object[] a)=>o.GetType().GetMethod(n,F).Invoke(o,a);
  static void Check(bool yes,string name){report.checks.Add(new Item{name=name,passed=yes});if(!yes)throw new InvalidOperationException(name);}
  static async Task Wait(Func<bool> ready,string name){float end=Time.realtimeSinceStartup+180;while(!ready()){if(Time.realtimeSinceStartup>end)throw new TimeoutException(name);await Task.Yield();}}
  static async Task Frames(int n){for(int i=0;i<n;i++)await Task.Yield();}
  static XrHands.HandState Neutral()=>new XrHands.HandState{Tracked=true,Source=HandSource.Controller,Position=new Vector3(0,1,.4f),AimOrigin=new Vector3(0,1,.4f),Rotation=Quaternion.identity,AimRotation=Quaternion.identity};
  static void Frame(XrHands h,XrHands.HandState r)=>Call(h,"ApplyFrame",Neutral(),r,true);
  static object Row(AnatomyWristMenu m,string label,bool prefix=false){foreach(var r in (IList)Get(m,"m_Rows")){string s=(string)Get(r,"Text");if(prefix?s.StartsWith(label,StringComparison.Ordinal):s==label)return r;}throw new InvalidOperationException("Actual row missing "+label);}
  static XrHands.HandState Aim(AnatomyViewer v,AnatomyWristMenu m,XrHands h,object row,float trigger,float oblique=0)
  {
   var c=Get(row,"Volume") as Collider??((Component)Get(row,"Chip")).GetComponent<Collider>();Check(c!=null&&c.enabled&&c.gameObject.activeInHierarchy,"Actual collider active "+Get(row,"Text"));Physics.SyncTransforms();
   var d=(m.PanelTransform.forward+m.PanelTransform.right*oblique).normalized;var o=c.bounds.center-d*.14f;
   Check(c.Raycast(new Ray(o,d),out var hit,.28f),"Geometric collider ray "+Get(row,"Text"));h.PreferInteractionHand(false);var state=Neutral();state.AimOrigin=h.RightAim.parent.InverseTransformPoint(o);state.AimRotation=Quaternion.Inverse(h.RightAim.parent.rotation)*Quaternion.LookRotation(d);state.Trigger=trigger;Frame(h,state);v.InvalidatePick();
   Check(v.Pick.Row!=null&&ReferenceEquals(Get(v.Pick.Row,"Row"),row),"Shared global picker actual target "+Get(row,"Text"));return state;
  }
  static void Press(AnatomyViewer v,AnatomyWristMenu m,XrHands h,string label,bool prefix=false,float oblique=0,bool release=true)
  {Frame(h,Neutral());Aim(v,m,h,Row(m,label,prefix),1,oblique);Call(m,"Update");if(release)Frame(h,Neutral());}
  static async Task Settled(AnatomyViewer v,AnatomyWristMenu m){await Wait(()=>!v.NavigationBusy&&!v.DevelopmentGenerating,"Topic completion");m.ShowSources();Call(m,"Update");await Frames(4);}
  public static bool Tick(AnatomyViewer v){if(v==null)return false;if(task==null)task=Run(v);if(!task.IsCompleted)return false;if(task.IsFaulted){Debug.LogException(task.Exception);EditorApplication.Exit(1);}return true;}
  static async Task Run(AnatomyViewer v)
  {
   dir=Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE");Directory.CreateDirectory(dir);XrHands h=null;AnatomyWristMenu m=null;bool enabled=true,forced=false;
   try
   {
    await Wait(()=>v.RegionCatalog!=null&&v.Body!=null&&!v.RegionLoading,"Normal catalogue without world import");
    h=v.GetComponent<XrHands>();m=v.GetComponent<AnatomyWristMenu>();enabled=h.enabled;h.enabled=false;forced=m.ForceVisible;Frame(h,Neutral());Frame(h,Neutral());m.ForceVisible=true;m.ShowSources();Call(m,"Update");await Frames(2);
    Check(v.SystemCount==0&&v.AdultSelectionPending,"Cold shell exists with zero atlas slots");foreach(var label in new[]{"Human anatomy","Fetal brain","MUSCULOSKELETAL MOTION"})Check(Row(m,label)!=null,"Early shell actual topic "+label);
    await AnatomyEmptyOverviewValidation.Run(v,dir);h.enabled=false;m.ForceVisible=true;Frame(h,Neutral());m.ShowSources();Call(m,"Update");await Frames(2);
    await v.OpenRegionAsync("right-elbow");await Settled(v,m);Check(Row(m,"CLEAR SELECTION")!=null,"Real loaded leaf exposes Clear before busy topic test");var import=v.OpenRegionAsync("right-upper-arm");Check(v.RegionLoading,"Real regional import is busy before queued input");Call(m,"Update");Press(v,m,h,"MUSCULOSKELETAL MOTION",release:false);Check(v.RequestedLearningMode==AnatomyLearningMode.Movement&&v.NavigationBusy,"Actual armed Movement button preserves request while regional import is busy");
    Frame(h,h.Right);Call(m,"Update");Check(!h.InteractionTriggerPressed,"Held trigger does not create a second request");Frame(h,Neutral());var helper=typeof(AnatomyEmptyOverviewValidation);var localReport=Activator.CreateInstance(helper.GetNestedType("Report",BindingFlags.NonPublic),true);helper.GetMethod("PressGuide",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{localReport,v,m,h});Check(v.RequestedLearningMode==AnatomyLearningMode.Movement,"Actual outgoing guide press cannot replace queued Movement");Press(v,m,h,"CLEAR SELECTION");v.SelectOnGuide("right-elbow");v.ClearRegionSelection();Check(v.RequestedLearningMode==AnatomyLearningMode.Movement,"Outgoing clear and guide API guards preserve queued Movement");await import;await Settled(v,m);
    Check(v.MovementActive&&v.MovementBodyView!=null&&v.MovementBodyView.TriangleCount==30000&&v.MovementBodyView.Renderer.enabled&&v.MovementBodyView.Root.gameObject.activeInHierarchy,"Queued Movement publishes real active 30000-triangle GPU body");
    Press(v,m,h,"Right arm");await Frames(3);Call(m,"Update");Press(v,m,h,"NEXT");await Frames(3);Call(m,"Update");Check(v.SelectedMovementMotion>=0&&v.MovementPaused,"Explicit actual motion controls select without autoplay");Press(v,m,h,"PLAY / PAUSE");float angle=v.MovementMotionDegrees;await Frames(12);Check(!v.MovementPaused&&Mathf.Abs(angle-v.MovementMotionDegrees)>.001f,"Actual PLAY drives live body motion");v.ToggleMovementPause();
    AnatomyUsabilityValidation.CapturePanel(m.PanelTransform,"cold-route-movement");
    foreach(var expected in new[]{AnatomyLearningMode.AdultAnatomy,AnatomyLearningMode.FetalBrain,AnatomyLearningMode.Movement}){Press(v,m,h,"Next topic: ",true,.35f);await Settled(v,m);Check(v.LearningMode==expected,"Oblique real object-side next arrow "+expected);}
    foreach(var expected in new[]{AnatomyLearningMode.FetalBrain,AnatomyLearningMode.AdultAnatomy,AnatomyLearningMode.Movement}){Press(v,m,h,"Previous topic: ",true,-.35f);await Settled(v,m);Check(v.LearningMode==expected,"Oblique real object-side previous arrow "+expected);}
    Press(v,m,h,"Human anatomy");await Settled(v,m);
    await Wait(()=>v.Development!=null,"Actual initial manifest");var manifest=v.Development;var oldTask=Get(v,"m_DevelopmentInitialization");var blocker=new TaskCompletionSource<bool>();Set(v,"<Development>k__BackingField",null);Set(v,"m_DevelopmentInitialization",blocker.Task);
    try{Press(v,m,h,"Fetal brain");Check(v.NavigationBusy&&v.RequestedLearningMode==AnatomyLearningMode.FetalBrain,"Actual early Fetal request waits on delayed shared manifest");await Frames(5);Check(!v.DevelopmentActive,"No premature Fetal atlas with missing manifest");Set(v,"<Development>k__BackingField",manifest);blocker.SetResult(true);await Settled(v,m);Check(v.DevelopmentActive,"Delayed manifest completes retained Fetal request");}
    finally{if(!blocker.Task.IsCompleted)blocker.SetResult(true);Set(v,"<Development>k__BackingField",manifest);Set(v,"m_DevelopmentInitialization",oldTask);}
    Press(v,m,h,"Human anatomy");await Settled(v,m);string oldRoot=Environment.GetEnvironmentVariable("ANATOMY_GENERATOR_FIXTURE_ROOT");Set(v,"<Development>k__BackingField",null);Set(v,"m_DevelopmentInitialization",null);Environment.SetEnvironmentVariable("ANATOMY_GENERATOR_FIXTURE_ROOT",Path.Combine(dir,"missing-manifest-negative-control"));
    try{Press(v,m,h,"Fetal brain");await Settled(v,m);Check(!v.DevelopmentActive&&!string.IsNullOrEmpty(v.NavigationError)&&v.NavigationStatus.Contains("could not load"),"Actual failed manifest I/O produces persistent user-visible navigation error");bool visible=false;foreach(var t in m.PanelTransform.GetComponentsInChildren<TMPro.TextMeshPro>())visible|=t.text.Contains("could not load");Check(visible,"Actual dock displays failed manifest feedback");}
    finally{Environment.SetEnvironmentVariable("ANATOMY_GENERATOR_FIXTURE_ROOT",oldRoot);Set(v,"<Development>k__BackingField",manifest);Set(v,"m_DevelopmentInitialization",oldTask);}
    report.passed=true;Debug.Log("[AnatomyColdNavigationValidation] PASS "+report.checks.Count);
   }
   catch(Exception e){report.error=e.ToString();throw;}
   finally{if(h!=null){Frame(h,Neutral());h.enabled=enabled;}if(m!=null)m.ForceVisible=forced;v.InvalidatePick();File.WriteAllText(Path.Combine(dir,"cold-navigation-validation.json"),JsonUtility.ToJson(report,true));}
  }
 }
}
