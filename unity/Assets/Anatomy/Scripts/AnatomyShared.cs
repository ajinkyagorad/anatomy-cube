using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Anatomy
{
    [Serializable] public sealed class AnatomyFocusBounds
    {
        public float[] min, max;
        public float sigma_metres;
    }

    /// <summary>Lossless source geometry is stored once. A regional index selects triangles
    /// from bounded chunks; only the selected region becomes a Unity mesh or collider.</summary>
    public static class AnatomyShared
    {
        internal sealed class Reference { public int Source, Chunk; public ushort[] Triangles; }
        sealed class Buffer
        {
            public readonly List<Vector3> Positions = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Color> Colors = new List<Color>();
            public readonly List<Vector2> Ids = new List<Vector2>();
            public readonly List<int> Indices = new List<int>();
            public readonly List<int> Owners = new List<int>();
            public Vector3[] Low, High;
            public int[] Counts;
        }
        static async Task<byte[]> Read(string url)
        {
            using var req = UnityWebRequest.Get(url);
            await req.SendWebRequestAsync();
            if (req.result != UnityWebRequest.Result.Success)
                throw new IOException("Anatomy data could not load: " + req.error + " (" + url + ")");
            return req.downloadHandler.data;
        }
        static BinaryReader Unzip(byte[] bytes)
        {
            // A chunk contains at most 16,384 triangles. No full-body decompression.
            using var input = new MemoryStream(bytes, false);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            var output = new MemoryStream();
            try { gzip.CopyTo(output); output.Position = 0; return new BinaryReader(output); }
            catch { output.Dispose(); throw; }
        }
        static List<Reference> References(byte[] bytes)
        {
            using var r = Unzip(bytes);
            if (r.ReadUInt32() != 0x31495841) throw new InvalidDataException("Unsupported anatomy index"); // AXI1
            int count = r.ReadInt32();
            if (count <= 0 || count > 20000) throw new InvalidDataException("Invalid reference count");
            var refs = new List<Reference>(count);
            for (int i = 0; i < count; i++)
            {
                var item = new Reference { Source = r.ReadInt32(), Chunk = r.ReadInt32() };
                int n = r.ReadInt32();
                if (item.Source <= 0 || item.Chunk < 0 || n < -1 || n == 0 || n > 16384)
                    throw new InvalidDataException("Invalid anatomy reference");
                if (n >= 0)
                {
                    item.Triangles = new ushort[n];
                    for (int j = 0; j < n; j++) item.Triangles[j] = r.ReadUInt16();
                }
                refs.Add(item);
            }
            if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Trailing anatomy index bytes");
            return refs;
        }
        [Serializable] sealed class Chunk { public int source_id,chunk,triangles; }
        [Serializable] sealed class Manifest { public Chunk[] chunks; }
        static Dictionary<(int,int),int> chunkSizes;
        public static async Task<AnatomyAtlas> SelectionAtlas(string[] keys)
        {
            if(chunkSizes==null)
            {
                var bytes=await Read(AnatomyLibrary.Url("manifest.json","anatomy-shared"));
                var manifest=JsonUtility.FromJson<Manifest>(System.Text.Encoding.UTF8.GetString(bytes));chunkSizes=new Dictionary<(int,int),int>();
                foreach(var c in manifest.chunks)chunkSizes.Add((c.source_id,c.chunk),c.triangles);
            }
            bool wholeViscera=false;
            var merged=new Dictionary<int,Dictionary<(int,int),Reference>>();var entries=new SortedDictionary<int,AtlasStructure>();var systems=new SortedDictionary<int,AtlasSystem>();
            foreach(string key in keys)
            {
                var bytes=await Read(AnatomyLibrary.Url("atlas.json","anatomy-regions/"+key));
                var atlas=JsonUtility.FromJson<AnatomyAtlas>(System.Text.Encoding.UTF8.GetString(bytes));
                wholeViscera|=atlas.wholeViscera;
                foreach(var entry in atlas.structures)entries[entry.id]=entry;
                foreach(var system in atlas.systems)
                {
                    systems[system.id]=system;
                    if(!merged.TryGetValue(system.id,out var refs))merged[system.id]=refs=new Dictionary<(int,int),Reference>();
                    var index=await Read(AnatomyLibrary.Url(system.file,"anatomy-regions/"+key));
                    foreach(var item in await Task.Run(()=>References(index)))
                    {
                        var id=(item.Source,item.Chunk);
                        if(!refs.TryGetValue(id,out var old)){refs[id]=item;continue;}
                        if(old.Triangles==null)continue;
                        if(item.Triangles==null){refs[id]=item;continue;}
                        var set=new SortedSet<ushort>(old.Triangles);set.UnionWith(item.Triangles);old.Triangles=new ushort[set.Count];set.CopyTo(old.Triangles);
                    }
                }
            }
            var output=new AnatomyAtlas{sharedGeometry=true,wholeViscera=wholeViscera,selectionReferences=new Dictionary<int,List<Reference>>()};
            foreach(var entry in entries.Values){entry.tris=0;entry.whole_original=true;}
            foreach(var pair in merged)
            {
                var refs=new List<Reference>(pair.Value.Values);refs.Sort((a,b)=>a.Source!=b.Source?a.Source.CompareTo(b.Source):a.Chunk.CompareTo(b.Chunk));output.selectionReferences[pair.Key]=refs;
                var system=systems[pair.Key];system.tris=0;system.structures=0;
                foreach(var item in refs){int n=item.Triangles?.Length??chunkSizes[(item.Source,item.Chunk)];entries[item.Source].tris+=n;system.tris+=n;}
                foreach(var e in entries.Values)if(e.system_id==system.id)system.structures++;
            }
            output.structures=new List<AtlasStructure>(entries.Values).ToArray();output.systems=new List<AtlasSystem>(systems.Values).ToArray();return output;
        }
        public static float FocusWeight(Vector3 sourcePosition, AnatomyFocusBounds b)
        {
            if (b == null || b.min == null || b.max == null || b.min.Length != 3 || b.max.Length != 3 || b.sigma_metres <= 0)
                throw new InvalidDataException("Missing anatomy focus bounds");
            double dx = Math.Max(Math.Max(b.min[0]-sourcePosition.x, sourcePosition.x-b.max[0]), 0);
            double dy = Math.Max(Math.Max(b.min[1]-sourcePosition.y, sourcePosition.y-b.max[1]), 0);
            double dz = Math.Max(Math.Max(b.min[2]-sourcePosition.z, sourcePosition.z-b.max[2]), 0);
            double sigma = b.sigma_metres, edge = Math.Exp(-4.5);
            return Mathf.Clamp01((float)((Math.Exp(-.5*(dx*dx+dy*dy+dz*dz)/(sigma*sigma))-edge)/(1-edge)));
        }
        static void Append(Buffer dest, byte[] bytes, Reference item, int owner, Color color, bool whole, AnatomyFocusBounds focus)
        {
            using var r = Unzip(bytes);
            if (r.ReadUInt32() != 0x314D5841) throw new InvalidDataException("Unsupported anatomy mesh"); // AXM1
            int nv = r.ReadInt32(), nt = r.ReadInt32();
            if (nv <= 0 || nv >= 65536 || nt <= 0 || nt > 16384 || r.BaseStream.Length != 12L+nv*24L+nt*6L)
                throw new InvalidDataException("Invalid anatomy mesh dimensions");
            var positions = new Vector3[nv]; var normals = new Vector3[nv];
            for (int v = 0; v < nv; v++)
            {
                positions[v] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                normals[v] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }
            var indices = new ushort[nt*3];
            for (int i = 0; i < indices.Length; i++)
            { indices[i] = r.ReadUInt16(); if (indices[i] >= nv) throw new InvalidDataException("Anatomy vertex out of range"); }
            var remap = new int[nv];
            for (int i = 0; i < nv; i++) remap[i] = -1;
            int count = item.Triangles?.Length ?? nt;
            for (int i = 0; i < count; i++)
            {
                int t = item.Triangles == null ? i : item.Triangles[i];
                if (t >= nt) throw new InvalidDataException("Anatomy triangle out of range");
                for (int corner = 0; corner < 3; corner++)
                {
                    // Match the existing glTFast conversion exactly: flip X and winding.
                    int vi = indices[t*3 + (corner == 0 ? 0 : 3-corner)];
                    if (remap[vi] < 0)
                    {
                        var source = positions[vi]; var position = new Vector3(-source.x, source.y, source.z);
                        var normal = normals[vi]; normal.x = -normal.x;
                        remap[vi] = dest.Positions.Count;
                        dest.Positions.Add(position); dest.Normals.Add(normal.normalized);
                        dest.Colors.Add(color); dest.Ids.Add(new Vector2(owner, whole ? 1f : FocusWeight(source, focus)));
                        if (dest.Counts[owner] == 0) { dest.Low[owner] = position; dest.High[owner] = position; }
                        else { dest.Low[owner] = Vector3.Min(dest.Low[owner], position); dest.High[owner] = Vector3.Max(dest.High[owner], position); }
                        dest.Counts[owner]++;
                    }
                    dest.Indices.Add(remap[vi]);
                }
                dest.Owners.Add(owner);
            }
        }
        public static async Task<SystemMesh> BuildSystem(AnatomyAtlas atlas, int systemIndex, Action<SystemLoad> onProgress = null)
        {
            var sys = atlas.systems[systemIndex];
            var entries = new List<AtlasStructure>(); var owners = new Dictionary<int,int>();
            var result = new SystemMesh { SystemName = sys.name, SystemIndex = systemIndex, Expected = sys.structures };
            foreach (var s in atlas.structures)
            {
                if (s.system_id != sys.id) continue;
                owners.Add(s.id, entries.Count); entries.Add(s);
                var entry = new StructureEntry { system = s.system, name = s.name, file = s.source, source_faces = s.tris };
                if (s.centroid != null && s.centroid.Length == 3)
                { entry.HasAtlasCentroid = true; entry.AtlasCentroid = new Vector3(s.centroid[0],s.centroid[1],s.centroid[2]); }
                result.Structures.Add(entry);
            }
            if (entries.Count != sys.structures) throw new InvalidDataException("Anatomy structure count differs from index");
            List<Reference> refs;
            if(atlas.selectionReferences!=null)refs=atlas.selectionReferences[sys.id];
            else {var bytes=await Read(AnatomyCombined.Url(sys.file));refs=await Task.Run(()=>References(bytes));}
            var buffer = new Buffer { Low = new Vector3[entries.Count], High = new Vector3[entries.Count], Counts = new int[entries.Count] };
            var colors = new Color[entries.Count];
            for (int i = 0; i < colors.Length; i++) colors[i] = AnatomyLibrary.StructureColor(result.Structures[i], i);
            // Four bounded reads at a time. Only the output region remains in memory.
            for (int first = 0; first < refs.Count; first += 4)
            {
                int count = Math.Min(4, refs.Count-first);
                var requests = new Task<byte[]>[count];
                for (int j = 0; j < count; j++)
                {
                    var item = refs[first+j];
                    requests[j] = Read(AnatomyLibrary.Url($"{item.Source:0000}/{item.Chunk:0000}.axm", "anatomy-shared"));
                }
                var batch = await Task.WhenAll(requests);
                int start = first;
                await Task.Run(() =>
                {
                    for (int j = 0; j < count; j++)
                    {
                        var item = refs[start+j];
                        if (!owners.TryGetValue(item.Source, out int owner)) throw new InvalidDataException("Unknown anatomy identity");
                        Append(buffer, batch[j], item, owner, colors[owner], entries[owner].whole_original, atlas.focus_bounds);
                    }
                });
                onProgress?.Invoke(new SystemLoad { Done = Math.Min(entries.Count-1, (first+count)*entries.Count/refs.Count), Expected = entries.Count, Current = "Loading original anatomy" });
            }
            if (buffer.Owners.Count != sys.tris) throw new InvalidDataException("Anatomy triangle count differs from index");
            var trianglesPerPart = new int[entries.Count];
            foreach (int owner in buffer.Owners) trianglesPerPart[owner]++;
            for (int i = 0; i < entries.Count; i++)
            {
                if (trianglesPerPart[i] != entries[i].tris || buffer.Counts[i] == 0)
                    throw new InvalidDataException("Incomplete anatomy structure: " + entries[i].name);
                var bounds = new Bounds(); bounds.SetMinMax(buffer.Low[i],buffer.High[i]); result.StructureBounds.Add(bounds);
            }
            var mesh = new Mesh { name = $"Anatomy_{systemIndex:00}", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(buffer.Positions); mesh.SetNormals(buffer.Normals); mesh.SetColors(buffer.Colors);
            mesh.SetUVs(1, buffer.Ids); mesh.SetTriangles(buffer.Indices, 0); mesh.RecalculateBounds();
            result.Mesh = mesh; result.TriangleToStructure = buffer.Owners.ToArray();
            onProgress?.Invoke(new SystemLoad { Done = entries.Count, Expected = entries.Count });
            Debug.Log($"[AnatomyShared] {sys.name}: {mesh.vertexCount} vertices, {result.FaceCount} triangles, {entries.Count} structures, {refs.Count} shared references");
            return result;
        }
    }
}
