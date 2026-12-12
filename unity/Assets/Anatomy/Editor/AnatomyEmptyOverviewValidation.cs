using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;
namespace Anatomy.EditorTools
{
    /// <summary>Actual empty-startup guide geometry and shared picker, then the ordinary leaf/clear routes.</summary>
    public static class AnatomyEmptyOverviewValidation
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        [Serializable] sealed class CheckRow { public string name;public bool passed; }
        [Serializable] sealed class Sample { public string phase,region;public int systems,worldTriangles;public bool pending,bodyActive; }
        [Serializable] sealed class Report
        {
            public bool passed,physicalQuestTested,hardwareFpsMeasured;public string error;
            public string scope="Normal scene catalogue/guide readiness with zero atlas slots; actual guide MeshCollider/shared picker/armed controller press; real leaf import and clear return";
            public List<CheckRow> checks=new List<CheckRow>();public List<Sample> samples=new List<Sample>();
        }
        static object Get(object target,string name)=>target.GetType().GetField(name,F).GetValue(target);
        static object Call(object target,string name,params object[] args)=>target.GetType().GetMethod(name,F).Invoke(target,args);
        static void Check(Report report,bool pass,string name){report.checks.Add(new CheckRow{name=name,passed=pass});if(!pass)throw new InvalidOperationException(name);}
        static XrHands.HandState Neutral()=>new XrHands.HandState{Tracked=true,Source=HandSource.Controller,Position=new Vector3(0,1,.4f),AimOrigin=new Vector3(0,1,.4f),Rotation=Quaternion.identity,AimRotation=Quaternion.identity};
        static void Frame(XrHands hands,XrHands.HandState right)=>Call(hands,"ApplyFrame",Neutral(),right,true);
        static async Task Wait(Func<bool> ready,string phase)
        {
            float end=Time.realtimeSinceStartup+180;
            while(!ready()){if(Time.realtimeSinceStartup>end)throw new TimeoutException("Empty overview validation: "+phase);await Task.Yield();}
        }
        static void SampleState(Report report,AnatomyViewer v,string phase)
        {report.samples.Add(new Sample{phase=phase,region=v.RegionKey,systems=v.SystemCount,worldTriangles=v.VisibleTriangleCount,pending=v.AdultSelectionPending,bodyActive=v.Body!=null&&v.Body.gameObject.activeInHierarchy});}
        static object Row(AnatomyWristMenu menu,string label)
        {
            foreach(var row in (IList)Get(menu,"m_Rows"))if((string)Get(row,"Text")==label)return row;
            return null;
        }
        static XrHands.HandState Aim(XrHands hands,Vector3 origin,Vector3 direction)
        {
            hands.PreferInteractionHand(false);var state=Neutral();var aim=hands.RightAim;
            if(aim==null||aim.parent==null)throw new InvalidOperationException("Actual interaction aim missing");
            state.AimOrigin=aim.parent.InverseTransformPoint(origin);state.AimRotation=Quaternion.Inverse(aim.parent.rotation)*Quaternion.LookRotation(direction);return state;
        }
        static void PressGuide(Report report,AnatomyViewer viewer,AnatomyWristMenu menu,XrHands hands)
        {
            var guide=menu.PanelTransform.Find("Pick a body region");var collider=guide?.GetComponent<MeshCollider>();
            Check(report,collider!=null&&collider.enabled&&guide.gameObject.activeInHierarchy,"The independent startup guide has an active actual MeshCollider");
            var vertices=collider.sharedMesh.vertices;var triangles=collider.sharedMesh.triangles;bool found=false;var state=Neutral();
            Physics.SyncTransforms();
            for(int t=0;t<triangles.Length/3&&!found;t++)
            {
                if(AnatomyUiMeshes.BodyRegion(t)!="right-elbow")continue;int at=t*3;
                var a=vertices[triangles[at]];var b=vertices[triangles[at+1]];var c=vertices[triangles[at+2]];
                var center=guide.TransformPoint((a+b+c)/3);var normal=guide.TransformDirection(Vector3.Cross(b-a,c-a).normalized);
                for(int side=-1;side<=1;side+=2)
                {
                    var origin=center+normal*.06f*side;var direction=-normal*side;
                    if(!collider.Raycast(new Ray(origin,direction),out var hit,.12f)||AnatomyUiMeshes.BodyRegion(hit.triangleIndex)!="right-elbow")continue;
                    state=Aim(hands,origin,direction);Frame(hands,state);viewer.InvalidatePick();
                    found=viewer.Pick.Row==guide.GetComponent<WristRowTag>()&&AnatomyUiMeshes.BodyRegion(viewer.Pick.Triangle)=="right-elbow";
                    if(found)break;
                }
            }
            Check(report,found,"Shared picker reaches the right-elbow guide surface with zero atlas slots and no injected pick");
            Check(report,hands.Armed,"Real neutral release arms the guide input");
            state.Trigger=1;Frame(hands,state);viewer.InvalidatePick();Call(menu,"Update");Frame(hands,Neutral());
        }
        static void PressRow(Report report,AnatomyViewer viewer,AnatomyWristMenu menu,XrHands hands,object row)
        {
            var volume=Get(row,"Volume") as Collider??((Component)Get(row,"Chip")).GetComponent<Collider>();
            Check(report,volume!=null&&volume.enabled&&volume.gameObject.activeInHierarchy,"Clear selection has an active actual collider");
            Physics.SyncTransforms();var direction=menu.PanelTransform.forward;var origin=volume.bounds.center-direction*.14f;
            Check(report,volume.Raycast(new Ray(origin,direction),out var hit,.28f),"Clear collider accepts a geometric ray");
            var state=Aim(hands,origin,direction);Frame(hands,state);viewer.InvalidatePick();var picked=viewer.Pick.Row;
            Check(report,picked!=null&&ReferenceEquals(Get(picked,"Row"),row),"Shared picker reaches the actual clear row without cache injection");
            state.Trigger=1;Frame(hands,state);viewer.InvalidatePick();Call(menu,"Update");Frame(hands,Neutral());
        }
        public static async Task Run(AnatomyViewer viewer,string evidenceDirectory)
        {
            if(string.IsNullOrWhiteSpace(evidenceDirectory))throw new ArgumentException("Unique evidence directory required",nameof(evidenceDirectory));
            var report=new Report();XrHands hands=null;AnatomyWristMenu menu=null;bool enabled=true,forced=false;
            try
            {
                if(viewer==null)throw new ArgumentNullException(nameof(viewer));
                await Wait(()=>viewer.RegionCatalog!=null&&!viewer.NavigationBusy&&viewer.Body!=null,"initial catalogue");
                Check(report,viewer.RegionKey=="overview"&&viewer.SystemCount==0&&viewer.VisibleTriangleCount==0,"Cold startup imports zero world atlas systems/triangles");
                Check(report,viewer.GeometryReady&&viewer.AdultSelectionPending&&!viewer.Body.gameObject.activeInHierarchy,"Zero-slot startup is ready and keeps the unchosen world model hidden");
                Check(report,viewer.SelectedRegions.Length==0&&viewer.GuideSelection.Length==0,"Startup selection is empty rather than a fabricated overview member");
                menu=viewer.GetComponent<AnatomyWristMenu>();hands=viewer.GetComponent<XrHands>();
                if(menu==null||hands==null)throw new InvalidOperationException("Actual menu/input adapter missing");
                enabled=hands.enabled;hands.enabled=false;forced=menu.ForceVisible;Frame(hands,Neutral());Frame(hands,Neutral());menu.ForceVisible=true;menu.ShowSources();Call(menu,"Update");
                await Wait(()=>menu.PanelTransform!=null&&menu.PanelTransform.Find("Pick a body region")!=null,"independent guide surface");
                foreach(string label in new[]{"Human anatomy","Fetal brain","MUSCULOSKELETAL MOTION"})Check(report,Row(menu,label)!=null,"Early zero-slot dock retains the real topic row: "+label);
                SampleState(report,viewer,"cold empty guide");PressGuide(report,viewer,menu,hands);
                await Wait(()=>!viewer.NavigationBusy&&viewer.RegionKey=="right-elbow"&&viewer.SystemCount>0&&viewer.GeometryReady,"actual right-elbow import");
                Check(report,!viewer.AdultSelectionPending&&viewer.VisibleTriangleCount>0,"Actual armed guide press loads real leaf geometry and leaves pending-selection state");
                SampleState(report,viewer,"selected leaf");
                object clear=null;
                await Wait(()=>{Call(menu,"Update");clear=Row(menu,"CLEAR SELECTION");return clear!=null;},"actual loaded clear row");
                PressRow(report,viewer,menu,hands,clear);
                await Wait(()=>!viewer.NavigationBusy&&viewer.RegionKey=="overview"&&viewer.SystemCount==0,"clear back to empty overview");
                Check(report,viewer.VisibleTriangleCount==0&&viewer.GeometryReady&&viewer.AdultSelectionPending&&viewer.SelectedRegions.Length==0,"Clear selection releases atlas geometry and returns to the empty guide without overview import");
                await Wait(()=>!viewer.Body.gameObject.activeInHierarchy,"unchosen body visibility after clear");
                SampleState(report,viewer,"cleared empty guide");report.passed=true;
            }
            catch(Exception exception){report.error=exception.ToString();throw;}
            finally
            {
                if(hands!=null){Call(hands,"OnApplicationPause",false);Frame(hands,Neutral());hands.enabled=enabled;}
                if(menu!=null)menu.ForceVisible=forced;if(viewer!=null)viewer.InvalidatePick();
                Directory.CreateDirectory(evidenceDirectory);string path=Path.Combine(evidenceDirectory,"empty-overview-validation-"+DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffffffZ")+".json");
                using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write);using var writer=new StreamWriter(stream);writer.Write(JsonUtility.ToJson(report,true));
            }
        }
    }
}
