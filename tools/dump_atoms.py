"""Per-protein atom files for on-demand 'show real structure' (same frame as the surface meshes). CC0 (PDB)."""
import json, sys, os, gzip, numpy as np
RAW, OUT = sys.argv[1], sys.argv[2]
EL = {"C": 0, "N": 1, "O": 2, "S": 3, "P": 4}
def rows(pid):
    L = gzip.decompress(open(os.path.join(RAW, pid + ".cif.gz"), "rb").read()).decode().splitlines()
    i = next(k for k, l in enumerate(L) if l.startswith("_atom_site.")); cols = []
    while L[i].startswith("_atom_site."): cols.append(L[i].split(".", 1)[1].strip()); i += 1
    c = {k: j for j, k in enumerate(cols)}; out = []
    while i < len(L) and L[i].startswith(("ATOM", "HETATM")):
        r = L[i].split(); i += 1
        if r[c["type_symbol"]] in ("H", "D") or r[c["label_comp_id"]] == "HOH": continue
        out.append((float(r[c["Cartn_x"]]), float(r[c["Cartn_y"]]), float(r[c["Cartn_z"]]), r[c["type_symbol"]].upper(), r[c["label_entity_id"]], r[c["label_comp_id"]], r[c["label_atom_id"]]))
    return out
def save(key, P, el, unit):
    json.dump(dict(unit=unit, n=len(P), pos=np.round(P, 2).ravel().tolist(), el=[EL.get(e, 5) for e in el]), open(os.path.join(OUT, key + ".json"), "w"), separators=(",", ":"))
    print(key, len(P), unit)
# matrix enzymes: Å, centred on the atom mean (same as tools/pdb_surface.py)
for key, pid in [("cs", "8ZVU"), ("aco", "7ACN"), ("idh", "6L59"), ("ogdh", "7WGR"), ("scs", "6WCV"), ("fh", "5UPP"), ("mdh", "2DFD"), ("cytc", "3ZCF")]:
    A = rows(pid); P = np.array([a[:3] for a in A]); P -= P.mean(0); save(key, P, [a[3] for a in A], "A")
# membrane complexes: nm, same orientation as tools/pdb_membrane.py
src = open(os.path.join(os.path.dirname(__file__), "pdb_membrane.py")).read().split("AXIS = {")[0]
g = {}; sys.argv = [sys.argv[0], RAW, OUT]; exec(src, g)
AXIS = {"atpase": ["9"], "sdh": ["3", "4"]}
for key, (pid, mark, side, drop, rotor) in g["JOBS"].items():
    A = [a for a in rows(pid) if a[4] not in drop]; P = np.array([a[:3] for a in A]); ent = np.array([a[4] for a in A]); res = np.array([a[5] for a in A]); nm = np.array([a[6] for a in A])
    if key in AXIS: a0 = P[np.isin(ent, AXIS[key])].mean(0); mc = P[np.isin(ent, list(mark))].mean(0); d = (mc - a0) / np.linalg.norm(mc - a0); mid = a0 @ d
    else: d, mid, _ = g["normal"](P, res, nm)
    mc = P[np.isin(ent, list(mark))].mean(0); up = (mc - mid * d) @ d
    if (side == "matrix") != (up > 0): d = -d; mid = -mid
    R = g["rot_to_y"](d); Q = P @ R.T; Q[:, 1] -= mid; xz = Q[:, [0, 2]].mean(0); Q[:, 0] -= xz[0]; Q[:, 2] -= xz[1]
    if rotor:
        for suf, sel in (("-stator", ~np.isin(ent, list(rotor))), ("-rotor", np.isin(ent, list(rotor)))): save(key + suf, Q[sel] / 10, [a[3] for a, s in zip(A, sel) if s], "nm")
    else: save(key, Q / 10, [a[3] for a in A], "nm")
