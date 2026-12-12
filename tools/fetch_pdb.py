"""Fetch PDB biological assembly 1 (CC0) and write compact atom JSON + coarse beads for the preview."""
import json, sys, os, urllib.request, gzip, numpy as np
RAW, OUT = sys.argv[1], sys.argv[2]; IDS = sys.argv[3:]
UA = {"User-Agent": "Mozilla/5.0 (asset-survey)"}
get = lambda u: urllib.request.urlopen(urllib.request.Request(u, headers=UA), timeout=120).read()
EL = ["C", "N", "O", "S", "P", "FE", "ZN", "MG", "X"]
def parse(txt):
    lines = txt.splitlines(); cols = []; rows = []; i = 0
    while i < len(lines):
        if lines[i].startswith("loop_") and i + 1 < len(lines) and lines[i + 1].startswith("_atom_site."):
            i += 1
            while lines[i].startswith("_atom_site."): cols.append(lines[i].split(".", 1)[1].strip()); i += 1
            while i < len(lines) and not lines[i].startswith(("#", "loop_", "_")):
                rows.append(lines[i].split()); i += 1
            break
        i += 1
    c = {k: j for j, k in enumerate(cols)}; return c, rows
def kmeans(x, k, it=25):
    rng = np.random.default_rng(1); cen = x[rng.choice(len(x), k, replace=False)]
    for _ in range(it):
        lab = ((x[:, None] - cen[None]) ** 2).sum(-1).argmin(1)
        cen = np.array([x[lab == j].mean(0) if (lab == j).any() else cen[j] for j in range(k)])
    rad = np.array([np.sqrt(((x[lab == j] - cen[j]) ** 2).sum(1).mean()) * 1.35 + 1.8 if (lab == j).any() else 0 for j in range(k)])
    return cen, rad
man = []
for pid in IDS:
    meta = json.loads(get(f"https://data.rcsb.org/rest/v1/core/entry/{pid}"))
    fn = os.path.join(RAW, f"{pid}-assembly1.cif.gz")
    if not os.path.exists(fn):
        open(fn, "wb").write(get(f"https://files.rcsb.org/download/{pid}-assembly1.cif.gz"))
    c, rows = parse(gzip.decompress(open(fn, "rb").read()).decode())
    mod = rows[0][c["pdbx_PDB_model_num"]] if "pdbx_PDB_model_num" in c else None
    pos, el, ch, chains = [], [], [], []
    for r in rows:
        e = r[c["type_symbol"]].upper()
        if e in ("H", "D") or (r[c["label_comp_id"]] == "HOH"): continue
        if mod and r[c["pdbx_PDB_model_num"]] != mod and "pdbx_PDB_model_num" in c and False: continue
        chn = r[c["label_asym_id"]] + ("" if "pdbx_PDB_model_num" not in c else "_" + r[c["pdbx_PDB_model_num"]])
        if chn not in chains: chains.append(chn)
        pos.append([float(r[c["Cartn_x"]]), float(r[c["Cartn_y"]]), float(r[c["Cartn_z"]])])
        el.append(EL.index(e) if e in EL else len(EL) - 1); ch.append(chains.index(chn))
    p = np.array(pos); p -= p.mean(0)
    k = int(min(48, max(6, len(p) // 400))); cen, rad = kmeans(p, k)
    e = meta["rcsb_entry_info"]; cit = meta.get("rcsb_primary_citation", {})
    rec = dict(id=pid, title=meta["struct"]["title"], method=meta["exptl"][0]["method"],
               resolution=(e.get("resolution_combined") or [None])[0], atoms=len(p), chains=len(chains),
               extent_A=float(np.ptp(p, 0).max()), radius_A=float(np.sqrt((p ** 2).sum(1)).max()),
               citation=dict(title=cit.get("title"), journal=cit.get("rcsb_journal_abbrev"), year=cit.get("year"), doi=cit.get("pdbx_database_id_DOI")),
               url=f"https://www.rcsb.org/structure/{pid}", doi=f"https://doi.org/10.2210/pdb{pid.lower()}/pdb", license="CC0 1.0 (wwPDB)",
               file=f"https://files.rcsb.org/download/{pid}-assembly1.cif.gz")
    json.dump(dict(rec, el_codes=EL, pos=np.round(p, 1).ravel().tolist(), el=el, ch=ch,
                   beads=np.round(cen, 1).ravel().tolist(), bead_r=np.round(rad, 1).tolist()),
              open(os.path.join(OUT, pid + ".json"), "w"), separators=(",", ":"))
    man.append(rec); print(pid, len(p), "atoms", len(chains), "chains", k, "beads", flush=True)
json.dump(man, open(os.path.join(OUT, "molecules.json"), "w"), indent=1)
