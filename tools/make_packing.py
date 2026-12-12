"""cellPACK-style random sequential packing at reference concentrations (reconstructed, not observed)."""
import json, sys, numpy as np
OUT = sys.argv[1]; NA = 6.02214076e23
rng = np.random.default_rng(7)
def r_eff(mw_da):  # sphere of protein volume, density 1.35 g/cm3 -> V(A^3) = MW / (0.6022*1.35)
    return (3 * mw_da / (0.6022 * 1.35) / (4 * np.pi)) ** (1 / 3) / 10  # nm
def pack(box_nm, species):
    pts, rads, kinds = [], [], []
    for k, sp in sorted(enumerate(species), key=lambda x: -x[1]["r"]):
        n = int(round(sp["conc_M"] * NA * (box_nm * 1e-8) ** 3 / 1000 * 1000))  # (box nm)^3 in L = (box*1e-8 dm)^3
        placed, tries = 0, 0
        while placed < n and tries < n * 400:
            tries += 1; p = rng.uniform(sp["r"], box_nm - sp["r"], 3)
            if pts:
                P = np.array(pts); R = np.array(rads)
                if (((P - p) ** 2).sum(1) < (R + sp["r"]) ** 2).any(): continue
            pts.append(p); rads.append(sp["r"]); kinds.append(k); placed += 1
        sp["placed"], sp["target"] = placed, n
    q = rng.normal(size=(len(pts), 4)); q /= np.linalg.norm(q, axis=1)[:, None]
    vol = sum(4 / 3 * np.pi * r ** 3 for r in rads) / box_nm ** 3
    return dict(box_nm=box_nm, volume_fraction=round(float(vol), 3), species=species,
                inst=[dict(k=int(k), p=np.round(p - box_nm / 2, 2).tolist(), q=np.round(qq, 3).tolist()) for k, p, qq in zip(kinds, pts, q)])
scenes = {
 "rbc": dict(title="Inside a red blood cell: 100 nm cube of cytoplasm", note="Haemoglobin at MCHC 33 g/dL (normal 32-36 g/dL) / 64.5 kDa = 5.1 mM",
   species=[dict(mol="4HHB", name="Haemoglobin", mw=64500, conc_M=0.330 / 64.5 * 1000 / 1000)]),
 "plasma": dict(title="Blood plasma: 100 nm cube", note="Albumin 42 g/L (ref 34-54 g/L) / 66.5 kDa = 0.63 mM; IgG 10 g/L (ref 7-16 g/L) / 150 kDa = 67 uM",
   species=[dict(mol="1AO6", name="Serum albumin", mw=66500, conc_M=42 / 66500), dict(mol="1HZH", name="IgG1 antibody", mw=150000, conc_M=10 / 150000)]),
}
scenes["rbc"]["species"][0]["conc_M"] = 330 / 64500
for key, s in scenes.items():
    for sp in s["species"]: sp["r"] = round(r_eff(sp["mw"]) * (1.25 if sp["mol"] == "1HZH" else 1.0), 2)
    res = pack(100.0, s["species"]); res.update(title=s["title"], note=s["note"], label="RECONSTRUCTED packing (random sequential addition, cellPACK-style) at reference concentrations; molecule shapes OBSERVED (PDB)")
    json.dump(res, open(f"{OUT}/{key}.json", "w"), separators=(",", ":"))
    print(key, res["volume_fraction"], [(sp["name"], sp["placed"], sp["target"], sp["r"]) for sp in res["species"]])
