using System;
using System.Collections.Generic;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// The fascicle level drawn as ONE opaque layer (0.2.65). Owner's headset reading of 0.2.64 (Krebs at the fascicles, leaning in):
    /// 52 FPS, app GPU 17-18 ms at 97 % busy with only 127k triangles - the cost is per pixel: hundreds of thin fibre prisms, each
    /// a set of long thin triangles, under 4x MSAA every one of their edges and every 2x2 quad they touch is paid for, in both eyes,
    /// plus the translucent perimysium sheets blended over them. Owner: "a very simple polygon with lines ... update this graphic".
    ///
    /// Now each fascicle is one closed opaque prism of modest tessellation (its fibres' outline, plus the perimysium), and the fibres
    /// are drawn by the SHADER: a signed-distance map of every fibre's real cross-section (the same fibres, same places, same sizes)
    /// in the tissue frame's xy, read where a surface is - on a fascicle's end the cross-sections with their endomysium, on its
    /// side the fibres running along it (the map read just inside the wall), and the perimysium as the wall's pale rim. Where the
    /// view region cuts into a fascicle, one more draw - the region's own faces (FibCap) - shows the cut: the same map read on the
    /// region's surface, only where it lies in the tissue (the fibre we enter is left open there: it is still its own draw, cut
    /// and hollow as before). -cellFasciclesOld draws the fibres as before.
    ///
    /// Generic: it works on whatever opaque mesh of the tissue level is made of many parts that run along the level's z (the
    /// fibre axis by the films' convention) - the Krebs film's own fibres and the four data films' fibre bundles alike.
    /// </summary>
    public sealed partial class CellularFilm
    {
        /// <summary>The fibres as geometry (0.2.64), the default (owner, 26 Nov 2026 evening: "the problem is not fascicles at all" -
        /// keep their look). -cellFasciclesNew: the bodies drawn here, for comparison and the owner's choice.</summary>
        public static bool FasciclesOld = true;

        // ---- light stand-ins for the live LOD (0.2.65), made at film load --------------------------------------------------------
        static readonly Dictionary<Mesh, Mesh> s_LodProxy = new Dictionary<Mesh, Mesh>();
        /// <summary>Triangles of a stand-in (a 6 x 2 ellipsoid filling the mesh's bounds); meshes with up to twice this are not given one.</summary>
        public const int LodProxyTris = 24;
        /// <summary>The stand-in made at load (null: none - the mesh is drawn whole at every size).</summary>
        public static Mesh LodProxyOf(Mesh m) => m != null && s_LodProxy.TryGetValue(m, out var p) ? p : null;
        /// <summary>Makes the stand-ins of every instanced small thing of the film (the same vertex layout as its mesh: the same pipelines).</summary>
        public void MakeLodProxies()
        {
            foreach (var d in Draws)
            {
                if (d.Count < 2 && (d.Local == null || d.Local.Length < 2) || d.NoCull || d.Lattice != null) continue;
                foreach (var m in new[] { d.Mesh, d.Thin }) if (m != null && !s_LodProxy.ContainsKey(m)) s_LodProxy[m] = MakeProxy(m);
            }
        }
        static Mesh MakeProxy(Mesh m)
        {
            if (!m.isReadable || m.subMeshCount != 1 || m.GetIndexCount(0) / 3 <= 2 * LodProxyTris) return null;
            var b = m.bounds; bool col = m.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color);
            bool uv1 = m.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1), uv2 = m.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord2);
            Color32 c = new Color32(255, 255, 255, 255);
            if (col) { var cs = m.colors32; long r = 0, g = 0, bl = 0; foreach (var x in cs) { r += x.r; g += x.g; bl += x.b; } int n = Math.Max(1, cs.Length); c = new Color32((byte)(r / n), (byte)(g / n), (byte)(bl / n), 255); }
            // the thin axis of the bounds is the ellipsoid's pole (a red cell: a flat disc seen as a flat lens)
            int pole = b.extents.x < b.extents.y ? (b.extents.x < b.extents.z ? 0 : 2) : (b.extents.y < b.extents.z ? 1 : 2);
            const int seg = 6, ring = 2; var V = new List<Vector3>(); var N = new List<Vector3>(); var U = new List<Vector2>(); var I = new List<int>();
            for (int j = 0; j <= ring; j++)
                for (int i = 0; i <= seg; i++)
                {
                    float th = Mathf.PI * j / ring, ph = 2f * Mathf.PI * i / seg; var u0 = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                    var u = pole == 1 ? u0 : pole == 0 ? new Vector3(u0.y, u0.x, u0.z) : new Vector3(u0.x, u0.z, u0.y);
                    V.Add(b.center + Vector3.Scale(u, b.extents));
                    N.Add(new Vector3(u.x / Mathf.Max(1e-6f, b.extents.x), u.y / Mathf.Max(1e-6f, b.extents.y), u.z / Mathf.Max(1e-6f, b.extents.z)).normalized); U.Add(new Vector2((float)i / seg, (float)j / ring));
                }
            for (int j = 0; j < ring; j++) for (int i = 0; i < seg; i++) { int a = j * (seg + 1) + i, d2 = a + seg + 1; I.Add(a); I.Add(d2); I.Add(a + 1); I.Add(a + 1); I.Add(d2); I.Add(d2 + 1); }
            var p = new Mesh { name = m.name + " (light stand-in)" }; p.SetVertices(V); p.SetNormals(N); p.SetUVs(0, U);
            if (col) { var cc = new Color32[V.Count]; for (int i = 0; i < cc.Length; i++) cc[i] = c; p.colors32 = cc; }
            var z = new List<Vector4>(new Vector4[V.Count]); if (uv1) p.SetUVs(1, z); if (uv2) p.SetUVs(2, z);
            p.SetTriangles(I, 0, true);
            return p;
        }

        public sealed class FibreMap
        {
            public Texture2D Tex; public Vector4 ST;               // level xy -> map uv
            public float Range, CapRange, Endo, Limit, Inset, HalfZ, MidZ, RMed;
            public Color Fibre, Endomysium = Hex(0xc99a92), Perimysium = Hex(0xf3e6d8), Capillary = Hex(0xc0151f);
            public int Fibres, Fascicles, Size; public double Ms;
            /// <summary>Each fascicle body's outline (convex, ccw, level units) with its edges, and its ends along z: the cut faces are
            /// the view region's faces clipped to these, made on the CPU whenever the view changes (no discard in the shader).</summary>
            public readonly List<Vector2[]> Hulls = new List<Vector2[]>(); public readonly List<Vector4[]> Edges = new List<Vector4[]>(); public readonly List<Vector2> Ends = new List<Vector2>();
            public readonly List<Vector4> Boxes = new List<Vector4>();   // (xy min, xy max of each outline)
        }
        /// <summary>The film's fibre map (null: no fascicle level was turned into bodies).</summary>
        public FibreMap Fib;
        public Draw FibBodyDraw, FibCapDraw;

        sealed class FibPart { public List<Vector2> Hull; public HullE E; public Vector2 C; public float R, Z0, Z1; public Color Col; public int Src, Group = -1; public float Gap = float.MaxValue; }

        static List<Vector2> Hull2(List<Vector2> p)
        {
            p.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            var h = new List<Vector2>(p.Count + 1);
            float Cr(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
            for (int i = 0; i < p.Count; i++) { while (h.Count >= 2 && Cr(h[h.Count - 2], h[h.Count - 1], p[i]) <= 0f) h.RemoveAt(h.Count - 1); h.Add(p[i]); }
            for (int i = p.Count - 2, t = h.Count + 1; i >= 0; i--) { while (h.Count >= t && Cr(h[h.Count - 2], h[h.Count - 1], p[i]) <= 0f) h.RemoveAt(h.Count - 1); h.Add(p[i]); }
            if (h.Count > 1) h.RemoveAt(h.Count - 1);
            return h;   // counter-clockwise
        }

        /// <summary>Signed distance to a convex counter-clockwise polygon (the largest of its edges' half-plane distances: exact inside
        /// and along the edges, slightly short only off its corners).</summary>
        static float HullSd(List<Vector2> h, Vector2 p)
        {
            float m = float.MinValue;
            for (int i = 0; i < h.Count; i++)
            {
                Vector2 a = h[i], b = h[(i + 1) % h.Count], e = b - a; float l = e.magnitude; if (l < 1e-6f) continue;
                float d = ((p.x - a.x) * e.y - (p.y - a.y) * e.x) / l;   // (ccw: outward normal (e.y, -e.x))
                if (d > m) m = d;
            }
            return m;
        }

        /// <summary>A hull's edges as unit outward normals and offsets (made once: the distance is then one multiply-add per edge).</summary>
        sealed class HullE
        {
            public float[] Nx, Ny, C;
            public HullE(List<Vector2> h)
            {
                var nx = new List<float>(); var ny = new List<float>(); var c = new List<float>();
                for (int i = 0; i < h.Count; i++)
                {
                    Vector2 a = h[i], b = h[(i + 1) % h.Count], e = b - a; float l = e.magnitude; if (l < 1e-6f) continue;
                    float x = e.y / l, y = -e.x / l; nx.Add(x); ny.Add(y); c.Add(x * a.x + y * a.y);
                }
                Nx = nx.ToArray(); Ny = ny.ToArray(); C = c.ToArray();
            }
            public float Sd(float px, float py) { float m = float.MinValue; for (int i = 0; i < Nx.Length; i++) { float d = Nx[i] * px + Ny[i] * py - C[i]; if (d > m) m = d; } return m; }
        }

        static float HullArea(List<Vector2> h) { double a = 0; for (int i = 0; i < h.Count; i++) { var u = h[i]; var v = h[(i + 1) % h.Count]; a += (double)u.x * v.y - (double)v.x * u.y; } return (float)Math.Abs(a) * 0.5f; }

        /// <summary>The parts of one mesh (vertices joined by shared welded positions), in level units.</summary>
        static List<(List<Vector3> pts, Color col)> MeshParts(Mesh m, Matrix4x4 local, Color tint)
        {
            var v = m.vertices; var t = m.triangles; var cols = m.colors32; bool vc = cols != null && cols.Length == v.Length;
            var w = new Vector3[v.Length]; for (int i = 0; i < v.Length; i++) w[i] = local.MultiplyPoint3x4(v[i]);
            var b = m.bounds; float span = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)), q = Mathf.Max(1e-9f, span / 2000000f);
            var weld = new Dictionary<long, int>(v.Length); var wid = new int[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                long ix = (long)Math.Round((v[i].x - b.min.x) / q), iy = (long)Math.Round((v[i].y - b.min.y) / q), iz = (long)Math.Round((v[i].z - b.min.z) / q);
                long key = ix << 42 | iy << 21 | iz;
                if (!weld.TryGetValue(key, out wid[i])) weld[key] = wid[i] = weld.Count;
            }
            var par = new int[weld.Count]; for (int i = 0; i < par.Length; i++) par[i] = i;
            int Find(int x) { while (par[x] != x) { par[x] = par[par[x]]; x = par[x]; } return x; }
            for (int f = 0; f + 2 < t.Length; f += 3)
            {
                int a = Find(wid[t[f]]), c = Find(wid[t[f + 1]]), d = Find(wid[t[f + 2]]);
                if (a != c) par[c] = a; d = Find(d); a = Find(a); if (a != d) par[d] = a;
            }
            var idx = new Dictionary<int, int>(); var o = new List<(List<Vector3>, Color)>(); var seen = new bool[weld.Count]; var sum = new List<Vector4>();
            for (int i = 0; i < v.Length; i++)
            {
                int r = Find(wid[i]);
                if (!idx.TryGetValue(r, out int k)) { idx[r] = k = o.Count; o.Add((new List<Vector3>(), tint)); sum.Add(Vector4.zero); }
                if (!seen[wid[i]]) { seen[wid[i]] = true; o[k].Item1.Add(w[i]); }
                if (vc) { Color c = cols[i]; sum[k] += new Vector4(c.r, c.g, c.b, 1f); }
            }
            if (vc) for (int k = 0; k < o.Count; k++) { var s = sum[k]; if (s.w > 0) o[k] = (o[k].Item1, new Color(tint.r * s.x / s.w, tint.g * s.y / s.w, tint.b * s.z / s.w, 1f)); }
            return o;
        }

        /// <summary>A closed prism along z over a convex ccw outline, wound so that its signed volume is positive (outward = Unity's
        /// front faces in the mesh's own space, as the packed bundles are wound). Caps in a zig-zag strip: no thin fan slivers.</summary>
        static void FibPrism(CellMesh.B b, List<Vector2> o, float z0, float z1)
        {
            int n = o.Count, k0 = b.V.Count, start = b.I.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 e0 = (o[i] - o[(i + n - 1) % n]).normalized, e1 = (o[(i + 1) % n] - o[i]).normalized, nn = new Vector2(e0.y + e1.y, -(e0.x + e1.x)).normalized;
                b.Add(new Vector3(o[i].x, o[i].y, z0), new Vector3(nn.x, nn.y, 0), Vector2.zero); b.Add(new Vector3(o[i].x, o[i].y, z1), new Vector3(nn.x, nn.y, 0), Vector2.zero);
            }
            for (int i = 0; i < n; i++) { int a = k0 + 2 * i, d = k0 + 2 * ((i + 1) % n); b.Tri(a, d, a + 1); b.Tri(a + 1, d, d + 1); }
            for (int s = 0; s < 2; s++)
            {
                float z = s == 0 ? z0 : z1; var nz = new Vector3(0, 0, s == 0 ? -1 : 1); int r0 = b.V.Count;
                for (int i = 0; i < n; i++) b.Add(new Vector3(o[i].x, o[i].y, z), nz, Vector2.zero);
                int lo = 0, hi = n - 1; bool left = true;
                while (hi - lo >= 2)
                {
                    if (left) { b.Tri(r0 + lo, r0 + lo + 1, r0 + hi); lo++; } else { b.Tri(r0 + lo, r0 + hi - 1, r0 + hi); hi--; }
                    left = !left;
                }
            }
            // outward: the signed volume must be positive; each face set is turned to agree (side by its normal, caps by z)
            var V = b.V; var I = b.I;
            for (int f = start; f < I.Count; f += 3)
            {
                Vector3 a = V[I[f]], c = V[I[f + 1]], d = V[I[f + 2]], nrm = Vector3.Cross(c - a, d - a);
                Vector3 want = b.N[I[f]] + b.N[I[f + 1]] + b.N[I[f + 2]];
                if (Vector3.Dot(nrm, want) < 0f) { int x = I[f + 1]; I[f + 1] = I[f + 2]; I[f + 2] = x; }
            }
        }

        /// <summary>The view region's cut faces: a cube of half 0.5 (the region's unit cube) with one face per side, outward normals.</summary>
        static Mesh FibCapMesh()
        {
            var b = new CellMesh.B(); const float h = 0.4999f;
            for (int ax = 0; ax < 3; ax++)
                for (int s = -1; s <= 1; s += 2)
                {
                    var n = Vector3.zero; n[ax] = s; Vector3 u = Vector3.zero, w = Vector3.zero; u[(ax + 1) % 3] = 1; w[(ax + 2) % 3] = 1;
                    int k = b.Add(n * h - u * h - w * h, n, Vector2.zero); b.Add(n * h + u * h - w * h, n, Vector2.zero); b.Add(n * h + u * h + w * h, n, Vector2.zero); b.Add(n * h - u * h + w * h, n, Vector2.zero);
                    b.Tri(k, k + 1, k + 2); b.Tri(k, k + 2, k + 3);
                }
            var m = b.Build("Cellular fascicle cut faces");
            var I = new List<int>(m.triangles); var V = new List<Vector3>(m.vertices); var N = new List<Vector3>(m.normals);
            for (int f = 0; f < I.Count; f += 3)
            {
                var nrm = Vector3.Cross(V[I[f + 1]] - V[I[f]], V[I[f + 2]] - V[I[f]]);
                if (Vector3.Dot(nrm, N[I[f]]) < 0f) { int x = I[f + 1]; I[f + 1] = I[f + 2]; I[f + 2] = x; }
            }
            m.SetTriangles(I, 0, true);
            m.MarkDynamic();
            return m;
        }

        /// <summary>Turns the fascicle level's fibre bundles into fascicle bodies, their cut faces and the fibre map. One part per frame.</summary>
        public System.Collections.IEnumerator FasciclesSteps()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); double ms = 0;
            void Lap() { ms += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; }
            // the bundles: opaque, one mesh, many parts running along z
            var parts = new List<FibPart>(); var src = new List<Draw>();
            foreach (var d in Draws)
            {
                if (d.Retired || d.Fade != TissueLevel || d.Transparent || d.Additive || d.Tex != null || d.Mesh == null || !d.Mesh.isReadable || d.Count != 1 || d.Local.Length != 1
                    || d.Prot != null || d.Met >= 0 || d.Moves || d.HoleR > 0f || d.Lattice != null || d.Mesh.GetIndexCount(0) / 3 < 1000) continue;
                var ps = MeshParts(d.Mesh, d.Local[0], d.Color.linear);   // (in the shader's numbers: _Color arrives linear, vertex colours as they are)
                int along = 0; var mine = new List<FibPart>();
                foreach (var (pts, col) in ps)
                {
                    if (pts.Count < 6) continue;
                    float z0 = float.MaxValue, z1 = float.MinValue; var xy = new List<Vector2>(pts.Count);
                    foreach (var p in pts) { if (p.z < z0) z0 = p.z; if (p.z > z1) z1 = p.z; xy.Add(new Vector2(p.x, p.y)); }
                    var h = Hull2(xy); if (h.Count < 3) continue;
                    float area = HullArea(h), r = Mathf.Sqrt(area / Mathf.PI);
                    if (z1 - z0 > 4f * 2f * r) along++;
                    Vector2 c = Vector2.zero; foreach (var q in h) c += q; c /= h.Count;
                    mine.Add(new FibPart { Hull = h, E = new HullE(h), C = c, R = r, Z0 = z0, Z1 = z1, Col = col, Src = src.Count });
                }
                if (mine.Count < 20 || along < mine.Count * 0.8f) continue;
                src.Add(d); parts.AddRange(mine);
                Lap(); yield return null; t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            }
            if (parts.Count == 0) { Debug.Log($"[Cellular] fascicles {Id}: no fibre bundle on the tissue level - drawn as before"); yield break; }
            // the fibre we enter (its own draw, kept): in the map, and left open on the cut faces
            List<Vector2> fibre0 = null;
            int f0Level = -1; for (int i = 0; i < Levels.Length; i++) if (Levels[i] != null && Levels[i].Name == "fibre0") f0Level = i;
            foreach (var d in Draws)
                if (f0Level >= 0 && d.Fade == f0Level && d.Mesh != null && d.Mesh.isReadable && d.Count >= 1)
                {
                    var xy = new List<Vector2>(); foreach (var v in d.Mesh.vertices) { var p = d.Local[0].MultiplyPoint3x4(v); xy.Add(new Vector2(p.x, p.y)); }
                    var h = Hull2(xy); if (h.Count >= 3) { fibre0 = h; break; }
                }
            // sizes: the median fibre radius; each fibre's nearest neighbour gap (a grid on the centres)
            var rs = new List<float>(); foreach (var p in parts) rs.Add(p.R); rs.Sort(); float rMed = rs[rs.Count / 2];
            float cell = 3f * rMed; var grid = new Dictionary<long, List<int>>();
            long Key(int gx, int gy) => (long)gx << 32 ^ (uint)gy;
            for (int i = 0; i < parts.Count; i++) { long k = Key(Mathf.FloorToInt(parts[i].C.x / cell), Mathf.FloorToInt(parts[i].C.y / cell)); if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>(); l.Add(i); }
            var par = new int[parts.Count]; for (int i = 0; i < par.Length; i++) par[i] = i;
            int Find(int x) { while (par[x] != x) { par[x] = par[par[x]]; x = par[x]; } return x; }
            float HullGap(FibPart a, FibPart b) { float g = float.MaxValue; foreach (var p in a.Hull) g = Mathf.Min(g, b.E.Sd(p.x, p.y)); foreach (var p in b.Hull) g = Mathf.Min(g, a.E.Sd(p.x, p.y)); return g; }
            var pairs = new List<(int i, int j, float g)>();
            for (int i = 0; i < parts.Count; i++)
            {
                int gx = Mathf.FloorToInt(parts[i].C.x / cell), gy = Mathf.FloorToInt(parts[i].C.y / cell);
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++)
                    if (grid.TryGetValue(Key(gx + dx, gy + dy), out var l))
                        foreach (int j in l)
                        {
                            if (j <= i || (parts[j].C - parts[i].C).magnitude > 4f * rMed) continue;
                            float g = HullGap(parts[i], parts[j]);
                            parts[i].Gap = Mathf.Min(parts[i].Gap, g); parts[j].Gap = Mathf.Min(parts[j].Gap, g);
                            if (parts[i].Src == parts[j].Src) pairs.Add((i, j, g));
                        }
                if (i % 60 == 59) { Lap(); yield return null; t0 = System.Diagnostics.Stopwatch.GetTimestamp(); }
            }
            var gaps = new List<float>(); foreach (var p in parts) if (p.Gap < rMed) gaps.Add(Mathf.Max(0f, p.Gap)); gaps.Sort();
            float gapMed = gaps.Count > 0 ? gaps[gaps.Count / 2] : 0.1f * rMed;
            // fascicles: fibres closer than the usual gap between neighbours (endomysium) are one; the perimysium between fascicles
            // is wider (a fibre or more). The usual gap is the film's own: a few um in the Krebs film, about 20 in beta-oxidation.
            float link = Mathf.Max(0.6f * rMed, 1.6f * gapMed);   // (0.3 r split the generated films' fascicles where their fibres stand a little apart)
            foreach (var (i, j, g) in pairs) if (g < link) { int a = Find(i), b = Find(j); if (a != b) par[b] = a; }
            var groups = new Dictionary<int, List<FibPart>>();
            for (int i = 0; i < parts.Count; i++) { int g = Find(i); if (!groups.TryGetValue(g, out var l)) groups[g] = l = new List<FibPart>(); l.Add(parts[i]); }

            var fm = new FibreMap { RMed = rMed, Range = 0.5f * rMed, CapRange = 8f, Fibres = parts.Count, Fascicles = groups.Count };
            fm.Endo = Mathf.Max(1.5f, gapMed * 0.5f * 1.4f);
            fm.Limit = Mathf.Min(fm.Range * 0.9f, Mathf.Max(fm.Endo * 4f, 0.3f * rMed));
            float margin = 0.4f * rMed; fm.Inset = margin + 0.6f * rMed;
            // the bodies: each fascicle's fibres' outline, grown by the perimysium, as about 40 corners; one mesh, its colour per fascicle
            var bb = new CellMesh.B { Colours = true }; float zMin = float.MaxValue, zMax = float.MinValue; Color refCol = src[0].Color; float refLum = -1f;
            foreach (var g in groups.Values)
            {
                var pts = new List<Vector2>(); float z0 = float.MaxValue, z1 = float.MinValue; Color col = Color.black;
                foreach (var p in g)
                {
                    foreach (var q in p.Hull) for (int k = 0; k < 8; k++) { float a = k * Mathf.PI / 4f; pts.Add(q + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * margin); }
                    z0 = Mathf.Min(z0, p.Z0); z1 = Mathf.Max(z1, p.Z1); col += p.Col;
                }
                col /= g.Count; col.a = 1f;
                float lum = col.r + col.g + col.b; if (lum > refLum) { refLum = lum; refCol = col; }
                var h = Hull2(pts);
                // resampled to equal steps along its perimeter (40 corners: modest, screen-friendly), still convex
                float per = 0f; for (int i = 0; i < h.Count; i++) per += (h[(i + 1) % h.Count] - h[i]).magnitude;
                int nC = Mathf.Clamp(Mathf.RoundToInt(per / (0.6f * rMed)), 12, 40); var rsP = new List<Vector2>(); float step = per / nC, acc = 0f; int e = 0; float into = 0f;
                for (int k = 0; k < nC; k++)
                {
                    float want = k * step;
                    while (e < h.Count && acc + (h[(e + 1) % h.Count] - h[e]).magnitude < want) { acc += (h[(e + 1) % h.Count] - h[e]).magnitude; e++; }
                    if (e >= h.Count) break;
                    into = want - acc; Vector2 a = h[e], b = h[(e + 1) % h.Count]; rsP.Add(a + (b - a).normalized * into);
                }
                h = Hull2(rsP);
                bb.Paint = col; FibPrism(bb, h, z0, z1);
                {
                    var ed = new Vector4[h.Count]; Vector2 lo = h[0], hi = h[0];
                    for (int i = 0; i < h.Count; i++)
                    {
                        Vector2 a = h[i], b = h[(i + 1) % h.Count], ev = (b - a).normalized; var n = new Vector2(ev.y, -ev.x);
                        ed[i] = new Vector4(n.x, n.y, Vector2.Dot(n, a), 0f); lo = Vector2.Min(lo, a); hi = Vector2.Max(hi, a);
                    }
                    fm.Hulls.Add(h.ToArray()); fm.Edges.Add(ed); fm.Ends.Add(new Vector2(z0, z1)); fm.Boxes.Add(new Vector4(lo.x, lo.y, hi.x, hi.y));
                }   // (to the fibres' own ends: a fill or section just behind them stays hidden, as before)
                zMin = Mathf.Min(zMin, z0); zMax = Mathf.Max(zMax, z1);
            }
            fm.MidZ = (zMin + zMax) * 0.5f; fm.HalfZ = (zMax - zMin) * 0.5f; fm.Fibre = refCol;
            Lap(); yield return null; t0 = System.Diagnostics.Stopwatch.GetTimestamp();

            // the map: signed distance to the nearest fibre (r), to the nearest capillary (g), inside the fibre we enter (b), the
            // fibre's colour against the reference (a, halved)
            Vector2 mn = new Vector2(float.MaxValue, float.MaxValue), mx = -mn;
            foreach (var p in parts) foreach (var q in p.Hull) { mn = Vector2.Min(mn, q); mx = Vector2.Max(mx, q); }
            mn -= Vector2.one * (fm.Range * 2f + margin * 2f); mx += Vector2.one * (fm.Range * 2f + margin * 2f);
            const int MaxPx = 1536; float texel = Mathf.Max(mx.x - mn.x, mx.y - mn.y) / MaxPx;
            int W = Mathf.CeilToInt((mx.x - mn.x) / texel) + 1, H = Mathf.CeilToInt((mx.y - mn.y) / texel) + 1; fm.Size = Mathf.Max(W, H);
            var R = new float[W * H]; var G = new float[W * H]; var B = new byte[W * H]; var A = new byte[W * H];
            for (int i = 0; i < R.Length; i++) { R[i] = fm.Range; G[i] = fm.CapRange; A[i] = 128; }
            float refL = refCol.r + refCol.g + refCol.b;
            void Stamp(List<Vector2> h, byte aVal, bool mark)
            {
                var he = new HullE(h); Vector2 lo = h[0], hi = h[0]; foreach (var q in h) { lo = Vector2.Min(lo, q); hi = Vector2.Max(hi, q); }
                int x0 = Mathf.Max(0, Mathf.FloorToInt((lo.x - fm.Range - mn.x) / texel)), x1 = Mathf.Min(W - 1, Mathf.CeilToInt((hi.x + fm.Range - mn.x) / texel));
                int y0 = Mathf.Max(0, Mathf.FloorToInt((lo.y - fm.Range - mn.y) / texel)), y1 = Mathf.Min(H - 1, Mathf.CeilToInt((hi.y + fm.Range - mn.y) / texel));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float sd = he.Sd(mn.x + x * texel, mn.y + y * texel); int i = y * W + x;
                        if (sd < R[i]) { R[i] = sd; A[i] = aVal; }
                        if (mark) B[i] = (byte)Mathf.Max(B[i], Mathf.RoundToInt(255f * Mathf.Clamp01(0.5f - sd / texel)));
                    }
            }
            int nDone = 0;
            foreach (var p in parts)
            {
                float l = p.Col.r + p.Col.g + p.Col.b;
                Stamp(p.Hull, (byte)Mathf.Clamp(Mathf.RoundToInt(128f * l / Mathf.Max(1e-3f, refL)), 0, 255), false);
                if (++nDone % 40 == 0) { Lap(); yield return null; t0 = System.Diagnostics.Stopwatch.GetTimestamp(); }
            }
            if (fibre0 != null) Stamp(fibre0, 128, true);
            // capillaries (the hand-built film knows where they run)
            float rc = CapillaryDiameterUm * 0.5f;
            foreach (var c in CapCentres)
            {
                int x0 = Mathf.Max(0, Mathf.FloorToInt((c.x - rc - fm.CapRange - mn.x) / texel)), x1 = Mathf.Min(W - 1, Mathf.CeilToInt((c.x + rc + fm.CapRange - mn.x) / texel));
                int y0 = Mathf.Max(0, Mathf.FloorToInt((c.y - rc - fm.CapRange - mn.y) / texel)), y1 = Mathf.Min(H - 1, Mathf.CeilToInt((c.y + rc + fm.CapRange - mn.y) / texel));
                for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) { int i = y * W + x; G[i] = Mathf.Min(G[i], new Vector2(mn.x + x * texel - c.x, mn.y + y * texel - c.y).magnitude - rc); }
            }
            var px = new Color32[W * H];
            for (int i = 0; i < px.Length; i++)
            {
                if (i % 400000 == 399999) { Lap(); yield return null; t0 = System.Diagnostics.Stopwatch.GetTimestamp(); }
                px[i] = new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(255f * (0.5f + R[i] / (2f * fm.Range))), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(255f * (0.5f + G[i] / (2f * fm.CapRange))), 0, 255), B[i], A[i]);
            }
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, true, true) { name = "Cellular fibre map " + Id, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            tex.SetPixels32(px); tex.Apply(true, true);
            fm.Tex = tex;
            // texel centres at mn + i * texel: uv = (xy - mn + texel / 2) / (W texel)
            fm.ST = new Vector4(1f / (W * texel), 1f / (H * texel), (0.5f * texel - mn.x) / (W * texel), (0.5f * texel - mn.y) / (H * texel));
            Lap(); yield return null; t0 = System.Diagnostics.Stopwatch.GetTimestamp();

            // what the bodies replace: the bundles and the translucent perimysium sheets round them
            var glow = new List<string>(); var retired = new List<Draw>();
            void Retire(Draw d) { d.Retired = true; retired.Add(d); foreach (var g in d.Glow ?? new string[0]) if (!glow.Contains(g)) glow.Add(g); }
            foreach (var d in src) Retire(d);
            foreach (var d in Draws)
            {
                if (d.Retired || d.Fade != TissueLevel || !d.Transparent || d.DepthWrite || d.Tex != null || d.Opacity > 0.3f || d.Mesh == null || d.Glow == null) continue;
                bool fas = false; foreach (var g in d.Glow) if (g.StartsWith("fascic", StringComparison.Ordinal)) fas = true;
                if (!fas) continue;
                var bnd = d.Mesh.bounds; var c = d.Local[0].MultiplyPoint3x4(bnd.center);
                if (c.x < mn.x || c.x > mx.x || c.y < mn.y || c.y > mx.y) continue;   // (a sheet round these fibres, not something else)
                Retire(d);
            }
            foreach (var kv in GlowGroups) kv.Value.RemoveAll(x => x.Retired);
            var body = new Draw { Name = "fascicles (fibres drawn by the shader)", Frame = src[0].Frame, Fade = src[0].Fade, Mesh = bb.Build("Cellular fascicle bodies"), Color = Color.white, VertexColour = true,
                Local = new[] { Matrix4x4.identity }, Count = 1, NoCull = true, FibBody = true, Glow = glow.ToArray(), Order = Draws.Count, Mpb = new MaterialPropertyBlock() };
            body.Radius = body.Mesh.bounds.extents.magnitude + body.Mesh.bounds.center.magnitude;
            Draws.Add(body);
            var cap = new Draw { Name = "fascicles (cut faces)", Frame = src[0].Frame, Fade = src[0].Fade, Mesh = FibCapMesh(), Color = refCol.gamma,   // (rebuilt as the view changes: CellFibCapUpdate)
                Local = new[] { Matrix4x4.identity }, Count = 1, NoCull = true,
                FibCap = true, Glow = glow.ToArray(), Order = Draws.Count, Mpb = new MaterialPropertyBlock(), Radius = 1f };
            Draws.Add(cap);
            foreach (var g in glow) { if (!GlowGroups.TryGetValue(g, out var l)) GlowGroups[g] = l = new List<Draw>(); l.Add(body); l.Add(cap); }
            Fib = fm; FibBodyDraw = body; FibCapDraw = cap;
            // the fibre we enter ends where the bodies end: its end face is drawn toward the eye by a polygon offset, no depth tie
            foreach (var d in Draws) if (f0Level >= 0 && d.Fade == f0Level && d.PolyOffset == Vector2.zero) d.PolyOffset = new Vector2(-1f, -1f);
            Lap(); fm.Ms = ms;
            var names = new System.Text.StringBuilder(); foreach (var d in retired) names.Append(names.Length > 0 ? "; " : "").Append(d.Name);
            Debug.Log($"[Cellular] fascicles {Id}: {fm.Fibres} fibres in {fm.Fascicles} fascicles -> {body.Mesh.GetIndexCount(0) / 3} triangles of bodies + the cut faces; fibre map {W}x{H} ({texel:0.00} level units a texel), " +
                      $"median fibre radius {rMed:0.0}, endomysium gap {gapMed:0.0}; replaces: {names} ({ms:F0} ms of main thread in all)");
        }
    }

    public partial class AnatomyCubeSection
    {
        // ---- the fascicles' cut faces (0.2.65): the view region's faces where they lie inside a fascicle body ----------------------
        // Made on the CPU only when the view changes (a paused view rebuilds nothing), into one small dynamic mesh in the tissue
        // level's units, so the shader needs no discard: each face square is clipped by every fascicle prism (convex: its outline's
        // edges and its two ends). Only the faces the eye is beyond (or every face with the eye inside the region).
        readonly List<Vector3> m_FibCapV = new List<Vector3>(512), m_FibCapN = new List<Vector3>(512); readonly List<Vector2> m_FibCapU = new List<Vector2>(512);
        readonly List<int> m_FibCapI = new List<int>(1536);
        readonly Vector3[] m_FibPolyA = new Vector3[96], m_FibPolyB = new Vector3[96];
        Matrix4x4 m_FibCapKey; int m_FibCapMask = -1, m_FibCapTris; CellularFilm m_FibCapFilm;

        /// <summary>Rebuilds the cut faces for this view if it changed; false when no face lies in a fascicle (nothing to draw).</summary>
        bool CellFibCapUpdate(CellularFilm.Draw d)
        {
            var f = m_Cell.Fib; if (f == null) return false;
            var boxInv = m_CellBoxOnly.inverse; var L2B = boxInv * m_CellLevelM[d.Frame];
            var head = CellHead; Vector3 eb = head != null ? boxInv.MultiplyPoint3x4(head.position) : new Vector3(0, 0, -1);
            bool inside = Mathf.Abs(eb.x) < 0.5f && Mathf.Abs(eb.y) < 0.5f && Mathf.Abs(eb.z) < 0.5f;
            float margin = 0.04f / Mathf.Max(1e-4f, 2f * CellHalf);   // (each eye is 32 mm from the head's centre)
            int mask = 0;
            for (int k = 0; k < 6; k++) { int ax = k >> 1; float sg = (k & 1) == 0 ? 1f : -1f; if (inside || eb[ax] * sg > 0.5f - margin) mask |= 1 << k; }
            if (ReferenceEquals(m_FibCapFilm, m_Cell) && mask == m_FibCapMask && L2B == m_FibCapKey) return m_FibCapTris > 0;
            m_FibCapFilm = m_Cell; m_FibCapMask = mask; m_FibCapKey = L2B;
            var B2L = L2B.inverse;
            m_FibCapV.Clear(); m_FibCapN.Clear(); m_FibCapU.Clear(); m_FibCapI.Clear();
            for (int k = 0; k < 6; k++)
            {
                if ((mask & 1 << k) == 0) continue;
                int ax = k >> 1; float sg = (k & 1) == 0 ? 1f : -1f;
                Vector3 n = Vector3.zero, u = Vector3.zero, w = Vector3.zero; n[ax] = sg; u[(ax + 1) % 3] = 0.5f; w[(ax + 2) % 3] = 0.5f;
                Vector3 c0 = B2L.MultiplyPoint3x4(n * 0.5f - u - w), c1 = B2L.MultiplyPoint3x4(n * 0.5f + u - w), c2 = B2L.MultiplyPoint3x4(n * 0.5f + u + w), c3 = B2L.MultiplyPoint3x4(n * 0.5f - u + w);
                Vector3 nl = B2L.MultiplyVector(n).normalized;
                float fx0 = Mathf.Min(Mathf.Min(c0.x, c1.x), Mathf.Min(c2.x, c3.x)), fx1 = Mathf.Max(Mathf.Max(c0.x, c1.x), Mathf.Max(c2.x, c3.x));
                float fy0 = Mathf.Min(Mathf.Min(c0.y, c1.y), Mathf.Min(c2.y, c3.y)), fy1 = Mathf.Max(Mathf.Max(c0.y, c1.y), Mathf.Max(c2.y, c3.y));
                for (int q = 0; q < f.Hulls.Count; q++)
                {
                    var bx = f.Boxes[q]; if (fx1 < bx.x || fx0 > bx.z || fy1 < bx.y || fy0 > bx.w) continue;
                    var A = m_FibPolyA; var Bp = m_FibPolyB; int na = 4; A[0] = c0; A[1] = c1; A[2] = c2; A[3] = c3;
                    var ends = f.Ends[q];
                    na = FibClip(A, na, Bp, 0f, 0f, -1f, -ends.x); Swap(ref A, ref Bp);   // z >= z0
                    if (na >= 3) { na = FibClip(A, na, Bp, 0f, 0f, 1f, ends.y); Swap(ref A, ref Bp); }   // z <= z1
                    var ed = f.Edges[q];
                    for (int e = 0; e < ed.Length && na >= 3; e++) { na = FibClip(A, na, Bp, ed[e].x, ed[e].y, 0f, ed[e].z); Swap(ref A, ref Bp); }
                    if (na < 3) continue;
                    int v0 = m_FibCapV.Count;
                    for (int i = 0; i < na; i++) { m_FibCapV.Add(A[i]); m_FibCapN.Add(nl); m_FibCapU.Add(Vector2.zero); }
                    for (int i = 1; i + 1 < na; i++) { m_FibCapI.Add(v0); m_FibCapI.Add(v0 + i); m_FibCapI.Add(v0 + i + 1); }
                }
            }
            m_FibCapTris = m_FibCapI.Count / 3;
            var m = d.Mesh; m.Clear(); if (m_FibCapTris == 0) return false;
            m.SetVertices(m_FibCapV); m.SetNormals(m_FibCapN); m.SetUVs(0, m_FibCapU); m.SetTriangles(m_FibCapI, 0, false);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            return true;
        }
        static void Swap(ref Vector3[] a, ref Vector3[] b) { var t = a; a = b; b = t; }
        /// <summary>Keeps the part of a convex polygon where nx x + ny y + nz z <= c.</summary>
        static int FibClip(Vector3[] p, int n, Vector3[] o, float nx, float ny, float nz, float c)
        {
            int m = 0;
            for (int i = 0; i < n; i++)
            {
                Vector3 a = p[i], b = p[(i + 1) % n];
                float da = nx * a.x + ny * a.y + nz * a.z - c, db = nx * b.x + ny * b.y + nz * b.z - c;
                if (da <= 0f && m < o.Length) o[m++] = a;
                if ((da < 0f && db > 0f || da > 0f && db < 0f) && m < o.Length) o[m++] = a + (b - a) * (da / (da - db));
            }
            return m;
        }
    }
}
