using System;
using System.Collections.Generic;
using UnityEngine;
namespace Anatomy
{
    /// <summary>Only a glass envelope and selectable volume boundaries, never internal organs.</summary>
    public sealed class AnatomySelectionGuide : MonoBehaviour
    {
        [Serializable] sealed class Region { public string key; public string[] adjacent; public float[] caps; }
        [Serializable] sealed class Catalog { public Region[] regions; }
        static Catalog data;
        static Catalog Data=>data??=JsonUtility.FromJson<Catalog>(Resources.Load<TextAsset>("AnatomySelectionGuide").text);
        public static bool Adjacent(string key,IList<string> selected)
        {
            foreach(var r in Data.regions)if(AnatomyUiMeshes.GuideRegion(r.key)==AnatomyUiMeshes.GuideRegion(key))
                foreach(string candidate in r.adjacent)if(selected.Contains(AnatomyUiMeshes.GuideRegion(candidate)))return true;
            return false;
        }
        Mesh mesh;Material material;
        public void Build(AnatomyViewer viewer)
        {
            var body=AnatomyUiMeshes.Body;var vs=new List<Vector3>(body.vertices);var ns=new List<Vector3>(body.normals);var ids=new List<Vector2>(body.uv2);var tris=new List<int>(body.triangles);var colors=new List<Color>();
            var volumes=viewer.CanLimitRegion?AnatomyRegionClip.For(viewer.RegionKey):null;
            var selected=viewer.SelectedRegions;
            var previousMesh=mesh;var previousMaterial=material;
            var adjacency=new Dictionary<int,bool>();
            foreach(var v in vs)colors.Add(new Color(volumes!=null&&AnatomyRegionClip.Contains(AnatomyUiMeshes.BodyToSource(v),volumes)?1:0,0,0,1));
            for(int i=0;i<colors.Count;i++)
            {
                var c=colors[i];int id=Mathf.RoundToInt(ids[i].x);
                if(!adjacency.TryGetValue(id,out bool adjacent))
                {adjacent=Adjacent(AnatomyUiMeshes.BodyName(id),selected);adjacency.Add(id,adjacent);}
                if(c.r==0&&adjacent)c.g=1;colors[i]=c;
            }
            if(volumes!=null)foreach(var r in Data.regions)
            {
                bool included=Array.IndexOf(selected,r.key)>=0 || Array.IndexOf(selected,AnatomyUiMeshes.GuideRegion(r.key))>=0;
                if(!included&&r.key.EndsWith("-palm"))included=Array.IndexOf(selected,r.key.Replace("-palm","-hand"))>=0;
                if(!included)continue;
                for(int i=0;i<r.caps.Length;i+=9)
                {
                    var a=Source(r.caps,i);var b=Source(r.caps,i+3);var c=Source(r.caps,i+6);var center=(a+b+c)/3;var normal=Vector3.Cross(c-a,b-a).normalized;
                    // Remove shared interior walls from a joined selection.
                    if(AnatomyRegionClip.Contains(center+normal*.00002f,volumes,0)&&AnatomyRegionClip.Contains(center-normal*.00002f,volumes,0))continue;
                    int first=vs.Count;vs.Add(AnatomyUiMeshes.SourceToBody(a));vs.Add(AnatomyUiMeshes.SourceToBody(c));vs.Add(AnatomyUiMeshes.SourceToBody(b));
                    for(int k=0;k<3;k++){ns.Add(normal);ids.Add(new Vector2(-2,1));colors.Add(new Color(1,0,1,1));tris.Add(first+k);}
                }
            }
            mesh=new Mesh{name="Glass selector and active volume boundaries",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.SetVertices(vs);mesh.SetNormals(ns);mesh.SetColors(colors);mesh.SetUVs(1,ids);mesh.SetTriangles(tris,0);mesh.RecalculateBounds();
            material=new Material(Resources.Load<Shader>("AnatomySelectionGlass"));
            // Classify against the actual volume planes, not interpolated vertex
            // colours. Highlight and cut caps now share exactly the same boundary.
            if(volumes!=null)
            {
                var planes=new Vector4[128];var ranges=new Vector4[16];int count=0;
                if(volumes.Length>ranges.Length)throw new InvalidOperationException("Too many selector volumes");
                for(int v=0;v<volumes.Length;v++)
                {
                    var p=volumes[v].planes;ranges[v]=new Vector4(count,p.Length/4,0,0);
                    for(int j=0;j<p.Length;j+=4){if(count>=planes.Length)throw new InvalidOperationException("Too many selector planes");planes[count++]=new Vector4(p[j],p[j+1],p[j+2],p[j+3]);}
                }
                var origin=AnatomyUiMeshes.BodyToSource(Vector3.zero);
                float scale=(AnatomyUiMeshes.BodyToSource(Vector3.right)-origin).magnitude;
                material.SetVector("_SourceMapping",new Vector4(origin.x,origin.y,origin.z,scale));
                material.SetVectorArray("_SelectionPlanes",planes);material.SetVectorArray("_SelectionRanges",ranges);
                material.SetFloat("_SelectionCount",volumes.Length);
            }
            GetComponent<MeshFilter>().sharedMesh=mesh;GetComponent<MeshRenderer>().sharedMaterial=material;
            if(previousMesh!=null)Destroy(previousMesh);
            if(previousMaterial!=null)Destroy(previousMaterial);
        }
        static Vector3 Source(float[] p,int i)=>new Vector3(-p[i],p[i+1],p[i+2]);
        public void Hover(int triangle){if(material!=null)material.SetFloat("_HoverId",AnatomyUiMeshes.BodyGroup(triangle));}
        void OnDestroy(){if(mesh!=null)Destroy(mesh);if(material!=null)Destroy(material);}
    }
}
