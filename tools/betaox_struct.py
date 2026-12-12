"""β-oxidation proteins: PDB (CC0) or AlphaFold DB (CC BY 4.0) -> surface GLB (nm) + atoms JSON (nm) + metadata.
Membrane proteins are oriented by a hydrophobic-belt search (membrane normal = +y, +y = the side named in 'up')."""
import json, sys, os, gzip, urllib.request, numpy as np, trimesh
from scipy.ndimage import gaussian_filter
from skimage.measure import marching_cubes
RAW, OUT, ATOMS = sys.argv[1:4]
get = lambda u: urllib.request.urlopen(urllib.request.Request(u, headers={"User-Agent": "Mozilla/5.0"}), timeout=180).read()
HYD = set("LEU ILE VAL PHE MET TRP ALA".split()); POL = set("LYS ARG ASP GLU".split()); EL = {"C": 0, "N": 1, "O": 2, "S": 3, "P": 4}
# key: (source id, gene, uniprot, membrane rule)   rule: None | ('big', 'up') largest mass on +y | ('nterm', 'down') N-terminus on -y
ONLY = sys.argv[4:]
JOBS = [("acsl1", "AF:P33121", "ACSL1", None), ("cpt1b", "AF:Q92523", "CPT1B", "tm"), ("cact", "AF:O43772", "SLC25A20", "nterm"),
        ("cpt2", "2DEB", "CPT2", None), ("vlcad", "2UXW", "ACADVL", None), ("tfp", "6DV2", "HADHA/HADHB", None), ("mcad", "8SGP", "ACADM", None), ("scad", "7Y0B", "ACADS", None),
        ("echs1", "8ZRU", "ECHS1", None), ("hadh", "3RQS", "HADH", None), ("acaa2", "4C2J", "ACAA2", None), ("etf", "1EFV", "ETFA/ETFB", None), ("etfdh", "2GMH", "ETFDH", "big"), ("vdac", "6G6U", "VDAC1", "barrel")]
ONECHAIN = {"6G6U"}   # entries where only the first polymer chain is used (the deposited assembly is a crystal dimer)
def load(src):
    fn = os.path.join(RAW, src.replace(":", "_") + ".cif.gz")
    if not os.path.exists(fn):
        if src.startswith("AF:"):
            d = json.loads(get(f"https://alphafold.ebi.ac.uk/api/prediction/{src[3:]}"))[0]; b = gzip.compress(get(d["cifUrl"]))
        else:
            try: b = get(f"https://files.rcsb.org/download/{src}-assembly1.cif.gz")
            except Exception: b = get(f"https://files.rcsb.org/download/{src}.cif.gz")
        open(fn, "wb").write(b)
    L = gzip.decompress(open(fn, "rb").read()).decode().splitlines(); i = next(k for k, l in enumerate(L) if l.startswith("_atom_site.")); cols = []
    while L[i].startswith("_atom_site."): cols.append(L[i].split(".", 1)[1].strip()); i += 1
    c = {k: j for j, k in enumerate(cols)}; A = []; first = None
    while i < len(L) and L[i].startswith(("ATOM", "HETATM")):
        r = L[i].split(); i += 1
        if r[c["type_symbol"]] in ("H", "D") or r[c["label_comp_id"]] == "HOH": continue
        if src in ONECHAIN:
            first = first or r[c["label_asym_id"]]
            if r[c["label_asym_id"]] != first or r[0] != "ATOM": continue
        if src.startswith("AF:") and float(r[c["B_iso_or_equiv"]]) < 50: continue   # drop low-confidence (pLDDT < 50) regions of predicted models
        A.append((float(r[c["Cartn_x"]]), float(r[c["Cartn_y"]]), float(r[c["Cartn_z"]]), r[c["type_symbol"]].upper(), r[c["label_comp_id"]], r[c["label_atom_id"]], int(r[c["label_seq_id"]]) if r[c["label_seq_id"]] not in ".?" else 0))
    return A
def normal(P, res, nm):
    ca = nm == "CA"; X = P[ca]; h = np.where(np.isin(res[ca], list(HYD)), 1.0, np.where(np.isin(res[ca], list(POL)), -1.5, 0.0))
    n = 1500; k = np.arange(n) + .5; phi = np.arccos(1 - k / n); th = np.pi * (1 + 5 ** .5) * k
    D = np.stack([np.cos(th) * np.sin(phi), np.sin(th) * np.sin(phi), np.cos(phi)], 1); best = (-1e9, None, 0)
    for d in D:
        t = X @ d; lo = t.min(); b = ((t - lo) / 2).astype(int); W = np.convolve(np.bincount(b, weights=h), np.ones(15), "valid"); j = W.argmax()
        if W[j] > best[0]: best = (W[j], d, lo + (j + 7.5) * 2)
    return best[1], best[2], best[0]
def rot_to_y(d):
    y = np.array([0, 1.0, 0]); v = np.cross(d, y); s = np.linalg.norm(v); c = d @ y
    if s < 1e-8: return np.eye(3) if c > 0 else np.diag([1, -1, -1])
    K = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]]); return np.eye(3) + K + K @ K * ((1 - c) / s ** 2)
def surface(P, h):
    lo = P.min(0) - 8; dims = np.ceil((P.max(0) + 8 - lo) / h).astype(int) + 1
    G = np.zeros(dims, np.float32); np.add.at(G, tuple(np.round((P - lo) / h).astype(int).T), 1.0); G = gaussian_filter(G, 2.4 / h)
    v, f, _, _ = marching_cubes(G, level=G.max() * (0.08 if len(P) < 30000 else 0.06), spacing=(h, h, h)); v += lo
    m = trimesh.Trimesh(v, f[:, ::-1]); return trimesh.util.concatenate([x for x in m.split(only_watertight=False) if len(x.faces) > 200])
