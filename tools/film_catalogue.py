"""Film catalogue for the app's chooser (owner standard, point 7: system > category > pathway; only finished films listed).

  tools/venv/bin/python -I tools/film_catalogue.py            -> data/films-catalogue.json

One entry per film folder in data/films-port (ported web films) and data/films-gen (generated films):
  id, folder, title, line, reactome, path (Reactome ancestry from the shipped mech index: [{id, name}], top first),
  route, durationS, segments, stages (titles, in scale order), worstLightTris, status, listed.
  site: {key, name, organ, label, pos (true), dot + dotWhy (display position, one per key), frame, unit, stage, how, mesh} for the
  app's body-map menu; site.mesh names a highlight mesh in data/body-map/meshes.bin (pack "body-map"; data/body-map/README.md).
`listed` is true only when the app can play the film as it is: the five ported films (each has its own sim port in the
app). Generated films wait for the app's generic compartment engine (film.json sim.engine) and are listed: false until
anatomy-cube's self-test plays them. Titles and lines of the five ported films are the WebXR hub's (pathways/hub/index.html).
"""
import os, json, re, glob

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
IDX = os.path.join(ROOT, 'mech/unity/Assets/StreamingAssets/anatomy-cube/cellular/mech/index.json')
OUT = os.path.join(ROOT, 'data/films-catalogue.json')

# the WebXR hub's cards (pathways/hub/index.html), verbatim
HUB = {'krebs': ('Krebs cycle', 'Right thigh muscle → fibre → mitochondrial matrix → respiratory chain and ATP synthase', 'R-HSA-71403'),
       'glycolysis': ('Glycolysis', 'Same muscle fibre: glucose in via GLUT4 → 10 steps in the cytosol → pyruvate or lactate', 'R-HSA-70171'),
       'beta-oxidation': ('Fatty-acid β-oxidation', 'Lipid droplet → carnitine shuttle → the β-oxidation spiral in muscle mitochondria', 'R-HSA-77289'),
       'urea-cycle': ('Urea cycle', 'Liver → lobule → periportal hepatocyte → mitochondria and cytosol', 'R-HSA-70635'),
       'pentose-phosphate': ('Pentose phosphate pathway', 'Capillary → red blood cell → NADPH that protects haemoglobin', 'R-HSA-71336')}
ROUTE = {'krebs': 'thigh', 'glycolysis': 'thigh', 'beta-oxidation': 'thigh', 'urea-cycle': 'liver', 'pentose-phosphate': 'red blood cell'}


# Films already listed by AnatomyCubeSection.CellListed and included in 0.2.80.
LISTED = {
    'beta-oxidation',
    'glycolysis',
    'krebs',
    'pentose-phosphate',
    'urea-cycle',
    'acetylcholine-neuromuscular-junction',
    'cardiac-excitation-contraction',
    'cholesterol-biosynthesis-liver',
    'dna-replication-erythroblast',
    'electron-transport-atp-synthase',
    'fatty-acid-synthesis-liver',
    'fructose-metabolism-liver',
    'gluconeogenesis',
    'glut4-translocation-muscle',
    'glycogen-breakdown-muscle',
    'glycogen-synthesis-liver',
    'heme-biosynthesis',
    'insulin-secretion-beta-cell',
    'ketone-bodies-liver',
    'kidney-glucose-reabsorption',
    'lipolysis-adipocyte',
    'sodium-potassium-pump-muscle',
    'striated-muscle-contraction',
    'haemoglobin-oxygen-binding',
    'aquaporin-2-pore',
    'human-chromatin-genome',
}


