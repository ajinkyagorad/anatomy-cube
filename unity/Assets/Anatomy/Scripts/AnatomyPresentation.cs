using System;
using UnityEngine;

namespace Anatomy
{
    public enum AnatomyLayerState { Hidden, Context, Active }

    /// <summary>Controls whether visible layers render as opaque surfaces or see-through context.</summary>
    public enum SurfaceMode { Opaque, SeeThrough }

    public partial class AnatomyViewer
    {
        public AnatomyLayerState LayerState(int index) => index >= 0 && index < m_Slots.Count
            ? m_Slots[index].Presentation : AnatomyLayerState.Hidden;

        // The app opens readable. Passive context is an explicit per-layer choice from
        // the wrist panel; making it the default made the first frame look like a washed
        // out x-ray and left the user with no visible solid mode to recover it.
        // Source9 contains coarse topographic region envelopes, not detailed skin.
        // Keep it available explicitly without obscuring selected adult anatomy.
        AnatomyLayerState InitialLayerState(string name, bool navigation)
        {
            if(navigation || DevelopmentActive || RegionKey=="brain-complete" ||
                (RegionKey!=null && RegionKey.StartsWith("system-",StringComparison.Ordinal)))
                return AnatomyLayerState.Active;
            // A selected adult region starts with bones + joints. Every other layer is
            // still loaded and can be explicitly enabled from Layers or ALL.
            int source=AnatomyFunction.SourceIndex(name);
            return source==1 || source==3 ? AnatomyLayerState.Active : AnatomyLayerState.Hidden;
        }

        public void ToggleLayer(int index)
        {
            if(RegionLoading)return;
            SetLayerState(index,LayerState(index)==AnatomyLayerState.Hidden?AnatomyLayerState.Active:AnatomyLayerState.Hidden);
        }
        public void ApplyLayerPreset(int preset)
        {
            if(RegionLoading||RegionNavigation)return;
            ClearFocus();
            if(preset==1 && DevelopmentActive)SetSurfaceOpacity(.65f);
            for(int i=0;i<SystemCount;i++)
            {
                int source=AnatomyFunction.SourceIndex(SystemAt(i).SystemName);
                bool show=DevelopmentActive
                    ? preset==0 || (preset==1?i!=0:preset==2?(i==2||i==3||i==6):i==1)
                    : preset==0 || (preset==1?(source!=4&&source!=9):preset==2?source<=3:(source>=4&&source!=9));
                SetLayerState(i,show?AnatomyLayerState.Active:AnatomyLayerState.Hidden);
            }
        }

        public void CycleLayerState(int index)
        {
            if (RegionLoading || index < 0 || index >= m_Slots.Count) return;
            SetLayerState(index, (AnatomyLayerState)(((int)LayerState(index) + 1) % 3));
        }

        public void SetLayerState(int index, AnatomyLayerState state)
        {
            if (index < 0 || index >= m_Slots.Count) return;
            if (IsIsolated) ClearIsolate();
            var slot = m_Slots[index];
            slot.Presentation = state;
            slot.UserVisible = state != AnatomyLayerState.Hidden;
            if (state != AnatomyLayerState.Active && m_HighlightSystem == index) ClearHighlight();
            if (state != AnatomyLayerState.Active && m_HoverSystem == index) ClearHover();
            if (state != AnatomyLayerState.Active && m_LastSystem == index)
                m_LastSystem = m_LastStructure = -1;
            PushSurface(slot); PushVisibility(slot); InvalidatePick();
        }

        // Passive context remains smoothly transparent and never captures rays.
        bool ContextLayer(SystemSlot slot) => slot.Presentation == AnatomyLayerState.Context ||
            (m_IsolatedSystem >= 0 && m_Slots.IndexOf(slot) != m_IsolatedSystem);

        static bool IsSurfaceLayer(string name) =>
            !string.IsNullOrEmpty(name) &&
            (name.StartsWith("9:") || name.StartsWith("4:") || name.StartsWith("2:"));

        public SurfaceMode Surface { get; private set; } = SurfaceMode.Opaque;
        public string SurfaceLabel => Surface == SurfaceMode.Opaque ? "OPAQUE" : "SEE-THROUGH";
        public float SurfaceOpacity { get; private set; } = .55f;
        public float EffectiveOpacity => Surface == SurfaceMode.Opaque ? 1f : SurfaceOpacity;
        public void AdjustOpacity(float delta) => SetSurfaceOpacity(EffectiveOpacity + delta);
        public void SetSurfaceOpacity(float value)
        {
            SurfaceOpacity = Mathf.Clamp(value, .15f, 1f);
            SetSurfaceMode(SurfaceOpacity >= .999f ? SurfaceMode.Opaque : SurfaceMode.SeeThrough);
        }

