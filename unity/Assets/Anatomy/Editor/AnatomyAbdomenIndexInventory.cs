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
    [InitializeOnLoad] public static class AnatomyAbdomenIndexInventory
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly string directory = Environment.GetEnvironmentVariable("ANATOMY_INDEX_INVENTORY_OUT");
        static Task job; static double started = -1;
        [Serializable] sealed class Cache { public string policy, order; public int size; public long simulatedInvocations; public double acmr, atvr; }
        [Serializable] sealed class Part { public int owner, triangles; public string name, source; public Vector3 center, size; }
        [Serializable] sealed class Row
        {
            public string system; public int vertices, referencedVertices, triangles, indices, reorderedTriangles;
            public bool enabled, orientedTriangleMultisetPreserved, uniformOwnerTriangles, vertexOrderPreserved;
            public double optimizeSeconds; public List<Cache> caches = new List<Cache>(); public List<Part> parts = new List<Part>();
        }
        [Serializable] sealed class Report
        {
            public bool passed, deviceMeasured, runtimeMeshModified; public string error;
            public string scope = "CPU cache models and Unity OptimizeIndexBuffers on diagnostic clones only; not Adreno counters or FPS";
            public int activeTriangles, activeVertices; public long activeIndices, noCacheInvocationCeiling, idealInfiniteCacheInvocations;
            public List<Row> systems = new List<Row>();
        }
        static AnatomyAbdomenIndexInventory() { if (!string.IsNullOrEmpty(directory)) EditorApplication.update += Tick; }
        public static void Run()
        { if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) throw new InvalidOperationException("Unique index evidence required"); EditorSceneManager.OpenScene("Assets/Anatomy/Anatomy.unity", OpenSceneMode.Single); EditorApplication.isPlaying = true; }
        static void Tick()
        {
            if (!EditorApplication.isPlaying) return; if (started < 0) started = EditorApplication.timeSinceStartup;
            if (job == null) { var v = UnityEngine.Object.FindFirstObjectByType<AnatomyViewer>(); if (v != null) job = Inventory(v); }
            if (job != null && job.IsCompleted) { if (job.IsFaulted) Debug.LogException(job.Exception); EditorApplication.update -= Tick; EditorApplication.Exit(job.IsFaulted ? 1 : 0); }
            else if (EditorApplication.timeSinceStartup - started > 300) { Debug.LogError("Bounded index inventory timeout"); EditorApplication.update -= Tick; EditorApplication.Exit(1); }
        }
        static async Task Ready(AnatomyViewer v)
        { double end = EditorApplication.timeSinceStartup + 150; while (v.RegionLoading || v.NavigationBusy || v.CurrentRegion == null) { if (EditorApplication.timeSinceStartup > end) throw new TimeoutException("Index loader readiness"); await Task.Yield(); } }
        static object Field(object o, string name) => o.GetType().GetField(name, F).GetValue(o);
        static (int, int, int) Triangle(int a, int b, int c) => a <= b && a <= c ? (a, b, c) : b <= a && b <= c ? (b, c, a) : (c, a, b);
        static long CacheMisses(int[] indices, int vertices, int size, bool lru)
        {
            var present = new bool[vertices]; var stamp = new int[vertices]; var cache = new int[size]; int filled = 0, cursor = 0, tick = 0; long misses = 0;
            foreach (int vertex in indices)
            {
                tick++;
                if (!present[vertex])
                {
                    misses++; int slot; bool replacing = filled == size;
                    if (!replacing) slot = filled++;
                    else if (!lru) { slot = cursor; cursor = (cursor + 1) % size; }
                    else { slot = 0; for (int i = 1; i < size; i++) if (stamp[cache[i]] < stamp[cache[slot]]) slot = i; }
                    if (replacing) present[cache[slot]] = false;
                    cache[slot] = vertex; present[vertex] = true;
                }
                stamp[vertex] = tick;
            }
            return misses;
        }
        static void Models(Row row, int[] indices, string order)
        {
            foreach (int size in new[] { 16, 32, 64 })
            {
                long invocations = CacheMisses(indices, row.vertices, size, false);
                row.caches.Add(new Cache { policy = "FIFO", order = order, size = size, simulatedInvocations = invocations, acmr = invocations / (double)row.triangles, atvr = invocations / (double)row.referencedVertices });
            }
            long lru = CacheMisses(indices, row.vertices, 32, true);
            row.caches.Add(new Cache { policy = "LRU", order = order, size = 32, simulatedInvocations = lru, acmr = lru / (double)row.triangles, atvr = lru / (double)row.referencedVertices });
        }
        static async Task Inventory(AnatomyViewer v)
        {
            var report = new Report(); const string key = "AnatomyXR.Inspection.v1"; string prefs = PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key) : null;
            try
            {
                await Ready(v); await v.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy); await Ready(v);
                v.ValidationUseWholeParts(false); await v.OpenRegionAsync("abdomen-volume", false, true); await Ready(v);
                v.SetColorMode(ColorMode.Anatomical); v.SetSurfaceMode(SurfaceMode.Opaque); v.SetBodyHeight(.3f); v.SetRegionExplosion(0);
                for (int i = 0; i < 8; i++) await Task.Yield();
                var slots = (IList)typeof(AnatomyViewer).GetField("m_Slots", F).GetValue(v);
                for (int system = 0; system < v.SystemCount; system++)
                {
                    var source = v.SystemAt(system); var slot = slots[system]; var renderer = (MeshRenderer)Field(slot, "Renderer"); var filter = (MeshFilter)Field(slot, "Filter"); var mesh = filter.sharedMesh;
                    int[] before = mesh.triangles; var uv = mesh.uv2; var positions = mesh.vertices;
                    var row = new Row { system = source.SystemName, enabled = renderer.enabled, vertices = mesh.vertexCount, indices = before.Length, triangles = before.Length / 3, uniformOwnerTriangles = true };
                    var referenced = new bool[row.vertices]; var count = new int[source.Structures.Count]; var original = new Dictionary<(int, int, int), int>();
                    for (int t = 0; t < before.Length; t += 3)
                    {
                        int a = before[t], b = before[t + 1], c = before[t + 2]; referenced[a] = referenced[b] = referenced[c] = true;
                        int owner = Mathf.RoundToInt(uv[a].x); if (Mathf.RoundToInt(uv[b].x) != owner || Mathf.RoundToInt(uv[c].x) != owner) row.uniformOwnerTriangles = false;
                        count[owner]++; var tri = Triangle(a, b, c); original.TryGetValue(tri, out int value); original[tri] = value + 1;
                    }
                    foreach (bool value in referenced) if (value) row.referencedVertices++;
                    for (int owner = 0; owner < count.Length; owner++) row.parts.Add(new Part { owner = owner, name = source.Structures[owner].name, source = source.Structures[owner].file, triangles = count[owner], center = source.StructureBounds[owner].center, size = source.StructureBounds[owner].size });
                    Models(row, before, "existing");
                    // Diagnostic clone only: never touch the live index buffer or picking lookup.
                    var clone = UnityEngine.Object.Instantiate(mesh);
                    try
                    {
                        var watch = System.Diagnostics.Stopwatch.StartNew(); clone.OptimizeIndexBuffers(); watch.Stop(); row.optimizeSeconds = watch.Elapsed.TotalSeconds;
                        int[] after = clone.triangles; var afterPositions = clone.vertices; row.vertexOrderPreserved = afterPositions.Length == positions.Length;
                        for (int i = 0; row.vertexOrderPreserved && i < positions.Length; i++) row.vertexOrderPreserved = BitConverter.SingleToInt32Bits(positions[i].x) == BitConverter.SingleToInt32Bits(afterPositions[i].x) && BitConverter.SingleToInt32Bits(positions[i].y) == BitConverter.SingleToInt32Bits(afterPositions[i].y) && BitConverter.SingleToInt32Bits(positions[i].z) == BitConverter.SingleToInt32Bits(afterPositions[i].z);
                        row.orientedTriangleMultisetPreserved = after.Length == before.Length;
                        for (int t = 0; t < after.Length; t += 3)
                        {
                            if (after[t] != before[t] || after[t + 1] != before[t + 1] || after[t + 2] != before[t + 2]) row.reorderedTriangles++;
                            var tri = Triangle(after[t], after[t + 1], after[t + 2]); if (!original.TryGetValue(tri, out int value) || value <= 0) row.orientedTriangleMultisetPreserved = false; else original[tri] = value - 1;
                        }
                        foreach (int value in original.Values) if (value != 0) row.orientedTriangleMultisetPreserved = false;
                        Models(row, after, "diagnostic_UnityOptimizeIndexBuffers");
                    }
                    finally { UnityEngine.Object.Destroy(clone); }
                    if (!row.orientedTriangleMultisetPreserved || !row.vertexOrderPreserved || !row.uniformOwnerTriangles) throw new InvalidOperationException("Clone identity/ownership invariant failed: " + row.system);
                    report.systems.Add(row);
                    if (row.enabled) { report.activeTriangles += row.triangles; report.activeVertices += row.vertices; report.activeIndices += row.indices; report.noCacheInvocationCeiling += row.indices; report.idealInfiniteCacheInvocations += row.referencedVertices; }
                    Debug.Log("[AnatomyIndexInventory] " + row.system + " triangles=" + row.triangles + " reordered=" + row.reorderedTriangles); await Task.Yield();
                }
                if (report.activeTriangles != 1689913) throw new InvalidOperationException("Index inventory differs from device baseline"); report.passed = true;
            }
            catch (Exception e) { report.error = e.ToString(); throw; }
            finally { if (prefs == null) PlayerPrefs.DeleteKey(key); else PlayerPrefs.SetString(key, prefs); PlayerPrefs.Save(); File.WriteAllText(Path.Combine(directory, "abdomen-index-inventory.json"), JsonUtility.ToJson(report, true)); }
        }
    }
}
