"""Glycolysis film: orient the four membrane proteins (GLUT4, MCT1, VDAC1, MPC) in the membrane. Coordinates CC0 (PDB). Output GLBs + atoms in nm.
Replaces tools/glycolysis_membrane.py, whose hydrophobic-belt search gave a wrong normal for MCT1 (83° off) and a tilted one for GLUT4 (24° off).
Membrane normal = main axis of the transmembrane helices / barrel strands (largest eigenvector of the summed CA(i)->CA(i+8) directions);
membrane mid-plane = centre of the most hydrophobic 30 Å slab along that normal; +y = the side named in SIDE (see the comments there).
usage: glycolysis_orient.py <raw pdb dir> <out dir> <site assets dir>"""
import json, sys, os, gzip, numpy as np
RAW, OUT, SITE = sys.argv[1], sys.argv[2], sys.argv[3]
here = os.path.dirname(os.path.abspath(__file__))
g = {}; _argv = sys.argv; sys.argv = [sys.argv[0], RAW, OUT]; exec(open(os.path.join(here, "pdb_membrane.py")).read().split("AXIS = {")[0], g); sys.argv = _argv   # reuse surface(), rot_to_y(), HYD, POL (file not modified)
EL = {"C": 0, "N": 1, "O": 2, "S": 3, "P": 4}
def read(pid):
    L = gzip.decompress(open(os.path.join(RAW, pid + ".cif.gz"), "rb").read()).decode().splitlines()
    i = next(k for k, l in enumerate(L) if l.startswith("_atom_site.")); cols = []
    while L[i].startswith("_atom_site."): cols.append(L[i].split(".", 1)[1].strip()); i += 1
    c = {k: j for j, k in enumerate(cols)}; A = []
    while i < len(L) and L[i].startswith(("ATOM", "HETATM")):
        r = L[i].split(); i += 1
        if r[c["type_symbol"]] in ("H", "D") or r[c["label_comp_id"]] == "HOH": continue
        s = r[c["label_seq_id"]]
        A.append(dict(p=[float(r[c["Cartn_x"]]), float(r[c["Cartn_y"]]), float(r[c["Cartn_z"]])], el=r[c["type_symbol"]].upper(), ent=r[c["label_entity_id"]], asym=r[c["label_asym_id"]], atom=r[c["label_atom_id"]], seq=int(s) if s not in ".?" else -1, res=r[c["label_comp_id"]]))
    return A
# key: (pdb, keep(atom), cytosol/"up" marker, note). up(A, d, mid) returns +1 if direction d points to the side that must become +y.
def termini_side(A, d, mid, ents):   # both chain ends of an MFS transporter / the N-terminal helices of MPC lie on one side
    v = 0
    for e in ents:
        ca = [a for a in A if a["ent"] == e and a["atom"] == "CA"]; v += (np.array(ca[0]["p"]) @ d - mid) + (np.array(ca[-1]["p"]) @ d - mid) if e in TWO_ENDS else (np.array(ca[0]["p"]) @ d - mid)
    return 1 if v > 0 else -1
TWO_ENDS = {"1"}
JOBS = {
 "glut4": ("7WSM", lambda a: a["ent"] in ("1", "2"), ["1"], "N- and C-terminus of GLUT4 are cytosolic (+y = cytosol); check: the N-glycan (entity 2) must come out at -y"),
 "mct1": ("7CKO", lambda a: a["ent"] in ("1", "2"), ["1"], "N- and C-terminus of MCT1 are cytosolic (+y = cytosol); check: basigin's Ig domain must come out at -y"),
 "vdac": ("6G6U", lambda a: a["ent"] == "1" and a["asym"] == "A", ["1"], "one VDAC1 barrel (chain A); which end faces the cytosol is debated -> side approximate"),
 "mpc": ("9MNY", lambda a: a["ent"] in ("1", "2"), ["1", "2"], "MPC1/MPC2 heterodimer without the antibody fragments; N-termini taken as the matrix side (+y) -> side approximate")}
meta = {}; prot = json.load(open(os.path.join(SITE, "proteins.json")))
for key, (pid, keep, ents, note) in JOBS.items():
    A = [a for a in read(pid) if keep(a)]; P = np.array([a["p"] for a in A])
    ca = [a for a in A if a["atom"] == "CA" and a["ent"] in ents]; ds = []
    for i in range(len(ca) - 8):
        a, b = ca[i], ca[i + 8]
        if a["asym"] != b["asym"] or b["seq"] - a["seq"] != 8: continue
        v = np.array(b["p"]) - np.array(a["p"]); n = np.linalg.norm(v)
        if n > 11: ds.append(v / n)        # straight stretch: helix (≈ 12 Å) or strand (≈ 26 Å)
    ds = np.array(ds); w, vec = np.linalg.eigh(ds.T @ ds); d = vec[:, -1]
    X = np.array([a["p"] for a in ca]); h = np.array([1.0 if a["res"] in g["HYD"] else -1.5 if a["res"] in g["POL"] else 0.0 for a in ca])
    t = X @ d; lo = t.min(); H = np.bincount(((t - lo) / 2).astype(int), weights=h); W = np.convolve(H, np.ones(15), "valid"); j = W.argmax(); mid = lo + (j + 7.5) * 2
    TWO_ENDS = {"1"} if key in ("glut4", "mct1", "vdac") else set()
    if termini_side(A, d, mid, ents) < 0: d = -d; mid = -mid
    R = g["rot_to_y"](d); Q = P @ R.T; Q[:, 1] -= mid; c = Q[[a["ent"] in ents for a in A]][:, [0, 2]].mean(0); Q[:, 0] -= c[0]; Q[:, 2] -= c[1]
    other = Q[[a["ent"] not in ents for a in A]]
    m = g["surface"](Q); m.apply_scale(0.1); m.export(os.path.join(OUT, f"{key}-full.glb")); np.save(os.path.join(OUT, f"{key}-atoms.npy"), Q / 10)
    json.dump(dict(unit="nm", n=len(Q), pos=np.round(Q / 10, 3).ravel().tolist(), el=[EL.get(a["el"], 5) for a in A]), open(os.path.join(SITE, "atoms", key + ".json"), "w"), separators=(",", ":"))
    meta[key] = dict(pdb=pid, normal="helix/strand axis", axis_eigen=round(float(w[-1] / len(ds)), 2), belt_score=round(float(W[j]), 1), plus_y_extent_nm=round(float(Q[:, 1].max()) / 10, 1), minus_y_extent_nm=round(float(-Q[:, 1].min()) / 10, 1),
                     width_nm=round(float(np.ptp(Q[:, [0, 2]], 0).max()) / 10, 1), tris=len(m.faces), atoms=len(Q), note=note, partner_mean_y_nm=(round(float(other[:, 1].mean()) / 10, 1) if len(other) else None))
    for p in prot:
        if p["key"] == key: p["atoms"] = len(Q); p["extent_nm"] = round(float(np.ptp(Q, 0).max()) / 10, 1)
    print(key, meta[key], flush=True)
json.dump(meta, open(os.path.join(OUT, "membrane.json"), "w"), indent=1); json.dump(meta, open(os.path.join(SITE, "membrane.json"), "w"), indent=1); json.dump(prot, open(os.path.join(SITE, "proteins.json"), "w"), indent=1)
