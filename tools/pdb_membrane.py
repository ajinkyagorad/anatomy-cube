"""Orient inner-membrane complexes: hydrophobic-belt search for the membrane normal (RECONSTRUCTED placement),
matrix side from a marker subunit; ATP synthase split into rotor/stator. Coordinates CC0 (PDB). Output GLBs in nm."""
import json, sys, os, gzip, shlex, numpy as np, trimesh
from scipy.ndimage import gaussian_filter
from skimage.measure import marching_cubes
RAW, OUT = sys.argv[1], sys.argv[2]
HYD = set("LEU ILE VAL PHE MET TRP ALA".split()); POL = set("LYS ARG ASP GLU".split())
JOBS = {  # key: (pdb, matrix-marker entity ids, marker means 'matrix' or 'ims', drop entities, rotor entities)
 "c1": ("5XTD", {"1"}, "matrix", set(), set()), "c3": ("5XTE", {"10", "11"}, "matrix", set(), set()),
 "c4": ("5Z62", {"2"}, "ims", set(), set()), "sdh": ("8GS8", {"1"}, "matrix", set(), set()),
 "atpase": ("8H9S", {"4", "5"}, "matrix", {"7"}, {"6", "9", "10", "11"})}
def read(pid):
    L = gzip.decompress(open(os.path.join(RAW, pid + ".cif.gz"), "rb").read()).decode().splitlines()
    i = next(k for k, l in enumerate(L) if l.startswith("_atom_site."))
    cols = []
    while L[i].startswith("_atom_site."): cols.append(L[i].split(".", 1)[1].strip()); i += 1
    c = {k: j for j, k in enumerate(cols)}; A = []
    while i < len(L) and L[i].startswith(("ATOM", "HETATM")):
        r = L[i].split(); i += 1
        if r[c["type_symbol"]] in ("H", "D") or r[c["label_comp_id"]] == "HOH": continue
        A.append((float(r[c["Cartn_x"]]), float(r[c["Cartn_y"]]), float(r[c["Cartn_z"]]), r[c["label_entity_id"]], r[c["label_comp_id"]], r[c["label_atom_id"]]))
    P = np.array([a[:3] for a in A]); ent = np.array([a[3] for a in A]); res = np.array([a[4] for a in A]); nm = np.array([a[5] for a in A])
    return P, ent, res, nm
def normal(P, res, nm):
    ca = nm == "CA"; X = P[ca]; h = np.where(np.isin(res[ca], list(HYD)), 1.0, np.where(np.isin(res[ca], list(POL)), -1.5, 0.0))
    n = 1500; k = np.arange(n) + .5; phi = np.arccos(1 - k / n); th = np.pi * (1 + 5 ** .5) * k  # hemisphere
    D = np.stack([np.cos(th) * np.sin(phi), np.sin(th) * np.sin(phi), np.cos(phi)], 1); best = (-1e9, None, 0)
    for d in D:
        t = X @ d; lo = t.min(); b = ((t - lo) / 2).astype(int); H = np.bincount(b, weights=h); W = np.convolve(H, np.ones(15), "valid")
        j = W.argmax()
        if W[j] > best[0]: best = (W[j], d, lo + (j + 7.5) * 2)
    return best[1], best[2], best[0]
def surface(P, h=2.5):
    lo = P.min(0) - 8; dims = np.ceil((P.max(0) + 8 - lo) / h).astype(int) + 1
    G = np.zeros(dims, np.float32); np.add.at(G, tuple(np.round((P - lo) / h).astype(int).T), 1.0); G = gaussian_filter(G, 2.4 / h)
    v, f, _, _ = marching_cubes(G, level=G.max() * 0.07, spacing=(h, h, h)); v += lo
    m = trimesh.Trimesh(v, f[:, ::-1]); return trimesh.util.concatenate([x for x in m.split(only_watertight=False) if len(x.faces) > 200])
def rot_to_y(d):
    y = np.array([0, 1.0, 0]); v = np.cross(d, y); s = np.linalg.norm(v); c = d @ y
    if s < 1e-8: return np.eye(3) if c > 0 else np.diag([1, -1, -1])
    K = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]]); return np.eye(3) + K + K @ K * ((1 - c) / s ** 2)
AXIS = {"atpase": ["9"], "sdh": ["3", "4"]}
meta = {}
for key, (pid, mark, side, drop, rotor) in JOBS.items():
    P, ent, res, nm = read(pid); keep = ~np.isin(ent, list(drop)); P, ent, res, nm = P[keep], ent[keep], res[keep], nm[keep]
    if key in AXIS:  # membrane anchor subunits known: normal = anchor centroid -> matrix subunit centroid
        a = P[np.isin(ent, AXIS[key])].mean(0); mcen = P[np.isin(ent, list(mark))].mean(0); d = (mcen - a) / np.linalg.norm(mcen - a); mid = a @ d; score = -1
    else: d, mid, score = normal(P, res, nm)
    mc = P[np.isin(ent, list(mark))].mean(0); up = (mc - mid * d) @ d
    if (side == "matrix") != (up > 0): d = -d; mid = -mid
    R = rot_to_y(d); Q = (P @ R.T); Q[:, 1] -= mid; xz = Q[:, [0, 2]].mean(0); Q[:, 0] -= xz[0]; Q[:, 2] -= xz[1]
    parts = {"": np.ones(len(Q), bool)} if not rotor else {"-stator": ~np.isin(ent, list(rotor)), "-rotor": np.isin(ent, list(rotor))}
    info = dict(pdb=pid, membrane_score=round(float(score), 1), matrix_extent_nm=round(float(Q[:, 1].max()) / 10, 1), ims_extent_nm=round(float(-Q[:, 1].min()) / 10, 1), dropped=sorted(drop))
    if rotor:
        c = Q[np.isin(ent, ["9"])]; info["rotor_axis_xz_nm"] = (c[:, [0, 2]].mean(0) / 10).round(2).tolist()
    for suf, sel in parts.items():
        m = surface(Q[sel]); m.apply_scale(0.1); m.export(os.path.join(OUT, f"{key}{suf}-full.glb")); info["tris" + suf] = len(m.faces)
    meta[key] = info; print(key, info, flush=True)
json.dump(meta, open(os.path.join(OUT, "membrane.json"), "w"), indent=1)
