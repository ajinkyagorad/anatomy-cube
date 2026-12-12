"""Atom files (same frames as the glycolysis surfaces) for tap-to-load. CC0 (PDB)."""
import json, sys, os, numpy as np
RAW, OUT = sys.argv[1], sys.argv[2]; os.makedirs(OUT, exist_ok=True)
here = os.path.dirname(os.path.abspath(__file__))
ns = {}; exec(open(os.path.join(here, "dump_atoms.py")).read().split("# matrix enzymes")[0].replace("RAW, OUT = sys.argv[1], sys.argv[2]", ""), dict(ns, **{"sys": sys}), ns) if False else None
EL = {"C": 0, "N": 1, "O": 2, "S": 3, "P": 4}
import gzip
def rows(pid):
    L = gzip.decompress(open(os.path.join(RAW, pid + ".cif.gz"), "rb").read()).decode().splitlines()
    i = next(k for k, l in enumerate(L) if l.startswith("_atom_site.")); cols = []
    while L[i].startswith("_atom_site."): cols.append(L[i].split(".", 1)[1].strip()); i += 1
    c = {k: j for j, k in enumerate(cols)}; out = []
    while i < len(L) and L[i].startswith(("ATOM", "HETATM")):
        r = L[i].split(); i += 1
        if r[c["type_symbol"]] in ("H", "D") or r[c["label_comp_id"]] == "HOH": continue
        out.append((float(r[c["Cartn_x"]]), float(r[c["Cartn_y"]]), float(r[c["Cartn_z"]]), r[c["type_symbol"]].upper(), r[c["label_entity_id"]]))
    return out
def save(key, P, el, unit):
    json.dump(dict(unit=unit, n=len(P), pos=np.round(P, 2).ravel().tolist(), el=[EL.get(e, 5) for e in el]), open(os.path.join(OUT, key + ".json"), "w"), separators=(",", ":")); print(key, len(P), unit)
for key, pid in [("hk", "2NZT"), ("gpi", "9FCW"), ("pfk", "4OMT"), ("ald", "5KY6"), ("tpi", "9FFC"), ("gapdh", "1U8F"), ("pgk", "2WZB"), ("pgam", "4GPZ"), ("eno", "2XSX"), ("ldh", "5W8J")]:
    A = rows(pid); P = np.array([a[:3] for a in A]); P -= P.mean(0); save(key, P, [a[3] for a in A], "A")
# membrane proteins (GLUT4, MCT1, VDAC1, MPC): their atom files are written by tools/glycolysis_orient.py, in the same frame as their surfaces.
# pyruvate kinase: replaced by PKM1 (3SRF), see tools/glycolysis_pkm1.sh
