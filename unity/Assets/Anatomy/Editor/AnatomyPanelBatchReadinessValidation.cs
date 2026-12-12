using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
namespace Anatomy.EditorTools
{
    /// <summary>Real inactive-first TMP/batch lifecycle; no preset wait or source mesh injection.</summary>
    public static class AnatomyPanelBatchReadinessValidation
    {
        const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic;
        [Serializable] sealed class CheckRow { public string name; public bool passed; }
        [Serializable] sealed class Sample { public string phase; public int frame,visibleSourceVertices,combinedVertices,fontObjects; public bool pending; }
        [Serializable] sealed class Report
        {
            public bool passed,physicalQuestTested,hardwareFpsMeasured;
            public string error,scope="Actual inactive-first HoloFactory TMP labels, committed combined meshes/materials, intentional visibility and stable cache";
            public List<CheckRow> checks=new List<CheckRow>();public List<Sample> samples=new List<Sample>();
        }
        static T Field<T>(AnatomyPanelBatch batch,string name)=>(T)typeof(AnatomyPanelBatch).GetField(name,Fields).GetValue(batch);
        static void Check(Report r,bool pass,string name){r.checks.Add(new CheckRow{name=name,passed=pass});if(!pass)throw new InvalidOperationException(name);}
        static bool Visible(TMP_Text t,Transform root)
        {
            if(t==null||!t.enabled||!root.gameObject.activeInHierarchy)return false;
            for(var p=t.transform;p!=null&&p!=root;p=p.parent)if(!p.gameObject.activeSelf)return false;
            return true;
        }
        static int SourceVertices(TMP_Text[] labels,Transform root)
        {
            int n=0;foreach(var text in labels)
            {
                if(!Visible(text,root))continue;
                foreach(var info in text.textInfo.meshInfo)
                    if(info.mesh!=null&&info.vertexCount>0)n+=info.mesh.vertexCount;
            }
            return n;
        }
        static int CombinedVertices(AnatomyPanelBatch batch)
        {
            int n=0;foreach(var go in Field<List<GameObject>>(batch,"fontObjects"))
            {
                if(go==null||!go.activeInHierarchy)continue;
                var r=go.GetComponent<MeshRenderer>();var f=go.GetComponent<MeshFilter>();
                if(r!=null&&r.enabled&&r.sharedMaterial!=null&&f!=null&&f.sharedMesh!=null)n+=f.sharedMesh.vertexCount;
            }
            return n;
        }
        static bool Ready(AnatomyPanelBatch batch,TMP_Text[] labels)
        {
            if(Field<bool>(batch,"textPending"))return false;
            foreach(var text in labels)if(Visible(text,batch.transform)&&!string.IsNullOrWhiteSpace(text.text))
            {
                bool glyphs=false;foreach(var info in text.textInfo.meshInfo)glyphs|=info.mesh!=null&&info.vertexCount>0&&info.mesh.vertexCount>0;
                if(!glyphs)return false;
            }
            int source=SourceVertices(labels,batch.transform);
            return source>0&&CombinedVertices(batch)==source;
        }
        static async Task Wait(Func<bool> condition,string phase)
        {
            float end=Time.realtimeSinceStartup+12;
            while(!condition()){if(Time.realtimeSinceStartup>end)throw new TimeoutException("Batch readiness: "+phase);await Task.Yield();}
        }
        static void SampleState(Report r,AnatomyPanelBatch b,TMP_Text[] texts,string phase)
        {
            r.samples.Add(new Sample{phase=phase,frame=Time.frameCount,visibleSourceVertices=SourceVertices(texts,b.transform),combinedVertices=CombinedVertices(b),fontObjects=Field<List<GameObject>>(b,"fontObjects").Count,pending=Field<bool>(b,"textPending")});
        }
        static bool SourcesEnabled(TMP_Text[] texts,bool expected)
        {
            foreach(var t in texts){var r=t.GetComponent<MeshRenderer>();if(r==null||r.enabled!=expected)return false;}return true;
        }
        static List<Mesh> MeshIdentity(AnatomyPanelBatch batch)=>new List<Mesh>(Field<List<Mesh>>(batch,"fontMeshes"));
        static bool SameMeshes(List<Mesh> a,List<Mesh> b){if(a.Count!=b.Count)return false;for(int i=0;i<a.Count;i++)if(!ReferenceEquals(a[i],b[i]))return false;return true;}
        public static async Task Run(string evidenceDirectory)
        {
            if(string.IsNullOrWhiteSpace(evidenceDirectory))throw new ArgumentException("Unique evidence directory required",nameof(evidenceDirectory));
            var report=new Report();GameObject host=null;
            try
            {
                host=new GameObject("Batch readiness regression - owned fixture");host.SetActive(false);
                var panel=HoloFactory.Panel(host.transform,"Cold panel",Vector3.zero,new Vector2(.46f,.34f),HoloPalette.Aqua);
                string[] names={"Human anatomy","Fetal brain","MUSCULOSKELETAL MOTION","Select a body region"};var visible=new TMP_Text[names.Length];
                for(int i=0;i<names.Length;i++)visible[i]=HoloFactory.Label(panel.transform,names[i],new Vector3(-.18f,.10f-i*.055f,-.006f),.015f,Color.white);
                var hidden=HoloFactory.Label(panel.transform,"INTENTIONALLY HIDDEN SENTINEL",new Vector3(-.18f,-.14f,-.006f),.015f,Color.white);hidden.gameObject.SetActive(false);
                var all=new TMP_Text[visible.Length+1];Array.Copy(visible,all,visible.Length);all[all.Length-1]=hidden;
                var batch=host.AddComponent<AnatomyPanelBatch>();batch.Build();
                Check(report,Field<TMP_Text[]>(batch,"texts").Length==all.Length,"Inactive build discovers all static text references including hidden children");
                Check(report,SourcesEnabled(visible,true),"Inactive first build preserves original visible-label renderers until combination succeeds");
                Check(report,Field<List<GameObject>>(batch,"fontObjects").Count==0&&Field<bool>(batch,"textPending"),"Inactive first build does not falsely commit an empty label batch");
                host.SetActive(true);await Wait(()=>Ready(batch,all),"activate cold labels");SampleState(report,batch,all,"cold activated");
                Check(report,SourcesEnabled(visible,false),"Visible originals are disabled only after material-bound combined glyph geometry exists");
                Check(report,!hidden.gameObject.activeInHierarchy&&hidden.GetComponent<MeshRenderer>().enabled,"Intentionally hidden label remains excluded and its original renderer is untouched");
                int baseline=CombinedVertices(batch);var identity=MeshIdentity(batch);
                float stableEnd=Time.realtimeSinceStartup+.35f;
                while(Time.realtimeSinceStartup<stableEnd){await Task.Yield();Check(report,SameMeshes(MeshIdentity(batch),identity)&&Ready(batch,all),"Unchanged ready labels retain the same combined mesh instances");}
                hidden.gameObject.SetActive(true);await Wait(()=>Ready(batch,all)&&CombinedVertices(batch)>baseline,"reveal hidden label");SampleState(report,batch,all,"revealed");
                Check(report,!hidden.GetComponent<MeshRenderer>().enabled,"Revealed label enters the committed batch and then disables its source renderer");
                hidden.gameObject.SetActive(false);await Wait(()=>Ready(batch,all)&&CombinedVertices(batch)==baseline,"hide revealed label");SampleState(report,batch,all,"hidden again");
                Check(report,CombinedVertices(batch)==baseline,"Hiding a label removes its glyphs without losing the visible topic labels");
                visible[2].text="Movement ready";await Wait(()=>Ready(batch,all)&&Field<string[]>(batch,"lastText")[2]=="Movement ready","changed text");SampleState(report,batch,all,"text changed");
                Check(report,CombinedVertices(batch)==SourceVertices(all,batch.transform),"Changed text commits actual updated glyph meshes");
                host.SetActive(false);host.SetActive(true);await Wait(()=>Ready(batch,all),"re-enable committed panel");SampleState(report,batch,all,"re-enabled");
                Check(report,SourcesEnabled(visible,false)&&CombinedVertices(batch)>0,"Re-enabled panel retains complete visible topic glyphs");
                report.passed=true;
            }
            catch(Exception error){report.error=error.ToString();throw;}
            finally
            {
                if(host!=null)UnityEngine.Object.Destroy(host);
                Directory.CreateDirectory(evidenceDirectory);
                string path=Path.Combine(evidenceDirectory,"panel-batch-readiness-"+DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffffffZ")+".json");
                using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write);using var writer=new StreamWriter(stream);writer.Write(JsonUtility.ToJson(report,true));
            }
        }
    }
}