        /// <summary>
        /// Makes the global surface choice concrete. Opaque promotes every visible
        /// context layer so the choice is immediately legible. Transparency preserves
        /// explicit layer choices; a global opacity must not silently demote tissue.
        /// </summary>
        public void SetSurfaceMode(SurfaceMode mode)
        {
            if (mode == SurfaceMode.Opaque && IsIsolated) ClearIsolate();
            Surface = mode;
            foreach (var slot in m_Slots)
            {
                if (slot.Presentation == AnatomyLayerState.Hidden) continue;
                if (mode == SurfaceMode.Opaque)
                {
                    if (slot.Presentation == AnatomyLayerState.Context)
                        slot.Presentation = AnatomyLayerState.Active;
                }
                PushSurface(slot);
                PushVisibility(slot);
            }
            foreach (var piece in m_Extracted)
            {
                if (piece == null || piece.IsHub) continue;
                var material=piece.GetComponent<Renderer>()?.sharedMaterial;
                if(material==null)continue;
                bool solid=mode==SurfaceMode.Opaque;
                material.SetFloat(SolidId,solid?1:0);
                material.SetFloat(ZWriteId,solid?1:0);
                material.SetFloat(AlphaId,solid?1:SurfaceOpacity);
                material.SetFloat(SrcBlendId,solid?1:5);material.SetFloat(DstBlendId,solid?0:10);
                material.SetFloat("_Cull",solid?2:0);material.SetFloat("_Context",0);
                material.SetFloat("_ContextAlpha",SurfaceOpacity*.30f);
                material.renderQueue=solid?2000:3000;
            }
            m_MovementView?.ApplyStyle(Coloring,EffectiveOpacity);
            m_KneeView?.ApplyStyle(Coloring,EffectiveOpacity);
            m_MovementBody?.ApplyStyle(Coloring,EffectiveOpacity);
            InvalidatePick();
        }

        public void ClearFocus() { ClearIsolate(); ClearHighlight(); }
        public void FocusStructure(int system, int structure)
        {
            if (system < 0 || system >= m_Slots.Count || structure < 0 || structure >= m_Slots[system].Count) return;
            SetLayerState(system, AnatomyLayerState.Active);
            m_LastSystem = system; m_LastStructure = structure;
            ApplyIsolate(system, structure);
        }

        public void ScaleRegion(float factor)
        {
            if (factor > 0 && !RegionLoading) SetBodyHeight(BodyHeight * factor);
        }

        bool m_ExplosionPreviewActive;
        float m_ExplosionPreviewAmount;
        public bool ExplosionPreviewActive => m_ExplosionPreviewActive;
        public void PrepareExplosionOffsets()
        {
            if(!RegionalDetail)return;
            foreach(var slot in m_Slots)
            {
                if(slot.ExplosionOffsets!=null)continue;
                var ids=slot.Mesh.Mesh.uv2;var offsets=new Vector3[slot.Count];
                for(int i=0;i<offsets.Length;i++)offsets[i]=StructureOffset(slot,i,1);
                slot.ExplosionOffsets=new Vector3[ids.Length];
                for(int i=0;i<ids.Length;i++){int id=Mathf.RoundToInt(ids[i].x);if(id>=0&&id<offsets.Length)slot.ExplosionOffsets[i]=offsets[id];}
                slot.Mesh.Mesh.SetUVs(2,slot.ExplosionOffsets);
                if(slot.DisplayMesh!=null)slot.DisplayMesh.SetUVs(2,slot.ExplosionOffsets);
                var bounds=slot.Mesh.Mesh.bounds;var low=Vector3.zero;var high=Vector3.zero;
                foreach(var offset in offsets){low=Vector3.Min(low,offset);high=Vector3.Max(high,offset);}
                var min=bounds.min;var max=bounds.max;bounds.Encapsulate(min+low);bounds.Encapsulate(max+high);slot.ExplosionBounds=bounds;
                if(slot.DisplayMesh!=null)slot.CommittedBounds=slot.DisplayMesh.bounds;
            }
        }
        public void PreviewRegionExplosion(float amount)
        {
            if(RegionLoading||RegionNavigation||!GeometryReady)return;
            PrepareExplosionOffsets();m_ExplosionPreviewActive=true;m_ExplosionPreviewAmount=Mathf.Clamp01(amount);
            foreach(var slot in m_Slots){PushExplosionPreview(slot);if(slot.Collider!=null)slot.Collider.enabled=false;}
        }
        void PushExplosionPreview(SystemSlot slot)
        {
            float delta=(m_ExplosionPreviewActive?m_ExplosionPreviewAmount:BurstAmount)-slot.AppliedBurstAmount;
            if(slot.Material!=null)slot.Material.SetFloat("_ExplosionPreview",delta);
            if(slot.DisplayMesh!=null&&slot.ExplosionOffsets!=null)slot.DisplayMesh.bounds=m_ExplosionPreviewActive||Mathf.Abs(delta)>.0001f?slot.ExplosionBounds:slot.CommittedBounds;
        }
        public void CommitRegionExplosion(float amount)
        {
            m_ExplosionPreviewActive=false;SetRegionExplosion(amount);
            foreach(var slot in m_Slots){PushExplosionPreview(slot);PushVisibility(slot);}
        }
        public void CancelExplosionPreview()
        {
            if(!m_ExplosionPreviewActive)return;m_ExplosionPreviewActive=false;
            foreach(var slot in m_Slots){PushExplosionPreview(slot);PushVisibility(slot);}
        }

