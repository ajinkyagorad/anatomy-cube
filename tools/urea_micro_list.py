import json, sys, re, urllib.request, urllib.parse, time
UA = {"User-Agent": "AnatomyCubeAssetSurvey/0.1 (research preview)"}
for q in sys.argv[1:]:
    p = dict(action="query", generator="search", gsrsearch=q + " filetype:bitmap", gsrnamespace=6, gsrlimit=12, prop="imageinfo", iiprop="extmetadata|size", format="json", formatversion="2")
    r = json.loads(urllib.request.urlopen(urllib.request.Request("https://commons.wikimedia.org/w/api.php?" + urllib.parse.urlencode(p), headers=UA), timeout=60).read())
    print("==", q)
    for pg in sorted(r.get("query", {}).get("pages", []), key=lambda p: p.get("index", 99)):
        md = pg["imageinfo"][0].get("extmetadata", {}); print("  ", pg["title"], "|", md.get("LicenseShortName", {}).get("value"), "|", pg["imageinfo"][0].get("width"))
    time.sleep(2)
