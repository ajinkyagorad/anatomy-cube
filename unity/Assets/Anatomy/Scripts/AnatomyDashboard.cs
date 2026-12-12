using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
namespace Anatomy
{
    public partial class AnatomyWristMenu
    {
        const float DashboardWidth=.42f, DashboardHeight=.68f;
        readonly List<Action> m_DashboardRefresh = new List<Action>();
        WristRow m_DragRow;
        bool m_DragPoke;
        int m_RegionGroup;
        bool m_FunctionalLayers;
        float m_ExplosionChoice, m_QueuedExplosion=-1;
        Transform m_MiniBody;
        Material m_MiniMaterial;
        string[] m_GroupKeys = { "overview", "head-neck", "torso", "left-arm", "right-arm", "left-leg", "right-leg" };
        readonly string[] m_GroupNames = { "All regions", "Head and neck", "Torso and pelvis", "Left arm", "Right arm", "Left leg", "Right leg" };

        WristRow DashboardButton(string text,float x,float y,float width,Action action,Func<bool> on=null,bool requiresLoaded=false)
        {
            AddRow(text,new Vector2(x,y),new Vector2(width,.022f),action,on??(()=>false),toggle:on!=null,mark:false);
            var row=m_Rows[m_Rows.Count-1];row.Choice=true;row.RequiresLoadedAnatomy=requiresLoaded;return row;
        }

