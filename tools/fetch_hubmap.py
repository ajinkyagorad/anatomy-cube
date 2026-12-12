"""Fetch latest HuBMAP HRA ref-organ GLBs and 2D FTU illustrations + metadata (CC BY 4.0 checked per dataset)."""
import re, json, sys, os, urllib.request, concurrent.futures as cf
OUT = sys.argv[1]
CDN = "https://cdn.humanatlas.io/digital-objects/"
UA = {"User-Agent": "Mozilla/5.0 (asset-survey)"}
def get(u):
    return urllib.request.urlopen(urllib.request.Request(u, headers=UA), timeout=60).read()
def ld(u):
    h = get(u).decode("utf8", "replace")
    m = re.search(r'<script type="application/ld\+json">(.*?)</script>', h, re.S)
    return json.loads(m.group(1))
def one(kind, name):
    g = ld(f"{CDN}{kind}/{name}/")["@graph"]
    vers = [x for x in g if x.get("latest")] or [x for x in g if x["title"] != "latest"]
    ver = vers[0]["title"]
    page = get(f"{CDN}{kind}/{name}/{ver}/").decode("utf8", "replace")
    scripts = [json.loads(b) for b in re.findall(r'<script type="application/ld\+json">(.*?)</script>', page, re.S)]
    d = scripts[0]
    for sc in scripts[1:]:
        for k in ("citation", "creator", "license"):
            if sc.get(k) and not d.get(k): d[k] = sc[k]
    files = sorted(set(u for u in re.findall(r'"contentUrl": "([^"]+)"', page) if "/assets/" in u))
    rec = dict(kind=kind, name=name, version=ver, title=d.get("name"), description=d.get("description"),
               license=d.get("license"), citation=d.get("citation"), doi=d.get("identifier") or d.get("sameAs"),
               dateCreated=d.get("dateCreated"), creators=[c.get("name") for c in d.get("creator", []) if isinstance(c, dict)],
               page=f"https://lod.humanatlas.io/{kind}/{name}/{ver}", files=[])
    od = os.path.join(OUT, kind, name); os.makedirs(od, exist_ok=True)
    for u in files:
        fn = os.path.join(od, u.rsplit("/", 1)[1])
        if not os.path.exists(fn):
            open(fn, "wb").write(get(u))
        rec["files"].append(dict(url=u, path=os.path.relpath(fn, OUT), bytes=os.path.getsize(fn)))
    return rec
recs = []
for kind in ["ref-organ", "2d-ftu", "3d-ftu"]:
    names = [x["@id"].rsplit("/", 1)[1] for x in ld(CDN + kind + "/")["@graph"] if x.get("parent", "").endswith("/" + kind)]
    with cf.ThreadPoolExecutor(6) as ex:
        for f in cf.as_completed([ex.submit(one, kind, n) for n in names]):
            try: r = f.result(); recs.append(r); print(kind, r["name"], r["version"], r["license"], len(r["files"]), flush=True)
            except Exception as e: print("FAIL", kind, e, flush=True)
json.dump(sorted(recs, key=lambda r: (r["kind"], r["name"])), open(os.path.join(OUT, "hubmap-manifest.json"), "w"), indent=1)
