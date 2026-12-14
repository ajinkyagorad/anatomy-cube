using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// Round 3 extras: the style preview swatches, the ABOUT / CREDITS / TERMS page with a
    /// first-launch notice, and the AI switch (OFF by default) with its question outbox.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        // ---- style preview swatches -----------------------------------------------------------

        Mesh m_SwatchMesh;
        Material[] m_StyleSwatch, m_SegmentSwatch;

        /// <summary>
        /// One shared low-poly swatch mesh (an outer shell with a wedge cut away, a middle sphere and
        /// a core, as three "structures"), in the chunk vertex format, drawn with each style's REAL
        /// material in swatch mode. 16 materials, one mesh, no cameras, nothing per frame.
        /// </summary>
        void BuildSwatchAssets()
        {
            if (m_SwatchMesh != null) return;
            var bytes = new List<byte>(); var idx = new List<ushort>();
            void Sphere(float r, int id, bool cut)
            {
                const int seg = 14, rings = 9;
                int baseV = bytes.Count / Stride;
                for (int i = 0; i <= rings; i++)
                    for (int j = 0; j <= seg; j++)
                    {
                        float a = Mathf.PI * i / rings - Mathf.PI / 2, b = 2 * Mathf.PI * j / seg;
                        var n = new Vector3(Mathf.Cos(a) * Mathf.Cos(b), Mathf.Sin(a), Mathf.Cos(a) * Mathf.Sin(b));
                        var p = n * r + Vector3.one * 0.5f;
                        foreach (float c in new[] { p.x, p.y, p.z }) { ushort u = (ushort)Mathf.Clamp(Mathf.RoundToInt(c * 65535f), 0, 65535); bytes.Add((byte)u); bytes.Add((byte)(u >> 8)); }
                        bytes.Add((byte)id); bytes.Add((byte)(id >> 8));
                        foreach (float c in new[] { n.x, n.y, n.z }) bytes.Add((byte)(sbyte)Mathf.Clamp(Mathf.RoundToInt(c * 127f), -127, 127));
                        bytes.Add(0);
                    }
                for (int i = 0; i < rings; i++)
                    for (int j = 0; j < seg; j++)
                    {
                        // The wedge facing the viewer (-z) and to the right is cut from the shell.
                        float b = 2 * Mathf.PI * (j + 0.5f) / seg;
                        if (cut && Mathf.Sin(b) < -0.2f && Mathf.Cos(b) > -0.2f && i > 1 && i < rings - 1) continue;
                        int a0 = baseV + i * (seg + 1) + j, a1 = a0 + 1, b0 = a0 + seg + 1, b1 = b0 + 1;
                        idx.Add((ushort)a0); idx.Add((ushort)b0); idx.Add((ushort)a1);
                        idx.Add((ushort)a1); idx.Add((ushort)b0); idx.Add((ushort)b1);
                    }
            }
            Sphere(0.48f, 11, true); Sphere(0.3f, 22, false); Sphere(0.14f, 33, false);
            var m = new Mesh { name = "Style swatch", indexFormat = IndexFormat.UInt16 };
            int verts = bytes.Count / Stride;
            m.SetVertexBufferParams(verts, Layout);
            m.SetVertexBufferData(bytes.ToArray(), 0, 0, bytes.Count, 0, MeshUpdateFlags.DontRecalculateBounds);
            m.SetIndexBufferParams(idx.Count, IndexFormat.UInt16);
            m.SetIndexBufferData(idx, 0, 0, idx.Count, MeshUpdateFlags.DontRecalculateBounds);
            m.subMeshCount = 1; m.SetSubMesh(0, new SubMeshDescriptor(0, idx.Count), MeshUpdateFlags.DontRecalculateBounds);
            m.bounds = new Bounds(Vector3.one * 0.5f, Vector3.one);
            m.UploadMeshData(true);
            m_SwatchMesh = m;
            var shader = Shader.Find("Anatomy/CubeSection");
            Material Make(string name, int style, int seg)
            {
                // Non-fast variant (SLICES needs its discard); swatch mode skips the lens clip.
                var mat = SystemMaterial(shader, 3, name, fast: false, cull: CullMode.Off);
                mat.SetFloat("_Swatch", 1f); mat.SetFloat("_SwatchStyle", style); mat.SetFloat("_SwatchSegment", seg);
                SetBlend(mat, SeeThrough[style]);
                if (SeeThrough[style]) mat.renderQueue = (int)RenderQueue.Transparent + 5;
                return mat;
            }
            m_StyleSwatch = new Material[StyleNames.Length];
            for (int k = 0; k < StyleNames.Length; k++) m_StyleSwatch[k] = Make("Swatch " + StyleNames[k], k, 0);
            m_SegmentSwatch = new Material[SegmentNames.Length];
            for (int k = 0; k < SegmentNames.Length; k++) m_SegmentSwatch[k] = Make("Swatch colour " + SegmentNames[k], 0, k);
        }

        // ---- about, credits, terms --------------------------------------------------------------

        static readonly string[] AboutTitles = { "ABOUT", "MODELS", "TERMS + PRIVACY", "CREDITS" };
        int m_AboutPage;
        TextMeshPro m_AboutText;

        public static string AboutText(int page)
        {
            if (BodyPartsOnly && page == 0)
                return "<b>Anatomy Cube • BodyParts3D</b>  " + Application.version +
                    "\nExplore 2,234 structures from an adult male reference atlas with the lens and tissue filters. " +
                    "This viewer does not include narrated lessons.\n\nFor education only. Not a medical device or medical advice.";
            if (BodyPartsOnly && page == 1)
                return "BodyParts3D, © The Database Center for Life Science licensed under CC Attribution 4.0 International.\n" +
                    "https://creativecommons.org/licenses/by/4.0/\nhttps://dbarchive.biosciencedbc.jp/en/bodyparts3d/lic.html\n" +
                    "Adapted coordinates, normals, mesh compression, spatial chunks, tissue groups, colours and simplified skeletal overview.\n" +
                    "Room skies from Poly Haven, Greg Zaal and Jarod Guest (CC0), and original artwork.";

            switch (page)
            {
                case 0: return
                    "<b>Anatomy Cube</b>  " + Application.version + "\n" +
                    "Explore → Body → BP3D switches from Z-Anatomy to the independent BodyParts3D atlas. Nine guided lessons support both bodies. Each lesson names its atlas. See Models for attribution.\n\n" +
                    "An anatomy viewer for learning: a body you move around, a lens that shows the real anatomy inside it, and narrated sequences of what happens.\n\n" +
                    "<b>EDUCATIONAL USE ONLY.</b> Not a medical device. Not for diagnosis, treatment or any medical decision, and not medical advice.\n\n" +
                    "The built-in sequences were checked against standard textbooks (Docs/phenomena-review) but simplify, and may still contain errors.\n\n" +
                    (AnatomyCubeSection.ShipAi ? "<b>AI sequences</b> (optional, OFF by default) are generated by an AI and are NOT guaranteed to be accurate: the app only plays what the AI wrote.\n\n" : "") +
                    "The model is an adult <b>male</b> reference body (a female model is not included yet).";
                case 1: return
                    // Keep the retained model credit separate from the independent comparison atlas.
                    "<b>BP3D exploration and selected lessons</b>: BodyParts3D, © The Database Center for Life Science licensed under CC Attribution 4.0 International (creativecommons.org/licenses/by/4.0). " +
                    "Adapted for Anatomy Cube: coordinates, mesh compression, colours, tissue groups, skeletal overview, lesson skin and grouped liver segments. dbarchive.biosciencedbc.jp/en/bodyparts3d/lic.html\n" +
                    "Anatomy models: Z-Anatomy (Gauthier Kervyn and contributors), CC BY-SA 4.0, https://www.z-anatomy.com. BodyParts3D, The Database Center for Life Science, CC BY 4.0.\n" +
                    "<b>Primary atlas</b> • Z-Anatomy export of 7 Aug 2026 (ee50ea9f). Its BodyParts3D source credits Kousaku Okubo and The Database Center for Life Science under CC BY-SA 2.1 Japan (creativecommons.org/licenses/by-sa/2.1/jp/). The CC BY 4.0 BodyParts3D credit above applies to the independent DBCLS model. " +
                    "Cranial Nerves and Foramina - University of Dundee, CAHID - CC BY 4.0. " +
                    "Cerebral cortex surfaces: Brain for Blender - Anderson M. Winkler (brainder.org) - CC BY-SA 3.0 (creativecommons.org/licenses/by-sa/3.0/), credited upstream as \"Brainder, University of Washington\". " +
                    "Kidneys, renal pelves, calyces and ureters: HuBMAP Human Reference Atlas 3D reference organs (Visible Human male, v1.2) - Kristen Browne, NIAID 3D Printing and Biovisualization, and the HuBMAP Consortium - CC BY 4.0 (creativecommons.org/licenses/by/4.0); reduced and fitted to this body.\n" +
                    "<b>Not included</b> (non-commercial or unclear source): the inner and middle ear (cochlea, vestibule, ossicles, eardrum, cochlear and vestibular nerves), Z-Anatomy's own kidneys, renal pelves, intrarenal and segmental renal vessels and ureters (replaced by the HuBMAP organs above), and the white matter of the telencephalon. Sequences that name them say so.\n" +
                    "<b>Changes made</b>: 42 curves converted to meshes, structures re-exported in chunks, positions quantised to 16 bits, smooth normals recomputed; a reduced skeleton, a reduced whole-body view and a rebuilt closed skin made from the atlas; recoloured; shaders, highlight styles and animations added. " +
                    "Adapted anatomy data under CC BY-SA 4.0 (creativecommons.org/licenses/by-sa/4.0). Changed meshes and rebuild scripts at https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data";
                case 3: return
                    "<b>Voice</b>: Kokoro-82M (hexgrad), Apache-2.0, voice bm_george, rendered offline.\n" +
                    // CELLULAR begin (0.3.0): the sources of the Krebs-cycle zoom
                    "<b>In-body details</b> • wwPDB / RCSB PDB (CC0). Human insulin 3I40, aquaporin-2 4NEF, GLUT4 7WSM and serotonin transporter 5I6X are simplified backbone traces. Glucan fragment from 1P2B. BGC, SRO and HSM use Chemical Component Dictionary conformers. Motion, tissue sections and relative scale are illustrative.\n" +
                    "<b>Cellular (Krebs cycle zoom)</b>: protein structures from the RCSB Protein Data Bank (wwPDB), CC0 1.0 - 8ZVU, 7ACN (pig), 6L59, 7WGR, 6WCV, 8GS8, 5UPP, 2DFD, 5XTD, 5XTE, 5Z62, 8H9S (human unless noted) with their primary citations on each protein's card; " +
                    "small molecules from the wwPDB Chemical Component Dictionary, CC0 1.0; step chemistry from Reactome R-HSA-71403 (data CC0; diagrams CC BY 4.0) and WikiPathways WP78 (CC0); " +
                    "body, thigh muscles and vastus lateralis from Z-Anatomy / BodyParts3D (as above). " +
                    "Micrographs, Wikimedia Commons: whole skeletal muscle cross-section - Berkshire Community College Bioscience Image Library, CC0; " +
                    "skeletal muscle, longitudinal section - Commons user Reytan (uploader; no author given on the file page), CC BY-SA 3.0; " +
                    "human skeletal muscle, mitochondria (mammalian lung) and a red blood cell in a capillary (pancreas), TEM - Louisa Howard, public domain. " +
                    "Narration: Kokoro-82M, Apache-2.0, voice bm_george. Every level's ASSETS panel says what is observed, reconstructed, simulated or a placeholder.\n" +
                    // CELLULAR end
                    "<b>VR rooms</b>: skies Rogland Clear Night (Greg Zaal) and Qwantani Dusk 2 (Greg Zaal, Jarod Guest), CC0, Poly Haven; the gallery is original.\n" +
                    "<b>Software</b>: Unity; Meta XR Core and Platform SDKs under the Oculus SDK License; glTFast (Apache-2.0); OpenXR; TextMeshPro with LiberationSans (SIL OFL).";
                default: return
                    "<b>Terms</b>: provided as is, for learning, without warranty. You are responsible for how you use it. Do not use it for medical decisions.\n\n" +
                    "<b>Privacy</b>: the app collects nothing and sends nothing. There are no accounts, ads, analytics or tracking. Passthrough and room data never leave the headset.\n\n" +
                    (AnatomyCubeSection.ShipAi ? "<b>AI ANSWERS</b> is OFF by default. If you connect your own Claude API key and ask, the headset sends your question, about 150 structure names and what the lens is on, directly to Anthropic's API; the answer comes back as a sequence this app plays. The key is stored only in this app on this headset. Nothing else is sent: no images, passthrough or room data. Anthropic's own terms and privacy policy apply to those requests.\n\n" : "") +
                    "Questions: see the store listing.";
            }
        }

        void BuildAbout(float top)
        {
            float y = top;
            int count = BodyPartsOnly ? 3 : AboutTitles.Length;
            float spacing = 0.315f / count;
            for (int k = 0; k < count; k++)
            {
                int p = k;
                T(m_Menu.Add(k == 2 && !BodyPartsOnly ? "TERMS" : AboutTitles[k], (k - (count - 1) * 0.5f) * spacing, y, spacing - 0.003f, () => m_AboutPage = p, () => m_AboutPage == p, null, 0.03f, AnatomyCubeMenu.Kind.Choice, k == 0 ? "info" : null),
                  k == 0 ? "What this app is, and what it is not (not a medical device)." : k == 1 ? "Anatomy sources, licences and changes." : k == 3 ? "Cellular models, voice, imagery and software licences." : "Terms of use and privacy: what is and is not collected.");
            }
            y -= 0.022f;
            m_AboutText = m_Menu.LiveLine(() => (m_AboutPage == 0 || m_AboutPage == 1 || m_AboutPage == 3
                ? "<b>Current model   " + ActiveAtlas + "</b>\n" : "") +
                (m_AboutPage == 0 && m_BenchResult != null ? m_BenchResult + "\n" : "") + AboutText(m_AboutPage), y - 0.172f, 0.0072f, 0.32f, new Color(.9f, .95f, 1f));
            m_AboutText.alignment = TextAlignmentOptions.TopLeft; m_AboutText.textWrappingMode = TextWrappingModes.Normal;
            m_AboutText.enableAutoSizing = true; m_AboutText.fontSizeMin = 4f; m_AboutText.fontSizeMax = 7.2f;
            // A margin inside the glass (round 10 review: the lines ran to its edges).
            m_AboutText.rectTransform.sizeDelta = new Vector2((PanelW - 0.05f) * 100f, m_AboutText.rectTransform.sizeDelta.y);
            T(m_Menu.Add("MEASURE", -0.11f, -PanelH / 2 + 0.03f, 0.1f, StartMeasure, () => Measuring, null, 0.032f, AnatomyCubeMenu.Kind.Action),
              "MEASURE: freezes what is showing (best during a sequence, at the step that slows down) and measures what each part costs the frame - the panel, the text, the 3D, the glass layers. About 15 seconds; the result appears here.");
            if (!BodyPartsOnly) T(m_Menu.Add("TOUR", 0f, -PanelH / 2 + 0.03f, 0.1f, () => { m_Menu.SetPage(MainPage); StartTour(); }, null, null, 0.032f, AnatomyCubeMenu.Kind.Action, "hand"),
              "TOUR: a short narrated tour, with a guiding hand that shows what is where.");
            // 0.2.63: back to the main panel, on its ? HELP + SETTINGS tab (the hand menu's own page, carried by the main panel).
            T(m_Menu.Add("BACK", 0.11f, -PanelH / 2 + 0.03f, 0.1f, () => { m_Menu.SetPage(MainPage); SetHandPage(HandHelp); }), "Back to the main panel's ? HELP + SETTINGS tab.");
            m_Menu.BakeIcons(AboutPage);
        }

        const string NoticeKey = "anatomycube.notice.v1";

        /// <summary>A short notice on first launch: educational only, AI off by default, male model. Shown again from the i button.</summary>
        bool NoticeSeen() { try { return PlayerPrefs.GetInt(NoticeKey, 0) == 1; } catch (Exception) { return false; } }

        void ShowFirstLaunchNotice()
        {
            bool seen = false;
            try { seen = PlayerPrefs.GetInt(NoticeKey, 0) == 1; } catch (Exception) { }
            if (seen || HasArg("-cubeSelfTest") || m_Menu == null) return;
            m_Menu.SetPage(AboutPage); m_AboutPage = 0;
            Notify("Educational use only - not medical advice. Press BACK to start.", false);
            try { PlayerPrefs.SetInt(NoticeKey, 1); PlayerPrefs.Save(); } catch (Exception) { }
        }
    }

    /// <summary>
    /// On-device speech for AI sequences that arrive without voice clips: Android's own
    /// TextToSpeech, at the player's speed. Captions-only where it is not available (the editor).
    /// Unverified on a Quest: the Quest system image may ship no TTS engine, in which case the
    /// caption carries the sentence.
    /// </summary>
    public static class AnatomyCubeTts
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        static AndroidJavaObject s_Tts;
        static bool s_Ready;
        sealed class InitListener : AndroidJavaProxy
        {
            public InitListener() : base("android.speech.tts.TextToSpeech$OnInitListener") { }
            public void onInit(int status) { s_Ready = status == 0; }
        }
        static void Ensure()
        {
            if (s_Tts != null) return;
            try
            {
                var act = new AndroidJavaClass("com.unity3d.player.UnityPlayer").GetStatic<AndroidJavaObject>("currentActivity");
                s_Tts = new AndroidJavaObject("android.speech.tts.TextToSpeech", act, new InitListener());
            }
            catch (Exception e) { Debug.LogWarning("[CubeTts] " + e.Message); }
        }
        public static void Speak(string text, float rate)
        {
            Ensure();
            if (s_Tts == null || !s_Ready || string.IsNullOrEmpty(text)) return;
            try { s_Tts.Call<int>("setSpeechRate", rate); s_Tts.Call<int>("speak", text, 0, null, "cube"); } catch (Exception e) { Debug.LogWarning("[CubeTts] " + e.Message); }
        }
        public static void Stop() { if (s_Tts != null && s_Ready) try { s_Tts.Call<int>("stop"); } catch (Exception) { } }
        public static bool Speaking { get { if (s_Tts == null || !s_Ready) return false; try { return s_Tts.Call<bool>("isSpeaking"); } catch (Exception) { return false; } } }
#else
        public static void Speak(string text, float rate) { }
        public static void Stop() { }
        public static bool Speaking => false;
#endif
    }
}
