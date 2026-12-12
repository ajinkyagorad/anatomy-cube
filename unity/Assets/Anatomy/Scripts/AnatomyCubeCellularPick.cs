using System;
using System.Collections.Generic;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// What can be pointed at in a film read from data (17 Nov 2026, owner on 0.2.54: "hovering proteins/molecules with the
    /// controller no longer shows them ... swap between proteins and check their molecular structure, small and big
    /// molecules"). The Krebs film builds its own list (Picks, Mols); a film read from film.json never had one, so the ray
    /// found nothing in any of the ten listed films but Krebs. Here every draw of the molecule level ("slab") that is a
    /// protein (draws[].pickKey = a proteins.json key) or a small molecule (pickKey "met:N" = network.metabolites[N],
    /// "met:CCD", or userData.cid = a ligands.json key) becomes pointable, instance by instance, read live from the draw
    /// (molecules move every frame). Names and roles are the film's own (network.enzymes / network.metabolites).
    /// </summary>
    public sealed partial class CellularFilm
    {
        public sealed class DataPick
        {
            /// <summary>The draw (state A of a two-state protein) and, for a two-state protein, its state-B draw.</summary>
            public Draw D, D2;
            /// <summary>A proteins.json key (a protein), or null.</summary>
            public string Protein;
            /// <summary>A ligands.json key (a small molecule), or null.</summary>
            public string Ligand;
            /// <summary>Per instance: the hover id (made once, so pointing makes no strings).</summary>
            public string[] Ids;
        }
        public readonly List<DataPick> DataPicks = new List<DataPick>();
        /// <summary>The film's own names and roles: protein key -> (name, role); ligand key -> (name, role).</summary>
        public readonly Dictionary<string, (string name, string role)> PickInfo = new Dictionary<string, (string, string)>();
        public readonly Dictionary<string, (string name, string role)> LigandInfo = new Dictionary<string, (string, string)>();
        public int DataPickProteins { get; private set; }
        public int DataPickMolecules { get; private set; }

        /// <summary>Builds DataPicks (after the simulation has bound its draws: it may add or rebind molecule draws).</summary>
        public void BuildDataPicks()
        {
            DataPicks.Clear(); PickInfo.Clear(); LigandInfo.Clear(); DataPickProteins = DataPickMolecules = 0;
            var net = G(Json, "network");
            foreach (var e in L(net, "enzymes"))
            {
                string k = S(e, "key"); if (k.Length == 0) continue;
                string full = S(e, "fullName"), nm = S(e, "name");
                PickInfo[k] = (full.Length > 0 ? full : nm.Length > 0 ? nm : k, S(e, "role"));
            }
            var byIndex = new Dictionary<int, object>();
            var mets = L(net, "metabolites");
            for (int i = 0; i < mets.Count; i++)
            {
                var m = mets[i]; int ix = G(m, "index") is double d ? (int)d : i; byIndex[ix] = m;
                string key = LigandKeyOf(m); if (key.Length == 0 || !Ligands.ContainsKey(key)) continue;
                string role = S(m, "role");
                if (!LigandInfo.TryGetValue(key, out var have)) LigandInfo[key] = (S(m, "name"), role);
                else if (have.role.Length == 0 && role.Length > 0) LigandInfo[key] = (have.name, role);
            }
            // userData.cid of each draw (beta-oxidation names its molecule draws this way)
            var cid = new Dictionary<Draw, string>();
            foreach (var dj in L(Json, "draws"))
            {
                string c = S(G(dj, "userData"), "cid");
                if (c.Length > 0 && DrawById.TryGetValue(S(dj, "id"), out var dd)) cid[dd] = c;
            }
            var stateB = new HashSet<Draw>(); var bOf = new Dictionary<Draw, Draw>();
            foreach (var p in StatePairs) { stateB.Add(p.B); bOf[p.A] = p.B; }
            foreach (var d in Draws)
            {
                if (d.Fade != SlabLevel || d.Local == null || d.Local.Length == 0 || stateB.Contains(d) || d.Bubble) continue;
                string pk = d.PickKey, protein = null, ligand = null;
                if (pk != null && !pk.StartsWith("met:", StringComparison.Ordinal) && Proteins.ContainsKey(pk)) protein = pk;
                else if (pk != null && pk.StartsWith("met:", StringComparison.Ordinal))
                {
                    string s = pk.Substring(4);
                    ligand = int.TryParse(s, out int n) ? (byIndex.TryGetValue(n, out var m) ? LigandKeyOf(m) : "") : s;
                }
                else if (cid.TryGetValue(d, out string c)) ligand = c;
                if (protein == null && (ligand == null || !Ligands.ContainsKey(ligand))) continue;
                var dp = new DataPick { D = d, D2 = protein != null && bOf.TryGetValue(d, out var b) ? b : null, Protein = protein, Ligand = protein == null ? ligand : null, Ids = new string[d.Local.Length] };
                for (int i = 0; i < dp.Ids.Length; i++) dp.Ids[i] = (protein ?? ligand) + "#" + DataPicks.Count + "." + i;
                DataPicks.Add(dp);
                if (protein != null) DataPickProteins++; else DataPickMolecules++;
            }
        }

        static string LigandKeyOf(object metabolite)
        {
            string c = S(metabolite, "ccd"); if (c.Length > 0) return c;
            return S(metabolite, "drawnAs");
        }

        /// <summary>The name and role of a protein: the film's own (network.enzymes), else the Krebs tables, else the key.</summary>
        public (string name, string role) ProteinText(string key)
        {
            if (PickInfo.TryGetValue(key, out var t)) return t;
            string nm = ProteinNames.TryGetValue(key, out var n) ? n : key;
            return (nm, ProteinRole.TryGetValue(key, out var r) ? r : "");
        }

        /// <summary>The name and role of a small molecule: the film's own (network.metabolites), else the Krebs table, else ligands.json.</summary>
        public (string name, string role) LigandText(string key)
        {
            LigandInfo.TryGetValue(key, out var t);
            string nm = t.name ?? ""; if (nm.Length == 0 && Ligands.TryGetValue(key, out var lg)) nm = lg.Name;
            string role = t.role ?? ""; if (role.Length == 0 && LigandRole.TryGetValue(key, out var r)) role = r;
            return (nm.Length > 0 ? nm : key, role);
        }

        /// <summary>The full ball-and-stick structure of a small molecule, made once (the one shown enlarged beside the view).</summary>
        public Mesh FullMoleculeOf(string key)
        {
            if (FullMolecule.TryGetValue(key, out var m)) return m;
            if (!Ligands.ContainsKey(key)) return null;
            return FullMolecule[key] = BallStick(key, new Color(0.78f, 0.78f, 0.78f));
        }
    }
}
