using System.Collections.Generic;
using TMPro;
using UnityEngine;
namespace Anatomy
{
    public partial class AnatomyWristMenu
    {
        HoloPanel m_QuickPanel;
        readonly List<WristRow> m_QuickRows=new List<WristRow>();
        readonly List<Material> m_QuickMaterials=new List<Material>();
        readonly List<int> m_QuickLayers=new List<int>();
        int m_QuickIndex;
        AnatomyLearningMode m_QuickLearningMode;
        bool m_QuickStickReady=true,m_QuickStickOwns;
        public bool QuickPaletteVisible => m_QuickPanel!=null && m_QuickPanel.gameObject.activeSelf;
        void DisposeQuickPalette()
        {
            foreach(var row in m_QuickRows)m_Rows.Remove(row);
            m_QuickRows.Clear();m_QuickMaterials.Clear();m_QuickLayers.Clear();
            if(m_QuickPanel!=null){m_QuickPanel.gameObject.SetActive(false);Destroy(m_QuickPanel.gameObject);}
            m_QuickPanel=null;m_QuickIndex=0;
        }
        public void ToggleQuickPalette()
        {
            if(m_Viewer.AdultSelectionPending)
            {
                DisposeQuickPalette();
                if(m_Page!=Page.Sources||m_Panel==null)ShowPage(Page.Sources,pulse:false);
                m_Latched=true;RecenterPanel();SetVisible(true);
                m_QuickStickOwns=false;m_QuickStickReady=false;
                return;
            }
            if(m_QuickPanel==null)BuildQuickPalette();
            else m_QuickPanel.gameObject.SetActive(!QuickPaletteVisible);
            m_QuickStickOwns=false;m_QuickStickReady=false;
            if(QuickPaletteVisible)PositionQuickPalette();
        }
        void BuildQuickPalette()
        {
            var main=m_Panel;m_QuickLearningMode=m_Viewer.LearningMode;m_QuickIndex=0;
            m_QuickPanel=HoloFactory.Panel(null,"Hand anatomy palette",Vector3.zero,new Vector2(.34f,.235f),NeutralPanelPalette);m_QuickPanel.Padding=.014f;
            m_Panel=m_QuickPanel;
            Caption("LAYERS / SYSTEMS · A closes",0,.087f,.304f);
            var names=m_Viewer.DevelopmentActive
                ? new[]{"CSF","Cortex","White matter","Ventricles","Cerebellum","Deep gray","Brainstem","Hippocampi"}
                : new[]{"Bones","Attachments","Joints","Muscles","Vessels","Lymph","Nerves","Organs","Regions","Skeleton","Breathing","Digestion","Senses","Urinary","Reproductive","Endocrine","Lymphatic","Circulation"};
            string[] keys={"skeletal","respiratory","digestive","sensory","urinary","reproductive","endocrine","lymphatic","circulatory"};
            for(int i=0;i<names.Length;i++)
            {
                int item=i,layer=-1;
                bool system=!m_Viewer.DevelopmentActive && i>=9;
                if(!system)for(int k=0;k<m_Viewer.SystemCount;k++)
                    if(m_Viewer.DevelopmentActive?k==i:!m_Viewer.RegionNavigation&&AnatomyFunction.SourceIndex(m_Viewer.SystemAt(k).SystemName)==i+1){layer=k;break;}
                var row=DashboardButton(names[i],-.130f+(i%6)*.052f,.046f-(i/6)*.061f,.046f,
                    ()=>{if(system)OpenSystemChoice(keys[item-9]);else if(layer>=0)m_Viewer.ToggleLayer(layer);},
                    ()=>system?m_Viewer.RegionKey=="system-"+keys[item-9]:layer>=0&&m_Viewer.LayerState(layer)!=AnatomyLayerState.Hidden);
                FitDashboardRowLabel(row,5f,6.5f);
                var icon=new GameObject("Hand "+names[i]);icon.transform.SetParent(row.Chip.transform,false);
                icon.transform.localPosition=new Vector3(0,.022f,-.023f);icon.transform.localScale=Vector3.one*.024f;
                var mesh=AnatomyMenuIcons.Get(m_Viewer.DevelopmentActive?"development-tissue-"+i:system?keys[i-9]:"layer-"+(i+1));
                icon.AddComponent<MeshFilter>().sharedMesh=mesh;
                var material=AnatomyStylePreview.Material(ColorMode.Solid);
                icon.AddComponent<MeshRenderer>().sharedMaterial=material;icon.AddComponent<AnatomyOwnedMaterial>().Material=material;
                icon.AddComponent<AnatomyBatchedIcon>();var collider=icon.AddComponent<MeshCollider>();collider.sharedMesh=mesh;
                icon.AddComponent<WristRowTag>().Row=row;row.Volume=IconTarget(icon,collider,row);
                m_QuickRows.Add(row);m_QuickMaterials.Add(material);m_QuickLayers.Add(layer);
            }
            ApplyPanelTheme();m_Panel=main;
        }
        void PositionQuickPalette()
        {
            var head=HeadRig.FindHeadCamera();var hand=m_Hands.LeftAnchor!=null&&m_Hands.Left.Tracked?m_Hands.LeftAnchor:m_Hands.RightAnchor;
            if(hand==null||head==null)return;
            var position=hand.position+Vector3.up*.17f+HeadRig.FlatForward(head.transform)*.06f;
            m_QuickPanel.transform.SetPositionAndRotation(position,Quaternion.LookRotation(position-head.transform.position,Vector3.up));
        }
        void UpdateQuickPalette()
        {
            if(!m_Hands.Armed||!m_Hands.HasInputFocus||(!m_Hands.Left.Tracked&&!m_Hands.Right.Tracked))
            {if(m_QuickPanel!=null)m_QuickPanel.gameObject.SetActive(false);return;}
            if(m_QuickPanel!=null && m_QuickLearningMode!=m_Viewer.LearningMode)DisposeQuickPalette();
            if(m_Hands.RightPrimaryPressed)ToggleQuickPalette();
            if(!QuickPaletteVisible)return;
            PositionQuickPalette();
            for(int i=0;i<m_QuickMaterials.Count;i++)
            {
                bool on=m_QuickLayers[i]<0||m_Viewer.LayerState(m_QuickLayers[i])!=AnatomyLayerState.Hidden;
                m_QuickMaterials[i].SetFloat("_Solid",on?1:0);m_QuickMaterials[i].SetFloat("_Alpha",on?1:.55f);
            }
            var stick=m_Hands.Right.Stick;
            if(stick.magnitude<.3f)m_QuickStickReady=true;
            if(m_QuickStickReady && stick.magnitude>.65f && m_QuickRows.Count>0)
            {
                int delta=Mathf.Abs(stick.x)>Mathf.Abs(stick.y)?(stick.x>0?1:-1):(stick.y>0?-6:6);
                m_QuickIndex=(m_QuickIndex+delta+m_QuickRows.Count)%m_QuickRows.Count;
                m_QuickStickReady=false;m_QuickStickOwns=true;
            }
        }
        void ApplyQuickHover()
        {
            if(!QuickPaletteVisible)return;
            if(m_Hover!=null && m_QuickRows.Contains(m_Hover)){m_QuickIndex=m_QuickRows.IndexOf(m_Hover);m_QuickStickOwns=false;}
            else if(m_QuickStickOwns && m_QuickRows.Count>0)m_Hover=m_QuickRows[m_QuickIndex];
        }
    }
}
