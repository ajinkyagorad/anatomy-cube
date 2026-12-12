using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// Light as a 3D beam (round 16, owner: "the light rays ... make them a bit prettier, to show in 3D the rays of light").
    /// Until 0.2.35 a "rays" stimulus was a few 1 mm lines at life size, in the body only - at an eye's scale a few
    /// centimetres of hairline nobody could see, and never in the boxes where the eye is magnified. Now each one is a soft
    /// beam (Anatomy/LightBeam): parallel up to the lens, then narrowing to a point on the back of the eye, with pulses of light
    /// running along it. It is drawn in the body and again in each box that shows the eye, clipped to that box, so in box 3 the
    /// light visibly enters the cornea, passes the lens and focuses on the retina. A few hundred vertices, rebuilt per frame.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        const int BeamSeg = 14, BeamRings = 20;
        struct Beam { public Vector3 A, B, C; public float R, Head, Fade; public Color Col; }
        readonly List<Beam> m_Beams = new List<Beam>();
        readonly List<Mesh> m_BeamMeshes = new List<Mesh>();
        Material m_BeamMat; MaterialPropertyBlock m_BeamProps;
        bool m_Box2Drawn, m_Box3Drawn;
        Matrix4x4 m_Box2M, m_Box2Clip, m_Box3M, m_Box3Clip;
        public int BeamsDrawn { get; private set; }

        /// <summary>A beam this frame (body space): from a through b (the lens) to its focus c; head 0..1 is how far the light has come.</summary>
        void QueueBeam(Vector3 a, Vector3 b, Vector3 c, float radius, float head, float fade, Color col)
        {
            if (fade <= 0.001f || head <= 0f) return;
            m_Beams.Add(new Beam { A = a, B = b, C = c, R = radius, Head = head, Fade = fade, Col = col });
        }

        void ClearBeams() { m_Beams.Clear(); BeamsDrawn = 0; }

        Mesh BeamMesh(int k, in Beam bm)
        {
            while (m_BeamMeshes.Count <= k) { var nm = new Mesh { name = "Light beam" }; nm.MarkDynamic(); m_BeamMeshes.Add(nm); }
            var m = m_BeamMeshes[k];
            var v = new Vector3[(BeamRings + 1) * (BeamSeg + 1)]; var n = new Vector3[v.Length]; var uv = new Vector2[v.Length];
            Vector3 d1 = (bm.B - bm.A).normalized; if (d1.sqrMagnitude < 1e-6f) d1 = Vector3.forward;
            Vector3 s1 = Vector3.Cross(d1, Mathf.Abs(d1.y) > 0.9f ? Vector3.right : Vector3.up).normalized, s2 = Vector3.Cross(d1, s1);
            const float lensAt = 0.78f;
            for (int r = 0; r <= BeamRings; r++)
            {
                float u = r / (float)BeamRings;
                Vector3 c; float rad;
                if (u <= lensAt) { c = Vector3.Lerp(bm.A, bm.B, u / lensAt); rad = bm.R; }
                else { float t = (u - lensAt) / (1f - lensAt); c = Vector3.Lerp(bm.B, bm.C, t); rad = Mathf.Lerp(bm.R, bm.R * 0.04f, t); }
                for (int s = 0; s <= BeamSeg; s++)
                {
                    float w = s * Mathf.PI * 2f / BeamSeg;
                    Vector3 o = s1 * Mathf.Cos(w) + s2 * Mathf.Sin(w);
                    int i = r * (BeamSeg + 1) + s;
                    v[i] = c + o * rad; n[i] = o; uv[i] = new Vector2(u, s / (float)BeamSeg);
                }
            }
            var idx = new int[BeamRings * BeamSeg * 6]; int q = 0;
            for (int r = 0; r < BeamRings; r++)
                for (int s = 0; s < BeamSeg; s++)
                {
                    int a = r * (BeamSeg + 1) + s, b = a + BeamSeg + 1;
                    idx[q++] = a; idx[q++] = b; idx[q++] = a + 1; idx[q++] = a + 1; idx[q++] = b; idx[q++] = b + 1;
                }
            m.Clear(); m.vertices = v; m.normals = n; m.uv = uv; m.triangles = idx; m.RecalculateBounds();
            return m;
        }

        /// <summary>After the boxes have drawn (DrawStory): every queued beam in the body, and in box 2 / box 3 clipped to them.</summary>
        void DrawBeams()
        {
            BeamsDrawn = 0;
            if (m_Beams.Count == 0) return;
            if (m_BeamMat == null)
            {
                var sh = Shader.Find("Anatomy/LightBeam");
                if (sh == null) { m_Beams.Clear(); return; }
                m_BeamMat = new Material(sh) { name = "Light beam" };
                m_BeamProps = new MaterialPropertyBlock();
            }
            var body = BodyT.localToWorldMatrix;
            for (int k = 0; k < m_Beams.Count; k++)
            {
                var bm = m_Beams[k]; var mesh = BeamMesh(k, bm);
                void Draw(Matrix4x4 m, bool clip, Matrix4x4 clipM)
                {
                    m_BeamProps.SetFloat("_BeamHead", bm.Head); m_BeamProps.SetFloat("_BeamFade", bm.Fade);
                    m_BeamProps.SetFloat("_BeamClock", m_Story.Clock); m_BeamProps.SetFloat("_BeamClipOn", clip ? 1f : 0f);
                    m_BeamProps.SetMatrix("_BeamClip", clipM); m_BeamProps.SetColor("_Color", bm.Col);
                    Graphics.RenderMesh(new RenderParams(m_BeamMat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer, matProps = m_BeamProps }, mesh, 0, m);
                    BeamsDrawn++;
                }
                Draw(body, false, Matrix4x4.identity);
                if (m_Box2Drawn) Draw(m_Box2M * body, true, m_Box2Clip);
                if (m_Box3Drawn) Draw(m_Box3M * body, true, m_Box3Clip);
            }
            m_Beams.Clear();
        }
    }
}
