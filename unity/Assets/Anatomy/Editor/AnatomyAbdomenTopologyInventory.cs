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
    [InitializeOnLoad] public static class AnatomyAbdomenTopologyInventory
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly string directory = Environment.GetEnvironmentVariable("ANATOMY_TOPOLOGY_INVENTORY_OUT");
        static Task job; static double began = -1;
        [Serializable] sealed class Owner
        {
            public int localId, sourceId, triangles, exactPositionCount, boundaryEdges, nonManifoldEdges, inconsistentEdges, degenerateFaces, components, positiveVolumeComponents, nonPositiveVolumeComponents;
            public string name, source; public bool whole, closedOrientedOutward; public double signedVolume;
        }
        [Serializable] sealed class SystemRow
        {
            public string name; public int triangles, vertices, referencedVertices, nonUnitFocusVertices, referencedHiddenOwners;
            public float focusMin, focusMax, clipOn; public bool enabled, allOwnersWhole, allOwnersClosedOrientedOutward, conservativeCullEligible, hiddenStateReadable;
            public List<Owner> owners = new List<Owner>();
        }
        [Serializable] sealed class Report
        {
            public bool passed, runtimeChanged, deviceMeasured; public string error;
            public string scope = "Exact numeric position pairing within source owner; UV/normal seams ignored, no epsilon or cross-owner weld; conservative per-component positive signed-volume orientation";
            public int activeTriangles; public List<SystemRow> systems = new List<SystemRow>();
        }
        readonly struct Point : IEquatable<Point>
        {
            readonly int x, y, z;
            static int Bits(float v) => v == 0 ? 0 : BitConverter.SingleToInt32Bits(v);
            public Point(Vector3 p) { x = Bits(p.x); y = Bits(p.y); z = Bits(p.z); }
            public bool Equals(Point p) => x == p.x && y == p.y && z == p.z;
            public override bool Equals(object o) => o is Point p && Equals(p);
            public override int GetHashCode() { unchecked { return ((x * 397) ^ y) * 397 ^ z; } }
        }
        struct Edge { public int count, direction; }
        static AnatomyAbdomenTopologyInventory() { if (!string.IsNullOrEmpty(directory)) EditorApplication.update += Tick; }
        public static void Run() { if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) throw new InvalidOperationException("Unique topology evidence required"); EditorSceneManager.OpenScene("Assets/Anatomy/Anatomy.unity", OpenSceneMode.Single); EditorApplication.isPlaying = true; }
        static void Tick()
        {
            if (!EditorApplication.isPlaying) return; if (began < 0) began = EditorApplication.timeSinceStartup;
            if (job == null) { var v = UnityEngine.Object.FindFirstObjectByType<AnatomyViewer>(); if (v != null) job = Inventory(v); }
            if (job != null && job.IsCompleted) { if (job.IsFaulted) Debug.LogException(job.Exception); EditorApplication.update -= Tick; EditorApplication.Exit(job.IsFaulted ? 1 : 0); }
            else if (EditorApplication.timeSinceStartup - began > 300) { Debug.LogError("Bounded topology timeout"); EditorApplication.update -= Tick; EditorApplication.Exit(1); }
        }
        static async Task Ready(AnatomyViewer v) { double end = EditorApplication.timeSinceStartup + 150; while (v.RegionLoading || v.NavigationBusy || v.CurrentRegion == null) { if (EditorApplication.timeSinceStartup > end) throw new TimeoutException("Topology loader readiness"); await Task.Yield(); } }
        static object Field(object o, string name) => o.GetType().GetField(name, F).GetValue(o);
        static int Find(int[] parent, int i) { while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; } return i; }
        static void Join(int[] parent, int a, int b) { a = Find(parent, a); b = Find(parent, b); if (a != b) parent[b] = a; }
        static double Volume(Vector3 a, Vector3 b, Vector3 c) => ((double)a.x * ((double)b.y * c.z - (double)b.z * c.y) + (double)a.y * ((double)b.z * c.x - (double)b.x * c.z) + (double)a.z * ((double)b.x * c.y - (double)b.y * c.x)) / 6;
        static Owner Topology(int owner, AtlasStructure atlas, List<int> faces, int[] indices, Vector3[] positions)
        {
            var row = new Owner { localId = owner, sourceId = atlas.id, name = atlas.name, source = atlas.source, whole = atlas.whole_original, triangles = faces.Count };
            var points = new Dictionary<Point, int>(); var unique = new List<Vector3>(); var tri = new int[faces.Count * 3];
            for (int t = 0; t < faces.Count; t++) for (int k = 0; k < 3; k++)
            { Vector3 p = positions[indices[faces[t] * 3 + k]]; var key = new Point(p); if (!points.TryGetValue(key, out int id)) { id = points.Count; points.Add(key, id); unique.Add(p); } tri[t * 3 + k] = id; }
            row.exactPositionCount = unique.Count; var parent = new int[unique.Count]; for (int i = 0; i < parent.Length; i++) parent[i] = i;
            var edges = new Dictionary<(int, int), Edge>();
            for (int t = 0; t < tri.Length; t += 3)
            {
                int a = tri[t], b = tri[t + 1], c = tri[t + 2]; Join(parent, a, b); Join(parent, b, c);
                if (a == b || b == c || c == a || Vector3.Cross(unique[b] - unique[a], unique[c] - unique[a]).sqrMagnitude == 0) row.degenerateFaces++;
                for (int k = 0; k < 3; k++) { int x = tri[t + k], y = tri[t + (k + 1) % 3]; var key = x < y ? (x, y) : (y, x); edges.TryGetValue(key, out Edge e); e.count++; e.direction += x < y ? 1 : -1; edges[key] = e; }
            }
            foreach (Edge e in edges.Values) { if (e.count == 1) row.boundaryEdges++; if (e.count > 2) row.nonManifoldEdges++; if (e.count == 2 && e.direction != 0) row.inconsistentEdges++; }
            var volumes = new Dictionary<int, double>();
            for (int t = 0; t < tri.Length; t += 3) { int root = Find(parent, tri[t]); volumes.TryGetValue(root, out double volume); volumes[root] = volume + Volume(unique[tri[t]], unique[tri[t + 1]], unique[tri[t + 2]]); }
            row.components = volumes.Count;
            foreach (double volume in volumes.Values) { row.signedVolume += volume; if (double.IsFinite(volume) && volume > 0) row.positiveVolumeComponents++; else row.nonPositiveVolumeComponents++; }
            row.closedOrientedOutward = row.triangles > 0 && row.degenerateFaces == 0 && row.boundaryEdges == 0 && row.nonManifoldEdges == 0 && row.inconsistentEdges == 0 && row.nonPositiveVolumeComponents == 0;
            return row;
        }
        static async Task Inventory(AnatomyViewer v)
        {
            var report = new Report(); const string prefsKey = "AnatomyXR.Inspection.v1"; string prefs = PlayerPrefs.HasKey(prefsKey) ? PlayerPrefs.GetString(prefsKey) : null;
            try
            {
                await Ready(v); await v.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy); await Ready(v); v.ValidationUseWholeParts(false); await v.OpenRegionAsync("abdomen-volume", false, true); await Ready(v);
                v.SetColorMode(ColorMode.Anatomical); v.SetSurfaceOpacity(.55f); v.SetBodyHeight(.3f); v.SetRegionExplosion(0); for (int i = 0; i < 8; i++) await Task.Yield();
                var atlas = JsonUtility.FromJson<AnatomyAtlas>(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "anatomy-regions/abdomen-volume/atlas.json"))); var bySource = new Dictionary<string, AtlasStructure>(); foreach (var x in atlas.structures) bySource.Add(x.source, x);
                var slots = (IList)typeof(AnatomyViewer).GetField("m_Slots", F).GetValue(v);
                for (int system = 0; system < v.SystemCount; system++)
                {
                    var source = v.SystemAt(system); var slot = slots[system]; var renderer = (MeshRenderer)Field(slot, "Renderer"); var filter = (MeshFilter)Field(slot, "Filter"); var mesh = filter.sharedMesh; var material = renderer.sharedMaterial;
                    Vector3[] positions = mesh.vertices; Vector2[] uv = mesh.uv2; int[] indices = mesh.triangles;
                    var row = new SystemRow { name = source.SystemName, enabled = renderer.enabled, vertices = positions.Length, triangles = indices.Length / 3, focusMin = float.PositiveInfinity, focusMax = float.NegativeInfinity, clipOn = material.GetFloat("_ClipOn"), allOwnersWhole = true, allOwnersClosedOrientedOutward = true };
                    var referenced = new bool[positions.Length]; var ownerRefs = new bool[source.Structures.Count]; var faces = new List<int>[source.Structures.Count]; for (int i = 0; i < faces.Length; i++) faces[i] = new List<int>();
                    for (int t = 0; t < indices.Length; t += 3) { int owner = Mathf.RoundToInt(uv[indices[t]].x); for (int k = 0; k < 3; k++) { referenced[indices[t + k]] = true; if (Mathf.RoundToInt(uv[indices[t + k]].x) != owner) throw new InvalidOperationException("Mixed source owners within submitted face"); } ownerRefs[owner] = true; faces[owner].Add(t / 3); }
                    for (int i = 0; i < positions.Length; i++) if (referenced[i]) { row.referencedVertices++; row.focusMin = Mathf.Min(row.focusMin, uv[i].y); row.focusMax = Mathf.Max(row.focusMax, uv[i].y); if (uv[i].y != 1f) row.nonUnitFocusVertices++; }
                    var state = material.GetTexture("_StateTex") as Texture2D; row.hiddenStateReadable = state != null && state.isReadable;
                    if (row.hiddenStateReadable) { Color[] states = state.GetPixels(); for (int i = 0; i < ownerRefs.Length; i++) if (ownerRefs[i] && (i >= states.Length || states[i].r > .5f)) row.referencedHiddenOwners++; }
                    for (int owner = 0; owner < faces.Length; owner++) if (ownerRefs[owner])
                    { var part = Topology(owner, bySource[source.Structures[owner].file], faces[owner], indices, positions); row.owners.Add(part); row.allOwnersWhole &= part.whole; row.allOwnersClosedOrientedOutward &= part.closedOrientedOutward; }
                    row.conservativeCullEligible = row.enabled && row.clipOn < .5f && row.allOwnersWhole && row.allOwnersClosedOrientedOutward;
                    report.systems.Add(row); if (row.enabled) report.activeTriangles += row.triangles;
                    Debug.Log("[AnatomyTopologyInventory] " + row.name + " whole=" + row.allOwnersWhole + " closedOutward=" + row.allOwnersClosedOrientedOutward + " eligible=" + row.conservativeCullEligible + " nonUnitFocus=" + row.nonUnitFocusVertices + " hidden=" + row.referencedHiddenOwners); await Task.Yield();
                }
                if (report.activeTriangles != 1689913) throw new InvalidOperationException("Topology inventory baseline mismatch"); report.passed = true;
            }
            catch (Exception e) { report.error = e.ToString(); throw; }
            finally { if (prefs == null) PlayerPrefs.DeleteKey(prefsKey); else PlayerPrefs.SetString(prefsKey, prefs); PlayerPrefs.Save(); File.WriteAllText(Path.Combine(directory, "abdomen-topology-inventory.json"), JsonUtility.ToJson(report, true)); }
        }
    }
}
