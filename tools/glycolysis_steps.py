"""Reactome (CC0 data) inputs/outputs for the 8 core TCA reactions, mapped to our PDB enzyme meshes."""
import json, sys, urllib.request, re
CS = "https://reactome.org/ContentService/data/query/"
get = lambda u: json.loads(urllib.request.urlopen(urllib.request.Request(u, headers={"User-Agent": "Mozilla/5.0"}), timeout=60).read())
STEPS = [("glut4","R-HSA-8981570",[]),("hk","R-HSA-70420",[]),("gpi","R-HSA-70471",[]),("pfk","R-HSA-70467",[]),("ald","R-HSA-71496",[]),("tpi","R-HSA-70454",[]),("gapdh","R-HSA-70449",[]),("pgk","R-HSA-71850",[]),("pgam","R-HSA-71654",[]),("eno","R-HSA-71660",[]),("pk","R-HSA-71670",[]),("ldh","R-HSA-71849",[]),("mpc","R-HSA-372342",[])]
def names(lst):
    out = []
    for x in lst or []:
        n = x.get("displayName") if isinstance(x, dict) else str(x)
        out.append(re.sub(r"\s*\[[^\]]+\]$", "", n))
    return out
res = []
for key, st, extra in STEPS:
    q = get(CS + st); refs = []
    for r in (q.get("literatureReference") or [])[:2]:
        if isinstance(r, dict): refs.append(dict(title=r.get("title"), year=r.get("year"), pmid=r.get("pubMedIdentifier"), journal=r.get("journal")))
    cat = []
    for ca in q.get("catalystActivity") or []:
        if isinstance(ca, dict):
            c = get(CS + str(ca.get("dbId"))); pe = c.get("physicalEntity"); cat.append(pe.get("displayName") if isinstance(pe, dict) else str(pe))
    sub = []
    for e in extra:
        z = get(CS + e); sub.append(dict(id=e, name=z.get("displayName"), input=names(z.get("input")), output=names(z.get("output"))))
    res.append(dict(key=key, id=st, name=q.get("displayName"), input=names(q.get("input")), output=names(q.get("output")),
                    catalyst=cat, refs=refs, substeps=sub, url=f"https://reactome.org/content/detail/{st}"))
    print(key, st, q.get("displayName"), "|", names(q.get("input")), "->", names(q.get("output")), "|", cat)
json.dump(dict(source="Reactome release 98, pathway R-HSA-70171 Glycolysis (plus R-HSA-8981570, R-HSA-71849, R-HSA-372342)", license="Reactome data CC0 1.0 (https://reactome.org/license)",
               crosscheck="WikiPathways WP534 Glycolysis and gluconeogenesis (CC0)", steps=res), open(sys.argv[1], "w"), indent=1)
