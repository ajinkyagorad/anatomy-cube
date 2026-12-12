using System;
using UnityEngine;
namespace Anatomy
{
    public sealed class AnatomyOwnedMaterial:MonoBehaviour
    { public Material Material;void OnDestroy(){if(Material!=null)Destroy(Material);} }
    public static class AnatomyMenuIcons
    {
        [Serializable] sealed class Entry{public string key;public float[] vertices,normals;public int[] triangles;public float[] color;}
        [Serializable] sealed class Data{public Entry[] entries;}
        static Data data;static readonly System.Collections.Generic.Dictionary<string,Mesh> meshes=new System.Collections.Generic.Dictionary<string,Mesh>();
        static Data developmentData;
        static Data DevelopmentData=>developmentData??=JsonUtility.FromJson<Data>(Resources.Load<TextAsset>("AnatomyDevelopmentIcons").text);
        public static int SourceFor(string key)=>key=="skeletal"?1:key=="circulatory"?5:key=="lymphatic"?6:key=="sensory"?7:8;
        public static Mesh Get(string key)
        {
            if(meshes.TryGetValue(key,out var result))return result;
            data??=JsonUtility.FromJson<Data>(Resources.Load<TextAsset>("AnatomyMenuIcons").text);
            var collection=key.StartsWith("development-")?DevelopmentData:data;
            var entry=Array.Find(collection.entries,x=>x.key==key)??collection.entries[0];var v=new Vector3[entry.vertices.Length/3];var n=new Vector3[v.Length];var c=new Color[v.Length];var color=new Color(entry.color[0],entry.color[1],entry.color[2]);
            for(int i=0;i<v.Length;i++){v[i]=new Vector3(-entry.vertices[i*3],entry.vertices[i*3+1],entry.vertices[i*3+2]);n[i]=new Vector3(-entry.normals[i*3],entry.normals[i*3+1],entry.normals[i*3+2]);c[i]=color;}
            var b=new Bounds(v[0],Vector3.zero);foreach(var point in v)b.Encapsulate(point);float scale=1/Mathf.Max(b.size.x,Mathf.Max(b.size.y,b.size.z));for(int i=0;i<v.Length;i++)v[i]=(v[i]-b.center)*scale;
            var t=(int[])entry.triangles.Clone();for(int i=0;i<t.Length;i+=3){int temp=t[i+1];t[i+1]=t[i+2];t[i+2]=temp;}
            result=new Mesh{name="Anatomy icon "+key};result.vertices=v;result.normals=n;result.colors=c;result.triangles=t;result.RecalculateBounds();meshes.Add(key,result);return result;
        }
    }
    public sealed class AnatomyCylinderGuide:MonoBehaviour
    {
        Mesh mesh;Material material;
        public static void Create(Transform parent,Vector3 center,float radius,float height)
        {
            var go=new GameObject("Rotation cylinder guide");go.transform.SetParent(parent,false);go.transform.localPosition=center;go.AddComponent<AnatomyCylinderGuide>().Build(radius,height);
        }
        void Build(float radius,float height)
        {
            var v=new System.Collections.Generic.List<Vector3>();var t=new System.Collections.Generic.List<int>();
            for(int ring=0;ring<2;ring++)for(int i=0;i<48;i++)
            {float a=i*Mathf.PI*2/48,b=(i+1)*Mathf.PI*2/48;int k=v.Count;float y=(ring==0?-1:1)*height*.5f;foreach(float edgeRadius in new[]{radius-.0006f,radius+.0006f}){v.Add(new Vector3(Mathf.Cos(a)*edgeRadius,y,Mathf.Sin(a)*edgeRadius));v.Add(new Vector3(Mathf.Cos(b)*edgeRadius,y,Mathf.Sin(b)*edgeRadius));}t.AddRange(new[]{k,k+1,k+2,k+2,k+1,k+3});}
            mesh=new Mesh{name="Thin rotation guide rings"};mesh.SetVertices(v);mesh.SetTriangles(t,0);var c=new Color[v.Count];for(int i=0;i<c.Length;i++)c[i]=new Color(.92f,.88f,.8f,.42f);mesh.colors=c;mesh.RecalculateBounds();
            material=new Material(Resources.Load<Shader>("AnatomyPanelFlat"));gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;var r=gameObject.AddComponent<MeshRenderer>();r.sharedMaterial=material;r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;r.receiveShadows=false;
        }
        void OnDestroy(){if(mesh!=null)Destroy(mesh);if(material!=null)Destroy(material);}
    }
}
