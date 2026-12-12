"""PDB CCD (CC0) ideal coordinates for urea-cycle metabolites -> ball-and-stick JSON (nm, all atoms including hydrogens, as drawn in the dictionary)."""
import json, sys, os, urllib.request
RAW, OUT = sys.argv[1], sys.argv[2]
IDS = {"NH4": "ammonium", "BCT": "bicarbonate", "CP": "carbamoyl phosphate", "ORN": "ornithine", "CIR": "citrulline", "ASP": "aspartate", "AS1": "argininosuccinate", "ARG": "arginine", "FUM": "fumarate", "URE": "urea", "ATP": "ATP"}
out = {}
for cid, name in IDS.items():
    fn = os.path.join(RAW, cid + ".sdf")
    if not os.path.exists(fn): open(fn, "wb").write(urllib.request.urlopen(f"https://files.rcsb.org/ligands/download/{cid}_ideal.sdf", timeout=60).read())
    L = open(fn).read().splitlines(); na, nb = int(L[3][:3]), int(L[3][3:6]); at = [(float(l[0:10]), float(l[10:20]), float(l[20:30]), l[31:34].strip()) for l in L[4:4 + na]]
    keep = list(range(len(at))); idx = {o: n for n, o in enumerate(keep)}; bonds = []
    for l in L[4 + na:4 + na + nb]:
        a, b = int(l[0:3]) - 1, int(l[3:6]) - 1
        if a in idx and b in idx: bonds.append([idx[a], idx[b], int(l[6:9])])
    xyz = [[at[i][0] / 10, at[i][1] / 10, at[i][2] / 10] for i in keep]; c = [sum(v[k] for v in xyz) / len(xyz) for k in range(3)]
    out[cid] = dict(name=name, atoms=[[round(v[0] - c[0], 3), round(v[1] - c[1], 3), round(v[2] - c[2], 3), at[i][3]] for v, i in zip(xyz, keep)], bonds=bonds, url=f"https://www.rcsb.org/ligand/{cid}", license="CC0 1.0 (PDB Chemical Component Dictionary)")
    out[cid]["heavy"] = sum(1 for a in at if a[3] != "H"); print(cid, name, len(keep), out[cid]["heavy"], len(bonds))
json.dump(out, open(os.path.join(OUT, "ligands.json"), "w"), separators=(",", ":"))
