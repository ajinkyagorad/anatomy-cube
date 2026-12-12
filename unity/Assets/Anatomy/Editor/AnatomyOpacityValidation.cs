using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
namespace Anatomy.EditorTools
{
    public static class AnatomyOpacityValidation
    {
        static int stage,index,due,checks;static bool done;
        static readonly string[] Sets={"left-palm","abdomen-right-front-front"};
        static string Dir=>Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE");
        static void Check(bool ok,string why){if(!ok)throw new Exception("Opacity validation: "+why);checks++;}
        public static bool Tick(AnatomyViewer v)
        {
            if(done)return true;if(v.RegionLoading||!v.GeometryReady||Time.frameCount<due)return false;
            if(stage==0){v.OpenRegion(Sets[index]);stage=1;return false;}
            if(stage==1)
            {
                v.SetColorMode(ColorMode.Anatomical);v.SetSurfaceOpacity(.20f);
                for(int i=0;i<v.SystemCount;i++)Check(v.LayerState(i)==AnatomyLayerState.Active,"No implicit layer demotion");
                foreach(var r in v.Body.GetComponentsInChildren<MeshRenderer>())
                {
                    var m=r.sharedMaterial;if(m.shader.name!="Anatomy/Structure")continue;
                    Check(Mathf.Abs(m.GetFloat("_Alpha")-.20f)<.0001f&&m.GetFloat("_Context")==0,"Every active tissue uses 20%");
                    Check(m.GetFloat("_ZWrite")==0&&m.GetFloat("_Cull")==0,"Inner and rear surfaces retained");
                }
                v.SetBodyHeight(.30f);
                foreach(float size in new[]{.30f,1f})
                {
                    v.SetBodyHeight(size);Check(Mathf.Abs(v.BodyHeight-size)<.0001f, "Requested capture size is actually applied");
                    foreach(float alpha in new[]{.20f,.55f,1f})
                    {
                        v.SetSurfaceOpacity(alpha);
                        Render(v,Sets[index]+"-"+size.ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+"m-"+Mathf.RoundToInt(alpha*100),false);
                        Render(v,Sets[index]+"-"+size.ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+"m-"+Mathf.RoundToInt(alpha*100),true);
                    }
                }
                // Angled cut views expose the actual cross-section instead of only skin.
                v.SetBodyHeight(.30f);v.SetSurfaceOpacity(1);
                for(int i=0;i<v.SystemCount;i++)if(v.SystemAt(i).SystemName.StartsWith("9:"))v.SetLayerState(i,AnatomyLayerState.Hidden);
                Render(v,Sets[index]+"-cut-inside",false,true);
                v.SetSurfaceOpacity(.20f);Render(v,Sets[index]+"-cut-inside-holo",false,true);
                v.SetSurfaceOpacity(.20f);var piece=v.ExtractFromBody(0,0);Check(piece!=null,"Extracted piece available");v.SetSurfaceOpacity(.20f);
                Check(Mathf.Abs(piece.GetComponent<Renderer>().sharedMaterial.GetFloat("_Alpha")-.20f)<.0001f,"Detached piece follows opacity");
                v.ResetAll();index++;if(index<Sets.Length){stage=0;return false;}
                var menu=v.GetComponent<AnatomyWristMenu>();menu.ShowSources();menu.ForceVisible=true;menu.PanelTransform.root.gameObject.SetActive(true);stage=2;due=Time.frameCount+15;return false;
            }
            if(stage==2)
            {
                var menu=v.GetComponent<AnatomyWristMenu>();AnatomyWorkbenchCapture.Panel(menu,"panel-open-dark");
                typeof(AnatomyWristMenu).GetMethod("CyclePanelTheme",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(menu,null);
                stage=3;due=Time.frameCount+15;return false;
            }
            if(stage==3)
            {
                AnatomyWorkbenchCapture.Panel(v.GetComponent<AnatomyWristMenu>(),"panel-open-light");
                Check(!UnityEditor.ShaderUtil.ShaderHasError(Shader.Find("Holo/Glass")),"Original glass variants compile");
                File.WriteAllText(Path.Combine(Dir,"opacity-validation.json"),"{\"passed\":true,\"checks\":"+checks+",\"physicalQuestTested\":false}");done=true;return true;
            }
            return false;
        }
        static void Render(AnatomyViewer v,string name,bool reference,bool angled=false)
        {
            var items=new List<(GameObject,int)>();var materials=new HashSet<Material>();Bounds bounds=default;bool first=true;
            foreach(var r in v.Body.GetComponentsInChildren<MeshRenderer>())
            {
                if(!r.enabled||!r.gameObject.activeInHierarchy)continue;items.Add((r.gameObject,r.gameObject.layer));r.gameObject.layer=30;materials.Add(r.sharedMaterial);
                if(first){bounds=r.bounds;first=false;}else bounds.Encapsulate(r.bounds);
            }
            foreach(var m in materials){if(reference)m.EnableKeyword("ANATOMY_FRAGMENT_REFERENCE");else m.DisableKeyword("ANATOMY_FRAGMENT_REFERENCE");}
            var go=new GameObject("Fixed distance opacity evidence");var camera=go.AddComponent<Camera>();camera.cullingMask=1<<30;camera.fieldOfView=70;camera.nearClipPlane=.01f;camera.farClipPlane=5;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.13f,.13f,.13f);go.transform.position=bounds.center+Vector3.back*.95f;go.transform.rotation=Quaternion.identity;
            if(angled){go.transform.position=bounds.center+new Vector3(.35f,.23f,-.40f);go.transform.LookAt(bounds.center);}
            var rt=new RenderTexture(1000,1000,24);var old=RenderTexture.active;
            try
            {
                camera.targetTexture=rt;camera.Render();RenderTexture.active=rt;var image=new Texture2D(1000,1000,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,1000,1000),0,0);image.Apply();
                File.WriteAllBytes(Path.Combine(Dir,name+(reference?"-reference":"-vertex")+".png"),image.EncodeToPNG());UnityEngine.Object.DestroyImmediate(image);
                Check(!UnityEditor.ShaderUtil.ShaderHasError(Shader.Find("Anatomy/Structure")),"Anatomy lighting variant compiled");
            }
            finally
            {
                foreach(var m in materials)m.DisableKeyword("ANATOMY_FRAGMENT_REFERENCE");
                camera.targetTexture=null;RenderTexture.active=old;rt.Release();UnityEngine.Object.DestroyImmediate(rt);UnityEngine.Object.DestroyImmediate(go);
                foreach(var item in items)item.Item1.layer=item.Item2;
            }
        }
    }
}
