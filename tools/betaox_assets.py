"""Assemble the β-oxidation page's shared assets (run after betaox_struct.py / betaox_ccd.py):
- copies complex I, complex III and citrate synthase (surface GLB + atoms + metadata) from the Krebs film (same PDB entries, CC0);
- writes proteins.json = β-oxidation proteins + those three;
- adds one OBSERVED electron micrograph: Samjoo et al. 2013, PLoS ONE 8:e66322, Fig. 4A (CC BY 4.0), human vastus lateralis,
  lipid droplets (L) touching mitochondria (M); cropped from the journal's figure image.
usage: betaox_assets.py <krebs assets dir> <site assets dir> <raw dir>"""
import json, sys, os, shutil, urllib.request
from PIL import Image
KR, OUT, RAW = sys.argv[1:4]; os.makedirs(RAW, exist_ok=True)
prot = json.load(open(os.path.join(OUT, "proteins-betaox.json"))); kp = {p["key"]: p for p in json.load(open(os.path.join(KR, "proteins.json")))}
for k in ["c1", "c3", "cs"]:
    shutil.copyfile(os.path.join(KR, "mol", k + ".glb"), os.path.join(OUT, "mol", k + ".glb")); shutil.copyfile(os.path.join(KR, "atoms", k + ".json"), os.path.join(OUT, "atoms", k + ".json")); prot.append(kp[k])
json.dump(prot, open(os.path.join(OUT, "proteins.json"), "w"), indent=1)
fig = os.path.join(RAW, "pone.0066322.g004.png")
if not os.path.exists(fig): open(fig, "wb").write(urllib.request.urlopen(urllib.request.Request("https://journals.plos.org/plosone/article/figure/image?size=large&id=10.1371/journal.pone.0066322.g004", headers={"User-Agent": "Mozilla/5.0"}), timeout=120).read())
im = Image.open(fig).convert("RGB").crop((17, 84, 1401, 1826)); im.thumbnail((700, 900)); im.save(os.path.join(OUT, "img", "ld_mito_em.jpg"), quality=85)
imgs = [i for i in json.load(open(os.path.join(KR, "img", "images.json"))) if i["key"] != "ld_mito_em"]
imgs.append(dict(key="ld_mito_em", file="Samjoo et al. 2013 PLoS ONE Fig. 4A, human vastus lateralis - TEM", page="https://doi.org/10.1371/journal.pone.0066322", image="assets/img/ld_mito_em.jpg", license="CC BY 4.0",
                 artist="Samjoo et al. 2013, PLoS ONE 8:e66322 (cropped)", description="Subsarcolemmal lipid droplets (L) touching mitochondria (M) in human vastus lateralis (biopsy of an obese participant, before training); Z = Z line; scale bar 1 µm. Transmission electron micrograph, x6,500."))
json.dump(imgs, open(os.path.join(OUT, "img", "images.json"), "w"), indent=1)
print(len(prot), "proteins;", len(imgs), "images")
