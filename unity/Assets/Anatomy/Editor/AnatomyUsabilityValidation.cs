using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using System.Collections.Generic;
namespace Anatomy.EditorTools
{
    public static class AnatomyUsabilityValidation
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        static int checks;
        static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);checks++;}
        static object Call(object o,string method,params object[] args)=>o.GetType().GetMethod(method,F).Invoke(o,args);
        static void Set(object o,string field,object value)=>o.GetType().GetField(field,F).SetValue(o,value);
        static object Get(object o,string field)=>o.GetType().GetField(field,F).GetValue(o);
        static XrHands.HandState Neutral()=>new XrHands.HandState{Tracked=true,Source=HandSource.Controller,Rotation=Quaternion.identity,AimRotation=Quaternion.identity,Position=new Vector3(0,1,.4f),AimOrigin=new Vector3(0,1,.4f)};
        static void Frame(XrHands hands,XrHands.HandState left,XrHands.HandState right)=>Call(hands,"ApplyFrame",left,right,true);
        static void Pick(AnatomyViewer v,AnatomyViewer.RayPick pick){Set(v,"m_Pick",pick);Set(v,"m_PickFrame",Time.frameCount);}
        [Serializable]sealed class CaptureRendererProbe{public string name;public bool enabled,active;public int layer,vertices;public Vector3 viewport,boundsSize;}
        [Serializable]sealed class CaptureLayerProbe{public int cameraMask;public List<CaptureRendererProbe> before=new List<CaptureRendererProbe>(),after=new List<CaptureRendererProbe>();}
        static List<CaptureRendererProbe> ProbeRenderers(Transform panel,Camera camera){var list=new List<CaptureRendererProbe>();foreach(var r in panel.GetComponentsInChildren<MeshRenderer>(true))if(r.name=="Batched labels"){var f=r.GetComponent<MeshFilter>();list.Add(new CaptureRendererProbe{name=r.name,enabled=r.enabled,active=r.gameObject.activeInHierarchy,layer=r.gameObject.layer,vertices=f!=null&&f.sharedMesh!=null?f.sharedMesh.vertexCount:0,viewport=camera.WorldToViewportPoint(r.bounds.center),boundsSize=r.bounds.size});}return list;}
        public static void CapturePanel(Transform panel,string name,bool bright=true)
        {
            var objects=new System.Collections.Generic.List<(GameObject,int)>();
            foreach(var renderer in panel.GetComponentsInChildren<Renderer>())
            {if(!renderer.enabled)continue;objects.Add((renderer.gameObject,renderer.gameObject.layer));renderer.gameObject.layer=30;}
            var go=new GameObject("Usability capture");var camera=go.AddComponent<Camera>();
            camera.cullingMask=1<<30;camera.orthographic=true;camera.orthographicSize=Mathf.Max(panel.GetComponent<HoloPanel>().Size.y,panel.GetComponent<HoloPanel>().Size.x/(1000f/1200f))*.55f;
            camera.nearClipPlane=.001f;camera.farClipPlane=4;camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=bright?new Color(.88f,.88f,.84f):new Color(.025f,.033f,.04f);
            go.transform.SetPositionAndRotation(panel.position-panel.forward, panel.rotation);
            var rt=new RenderTexture(1000,1200,24);var previous=RenderTexture.active;
            try
            {
                camera.targetTexture=rt;CaptureLayerProbe probe=null;if(name=="topic-human-startup-guide"){probe=new CaptureLayerProbe{cameraMask=camera.cullingMask,before=ProbeRenderers(panel,camera)};}camera.Render();if(probe!=null){probe.after=ProbeRenderers(panel,camera);System.IO.File.WriteAllText(System.IO.Path.Combine(Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE"),"startup-capture-layer-probe.json"),JsonUtility.ToJson(probe,true));}RenderTexture.active=rt;
                var image=new Texture2D(1000,1200,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,1000,1200),0,0);image.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE"),name+".png"),image.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(image);
            }
            finally{camera.targetTexture=null;RenderTexture.active=previous;rt.Release();UnityEngine.Object.DestroyImmediate(rt);UnityEngine.Object.DestroyImmediate(go);foreach(var item in objects)item.Item1.layer=item.Item2;}
        }
        public static int Run(AnatomyViewer v,AnatomyWristMenu menu)
        {
            checks=0;
            foreach(var mode in new[]{ColorMode.Anatomical,ColorMode.Vibrant,ColorMode.Density})
            {v.SetSurfaceOpacity(1);v.SetColorMode(mode);Check(v.EffectiveOpacity<1&&v.Surface==SurfaceMode.SeeThrough,"See-through default "+mode);v.SetSurfaceOpacity(1);Check(v.Surface==SurfaceMode.Opaque,"Explicit opaque "+mode);}
            for(int preset=0;preset<4;preset++)
            {
                v.ApplyLayerPreset(preset);
                for(int i=0;i<v.SystemCount;i++)
                {
                    int source=AnatomyFunction.SourceIndex(v.SystemAt(i).SystemName);
                    bool show=preset==0 || (preset==1?source!=4&&source!=9:preset==2?source<=3:source>=4&&source!=9);
                    Check(v.IsSystemVisible(i)==show,"Preset "+preset+" layer "+source);
                }
            }
            v.ApplyLayerPreset(0);
            foreach(string key in new[]{"abdomen-left-front","abdomen-right-back"})
                Check(AnatomyUiMeshes.GuideRegion(key)=="abdomen-volume","Abdomen is not divided front/back");
            foreach(string key in new[]{"chest-volume","abdomen-volume","pelvis-volume"})
                Check(AnatomyRegionClip.For(key)!=null,"Coherent volume exists "+key);
            Check(menu.PanelTransform.Find("3D previous anatomy")!=null,"Both dataset directions exist");
            var rows=(IList)Get(menu,"m_Rows");int testedIcons=0;
            foreach(var row in rows)
            {
                var col=(Collider)Get(row,"Volume");if(col==null)continue;
                var ray=new Ray(col.bounds.center-menu.PanelTransform.forward*.30f,menu.PanelTransform.forward);
                Physics.SyncTransforms();
                Check(col.enabled&&col.Raycast(ray,out var hit,.6f),"3D icon has an accessible front hit target: "+Get(row,"Text"));
                testedIcons++;
            }
            Check(testedIcons>=24,"Style, layer, system, brain and dataset icons tested");
            foreach(string removed in new[]{"GRAB","HERE","RESET","RETURN ALL","ARRANGE","HIGHLIGHT","ISOLATE"})
            {bool found=false;foreach(var row in rows)found|=(string)Get(row,"Text")==removed;Check(!found,"Redundant footer removed "+removed);}
            var hands=v.GetComponent<XrHands>();var grab=v.GetComponent<AnatomyGrab>();
            var oldPosition=v.Body.position;var oldRotation=v.Body.rotation;bool oldEnabled=hands.enabled;hands.enabled=false;
            try
            {
                for(int side=0;side<2;side++)
                {
                    var left=Neutral();var right=Neutral();Frame(hands,left,right);hands.PreferInteractionHand(side==0);
                    if(side==0)left.Grip=1;else right.Grip=1;Frame(hands,left,right);
                    Check(hands.InteractionLeft==(side==0),"Either grip chooses its own pointer");
                    Pick(v,new AnatomyViewer.RayPick(null,null,0,0,v.Body,v.Body.position,.5f));
                    Call(grab,"Update");Check(grab.IsHoldingBody,"Either grip acquires body");
                    var hand=side==0?hands.LeftAnchor:hands.RightAnchor;var before=v.Body.position;
                    hand.position+=new Vector3(.04f,.03f,.02f);Call(grab,"Update");
                    Check(Vector3.Distance(v.Body.position,before+new Vector3(.04f,.03f,.02f))<.0002f,"Body follows correct hand");
                    left.Grip=right.Grip=0;Frame(hands,left,right);Call(grab,"Update");Check(!grab.IsHoldingBody,"Either grip releases body");
                    var part=new GameObject("Synthetic grab target").AddComponent<ExtractedPiece>();part.transform.position=v.Body.position;part.DisplayName="Fixture";
                    if(side==0)left.Trigger=1;else right.Trigger=1;Frame(hands,left,right);
                    Pick(v,new AnatomyViewer.RayPick(null,part,-1,-1,null,part.transform.position,.5f));
                    Call(grab,"Update");Check(grab.HeldPiece==part,"Either trigger acquires piece");
                    before=part.transform.position;hand.position+=Vector3.right*.05f;Call(grab,"Update");
                    Check(Vector3.Distance(part.transform.position,before+Vector3.right*.05f)<.0002f,"Piece follows correct hand");
                    // Tracking loss must drop ownership instead of following a stale anchor.
                    if(side==0)left.Tracked=false;else right.Tracked=false;Frame(hands,left,right);Call(grab,"Update");
                    Check(!grab.IsHolding,"Tracking loss releases either hand");
                    UnityEngine.Object.Destroy(part.gameObject);
                }
                Frame(hands,Neutral(),Neutral());hands.PreferInteractionHand(false);
                menu.ToggleQuickPalette();Check(menu.QuickPaletteVisible,"A palette can open");
                var quick=(IList)Get(menu,"m_QuickRows");Check(quick.Count==18,"Hand palette exposes all adult layers and systems");
                var first=quick[0];((Action)Get(first,"Activate"))();Check(v.LayerState(0)==AnatomyLayerState.Hidden,"3D hand menu toggles selected layer");
                ((Action)Get(first,"Activate"))();Check(v.LayerState(0)==AnatomyLayerState.Active,"Hand menu can reselect a layer");
                menu.ToggleQuickPalette();Check(!menu.QuickPaletteVisible,"A palette can close");
                Call(menu,"DisposeQuickPalette");
            }
            finally{grab.AbandonAll();v.SetBodyPose(oldPosition,oldRotation);Frame(hands,Neutral(),Neutral());hands.enabled=oldEnabled;Set(v,"m_PickFrame",-1);}
            return checks;
        }
    }
}
