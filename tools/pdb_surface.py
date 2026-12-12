"""PDB (CC0) -> Gaussian-density molecular surface GLB (OBSERVED atoms, RECONSTRUCTED surface)."""
import json, sys, os, gzip, urllib.request, numpy as np, trimesh
from scipy.ndimage import gaussian_filter
from skimage.measure import marching_cubes
RAW, OUT = sys.argv[1], sys.argv[2]; jobs = [a.split(":") for a in sys.argv[3:]]
get = lambda u: urllib.request.urlopen(urllib.request.Request(u, headers={"User-Agent": "Mozilla/5.0"}), timeout=180).read()
def atoms(pid):
    fn = os.path.join(RAW, pid + ".cif.gz")
    if not os.path.exists(fn):
        try: b = get(f"https://files.rcsb.org/download/{pid}-assembly1.cif.gz"); src = "assembly1"
        except Exception: b = get(f"https://files.rcsb.org/download/{pid}.cif.gz"); src = "entry"
        open(fn, "wb").write(b); open(fn + ".src", "w").write(src)
    L = gzip.decompress(open(fn, "rb").read()).decode().splitlines(); cols = []; i = 0
    while not L[i].startswith("_atom_site."): i += 1
    while L[i].startswith("_atom_site."): cols.append(L[i].split(".", 1)[1].strip()); i += 1
    c = {k: j for j, k in enumerate(cols)}; P = []
    while i < len(L) and L[i].startswith(("ATOM", "HETATM")):
        r = L[i].split(); i += 1
        if r[c["type_symbol"]] in ("H", "D") or r[c["label_comp_id"]] == "HOH": continue
        if r[0] == "HETATM" and len(P) == 0: pass
        P.append((float(r[c["Cartn_x"]]), float(r[c["Cartn_y"]]), float(r[c["Cartn_z"]])))
    return np.array(P), open(fn + ".src").read()
man = []
for key, pid, gene in jobs:
    meta = json.loads(get(f"https://data.rcsb.org/rest/v1/core/entry/{pid}"))
    P, src = atoms(pid); P -= P.mean(0)
    h = 2.0 if len(P) < 30000 else 3.0
    lo = P.min(0) - 8; dims = np.ceil((P.max(0) + 8 - lo) / h).astype(int) + 1
    G = np.zeros(dims, np.float32); idx = np.round((P - lo) / h).astype(int)
    np.add.at(G, tuple(idx.T), 1.0); G = gaussian_filter(G, 2.4 / h)
    lvl = G.max() * 0.08 if len(P) < 30000 else G.max() * 0.06
    v, f, n, _ = marching_cubes(G, level=lvl, spacing=(h, h, h)); v += lo
    m = trimesh.Trimesh(v, f[:, ::-1], process=True)
    comps = m.split(only_watertight=False); m = trimesh.util.concatenate([x for x in comps if len(x.faces) > 200])
    m.export(os.path.join(OUT, f"{key}-full.glb"))
    pol = json.loads(get(f"https://data.rcsb.org/rest/v1/core/polymer_entity/{pid}/1"))
    org = (pol.get("rcsb_entity_source_organism") or [{}])[0].get("scientific_name")
    cit = meta.get("rcsb_primary_citation", {})
    rec = dict(key=key, pdb=pid, gene=gene, title=meta["struct"]["title"], organism=org, method=meta["exptl"][0]["method"],
               resolution=(meta["rcsb_entry_info"].get("resolution_combined") or [None])[0], atoms=len(P), coords=src,
               extent_nm=round(float(np.ptp(P, 0).max()) / 10, 1), surface_tris_full=len(m.faces),
               citation=f"{(cit.get('rcsb_authors') or ['?'])[0]} et al. {cit.get('rcsb_journal_abbrev') or ''} {cit.get('year') or ''}".strip(),
               doi=cit.get("pdbx_database_id_DOI"), url=f"https://www.rcsb.org/structure/{pid}", license="CC0 1.0 (PDB)")
    man.append(rec); print(key, pid, org, len(P), "atoms", len(m.faces), "tris", rec["extent_nm"], "nm", flush=True)
json.dump(man, open(os.path.join(OUT, "proteins.json"), "w"), indent=1)
