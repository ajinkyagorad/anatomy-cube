"""PPP: Commons images per zoom level; keep only CC0 / PD / CC BY / CC BY-SA (no NC/ND). Records author + licence."""
import json, sys, os, re, urllib.request, urllib.parse
RAW, OUT = sys.argv[1], sys.argv[2]
UA = {"User-Agent": "AnatomyCubeAssetSurvey/0.1 (research preview)"}
def api(**p):
    p.update(format="json", formatversion="2")
    return json.loads(urllib.request.urlopen(urllib.request.Request("https://commons.wikimedia.org/w/api.php?" + urllib.parse.urlencode(p), headers=UA), timeout=60).read())
OK = re.compile(r"^(CC0|Public domain|PD|CC BY(-SA)? [0-9.]+)", re.I)
Q = [("rbc_sem", ["Red White Blood cells", "Redbloodcells", "red blood cells scanning electron micrograph", "erythrocytes SEM", "Red blood cells SEM"], r"blood|erythro|rbc"),
     ("smear", ["Peripheral blood smear", "Normal blood smear Wright", "normal human blood smear"], r"blood|smear"),
     ("rbc_tem", ["red blood cell capillary TEM", "erythrocyte transmission electron micrograph"], r"blood|erythro|capillar")]
res = []
for key, qs, must in Q:
    for q in qs:
        if any(r["key"] == key for r in res): break
        r = api(action="query", generator="search", gsrsearch=q + " filetype:bitmap", gsrnamespace=6, gsrlimit=15, prop="imageinfo", iiprop="url|extmetadata|size", iiurlwidth=900)
        for pg in sorted(r.get("query", {}).get("pages", []), key=lambda p: p.get("index", 99)):
            ii = pg["imageinfo"][0]; md = ii.get("extmetadata", {}); lic = md.get("LicenseShortName", {}).get("value", "")
            if not OK.match(lic) or re.search(r"NC|ND", lic) or re.search(r"BioArt|Unstained", pg["title"]) or ii.get("width", 0) < 500: continue
            if not re.search(must, pg["title"], re.I) or re.search(r"clot|sickle|anemi|anaemi|malaria|parasit|cancer|carcinoma|tumou?r|disease|dystroph|myopath|patholog|rat\b|mouse|dog|cat\b|pig|horse", pg["title"], re.I): continue
            fn = f"{key}.jpg"; b = urllib.request.urlopen(urllib.request.Request(ii["thumburl"], headers=UA), timeout=60).read()
            open(os.path.join(RAW, fn), "wb").write(b); open(os.path.join(OUT, fn), "wb").write(b)
            st = lambda v: re.sub("<[^>]+>", "", v or "").strip()
            res.append(dict(key=key, file=pg["title"], page=ii["descriptionurl"], image=f"assets/img/{fn}", license=lic, artist=st(md.get("Artist", {}).get("value"))[:160], description=st(md.get("ImageDescription", {}).get("value"))[:240]))
            print(key, "|", pg["title"], "|", lic, "|", res[-1]["artist"][:50]); break
json.dump(res, open(os.path.join(OUT, "images.json"), "w"), indent=1)
