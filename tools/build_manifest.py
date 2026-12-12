import json, os
P = "preview/site"
man = json.load(open("data/raw/hubmap/hubmap-manifest.json"))
raw = {k.split("/")[-2]: v for k, v in json.load(open("data/raw/hubmap/glb-stats.json")).items()}
web = {os.path.basename(k)[:-4]: v for k, v in json.load(open("preview/web-glb-stats.json")).items()}
heavy = set(json.load(open("preview/heavy.json"))) if os.path.exists("preview/heavy.json") else set()
organs, ftu2d = [], []
for r in man:
    base = dict(name=r["name"], version=r["version"], title=(r["title"] or "").replace(" graph data", ""), license=r["license"],
                citation=r["citation"], page=r["page"], date=r["dateCreated"])
    if r["kind"] in ("ref-organ", "3d-ftu") and r["name"] in web:
        organs.append(dict(base, kind=r["kind"], glb=f"glb/{r['name']}.glb", raw_tris=raw[r["name"]]["tris"], raw_mb=round(raw[r["name"]]["bytes"] / 1e6, 1),
                           web_tris=web[r["name"]]["tris"], web_mb=round(web[r["name"]]["bytes"] / 1e6, 2), prims=raw[r["name"]]["prims"],
                           src=[f["url"] for f in r["files"] if f["url"].endswith(".glb")][0], vcolor_folded=r["name"] in heavy))
    elif r["kind"] == "2d-ftu" and os.path.exists(f"{P}/ftu/{r['name']}.png"):
        ftu2d.append(dict(base, png=f"ftu/{r['name']}.png", svg=f"ftu/{r['name']}.svg",
                          src=[f["url"] for f in r["files"] if f["url"].endswith(".svg")][0]))
data = dict(generated="2026-11-15", organs=organs, ftu2d=ftu2d,
            molecules=json.load(open(f"{P}/mol/molecules.json")), tissue=json.load(open(f"{P}/tissue/histology.json")),
            pathways=json.load(open(f"{P}/path/pathways.json")),
            packing=[dict(key=k, file=f"pack/{k}.json") for k in ("rbc", "plasma")])
json.dump(data, open(f"{P}/data.json", "w"), indent=0)
print(len(organs), len(ftu2d), len(data["molecules"]), len(data["tissue"]), len(data["pathways"]))