        static void FitDashboardRowLabel(WristRow row,float minimum=5.5f,float maximum=10.5f)
        {
            var label=row.Label;float scale=label.transform.localScale.x;
            label.alignment=TextAlignmentOptions.Center;
            label.rectTransform.pivot=new Vector2(.5f,.5f);
            label.transform.localPosition=new Vector3(0,0,-.004f);
            label.rectTransform.sizeDelta=new Vector2(
                Mathf.Max(.01f,row.Size.x-.006f)/scale,Mathf.Max(.01f,row.Size.y-.002f)/scale);
            label.enableWordWrapping=false;label.enableAutoSizing=true;
            label.fontSizeMin=minimum;label.fontSizeMax=maximum;
            label.overflowMode=TextOverflowModes.Ellipsis;
        }
        void Caption(string text,float x,float y,float width)
        {
            var label=HoloFactory.Label(m_Panel.transform,text,new Vector3(x,y,-.006f),.009f,
                PanelInk,TextAlignmentOptions.Center,new Vector2(width,.025f));
            label.enableAutoSizing=true;label.fontSizeMin=5f;label.fontSizeMax=9f;
            label.enableWordWrapping=false;label.overflowMode=TextOverflowModes.Ellipsis;
        }
        HoloPalette NeutralPanelPalette => new HoloPalette(PanelGlass.Fill,PanelGlass.Tint,PanelGlass.Edge,Color.white);
        static Color PanelInk => PanelGlass.Ink;
        int SourceLayer(int source)
        {
            if(m_Viewer.RegionNavigation||m_Viewer.LearningMode!=AnatomyLearningMode.AdultAnatomy)return -1;
            for(int i=0;i<m_Viewer.SystemCount;i++)
                if(AnatomyFunction.SourceIndex(m_Viewer.SystemAt(i).SystemName)==source)return i;
            return -1;
        }
        int m_PaletteOffset;
        float m_MiniYaw=180;
        void BuildDashboard()
        {
            EnsureRoot();if(m_Viewer.GetComponent<AnatomyProfileState>()==null)m_Viewer.gameObject.AddComponent<AnatomyProfileState>();m_DashboardRefresh.Clear();m_ExplosionChoice=m_Viewer.BurstAmount;
            if(m_MiniMaterial!=null)Destroy(m_MiniMaterial);m_MiniBody=null;
            m_PanelHeight=DashboardHeight;
            m_Panel=HoloFactory.Panel(m_Root,"Anatomy glass dock",Vector3.zero,new Vector2(DashboardWidth,DashboardHeight),NeutralPanelPalette);
            m_Panel.Padding=.012f;BlockThroughShots(new Vector2(DashboardWidth,DashboardHeight));
            var titleRow=DashboardButton("ANATOMY — CORPUS ATLAS XR  |  GRAB TO MOVE",0,.308f,.24f,()=>{});
            FitDashboardRowLabel(titleRow);titleRow.PinchGrab=true;titleRow.Drag=StartPanelMove;titleRow.Released=FinishPanelMove;
            m_Title=titleRow.Label;m_Title.gameObject.AddComponent<AnatomyLiveLabel>();
            string lastNavigationStatus=null;
            m_DashboardRefresh.Add(()=>{
                string status=m_Viewer.NavigationStatus;if(status==lastNavigationStatus)return;
                lastNavigationStatus=status;m_Title.text=string.IsNullOrEmpty(status)?"ANATOMY — CORPUS ATLAS XR  |  GRAB TO MOVE":status;
            });
            var tools=DashboardButton("TOOLS",-.158f,.308f,.056f,ShowTools);FitDashboardRowLabel(tools);
            var about=DashboardButton("ABOUT",.158f,.308f,.048f,ShowAbout);FitDashboardRowLabel(about);

            // Render Mode Bar: Anatomy (Solid PBR), Wireframe, X-Ray Ghost, Vibrant, Density
            string[] renderNames={"Anatomy","Wireframe","X-Ray","Vibrant","Density"};
            Action[] renderActions={
                ()=>{m_Viewer.SetWireframeMode(false);m_Viewer.SetSurfaceMode(SurfaceMode.Opaque);m_Viewer.SetColorMode(ColorMode.Solid);},
                ()=>m_Viewer.ToggleWireframeMode(),
                ()=>{if(m_Viewer.IsXRayGhostMode)m_Viewer.SetSurfaceMode(SurfaceMode.Opaque);else m_Viewer.SetXRayGhostMode();},
                ()=>{m_Viewer.SetWireframeMode(false);m_Viewer.SetColorMode(ColorMode.Vibrant);},
                ()=>{m_Viewer.SetWireframeMode(false);m_Viewer.SetColorMode(ColorMode.Density);}
            };
            Func<bool>[] renderOn={
                ()=>!m_Viewer.WireframeMode&&!m_Viewer.IsXRayGhostMode&&m_Viewer.Coloring==ColorMode.Solid,
                ()=>m_Viewer.WireframeMode,
                ()=>m_Viewer.IsXRayGhostMode,
                ()=>!m_Viewer.WireframeMode&&m_Viewer.Coloring==ColorMode.Vibrant,
                ()=>!m_Viewer.WireframeMode&&m_Viewer.Coloring==ColorMode.Density
            };
            for(int i=0;i<renderNames.Length;i++)
            {
                int idx=i;
                var row=DashboardButton(renderNames[idx],-.156f+idx*.078f,.268f,.074f,renderActions[idx],renderOn[idx]);
                FitDashboardRowLabel(row,5.8f,8.5f);
            }
            const float left=-.103f,right=.103f,width=.176f;
            BuildLearningTopicSelector();
            if(m_Viewer.DevelopmentActive) BuildDevelopmentSelector(left,width);
            else
            {
            var selector=DashboardButton("",left,.122f,.09f,()=>{string key=AnatomyUiMeshes.BodyRegion(m_Viewer.Pick.Triangle);if(!string.IsNullOrEmpty(key))m_Viewer.SelectOnGuide(key);});
            selector.RequiresIdleTopic=true;
            selector.CanPoke=false;selector.Label.gameObject.SetActive(false);selector.Chip.gameObject.SetActive(false);selector.Chip.GetComponent<BoxCollider>().enabled=false;
            var mini=new GameObject("Pick a body region");m_MiniBody=mini.transform;m_MiniBody.SetParent(m_Panel.transform,false);m_MiniBody.localPosition=new Vector3(left,.126f,-.036f);m_MiniBody.localScale=Vector3.one*.168f;m_MiniBody.localRotation=Quaternion.Euler(0,m_MiniYaw,0);
            mini.AddComponent<MeshFilter>().sharedMesh=AnatomyUiMeshes.Body;var renderer=mini.AddComponent<MeshRenderer>();mini.AddComponent<AnatomySelectionGuide>().Build(m_Viewer);renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;
            mini.AddComponent<MeshCollider>().sharedMesh=AnatomyUiMeshes.Body;mini.AddComponent<WristRowTag>().Row=selector;
            AnatomyCylinderGuide.Create(m_Panel.transform,new Vector3(left,.126f,-.036f),.043f,.168f);
            BuildRotationRoller(left,.000f,width);
            var guideTitle=HoloFactory.Label(m_Panel.transform,"",new Vector3(left,.026f,-.006f),
                .009f,PanelInk,TextAlignmentOptions.Center,new Vector2(width,.020f));
            guideTitle.gameObject.AddComponent<AnatomyLiveLabel>();
            guideTitle.enableAutoSizing=true;guideTitle.fontSizeMin=6.5f;guideTitle.fontSizeMax=9f;
            guideTitle.overflowMode=TextOverflowModes.Ellipsis;
            string lastRegionTitle=null;bool? lastPending=null;MacroOrganId? lastMacro=null;
            m_DashboardRefresh.Add(()=>{
                string region=m_Viewer.RegionTitle;bool pending=m_Viewer.AdultSelectionPending;var macro=m_Viewer.ActiveMacroOrgan;
                if(region==lastRegionTitle&&lastPending==pending&&lastMacro==macro)return;
                lastRegionTitle=region;lastPending=pending;lastMacro=macro;
                guideTitle.text=m_Viewer.MacroOrganFocusActive?AnatomyViewer.MacroOrganTitle(macro):pending?"Region guide":"Guide: "+region;
            });

            }
            if(!m_Viewer.DevelopmentActive)
                BuildMacroOrganPresets(-.062f);
            if(m_Viewer.AdultSelectionPending)
            {
                Caption("1  Choose a body region or 3D Organ",right,.182f,width);
                Caption("Point + trigger or pinch",right,.134f,width);
                Caption("2  Select or grab a structure",right,.086f,width);
                Caption("3  Show or hide layers",right,.038f,width);
                DashboardButton("HELP",right,-.008f,width,ShowControls);
                ApplyPanelTheme();ApplyVisibility();return;
            }
            DashboardSlider("Opacity",right,.182f,width,()=>m_Viewer.EffectiveOpacity,v=>m_Viewer.SetSurfaceOpacity(Mathf.Lerp(.15f,1,v)),()=>{},()=>Mathf.InverseLerp(.15f,1,m_Viewer.EffectiveOpacity),()=>Mathf.RoundToInt(m_Viewer.EffectiveOpacity*100)+"%");
            DashboardSlider("Size",right,.134f,width,()=>m_Viewer.BodyHeight,v=>m_Viewer.SetBodyHeight(Mathf.Exp(Mathf.Lerp(Mathf.Log(AnatomyViewer.MinBodyHeight),Mathf.Log(AnatomyViewer.MaxBodyHeight),v))),()=>{},()=>Mathf.InverseLerp(Mathf.Log(AnatomyViewer.MinBodyHeight),Mathf.Log(AnatomyViewer.MaxBodyHeight),Mathf.Log(m_Viewer.BodyHeight)),()=>Mathf.RoundToInt(m_Viewer.BodyHeight*100)+" cm");
            DashboardSlider("Explode",right,.086f,width,()=>m_ExplosionChoice,v=>{m_ExplosionChoice=v;m_Viewer.PreviewRegionExplosion(v);},()=>m_QueuedExplosion=m_ExplosionChoice,()=>m_ExplosionChoice,()=>Mathf.RoundToInt(m_ExplosionChoice*100)+"%");
            DashboardButton("REASSEMBLE",right,.042f,width,()=>{m_Viewer.ReturnAllPieces();m_ExplosionChoice=0;m_QueuedExplosion=0;},requiresLoaded:true);
            if(!m_Viewer.DevelopmentActive)
            {
                var clearSelection=DashboardButton("CLEAR SELECTION",left,-.030f,width,m_Viewer.ClearRegionSelection);
                clearSelection.RequiresIdleTopic=true;
                var fasciaRow=DashboardButton("FASCIA: ON",right,-.030f,width,m_Viewer.ToggleCoveringFascia,
                    ()=>m_Viewer.CoveringFasciaVisible,requiresLoaded:true);
                fasciaRow.Text="COVERING FASCIA";
                FitDashboardRowLabel(fasciaRow,5.5f,8.5f);
                fasciaRow.Label.gameObject.AddComponent<AnatomyLiveLabel>();
                bool? lastFascia=null;
                m_DashboardRefresh.Add(()=>{
                    bool vis=m_Viewer.CoveringFasciaVisible;
                    if(lastFascia==vis)return;
                    lastFascia=vis;
                    fasciaRow.Label.text=vis?"FASCIA: ON":"FASCIA: OFF";
                });
            }
            if(m_Viewer.DevelopmentActive)
                DashboardButton("SOURCE",right,.006f,width,()=>Application.OpenURL(m_Viewer.Development.sourceUrl));
            else
            {
                var solidBtn=DashboardButton("SOLID PBR",right,.006f,width,m_Viewer.SetSolidPbrMode,
                    ()=>!m_Viewer.WireframeMode&&m_Viewer.Surface==SurfaceMode.Opaque,requiresLoaded:true);
                FitDashboardRowLabel(solidBtn,6.0f,8.8f);
            }
            if(m_Viewer.DevelopmentActive)BuildDevelopmentPalette();else BuildAnatomyPalette();
            BuildLayerPresets();
            string[] actions={m_Viewer.DevelopmentActive?"SECTION":"CUT PLANE","SAVE","RESTORE","HELP"};
            Action[] callbacks={m_Viewer.CycleClip,m_Viewer.SaveInspection,m_Viewer.RestoreInspection,ShowControls};
            for(int i=0;i<actions.Length;i++){
                var row=DashboardButton(actions[i],-.15f+i*.10f,-.306f,.09f,callbacks[i],requiresLoaded:i!=3);
                if(i==0&&!m_Viewer.DevelopmentActive){
                    row.Label.gameObject.AddComponent<AnatomyLiveLabel>();bool? lastCut=null;
                    m_DashboardRefresh.Add(()=>{bool cut=m_Viewer.ClipMode>0;if(lastCut==cut)return;lastCut=cut;row.Label.text=cut?"CUT: ON":"CUT: OFF";});
                    row.IsOn=()=>m_Viewer.ClipMode>0;
                }
            }
            ApplyPanelTheme();ApplyVisibility();
        }
        
