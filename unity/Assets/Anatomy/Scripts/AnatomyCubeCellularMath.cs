using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// CELLULAR (0.3.0): the small tools of the Krebs-cycle zoom (krebs/site/app.html is the reference).
    ///
    /// The film works in its own frame, the one its data is in (glTF: +Y up, the body faces +Z, the body's right is -X,
    /// RIGHT-handed; metres at the body, micrometres in the tissue, nanometres in the mitochondrion). Nothing is mirrored
    /// on the way in: proteins are chiral and the right thigh is the body's right. The one change of handedness happens
    /// in view space (film "toward the viewer" becomes Unity "-forward of the box"), which keeps right, up and near where
    /// they are for the eye.
    ///
    /// The chain from nanometres to the body is kept in doubles (a float has 7 digits; a molecule 0.6 m from the body's
    /// origin needs 10), and only the product "level -> specimen box" is handed to the GPU as floats: the floating origin
    /// of DESIGN.md 0.1.
    /// </summary>
    public struct CellV3
    {
        public double x, y, z;
        public CellV3(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
        public static CellV3 operator +(CellV3 a, CellV3 b) => new CellV3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static CellV3 operator -(CellV3 a, CellV3 b) => new CellV3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static CellV3 operator *(CellV3 a, double s) => new CellV3(a.x * s, a.y * s, a.z * s);
        public static double Dot(CellV3 a, CellV3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static CellV3 Cross(CellV3 a, CellV3 b) => new CellV3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        public double Length => Math.Sqrt(Dot(this, this));
        public CellV3 Normalized { get { double l = Length; return l > 1e-300 ? this * (1.0 / l) : new CellV3(0, 0, 1); } }
        public static CellV3 Lerp(CellV3 a, CellV3 b, double t) => a + (b - a) * t;
        public Vector3 ToVector3() => new Vector3((float)x, (float)y, (float)z);
        public static CellV3 From(Vector3 v) => new CellV3(v.x, v.y, v.z);
    }

    /// <summary>An affine transform in doubles: columns X, Y, Z (rotation times scale) and the translation T.</summary>
    public struct CellM4
    {
        public CellV3 X, Y, Z, T;
        public static CellM4 Identity => new CellM4 { X = new CellV3(1, 0, 0), Y = new CellV3(0, 1, 0), Z = new CellV3(0, 0, 1) };
        public static CellM4 Basis(CellV3 pos, CellV3 x, CellV3 y, CellV3 z, double scale) => new CellM4 { X = x * scale, Y = y * scale, Z = z * scale, T = pos };
        public static CellM4 Translate(double x, double y, double z) { var m = Identity; m.T = new CellV3(x, y, z); return m; }
        public static CellM4 Scale(double s) => new CellM4 { X = new CellV3(s, 0, 0), Y = new CellV3(0, s, 0), Z = new CellV3(0, 0, s) };
        public CellV3 Dir(CellV3 v) => X * v.x + Y * v.y + Z * v.z;
        public CellV3 Point(CellV3 p) => Dir(p) + T;
        public static CellM4 operator *(CellM4 a, CellM4 b) => new CellM4 { X = a.Dir(b.X), Y = a.Dir(b.Y), Z = a.Dir(b.Z), T = a.Point(b.T) };
        /// <summary>The uniform scale (length of the X column).</summary>
        public double UniformScale => X.Length;
    }

    /// <summary>The page's random generator (mulberry32), so a seed lays things out here as it does on the page.</summary>
    public sealed class CellRng
    {
        uint m_A;
        public CellRng(int seed) { m_A = (uint)seed; }
        public double Next()
        {
            unchecked
            {
                m_A += 0x6D2B79F5u;
                uint t = (m_A ^ (m_A >> 15)) * (1u | m_A);
                t = (t + ((t ^ (t >> 7)) * (61u | t))) ^ t;
                return (t ^ (t >> 14)) / 4294967296.0;
            }
        }
        public float F() => (float)Next();
        public float Gauss() => (float)(Math.Sqrt(-2.0 * Math.Log(Next() + 1e-12)) * Math.Cos(6.2832 * Next()));
    }

    /// <summary>A small JSON reader (objects, arrays, strings, numbers, true / false / null) for the film's data files:
    /// nested arrays of numbers are beyond JsonUtility, and nothing here needs reflection (IL2CPP-safe).</summary>
    public static class CellJson
    {
        public static object Parse(string s) { int i = 0; var v = Value(s, ref i); return v; }
        public static Dictionary<string, object> Obj(object o) => (Dictionary<string, object>)o;
        public static List<object> Arr(object o) => (List<object>)o;
        public static double Num(object o) => o is double d ? d : 0.0;
        public static float F(object o) => (float)Num(o);
        public static string Str(object o) => o as string ?? (o == null ? "" : Convert.ToString(o, CultureInfo.InvariantCulture));
        public static object Get(object o, string key) => o is Dictionary<string, object> d && d.TryGetValue(key, out var v) ? v : null;

        static void Ws(string s, ref int i) { while (i < s.Length && (s[i] == ' ' || s[i] == '\n' || s[i] == '\r' || s[i] == '\t')) i++; }
        static object Value(string s, ref int i)
        {
            Ws(s, ref i);
            if (i >= s.Length) throw new FormatException("json: unexpected end");
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>(); i++; Ws(s, ref i);
                if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    Ws(s, ref i); string k = String(s, ref i); Ws(s, ref i);
                    if (s[i] != ':') throw new FormatException("json: ':' expected at " + i);
                    i++; d[k] = Value(s, ref i); Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return d; }
                    throw new FormatException("json: ',' or '}' expected at " + i);
                }
            }
            if (c == '[')
            {
                var a = new List<object>(); i++; Ws(s, ref i);
                if (s[i] == ']') { i++; return a; }
                while (true)
                {
                    a.Add(Value(s, ref i)); Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return a; }
                    throw new FormatException("json: ',' or ']' expected at " + i);
                }
            }
            if (c == '"') return String(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int j = i;
            while (j < s.Length && (char.IsDigit(s[j]) || s[j] == '-' || s[j] == '+' || s[j] == '.' || s[j] == 'e' || s[j] == 'E')) j++;
            double v = double.Parse(s.Substring(i, j - i), NumberStyles.Float, CultureInfo.InvariantCulture);
            i = j; return v;
        }
        static string String(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException("json: string expected at " + i);
            var b = new StringBuilder(); i++;
            while (s[i] != '"')
            {
                char c = s[i++];
                if (c != '\\') { b.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case 'n': b.Append('\n'); break;
                    case 't': b.Append('\t'); break;
                    case 'r': b.Append('\r'); break;
                    case 'b': b.Append('\b'); break;
                    case 'f': b.Append('\f'); break;
                    case 'u': b.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                    default: b.Append(e); break;
                }
            }
            i++; return b.ToString();
        }
    }

    /// <summary>The film's own primitives, in the film's frame (see CellV3): built once, drawn instanced.</summary>
    public static class CellMesh
    {
        public sealed class B
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Vector3> N = new List<Vector3>();
            public readonly List<Vector2> UV = new List<Vector2>();
            public readonly List<Color32> C = new List<Color32>();
            public readonly List<int> I = new List<int>();
            public bool Colours;
            public Color32 Paint = new Color32(255, 255, 255, 255);
            public int Add(Vector3 p, Vector3 n, Vector2 uv) { V.Add(p); N.Add(n); UV.Add(uv); if (Colours) C.Add(Paint); return V.Count - 1; }
            public void Tri(int a, int b, int c) { I.Add(a); I.Add(b); I.Add(c); }
            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                if (V.Count > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(V); m.SetNormals(N); m.SetUVs(0, UV);
                if (Colours) m.SetColors(C);
                m.SetTriangles(I, 0, true);
                return m;
            }
        }

        /// <summary>A cylinder along Z, centred, radius r, length len; v runs 0..1 along it. Open = no end caps.</summary>
        public static void CylinderZ(B b, float r, float len, int seg, bool open, Vector3 at = default)
        {
            int k0 = b.V.Count;
            for (int i = 0; i <= seg; i++)
            {
                float a = 2f * Mathf.PI * i / seg; var n = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                b.Add(at + n * r + new Vector3(0, 0, -len / 2), n, new Vector2((float)i / seg, 0f));
                b.Add(at + n * r + new Vector3(0, 0, len / 2), n, new Vector2((float)i / seg, 1f));
            }
            for (int i = 0; i < seg; i++) { int a = k0 + 2 * i; b.Tri(a, a + 2, a + 1); b.Tri(a + 1, a + 2, a + 3); }
            if (open) return;
            for (int s = -1; s <= 1; s += 2)
            {
                var n = new Vector3(0, 0, s); int c = b.Add(at + new Vector3(0, 0, s * len / 2), n, new Vector2(0.5f, 0.5f)); int r0 = b.V.Count;
                for (int i = 0; i <= seg; i++) { float a = 2f * Mathf.PI * i / seg; b.Add(at + new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, s * len / 2), n, new Vector2(0.5f + 0.5f * Mathf.Cos(a), 0.5f + 0.5f * Mathf.Sin(a))); }
                for (int i = 0; i < seg; i++) { if (s > 0) b.Tri(c, r0 + i, r0 + i + 1); else b.Tri(c, r0 + i + 1, r0 + i); }
            }
        }

        // A discocyte about the Z axis. Sample the Evans–Fung meridian at the
        // centre, thick rim and equator, scaled to the film's 2.3 µm thickness.
        public static void RedCell(B b, float diameter)
        {
            const int sectors = 16;
            float radius = diameter * 0.5f;
            int pole = b.Add(new Vector3(0, 0, 0.36f), Vector3.forward, Vector2.zero);
            float[] rings = { 0.40f, 0.70f, 0.92f, 1f, 0.92f, 0.70f, 0.40f };
            for (int i = 0; i < rings.Length; i++)
            {
                float r = rings[i], r2 = r * r;
                float c = Mathf.Sqrt(1f - r2), sign = i <= 3 ? 1f : -1f;
                float p = 0.81f + r2 * (7.83f - 4.39f * r2);
                float z = 0.445f * c * p;
                // Radial and axial normal components, multiplied by c to stay finite at the equator.
                float nr = 0.445f * (r * p - 2f * r * c * c * (7.83f - 8.78f * r2));
                int start = b.V.Count;
                for (int j = 0; j < sectors; j++)
                {
                    float a = 2f * Mathf.PI * j / sectors;
                    var radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
                    var normal = (radial * nr + Vector3.forward * (sign * radius * c)).normalized;
                    b.Add(radial * (radius * r) + Vector3.forward * (sign * z), normal, Vector2.zero);
                    int next = (j + 1) % sectors;
                    if (i == 0) b.Tri(pole, start + j, start + next);
                    else
                    {
                        b.Tri(start - sectors + j, start + j, start + next);
                        b.Tri(start - sectors + j, start + next, start - sectors + next);
                    }
                }
            }
            int last = b.V.Count - sectors;
            int bottom = b.Add(new Vector3(0, 0, -0.36f), Vector3.back, Vector2.zero);
            for (int j = 0; j < sectors; j++) b.Tri(last + j, bottom, last + (j + 1) % sectors);
        }

        /// <summary>An ellipsoid (radii r) at c.</summary>
        public static void Sphere(B b, Vector3 c, Vector3 r, int seg, int rings)
        {
            int k0 = b.V.Count;
            for (int i = 0; i <= rings; i++)
                for (int j = 0; j <= seg; j++)
                {
                    float a = Mathf.PI * i / rings - Mathf.PI / 2, t = 2f * Mathf.PI * j / seg;
                    var n = new Vector3(Mathf.Cos(a) * Mathf.Cos(t), Mathf.Sin(a), Mathf.Cos(a) * Mathf.Sin(t));
                    var nn = new Vector3(n.x / Mathf.Max(r.x, 1e-9f), n.y / Mathf.Max(r.y, 1e-9f), n.z / Mathf.Max(r.z, 1e-9f)).normalized;
                    b.Add(c + Vector3.Scale(n, r), nn, new Vector2((float)j / seg, (float)i / rings));
                }
            for (int i = 0; i < rings; i++)
                for (int j = 0; j < seg; j++)
                {
                    int a = k0 + i * (seg + 1) + j, d = a + seg + 1;
                    b.Tri(a, d, a + 1); b.Tri(a + 1, d, d + 1);
                }
        }

        /// <summary>A capsule along the given axis (0 X, 1 Y, 2 Z): radius r, straight part len (total len + 2 r).</summary>
        public static void Capsule(B b, float r, float len, int seg, int rings, int axis)
        {
            int k0 = b.V.Count;
            int half = Mathf.Max(2, rings / 2);
            for (int i = 0; i <= 2 * half + 1; i++)
            {
                // two hemispheres with the straight part between: ring i <= half is the lower cap, above is the upper
                bool up = i > half; int ii = up ? i - 1 : i;
                float a = Mathf.PI * ii / (2 * half) - Mathf.PI / 2;
                float y = Mathf.Sin(a) * r + (up ? len / 2 : -len / 2), rr = Mathf.Cos(a) * r;
                for (int j = 0; j <= seg; j++)
                {
                    float t = 2f * Mathf.PI * j / seg;
                    var n = new Vector3(Mathf.Cos(a) * Mathf.Cos(t), Mathf.Sin(a), Mathf.Cos(a) * Mathf.Sin(t));
                    var p = new Vector3(rr * Mathf.Cos(t), y, rr * Mathf.Sin(t));
                    if (axis == 0) { p = new Vector3(p.y, p.z, p.x); n = new Vector3(n.y, n.z, n.x); }
                    else if (axis == 2) { p = new Vector3(p.z, p.x, p.y); n = new Vector3(n.z, n.x, n.y); }
                    b.Add(p, n, new Vector2((float)j / seg, (float)i / (2 * half + 1)));
                }
            }
            for (int i = 0; i < 2 * half + 1; i++)
                for (int j = 0; j < seg; j++)
                {
                    int a = k0 + i * (seg + 1) + j, d = a + seg + 1;
                    b.Tri(a, d, a + 1); b.Tri(a + 1, d, d + 1);
                }
        }

        public static void Box(B b, Vector3 c, Vector3 size)
        {
            Vector3 h = size * 0.5f;
            for (int ax = 0; ax < 3; ax++)
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 n = Vector3.zero; n[ax] = s;
                    Vector3 u = Vector3.zero; u[(ax + 1) % 3] = 1; Vector3 w = Vector3.zero; w[(ax + 2) % 3] = 1;
                    int k = b.V.Count;
                    for (int q = 0; q < 4; q++)
                    {
                        float su = (q == 1 || q == 2) ? 1 : -1, sw = q >= 2 ? 1 : -1;
                        b.Add(c + Vector3.Scale(h, n + u * su + w * sw), n, new Vector2(su * 0.5f + 0.5f, sw * 0.5f + 0.5f));
                    }
                    b.Tri(k, k + 1, k + 2); b.Tri(k, k + 2, k + 3);
                }
        }

        static readonly float IcoT = (1f + Mathf.Sqrt(5f)) / 2f;
        static readonly Vector3[] IcoV =
        {
            new Vector3(-1, IcoT, 0), new Vector3(1, IcoT, 0), new Vector3(-1, -IcoT, 0), new Vector3(1, -IcoT, 0),
            new Vector3(0, -1, IcoT), new Vector3(0, 1, IcoT), new Vector3(0, -1, -IcoT), new Vector3(0, 1, -IcoT),
            new Vector3(IcoT, 0, -1), new Vector3(IcoT, 0, 1), new Vector3(-IcoT, 0, -1), new Vector3(-IcoT, 0, 1),
        };
        static readonly int[] IcoI = { 0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8, 3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1 };

        /// <summary>An icosahedron (detail 0) or its once-subdivided sphere (detail 1), flat or smooth shaded.</summary>
        public static void Ico(B b, Vector3 c, float r, int detail, bool smooth)
        {
            var tris = new List<Vector3>();
            for (int i = 0; i < IcoI.Length; i += 3)
            {
                Vector3 p0 = IcoV[IcoI[i]].normalized, p1 = IcoV[IcoI[i + 1]].normalized, p2 = IcoV[IcoI[i + 2]].normalized;
                if (detail <= 0) { tris.Add(p0); tris.Add(p1); tris.Add(p2); continue; }
                Vector3 a = (p0 + p1).normalized, d = (p1 + p2).normalized, e = (p2 + p0).normalized;
                tris.Add(p0); tris.Add(a); tris.Add(e); tris.Add(a); tris.Add(p1); tris.Add(d);
                tris.Add(e); tris.Add(d); tris.Add(p2); tris.Add(a); tris.Add(d); tris.Add(e);
            }
            for (int i = 0; i < tris.Count; i += 3)
            {
                Vector3 fn = ((tris[i] + tris[i + 1] + tris[i + 2]) / 3f).normalized;
                int k = b.V.Count;
                for (int q = 0; q < 3; q++) b.Add(c + tris[i + q] * r, smooth ? tris[i + q] : fn, Vector2.zero);
                b.Tri(k, k + 1, k + 2);
            }
        }

        /// <summary>A cone or frustum from p0 (radius r0) to p1 (radius r1), closed at both ends.</summary>
        public static void Frustum(B b, Vector3 p0, Vector3 p1, float r0, float r1, int seg)
        {
            Vector3 d = p1 - p0; float len = d.magnitude; if (len < 1e-9f) return; d /= len;
            Vector3 u = Vector3.Cross(d, Mathf.Abs(d.y) < 0.9f ? Vector3.up : Vector3.right).normalized, w = Vector3.Cross(d, u);
            float slope = (r0 - r1) / len; int k0 = b.V.Count;
            for (int i = 0; i <= seg; i++)
            {
                float a = 2f * Mathf.PI * i / seg; Vector3 rad = u * Mathf.Cos(a) + w * Mathf.Sin(a), n = (rad + d * slope).normalized;
                b.Add(p0 + rad * r0, n, Vector2.zero); b.Add(p1 + rad * r1, n, Vector2.zero);
            }
            for (int i = 0; i < seg; i++) { int a = k0 + 2 * i; b.Tri(a, a + 2, a + 1); b.Tri(a + 1, a + 2, a + 3); }
            foreach (var (p, r, n) in new[] { (p0, r0, -d), (p1, r1, d) })
            {
                if (r < 1e-6f) continue;
                int c = b.Add(p, n, Vector2.zero), r0i = b.V.Count;
                for (int i = 0; i <= seg; i++) { float a = 2f * Mathf.PI * i / seg; b.Add(p + (u * Mathf.Cos(a) + w * Mathf.Sin(a)) * r, n, Vector2.zero); }
                for (int i = 0; i < seg; i++) b.Tri(c, r0i + i, r0i + i + 1);
            }
        }

        /// <summary>An arc of a ring as a tube (angles in radians, in the XY plane about c).</summary>
        public static void Arc(B b, Vector3 c, float radius, float a0, float a1, float tube, int steps)
        {
            for (int i = 0; i < steps; i++)
            {
                float t0 = Mathf.Lerp(a0, a1, (float)i / steps), t1 = Mathf.Lerp(a0, a1, (float)(i + 1) / steps);
                Frustum(b, c + new Vector3(Mathf.Cos(t0), Mathf.Sin(t0), 0) * radius, c + new Vector3(Mathf.Cos(t1), Mathf.Sin(t1), 0) * radius, tube, tube, 6);
            }
        }

        /// <summary>A thin bond between two points (an open tube, sides only).</summary>
        public static void Tube(B b, Vector3 p0, Vector3 p1, float r, int seg)
        {
            Vector3 d = (p1 - p0); float len = d.magnitude; if (len < 1e-9f) return; d /= len;
            Vector3 u = Vector3.Cross(d, Mathf.Abs(d.y) < 0.9f ? Vector3.up : Vector3.right).normalized, w = Vector3.Cross(d, u);
            int k0 = b.V.Count;
            for (int i = 0; i <= seg; i++)
            {
                float a = 2f * Mathf.PI * i / seg; Vector3 n = u * Mathf.Cos(a) + w * Mathf.Sin(a);
                b.Add(p0 + n * r, n, Vector2.zero); b.Add(p1 + n * r, n, Vector2.zero);
            }
            for (int i = 0; i < seg; i++) { int a = k0 + 2 * i; b.Tri(a, a + 2, a + 1); b.Tri(a + 1, a + 2, a + 3); }
        }

        /// <summary>A flat polygon in the plane z = z0, triangulated by ear clipping (the muscle's real cross-section outline).
        /// uv = xy * uvScale.</summary>
        public static void Polygon(B b, IList<Vector2> pts, float z0, Vector2 uvScale)
        {
            int n = pts.Count; if (n < 3) return;
            double area = 0; for (int i = 0; i < n; i++) { var p = pts[i]; var q = pts[(i + 1) % n]; area += (double)p.x * q.y - (double)q.x * p.y; }
            var idx = new List<int>(n); for (int i = 0; i < n; i++) idx.Add(area >= 0 ? i : n - 1 - i);   // counter-clockwise
            int k0 = b.V.Count;
            for (int i = 0; i < n; i++) b.Add(new Vector3(pts[i].x, pts[i].y, z0), new Vector3(0, 0, 1), new Vector2(pts[i].x * uvScale.x, pts[i].y * uvScale.y));
            int guard = 0;
            while (idx.Count > 3 && guard++ < 100000)
            {
                bool cut = false;
                for (int i = 0; i < idx.Count; i++)
                {
                    int ia = idx[(i + idx.Count - 1) % idx.Count], ib = idx[i], ic = idx[(i + 1) % idx.Count];
                    Vector2 a = pts[ia], bb = pts[ib], c = pts[ic];
                    if (Cross2(bb - a, c - bb) <= 0f) continue;   // reflex
                    bool inside = false;
                    for (int j = 0; j < idx.Count && !inside; j++)
                    {
                        int ip = idx[j]; if (ip == ia || ip == ib || ip == ic) continue;
                        Vector2 p = pts[ip];
                        if (Cross2(bb - a, p - a) >= 0f && Cross2(c - bb, p - bb) >= 0f && Cross2(a - c, p - c) >= 0f) inside = true;
                    }
                    if (inside) continue;
                    b.Tri(k0 + ia, k0 + ib, k0 + ic); idx.RemoveAt(i); cut = true; break;
                }
                if (!cut) { idx.RemoveAt(0); }   // degenerate: drop a point rather than loop
            }
            if (idx.Count == 3) b.Tri(k0 + idx[0], k0 + idx[1], k0 + idx[2]);
        }
        static float Cross2(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        /// <summary>Area of the triangles of a mesh that lie in a plane z = const (for the audit of the muscle cross-section).</summary>
        public static double Area(Mesh m)
        {
            var v = m.vertices; var t = m.triangles; double a = 0;
            for (int i = 0; i < t.Length; i += 3) a += Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).magnitude * 0.5;
            return a;
        }
    }
}
