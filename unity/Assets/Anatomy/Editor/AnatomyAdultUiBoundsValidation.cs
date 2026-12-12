using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
namespace Anatomy.EditorTools
{
    public static class AnatomyAdultUiBoundsValidation
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        const float Tolerance=.00001f;
        [Serializable] sealed class Extent { public string context,kind,name;public float minX,minY,maxX,maxY;public bool inside; }
        [Serializable] sealed class Report {public bool passed,physicalQuestTested;public string error;public List<Extent> extents=new List<Extent>();}
        static object Get(object o,string n)=>o.GetType().GetField(n,F).GetValue(o);
        static object Call(object o,string n,params object[] a)=>o.GetType().GetMethod(n,F).Invoke(o,a);
        static async Task Frames(int n){for(int i=0;i<n;i++)await Task.Yield();}
        static void Record(Report r,string context,string kind,string name,Bounds b,HoloPanel panel)
        {
            float x=panel.HalfWidth-panel.Padding,y=panel.HalfHeight-panel.Padding;
            bool inside=b.min.x>=-x-Tolerance&&b.max.x<=x+Tolerance&&b.min.y>=-y-Tolerance&&b.max.y<=y+Tolerance;
            r.extents.Add(new Extent{context=context,kind=kind,name=name,minX=b.min.x,minY=b.min.y,maxX=b.max.x,maxY=b.max.y,inside=inside});

        }
        static Bounds Points(Transform target,Transform source,Vector3[] vertices)
        {
            var b=new Bounds(target.InverseTransformPoint(source.TransformPoint(vertices[0])),Vector3.zero);
            for(int i=1;i<vertices.Length;i++)b.Encapsulate(target.InverseTransformPoint(source.TransformPoint(vertices[i])));
            return b;
        }
        static void Inspect(Report report,AnatomyWristMenu menu,HoloPanel panel,string context)
        {
            if(panel==null||!panel.gameObject.activeInHierarchy)throw new InvalidOperationException("Active panel missing "+context);
            foreach(var text in panel.GetComponentsInChildren<TextMeshPro>(true))
            {
                if(!text.gameObject.activeInHierarchy)continue;
                text.ForceMeshUpdate(true,true);
                bool found=false;Bounds b=default;
                var info=text.textInfo;
                for(int c=0;c<info.characterCount;c++)
                {
                    var ch=info.characterInfo[c];if(!ch.isVisible)continue;
                    var vertices=info.meshInfo[ch.materialReferenceIndex].vertices;
                    for(int q=0;q<4;q++)
                    {
                        var p=panel.transform.InverseTransformPoint(text.transform.TransformPoint(vertices[ch.vertexIndex+q]));
                        if(!float.IsFinite(p.x)||!float.IsFinite(p.y))throw new InvalidOperationException("Nonfinite rendered glyph "+text.text);
                        if(!found){b=new Bounds(p,Vector3.zero);found=true;}else b.Encapsulate(p);
                    }
                }
                if(found)Record(report,context,"actual TMP glyph vertices",text.text,b,panel);
            }
            foreach(var row in (IList)Get(menu,"m_Rows"))
            {
                var chip=(HoloPanel)Get(row,"Chip");
                if(chip==null||!chip.gameObject.activeInHierarchy||!chip.transform.IsChildOf(panel.transform))continue;
                var collider=(Collider)Get(row,"Volume")??chip.GetComponent<Collider>();
                if(collider==null||!collider.enabled||!collider.gameObject.activeInHierarchy)continue;
                var box=collider as BoxCollider;if(box==null)continue;
                var v=new Vector3[8];int k=0;
                for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)for(int z=-1;z<=1;z+=2)
                    v[k++]=box.center+Vector3.Scale(box.size*.5f,new Vector3(x,y,z));
                Record(report,context,"actual collider corners",(string)Get(row,"Text"),Points(panel.transform,box.transform,v),panel);
            }
        }
        static async Task Ready(AnatomyViewer v)
        {
            float end=Time.realtimeSinceStartup+120;
            while(v.RegionLoading||!v.GeometryReady||v.DevelopmentGenerating){if(Time.realtimeSinceStartup>end)throw new TimeoutException("Bounds context readiness");await Task.Yield();}
            await Frames(5);
        }
        public static async Task Run(AnatomyViewer viewer,string directory)
        {
            var report=new Report();var menu=viewer.GetComponent<AnatomyWristMenu>();
            bool originalLight=(bool)Get(menu,"m_LightTheme");var originalRegion=viewer.CurrentRegion;string originalName=originalRegion.name;string originalKey=viewer.RegionKey;
            try
            {
                if(viewer.LearningMode!=AnatomyLearningMode.AdultAnatomy||viewer.AdultSelectionPending)
                    throw new InvalidOperationException("Bounds fixture requires loaded selected adult region");
                foreach(bool light in new[]{true,false})
                {
                    if((bool)Get(menu,"m_LightTheme")!=light)Call(menu,"CyclePanelTheme");
                    await Frames(3);Call(menu,"UpdateDashboard");
                    Inspect(report,menu,menu.PanelTransform.GetComponent<HoloPanel>(),light?"adult-light":"adult-dark");
                    viewer.CurrentRegion.name="Right hand + right wrist + right forearm + right elbow";
                    await Frames(3);Call(menu,"UpdateDashboard");
                    Inspect(report,menu,menu.PanelTransform.GetComponent<HoloPanel>(),light?"four-region-title-light":"four-region-title-dark");
                    viewer.CurrentRegion.name=originalName;await Frames(2);Call(menu,"UpdateDashboard");
                    menu.ToggleQuickPalette();await Frames(3);
                    Inspect(report,menu,(HoloPanel)Get(menu,"m_QuickPanel"),light?"adult-quick-light":"adult-quick-dark");
                    menu.ToggleQuickPalette();await Frames(2);
                }
                foreach(var mode in new[]{AnatomyLearningMode.FetalBrain,AnatomyLearningMode.Movement})
                {
                    await viewer.SelectLearningModeAsync(mode);await Ready(viewer);
                    foreach(bool light in new[]{true,false})
                    {
                        if((bool)Get(menu,"m_LightTheme")!=light)Call(menu,"CyclePanelTheme");
                        await Frames(3);Call(menu,"UpdateDashboard");
                        Inspect(report,menu,menu.PanelTransform.GetComponent<HoloPanel>(),mode+"-main-"+(light?"light":"dark"));
                        menu.ToggleQuickPalette();await Frames(3);
                        Inspect(report,menu,(HoloPanel)Get(menu,"m_QuickPanel"),mode+"-quick-"+(light?"light":"dark"));
                        menu.ToggleQuickPalette();await Frames(2);
                    }
                }
                int failures=0;foreach(var extent in report.extents)if(!extent.inside)failures++;
                if(failures>0)throw new InvalidOperationException("Actual UI padded-bound violations: "+failures+"; see per-element extents");
                report.passed=true;
            }
            catch(Exception error){report.error=error.ToString();throw;}
            finally
            {
                originalRegion.name=originalName;
                if(menu.QuickPaletteVisible)menu.ToggleQuickPalette();
                await viewer.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy);
                if(viewer.RegionKey!=originalKey)await viewer.OpenRegionAsync(originalKey);
                await Ready(viewer);
                if((bool)Get(menu,"m_LightTheme")!=originalLight)Call(menu,"CyclePanelTheme");
                if(menu.QuickPaletteVisible)menu.ToggleQuickPalette();
                if(!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                    using var stream=new FileStream(Path.Combine(directory,"adult-ui-bounds-"+DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffffffZ")+".json"),FileMode.CreateNew,FileAccess.Write);
                    using var writer=new StreamWriter(stream);writer.Write(JsonUtility.ToJson(report,true));
                }
            }
        }
    }
}