man = []
for key, src, gene, rule in JOBS:
    if ONLY and key not in ONLY:
        prev = json.load(open(os.path.join(OUT, 'proteins-betaox.json'))); man.append(next(r for r in prev if r['key'] == key)); continue
    A = load(src); P = np.array([a[:3] for a in A]); res = np.array([a[4] for a in A]); nm = np.array([a[5] for a in A]); seq = np.array([a[6] for a in A])
    info = {}
    if rule == "tm":   # CPT1B: UniProt Q92523 TM 48-73 and 103-122; 123-772 cytoplasmic -> normal from TM centroid to the cytoplasmic domain
        tm = ((seq >= 48) & (seq <= 73)) | ((seq >= 103) & (seq <= 122)); a0 = P[tm].mean(0); cyt = P[seq >= 123].mean(0); d = (cyt - a0) / np.linalg.norm(cyt - a0)
        Q = P @ rot_to_y(d).T; Q[:, 1] -= a0 @ d; xz = Q[tm][:, [0, 2]].mean(0); Q[:, 0] -= xz[0]; Q[:, 2] -= xz[1]; info = dict(up_extent_nm=round(float(Q[:, 1].max()) / 10, 1), down_extent_nm=round(float(-Q[:, 1].min()) / 10, 1), orient="UniProt TM 48-73, 103-122")
    elif rule == "barrel":   # β-barrel pore: axis = direction of smallest Cα spread; C-terminus placed on -y (VDAC1: C-terminus faces the intermembrane space)
        X = P[nm == "CA"]; c0 = X.mean(0); d = np.linalg.eigh(np.cov((X - c0).T))[1][:, 0]; Q = (P - c0) @ rot_to_y(d).T
        if Q[seq == seq.max(), 1].mean() > 0: Q[:, 1] *= -1; Q[:, 0] *= -1
        info = dict(up_extent_nm=round(float(Q[:, 1].max()) / 10, 1), down_extent_nm=round(float(-Q[:, 1].min()) / 10, 1), orient="barrel axis from Calpha principal axes; C-terminus toward the intermembrane space")
    elif rule:
        d, mid, score = normal(P, res, nm); Q = P @ rot_to_y(d).T; Q[:, 1] -= mid
        if rule == "big" and (Q[:, 1] > 0).sum() < (Q[:, 1] < 0).sum(): Q[:, 1] *= -1; Q[:, 0] *= -1
        if rule == "nterm" and Q[seq == seq[seq > 0].min(), 1].mean() > 0: Q[:, 1] *= -1; Q[:, 0] *= -1
        xz = Q[:, [0, 2]].mean(0); Q[:, 0] -= xz[0]; Q[:, 2] -= xz[1]; info = dict(membrane_score=round(float(score), 1), up_extent_nm=round(float(Q[:, 1].max()) / 10, 1), down_extent_nm=round(float(-Q[:, 1].min()) / 10, 1))
    else: Q = P - P.mean(0)
    m = surface(Q, 2.0 if len(Q) < 30000 else 3.0); m.apply_scale(0.1); m.export(os.path.join(OUT, f"{key}-full.glb"))
    json.dump(dict(unit="nm", n=len(Q), pos=np.round(Q / 10, 2).ravel().tolist(), el=[EL.get(a[3], 5) for a in A]), open(os.path.join(ATOMS, key + ".json"), "w"), separators=(",", ":"))
    if src.startswith("AF:"):
        u = src[3:]; rec = dict(key=key, pdb=f"AF-{u}", gene=gene, title=f"AlphaFold DB model of human {gene} (UniProt {u})", organism="Homo sapiens", method="PREDICTED (AlphaFold DB v6; pLDDT<50 regions removed)", resolution=None,
                                citation="Jumper et al. 2021 Nature; Varadi et al. 2024 NAR", url=f"https://alphafold.ebi.ac.uk/entry/{u}", license="CC BY 4.0 (AlphaFold DB, EMBL-EBI)")
    else:
        meta = json.loads(get(f"https://data.rcsb.org/rest/v1/core/entry/{src}")); pol = json.loads(get(f"https://data.rcsb.org/rest/v1/core/polymer_entity/{src}/1")); cit = meta.get("rcsb_primary_citation", {})
        rec = dict(key=key, pdb=src, gene=gene, title=meta["struct"]["title"], organism=(pol.get("rcsb_entity_source_organism") or [{}])[0].get("scientific_name"), method=meta["exptl"][0]["method"],
                   resolution=(meta["rcsb_entry_info"].get("resolution_combined") or [None])[0], citation=f"{(cit.get('rcsb_authors') or ['?'])[0]} et al. {cit.get('rcsb_journal_abbrev') or ''} {cit.get('year') or ''}".strip(), url=f"https://www.rcsb.org/structure/{src}", license="CC0 1.0 (PDB)")
    rec.update(atoms=len(Q), extent_nm=round(float(np.ptp(Q, 0).max()) / 10, 1), surface_tris_full=len(m.faces), **info); man.append(rec); print(key, rec["pdb"], rec["organism"], len(Q), "atoms", rec["extent_nm"], "nm", info, flush=True)
json.dump(man, open(os.path.join(OUT, "proteins-betaox.json"), "w"), indent=1)
