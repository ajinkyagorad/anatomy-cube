using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Selection bounds drawn as eight corner brackets — three short segments per
    /// corner — with no edges between them.
    ///
    /// The gap is the whole effect. A closed wireframe box reads as a cage and, on a
    /// translucent anatomical structure, its twelve edges compete with the silhouette
    /// you are trying to look at. Corners alone state the extent and leave the object
    /// legible, which is why every targeting reticle in the genre is drawn this way.
    ///
    /// One mesh with <see cref="MeshTopology.Lines"/>, so eight brackets cost one draw
    /// call rather than eight LineRenderers.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class CornerBounds : MonoBehaviour
    {
        [Tooltip("Bracket arm length as a fraction of the shortest bounds axis.")]
        [Range(0.05f, 0.45f)] public float ArmFraction = 0.22f;

        [Tooltip("Metres the box sits outside the object's bounds.")]
        public float Padding = 0.012f;

        public Color Tint = new Color(0.55f, 0.9f, 1f, 1f);

        Mesh m_Mesh;
        Material m_Material;
        Bounds m_Bounds;
        BoxCollider m_Box;

        public static CornerBounds Attach(Transform parent, Bounds localBounds, Color tint)
        {
            var go = new GameObject("SelectionBounds");
            go.transform.SetParent(parent, false);

            var cb = go.AddComponent<CornerBounds>();
            cb.Tint = tint;
            cb.SetBounds(localBounds);
            return cb;
        }

        void Awake()
        {
            m_Mesh = new Mesh { name = "CornerBounds" };
            GetComponent<MeshFilter>().sharedMesh = m_Mesh;

            var mr = GetComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            // URP/Unlit is already in Always Included Shaders, so this needs no
            // registration of its own and cannot strip to magenta.
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            m_Material = new Material(shader) { name = "CornerBounds" };
            m_Material.SetColor("_BaseColor", Tint);

            // Configured transparent, not just shoved into the transparent queue.
            //
            // This only ever set renderQueue, on a material still configured opaque -
            // so it wrote depth and ignored its own alpha, and it drew over the body
            // only because Anatomy.shader happens to be ZWrite Off and leaves nothing in
            // the depth buffer to fail against. That is a correct result resting on a
            // property of a different shader. Stating the blend state here makes it hold
            // whatever the body does later.
            //
            // ZTest is deliberately left alone: URP/Unlit declares _Surface, _Blend,
            // _SrcBlend, _DstBlend and _ZWrite but has no _ZTest property, so setting one
            // would be a silent no-op. LEqual is right anyway - the brackets should be
            // hidden by real walls, just not by the translucent structure they enclose.
            m_Material.SetFloat("_Surface", 1f);                            // transparent
            m_Material.SetFloat("_Blend", 0f);                              // alpha
            m_Material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m_Material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m_Material.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            m_Material.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m_Material.SetFloat("_ZWrite", 0f);
            m_Material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m_Material.renderQueue = 3100;
            mr.sharedMaterial = m_Material;
        }

        public void SetBounds(Bounds localBounds)
        {
            m_Bounds = localBounds;
            if (m_Mesh == null) return;
            Rebuild();
        }

        public void SetTint(Color c)
        {
            Tint = c;
            if (m_Material != null) m_Material.SetColor("_BaseColor", c);
        }

        /// <summary>
        /// Rebuild when the piece has been resized.
        ///
        /// Padding and the minimum arm are quoted in metres but the mesh is built in
        /// this transform's local space, and the brackets are parented to a piece that
        /// two-handed scaling can take to six times its size - so a 12 mm standoff
        /// silently became a 72 mm one, and the brackets drifted away from the object
        /// they were supposed to be measuring. Dividing by the current lossy scale
        /// keeps them at 12 mm on screen whatever the piece is doing.
        /// </summary>
        void LateUpdate()
        {
            if (!Mathf.Approximately(WorldScale(), m_BuiltScale)) Rebuild();
        }

        float m_BuiltScale = -1f;

        float WorldScale()
        {
            var s = transform.lossyScale;
            return Mathf.Max(Mathf.Abs(s.x), Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z)));
        }

        void Rebuild()
        {
            m_BuiltScale = WorldScale();
            float inv = 1f / Mathf.Max(m_BuiltScale, 1e-4f);

            Vector3 c = m_Bounds.center;
            Vector3 e = m_Bounds.extents + Vector3.one * (Padding * inv);

            // Arm length from the *shortest* axis: sized off the longest, a flat
            // structure like a rib gets brackets that meet in the middle and the
            // corners stop reading as corners.
            float shortest = Mathf.Min(e.x, Mathf.Min(e.y, e.z)) * 2f;
            float arm = Mathf.Max(shortest * ArmFraction, 0.004f * inv);

            var verts = new Vector3[48];   // 8 corners x 3 segments x 2 points
            var idx = new int[48];
            int v = 0;

            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                var corner = c + new Vector3(e.x * sx, e.y * sy, e.z * sz);

                // Three arms, each running back along its axis toward the box centre.
                verts[v] = corner; verts[v + 1] = corner + new Vector3(-arm * sx, 0f, 0f); v += 2;
                verts[v] = corner; verts[v + 1] = corner + new Vector3(0f, -arm * sy, 0f); v += 2;
                verts[v] = corner; verts[v + 1] = corner + new Vector3(0f, 0f, -arm * sz); v += 2;
            }

            for (int i = 0; i < idx.Length; i++) idx[i] = i;

            m_Mesh.Clear();
            m_Mesh.SetVertices(verts);
            m_Mesh.SetIndices(idx, MeshTopology.Lines, 0);
            m_Mesh.RecalculateBounds();

            // The brackets themselves have no volume. A box matching the padded
            // bounds lets the ray hit a corner or an edge of the sci-cube, not
            // only the tight hull of a thin nerve.
            if (m_Box == null) m_Box = gameObject.AddComponent<BoxCollider>();
            m_Box.center = c;
            m_Box.size = e * 2f;
        }

        void OnDestroy()
        {
            if (m_Mesh != null) Destroy(m_Mesh);
            if (m_Material != null) Destroy(m_Material);
        }
    }
}
