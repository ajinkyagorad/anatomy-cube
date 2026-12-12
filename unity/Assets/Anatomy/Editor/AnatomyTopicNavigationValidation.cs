using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using TMPro;
using UnityEngine;
using Debug=UnityEngine.Debug;
namespace Anatomy.EditorTools
{
    /// <summary>Normal startup and real wrist UI topic reachability; never force OpenMovementAsync or a cached pick.</summary>
    public static class AnatomyTopicNavigationValidation
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static Task task,selectionTask;static string directory;static readonly Report report=new Report();
        [Serializable]sealed class Result{public string name;public bool passed;}
        [Serializable]sealed class Report{public bool passed,physicalQuestTested,hardwareFpsMeasured;public string error,scope="Normal scene startup,actual wrist colliders/shared ray picker and armed synthetic controller input";public List<Result> checks=new List<Result>();public List<string> captures=new List<string>();}
        public static bool Tick(AnatomyViewer v){if(v==null)return false;if(task==null)task=Run(v);if(!task.IsCompleted)return false;if(task.IsFaulted){Debug.LogException(task.Exception);EditorApplication.Exit(1);}return true;}
        public static bool TickInitialSelection(AnatomyViewer v){if(v==null)return false;if(selectionTask==null)selectionTask=RunInitialSelection(v);if(!selectionTask.IsCompleted)return false;if(selectionTask.IsFaulted){Debug.LogException(selectionTask.Exception);EditorApplication.Exit(1);}return true;}
        static async Task RunInitialSelection(AnatomyViewer v)
        {
            await Ready(v);var h=v.GetComponent<XrHands>();bool enabled=h.enabled;h.enabled=false;
            try{Frame(h,Neutral(),Neutral());Frame(h,Neutral(),Neutral());var m=v.GetComponent<AnatomyWristMenu>();m.ForceVisible=true;m.ShowSources();Call(m,"Update");await Frames(6);await AnatomyPanelBatchReadinessValidation.Run(Environment.GetEnvironmentVariable("ANATOMY_INITIAL_SELECTION_EVIDENCE")??Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE"));await ActualPendingGuideInput(v,m,h);report.passed=true;await AnatomyInitialSelectionValidation.Run(v,Environment.GetEnvironmentVariable("ANATOMY_INITIAL_SELECTION_EVIDENCE")??Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE"));}
            catch(Exception e){report.error=e.ToString();throw;}
            finally{Call(h,"OnApplicationPause",false);Frame(h,Neutral(),Neutral());h.enabled=enabled;v.InvalidatePick();report.scope="Actual pending-adult miniature guide globalray+armedtrigger,detailtransition andrealClear; separateVoice report covers remaining presentation";File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("ANATOMY_INITIAL_SELECTION_EVIDENCE")??Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE"),"selection-guide-input-validation.json"),JsonUtility.ToJson(report,true));}
        }
        static void Check(bool value,string name){report.checks.Add(new Result{name=name,passed=value});if(!value)throw new InvalidOperationException(name);}
        static object Get(object o,string n)=>o.GetType().GetField(n,F).GetValue(o);
        static object Call(object o,string n,params object[] values)=>o.GetType().GetMethod(n,F).Invoke(o,values);
        static async Task Frames(int n){for(int i=0;i<n;i++)await Task.Yield();}
        static async Task Ready(AnatomyViewer v){float end=Time.realtimeSinceStartup+120;while(v.RegionLoading||!v.GeometryReady||v.Development==null||v.DevelopmentGenerating){if(Time.realtimeSinceStartup>end)throw new TimeoutException("Normal startup/dataset readiness including Development manifest");await Task.Yield();}await Frames(5);}
        static XrHands.HandState Neutral()=>new XrHands.HandState{Tracked=true,Source=HandSource.Controller,Position=new Vector3(0,1,.4f),AimOrigin=new Vector3(0,1,.4f),Rotation=Quaternion.identity,AimRotation=Quaternion.identity};
        static void Frame(XrHands h,XrHands.HandState l,XrHands.HandState r,bool focus=true)=>Call(h,"ApplyFrame",l,r,focus);
        static object Row(AnatomyWristMenu m,string text,bool prefix=false){foreach(var r in (IList)Get(m,"m_Rows")){string label=(string)Get(r,"Text");if(prefix?label.StartsWith(text,StringComparison.Ordinal):label==text)return r;}throw new InvalidOperationException("Missing actual topic row: "+text);}
        static Collider Volume(object r)=>(Collider)Get(r,"Volume");
        static void VisibleChoices(AnatomyWristMenu m)
        {
            foreach(string text in new[]{"Human anatomy","Fetal brain","MUSCULOSKELETAL MOTION"})
            {var r=Row(m,text);var label=(Behaviour)Get(r,"Label");var c=Volume(r);Check(label.enabled&&label.gameObject.activeInHierarchy,"Topic label visible: "+text);Check(c!=null&&c.enabled&&c.gameObject.activeInHierarchy,"Topic has an enabled cached collider: "+text);}
        }
        static void AimAt(AnatomyViewer v,AnatomyWristMenu m,XrHands h,object row,bool left,float trigger,bool focus=true)
        {
            var c=Volume(row)??((Component)Get(row,"Chip")).GetComponent<Collider>();Check(c!=null&&c.enabled&&c.gameObject.activeInHierarchy,"Actual target collider is available");Physics.SyncTransforms();var direction=m.PanelTransform.forward;var origin=c.bounds.center-direction*.14f;
            Check(c.Raycast(new Ray(origin,direction),out var hit,.28f),"Actual topic collider accepts a geometric ray");h.PreferInteractionHand(left);var l=Neutral();var r=Neutral();var aim=left?h.LeftAim:h.RightAim;Check(aim!=null&&aim.parent!=null,"Synthetic controller uses the actual tracked aim transform");var state=left?l:r;state.AimOrigin=aim.parent.InverseTransformPoint(origin);state.AimRotation=Quaternion.Inverse(aim.parent.rotation)*Quaternion.LookRotation(direction);state.Trigger=trigger;if(left)l=state;else r=state;Frame(h,l,r,focus);v.InvalidatePick();var pick=v.Pick;
            if(h.Armed)Check(pick.Row!=null&&ReferenceEquals(Get(pick.Row,"Row"),row),"Shared nonalloc ray picker reaches the actual topic row without injected cache");else Check(pick.Row==null&&!h.InteractionTriggerPressed,"Disarmed focus/release state accepts neither a pick nor a press");Call(m,"Update");
        }
        static async Task ActualPendingGuideInput(AnatomyViewer v,AnatomyWristMenu m,XrHands h)
        {
            Check(v.AdultSelectionPending&&!v.Body.gameObject.activeInHierarchy,"Real guide test begins with no selected adult body");var guide=m.PanelTransform.Find("Pick a body region");var c=guide.GetComponent<MeshCollider>();var mesh=c.sharedMesh;var vertices=mesh.vertices;var triangles=mesh.triangles;bool found=false;XrHands.HandState aimed=Neutral();
            Physics.SyncTransforms();for(int t=0;t<triangles.Length/3&&!found;t++){if(AnatomyUiMeshes.BodyRegion(t)!="right-elbow")continue;int o=t*3;var a=vertices[triangles[o]];var b=vertices[triangles[o+1]];var d=vertices[triangles[o+2]];var center=guide.TransformPoint((a+b+d)/3);var normal=guide.TransformDirection(Vector3.Cross(b-a,d-a).normalized);foreach(float sign in new[]{1f,-1f}){var origin=center+normal*.06f*sign;var direction=-normal*sign;if(!c.Raycast(new Ray(origin,direction),out var hit,.12f)||AnatomyUiMeshes.BodyRegion(hit.triangleIndex)!="right-elbow")continue;h.PreferInteractionHand(false);aimed=Neutral();aimed.AimOrigin=h.RightAim.parent.InverseTransformPoint(origin);aimed.AimRotation=Quaternion.Inverse(h.RightAim.parent.rotation)*Quaternion.LookRotation(direction);Frame(h,Neutral(),aimed);v.InvalidatePick();found=v.Pick.Row==guide.GetComponent<WristRowTag>()&&AnatomyUiMeshes.BodyRegion(v.Pick.Triangle)=="right-elbow";if(found)break;}}
            Check(found,"A real first-surface global ray reaches right-elbow miniature geometry while the adult body is hidden");aimed.Trigger=1;Frame(h,Neutral(),aimed);v.InvalidatePick();Call(m,"Update");Frame(h,Neutral(),Neutral());await Ready(v);m.ShowSources();await Frames(6);Check(!v.AdultSelectionPending&&v.Body.gameObject.activeInHierarchy,"Armed miniature-guide input displays the selected adult part");bool opacity=false,size=false;foreach(var text in m.PanelTransform.GetComponentsInChildren<TextMeshPro>())if(text.gameObject.activeInHierarchy){opacity|=text.text.StartsWith("Opacity");size|=text.text.StartsWith("Size");}Check(opacity&&size,"Real guide selection rebuilds visible adult detail controls");AnatomyUsabilityValidation.CapturePanel(m.PanelTransform,"guide-selected-part");await Click(v,m,h,"CLEAR SELECTION",AnatomyLearningMode.AdultAnatomy);Check(v.AdultSelectionPending&&!v.Body.gameObject.activeInHierarchy,"Actual clear button restores empty hidden adult overview");
        }
        static async Task Click(AnatomyViewer v,AnatomyWristMenu m,XrHands h,string label,AnatomyLearningMode expected,bool left=false,bool prefix=false)
        {
            var r=Row(m,label,prefix);Frame(h,Neutral(),Neutral());AimAt(v,m,h,r,left,1);Frame(h,Neutral(),Neutral());await Ready(v);Check(v.LearningMode==expected,"Real armed UI press enters "+expected+" through "+label);m.ShowSources();await Frames(5);VisibleChoices(m);
        }
        [Serializable]sealed class FontProbe{public string name,text;public bool active,sourceRendererEnabled;public int characters,vertices;}
        [Serializable]sealed class BatchProbe{public string type;public int fontObjects,fontMeshes,texts,cachedVertices;}
        [Serializable]sealed class RenderProbe{public string name,shader;public bool enabled,active;public int layer,vertices;public Vector3 boundsSize;}
        [Serializable]sealed class StartupProbe{public int frame;public List<FontProbe> labels=new List<FontProbe>();public List<BatchProbe> batches=new List<BatchProbe>();public List<RenderProbe> renderers=new List<RenderProbe>();}
        static void StartupFontProbe(AnatomyWristMenu m)
        {
            var p=new StartupProbe{frame=Time.frameCount};foreach(var t in m.PanelTransform.GetComponentsInChildren<TextMeshPro>(true)){var renderer=t.GetComponent<MeshRenderer>();p.labels.Add(new FontProbe{name=t.name,text=t.text,active=t.gameObject.activeInHierarchy,sourceRendererEnabled=renderer!=null&&renderer.enabled,characters=t.textInfo.characterCount,vertices=t.mesh==null?0:t.mesh.vertexCount});}
            foreach(var b in m.PanelTransform.GetComponentsInChildren<MonoBehaviour>(true)){if(b.GetType().Name.IndexOf("PanelBatch",StringComparison.OrdinalIgnoreCase)<0)continue;var data=new BatchProbe{type=b.GetType().FullName};foreach(var f in b.GetType().GetFields(F)){var a=f.GetValue(b) as ICollection;if(a==null)continue;if(f.Name=="fontObjects")data.fontObjects=a.Count;if(f.Name=="texts")data.texts=a.Count;if(f.Name=="fontMeshes"){data.fontMeshes=a.Count;foreach(var x in a)if(x is Mesh mesh)data.cachedVertices+=mesh.vertexCount;}}p.batches.Add(data);}
            foreach(var renderer in m.PanelTransform.GetComponentsInChildren<MeshRenderer>(true)){var filter=renderer.GetComponent<MeshFilter>();p.renderers.Add(new RenderProbe{name=renderer.name,enabled=renderer.enabled,active=renderer.gameObject.activeInHierarchy,layer=renderer.gameObject.layer,vertices=filter!=null&&filter.sharedMesh!=null?filter.sharedMesh.vertexCount:0,boundsSize=renderer.bounds.size,shader=renderer.sharedMaterial!=null&&renderer.sharedMaterial.shader!=null?renderer.sharedMaterial.shader.name:"none"});}
            File.WriteAllText(Path.Combine(directory,"normal-startup-font-probe.json"),JsonUtility.ToJson(p,true));
        }
        static bool StartupGlyphsReady(AnatomyWristMenu m)
        {int combined=0;foreach(var r in m.PanelTransform.GetComponentsInChildren<MeshRenderer>())if(r.enabled&&r.name=="Batched labels"){var f=r.GetComponent<MeshFilter>();if(f!=null&&f.sharedMesh!=null)combined+=f.sharedMesh.vertexCount;}if(combined==0)return false;foreach(string label in new[]{"Human anatomy","Fetal brain","MUSCULOSKELETAL MOTION"}){bool found=false;foreach(var t in m.PanelTransform.GetComponentsInChildren<TextMeshPro>())if(t.text==label&&t.mesh!=null&&t.mesh.vertexCount>0)found=true;if(!found)return false;}return true;}
        static async Task Capture(AnatomyViewer v,AnatomyWristMenu m,string name)
        {await Frames(8);if(name=="topic-human-startup-guide"){float end=Time.realtimeSinceStartup+10;while(!StartupGlyphsReady(m)){if(Time.realtimeSinceStartup>end)throw new TimeoutException("Actual startup batch glyph readiness;no fixed-delay substitution");await Task.Yield();}Check(true,"Normal startup has actual combinedglyphgeometry andall3topic sourceglyphs before capture");StartupFontProbe(m);}AnatomyUsabilityValidation.CapturePanel(m.PanelTransform,name);report.captures.Add(name+".png");}
        static async Task Run(AnatomyViewer v)
        {
            directory=Environment.GetEnvironmentVariable("ANATOMY_TOPIC_NAV_EVIDENCE")??Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE");if(string.IsNullOrWhiteSpace(directory))throw new InvalidOperationException("Unique navigation evidence required");Directory.CreateDirectory(directory);XrHands h=null;bool enabled=true;
            try
            {
                await Ready(v);Check(v.Development!=null,"Normal startup completed Development manifest initialization");Check(v.LearningMode==AnatomyLearningMode.AdultAnatomy,"Actual normal scene starts in Human anatomy without forcing a topic");h=v.GetComponent<XrHands>();enabled=h.enabled;h.enabled=false;Frame(h,Neutral(),Neutral());Frame(h,Neutral(),Neutral());var m=v.GetComponent<AnatomyWristMenu>();m.ForceVisible=true;m.ShowSources();Call(m,"Update");await Frames(6);VisibleChoices(m);await Capture(v,m,"topic-human-startup-guide");if(Environment.GetEnvironmentVariable("ANATOMY_NAV_CAPTURE_ONLY")=="1"){report.scope="Focused actual normal-startup font/batch diagnostic,no forceupdate orlater-topic substitution";report.passed=true;return;}
                Vector3 position=v.Body.position;Quaternion rotation=v.Body.rotation;float height=v.BodyHeight;var color=v.Coloring;
                // One combined real lifecycle/held/load guard,then release is required before the first switch.
                var fetal=Row(m,"Fetal brain");Call(h,"OnApplicationPause",true);AimAt(v,m,h,fetal,false,1,false);await Frames(3);Check(!h.HasInputFocus&&v.LearningMode==AnatomyLearningMode.AdultAnatomy,"Focus loss blocks a real targeted topic press");Call(h,"OnApplicationPause",false);var held=Neutral();held.Trigger=1;Frame(h,Neutral(),held);Call(m,"Update");AimAt(v,m,h,Row(m,"Fetal brain"),false,1);Check(!h.Armed&&v.LearningMode==AnatomyLearningMode.AdultAnatomy,"Held input on focus return cannot switch topics");Frame(h,Neutral(),Neutral());AimAt(v,m,h,Row(m,"Fetal brain"),false,1);bool loading=v.RegionLoading;var heldLeft=h.Left;var heldRight=h.Right;heldRight.Trigger=1;Frame(h,heldLeft,heldRight);Call(m,"Update");Check(!h.InteractionTriggerPressed,"Held trigger cannot queue a second topic switch");Frame(h,Neutral(),Neutral());await Ready(v);Check(v.LearningMode==AnatomyLearningMode.FetalBrain,"First load finishes on the requested topic without a queued duplicate");Check(loading,"The guard exercised the actual asynchronous topic-loading state");m.ShowSources();await Frames(5);VisibleChoices(m);await Capture(v,m,"topic-fetal");
                await Click(v,m,h,"MUSCULOSKELETAL MOTION",AnatomyLearningMode.Movement,true);Check(v.MovementActive&&v.MovementBodyView!=null&&v.MovementBodyView.Renderer.enabled&&v.MovementBodyView.Root.gameObject.activeInHierarchy,"Ordinary topic button reaches a live rendered Movement body");await Capture(v,m,"topic-movement");await Click(v,m,h,"Human anatomy",AnatomyLearningMode.AdultAnatomy);
                foreach(var expected in new[]{AnatomyLearningMode.FetalBrain,AnatomyLearningMode.Movement,AnatomyLearningMode.AdultAnatomy})await Click(v,m,h,"Next topic: ",expected,false,true);
                foreach(var expected in new[]{AnatomyLearningMode.Movement,AnatomyLearningMode.FetalBrain,AnatomyLearningMode.AdultAnatomy})await Click(v,m,h,"Previous topic: ",expected,true,true);
                Check(Vector3.Distance(position,v.Body.position)<.0001f&&Quaternion.Angle(rotation,v.Body.rotation)<.001f&&Mathf.Abs(height-v.BodyHeight)<.00001f&&v.Coloring==color,"Normal topic round trips preserve placement,size,rotation and style");report.passed=true;Debug.Log("[AnatomyTopicNavigationValidation] PASS "+report.checks.Count+" actual startup/UI checks");
            }
            catch(Exception e){report.error=e.ToString();throw;}
            finally{if(h!=null){Call(h,"OnApplicationPause",false);Frame(h,Neutral(),Neutral());h.enabled=enabled;v.InvalidatePick();}File.WriteAllText(Path.Combine(directory,"topic-navigation-validation.json"),JsonUtility.ToJson(report,true));}
        }
    }
}
