"""PPP: PDB Chemical Component Dictionary (CC0) ideal coordinates -> ball-and-stick JSON (nm, heavy atoms)."""
import json, sys, os, urllib.request
RAW, OUT = sys.argv[1], sys.argv[2]
IDS = {"BG6": "β-D-glucose-6-phosphate", "G6P": "α-D-glucose-6-phosphate", "6PG": "6-phosphogluconate", "5RP": "ribulose-5-phosphate", "R5P": "ribose-5-phosphate", "5SP": "xylulose-5-phosphate", "S7P": "sedoheptulose-7-phosphate", "E4P": "erythrose-4-phosphate", "F6P": "fructose-6-phosphate", "G3H": "glyceraldehyde-3-phosphate", "NAP": "NADP+", "NDP": "NADPH", "GSH": "glutathione (GSH)", "GDS": "glutathione disulfide (GSSG)", "PEO": "hydrogen peroxide", "CO2": "carbon dioxide"}
PUBCHEM = {"6PL": 439452}; IDS["6PL"] = "6-phospho-D-glucono-1,5-lactone"
out = {}
for cid, name in IDS.items():
    fn = os.path.join(RAW, cid + ".sdf")
    PC = PUBCHEM.get(cid)   # not in the CCD: PubChem computed 3D conformer (public domain), labelled RECONSTRUCTED on the page
    if not os.path.exists(fn): open(fn, "wb").write(urllib.request.urlopen(f"https://pubchem.ncbi.nlm.nih.gov/rest/pug/compound/cid/{PC}/record/SDF?record_type=3d" if PC else f"https://files.rcsb.org/ligands/download/{cid}_ideal.sdf", timeout=60).read())
    L = open(fn).read().splitlines(); na, nb = int(L[3][:3]), int(L[3][3:6]); at = []
    for l in L[4:4 + na]: at.append((float(l[0:10]), float(l[10:20]), float(l[20:30]), l[31:34].strip()))
    keep = [i for i, a in enumerate(at) if a[3] != "H"]; idx = {o: n for n, o in enumerate(keep)}
    bonds = []
    for l in L[4 + na:4 + na + nb]:
        a, b, o = int(l[0:3]) - 1, int(l[3:6]) - 1, int(l[6:9])
        if a in idx and b in idx: bonds.append([idx[a], idx[b], o])
    xyz = [[at[i][0] / 10, at[i][1] / 10, at[i][2] / 10] for i in keep]; c = [sum(v[k] for v in xyz) / len(xyz) for k in range(3)]
    out[cid] = dict(name=name, atoms=[[round(v[0] - c[0], 3), round(v[1] - c[1], 3), round(v[2] - c[2], 3), at[i][3]] for v, i in zip(xyz, keep)], bonds=bonds,
                    url=f"https://pubchem.ncbi.nlm.nih.gov/compound/{PC}" if PC else f"https://www.rcsb.org/ligand/{cid}", license="public domain (PubChem computed 3D conformer; not in the PDB CCD)" if PC else "CC0 1.0 (PDB Chemical Component Dictionary)", computed=bool(PC))
    print(cid, name, len(keep), "heavy atoms", len(bonds), "bonds")
json.dump(out, open(os.path.join(OUT, "ligands.json"), "w"), separators=(",", ":"))
