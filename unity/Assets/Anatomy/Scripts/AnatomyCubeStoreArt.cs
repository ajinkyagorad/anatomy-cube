using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Honest store art (round 11, items 42-43; owner: "the screenshots show much bigger regions than the app really
    /// renders ... only real captures showing the actual cube size and the areas that really exist ... follow Meta's
    /// exact dimensions and safe-zone rules ... keep source layers"). Editor only: -cubeStoreArt &lt;spec.json&gt; with
    /// -cubeStore &lt;out dir&gt; (cube_unity.sh store &lt;dir&gt; art).
    ///
    /// Every picture is the app as a user sees it: the body in its SKELETON view (glass bones, the default) with the lens
    /// at the size the app's own triangle budget settles it to - never asked larger, never a LENS ONLY close-up that hides
    /// the scale. Each frame is rendered at its exact store size; a cover frame is rendered on black and on white so
    /// store_art.py can matte it onto any backdrop (layers), and art-meta.json records where the lens landed in pixels,
    /// its real size and the budget, so the composer can check it against Meta's safe areas instead of trusting a guess.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        [Serializable] class ArtFrame { public string name; public int w, h; public float fx = 0.5f, fy = 0.5f, lensH, dist, fov = 30f; public int matte, menu, caption, room = -1, eye; public float yaw = float.NaN, pitch = float.NaN; }
        [Serializable] class ArtScene { public string name, cats, story; public float[] at; public float ask = 0.3f, yaw = -30f, pitch = 12f, frac = 0.4f; public int view, glass = 1, style, skin, zoom = 1, see = 2, skip; public ArtFrame[] frames; }
        [Serializable] class ArtSpec { public int room; public ArtScene[] scenes; }
        [Serializable] class ArtMeta { public string scene, frame, file, tissue; public int w, h, matte; public float lensCm, budgetUsed, lensX0, lensY0, lensX1, lensY1, focusX, focusY; }
        [Serializable] class ArtMetaList { public string build; public List<ArtMeta> frames = new List<ArtMeta>(); }

        static int CatsFrom(string list)
        {
            int m = 0;
            foreach (var t in (list ?? "").Split(','))
                if (Enum.TryParse(t.Trim(), true, out Cat c)) m |= 1 << (int)c;
            return m;
        }

        IEnumerator ArtRun(Camera cam, string outDir, string specPath)
        {
            var spec = JsonUtility.FromJson<ArtSpec>(File.ReadAllText(specPath));
            Directory.CreateDirectory(outDir);
            var meta = new ArtMetaList { build = Application.version };
            if (m_Menu != null) m_Menu.gameObject.SetActive(false);
            if (m_HandMenu != null) m_HandMenu.gameObject.SetActive(false);
            if (m_Watch != null) m_Watch.gameObject.SetActive(false);
            if (m_Label != null) m_Label.gameObject.SetActive(false);
            m_HandPreview = true; LogoFloor = false; ShowPlatform();
            yield return SetRoom(spec.room);
            RecenterBody(); StandOnFloor();
            foreach (var sc in spec.scenes)
            {
                SetView(sc.view); ApplyGlassBones(sc.glass != 0); SetSkin(sc.skin); SetShape(Shape.Box); SetSegment(0); SetStyle(sc.style);
                bool story = !string.IsNullOrEmpty(sc.story);
                Vector3 focus; float focusSize;
                if (story)
                {
                    StoryZoomMode = sc.zoom; StorySeeLevel = sc.see; StoryPointers = false;
                    yield return PlayAt(sc.story, sc.frac);
                    focus = StoryFocus();
                    var lb = m_Story.LiveBounds(out bool any); if (!any) lb = m_Story.ShownBounds();
                    focusSize = lb.size.magnitude * BodyScale;
                }
                else
                {
                    SetCats(CatsFrom(sc.cats));
                    LensAt(new Vector3(sc.at[0], sc.at[1], sc.at[2]), sc.ask);
                    yield return Settle("art " + sc.name, 240);
                    focus = m_Cube.position; focusSize = m_Size;
                }
                m_BenchSkip = (BenchSkip)sc.skip;   // diagnostics: leave a draw pass out
                foreach (var fr in sc.frames)
                {
                    if (fr.room >= 0 && fr.room != WorldMode) { yield return SetRoom(fr.room); for (int i = 0; i < 30; i++) yield return null; }
                    m_VideoMode = fr.caption == 0;   // no lens readout / captions unless the frame keeps the app's own
                    if (m_Label != null) m_Label.gameObject.SetActive(fr.caption != 0);
                    cam.fieldOfView = fr.fov; cam.aspect = fr.w / (float)fr.h;
                    float tan = Mathf.Tan(fr.fov * 0.5f * Mathf.Deg2Rad);
                    // A box seen three-quarter projects ~1.45x its edge.
                    float d = fr.lensH > 0f ? focusSize * (story ? 1f : 1.45f) / (fr.lensH * 2f * tan) : fr.dist;
                    Orbit(cam, focus, d, float.IsNaN(fr.yaw) ? sc.yaw : fr.yaw, float.IsNaN(fr.pitch) ? sc.pitch : fr.pitch);
                    float viewH = 2f * d * tan, viewW = viewH * cam.aspect;
                    // Shift the camera parallel to the picture so the focus lands at (fx, fy) (y down).
                    cam.transform.position += -cam.transform.right * ((fr.fx - 0.5f) * viewW) + cam.transform.up * ((fr.fy - 0.5f) * viewH);
                    if (fr.menu != 0 && m_HandMenu != null)
                    {
                        m_HandMenu.gameObject.SetActive(true); SetHandPage(HandLens);
                        // At its own size (never scaled for a picture), as far from the eye as it takes for its measured height to
                        // fill 70 % of the picture, its centre a quarter of the way across: the whole menu in frame.
                        var ct = cam.transform;
                        m_HandMenu.transform.localScale = Vector3.one;
                        m_HandMenu.transform.rotation = ct.rotation * Quaternion.Euler(0f, 14f, 0f);
                        for (int i = 0; i < 10; i++) yield return null;
                        Bounds mb = default; bool got = false;
                        foreach (var r in m_HandMenu.GetComponentsInChildren<Renderer>()) { if (!r.enabled) continue; if (!got) { mb = r.bounds; got = true; } else mb.Encapsulate(r.bounds); }
                        float menuH = got ? Vector3.Dot(mb.size, new Vector3(Mathf.Abs(ct.up.x), Mathf.Abs(ct.up.y), Mathf.Abs(ct.up.z))) : 0.3f;
                        float md = Mathf.Clamp(menuH / (0.70f * 2f * tan), 0.25f, 2f), mh = 2f * md * tan;
                        Vector3 mat = ct.position + ct.forward * md - ct.right * (mh * cam.aspect * 0.25f);
                        m_HandMenu.transform.position = mat + (m_HandMenu.transform.position - (got ? mb.center : m_HandMenu.transform.position));
                        m_HandMenu.transform.rotation = Quaternion.LookRotation(mat - ct.position, ct.up) * Quaternion.Euler(0f, 14f, 0f);
                    }
                    if (fr.eye != 0)
                    {
                        // From where the user stands (the rig's eye), looking between the body's region and the boxes.
                        var ce = Camera.main != null ? Camera.main.transform : cam.transform;
                        Vector3 look = StoryZoomed && m_Viewer != null ? Vector3.Lerp(focus, SubCubeShown ? SubCubeCentre : m_Viewer.position, 0.6f) : focus;
                        cam.transform.position = ce.position; cam.transform.LookAt(look);
                    }
                    for (int i = 0; i < 20; i++) yield return null;
                    m_NoticeUntil = 0f;
                    var rt = new RenderTexture(fr.w, fr.h, 24) { antiAliasing = 4 };
                    var tex = new Texture2D(fr.w, fr.h, TextureFormat.RGB24, false);
                    void Grab(Color? bg, string path)
                    {
                        if (bg.HasValue) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = bg.Value; }
                        else { cam.clearFlags = IsSkybox(WorldMode) ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor; cam.backgroundColor = StoreBack; }
                        cam.targetTexture = rt; cam.Render();
                        var prev = RenderTexture.active; RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, fr.w, fr.h), 0, 0); tex.Apply(false); RenderTexture.active = prev;
                        File.WriteAllBytes(path, tex.EncodeToPNG());
                    }
                    string stem = $"{sc.name}-{fr.name}";
                    var skyWas = RenderSettings.skybox;
                    if (fr.matte != 0)
                    {
                        RenderSettings.skybox = null;
                        Grab(Color.black, Path.Combine(outDir, stem + "-black.png"));
                        Grab(Color.white, Path.Combine(outDir, stem + "-white.png"));
                        RenderSettings.skybox = skyWas;
                    }
                    else Grab(null, Path.Combine(outDir, stem + ".png"));
                    // Where the lens (or the sequence's focus) landed, in picture pixels (y down) - while the camera still
                    // renders to the frame's texture (after that, screen points are in the editor window's size).
                    cam.targetTexture = rt;
                    var m = new ArtMeta { scene = sc.name, frame = fr.name, file = stem, w = fr.w, h = fr.h, matte = fr.matte, tissue = story ? "sequence " + sc.story : sc.cats,
                                          lensCm = story ? 0f : m_Size * 100f, budgetUsed = BudgetUsed };
                    float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                    Vector3 half = story ? Vector3.zero : LensHalf;
                    if (story)
                    {
                        var lb = m_Story.LiveBounds(out bool any); if (!any) lb = m_Story.ShownBounds();
                        for (int i = 0; i < 8; i++)
                        {
                            var p = BodyT.TransformPoint(lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) * 2 - 1, ((i >> 1) & 1) * 2 - 1, ((i >> 2) & 1) * 2 - 1)));
                            var s = cam.WorldToScreenPoint(p); x0 = Mathf.Min(x0, s.x); x1 = Mathf.Max(x1, s.x); y0 = Mathf.Min(y0, fr.h - s.y); y1 = Mathf.Max(y1, fr.h - s.y);
                        }
                    }
                    else
                        for (int i = 0; i < 8; i++)
                        {
                            var p = m_Cube.TransformPoint(Vector3.Scale(new Vector3((i & 1) * 2 - 1, ((i >> 1) & 1) * 2 - 1, ((i >> 2) & 1) * 2 - 1), half));
                            var s = cam.WorldToScreenPoint(p); x0 = Mathf.Min(x0, s.x); x1 = Mathf.Max(x1, s.x); y0 = Mathf.Min(y0, fr.h - s.y); y1 = Mathf.Max(y1, fr.h - s.y);
                        }
                    var fs = cam.WorldToScreenPoint(focus);
                    m.lensX0 = x0; m.lensY0 = y0; m.lensX1 = x1; m.lensY1 = y1; m.focusX = fs.x; m.focusY = fr.h - fs.y;
                    meta.frames.Add(m);
                    cam.targetTexture = null; rt.Release(); Destroy(rt); Destroy(tex);
                    if (fr.menu != 0 && m_HandMenu != null) m_HandMenu.gameObject.SetActive(false);
                    Debug.Log($"[CubeStore] art {stem} {fr.w}x{fr.h}: lens {m.lensCm:F1} cm at ({x0:F0},{y0:F0})-({x1:F0},{y1:F0}), budget used {m.budgetUsed:P0}" +
                              (story ? $"; sequence {m_StoryTris / 1000}k drawn, {StoryDropped / 1000}k left out in the body; boxes {(m_BoxNeed - m_BoxSkipped) / 1000}k of {m_BoxNeed / 1000}k (full detail {BoxFullTris / 1000}k); zoomed {StoryZoomed} x{StoryZoomFactor:F1} sub {SubCubeShown}; budget {m_Governor.Budget / 1000}k, context {m_ContextTris / 1000}k (skin {(m_SkinShed ? "shed" : Skin.ToString())})" : ""));
                }
                m_BenchSkip = BenchSkip.None;
                if (story) StopStory();
            }
            File.WriteAllText(Path.Combine(outDir, "art-meta.json"), JsonUtility.ToJson(meta, true));
            m_VideoMode = false; SetView(0);
            Debug.Log("[CubeStore] ART DONE");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#endif
        }
    }
}