        void BuildMacroOrganPresets(float y)
        {
            var organs=new[]{MacroOrganId.Eye,MacroOrganId.Ear,MacroOrganId.Nose,MacroOrganId.Heart,MacroOrganId.Brain};
            var labels=new[]{"EYE 3D","EAR 3D","NOSE 3D","HEART 3D","BRAIN 3D"};
            for(int i=0;i<organs.Length;i++)
            {
                var organ=organs[i];
                var row=DashboardButton(labels[i],-.156f+i*.078f,y,.074f,
                    ()=>m_Viewer.OpenMacroOrganPreset(organ),
                    ()=>m_Viewer.MacroOrganFocusActive&&m_Viewer.ActiveMacroOrgan==organ);
                row.RequiresIdleTopic=true;
                FitDashboardRowLabel(row,5.6f,8.2f);
            }
        }

        static Collider IconTarget(GameObject icon,MeshCollider surface,WristRow row)
        {
            var box=icon.AddComponent<BoxCollider>();var bounds=surface.sharedMesh.bounds;
            box.center=bounds.center;var size=bounds.size;var scale=icon.transform.lossyScale;
            box.size=new Vector3(Mathf.Max(size.x,.024f/Mathf.Abs(scale.x)),
                Mathf.Max(size.y,.024f/Mathf.Abs(scale.y)),Mathf.Max(size.z,.016f/Mathf.Abs(scale.z)));
            surface.enabled=false;row.CanPoke=true;return box;
        }
        void BuildLayerPresets()
        {
            var labels=m_Viewer.DevelopmentActive?new[]{"ALL","INSIDE","PATHWAYS","CORTEX"}:new[]{"ALL","INSIDE","SUPPORT","SOFT"};
            for(int i=0;i<labels.Length;i++)
            {int preset=i;DashboardButton(labels[i],-.15f+i*.10f,-.274f,.09f,()=>m_Viewer.ApplyLayerPreset(preset),requiresLoaded:true);}
        }
        float m_DevelopmentWeek=21;
        void BuildDevelopmentSelector(float left,float width)
        {
            m_DevelopmentWeek=m_Viewer.DevelopmentWeek;
            var mini=new GameObject("Development brain preview");mini.transform.SetParent(m_Panel.transform,false);
            mini.transform.localPosition=new Vector3(left,.160f,-.04f);mini.transform.localScale=Vector3.one*.072f;
            mini.transform.localRotation=Quaternion.Euler(0,160,0);
            mini.AddComponent<MeshFilter>().sharedMesh=AnatomyMenuIcons.Get("development-tissue-1");
            var mat=AnatomyStylePreview.Material(ColorMode.Solid);mini.AddComponent<MeshRenderer>().sharedMaterial=mat;
            mini.AddComponent<AnatomyOwnedMaterial>().Material=mat;mini.AddComponent<AnatomyBatchedIcon>();
            bool scrubbing=false;
            DashboardSlider("Age / GA",left,.065f,width,()=>m_DevelopmentWeek,
                value=>{scrubbing=true;m_DevelopmentWeek=Mathf.Lerp(21,37,value);m_Viewer.PreviewDevelopmentWeek(m_DevelopmentWeek);},
                ()=>{scrubbing=false;m_Viewer.SelectDevelopmentWeek(m_DevelopmentWeek);},
                ()=>Mathf.InverseLerp(21,37,m_DevelopmentWeek),
                ()=>m_DevelopmentWeek.ToString("0.00")+" weeks");
            var play=DashboardButton("PLAY GROWTH",left,.025f,width,m_Viewer.ToggleDevelopmentPlayback,requiresLoaded:true);
            m_DashboardRefresh.Add(()=>{
                if(!scrubbing)m_DevelopmentWeek=m_Viewer.DevelopmentWeek;
                play.Label.text=m_Viewer.DevelopmentPlaying?"PAUSE TO INSPECT":m_Viewer.DevelopmentGenerating?"GENERATING...":"PLAY GROWTH";
            });
            Caption("Population atlas · gestational age",left,-.008f,width);
        }
        void BuildLearningTopicSelector()
        {
            // Top-Left Primary Mode Switcher: Human anatomy, Fetal brain, JOINT ACTION, RESTORE ALL
            var topics=new[]{AnatomyLearningMode.AdultAnatomy,AnatomyLearningMode.FetalBrain};
            for(int i=0;i<topics.Length;i++)
            {
                var topic=topics[i];
                var row=DashboardButton(LearningModeTitle(topic),-.148f+i*.100f,.232f,.095f,
                    ()=>{_=m_Viewer.SelectLearningModeAsync(topic);},()=>!m_Viewer.BiomechanicsActive&&m_Viewer.LearningMode==topic);
                FitDashboardRowLabel(row,5.8f,8.4f);
                row.Label.fontStyle=(!m_Viewer.BiomechanicsActive&&m_Viewer.LearningMode==topic)?FontStyles.Bold:FontStyles.Normal;
                row.Label.gameObject.SetActive(true);
                row.Volume=row.Chip.GetComponent<BoxCollider>();row.CanPoke=true;
            }
            var jointBtn=DashboardButton("JOINT ACTION",.050f,.232f,.095f,ShowBiomechanics,()=>m_Viewer.BiomechanicsActive);
            FitDashboardRowLabel(jointBtn,5.8f,8.4f);
            jointBtn.Volume=jointBtn.Chip.GetComponent<BoxCollider>();jointBtn.CanPoke=true;

            var restoreBtn=DashboardButton("RESTORE ALL",.148f,.232f,.095f,()=>{
                m_Viewer.RestoreAllAnatomy();m_ExplosionChoice=0;m_QueuedExplosion=0;
            });
            FitDashboardRowLabel(restoreBtn,5.8f,8.4f);
            restoreBtn.Volume=restoreBtn.Chip.GetComponent<BoxCollider>();restoreBtn.CanPoke=true;

            // Keep the cyclic arrows beside the miniature object, not the header.
            float guideY=m_Viewer.DevelopmentActive?.160f:.126f;
            BuildDatasetArrow(-.177f,guideY,-1);BuildDatasetArrow(-.029f,guideY,1);
        }

