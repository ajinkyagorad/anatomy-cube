// CELLULAR-MECH: the mechanism library's data (Reactome pathways and their shapes), read from
// StreamingAssets/anatomy-cube/cellular/mech/. Written by tools/mech_build.py and tools/mech_pack.py (the anatomycell
// pipeline); nothing here is hand-made. Every string is ASCII. Units: nanometres, in Unity's left-handed frame.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>The browse index: every pathway with its place in the Reactome tree, its pack, tier, coverage and cost.</summary>
    public sealed class MechIndex
    {
        public sealed class Entry
        {
            public string Id, Name, Pack, Tier, Tpl, Where, Film;
            public string[] Top;
            public int Rx, Cost, Prot, Exp, Pred, Ph, Small, Small3d;
            public bool Ok;
        }
        public sealed class Cat { public string Id, Name, Pack; public int Pw, Rx; }

        public readonly Dictionary<string, Entry> Pw = new Dictionary<string, Entry>();
        public readonly List<Cat> Cats = new List<Cat>();
        public readonly Dictionary<string, string[]> Tree = new Dictionary<string, string[]>();
        public string[] Tops = new string[0];
        public int Release; public string Built;

        static string[] Strs(object o) { var a = CellJson.Arr(o); if (a == null) return new string[0]; var r = new string[a.Count]; for (int i = 0; i < r.Length; i++) r[i] = CellJson.Str(a[i]); return r; }

        public static MechIndex Parse(string json)
        {
            var root = CellJson.Obj(CellJson.Parse(json)); var x = new MechIndex();
            x.Release = (int)CellJson.Num(CellJson.Get(root, "release")); x.Built = CellJson.Str(CellJson.Get(root, "built"));
            foreach (var kv in CellJson.Obj(root["pw"]))
            {
                var o = kv.Value; var cov = CellJson.Get(o, "cov");
                x.Pw[kv.Key] = new Entry
                {
                    Id = kv.Key, Name = CellJson.Str(CellJson.Get(o, "n")), Pack = CellJson.Str(CellJson.Get(o, "pack")), Tier = CellJson.Str(CellJson.Get(o, "tier")),
                    Tpl = CellJson.Str(CellJson.Get(o, "tpl")), Where = CellJson.Str(CellJson.Get(o, "where")), Film = CellJson.Get(o, "film") as string,
                    Top = Strs(CellJson.Get(o, "top")), Rx = (int)CellJson.Num(CellJson.Get(o, "rx")), Cost = (int)CellJson.Num(CellJson.Get(o, "cost")),
                    Prot = (int)CellJson.Num(CellJson.Get(cov, "prot")), Exp = (int)CellJson.Num(CellJson.Get(cov, "exp")), Pred = (int)CellJson.Num(CellJson.Get(cov, "pred")),
                    Ph = (int)CellJson.Num(CellJson.Get(cov, "ph")), Small = (int)CellJson.Num(CellJson.Get(cov, "small")), Small3d = (int)CellJson.Num(CellJson.Get(cov, "small3d")),
                    Ok = CellJson.Get(o, "ok") is bool b && b,
                };
            }
            foreach (var kv in CellJson.Obj(root["cats"]))
                x.Cats.Add(new Cat { Id = kv.Key, Name = CellJson.Str(CellJson.Get(kv.Value, "n")), Pack = CellJson.Str(CellJson.Get(kv.Value, "pack")), Pw = (int)CellJson.Num(CellJson.Get(kv.Value, "pw")), Rx = (int)CellJson.Num(CellJson.Get(kv.Value, "rx")) });
            x.Cats.Sort((a, b) => a.Pack == "films" ? -1 : b.Pack == "films" ? 1 : string.CompareOrdinal(a.Name, b.Name));
            if (CellJson.Get(root, "tree") is Dictionary<string, object> tr) foreach (var kv in tr) x.Tree[kv.Key] = Strs(kv.Value);
            x.Tops = Strs(CellJson.Get(root, "tops"));
            return x;
        }

        /// <summary>The sub-pathways of a pathway that this build has (sorted by name), or the top-level pathways of a category.</summary>
        public List<Entry> Children(string id)
        {
            var r = new List<Entry>();
            if (id != null && Tree.TryGetValue(id, out var ch)) foreach (var c in ch) if (Pw.TryGetValue(c, out var e)) r.Add(e);
            r.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            return r;
        }

        /// <summary>Pathways whose name contains every word of the query (ASCII, case-insensitive), the shortest names first.</summary>
        public List<Entry> Search(string q, int max)
        {
            var words = (q ?? "").ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); var r = new List<Entry>();
            if (words.Length == 0) return r;
            foreach (var e in Pw.Values)
            {
                string n = e.Name.ToLowerInvariant(); bool ok = true;
                foreach (var w in words) if (n.IndexOf(w, StringComparison.Ordinal) < 0) { ok = false; break; }
                if (ok) r.Add(e);
            }
            r.Sort((a, b) => a.Name.Length != b.Name.Length ? a.Name.Length - b.Name.Length : string.CompareOrdinal(a.Name, b.Name));
            if (r.Count > max) r.RemoveRange(max, r.Count - max);
            return r;
        }
    }

    /// <summary>One pack: the pathways of one Reactome top-level category with their reactions and participants.</summary>
    public sealed class MechPack
    {
        public sealed class Species
        {
            public int Id, Len; public string Name, Full, Comp, Kind, Shape, Chebi;
            public string[] Genes, Uniprot, Missing; public bool Cur, Set;
            public string Label => !string.IsNullOrEmpty(Full) && Full.Length <= 40 ? Full : Name;
        }
        public sealed class Reaction { public int Id; public string Name, Comp, Text; public int[] In, Out, Cat, Act, Inh; public bool Rev; }
        public sealed class Template { public string Main, Id, Membrane, SideA, SideB; public string[] Elsewhere; }
        public sealed class Where { public string Tissue, Organ, TissueName, Cell, Comp, Basis, ShownIn; }
        public sealed class NetNode { public int Node, Sp; public Vector2 P; }
        public sealed class NetEdge { public int Rx, Node; public string Role; }
        public sealed class Narr { public string Id, Scene, Text; public float Start, Dur; }
        public sealed class Win { public int S, E; public Template Tpl; }
        public sealed class Pathway
        {
            public string Id, Name, Summary, Src, Tier, Film, Layout, Voice; public string[] Top, Checks, Ch;
            public int[] Rx, Enz, Main; public Template Tpl; public Where Where;
            public readonly Dictionary<int, Vector2> NetR = new Dictionary<int, Vector2>();
            public readonly List<NetNode> NetN = new List<NetNode>(); public readonly List<NetEdge> NetE = new List<NetEdge>();
            public int CovProt, CovExp, CovPred, CovCl, CovPh, CovSmall, CovSmall3d, CostTris, CostDraws; public string CostBasis;
            public readonly List<Narr> Narration = new List<Narr>(); public float VoiceTotal;
            public readonly List<Win> Windows = new List<Win>();   // reactions shown at a time, each with the compartments of its own reactions
        }

        public string Cat, Name, Licence, KcatSrc, CopiesSrc; public int Release; public float KcatDefault = 10f; public int CopiesEnzyme = 2, CopiesMolecule = 8;
        public readonly Dictionary<string, Pathway> Pw = new Dictionary<string, Pathway>();
        public readonly Dictionary<int, Reaction> Rx = new Dictionary<int, Reaction>();
        public readonly Dictionary<int, Species> Sp = new Dictionary<int, Species>();

        static int[] Ints(object o) { var a = CellJson.Arr(o); if (a == null) return new int[0]; var r = new int[a.Count]; for (int i = 0; i < r.Length; i++) r[i] = a[i] is string str ? int.Parse(str, System.Globalization.CultureInfo.InvariantCulture) : (int)CellJson.Num(a[i]); return r; }   // ids may come as numbers or strings
        static string[] Strs(object o) { var a = CellJson.Arr(o); if (a == null) return new string[0]; var r = new string[a.Count]; for (int i = 0; i < r.Length; i++) r[i] = CellJson.Str(a[i]); return r; }
        static string S(object o, string k) => CellJson.Get(o, k) as string;

        public static MechPack Parse(string json)
        {
            var root = CellJson.Obj(CellJson.Parse(json)); var x = new MechPack();
            x.Cat = S(root, "cat"); x.Name = S(root, "name"); x.Licence = S(root, "licence"); x.Release = (int)CellJson.Num(CellJson.Get(root, "release"));
            var d = CellJson.Get(root, "defaults");
            if (d != null)
            {
                x.KcatDefault = CellJson.F(CellJson.Get(d, "kcat_per_s")); x.KcatSrc = S(d, "kcat_src"); x.CopiesSrc = S(d, "copies_src");
                x.CopiesEnzyme = Math.Max(1, (int)CellJson.Num(CellJson.Get(d, "copies_enzyme"))); x.CopiesMolecule = Math.Max(1, (int)CellJson.Num(CellJson.Get(d, "copies_molecule")));
            }
            foreach (var kv in CellJson.Obj(root["sp"]))
            {
                var o = kv.Value;
                x.Sp[int.Parse(kv.Key)] = new Species
                {
                    Id = int.Parse(kv.Key), Name = S(o, "n"), Full = S(o, "full"), Comp = S(o, "c"), Kind = S(o, "k"), Shape = S(o, "shape") ?? "none", Chebi = S(o, "chebi"),
                    Genes = Strs(CellJson.Get(o, "genes")), Uniprot = Strs(CellJson.Get(o, "u")), Missing = Strs(CellJson.Get(o, "miss")),
                    Cur = CellJson.Get(o, "cur") != null, Set = CellJson.Get(o, "set") != null, Len = (int)CellJson.Num(CellJson.Get(o, "len")),
                };
            }
            foreach (var kv in CellJson.Obj(root["rx"]))
            {
                var o = kv.Value;
                x.Rx[int.Parse(kv.Key)] = new Reaction
                {
                    Id = int.Parse(kv.Key), Name = S(o, "n"), Comp = S(o, "c"), Text = S(o, "t"), In = Ints(CellJson.Get(o, "i")), Out = Ints(CellJson.Get(o, "o")),
                    Cat = Ints(CellJson.Get(o, "cat")), Act = Ints(CellJson.Get(o, "act")), Inh = Ints(CellJson.Get(o, "inh")), Rev = CellJson.Get(o, "rev") != null,
                };
            }
            foreach (var kv in CellJson.Obj(root["pw"]))
            {
                var o = kv.Value; var p = new Pathway
                {
                    Id = kv.Key, Name = S(o, "n"), Summary = S(o, "sum"), Src = S(o, "src"), Tier = S(o, "tier"), Film = S(o, "film"), Layout = S(o, "layout"), Voice = S(o, "voice"),
                    Top = Strs(CellJson.Get(o, "top")), Checks = Strs(CellJson.Get(o, "checks")), Ch = Strs(CellJson.Get(o, "ch")),
                    Rx = Ints(CellJson.Get(o, "rx")), Enz = Ints(CellJson.Get(o, "enz")), Main = Ints(CellJson.Get(o, "main")),
                    VoiceTotal = CellJson.F(CellJson.Get(o, "voice_total")),
                };
                Template Tp(object t) => new Template { Main = S(t, "main"), Id = S(t, "tpl") ?? "cytosol", Membrane = S(t, "membrane"), SideA = S(t, "side_a"), SideB = S(t, "side_b"), Elsewhere = Strs(CellJson.Get(t, "elsewhere")) };
                p.Tpl = Tp(CellJson.Get(o, "tpl"));
                if (CellJson.Get(o, "win") is List<object> wl) foreach (var wv in wl) p.Windows.Add(new Win { S = (int)CellJson.Num(CellJson.Get(wv, "s")), E = (int)CellJson.Num(CellJson.Get(wv, "e")), Tpl = Tp(CellJson.Get(wv, "tpl")) });
                var w = CellJson.Get(o, "where");
                p.Where = new Where { Tissue = S(w, "tissue"), Organ = S(w, "organ"), TissueName = S(w, "tissue"), Cell = S(w, "cell"), Comp = S(w, "comp"), Basis = S(w, "basis"), ShownIn = S(w, "shown_in") };
                var cov = CellJson.Get(o, "cov");
                p.CovProt = (int)CellJson.Num(CellJson.Get(cov, "prot")); p.CovExp = (int)CellJson.Num(CellJson.Get(cov, "exp")); p.CovPred = (int)CellJson.Num(CellJson.Get(cov, "pred"));
                p.CovPh = (int)CellJson.Num(CellJson.Get(cov, "ph")); p.CovCl = (int)CellJson.Num(CellJson.Get(cov, "cl")); p.CovSmall = (int)CellJson.Num(CellJson.Get(cov, "small")); p.CovSmall3d = (int)CellJson.Num(CellJson.Get(cov, "small3d"));
                var cost = CellJson.Get(o, "cost"); p.CostTris = (int)CellJson.Num(CellJson.Get(cost, "tris")); p.CostDraws = (int)CellJson.Num(CellJson.Get(cost, "draws")); p.CostBasis = S(cost, "basis");
                var net = CellJson.Get(o, "net");
                if (net != null)
                {
                    if (CellJson.Get(net, "r") is Dictionary<string, object> nr)
                        foreach (var r in nr) { var a = CellJson.Arr(r.Value); p.NetR[int.Parse(r.Key)] = new Vector2(CellJson.F(a[0]), CellJson.F(a[1])); }
                    if (CellJson.Get(net, "n") is List<object> nn)
                        foreach (var n in nn) { var a = CellJson.Arr(n); p.NetN.Add(new NetNode { Node = (int)CellJson.Num(a[0]), Sp = (int)CellJson.Num(a[1]), P = new Vector2(CellJson.F(a[2]), CellJson.F(a[3])) }); }
                    if (CellJson.Get(net, "e") is List<object> ne)
                        foreach (var e in ne) { var a = CellJson.Arr(e); p.NetE.Add(new NetEdge { Rx = (int)CellJson.Num(a[0]), Node = (int)CellJson.Num(a[1]), Role = CellJson.Str(a[2]) }); }
                }
                if (CellJson.Get(o, "narration") is List<object> na)
                    foreach (var n in na) p.Narration.Add(new Narr { Id = S(n, "id"), Scene = S(n, "scene"), Text = S(n, "text"), Start = CellJson.F(CellJson.Get(n, "start")), Dur = CellJson.F(CellJson.Get(n, "dur")) });
                x.Pw[kv.Key] = p;
            }
            return x;
        }
    }

    /// <summary>The shapes: protein surfaces, small-molecule ball-and-stick and the atoms of the selected one, in 32 bucket files each.</summary>
    public sealed class MechShapes
    {
        public sealed class Info { public string Key, Kind, Lab, Src, Title; public int Bucket, Tris, Atoms; public float Ext; }
        public sealed class Molecule { public Vector3[] P; public byte[] El; public int[] A, B; public byte[] Order; }
        public sealed class Atoms { public Vector3[] P; public byte[] El; }

        public int Buckets = 32;
        public readonly Dictionary<string, Info> All = new Dictionary<string, Info>();

        public static MechShapes Parse(string json)
        {
            var root = CellJson.Obj(CellJson.Parse(json)); var x = new MechShapes { Buckets = Math.Max(1, (int)CellJson.Num(CellJson.Get(root, "buckets"))) };
            foreach (var kv in CellJson.Obj(root["shapes"]))
            {
                var o = kv.Value;
                x.All[kv.Key] = new Info
                {
                    Key = kv.Key, Kind = CellJson.Get(o, "k") as string, Lab = CellJson.Get(o, "lab") as string, Src = CellJson.Get(o, "src") as string, Title = CellJson.Get(o, "title") as string,
                    Bucket = (int)CellJson.Num(CellJson.Get(o, "b")), Tris = (int)CellJson.Num(CellJson.Get(o, "tris")), Atoms = (int)CellJson.Num(CellJson.Get(o, "atoms")), Ext = CellJson.F(CellJson.Get(o, "ext")),
                };
            }
            return x;
        }

        public static string ShapeFile(int bucket) => "shapes/s" + bucket.ToString("00") + ".bin";
        public static string AtomFile(int bucket) => "atoms/a" + bucket.ToString("00") + ".bin";

        /// <summary>Table of contents of one bucket file: key -> (offset, length).</summary>
        public static Dictionary<string, (int off, int len)> Toc(byte[] b)
        {
            var r = new Dictionary<string, (int, int)>();
            if (b == null || b.Length < 8 || b[0] != 'M' || b[1] != 'S' || b[2] != 'H' || b[3] != '1') throw new FormatException("mech: not a shape bucket");
            int n = BitConverter.ToInt32(b, 4), i = 8;
            for (int k = 0; k < n; k++)
            {
                int kl = b[i++]; string key = Encoding.ASCII.GetString(b, i, kl); i += kl;
                int off = BitConverter.ToInt32(b, i), len = BitConverter.ToInt32(b, i + 4); i += 8; r[key] = (off, len);
            }
            return r;
        }

        /// <summary>A protein surface (kind 1): positions in nm, normals, 16-bit indices.</summary>
        public static Mesh Surface(byte[] b, int off, string name)
        {
            if (b[off] != 1) throw new FormatException("mech: not a surface");
            int nv = BitConverter.ToUInt16(b, off + 1), nt = BitConverter.ToUInt16(b, off + 3); float s = BitConverter.ToSingle(b, off + 5); int i = off + 9;
            var v = new Vector3[nv]; var n = new Vector3[nv]; var t = new int[nt * 3];
            for (int k = 0; k < nv; k++, i += 6) v[k] = new Vector3(BitConverter.ToInt16(b, i) * s, BitConverter.ToInt16(b, i + 2) * s, BitConverter.ToInt16(b, i + 4) * s);
            for (int k = 0; k < nv; k++, i += 3) n[k] = new Vector3((sbyte)b[i], (sbyte)b[i + 1], (sbyte)b[i + 2]) / 127f;
            for (int k = 0; k < t.Length; k++, i += 2) t[k] = BitConverter.ToUInt16(b, i);
            var m = new Mesh { name = name, indexFormat = IndexFormat.UInt16 }; m.vertices = v; m.normals = n; m.triangles = t; m.RecalculateBounds(); m.UploadMeshData(true);
            return m;
        }

        /// <summary>A small molecule (kind 2): atoms (nm) with elements, bonds with order (1 single, 2 double, 3 triple, 4 aromatic).</summary>
        public static Molecule Mol(byte[] b, int off)
        {
            if (b[off] != 2) throw new FormatException("mech: not a molecule");
            int na = BitConverter.ToUInt16(b, off + 1), nb = BitConverter.ToUInt16(b, off + 3), i = off + 5;
            var m = new Molecule { P = new Vector3[na], El = new byte[na], A = new int[nb], B = new int[nb], Order = new byte[nb] };
            for (int k = 0; k < na; k++, i += 13) { m.P[k] = new Vector3(BitConverter.ToSingle(b, i), BitConverter.ToSingle(b, i + 4), BitConverter.ToSingle(b, i + 8)); m.El[k] = b[i + 12]; }
            for (int k = 0; k < nb; k++, i += 5) { m.A[k] = BitConverter.ToUInt16(b, i); m.B[k] = BitConverter.ToUInt16(b, i + 2); m.Order[k] = b[i + 4]; }
            return m;
        }

        /// <summary>The heavy atoms of a protein, nm. Kind 5 (what the packer writes): per axis the int16 differences from the
        /// previous atom, low bytes then high bytes, then the elements, all raw-deflated. Kind 3: plain int16 (older packs).</summary>
        public static Atoms AtomsOf(byte[] b, int off)
        {
            if (b[off] == 5)
            {
                int n = BitConverter.ToInt32(b, off + 1); float sc = BitConverter.ToSingle(b, off + 5); int raw = n * 7; var p = new byte[raw];
                using (var ms = new System.IO.MemoryStream(b, off + 9, b.Length - off - 9))
                using (var z = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionMode.Decompress))
                { int got = 0; while (got < raw) { int r = z.Read(p, got, raw - got); if (r <= 0) break; got += r; } if (got != raw) throw new FormatException("mech: atoms truncated"); }
                var a5 = new Atoms { P = new Vector3[n], El = new byte[n] }; var acc = new int[3];
                for (int k = 0; k < n; k++)
                {
                    var v = new Vector3();
                    for (int ax = 0; ax < 3; ax++) { int lo = p[ax * 2 * n + k], hi = p[ax * 2 * n + n + k]; acc[ax] = (short)(acc[ax] + (short)(lo | (hi << 8))); v[ax] = acc[ax] * sc; }
                    a5.P[k] = v;
                }
                Buffer.BlockCopy(p, 6 * n, a5.El, 0, n);
                return a5;
            }
            if (b[off] != 3) throw new FormatException("mech: not atoms");
            int n3 = BitConverter.ToInt32(b, off + 1); float s = BitConverter.ToSingle(b, off + 5); int i = off + 9;
            var a = new Atoms { P = new Vector3[n3], El = new byte[n3] };
            for (int k = 0; k < n3; k++, i += 6) a.P[k] = new Vector3(BitConverter.ToInt16(b, i) * s, BitConverter.ToInt16(b, i + 2) * s, BitConverter.ToInt16(b, i + 4) * s);
            Buffer.BlockCopy(b, i, a.El, 0, n3);
            return a;
        }

        // ---- element colours (CPK as in Jmol) and radii (van der Waals, Bondi 1964; nm) -------------------------------------
        public static readonly string[] ElementNames = { "C", "N", "O", "S", "P", "?", "H", "Fe", "Na", "K", "Ca", "Mg", "Cl", "Zn", "Cu", "Mn", "Co", "Se", "I", "F", "Br", "Mo", "Ni" };
        static readonly Color32[] Cpk =
        {
            new Color32(144, 144, 144, 255), new Color32(48, 80, 248, 255), new Color32(255, 13, 13, 255), new Color32(255, 255, 48, 255), new Color32(255, 128, 0, 255),
            new Color32(255, 20, 147, 255), new Color32(255, 255, 255, 255), new Color32(224, 102, 51, 255), new Color32(171, 92, 242, 255), new Color32(143, 64, 212, 255),
            new Color32(61, 255, 0, 255), new Color32(138, 255, 0, 255), new Color32(31, 240, 31, 255), new Color32(125, 128, 176, 255), new Color32(200, 128, 51, 255),
            new Color32(156, 122, 199, 255), new Color32(240, 144, 160, 255), new Color32(255, 161, 0, 255), new Color32(148, 0, 148, 255), new Color32(144, 224, 80, 255),
            new Color32(166, 41, 41, 255), new Color32(84, 181, 181, 255), new Color32(80, 208, 80, 255),
        };
        static readonly float[] Vdw = { .170f, .155f, .152f, .180f, .180f, .180f, .120f, .200f, .227f, .275f, .231f, .173f, .175f, .139f, .140f, .200f, .200f, .190f, .198f, .147f, .185f, .200f, .163f };
        public static Color32 ElementColour(byte e) => Cpk[e < Cpk.Length ? e : 5];
        public static float ElementVdw(byte e) => Vdw[e < Vdw.Length ? e : 5];

        static readonly Vector3[] Ico = MakeIco(out IcoTris);
        static readonly int[] IcoTris;
        static Vector3[] MakeIco(out int[] tris)
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var v = new[] { new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0), new Vector3(0, -1, t), new Vector3(0, 1, t),
                            new Vector3(0, -1, -t), new Vector3(0, 1, -t), new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1) };
            for (int i = 0; i < v.Length; i++) v[i] = v[i].normalized;
            tris = new[] { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
            return v;
        }
        static readonly Vector3[] Oct = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        static readonly int[] OctTris = { 0, 2, 4, 2, 1, 4, 1, 3, 4, 3, 0, 4, 2, 0, 5, 1, 2, 5, 3, 1, 5, 0, 3, 5 };

        /// <summary>Ball-and-stick as one mesh with vertex colours: balls at 0.25 of the van der Waals radius, sticks 0.03 nm.
        /// light = octahedra and no hydrogens (crowds of copies); otherwise icosahedra and every atom (the selected one).</summary>
        public static Mesh BallStick(Molecule m, bool light, string name)
        {
            var V = new List<Vector3>(); var N = new List<Vector3>(); var C = new List<Color32>(); var T = new List<int>();
            var sv = light ? Oct : Ico; var st = light ? OctTris : IcoTris;
            var keep = new bool[m.P.Length];
            for (int k = 0; k < m.P.Length; k++) keep[k] = !(light && m.El[k] == 6 && m.P.Length > 1);
            for (int k = 0; k < m.P.Length; k++)
            {
                if (!keep[k]) continue;
                float r = ElementVdw(m.El[k]) * (m.P.Length == 1 ? 1f : 0.25f); int b0 = V.Count; var c = ElementColour(m.El[k]);
                foreach (var d in sv) { V.Add(m.P[k] + d * r); N.Add(d); C.Add(c); }
                foreach (int i in st) T.Add(b0 + i);
            }
            const float sr = 0.03f;
            for (int k = 0; k < m.A.Length; k++)
            {
                int a = m.A[k], b = m.B[k];
                if (a >= m.P.Length || b >= m.P.Length || !keep[a] || !keep[b]) continue;
                Vector3 p = m.P[a], q = m.P[b], ax = q - p; if (ax.sqrMagnitude < 1e-8f) continue;
                Vector3 u = Vector3.Cross(ax, Mathf.Abs(ax.normalized.y) < 0.9f ? Vector3.up : Vector3.right).normalized, w = Vector3.Cross(ax.normalized, u);
                int sides = light ? 3 : 6, b0 = V.Count;
                for (int s = 0; s < sides; s++)
                {
                    float ang = s * Mathf.PI * 2f / sides; var d = u * Mathf.Cos(ang) + w * Mathf.Sin(ang);
                    V.Add(p + d * sr); N.Add(d); C.Add(ElementColour(m.El[a])); V.Add((p + q) * 0.5f + d * sr); N.Add(d); C.Add(ElementColour(m.El[a]));
                    V.Add((p + q) * 0.5f + d * sr); N.Add(d); C.Add(ElementColour(m.El[b])); V.Add(q + d * sr); N.Add(d); C.Add(ElementColour(m.El[b]));
                }
                for (int s = 0; s < sides; s++)
                {
                    int i0 = b0 + s * 4, i1 = b0 + ((s + 1) % sides) * 4;
                    T.Add(i0); T.Add(i1); T.Add(i0 + 1); T.Add(i1); T.Add(i1 + 1); T.Add(i0 + 1);
                    T.Add(i0 + 2); T.Add(i1 + 2); T.Add(i0 + 3); T.Add(i1 + 2); T.Add(i1 + 3); T.Add(i0 + 3);
                }
            }
            var mesh = new Mesh { name = name, indexFormat = V.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(V); mesh.SetNormals(N); mesh.SetColors(C); mesh.SetTriangles(T, 0); mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>The selected protein's atoms as small spheres with element colours (radius 0.6 of van der Waals: the atoms
        /// themselves, not the surface). About 8 triangles per atom (octahedra); 60,000 atoms at most.</summary>
        public static Mesh AtomBalls(Atoms a, string name)
        {
            int n = Mathf.Min(a.P.Length, 60000);
            var V = new Vector3[n * 6]; var N = new Vector3[n * 6]; var C = new Color32[n * 6]; var T = new int[n * 24];
            for (int k = 0; k < n; k++)
            {
                float r = ElementVdw(a.El[k]) * 0.6f; var c = ElementColour(a.El[k]);
                for (int j = 0; j < 6; j++) { V[k * 6 + j] = a.P[k] + Oct[j] * r; N[k * 6 + j] = Oct[j]; C[k * 6 + j] = c; }
                for (int j = 0; j < 24; j++) T[k * 24 + j] = k * 6 + OctTris[j];
            }
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 }; mesh.vertices = V; mesh.normals = N; mesh.colors32 = C; mesh.triangles = T; mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>A labelled PLACEHOLDER for a protein with no structure: a sphere of the volume its chain would fill
        /// (0.73 cm3/g partial specific volume, 110 Da per residue; both textbook averages) - drawn as a faint shell, never as a structure.</summary>
        public static float PlaceholderRadiusNm(int residues)
        {
            double massDa = Math.Max(50, residues) * 110.0, volNm3 = massDa * 0.73 / 6.022e23 * 1e21;
            return (float)Math.Pow(volNm3 * 3.0 / (4.0 * Math.PI), 1.0 / 3.0);
        }
    }
}
