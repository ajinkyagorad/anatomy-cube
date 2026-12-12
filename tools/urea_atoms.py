"""Atom files (Å, centred like tools/pdb_surface.py) for the urea-cycle enzymes. CC0 (PDB)."""
import json, sys, os, gzip, numpy as np
RAW, OUT = sys.argv[1], sys.argv[2]; EL = {"C": 0, "N": 1, "O": 2, "S": 3, "P": 4}
for key, pid in [a.split(':') for a in sys.argv[3:]]:
    L = gzip.decompress(open(os.path.join(RAW, pid + ".cif.gz"), "rb").read()).decode().splitlines()
    i = next(k for k, l in enumerate(L) if l.startswith("_atom_site.")); cols = []
    while L[i].startswith("_atom_site."): cols.append(L[i].split(".", 1)[1].strip()); i += 1
    c = {k: j for j, k in enumerate(cols)}; P = []; E = []
    while i < len(L) and L[i].startswith(("ATOM", "HETATM")):
        r = L[i].split(); i += 1
        if r[c["type_symbol"]] in ("H", "D") or r[c["label_comp_id"]] == "HOH": continue
        P.append([float(r[c["Cartn_x"]]), float(r[c["Cartn_y"]]), float(r[c["Cartn_z"]])]); E.append(EL.get(r[c["type_symbol"]].upper(), 5))
    P = np.array(P); P -= P.mean(0)
    json.dump(dict(unit="A", n=len(P), pos=np.round(P, 2).ravel().tolist(), el=E), open(os.path.join(OUT, key + ".json"), "w"), separators=(",", ":")); print(key, len(P))
