using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
namespace Anatomy
{
    public sealed class AnatomyBatchedIcon : MonoBehaviour {}
    /// <summary>Source-derived icons retain their individual 3D pick colliders;
    /// their geometry shares one draw. Upload colours only when a layer changes.</summary>
    public sealed class AnatomyIconBatch : MonoBehaviour
    {
        Mesh mesh;Material material;Material[] sources;Color[] baseColors,colors;int[] starts;float[] alphas;float next;
        public void Build()
        {
            var icons=GetComponentsInChildren<AnatomyBatchedIcon>();
            if(icons.Length==0)return;
            var parts=new List<CombineInstance>();var baked=new List<Color>();
            sources=new Material[icons.Length];starts=new int[icons.Length+1];alphas=new float[icons.Length];
            for(int i=0;i<icons.Length;i++)
            {
                var r=icons[i].GetComponent<MeshRenderer>();var m=icons[i].GetComponent<MeshFilter>().sharedMesh;
                sources[i]=r.sharedMaterial;starts[i]=baked.Count;baked.AddRange(m.colors);
                parts.Add(new CombineInstance{mesh=m,transform=transform.worldToLocalMatrix*icons[i].transform.localToWorldMatrix});
                r.enabled=false;alphas[i]=-1;
            }
            starts[icons.Length]=baked.Count;baseColors=baked.ToArray();colors=(Color[])baseColors.Clone();
            mesh=new Mesh{name="Source anatomy icons, one draw",indexFormat=IndexFormat.UInt32};mesh.CombineMeshes(parts.ToArray(),true,true);
            material=AnatomyStylePreview.Material(ColorMode.Solid);
            material.SetFloat("_UseVertexAlpha",1);material.SetFloat("_Alpha",1);
            material.SetFloat("_SrcBlend",5);material.SetFloat("_DstBlend",10);
            material.SetFloat("_ZWrite",1);material.SetFloat("_Cull",2);
            material.SetFloat("_RimStrength",.18f);material.renderQueue=3002;
            var go=new GameObject("Batched 3D anatomy icons");go.transform.SetParent(transform,false);go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=go.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
            Refresh();
        }
        void LateUpdate(){if(mesh==null||Time.unscaledTime<next)return;next=Time.unscaledTime+.1f;Refresh();}
        void Refresh()
        {
            bool dirty=false;
            for(int i=0;i<sources.Length;i++)
            {
                float a=sources[i].GetFloat("_Solid")>.5f?1:sources[i].GetFloat("_Alpha");if(a==alphas[i])continue;alphas[i]=a;dirty=true;
                for(int j=starts[i];j<starts[i+1];j++){colors[j]=baseColors[j];float gray=colors[j].grayscale;
                    colors[j]=Color.Lerp(new Color(gray,gray,gray,1),colors[j],Mathf.InverseLerp(.50f,1,a));colors[j].a=a;}
            }
            if(dirty)mesh.colors=colors;
        }
        void OnDestroy(){if(mesh!=null)Destroy(mesh);if(material!=null)Destroy(material);}
    }
}
