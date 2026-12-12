using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.Networking;

namespace Anatomy
{
    /// <summary>One system in the pre-combined atlas.</summary>
    [Serializable]
    public class AtlasSystem
    {
        public int id;              // 1..9, the manifest's leading number
        public string name;         // "5: Cardiovascular system"
        public string file;         // "05-cardiovascular-system.glb"
        public int structures;
        public int tris;
        public int verts;
    }

    /// <summary>One structure in the pre-combined atlas.</summary>
    [Serializable]
    public class AtlasStructure
    {
        public int id;              // GLOBAL, 1-based, and what the mesh carries in UV0.x
        public string name;
        public string system;
        public int system_id;
        public int tris;
        public bool whole_original;

        /// <summary>
        /// Structure centre in body space. Not available from the per-file tier at all,
        /// and it is what makes "take me to the liver" and per-structure explode
        /// possible without walking millions of vertices.
        /// </summary>
        public float[] centroid;

        public string source;       // the per-file tier path it was built from
    }

    [Serializable]
    public class AnatomyAtlas
    {
        public int version;
        [NonSerialized] internal Dictionary<int,List<AnatomyShared.Reference>> selectionReferences;
        public string source;
        public string encoding;
        public bool softEdges;
        public bool sharedGeometry;
        public bool wholeViscera;
        public AnatomyFocusBounds focus_bounds;
        public AtlasSystem[] systems;
        public AtlasStructure[] structures;
    }

    /// <summary>
    /// Loads the preserved Quest atlas as nine system GLBs with 3,813 structures.
    /// Structure identities in UV0 are remapped to the per-system indexes used by
    /// selection, isolation and extraction. Combining is done offline; runtime code
    /// retains the original normals and per-structure geometry.
    /// </summary>
    public static class AnatomyCombined
    {
        /// <summary>Data directory under StreamingAssets. "anatomy-combined" is the
        /// decimated tier that ships on Quest; AnatomyViewer.ResolveTier points this at
        /// "anatomy-combined-full" (6.46 M faces) when a desktop player is running.</summary>
        public static string Root = "anatomy-combined";

        public static string Url(string relative) => AnatomyLibrary.Url(relative, Root);

        public static async Task<AnatomyAtlas> LoadAtlas()
        {
            using var req = UnityWebRequest.Get(Url("atlas.json"));
            await req.SendWebRequestAsync();

            if (req.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError($"[Anatomy] atlas: {req.result} {req.responseCode} {req.error} " +
                               $"(url {Url("atlas.json")})");
                return null;
            }

            AnatomyAtlas atlas;
            try
            {
                atlas = JsonUtility.FromJson<AnatomyAtlas>(req.downloadHandler.text);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Anatomy] atlas is not valid json: {e.Message}");
                return null;
            }

            if (atlas?.systems == null || atlas.systems.Length == 0 ||
                atlas.structures == null || atlas.structures.Length == 0)
            {
                Debug.LogError("[Anatomy] atlas parsed but lists no systems or structures.");
                return null;
            }

            Debug.Log($"[Anatomy] atlas v{atlas.version}: {atlas.systems.Length} systems, " +
                      $"{atlas.structures.Length} structures.");
            return atlas;
        }