# the body site of each route, for the app's body-map menu (owner, 17 Nov 2026):
#   route -> (key, display name, organ, label shown on the dot, highlight mesh in data/body-map/meshes.bin, the film whose pos is the dot)
# Films sharing a route share the key and the dot (the route film's pos). The capillary dot comes from data/body-map/pack.json
# "dots" (a real vessel of the cleared bank; data/body-map/README.md).
SITE = {'thigh': ('thigh-muscle', 'Thigh muscle', 'Right vastus lateralis', 'Thigh muscle', 'body-map/vastus_lateralis_r', 'krebs'),
        'liver': ('liver', 'Liver', 'Liver', 'Liver', 'body-map/liver', 'urea-cycle'),
        'red blood cell': ('thigh-capillary', 'Thigh capillary', 'Capillary in the right thigh muscle', 'Red blood cells (in a thigh capillary)', 'marker/capillary_ring', 'pentose-phosphate'),
        'bone marrow': ('hip-marrow', 'Hip marrow', 'Right posterior iliac crest', 'Red bone marrow (hip)', 'body-map/hip_bone_r', 'heme-biosynthesis'),
        'pancreas': ('pancreas', 'Pancreas', 'Pancreas', 'Pancreas (islets)', 'body-map/pancreas', 'insulin-secretion-beta-cell'),
        'adipose': ('belly-fat', 'Belly fat', 'Abdominal subcutaneous fat', 'Belly fat', 'body-map/rectus_abdominis', 'lipolysis-adipocyte'),
        # kidney: a marker ring, not anatomy (the bank's kidney objects are CC BY-NC, held). lung: no highlight mesh yet (None).
        # The dot is the site film's own first organ-level stage.
        'kidney': ('kidney', 'Kidney', 'Left kidney (renal cortex)', 'Kidney (proximal tubule)', 'marker/kidney_ring', 'kidney-glucose-reabsorption'),
        'lung': ('lung', 'Lung', 'Right lung (lower lobe)', 'Lung (alveoli)', None, 'alveolar-gas-exchange'),
        # 17 Nov 2026: the heart route (data/journey lv-wall-block > cardiomyocyte > cardiac-dyad); no highlight mesh yet in data/body-map (None)
        'heart': ('heart', 'Heart', 'Left ventricle (free wall)', 'Heart (left ventricle)', None, 'cardiac-excitation-contraction')}
BODYMAP = os.path.join(ROOT, 'data/body-map/pack.json')


def route_of(stages):
    """The route a generated film travels, from its stage titles (the generator copies a ported film's route)."""
    t = ' '.join(stages[1:3]).lower()
    for key, r in (('ventric', 'heart'), ('cardiomyocyte', 'heart'), ('renal', 'kidney'), ('kidney', 'kidney'), ('alveol', 'lung'), ('air-blood', 'lung'), ('lung', 'lung'), ('liver', 'liver'), ('erythro', 'bone marrow'), ('marrow', 'bone marrow'), ('pancrea', 'pancreas'), ('fat', 'adipose'), ('adipo', 'adipose'), ('muscle', 'thigh'), ('fascic', 'thigh'), ('fibre', 'thigh'), ('marrow', 'bone marrow'), ('red blood', 'red blood cell')):
        if key in t: return r
    return None


