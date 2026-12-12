using System;
using System.Collections.Generic;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Small 3D icons for every selector (round 3: "users who don't read can choose"). Each icon is
    /// a few low-poly primitives with the shading BAKED into vertex colours, so the panel draws all
    /// the icons of a page as ONE combined mesh with ONE shared unlit material: no lights, no
    /// textures, no per-frame work. A page's icons are built once, when the panel is made.
    ///
    /// Icon space: a unit box centred on the origin, +Y up, -Z toward the viewer (the panel's front).
    /// </summary>
    public static class AnatomyCubeIcons
    {
        static readonly Vector3 Light = new Vector3(-0.45f, 0.65f, -0.6f).normalized;

        sealed class B
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Color> C = new List<Color>();
            public readonly List<int> I = new List<int>();
            // Solid: a closed shape that turns (the lens shapes): every face kept, wound outward from
            // the centre. Otherwise faces are turned toward the viewer and hidden ones dropped.
            public bool Solid;

            void Tri(Vector3 a, Vector3 b, Vector3 c, Color col)
            {
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                if (Solid) { if (Vector3.Dot(n, (a + b + c) / 3f) < 0f) { var t = b; b = c; c = t; n = -n; } }
                else if (Vector3.Dot(n, Vector3.back) < -0.05f) { var t = b; b = c; c = t; n = -n; }   // face the viewer
                float l = 0.42f + 0.58f * Mathf.Max(0f, Vector3.Dot(n, Light)) + 0.12f * Mathf.Max(0f, -n.z);
                var lc = new Color(Mathf.Min(1f, col.r * l), Mathf.Min(1f, col.g * l), Mathf.Min(1f, col.b * l), 1f);
                int k = V.Count; V.Add(a); V.Add(b); V.Add(c); C.Add(lc); C.Add(lc); C.Add(lc); I.Add(k); I.Add(k + 1); I.Add(k + 2);
            }

            // Faces are added double-sided-safe by orienting them toward the viewer; back faces of
            // closed solids are culled by depth anyway.
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col) { Tri(a, b, c, col); Tri(a, c, d, col); }

            public void Box(Vector3 c, Vector3 s, Color col, Quaternion? rot = null)
            {
                var r = rot ?? Quaternion.identity; var h = s * 0.5f;
                Vector3 P(float x, float y, float z) => c + r * Vector3.Scale(new Vector3(x, y, z), h);
                Quad(P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1), col);   // front
                Quad(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), col);       // top
                Quad(P(1, -1, -1), P(1, -1, 1), P(1, 1, 1), P(1, 1, -1), col);       // right
                Quad(P(-1, -1, 1), P(-1, -1, -1), P(-1, 1, -1), P(-1, 1, 1), col);   // left
                Quad(P(-1, -1, 1), P(1, -1, 1), P(1, -1, -1), P(-1, -1, -1), col);   // bottom
            }

            public void Sphere(Vector3 c, Vector3 r, Color col, int seg = 10, int rings = 6)
            {
                for (int i = 0; i < rings; i++)
                {
                    float a0 = Mathf.PI * i / rings - Mathf.PI / 2, a1 = Mathf.PI * (i + 1) / rings - Mathf.PI / 2;
                    for (int j = 0; j < seg; j++)
                    {
                        float b0 = 2 * Mathf.PI * j / seg, b1 = 2 * Mathf.PI * (j + 1) / seg;
                        Vector3 P(float a, float b) => c + Vector3.Scale(new Vector3(Mathf.Cos(a) * Mathf.Cos(b), Mathf.Sin(a), Mathf.Cos(a) * Mathf.Sin(b)), r);
                        var p00 = P(a0, b0); var p01 = P(a0, b1); var p10 = P(a1, b0); var p11 = P(a1, b1);
                        // Only faces turned toward the viewer (the icon is never seen from behind).
                        Vector3 mid = (p00 + p11) * 0.5f - c;
                        if (!Solid && mid.z > 0.25f * r.z) continue;
                        Quad(p00, p01, p11, p10, col);
                    }
                }
            }

            public void Cylinder(Vector3 a, Vector3 b, float r, Color col, int seg = 8, float r2 = -1f)
            {
                if (r2 < 0f) r2 = r;
                Vector3 d = (b - a).normalized;
                Vector3 u = Vector3.Cross(d, Mathf.Abs(d.z) < 0.9f ? Vector3.forward : Vector3.right).normalized, w = Vector3.Cross(d, u);
                for (int j = 0; j < seg; j++)
                {
                    float t0 = 2 * Mathf.PI * j / seg, t1 = 2 * Mathf.PI * (j + 1) / seg;
                    Vector3 o0 = u * Mathf.Cos(t0) + w * Mathf.Sin(t0), o1 = u * Mathf.Cos(t1) + w * Mathf.Sin(t1);
                    if ((o0 + o1).z > 0.6f) continue;
                    Quad(a + o0 * r, a + o1 * r, b + o1 * r2, b + o0 * r2, col);
                }
            }

            /// <summary>A convex solid from its face planes (|dot(p, n)| <= h pairs) and vertices: the lens shapes.</summary>
            public void Polytope(Vector4[] planes, Vector3[] verts, float scale, Color col, Quaternion rot)
            {
                foreach (var pl in planes)
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                    {
                        Vector3 n = new Vector3(pl.x, pl.y, pl.z) * sgn;
                        var on = new List<Vector3>();
                        foreach (var v in verts) if (Mathf.Abs(Vector3.Dot(v, n) - pl.w) < 1e-3f) on.Add(v);
                        if (on.Count < 3) continue;
                        Vector3 c = Vector3.zero; foreach (var v in on) c += v; c /= on.Count;
                        Vector3 u = (on[0] - c).normalized, w = Vector3.Cross(n, u);
                        on.Sort((p, q) => Mathf.Atan2(Vector3.Dot(p - c, w), Vector3.Dot(p - c, u)).CompareTo(Mathf.Atan2(Vector3.Dot(q - c, w), Vector3.Dot(q - c, u))));
                        Vector3 rn = rot * n;
                        if (!Solid && rn.z > 0.05f) continue;
                        // A fan from the face centre over EVERY edge (round 4: it started at k = 1 and
                        // dropped one wedge per face - the "broken" box and hexagon icons).
                        for (int k = 0; k + 1 < on.Count; k++) Tri(rot * (c * scale), rot * (on[k] * scale), rot * (on[k + 1] * scale), col);
                        Tri(rot * (c * scale), rot * (on[on.Count - 1] * scale), rot * (on[0] * scale), col);
                    }
            }

            public void Figure(Color skin, Color inner, bool showInner)
            {
                Sphere(new Vector3(0, 0.36f, 0), new Vector3(0.11f, 0.12f, 0.1f), skin);
                Box(new Vector3(0, 0.08f, 0), new Vector3(0.3f, 0.36f, 0.14f), skin);
                Box(new Vector3(-0.07f, -0.3f, 0), new Vector3(0.1f, 0.38f, 0.1f), skin);
                Box(new Vector3(0.07f, -0.3f, 0), new Vector3(0.1f, 0.38f, 0.1f), skin);
                Box(new Vector3(-0.2f, 0.04f, 0), new Vector3(0.07f, 0.34f, 0.08f), skin, Quaternion.Euler(0, 0, -10));
                Box(new Vector3(0.2f, 0.04f, 0), new Vector3(0.07f, 0.34f, 0.08f), skin, Quaternion.Euler(0, 0, 10));
                if (showInner) { Sphere(new Vector3(0.03f, 0.12f, -0.075f), new Vector3(0.06f, 0.07f, 0.02f), inner); }
            }
        }

        static readonly Color Bone = new Color(0.95f, 0.9f, 0.78f), Muscle = new Color(0.85f, 0.25f, 0.22f), Artery = new Color(0.95f, 0.2f, 0.22f),
            Vein = new Color(0.3f, 0.45f, 1f), Nerve = new Color(1f, 0.85f, 0.3f), Organ = new Color(0.95f, 0.55f, 0.6f), Cyan = new Color(0.86f, 0.87f, 0.88f),   // round 10: the UI accent is white glass (owner: "black white")
            Skin = new Color(0.95f, 0.75f, 0.62f), Glass = new Color(0.65f, 0.85f, 1f), White = Color.white, Dark = new Color(0.12f, 0.12f, 0.14f);

        /// <summary>The icon's triangles, scaled to size (metres) and placed at pos in the panel's space.</summary>
        /// <summary>The lens shapes: drawn as whole solids that can turn (AnatomyCubeMenu spins the selected one).</summary>
        public static bool IsSolid(string name) => name == "box" || name == "sphere" || name == "hexagon" || name == "octahedron" || name == "dodecahedron" || name == "slice";

        public static bool Append(string name, Vector3 pos, float size, List<Vector3> v, List<Color> c, List<int> idx, Func<int, (Vector4[], Vector3[])> poly = null, bool centred = false)
        {
            var b = new B { Solid = IsSolid(name) };
            if (!Build(name, b, poly)) return false;
            int k0 = v.Count;
            // FULL depth (round 4: "it looks like 2.5D, not really 3D" - 0.2.4 / 0.2.5 squashed the
            // icons to 40 % depth). Pushed forward so the BACK sits 4 mm in front of pos.z, clear of
            // the button glass; or centred on pos, for an icon that turns about its own middle.
            float back = float.MinValue; foreach (var p in b.V) back = Mathf.Max(back, p.z * size);
            float shift = centred ? 0f : 0.004f - back;
            foreach (var p in b.V) v.Add(pos + new Vector3(p.x * size, p.y * size, p.z * size + shift));
            c.AddRange(b.C);
            foreach (var i in b.I) idx.Add(k0 + i);
            return true;
        }

        static readonly Quaternion View = Quaternion.Euler(-22f, 32f, 0f), HexView = Quaternion.Euler(-14f, 22f, 0f);

        /// <summary>A cube's twelve edges as thin bars, turned like the lens icons.</summary>
        static void WireCube(B b, Vector3 c, float size, Color col)
        {
            float h = size * 0.5f;
            Vector3 P(int i) => c + View * new Vector3((i & 1) == 0 ? -h : h, (i & 2) == 0 ? -h : h, (i & 4) == 0 ? -h : h);
            for (int i = 0; i < 8; i++)
                for (int bit = 1; bit < 8; bit <<= 1)
                    if ((i & bit) == 0) b.Cylinder(P(i), P(i | bit), 0.018f, col, 6);
        }

        static bool Build(string name, B b, Func<int, (Vector4[], Vector3[])> poly)
        {
            switch (name)
            {
                // ---- lens shapes: the real polytopes, turned to show three faces ----
                case "box": case "hexagon": case "octahedron": case "dodecahedron":
                {
                    int k = name == "box" ? 0 : name == "hexagon" ? 2 : name == "octahedron" ? 3 : 4;
                    var (pl, vs) = poly(k);
                    // The hexagonal prism face-on (slightly turned), so it reads as a HEXAGON; the
                    // others at a three-quarter view showing three faces.
                    b.Polytope(pl, vs, k == 3 ? 0.66f : k == 2 ? 0.95f : 0.78f, Cyan, k == 2 ? HexView : View);
                    return true;
                }
                case "sphere": b.Sphere(Vector3.zero, Vector3.one * 0.42f, Cyan, 16, 10); return true;
                case "slice": b.Box(Vector3.zero, new Vector3(0.85f, 0.85f, 0.1f), Cyan, View); return true;

                // ---- tissue ----
                case "all-tissue":
                    b.Box(new Vector3(0, -0.22f, 0), new Vector3(0.8f, 0.16f, 0.5f), Bone, View);
                    b.Box(new Vector3(0, 0f, 0), new Vector3(0.8f, 0.16f, 0.5f), Muscle, View);
                    b.Box(new Vector3(0, 0.22f, 0), new Vector3(0.8f, 0.16f, 0.5f), Nerve, View);
                    return true;
                case "bone":
                    b.Cylinder(new Vector3(-0.28f, -0.2f, 0), new Vector3(0.28f, 0.2f, 0), 0.07f, Bone);
                    b.Sphere(new Vector3(-0.3f, -0.12f, 0), Vector3.one * 0.1f, Bone); b.Sphere(new Vector3(-0.22f, -0.28f, 0), Vector3.one * 0.1f, Bone);
                    b.Sphere(new Vector3(0.3f, 0.12f, 0), Vector3.one * 0.1f, Bone); b.Sphere(new Vector3(0.22f, 0.28f, 0), Vector3.one * 0.1f, Bone);
                    return true;
                case "muscle":
                    b.Sphere(Vector3.zero, new Vector3(0.18f, 0.4f, 0.16f), Muscle, 10, 8);
                    b.Cylinder(new Vector3(0, 0.38f, 0), new Vector3(0, 0.48f, 0), 0.04f, White); b.Cylinder(new Vector3(0, -0.48f, 0), new Vector3(0, -0.38f, 0), 0.04f, White);
                    return true;
                case "vessels":
                    b.Cylinder(new Vector3(-0.14f, -0.45f, 0), new Vector3(-0.14f, 0.45f, 0), 0.08f, Artery);
                    b.Cylinder(new Vector3(0.14f, -0.45f, 0), new Vector3(0.14f, 0.45f, 0), 0.08f, Vein);
                    return true;
                case "nerves":
                    b.Cylinder(new Vector3(0, -0.45f, 0), new Vector3(0, 0.05f, 0), 0.04f, Nerve);
                    b.Cylinder(new Vector3(0, 0.05f, 0), new Vector3(-0.3f, 0.42f, 0), 0.03f, Nerve);
                    b.Cylinder(new Vector3(0, 0.05f, 0), new Vector3(0.3f, 0.42f, 0), 0.03f, Nerve);
                    b.Cylinder(new Vector3(0, 0.05f, 0), new Vector3(0, 0.46f, 0), 0.03f, Nerve);
                    return true;
                case "nose":
                    b.Cylinder(new Vector3(0, 0.42f, 0), new Vector3(0.0f, -0.2f, -0.18f), 0.12f, Skin, 8, 0.2f);
                    b.Sphere(new Vector3(-0.12f, -0.28f, -0.08f), new Vector3(0.12f, 0.09f, 0.1f), Skin, 8, 6);
                    b.Sphere(new Vector3(0.12f, -0.28f, -0.08f), new Vector3(0.12f, 0.09f, 0.1f), Skin, 8, 6);
                    for (int k = 0; k < 3; k++) b.Sphere(new Vector3(-0.32f + k * 0.12f, 0.1f + k * 0.12f, -0.1f), Vector3.one * 0.05f, new Color(0.78f, 0.5f, 1f), 6, 4);
                    return true;
                case "tongue":
                    b.Sphere(new Vector3(0, -0.05f, 0), new Vector3(0.3f, 0.42f, 0.1f), new Color(0.88f, 0.42f, 0.45f), 10, 8);
                    b.Cylinder(new Vector3(0, -0.4f, -0.08f), new Vector3(0, 0.3f, -0.08f), 0.015f, new Color(0.65f, 0.25f, 0.3f), 4);
                    return true;
                case "cycle":    // red and blue arcs chasing round a heart
                    for (int k = 0; k < 8; k++)
                    {
                        float a0 = Mathf.PI * 2f * k / 8f, a1 = Mathf.PI * 2f * (k + 1) / 8f;
                        b.Cylinder(new Vector3(Mathf.Cos(a0) * 0.36f, Mathf.Sin(a0) * 0.36f, 0), new Vector3(Mathf.Cos(a1) * 0.36f, Mathf.Sin(a1) * 0.36f, 0), 0.05f, k < 4 ? Artery : Vein, 6);
                    }
                    b.Sphere(Vector3.zero, Vector3.one * 0.16f, Artery, 8, 6);
                    return true;
                case "arm":      // upper arm with a bulging biceps and a bent forearm
                    b.Cylinder(new Vector3(-0.35f, -0.3f, 0), new Vector3(0.05f, -0.3f, 0), 0.09f, Skin);
                    b.Cylinder(new Vector3(0.05f, -0.3f, 0), new Vector3(0.25f, 0.35f, 0), 0.08f, Skin);
                    b.Sphere(new Vector3(-0.15f, -0.2f, -0.03f), new Vector3(0.16f, 0.1f, 0.08f), Muscle, 8, 6);
                    return true;
                case "fascia":   // a pale sheet wrapped round a red muscle
                    b.Sphere(Vector3.zero, new Vector3(0.16f, 0.38f, 0.14f), Muscle, 10, 8);
                    b.Box(new Vector3(0.02f, 0f, -0.12f), new Vector3(0.42f, 0.7f, 0.03f), new Color(0.92f, 0.9f, 0.82f), Quaternion.Euler(0f, 20f, 0f));
                    return true;
                case "artery":
                    b.Cylinder(new Vector3(-0.1f, -0.45f, 0), new Vector3(0.05f, 0.05f, 0), 0.1f, Artery);
                    b.Cylinder(new Vector3(0.05f, 0.05f, 0), new Vector3(-0.2f, 0.45f, 0), 0.07f, Artery);
                    b.Cylinder(new Vector3(0.05f, 0.05f, 0), new Vector3(0.3f, 0.4f, 0), 0.06f, Artery);
                    return true;
                case "vein":
                    b.Cylinder(new Vector3(0.1f, -0.45f, 0), new Vector3(-0.05f, 0.05f, 0), 0.11f, Vein);
                    b.Cylinder(new Vector3(-0.05f, 0.05f, 0), new Vector3(0.2f, 0.45f, 0), 0.08f, Vein);
                    b.Cylinder(new Vector3(-0.05f, 0.05f, 0), new Vector3(-0.3f, 0.4f, 0), 0.07f, Vein);
                    return true;
                case "attach":   // a muscle belly ending in a white tendon on a bone
                    b.Cylinder(new Vector3(-0.45f, -0.3f, 0), new Vector3(0.45f, -0.3f, 0), 0.09f, Bone);
                    b.Sphere(new Vector3(-0.05f, 0.12f, 0), new Vector3(0.14f, 0.28f, 0.12f), Muscle, 10, 8);
                    b.Cylinder(new Vector3(-0.02f, -0.12f, 0), new Vector3(0.05f, -0.25f, 0), 0.045f, White);
                    return true;
                case "joints":   // two bone ends with a blue cartilage disc between
                    b.Cylinder(new Vector3(0, 0.48f, 0), new Vector3(0, 0.14f, 0), 0.1f, Bone);
                    b.Cylinder(new Vector3(0, -0.14f, 0), new Vector3(0, -0.48f, 0), 0.1f, Bone);
                    b.Sphere(new Vector3(0, 0f, 0), new Vector3(0.24f, 0.08f, 0.18f), new Color(0.55f, 0.8f, 1f), 10, 6);
                    return true;
                case "lymph":    // a chain of green nodes on a vessel
                    b.Cylinder(new Vector3(-0.1f, -0.45f, 0), new Vector3(0.1f, 0.45f, 0), 0.03f, new Color(0.6f, 0.85f, 0.55f));
                    for (int k = 0; k < 3; k++) b.Sphere(new Vector3(-0.07f + k * 0.07f, -0.3f + k * 0.3f, 0), new Vector3(0.12f, 0.1f, 0.1f), new Color(0.45f, 0.82f, 0.45f), 8, 6);
                    return true;
                case "skin":     // a patch of skin with a fold
                    b.Box(new Vector3(0, -0.05f, 0), new Vector3(0.8f, 0.55f, 0.1f), Skin, Quaternion.Euler(-20f, 20f, 0f));
                    b.Cylinder(new Vector3(-0.38f, 0.22f, -0.03f), new Vector3(0.38f, 0.22f, -0.03f), 0.06f, new Color(0.85f, 0.62f, 0.5f));
                    return true;
                case "organs": case "heart":
                    b.Sphere(new Vector3(-0.12f, 0.1f, 0), Vector3.one * 0.2f, name == "heart" ? Artery : Organ);
                    b.Sphere(new Vector3(0.12f, 0.1f, 0), Vector3.one * 0.2f, name == "heart" ? Artery : Organ);
                    b.Cylinder(new Vector3(0, 0.05f, -0.02f), new Vector3(0, -0.4f, -0.02f), 0.28f, name == "heart" ? Artery : Organ, 10, 0.02f);
                    return true;

                // ---- views and skin ----
                case "view-skeleton": b.Figure(Bone, Bone, false); return true;
                case "view-all": b.Figure(Skin, Muscle, true); return true;
                case "view-lens": b.Polytope(poly(0).Item1, poly(0).Item2, 0.8f, Cyan, View); return true;
                case "skin-off": b.Figure(Bone, Bone, false); return true;
                case "skin-glass": b.Figure(Glass, Muscle, true); return true;
                case "skin-solid": b.Figure(Skin, Skin, false); return true;
                case "glass-bones": b.Figure(Glass, Nerve, true); return true;
                case "sides":
                    b.Box(new Vector3(-0.2f, 0, 0), new Vector3(0.36f, 0.8f, 0.2f), new Color(0.0f, 0.45f, 0.7f));
                    b.Box(new Vector3(0.2f, 0, 0), new Vector3(0.36f, 0.8f, 0.2f), new Color(0.9f, 0.62f, 0.0f));
                    return true;

                // ---- phenomena ----
                case "hand":
                    b.Box(new Vector3(0, -0.15f, 0), new Vector3(0.42f, 0.42f, 0.12f), Skin);
                    for (int f = 0; f < 4; f++) b.Cylinder(new Vector3(-0.15f + f * 0.1f, 0.06f, 0), new Vector3(-0.17f + f * 0.11f, 0.42f - Mathf.Abs(f - 1.5f) * 0.06f, 0), 0.045f, Skin);
                    b.Cylinder(new Vector3(0.2f, -0.18f, 0), new Vector3(0.38f, 0.05f, 0), 0.05f, Skin);
                    b.Sphere(new Vector3(-0.05f, 0.42f, -0.04f), Vector3.one * 0.05f, Nerve);
                    return true;
                case "lungs":
                    b.Sphere(new Vector3(-0.2f, -0.08f, 0), new Vector3(0.18f, 0.32f, 0.14f), Organ);
                    b.Sphere(new Vector3(0.2f, -0.08f, 0), new Vector3(0.18f, 0.32f, 0.14f), Organ);
                    b.Cylinder(new Vector3(0, 0.48f, 0), new Vector3(0, 0.12f, 0), 0.05f, White);
                    return true;
                case "knee":
                    b.Cylinder(new Vector3(-0.1f, 0.48f, 0), new Vector3(0, 0f, 0), 0.1f, Bone);
                    b.Cylinder(new Vector3(0, 0f, 0), new Vector3(0.28f, -0.4f, 0), 0.09f, Bone);
                    b.Sphere(new Vector3(0.06f, 0.03f, -0.1f), Vector3.one * 0.08f, White);
                    b.Box(new Vector3(0.36f, 0.25f, 0), new Vector3(0.08f, 0.3f, 0.06f), new Color(0.6f, 0.45f, 0.3f), Quaternion.Euler(0, 0, -35));
                    return true;
                case "eye":
                    b.Sphere(Vector3.zero, Vector3.one * 0.4f, White, 14, 9);
                    b.Sphere(new Vector3(0, 0, -0.36f), new Vector3(0.2f, 0.2f, 0.05f), new Color(0.25f, 0.55f, 0.95f));
                    b.Sphere(new Vector3(0, 0, -0.41f), new Vector3(0.09f, 0.09f, 0.02f), Dark);
                    return true;
                case "flame":
                    b.Cylinder(new Vector3(0, -0.4f, 0), new Vector3(0, 0.45f, 0), 0.28f, new Color(1f, 0.45f, 0.1f), 10, 0.01f);
                    b.Cylinder(new Vector3(0, -0.38f, -0.05f), new Vector3(0, 0.15f, -0.05f), 0.15f, new Color(1f, 0.9f, 0.3f), 10, 0.01f);
                    return true;
                case "throat":
                    b.Cylinder(new Vector3(0, 0.45f, 0), new Vector3(0, -0.45f, 0), 0.12f, Organ);
                    b.Sphere(new Vector3(0, 0.1f, -0.12f), Vector3.one * 0.09f, new Color(0.85f, 0.62f, 0.25f));
                    return true;
                case "ear":
                    for (int k = 0; k < 7; k++)
                    {
                        float a0 = Mathf.PI * (0.15f + 1.5f * k / 7f), a1 = Mathf.PI * (0.15f + 1.5f * (k + 1) / 7f);
                        b.Cylinder(new Vector3(Mathf.Cos(a0) * 0.3f, Mathf.Sin(a0) * 0.36f, 0), new Vector3(Mathf.Cos(a1) * 0.3f, Mathf.Sin(a1) * 0.36f, 0), 0.08f, Skin);
                    }
                    b.Sphere(new Vector3(0.02f, -0.02f, 0), Vector3.one * 0.08f, new Color(0.72f, 0.5f, 1f));
                    return true;
                case "brain":
                    b.Sphere(new Vector3(-0.15f, 0.05f, 0), new Vector3(0.22f, 0.3f, 0.3f), Organ);
                    b.Sphere(new Vector3(0.15f, 0.05f, 0), new Vector3(0.22f, 0.3f, 0.3f), Organ);
                    b.Sphere(new Vector3(0.02f, -0.3f, 0.05f), new Vector3(0.18f, 0.1f, 0.15f), new Color(0.85f, 0.45f, 0.5f));
                    return true;
                // Endocrine library pictograms baked into the one menu mesh.
                case "pancreas":
                    for (int j = 0; j < 5; j++)
                        b.Sphere(new Vector3(-.31f + j * .15f, -.10f + j * .054f, 0),
                            new Vector3(.15f,.19f - .03f * j,.10f), new Color(1f,.71f,.34f), 7, 4);
                    return true;
                case "pituitary":
                    b.Cylinder(new Vector3(0,.35f,0), new Vector3(.04f,-.08f,0), .053f, Skin);
                    b.Sphere(new Vector3(-.12f,-.15f,0), new Vector3(.24f,.2f,.15f), Organ);
                    b.Sphere(new Vector3(.16f,-.14f,0), new Vector3(.15f,.18f,.12f), Skin);
                    return true;
                case "adrenals": case "kidneys":
                    for(int sign = -1; sign <= 1; sign += 2)
                    {
                        float x = sign * .235f;
                        b.Sphere(new Vector3(x,-.06f,0), new Vector3(.17f,.26f,.11f), Muscle, 8, 5);
                        b.Cylinder(new Vector3(x,-.045f,.01f),new Vector3(sign*.105f,-.4f,0),.026f,Skin);
                        if(name == "adrenals")
                            b.Cylinder(new Vector3(x,.174f,-.055f),new Vector3(sign*.16f,.38f,0),.16f,Nerve,7,.035f);
                    }
                    return true;
                case "thyroid": case "parathyroid":
                    b.Box(new Vector3(0,-.045f,0),new Vector3(.33f,.125f,.09f), Organ);
                    for(int side = -1; side <= 1; side += 2)
                    {
                        float x = side * .215f;
                        b.Sphere(new Vector3(x,.025f,0), new Vector3(.155f,.34f,.13f), Organ,8,6);
                        if(name == "parathyroid")
                            for(int n=-1;n<=1;n+=2)
                                b.Sphere(new Vector3(x,n*.17f,-.13f), Vector3.one*.075f,Nerve,7,4);
                    }
                    return true;
                case "red-cells":
                    b.Sphere(new Vector3(.12f,.135f,0),new Vector3(.31f,.21f,.09f), Artery);
                    b.Sphere(new Vector3(-.115f,-.105f,-.12f),new Vector3(.316f,.234f,.09f), Muscle);
                    b.Sphere(new Vector3(-.115f,-.105f,-.202f),new Vector3(.14f,.094f,.014f), new Color(.56f,.08f,.1f),8,4);
                    return true;
                case "stomach":
                    b.Sphere(new Vector3(0.05f, -0.05f, 0), new Vector3(0.34f, 0.25f, 0.18f), Organ);
                    b.Cylinder(new Vector3(-0.22f, 0.45f, 0), new Vector3(-0.2f, 0.12f, 0), 0.06f, Organ);
                    b.Cylinder(new Vector3(0.36f, -0.12f, 0), new Vector3(0.45f, -0.4f, 0), 0.06f, Organ);
                    return true;
                // ---- zoom levels (round 14, owner: "0 = a dot, 1 = a dot expanding into a cube, 2 = ... and another dot from that
                // cube expanding into another cube") ----
                case "gear":   // help + settings (round 15): a dim gear, the "?" label drawn over it
                {
                    var g = new Color(0.42f, 0.44f, 0.48f);
                    b.Cylinder(new Vector3(0f, 0f, 0.04f), new Vector3(0f, 0f, -0.04f), 0.34f, g, 20);
                    for (int t = 0; t < 8; t++)
                    {
                        float a = t * Mathf.PI / 4f;
                        b.Box(new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * 0.4f, new Vector3(0.12f, 0.12f, 0.08f), g, Quaternion.Euler(0f, 0f, t * 45f));
                    }
                    return true;
                }
                case "zoom0": b.Sphere(Vector3.zero, Vector3.one * 0.1f, Cyan); return true;
                case "zoom1":
                    b.Sphere(new Vector3(-0.36f, -0.2f, 0f), Vector3.one * 0.08f, Cyan);
                    b.Cylinder(new Vector3(-0.36f, -0.2f, 0f), new Vector3(-0.1f, -0.13f, 0f), 0.014f, Cyan);
                    b.Cylinder(new Vector3(-0.36f, -0.2f, 0f), new Vector3(-0.1f, 0.25f, 0f), 0.014f, Cyan);
                    WireCube(b, new Vector3(0.16f, 0.06f, 0f), 0.5f, White);
                    return true;
                case "zoom2":
                    b.Sphere(new Vector3(-0.44f, -0.32f, 0f), Vector3.one * 0.065f, Cyan);
                    b.Cylinder(new Vector3(-0.44f, -0.32f, 0f), new Vector3(-0.27f, -0.2f, 0f), 0.012f, Cyan);
                    WireCube(b, new Vector3(-0.13f, -0.1f, 0f), 0.3f, White);
                    b.Sphere(new Vector3(-0.13f, -0.1f, 0f), Vector3.one * 0.05f, Cyan);
                    b.Cylinder(new Vector3(-0.13f, -0.1f, 0f), new Vector3(0.1f, 0.06f, 0f), 0.012f, Cyan);
                    WireCube(b, new Vector3(0.25f, 0.2f, 0f), 0.36f, White);
                    return true;
                case "spark": case "cube":
                    b.Polytope(poly(3).Item1, poly(3).Item2, 0.62f, Nerve, View);
                    return true;
                case "condition":   // a warning-tinted cross: the conditions & disease group
                    b.Box(Vector3.zero, new Vector3(0.24f, 0.8f, 0.12f), new Color(1f, 0.6f, 0.3f));
                    b.Box(Vector3.zero, new Vector3(0.8f, 0.24f, 0.12f), new Color(1f, 0.6f, 0.3f));
                    return true;
                case "normal":      // a green leaf-like drop: normal function
                    b.Sphere(Vector3.zero, new Vector3(0.3f, 0.4f, 0.12f), new Color(0.4f, 0.9f, 0.5f));
                    return true;

                // ---- CELLULAR chooser (0.2.55): the film categories, RECENT and FAVOURITES ----
                case "cell-energy":   // a mitochondrion: a capsule with pale folds (cristae)
                    b.Sphere(Vector3.zero, new Vector3(0.44f, 0.26f, 0.18f), new Color(0.95f, 0.48f, 0.34f), 12, 8);
                    for (int k = 0; k < 4; k++) b.Box(new Vector3(-0.24f + k * 0.16f, k % 2 == 0 ? 0.05f : -0.05f, -0.17f), new Vector3(0.045f, 0.3f, 0.03f), new Color(1f, 0.86f, 0.72f));
                    return true;
                case "cell-sugar":    // a glucose ring: five carbons and one oxygen
                    for (int k = 0; k < 6; k++)
                    {
                        float a0 = Mathf.PI / 2f + k * Mathf.PI / 3f, a1 = a0 + Mathf.PI / 3f;
                        var p0 = new Vector3(Mathf.Cos(a0) * 0.32f, Mathf.Sin(a0) * 0.32f, 0f); var p1 = new Vector3(Mathf.Cos(a1) * 0.32f, Mathf.Sin(a1) * 0.32f, 0f);
                        b.Cylinder(p0, p1, 0.04f, new Color(0.85f, 0.88f, 0.95f), 6);
                        b.Sphere(p0, Vector3.one * (k == 0 ? 0.12f : 0.1f), k == 0 ? new Color(1f, 0.32f, 0.3f) : new Color(0.92f, 0.94f, 1f), 8, 6);
                    }
                    return true;
                case "cell-fat":      // a yellow fat droplet
                    b.Sphere(new Vector3(0f, -0.1f, 0f), new Vector3(0.3f, 0.32f, 0.26f), new Color(1f, 0.82f, 0.28f), 12, 8);
                    b.Cylinder(new Vector3(0f, 0.02f, 0f), new Vector3(0f, 0.46f, 0f), 0.25f, new Color(1f, 0.82f, 0.28f), 10, 0.01f);
                    return true;
                case "cell-protein":  // a chain of amino acids, beads of several colours
                {
                    Color[] beads = { new Color(0.45f, 0.85f, 0.5f), new Color(0.4f, 0.65f, 1f), new Color(1f, 0.6f, 0.3f), new Color(0.85f, 0.5f, 0.95f), new Color(0.45f, 0.85f, 0.5f) };
                    Vector3 prev = Vector3.zero;
                    for (int k = 0; k < 5; k++)
                    {
                        var p = new Vector3(-0.36f + k * 0.18f, k % 2 == 0 ? -0.12f : 0.14f, 0f);
                        if (k > 0) b.Cylinder(prev, p, 0.035f, new Color(0.9f, 0.9f, 0.9f), 6);
                        b.Sphere(p, Vector3.one * 0.12f, beads[k], 8, 6); prev = p;
                    }
                    return true;
                }
                case "cell-blood":    // a red blood cell: a disc with a dimple
                    b.Sphere(Vector3.zero, new Vector3(0.42f, 0.42f, 0.13f), new Color(0.9f, 0.18f, 0.2f), 16, 8);
                    b.Sphere(new Vector3(0f, 0f, -0.1f), new Vector3(0.17f, 0.17f, 0.03f), new Color(0.6f, 0.08f, 0.1f), 12, 4);
                    return true;
                case "cell-other":    // a cell: a membrane and its nucleus
                    b.Sphere(Vector3.zero, new Vector3(0.42f, 0.38f, 0.16f), new Color(0.75f, 0.85f, 0.95f), 14, 8);
                    b.Sphere(new Vector3(0.06f, 0.02f, -0.12f), new Vector3(0.15f, 0.14f, 0.06f), new Color(0.55f, 0.4f, 0.85f), 10, 6);
                    return true;
                case "cell-recent":   // a clock face
                    b.Sphere(Vector3.zero, new Vector3(0.42f, 0.42f, 0.07f), new Color(0.85f, 0.87f, 0.9f), 20, 8);   // (a flat disc facing you)
                    b.Box(new Vector3(0f, 0.12f, -0.09f), new Vector3(0.06f, 0.26f, 0.03f), Dark);
                    b.Box(new Vector3(0.1f, 0f, -0.09f), new Vector3(0.22f, 0.06f, 0.03f), Dark);
                    return true;
                case "cell-star":     // a gold star with raised facets
                {
                    var gold = new Color(1f, 0.82f, 0.3f); var top = new Vector3(0f, 0f, -0.14f);
                    for (int k = 0; k < 5; k++)
                    {
                        float a = Mathf.PI / 2f + k * 2f * Mathf.PI / 5f, d = Mathf.PI / 5f;
                        var tip = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * 0.46f;
                        var l = new Vector3(Mathf.Cos(a - d), Mathf.Sin(a - d), 0f) * 0.19f; var r = new Vector3(Mathf.Cos(a + d), Mathf.Sin(a + d), 0f) * 0.19f;
                        b.Quad(top, l, tip, tip, gold); b.Quad(top, tip, r, r, gold);
                    }
                    return true;
                }

                // ---- player and sound ----
                case "speaker": case "speaker-muted":
                {
                    var col = name == "speaker" ? White : new Color(0.75f, 0.75f, 0.78f);
                    b.Box(new Vector3(-0.28f, 0, 0), new Vector3(0.18f, 0.3f, 0.1f), col);
                    // the cone: a trapezoid opening to the right
                    b.Quad(new Vector3(-0.2f, -0.15f, -0.05f), new Vector3(0.06f, -0.38f, -0.05f), new Vector3(0.06f, 0.38f, -0.05f), new Vector3(-0.2f, 0.15f, -0.05f), col);
                    if (name == "speaker")
                        for (int w = 0; w < 2; w++)
                        {
                            float r = 0.2f + w * 0.16f;
                            for (int k = 0; k < 4; k++)
                            {
                                float a0 = -0.9f + 1.8f * k / 4f, a1 = -0.9f + 1.8f * (k + 1) / 4f;
                                b.Cylinder(new Vector3(0.06f + Mathf.Cos(a0) * r, Mathf.Sin(a0) * r, -0.05f), new Vector3(0.06f + Mathf.Cos(a1) * r, Mathf.Sin(a1) * r, -0.05f), 0.035f, new Color(0.45f, 1f, 0.6f), 6);
                            }
                        }
                    else b.Cylinder(new Vector3(-0.42f, -0.42f, -0.1f), new Vector3(0.42f, 0.42f, -0.1f), 0.06f, new Color(1f, 0.3f, 0.25f), 6);
                    return true;
                }
                // CELLULAR begin (0.3.0): the film's controls
                case "slower": case "faster":   // a speedometer: an arc, a needle to the left (slower) or right (faster)
                    for (int k = 0; k < 6; k++)
                    {
                        float a0 = Mathf.PI * k / 6f, a1 = Mathf.PI * (k + 1) / 6f;
                        b.Cylinder(new Vector3(Mathf.Cos(a0) * 0.36f, Mathf.Sin(a0) * 0.36f - 0.12f, 0), new Vector3(Mathf.Cos(a1) * 0.36f, Mathf.Sin(a1) * 0.36f - 0.12f, 0), 0.045f, name == "slower" ? new Color(0.45f, 0.72f, 1f) : new Color(1f, 0.66f, 0.3f), 6);
                    }
                    b.Cylinder(new Vector3(0, -0.12f, 0), new Vector3(name == "slower" ? -0.22f : 0.22f, 0.1f, 0), 0.04f, White, 6);
                    b.Box(new Vector3(0, -0.32f, 0), new Vector3(0.3f, 0.07f, 0.08f), White);
                    if (name == "faster") b.Box(new Vector3(0, -0.32f, 0), new Vector3(0.07f, 0.3f, 0.08f), White);   // minus under slower, plus under faster
                    return true;
                case "cc": case "cc-off":   // subtitles: a caption box with two lines
                    b.Box(new Vector3(0, 0.05f, 0.04f), new Vector3(0.8f, 0.52f, 0.04f), name == "cc" ? new Color(1f, 0.87f, 0.4f) : new Color(0.6f, 0.6f, 0.62f));
                    b.Box(new Vector3(-0.05f, 0.14f, -0.02f), new Vector3(0.5f, 0.08f, 0.06f), Dark);
                    b.Box(new Vector3(-0.15f, -0.04f, -0.02f), new Vector3(0.3f, 0.08f, 0.06f), Dark);
                    if (name == "cc-off") b.Cylinder(new Vector3(-0.42f, 0.42f, -0.1f), new Vector3(0.42f, -0.42f, -0.1f), 0.06f, new Color(1f, 0.3f, 0.25f), 6);
                    return true;
                case "guided":   // a compass: the camera is led
                    for (int k = 0; k < 10; k++)
                    {
                        float a0 = 2 * Mathf.PI * k / 10f, a1 = 2 * Mathf.PI * (k + 1) / 10f;
                        b.Cylinder(new Vector3(Mathf.Cos(a0) * 0.38f, Mathf.Sin(a0) * 0.38f, 0), new Vector3(Mathf.Cos(a1) * 0.38f, Mathf.Sin(a1) * 0.38f, 0), 0.04f, White, 6);
                    }
                    b.Quad(new Vector3(0, 0.3f, 0), new Vector3(0.09f, 0f, 0), new Vector3(0, -0.3f, 0), new Vector3(-0.09f, 0f, 0), new Color(0.45f, 1f, 0.6f));
                    return true;
                case "explore":   // four arrows: move freely
                    for (int k = 0; k < 4; k++)
                    {
                        var q = Quaternion.Euler(0, 0, 90f * k);
                        b.Cylinder(q * new Vector3(0, 0.02f, 0), q * new Vector3(0, 0.26f, 0), 0.04f, new Color(0.35f, 0.88f, 1f), 6);
                        b.Cylinder(q * new Vector3(0, 0.24f, 0), q * new Vector3(0, 0.42f, 0), 0.12f, new Color(0.35f, 0.88f, 1f), 8, 0.001f);   // a cone: a solid arrowhead
                    }
                    return true;
                case "text": case "text-off":   // the menu's words: a T (struck through when hidden)
                    b.Box(new Vector3(0, 0.27f, 0), new Vector3(0.6f, 0.13f, 0.08f), White); b.Box(new Vector3(0, -0.06f, 0), new Vector3(0.14f, 0.62f, 0.08f), White);
                    if (name == "text-off") b.Cylinder(new Vector3(-0.42f, 0.42f, -0.1f), new Vector3(0.42f, -0.42f, -0.1f), 0.06f, new Color(1f, 0.3f, 0.25f), 6);
                    return true;
                case "edge-soft": case "edge-hard":   // the view region's edge: a core with scattered dots thinning outward, or one crisp disc
                    b.Sphere(Vector3.zero, new Vector3(name == "edge-soft" ? 0.2f : 0.36f, name == "edge-soft" ? 0.2f : 0.36f, 0.06f), White, 16, 6);
                    if (name == "edge-soft")
                        for (int k = 0; k < 14; k++) { float a = k * 2.399f, r = 0.26f + 0.012f * k; b.Sphere(new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0), Vector3.one * (0.05f - 0.002f * k), White, 6, 4); }
                    else
                        for (int k = 0; k < 12; k++) { float a0 = 2 * Mathf.PI * k / 12f, a1 = 2 * Mathf.PI * (k + 1) / 12f; b.Cylinder(new Vector3(Mathf.Cos(a0) * 0.42f, Mathf.Sin(a0) * 0.42f, 0), new Vector3(Mathf.Cos(a1) * 0.42f, Mathf.Sin(a1) * 0.42f, 0), 0.03f, Cyan, 6); }
                    return true;
                case "outline": case "outline-off":   // the region's outline: a wire cube (dim and struck through when hidden)
                    WireCube(b, Vector3.zero, 0.5f, name == "outline" ? new Color(0.35f, 0.88f, 1f) : new Color(0.45f, 0.45f, 0.48f));
                    if (name == "outline-off") b.Cylinder(new Vector3(-0.42f, 0.42f, -0.3f), new Vector3(0.42f, -0.42f, -0.3f), 0.06f, new Color(1f, 0.3f, 0.25f), 6);
                    return true;
                case "labels": case "labels-off":   // callouts: a dot, a leader at 45 degrees then flat, a line of text
                {
                    var lc = name == "labels" ? new Color(1f, 0.87f, 0.4f) : new Color(0.5f, 0.5f, 0.53f);
                    b.Sphere(new Vector3(-0.32f, -0.28f, 0), Vector3.one * 0.07f, lc, 8, 5);
                    b.Cylinder(new Vector3(-0.32f, -0.28f, 0), new Vector3(-0.08f, -0.02f, 0), 0.03f, lc, 6); b.Cylinder(new Vector3(-0.08f, -0.02f, 0), new Vector3(0.05f, -0.02f, 0), 0.03f, lc, 6);
                    b.Box(new Vector3(0.22f, -0.02f, 0), new Vector3(0.3f, 0.1f, 0.06f), lc); b.Box(new Vector3(0.12f, 0.2f, 0), new Vector3(0.5f, 0.1f, 0.06f), lc);
                    if (name == "labels-off") b.Cylinder(new Vector3(-0.42f, 0.42f, -0.1f), new Vector3(0.42f, -0.42f, -0.1f), 0.06f, new Color(1f, 0.3f, 0.25f), 6);
                    return true;
                }
                // CELLULAR end
                case "play":  b.Quad(new Vector3(-0.25f, -0.35f, 0), new Vector3(0.35f, 0f, 0), new Vector3(0.35f, 0f, 0), new Vector3(-0.25f, 0.35f, 0), White); return true;
                case "pause": b.Box(new Vector3(-0.15f, 0, 0), new Vector3(0.16f, 0.7f, 0.1f), White); b.Box(new Vector3(0.15f, 0, 0), new Vector3(0.16f, 0.7f, 0.1f), White); return true;
                case "prev":
                    b.Box(new Vector3(-0.32f, 0, 0), new Vector3(0.1f, 0.6f, 0.1f), White);
                    b.Quad(new Vector3(0.3f, -0.3f, 0), new Vector3(0.3f, 0.3f, 0), new Vector3(-0.25f, 0f, 0), new Vector3(-0.25f, 0f, 0), White); return true;
                case "next":
                    b.Box(new Vector3(0.32f, 0, 0), new Vector3(0.1f, 0.6f, 0.1f), White);
                    b.Quad(new Vector3(-0.3f, -0.3f, 0), new Vector3(0.25f, 0f, 0), new Vector3(0.25f, 0f, 0), new Vector3(-0.3f, 0.3f, 0), White); return true;
                case "replay":
                    for (int k = 0; k < 7; k++)
                    {
                        float a0 = 0.6f + 4.6f * k / 7f, a1 = 0.6f + 4.6f * (k + 1) / 7f;
                        b.Cylinder(new Vector3(Mathf.Cos(a0) * 0.3f, Mathf.Sin(a0) * 0.3f, 0), new Vector3(Mathf.Cos(a1) * 0.3f, Mathf.Sin(a1) * 0.3f, 0), 0.05f, White, 6);
                    }
                    b.Quad(new Vector3(0.18f, 0.12f, 0), new Vector3(0.42f, 0.22f, 0), new Vector3(0.28f, 0.42f, 0), new Vector3(0.28f, 0.42f, 0), White);
                    return true;
                case "info":
                    b.Sphere(new Vector3(0, 0.3f, 0), Vector3.one * 0.08f, Cyan);
                    b.Box(new Vector3(0, -0.12f, 0), new Vector3(0.14f, 0.5f, 0.1f), Cyan);
                    return true;
                case "mic":   // a standard microphone: capsule, cradle, stand
                    b.Cylinder(new Vector3(0, -0.02f, 0), new Vector3(0, 0.26f, 0), 0.14f, White, 10);
                    b.Sphere(new Vector3(0, 0.26f, 0), Vector3.one * 0.14f, White, 10, 6);
                    b.Sphere(new Vector3(0, -0.02f, 0), Vector3.one * 0.14f, White, 10, 6);
                    for (int k = 0; k < 6; k++)
                    {
                        float a0 = Mathf.PI * (1f + k / 6f), a1 = Mathf.PI * (1f + (k + 1) / 6f);
                        b.Cylinder(new Vector3(Mathf.Cos(a0) * 0.24f, 0.05f + Mathf.Sin(a0) * 0.24f, 0), new Vector3(Mathf.Cos(a1) * 0.24f, 0.05f + Mathf.Sin(a1) * 0.24f, 0), 0.035f, Cyan, 6);
                    }
                    b.Cylinder(new Vector3(0, -0.19f, 0), new Vector3(0, -0.36f, 0), 0.035f, Cyan, 6);
                    b.Box(new Vector3(0, -0.38f, 0), new Vector3(0.3f, 0.05f, 0.1f), Cyan);
                    return true;
                case "keyboard":
                    b.Box(Vector3.zero, new Vector3(0.9f, 0.45f, 0.08f), new Color(0.35f, 0.38f, 0.42f));
                    for (int r = 0; r < 3; r++)
                        for (int k = 0; k < (r == 2 ? 1 : 6); k++)
                            b.Box(r == 2 ? new Vector3(0, -0.13f, -0.06f) : new Vector3(-0.33f + k * 0.132f, 0.13f - r * 0.12f, -0.06f),
                                  r == 2 ? new Vector3(0.5f, 0.08f, 0.04f) : new Vector3(0.1f, 0.08f, 0.04f), White);
                    return true;
                case "send":
                    b.Quad(new Vector3(-0.4f, -0.3f, 0), new Vector3(0.42f, 0f, 0), new Vector3(0.42f, 0f, 0), new Vector3(-0.4f, 0.3f, 0), new Color(0.45f, 1f, 0.6f));
                    b.Quad(new Vector3(-0.4f, -0.3f, -0.01f), new Vector3(-0.1f, 0f, -0.01f), new Vector3(-0.1f, 0f, -0.01f), new Vector3(-0.4f, 0.3f, -0.01f), new Color(0.2f, 0.6f, 0.3f));
                    return true;
                case "colour-sides":   // two colours only: left blue, right orange (round 4: not a flag)
                    b.Box(new Vector3(-0.2f, 0, 0), new Vector3(0.38f, 0.7f, 0.2f), new Color(0.0f, 0.45f, 0.7f));
                    b.Box(new Vector3(0.2f, 0, 0), new Vector3(0.38f, 0.7f, 0.2f), new Color(0.9f, 0.62f, 0.0f));
                    return true;
                case "ai":
                    b.Sphere(Vector3.zero, new Vector3(0.36f, 0.3f, 0.12f), new Color(0.75f, 0.6f, 1f));
                    b.Sphere(new Vector3(-0.12f, 0.03f, -0.1f), Vector3.one * 0.05f, Dark); b.Sphere(new Vector3(0.12f, 0.03f, -0.1f), Vector3.one * 0.05f, Dark);
                    return true;
            }
            return false;
        }

        static Material s_Mat;
        /// <summary>The one material every icon uses (unlit vertex colour, opaque, depth-tested).</summary>
        public static Material Material
        {
            get
            {
                if (s_Mat == null)
                {
                    var sh = Shader.Find("Anatomy/CubeIcon") ?? Shader.Find("Sprites/Default");
                    s_Mat = new Material(sh) { name = "Cube icons" };
                }
                return s_Mat;
            }
        }

        /// <summary>One icon as its own small mesh (for icons that switch, like the speaker).</summary>
        public static Mesh Single(string name, float size, Func<int, (Vector4[], Vector3[])> poly = null, bool centred = false)
            => Single(name, size, poly, centred, out _);

        public static Mesh Single(string name, float size, Func<int, (Vector4[], Vector3[])> poly, bool centred, out float radius)
        {
            var v = new List<Vector3>(); var c = new List<Color>(); var i = new List<int>();
            radius = 0f;
            if (!Append(name, Vector3.zero, size, v, c, i, poly, centred)) return null;
            // Keep rotating solids clear of the glass. The CPU vertex buffer is released on upload.
            if (centred)
            {
                foreach (var point in v) radius = Mathf.Max(radius, point.sqrMagnitude);
                radius = Mathf.Sqrt(radius);
            }
            var m = new Mesh { name = "Icon " + name };
            m.SetVertices(v); m.SetColors(c); m.SetTriangles(i, 0); m.RecalculateBounds(); m.UploadMeshData(true);
            return m;
        }
    }
}
