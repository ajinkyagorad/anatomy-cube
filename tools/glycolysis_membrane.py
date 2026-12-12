"""SUPERSEDED by tools/glycolysis_orient.py (this belt search gave a wrong normal for MCT1 and a tilted one for GLUT4). Kept for the record.
Orient glycolysis transporters with the functions of tools/pdb_membrane.py (not modified). +y = cytosol side.
GLUT4 / MCT1: extracellular side marked by the N-glycan (GLUT4) or the basigin Ig domains (MCT1). VDAC1, MPC: side approximate."""
import json, sys, os, numpy as np
RAW, OUT = sys.argv[1], sys.argv[2]
src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "pdb_membrane.py")).read().split("AXIS = {")[0]
g = {}; sys.argv = [sys.argv[0], RAW, OUT]; exec(src, g)
JOBS = {"glut4": ("7WSM", {"2"}, "ims", {"3"}), "mct1": ("7CKO", {"2"}, "ims", {"3"}), "vdac": ("6G6U", {"1"}, "matrix", {"2", "3", "4"}), "mpc": ("9MNY", {"1"}, "matrix", {"3", "4", "5", "6", "7"})}
meta = {}
for key, (pid, mark, side, drop) in JOBS.items():
    P, ent, res, nm = g["read"](pid); keep = ~np.isin(ent, list(drop)); P, ent, res, nm = P[keep], ent[keep], res[keep], nm[keep]
    d, mid, score = g["normal"](P, res, nm); mc = P[np.isin(ent, list(mark))].mean(0); up = (mc - mid * d) @ d
    if (side == "matrix") != (up > 0): d = -d; mid = -mid
    R = g["rot_to_y"](d); Q = P @ R.T; Q[:, 1] -= mid; xz = Q[:, [0, 2]].mean(0); Q[:, 0] -= xz[0]; Q[:, 2] -= xz[1]
    m = g["surface"](Q); m.apply_scale(0.1); m.export(os.path.join(OUT, f"{key}-full.glb"))
    meta[key] = dict(pdb=pid, membrane_score=round(float(score), 1), plus_y_extent_nm=round(float(Q[:, 1].max()) / 10, 1), minus_y_extent_nm=round(float(-Q[:, 1].min()) / 10, 1), tris=len(m.faces), atoms=len(Q))
    np.save(os.path.join(OUT, f"{key}-atoms.npy"), Q / 10); json.dump([str(e) for e in []], open(os.devnull, "w"))
    print(key, meta[key], flush=True)
json.dump(meta, open(os.path.join(OUT, "membrane.json"), "w"), indent=1)
