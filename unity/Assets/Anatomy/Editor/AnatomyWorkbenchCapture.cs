using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using UnityEngine;
namespace Anatomy.EditorTools
{
    public static class AnatomyWorkbenchCapture
    {
        static int stage,due,index=Environment.GetEnvironmentVariable("ANATOMY_WORKBENCH_HEART_ONLY")=="1"?11:0,checks;static bool done;
        static readonly string[] Sets={"upper-chest-right-front","left-forearm","overview","system-skeletal","system-respiratory","system-digestive","system-sensory","system-urinary","system-reproductive","system-endocrine","system-lymphatic","system-circulatory"};
        static string Dir=>Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE");
        static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException(why);checks++;}
        public static bool Tick(AnatomyViewer v)
        {
            if(done)return true;
            if(v.RegionLoading||!v.GeometryReady||Time.frameCount<due)return false;
            var menu=v.GetComponent<AnatomyWristMenu>();
            if(stage==0){v.OpenRegion(Sets[index]);stage=1;due=Time.frameCount+12;return false;}
            if(stage==1)
            {
                Check(v.RegionKey==Sets[index],"Requested set loads");
                Check(v.VisibleTriangleCount==v.CurrentRegion.triangles,"Whole indexed set is present");
                Check(v.VisibleTriangleCount<=1000000,"Set remains under source triangle limit");
                AnatomyStoreCapture.Render(v,Path.Combine(Dir,Sets[index]+"-opaque.png"),1100,1100,false,false);
                if(index==1)
                {
                    v.PrepareExplosionOffsets();var watch=System.Diagnostics.Stopwatch.StartNew();for(int i=0;i<100;i++)v.PreviewRegionExplosion(i/100f);watch.Stop();
                    Check(v.GeometryReady&&v.ExplosionPreviewActive,"100 live explode changes do not rebuild topology/colliders");
                    v.PreviewRegionExplosion(.45f);AnatomyStoreCapture.Render(v,Path.Combine(Dir,"forearm-live-explode.png"),1100,1100,false,false);v.CancelExplosionPreview();
                    File.WriteAllText(Path.Combine(Dir,"explode-preview-timing.json"),"{\"serverCpuMillisecondsFor100Updates\":"+watch.Elapsed.TotalMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)+",\"physicalQuestProfile\":false}");
                }
                if(index==4||index==5){v.SetColorMode(ColorMode.Anatomical);stage=22;due=Time.frameCount+12;return false;}
                if(index==0){v.SetColorMode(ColorMode.Anatomical);stage=2;due=Time.frameCount+12;return false;}
                index++;if(index<Sets.Length){stage=0;return false;}
                v.OpenRegion("left-hand");stage=3;return false;
            }
            if(stage==2)
            {
                AnatomyStoreCapture.Render(v,Path.Combine(Dir,"chest-fade.png"),1100,1100,false,false);
                v.SetColorMode(ColorMode.Solid);for(int i=0;i<v.SystemCount;i++)if(v.SystemAt(i).SystemName.StartsWith("9:")||v.SystemAt(i).SystemName.StartsWith("4:")||v.SystemAt(i).SystemName.StartsWith("2:"))v.SetLayerState(i,AnatomyLayerState.Hidden);
                stage=21;due=Time.frameCount+12;return false;
            }
            if(stage==21){AnatomyStoreCapture.Render(v,Path.Combine(Dir,"chest-inside.png"),1100,1100,false,false);index++;stage=0;return false;}
            if(stage==22){AnatomyStoreCapture.Render(v,Path.Combine(Dir,Sets[index]+"-see-through.png"),1100,1100,false,false);v.SetColorMode(ColorMode.Solid);index++;stage=0;return false;}
            if(stage==3)
            {
                Check(v.BurstAmount==0,"Extraction regression begins un-exploded");
                var part=v.ExtractFromBody(0,0);Check(part!=null,"Part can be pulled at zero explosion");part.transform.position+=Vector3.right*.2f;stage=4;return false;
            }
            if(stage==4){v.SetRegionExplosion(0);stage=5;return false;}
            if(stage==5)
            {
                Check(v.ExtractedCount==0 && v.VisibleTriangleCount==v.CurrentRegion.triangles,"Reassemble at zero returns detached structure and full geometry");
                menu.ShowSources();menu.ForceVisible=true;menu.PanelTransform.root.gameObject.SetActive(true);stage=6;due=Time.frameCount+25;return false;
            }
            if(stage==6)
            {
                Panel(menu,"panel-dark");
                typeof(AnatomyWristMenu).GetMethod("CyclePanelTheme",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(menu,null);stage=7;due=Time.frameCount+20;return false;
            }
            if(stage==7)
            {
                Panel(menu,"panel-light");
                typeof(AnatomyWristMenu).GetField("m_FunctionalLayers",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(menu,true);menu.ShowSources();stage=8;due=Time.frameCount+20;return false;
            }
            if(stage==8)
            {
                Panel(menu,"panel-systems");
                typeof(AnatomyWristMenu).GetMethod("CyclePanelTheme",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(menu,null);
                File.WriteAllText(Path.Combine(Dir,"workbench-capture-validation.json"),"{\"passed\":true,\"checks\":"+checks+",\"physicalQuestTested\":false}");done=true;return true;
            }
            return false;
        }
        public static void Panel(AnatomyWristMenu menu,string name)
        {
            var objects=new List<(GameObject go,int layer)>();int renderers=0,triangles=0;
            foreach(var r in menu.PanelTransform.GetComponentsInChildren<Renderer>())
            {
                if(!r.enabled)continue;objects.Add((r.gameObject,r.gameObject.layer));r.gameObject.layer=30;renderers++;
                var mesh=r.GetComponent<MeshFilter>()?.sharedMesh;if(mesh!=null)triangles+=mesh.triangles.Length/3;
            }
            Check(renderers<=18,"Batched workbench renderer count "+renderers);
            var go=new GameObject("Workbench evidence camera");var c=go.AddComponent<Camera>();c.cullingMask=1<<30;c.orthographic=true;c.orthographicSize=menu.PanelTransform.GetComponent<HoloPanel>().Size.y*.54f;c.nearClipPlane=.01f;c.farClipPlane=2;c.clearFlags=CameraClearFlags.SolidColor;c.backgroundColor=new Color(.13f,.15f,.18f);
            go.transform.SetPositionAndRotation(menu.PanelTransform.position-menu.PanelTransform.forward*.7f,menu.PanelTransform.rotation);
            var rt=new RenderTexture(1560,1200,24);var old=RenderTexture.active;
            try{c.targetTexture=rt;c.Render();RenderTexture.active=rt;var image=new Texture2D(1560,1200,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,1560,1200),0,0);image.Apply();File.WriteAllBytes(Path.Combine(Dir,name+".png"),image.EncodeToPNG());UnityEngine.Object.DestroyImmediate(image);}
            finally{c.targetTexture=null;RenderTexture.active=old;rt.Release();UnityEngine.Object.DestroyImmediate(rt);UnityEngine.Object.DestroyImmediate(go);foreach(var item in objects)item.go.layer=item.layer;}
            File.WriteAllText(Path.Combine(Dir,name+"-cost.json"),"{\"enabledRenderers\":"+renderers+",\"triangles\":"+triangles+",\"physicalQuestProfile\":false}");
        }
    }
}
