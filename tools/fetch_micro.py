"""Commons images per zoom level; keep only CC0 / PD / CC BY / CC BY-SA (no NC/ND). Records author + licence."""
import json, sys, os, re, urllib.request, urllib.parse
RAW, OUT = sys.argv[1], sys.argv[2]
UA = {"User-Agent": "AnatomyCubeAssetSurvey/0.1 (research preview)"}
def api(**p):
    p.update(format="json", formatversion="2")
    return json.loads(urllib.request.urlopen(urllib.request.Request("https://commons.wikimedia.org/w/api.php?" + urllib.parse.urlencode(p), headers=UA), timeout=60).read())
OK = re.compile(r"^(CC0|Public domain|PD|CC BY(-SA)? [0-9.]+)", re.I)
Q = [("thigh", ["MRI thigh axial cross section", "thigh cross section MRI", "Oberschenkel MRT", "thigh MRI", "cross section thigh"], r"thigh|femur|quadriceps|oberschenkel"),
     ("muscle_xs", ["Muscle Tissue Cross Section Whole Skeletal Muscle", "skeletal muscle cross section histology"], r"muscle"),
     ("muscle_long", ["skeletal muscle longitudinal section striations micrograph", "skeletal muscle histology striated longitudinal", "Skeletal muscle longitudinal", "striated muscle micrograph", "Skeletal striated muscle"], r"muscle|striat"),
     ("sarcomere_em", ["skeletal muscle TEM Dartmouth", "sarcomere electron micrograph", "skeletal muscle electron microscope myofibrils"], r"muscle|sarcomer|myofib"),
     ("mito_em", ["mitochondria TEM Dartmouth", "mitochondrion electron micrograph cristae"], r"mitochondri"),
     ("capillary", ["capillary red blood cell electron micrograph", "capillary TEM Dartmouth"], r"capillar")]
res = []
for key, qs, must in Q:
    for q in qs:
        if any(r["key"] == key for r in res): break
        r = api(action="query", generator="search", gsrsearch=q + " filetype:bitmap", gsrnamespace=6, gsrlimit=15, prop="imageinfo", iiprop="url|extmetadata|size", iiurlwidth=900)
        for pg in sorted(r.get("query", {}).get("pages", []), key=lambda p: p.get("index", 99)):
            ii = pg["imageinfo"][0]; md = ii.get("extmetadata", {}); lic = md.get("LicenseShortName", {}).get("value", "")
            if not OK.match(lic) or re.search(r"NC|ND", lic) or ii.get("width", 0) < 500: continue
            if not re.search(must, pg["title"], re.I) or re.search(r"cancer|carcinoma|tumou?r|disease|dystroph|myopath|patholog|rat\b|mouse|dog|cat\b|pig|horse", pg["title"], re.I): continue
            fn = f"{key}.jpg"; b = urllib.request.urlopen(urllib.request.Request(ii["thumburl"], headers=UA), timeout=60).read()
            open(os.path.join(RAW, fn), "wb").write(b); open(os.path.join(OUT, fn), "wb").write(b)
            st = lambda v: re.sub("<[^>]+>", "", v or "").strip()
            res.append(dict(key=key, file=pg["title"], page=ii["descriptionurl"], image=f"assets/img/{fn}", license=lic, artist=st(md.get("Artist", {}).get("value"))[:160], description=st(md.get("ImageDescription", {}).get("value"))[:240]))
            print(key, "|", pg["title"], "|", lic, "|", res[-1]["artist"][:50]); break
json.dump(res, open(os.path.join(OUT, "images.json"), "w"), indent=1)
