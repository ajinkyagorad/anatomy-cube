#if ANATOMY_USB_AUTOMATION
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.Universal;
namespace Anatomy
{
    internal sealed class UsbControlRegistry
    {
        readonly List<WristRow> previous=new List<WristRow>();readonly Dictionary<string,WristRow> byId=new Dictionary<string,WristRow>();int generation;
        internal List<UsbControl> Observe(AnatomyWristMenu menu)
        {
            var output=new List<UsbControl>();if(menu==null)return output;var rows=menu.UsbRows;
            bool same=rows.Count==previous.Count;for(int i=0;same&&i<rows.Count;i++)same=ReferenceEquals(rows[i],previous[i]);
            if(!same){generation++;byId.Clear();previous.Clear();previous.AddRange(rows);for(int i=0;i<rows.Count&&i<512;i++)byId.Add("c"+generation+"_"+i,rows[i]);}
            foreach(var pair in byId)
            {
                var row=pair.Value;var volume=Volume(menu,row);bool active=volume!=null&&volume.enabled&&volume.gameObject.activeInHierarchy;
                bool guide=IsBodyGuide(volume,row);
                output.Add(new UsbControl{id=pair.Key,label=Label(row,volume),kind=guide?"body_guide":row.Drag!=null?"slider":row.Text!=null&&row.Text.Contains("topic:")?"topic_arrow":"button",active=active,available=active&&menu.UsbRowAvailable(row),requires_loaded=row.RequiresLoadedAnatomy,on=row.IsOn?.Invoke()??false,center=active?volume.bounds.center:Vector3.zero,size=active?volume.bounds.size:Vector3.zero,supports_value=row.Drag!=null&&!row.PinchGrab});
            }
            return output;
        }
        static bool IsBodyGuide(Collider collider,WristRow row)
        {
            if(collider==null)return false;
            // Adult guide has an explicit component; Movement uses explicit row metadata and the source mesh reference.
            if(collider.GetComponent<AnatomySelectionGuide>()!=null||collider.GetComponentInParent<AnatomySelectionGuide>()!=null)return true;
            return row.Text=="Pick a body region"&&collider is MeshCollider mesh&&ReferenceEquals(mesh.sharedMesh,AnatomyUiMeshes.Body);
        }
        static string Label(WristRow row,Collider collider)
        {
            if(!string.IsNullOrEmpty(row.Text))return Trim(row.Text,96);
            if(row.Chip!=null)foreach(var text in row.Chip.GetComponentsInChildren<TMPro.TMP_Text>(true))
                if(text.enabled&&text.gameObject.activeInHierarchy&&!string.IsNullOrEmpty(text.text))return Trim(text.text,96);
            return collider!=null?Trim(collider.name,96):"";
        }
        static string Trim(string value,int max)=>value==null?"":value.Length>max?value.Substring(0,max):value;
        static Collider Volume(AnatomyWristMenu menu,WristRow row)
        {
            if(row.Volume!=null&&row.Volume.enabled&&row.Volume.gameObject.activeInHierarchy)return row.Volume;
            if(menu.PanelTransform!=null)foreach(var tag in menu.PanelTransform.GetComponentsInChildren<WristRowTag>(true))
                if(ReferenceEquals(tag.Row,row)){var c=tag.GetComponent<Collider>();if(c!=null&&c.enabled&&c.gameObject.activeInHierarchy)return c;}
            return null;
        }
        internal UsbRayProof Activate(AnatomyViewer viewer,AnatomyWristMenu menu,UsbRequest request)
        {
            if(request.control_id==null||!byId.TryGetValue(request.control_id,out var row))throw new InvalidOperationException("unobserved_control_id");
            Observe(menu);if(!byId.TryGetValue(request.control_id,out var current)||!ReferenceEquals(current,row))throw new InvalidOperationException("stale_control_id");
            var collider=Volume(menu,row);if(collider==null||!menu.UsbRowAvailable(row))throw new InvalidOperationException("control_not_active_or_ready");
            if(row.PinchGrab)throw new InvalidOperationException("panel_drag_not_exposed");
            if(row.Text=="EXIT"||row.Text=="QUIT")throw new InvalidOperationException("lifecycle_control_not_exposed");
            if(request.hasValue&&(request.value<0||request.value>1))throw new InvalidOperationException("control_value_range");
            if(request.hasValue&&row.Drag==null)throw new InvalidOperationException("control_has_no_value");
            if(row.Drag!=null&&!request.hasValue)throw new InvalidOperationException("slider_requires_value");
            var point=collider.bounds.center;var direction=menu.PanelTransform.forward;var origin=point-direction*.14f;
            if(request.hasValue&&row.Chip!=null){point=row.Chip.transform.TransformPoint(new Vector3(Mathf.Lerp(-row.Size.x*.5f+.010f,row.Size.x*.5f-.010f,request.value),0,-.006f));origin=point-direction*.14f;}
            Physics.SyncTransforms();UsbRayProof proof=null;
            if(string.IsNullOrEmpty(request.part)&&collider.Raycast(new Ray(origin,direction),out var hit,.28f))proof=viewer.UsbProbeRow(row,origin,direction);
            if(proof==null&&collider is MeshCollider meshCollider&&meshCollider.sharedMesh!=null)
            {
                var vertices=meshCollider.sharedMesh.vertices;var indices=meshCollider.sharedMesh.triangles;int count=indices.Length/3;
                bool guide=IsBodyGuide(collider,row);int stride=guide?1:Mathf.Max(1,count/64);int attempted=0;
                for(int triangle=0;triangle<count&&proof==null;triangle+=stride)
                {
                    if(guide){if(string.IsNullOrEmpty(request.part)||AnatomyUiMeshes.BodyRegion(triangle)!=request.part)continue;}
                    if(++attempted>128)break;
                    int at=triangle*3;var a=vertices[indices[at]];var b=vertices[indices[at+1]];var c=vertices[indices[at+2]];
                    var center=collider.transform.TransformPoint((a+b+c)/3);var normal=collider.transform.TransformDirection(Vector3.Cross(b-a,c-a).normalized);
                    for(int side=-1;side<=1&&proof==null;side+=2)
                    {
                        var start=center+normal*.08f*side;var ray=-normal*side;
                        if(!collider.Raycast(new Ray(start,ray),out hit,.16f))continue;
                        if(guide&&AnatomyUiMeshes.BodyRegion(hit.triangleIndex)!=request.part)continue;
                        var probe=viewer.UsbProbeRow(row,start,ray);
                        if(probe!=null&&(!guide||AnatomyUiMeshes.BodyRegion(probe.triangle)==request.part))proof=probe;
                    }
                }
            }
            if(proof==null)throw new InvalidOperationException("shared_picker_did_not_resolve_observed_control");
            // Repeat the checked ray immediately and invoke only the existing gated action.
            if(!viewer.UsbInvokeCheckedRow(menu,row,proof,request.hasValue,request.value))throw new InvalidOperationException("control_changed_before_activation");
            proof.target=request.control_id;return proof;
        }
    }
    public partial class AnatomyWristMenu
    {
        bool usbMenuSaved,usbPreviousForce;
        internal List<WristRow> UsbRows=>m_Rows;
        internal bool UsbRowAvailable(WristRow row)=>RowAvailable(row);
        internal void UsbShowMenu(string page)
        {
            if(!usbMenuSaved){usbMenuSaved=true;usbPreviousForce=ForceVisible;}
            ForceVisible=true;
            switch(page){case "main":ShowSources();break;case "help":ShowControls();break;case "about":ShowAbout();break;default:throw new InvalidOperationException("unknown_menu_page");}
        }
        internal void UsbRestoreMenu(){if(usbMenuSaved){ForceVisible=usbPreviousForce;usbMenuSaved=false;}}
        internal void UsbActivateRow(WristRow row,bool withValue,Vector3 worldPoint)
        {
            if(!RowAvailable(row))throw new InvalidOperationException("control_unavailable");
            if(withValue){row.Drag?.Invoke(worldPoint);row.Released?.Invoke();}
            else Activate(row);
        }
    }
    public partial class AnatomyViewer
    {
        UniversalRenderPipelineAsset usbRasterAsset;bool usbRasterSaved;
        float usbRasterScale;int usbRasterMsaa;string usbRasterRegion;
        internal void UsbSetRasterProbe(float scale,int msaa)
        {
            if((scale!=1f&&scale!=.5f)||(msaa!=4&&msaa!=1))throw new InvalidOperationException("fixed_raster_probe_values_only");
            if(LearningMode!=AnatomyLearningMode.AdultAnatomy||NavigationBusy||!GeometryReady||m_Slots.Count==0)throw new InvalidOperationException("loaded_adult_atlas_required");
            var asset=UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if(asset==null)throw new InvalidOperationException("current_urp_asset_required");
            if(usbRasterSaved&&usbRasterAsset!=asset)throw new InvalidOperationException("render_pipeline_binding_changed");
            if(!usbRasterSaved){usbRasterAsset=asset;usbRasterScale=asset.renderScale;usbRasterMsaa=asset.msaaSampleCount;usbRasterRegion=RegionKey;usbRasterSaved=true;}
            // Runtime asset properties only. No asset serialization, quality/global/device setter.
            asset.renderScale=scale;asset.msaaSampleCount=msaa;
        }
        internal bool UsbMaintainRasterProbe()
        {
            if(!usbRasterSaved)return false;
            if(LearningMode==AnatomyLearningMode.AdultAnatomy&&!NavigationBusy&&GeometryReady&&RegionKey==usbRasterRegion&&UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline==usbRasterAsset)return false;
            UsbRestoreRasterProbe();return true;
        }
        internal void UsbRestoreRasterProbe()
        {
            if(!usbRasterSaved)return;
            if(usbRasterAsset!=null){usbRasterAsset.renderScale=usbRasterScale;usbRasterAsset.msaaSampleCount=usbRasterMsaa;}
            usbRasterSaved=false;usbRasterAsset=null;usbRasterRegion=null;
        }
        const string UsbShaderReferenceKeyword="ANATOMY_FRAGMENT_REFERENCE";
        readonly Dictionary<Material,bool> usbShaderPrevious=new Dictionary<Material,bool>();
        bool usbShaderReferenceSaved,usbShaderReferenceEnabled;string usbShaderReferenceRegion;
        internal void UsbSetShaderReference(bool enabled)
        {
            if(LearningMode!=AnatomyLearningMode.AdultAnatomy||NavigationBusy||!GeometryReady||m_Slots.Count==0)throw new InvalidOperationException("loaded_adult_atlas_required");
            var targets=new List<Material>();
            foreach(var slot in m_Slots)
            {
                var material=slot.Material;
                if(material==null||material.shader==null||material.shader.name!="Anatomy/Structure"||slot.Renderer==null||slot.Renderer.sharedMaterial!=material)throw new InvalidOperationException("adult_atlas_material_binding_changed");
                if(!material.shader.keywordSpace.FindKeyword(UsbShaderReferenceKeyword).isValid)throw new InvalidOperationException("reference_shader_keyword_unavailable");
                if(!targets.Contains(material))targets.Add(material);
            }
            if(!usbShaderReferenceSaved){usbShaderReferenceRegion=RegionKey;usbShaderReferenceSaved=true;}
            foreach(var material in targets)
            {
                if(!usbShaderPrevious.ContainsKey(material))usbShaderPrevious.Add(material,material.IsKeywordEnabled(UsbShaderReferenceKeyword));
                if(enabled)material.EnableKeyword(UsbShaderReferenceKeyword);else material.DisableKeyword(UsbShaderReferenceKeyword);
            }
            usbShaderReferenceEnabled=enabled;
        }
        internal bool UsbMaintainShaderReference()
        {
            if(!usbShaderReferenceSaved)return false;
            if(LearningMode==AnatomyLearningMode.AdultAnatomy&&!NavigationBusy&&GeometryReady&&RegionKey==usbShaderReferenceRegion)return false;
            UsbRestoreShaderReference();return true;
        }
        internal void UsbRestoreShaderReference()
        {
            if(!usbShaderReferenceSaved)return;
            foreach(var prior in usbShaderPrevious)if(prior.Key!=null)
            {if(prior.Value)prior.Key.EnableKeyword(UsbShaderReferenceKeyword);else prior.Key.DisableKeyword(UsbShaderReferenceKeyword);}
            usbShaderPrevious.Clear();usbShaderReferenceSaved=false;usbShaderReferenceEnabled=false;usbShaderReferenceRegion=null;
        }
        bool usbPreviewSaved;bool usbPreviousAnchored;Vector3 usbPreviousPosition,usbPreviousAnchorPosition,usbPreviousAnchorForward;Quaternion usbPreviousRotation;
        static readonly MethodInfo UsbApplyFrameMethod=typeof(XrHands).GetMethod("ApplyFrame",BindingFlags.Instance|BindingFlags.NonPublic);
        static XrHands.HandState UsbNeutral()=>new XrHands.HandState{Tracked=true,Source=HandSource.Controller,Rotation=Quaternion.identity,AimRotation=Quaternion.identity};
        internal UsbRayProof UsbProbeRow(WristRow row,Vector3 origin,Vector3 direction)
        {
            UsbRayProof proof=null;
            UsbWithRay(origin,direction,()=>{var pick=Pick;if(pick.Row!=null&&ReferenceEquals(pick.Row.Row,row))proof=new UsbRayProof{resolved=true,synthetic_pointer_probe=true,origin=origin,direction=direction,triangle=pick.Triangle};});
            return proof;
        }
        internal bool UsbInvokeCheckedRow(AnatomyWristMenu menu,WristRow row,UsbRayProof proof,bool withValue,float value)
        {
            bool invoked=false;
            UsbWithRay(proof.origin,proof.direction,()=>
            {
                var pick=Pick;if(pick.Row==null||!ReferenceEquals(pick.Row.Row,row)||!menu.UsbRowAvailable(row))return;
                Vector3 point=pick.Point;
                if(withValue)point=row.Chip.transform.TransformPoint(new Vector3(Mathf.Lerp(-row.Size.x*.5f+.010f,row.Size.x*.5f-.010f,value),0,-.006f));
                menu.UsbActivateRow(row,withValue,point);invoked=true;
            });return invoked;
        }
        void UsbWithRay(Vector3 origin,Vector3 direction,Action observe)
        {
            if(m_Hands==null||m_Hands.RightAim==null||m_Hands.RightAim.parent==null||UsbApplyFrameMethod==null)throw new InvalidOperationException("shared_input_adapter_not_ready");
            var left=m_Hands.Left;var right=m_Hands.Right;bool enabled=m_Hands.enabled;bool preferred=m_Hands.InteractionLeft;
            try
            {
                m_Hands.enabled=false;var neutral=UsbNeutral();
                UsbApplyFrameMethod.Invoke(m_Hands,new object[]{neutral,neutral,true});UsbApplyFrameMethod.Invoke(m_Hands,new object[]{neutral,neutral,true});m_Hands.PreferInteractionHand(false);
                var aim=UsbNeutral();aim.AimOrigin=m_Hands.RightAim.parent.InverseTransformPoint(origin);aim.AimRotation=Quaternion.Inverse(m_Hands.RightAim.parent.rotation)*Quaternion.LookRotation(direction);
                UsbApplyFrameMethod.Invoke(m_Hands,new object[]{neutral,aim,true});InvalidatePick();observe();
            }
            finally
            {
                // No OpenXR focus is changed. Restore/disarm so debug probing cannot manufacture a physical press.
                UsbApplyFrameMethod.Invoke(m_Hands,new object[]{left,right,false});m_Hands.PreferInteractionHand(preferred);m_Hands.enabled=enabled;InvalidatePick();
            }
        }
        internal void UsbPreviewPose(float distance)
        {
            if(m_Root==null)throw new InvalidOperationException("body_root_not_ready");var camera=HeadRig.FindHeadCamera();if(camera==null)throw new InvalidOperationException("head_camera_unavailable");
            var forward=HeadRig.FlatForward(camera.transform);var position=camera.transform.position+camera.transform.forward*distance;
            if(!float.IsFinite(position.x)||!float.IsFinite(position.y)||!float.IsFinite(position.z))throw new InvalidOperationException("invalid_preview_camera_pose");
            if(!usbPreviewSaved){usbPreviewSaved=true;usbPreviousAnchored=m_Anchored;usbPreviousPosition=m_Root.position;usbPreviousRotation=m_Root.rotation;usbPreviousAnchorPosition=m_AnchorPos;usbPreviousAnchorForward=m_AnchorFwd;}
            m_Anchored=true;
            SetBodyPose(position,Quaternion.LookRotation(-forward,Vector3.up));RefreshAdultSelectionVisibility();
        }
        internal void UsbRestorePreviewPose()
        {
            if(!usbPreviewSaved)return;usbPreviewSaved=false;
            if(m_Root!=null){SetBodyPose(usbPreviousPosition,usbPreviousRotation);m_AnchorPos=usbPreviousAnchorPosition;m_AnchorFwd=usbPreviousAnchorForward;m_Anchored=usbPreviousAnchored;RefreshAdultSelectionVisibility();}
        }
        internal void UsbSelectPart(string key)
        {
            if(NavigationBusy||LearningMode!=AnatomyLearningMode.AdultAnatomy||RegionCatalog==null)throw new InvalidOperationException("adult_catalogue_not_ready");
            foreach(var part in RegionCatalog.regions)if(part.key==key&&(part.children==null||part.children.Length==0)){_=OpenRegionAsync(key);return;}
            throw new InvalidOperationException("unknown_observed_part");
        }
        internal void UsbMotion(int index,bool withAngle,float degrees)
        {
            if(NavigationBusy||!MovementActive||index<0||index>=AnatomyMovementBodyView.Motions.Length)throw new InvalidOperationException("movement_motion_unavailable");
            SelectMovementMotion(index);if(withAngle)SetMovementMotionDegrees(degrees);
        }
        internal void UsbAngle(float degrees,bool provided)
        {if(!provided||NavigationBusy||!MovementActive||SelectedMovementMotion<0||MovementMuscleLessonActive)throw new InvalidOperationException("kinematic_angle_unavailable");SetMovementMotionDegrees(degrees);}
        internal void UsbPlay(float value,bool provided)
        {if(!provided||(value!=0&&value!=1)||NavigationBusy||!MovementActive||(SelectedMovementMotion<0&&!MovementMuscleLessonActive))throw new InvalidOperationException("movement_play_unavailable");if(MovementPaused==(value==1))ToggleMovementPause();}
        internal Texture2D UsbCaptureScene(int width,int height)
        {
            if(width<256||width>2048||height<256||height>2048)throw new InvalidOperationException("scene_capture_resolution_limit");
            var source=HeadRig.FindHeadCamera();if(source==null)throw new InvalidOperationException("head_camera_unavailable");
            var go=new GameObject("Private offscreen debug camera");var camera=go.AddComponent<Camera>();var target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32);var old=RenderTexture.active;Texture2D image=null;
            try
            {
                camera.CopyFrom(source);camera.enabled=false;camera.stereoTargetEye=StereoTargetEyeMask.None;camera.targetTexture=target;camera.transform.SetPositionAndRotation(source.transform.position,source.transform.rotation);
                camera.aspect=(float)width/height;camera.ResetProjectionMatrix();camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.03f,.04f,.05f,1);camera.Render();
                RenderTexture.active=target;image=new Texture2D(width,height,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply(false);return image;
            }
            catch{if(image!=null)Destroy(image);throw;}
            finally{RenderTexture.active=old;RenderTexture.ReleaseTemporary(target);Destroy(go);}
        }
        internal UsbSnapshot UsbSnapshot(List<UsbControl> observed)
        {
            var state=new UsbSnapshot{topic=LearningMode.ToString(),requested_topic=RequestedLearningMode?.ToString()??"",region=RegionKey,navigation_status=NavigationStatus,navigation_error=NavigationError,head_reason=m_Pose.Reason,navigation_busy=NavigationBusy,region_loading=RegionLoading,geometry_ready=GeometryReady,adult_pending=AdultSelectionPending,anchored=m_Anchored,debug_placement=usbPreviewSaved,body_active=m_Root!=null&&m_Root.gameObject.activeInHierarchy,body_active_self=m_Root!=null&&m_Root.gameObject.activeSelf,systems=SystemCount,reported_triangles=VisibleTriangleCount,opacity=EffectiveOpacity,body_height=BodyHeight,motion=SelectedMovementMotion,motion_degrees=MovementMotionDegrees,movement_active=MovementActive,movement_paused=MovementPaused,input_focused=m_Hands!=null&&m_Hands.HasInputFocus,body_position=m_Root!=null?m_Root.position:Vector3.zero,body_scale=m_Root!=null?m_Root.localScale:Vector3.zero,controls=observed,shader_reference_saved=usbShaderReferenceSaved,shader_reference_enabled=usbShaderReferenceEnabled,shader_reference_materials=usbShaderPrevious.Count};
            var urp=UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            state.raster_probe_saved=usbRasterSaved;state.raster_probe_original_scale=usbRasterScale;state.raster_probe_original_msaa=usbRasterMsaa;
            if(urp!=null){state.urp_render_scale=urp.renderScale;state.urp_msaa_samples=urp.msaaSampleCount;}
            if(m_Root!=null)UsbRenderTree(m_Root,"Body",state);var menu=GetComponent<AnatomyWristMenu>();if(menu!=null&&menu.PanelTransform!=null)UsbRenderTree(menu.PanelTransform,"Menu",state);return state;
        }
        static string UsbPath(Transform item,Transform root,string role)
        {
            string value=item.name;var parent=item.parent;int depth=0;
            while(parent!=null&&parent!=root&&depth++<12){value=parent.name+"/"+value;parent=parent.parent;}
            return role+"/"+value;
        }
        static void UsbRenderTree(Transform root,string role,UsbSnapshot state)
        {
            foreach(var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if(state.hierarchy.Count>=256)break;if(renderer==null)continue;
                Mesh mesh=null;
                if(renderer is SkinnedMeshRenderer skin)mesh=skin.sharedMesh;
                else{var filter=renderer.GetComponent<MeshFilter>();if(filter!=null)mesh=filter.sharedMesh;}
                int triangles=0;long indices=0;
                if(mesh!=null)for(int s=0;s<mesh.subMeshCount&&s<16;s++){long count=mesh.GetIndexCount(s);indices+=count;triangles+=(int)(count/3);}
                bool active=renderer.gameObject.activeInHierarchy&&renderer.enabled;var bounds=renderer.bounds;
                bool finite=float.IsFinite(bounds.center.x)&&float.IsFinite(bounds.center.y)&&float.IsFinite(bounds.center.z)&&float.IsFinite(bounds.size.x)&&float.IsFinite(bounds.size.y)&&float.IsFinite(bounds.size.z);
                var material=renderer.sharedMaterial;var shader=material!=null?material.shader:null;var render=new UsbRender{path=UsbPath(renderer.transform,root,role),kind=renderer.GetType().Name,active=renderer.gameObject.activeInHierarchy,enabled=renderer.enabled,visible=renderer.isVisible,bounds_finite=finite,triangles=triangles,shader=shader!=null?shader.name:"",shader_supported=shader!=null&&shader.isSupported,queue=material!=null?material.renderQueue:0,center=finite?bounds.center:Vector3.zero,size=finite?bounds.size:Vector3.zero,vertices=mesh!=null?mesh.vertexCount:0,indices=indices};
                var materials=renderer.sharedMaterials;
                for(int m=0;m<materials.Length&&m<8;m++)
                {
                    var item=materials[m];if(item==null)continue;var itemShader=item.shader;
                    var info=new UsbMaterial{name=item.name,shader=itemShader!=null?itemShader.name:"",queue=item.renderQueue,passes=item.passCount,has_alpha=item.HasProperty("_Alpha"),has_zwrite=item.HasProperty("_ZWrite"),has_cull=item.HasProperty("_Cull"),reference_keyword_enabled=item.IsKeywordEnabled(UsbShaderReferenceKeyword),reference_keyword_valid=itemShader!=null&&itemShader.keywordSpace.FindKeyword(UsbShaderReferenceKeyword).isValid};
                    if(info.has_alpha)info.alpha=item.GetFloat("_Alpha");if(info.has_zwrite)info.zwrite=item.GetFloat("_ZWrite");if(info.has_cull)info.cull=item.GetFloat("_Cull");
                    info.has_solid=item.HasProperty("_Solid");info.has_context=item.HasProperty("_Context");info.has_isolate=item.HasProperty("_IsolateId");info.has_srcblend=item.HasProperty("_SrcBlend");info.has_dstblend=item.HasProperty("_DstBlend");info.has_softedges=item.HasProperty("_SoftEdges");
                    if(info.has_solid)info.solid=item.GetFloat("_Solid");if(info.has_context)info.context=item.GetFloat("_Context");if(info.has_isolate)info.isolate=item.GetFloat("_IsolateId");if(info.has_srcblend)info.srcblend=item.GetFloat("_SrcBlend");if(info.has_dstblend)info.dstblend=item.GetFloat("_DstBlend");if(info.has_softedges)info.softedges=item.GetFloat("_SoftEdges");
                    var keywords=item.shaderKeywords;for(int k=0;k<keywords.Length&&k<64;k++)info.keywords.Add(keywords[k]);
                    render.materials.Add(info);
                }
                state.hierarchy.Add(render);
                if(active){state.active_triangles+=triangles;state.renderers++;if(renderer.isVisible)state.visible_triangles+=triangles;}
            }
        }
    }
}
#endif
