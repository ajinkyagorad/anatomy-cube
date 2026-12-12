"""β-oxidation small molecules: PDB Chemical Component Dictionary ideal coordinates (CC0) -> ligands.json (nm, heavy atoms, centred).
Palmitoyl-L-carnitine is not in the CCD: it is JOINED here from the CCD structures of palmitic acid (PLM) and L-carnitine (152)
by one ester bond (RECONSTRUCTED; ester geometry: C-O 1.45 Å, C-O-C 117°, Z conformation).
usage: betaox_ccd.py <raw dir> <out dir>"""
import json, sys, os, urllib.request, numpy as np
RAW, OUT = sys.argv[1], sys.argv[2]; os.makedirs(RAW, exist_ok=True)
IDS = {"PLM": "palmitate (C16 fatty acid)", "PKZ": "palmitoyl-CoA (C16)", "MYA": "myristoyl-CoA (C14)", "DCC": "lauroyl-CoA (C12)", "MFK": "decanoyl-CoA (C10)", "CO8": "octanoyl-CoA (C8)", "HXC": "hexanoyl-CoA (C6)", "BCO": "butyryl-CoA (C4)",
       "COO": "crotonyl-CoA (C4 enoyl-CoA)", "3HC": "3-hydroxybutanoyl-CoA (C4)", "CAA": "acetoacetyl-CoA (C4 3-ketoacyl-CoA)",
       "ACO": "acetyl-CoA (C2)", "152": "L-carnitine", "NAI": "NADH", "FAD": "FAD", "COA": "coenzyme A"}
def read(cid):
    fn = os.path.join(RAW, cid + ".sdf")
    if not os.path.exists(fn): open(fn, "wb").write(urllib.request.urlopen(f"https://files.rcsb.org/ligands/download/{cid}_ideal.sdf", timeout=60).read())
    L = open(fn).read().splitlines(); na, nb = int(L[3][:3]), int(L[3][3:6]); at = [(float(l[0:10]), float(l[10:20]), float(l[20:30]), l[31:34].strip()) for l in L[4:4 + na]]
    keep = [i for i, a in enumerate(at) if a[3] != "H"]; idx = {o: n for n, o in enumerate(keep)}; bonds = []
    for l in L[4 + na:4 + na + nb]:
        a, b = int(l[0:3]) - 1, int(l[3:6]) - 1
        if a in idx and b in idx: bonds.append([idx[a], idx[b], int(l[6:9])])
    return np.array([at[i][:3] for i in keep]), [at[i][3] for i in keep], bonds   # Å
def pack(name, X, el, bonds, **kw):
    X = (X - X.mean(0)) / 10
    return dict(name=name, atoms=[[round(float(v[0]), 3), round(float(v[1]), 3), round(float(v[2]), 3), e] for v, e in zip(X, el)], bonds=bonds, **kw)
def nb(bonds, i): return [(b if a == i else a, o) for a, b, o in bonds if i in (a, b)]
def rot(a, b):   # rotation taking unit a to unit b
    v = np.cross(a, b); s = np.linalg.norm(v); c = a @ b
    if s < 1e-9: return np.eye(3)
    K = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]]); return np.eye(3) + K + K @ K * ((1 - c) / s ** 2)
def axis_rot(k, t):
    K = np.array([[0, -k[2], k[1]], [k[2], 0, -k[0]], [-k[1], k[0], 0]]); return np.eye(3) + np.sin(t) * K + (1 - np.cos(t)) * K @ K
def palmitoylcarnitine(P, C):
    X, el, B = P; Y, el2, B2 = C; u = lambda v: v / np.linalg.norm(v)
    c1 = next(i for i, e in enumerate(el) if e == "C" and sum(el[j] == "O" for j, _ in nb(B, i)) == 2)          # carboxyl carbon of palmitate
    oe = next(j for j, o in nb(B, c1) if el[j] == "O" and o == 1); od = next(j for j, o in nb(B, c1) if el[j] == "O" and o == 2)   # ester O, carbonyl O
    oh = next(i for i, e in enumerate(el2) if e == "O" and len(nb(B2, i)) == 1 and sum(el2[j] == "O" for j, _ in nb(B2, nb(B2, i)[0][0])) == 1)   # carnitine hydroxyl O
    c3 = nb(B2, oh)[0][0]
    back = u(X[c1] - X[oe]); w = X[od] - X[oe]; w = u(w - (w @ back) * back); ang = np.radians(117); d = np.cos(ang) * back + np.sin(ang) * w   # direction O(ester) -> C3
    R = rot(u(Y[c3] - Y[oh]), d); Z = (Y - Y[oh]) @ R.T; best = None
    for t in np.linspace(0, 2 * np.pi, 72, endpoint=False):
        Q = Z @ axis_rot(d, t).T * (1.45 / np.linalg.norm(Z[c3])) ** 0 ; Q = Q + X[oe]; Q += d * (1.45 - np.linalg.norm(Q[c3] - X[oe]))
        others = [i for i in range(len(Q)) if i not in (oh, c3)]; dm = min(np.linalg.norm(Q[i] - X[j]) for i in others for j in range(len(X)))
        if best is None or dm > best[0]: best = (dm, Q)
    Q = best[1]; keep = [i for i in range(len(Y)) if i != oh]; m = {o: len(X) + n for n, o in enumerate(keep)}
    bonds = [list(b) for b in B] + [[m[a], m[b], o] for a, b, o in B2 if a != oh and b != oh] + [[oe, m[c3], 1]]
    print("palmitoylcarnitine: ester C-O", round(float(np.linalg.norm(Q[c3] - X[oe])), 2), "Å, closest non-bonded contact", round(float(best[0]), 2), "Å")
    return np.vstack([X, Q[keep]]), el + [el2[i] for i in keep], bonds
out = {}; raw = {}
for cid, name in IDS.items():
    raw[cid] = read(cid); out[cid] = pack(name, *raw[cid], url=f"https://www.rcsb.org/ligand/{cid}", license="CC0 1.0 (PDB CCD)", tag="OBSERVED"); print(cid, name, len(raw[cid][1]))
out["PCAR"] = pack("palmitoyl-L-carnitine (C16)", *palmitoylcarnitine(raw["PLM"], raw["152"]), url="https://www.rcsb.org/ligand/PLM", license="CC0 1.0 (built from PDB CCD PLM + 152)", tag="RECONSTRUCTED",
                   note="not in the CCD; joined from CCD palmitic acid (PLM) and L-carnitine (152) by one ester bond, geometry approximate")
print("PCAR", len(out["PCAR"]["atoms"]))
json.dump(out, open(os.path.join(OUT, "ligands.json"), "w"), separators=(",", ":"))
