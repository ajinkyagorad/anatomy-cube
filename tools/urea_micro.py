"""Commons images per zoom level; keep only CC0 / PD / CC BY / CC BY-SA (no NC/ND). Records author + licence."""
import json, sys, os, re, urllib.request, urllib.parse
RAW, OUT = sys.argv[1], sys.argv[2]
UA = {"User-Agent": "AnatomyCubeAssetSurvey/0.1 (research preview)"}
def api(**p):
    p.update(format="json", formatversion="2")
    return json.loads(urllib.request.urlopen(urllib.request.Request("https://commons.wikimedia.org/w/api.php?" + urllib.parse.urlencode(p), headers=UA), timeout=60).read())
OK = re.compile(r"^(CC0|Public domain|PD|CC BY(-SA)? [0-9.]+)", re.I)
Q = [("lobule", ["liver lobule central vein histology", "hepatic lobule micrograph", "Liver histology normal"], r"liver|hepat|lobul"),
     ("portal", ["portal triad histology liver", "portal tract liver micrograph"], r"portal|triad"),
     ("hepatocyte_em", ["hepatocyte TEM Dartmouth", "liver TEM Louisa Howard", "hepatocyte electron micrograph"], r"liver|hepat"),
     ("sinusoid_em", ["liver sinusoid electron micrograph", "sinusoid TEM liver", "liver sinusoid SEM"], r"sinusoid")]
res = []
for key, qs, must in Q:
    for q in qs:
        if any(r["key"] == key for r in res): break
        r = api(action="query", generator="search", gsrsearch=q + " filetype:bitmap", gsrnamespace=6, gsrlimit=15, prop="imageinfo", iiprop="url|extmetadata|size", iiurlwidth=900)
        for pg in sorted(r.get("query", {}).get("pages", []), key=lambda p: p.get("index", 99)):
            ii = pg["imageinfo"][0]; md = ii.get("extmetadata", {}); lic = md.get("LicenseShortName", {}).get("value", "")
            if not OK.match(lic) or re.search(r"NC|ND", lic) or ii.get("width", 0) < 500: continue
            if not re.search(must, pg["title"], re.I) or re.search(r"cancer|carcinoma|tumou?r|disease|cirrh|steato|fatty|hepatitis|necros|fibros|metasta|patholog|biopsy|rat\b|mouse|mice|dog|cat\b|horse|fish|chicken|rabbit", pg["title"], re.I): continue
            fn = f"{key}.jpg"; b = urllib.request.urlopen(urllib.request.Request(ii["thumburl"], headers=UA), timeout=60).read()
            open(os.path.join(RAW, fn), "wb").write(b); open(os.path.join(OUT, fn), "wb").write(b)
            st = lambda v: re.sub("<[^>]+>", "", v or "").strip()
            res.append(dict(key=key, file=pg["title"], page=ii["descriptionurl"], image=f"assets/img/{fn}", license=lic, artist=st(md.get("Artist", {}).get("value"))[:160], description=st(md.get("ImageDescription", {}).get("value"))[:240]))
            print(key, "|", pg["title"], "|", lic, "|", res[-1]["artist"][:50]); break
json.dump(res, open(os.path.join(OUT, "images.json"), "w"), indent=1)
