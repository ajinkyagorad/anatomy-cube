using System;
using UnityEngine;
namespace Anatomy
{
    /// <summary>Small previews generated from the actual source anatomy; no detail mesh copies.</summary>
    public static class AnatomyUiMeshes
    {
        [Serializable] sealed class Part { public float[] vertices, normals; public int[] triangles, groups; public string[] names; }
        [Serializable] sealed class Data { public Part body, forearm; }
        static Data data;
        static Mesh body, forearm;
        static int[] guideGroups;
        static int GuideGroup(int original)
        {
            if(guideGroups==null)
            {
                var names=Source.body.names;guideGroups=new int[names.Length];
                for(int i=0;i<names.Length;i++)
                {
                    guideGroups[i]=i;
                    for(int j=0;j<i;j++)if(GuideRegion(names[i])==GuideRegion(names[j])){guideGroups[i]=guideGroups[j];break;}
                }
            }
            return guideGroups[original];
        }
        static Data Source => data ??= JsonUtility.FromJson<Data>(Resources.Load<TextAsset>("AnatomyUiPreviews").text);
        public static int BodyGroup(int triangle) => triangle >= 0 && triangle < Source.body.groups.Length ? GuideGroup(Source.body.groups[triangle]) : -1;
        public static string BodyRegion(int triangle) => triangle >= 0 && triangle < Source.body.groups.Length
            ? GuideRegion(Source.body.names[Source.body.groups[triangle]]) : null;
        public static string GuideRegion(string key)
        {
            if(key==null)return null;
            if(key=="chest"||key.StartsWith("upper-chest")||key.StartsWith("lower-chest"))return "chest-volume";
            if(key.StartsWith("abdomen"))return "abdomen-volume";
            if(key.StartsWith("pelvis")||key=="pelvic-perineum")return "pelvis-volume";
            return key;
        }
        static Bounds sourceBounds;
        static void SourceBounds(){if(sourceBounds.size.y>0)return;var v=Source.body.vertices;sourceBounds=new Bounds(new Vector3(-v[0],v[1],v[2]),Vector3.zero);for(int i=3;i<v.Length;i+=3)sourceBounds.Encapsulate(new Vector3(-v[i],v[i+1],v[i+2]));}
        public static Vector3 BodyToSource(Vector3 p){SourceBounds();return p*Mathf.Max(sourceBounds.size.x,Mathf.Max(sourceBounds.size.y,sourceBounds.size.z))+sourceBounds.center;}
        public static Vector3 SourceToBody(Vector3 p){SourceBounds();return (p-sourceBounds.center)/Mathf.Max(sourceBounds.size.x,Mathf.Max(sourceBounds.size.y,sourceBounds.size.z));}
        public static string BodyName(int group)=>group>=0&&group<Source.body.names.Length?Source.body.names[group]:null;
        public static Mesh Body => body != null ? body : body = Build(Source.body, false);
        public static Mesh Forearm => forearm != null ? forearm : forearm = Build(Source.forearm, true);
        static Mesh Build(Part src, bool arm)
        {
            var vertices = new Vector3[src.vertices.Length/3];
            for (int i=0;i<vertices.Length;i++)vertices[i]=new Vector3(-src.vertices[i*3],src.vertices[i*3+1],src.vertices[i*3+2]);
            var bounds=new Bounds(vertices[0],Vector3.zero);foreach(var v in vertices)bounds.Encapsulate(v);
            float scale=1f/Mathf.Max(bounds.size.x,Mathf.Max(bounds.size.y,bounds.size.z));for(int i=0;i<vertices.Length;i++)vertices[i]=(vertices[i]-bounds.center)*scale;
            if(!arm)
            {
                var sourceNormals=new Vector3[vertices.Length];for(int i=0;i<sourceNormals.Length;i++)sourceNormals[i]=new Vector3(-src.normals[i*3],src.normals[i*3+1],src.normals[i*3+2]);
                var lookup=new System.Collections.Generic.Dictionary<(int,int),int>();var vs=new System.Collections.Generic.List<Vector3>();var ns=new System.Collections.Generic.List<Vector3>();var uv=new System.Collections.Generic.List<Vector2>();var cs=new System.Collections.Generic.List<Color>();var ts=new int[src.triangles.Length];
                for(int face=0;face<src.groups.Length;face++)for(int corner=0;corner<3;corner++)
                {int original=src.triangles[face*3+corner];var key=(original,src.groups[face]);if(!lookup.TryGetValue(key,out int id)){id=vs.Count;lookup.Add(key,id);vs.Add(vertices[original]);ns.Add(sourceNormals[original]);uv.Add(new Vector2(GuideGroup(src.groups[face]),1));cs.Add(new Color(.74f,.48f,.34f));}ts[face*3+(corner==0?0:3-corner)]=id;}
                var skin=new Mesh{name="Continuous source skin selector",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};skin.SetVertices(vs);skin.SetNormals(ns);skin.SetColors(cs);skin.SetUVs(1,uv);skin.triangles=ts;skin.RecalculateBounds();return skin;
            }
            var triangles = (int[])src.triangles.Clone(); var colors = new Color[vertices.Length]; var ids = new Vector2[vertices.Length];
            for (int t = 0; t < triangles.Length/3; t++)
            {
                int tmp=triangles[t*3+1];triangles[t*3+1]=triangles[t*3+2];triangles[t*3+2]=tmp;
                int group=src.groups[t];
                var color=!arm ? new Color(.74f,.48f,.34f) : group==0 ? new Color(.93f,.86f,.67f) : group==1 ? new Color(.74f,.18f,.15f) : new Color(.26f,.42f,.9f);
                for(int c=0;c<3;c++) { colors[triangles[t*3+c]]=color; ids[triangles[t*3+c]]=new Vector2(group,1); }
            }
            var mesh = new Mesh { name = arm ? "Source forearm preview" : "Source body selector" };
            mesh.vertices=vertices;mesh.triangles=triangles;mesh.colors=colors;mesh.uv2=ids;mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
        }
    }
}
