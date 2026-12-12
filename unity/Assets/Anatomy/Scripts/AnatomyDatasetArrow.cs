using System.Collections.Generic;
using UnityEngine;
namespace Anatomy
{
    /// <summary>Small grabbable-looking 3D chevron used only to change dataset.</summary>
    public sealed class AnatomyDatasetArrow : MonoBehaviour
    {
        Mesh mesh;Material material;
        public void Build(Color? tint=null)
        {
            var outline=new[]{new Vector2(-.008f,.012f),new Vector2(.001f,.012f),
                new Vector2(.011f,0),new Vector2(.001f,-.012f),new Vector2(-.008f,-.012f),new Vector2(.002f,0)};
            var source=new List<Vector3>();foreach(float z in new[]{-.004f,.004f})
                foreach(var q in outline)source.Add(new Vector3(q.x,q.y,z));
            var faces=new List<int>();int[] front={0,1,5,1,2,5,2,3,5,3,4,5};
            faces.AddRange(front);
            for(int i=0;i<front.Length;i+=3){faces.Add(front[i]+6);faces.Add(front[i+2]+6);faces.Add(front[i+1]+6);}
            for(int i=0;i<6;i++){int j=(i+1)%6;faces.AddRange(new[]{i,j,j+6,j+6,i+6,i});}
            var vertices=new Vector3[faces.Count];var colors=new Color[faces.Count];var uv=new Vector2[faces.Count];var indices=new int[faces.Count];
            for(int i=0;i<faces.Count;i++){vertices[i]=source[faces[i]];colors[i]=tint??new Color(.96f,.88f,.72f,1);uv[i]=new Vector2(0,1);indices[i]=i;}
            mesh=new Mesh{name="Solid 3D dataset chevron"};mesh.vertices=vertices;mesh.colors=colors;mesh.uv2=uv;mesh.triangles=indices;mesh.RecalculateNormals();mesh.RecalculateBounds();
            material=AnatomyStylePreview.Material(ColorMode.Solid);material.SetFloat("_Cull",0);
            gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=gameObject.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;
        }
        public void SetTint(Color tint){if(mesh==null)return;var colors=mesh.colors;for(int i=0;i<colors.Length;i++)colors[i]=tint;mesh.colors=colors;}
        void OnDestroy(){if(mesh!=null)Destroy(mesh);if(material!=null)Destroy(material);}
    }
}