def main():
    idx = json.load(open(IDX)); pw, tree = dict(idx['pw']), dict(idx['tree'])
    ext = os.path.join(ROOT, 'data/mech/extra/all/index.json')   # the other Reactome categories (batch F13), for films outside Metabolism
    if os.path.exists(ext):
        x = json.load(open(ext))
        for k, v in x['pw'].items(): pw.setdefault(k, v)
        for k, v in x['tree'].items(): tree.setdefault(k, v)
    par = {}
    for p, cs in tree.items():
        for c in cs: par.setdefault(c, []).append(p)
    def path(i):
        out = [i]
        while out[-1] in par and par[out[-1]][0] not in out: out.append(par[out[-1]][0])
        return [{'id': x, 'name': (pw.get(x) or {}).get('n', x)} for x in reversed(out)]
    films = []
    for kind, base in (('ported', 'data/films-port'), ('generated', 'data/films-gen')):
        for fj in sorted(glob.glob(os.path.join(ROOT, base, '*', 'film.json'))):
            d = json.load(open(fj)); fid = d.get('film') or os.path.basename(os.path.dirname(fj))
            if kind == 'ported':
                title, line, rid = HUB[fid]
            else:
                src = (d.get('network') or {}).get('source', ''); m = re.search(r'R-HSA-\d+', src)
                rid, title = (m.group(0) if m else None), d.get('title', fid)
                stages = [s['title'] for s in d['stages']['list']]
                line = ' → '.join(stages[1:])   # the journey's own stage titles
            b = (d.get('lod') or {}).get('budget') or {}
            worst = (b.get('worstAtKeys') or {}).get('worstLight') if isinstance(b.get('worstAtKeys'), dict) else None
            if worst is None and isinstance(b.get('perKey'), dict):
                worst = max((v.get('light', v.get('lightTris', 0)) for v in b['perKey'].values() if isinstance(v, dict)), default=None)
            st = d['stages']['list']; s1 = st[1] if len(st) > 1 else st[0]
            route = ROUTE.get(fid) or route_of([x['title'] for x in st])
            key, name, organ, label, mesh, _ = SITE.get(route, (route, route, route, route, None, None))
            site = {'key': key, 'name': name, 'organ': organ, 'label': label, 'pos': [round(x, 4) for x in s1['t']],
                    'frame': 'body', 'unit': 'm', 'stage': s1['title'],
                    'how': "the camera target of the film's first stage below the whole body (stages.list[1].t, body frame, metres)",
                    'mesh': {'file': 'pack:body-map/meshes.bin', 'mesh': mesh} if mesh else None}
            films.append({'id': fid, 'kind': kind, 'site': site, 'folder': os.path.relpath(os.path.dirname(fj), ROOT), 'title': title, 'line': line,
                          'reactome': rid, 'path': path(rid) if rid in pw else [],
                          'route': ROUTE.get(fid) or route_of([s['title'] for s in d['stages']['list']]),
                          'durationS': round(d['total'], 1), 'segments': len(d['segs']),
                          'stages': [s['title'] for s in d['stages']['list']], 'worstLightTris': worst,
                          'status': 'plays with its own sim port in the app' if kind == 'ported' else 'data ready; needs the app\'s generic compartment engine (film.json sim.engine)',
                          'listed': fid in LISTED})
    # site.dot: the display position of the site's dot, one per key (body frame, metres), with its reason
    bm = json.load(open(BODYMAP)); names = {m['name']: m for m in bm['meshes']}
    pos_of = {f['id']: f['site']['pos'] for f in films}
    for f in films:
        st = f['site']; route = f['route']
        if route not in SITE: st['dot'] = st['pos']; st['dotWhy'] = 'no site entry: the true pos'; continue
        key, _, _, _, mesh, ref = SITE[route]
        assert mesh is None or mesh in names, f'{mesh} not in data/body-map/pack.json'   # batch F15: a site may have no highlight mesh yet
        if key in bm.get('dots', {}):
            d = bm['dots'][key]; st['dot'] = d['dot']; st['dotWhy'] = d['why'] + f" (on {d['vessel']}; {round(d['distanceFromPosM'] * 100, 1)} cm from pos)"
        else:
            st['dot'] = pos_of[ref]
            st['dotWhy'] = 'the true pos' if st['dot'] == st['pos'] else f"the pos of the site's route film {ref} (one dot per key; this film's pos differs by {max(abs(a - b) for a, b in zip(st['dot'], st['pos'])) * 1000:.1f} mm)"
    keys = {}
    for f in films: keys.setdefault(tuple(f['site']['dot']), set()).add(f['site']['key'])
    assert all(len(k) == 1 for k in keys.values()), 'two site keys share a dot'
    # browse tree: top > category > ... > film, only branches that hold a film (the owner: hide empty categories)
    tree_out = {}
    for f in films:
        node = tree_out
        for p in f['path'][:-1]:
            node = node.setdefault(p['id'], {'name': p['name'], 'children': {}, 'films': []})
            node = node['children'] if p is not f['path'][-2] else node
        (node if 'films' in node else node.setdefault('_root', {'name': '', 'children': {}, 'films': []}))['films'].append(f['id'])
    doc = {'v': 1, 'bodyMap': {'pack': 'body-map', 'file': 'pack:body-map/meshes.bin', 'manifest': 'pack:body-map/pack.json', 'readme': 'data/body-map/README.md',
                              'fields': 'site.key (shared by the films of one site), site.name (2-3 words), site.pos (true), site.dot (display position, one per key) + site.dotWhy, site.mesh {file, mesh}'},
           'rule': 'listed = listed in the app (LISTED in tools/film_catalogue.py, synced with the app); the chooser shows listed films only and hides categories without a listed film',
           'reactomeRelease': idx.get('release'), 'films': films, 'browse': tree_out}
    json.dump(doc, open(OUT, 'w'), indent=1, ensure_ascii=False)
    for f in films:
        print(('LISTED ' if f['listed'] else 'held   ') + f['id'].ljust(26) + ' > '.join(p['name'] for p in f['path'][1:]) + f"  ({f['durationS']} s, {f['segments']} segs, {f['worstLightTris']} tris)")


if __name__ == '__main__':
    main()
