using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// Sequence batching (round 8). BREATHING ran at 50-62 FPS with the CPU at ~20 ms: a sequence drew each of its ~260
    /// filtered chunk meshes on its own, twice with SEE INSIDE (683 draws a frame), and on Quest each draw costs the main
    /// thread more than its triangles cost the GPU. Once a sequence's chunk meshes are built, they are merged into groups
    /// (same system, neighbours in space, up to ~20k triangles / 60k vertices) at FULL resolution: the 16-bit positions
    /// are re-quantised to the group's bounds (sub-0.01 mm here), the structure id and the body-space normal copied as they
    /// are, so the shader cannot tell. ~30 draws instead of ~500. The budget still sheds the farthest resting groups
    /// first; groups holding a live structure always draw. The per-chunk meshes stay for the x-ray overlay and the
    /// sub-cube, which draw only the live few.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        sealed class StoryGroup
        {
            public int System, Vessel = -1; public Mesh Mesh; public int Tris; public Matrix4x4 Local; public Vector3 Centre;
            public readonly List<int> Members = new List<int>();   // indices into m_StoryMeshes
        }

        const int GroupMaxTris = 20000, GroupMaxVerts = 60000;
        readonly List<StoryGroup> m_StoryGroups = new List<StoryGroup>();
        int m_GroupsBuilt = -1;   // -1: not planned yet
        readonly List<int> m_GroupOrder = new List<int>();
        bool[] m_GroupLive = new bool[0];
        int m_GroupOrderVersion = -1;
        public static bool BatchSequences = true;
        public int StoryDraws { get; private set; }

        bool StoryGroupsReady => m_GroupsBuilt >= 0 && m_GroupsBuilt == m_StoryGroups.Count && m_StoryGroups.Count > 0;

        void ClearStoryGroups()
        {
            foreach (var g in m_StoryGroups) if (g.Mesh != null) Destroy(g.Mesh);
            m_StoryGroups.Clear(); m_GroupsBuilt = -1; m_GroupOrderVersion = -1;
        }

        /// <summary>Plan the groups once every chunk mesh is built, then merge a few per frame.</summary>
        void BuildStoryGroups()
        {
            if (!BatchSequences || m_StoryBuilt < m_StoryChunks.Count || m_StoryMeshes.Count == 0) return;
            if (m_GroupsBuilt < 0) PlanStoryGroups();
            for (int n = 0; n < 2 && m_GroupsBuilt < m_StoryGroups.Count; n++, m_GroupsBuilt++) MergeGroup(m_StoryGroups[m_GroupsBuilt]);
        }

        void PlanStoryGroups()
        {
            m_StoryGroups.Clear();
            // Neighbours together: chunks of each system in Morton (Z-curve) order of their centres.
            Vector3 lo = m_BodyMin, size = Vector3.Max(m_BodyMax - m_BodyMin, Vector3.one * 1e-3f);
            var order = new List<(int sys, ulong key, int k)>();
            for (int k = 0; k < m_StoryMeshes.Count; k++)
            {
                var (s, i, _, _) = m_StoryMeshes[k];
                ref var c = ref Geo(s).Chunks[i];
                var mid = (c.Min + c.Max) * 0.5f;
                order.Add((s, Morton(Vector3.Scale(mid - lo, new Vector3(1f / size.x, 1f / size.y, 1f / size.z))), k));
            }
            order.Sort((a, b) => a.sys != b.sys ? a.sys.CompareTo(b.sys) : a.key.CompareTo(b.key));
            // A spatial chunk can include several blood vessels. Batch each
            // structure separately here so a pulse never submits its neighbours.
            if (CirculationLesson)
            {
                var byStructure = new Dictionary<(int,int), (StoryGroup group,int verts)>();
                foreach (var (sys, _, k) in order)
                {
                    int i=m_StoryMeshes[k].chunk, count=Geo(sys).Chunks[i].Verts;
                    foreach (int id in Geo(sys).ChunkIds[i])
                    {
                        if (!m_StoryIdSet.Contains(id)) continue;
                        if (!byStructure.TryGetValue((sys,id),out var batch) || batch.verts+count>GroupMaxVerts)
                        {
                            batch = (new StoryGroup { System=sys, Vessel=id },0);
                            m_StoryGroups.Add(batch.group);
                        }
                        batch.group.Members.Add(k);
                        byStructure[(sys,id)]=(batch.group, batch.verts+count);
                    }
                }
                m_GroupsBuilt=0;
                m_GroupOrderVersion=-1;
                return;
            }
            StoryGroup g = null; int tris = 0, verts = 0;
            foreach (var (s, _, k) in order)
            {
                var (_, i, _, t) = m_StoryMeshes[k];
                int v = Geo(s).Chunks[i].Verts;
                if (g == null || g.System != s || tris + t > GroupMaxTris || verts + v > GroupMaxVerts)
                {
                    g = new StoryGroup { System = s }; m_StoryGroups.Add(g); tris = 0; verts = 0;
                }
                g.Members.Add(k); tris += t; verts += v;
            }
            m_GroupsBuilt = 0;
        }

        static ulong Morton(Vector3 f)
        {
            ulong Spread(uint x) { ulong r = 0; for (int b = 0; b < 10; b++) r |= (ulong)((x >> b) & 1u) << (3 * b); return r; }
            uint X = (uint)Mathf.Clamp(f.x * 1023f, 0f, 1023f), Y = (uint)Mathf.Clamp(f.y * 1023f, 0f, 1023f), Z = (uint)Mathf.Clamp(f.z * 1023f, 0f, 1023f);
            return Spread(X) | (Spread(Y) << 1) | (Spread(Z) << 2);
        }

        /// <summary>One group's chunks, filtered to the sequence's structures, in one mesh (vertices compacted and re-quantised).</summary>
        void MergeGroup(StoryGroup g)
        {
            var geo = Geo(g.System); var bytes = geo.Bytes;
            Vector3 mn = Vector3.positiveInfinity, mx = Vector3.negativeInfinity;
            foreach (int k in g.Members) { ref var c = ref geo.Chunks[m_StoryMeshes[k].chunk]; mn = Vector3.Min(mn, c.Min); mx = Vector3.Max(mx, c.Max); }
            Vector3 ext = Vector3.Max(mx - mn, Vector3.one * 1e-6f);
            var vb = new List<byte>((g.Vessel>=0?2048:GroupMaxVerts) * Stride); var ib = new List<ushort>((g.Vessel>=0?4096:GroupMaxTris) * 3);
            int nv = 0;
            foreach (int k in g.Members)
            {
                ref var c = ref geo.Chunks[m_StoryMeshes[k].chunk];
                var map = new int[c.Verts]; for (int v = 0; v < map.Length; v++) map[v] = -1;
                Vector3 cext = (c.Max - c.Min) / 65535f;
                int io = (int)c.IdxOff;
                for (int t = 0; t < c.Tris; t++)
                {
                    int a0 = bytes[io + t * 6] | (bytes[io + t * 6 + 1] << 8);
                    int vo0 = (int)c.VertOff + a0 * Stride;
                    int structure=bytes[vo0 + 6] | (bytes[vo0 + 7] << 8);
                    if (g.Vessel>=0 ? structure!=g.Vessel : !m_StoryIdSet.Contains(structure)) continue;
                    for (int j = 0; j < 3; j++)
                    {
                        int a = bytes[io + t * 6 + j * 2] | (bytes[io + t * 6 + j * 2 + 1] << 8);
                        if (map[a] < 0)
                        {
                            map[a] = nv++;
                            int vo = (int)c.VertOff + a * Stride;
                            for (int ax = 0; ax < 3; ax++)
                            {
                                float p = c.Min[ax] + (bytes[vo + ax * 2] | (bytes[vo + ax * 2 + 1] << 8)) * cext[ax];
                                int q = Mathf.Clamp(Mathf.RoundToInt((p - mn[ax]) / ext[ax] * 65535f), 0, 65535);
                                vb.Add((byte)(q & 255)); vb.Add((byte)(q >> 8));
                            }
                            for (int b = 6; b < Stride; b++) vb.Add(bytes[vo + b]);   // id, normal: unchanged
                        }
                        ib.Add((ushort)map[a]);
                    }
                }
            }
            g.Tris = ib.Count / 3;
            g.Local = BoundsMatrix(mn, mx);
            var cen = (mn + mx) * 0.5f; if (FlipX) cen.x = -cen.x; g.Centre = cen;
            if (g.Tris == 0) return;
            var m = new Mesh { name = "story group", indexFormat = IndexFormat.UInt16 };
            m.SetVertexBufferParams(nv, Layout);
            m.SetVertexBufferData(vb.ToArray(), 0, 0, nv * Stride, 0, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            m.SetIndexBufferParams(ib.Count, IndexFormat.UInt16);
            m.SetIndexBufferData(ib, 0, 0, ib.Count, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            m.subMeshCount = 1;
            m.SetSubMesh(0, new SubMeshDescriptor(0, ib.Count), MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            m.bounds = new Bounds(new Vector3(0.5f, 0.5f, 0.5f), Vector3.one);
            m.UploadMeshData(true);
            g.Mesh = m;
        }

        /// <summary>The unit-cube-to-body matrix for 16-bit positions quantised over [min, max] (as ChunkMatrix).</summary>
        Matrix4x4 BoundsMatrix(Vector3 min, Vector3 max)
        {
            var ext = max - min;
            var local = Matrix4x4.TRS(min, Quaternion.identity, new Vector3(Mathf.Max(ext.x, 1e-6f), Mathf.Max(ext.y, 1e-6f), Mathf.Max(ext.z, 1e-6f)));
            return FlipX ? Matrix4x4.Scale(new Vector3(-1, 1, 1)) * local : local;
        }

        /// <summary>Live groups first, then the rest nearest the action first (rebuilt when the live set changes).</summary>
        void GroupDrawOrder()
        {
            if (m_GroupOrderVersion == m_Story.LiveVersion && m_GroupOrder.Count == m_StoryGroups.Count) return;
            m_GroupOrderVersion = m_Story.LiveVersion;
            StoryDrawOrder();   // per chunk: which are live
            int n = m_StoryGroups.Count;
            if (m_GroupLive.Length < n) m_GroupLive = new bool[n * 2];
            var lb = m_Story.LiveBounds(out bool any);
            Vector3 c = any ? lb.center : m_Story.ShownBounds().center;
            var key = new float[n];
            m_GroupOrder.Clear();
            for (int k = 0; k < n; k++)
            {
                int vessel=m_StoryGroups[k].Vessel;
                bool live = vessel>=0 && m_StoryLiveIds.Contains(vessel);
                if (vessel<0) foreach (int m in m_StoryGroups[k].Members) if (m < m_StoryLiveChunk.Length && m_StoryLiveChunk[m]) { live = true; break; }
                m_GroupLive[k] = live;
                key[k] = live ? -1f : (m_StoryGroups[k].Centre - c).sqrMagnitude;
                m_GroupOrder.Add(k);
            }
            m_GroupOrder.Sort((a, b) => key[a].CompareTo(key[b]));
        }

        /// <summary>The sequence's resting and live parts, merged: returns the triangles drawn (glass pass counted at a quarter).</summary>
        int DrawStoryGroups(Matrix4x4 body2world, bool see, float cap)
        {
            GroupDrawOrder();
            int total = 0, draws = 0;
            foreach (int k in m_GroupOrder)
            {
                var g = m_StoryGroups[k];
                if (g.Mesh == null) continue;
                if (CirculationLesson && !m_GroupLive[k]) continue;
                if (!m_GroupLive[k] && total + g.Tris > cap) { m_StoryDropped += g.Tris; continue; }
                var m = body2world * g.Local;
                Graphics.RenderMesh(new RenderParams(m_Systems[g.System].Story) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer }, g.Mesh, 0, m);
                total += g.Tris; draws++;
                if (see)
                {
                    Graphics.RenderMesh(new RenderParams(m_Systems[g.System].Ghost) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer }, g.Mesh, 0, m);
                    total += g.Tris / 4; draws++;
                }
            }
            StoryDraws = draws;
            return total;
        }
    }
}
