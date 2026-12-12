using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
namespace Anatomy.EditorTools
{
    public static class AnatomyPerformanceValidation
    {
        [Serializable] public class Sample { public string name; public double actionMs; public long allocatedBytes; public bool samePanel; public int triangles; }
        [Serializable] public class Report { public bool deviceMeasured=false;public string variant;public List<Sample> samples=new List<Sample>();public double loadSeconds;public float loadMaxFrameMs;public int triangles,vertices; }
        static Report report=new Report();static int stage,due;static float started,last;static bool done;static Transform panelBeforeLoad;
        static readonly BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        public static bool Tick(AnatomyViewer viewer)
        {
            if(done)return true;
            if(viewer==null)return false;
            if(stage==1){float now=Time.realtimeSinceStartup;report.loadMaxFrameMs=Mathf.Max(report.loadMaxFrameMs,(now-last)*1000);last=now;}
            if(viewer.RegionLoading||!viewer.GeometryReady||Time.frameCount<due)return false;
            var menu=viewer.GetComponent<AnatomyWristMenu>();
            if(stage==0)
            {
                report.variant=Environment.GetEnvironmentVariable("ANATOMY_PERF_VARIANT")??"baseline";
                menu.ShowSources();menu.ForceVisible=true;
                Theme(menu,viewer,"overview-cold");due=Time.frameCount+15;stage=3;return false;
            }
            if(stage==3)
            {
                Theme(menu,viewer,"overview-warm");
                panelBeforeLoad=menu.PanelTransform;started=last=Time.realtimeSinceStartup;viewer.OpenRegion("chest-volume");stage=1;return false;
            }
            if(stage==1)
            {
                report.loadSeconds=Time.realtimeSinceStartup-started;
                if(report.variant!="0.1.62-baseline"&&panelBeforeLoad!=menu.PanelTransform)throw new Exception("Adult region change rebuilt dashboard");
                var guide=menu.PanelTransform.Find("Pick a body region");
                if(guide==null||guide.GetComponent<MeshRenderer>().sharedMaterial.GetFloat("_SelectionCount")<1)
                    throw new Exception("Persistent dashboard did not refresh selected volume");
                viewer.ApplyLayerPreset(0);due=Time.frameCount+30;stage=2;return false;
            }
            if(stage==2)
            {
                report.triangles=viewer.VisibleTriangleCount;
                for(int i=0;i<viewer.SystemCount;i++)report.vertices+=viewer.SystemAt(i).Mesh.vertexCount;
                Theme(menu,viewer,"chest-loaded");
                string folder=Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE");
                AnatomyStoreCapture.Render(viewer,Path.Combine(folder,"chest-all.png"),1100,1000,false,false);
                viewer.ApplyLayerPreset(1);due=Time.frameCount+20;stage=4;return false;
            }
            if(stage==4)
            {
                string folder=Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE");
                AnatomyStoreCapture.Render(viewer,Path.Combine(folder,"chest-inside.png"),1100,1000,false,false);
                File.WriteAllText(Path.Combine(folder,"performance.json"),JsonUtility.ToJson(report,true));
                Debug.Log("[AnatomyPerformanceValidation] "+JsonUtility.ToJson(report));done=true;return true;
            }
            return false;
        }
        static void Theme(AnatomyWristMenu menu,AnatomyViewer viewer,string name)
        {
            var panel=menu.PanelTransform;
            long before=GC.GetAllocatedBytesForCurrentThread();
            var timer=System.Diagnostics.Stopwatch.StartNew();
            typeof(AnatomyWristMenu).GetMethod("CyclePanelTheme",flags).Invoke(menu,null);
            timer.Stop();
            if(report.variant!="0.1.62-baseline"&&panel!=menu.PanelTransform)throw new Exception("Theme change rebuilt dashboard");
            report.samples.Add(new Sample{name=name,actionMs=timer.Elapsed.TotalMilliseconds,allocatedBytes=GC.GetAllocatedBytesForCurrentThread()-before,samePanel=panel==menu.PanelTransform,triangles=viewer.VisibleTriangleCount});
        }
    }
}
