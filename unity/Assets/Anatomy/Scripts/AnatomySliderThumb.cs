using UnityEngine;
namespace Anatomy
{
    /// <summary>High-contrast unlit slider handle without an animated orb shader.</summary>
    public sealed class AnatomySliderThumb : MonoBehaviour
    {
        Mesh mesh;Material material;
        public void Build(Color ink)
        {
            mesh=Instantiate(HoloFactory.Quad);mesh.name="Slider handle";
            mesh.colors=new[]{ink,ink,ink,ink};
            material=new Material(Resources.Load<Shader>("AnatomyPanelFlat"));
            gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=gameObject.AddComponent<MeshRenderer>();r.sharedMaterial=material;
            r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;r.receiveShadows=false;
            transform.localScale=new Vector3(.005f,.016f,1);
        }
        public void SetInk(Color ink){if(mesh!=null)mesh.colors=new[]{ink,ink,ink,ink};}
        void OnDestroy(){if(mesh!=null)Destroy(mesh);if(material!=null)Destroy(material);}
    }
}
