using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// The opening (round 11, owner: "a 3D startup splash branded Anatomy Cube ... no Unity splash ... the cube assembling into
    /// the body, short 2-3 s, smooth, 72 FPS, loads instantly, works in passthrough and VR ... modern"). Unity's own splash
    /// is off (ServerBuild). This plays while the body loads, so it costs no waiting: the cube's twelve edges draw themselves in
    /// white light one after another while it turns, the wordmark fades in under it, then the cube shrinks and flies to where
    /// the lens sits on the body as the body appears. Twelve lines and one label: nothing that can cost a frame.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public const float IntroSeconds = 2.6f;
        bool m_IntroHold;               // while true the body, lens and big panel are not drawn yet
        bool m_FirstLaunchAtStart;

        static readonly Vector3[] s_IntroCorners =
        {
            new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, -1, 1), new Vector3(-1, -1, 1),
            new Vector3(-1, 1, -1), new Vector3(1, 1, -1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1),
        };
        // Bottom ring, the four uprights, the top ring: the order the edges draw in.
        static readonly int[,] s_IntroEdges = { { 0, 1 }, { 1, 2 }, { 2, 3 }, { 3, 0 }, { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 }, { 4, 5 }, { 5, 6 }, { 6, 7 }, { 7, 4 } };

        IEnumerator PlayIntro()
        {
            if (HasArg("-cubeSelfTest") || HasArg("-cubeStore") || HasArg("-cubeNoIntro")) yield break;
            string shotDir = Arg("-cubeIntroShot");   // review: frames of the opening from the eye (cube_unity.sh intro <dir>)
            RenderTexture rt = null; Texture2D tex = null; Camera shotCam = null; int frame = 0;
            m_IntroHold = true;
            Camera cam = null;
            for (int i = 0; i < 120 && (cam = Camera.main) == null; i++) yield return null;
            Vector3 eye = cam != null ? cam.transform.position : new Vector3(0f, 1.6f, 0f);
            Vector3 fwd = cam != null ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up) : Vector3.forward;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward; fwd.Normalize();
            var root = new GameObject("Cube intro").transform;
            root.position = eye + fwd * 1.25f - Vector3.up * 0.06f;
            root.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            var cube = new GameObject("Intro cube").transform; cube.SetParent(root, false);
            var mat = new Material(Shader.Find("Sprites/Default")) { name = "Intro edges" };
            var edges = new LineRenderer[12];
            for (int e = 0; e < 12; e++)
            {
                var lr = new GameObject("Intro edge " + e).AddComponent<LineRenderer>();
                lr.transform.SetParent(cube, false);
                lr.useWorldSpace = false; lr.positionCount = 2; lr.widthMultiplier = 0.0035f; lr.numCapVertices = 3;
                lr.sharedMaterial = mat; lr.shadowCastingMode = ShadowCastingMode.Off; lr.receiveShadows = false;
                lr.startColor = lr.endColor = new Color(1f, 1f, 1f, 0f);
                edges[e] = lr;
            }
            // A soft halo: the same edges again, wider and faint.
            var halo = new LineRenderer[12];
            for (int e = 0; e < 12; e++)
            {
                var lr = Instantiate(edges[e], cube); lr.name = "Intro halo " + e; lr.widthMultiplier = 0.014f;
                halo[e] = lr;
            }
            var word = HoloFactory.Label(root, "ANATOMY CUBE", new Vector3(0f, -0.235f, 0f), 0.05f, new Color(1f, 1f, 1f, 0f), TextAlignmentOptions.Center);
            word.characterSpacing = 18f; word.fontStyle = FontStyles.Bold;
            // Round 16: EARLY ACCESS in small type under the wordmark (owner: "label the app in a developmental mode").
            var early = HoloFactory.Label(root, "EARLY ACCESS", new Vector3(0f, -0.285f, 0f), 0.014f, new Color(1f, 1f, 1f, 0f), TextAlignmentOptions.Center);
            early.characterSpacing = 30f;
            const float half = 0.16f;
            float t = 0f;
            Vector3 lensTarget = Vector3.zero; bool haveTarget = false;
            while (t < IntroSeconds)
            {
                t += Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);
                // 1. The edges draw in, staggered (0 - 1.0 s); the cube turns slowly the whole time.
                for (int e = 0; e < 12; e++)
                {
                    float u = Mathf.Clamp01((t - e * 0.06f) / 0.34f); u = u * u * (3f - 2f * u);
                    Vector3 a = s_IntroCorners[s_IntroEdges[e, 0]] * half, b = s_IntroCorners[s_IntroEdges[e, 1]] * half;
                    edges[e].SetPosition(0, a); edges[e].SetPosition(1, Vector3.Lerp(a, b, u));
                    halo[e].SetPosition(0, a); halo[e].SetPosition(1, Vector3.Lerp(a, b, u));
                    float fade = 1f - Mathf.Clamp01((t - 2.1f) / 0.5f);
                    edges[e].startColor = edges[e].endColor = new Color(1f, 1f, 1f, 0.95f * fade * Mathf.Clamp01(u * 3f));
                    halo[e].startColor = halo[e].endColor = new Color(0.6f, 0.85f, 1f, 0.16f * fade * Mathf.Clamp01(u * 3f));
                }
                cube.localRotation = Quaternion.Euler(18f, 30f + t * 38f, 0f);
                if (!string.IsNullOrEmpty(shotDir) && cam != null)
                {
                    if (rt == null)
                    {
                        System.IO.Directory.CreateDirectory(shotDir);
                        rt = new RenderTexture(1280, 720, 24) { antiAliasing = 4 }; tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                        shotCam = new GameObject("Intro shot camera").AddComponent<Camera>(); shotCam.enabled = false;
                        shotCam.clearFlags = CameraClearFlags.SolidColor; shotCam.backgroundColor = new Color(0.07f, 0.08f, 0.1f); shotCam.fieldOfView = 70f; shotCam.nearClipPlane = 0.02f;
                    }
                    shotCam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(Vector3.Lerp(root.position, haveTarget ? lensTarget : root.position, 0.45f) - eye, Vector3.up));
                    shotCam.targetTexture = rt; shotCam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply(false); RenderTexture.active = prev;
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(shotDir, $"{frame++:D4}.jpg"), tex.EncodeToJPG(90));
                }
                // 2. The wordmark (0.9 - 1.5 s in, out from 1.9 s).
                float wa = Mathf.Clamp01((t - 0.9f) / 0.6f) * (1f - Mathf.Clamp01((t - 1.9f) / 0.45f));
                word.color = new Color(1f, 1f, 1f, wa); word.characterSpacing = Mathf.Lerp(26f, 14f, Mathf.Clamp01((t - 0.9f) / 1.0f));
                early.color = new Color(1f, 1f, 1f, wa * 0.6f);
                // 3. From 1.8 s: the cube shrinks and flies to the lens on the body; the body appears at 1.9 s.
                if (t > 1.8f)
                {
                    if (!haveTarget && Ready && m_Cube != null) { lensTarget = m_Cube.position; haveTarget = true; }
                    float f = Mathf.Clamp01((t - 1.8f) / 0.8f); f = f * f * (3f - 2f * f);
                    if (haveTarget) cube.position = Vector3.Lerp(root.position, lensTarget, f);
                    cube.localScale = Vector3.one * Mathf.Lerp(1f, m_Size / (half * 2f), f);
                    if (t > 1.9f) m_IntroHold = false;
                }
                yield return null;
            }
            m_IntroHold = false;
            Destroy(mat); Destroy(root.gameObject);
            if (!string.IsNullOrEmpty(shotDir))
            {
                Debug.Log($"[CubeIntro] {frame} frames to {shotDir}");
#if UNITY_EDITOR
                for (int i = 0; i < 30; i++) yield return null;
                UnityEditor.EditorApplication.Exit(0);
#endif
            }
            if (m_FirstLaunchAtStart && m_Menu != null) m_Menu.gameObject.SetActive(true);   // the first-launch notice is on the big panel
        }
    }
}
