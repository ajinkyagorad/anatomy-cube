using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
namespace Anatomy
{
    /// <summary>Exact source-space cuts assembled on a worker, before rendering or physics.
    /// No per-fragment clipping cost, no copied regional assets, no invented cut tissue.</summary>
    public static partial class AnatomyRegionClip
    {
        [Serializable] public sealed class Volume { public float[] planes; }
        [Serializable] sealed class Entry { public string key; public Volume[] volumes; }
        [Serializable] sealed class Catalog { public Entry[] entries; }
        static Catalog catalog;
        public static Volume[] For(string key)
        {
            if(key!=null&&key.Contains("+")){var all=new List<Volume>();foreach(var part in key.Split('+')){var v=For(part);if(v!=null)all.AddRange(v);}return all.Count>0?all.ToArray():null;}
            if(catalog==null)catalog=JsonUtility.FromJson<Catalog>(Resources.Load<TextAsset>("AnatomySelectionVolumes").text);
            foreach(var entry in catalog.entries)if(entry.key==key)return entry.volumes;
            return null;
        }
        /// <summary>Owner order matches both combined loaders. Only complete catalogue entries in known internal systems are protected.
        /// Skin/region shells and unknown legacy catalogues continue to use their existing spatial cut.</summary>
        public static bool[] CompleteStructures(AnatomyAtlas atlas,int systemId)
        {
            if(atlas?.structures==null||systemId<1||systemId>8)return null;
            var result=new List<bool>();foreach(var entry in atlas.structures)if(entry.system_id==systemId)result.Add(entry.whole_original);
            return result.ToArray();
        }
        static bool InternalSystem(string name)=>name!=null&&name.Length>1&&name[1]==':'&&name[0]>='1'&&name[0]<='8';
        static bool Preserve(int owner,bool[] complete)=>complete!=null&&owner>=0&&owner<complete.Length&&complete[owner];
        public static bool Contains(Vector3 unityPosition,Volume[] volumes,float tolerance=.000003f)
        {
            if(volumes==null)return true;
            foreach(var volume in volumes)
            {
                bool inside=true;var p=volume.planes;
                for(int i=0;i<p.Length;i+=4)if(-unityPosition.x*p[i]+unityPosition.y*p[i+1]+unityPosition.z*p[i+2]+p[i+3]>tolerance){inside=false;break;}
                if(inside)return true;
            }
            return false;
        }
        struct Vertex { public Vector3 p,n;public Color c;public int owner; }
        sealed class Output
        {
            public List<Vector3> vertices=new List<Vector3>(),normals=new List<Vector3>();
            public List<Color> colors=new List<Color>();public List<Vector2> ids=new List<Vector2>();
            public List<int> triangles=new List<int>(),owners=new List<int>();
            public int capFaces;
            public int Add(Vertex v,bool preserveNormal=false){int id=vertices.Count;vertices.Add(v.p);normals.Add(preserveNormal?v.n:v.n.normalized);colors.Add(v.c);ids.Add(new Vector2(v.owner,1));return id;}
        }
        static float Distance(Vertex v,float[] plane,int i)=>-v.p.x*plane[i]+v.p.y*plane[i+1]+v.p.z*plane[i+2]+plane[i+3];
        static List<Vertex> PlaneCut(List<Vertex> input,float[] planes,int j,bool outside=false)
        {
            var output=new List<Vertex>(input.Count+1);
            for(int k=0;k<input.Count;k++)
            {
                var v=input[k];var w=input[(k+1)%input.Count];float dv=Distance(v,planes,j),dw=Distance(w,planes,j);
                bool a=outside?dv>0:dv<=0,b=outside?dw>0:dw<=0;
                if(a)output.Add(v);
                if(a!=b){float t=dv/(dv-dw);output.Add(new Vertex{p=Vector3.LerpUnclamped(v.p,w.p,t),n=Vector3.LerpUnclamped(v.n,w.n,t),c=Color.LerpUnclamped(v.c,w.c,t),owner=v.owner});}
            }
            return output;
        }
        static Output Cut(Vector3[] positions,Vector3[] normals,Color[] colors,Vector2[] ids,int[] triangles,Volume[] volumes,bool closeCuts,bool[] complete)
        {
            var output=new Output();var remap=new int[positions.Length];Array.Fill(remap,-1);var input=new Vertex[3];var candidates=new List<int>();
            for(int t=0;t<triangles.Length;t+=3)
            {
                for(int k=0;k<3;k++){int i=triangles[t+k];input[k]=new Vertex{p=positions[i],n=normals[i],c=colors[i],owner=Mathf.RoundToInt(ids[i].x)};}
                if(Preserve(input[0].owner,complete))
                {
                    // A selected complete muscle/bone/organ remains the source entity, not a planar slice.
                    for(int k=0;k<3;k++){int i=triangles[t+k];if(remap[i]<0)remap[i]=output.Add(input[k],true);output.triangles.Add(remap[i]);}
                    output.owners.Add(input[0].owner);continue;
                }
                candidates.Clear();bool whole=false;
                for(int c=0;c<volumes.Length;c++)
                {
                    bool reject=false,all=true;var planes=volumes[c].planes;
                    for(int j=0;j<planes.Length;j+=4)
                    {
                        int outside=0;for(int k=0;k<3;k++)if(Distance(input[k],planes,j)>0)outside++;
                        if(outside==3){reject=true;break;}if(outside>0)all=false;
                    }
                    if(reject)continue;if(all){whole=true;break;}candidates.Add(c);
                }
                if(whole)
                {
                    for(int k=0;k<3;k++){int i=triangles[t+k];if(remap[i]<0)remap[i]=output.Add(input[k]);output.triangles.Add(remap[i]);}
                    output.owners.Add(input[0].owner);continue;
                }
                for(int c=0;c<candidates.Count;c++)
                {
                    var planes=volumes[candidates[c]].planes;var polygon=new List<Vertex>(input);
                    for(int j=0;j<planes.Length&&polygon.Count>=3;j+=4)polygon=PlaneCut(polygon,planes,j);
                    var pieces=new List<List<Vertex>>();if(polygon.Count>=3)pieces.Add(polygon);
                    // Boolean union: subtract earlier cells, preserving only disjoint pieces.
                    // Without this, overlapping envelopes could draw anatomy twice.
                    for(int previous=0;previous<c&&pieces.Count>0;previous++)
                    {
                        var remaining=new List<List<Vertex>>();var earlier=volumes[candidates[previous]].planes;
                        foreach(var piece in pieces)
                        {
                            var inside=piece;
                            for(int j=0;j<earlier.Length&&inside.Count>=3;j+=4)
                            {var outside=PlaneCut(inside,earlier,j,true);if(outside.Count>=3)remaining.Add(outside);inside=PlaneCut(inside,earlier,j);}
                        }
                        pieces=remaining;
                    }
                    foreach(var piece in pieces)for(int k=1;k<piece.Count-1;k++)
                    {
                        if(Vector3.Cross(piece[k].p-piece[0].p,piece[k+1].p-piece[0].p).sqrMagnitude<1e-20f)continue;
                        output.triangles.Add(output.Add(piece[0]));output.triangles.Add(output.Add(piece[k]));output.triangles.Add(output.Add(piece[k+1]));output.owners.Add(piece[0].owner);
                    }
                }
            }
            int beforeCaps=output.owners.Count;
            if(closeCuts)AddCaps(output,positions,colors,ids,triangles,volumes,complete);output.capFaces=output.owners.Count-beforeCaps;
            return output;
        }
        public static async Task<SystemMesh> Apply(SystemMesh system,Volume[] volumes,bool[] complete=null)
        {
            if(volumes==null||system?.Mesh==null)return system;
            // A caller cannot opt skin, an unknown system or an old catalogue into whole internal preservation.
            if(!InternalSystem(system.SystemName))complete=null;
            if(complete!=null&&complete.Length!=system.Structures.Count)throw new ArgumentException("Complete-structure owner order differs from loaded anatomy",nameof(complete));
            if(complete!=null){bool all=true;foreach(bool keep in complete)all&=keep;if(all)return system;}
            var originalBounds=system.StructureBounds.ToArray();
            var original=system.Mesh;var vertices=original.vertices;var normals=original.normals;var colors=original.colors;var ids=original.uv2;var indices=original.triangles;
            var output=await Task.Run(()=>Cut(vertices,normals,colors,ids,indices,volumes,system.SystemName?.StartsWith("9:")!=true,complete));
            system.RegionCropped=true;system.RegionCapFaces=output.capFaces;
            if(output.owners.Count==0){UnityEngine.Object.Destroy(original);system.Mesh=null;system.Structures.Clear();system.StructureBounds.Clear();system.TriangleToStructure=Array.Empty<int>();system.Expected=0;return system;}
            var remap=new int[system.Structures.Count];Array.Fill(remap,-1);var counts=new int[remap.Length];foreach(int id in output.owners)counts[id]++;
            var kept=new List<StructureEntry>();var bounds=new List<Bounds>();
            for(int i=0;i<remap.Length;i++)if(counts[i]>0){remap[i]=kept.Count;var entry=system.Structures[i];entry.source_faces=counts[i];kept.Add(entry);bounds.Add(default);}
            var seen=new bool[kept.Count];
            for(int i=0;i<output.ids.Count;i++)
            {
                int owner=remap[Mathf.RoundToInt(output.ids[i].x)];output.ids[i]=new Vector2(owner,1);
                var b=bounds[owner];if(!seen[owner]){b=new Bounds(output.vertices[i],Vector3.zero);seen[owner]=true;}else b.Encapsulate(output.vertices[i]);bounds[owner]=b;
            }
            for(int i=0;i<remap.Length;i++)if(Preserve(i,complete)&&remap[i]>=0)bounds[remap[i]]=originalBounds[i];
            for(int i=0;i<output.owners.Count;i++)output.owners[i]=remap[output.owners[i]];
            var mesh=new Mesh{name=original.name+"_RegionOnly",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            mesh.SetVertices(output.vertices);mesh.SetNormals(output.normals);mesh.SetColors(output.colors);mesh.SetUVs(1,output.ids);mesh.SetTriangles(output.triangles,0);mesh.RecalculateBounds();
            system.Mesh=mesh;system.TriangleToStructure=output.owners.ToArray();system.Structures.Clear();system.Structures.AddRange(kept);system.StructureBounds.Clear();system.StructureBounds.AddRange(bounds);system.Expected=kept.Count;
            UnityEngine.Object.Destroy(original);return system;
        }
    }
}