        public void SetRegionExplosion(float amount)
        {
            if (RegionNavigation || RegionLoading || !GeometryReady) return;
            amount = Mathf.Clamp01(amount);
            if (amount > 0 && Mathf.Approximately(BurstAmount, amount)) return;
            if(amount == 0) ReturnAllPieces();
            m_Grab?.AbandonAll();
            m_ExplosionPreviewActive=false;
            BurstAmount = amount; Burst3D = amount > 0; m_Explode = 0;
            foreach (var slot in m_Slots)
            {
                slot.PoseIsUserSet = false; slot.HomePosition = m_LayoutOffset;
                slot.HomeRotation = Quaternion.identity; slot.HomeScale = Vector3.one;
                slot.Root.localPosition = slot.HomePosition;
                slot.Root.localRotation = Quaternion.identity; slot.Root.localScale = Vector3.one;
                PushState(slot);PushExplosionPreview(slot);
            }
            HideExplodeLabels();
        }

        Vector3 StructureOffset(SystemSlot slot, int id) => StructureOffset(slot,id,BurstAmount);
        Vector3 StructureOffset(SystemSlot slot, int id,float amount)
        {
            if (!RegionalDetail || amount <= 0 || slot.Mesh.SystemName.StartsWith("1:")) return Vector3.zero;
            var region = new Bounds(); bool found = false;
            Vector3 center = Vector3.zero;
            foreach (var s in m_Slots)
            {
                if (!found) { region = s.Mesh.Mesh.bounds; found = true; }
                else region.Encapsulate(s.Mesh.Mesh.bounds);
                if (s.Mesh.SystemName.StartsWith("1:")) center = s.Mesh.Mesh.bounds.center;
            }
            if (center == Vector3.zero) center = region.center;
            var point = slot.Mesh.StructureBounds[id].center;
            Vector3 delta = point - center;
            // Preserve the long axis of a hand/limb; spread radially around its bone axis.
            var size = region.size; int axis = size.y >= size.x && size.y >= size.z ? 1 : size.x >= size.z ? 0 : 2;
            delta[axis] *= .15f;
            if (delta.sqrMagnitude < 1e-8f)
                delta = new Vector3(Mathf.Cos(id * 2.39996f), .1f, Mathf.Sin(id * 2.39996f));
            float distance = Mathf.Max(size.x, Mathf.Max(size.y, size.z)) * .40f * amount;
            return delta.normalized * distance;
        }

        Vector3[] PresentedVertices(SystemSlot slot)
        {
            // Joint Action deforms on the GPU from the rest pose (AnatomyJointArticulation).
            if (BiomechanicsActive) return null;
            if (!RegionalDetail || BurstAmount <= 0) return null;
            var vertices = slot.Mesh.Mesh.vertices;
            var identity = slot.Mesh.Mesh.uv2;
            var offsets = new Vector3[slot.Count];
            for (int i = 0; i < offsets.Length; i++) offsets[i] = StructureOffset(slot, i);
            for (int i = 0; i < vertices.Length; i++)
            {
                int id = Mathf.RoundToInt(identity[i].x);
                if (id >= 0 && id < offsets.Length) vertices[i] += offsets[id];
            }
            return vertices;
        }

        public void ArrangeLooseParts()
        {
            if (m_Root == null) return;
            m_Grab?.AbandonAll();
            var camera = HeadRig.FindHeadCamera();
            Vector3 right = HeadRig.FlatRight(camera != null ? camera.transform : null);
            Vector3 up = Vector3.up;
            int i = 0;
            foreach (var piece in m_Extracted)
            {
                if (piece == null) continue;
                var mesh = piece.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null) continue;
                float extent = Mathf.Max(mesh.bounds.size.x, Mathf.Max(mesh.bounds.size.y, mesh.bounds.size.z));
                float scale = Mathf.Min(piece.OriginalScale.x, .085f / Mathf.Max(extent, .0001f));
                piece.transform.localScale = Vector3.one * scale;
                Vector3 target = m_Root.position + right * (BodyHeight * .75f + .10f + (i % 3) * .12f) + up * (.12f - (i / 3) * .12f);
                piece.transform.position += target - piece.transform.TransformPoint(mesh.bounds.center);
                i++;
            }
        }
    }
}
