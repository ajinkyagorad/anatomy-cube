"""PPP: per-protein atom files (Å, centred on the atom mean = same frame as tools/pdb_surface.py meshes). CC0 (PDB)."""
import json, sys, os, gzip, numpy as np
RAW, OUT = sys.argv[1], sys.argv[2]; EL = {"C": 0, "N": 1, "O": 2, "S": 3, "P": 4}
for kp in sys.argv[3:]:
    key, pid = kp.split(":"); L = gzip.decompress(open(os.path.join(RAW, pid + ".cif.gz"), "rb").read()).decode().splitlines()
    i = next(k for k, l in enumerate(L) if l.startswith("_atom_site.")); cols = []
    while L[i].startswith("_atom_site."): cols.append(L[i].split(".", 1)[1].strip()); i += 1
    c = {k: j for j, k in enumerate(cols)}; A = []
    while i < len(L) and L[i].startswith(("ATOM", "HETATM")):
        r = L[i].split(); i += 1
        if r[c["type_symbol"]] in ("H", "D") or r[c["label_comp_id"]] == "HOH": continue
        A.append((float(r[c["Cartn_x"]]), float(r[c["Cartn_y"]]), float(r[c["Cartn_z"]]), r[c["type_symbol"]].upper()))
    P = np.array([a[:3] for a in A]); P -= P.mean(0)
    json.dump(dict(unit="A", n=len(P), pos=np.round(P, 2).ravel().tolist(), el=[EL.get(a[3], 5) for a in A]), open(os.path.join(OUT, key + ".json"), "w"), separators=(",", ":")); print(key, len(P))
