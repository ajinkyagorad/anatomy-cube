using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Anatomy
{
    [Serializable] public sealed class AnatomyRegionLink { public string key, name; }
    [Serializable] public sealed class AnatomyRegion
    {
        public string key, name;
        public int triangles, structures;
        public AnatomyRegionLink[] children;
    }
    [Serializable] public sealed class AnatomyRegionCatalog
    {
        public int version;
        public string overview, detailQuality;
        public AnatomyRegion[] regions;
    }

    public partial class AnatomyViewer
    {
        public bool WholeParts { get; private set; }
        public bool CanLimitRegion => !RegionNavigation && AnatomyRegionClip.For(RegionKey)!=null;
        public void SetWholeParts(bool value) { if(RegionLoading||WholeParts==value)return;WholeParts=value;_ = OpenRegionAsync(RegionKey,false,true); }
#if UNITY_EDITOR
        public void ValidationUseWholeParts(bool value) { WholeParts=value; }
#endif
        public string RegionKey { get; private set; } = "overview";
        public string RegionTitle => CurrentRegion?.name ?? "Body regions";
        public bool RegionLoading { get; private set; } = true;
        public int RegionRevision { get; private set; }
        public AnatomyRegionCatalog RegionCatalog { get; private set; }
        public AnatomyRegion CurrentRegion { get; private set; }
        public bool RegionNavigation => CurrentRegion?.children != null && CurrentRegion.children.Length > 0;
        public bool RegionalDetail => !RegionNavigation;
        // Navigation is not an implicit choice of adult anatomy.
        public bool AdultSelectionPending => !DevelopmentActive && !MovementActive &&
            (CurrentRegion == null || RegionNavigation);
        void RefreshAdultSelectionVisibility()
        {
            if(m_Root==null)return;
            bool visible=m_Anchored&&!AdultSelectionPending;
            if(m_Root.gameObject.activeSelf!=visible)m_Root.gameObject.SetActive(visible);
        }

        readonly Stack<string> m_RegionHistory = new Stack<string>();

        async Task InitializeRegions()
        {
            try
            {
                using var req = UnityWebRequest.Get(AnatomyLibrary.Url("regions.json", "anatomy-regions"));
                var op = req.SendWebRequest();
                while (!op.isDone) await Task.Yield();
                if (this == null) return;
                if (req.result != UnityWebRequest.Result.Success) throw new InvalidOperationException("Body region catalog: " + req.error);
                RegionCatalog = JsonUtility.FromJson<AnatomyRegionCatalog>(req.downloadHandler.text);
                if (RegionCatalog?.regions == null) throw new InvalidOperationException("Body region catalog is empty.");
                CurrentRegion = FindRegion("overview");
                if (CurrentRegion == null) throw new InvalidOperationException("Body overview is missing.");
                BodyHeight = .32f;
                AutoLoad = Array.Empty<string>();
                // The independent miniature guide already provides selection. Do not
                // import the hidden 60k world navigation mesh before a part is chosen.
                FinishUnselectedOverview();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                m_Board?.Fail("Could not load body regions. Restart the app.");
                if (m_Status != null) m_Status.text = "Could not load body regions.";
            }
            finally { RegionLoading = false; RegionRevision++; }
        }

        void FinishUnselectedOverview()
        {
            m_Board?.Finish("Choose a body region",0);
            CancelInvoke(nameof(HideStatus));
            if(m_Status!=null)
            {
                m_Status.text="Choose a body region";m_Status.gameObject.SetActive(true);
                Invoke(nameof(HideStatus),4f);
            }
            RefreshAdultSelectionVisibility();
            Debug.Log("[AnatomyRegions] overview ready: catalogue/guide; no world atlas imported.");
        }

        AnatomyRegion FindRegion(string key)
        {
            if(key!=null&&key.Contains("+"))
            {
                var names=new List<string>();int triangles=0,structures=0;
                foreach(var k in key.Split('+')){var r=FindRegion(k);if(r==null||r.children?.Length>0)return null;names.Add(r.name);triangles+=r.triangles;structures+=r.structures;}
                return new AnatomyRegion{key=key,name=string.Join(" + ",names),triangles=triangles,structures=structures,children=Array.Empty<AnatomyRegionLink>()};
            }
            if (RegionCatalog?.regions == null) return null;
            foreach (var region in RegionCatalog.regions) if (region.key == key) return region;
            return null;
        }

        public string[] SelectedRegions
        {
            get
            {
                if(CurrentRegion==null||DevelopmentActive||RegionNavigation||RegionKey.StartsWith("system-")||RegionKey=="brain-complete")return Array.Empty<string>();
                foreach(string side in new[]{"left","right"})
                {
                    if(RegionKey==side+"-hand-wrist")return new[]{side+"-hand",side+"-wrist"};
                    if(RegionKey==side+"-forearm-hand")return new[]{side+"-hand",side+"-wrist",side+"-forearm"};
                    if(RegionKey==side+"-hand-elbow")return new[]{side+"-hand",side+"-wrist",side+"-forearm",side+"-elbow"};
                }
                return RegionKey.Split('+');
            }
        }
        public const int MaxGuideRegions=4;
        string m_PendingGuideSelection;
        bool m_ApplyingGuideSelection;
        public string[] GuideSelection => m_PendingGuideSelection=="overview"?Array.Empty<string>():m_PendingGuideSelection!=null?m_PendingGuideSelection.Split('+'):SelectedRegions;
        public void ClearRegionSelection()
        {
            if(m_LearningNavigationRunning)return;
            ClearMacroOrganOnReset();
            ClearFocus();m_PendingGuideSelection="overview";
            if(!m_ApplyingGuideSelection)_=ApplyGuideSelection();
        }
        public string SelectionAction(string key)
        {
            if(string.IsNullOrEmpty(key))return "";
            var selection=new List<string>(GuideSelection);
            if(key.EndsWith("-palm")&&selection.Contains(key.Replace("-palm","-hand")))return "Inspect palm ";
            if(selection.Contains(key))return "Remove ";
            return selection.Count>=MaxGuideRegions?"Four selected; remove one first · ":"Add "+(selection.Count+1)+"/4 · ";
        }
        public void SelectOnGuide(string key)
        {
            // The outgoing guide must not undo a requested topic transition.
            if(m_LearningNavigationRunning)return;
            if(string.IsNullOrEmpty(key)||AnatomyRegionClip.For(key)==null)return;
            var selection=new List<string>(GuideSelection);
            if(key.EndsWith("-palm")&&selection.Contains(key.Replace("-palm","-hand")))
                selection[selection.IndexOf(key.Replace("-palm","-hand"))]=key;
            else if(key.EndsWith("-hand")&&selection.Contains(key.Replace("-hand","-palm")))
                selection[selection.IndexOf(key.Replace("-hand","-palm"))]=key;
            else if(selection.Contains(key)){if(selection.Count==1){ClearRegionSelection();return;}selection.Remove(key);}
            else {if(selection.Count>=MaxGuideRegions)return;selection.Add(key);}
            WholeParts=false;m_PendingGuideSelection=string.Join("+",selection);
            if(!m_ApplyingGuideSelection)_=ApplyGuideSelection();
        }
        async Task ApplyGuideSelection()
        {
            m_ApplyingGuideSelection=true;
            try
            {
                while(this!=null&&m_PendingGuideSelection!=null)
                {
                    while(this!=null&&RegionLoading)await Task.Yield();
                    if(this==null||m_PendingGuideSelection==null)return;
                    var requested=m_PendingGuideSelection;
                    await OpenRegionAsync(requested);
                    if(m_PendingGuideSelection==requested)m_PendingGuideSelection=null;
                }
            }
            finally{m_ApplyingGuideSelection=false;}
        }
        public async void OpenRegion(string key) { await OpenRegionAsync(key); }
        public async Task OpenRegionAsync(string key, bool remember = true, bool reload = false)
        {
            var next = FindRegion(key);
            if (RegionLoading || next == null || (key == RegionKey&&!reload)) return;
            RegionLoading = true;
            try
            {
                if (remember && !DevelopmentActive && !MovementActive) m_RegionHistory.Push(RegionKey);
                DevelopmentStage=-1;DevelopmentPlaying=false;
                ResetAll();
                DisposeRegion();
                // Destroy the outgoing Unity objects before importing the next region.
                await Task.Yield();
                if (this == null) return;
                CurrentRegion = next; RegionKey = next.key; RegionRevision++;
                m_Problems = 0; m_ActiveSystem = 0;
                BodyHeight = key == "overview" ? 0.32f : 0.30f;
                AutoLoad = Array.Empty<string>();
                if(key=="overview")
                {
                    // Clearing a selection returns to the same empty catalogue/guide state.
                    FinishUnselectedOverview();return;
                }
                m_Board = new AnatomyLoadBoard(Reach - .45f, EyeDrop - .10f);
                await LoadAll();
                if (this == null) return;
                ApplyRegionPalette();PrepareExplosionOffsets();
                Debug.Log($"[AnatomyRegions] ready {RegionKey}: {SystemCount} systems, {VisibleTriangleCount} triangles, extent={(WholeParts?"context":"region-only")}");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                m_Board?.Fail("Region could not load. Use BODY OVERVIEW to retry.");
            }
            finally { RegionLoading = false; RegionRevision++; }
        }

        public void ShowBodyOverview()
        {
            if (RegionLoading) return;
            m_RegionHistory.Clear();
            if (RegionKey == "overview") { ResetAll(); return; }
            _ = OpenRegionAsync("overview", false);
        }

        public void PreviousRegion()
        {
            if (RegionLoading) return;
            if (m_RegionHistory.Count == 0) { ShowBodyOverview(); return; }
            _ = OpenRegionAsync(m_RegionHistory.Pop(), false);
        }

        void DisposeRegion()
        {
            DisposeDevelopment();
            DisposeMovement();
            DisposeBiomechanicsOverlay();
            DisposeWireframeOverlays();
            ClearMacroOrganOnReset();
            CancelInvoke(nameof(HideStatus));
            m_Grab?.AbandonAll();
            // Revision changes invalidate any collider bake awaiting completion.
            foreach (var slot in m_Slots)
            {
                slot.GeometryRevision++;
                if (slot.Root != null) { slot.Root.gameObject.SetActive(false); Destroy(slot.Root.gameObject); }
                if (slot.DisplayMesh != null) Destroy(slot.DisplayMesh);
                if (slot.PickMesh != null) Destroy(slot.PickMesh);
                if (slot.Mesh.Mesh != null) Destroy(slot.Mesh.Mesh);
                if (slot.Material != null) Destroy(slot.Material);
                if (slot.StateTex != null) Destroy(slot.StateTex);
                if (slot.PaletteTex != null) Destroy(slot.PaletteTex);
            }
            m_Slots.Clear();
            InvalidatePick();
        }

        void ApplyRegionPalette()
        {
            if(!RegionNavigation)return;
            foreach(var slot in m_Slots)
            {
                slot.Material.shader=Resources.Load<Shader>("AnatomySelectionGlass");slot.Material.SetFloat("_GuideBody",1);slot.Material.SetFloat("_HighlightId",-1);slot.Material.renderQueue=3004;
            }
        }
    }
}
