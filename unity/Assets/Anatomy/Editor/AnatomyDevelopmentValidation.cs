using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace Anatomy.EditorTools
{
    public static class AnatomyDevelopmentValidation
    {
        static Task run;
        static int checks;
        static readonly List<string> samples=new List<string>();
        const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        static string Dir=>Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE");
        static T Field<T>(object target,string name)=>(T)target.GetType().GetField(name,Flags).GetValue(target);
        static void Check(bool value,string message){checks++;if(!value)throw new InvalidOperationException(message);}
        static async Task Frames(int count){for(int i=0;i<count;i++)await Task.Yield();}
        static async Task Ready(AnatomyViewer v)
        {
            float end=Time.realtimeSinceStartup+120;
            do {await Task.Yield();if(Time.realtimeSinceStartup>end)throw new TimeoutException("Development readiness");}
            while(v.RegionLoading||!v.GeometryReady||v.DevelopmentGenerating);
            await Frames(5);
        }
        public static bool Tick(AnatomyViewer v)
        {
            if(run==null)run=Run(v);
            if(!run.IsCompleted)return false;
            if(run.IsFaulted){Debug.LogException(run.Exception);EditorApplication.Exit(1);}
            return true;
        }
        static async Task Run(AnatomyViewer v)
        {
            Directory.CreateDirectory(Dir);
            var m=v.Development;
            Check(m!=null&&m.version==3,"Generator manifest available");
            Check(m.canonical.week==29&&m.stages==null,"One canonical surface, no weekly frame bank");
            bool rejected=false;try{AnatomyAgeGenerator.ClampWeek(float.NaN);}catch(ArgumentOutOfRangeException){rejected=true;}
            Check(rejected,"Reject nonfinite age");
            Check(AnatomyAgeGenerator.ClampWeek(0)==21&&AnatomyAgeGenerator.ClampWeek(99)==37,"Bound age domain");
            var invalid=JsonUtility.FromJson<DevelopmentManifest>(JsonUtility.ToJson(m));invalid.generator.file="../outside.axg";
            rejected=false;try{AnatomyDevelopmentData.Validate(invalid);}catch(InvalidDataException){rejected=true;}
            Check(rejected,"Reject generator path mismatch");
            var menu=v.GetComponent<AnatomyWristMenu>();menu.ShowSources();
            typeof(AnatomyWristMenu).GetMethod("BuildDeferred",Flags).Invoke(menu,null);
            int panels=0;foreach(Transform child in menu.PanelTransform.parent)if(child.name=="Anatomy glass dock"&&child.gameObject.activeSelf)panels++;
            Check(panels==1,"Single panel after delayed setup");
            var arrow=Field<object>(menu.PanelTransform.Find("3D next anatomy").GetComponent<WristRowTag>(),"Row");
            Check(Field<bool>(arrow,"CanPoke"),"Dataset arrow supports direct touch");
            ((Action)Field<Delegate>(arrow,"Activate"))();
            await Ready(v);Check(v.DevelopmentActive&&v.SystemCount==8,"Eight generated tissues");
            var generator=Field<AnatomyAgeGenerator>(v,"m_DevelopmentGenerator");
            var canonical=Field<Vector3[][]>(v,"m_DevelopmentPositions");
            var root=Field<Transform>(v,"m_Root");
            var panel=menu.PanelTransform;
            var pos=new Vector3(.31f,1.12f,-.47f);var rot=Quaternion.Euler(23,119,-17);
            v.SetBodyPose(pos,rot);v.SetBodyHeight(.45f);v.SetColorMode(ColorMode.Anatomical);v.SetSurfaceOpacity(.2f);
            v.SetLayerState(2,AnatomyLayerState.Hidden);await Ready(v);
            foreach(float week in new[]{21f,25.5f,29f,33.125f,37f})
            {
                v.PreviewDevelopmentWeek(week);await Ready(v);
                Check(v.DevelopmentWeek==week,"Fractional age retained");
                Check(v.GetComponent<AnatomyWristMenu>().PanelTransform==panel,"No panel rebuild during age changes");
                Check(Vector3.Distance(root.position,pos)<.00001f&&Quaternion.Angle(root.rotation,rot)<.001f,"Age preserves free pose");
                Check(v.LayerState(2)==AnatomyLayerState.Hidden&&Mathf.Abs(v.SurfaceOpacity-.2f)<.0001f,"Age preserves layer and opacity");
                Check(v.Coloring==ColorMode.Anatomical&&Mathf.Abs(v.BodyHeight-.45f)<.0001f,"Age preserves style and scale");
                var cpu=await Task.Run(()=>generator.EvaluateCpu(week));
                var request=AsyncGPUReadback.Request(generator.Flow,0);
                while(!request.done)await Task.Yield();Check(!request.hasError,"GPU flow readback");
                float error=0;int seen=0;
                for(int layer=0;layer<request.layerCount;layer++)
                {
                    var gpu=request.GetData<Vector4>(layer);
                    for(int i=0;i<gpu.Length;i++)error=Mathf.Max(error,Vector3.Distance(cpu[seen++],(Vector3)gpu[i]));
                }
                Check(seen==cpu.Length,"GPU readback covers every depth slice");
                Check(error<.0001f,"CPU/GPU generator agreement: "+error);
                samples.Add("{\"week\":"+week.ToString(System.Globalization.CultureInfo.InvariantCulture)+",\"maxCpuGpuFlowError\":"+error.ToString(System.Globalization.CultureInfo.InvariantCulture)+"}");
                if(week==25.5f)
                {
                    v.SetColorMode(ColorMode.Solid);v.SetLayerState(2,AnatomyLayerState.Active);await Ready(v);
                    AnatomyStoreCapture.Render(v,Path.Combine(Dir,"gpu-preview.png"),1100,1000,false,false);
                }
                await v.CommitDevelopmentWeekAsync(week);await Ready(v);
                generator.Parameters(week,out var center,out var extent);
                for(int p=0;p<8;p++)
                {
                    var mesh=v.SystemAt(p).Mesh;
                    Check(mesh.vertexCount==m.canonical.parts[p].vertices&&v.SystemAt(p).FaceCount==m.canonical.parts[p].triangles,"Fixed tissue topology");
                    var vertices=mesh.vertices;var normals=mesh.normals;
                    for(int j=0;j<normals.Length;j+=Math.Max(1,normals.Length/20))Check(normals[j].sqrMagnitude>.99f&&normals[j].sqrMagnitude<1.01f,"Generated normal retains unit length");
                    for(int j=0;j<vertices.Length;j+=Math.Max(1,vertices.Length/20))
                        Check(Vector3.Distance(vertices[j],generator.Deform(canonical[p][j],cpu,center,extent))<.000001f,"Paused geometry matches generator");
                }
                v.SetColorMode(ColorMode.Solid);v.SetLayerState(2,AnatomyLayerState.Active);
                AnatomyStoreCapture.Render(v,Path.Combine(Dir,"generated-"+week.ToString("0.000",System.Globalization.CultureInfo.InvariantCulture)+".png"),1100,1000,false,false);
                v.SetColorMode(ColorMode.Anatomical);v.SetSurfaceOpacity(.2f);v.SetLayerState(2,AnatomyLayerState.Hidden);
            }
            v.PreviewDevelopmentWeek(25);await Ready(v);
            var slots=Field<System.Collections.IList>(v,"m_Slots");var meshes=new Mesh[8];var revisions=new int[8];
            for(int p=0;p<8;p++){meshes[p]=Field<MeshFilter>(slots[p],"Filter").sharedMesh;revisions[p]=Field<int>(slots[p],"GeometryRevision");}
            for(int frame=0;frame<120;frame++){v.PreviewDevelopmentWeek(25+frame*.002f);await Task.Yield();}
            for(int p=0;p<8;p++)
            {
                Check(Field<MeshFilter>(slots[p],"Filter").sharedMesh==meshes[p],"No per-frame mesh allocation");
                Check(Field<int>(slots[p],"GeometryRevision")==revisions[p],"No per-frame geometry rebuild");
                Check(!Field<MeshCollider>(slots[p],"Collider").enabled,"Live preview never exposes stale picking");
            }
            var first=v.CommitDevelopmentWeekAsync(26);v.PreviewDevelopmentWeek(32.125f);
            await first;Check(v.DevelopmentWeek==32.125f&&v.DevelopmentPreviewActive,"Latest scrub cancels stale pause bake");
            await v.CommitDevelopmentWeekAsync(32.125f);await Ready(v);
            for(int p=1;p<8;p++)if(p!=2)
            {
                var collider=Field<MeshCollider>(slots[p],"Collider");
                Check(collider.enabled&&collider.sharedMesh!=null,"Paused visible tissue has generated collider");
                Check(!Field<Material>(slots[p],"Material").IsKeywordEnabled("ANATOMY_DEVELOPMENT"),"Paused shape has no double deformation");
            }
            v.SetLayerState(2,AnatomyLayerState.Active);await Ready(v);
            var piece=v.ExtractFromBody(2,0);Check(piece!=null,"Generated tissue can be extracted");
            v.ReturnAllPieces();await Ready(v);
            var hands=Field<XrHands>(v,"m_Hands");bool oldEnabled=hands.enabled;hands.enabled=false;
            typeof(XrHands).GetField("m_Armed",Flags).SetValue(hands,true);
            v.ToggleDevelopmentPlayback();await Ready(v);float start=v.DevelopmentWeek;await Frames(30);
            Check(v.DevelopmentPlaying&&v.DevelopmentWeek>start&&v.DevelopmentWeek<start+2,"Playback advances continuously");
            v.ToggleDevelopmentPlayback();await Ready(v);hands.enabled=oldEnabled;
            await v.CommitDevelopmentWeekAsync(31.375f);await Ready(v);
            v.SaveInspection();v.ShowAdultAnatomy();await Ready(v);
            Check(!v.DevelopmentActive&&Field<AnatomyAgeGenerator>(v,"m_DevelopmentGenerator")==null,"Dataset exit releases generator");
            await v.RestoreInspectionAsync();await Ready(v);
            Check(v.DevelopmentActive&&Mathf.Abs(v.DevelopmentWeek-31.375f)<.00001f,"Save and restore fractional age");
            Check(Vector3.Distance(Field<Transform>(v,"m_Root").position,pos)<.0001f,"Restore free placement");
            v.SetColorMode(ColorMode.Solid);v.SetBodyHeight(.30f);for(int i=0;i<8;i++)v.SetLayerState(i,i==0?AnatomyLayerState.Hidden:AnatomyLayerState.Active);
            await Ready(v);menu.ShowView();await Frames(10);
            Check(menu.PanelTransform.Find("3D next anatomy")!=null&&menu.PanelTransform.Find("Development brain preview")!=null,"One panel with dataset arrow");
            panels=0;foreach(Transform child in menu.PanelTransform.parent)if(child.name=="Anatomy glass dock"&&child.gameObject.activeSelf)panels++;
            Check(panels==1,"No duplicate panel after dataset round-trip");
            File.WriteAllText(Path.Combine(Dir,"development-validation.json"),"{\"passed\":true,\"checks\":"+checks+",\"hardwareFpsMeasured\":false,\"continuousGenerator\":true,\"samples\":["+string.Join(",",samples)+"]}");
            Debug.Log("[AnatomyDevelopmentValidation] PASS "+checks+" continuous generator checks");
        }
    }
}
