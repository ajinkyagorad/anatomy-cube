"""Reactome (data CC0, diagrams CC BY 4.0) + WikiPathways (CC0): diagrams and ordered step lists."""
import json, sys, os, re, urllib.request, xml.etree.ElementTree as ET
RAW, OUT = sys.argv[1], sys.argv[2]
UA = {"User-Agent": "Mozilla/5.0 (asset-survey)"}
def get(u, fn=None):
    p = os.path.join(RAW, fn) if fn else None
    if p and os.path.exists(p): return open(p, "rb").read()
    b = urllib.request.urlopen(urllib.request.Request(u, headers=UA), timeout=120).read()
    if p: open(p, "wb").write(b)
    return b
CS = "https://reactome.org/ContentService"
out = []
for st, short in [("R-HSA-71403", "tca"), ("R-HSA-70171", "glycolysis")]:
    q = json.loads(get(f"{CS}/data/query/{st}", f"{st}.json"))
    ev = json.loads(get(f"{CS}/data/pathway/{st}/containedEvents", f"{st}-events.json"))
    svg = get(f"{CS}/exporter/diagram/{st}.svg", f"{st}.svg"); open(os.path.join(OUT, f"reactome-{short}.svg"), "wb").write(svg)
    png = get(f"{CS}/exporter/diagram/{st}.png?quality=7", f"{st}.png"); open(os.path.join(OUT, f"reactome-{short}.png"), "wb").write(png)
    steps = []
    def walk(obj, path):
        for h in obj.get("hasEvent", []) or []:
            sid = h.get("stId") if isinstance(h, dict) else h
            e = json.loads(get(f"{CS}/data/query/{sid}", f"{sid}.json"))
            if e.get("schemaClass") in ("Pathway", "TopLevelPathway"): walk(e, path + [e.get("displayName")]); continue
            steps.append(dict(id=e.get("stId"), name=e.get("displayName"), kind=e.get("schemaClass"), group=" / ".join(path),
                              preceding=[x.get("stId") if isinstance(x, dict) else x for x in e.get("precedingEvent", []) or []]))
    walk(q, [])
    summ = (q.get("summation") or [{}])[0]
    summ = summ.get("text") if isinstance(summ, dict) else None
    out.append(dict(source="Reactome", id=st, name=q.get("displayName"), species="Homo sapiens", release=None,
                    summary=re.sub("<[^>]+>", "", summ or "")[:900], steps=steps,
                    url=f"https://reactome.org/content/detail/{st}", diagram=f"path/reactome-{short}.png", diagram_svg=f"path/reactome-{short}.svg",
                    license="Reactome data CC0 1.0; pathway diagram CC BY 4.0 (https://reactome.org/license)"))
for wp, short in [("WP78", "tca"), ("WP534", "glycolysis")]:
    svg = get(f"https://www.wikipathways.org/wikipathways-assets/pathways/{wp}/{wp}.svg", f"{wp}.svg"); open(os.path.join(OUT, f"wp-{short}.svg"), "wb").write(svg)
    gp = get(f"https://www.wikipathways.org/wikipathways-assets/pathways/{wp}/{wp}.gpml", f"{wp}.gpml")
    root = ET.fromstring(gp); ns = {"g": root.tag.split("}")[0].strip("{")}
    nodes = [dict(label=n.get("TextLabel"), type=n.get("Type")) for n in root.findall("g:DataNode", ns)]
    out.append(dict(source="WikiPathways", id=wp, name=root.get("Name"), species=root.get("Organism"), version=root.get("Version"),
                    nodes=nodes, url=f"https://www.wikipathways.org/pathways/{wp}", diagram_svg=f"path/wp-{short}.svg",
                    license="CC0 1.0 (https://www.wikipathways.org/terms.html)"))
json.dump(out, open(os.path.join(OUT, "pathways.json"), "w"), indent=1)
for p in out: print(p["source"], p["id"], p["name"], len(p.get("steps", p.get("nodes", []))))
v = json.loads(get(f"{CS}/data/database/version")); print("Reactome release", v)
