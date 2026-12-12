#if ANATOMY_USB_AUTOMATION
using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace Anatomy
{
    [Serializable] internal sealed class UsbOpaqueProbeSnapshot
    {
        public bool saved, enabled;
        public string status, proof_hash;
        public int materials, renderers, owners, submitted_vertices, pre_render_checks;
        public long indices;
        public float arming_ms;
    }

    public partial class AnatomyViewer
    {
        const string UsbOpaqueKeyword = "ANATOMY_OPAQUE_NO_DISCARD";
        const long UsbOpaqueIndexLimit = 30000000;
        static readonly int[] UsbOpaqueTupleIds = {
            Shader.PropertyToID("_Solid"), Shader.PropertyToID("_Alpha"),
            Shader.PropertyToID("_Context"), Shader.PropertyToID("_PreviewLayers"),
            Shader.PropertyToID("_UseVertexAlpha"), Shader.PropertyToID("_ClipOn"),
            Shader.PropertyToID("_ZWrite"), Shader.PropertyToID("_SrcBlend"),
            Shader.PropertyToID("_DstBlend"), Shader.PropertyToID("_Cull") };
        static readonly float[] UsbOpaqueTupleValues = { 1, 1, 0, 0, 0, 0, 1, 1, 0, 2 };
        static readonly int UsbOpaqueIsolateId = Shader.PropertyToID("_IsolateId");
        static readonly int UsbOpaqueSoftEdgesId = Shader.PropertyToID("_SoftEdges");
        static readonly int UsbOpaqueStateId = Shader.PropertyToID("_StateTex");
        static readonly int UsbOpaqueStateCountId = Shader.PropertyToID("_StateCount");

        sealed class UsbOpaqueSlotProof
        {
            internal SystemSlot Slot;
            internal MeshRenderer Renderer;
            internal Material Material;
            internal Shader Shader;
            internal Mesh Mesh;
            internal Texture2D State;
            internal bool Active;
            internal int Revision, AppliedRevision, Vertices, StateWidth;
            internal uint StateUpdate;
            internal float SoftEdges;
            internal long[] IndexCounts;
            internal bool[] Extracted, Filtered;
        }
        readonly List<UsbOpaqueSlotProof> usbOpaqueProofs = new List<UsbOpaqueSlotProof>(9);
        readonly Dictionary<Material, bool> usbOpaquePrior = new Dictionary<Material, bool>();
        readonly List<Material> usbOpaqueMaterialScratch = new List<Material>(1);
        bool usbOpaqueSaved, usbOpaqueRevocationPending;
        string usbOpaqueRegion, usbOpaqueStatus = "not_armed", usbOpaqueHash = "";
        int usbOpaqueRenderers, usbOpaqueOwners, usbOpaqueVertices, usbOpaqueChecks;
        long usbOpaqueIndices;
        float usbOpaqueArmingMs;

        static bool UsbOpaqueActive(SystemSlot slot) => slot.Renderer != null &&
            slot.Renderer.enabled && slot.Renderer.gameObject.activeInHierarchy;
        bool UsbOpaqueViewerReady() => LearningMode == AnatomyLearningMode.AdultAnatomy &&
            !NavigationBusy && !RegionLoading && !AdultSelectionPending && GeometryReady &&
            ClipMode == 0 && m_IsolatedSystem < 0 && m_Extracted.Count == 0 &&
            m_Root != null && m_Root.gameObject.activeInHierarchy && m_Slots.Count > 0 && m_Slots.Count <= 16;
        bool UsbOpaqueTuple(Material material)
        {
            if (material == null || material.shader == null || material.shader.name != "Anatomy/Structure" ||
                material.renderQueue != 2000 || material.IsKeywordEnabled("ANATOMY_FRAGMENT_REFERENCE") ||
                material.IsKeywordEnabled("ANATOMY_DEVELOPMENT") ||
                !material.shader.keywordSpace.FindKeyword(UsbOpaqueKeyword).isValid) return false;
            for (int i = 0; i < UsbOpaqueTupleIds.Length; i++)
                if (!material.HasProperty(UsbOpaqueTupleIds[i]) ||
                    material.GetFloat(UsbOpaqueTupleIds[i]) != UsbOpaqueTupleValues[i]) return false;
            if (!material.HasProperty(UsbOpaqueIsolateId) || !material.HasProperty(UsbOpaqueSoftEdgesId) ||
                !material.HasProperty(UsbOpaqueStateId) || !material.HasProperty(UsbOpaqueStateCountId)) return false;
            float isolate = material.GetFloat(UsbOpaqueIsolateId), soft = material.GetFloat(UsbOpaqueSoftEdgesId);
            return float.IsFinite(isolate) && isolate < 0 && float.IsFinite(soft) && (soft == 0 || soft == 1);
        }
        bool UsbOpaqueSingleBinding(SystemSlot slot)
        {
            usbOpaqueMaterialScratch.Clear(); slot.Renderer.GetSharedMaterials(usbOpaqueMaterialScratch);
            return usbOpaqueMaterialScratch.Count == 1 && usbOpaqueMaterialScratch[0] == slot.Material;
        }
        static void UsbOpaqueHashValue(ref ulong hash, uint value)
        {
            unchecked { hash ^= value; hash *= 1099511628211UL; }
        }
        static InvalidOperationException UsbOpaqueFailure(string reason) =>
            new InvalidOperationException("opaque_no_discard_" + reason);

        internal void UsbSetOpaqueNoDiscard(bool enabled)
        {
            if (!enabled) { UsbRestoreOpaqueNoDiscard(); return; }
            if (usbOpaqueSaved)
            {
                if (UsbValidateOpaqueNoDiscardBeforeRender()) throw UsbOpaqueFailure("prior_proof_revoked");
                return;
            }
            var clock = Stopwatch.StartNew();
            usbOpaqueProofs.Clear(); usbOpaquePrior.Clear();
            usbOpaqueIndices = 0; usbOpaqueRenderers = usbOpaqueOwners = usbOpaqueVertices = usbOpaqueChecks = 0;
            usbOpaqueHash = "";
            try
            {
                if (!UsbOpaqueViewerReady()) throw UsbOpaqueFailure("loaded_opaque_adult_required");
                usbOpaqueRegion = RegionKey;
                ulong digest = 14695981039346656037UL;
                foreach (var slot in m_Slots)
                {
                    var proof = new UsbOpaqueSlotProof { Slot = slot, Renderer = slot.Renderer,
                        Material = slot.Material, Active = UsbOpaqueActive(slot) };
                    usbOpaqueProofs.Add(proof);
                    if (!proof.Active) continue;
                    var material = slot.Material;
                    if (slot.Filter == null || !UsbOpaqueSingleBinding(slot) || !UsbOpaqueTuple(material) ||
                        material.IsKeywordEnabled(UsbOpaqueKeyword)) throw UsbOpaqueFailure("material_tuple_or_binding");
                    var mesh = slot.Filter.sharedMesh;
                    if (mesh == null || !mesh.isReadable || mesh != slot.DisplayMesh || mesh.vertexCount > 10000000 ||
                        mesh.subMeshCount < 1 || mesh.subMeshCount > 16 || slot.GeometryPending ||
                        slot.GeometryRevision != slot.AppliedGeometryRevision || slot.Count < 1 ||
                        slot.Extracted == null || slot.FilteredOut == null ||
                        slot.Extracted.Length < slot.Count || slot.FilteredOut.Length < slot.Count)
                        throw UsbOpaqueFailure("mesh_or_geometry_state");
                    var state = slot.StateTex;
                    if (state == null || !state.isReadable || material.GetTexture(UsbOpaqueStateId) != state ||
                        state.width != slot.Count || state.height != 1 || state.filterMode != FilterMode.Point ||
                        state.wrapMode != TextureWrapMode.Clamp || material.GetFloat(UsbOpaqueStateCountId) != state.width)
                        throw UsbOpaqueFailure("state_texture_binding");
                    uint uploaded = state.updateCount;
                    Color[] pixels = state.GetPixels(0);
                    if (pixels.Length != state.width || state.updateCount != uploaded)
                        throw UsbOpaqueFailure("state_texture_read");
                    var weights = new List<Vector2>(mesh.vertexCount); mesh.GetUVs(1, weights);
                    if (weights.Count != mesh.vertexCount) throw UsbOpaqueFailure("owner_focus_channel");
                    var visited = new bool[mesh.vertexCount]; var owners = new bool[slot.Count];
                    proof.Mesh = mesh; proof.Shader = material.shader; proof.State = state;
                    proof.Revision = slot.GeometryRevision; proof.AppliedRevision = slot.AppliedGeometryRevision;
                    proof.Vertices = mesh.vertexCount; proof.StateWidth = state.width; proof.StateUpdate = uploaded;
                    proof.SoftEdges = material.GetFloat(UsbOpaqueSoftEdgesId);
                    proof.Extracted = slot.Extracted; proof.Filtered = slot.FilteredOut;
                    proof.IndexCounts = new long[mesh.subMeshCount];
                    for (int sub = 0; sub < mesh.subMeshCount; sub++)
                    {
                        long count = (long)mesh.GetIndexCount(sub);
                        if (mesh.GetTopology(sub) != MeshTopology.Triangles || count < 0 || count % 3 != 0 ||
                            count > UsbOpaqueIndexLimit - usbOpaqueIndices) throw UsbOpaqueFailure("index_limit_or_topology");
                        int[] indices = mesh.GetIndices(sub, true);
                        if (indices.LongLength != count) throw UsbOpaqueFailure("index_count");
                        proof.IndexCounts[sub] = count; usbOpaqueIndices += count;
                        foreach (int index in indices)
                        {
                            if (index < 0 || index >= weights.Count) throw UsbOpaqueFailure("index_range");
                            UsbOpaqueHashValue(ref digest, (uint)index);
                            if (visited[index]) continue;
                            visited[index] = true; usbOpaqueVertices++;
                            Vector2 value = weights[index];
                            if (!float.IsFinite(value.x) || !float.IsFinite(value.y) || value.y != 1f)
                                throw UsbOpaqueFailure("submitted_focus_not_one");
                            if (value.x < 0 || value.x >= slot.Count || value.x != Mathf.Floor(value.x))
                                throw UsbOpaqueFailure("submitted_owner_range");
                            int owner = (int)value.x;
                            if (slot.Extracted[owner] || slot.FilteredOut[owner] || pixels[owner].r != 0f)
                                throw UsbOpaqueFailure("referenced_owner_hidden");
                            UsbOpaqueHashValue(ref digest, (uint)owner);
                            UsbOpaqueHashValue(ref digest, (uint)BitConverter.SingleToInt32Bits(value.y));
                            if (!owners[owner]) { owners[owner] = true; usbOpaqueOwners++; }
                        }
                    }
                    usbOpaqueRenderers++;
                    usbOpaquePrior.Add(material, material.IsKeywordEnabled(UsbOpaqueKeyword));
                }
                if (usbOpaqueRenderers == 0 || usbOpaqueIndices == 0) throw UsbOpaqueFailure("no_submitted_geometry");
                usbOpaqueHash = digest.ToString("x16");
                usbOpaqueSaved = true;
                foreach (var material in usbOpaquePrior.Keys) material.EnableKeyword(UsbOpaqueKeyword);
                if (UsbValidateOpaqueNoDiscardBeforeRender()) throw UsbOpaqueFailure("arming_state_changed");
                usbOpaqueStatus = "armed_proven_opaque";
            }
            catch (Exception error)
            {
                UsbRestoreOpaqueNoDiscard(); usbOpaqueStatus = error is InvalidOperationException ? error.Message : "opaque_no_discard_proof_failed";
                throw;
            }
            finally { clock.Stop(); usbOpaqueArmingMs = (float)clock.Elapsed.TotalMilliseconds; }
        }

        // Call at beginCameraRendering/onBeforeRender, never solely from Update.
        // No mesh indices, UVs, pixel arrays or hierarchy scans are read here.
        internal bool UsbValidateOpaqueNoDiscardBeforeRender()
        {
            if (!usbOpaqueSaved) return false;
            usbOpaqueChecks++;
            bool valid = UsbOpaqueViewerReady() && RegionKey == usbOpaqueRegion && m_Slots.Count == usbOpaqueProofs.Count;
            for (int i = 0; valid && i < usbOpaqueProofs.Count; i++)
            {
                var proof = usbOpaqueProofs[i]; var slot = m_Slots[i];
                valid = slot == proof.Slot && slot.Renderer == proof.Renderer && slot.Material == proof.Material &&
                        UsbOpaqueActive(slot) == proof.Active;
                if (!valid || !proof.Active) continue;
                var mesh = proof.Mesh; var state = proof.State; var material = proof.Material;
                valid = slot.Filter != null && slot.Filter.sharedMesh == mesh && slot.DisplayMesh == mesh &&
                    mesh != null && mesh.vertexCount == proof.Vertices && mesh.subMeshCount == proof.IndexCounts.Length &&
                    !slot.GeometryPending && slot.GeometryRevision == proof.Revision &&
                    slot.AppliedGeometryRevision == proof.AppliedRevision && slot.Extracted == proof.Extracted &&
                    slot.FilteredOut == proof.Filtered && slot.StateTex == state && state != null &&
                    state.updateCount == proof.StateUpdate && state.width == proof.StateWidth && state.height == 1 &&
                    state.filterMode == FilterMode.Point && state.wrapMode == TextureWrapMode.Clamp &&
                    material != null && material.shader == proof.Shader && UsbOpaqueSingleBinding(slot) &&
                    material.GetTexture(UsbOpaqueStateId) == state && material.GetFloat(UsbOpaqueStateCountId) == proof.StateWidth &&
                    UsbOpaqueTuple(material) && material.GetFloat(UsbOpaqueSoftEdgesId) == proof.SoftEdges &&
                    material.IsKeywordEnabled(UsbOpaqueKeyword);
                for (int sub = 0; valid && sub < proof.IndexCounts.Length; sub++)
                    valid = (long)mesh.GetIndexCount(sub) == proof.IndexCounts[sub] && mesh.GetTopology(sub) == MeshTopology.Triangles;
            }
            if (valid) return false;
            UsbRevokeOpaqueNoDiscard("pre_render_state_changed"); return true;
        }
        internal void UsbRevokeOpaqueNoDiscard(string reason)
        {
            if (!usbOpaqueSaved) return;
            UsbRestoreOpaqueNoDiscard(); usbOpaqueRevocationPending = true; usbOpaqueStatus = "revoked_" + reason;
        }
        internal bool UsbConsumeOpaqueRevocation()
        {
            bool pending = usbOpaqueRevocationPending; usbOpaqueRevocationPending = false; return pending;
        }
        internal void UsbRestoreOpaqueNoDiscard()
        {
            if (usbOpaqueSaved)
                foreach (var prior in usbOpaquePrior)
                    if (prior.Key != null)
                    { if (prior.Value) prior.Key.EnableKeyword(UsbOpaqueKeyword); else prior.Key.DisableKeyword(UsbOpaqueKeyword); }
            usbOpaqueSaved = false; usbOpaqueRevocationPending = false; usbOpaqueRegion = null;
            usbOpaquePrior.Clear(); usbOpaqueProofs.Clear(); usbOpaqueMaterialScratch.Clear();
            usbOpaqueStatus = "restored";
        }
        internal UsbOpaqueProbeSnapshot UsbOpaqueNoDiscardSnapshot() => new UsbOpaqueProbeSnapshot {
            saved = usbOpaqueSaved, enabled = usbOpaqueSaved, status = usbOpaqueStatus, proof_hash = usbOpaqueHash,
            materials = usbOpaquePrior.Count, renderers = usbOpaqueRenderers, owners = usbOpaqueOwners,
            submitted_vertices = usbOpaqueVertices, indices = usbOpaqueIndices,
            pre_render_checks = usbOpaqueChecks, arming_ms = usbOpaqueArmingMs };
    }
}
#endif
