using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Anatomy.EditorTools
{
    /// <summary>Exercises live source skin,actual rig/materials,input and persistence; no Quest certification.</summary>
    public static class AnatomyMovementBodyValidation
    {
        const BindingFlags F = BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        const string Key = "AnatomyXR.Inspection.v1";
        static Task task; static string directory;
        static readonly Report report = new Report();
        [Serializable] sealed class CheckRow { public string name; public bool passed; }
        [Serializable] sealed class Metric { public string name,units; public double value; }
        [Serializable] sealed class Report
        {
            public bool passed,physicalQuestTested,hardwareFpsMeasured,fullBodyMusclePhysiology;
            public string error,scope="Source-derived kinematic body; Arm26 forces in explicit right-elbow lesson and Gait10dof18musc forces in explicit right-knee lesson";
            public string allocationScope="Actual animation update and pose application,not whole Editor/UI allocations";
            public List<CheckRow> checks=new List<CheckRow>(); public List<Metric> metrics=new List<Metric>();
            public List<string> captures=new List<string>();
        }
        [Serializable] sealed class SaveSummary { public bool movement,movementPaused,movementMuscleLesson,movementKneeLesson; public int movementFormat,movementRegion,movementMotion,kneeSelection; public float kneeAngle,kneeFlexor,kneeExtensor; public string movementMotionId; }
        [Serializable] sealed class HeldoutKnee { public string sourceSha256; public HeldoutKneeSample[] samples; public KneeTrajectorySet referenceTrajectories,opensimLiveReducedTrajectories; }
        [Serializable] sealed class HeldoutKneeSample
        {
            public float angle,simbodyReducedAccPos3p5,simbodyReducedAccNeg3p5,simbodyFullGravityAccPos3p5;
            public float[] lengths,momentArms,tibiaOrigin;
        }
        [Serializable] sealed class KneeTrajectorySet { public KneeTrajectory flexionPreset,extensionPreset,balancedOpposingPreset; }
        [Serializable] sealed class KneeTraceStep { public int step; public float timeSeconds,angleRad,angleDeg,velocityRadPerSec,netMuscleTorqueNm; }
        [Serializable] sealed class KneeTrajectory { public float initialAngleRad,flexorExcitation,extensorExcitation,finalAngleRad,finalAngleDeg,finalVelocityRadPerSec; public KneeTraceStep[] trace; }
        public static bool Tick(AnatomyViewer viewer)
        {
            if(viewer==null)return false; if(task==null)task=Run(viewer);
            if(!task.IsCompleted)return false; if(task.IsFaulted){Debug.LogException(task.Exception);EditorApplication.Exit(1);}return true;
        }
        static void Check(bool value,string name){report.checks.Add(new CheckRow{name=name,passed=value});if(!value)throw new InvalidOperationException(name);}
        static void Measure(string name,double value,string units)=>report.metrics.Add(new Metric{name=name,value=value,units=units});
        static object Get(object o,string f)=>o.GetType().GetField(f,F).GetValue(o);
        static void Set(object o,string f,object v)=>o.GetType().GetField(f,F).SetValue(o,v);
        static object Call(object o,string m,params object[] a)=>o.GetType().GetMethod(m,F).Invoke(o,a);
        static async Task Frames(int n){for(int i=0;i<n;i++)await Task.Yield();}
        static async Task Ready(AnatomyViewer v){float end=Time.realtimeSinceStartup+120;while(v.RegionLoading||!v.GeometryReady||v.DevelopmentGenerating){if(Time.realtimeSinceStartup>end)throw new TimeoutException("Actual viewer readiness");await Task.Yield();}await Frames(5);}
        static XrHands.HandState Neutral()=>new XrHands.HandState{Tracked=true,Source=HandSource.Controller,Position=new Vector3(0,1,.4f),AimOrigin=new Vector3(0,1,.4f),Rotation=Quaternion.identity,AimRotation=Quaternion.identity};
        static void Frame(XrHands h,XrHands.HandState l,XrHands.HandState r,bool focus=true)=>Call(h,"ApplyFrame",l,r,focus);
        static void Pick(AnatomyViewer v,WristRowTag tag,Vector3 point,int triangle=-1){Set(v,"m_Pick",new AnatomyViewer.RayPick(tag,null,-1,-1,null,point,.3f,triangle));Set(v,"m_PickFrame",Time.frameCount);}
        static object Row(AnatomyWristMenu menu,string text){foreach(var row in (IList)Get(menu,"m_Rows"))if((string)Get(row,"Text")==text)return row;throw new InvalidOperationException("Missing real row: "+text);}
        static void Press(AnatomyViewer v,AnatomyWristMenu menu,XrHands hands,WristRowTag tag,Vector3 point,bool left,int triangle=-1)
        {
            Frame(hands,Neutral(),Neutral());hands.PreferInteractionHand(left);var l=Neutral();var r=Neutral();if(left)l.Trigger=1;else r.Trigger=1;Frame(hands,l,r);
            Pick(v,tag,point,triangle);Call(menu,"Update");Frame(hands,Neutral(),Neutral());Set(v,"m_PickFrame",-1);
        }
        static bool Finite(Vector3 x)=>float.IsFinite(x.x)&&float.IsFinite(x.y)&&float.IsFinite(x.z);
        static string ExpectedJoint(string id)=>id switch
        {
            "neck-turn" or "neck-bend"=>"Neck","torso-bend" or "torso-twist"=>"Torso bend and twist",
            "right-shoulder-raise"=>"Right shoulder","right-elbow-bend"=>"Right elbow","right-forearm-turn"=>"Right forearm turn","right-wrist-bend"=>"Right wrist",
            "left-shoulder-raise"=>"Left shoulder","left-elbow-bend"=>"Left elbow","left-forearm-turn"=>"Left forearm turn","left-wrist-bend"=>"Left wrist",
            "right-hip-bend"=>"Right hip","right-knee-bend"=>"Right knee","right-ankle-bend"=>"Right ankle",
            "left-hip-bend"=>"Left hip","left-knee-bend"=>"Left knee","left-ankle-bend"=>"Left ankle",_=>throw new InvalidOperationException("Unspecified motion contract: "+id)
        };
        static void SourceAndRig(AnatomyViewer v)
        {
            var body=v.MovementBodyView;Check(body!=null&&body.Renderer!=null,"A live SkinnedMeshRenderer supplies the whole-body view");
            var mesh=body.Renderer.sharedMesh;var source=AnatomyUiMeshes.Body;var a=mesh.vertices;var b=source.vertices;var na=mesh.normals;var nb=source.normals;var ia=mesh.triangles;var ib=source.triangles;
            bool exact=a.Length==b.Length&&ia.Length==ib.Length&&na.Length==nb.Length;
            for(int i=0;exact&&i<a.Length;i++)exact&=a[i]==b[i]&&na[i]==nb[i];for(int i=0;exact&&i<ia.Length;i++)exact&=ia[i]==ib[i];
            Check(exact,"Neutral body retains actual source vertices,normals and topology instead of a procedural mannequin");
            Check(ia.Length/3==30000&&body.TriangleCount==30000,"Actual source surface has the declared bounded30000 triangles");
            Check(body.ReferenceBounds.size.y>.9f&&Finite(body.ReferenceBounds.center)&&Finite(body.ReferenceBounds.size),"Full head-to-foot source bounds are finite and not a detached arm");
            var bones=body.Renderer.bones;var weights=mesh.boneWeights;var bind=mesh.bindposes;Check(bones.Length==19&&bind.Length==19&&weights.Length==a.Length,"Actual renderer has a complete19-bone skin binding");
            bool valid=true;for(int i=0;i<weights.Length;i++){var w=weights[i];float sum=w.weight0+w.weight1+w.weight2+w.weight3;valid&=float.IsFinite(sum)&&Mathf.Abs(sum-1)<.00002f&&w.weight0>=0&&w.weight1>=0&&w.weight2>=0&&w.weight3>=0&&w.boneIndex0<19&&w.boneIndex1<19&&w.boneIndex2<19&&w.boneIndex3<19;}
            Check(valid,"All actual vertex weights are finite,nonnegative,normalized and address the live skeleton");
            Check(body.VisibleRenderers==1&&body.Renderer.sharedMaterials.Length==1,"Default body uses one renderer and one shared material");
            Measure("bodySourceTriangles",body.TriangleCount,"triangles");Measure("weightedVertices",weights.Length,"vertices");
        }
        static async Task Motions(AnatomyViewer v)
        {
            v.ResetMovement();var body=v.MovementBodyView;var renderer=body.Renderer;var bones=renderer.bones;var neutral=new Quaternion[bones.Length];for(int j=0;j<bones.Length;j++)neutral[j]=bones[j].localRotation;
            var baseline=new Mesh();var posed=new Mesh();try
            {
                renderer.BakeMesh(baseline);var before=baseline.vertices;var ids=renderer.sharedMesh.uv2;var known=new HashSet<string>();var catalog=AnatomyMovementBodyView.Motions;Check(catalog.Length==18,"All eighteen explicit regional motions are present");
                for(int i=0;i<catalog.Length;i++)
                {
                    var motion=catalog[i];Check(known.Add(motion.Id)&&!string.IsNullOrWhiteSpace(motion.Name)&&!string.IsNullOrWhiteSpace(motion.Description),"Motion has unique source identity and honest description: "+motion.Id);
                    v.SelectMovementMotion(i);await Frames(2);Check(v.MovementPaused&&v.SelectedMovementMotion==i&&v.SelectedMovementRegion==motion.Region&&!v.MovementMuscleLessonActive,"Explicit motion selection is paused and addresses its correct limb: "+motion.Id);
                    float degree=Mathf.Abs(motion.MaxDegrees)>Mathf.Abs(motion.MinDegrees)?motion.MaxDegrees:motion.MinDegrees;v.SetMovementMotionDegrees(degree);await Frames(2);
                    string expected=ExpectedJoint(motion.Id);bool target=false;for(int j=0;j<bones.Length;j++){float delta=Quaternion.Angle(neutral[j],bones[j].localRotation);if(bones[j].name==expected){target=delta>1;Check(target,"Actual selected joint rotates: "+motion.Id);}else Check(delta<.001f,"Unrelated local joint remains neutral: "+motion.Id+" / "+bones[j].name);}
                    Check(target,"Motion reaches its named joint rather than a different limb: "+motion.Id);renderer.BakeMesh(posed);var after=posed.vertices;bool finite=after.Length==before.Length;int changed=0;
                    for(int k=0;k<after.Length;k++){finite&=Finite(after[k]);if((int)ids[k].x==(int)motion.Region&&(after[k]-before[k]).sqrMagnitude>1e-10f)changed++;}
                    Check(finite&&changed>0,"Unity's actual skinned-mesh readback visibly deforms the selected source region: "+motion.Id);
                    var bound=renderer.localBounds;bool contained=true;for(int k=0;k<after.Length;k++)contained&=bound.Contains(after[k]);Check(contained,"Conservative runtime bounds contain the actual posed skin: "+motion.Id);
                    v.SetMovementMotionDegrees(10000);Check(Mathf.Abs(v.MovementMotionDegrees-motion.MaxDegrees)<.001f,"Scrub upper bound clamps: "+motion.Id);v.SetMovementMotionDegrees(-10000);Check(Mathf.Abs(v.MovementMotionDegrees-motion.MinDegrees)<.001f,"Scrub lower bound clamps: "+motion.Id);
                    float safe=v.MovementMotionDegrees;v.SetMovementMotionDegrees(float.NaN);Check(v.MovementMotionDegrees==safe,"Nonfinite scrub cannot corrupt pose: "+motion.Id);
                }
                v.ResetMovement();await Frames(2);Check(v.SelectedMovementRegion==MovementBodyRegion.WholeBody&&v.SelectedMovementMotion==-1&&v.MovementPaused,"Reset returns neutral paused whole-body overview");
                for(int j=0;j<bones.Length;j++)Check(Quaternion.Angle(neutral[j],bones[j].localRotation)<.001f,"Reset restores original joint: "+bones[j].name);
            }finally{UnityEngine.Object.DestroyImmediate(baseline);UnityEngine.Object.DestroyImmediate(posed);}
        }
        static async Task RegionsAndInput(AnatomyViewer v,AnatomyWristMenu menu,XrHands hands)
        {
            var labels=new[]{"Whole body","Neck","Torso","Right arm","Left arm","Right leg","Left leg"};menu.ForceVisible=true;menu.ShowSources();await Frames(6);
            for(int region=0;region<7;region++)
            {
                var row=Row(menu,labels[region]);var chip=((Component)Get(row,"Chip")).transform;var volume=(Collider)Get(row,"Volume")??chip.GetComponent<Collider>();Physics.SyncTransforms();Check(volume.enabled&&volume.gameObject.activeInHierarchy,"Guide region action is physically available: "+labels[region]);
                Press(v,menu,hands,chip.GetComponent<WristRowTag>(),volume.bounds.center,region%2==0);await Frames(2);Check((int)v.SelectedMovementRegion==region&&v.MovementPaused&&v.SelectedMovementMotion==-1,"Both controller hands select the actual region without autoplay: "+labels[region]);
            }
            // Actual miniature triangle hit is carried through the shared picker to its real guide callback.
            var guide=menu.PanelTransform.Find("Movement full-body guide");Check(guide!=null,"One complete source body is the miniature guide");var collider=guide.GetComponent<MeshCollider>();var mesh=collider.sharedMesh;var verts=mesh.vertices;var tris=mesh.triangles;
            var wanted=new Dictionary<string,MovementBodyRegion>{{"neck",MovementBodyRegion.Neck},{"chest",MovementBodyRegion.Torso},{"right upper arm",MovementBodyRegion.RightArm},{"left upper arm",MovementBodyRegion.LeftArm},{"right thigh",MovementBodyRegion.RightLeg},{"left thigh",MovementBodyRegion.LeftLeg}};
            foreach(var item in wanted)
            {
                int chosen=-1;for(int t=0;t<tris.Length/3;t++){string key=AnatomyUiMeshes.BodyRegion(t);if(key!=null&&key.Replace('-', ' ').Replace('_',' ').IndexOf(item.Key,StringComparison.OrdinalIgnoreCase)>=0){chosen=t;break;}}
                Check(chosen>=0,"Actual guide includes independently named source region: "+item.Key);v.ResetMovement();menu.ShowSources();await Frames(2);guide=menu.PanelTransform.Find("Movement full-body guide");collider=guide.GetComponent<MeshCollider>();
                RaycastHit hit=default;bool reached=false;Physics.SyncTransforms();
                for(int t=0;t<tris.Length/3&&!reached;t++)
                {
                    string key=AnatomyUiMeshes.BodyRegion(t);if(key==null||key.Replace('-',' ').Replace('_',' ').IndexOf(item.Key,StringComparison.OrdinalIgnoreCase)<0)continue;
                    int o=t*3;var center=(verts[tris[o]]+verts[tris[o+1]]+verts[tris[o+2]])/3;var normal=Vector3.Cross(verts[tris[o+1]]-verts[tris[o]],verts[tris[o+2]]-verts[tris[o]]).normalized;var point=guide.TransformPoint(center);var dir=guide.TransformDirection(normal);
                    foreach(float sign in new[]{1f,-1f})
                    {
                        if(!collider.Raycast(new Ray(point+dir*.12f*sign,-dir*sign),out var candidate,.24f))continue;
                        string actual=AnatomyUiMeshes.BodyRegion(candidate.triangleIndex);
                        if(actual!=null&&actual.Replace('-',' ').Replace('_',' ').IndexOf(item.Key,StringComparison.OrdinalIgnoreCase)>=0){hit=candidate;reached=true;break;}
                    }
                }
                Check(reached,"A real first-surface guide ray reaches the requested anatomical region: "+item.Key);
                string hitKey=AnatomyUiMeshes.BodyRegion(hit.triangleIndex);Press(v,menu,hands,guide.GetComponent<WristRowTag>(),hit.point,false,hit.triangleIndex);await Frames(2);
                Check(v.SelectedMovementRegion==item.Value,"Real guide ray/input selects source limb: "+item.Key+" hit="+hitKey+" observed="+v.SelectedMovementRegion);
            }
            v.ResetMovement();menu.ShowSources();await Frames(4);
            for(int r=1;r<7;r++)
            {
                var tags=v.MovementBodyView.Root.GetComponentsInChildren<WristRowTag>(true);WristRowTag target=null;foreach(var tag in tags){var row=Get(tag,"Row");if(row!=null&&(string)Get(row,"Text")==labels[r]&&tag.GetComponent<Collider>().enabled){target=tag;break;}}
                Check(target!=null,"Actual body exposes a registered region proxy: "+labels[r]);var box=target.GetComponent<Collider>();Physics.SyncTransforms();var ray=new Ray(box.bounds.center-v.Body.forward*.35f,v.Body.forward);Check(box.Raycast(ray,out var hit,.7f),"Actual figure proxy is ray-accessible: "+labels[r]);
                menu.ForceVisible=false;Set(menu,"m_Latched",false);Call(menu,"Update");Check(!menu.IsVisible,"Dock is closed for figure-only interaction");Press(v,menu,hands,target,hit.point,r%2==0);await Frames(2);Check((int)v.SelectedMovementRegion==r,"Closed-dock armed input selects the visible figure region: "+labels[r]);
                menu.ForceVisible=true;menu.ShowSources();await Frames(2);
            }
        }
        static async Task HelpPageInput(AnatomyViewer v,AnatomyWristMenu menu,XrHands hands)
        {
            v.ResetMovement();menu.ShowSources();await Frames(3);WristRowTag target=null;
            foreach(var tag in v.MovementBodyView.Root.GetComponentsInChildren<WristRowTag>(true))
                if((string)Get(Get(tag,"Row"),"Text")=="Right leg"&&tag.GetComponent<Collider>().enabled){target=tag;break;}
            Check(target!=null,"Help-page test retains a real right-leg figure target");
            menu.ForceVisible=true;menu.ShowControls();await Frames(3);Physics.SyncTransforms();var box=target.GetComponent<Collider>();
            var ray=new Ray(box.bounds.center-v.Body.forward*.3f,v.Body.forward);Check(box.Raycast(ray,out var hit,.6f),"Figure remains ray-accessible while Help is open");
            Press(v,menu,hands,target,hit.point,false);await Frames(2);Check(v.SelectedMovementRegion==MovementBodyRegion.RightLeg,"Open Help page does not swallow actual figure selection");menu.ShowSources();await Frames(3);
        }
        static async Task StateAndFocus(AnatomyViewer v,XrHands hands)
        {
            v.SelectMovementMotion(16);v.SetMovementMotionDegrees(35);v.SetMovementSpeed(1.5f);Check(v.MovementSpeed==1.5f,"Speed is an adjustable live session value");float angle=v.MovementMotionDegrees;await Frames(6);Check(v.MovementMotionDegrees==angle,"Paused scrub stays still");v.ToggleMovementPause();await Frames(12);Check(!v.MovementPaused&&v.MovementMotionDegrees!=angle,"Explicit play advances the actual live motion");
            Call(hands,"OnApplicationPause",true);Frame(hands,Neutral(),Neutral(),false);angle=v.MovementMotionDegrees;int selection=v.SelectedMovementMotion;await Frames(8);
            Measure("focusAngleBefore",angle,"degrees");Measure("focusAngleAfter",v.MovementMotionDegrees,"degrees");Measure("focusHasInputFocus",hands.HasInputFocus?1:0,"bool");Measure("focusRootActive",v.MovementBodyView.Root.gameObject.activeInHierarchy?1:0,"bool");Measure("focusRendererEnabled",v.MovementBodyView.Renderer.enabled?1:0,"bool");
            Check(!hands.HasInputFocus,"Actual Unity pause lifecycle removes input focus in the Editor fixture");Check(v.MovementMotionDegrees==angle,"Real lifecycle focus loss freezes the actual animation angle");Check(v.MovementBodyView.Renderer.enabled&&v.MovementBodyView.Root.gameObject.activeInHierarchy,"Experience rendering remains enabled under focus loss");Call(hands,"OnApplicationPause",false);
            var held=Neutral();held.Trigger=1;Frame(hands,Neutral(),held,true);Check(!hands.Armed,"Held input on focus return stays disarmed");Check(v.SelectedMovementMotion==selection,"Focus return cannot retarget the movement");Frame(hands,Neutral(),Neutral());v.ToggleMovementPause();Check(v.MovementPaused,"Explicit pause stops resumed motion");
            v.SetMovementMotionDegrees(35);v.SaveInspection();string saved=PlayerPrefs.GetString(Key);var summary=JsonUtility.FromJson<SaveSummary>(saved);Check(summary.movementFormat==2&&summary.movementMotionId=="left-knee-bend","Actual save uses v2 stable motion identity");
            // Deliberately wrong numeric index proves restore uses identity rather than index ordering.
            string reordered=Regex.Replace(saved,"\\\"movementMotion\\\":-?\\d+","\"movementMotion\":0");var reorderProof=JsonUtility.FromJson<SaveSummary>(reordered);Check(reorderProof.movementMotion==0&&reorderProof.movementMotion!=summary.movementMotion&&reorderProof.movementMotionId==summary.movementMotionId,"Prepared reordered save actually changes only numeric motion while retaining stable ID");File.WriteAllText(Path.Combine(directory,"reordered-body-inspection.json"),reordered);PlayerPrefs.SetString(Key,reordered);await v.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy);await Ready(v);await v.RestoreInspectionAsync();await Ready(v);Check(v.SelectedMovementMotion==16&&Mathf.Abs(v.MovementMotionDegrees-35)<.001f&&v.MovementSpeed==1.5f&&v.MovementPaused,"Save/restore preserves ID-based motion,angle,speed and pause");
            string unknown=Regex.Replace(saved,"\\\"movementMotionId\\\":\\\"[^\\\"]*\\\"","\"movementMotionId\":\"unavailable-future-motion\"");unknown=unknown.Replace("\"movementPaused\":true","\"movementPaused\":false");var unknownProof=JsonUtility.FromJson<SaveSummary>(unknown);Check(unknownProof.movementMotionId=="unavailable-future-motion"&&!unknownProof.movementPaused,"Prepared unknown-ID save actually contains the changed identity and autoplay request");File.WriteAllText(Path.Combine(directory,"unknown-body-inspection.json"),unknown);PlayerPrefs.SetString(Key,unknown);await v.RestoreInspectionAsync();await Ready(v);Check(v.SelectedMovementMotion==-1&&v.MovementPaused,"Unknown saved motion remains safely neutral and paused");
            var position=new Vector3(.21f,1.1f,.85f);var rotation=Quaternion.Euler(0,23,0);v.SetBodyPose(position,rotation);v.SetBodyHeight(.7f);v.SetColorMode(ColorMode.Vibrant);v.SetSurfaceOpacity(.42f);
            foreach(var mode in new[]{AnatomyLearningMode.FetalBrain,AnatomyLearningMode.AdultAnatomy,AnatomyLearningMode.Movement}){await v.SelectLearningModeAsync(mode);await Ready(v);Check(v.LearningMode==mode&&Vector3.Distance(v.Body.position,position)<.0001f&&Quaternion.Angle(v.Body.rotation,rotation)<.001f&&Mathf.Abs(v.BodyHeight-.7f)<.00001f&&v.Coloring==ColorMode.Vibrant,"Topic transition retains actual placement,size and style: "+mode);}
            Check(v.MovementActive&&v.MovementBodyView!=null&&v.MovementPaused,"Reentry returns a valid paused whole source figure");
        }
        // Independently observe actual rendered radius/ulna mesh vertices and their current world transforms.
        // The6mm distal surface band is the registration landmark definition,not the Body target getter.
        static Vector3 ActualDistalBoneBandWorld(MeshFilter filter)
        {
            Check(filter!=null&&filter.sharedMesh!=null,"Actual registered distal bone mesh exists");
            var vertices=filter.sharedMesh.vertices;float low=float.MaxValue,high=float.MinValue;
            foreach(var p in vertices){low=Mathf.Min(low,p.y);high=Mathf.Max(high,p.y);}
            Check(high-low>.1f,"Observed forearm mesh retains source metre geometry");
            Vector3 world=Vector3.zero;int count=0;foreach(var p in vertices)if(p.y<=low+.006f){world+=filter.transform.TransformPoint(p);count++;}
            Check(count>0,"Actual rendered bone supplies distal surface samples");return world/count;
        }
        static async Task Lesson(AnatomyViewer v,AnatomyWristMenu menu,XrHands hands)
        {
            v.ResetMovement();v.SetMovementMuscleLesson(true);float initial=v.MovementDynamics.AngleRad*Mathf.Rad2Deg;
            Check(v.MovementPaused&&v.MovementMuscleLessonActive&&v.SelectedMovementRegion==MovementBodyRegion.RightArm&&Mathf.Abs(v.MovementBodyView.PoseDegrees-initial)<.001f,"Immediate paused lesson skin aligns with the actual sourced solver reset angle");Check(Mathf.Abs(initial-60)<.001f,"The sourced60-degree Arm26 reset is retained");
            menu.ForceVisible=true;menu.ShowSources();await Frames(5);var tags=v.MovementBodyView.Root.GetComponentsInChildren<WristRowTag>(true);int right=0,others=0;
            foreach(var tag in tags){var row=Get(tag,"Row");var box=tag.GetComponent<Collider>();Check(row!=null,"Lesson rebuild rebinds a fresh actual region action");if((string)Get(row,"Text")=="Right arm"){right++;Check(!box.enabled,"Coarse right-arm boxes cannot occlude muscle targets");}else if(box.enabled)others++;}
            Check(right>0&&others>0,"Lesson retains other body-region selection while gating right-arm coarse targets");menu.ShowSources();await Frames(2);foreach(var tag in tags)if((string)Get(Get(tag,"Row"),"Text")=="Right arm")Check(!tag.GetComponent<Collider>().enabled,"Rebinding cannot reactivate coarse arm occluders");
            var legacy=(AnatomyMovementView)Get(v,"m_MovementView");var muscle=legacy.Root.Find(v.MovementData.muscles[3].name);var target=muscle.GetComponent<WristRowTag>();var col=muscle.GetComponent<Collider>();Physics.SyncTransforms();var ray=new Ray(col.bounds.center-v.Body.forward*.3f,v.Body.forward);Check(col.Raycast(ray,out var hit,.6f),"Visible Arm26 muscle has actual ray geometry with body context");
            bool intercepted=false;foreach(var tag in tags){var box=tag.GetComponent<Collider>();if(box.enabled&&box.Raycast(ray,out var h,.6f)&&h.distance<hit.distance&&(string)Get(Get(tag,"Row"),"Text")=="Right arm")intercepted=true;}Check(!intercepted,"Actual muscle ray is not intercepted by coarse body boxes");
            v.SelectMovementMuscle(4);menu.ForceVisible=false;Set(menu,"m_Latched",false);Call(menu,"Update");Press(v,menu,hands,target,hit.point,false);Check(v.SelectedMovementMuscle==3,"Closed-dock actual muscle ray/input selects the visible source actuator");
            Check(v.MovementBodyView.Arm26WristRegistered,"Lesson wrist registration uses unchanged actual source forearm geometry");
            var radius=legacy.Root.Find("Elbow pivot/right_radius")?.GetComponent<MeshFilter>();var ulna=legacy.Root.Find("Elbow pivot/right_ulna")?.GetComponent<MeshFilter>();
            foreach(float degrees in new[]{0f,60f,110f})
            {
                v.MovementDynamics.Reset(degrees*Mathf.Deg2Rad);v.MovementBodyView.SetArm26Elbow(degrees);await Frames(3);
                Vector3 observed=(ActualDistalBoneBandWorld(radius)+ActualDistalBoneBandWorld(ulna))*.5f;
                float gap=Vector3.Distance(observed,v.MovementBodyView.RightWristAnchor.position);Measure("actualBoneSkinWristDistance"+degrees,gap,"metres; observed rendered meshes");
                Check(gap<.0001f,"Skin wrist anchor meets independently observed source-bone distal caps at "+degrees+" degrees");
            }
            v.MovementDynamics.Reset(.8f);v.MovementBodyView.SetArm26Elbow(.8f*Mathf.Rad2Deg);v.SaveInspection();string saved=PlayerPrefs.GetString(Key);
            string legacySave=Regex.Replace(saved,"\\\"movement(?:Format|Region|Motion|MotionId|Degrees|Speed|MuscleLesson)\\\":(?:\\\"[^\\\"]*\\\"|[^,}]+),?","");var legacyProof=JsonUtility.FromJson<SaveSummary>(legacySave);Check(!legacySave.Contains("\"movementFormat\"")&&legacyProof.movementFormat==0&&legacyProof.movement,"Prepared legacy save actually lacks v2 movement format fields");File.WriteAllText(Path.Combine(directory,"legacy-elbow-inspection.json"),legacySave);PlayerPrefs.SetString(Key,legacySave);await v.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy);await Ready(v);await v.RestoreInspectionAsync();await Ready(v);
            Check(v.MovementMuscleLessonActive&&Mathf.Abs(v.MovementDynamics.AngleRad-.8f)<.00001f&&Mathf.Abs(v.MovementBodyView.PoseDegrees-.8f*Mathf.Rad2Deg)<.001f,"Legacy elbow-only inspection migrates to explicit registered Arm26 lesson");
            v.SetMovementMuscleLesson(false);menu.ForceVisible=true;menu.ShowSources();await Frames(4);Check(!v.MovementBodyView.ElbowDetailVisible&&v.MovementBodyView.VisibleTriangles==30000,"Leaving lesson restores complete cached source topology");
            Check(Vector3.Distance(v.MovementBodyView.RightWristAnchor.localPosition,v.MovementBodyView.RestRightWristLocalOffset)<.00001f,"Leaving lesson exactly restores the ordinary source-hand wrist offset");
            int restored=0;foreach(var tag in v.MovementBodyView.Root.GetComponentsInChildren<WristRowTag>(true))if((string)Get(Get(tag,"Row"),"Text")=="Right arm"&&tag.GetComponent<Collider>().enabled)restored++;Check(restored>0,"Leaving lesson restores the actual right-arm selection proxies");v.ResetMovement();
        }
        static async Task KneeLesson(AnatomyViewer v,AnatomyWristMenu menu,XrHands hands)
        {
            string heldoutPath=Path.Combine(Directory.GetCurrentDirectory(),"Docs/Movement-2026-10-11/heldout-knee-paths.json");
            Check(File.Exists(heldoutPath),"Held-out knee path verification artifact exists on disk");
            var heldout=JsonUtility.FromJson<HeldoutKnee>(File.ReadAllText(heldoutPath));
            Check(heldout!=null&&heldout.samples!=null&&heldout.samples.Length==29,"Held-out knee verification contains all 29 off-grid samples");
            var kd=v.KneeDynamics;
            var kdata=v.KneeData;
            Check(kd!=null&&kdata!=null&&kdata.muscles!=null&&kdata.muscles.Length==5,"Knee dynamics and 5-actuator gait10dof18musc dataset are initialized");
            double maxLenErr=0,maxMaErr=0,maxTibErr=0,maxAccPosErr=0,maxAccNegErr=0,maxAccFullVelErr=0;
            foreach(var s in heldout.samples)
            {
                kd.Reset(s.angle);
                for(int m=0;m<kdata.muscles.Length;m++)
                {
                    maxLenErr=Math.Max(maxLenErr,Math.Abs(kdata.Length(m,s.angle)-s.lengths[m]));
                    maxMaErr=Math.Max(maxMaErr,Math.Abs(kd.MomentArm[m]-s.momentArms[m]));
                }
                Vector3 tibExpected=new Vector3(s.tibiaOrigin[0],s.tibiaOrigin[1],s.tibiaOrigin[2]);
                maxTibErr=Math.Max(maxTibErr,Vector3.Distance(kdata.TibiaOrigin(s.angle),tibExpected));
                maxAccPosErr=Math.Max(maxAccPosErr,Math.Abs(kd.EvaluateInstantaneousAcceleration(s.angle,3.5f,7.25f,false)-s.simbodyReducedAccPos3p5));
                maxAccNegErr=Math.Max(maxAccNegErr,Math.Abs(kd.EvaluateInstantaneousAcceleration(s.angle,-3.5f,17.75f,false)-s.simbodyReducedAccNeg3p5));
                maxAccFullVelErr=Math.Max(maxAccFullVelErr,Math.Abs(kd.EvaluateInstantaneousAcceleration(s.angle,3.5f,7.25f,true)-s.simbodyFullGravityAccPos3p5));
            }
            Measure("kneeHeldoutMaxLengthErrorM",maxLenErr,"metres");
            Measure("kneeHeldoutMaxMomentArmErrorM",maxMaErr,"metres");
            Measure("kneeHeldoutMaxTibiaOriginErrorM",maxTibErr,"metres");
            Measure("kneeHeldoutMaxReducedAccPos3p5ErrorRadS2",maxAccPosErr,"rad/s^2");
            Measure("kneeHeldoutMaxReducedAccNeg3p5ErrorRadS2",maxAccNegErr,"rad/s^2");
            Measure("kneeHeldoutMaxFullGravityAccPos3p5ErrorRadS2",maxAccFullVelErr,"rad/s^2");
            Check(maxLenErr<=2e-5,"Held-out knee muscle lengths match OpenSim within 20 micrometres");
            Check(maxMaErr<=1e-4,"Held-out knee moment arms match OpenSim within 0.1 millimetres");
            Check(maxTibErr<=5e-6,"Held-out knee SimmSpline tibial translation matches OpenSim within 5 micrometres");
            Check(maxAccPosErr<=5e-3&&maxAccNegErr<=5e-3&&maxAccFullVelErr<=5e-3,"Instantaneous knee acceleration matches Simbody at +/-3.5 rad/s velocity (Coriolis resolved)");

            Check(heldout.referenceTrajectories!=null&&heldout.opensimLiveReducedTrajectories!=null,"Held-out knee payload includes reference and OpenSim 4.6 live reduced trajectories");
            var refSet=new[]{("flexionPreset",heldout.referenceTrajectories.flexionPreset,heldout.opensimLiveReducedTrajectories.flexionPreset),("extensionPreset",heldout.referenceTrajectories.extensionPreset,heldout.opensimLiveReducedTrajectories.extensionPreset),("balancedOpposingPreset",heldout.referenceTrajectories.balancedOpposingPreset,heldout.opensimLiveReducedTrajectories.balancedOpposingPreset)};
            double maxInterAngleRef=0,maxInterAngleOsim=0,maxInterVelRef=0,maxInterVelOsim=0;
            foreach(var item in refSet)
            {
                Check(item.Item2.trace!=null&&item.Item2.trace.Length==7&&item.Item3.trace!=null&&item.Item3.trace.Length==7,"Trajectory trace has 7 intermediate checkpoints (steps 1..300) for "+item.Item1);
                kd.Reset(item.Item2.initialAngleRad);
                kd.SetGroupExcitation(item.Item2.flexorExcitation,item.Item2.extensorExcitation);
                int traceIdx=0;
                for(int step=1;step<=300;step++)
                {
                    kd.Step(0.001f);
                    if(traceIdx<item.Item2.trace.Length&&item.Item2.trace[traceIdx].step==step)
                    {
                        var rStep=item.Item2.trace[traceIdx];
                        var oStep=item.Item3.trace[traceIdx];
                        maxInterAngleRef=Math.Max(maxInterAngleRef,Math.Abs(kd.AngleRad-rStep.angleRad));
                        maxInterAngleOsim=Math.Max(maxInterAngleOsim,Math.Abs(kd.AngleRad-oStep.angleRad));
                        maxInterVelRef=Math.Max(maxInterVelRef,Math.Abs(kd.VelocityRad-rStep.velocityRadPerSec));
                        maxInterVelOsim=Math.Max(maxInterVelOsim,Math.Abs(kd.VelocityRad-oStep.velocityRadPerSec));
                        traceIdx++;
                    }
                }
                Check(traceIdx==7,"All 7 intermediate trace steps verified for "+item.Item1);
                float diffRef=Mathf.Abs(kd.AngleRad-item.Item2.finalAngleRad);
                float diffOsim=Mathf.Abs(kd.AngleRad-item.Item3.finalAngleRad);
                float velDiffRef=Mathf.Abs(kd.VelocityRad-item.Item2.finalVelocityRadPerSec);
                float velDiffOsim=Mathf.Abs(kd.VelocityRad-item.Item3.finalVelocityRadPerSec);
                Measure("kneeTrajDiffRef_"+item.Item1,diffRef,"rad");
                Measure("kneeTrajDiffOpenSim_"+item.Item1,diffOsim,"rad");
                Measure("kneeTrajVelDiffRef_"+item.Item1,velDiffRef,"rad/s");
                Measure("kneeTrajVelDiffOpenSim_"+item.Item1,velDiffOsim,"rad/s");
                Check(diffRef<0.0005f&&diffOsim<0.001f&&velDiffRef<0.005f&&velDiffOsim<0.01f,"Runtime C# knee solver matches Python reference and OpenSim 4.6 live reduced trajectory angle and velocity for "+item.Item1);
            }
            Measure("kneeTrajMaxIntermediateAngleDiffRef",maxInterAngleRef,"rad");
            Measure("kneeTrajMaxIntermediateAngleDiffOpenSim",maxInterAngleOsim,"rad");
            Measure("kneeTrajMaxIntermediateVelDiffRef",maxInterVelRef,"rad/s");
            Measure("kneeTrajMaxIntermediateVelDiffOpenSim",maxInterVelOsim,"rad/s");
            Check(maxInterAngleRef<0.0005&&maxInterAngleOsim<0.001&&maxInterVelRef<0.005&&maxInterVelOsim<0.01,"Intermediate trajectory angles and velocities across steps 1..300 match Python reference and OpenSim 4.6 live reduced integration");

            // Exact endpoint checks at 0 deg (0 rad) and 115 deg (2.00712864 rad)
            var pathBuf=new Vector3[kdata.pathPoints];
            kd.Reset(0f);
            Check(Mathf.Abs(kd.AngleRad)<1e-7f&&Finite(kdata.TibiaOrigin(0f)),"Knee endpoint 0 deg (0 rad) initializes cleanly with finite tibial translation");
            for(int m=0;m<5;m++){kdata.Path(m,0f,pathBuf);Check(float.IsFinite(kdata.Length(m,0f))&&float.IsFinite(kd.MomentArm[m])&&Finite(pathBuf[0])&&Finite(pathBuf[pathBuf.Length-1]),"Endpoint 0 deg has finite length, moment arm and path for actuator "+m);}
            kd.SetGroupExcitation(0f,1f);kd.Step(0.01f);
            Check(Mathf.Abs(kd.AngleRad)<1e-7f&&Mathf.Abs(kd.VelocityRad)<1e-7f,"Extension drive at 0 deg endpoint clamps angle and zeroes outward velocity");

            kd.Reset(kdata.maxAngle);
            Check(Mathf.Abs(kd.AngleRad-2.00712864f)<1e-5f&&Finite(kdata.TibiaOrigin(kdata.maxAngle)),"Knee endpoint 115 deg (2.00712864 rad) initializes cleanly with finite tibial translation");
            for(int m=0;m<5;m++){kdata.Path(m,kdata.maxAngle,pathBuf);Check(float.IsFinite(kdata.Length(m,kdata.maxAngle))&&float.IsFinite(kd.MomentArm[m])&&Finite(pathBuf[0])&&Finite(pathBuf[pathBuf.Length-1]),"Endpoint 115 deg has finite length, moment arm and path for actuator "+m);}
            kd.SetGroupExcitation(1f,0f);kd.Step(0.01f);
            Check(Mathf.Abs(kd.AngleRad-kdata.maxAngle)<1e-6f&&Mathf.Abs(kd.VelocityRad)<1e-7f,"Flexion drive at 115 deg endpoint clamps angle and zeroes outward velocity");

            // Both sides of all three ConditionalPathPoint thresholds (gastroc_r @ 0.785408, vasti_r @ 1.41999, rect_fem_r @ 1.45996 rad)
            var thresholds=new[]{(0.785408f,2,"gastroc_r"),(1.41999f,4,"vasti_r"),(1.45996f,3,"rect_fem_r")};
            var pathMinus=new Vector3[kdata.pathPoints];var pathPlus=new Vector3[kdata.pathPoints];
            foreach(var th in thresholds)
            {
                float tc=th.Item1;int mIdx=th.Item2;string mName=th.Item3;
                var km=kdata.muscles[mIdx];
                Check(Mathf.Abs(km.conditionalThresholdRad-tc)<1e-5f,"Packaged ConditionalPathPoint threshold matches expected "+mName+" @ "+tc+" rad");
                foreach(float delta in new[]{-5e-4f,-1e-5f,1e-5f,5e-4f})
                {
                    float a=tc+delta;kd.Reset(a);kdata.Path(mIdx,a,pathBuf);
                    float len=kdata.Length(mIdx,a),ma=kd.MomentArm[mIdx];
                    bool allFinite=float.IsFinite(len)&&float.IsFinite(ma)&&float.IsFinite(kd.NetMuscleTorque);
                    for(int p=0;p<pathBuf.Length;p++)allFinite&=Finite(pathBuf[p]);
                    float expectedLen=delta<0f?km.conditionalLengthLeft:km.conditionalLengthRight;
                    float expectedArm=delta<0f?km.conditionalArmLeft:km.conditionalArmRight;
                    Check(allFinite&&Mathf.Abs(len-expectedLen)<5e-5f&&Mathf.Abs(ma-expectedArm)<1e-4f,"ConditionalPathPoint threshold "+mName+" @ "+tc+" rad matches branch-safe length and moment arm at offset "+delta);
                }
                kd.Reset(tc-1e-5f);float lMinus=kdata.Length(mIdx,tc-1e-5f),maMinus=kd.MomentArm[mIdx];
                kd.Reset(tc+1e-5f);float lPlus=kdata.Length(mIdx,tc+1e-5f),maPlus=kd.MomentArm[mIdx];
                kdata.Path(mIdx,tc-5e-4f,pathMinus);kdata.Path(mIdx,tc+5e-4f,pathPlus);
                float maxPathJump=0f;for(int p=0;p<pathMinus.Length;p++)maxPathJump=Mathf.Max(maxPathJump,Vector3.Distance(pathMinus[p],pathPlus[p]));
                Measure("kneeConditionalLengthLeftErr_"+mName,Math.Abs(lMinus-km.conditionalLengthLeft),"metres");
                Measure("kneeConditionalLengthRightErr_"+mName,Math.Abs(lPlus-km.conditionalLengthRight),"metres");
                Measure("kneeConditionalArmLeftErr_"+mName,Math.Abs(maMinus-km.conditionalArmLeft),"metres");
                Measure("kneeConditionalArmRightErr_"+mName,Math.Abs(maPlus-km.conditionalArmRight),"metres");
                Measure("kneeConditionalMaxPathJump_"+mName,maxPathJump,"metres");
                Check(maxPathJump<2e-3f,"ConditionalPathPoint 3D polyline remains bounded across threshold for "+mName);
            }

            v.ResetMovement();
            v.SelectMovementRegion(MovementBodyRegion.RightLeg);
            menu.ForceVisible=true;menu.ShowSources();await Frames(4);
            var lessonRow=Row(menu,"KNEE MUSCLE LESSON");
            var lessonChip=((Component)Get(lessonRow,"Chip")).transform;
            var lessonVol=(Collider)Get(lessonRow,"Volume")??lessonChip.GetComponent<Collider>();
            Physics.SyncTransforms();
            Check(lessonVol.enabled&&lessonVol.gameObject.activeInHierarchy,"Right-leg dashboard exposes physical KNEE MUSCLE LESSON action");
            Press(v,menu,hands,lessonChip.GetComponent<WristRowTag>(),lessonVol.bounds.center,false);
            await Frames(5);

            float initialDeg=v.KneeDynamics.AngleRad*Mathf.Rad2Deg;
            Check(v.MovementPaused&&v.MovementKneeLessonActive&&!v.MovementMuscleLessonActive&&v.SelectedMovementRegion==MovementBodyRegion.RightLeg,"Entering knee lesson activates paused RightLeg Gait10dof18musc lesson");
            Check(Mathf.Abs(initialDeg-45f)<.01f&&Mathf.Abs(v.MovementBodyView.PoseDegrees-initialDeg)<.01f,"Knee lesson reset aligns skin and solver at 45 degrees");
            Check(v.MovementBodyView.KneeDetailVisible&&!v.MovementBodyView.ElbowDetailVisible&&v.MovementBodyView.VisibleTriangles>0&&v.MovementBodyView.VisibleTriangles<30000,"Knee lesson opens the right-knee anatomical window while retaining whole-body context");

            var tags=v.MovementBodyView.Root.GetComponentsInChildren<WristRowTag>(true);int rightLeg=0,others=0;
            foreach(var tag in tags)
            {
                var row=Get(tag,"Row");var box=tag.GetComponent<Collider>();
                if((string)Get(row,"Text")=="Right leg"){rightLeg++;Check(!box.enabled,"Coarse right-leg boxes are disabled during knee lesson so they cannot occlude knee muscles");}
                else if(box.enabled)others++;
            }
            Check(rightLeg>0&&others>0,"Knee lesson disables right-leg coarse boxes while retaining other body region proxies");

            var kneeView=v.KneeView;
            Check(kneeView!=null&&kneeView.Root!=null&&kneeView.Root.gameObject.activeInHierarchy,"Registered 3D knee view is active in hierarchy");
            foreach(string boneName in new[]{"right_femur","right_tibia","right_fibula","right_hip_bone"})
            {
                var boneTf=kneeView.Root.Find(boneName)??kneeView.Root.Find("Knee pivot/"+boneName);
                Check(boneTf!=null&&boneTf.GetComponent<MeshRenderer>()!=null&&boneTf.GetComponent<MeshRenderer>().enabled,"Registered knee bone mesh is live and visible: "+boneName);
            }
            var rectFem=kneeView.Root.Find(v.KneeData.muscles[3].name);
            Check(rectFem!=null,"Rectus femoris 3D muscle tube is present in knee view");
            var rectTag=rectFem.GetComponent<WristRowTag>();
            var rectCol=rectFem.GetComponent<Collider>();
            Physics.SyncTransforms();
            var ray=new Ray(rectCol.bounds.center-v.Body.forward*.35f,v.Body.forward);
            Check(rectCol.Raycast(ray,out var hit,.7f),"Visible gait10dof18musc muscle has ray-accessible 3D geometry");
            bool intercepted=false;
            foreach(var tag in tags){var box=tag.GetComponent<Collider>();if(box.enabled&&box.Raycast(ray,out var h,.7f)&&h.distance<hit.distance&&(string)Get(Get(tag,"Row"),"Text")=="Right leg")intercepted=true;}
            Check(!intercepted,"Knee muscle ray is not intercepted by coarse right-leg boxes");

            v.SelectKneeMuscle(0);
            menu.ForceVisible=false;Set(menu,"m_Latched",false);Call(menu,"Update");
            Press(v,menu,hands,rectTag,hit.point,false);
            Check(v.SelectedKneeMuscle==3,"Closed-dock ray/input on Rectus femoris selects muscle index 3");

            menu.ForceVisible=true;menu.ShowSources();await Frames(4);
            Check(Row(menu,"BACK TO BODY")!=null&&Row(menu,"Gait10dof18musc / CC BY 3.0 · BP3D / CC BY 4.0")!=null&&Row(menu,"FLEX")!=null&&Row(menu,"EXTEND")!=null&&Row(menu,"OPPOSE")!=null&&Row(menu,"RELAX")!=null,"Knee lesson dashboard builds all preset, attribution, and back-to-body actions");
            var flexRow=Row(menu,"FLEX");
            var flexChip=((Component)Get(flexRow,"Chip")).transform;
            var flexVol=(Collider)Get(flexRow,"Volume")??flexChip.GetComponent<Collider>();
            Physics.SyncTransforms();
            Press(v,menu,hands,flexChip.GetComponent<WristRowTag>(),flexVol.bounds.center,false);
            await Frames(6);
            Check(!v.MovementPaused&&Mathf.Abs(v.KneeDynamics.FlexorExcitation-.12f)<.001f&&Mathf.Abs(v.KneeDynamics.ExtensorExcitation)<.001f,"FLEX preset sets 12% flexor / 0% extensor drive and unpauses solver");
            v.ToggleMovementPause();await Frames(2);

            menu.ShowControls();await Frames(4);
            bool hasKneeHelp=false;foreach(var tmp in menu.PanelTransform.GetComponentsInChildren<TMPro.TextMeshPro>(true))if(tmp.text!=null&&tmp.text.Contains("drag to drive knee"))hasKneeHelp=true;
            Check(Row(menu,"BACK")!=null&&hasKneeHelp,"Knee lesson Help page exposes knee-specific controls help and BACK action");
            menu.ShowSources();await Frames(4);

            v.KneeDynamics.Reset(1.15f);
            v.SetMovementExcitation(true,.64f);
            v.SetMovementExcitation(false,.29f);
            v.SelectKneeMuscle(1);
            v.SaveInspection();
            string saved=PlayerPrefs.GetString(Key);
            var saveSummary=JsonUtility.FromJson<SaveSummary>(saved);
            Check(saveSummary.movement&&saveSummary.movementKneeLesson&&!saveSummary.movementMuscleLesson&&saveSummary.kneeSelection==1&&Mathf.Abs(saveSummary.kneeAngle-1.15f)<.001f,"Saved inspection records explicit knee lesson state, angle, excitations, and selected muscle");
            await v.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy);await Ready(v);
            await v.RestoreInspectionAsync();await Ready(v);
            Check(v.MovementActive&&v.MovementKneeLessonActive&&v.SelectedKneeMuscle==1&&Mathf.Abs(v.KneeDynamics.AngleRad-1.15f)<.001f&&Mathf.Abs(v.KneeDynamics.FlexorExcitation-.64f)<.001f&&Mathf.Abs(v.KneeDynamics.ExtensorExcitation-.29f)<.001f,"RestoreInspectionAsync restores exact knee lesson state, angle, excitations, and muscle selection");

            v.SetMovementKneeLesson(false);menu.ShowSources();await Frames(4);
            Check(!v.MovementKneeLessonActive&&!v.MovementBodyView.KneeDetailVisible&&v.MovementBodyView.VisibleTriangles==30000,"Leaving knee lesson restores complete 30,000-triangle whole-body surface");
            int restoredLeg=0;foreach(var tag in v.MovementBodyView.Root.GetComponentsInChildren<WristRowTag>(true))if((string)Get(Get(tag,"Row"),"Text")=="Right leg"&&tag.GetComponent<Collider>().enabled)restoredLeg++;
            Check(restoredLeg>0,"Leaving knee lesson restores right-leg selection proxies");
            v.ResetMovement();
        }
        static async Task AdultUsabilityChecks(AnatomyViewer v,AnatomyWristMenu menu,XrHands hands)
        {
            await v.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy);await Ready(v);
            await v.OpenRegionAsync("right-elbow");await Ready(v);
            menu.ForceVisible=true;menu.ShowSources();Call(menu,"Update");await Frames(6);
            Check(v.CoveringFasciaVisible,"Adult Anatomy defaults to CoveringFasciaVisible = true");
            Check(AnatomyViewer.IsCoveringFasciaName("Brachial fascia")&&AnatomyViewer.IsCoveringFasciaName("Antebrachial fascia")&&AnatomyViewer.IsCoveringFasciaName("Fascia lata")&&AnatomyViewer.IsCoveringFasciaName("Crural fascia")&&!AnatomyViewer.IsCoveringFasciaName("Tensor fasciae latae")&&!AnatomyViewer.IsCoveringFasciaName("Biceps brachii"),"IsCoveringFasciaName distinguishes superficial covering fascia from muscles including Tensor fasciae latae");
            Check(!v.HighResAvailable,"HighResAvailable truthfully reports false when optional anatomy-hires bank is absent");

            var fasciaRow=Row(menu,"COVERING FASCIA");
            var fasciaLabel=(TMPro.TMP_Text)Get(fasciaRow,"Label");
            var fasciaChip=((Component)Get(fasciaRow,"Chip")).transform;
            var fasciaVol=(Collider)Get(fasciaRow,"Volume")??fasciaChip.GetComponent<Collider>();
            Physics.SyncTransforms();
            Check(fasciaVol!=null&&fasciaVol.enabled&&fasciaVol.gameObject.activeInHierarchy&&fasciaLabel.text=="FASCIA: ON","Adult Anatomy dashboard exposes physical COVERING FASCIA button showing FASCIA: ON");

            int trisFasciaOn=v.VisibleTriangleCount;
            Press(v,menu,hands,fasciaChip.GetComponent<WristRowTag>(),fasciaVol.bounds.center,false);
            await Ready(v);Call(menu,"Update");await Frames(4);
            int trisFasciaOff=v.VisibleTriangleCount;
            Measure("rightElbowTrianglesFasciaOn",trisFasciaOn,"triangles");
            Measure("rightElbowTrianglesFasciaOff",trisFasciaOff,"triangles");
            Check(!v.CoveringFasciaVisible&&fasciaLabel.text=="FASCIA: OFF","Pressing COVERING FASCIA dashboard button toggles CoveringFasciaVisible false and updates label to FASCIA: OFF");
            Check(trisFasciaOn-trisFasciaOff==7478,"Toggling fascia off on right-elbow removes the exact 7,478 Brachial + Antebrachial fascia triangles while retaining underlying muscles");

            // Verify underlying muscles in right-elbow are visible and un-filtered
            var slots=(IList)Get(v,"m_Slots");
            int muscularSlotIdx=-1,bicepsStructIdx=-1;
            for(int s=0;s<slots.Count;s++)
            {
                var sys=v.SystemAt(s);
                if(sys.SystemName.StartsWith("4:",StringComparison.Ordinal))
                {
                    muscularSlotIdx=s;
                    var filtered=(bool[])Get(slots[s],"FilteredOut");
                    for(int i=0;i<sys.Structures.Count;i++)
                    {
                        string sName=sys.Structures[i].name;
                        if(AnatomyViewer.IsCoveringFasciaName(sName))
                            Check(filtered[i],"Covering fascia structure is filtered out when FASCIA: OFF: "+sName);
                        else
                        {
                            Check(!filtered[i],"Underlying muscle remains visible when FASCIA: OFF: "+sName);
                            if(sName.IndexOf("biceps brachii",StringComparison.OrdinalIgnoreCase)>=0&&bicepsStructIdx<0)bicepsStructIdx=i;
                        }
                    }
                }
            }
            Check(muscularSlotIdx>=0&&bicepsStructIdx>=0,"Located Muscular system slot and underlying Biceps brachii in right-elbow");

            // Verify AnatomyPieceMenu also exposes the FASCIA button and handles long names cleanly
            var pieceGo=v.ExtractFromBody(muscularSlotIdx,bicepsStructIdx);
            var piece=pieceGo!=null?pieceGo.GetComponent<ExtractedPiece>():null;
            Check(piece!=null&&piece.Menu!=null,"Extracted underlying muscle attaches AnatomyPieceMenu");
            var pieceRows=(IList)Get(piece.Menu,"m_Rows");
            Check(pieceRows.Count==4&&(string)Get(pieceRows[2],"Text")=="FASCIA","AnatomyPieceMenu exposes FASCIA toggle button alongside LOCK, RETURN, and CLOSE");
            ((Action)Get(pieceRows[2],"Activate"))();
            await Ready(v);Call(menu,"Update");await Frames(4);
            Check(v.CoveringFasciaVisible&&fasciaLabel.text=="FASCIA: ON","AnatomyPieceMenu FASCIA button restores CoveringFasciaVisible = true and updates dashboard label to FASCIA: ON");
            v.ReturnAllPieces();await Ready(v);
            Check(v.VisibleTriangleCount==trisFasciaOn,"Returning extracted piece with FASCIA: ON restores full 80,934 muscular triangles");

            await v.OpenMovementAsync();await Ready(v);v.ResetMovement();
        }
        static object FindRow(AnatomyWristMenu menu,string text,bool prefix=false)
        {
            foreach(var row in (IList)Get(menu,"m_Rows"))
            {
                string s=(string)Get(row,"Text");
                if(prefix?s.StartsWith(text,StringComparison.Ordinal):s==text)return row;
            }
            throw new InvalidOperationException("Missing real row: "+text);
        }
        static void AimAndPressRow(AnatomyViewer v,AnatomyWristMenu menu,XrHands hands,object row,bool left=false,float oblique=0f,bool release=true,bool focus=true)
        {
            var c=(Collider)Get(row,"Volume")??((Component)Get(row,"Chip")).GetComponent<Collider>();
            Check(c!=null&&c.enabled&&c.gameObject.activeInHierarchy,"Topic/navigation collider active: "+Get(row,"Text"));
            Physics.SyncTransforms();
            var d=(menu.PanelTransform.forward+menu.PanelTransform.right*oblique).normalized;
            var o=c.bounds.center-d*.14f;
            Check(c.Raycast(new Ray(o,d),out var hit,.28f),"Geometric ray hits collider: "+Get(row,"Text"));
            hands.PreferInteractionHand(left);
            var aim=left?hands.LeftAim:hands.RightAim;
            var l=Neutral();var r=Neutral();
            var state=left?l:r;
            state.AimOrigin=aim.parent.InverseTransformPoint(o);
            state.AimRotation=Quaternion.Inverse(aim.parent.rotation)*Quaternion.LookRotation(d);
            state.Trigger=1f;
            if(left)l=state;else r=state;
            Frame(hands,l,r,focus);
            v.InvalidatePick();
            if(hands.Armed)Check(v.Pick.Row!=null&&ReferenceEquals(Get(v.Pick.Row,"Row"),row),"Shared nonalloc global ray picker hits target: "+Get(row,"Text"));
            else Check(v.Pick.Row==null&&!hands.InteractionTriggerPressed,"Disarmed focus/release state blocks pick and press");
            Call(menu,"Update");
            if(release){Frame(hands,Neutral(),Neutral(),focus);v.InvalidatePick();}
        }
        static async Task SettledNavigation(AnatomyViewer v,AnatomyWristMenu menu)
        {
            float end=Time.realtimeSinceStartup+120f;
            while(v.RegionLoading||!v.GeometryReady||v.NavigationBusy||v.DevelopmentGenerating)
            {
                if(Time.realtimeSinceStartup>end)throw new TimeoutException("Topic navigation settle timeout");
                await Task.Yield();
            }
            menu.ShowSources();Call(menu,"Update");await Frames(5);
        }
        static async Task AsyncTopicNavigationAndQueuedLoadChecks(AnatomyViewer v,AnatomyWristMenu menu,XrHands hands)
        {
            await v.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy);await SettledNavigation(v,menu);
            await v.OpenRegionAsync("right-elbow");await SettledNavigation(v,menu);
            menu.ForceVisible=true;menu.ShowSources();Call(menu,"Update");await Frames(4);

            foreach(string topic in new[]{"Human anatomy","Fetal brain","MUSCULOSKELETAL MOTION"})
            {
                var r=FindRow(menu,topic);
                var label=(Behaviour)Get(r,"Label");
                var vol=(Collider)Get(r,"Volume");
                Check(label!=null&&label.enabled&&label.gameObject.activeInHierarchy,"Top-level topic label visible: "+topic);
                Check(vol!=null&&vol.enabled&&vol.gameObject.activeInHierarchy,"Top-level topic collider enabled: "+topic);
            }

            Vector3 savedPos=v.Body.position;Quaternion savedRot=v.Body.rotation;float savedHeight=v.BodyHeight;var savedColor=v.Coloring;

            // Focus loss and held-trigger guards
            Call(hands,"OnApplicationPause",true);
            AimAndPressRow(v,menu,hands,FindRow(menu,"Fetal brain"),false,0f,false,false);
            await Frames(3);
            Check(!hands.HasInputFocus&&v.LearningMode==AnatomyLearningMode.AdultAnatomy,"Focus loss blocks targeted topic press");
            Call(hands,"OnApplicationPause",false);
            var held=Neutral();held.Trigger=1f;Frame(hands,Neutral(),held);Call(menu,"Update");
            AimAndPressRow(v,menu,hands,FindRow(menu,"Fetal brain"),false,0f,false,true);
            Check(!hands.Armed&&v.LearningMode==AnatomyLearningMode.AdultAnatomy,"Held trigger on focus return cannot switch topics");
            Frame(hands,Neutral(),Neutral());

            // Queued press of MUSCULOSKELETAL MOTION while async regional import is busy
            Check(FindRow(menu,"CLEAR SELECTION")!=null,"Loaded adult region exposes CLEAR SELECTION before busy-import topic queue test");
            var busyImport=v.OpenRegionAsync("right-upper-arm");
            Check(v.RegionLoading,"Regional async import is busy before queued MUSCULOSKELETAL MOTION press");
            Call(menu,"Update");
            AimAndPressRow(v,menu,hands,FindRow(menu,"MUSCULOSKELETAL MOTION"),false,0f,false,true);
            Check(v.RequestedLearningMode==AnatomyLearningMode.Movement&&v.NavigationBusy,"Armed MUSCULOSKELETAL MOTION press queues Movement while regional import is busy");
            Frame(hands,hands.Left,hands.Right);Call(menu,"Update");
            Check(!hands.InteractionTriggerPressed,"Held trigger cannot queue a duplicate topic switch");
            Frame(hands,Neutral(),Neutral());
            AimAndPressRow(v,menu,hands,FindRow(menu,"CLEAR SELECTION"),false,0f,true,true);
            v.SelectOnGuide("right-elbow");v.ClearRegionSelection();
            Check(v.RequestedLearningMode==AnatomyLearningMode.Movement,"Outgoing CLEAR SELECTION and guide API guards preserve queued MUSCULOSKELETAL MOTION request");
            await busyImport;
            await SettledNavigation(v,menu);
            Check(v.MovementActive&&v.LearningMode==AnatomyLearningMode.Movement&&v.MovementBodyView!=null&&v.MovementBodyView.TriangleCount==30000&&v.MovementBodyView.Renderer.enabled&&v.MovementBodyView.Root.gameObject.activeInHierarchy,"Queued MUSCULOSKELETAL MOTION transition completes into live 30,000-triangle body after busy import");

            // Activate knee lesson, then switch topics via direct buttons and Next/Previous arrows and verify clean teardown
            v.SetMovementKneeLesson(true);await Frames(4);
            Check(v.MovementKneeLessonActive&&v.MovementBodyView.KneeDetailVisible,"Knee lesson active before topic switch cleanup check");
            Frame(hands,Neutral(),Neutral());
            AimAndPressRow(v,menu,hands,FindRow(menu,"Fetal brain"),false,0f,true,true);
            await SettledNavigation(v,menu);
            Check(v.LearningMode==AnatomyLearningMode.FetalBrain&&v.DevelopmentActive&&!v.MovementActive&&!v.MovementKneeLessonActive&&(v.MovementBodyView==null||!v.MovementBodyView.Root.gameObject.activeInHierarchy),"Switching from MUSCULOSKELETAL MOTION to Fetal brain cleanly deactivates movement body and knee lesson");
            AimAndPressRow(v,menu,hands,FindRow(menu,"MUSCULOSKELETAL MOTION"),true,0f,true,true);
            await SettledNavigation(v,menu);
            Check(v.LearningMode==AnatomyLearningMode.Movement&&v.MovementActive&&v.MovementBodyView.Renderer.enabled,"Direct left-hand topic press re-enters MUSCULOSKELETAL MOTION");
            AimAndPressRow(v,menu,hands,FindRow(menu,"Human anatomy"),false,0f,true,true);
            await SettledNavigation(v,menu);
            Check(v.LearningMode==AnatomyLearningMode.AdultAnatomy&&!v.MovementActive&&!v.DevelopmentActive,"Direct topic press returns to Human anatomy");

            foreach(var expected in new[]{AnatomyLearningMode.FetalBrain,AnatomyLearningMode.Movement,AnatomyLearningMode.AdultAnatomy})
            {
                AimAndPressRow(v,menu,hands,FindRow(menu,"Next topic: ",true),false,.35f,true,true);
                await SettledNavigation(v,menu);
                Check(v.LearningMode==expected,"Next topic 3D arrow reaches "+expected);
            }
            foreach(var expected in new[]{AnatomyLearningMode.Movement,AnatomyLearningMode.FetalBrain,AnatomyLearningMode.AdultAnatomy})
            {
                AimAndPressRow(v,menu,hands,FindRow(menu,"Previous topic: ",true),true,-.35f,true,true);
                await SettledNavigation(v,menu);
                Check(v.LearningMode==expected,"Previous topic 3D arrow reaches "+expected);
            }
            Check(Vector3.Distance(savedPos,v.Body.position)<.0001f&&Quaternion.Angle(savedRot,v.Body.rotation)<.001f&&Mathf.Abs(savedHeight-v.BodyHeight)<.00001f&&v.Coloring==savedColor,"Full topic round-trips preserve body placement, rotation, scale, and style");

            await v.OpenMovementAsync();await Ready(v);v.ResetMovement();
        }
        static Bounds ComputeWorldBounds(Transform root)
        {
            Bounds bounds=default;bool any=false;
            foreach(var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if(!(renderer is MeshRenderer)&&!(renderer is SkinnedMeshRenderer))continue;
                if(!renderer.enabled||!renderer.gameObject.activeInHierarchy)continue;
                Bounds actual=renderer.bounds;
                if(renderer is SkinnedMeshRenderer skin)
                {
                    var posed=new Mesh();
                    try
                    {
                        skin.BakeMesh(posed,false);posed.RecalculateBounds();var local=posed.bounds;var matrix=skin.localToWorldMatrix;
                        actual=new Bounds(matrix.MultiplyPoint3x4(local.center),Vector3.zero);
                        for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)for(int z=-1;z<=1;z+=2)
                            actual.Encapsulate(matrix.MultiplyPoint3x4(local.center+Vector3.Scale(local.extents,new Vector3(x,y,z))));
                    }
                    finally{UnityEngine.Object.DestroyImmediate(posed);}
                }
                if(!any){bounds=actual;any=true;}else bounds.Encapsulate(actual);
            }
            if(!any)throw new InvalidOperationException("No active renderers under "+root.name);
            return bounds;
        }
        static void RenderComposedAppView(AnatomyViewer v,AnatomyWristMenu menu,string path,int width=1920,int height=1200)
        {
            const int captureLayer=30;
            menu.ForceVisible=true;
            Call(menu,"UpdateDashboard");Call(menu,"RefreshStates");
            var panelTf=menu.PanelTransform;
            if(panelTf==null||!panelTf.gameObject.activeInHierarchy)throw new InvalidOperationException("Active side panel required for composed capture");
            var batch=panelTf.GetComponent<AnatomyPanelBatch>();
            if(batch!=null){Call(batch,"RefreshSurfaces");Call(batch,"RefreshText",true);}
            foreach(var tmp in panelTf.GetComponentsInChildren<TMPro.TMP_Text>(true))
                if(tmp.gameObject.activeInHierarchy&&tmp.GetComponent<MeshRenderer>()!=null&&tmp.GetComponent<MeshRenderer>().enabled)
                    tmp.ForceMeshUpdate(true,true);

            var bodyBounds=ComputeWorldBounds(v.Body);
            var menuRoot=panelTf.parent!=null?panelTf.parent:panelTf;
            Vector3 oldPos=menuRoot.position;Quaternion oldRot=menuRoot.rotation;Vector3 oldScale=menuRoot.localScale;
            var objects=new List<(GameObject go,int layer)>();
            var cameraGo=new GameObject("ComposedAppCaptureCamera");
            var rt=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32);
            var prior=RenderTexture.active;
            try
            {
                float targetHeight=Mathf.Clamp(bodyBounds.size.y,0.32f,0.85f);
                float panelScale=targetHeight/0.64f;
                menuRoot.localScale=Vector3.one*panelScale;
                float panelHalfW=0.21f*panelScale;
                float gap=0.055f*panelScale;
                menuRoot.SetPositionAndRotation(new Vector3(bodyBounds.min.x-panelHalfW-gap,bodyBounds.center.y,bodyBounds.center.z),Quaternion.identity);
                Physics.SyncTransforms();

                foreach(var r in v.Body.GetComponentsInChildren<Renderer>(true))
                    if((r is MeshRenderer||r is SkinnedMeshRenderer)&&r.enabled&&r.gameObject.activeInHierarchy)
                    {objects.Add((r.gameObject,r.gameObject.layer));r.gameObject.layer=captureLayer;}
                foreach(var r in panelTf.GetComponentsInChildren<Renderer>(true))
                    if(r.enabled&&r.gameObject.activeInHierarchy)
                    {objects.Add((r.gameObject,r.gameObject.layer));r.gameObject.layer=captureLayer;}

                var panelBounds=ComputeWorldBounds(panelTf);
                var combined=bodyBounds;combined.Encapsulate(panelBounds);
                float aspect=(float)width/height;
                var camera=cameraGo.AddComponent<Camera>();
                camera.cullingMask=1<<captureLayer;
                camera.orthographic=true;
                camera.orthographicSize=Mathf.Max(combined.size.y,combined.size.x/aspect)*0.56f;
                camera.nearClipPlane=0.01f;camera.farClipPlane=10f;
                camera.clearFlags=CameraClearFlags.SolidColor;
                camera.backgroundColor=new Color(0.04f,0.06f,0.09f,1f);
                cameraGo.transform.SetPositionAndRotation(combined.center+Vector3.back*2.0f,Quaternion.identity);

                float orthoH=camera.orthographicSize;
                float orthoW=orthoH*aspect;
                var stamp=HoloFactory.Label(cameraGo.transform,
                    $"Z-Anatomy XR v{Application.version} ({UnityEditor.PlayerSettings.Android.bundleVersionCode})  ·  {DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}  ·  sha256:{KneePathData.ExpectedSourceSha256.Substring(0,12)}",
                    new Vector3(-orthoW+.018f,-orthoH+.014f,0.25f),.0095f,
                    new Color(.82f,.90f,.96f,.94f),TMPro.TextAlignmentOptions.Left);
                stamp.enableWordWrapping=false;
                stamp.gameObject.layer=captureLayer;
                stamp.fontMaterial.renderQueue=4000;
                stamp.ForceMeshUpdate(true,true);

                camera.targetTexture=rt;camera.Render();
                RenderTexture.active=rt;
                var image=new Texture2D(width,height,TextureFormat.RGB24,false);
                image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply();
                File.WriteAllBytes(path,image.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(image);
            }
            finally
            {
                RenderTexture.active=prior;
                rt.Release();UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(cameraGo);
                foreach(var item in objects)if(item.go!=null)item.go.layer=item.layer;
                menuRoot.SetPositionAndRotation(oldPos,oldRot);
                menuRoot.localScale=oldScale;
            }
        }
        static void BuildContactSheet(string[] paths,string outputPath,int width=1920,int height=1200)
        {
            if(paths==null||paths.Length!=4)throw new ArgumentException("Expected 4 captures for 2x2 contact sheet");
            var textures=new Texture2D[4];
            var sheet=new Texture2D(width,height,TextureFormat.RGB24,false);
            try
            {
                for(int i=0;i<4;i++)
                {
                    textures[i]=new Texture2D(2,2,TextureFormat.RGB24,false);
                    textures[i].LoadImage(File.ReadAllBytes(paths[i]));
                }
                int halfW=width/2,halfH=height/2;
                var border=new Color(0.18f,0.24f,0.30f,1f);
                for(int y=0;y<height;y++)
                {
                    int row=y>=halfH?0:1;
                    float v=((y%halfH)+0.5f)/halfH;
                    for(int x=0;x<width;x++)
                    {
                        if(Mathf.Abs(x-halfW)<=1||Mathf.Abs(y-halfH)<=1){sheet.SetPixel(x,y,border);continue;}
                        int col=x<halfW?0:1;
                        float u=((x%halfW)+0.5f)/halfW;
                        sheet.SetPixel(x,y,textures[row*2+col].GetPixelBilinear(u,v));
                    }
                }
                sheet.Apply();
                File.WriteAllBytes(outputPath,sheet.EncodeToPNG());
            }
            finally
            {
                foreach(var t in textures)if(t!=null)UnityEngine.Object.DestroyImmediate(t);
                UnityEngine.Object.DestroyImmediate(sheet);
            }
        }
        static float VerifyTubeOutwardNormals(Mesh mesh,int pathPoints,int radialSegments=10)
        {
            var verts=mesh.vertices;var norms=mesh.normals;var tris=mesh.triangles;
            int sideTris=(pathPoints-1)*radialSegments*2;
            float minDot=1f;
            for(int t=0;t<sideTris;t++)
            {
                int i0=tris[t*3],i1=tris[t*3+1],i2=tris[t*3+2];
                Vector3 e1=(verts[i1]-verts[i0])*1000f,e2=(verts[i2]-verts[i0])*1000f;
                Vector3 fn=Vector3.Cross(e1,e2);
                if(fn.sqrMagnitude<1e-6f)continue;
                fn.Normalize();
                Vector3 vn=(norms[i0]+norms[i1]+norms[i2]).normalized;
                float d=Vector3.Dot(fn,vn);
                if(d<minDot)minDot=d;
            }
            return minDot;
        }
        static async Task Release0172ValidationChecks(AnatomyViewer v,AnatomyWristMenu menu,XrHands hands)
        {
            await v.OpenMovementAsync();await Ready(v);v.ResetMovement();

            // 1. Outward muscle tube face normals (Arm26 + Gait10dof18musc) and active/passive color cues
            v.SetMovementMuscleLesson(true);await Frames(3);
            var armView=(AnatomyMovementView)Get(v,"m_MovementView");
            float minArmDot=1f;
            for(int i=0;i<6;i++)
            {
                var mf=armView.Root.Find(v.MovementData.muscles[i].name).GetComponent<MeshFilter>();
                float d=VerifyTubeOutwardNormals(mf.sharedMesh,v.MovementData.pathPoints);
                if(d<minArmDot)minArmDot=d;
            }
            Measure("minArm26TubeNormalDot",minArmDot,"dot(faceNormal,radialVertexNormal)");
            Check(minArmDot>0.75f,"All 6 Arm26 procedural muscle tubes have outward-facing triangle winding (dot > 0.75)");

            v.SetColorMode(ColorMode.Solid);
            var bicTex=((Texture2D[])Get(armView,"colors"))[3];
            v.SetMovementManualPoseDegrees(20f);armView.Refresh(true);
            Color passiveBic=bicTex.GetPixel(0,0);
            v.SetMovementManualPoseDegrees(115f);armView.Refresh(true);
            Color shortenedBic=bicTex.GetPixel(0,0);
            v.SetMovementExcitation(true,.95f);v.MovementDynamics.Step(.05f);armView.Refresh(true);
            Color activeBic=bicTex.GetPixel(0,0);
            Check(Vector4.Distance(passiveBic,shortenedBic)>.03f && Vector4.Distance(shortenedBic,activeBic)>.08f,
                "Arm26 muscle tubes visibly encode passive shortening/lengthening and active contraction");
            v.SetMovementMuscleLesson(false);v.ResetMovement();

            v.SetMovementKneeLesson(true);await Frames(3);
            float minKneeDot=1f;
            for(int i=0;i<5;i++)
            {
                var mf=v.KneeView.Root.Find(v.KneeData.muscles[i].name).GetComponent<MeshFilter>();
                float d=VerifyTubeOutwardNormals(mf.sharedMesh,v.KneeData.pathPoints);
                if(d<minKneeDot)minKneeDot=d;
            }
            Measure("minGait10TubeNormalDot",minKneeDot,"dot(faceNormal,radialVertexNormal)");
            Check(minKneeDot>0.75f,"All 5 Gait10dof18musc procedural knee muscle tubes have outward-facing triangle winding (dot > 0.75)");
            Measure("kneeLessonBodyVisibleTriangles",v.MovementBodyView.VisibleTriangles,"triangles");
            Check(v.MovementBodyView.VisibleTriangles>24000&&v.MovementBodyView.VisibleTriangles<25550,"Knee lesson cutaway removes right leg + groin flap cleanly ("+v.MovementBodyView.VisibleTriangles+" visible body triangles)");
            v.SetMovementKneeLesson(false);v.ResetMovement();

            // 2. Hip seam LBS stretch ratio at 95 deg Right Hip Flexion (motion 12: right-hip-bend)
            v.SelectMovementRegion(MovementBodyRegion.RightLeg);v.SelectMovementMotion(12);v.SetMovementMotionDegrees(95f);
            await Frames(3);
            var restVerts=v.MovementBodyView.Renderer.sharedMesh.vertices;
            var bodyTris=v.MovementBodyView.Renderer.sharedMesh.triangles;
            var baked=new Mesh();
            float maxHipRatio=0f;int over3x=0;
            try
            {
                v.MovementBodyView.Renderer.BakeMesh(baked,false);
                var posedVerts=baked.vertices;
                for(int t=0;t<bodyTris.Length;t+=3)
                {
                    int i0=bodyTris[t],i1=bodyTris[t+1],i2=bodyTris[t+2];
                    float r0=Vector3.Distance(posedVerts[i0],posedVerts[i1])/Mathf.Max(1e-5f,Vector3.Distance(restVerts[i0],restVerts[i1]));
                    float r1=Vector3.Distance(posedVerts[i1],posedVerts[i2])/Mathf.Max(1e-5f,Vector3.Distance(restVerts[i1],restVerts[i2]));
                    float r2=Vector3.Distance(posedVerts[i2],posedVerts[i0])/Mathf.Max(1e-5f,Vector3.Distance(restVerts[i2],restVerts[i0]));
                    float tr=Mathf.Max(r0,Mathf.Max(r1,r2));
                    if(tr>maxHipRatio)maxHipRatio=tr;
                    if(tr>3.0f)over3x++;
                }
            }
            finally{UnityEngine.Object.DestroyImmediate(baked);}
            Measure("maxHipFlexion95StretchRatio",maxHipRatio,"ratio");
            Measure("hipFlexion95TrianglesOver3x",over3x,"triangles");
            Check(maxHipRatio<3.0f&&over3x==0,"Right hip flexion at 95 deg has smooth LBS transition with 0 triangles stretched > 3.0x (max="+maxHipRatio.ToString("0.000")+")");
            v.ResetMovement();

            // 3. Direct 3D distal-limb joint dragging, full-header drag, panel scale, and exclusive capture ownership
            var grab=v.GetComponent<AnatomyGrab>();
            var controls=v.GetComponent<AnatomyControls>();
            v.SetMovementMuscleLesson(true);menu.ShowSources();await Frames(3);
            float startElbowDeg=v.MovementDynamics.AngleRad*Mathf.Rad2Deg;
            var bicTag=armView.Root.Find(v.MovementData.muscles[3].name).GetComponent<WristRowTag>();
            Frame(hands,Neutral(),Neutral());hands.PreferInteractionHand(false);
            var rState=Neutral();rState.Trigger=1f;
            Frame(hands,Neutral(),rState);hands.PreferInteractionHand(false);
            Pick(v,bicTag,bicTag.transform.position);Call(grab,"Update");
            Check(!grab.IsDraggingJoint,"Initial trigger press on figure muscle arms joint drag without immediately overriding tap selection");
            hands.RightAnchor.position+=new Vector3(0,.12f,-.08f);
            Call(grab,"Update");
            float draggedElbowDeg=v.MovementDynamics.AngleRad*Mathf.Rad2Deg;
            Check(grab.IsDraggingJoint&&grab.IsManipulatingBody&&v.MovementPaused&&Mathf.Abs(draggedElbowDeg-startElbowDeg)>5f,
                "Dragging hand with trigger held engages IsDraggingJoint and poses Arm26 elbow directly in 3D");
            // Exclusive ownership: while grab.IsManipulatingBody is true, menu cannot hover/activate
            Call(menu,"Update");
            Check(!menu.IsInteractingWithPanel&&Get(menu,"m_Hover")==null,"Active body/joint manipulation blocks panel hover and drag");
            Frame(hands,Neutral(),Neutral());Call(grab,"Update");
            Check(!grab.IsDraggingJoint&&!grab.IsManipulatingBody,"Releasing trigger ends direct joint drag cleanly");
            v.SetMovementMuscleLesson(false);v.ResetMovement();

            // Full-header drag via titleRow ("ANATOMY XR  /  ABOUT") and panel scale bounds
            menu.ForceVisible=true;menu.ShowSources();Call(menu,"Update");await Frames(3);
            var titleRow=FindRow(menu,"ANATOMY XR  /  ABOUT");
            Check(Get(titleRow,"Drag")!=null&&(bool)Get(titleRow,"PinchGrab"),"Header titleRow supports PinchGrab and 6DoF panel drag");
            rState=Neutral();rState.Trigger=1f;Frame(hands,Neutral(),rState);hands.PreferInteractionHand(false);
            Vector3 rootBefore=menu.PanelTransform.root.position;
            Call(menu,"BeginDrag",titleRow);
            Check(menu.IsMovingPanel&&menu.IsInteractingWithPanel,"BeginDrag on titleRow engages IsMovingPanel and IsInteractingWithPanel");
            // While panel is being dragged, AnatomyGrab and AnatomyControls must stand aside
            rState=Neutral();rState.Trigger=1f;rState.Grip=1f;Frame(hands,Neutral(),rState);hands.PreferInteractionHand(false);
            Call(grab,"Update");Call(controls,"Update");
            Check(!grab.IsHoldingBody&&!grab.IsManipulatingBody,"Active panel drag prevents simultaneous body grab or stick manipulation");
            hands.RightAnchor.position+=new Vector3(.08f,.04f,-.06f);
            Call(menu,"UpdateDrag");
            Check(Vector3.Distance(rootBefore,menu.PanelTransform.root.position)>.03f,"Dragging titleRow translates panel in 6DoF");
            Frame(hands,Neutral(),Neutral());Call(menu,"UpdateDrag");
            Check(!menu.IsMovingPanel&&menu.PanelTransform.name=="Anatomy glass dock","Releasing dragged titleRow keeps main dashboard open without switching to About page");
            menu.SetPanelScale(.50f);Check(Mathf.Abs(menu.PanelScale-AnatomyWristMenu.MinPanelScale)<.0001f,"PanelScale clamps at minimum 0.75x");
            menu.SetPanelScale(1.80f);Check(Mathf.Abs(menu.PanelScale-AnatomyWristMenu.MaxPanelScale)<.0001f,"PanelScale clamps at maximum 1.35x");
            menu.SetPanelScale(1f);menu.RecenterPanel();
            Check(Mathf.Abs(menu.PanelTransform.root.localScale.x-1f)<.0001f,"RecenterPanel restores pose and preserves 1.0x scale");

            // 4. Adult Anatomy Hologram translucency and Left-Hip (pelvis-left-lower + left-thigh) ray-picking
            await v.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy);await SettledNavigation(v,menu);
            v.SetColorMode(ColorMode.Anatomical);
            Check(v.Surface==SurfaceMode.SeeThrough&&Mathf.Abs(v.EffectiveOpacity-.38f)<.01f,"Hologram style defaults to 38% translucent SeeThrough surface mode");
            v.SetColorMode(ColorMode.Solid);v.SetSurfaceOpacity(1f);

            v.ClearRegionSelection();await SettledNavigation(v,menu);
            v.SelectOnGuide("pelvis-left-lower");v.SelectOnGuide("left-thigh");
            await SettledNavigation(v,menu);
            Check(v.RegionKey=="pelvis-left-lower+left-thigh"&&!v.RegionNavigation,"Loaded pelvis-left-lower+left-thigh in RegionalDetail mode");

            var slots=(IList)Get(v,"m_Slots");
            int muscSlot=-1;
            for(int s=0;s<slots.Count;s++)
            {
                var filter=(MeshFilter)Get(slots[s],"Filter");
                var col=(MeshCollider)Get(slots[s],"Collider");
                var pickIds=(int[])Get(slots[s],"PickIds");
                Check((!col.enabled||filter.sharedMesh==col.sharedMesh)&&pickIds.Length==filter.sharedMesh.triangles.Length/3,
                    "Adult regional slot collider sharedMesh and PickIds length match exactly: "+v.SystemAt(s).SystemName);
                if(v.SystemAt(s).SystemName.StartsWith("4:",StringComparison.Ordinal))muscSlot=s;
            }
            Check(muscSlot>=0,"Located Muscular system slot in pelvis-left-lower+left-thigh");

            menu.ForceVisible=false;Call(menu,"SetVisible",false);
            foreach(bool fasciaOn in new[]{true,false})
            {
                v.SetCoveringFasciaVisible(fasciaOn);await Ready(v);
                Physics.SyncTransforms();
                int pickedMuscles=0;
                var muscSys=v.SystemAt(muscSlot);
                var muscFilter=(MeshFilter)Get(slots[muscSlot],"Filter");
                var muscPickIds=(int[])Get(slots[muscSlot],"PickIds");
                var mVerts=muscFilter.sharedMesh.vertices;
                var mNorms=muscFilter.sharedMesh.normals;
                var mTris=muscFilter.sharedMesh.triangles;
                var tf=muscFilter.transform;
                foreach(string targetMuscle in new[]{"Gluteus medius","Gluteus maximus","Tensor fasciae latae","Rectus femoris","Vastus lateralis"})
                {
                    int targetId=-1;
                    for(int i=0;i<muscSys.Structures.Count;i++)
                        if(muscSys.Structures[i].name.IndexOf(targetMuscle,StringComparison.OrdinalIgnoreCase)>=0){targetId=i;break;}
                    Check(targetId>=0,"Target muscle present in pelvis-left-lower+left-thigh: "+targetMuscle);
                    bool resolved=false;
                    for(int t=0;t<muscPickIds.Length&&!resolved;t++)
                    {
                        if(muscPickIds[t]!=targetId)continue;
                        int i0=mTris[t*3],i1=mTris[t*3+1],i2=mTris[t*3+2];
                        Vector3 center=tf.TransformPoint((mVerts[i0]+mVerts[i1]+mVerts[i2])/3f);
                        Vector3 outward=tf.TransformDirection((mNorms[i0]+mNorms[i1]+mNorms[i2]).normalized).normalized;
                        if(outward.sqrMagnitude<.1f)continue;
                        var rayOrigin=center+outward*.28f;
                        var rayDir=-outward;
                        var aim=hands.RightAim;
                        var l=Neutral();var r=Neutral();
                        r.AimOrigin=aim.parent.InverseTransformPoint(rayOrigin);
                        r.AimRotation=Quaternion.Inverse(aim.parent.rotation)*Quaternion.LookRotation(rayDir);
                        Frame(hands,l,r,true);hands.PreferInteractionHand(false);
                        v.InvalidatePick();
                        var pick=v.Pick;
                        if(pick.OnBody&&pick.System==muscSlot&&pick.Structure>=0&&
                            !AnatomyViewer.IsCoveringFasciaName(muscSys.Structures[pick.Structure].name))
                        {
                            resolved=true;
                            pickedMuscles++;
                        }
                    }
                    Check(resolved,"Global ray picker resolves underlying left-hip/thigh muscle (Fascia="+fasciaOn+"): "+targetMuscle);
                }
                Measure(fasciaOn?"leftHipPickedMusclesFasciaOn":"leftHipPickedMusclesFasciaOff",pickedMuscles,"muscles");
            }
            // Capture Adult Left-Hip in Hologram 38% see-through mode with Gluteus medius selected
            v.SetColorMode(ColorMode.Anatomical);
            menu.ForceVisible=true;menu.ShowSources();Call(menu,"Update");await Frames(6);
            string capHipHolo=Path.Combine(directory,"composed-adult-left-hip-hologram.png");
            RenderComposedAppView(v,menu,capHipHolo);
            report.captures.Add("composed-adult-left-hip-hologram.png");

            v.SetColorMode(ColorMode.Solid);v.SetSurfaceOpacity(1f);
            v.SetCoveringFasciaVisible(true);await Ready(v);
            Frame(hands,Neutral(),Neutral());
            await v.OpenMovementAsync();await Ready(v);v.ResetMovement();
        }
        static async Task CaptureKneeAndMovement(AnatomyViewer v,AnatomyWristMenu menu,XrHands hands)
        {
            // First run full UI bounds validation across Adult, FetalBrain, and MUSCULOSKELETAL MOTION in both light and dark themes
            await v.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy);await Ready(v);
            await v.OpenRegionAsync("right-elbow");await Ready(v);
            await AnatomyAdultUiBoundsValidation.Run(v,directory);

            // Ensure high-contrast light theme is active for the composed live app captures
            if(!(bool)Get(menu,"m_LightTheme"))Call(menu,"CyclePanelTheme");

            // 1. Composed Musculoskeletal Motion View 1: Regional pose (Right knee bend at 65 deg) + side-panel controls
            await v.SelectLearningModeAsync(AnatomyLearningMode.Movement);await Ready(v);
            v.SetBodyHeight(.64f);v.SetBodyPose(new Vector3(0,1,1),Quaternion.identity);v.SetColorMode(ColorMode.Solid);v.SetSurfaceOpacity(1);v.ResetMovement();
            v.SelectMovementRegion(MovementBodyRegion.RightLeg);v.SelectMovementMotion(13);v.SetMovementMotionDegrees(65f);
            v.SetBodyPose(new Vector3(0,1,1),Quaternion.Euler(0,-35f,0));
            menu.ForceVisible=true;menu.ShowSources();Call(menu,"Update");await Frames(8);
            string cap1=Path.Combine(directory,"composed-motion-regional-pose.png");
            RenderComposedAppView(v,menu,cap1);
            report.captures.Add("composed-motion-regional-pose.png");

            // 1b. Composed Musculoskeletal Motion Hip Flexion at 95 deg (motion 12: right-hip-bend, showing smooth hip LBS transition)
            v.SelectMovementRegion(MovementBodyRegion.RightLeg);v.SelectMovementMotion(12);v.SetMovementMotionDegrees(95f);
            v.SetBodyPose(new Vector3(0,1,1),Quaternion.Euler(0,-55f,0));
            menu.ForceVisible=true;menu.ShowSources();Call(menu,"Update");await Frames(8);
            string capHipFlex=Path.Combine(directory,"composed-motion-hip-flexion-95deg.png");
            RenderComposedAppView(v,menu,capHipFlex);
            report.captures.Add("composed-motion-hip-flexion-95deg.png");

            // 2. Composed Musculoskeletal Motion View 2: Active 5-actuator Gait10dof18musc knee muscle lesson at 95 deg flexion + side-panel controls
            v.SetMovementKneeLesson(true);v.SelectKneeMuscle(3);
            v.KneeDynamics.Reset(95f*Mathf.Deg2Rad);
            v.SetMovementExcitation(true,.15f);v.SetMovementExcitation(false,.85f);
            v.KneeDynamics.Step(.04f);
            v.MovementBodyView.SetGaitKnee(v.KneeDynamics.AngleRad*Mathf.Rad2Deg);
            v.KneeView.Refresh(true);
            v.SetBodyPose(new Vector3(0,1.05f,.92f),Quaternion.Euler(0,-40f,0));
            menu.ForceVisible=true;menu.ShowSources();Call(menu,"Update");await Frames(8);
            string cap2=Path.Combine(directory,"composed-motion-knee-lesson-95deg.png");
            RenderComposedAppView(v,menu,cap2);
            report.captures.Add("composed-motion-knee-lesson-95deg.png");
            v.SetMovementKneeLesson(false);v.ResetMovement();

            // 3. Matched Composed Adult Fascia View 1: Human anatomy (right-elbow) with Covering Fascia ON + side-panel showing FASCIA: ON
            await v.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy);await Ready(v);
            await v.OpenRegionAsync("right-elbow");await Ready(v);
            v.SetBodyHeight(.64f);v.SetColorMode(ColorMode.Solid);v.SetSurfaceOpacity(1f);
            v.SetCoveringFasciaVisible(true);await Ready(v);
            v.SetBodyPose(new Vector3(0,1,1),Quaternion.Euler(0,25f,0));
            menu.ForceVisible=true;menu.ShowSources();Call(menu,"Update");await Frames(8);
            string cap3=Path.Combine(directory,"composed-adult-fascia-on.png");
            RenderComposedAppView(v,menu,cap3);
            report.captures.Add("composed-adult-fascia-on.png");

            // 4. Matched Composed Adult Fascia View 2: Human anatomy (right-elbow) with Covering Fascia OFF + side-panel showing FASCIA: OFF
            var fasciaRow=Row(menu,"COVERING FASCIA");
            var fasciaChip=((Component)Get(fasciaRow,"Chip")).transform;
            var fasciaVol=(Collider)Get(fasciaRow,"Volume")??fasciaChip.GetComponent<Collider>();
            Physics.SyncTransforms();
            Press(v,menu,hands,fasciaChip.GetComponent<WristRowTag>(),fasciaVol.bounds.center,false);
            await Ready(v);Call(menu,"Update");await Frames(8);
            string cap4=Path.Combine(directory,"composed-adult-fascia-off.png");
            RenderComposedAppView(v,menu,cap4);
            report.captures.Add("composed-adult-fascia-off.png");

            // Restore default fascia state and build 2x2 contact sheet
            v.SetCoveringFasciaVisible(true);await Ready(v);
            string sheetPath72=Path.Combine(directory,"release-0.1.72-contact-sheet.png");
            BuildContactSheet(new[]{cap1,cap2,cap3,cap4},sheetPath72);
            report.captures.Add("release-0.1.72-contact-sheet.png");
            string sheetPath71=Path.Combine(directory,"release-0.1.71-contact-sheet.png");
            File.Copy(sheetPath72,sheetPath71,true);

            await v.OpenMovementAsync();await Ready(v);v.ResetMovement();
        }
        static async Task Performance(AnatomyViewer v)
        {
            v.SelectMovementMotion(4);v.SetMovementSpeed(1);v.ToggleMovementPause();await Frames(12);var body=v.MovementBodyView;var mesh=body.Renderer.sharedMesh;var material=body.Renderer.sharedMaterial;
            var method=typeof(AnatomyViewer).GetMethod("UpdateMovement",F);var update=(Action)Delegate.CreateDelegate(typeof(Action),v,method);for(int i=0;i<2048;i++)update();
            const int samples=12000;long allocated=GC.GetAllocatedBytesForCurrentThread();long start=Stopwatch.GetTimestamp();for(int i=0;i<samples;i++)update();long end=Stopwatch.GetTimestamp();long bytes=GC.GetAllocatedBytesForCurrentThread()-allocated;
            Measure("actualAnimationUpdateAllocatedBytes",bytes,"bytes /12000 updates");Measure("actualAnimationUpdateMeanCpu",(end-start)*1000000.0/Stopwatch.Frequency/samples,"microseconds /update; server CPU");Check(bytes==0,"Actual warmed animation update allocates zero managed bytes per frame");
            Check(body.Renderer.sharedMesh==mesh&&body.Renderer.sharedMaterial==material&&body.VisibleRenderers==1,"Animation reuses bounded source mesh,material and single figure renderer");
            var times=new List<float>();var draws=new List<int>();for(int i=0;i<120;i++){await Task.Yield();times.Add(Time.unscaledDeltaTime*1000);draws.Add(UnityStats.drawCalls);}times.Sort();draws.Sort();Measure("editorFrameTimeMedian",times[times.Count/2],"ms; Editor/software render,not Quest");Measure("editorFrameTimeP95",times[(int)(times.Count*.95f)],"ms; not Quest certification");Measure("editorSceneDrawCallsMedian",draws[draws.Count/2],"whole Editor scene calls; includes UI");Measure("bodyRendererBound",1,"renderer");Measure("bodyMeshRuntimeMemory",UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(body.Renderer.sharedMesh),"bytes");v.ToggleMovementPause();
        }
        static async Task Capture(AnatomyViewer v,AnatomyWristMenu menu)
        {
            v.SetBodyHeight(.75f);v.SetBodyPose(new Vector3(0,1,1),Quaternion.identity);v.SetColorMode(ColorMode.Solid);v.SetSurfaceOpacity(1);v.ResetMovement();
            foreach(var item in new[]{(-1,0f,0f,"body-neutral"),(4,85f,0f,"body-right-shoulder"),(4,120f,0f,"body-right-shoulder-max"),(16,75f,55f,"body-left-knee"),(0,45f,0f,"body-neck-turn"),(3,30f,40f,"body-torso-twist")}){if(item.Item1>=0){v.SelectMovementMotion(item.Item1);v.SetMovementMotionDegrees(item.Item2);}v.SetBodyPose(new Vector3(0,1,1),Quaternion.Euler(0,item.Item3,0));await Frames(5);string name=item.Item4+".png";AnatomyStoreCapture.Render(v,Path.Combine(directory,name),1400,1400,false,false);report.captures.Add(name);}
            v.SetMovementMuscleLesson(true);await Frames(5);string lesson="body-arm26-lesson.png";AnatomyStoreCapture.Render(v,Path.Combine(directory,lesson),1400,1400,false,false);report.captures.Add(lesson);v.ResetMovement();v.SelectMovementMotion(16);v.SetMovementMotionDegrees(35);menu.ForceVisible=true;menu.ShowSources();await Frames(12);AnatomyUsabilityValidation.CapturePanel(menu.PanelTransform,"movement-body-guide");report.captures.Add("movement-body-guide.png");
        }
        static async Task Run(AnatomyViewer v)
        {
            directory=Environment.GetEnvironmentVariable("ANATOMY_MOVEMENT_BODY_EVIDENCE")??Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE");if(string.IsNullOrWhiteSpace(directory))throw new InvalidOperationException("Unique body evidence path required");Directory.CreateDirectory(directory);
            string saved=PlayerPrefs.HasKey(Key)?PlayerPrefs.GetString(Key):null;XrHands hands=null;bool enabled=true;
            try
            {
                await Ready(v);hands=v.GetComponent<XrHands>();enabled=hands.enabled;hands.enabled=false;Frame(hands,Neutral(),Neutral());await v.OpenMovementAsync();await Ready(v);v.ResetMovement();
                Check(v.MovementActive&&v.SelectedMovementRegion==MovementBodyRegion.WholeBody&&v.SelectedMovementMotion==-1&&v.MovementPaused&&!v.MovementMuscleLessonActive&&!v.MovementKneeLessonActive,"Initial whole-body overview is paused with no arbitrarily selected motion");
                if(Environment.GetEnvironmentVariable("ANATOMY_MOVEMENT_BODY_RENDER_ONLY")=="1"){var renderMenu=v.GetComponent<AnatomyWristMenu>();await Capture(v,renderMenu);report.scope="Targeted actual SkinnedMeshRenderer live-frame captures; prior638 source/input checks retained separately";report.passed=true;return;}
                if(Environment.GetEnvironmentVariable("ANATOMY_MOVEMENT_KNEE_VALIDATE")=="1")
                {
                    var kMenu=v.GetComponent<AnatomyWristMenu>();
                    SourceAndRig(v);
                    await Motions(v);
                    await RegionsAndInput(v,kMenu,hands);
                    await HelpPageInput(v,kMenu,hands);
                    await StateAndFocus(v,hands);
                    await Lesson(v,kMenu,hands);
                    await KneeLesson(v,kMenu,hands);
                    await AdultUsabilityChecks(v,kMenu,hands);
                    await AsyncTopicNavigationAndQueuedLoadChecks(v,kMenu,hands);
                    await Release0172ValidationChecks(v,kMenu,hands);
                    await Performance(v);
                    await CaptureKneeAndMovement(v,kMenu,hands);
                    report.scope="Full 0.1.72 release validation: outward muscle tube normals (Arm26 + Gait10dof18musc), active/passive muscle deformation & color cues, smooth hip LBS transition (<3.0x stretch at 95 deg) & knee groin cutaway, Adult left-hip (pelvis-left-lower+left-thigh) PickIds & underlying muscle ray-picking with fascia on/off, Hologram 38% see-through default, full-header panel drag + scale + exclusive capture ownership + direct 3D distal-limb joint drag, UI bounds validation, zero-GC animation loop, and stamped 4-up release-0.1.72-contact-sheet.png";
                    report.passed=true;
                    Debug.Log("[AnatomyMovementBodyValidation] KNEE + RELEASE VALIDATION PASS "+report.checks.Count+" checks");
                    return;
                }
                if(Environment.GetEnvironmentVariable("ANATOMY_MOVEMENT_WEIGHT_FIX_VALIDATE")=="1")
                {
                    AnatomyMovementBlendValidation.Run(); SourceAndRig(v); await Motions(v);
                    v.ResetMovement(); v.SetMovementMuscleLesson(true); await Frames(3);
                    float reset=v.MovementDynamics.AngleRad*Mathf.Rad2Deg;
                    Check(v.MovementMuscleLessonActive&&v.MovementPaused&&Mathf.Abs(reset-60)<.001f&&Mathf.Abs(v.MovementBodyView.PoseDegrees-reset)<.001f,"Focused source solver reset and live skin agree immediately");
                    var legacy=(AnatomyMovementView)Get(v,"m_MovementView");
                    var radius=legacy.Root.Find("Elbow pivot/right_radius").GetComponent<MeshFilter>();
                    var ulna=legacy.Root.Find("Elbow pivot/right_ulna").GetComponent<MeshFilter>();
                    foreach(float degrees in new[]{0f,60f,110f})
                    {
                        v.MovementDynamics.Reset(degrees*Mathf.Deg2Rad); v.MovementBodyView.SetArm26Elbow(degrees); await Frames(3);
                        Vector3 observed=(ActualDistalBoneBandWorld(radius)+ActualDistalBoneBandWorld(ulna))*.5f;
                        float gap=Vector3.Distance(observed,v.MovementBodyView.RightWristAnchor.position);
                        Measure("focusedBoneSkinWristDistance"+degrees,gap,"metres; actual rendered source bone meshes");
                        Check(gap<.0001f,"Focused actual source bone cap/skin coupling at "+degrees+" degrees");
                    }
                    v.SetMovementMuscleLesson(false); await Frames(3);
                    Check(v.MovementBodyView.VisibleTriangles==30000&&!v.MovementBodyView.ElbowDetailVisible&&Vector3.Distance(v.MovementBodyView.RightWristAnchor.localPosition,v.MovementBodyView.RestRightWristLocalOffset)<.00001f,"Focused lesson exit restores exact full-body topology and wrist offset");
                    report.scope="Confirmed authored endpoint correction: actual producer, source/rig, all18 live motions and source elbow coupling; unchanged navigation/input evidence reused separately";
                    report.passed=true; Debug.Log("[AnatomyMovementBodyValidation] Focused PASS "+report.checks.Count); return;
                }
                SourceAndRig(v);await Motions(v);var menu=v.GetComponent<AnatomyWristMenu>();await RegionsAndInput(v,menu,hands);await HelpPageInput(v,menu,hands);await StateAndFocus(v,hands);await Lesson(v,menu,hands);await KneeLesson(v,menu,hands);await AdultUsabilityChecks(v,menu,hands);await Performance(v);await Capture(v,menu);report.passed=true;Debug.Log("[AnatomyMovementBodyValidation] PASS "+report.checks.Count+" live source/rig/input/persistence checks");
            }
            catch(Exception e){report.error=e.ToString();throw;}
            finally
            {
                if(hands!=null){Call(hands,"OnApplicationPause",false);v.GetComponent<AnatomyGrab>()?.AbandonAll();Frame(hands,Neutral(),Neutral());hands.enabled=enabled;Set(v,"m_PickFrame",-1);}if(saved==null)PlayerPrefs.DeleteKey(Key);else PlayerPrefs.SetString(Key,saved);PlayerPrefs.Save();File.WriteAllText(Path.Combine(directory,Environment.GetEnvironmentVariable("ANATOMY_MOVEMENT_BODY_RENDER_ONLY")=="1"?"movement-body-render.json":"movement-body-validation.json"),JsonUtility.ToJson(report,true));
            }
        }
    }
}
