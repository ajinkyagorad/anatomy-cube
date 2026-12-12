using UnityEngine;
namespace Anatomy
{
    public sealed class AnatomyStylePreview : MonoBehaviour
    {
        Mesh m_Mesh; Material m_Material;
        public void Build(ColorMode mode)
        {
            m_Mesh=Instantiate(AnatomyUiMeshes.Forearm);
            var colors=m_Mesh.colors;var ids=m_Mesh.uv2;var verts=m_Mesh.vertices;
            var bounds=new Bounds[3];var counts=new int[3];var faces=m_Mesh.triangles;
            for(int i=0;i<verts.Length;i++){int g=Mathf.RoundToInt(ids[i].x);if(counts[g]++==0)bounds[g]=new Bounds(verts[i],Vector3.zero);else bounds[g].Encapsulate(verts[i]);}
            var density=new float[3];float lo=float.MaxValue,hi=float.MinValue;
            for(int g=0;g<3;g++){int n=0;for(int i=0;i<faces.Length;i+=3)if(Mathf.RoundToInt(ids[faces[i]].x)==g)n++;var size=bounds[g].size;density[g]=n/Mathf.Max(size.x*size.y*size.z,1e-9f);lo=Mathf.Min(lo,Mathf.Log10(density[g]));hi=Mathf.Max(hi,Mathf.Log10(density[g]));}
            for(int i=0;i<colors.Length;i++)
            {
                if(mode==ColorMode.Vibrant) colors[i]=AnatomyPalette.Vibrant(0,Mathf.RoundToInt(ids[i].x)==0?0:Mathf.RoundToInt(ids[i].x)==1?3:4);
                if(mode==ColorMode.Density) colors[i]=AnatomyPalette.Density(density[Mathf.RoundToInt(ids[i].x)],lo,hi);
            }
            m_Mesh.colors=colors;
            m_Material=Material(mode);
            m_Material.SetFloat("_PreviewLayers",0);
            gameObject.AddComponent<MeshFilter>().sharedMesh=m_Mesh;
            var renderer=gameObject.AddComponent<MeshRenderer>();renderer.sharedMaterial=m_Material;
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;
        }
        public static Material Material(ColorMode mode)
        {
            var material=new Material(Shader.Find("Anatomy/Structure"));bool solid=mode==ColorMode.Solid;
            material.SetFloat("_Cull",solid?2:0);material.SetFloat("_Solid",solid?1:0);material.SetFloat("_ZWrite",solid?1:0);
            material.SetFloat("_SrcBlend",solid?1:5);material.SetFloat("_DstBlend",solid?0:10);
            material.SetFloat("_Alpha",solid?1:.65f);material.SetFloat("_RimStrength",solid?.18f:.35f);material.SetFloat("_ContextAlpha",.55f*.30f);
            material.renderQueue=solid?3001:3002;return material;
        }
        void OnDestroy(){ if(m_Mesh!=null)Destroy(m_Mesh);if(m_Material!=null)Destroy(m_Material); }
    }
}
