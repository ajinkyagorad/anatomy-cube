"""Wikimedia Commons histology micrographs: keep only CC0 / PD / CC BY / CC BY-SA (commercial OK)."""
import json, sys, os, re, urllib.request, urllib.parse
RAW, OUT = sys.argv[1], sys.argv[2]
UA = {"User-Agent": "AnatomyCubeAssetSurvey/0.1 (research preview; contact via site)"}
def api(**p):
    p.update(format="json", formatversion="2")
    return json.loads(urllib.request.urlopen(urllib.request.Request("https://commons.wikimedia.org/w/api.php?" + urllib.parse.urlencode(p), headers=UA), timeout=60).read())
OK = re.compile(r"^(CC0|Public domain|PD|CC BY(-SA)? [0-9.]+)", re.I)
queries = [("lung", ["Lung alveoli micrograph human", "alveoli histology", "lung histology alveolus", "pulmonary alveolus micrograph"]),
           ("heart", ["cardiac muscle histology"]), ("kidney", ["glomerulus histology kidney"]),
           ("muscle", ["skeletal muscle cross section histology"]),
           ("blood", ["human blood smear red blood cells Wright", "peripheral blood smear", "normal human blood smear", "red blood cells light micrograph"])]
res = []
for key, q in [(k, x) for k, qs in queries for x in qs]:
    if any(r_["key"] == key for r_ in res): continue
    r = api(action="query", generator="search", gsrsearch=q + " filetype:bitmap", gsrnamespace=6, gsrlimit=12,
            prop="imageinfo", iiprop="url|extmetadata|size", iiurlwidth=1024)
    pages = sorted(r.get("query", {}).get("pages", []), key=lambda p: p.get("index", 99))
    for pg in pages:
        ii = pg["imageinfo"][0]; md = ii.get("extmetadata", {})
        lic = md.get("LicenseShortName", {}).get("value", "")
        if not OK.match(lic) or "NC" in lic or "ND" in lic: continue
        if ii.get("width", 0) < 600 or re.search(r"dog|canine|mouse|rat|BM05|cancer|carcinoma|tumou?r|metasta|unstained", pg["title"], re.I): continue
        fn = f"{key}.jpg"; b = urllib.request.urlopen(urllib.request.Request(ii["thumburl"], headers=UA), timeout=60).read()
        open(os.path.join(OUT, fn), "wb").write(b); open(os.path.join(RAW, fn), "wb").write(b)
        strip = lambda s: re.sub("<[^>]+>", "", s or "").strip()
        res.append(dict(key=key, file=pg["title"], page=ii["descriptionurl"], image=f"tissue/{fn}", license=lic,
                        license_url=md.get("LicenseUrl", {}).get("value"), artist=strip(md.get("Artist", {}).get("value"))[:200],
                        description=strip(md.get("ImageDescription", {}).get("value"))[:300], credit=strip(md.get("Credit", {}).get("value"))[:200]))
        print(key, pg["title"], lic, flush=True); break
json.dump(res, open(os.path.join(OUT, "histology.json"), "w"), indent=1)
