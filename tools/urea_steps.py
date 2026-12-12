"""Reactome R-HSA-70635 (CC0 data): inputs/outputs/catalysts of the urea-cycle reactions."""
import json, sys, urllib.request, re
CS = "https://reactome.org/ContentService/data/query/"
get = lambda u: json.loads(urllib.request.urlopen(urllib.request.Request(u, headers={"User-Agent": "Mozilla/5.0"}), timeout=60).read())
nm = lambda l: [re.sub(r"\s*\[[^\]]+\]$", "", x.get("displayName") if isinstance(x, dict) else str(x)) for x in l or []]
top = get(CS + "R-HSA-70635"); res = []
for h in top["hasEvent"]:
    if h.get("schemaClass") in ("Pathway",): continue
    q = get(CS + h["stId"]); cat = []
    for ca in q.get("catalystActivity") or []:
        if isinstance(ca, dict):
            pe = get(CS + str(ca["dbId"])).get("physicalEntity"); cat.append(pe.get("displayName") if isinstance(pe, dict) else str(pe))
    comp = [c.get("displayName") for c in q.get("compartment") or [] if isinstance(c, dict)]
    res.append(dict(id=q["stId"], name=q["displayName"], input=nm(q.get("input")), output=nm(q.get("output")), catalyst=cat, compartment=comp, url=f"https://reactome.org/content/detail/{q['stId']}"))
    print(q["stId"], "|", q["displayName"], "|", nm(q.get("input")), "->", nm(q.get("output")), "|", cat, comp)
json.dump(dict(source="Reactome R-HSA-70635 Urea cycle", license="Reactome data CC0 1.0", crosscheck="WikiPathways WP4595 Urea cycle and associated pathways (Homo sapiens, CC0)", steps=res), open(sys.argv[1], "w"), indent=1)
