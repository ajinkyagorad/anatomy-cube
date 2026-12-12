"""Fetch named Commons files (licence re-checked: CC0/PD/CC BY/CC BY-SA only), with retry on 429."""
import json, sys, os, re, time, urllib.request, urllib.parse
RAW, OUT = sys.argv[1], sys.argv[2]; UA = {"User-Agent": "AnatomyCubeAssetSurvey/0.1 (research preview)"}
def get(u):
    for k in range(6):
        try: return urllib.request.urlopen(urllib.request.Request(u, headers=UA), timeout=60).read()
        except urllib.error.HTTPError as e:
            if e.code != 429: raise
            time.sleep(8 * (k + 1))
    raise SystemExit("rate limited")
OK = re.compile(r"^(CC0|Public domain|PD|CC BY(-SA)? [0-9.]+)", re.I); res = []
for key, title in [a.split("=", 1) for a in sys.argv[3:]]:
    r = json.loads(get("https://commons.wikimedia.org/w/api.php?" + urllib.parse.urlencode(dict(action="query", titles=title, prop="imageinfo", iiprop="url|extmetadata|size", iiurlwidth=900, format="json", formatversion="2"))))
    ii = r["query"]["pages"][0]["imageinfo"][0]; md = ii["extmetadata"]; lic = md.get("LicenseShortName", {}).get("value", "")
    if not OK.match(lic) or re.search("NC|ND", lic): print("REJECT", title, lic); continue
    time.sleep(3); b = get(ii["thumburl"]); fn = key + ".jpg"; open(os.path.join(RAW, fn), "wb").write(b); open(os.path.join(OUT, fn), "wb").write(b)
    st = lambda v: re.sub("<[^>]+>", "", v or "").strip()
    res.append(dict(key=key, file=title, page=ii["descriptionurl"], image=f"assets/img/{fn}", license=lic, artist=st(md.get("Artist", {}).get("value"))[:160], description=st(md.get("ImageDescription", {}).get("value"))[:400]))
    print(key, "|", lic, "|", res[-1]["artist"][:60], "|", res[-1]["description"][:300]); time.sleep(3)
json.dump(res, open(os.path.join(OUT, "images.json"), "w"), indent=1)
