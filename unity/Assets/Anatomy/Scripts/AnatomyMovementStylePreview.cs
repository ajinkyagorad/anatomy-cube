using UnityEngine;

namespace Anatomy
{
    /// <summary>Owns an independent schematic mesh for each Movement style choice.</summary>
    public sealed class AnatomyMovementStylePreview : MonoBehaviour
    {
        Mesh m_Mesh;
        Material m_Material;
        public ColorMode Mode { get; private set; }
        public Color PreviewColor { get; private set; }
        public float GeometryDensity { get; private set; }

        public void Build(Mesh source, ColorMode mode, int muscle, float density)
        {
            Mode = mode;
            GeometryDensity = density;
            m_Mesh = Instantiate(source);
            m_Mesh.name = "Movement " + mode + " style preview";
            var colors = m_Mesh.colors;
            PreviewColor = mode == ColorMode.Vibrant ? AnatomyPalette.Vibrant(muscle, 3)
                : mode == ColorMode.Density ? AnatomyPalette.Density(density, 5f, 8f)
                : new Color(.58f, .14f, .10f);
            for (int i = 0; i < colors.Length; i++)
            {
                // Natural tendon ends remain pale in anatomical appearances.
                bool tendon = colors[i].r > .89f && colors[i].g > .8f;
                if (mode == ColorMode.Vibrant || mode == ColorMode.Density || !tendon)
                    colors[i] = PreviewColor;
            }
            m_Mesh.colors = colors;
            m_Material = AnatomyStylePreview.Material(mode);
            m_Material.SetFloat("_PreviewLayers", 0f);
            m_Material.SetFloat("_UsePalette", 0f);
            gameObject.AddComponent<MeshFilter>().sharedMesh = m_Mesh;
            var renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = m_Material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        void OnDestroy()
        {
            if (m_Mesh != null) Destroy(m_Mesh);
            if (m_Material != null) Destroy(m_Material);
        }
    }
}
