"""Reactome (CC0 data) -> steps.json for the β-oxidation film: every reaction under
R-HSA-200425 (Carnitine shuttle) and R-HSA-77289 (Mitochondrial fatty acid beta-oxidation), with its place in the hierarchy.
usage: betaox_steps.py <out.json>"""
import json, sys, urllib.request
get = lambda u: json.loads(urllib.request.urlopen(urllib.request.Request(u, headers={"Accept": "application/json, text/plain", "User-Agent": "Mozilla/5.0"}), timeout=60).read())
rel = get("https://reactome.org/ContentService/data/database/version"); steps = []
def walk(st, path):
    d = get(f"https://reactome.org/ContentService/data/query/enhanced/{st}")
    for e in d.get("hasEvent", []):
        if isinstance(e, int): e = get(f"https://reactome.org/ContentService/data/query/{e}")   # repeated objects come back as bare ids
        if e.get("schemaClass") == "Pathway": walk(e["stId"], path + [e["displayName"]])
        else: steps.append(dict(id=e["stId"], name=e["displayName"], group=" / ".join(path)))
for st, nm in [("R-HSA-200425", "Carnitine shuttle"), ("R-HSA-77289", "Mitochondrial Fatty Acid Beta-Oxidation")]: walk(st, [nm])
json.dump(dict(source=f"Reactome release {rel}: R-HSA-200425 Carnitine shuttle; R-HSA-77289 Mitochondrial fatty acid beta-oxidation", license="Reactome data CC0 1.0", steps=steps), open(sys.argv[1], "w"), indent=0)
print(len(steps), "reactions, Reactome release", rel)