        void BuildDatasetArrow(float x,float y,int direction)
        {
            var row=DashboardButton("",x,y,.025f,()=>{
                m_Viewer.CycleLearningMode(direction);
            });
            var next=AnatomyViewer.AdjacentLearningMode(m_Viewer.LearningMode,direction);
            row.Text=(direction<0?"Previous topic: ":"Next topic: ")+LearningModeTitle(next);
            row.Label.gameObject.SetActive(false);row.Chip.gameObject.SetActive(false);
            var go=new GameObject(direction>0?"3D next anatomy":"3D previous anatomy");go.transform.SetParent(m_Panel.transform,false);
            go.transform.localPosition=new Vector3(x,y,-.065f);
            go.AddComponent<AnatomyDatasetArrow>().Build(PanelGlass.Arrow);
            go.transform.localRotation=Quaternion.Euler(0,0,direction<0?180:0);
            var collider=go.AddComponent<MeshCollider>();collider.sharedMesh=go.GetComponent<MeshFilter>().sharedMesh;
            go.AddComponent<WristRowTag>().Row=row;row.Volume=IconTarget(go,collider,row);row.CanPoke=true;
        }

        void BuildDevelopmentPalette()
        {
            var ageCaption=HoloFactory.Label(m_Panel.transform,m_Viewer.RegionTitle,new Vector3(0,-.039f,-.006f),.008f,
                PanelInk,TextAlignmentOptions.Center,new Vector2(.39f,.025f));
            m_DashboardRefresh.Add(()=>{string text=m_Viewer.RegionLoading?"Loading atlas...":m_Viewer.RegionTitle;if(ageCaption.text!=text)ageCaption.text=text;});
            string[] labels={"CSF","Cortex","White matter","Ventricles","Cerebellum","Deep gray","Brainstem","Hippocampi / amygdala"};
            for(int i=0;i<8;i++)
            {
                int part=i;float x=-.15f+(i%4)*.10f;
                var row=DashboardButton(labels[i],x,-.088f-(i/4)*.059f,.091f,()=>m_Viewer.ToggleLayer(part),
                    ()=>m_Viewer.LayerState(part)==AnatomyLayerState.Active,requiresLoaded:true);
                var icon=new GameObject("Touch "+labels[i]);icon.transform.SetParent(row.Chip.transform,false);
                icon.transform.localPosition=new Vector3(0,.027f,-.024f);icon.transform.localScale=Vector3.one*.035f;
                var mesh=AnatomyMenuIcons.Get("development-tissue-"+part);icon.AddComponent<MeshFilter>().sharedMesh=mesh;
                var mat=AnatomyStylePreview.Material(ColorMode.Solid);
                var renderer=icon.AddComponent<MeshRenderer>();renderer.sharedMaterial=mat;
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;
                icon.AddComponent<AnatomyOwnedMaterial>().Material=mat;
                var collider=icon.AddComponent<MeshCollider>();collider.sharedMesh=mesh;icon.AddComponent<WristRowTag>().Row=row;row.Volume=IconTarget(icon,collider,row);
                icon.AddComponent<AnatomyBatchedIcon>();
                AnatomyLayerState last=(AnatomyLayerState)(-1);
                m_DashboardRefresh.Add(()=>{
                    var state=m_Viewer.LayerState(part);if(state==last)return;last=state;
                    mat.SetFloat("_Alpha",state==AnatomyLayerState.Active?1:state==AnatomyLayerState.Context?.80f:.55f);
                    mat.SetFloat("_Solid",state==AnatomyLayerState.Active?1:0);
                });
            }
            Caption("8 tissue classes. Body organs absent.",0,-.172f,.40f);
            
            DashboardButton("Dannecker et al. / CINeMA / CC BY 4.0",0,-.195f,.39f,()=>Application.OpenURL(m_Viewer.Development.licenseUrl));
        }

