using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

namespace Anatomy
{
    public partial class AnatomyCubeSection
    {
        // Generated only in an isolated BodyParts3D project. Its IDs are unrelated
        // to those of the default atlas, even where the English names agree.
        public static bool BodyPartsOnly { get; private set; }
        byte[] m_PrimaryTissues;

        void ConfigurePrimaryAtlas(TextAsset table)
        {
            BodyPartsOnly = table != null;
            if (!BodyPartsOnly) return;
            var rows = table.text.TrimEnd().Split('\n');
            if (rows.Length != 2234) throw new FormatException("Incomplete BodyParts3D table");
            m_PrimaryTissues = new byte[rows.Length + 1];
            for (int id = 1; id <= rows.Length; id++)
            {
                var fields = rows[id - 1].Split('\t');
                if (fields.Length != 4 || fields[0] != id.ToString() ||
                    !byte.TryParse(fields[1], out byte kind) || kind >= CatCount)
                    throw new FormatException("Bad BodyParts3D row " + id);
                m_PrimaryTissues[id] = kind;
            }
        }

        const int PartsView = 4;
        SystemData m_PartsShell, m_PartsLens;
        string[] m_PartsNames;
        Color32[] m_PartsColours;
        Texture2D m_PartsTex;
        MaterialPropertyBlock m_PartsProps;
        bool m_PartsLoading, m_PartsWanted;
        bool PartsActive => View == PartsView && !m_StoryActive && !MotionActive && !MechActive && !CellularActive;
        const string PartsTip = "BodyParts3D (CC BY 4.0). Skeleton outside, detailed tissues in the lens. Choose another view for the original atlas.";

        void ToggleParts()
        {
            if (View == PartsView || m_PartsWanted) { SetView(0); return; }
            EnterCube();
            SetView(PartsView);
        }

        // Index these packed vertex IDs once off the render thread. A mixed chunk still
        // uses the exact per-vertex shader filter, like the standard atlas.
        static void IndexPartsTissues(SystemData sd, Color32[] lookup)
        {
            foreach (ref var chunk in sd.Chunks.AsSpan())
            {
                int mask = 0;
                for (int v = 0, offset = (int)chunk.VertOff + 6; v < chunk.Verts; v++, offset += Stride)
                {
                    int id = sd.Bytes[offset] | (sd.Bytes[offset + 1] << 8);
                    mask |= 1 << lookup[id].a;
                }
                chunk.Categories = mask;
            }
        }

        IEnumerator LoadParts()
        {
            m_PartsLoading = true;
            try
            {
                Notify("Opening BodyParts3D...", false);
                using (var req = UnityWebRequest.Get(Uri("bodyparts/parts.tsv")))
                {
                    yield return req.SendWebRequest();
                    if (req.result != UnityWebRequest.Result.Success) yield break;
                    var lines = req.downloadHandler.text.TrimEnd().Split('\n');
                    if (lines.Length != 2234) yield break;
                    Array.Clear(m_PartsCounts, 0, m_PartsCounts.Length);
                    m_PartsNames = new string[lines.Length + 1];
                    m_PartsColours = new Color32[lines.Length + 1];
                    for (int i = 1; i <= lines.Length; i++)
                    {
                        var row = lines[i-1].Split('\t');
                        if (row.Length != 4 || row[0] != i.ToString() || !byte.TryParse(row[1], out byte cat) || cat >= CatCount) yield break;
                        m_PartsCounts[cat]++;
                        m_PartsNames[i] = row[3].Trim();
                        Color c = AnatomicalColour(m_PartsNames[i], (Cat)cat);
                        Color32 px = QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear : c;
                        px.a = cat;
                        m_PartsColours[i] = px;
                        if ((i & 127) == 0) yield return null;
                    }
                }
                if (!m_PartsWanted) yield break;
                yield return Load("bodyparts/overview", "BodyParts3D", x => m_PartsShell = x, true);
                if (m_PartsShell == null || !m_PartsWanted) yield break;
                yield return Load("bodyparts/detail", "BodyParts3D detail", x => m_PartsLens = x, true);
                if (m_PartsLens == null || !m_PartsWanted || m_StoryActive || MotionActive || MechActive || CellularActive) yield break;
                var detail = m_PartsLens;
                var lookup = m_PartsColours;
                var index = System.Threading.Tasks.Task.Run(() => IndexPartsTissues(detail, lookup));
                while (!index.IsCompleted) yield return null;
                if (index.IsFaulted) { Debug.LogException(index.Exception); yield break; }
                if (!m_PartsWanted || m_StoryActive || MotionActive || MechActive || CellularActive) yield break;
                m_PartsTex = new Texture2D(m_PartsNames.Length, 1, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point };
                m_PartsTex.SetPixels32(m_PartsColours);
                m_PartsTex.Apply(false, true);
                // _AnatTex and the selection uniforms are shader globals, not Material properties.
                // Override only these draws so the two atlases never share a structure-ID lookup.
                m_PartsProps = new MaterialPropertyBlock();
                m_PartsProps.SetTexture("_AnatTex", m_PartsTex);
                m_PartsProps.SetFloat("_AnatReady", 1f);
                m_PartsProps.SetFloat("_SideMode", 0f);
                m_PartsProps.SetFloat("_SpotId", 0f);
                var shader = Shader.Find("Anatomy/CubeSection");
                foreach (var sd in new[] { m_PartsShell, m_PartsLens })
                {
                    sd.Mat = SystemMaterial(shader, 0, "BP3D", false, CullMode.Off);
                    sd.Fast = SystemMaterial(shader, 0, "BP3D fast", true, CullMode.Back);
                    foreach (var mat in new[] { sd.Mat, sd.Fast })
                    {
                        mat.SetFloat("_Context", sd == m_PartsShell ? 1f : 0f);
                        SetBlend(mat, SeeThrough[EffectiveStyle]);
                    }
                }
                SetSpot(0);
                View = PartsView;
                m_CentreName = "";
                m_CapValid = false;
                Notify("BodyParts3D • CC BY 4.0 • use Tissues inside the lens", false);
            }
            finally
            {
                m_PartsLoading = false;
                if (View != PartsView)
                {
                    ReleaseParts();
                    if (m_PartsWanted) Notify("BodyParts3D unavailable. Original atlas retained.", true);
                }
                m_PartsWanted = false;
            }
        }

        void ReleaseParts()
        {
            foreach (var sd in new[] { m_PartsShell, m_PartsLens })
            {
                if (sd == null) continue;
                m_LoadedBytes -= sd.Bytes.Length;
                foreach (var c in sd.Chunks)
                    if (c.Mesh != null) { Destroy(c.Mesh); if (sd == m_PartsLens) m_Meshes--; }
                Destroy(sd.Mat); Destroy(sd.Fast);
            }
            Destroy(m_PartsTex);
            m_PartsTex = null;
            m_PartsProps = null;
            m_PartsLens = m_PartsShell = null;
            m_PartsNames = null;
            m_PartsColours = null;
            m_CentreName = "";
            m_CapValid = false;
        }

        void OnDestroy()
        {
            if (m_TreatmentView != null) Destroy(m_TreatmentView.Mesh);
            if (m_PartsShell != null) ReleaseParts();
        }
    }
}
