"""PPP step data: Reactome R-HSA-71336 (data CC0) reactions with inputs/outputs/catalysts + WikiPathways WP134 (CC0)."""
import json, sys, re, os, urllib.request
OUT = sys.argv[1]; CS = "https://reactome.org/ContentService/data/query/"
get = lambda u: urllib.request.urlopen(urllib.request.Request(u, headers={"User-Agent": "Mozilla/5.0"}), timeout=60).read()
q = json.loads(get(CS + "R-HSA-71336")); names = lambda l: [re.sub(r"\s*\[[^\]]+\]$", "", x.get("displayName") if isinstance(x, dict) else str(x)) for x in l or []]
steps = []
def walk(o, path):
    for h in o.get("hasEvent") or []:
        e = json.loads(get(CS + (h.get("stId") if isinstance(h, dict) else str(h))))
        if e.get("schemaClass") in ("Pathway", "TopLevelPathway"): walk(e, path + [e.get("displayName")]); continue
        cat = []
        for ca in e.get("catalystActivity") or []:
            if isinstance(ca, dict):
                c = json.loads(get(CS + str(ca.get("dbId")))); pe = c.get("physicalEntity"); cat.append(pe.get("displayName") if isinstance(pe, dict) else str(pe))
        refs = [dict(pmid=r.get("pubMedIdentifier"), title=r.get("title"), year=r.get("year")) for r in (e.get("literatureReference") or [])[:1] if isinstance(r, dict)]
        steps.append(dict(id=e.get("stId"), name=e.get("displayName"), input=names(e.get("input")), output=names(e.get("output")), catalyst=cat, refs=refs, group=" / ".join(path), url=f"https://reactome.org/content/detail/{e.get('stId')}"))
walk(q, [])
summ = (q.get("summation") or [{}])[0]; summ = re.sub("<[^>]+>", "", summ.get("text", "") if isinstance(summ, dict) else "")
open(os.path.join(OUT, "wp134.svg"), "wb").write(get("https://www.wikipathways.org/wikipathways-assets/pathways/WP134/WP134.svg"))
json.dump(dict(source="Reactome release " + get("https://reactome.org/ContentService/data/database/version").decode() + ", R-HSA-71336 Pentose phosphate pathway", license="Reactome data CC0 1.0", summary=summ[:1200], crosscheck="WikiPathways WP134 Pentose phosphate metabolism (CC0)", steps=steps), open(os.path.join(OUT, "steps.json"), "w"), indent=1)
for s in steps: print(s["id"], "|", s["name"], "|", s["input"], "->", s["output"], "|", s["catalyst"][:1])
