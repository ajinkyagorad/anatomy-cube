using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Anatomy.EditorTools
{
    [InitializeOnLoad] public static class AnatomyAbdomenGeometryInventory
    {
        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly string directory = Environment.GetEnvironmentVariable("ANATOMY_GEOMETRY_INVENTORY_OUT");
        static Task job; static double entered = -1;
        [Serializable] sealed class Row
        {
            public string system, material, shader; public bool enabled, activeHierarchy, softEdges, offsetsPresent;
            public int vertices, indices, triangles, uniqueFullTuples, duplicateVertices, referencedVertices,
                uniqueReferencedTuples, allThreeFocusUnderThreshold, shaderDiscardedTriangles, ownerCount, strideBytes;
            public long vertexBytes, hypotheticalSavedVertexBytes;
            public List<Owner> owners = new List<Owner>();
        }
        [Serializable] sealed class Owner { public int localId, sourceId; public string name, source; }
        [Serializable] sealed class Report
        {
            public bool passed, deviceMeasured, hardwareFpsMeasured, runtimeDataRewritten;
            public string error, region = "abdomen-volume", scope = "Actual loaded cropped meshes; bit-exact per-system/material/source-identity tuples, hypothetical savings only";
            public bool wholeParts; public int expectedActiveBodyTriangles = 1689913, activeBodyTriangles,
                activeVertices, activeUniqueFullTuples, activeDuplicateVertices, activeDiscardedTriangles;
            public long activeHypotheticalSavedVertexBytes;
            public List<Row> systems = new List<Row>();
        }
        struct Key : IEquatable<Key>
        {
            readonly ulong a, b, c, d, e, f, g, h;
            static ulong Pair(float x, float y) => ((ulong)(uint)BitConverter.SingleToInt32Bits(x) << 32) | (uint)BitConverter.SingleToInt32Bits(y);
            public Key(Vector3 p, Vector3 n, Color color, Vector2 uv, Vector3 offset, int sourceId)
            {
                a = Pair(p.x, p.y); b = Pair(p.z, n.x); c = Pair(n.y, n.z);
                d = Pair(color.r, color.g); e = Pair(color.b, color.a); f = Pair(uv.x, uv.y);
                g = Pair(offset.x, offset.y); h = ((ulong)(uint)BitConverter.SingleToInt32Bits(offset.z) << 32) | (uint)sourceId;
            }
            public bool Equals(Key x) => a == x.a && b == x.b && c == x.c && d == x.d && e == x.e && f == x.f && g == x.g && h == x.h;
            public override bool Equals(object x) => x is Key key && Equals(key);
            public override int GetHashCode()
            {
                unchecked { int hash = 17; hash = hash * 31 ^ (int)a ^ (int)(a >> 32); hash = hash * 31 ^ (int)b ^ (int)(b >> 32);
                    hash = hash * 31 ^ (int)c ^ (int)(c >> 32); hash = hash * 31 ^ (int)d ^ (int)(d >> 32);
                    hash = hash * 31 ^ (int)e ^ (int)(e >> 32); hash = hash * 31 ^ (int)f ^ (int)(f >> 32);
                    hash = hash * 31 ^ (int)g ^ (int)(g >> 32); return hash * 31 ^ (int)h ^ (int)(h >> 32); }
            }
        }
        static AnatomyAbdomenGeometryInventory() { if (!string.IsNullOrEmpty(directory)) EditorApplication.update += Tick; }
        public static void Run()
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) throw new InvalidOperationException("Unique inventory directory required.");
            EditorSceneManager.OpenScene("Assets/Anatomy/Anatomy.unity", OpenSceneMode.Single); EditorApplication.isPlaying = true;
        }
        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            if (entered < 0) entered = EditorApplication.timeSinceStartup;
            if (job == null)
            {
                var viewer = UnityEngine.Object.FindFirstObjectByType<AnatomyViewer>();
                if (viewer != null) job = Inventory(viewer);
            }
            if (job != null && job.IsCompleted)
            {
                bool passed = !job.IsFaulted; if (job.IsFaulted) Debug.LogException(job.Exception);
                EditorApplication.update -= Tick; EditorApplication.Exit(passed ? 0 : 1);
            }
            else if (EditorApplication.timeSinceStartup - entered > 300)
            { Debug.LogError("Inventory exceeded bounded300second play loop"); EditorApplication.update -= Tick; EditorApplication.Exit(1); }
        }
        static async Task Settled(AnatomyViewer viewer)
        {
            double end = EditorApplication.timeSinceStartup + 150;
            while (viewer.RegionLoading || viewer.NavigationBusy || viewer.CurrentRegion == null)
            { if (EditorApplication.timeSinceStartup > end) throw new TimeoutException("Actual catalogue/region readiness"); await Task.Yield(); }
        }
        static object Field(object target, string name) => target.GetType().GetField(name, Fields).GetValue(target);
        static async Task Inventory(AnatomyViewer viewer)
        {
            var report = new Report(); string prefsKey = "AnatomyXR.Inspection.v1";
            string saved = PlayerPrefs.HasKey(prefsKey) ? PlayerPrefs.GetString(prefsKey) : null;
            try
            {
                await Settled(viewer);
                await viewer.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy); await Settled(viewer);
                viewer.ValidationUseWholeParts(false); await viewer.OpenRegionAsync("abdomen-volume", false, true); await Settled(viewer);
                viewer.SetColorMode(ColorMode.Anatomical); viewer.SetSurfaceMode(SurfaceMode.Opaque);
                viewer.SetBodyHeight(.3f); viewer.SetRegionExplosion(0);
                for (int frame = 0; frame < 8; frame++) await Task.Yield();
                report.wholeParts = viewer.WholeParts;
                var atlas = JsonUtility.FromJson<AnatomyAtlas>(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "anatomy-regions/abdomen-volume/atlas.json")));
                var sourceIds = new Dictionary<string, int>(); foreach (var entry in atlas.structures) sourceIds.Add(entry.source, entry.id);
                var slots = (IList)typeof(AnatomyViewer).GetField("m_Slots", Fields).GetValue(viewer);
                for (int index = 0; index < viewer.SystemCount; index++)
                {
                    object slot = slots[index]; var system = viewer.SystemAt(index);
                    var renderer = (MeshRenderer)Field(slot, "Renderer"); var filter = (MeshFilter)Field(slot, "Filter");
                    if (renderer == null || filter == null || filter.sharedMesh == null) throw new InvalidOperationException("Actual region mesh missing.");
                    var mesh = filter.sharedMesh; var material = renderer.sharedMaterial;
                    var row = new Row { system = system.SystemName, material = material != null ? material.name : "",
                        shader = material != null && material.shader != null ? material.shader.name : "",
                        enabled = renderer.enabled, activeHierarchy = renderer.gameObject.activeInHierarchy,
                        softEdges = material != null && material.HasProperty("_SoftEdges") && material.GetFloat("_SoftEdges") > .5f };
                    int[] globalIds = new int[system.Structures.Count];
                    for (int owner = 0; owner < system.Structures.Count; owner++)
                    {
                        var entry = system.Structures[owner];
                        if (!sourceIds.TryGetValue(entry.file, out globalIds[owner])) throw new InvalidOperationException("Unknown actual source owner: " + entry.file);
                        row.owners.Add(new Owner { localId = owner, sourceId = globalIds[owner], name = entry.name, source = entry.file });
                    }
                    row.ownerCount = globalIds.Length;
                    Vector3[] positions = mesh.vertices, normals = mesh.normals; Color[] colors = mesh.colors; Vector2[] uv = mesh.uv2;
                    var offsets = new List<Vector3>(); mesh.GetUVs(2, offsets); row.offsetsPresent = offsets.Count == positions.Length;
                    if (normals.Length != positions.Length || colors.Length != positions.Length || uv.Length != positions.Length || (offsets.Count != 0 && !row.offsetsPresent))
                        throw new InvalidOperationException("Attribute streams differ from actual vertex count.");
                    int[] indices = mesh.triangles; row.vertices = positions.Length; row.indices = indices.Length; row.triangles = indices.Length / 3;
                    var referenced = new bool[positions.Length];
                    for (int t = 0; t < indices.Length; t += 3)
                    {
                        for (int k = 0; k < 3; k++) { if (indices[t + k] < 0 || indices[t + k] >= positions.Length) throw new InvalidOperationException("Invalid actual triangle index."); referenced[indices[t + k]] = true; }
                        if (uv[indices[t]].y <= .005f && uv[indices[t + 1]].y <= .005f && uv[indices[t + 2]].y <= .005f) row.allThreeFocusUnderThreshold++;
                    }
                    var unique = new HashSet<Key>(positions.Length); var uniqueReferenced = new HashSet<Key>();
                    for (int vertex = 0; vertex < positions.Length; vertex++)
                    {
                        int owner = Mathf.RoundToInt(uv[vertex].x);
                        if (owner < 0 || owner >= globalIds.Length) throw new InvalidOperationException("Invalid actual source owner ID.");
                        var key = new Key(positions[vertex], normals[vertex], colors[vertex], uv[vertex], row.offsetsPresent ? offsets[vertex] : Vector3.zero, globalIds[owner]);
                        unique.Add(key); if (referenced[vertex]) { row.referencedVertices++; uniqueReferenced.Add(key); }
                    }
                    row.uniqueFullTuples = unique.Count; row.uniqueReferencedTuples = uniqueReferenced.Count;
                    row.duplicateVertices = row.vertices - row.uniqueFullTuples;
                    row.shaderDiscardedTriangles = row.softEdges ? row.allThreeFocusUnderThreshold : 0;
                    for (int stream = 0; stream < mesh.vertexBufferCount; stream++) row.strideBytes += mesh.GetVertexBufferStride(stream);
                    row.vertexBytes = (long)row.vertices * row.strideBytes; row.hypotheticalSavedVertexBytes = (long)row.duplicateVertices * row.strideBytes;
                    report.systems.Add(row);
                    if (row.enabled)
                    { report.activeBodyTriangles += row.triangles; report.activeVertices += row.vertices; report.activeUniqueFullTuples += row.uniqueFullTuples;
                        report.activeDuplicateVertices += row.duplicateVertices; report.activeDiscardedTriangles += row.shaderDiscardedTriangles; report.activeHypotheticalSavedVertexBytes += row.hypotheticalSavedVertexBytes; }
                    Debug.Log("[AnatomyGeometryInventory] " + row.system + " vertices=" + row.vertices + " unique=" + row.uniqueFullTuples + " triangles=" + row.triangles + " discarded=" + row.shaderDiscardedTriangles);
                    // The audit is not a per-frame implementation; release each large comparison set between systems.
                    unique.Clear(); uniqueReferenced.Clear(); await Task.Yield();
                }
                if (report.wholeParts || report.activeBodyTriangles != report.expectedActiveBodyTriangles) throw new InvalidOperationException("Inventory geometry does not match actual dense device baseline.");
                report.passed = true;
            }
            catch (Exception exception) { report.error = exception.ToString(); throw; }
            finally
            {
                if (saved == null) PlayerPrefs.DeleteKey(prefsKey); else PlayerPrefs.SetString(prefsKey, saved); PlayerPrefs.Save();
                File.WriteAllText(Path.Combine(directory, "abdomen-geometry-inventory.json"), JsonUtility.ToJson(report, true));
            }
        }
    }
}