        /// <summary>
        /// Builds one system from its single combined GLB.
        ///
        /// Progress is reported per structure resolved rather than per file, so the
        /// loading board reads the same way it does on the per-file tier - it just
        /// finishes in a second instead of a minute.
        /// </summary>
        public static async Task<SystemMesh> BuildSystem(
            AnatomyAtlas atlas, int systemIndex, Action<SystemLoad> onProgress = null)
        {
            if (atlas.sharedGeometry) return await AnatomyShared.BuildSystem(atlas, systemIndex, onProgress);
            var sys = atlas.systems[systemIndex];

            // This system's structures in global-id order. Their position in this list is
            // the local id the rest of the app uses, and the mesh's global ids are
            // remapped onto it below.
            var entries = new List<StructureEntry>();
            var localOf = new Dictionary<int, int>();
            var sourceTris = new List<int>();

            foreach (var s in atlas.structures)
            {
                if (s.system_id != sys.id) continue;

                localOf[s.id] = entries.Count;
                sourceTris.Add(s.tris);
                var entry = new StructureEntry
                {
                    system = s.system,
                    name = s.name,
                    file = s.source,
                    source_faces = s.tris,
                };
                if (s.centroid != null && s.centroid.Length >= 3)
                {
                    entry.AtlasCentroid = new Vector3(s.centroid[0], s.centroid[1], s.centroid[2]);
                    entry.HasAtlasCentroid = true;
                }
                entries.Add(entry);
            }

            var result = new SystemMesh
            {
                SystemName = sys.name,
                SystemIndex = systemIndex,
                Expected = entries.Count,
            };

            if (entries.Count == 0)
            {
                result.FirstError = $"atlas lists no structures for {sys.name}";
                Debug.LogError($"[Anatomy] {result.FirstError}");
                return result;
            }

            onProgress?.Invoke(new SystemLoad
            {
                Done = 0, Expected = entries.Count, Current = sys.file,
            });

            var gltf = new GltfImport();
            if (!await gltf.Load(Url(sys.file)))
            {
                result.Failed = entries.Count;
                result.FirstError = AnatomyLibrary.Ascii(
                    $"{sys.file}: {await AnatomyLibrary.Probe(sys.file, Root)}");
                Debug.LogError($"[Anatomy] {result.FirstError}");
                gltf.Dispose();
                return result;
            }

            // Instantiated off-screen purely to read the baked meshes back out with node
            // transforms applied; glTFast has no mesh-only path that also does that.
            var holder = new GameObject($"__combined_{systemIndex}");
            holder.SetActive(false);
            await gltf.InstantiateMainSceneAsync(new GameObjectInstantiator(gltf, holder.transform));

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var colors = new List<Color>();
            var ids = new List<Vector2>();
            var tris = new List<int>();
            var triToStructure = new List<int>();

            // Per-structure extents, accumulated as the vertices go past. Parallel to
            // entries, and seeded inverted so the first vertex of each structure sets both
            // ends - a zeroed Bounds would drag every structure's centre toward the origin.
            var lo = new Vector3[entries.Count];
            var hi = new Vector3[entries.Count];
            var seen = new bool[entries.Count];

            int unknown = 0;

            foreach (var filter in holder.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;

                // The atlas GLBs carry POSITION and TEXCOORD_0 only. glTFast recalculates
                // normals when the material needs them, which this one does - but a
                // missing-normal mesh renders as an unshaded silhouette rather than as an
                // error, so it is checked rather than assumed.
                var mv = mesh.vertices;
                var mn = mesh.normals;
                if (mn == null || mn.Length != mv.Length)
                {
                    mesh.RecalculateNormals();
                    mn = mesh.normals;
                    Debug.LogWarning($"[Anatomy] {sys.file} arrived without normals - recalculated.");
                }

                // UV0.x is source identity. Older exports used UV0.y for the system;
                // softEdges exports use it for Gaussian opacity. glTFast flips V, so
                // the weight is explicitly decoded as 1 - V below. System identity
                // always comes from the atlas, never from this versioned UV channel.
                var muv = mesh.uv;

                Matrix4x4 local = holder.transform.worldToLocalMatrix *
                                  filter.transform.localToWorldMatrix;

                int baseVertex = verts.Count;

                // Global id per source vertex, so the triangle loop below can name a
                // triangle's structure without re-reading the UVs.
                var localIdOfVertex = new int[mv.Length];

                for (int v = 0; v < mv.Length; v++)
                {
                    int global = v < muv.Length ? Mathf.RoundToInt(muv[v].x) : 0;
                    if (!localOf.TryGetValue(global, out int local_id))
                    {
                        // 0 is Parietal bone.r, the first structure in the atlas. Folding
                        // unknown vertices into it made every unreadable id - missing
                        // UVs, a 0 reserved for "nothing", a failed remap - report as
                        // that one bone. The first trigger then "always" extracted it.
                        local_id = -1;
                        unknown++;
                    }
                    localIdOfVertex[v] = local_id;

                    var p = local.MultiplyPoint3x4(mv[v]);
                    verts.Add(p);
                    norms.Add(local.MultiplyVector(mn[v]).normalized);
                    colors.Add(local_id >= 0
                        ? AnatomyLibrary.StructureColor(entries[local_id], local_id)
                        : Color.grey);
                    ids.Add(new Vector2(local_id, atlas.softEdges && v < muv.Length ? Mathf.Clamp01(1f - muv[v].y) : 1f));

                    if (local_id < 0) continue;

                    if (seen[local_id])
                    {
                        lo[local_id] = Vector3.Min(lo[local_id], p);
                        hi[local_id] = Vector3.Max(hi[local_id], p);
                    }
                    else
                    {
                        lo[local_id] = p;
                        hi[local_id] = p;
                        seen[local_id] = true;
                    }
                }

                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    var st = mesh.GetTriangles(sub);
                    for (int t = 0; t < st.Length; t += 3)
                    {
                        int owner = localIdOfVertex[st[t]];
                        if (owner < 0) continue;

                        tris.Add(baseVertex + st[t]);
                        tris.Add(baseVertex + st[t + 1]);
                        tris.Add(baseVertex + st[t + 2]);

                        // A triangle belongs to whichever structure its vertices do; they
                        // agree by construction because the exporter never welds across
                        // structures.
                        triToStructure.Add(owner);
                    }
                }
            }

            UnityEngine.Object.Destroy(holder);
            gltf.Dispose();

            if (unknown > 0)
                Debug.LogWarning($"[Anatomy] {sys.name}: {unknown} vertices carry a structure id " +
                                 "the atlas does not list - they were left unpickable, not folded " +
                                 "into the first structure.");

            // A structure the atlas promised and the mesh does not contain still needs an
            // entry, or every id after it shifts and the whole body is mislabelled. It
            // gets an empty bounds, which DensityOf already treats as zero volume.
            for (int i = 0; i < entries.Count; i++)
            {
                result.Structures.Add(entries[i]);

                var b = new Bounds();
                if (seen[i]) b.SetMinMax(lo[i], hi[i]);
                result.StructureBounds.Add(b);

                if (!seen[i]) result.Failed++;
            }

            var combined = new Mesh { name = $"Anatomy_{systemIndex:00}" };
            // 16-bit indices top out at 65,535 vertices and muscular alone is 213 k.
            combined.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            combined.SetVertices(verts);
            combined.SetNormals(norms);
            combined.SetColors(colors);
            combined.SetUVs(1, ids);
            combined.SetTriangles(tris, 0);
            combined.RecalculateBounds();

            result.Mesh = combined;
            result.TriangleToStructure = triToStructure.ToArray();

            onProgress?.Invoke(new SystemLoad
            {
                Done = entries.Count, Expected = entries.Count,
                Failed = result.Failed, FirstError = result.FirstError,
            });

            Debug.Log($"[Anatomy] {sys.name}: {verts.Count:N0} verts, {triToStructure.Count:N0} tris, " +
                      $"{result.Structures.Count} structures, {result.Failed} empty, " +
                      $"bounds {combined.bounds.size}.");
            return result;
        }
    }
}
