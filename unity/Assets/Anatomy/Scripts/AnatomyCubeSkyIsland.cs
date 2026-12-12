using System.Collections;
using System.Threading.Tasks;
using GLTFast;
using GLTFast.Logging;
using GLTFast.Materials;
using GLTFast.Schema;
using Camera = UnityEngine.Camera;
using Material = UnityEngine.Material;
using Texture = UnityEngine.Texture;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// The two SKY rooms and the passthrough LOGO FLOOR.
    ///
    /// Round 10 (owner, 1 Nov 2026: "that background is just lame ... one or two default skybox are fine ... dream and
    /// sky are just not there. Replace it with something else. Skyboxes"): SKY ISLAND and DREAM ISLAND (the baked
    /// Blender islands, kept in /srv/storage/anatomy-cube/env-skyisland*) are out of the app. In their place two
    /// photographed skies, nothing built: NIGHT SKY (Rogland Clear Night, the Milky Way over a dark field) and DUSK
    /// (Qwantani Dusk 2, a calm evening over a lake). Both CC0 from Poly Haven, tone-mapped to 8192 x 4096 JPGs
    /// (/srv/storage/anatomy-cube/env-skyboxes). No geometry: 0 triangles, the whole budget stays with the anatomy.
    /// Round 11 (owner: the photo studio was "dark, messy chairs, dirty walls ... REPLACE it with a proper clean environment
    /// (bright minimal gallery/lab look, soft neutral light, no clutter, solid opaque skybox)"): GALLERY, an original generated
    /// infinity cove - a soft grey-white wall melting into a warm grey floor, no horizon line, no objects
    /// (/srv/storage/anatomy-cube/env-skyboxes/gallery_sky.jpg; the photo studio files are kept there).
    ///
    /// The LOGO FLOOR (a 2.5 m stone disc with the logo under the body in your real room) still loads platform.glb with
    /// glTFast and our own material generator: its shader graphs are not in the build's shader list, and a stripped
    /// shader would leave it untextured on the headset only.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public const int NightSkyMode = 3, DuskMode = 4, GalleryMode = 5, VoidMode = 6, DarkStudioMode = 7;
        static bool IsSkybox(int mode) => mode >= NightSkyMode && mode <= DarkStudioMode;
        static string SkyboxFile(int mode) => mode == DuskMode ? "dusk" : mode == GalleryMode ? "gallery" : mode == VoidMode ? "void" : mode == DarkStudioMode ? "studio" : "night";
        // Where each photograph's subject (the Milky Way's arch, the afterglow over the lake) sits across the image
        // (u, 0..1): turned to stand straight ahead, behind the body.
        static float SkyboxAhead(int mode) => mode == DuskMode ? 0.55f : mode == GalleryMode ? 0.5f : 0.60f;
        GameObject m_Platform; bool m_PlatformLoading, m_SkyboxLoading;
        readonly Material[] m_Skyboxes = new Material[8];
        Material m_SkyboxSky => IsSkybox(WorldMode) ? m_Skyboxes[WorldMode] : null;
        // Round 10 (owner: "remove the Nebulytic logo/label on the ground; it is a distracting logo"): off, and no longer offered.
        public bool LogoFloor { get; set; } = false;

        sealed class BakedMaterials : IMaterialGenerator
        {
            static Shader s_Shader;
            static Shader Shader => s_Shader != null ? s_Shader : (s_Shader = Shader.Find("Anatomy/CubeWorldBaked"));
            public Material GetDefaultMaterial(bool pointsSupport = false) => new Material(Shader) { name = "Baked default" };
            public Material GenerateMaterial(MaterialBase m, IGltfReadable gltf, bool pointsSupport = false)
            {
                var mat = new Material(Shader) { name = m.name };
                // Untextured materials (the dream island's tether "Threads") carry their colour as baseColorFactor
                // (linear in glTF; the project is linear too).
                if (m.PbrMetallicRoughness != null) mat.SetColor("_Tint", m.PbrMetallicRoughness.BaseColor);
                var ti = m.PbrMetallicRoughness?.BaseColorTexture;
                if (ti != null && ti.index >= 0)
                {
                    var img = gltf.GetImage(gltf.GetSourceTexture(ti.index).GetImageIndex());
                    if (img != null) { img.anisoLevel = 4; mat.SetTexture("_MainTex", img); }
                }
                if (m.GetAlphaMode() == MaterialBase.AlphaMode.Blend)
                {
                    mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    mat.SetFloat("_ZWrite", 0f); mat.SetFloat("_Cull", 0f); mat.renderQueue = (int)RenderQueue.Transparent - 10;
                }
                return mat;
            }
            public void SetLogger(ICodeLogger logger) { }
        }

        /// <summary>One GLB from StreamingAssets/anatomy-cube/world, instantiated under a new parent (null on failure).</summary>
        IEnumerator LoadGlb(string file, System.Action<GameObject, int> done)
        {
            var gltf = new GltfImport(materialGenerator: new BakedMaterials());
            Task<bool> load = gltf.Load(AnatomyLibrary.Url("world/" + file, "anatomy-cube"));
            while (!load.IsCompleted) yield return null;
            if (load.IsFaulted || !load.Result) { Debug.LogWarning("[CubeWorld] " + file + " did not load"); done(null, 0); yield break; }
            var root = new GameObject(file);
            var inst = gltf.InstantiateMainSceneAsync(root.transform);
            while (!inst.IsCompleted) yield return null;
            int tris = 0;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
                if (mf.sharedMesh != null) for (int s = 0; s < mf.sharedMesh.subMeshCount; s++) tris += (int)mf.sharedMesh.GetIndexCount(s) / 3;
            foreach (var r in root.GetComponentsInChildren<Renderer>()) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; }
            done(root, tris);
        }

        IEnumerator LoadSkybox(int mode)
        {
            m_SkyboxLoading = true;
            if (m_WorldRoot == null) m_WorldRoot = new GameObject("Cube VR rooms");
            string p = AnatomyLibrary.Url("world/" + SkyboxFile(mode) + "_sky.jpg", "anatomy-cube");
            using (var rq = UnityWebRequestTexture.GetTexture(p, true))
            {
                yield return rq.SendWebRequest();
                var skyShader = Shader.Find("Skybox/Panoramic");
                if (rq.result == UnityWebRequest.Result.Success && skyShader != null)
                {
                    var t = DownloadHandlerTexture.GetContent(rq); t.wrapMode = TextureWrapMode.Clamp; t.anisoLevel = 1;
                    // 0.2.42: no mip chain. Where the panorama wraps (u 1 -> 0) the UV derivative jumps, the sampler picks the
                    // smallest mip and a thin dashed line ran up the sky from the horizon (seen in the store renders). The sky is
                    // magnified on the headset (4k texels round 360 degrees), so mip 0 alone costs no aliasing.
                    if (t.mipmapCount > 1 && SystemInfo.copyTextureSupport != CopyTextureSupport.None)
                    {
                        var flat = new Texture2D(t.width, t.height, t.format, false) { wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, anisoLevel = 1, name = t.name };   // U repeats: the two edges blend
                        Graphics.CopyTexture(t, 0, 0, flat, 0, 0);
                        Destroy(t); t = flat;
                    }
                    var sky = new Material(skyShader) { name = WorldNames[mode] + " sky" };
                    sky.SetTexture("_MainTex", t); sky.SetFloat("_Exposure", 1f);
                    m_Skyboxes[mode] = sky;
                }
                else Debug.LogWarning("[CubeWorld] " + WorldNames[mode] + ": " + rq.error);
            }
            // Nothing to draw but the sky: an empty marker, so WorldReady and SetActive work as for the built rooms.
            var marker = new GameObject(WorldNames[mode]); marker.transform.SetParent(m_WorldRoot.transform, false);
            marker.SetActive(WorldMode == mode);
            m_Worlds[mode] = marker;
            m_SkyboxLoading = false;
            if (WorldMode == mode) ShowWorld();
        }

        /// <summary>The sky turns with the room root, so its subject stands straight ahead of you, behind the body.</summary>
        void PlaceSkybox()
        {
            if (m_SkyboxSky == null || m_WorldRoot == null) return;
            // Unity's panoramic samples u = 0.5 - (atan2(z, x) + rotation) / 2pi: straight ahead (+Z, 90 degrees) lands on
            // u when rotation = 90 - 360 u; the root's yaw is added so the sky turns with the room.
            float rot = 90f - 360f * SkyboxAhead(WorldMode);
            m_SkyboxSky.SetFloat("_Rotation", Mathf.Repeat(rot + m_WorldRoot.transform.eulerAngles.y, 360f));
        }

        // ---- the passthrough LOGO FLOOR ----

        void ShowPlatform()
        {
            bool want = WorldMode == 0 && LogoFloor && !m_VideoMode;
            if (want && m_Platform == null && !m_PlatformLoading) { StartCoroutine(LoadPlatform()); return; }
            if (m_Platform != null) { m_Platform.SetActive(want); if (want) PlacePlatform(); }
        }

        IEnumerator LoadPlatform()
        {
            m_PlatformLoading = true;
            yield return LoadGlb("platform.glb", (g, t) => m_Platform = g);
            m_PlatformLoading = false;
            ShowPlatform();
        }

        /// <summary>Centred under the body's feet, its lettering facing you.</summary>
        void PlacePlatform()
        {
            if (m_Platform == null) return;
            var cam = Camera.main;
            Vector3 eye = cam != null ? cam.transform.position : new Vector3(0f, 1.6f, 0f);
            Vector3 feet = BodyT.TransformPoint(new Vector3(0f, m_BodyMin.y, 0f));
            Vector3 f = Vector3.ProjectOnPlane(feet - eye, Vector3.up); if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
            m_Platform.transform.SetPositionAndRotation(new Vector3(feet.x, feet.y + 0.002f, feet.z), Quaternion.LookRotation(f.normalized, Vector3.up));
        }
    }
}
