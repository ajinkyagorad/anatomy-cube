using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// VR rooms beside passthrough (round 4, owner: "add a VR mode in addition to pass-through ... a calm
    /// heaven ... a floor and maybe nearby walls, but also open sky ... minimal effect on the FPS ...
    /// maybe multiple VR scenes").
    ///
    /// Meta's own Home environments cannot be used (Meta's assets, not licensed to other apps) and no
    /// store asset may be bought here, so the rooms are built from Poly Haven assets, which are CC0
    /// (public domain: commercial use, no attribution needed): a photographed sky (Kloppenheim 06 pure
    /// sky, by Greg Zaal and Jarod Guest), photoscanned marble and plaster.
    ///  - TERRACE: an open marble terrace with a low wall and columns behind the body, under the sky.
    ///  - STUDIO: a soft, bright room with a curved wall that sweeps into the floor.
    /// Built in code at the body, under it, with light and ambient occlusion baked into vertex colours:
    /// unlit, no real-time lights, about 6k triangles, counted in the frame budget.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        /// <summary>The rooms offered, in order (round 11): REAL ROOM, NIGHT SKY, DUSK, GALLERY.</summary>
        static readonly int[] RoomOrder = { 0, 3, 6, 7, 4, 5 };   // round 16: two dark rooms (VOID, DARK STUDIO) beside the night sky
        static readonly string[] WorldNames = { "REAL ROOM", "TERRACE", "STUDIO", "NIGHT SKY", "DUSK", "GALLERY", "VOID", "DARK STUDIO" };
        public int WorldMode { get; private set; }   // 0 passthrough, 1 terrace, 2 studio, 3 night sky, 4 dusk, 5 gallery (skyboxes: AnatomyCubeSkyIsland)
        GameObject m_WorldRoot; readonly GameObject[] m_Worlds = new GameObject[8];
        Material m_SkyMat; int m_WorldTris;
        public int WorldTriangles => WorldMode == 0 ? 0 : IsSkybox(WorldMode) ? 0 : m_WorldTris;

        public void SetWorld(int mode)
        {
            WorldMode = Mathf.Clamp(mode, 0, WorldNames.Length - 1);
            // Round 11 (owner: "remove Studio and Terrace; keep night sky, real room, optional Dusk, plus the clean replacement"):
            // the built rooms are no longer offered (their code stays; their textures are out of the build).
            if (WorldMode == 1 || WorldMode == 2) WorldMode = 0;
            if (IsSkybox(WorldMode) && m_Worlds[WorldMode] == null)
            {
                if (!m_SkyboxLoading) StartCoroutine(LoadSkybox(WorldMode));
                Notify("loading the " + WorldNames[WorldMode].ToLowerInvariant() + " ...", false); return;
            }
            if (WorldMode > 0 && !IsSkybox(WorldMode) && (m_WorldRoot == null || m_Worlds[1] == null)) { if (!m_WorldLoading) StartCoroutine(LoadWorlds()); Notify("loading the room ...", false); return; }
            ShowWorld();
        }

        public bool WorldReady => WorldMode == 0 || m_Worlds[WorldMode] != null;
        bool m_WorldLoading;

        void ShowWorld()
        {
            AnatomyEnvironment.Set(WorldMode == 1 || IsSkybox(WorldMode) ? RoomMode.Terrace : WorldMode == 2 ? RoomMode.Studio : RoomMode.Passthrough);
            if (WorldMode > 0) PlaceWorld();
            for (int k = 1; k < m_Worlds.Length; k++) if (m_Worlds[k] != null) m_Worlds[k].SetActive(WorldMode == k);
            RenderSettings.skybox = WorldMode == 1 ? m_SkyMat : IsSkybox(WorldMode) ? m_SkyboxSky : null;
            ShowPlatform();
            // Round 11: see-through anatomy 1.7x denser in passthrough (the room shows through it otherwise); 1 in VR rooms.
            Shader.SetGlobalFloat("_PassAlpha", WorldMode == 0 ? 1.7f : 1f);
            // Bright rooms: denser panel glass (round 11: white text on a pale gallery wall was hard to read).
            bool bright = WorldMode == 1 || WorldMode == 2 || WorldMode == GalleryMode;
            AnatomyCubeMenu.BackdropAlpha = bright ? 0.66f : AnatomyCubeMenu.CubeGlass.BackdropAlpha;
            foreach (var m in new[] { m_Menu, m_HandMenu, m_Detail, m_Steps, m_TourCard }) if (m != null) m.RefreshBackdrop();
            Notify(WorldMode == 0 ? "REAL ROOM: passthrough" : WorldNames[WorldMode] + ": a VR room (RECENTER moves it under the body)", false);
        }

        /// <summary>The textures ship in StreamingAssets/anatomy-cube/world (cube only, so the store APK never carries them).</summary>
        IEnumerator LoadWorlds()
        {
            m_WorldLoading = true;
            var tex = new Dictionary<string, Texture2D>();
            foreach (var n in new[] { "sky", "marble_diff", "marble_ao", "plaster_diff", "plaster_ao" })
            {
                string path = System.IO.Path.Combine(Application.streamingAssetsPath, "anatomy-cube", "world", n + ".jpg");
                if (!path.Contains("://")) path = "file://" + path;
                using var rq = UnityWebRequestTexture.GetTexture(path, true);
                yield return rq.SendWebRequest();
                if (rq.result == UnityWebRequest.Result.Success)
                {
                    var t = DownloadHandlerTexture.GetContent(rq);
                    t.wrapMode = n == "sky" ? TextureWrapMode.Clamp : TextureWrapMode.Repeat; t.anisoLevel = n == "sky" ? 1 : 4; t.name = n;
                    tex[n] = t;
                }
                else Debug.LogWarning("[CubeWorld] " + n + ": " + rq.error);
            }
            EnsureWorlds(tex);
            m_WorldLoading = false;
            ShowWorld();
        }

        /// <summary>Under the body, between you and it, turned to face you.</summary>
        void PlaceWorld()
        {
            if (m_WorldRoot == null) return;
            var cam = Camera.main;
            Vector3 eye = cam != null ? cam.transform.position : new Vector3(0f, 1.6f, 0f);
            Vector3 c = (eye + BodyCentre) * 0.5f; c.y = 0f;
            Vector3 f = Vector3.ProjectOnPlane(BodyCentre - eye, Vector3.up); if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
            m_WorldRoot.transform.SetPositionAndRotation(c, Quaternion.LookRotation(f.normalized, Vector3.up));
            PlaceSkybox();
        }

        void EnsureWorlds(Dictionary<string, Texture2D> tex)
        {
            if (m_Worlds[1] != null) return;
            if (m_WorldRoot == null) m_WorldRoot = new GameObject("Cube VR rooms");
            var shader = Shader.Find("Anatomy/CubeWorld");
            var texs = tex;
            Material Mat(string tex, string ao, Vector2 tile, Color tint)
            {
                var m = new Material(shader) { name = "World " + tex };
                if (texs.TryGetValue(tex, out var a)) m.SetTexture("_MainTex", a);
                if (texs.TryGetValue(ao, out var b)) m.SetTexture("_AOTex", b);
                m.SetTextureScale("_MainTex", tile); m.SetColor("_Tint", tint);
                return m;
            }
            var marble = Mat("marble_diff", "marble_ao", Vector2.one, new Color(1.02f, 1f, 0.97f));
            var plaster = Mat("plaster_diff", "plaster_ao", Vector2.one, new Color(1.05f, 1.02f, 0.98f));
            texs.TryGetValue("sky", out var sky);
            var skyShader = Shader.Find("Skybox/Panoramic");
            if (sky != null && skyShader != null)
            {
                m_SkyMat = new Material(skyShader) { name = "Terrace sky" };
                m_SkyMat.SetTexture("_MainTex", sky); m_SkyMat.SetFloat("_Exposure", 0.85f); m_SkyMat.SetFloat("_Rotation", 200f);
            }
            m_WorldTris = 0;
            m_Worlds[1] = BuildTerrace(marble, plaster);
            m_Worlds[2] = BuildStudio(marble, plaster);
        }

        // ---- the rooms ------------------------------------------------------------------------

        sealed class RoomMesh
        {
            public readonly List<Vector3> V = new List<Vector3>(); public readonly List<Vector2> U = new List<Vector2>();
            public readonly List<Color> C = new List<Color>(); public readonly List<int> I = new List<int>();
            static readonly Vector3 Sun = new Vector3(-0.35f, 0.75f, 0.55f).normalized;

            /// <summary>Baked light: sky ambient + a soft warm sun + darkening near the floor and inside corners.</summary>
            public static Color Light(Vector3 p, Vector3 n, float occlusion)
            {
                float l = 0.62f + 0.42f * Mathf.Max(0f, Vector3.Dot(n, Sun)) + 0.08f * Mathf.Max(0f, n.y);
                l *= Mathf.Lerp(0.72f, 1f, Mathf.Clamp01(p.y / 0.5f + (n.y > 0.5f ? 1f : 0f))) * occlusion;
                return new Color(l * 1.02f, l, l * 0.95f, 1f);
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, float occ = 1f)
            {
                var n = Vector3.Cross(b - a, c - a).normalized;
                int k = V.Count;
                V.Add(a); V.Add(b); V.Add(c); V.Add(d); U.Add(ua); U.Add(ub); U.Add(uc); U.Add(ud);
                C.Add(Light(a, n, occ)); C.Add(Light(b, n, occ)); C.Add(Light(c, n, occ)); C.Add(Light(d, n, occ));
                I.Add(k); I.Add(k + 1); I.Add(k + 2); I.Add(k); I.Add(k + 2); I.Add(k + 3);
            }

            /// <summary>A ring band of a surface of revolution between two (radius, height) profile points, over [a0, a1] degrees.</summary>
            public void Band(Vector2 p0, Vector2 p1, float a0, float a1, int seg, float uvScale, bool outward)
            {
                for (int s = 0; s < seg; s++)
                {
                    float t0 = Mathf.Deg2Rad * Mathf.Lerp(a0, a1, s / (float)seg), t1 = Mathf.Deg2Rad * Mathf.Lerp(a0, a1, (s + 1) / (float)seg);
                    Vector3 P(Vector2 pr, float t) => new Vector3(Mathf.Sin(t) * pr.x, pr.y, Mathf.Cos(t) * pr.x);
                    Vector3 A = P(p0, t0), Bq = P(p0, t1), Cq = P(p1, t1), D = P(p1, t0);
                    float arc0 = t0 * p0.x / uvScale, arc1 = t1 * p0.x / uvScale;
                    var u0 = new Vector2(arc0, p0.y / uvScale); var u1 = new Vector2(arc1, p0.y / uvScale);
                    var u2 = new Vector2(arc1, p1.y / uvScale + (p1.x - p0.x) / uvScale); var u3 = new Vector2(arc0, p1.y / uvScale + (p1.x - p0.x) / uvScale);
                    float occ = Mathf.Lerp(0.8f, 1f, Mathf.Clamp01(Mathf.Min(p0.y, p1.y) / 0.6f));
                    if (outward) Quad(A, Bq, Cq, D, u0, u1, u2, u3, occ); else Quad(A, D, Cq, Bq, u0, u3, u2, u1, occ);
                }
            }

            public void Disc(float r, int seg, float y, float uvScale)
            {
                int c0 = V.Count; V.Add(new Vector3(0f, y, 0f)); U.Add(Vector2.zero); C.Add(Light(Vector3.up, Vector3.up, 1f));
                for (int s = 0; s <= seg; s++)
                {
                    float t = Mathf.PI * 2f * s / seg; var p = new Vector3(Mathf.Sin(t) * r, y, Mathf.Cos(t) * r);
                    V.Add(p); U.Add(new Vector2(p.x, p.z) / uvScale); C.Add(Light(p + Vector3.up, Vector3.up, 0.93f));   // a little darker at the rim
                    if (s > 0) { I.Add(c0); I.Add(c0 + s); I.Add(c0 + s + 1); }
                }
            }

            public void Column(Vector3 at, float r, float h, float uvScale)
            {
                for (int s = 0; s < 14; s++)
                {
                    float t0 = Mathf.PI * 2f * s / 14, t1 = Mathf.PI * 2f * (s + 1) / 14;
                    Vector3 o0 = new Vector3(Mathf.Sin(t0), 0, Mathf.Cos(t0)) * r, o1 = new Vector3(Mathf.Sin(t1), 0, Mathf.Cos(t1)) * r;
                    Quad(at + o0, at + o0 + Vector3.up * h, at + o1 + Vector3.up * h, at + o1,
                         new Vector2(t0 * r / uvScale, 0), new Vector2(t0 * r / uvScale, h / uvScale), new Vector2(t1 * r / uvScale, h / uvScale), new Vector2(t1 * r / uvScale, 0));
                }
                Box(at + Vector3.up * 0.1f, new Vector3(r * 2.6f, 0.2f, r * 2.6f), uvScale);   // base
                Box(at + Vector3.up * (h - 0.1f), new Vector3(r * 2.8f, 0.2f, r * 2.8f), uvScale);   // capital
            }

            public void Box(Vector3 c, Vector3 s, float uvScale)
            {
                var h = s * 0.5f;
                Vector3 P(float x, float y, float z) => c + Vector3.Scale(new Vector3(x, y, z), h);
                Vector2 Uv(float a, float b) => new Vector2(a, b) / uvScale;
                Quad(P(-1, 1, -1), P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), Uv(0, 0), Uv(0, s.z), Uv(s.x, s.z), Uv(s.x, 0));
                Quad(P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), P(1, -1, -1), Uv(0, 0), Uv(0, s.y), Uv(s.x, s.y), Uv(s.x, 0));
                Quad(P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), P(-1, -1, 1), Uv(0, 0), Uv(0, s.y), Uv(s.x, s.y), Uv(s.x, 0));
                Quad(P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), P(-1, -1, -1), Uv(0, 0), Uv(0, s.y), Uv(s.z, s.y), Uv(s.z, 0));
                Quad(P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1), Uv(0, 0), Uv(0, s.y), Uv(s.z, s.y), Uv(s.z, 0));
            }

            public Mesh Build(string name)
            {
                var m = new Mesh { name = name, indexFormat = V.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                m.SetVertices(V); m.SetUVs(0, U); m.SetColors(C); m.SetTriangles(I, 0); m.RecalculateBounds(); m.UploadMeshData(true);
                return m;
            }
        }

        GameObject Part(GameObject parent, string name, RoomMesh rm, Material mat)
        {
            var go = new GameObject(name); go.transform.SetParent(parent.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = rm.Build(name);
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            m_WorldTris += rm.I.Count / 3;
            return go;
        }

        /// <summary>An open marble terrace, a low wall and six columns behind the body, under the open sky.</summary>
        GameObject BuildTerrace(Material marble, Material plaster)
        {
            var root = new GameObject("Terrace"); root.transform.SetParent(m_WorldRoot.transform, false);
            var floor = new RoomMesh();
            floor.Disc(7f, 64, 0f, 0.9f);
            floor.Band(new Vector2(7f, 0f), new Vector2(7f, -0.35f), 0f, 360f, 64, 1.6f, true);    // the terrace edge
            Part(root, "Terrace floor", floor, marble);
            var walls = new RoomMesh();
            // A low wall round the back two thirds (the front, towards you, stays open to the sky).
            foreach (var (a0, a1) in new[] { (60f, 300f) })
            {
                walls.Band(new Vector2(6.7f, 0f), new Vector2(6.7f, 0.95f), a0, a1, 40, 1.2f, false);   // inner face
                walls.Band(new Vector2(7f, 0.95f), new Vector2(7f, 0f), a0, a1, 40, 1.2f, true);        // outer face
                walls.Band(new Vector2(6.7f, 0.95f), new Vector2(7f, 0.95f), a0, a1, 40, 1.2f, true);   // top
            }
            for (int k = 0; k < 6; k++)
            {
                float t = Mathf.Deg2Rad * (130f + k * 20f);
                walls.Column(new Vector3(Mathf.Sin(t) * 6.2f, 0f, Mathf.Cos(t) * 6.2f), 0.26f, 3.4f, 1.2f);
            }
            Part(root, "Terrace walls", walls, plaster);
            root.SetActive(false);
            return root;
        }

        /// <summary>A soft studio: a light floor and a wall that curves up from it behind the body.</summary>
        GameObject BuildStudio(Material marble, Material plaster)
        {
            var root = new GameObject("Studio"); root.transform.SetParent(m_WorldRoot.transform, false);
            // Round 10 (owner: "white walls ... too bright"): its own, dimmer plaster (the terrace keeps the bright one).
            plaster = new Material(plaster) { name = "World plaster (studio, dim)" }; plaster.SetColor("_Tint", new Color(0.66f, 0.65f, 0.63f));
            var floor = new RoomMesh(); floor.Disc(5.5f, 56, 0f, 1.4f);
            Part(root, "Studio floor", floor, plaster);   // one soft material: floor and wall read as one space
            var wall = new RoomMesh();
            // The cove: floor -> quarter circle -> wall, swept round the back and sides.
            const float R = 5.5f, cove = 0.9f; Vector2 prev = new Vector2(R - cove, 0f);
            for (int k = 1; k <= 8; k++)
            {
                float t = Mathf.PI * 0.5f * k / 8f;
                var p = new Vector2(R - cove + Mathf.Sin(t) * cove, cove - Mathf.Cos(t) * cove);
                wall.Band(prev, p, 75f, 285f, 48, 1.4f, false); prev = p;
            }
            wall.Band(prev, new Vector2(R, 4.2f), 75f, 285f, 48, 1.4f, false);
            Part(root, "Studio wall", wall, plaster);
            root.SetActive(false);
            return root;
        }
    }
}