        void BuildRotationRoller(float x,float y,float width)
        {
            var row=DashboardButton("SLIDE TO ROTATE",x,y,width,()=>{});row.Label.fontSizeMax=7;
            bool started=false;float last=0;
            row.Drag=point=>{float px=row.Chip.transform.InverseTransformPoint(point).x;if(!started){last=px;started=true;return;}float delta=(px-last)*1600f;last=px;float edge=Mathf.Abs(px)/(width*.5f);if(edge>.86f)delta+=Mathf.Sign(px)*110f*Time.unscaledDeltaTime;RotateMiniature(delta);};
            row.Released=()=>started=false;
        }
        void RotateMiniature(float degrees)
        {
            m_MiniYaw=Mathf.Repeat(m_MiniYaw+degrees,360);if(m_MiniBody!=null)m_MiniBody.localRotation=Quaternion.Euler(0,m_MiniYaw,0);
            m_Viewer.Yaw=Mathf.Repeat(m_Viewer.Yaw+degrees,360);m_Viewer.ApplyBodyTransform();
        }
        void BuildAnatomyPalette()
        {
            string[] keys={"skeletal","respiratory","digestive","sensory","urinary","reproductive","endocrine","lymphatic","circulatory"};
            string[] titles={"Skeleton","Breathing","Digestion","Senses","Urinary","Reproductive","Endocrine","Lymphatic","Circulation"};
            string[] layers={"Bones","Attachments","Joints","Muscles","Vessels","Lymph","Nerves","Organs","Regions"};
            DashboardButton("LAYERS",-.100f,-.096f,.192f,()=>{m_FunctionalLayers=false;ShowSources();},()=>!m_FunctionalLayers);
            DashboardButton("SYSTEMS",.100f,-.096f,.192f,()=>{m_FunctionalLayers=true;ShowSources();},()=>m_FunctionalLayers);
            bool functional=m_FunctionalLayers;
            for(int j=0;j<9;j++)
            {
                int source=j+1;
                Func<int> layer=()=>SourceLayer(source);
                string key=keys[j],title=functional?titles[j]:layers[j];
                float x=(j%3-1)*.130f,y=-.144f-(j/3)*.048f;
                Action click=functional?(Action)(()=>OpenSystemChoice(key)):(()=>{int index=layer();if(index>=0)m_Viewer.ToggleLayer(index);});
                var row=DashboardButton(title,x,y,.122f,click,()=>functional?m_Viewer.RegionKey=="system-"+key:layer()>=0&&m_Viewer.LayerState(layer())==AnatomyLayerState.Active);
                row.RequiresLoadedAnatomy=true;FitDashboardRowLabel(row,6.5f,9f);
                var icon=new GameObject("Touch "+title);icon.transform.SetParent(row.Chip.transform,false);
                icon.transform.localPosition=new Vector3(0,.026f,-.022f);icon.transform.localScale=Vector3.one*.022f;
                var mesh=AnatomyMenuIcons.Get(functional?key:"layer-"+source);
                icon.AddComponent<MeshFilter>().sharedMesh=mesh;var rend=icon.AddComponent<MeshRenderer>();
                var mat=AnatomyStylePreview.Material(ColorMode.Solid);mat.SetFloat("_Cull",0);rend.sharedMaterial=mat;
                rend.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;rend.receiveShadows=false;
                icon.AddComponent<AnatomyOwnedMaterial>().Material=mat;
                var collider=icon.AddComponent<MeshCollider>();collider.sharedMesh=mesh;
                icon.AddComponent<WristRowTag>().Row=row;row.Volume=IconTarget(icon,collider,row);
                icon.AddComponent<AnatomyBatchedIcon>();
                if(!functional)
                {
                    var lastState=(AnatomyLayerState)(-1);
                    m_DashboardRefresh.Add(()=>{
                        int index=layer();var state=index>=0?m_Viewer.LayerState(index):AnatomyLayerState.Hidden;
                        if(state==lastState)return;lastState=state;
                        bool solid=state==AnatomyLayerState.Active;
                        mat.SetFloat("_Alpha",solid?1:state==AnatomyLayerState.Context?.80f:.55f);
                        mat.SetFloat("_Solid",solid?1:0);
                    });
                }
            }
        }
        void OpenSystemChoice(string key)
        {

            string region="system-"+key;if(m_Viewer.RegionKey==region)m_Viewer.ResetAll();else m_Viewer.OpenRegion(region);
        }
        bool m_ShowRegionalFilters;
        void ShowTools()
        {
            ShowPage(Page.Tools);
        }
        void BuildTools()
        {
            EnsureRoot();m_PanelHeight=.36f;
            m_Panel=HoloFactory.Panel(m_Root,"Workbench tools",Vector3.zero,new Vector2(.38f,.36f),NeutralPanelPalette);
            m_Title=m_Panel.Title("TOOLS",.015f);BlockThroughShots(new Vector2(.38f,.36f));
            string[] labels={"BACK","HELP","FPS BEEP","LABELS","PIN LABEL","ARRANGE","SECTION","RETURN ALL","CONTROLS","ABOUT","HIGHLIGHT","ISOLATE","PANEL -","PANEL +","WHOLE BRAIN","CLEAR"};
            Action[] actions={ShowSources,()=>{var g=GetComponent<AnatomyControllerGuide>();if(g!=null)g.SetHelpVisible(!g.HelpVisible);},()=>{var h=GetComponent<PerfHud>();if(h!=null)h.BeepBelow60=!h.BeepBelow60;},()=>m_Viewer.LabelsEnabled=!m_Viewer.LabelsEnabled,()=>m_Viewer.TogglePin(),()=>m_Viewer.ArrangeLooseParts(),()=>m_Viewer.CycleClip(),()=>m_Viewer.ReturnAllPieces(),ShowControls,ShowAbout,()=>m_Viewer.ToggleHighlightPointed(),()=>m_Viewer.ToggleIsolate(),()=>AdjustPanelScale(-.10f),()=>AdjustPanelScale(.10f),()=>m_Viewer.OpenRegion("brain-complete"),()=>m_Viewer.ClearFocus()};
            for(int i=0;i<labels.Length;i++)DashboardButton(labels[i],i%2==0?-.092f:.092f,.098f-(i/2)*.033f,.17f,actions[i]);
            ApplyPanelTheme();ApplyVisibility();
        }
        void ApplyPanelTheme()
        {
            foreach(var text in m_Panel.GetComponentsInChildren<TMP_Text>(true))text.color=PanelInk;
            foreach(var panel in m_Panel.GetComponentsInChildren<HoloPanel>())
            {
                var glass=panel.GlassMaterial;
                glass.SetColor("_TintColor",PanelGlass.Tint);
                glass.SetColor("_EdgeColor",PanelGlass.Edge);
                glass.SetColor("_BaseColor",PanelGlass.Fill);
            }
            foreach(var thumb in m_Panel.GetComponentsInChildren<AnatomySliderThumb>())thumb.SetInk(PanelInk);
            foreach(var arrow in m_Panel.GetComponentsInChildren<AnatomyDatasetArrow>())arrow.SetTint(PanelGlass.Arrow);
            if(m_Panel.GetComponent<AnatomyPanelBatch>()==null)m_Panel.gameObject.AddComponent<AnatomyPanelBatch>().Build();
            if(m_Panel.GetComponent<AnatomyIconBatch>()==null)m_Panel.gameObject.AddComponent<AnatomyIconBatch>().Build();
        }
        bool InGroup(string key,string parent)
        {
            if(parent=="overview")return true;
            if(key==parent)return true;
            if(m_Viewer.RegionCatalog?.regions==null)return false;
            foreach(var r in m_Viewer.RegionCatalog.regions)
                if(r.key==parent && r.children!=null)foreach(var child in r.children)if(InGroup(key,child.key))return true;
            return false;
        }
        void DashboardSlider(string name,float x,float y,float width,Func<float> read,Action<float> change,Action release,Func<float> normalized,Func<string> text)
        {
            var row=DashboardButton("",x,y,width,()=>{},requiresLoaded:true);row.Slider=true;row.Label.gameObject.SetActive(false);
            var title=HoloFactory.Label(row.Chip.transform,"",new Vector3(-width*.5f,.020f,-.007f),.009f,Color.white,TextAlignmentOptions.Left,new Vector2(width,.018f));
            title.gameObject.AddComponent<AnatomyLiveLabel>();
            title.enableAutoSizing=true;title.fontSizeMin=5.5f;title.fontSizeMax=9f;title.enableWordWrapping=false;title.overflowMode=TextOverflowModes.Ellipsis;
            var knob=new GameObject("Slider thumb").transform;knob.SetParent(row.Chip.transform,false);knob.localPosition=new Vector3(0,0,-.009f);knob.gameObject.AddComponent<AnatomySliderThumb>().Build(PanelInk);
            // PanelFlat defaults to queue2980, which puts the handle underneath queue3000 glass.
            // Keep the dynamic handle after the shared control surface without another shader variant.
            knob.GetComponent<MeshRenderer>().sharedMaterial.renderQueue=3010;
            row.Drag=point=>{float value=Mathf.InverseLerp(-width*.5f+.010f,width*.5f-.010f,row.Chip.transform.InverseTransformPoint(point).x);change(value);};
            row.Released=release;
            m_DashboardRefresh.Add(()=>{
                bool ready=RowAvailable(row);
                string label=ready?name+"   "+text():name+(m_Viewer.NavigationBusy?" · loading":" · unavailable");
                if(title.text!=label)title.text=label;
                if(ready)knob.localPosition=new Vector3(Mathf.Lerp(-width*.5f+.010f,width*.5f-.010f,normalized()),0,-.009f);
            });
        }
        void UpdateDashboard()
        {
            if(m_Page!=Page.Sources && m_Page!=Page.Biomechanics)return;
            foreach(var action in m_DashboardRefresh)action();
            if(m_Page==Page.Biomechanics||m_Viewer.LearningMode!=AnatomyLearningMode.AdultAnatomy)return;
            bool miniature=m_MiniBody!=null && m_Viewer.Pick.Row!=null && m_Viewer.Pick.Row.transform==m_MiniBody;
            if(m_MiniBody!=null)m_MiniBody.GetComponent<AnatomySelectionGuide>()?.Hover(miniature?m_Viewer.Pick.Triangle:-1);
            if(miniature && m_TargetLabel!=null)
            {
                string key=AnatomyUiMeshes.BodyRegion(m_Viewer.Pick.Triangle);
                if(m_Viewer.RegionCatalog?.regions!=null)foreach(var region in m_Viewer.RegionCatalog.regions)if(region.key==key)m_TargetLabel.text=m_Viewer.SelectionAction(key)+region.name;
            }
            if(m_DragRow==null && m_QueuedExplosion<0)m_ExplosionChoice=m_Viewer.BurstAmount;
            if(m_QueuedExplosion>=0 && !m_Viewer.RegionLoading && m_Viewer.GeometryReady)
            {m_Viewer.CommitRegionExplosion(m_QueuedExplosion);m_QueuedExplosion=-1;}
        }
        void BeginDrag(WristRow row)
        {
            m_DragRow=row;m_DragPoke=row.Poked;
            row.Drag?.Invoke(m_DragPoke?m_Hands.InteractionPokeWorld:m_Viewer.Pick.Point);
        }
        void UpdateDrag()
        {
            if(m_DragRow==null)return;
            if(m_MovingPanel&&(m_Hands.InteractionNode!=m_PanelGrabNode||m_Hands.Interaction.Source!=m_PanelGrabSource))
            {CancelDrag();return;}
            if(!RowAvailable(m_DragRow)||!m_Hands.Interaction.Tracked||m_Hands.Interaction.InputSuppressed||!m_Hands.Armed){CancelDrag();return;}
            var row=m_DragRow;Vector3 point;
            if(m_MovingPanel)
            {if(!m_Hands.Interaction.TriggerHeld&&!m_Hands.Interaction.GripHeld){m_DragRow=null;row.Released?.Invoke();return;}MoveGrabbedPanel();return;}

            if(m_DragPoke)
            {
                point=m_Hands.InteractionPokeWorld;var p=row.Chip.transform.InverseTransformPoint(point);
                if(p.z>0||p.z<-.045f){m_DragRow=null;row.Released?.Invoke();return;}
            }
            else
            {
                if(!m_Hands.Interaction.TriggerHeld&&!m_Hands.Interaction.GripHeld){m_DragRow=null;row.Released?.Invoke();return;}
                var aim=m_Hands.InteractionAim;if(aim==null)return;
                var ray=new Ray(aim.position,aim.forward);var plane=new Plane(row.Chip.transform.forward,row.Chip.transform.position);
                if(!plane.Raycast(ray,out float distance)||distance<0)return;point=ray.GetPoint(distance);
            }
            if(m_MovingPanel) MoveGrabbedPanel();
            else row.Drag?.Invoke(point);
        }
        void CancelDrag(){if(m_Viewer!=null)m_Viewer.CancelExplosionPreview();FinishPanelMove();m_DragRow=null;m_QueuedExplosion=-1;m_ExplosionChoice=m_Viewer!=null?m_Viewer.BurstAmount:0;}
    }
}
