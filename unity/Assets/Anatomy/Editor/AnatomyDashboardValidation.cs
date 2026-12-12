using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEngine;
namespace Anatomy.EditorTools
{
    public static class AnatomyDashboardValidation
    {
        static bool done;static int stage,checks,due;static float deadline;static string oldPreference;
        const string Key="AnatomyXR.Inspection.v1";
        static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);checks++;}
        static object Field(object owner,string name)=>owner.GetType().GetField(name).GetValue(owner);
        public static bool Tick(AnatomyViewer viewer)
        {
            if(done)return true;
            if(viewer.RegionLoading||!viewer.GeometryReady||Time.frameCount<due)return false;
            if(stage==0&&Environment.GetEnvironmentVariable("ANATOMY_TORSO_ONLY")=="1"){stage=10;}
            if(stage==0){viewer.OpenRegion("head-neck");stage=-1;return false;}
            if(stage==-1)
            {
                Check(viewer.RegionKey=="head-neck" && viewer.RegionNavigation && viewer.SystemAt(0).FaceCount==60000,"Navigation group reuses the one whole-body mesh");
                viewer.OpenRegion("left-hand");stage=1;return false;
            }
            var menu=viewer.GetComponent<AnatomyWristMenu>();
            if(stage==1)
            {
                menu.ShowSources();menu.ForceVisible=true;menu.PanelTransform.root.gameObject.SetActive(true);Physics.SyncTransforms();
                Check(viewer.GetComponent<AnatomyControls>().DistanceRange.x==.12f,"Serialized scene keeps closer movement limit");
                Check(!viewer.GetComponent<PerfHud>().BeepBelow60,"FPS beep starts disabled");
                var rows=(IList)typeof(AnatomyWristMenu).GetField("m_Rows",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(menu);
                var sliders=new System.Collections.Generic.List<object>();
                foreach(var row in rows)if(Field(row,"Drag")!=null && (string)Field(row,"Text")=="")sliders.Add(row);
                Check(sliders.Count==3,"Main panel has all three sliders");
                var opacity=sliders[0];var chip=((Component)Field(opacity,"Chip")).transform;
                ((Action<Vector3>)Field(opacity,"Drag"))(chip.TransformPoint(new Vector3(-.10f,0,0)));
                Check(Mathf.Abs(viewer.EffectiveOpacity-.15f)<.001f,"Opacity slider low endpoint reaches shader state");
                ((Action<Vector3>)Field(opacity,"Drag"))(chip.TransformPoint(new Vector3(.10f,0,0)));
                Check(viewer.Surface==SurfaceMode.Opaque,"Opacity slider high endpoint restores solid");
                var size=sliders[1];chip=((Component)Field(size,"Chip")).transform;
                ((Action<Vector3>)Field(size,"Drag"))(chip.TransformPoint(new Vector3(0,0,0)));
                Check(viewer.BodyHeight>AnatomyViewer.MinBodyHeight && viewer.BodyHeight<AnatomyViewer.MaxBodyHeight,"Size slider interpolates continuously");
                var mini=menu.PanelTransform.Find("Pick a body region");var collider=mini.GetComponent<MeshCollider>();
                Check(collider.sharedMesh.triangles.Length/3==30000,"Body preview retains complete selector geometry");
                bool hit=collider.Raycast(new Ray(mini.TransformPoint(new Vector3(0,.25f,-1)),mini.forward),out var info,1);
                Check(hit && !string.IsNullOrEmpty(AnatomyUiMeshes.BodyRegion(info.triangleIndex)),"Body preview picks a valid source region");
                foreach(var style in new[]{"Anatomy","Hologram","Vibrant","Density"})
                {bool found=false;foreach(var row in rows)if((string)Field(row,"Text")==style)found=true;Check(found,"Main panel retains "+style);}
                var beforePosition=menu.PanelTransform.root.position;var beforeRotation=menu.PanelTransform.root.rotation;
                var head=HeadRig.FindHeadCamera().transform;var oldHeadPosition=head.position;var oldHeadRotation=head.rotation;
                head.position+=new Vector3(.3f,.1f,.2f);head.rotation*=Quaternion.Euler(10,65,0);
                typeof(AnatomyWristMenu).GetMethod("TrackWrist",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(menu,null);
                Check(menu.PanelTransform.root.position==beforePosition && menu.PanelTransform.root.rotation==beforeRotation,"Panel does not translate or rotate with head motion");
                head.SetPositionAndRotation(oldHeadPosition,oldHeadRotation);
                Check(menu.AnchoredInSpace,"Panel starts pinned in world");
                Check(menu.PanelTransform.GetComponent<HoloPanel>().Size.x<=.43f,"Two-column panel is narrower");
                int volumes=0;foreach(var row in rows)if(Field(row,"Volume")!=null){volumes++;var action=(Action)Field(row,"Activate");if((string)Field(row,"Text")=="Vibrant"){action();Check(viewer.Coloring==ColorMode.Vibrant,"Touching 3D style volume changes anatomy palette");}}
                Check(volumes>=5,"3D styles and layer icons are actual input targets");
                var flags=BindingFlags.NonPublic|BindingFlags.Instance;
                foreach(var row in rows)if((string)Field(row,"Text")=="Bones")
                {
                    var icon=((Collider)Field(row,"Volume")).GetComponent<Renderer>().sharedMaterial;
                    foreach(var expected in new[]{AnatomyLayerState.Hidden,AnatomyLayerState.Active})
                    {
                        ((Action)Field(row,"Activate"))();
                        typeof(AnatomyWristMenu).GetMethod("UpdateDashboard",flags).Invoke(menu,null);
                        Check(viewer.LayerState(0)==expected && (expected==AnatomyLayerState.Active?icon.GetFloat("_Solid")==1:icon.GetFloat("_Solid")==0 && icon.GetFloat("_Alpha")==(expected==AnatomyLayerState.Context?.80f:.55f)),"3D layer input visibly reflects "+expected);
                    }
                }

                var hands=viewer.GetComponent<XrHands>();var hand=hands.RightAnchor;var hp=hand.position;var hq=hand.rotation;
                typeof(AnatomyWristMenu).GetMethod("StartPanelMove",flags).Invoke(menu,new object[]{menu.PanelTransform.position});
                hand.position+=new Vector3(.10f,.06f,-.12f);hand.rotation*=Quaternion.Euler(0,35,15);
                typeof(AnatomyWristMenu).GetMethod("MoveGrabbedPanel",flags).Invoke(menu,null);
                Check(Vector3.Distance(beforePosition,menu.PanelTransform.root.position)>.03f && Quaternion.Angle(beforeRotation,menu.PanelTransform.root.rotation)>30,"Grab translates and rotates the panel in 6DoF");
                typeof(AnatomyWristMenu).GetMethod("FinishPanelMove",flags).Invoke(menu,null);hand.SetPositionAndRotation(hp,hq);menu.PanelTransform.root.SetPositionAndRotation(beforePosition,beforeRotation);
                var rotate=typeof(AnatomyWristMenu).GetMethod("RotateMiniature",flags);float startYaw=viewer.Yaw;rotate.Invoke(menu,new object[]{725f});Check(Mathf.Abs(Mathf.DeltaAngle(viewer.Yaw,startYaw+5))<.01f,"Rotation passes two complete revolutions continuously");rotate.Invoke(menu,new object[]{-725f});
                viewer.PreviewRegionExplosion(.23f);Check(viewer.ExplosionPreviewActive&&viewer.BurstAmount==0&&viewer.GeometryReady,"Explosion previews without rebuilding meshes while dragging");viewer.CancelExplosionPreview();Check(!viewer.ExplosionPreviewActive,"Cancel restores committed explosion");

                int visibleRenderers=0;foreach(var r in menu.PanelTransform.GetComponentsInChildren<Renderer>())if(r.enabled)visibleRenderers++;
                Check(visibleRenderers<=18,"Panel backgrounds and labels are batched: "+visibleRenderers+" enabled renderers");
                foreach(var action in new[]{"Move panel","CLEAR SELECTION","Skeleton","SLIDE TO ROTATE","ANATOMY XR  /  ABOUT"})
                {bool found=false;foreach(var row in rows)if((string)Field(row,"Text")==action)found=true;Check(found,"Main panel exposes "+action);}
                foreach(var row in rows)Check((string)Field(row,"Text")!="PREV" && (string)Field(row,"Text")!="NEXT" && (string)Field(row,"Text")!="<" && (string)Field(row,"Text")!=">","No arrow or regional pagination");

                rows=(IList)typeof(AnatomyWristMenu).GetField("m_Rows",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(menu);
                foreach(var action in new[]{"ALL","INSIDE","SUPPORT","SOFT","SECTION","SAVE","RESTORE","HELP"})
                {bool found=false;foreach(var row in rows)if((string)Field(row,"Text")==action)found=true;Check(found,"Main panel directly exposes "+action);}
                foreach(var title in new[]{"Bones","Attachments","Joints","Muscles","Vessels","Lymph","Nerves","Organs","Skin","Skeleton","Breathing","Digestion","Senses","Urinary","Reproductive","Endocrine","Lymphatic","Circulation"})
                {bool found=false;foreach(var row in rows)if((string)Field(row,"Text")==title&&Field(row,"Volume")!=null)found=true;Check(found,"Direct 3D input: "+title);}
                var surfaces=menu.PanelTransform.Find("Batched panel surfaces").GetComponent<Renderer>().sharedMaterial;
                Check(surfaces.shader.name=="Holo/Glass"&&surfaces.IsKeywordEnabled("HOLO_BATCHED"),"Original glass shader renders buttons in one batch");
                checks+=AnatomyUsabilityValidation.Run(viewer,menu);
                viewer.ApplyLayerPreset(0);
                viewer.SetSurfaceOpacity(.20f);
                for(int i=0;i<viewer.SystemCount;i++)Check(viewer.LayerState(i)==AnatomyLayerState.Active,"Global opacity preserves active layer "+i);
                menu.ShowSources();
                oldPreference=PlayerPrefs.HasKey(Key)?PlayerPrefs.GetString(Key):null;
                viewer.SetColorMode(ColorMode.Vibrant);viewer.SetSurfaceOpacity(.42f);viewer.SetBodyHeight(.45f);
                stage=2;return false;
            }
            if(stage==2){viewer.SetRegionExplosion(.37f);Check(Mathf.Abs(viewer.BurstAmount-.37f)<.001f,"Ready geometry accepts saved explosion");stage=20;return false;}
            if(stage==20){viewer.SaveInspection();viewer.ResetAll();stage=3;return false;}
            if(stage==3){viewer.RestoreInspection();deadline=Time.realtimeSinceStartup+30;stage=4;return false;}
            if(stage==4)
            {
                if(Mathf.Abs(viewer.BurstAmount-.37f)>.001f){if(Time.realtimeSinceStartup>=deadline)throw new InvalidOperationException("Saved explosion restore timed out");return false;}
                Check(viewer.Coloring==ColorMode.Vibrant && Mathf.Abs(viewer.EffectiveOpacity-.42f)<.001f,"Saved appearance restores");
                Check(Mathf.Abs(viewer.BodyHeight-.45f)<.001f,"Saved scale restores");
                Check(Mathf.Abs(viewer.BurstAmount-.37f)<.001f,"Explosion supports continuous values, not quarter steps");
                if(oldPreference==null)PlayerPrefs.DeleteKey(Key);else PlayerPrefs.SetString(Key,oldPreference);PlayerPrefs.Save();
                viewer.ResetAll();menu.ShowSources();due=Time.frameCount+12;stage=5;return false;
            }
            if(stage==5)
            {
                var batched=menu.PanelTransform.Find("Batched 3D anatomy icons").GetComponent<Renderer>().sharedMaterial;
                Check(batched.GetFloat("_Alpha")==1 && batched.GetFloat("_Solid")==1,"Icon batch never multiplies per-layer opacity a second time");
                var arrow=menu.PanelTransform.Find("3D next anatomy");
                Check(arrow!=null && arrow.GetComponent<MeshCollider>()!=null,"Visible 3D dataset arrow is a pick target");
                var rows=(IList)typeof(AnatomyWristMenu).GetField("m_Rows",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(menu);
                foreach(var row in rows)Check((string)Field(row,"Text")!="Adult anatomy" && (string)Field(row,"Text")!="Fetal brain time","No separate dataset tabs");
                AnatomyUsabilityValidation.CapturePanel(menu.PanelTransform,"light-panel");
                typeof(AnatomyWristMenu).GetMethod("CyclePanelTheme",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(menu,null);
                stage=51;due=Time.frameCount+15;return false;
            }
            if(stage==51)
            {
                AnatomyUsabilityValidation.CapturePanel(menu.PanelTransform,"dark-panel-on-daylight");
                AnatomyUsabilityValidation.CapturePanel(menu.PanelTransform,"dark-panel-at-night",false);
                var hands=viewer.GetComponent<XrHands>();hands.enabled=false;
                typeof(XrHands).GetField("m_Armed",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(hands,true);
                // Set neutral tracked controller frames for the headless hand-menu capture.
                var hand=new XrHands.HandState{Tracked=true,Source=HandSource.Controller,Position=new Vector3(-.2f,1,.6f),Rotation=Quaternion.identity,AimRotation=Quaternion.identity};
                typeof(XrHands).GetMethod("ApplyFrame",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(hands,new object[]{hand,hand,true});
                menu.ToggleQuickPalette();stage=52;due=Time.frameCount+15;return false;
            }
            if(stage==52)
            {
                var quick=(HoloPanel)typeof(AnatomyWristMenu).GetField("m_QuickPanel",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(menu);
                Check(menu.QuickPaletteVisible,"Hand menu remains open for neutral tracked hands");
                AnatomyUsabilityValidation.CapturePanel(quick.transform,"hand-palette");
                menu.ToggleQuickPalette();viewer.GetComponent<XrHands>().enabled=true;
                typeof(AnatomyWristMenu).GetMethod("CyclePanelTheme",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(menu,null);
                viewer.SelectOnGuide("left-forearm");viewer.SelectOnGuide("left-elbow");viewer.SelectOnGuide("left-upper-arm");
                Check(viewer.GuideSelection.Length==4,"Rapid taps queue all four region selections");
                viewer.SelectOnGuide("right-hand");
                Check(viewer.GuideSelection.Length==4 && Array.IndexOf(viewer.GuideSelection,"right-hand")<0,"Fifth region leaves the four selected regions intact");
                deadline=Time.realtimeSinceStartup+60;stage=6;return false;
            }
            if(stage==6)
            {
                if(viewer.RegionKey!="left-hand+left-forearm+left-elbow+left-upper-arm")
                {Check(Time.realtimeSinceStartup<deadline,"Four-region selection finishes loading");return false;}
                Check(viewer.SelectedRegions.Length==4 && viewer.GeometryReady,"All four selected regions are loaded together");
                viewer.SelectOnGuide("left-upper-arm");stage=7;return false;
            }
            if(stage==7)
            {
                if(viewer.RegionKey!="left-hand+left-forearm+left-elbow")return false;
                Check(viewer.SelectedRegions.Length==3,"Selected region toggles off without losing other regions");
                viewer.ClearRegionSelection();stage=8;return false;
            }
            if(stage==8)
            {
                Check(viewer.RegionKey=="overview" && viewer.GuideSelection.Length==0,"Clear selection returns to overview");
                viewer.SelectOnGuide("left-hand");viewer.ClearRegionSelection();stage=9;return false;
            }
            if(stage==9)
            {
                if(viewer.RegionLoading||viewer.RegionKey!="overview")return false;
                Check(viewer.GuideSelection.Length==0,"Clear cancels a queued region selection");
                menu.ShowSources();due=Time.frameCount+15;stage=10;return false;
            }
            if(stage==10){viewer.OpenRegion("abdomen-volume");stage=11;return false;}
            if(stage==11||stage==13||stage==15)
            {
                Check(!viewer.RegionNavigation&&viewer.SystemCount>0,"Full-depth torso selection loads detail");
                for(int i=0;i<viewer.SystemCount;i++)if(AnatomyFunction.SourceIndex(viewer.SystemAt(i).SystemName)==8)
                    Check(!viewer.SystemAt(i).RegionCropped,"Visceral meshes remain whole in torso selections");
                viewer.ApplyLayerPreset(1);viewer.SetColorMode(ColorMode.Solid);due=Time.frameCount+20;stage++;return false;
            }
            if(stage==12||stage==14||stage==16)
            {
                string key=viewer.RegionKey;
                AnatomyStoreCapture.Render(viewer,Path.Combine(Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE"),key+".png"),1100,1000,false,false);
                viewer.SetSurfaceOpacity(.65f);
                AnatomyStoreCapture.Render(viewer,Path.Combine(Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE"),key+"-see-through.png"),1100,1000,false,false);
                File.AppendAllText(Path.Combine(Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE"),"torso-counts.txt"),key+" inside-preset triangles "+viewer.VisibleTriangleCount+"\n");
                if(stage==12){viewer.OpenRegion("chest-volume");stage=13;return false;}
                if(stage==14){viewer.OpenRegion("pelvis-volume");stage=15;return false;}
                viewer.ShowBodyOverview();stage=17;return false;
            }
            done=true;
            File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE"),"dashboard-validation.json"),"{\"passed\":true,\"checks\":"+checks+",\"physicalQuestTested\":false}");
            Debug.Log("[AnatomyDashboardValidation] PASS "+checks);return true;
        }
    }
}
