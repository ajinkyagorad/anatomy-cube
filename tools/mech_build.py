"""M2 / M4: build the mechanism content for the Quest app (Anatomy Cube, CELLULAR tab) from the M1 store.

  tools/venv/bin/python -I tools/mech_build.py diagrams <selection>   fetch Reactome pathway diagrams (layouts, CC BY 4.0), resumable
  tools/venv/bin/python -I tools/mech_build.py build <selection> ...   write packs + index into mech/unity/Assets/StreamingAssets/anatomy-cube/cellular/mech/

selection = a top-level category name (e.g. Metabolism) or 'films' (the five hand-made films, Tier A).
One pack per top-level category: pathways, reactions and species in one JSON. Shapes are packed by tools/mech_pack.py.
Every string is ASCII (app rule). Every value says where it comes from; nothing is invented: what is not known is labelled
(PLACEHOLDER shape, default rate with its source, illustrative counts as SIMULATED).
"""
import os, sys, json, gzip, csv, re, math, glob, zipfile, unicodedata, collections, urllib.request, urllib.error, time
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MECH = os.path.join(ROOT, 'data/mech'); RAW = os.path.join(ROOT, 'data/raw')
DIAG = os.path.join(RAW, 'mech-diagram'); HPA = os.path.join(RAW, 'mech-hpa')
OUT = os.path.join(ROOT, 'mech/unity/Assets/StreamingAssets/anatomy-cube/cellular/mech')
RELEASE = 98
UA = {'User-Agent': 'Mozilla/5.0 (research data client)'}
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from mech_struct import load_store, selection, FILMS

# ---- the five hand-made films (Tier A): where they are set and their web sources (the specification)
FILM = {
    'R-HSA-71403': dict(film='krebs', web='krebs/site', script='krebs/narration2/script.json', timeline='krebs/site/assets/timeline-zoom.json', voice='krebs/site/assets/narration-zoom.mp3',
                        where=dict(organ='right thigh', tissue='vastus lateralis (skeletal muscle)', cell='muscle fibre', comp='mitochondrial matrix', basis='film (hand-made, Fable-reviewed)')),
    'R-HSA-70171': dict(film='glycolysis', web='pathways/glycolysis/site', script='pathways/glycolysis/narration/script.json', timeline='pathways/glycolysis/site/assets/timeline-zoom.json', voice='pathways/glycolysis/site/assets/narration-zoom.mp3',
                        where=dict(organ='right thigh', tissue='vastus lateralis (skeletal muscle)', cell='muscle fibre', comp='cytosol', basis='film (hand-made)')),
    'R-HSA-77289': dict(film='beta-oxidation', web='pathways/beta-oxidation/site', script='pathways/beta-oxidation/narration/script.json', timeline='pathways/beta-oxidation/site/assets/timeline.json', voice='pathways/beta-oxidation/site/assets/narration.mp3',
                        where=dict(organ='right thigh', tissue='vastus lateralis (skeletal muscle)', cell='muscle fibre', comp='mitochondrial matrix', basis='film (hand-made)')),
    'R-HSA-70635': dict(film='urea-cycle', web='pathways/urea-cycle/site', script='pathways/urea-cycle/narration/script.json', timeline='pathways/urea-cycle/site/assets/timeline.json', voice='pathways/urea-cycle/site/assets/narration.mp3',
                        where=dict(organ='liver', tissue='liver lobule', cell='hepatocyte', comp='mitochondrial matrix and cytosol', basis='film (hand-made)')),
    'R-HSA-71336': dict(film='pentose-phosphate', web='pathways/pentose-phosphate/site', script='pathways/pentose-phosphate/narration/script.json', timeline='pathways/pentose-phosphate/site/assets/timeline.json', voice='pathways/pentose-phosphate/site/assets/narration.mp3',
                        where=dict(organ='right thigh', tissue='vastus lateralis (skeletal muscle)', cell='muscle fibre', comp='cytosol', basis='film (hand-made)')),
}

# ---- compartments: which shared template scene each one is drawn in (GO cellular component names as Reactome uses them)
MEMBRANE_SIDES = {   # membrane: (outer / first side, inner / second side)
    'plasma membrane': ('extracellular region', 'cytosol'),
    'mitochondrial inner membrane': ('mitochondrial intermembrane space', 'mitochondrial matrix'),
    'mitochondrial outer membrane': ('cytosol', 'mitochondrial intermembrane space'),
    'endoplasmic reticulum membrane': ('cytosol', 'endoplasmic reticulum lumen'),
    'Golgi membrane': ('cytosol', 'Golgi lumen'),
    'lysosomal membrane': ('cytosol', 'lysosomal lumen'),
    'peroxisomal membrane': ('cytosol', 'peroxisomal matrix'),
    'nuclear envelope': ('cytosol', 'nucleoplasm'),
    'endosome membrane': ('cytosol', 'endosome lumen'),
    'late endosome membrane': ('cytosol', 'late endosome lumen'),
    'early endosome membrane': ('cytosol', 'early endosome lumen'),
    'Golgi-associated vesicle membrane': ('cytosol', 'Golgi-associated vesicle lumen'),
    'endocytic vesicle membrane': ('cytosol', 'endocytic vesicle lumen'),
    'secretory granule membrane': ('cytosol', 'secretory granule lumen'),
    'ficolin-1-rich granule membrane': ('cytosol', 'ficolin-1-rich granule lumen'),
    'specific granule membrane': ('cytosol', 'specific granule lumen'),
    'azurophil granule membrane': ('cytosol', 'azurophil granule lumen'),
    'tertiary granule membrane': ('cytosol', 'tertiary granule lumen'),
    'lipid droplet': ('cytosol', 'lipid droplet'),
    'endoplasmic reticulum-Golgi intermediate compartment membrane': ('cytosol', 'endoplasmic reticulum-Golgi intermediate compartment'),
    'phagocytic vesicle membrane': ('cytosol', 'phagocytic vesicle lumen'),
}
LUMEN_TEMPLATE = {   # lumen-like compartment -> template id (one shared scene per id, built once to DESIGN.md standards in the app)
    'cytosol': 'cytosol', 'mitochondrial matrix': 'mito_matrix', 'mitochondrial intermembrane space': 'mito_ims', 'nucleoplasm': 'nucleoplasm',
    'extracellular region': 'extracellular', 'endoplasmic reticulum lumen': 'er_lumen', 'Golgi lumen': 'golgi_lumen', 'lysosomal lumen': 'lysosome',
    'peroxisomal matrix': 'peroxisome', 'endosome lumen': 'vesicle', 'late endosome lumen': 'vesicle', 'early endosome lumen': 'vesicle',
    'secretory granule lumen': 'vesicle', 'Golgi-associated vesicle lumen': 'vesicle', 'endocytic vesicle lumen': 'vesicle', 'lipid droplet': 'lipid_droplet',
    'nucleolus': 'nucleoplasm', 'chromosome': 'nucleoplasm', 'nuclear envelope lumen': 'er_lumen', 'endoplasmic reticulum-Golgi intermediate compartment': 'vesicle',
}
CURRENCY = {   # cofactors, ions and water, drawn small and grey: the most frequent small molecules in all human Reactome reactions (counted 15 Nov 2026), checked by name
    '30616', '456216', '15377', '15378', '43474', '15379', '57783', '58349', '33019', '37565', '29101', '57287', '58189', '59789', '57856', '57540', '16526',   # ATP ADP H2O H+ Pi O2 NADPH NADP+ PPi GTP Na+ CoA-SH GDP SAM SAH NAD+ CO2
    '29108', '456215', '57945', '29103', '17996', '16240', '28938', '29105', '58343', '17544', '58339', '58223', '60377', '29033', '57692', '18421', '58307',   # Ca2+ AMP NADH K+ Cl- H2O2 NH4+ Zn2+ PAP HCO3- PAPS UDP CMP Fe2+ FAD O2.- FADH2
}

# -------------------------------------------------------------------------------------------------- text helpers (ASCII only)
REPL = {'→': '->', '←': '<-', '↔': '<->', 'α': 'alpha', 'β': 'beta', 'γ': 'gamma', 'δ': 'delta', 'ε': 'epsilon', 'ω': 'omega',
        '–': '-', '—': '-', '‘': "'", '’': "'", '“': '"', '”': '"', '±': '+/-', 'µ': 'u', 'μ': 'u', '×': 'x', '′': "'",
        '°': ' deg', '•': '-', '…': '...', ' ': ' ', ' ': ' ', '−': '-', '⁺': '+', '⁻': '-', '²': '2', '³': '3', '₂': '2', '₃': '3',
        '\u00df': 'ss', '\u223c': '~', '\u02b9': "'", '\u00f8': 'o', '\u00d8': 'O',
        '\u2010': '-', '\u2011': '-', '\u2012': '-', '\u00b7': '.', '\u2033': "''", '\u21cc': '<=>', '\u2264': '<=', '\u2265': '>=', '\u00ae': '(R)', '\u2122': '(TM)'}
GREEK = dict(zip('\u03b1\u03b2\u03b3\u03b4\u03b5\u03b6\u03b7\u03b8\u03b9\u03ba\u03bb\u03bc\u03bd\u03be\u03bf\u03c0\u03c1\u03c3\u03c4\u03c5\u03c6\u03c7\u03c8\u03c9',
                 'alpha beta gamma delta epsilon zeta eta theta iota kappa lambda mu nu xi omicron pi rho sigma tau upsilon phi chi psi omega'.split()))
GREEK.update({k.upper(): v.capitalize() for k, v in list(GREEK.items())})
DROPPED = collections.Counter()
def ascii_(t):
    if not t: return ''
    t = ''.join(REPL.get(ch) or GREEK.get(ch) or ch for ch in t)
    n_ = unicodedata.normalize('NFKD', t)
    for ch in n_:
        if ord(ch) > 126 and not unicodedata.combining(ch): DROPPED[ch] += 1   # reported at the end of the build
    t = n_.encode('ascii', 'ignore').decode()
    return re.sub(r'\s+', ' ', t).strip()
def cut(t, cap):
    """At most cap characters, at a word boundary, with '...' when something was cut (A1 audit: no mid-word cuts)."""
    t = t or ''
    if len(t) <= cap: return t
    return t[:cap - 3].rsplit(' ', 1)[0].rstrip(' ,;:-') + '...'
def sentences(t, n, cap):
    out, s = [], re.split(r'(?<=[.!?])\s+(?=[A-Z])', t or '')
    for x in s:
        if len(' '.join(out + [x])) > cap: break
        out.append(x)
        if len(out) >= n: break
    return ' '.join(out) if out else cut(t, cap)

# -------------------------------------------------------------------------------------------------- diagrams
def diagrams(sel):
    os.makedirs(DIAG, exist_ok=True); P, R, S = load_store(); n = collections.Counter()
    for pid in selection(P, sel):
        fn = os.path.join(DIAG, pid + '.json')
        if os.path.exists(fn) or os.path.exists(fn + '.none'): n['have'] += 1; continue
        try:
            b = urllib.request.urlopen(urllib.request.Request(f'https://reactome.org/download/current/diagram/{pid}.json', headers=UA), timeout=60).read()
            open(fn, 'wb').write(b); n['ok'] += 1
        except urllib.error.HTTPError as e:
            if e.code == 404: open(fn + '.none', 'w').write('no diagram of its own'); n['none'] += 1
            else: n['error'] += 1
        except Exception: n['error'] += 1
        time.sleep(0.15)
    print('diagrams', sel, dict(n), flush=True)

def diagram_for(pid, P):
    seen, todo = set(), [pid]
    while todo:                                    # self first, then parents (a sub-pathway is drawn inside its parent's diagram)
        p = todo.pop(0)
        if p in seen: continue
        seen.add(p); fn = os.path.join(DIAG, p + '.json')
        if os.path.exists(fn): return p, json.load(open(fn))
        todo += P[p].get('pa', [])
    return None, None

# -------------------------------------------------------------------------------------------------- where in the body (HPA, measured)
def load_hpa():
    up = {}
    with gzip.open(os.path.join(HPA, 'uniprot-human.tsv.gz'), 'rt') as f:
        next(f)
        for l in f:
            a = l.rstrip('\n').split('\t')
            if len(a) >= 4: up[a[0]] = dict(gene=a[1].split(' ')[0] if a[1] else '', name=a[2], len=int(a[3]) if a[3].isdigit() else 0)
    tpm = collections.defaultdict(dict)
    with zipfile.ZipFile(os.path.join(HPA, 'rna_tissue_consensus.tsv.zip')) as z:
        with z.open(z.namelist()[0]) as f:
            next(f)
            for l in f:
                g, gn, t, v = l.decode().rstrip('\n').split('\t'); tpm[gn][t] = float(v)
    return up, tpm

def where_hpa(genes, tpm):
    rows = [tpm[g] for g in genes if g in tpm and sum(tpm[g].values()) > 0]
    if len(rows) < 4: return None   # fewer than 4 genes: not enough to name a tissue (R1 QA)
    tissues = sorted(set().union(*rows)); M = np.array([[math.log2(r.get(t, 0) + 1) for t in tissues] for r in rows])
    E = (M - M.mean(1, keepdims=True)).mean(0); k = int(np.argmax(E))
    return dict(tissue=tissues[k], enrich_log2=round(float(E[k]), 2), genes=len(rows))

# -------------------------------------------------------------------------------------------------- layout
def own_layout(nodes, edges, seed=1):
    """Fruchterman-Reingold in 2D, deterministic; used only when Reactome has no diagram for the pathway."""
    n = len(nodes)
    if n == 0: return {}
    if n > 400:   # too many for an O(n^2) layout: a plain grid in reaction order (said in the layout note)
        w = int(math.ceil(math.sqrt(n))); return {k: np.array([i % w, i // w], float) for i, k in enumerate(nodes)}
    rng = np.random.default_rng(seed); X = rng.uniform(-1, 1, (n, 2)); idx = {k: i for i, k in enumerate(nodes)}
    E = np.array([(idx[a], idx[b]) for a, b in edges if a in idx and b in idx] or [(0, 0)])
    k = 1.6 / math.sqrt(n); t = 0.2
    for it in range(260):
        D = X[:, None, :] - X[None, :, :]; d2 = (D ** 2).sum(-1) + 1e-6
        F = (D * (k * k / d2)[:, :, None]).sum(1)
        if len(E):
            V = X[E[:, 0]] - X[E[:, 1]]; L = np.sqrt((V ** 2).sum(1)) + 1e-6; A = V * (L / k)[:, None]
            np.add.at(F, E[:, 0], -A); np.add.at(F, E[:, 1], A)
        F -= X * 0.05
        L = np.sqrt((F ** 2).sum(1)) + 1e-9; X += F / L[:, None] * np.minimum(L, t)[:, None]; t *= 0.985
    return {k_: X[i] for k_, i in idx.items()}

def norm_xy(pos):
    if not pos: return pos
    A = np.array(list(pos.values()), float); lo, hi = A.min(0), A.max(0); s = max(hi - lo) or 1.0; c = (lo + hi) / 2
    return {k: [round(float((v[0] - c[0]) / s), 4), round(float(-(v[1] - c[1]) / s), 4)] for k, v in pos.items()}   # y up, longest side = 1

# -------------------------------------------------------------------------------------------------- frame cost (mirrors MechScene.Window / Build)
MAX_ENZ, MAX_MOL, COPIES_ENZ, COPIES_MOL = 14, 24, 2, 8
def window_cost(rs, rxo, spo, info, net_nodes, membrane):
    """The worst window of the pathway (the app shows one window of reactions at a time)."""
    best, start, n = None, 0, 0
    while start < len(rs) and n < 400:
        c, end = window_cost_one(rs, start, rxo, spo, info, net_nodes, membrane); n += 1
        if best is None or c['tris'] > best['tris']: best = c
        start = max(end, start + 1)
    if best is None: best, _ = window_cost_one(rs, 0, rxo, spo, info, net_nodes, membrane)
    best['windows'] = n; best['basis'] = best['basis'].replace('first window', f'worst of {n} windows'); return best

def window_cost_one(rs, start, rxo, spo, info, net_nodes, membrane):
    """Triangles and draws of the first window the app shows (the largest windows are about the same): real triangle counts of
    the packed shapes, light ball-and-stick (heavy atoms x 8 + bonds x 12 triangles), crowding (up to 600 x 80), network nodes x 80."""
    enz, mol, end, taken = [], [], start, 0
    for r in rs[start:]:
        add = [c for c in rxo[r].get('cat', []) if c not in enz]
        if taken and len(enz) + len(add) > MAX_ENZ: break
        enz += add; taken += 1; end += 1
        for x in rxo[r]['i'] + rxo[r]['o']:
            v = spo[str(x)]
            if v['k'] == 'small' and v.get('chebi') not in ('15377', '15378') and x not in mol: mol.append(x)
    mol = sorted(mol, key=lambda x: 1 if spo[str(x)].get('cur') else 0)[:MAX_MOL]
    part = []
    for r in rs[start:end]:
        for x in rxo[r]['i'] + rxo[r]['o']:
            if spo[str(x)]['k'] != 'small' and x not in enz and x not in part: part.append(x)
    part = part[:10]
    tris = sum(COPIES_ENZ * ((info.get(spo[str(x)]['shape']) or {}).get('tris') or 80) for x in part)
    for e in enz:
        i = info.get(spo[str(e)]['shape']); tris += COPIES_ENZ * (i['tris'] if i else 80)
    for m in mol:
        i = info.get(spo[str(m)]['shape']); heavy = max(1, int((i['atoms'] if i else 1) * 0.55))
        tris += (COPIES_MOL // 2 if spo[str(m)].get('cur') else COPIES_MOL) * (heavy * 8 + heavy * 12 if i else 80)
    box = 60.0; tris += min(600, int(0.2 * box ** 3 / 65.45 * 0.25)) * 80 + net_nodes * 80
    return dict(tris=int(tris), draws=len(enz) + len(mol) + len(part) + 8 + (1 if membrane else 0), enz=len(enz), mol=len(mol), part=len(part),
                basis=f'first window: up to {MAX_ENZ} enzymes and 10 protein participants x {COPIES_ENZ} copies (real triangle counts), up to {MAX_MOL} molecule kinds x {COPIES_MOL}, crowding, network nodes'), end

# -------------------------------------------------------------------------------------------------- build
def build(sels):
    global OUT
    P, R, S = load_store(); pick = json.load(open(os.path.join(MECH, 'shapes-pick.json')))
    sp_shape, shapes = pick['species'], pick['shapes']
    info = json.load(open(os.path.join(OUT, 'shapes.json')))['shapes'] if os.path.exists(os.path.join(OUT, 'shapes.json')) else {}
    packed = set(json.load(open(os.path.join(OUT, 'shapes.json')))['shapes']) if os.path.exists(os.path.join(OUT, 'shapes.json')) else None   # run tools/mech_pack.py pack first
    up, tpm = load_hpa()
    csv.field_size_limit(10 ** 9)
    chebi_name = {}
    for r in csv.DictReader(gzip.open(os.path.join(RAW, 'mech-src/chebi-compounds.tsv.gz'), 'rt'), delimiter='\t'):
        chebi_name[r['id']] = r['ascii_name'] or r['name']
    tops = {k: v['n'] for k, v in P.items() if not v.get('pa')}
    def top_of(pid):
        seen, todo, out = set(), [pid], set()
        while todo:
            p = todo.pop()
            if p in seen: continue
            seen.add(p)
            if p in tops: out.add(p)
            todo += P[p].get('pa', [])
        return sorted(out)
    os.makedirs(os.path.join(OUT, 'packs'), exist_ok=True)
    idx_fn = os.path.join(OUT, 'index.json')
    index = json.load(open(idx_fn)) if os.path.exists(idx_fn) else dict(v=1, pw={}, cats={}, tree={})
    report = []
    for sel in sels:
        pws = selection(P, sel)
        cat = 'films' if sel == 'films' else [k for k, v in tops.items() if v == sel][0]
        slug = 'films' if sel == 'films' else re.sub(r'[^a-z0-9]+', '-', sel.lower()).strip('-')
        rx_all = sorted({r for p in pws for r in P[p]['r']})
        used = set()
        for r in rx_all:
            x = R[str(r)]; used.update(x['i']); used.update(x['o']); used.update(m[0] for m in x['m'])
        # ---- species
        spo = {}
        for s in sorted(used):
            v = S[str(s)]; sh = sp_shape.get(str(s), {'shape': 'none'}); o = dict(n=ascii_(v['n']), c=v['c'], k=v['k'])
            if v['ch']:
                o['chebi'] = v['ch'][0]; full = chebi_name.get(v['ch'][0])
                if full and v['k'] == 'small': o['full'] = ascii_(full)
                if v['ch'][0] in CURRENCY: o['cur'] = 1
            if v['u']:
                o['u'] = v['u'][:12]
                genes = [up.get(u.split('-')[0], {}).get('gene', '') for u in v['u']]; o['genes'] = sorted({g for g in genes if g})[:12]
                if len(v['u']) == 1 and up.get(v['u'][0].split('-')[0]): o['full'] = ascii_(re.split(r' \(', up[v['u'][0].split('-')[0]]['name'])[0])
                lens = [up.get(u.split('-')[0], {}).get('len', 0) for u in v['u']]
                o['len'] = (lens[0] if v['k'] == 'set' else sum(lens)) if all(lens) else 0   # residues (UniProt): sizes a PLACEHOLDER truthfully
            o['shape'] = sh['shape'] if packed is None or sh['shape'] in packed else 'none'   # chosen but not available (no 3D conformer, unreadable): counted as without shape
            if sh.get('set'): o['set'] = 1
            if sh.get('missing'): o['miss'] = sh['missing'][:12]
            spo[str(s)] = o
        # ---- reactions
        rxo = {}
        for r in rx_all:
            x = R[str(r)]
            tt = ascii_(x['t'])
            if len(x['t']) >= 300 and not tt.endswith('.'): tt = tt.rsplit(' ', 1)[0].rstrip(' ,;:-') + '...'   # the import keeps 300 characters
            o = dict(n=ascii_(x['n']), c=x['c'], i=x['i'], o=x['o'], t=tt)
            for role in ('catalyst', 'activator', 'inhibitor'):
                ids = [m[0] for m in x['m'] if m[1] == role]
                if ids: o[role[:3]] = ids
            if x['rev']: o['rev'] = 1
            rxo[str(r)] = o
        def sides_of(c):
            """A membrane's two sides: the table, else (cytosol, '<organelle> lumen') for an organelle membrane not in it."""
            if c in MEMBRANE_SIDES: return MEMBRANE_SIDES[c]
            if c.endswith(' membrane') and c != 'plasma membrane': return ('cytosol', c[:-len(' membrane')] + ' lumen')
            return None
        def template_of(rs_):
            """The compartments in the box for these reactions: one lumen, or one membrane with its two sides - whichever holds
            the most of what must be drawn (catalysts count twice). A membrane is chosen only if it holds a real share of the
            participants (at least 10%, or a catalyst); the main side is the busier one (A1 audit)."""
            occ = collections.Counter(); cat_c = set()
            for r in rs_:
                for s_ in rxo[r].get('cat', []): occ[spo[str(s_)]['c']] += 2; cat_c.add(spo[str(s_)]['c'])
                for s_ in rxo[r]['i'] + rxo[r]['o']: occ[spo[str(s_)]['c']] += 1
                occ[rxo[r]['c']] += 1
            total = sum(occ.values()) or 1; cands = []
            for c in occ:
                if not c: continue
                sd = sides_of(c)
                if sd:
                    a_, b_ = sd
                    lesser = min(occ.get(a_, 0), occ.get(b_, 0))
                    # a membrane only when it (with its quieter side) holds a real share: else the lumen alone shows the pathway better
                    if (occ[c] + lesser) < 0.15 * total and not (c in cat_c and occ[c] >= 0.1 * total): continue
                    main = a_ if occ.get(a_, 0) > occ.get(b_, 0) else b_ if occ.get(b_, 0) > 0 else None
                    if main is None: main = b_ if b_ != 'cytosol' else a_
                    cands.append((occ[c] + max(occ.get(a_, 0), occ.get(b_, 0)) + 0.5 * min(occ.get(a_, 0), occ.get(b_, 0)),
                                  dict(main=main, tpl=LUMEN_TEMPLATE.get(main, 'generic'), membrane=c, side_a=a_, side_b=b_)))
                else:
                    cands.append((occ[c], dict(main=c, tpl=LUMEN_TEMPLATE.get(c, 'generic'))))
            t = max(cands, key=lambda x: x[0])[1] if cands else dict(main=None, tpl='cytosol')
            other = sorted({c for c in occ if c and c not in (t.get('main'), t.get('membrane'), t.get('side_a'), t.get('side_b'))})
            if other: t['elsewhere'] = other[:8]
            return t
        # ---- pathways
        pwo = {}
        for pid in pws:
            p = P[pid]; rs = [str(r) for r in p['r']]
            if not rs and not p.get('ch'): continue
            # compartments and template (the same rule as for each window)
            tpl = template_of(rs) if rs else dict(main=None, tpl='cytosol')
            # layout: the Reactome diagram (curated, CC BY 4.0) or our own
            net, lay_src = None, None
            dpid, d = diagram_for(pid, P) if rs else (None, None)
            if d:
                rset = set(int(r) for r in rs); ed = [e for e in d.get('edges', []) if e.get('reactomeId') in rset]
                if len(ed) >= max(1, 0.5 * len(rs)):
                    nodes = {n_['id']: n_ for n_ in d.get('nodes', [])}; pos = {}; links = []
                    for e in ed:
                        pos['r' + str(e['reactomeId'])] = (e['position']['x'], e['position']['y'])
                        for role, key in (('i', 'inputs'), ('o', 'outputs'), ('cat', 'catalysts'), ('act', 'activators'), ('inh', 'inhibitors')):
                            for q in e.get(key, []) or []:
                                nd = nodes.get(q['id'])
                                if not nd or not nd.get('reactomeId'): continue
                                k = 'n' + str(nd['id']); pos[k] = (nd['position']['x'], nd['position']['y'])
                                links.append([('r' + str(e['reactomeId'])), k, role, nd['reactomeId']])
                    xy = norm_xy(pos); used_nodes = sorted({l[1] for l in links})
                    miss = [r for r in rs if 'r' + r not in xy]   # reactions this diagram does not draw: a row under it (said in the layout note)
                    for k_, r in enumerate(miss): xy['r' + r] = [round(-0.5 + (k_ + 0.5) / len(miss), 4), -0.62]
                    net = dict(r={k[1:]: xy[k] for k in xy if k[0] == 'r'}, n=[[int(k[1:]), next(l[3] for l in links if l[1] == k)] + xy[k] for k in used_nodes],
                               e=[[int(l[0][1:]), int(l[1][1:]), l[2]] for l in links])
                    lay_src = f'Reactome diagram {dpid} (CC BY 4.0)' + (f'; {len(miss)} reactions not on it are in the row below' if miss else '')
            if not net and rs and len(rs) > 120 and p.get('ch'):
                # a large grouping pathway with no diagram of its own: the network shows its sub-pathways (a ring of overviews)
                ch = p['ch']; net = dict(r={}, n=[], e=[], sub=[[c, round(0.45 * math.cos(2 * math.pi * k / len(ch)), 4), round(0.45 * math.sin(2 * math.pi * k / len(ch)), 4)] for k, c in enumerate(ch)])
                lay_src = 'overview: its sub-pathways (too large to draw as one network)'
            if not net and rs:
                nodes = ['r' + r for r in rs] + sorted({'s' + str(s) for r in rs for s in rxo[r]['i'] + rxo[r]['o'] if not spo[str(s)].get('cur')})
                edges = [('s' + str(s), 'r' + r) for r in rs for s in rxo[r]['i'] if not spo[str(s)].get('cur')] + [('r' + r, 's' + str(s)) for r in rs for s in rxo[r]['o'] if not spo[str(s)].get('cur')]
                xy = norm_xy(own_layout(nodes, edges, seed=int(pid.split('-')[-1]) % 9973))
                net = dict(r={k[1:]: xy[k] for k in xy if k[0] == 'r'}, n=[[int(k[1:]), int(k[1:])] + xy[k] for k in xy if k[0] == 's'],
                           e=[[int(r), int(s), 'i'] for r in rs for s in rxo[r]['i'] if not spo[str(s)].get('cur')] + [[int(r), int(s), 'o'] for r in rs for s in rxo[r]['o'] if not spo[str(s)].get('cur')])
                lay_src = 'own layout (force-directed; Reactome has no diagram for it)'
            # order of reactions for the guided walk: left to right, top to bottom on the diagram (curators draw the flow)
            if net and net['r']: rs = sorted(rs, key=lambda r: (round(-net['r'].get(r, [0, 0])[1] * 4), net['r'].get(r, [0, 0])[0]))
            # windows of reactions shown at a time (the frame budget, MechScene.Window) - each with the template of ITS reactions,
            # so a window whose enzymes sit in another compartment shows that compartment, not an empty box
            def placeable(t, rs_):   # every catalyst of these reactions sits in the box of template t
                inbox = {t.get('main'), t.get('membrane'), t.get('side_a'), t.get('side_b')} if t.get('membrane') else {t.get('main')}
                return all(spo[str(c)]['c'] in inbox for r in rs_ for c in rxo[r].get('cat', []))
            wins, st = [], 0
            while st < len(rs) and len(wins) < 400:
                ez, taken = [], 0
                for r in rs[st:]:
                    add = [c for c in rxo[r].get('cat', []) if c not in ez]
                    if taken and len(ez) + len(add) > MAX_ENZ: break
                    # a new window when this reaction's enzymes would sit outside the box of the window so far (R3 QA)
                    if taken and placeable(template_of(rs[st:st + taken]), rs[st:st + taken]) and not placeable(template_of(rs[st:st + taken + 1]), rs[st:st + taken + 1]): break
                    ez += add; taken += 1
                wt = template_of(rs[st:st + taken]); wins.append(dict(s=st, e=st + taken, tpl=wt)); st += max(1, taken)
            win_out = [w for w in wins] if len(wins) > 1 or (wins and wins[0]['tpl'] != tpl) else None
            # participants
            enz = sorted({s for r in rs for s in rxo[r].get('cat', [])}); mets = sorted({s for r in rs for s in rxo[r]['i'] + rxo[r]['o']})
            prot = sorted({s for s in set(enz) | set(mets) if spo[str(s)].get('u')})
            cov = collections.Counter((spo[str(s)]['shape'].split(':')[0] if spo[str(s)]['shape'] != 'none' else 'none') for s in prot)
            smalls = [s for s in mets if spo[str(s)]['k'] == 'small']
            scov = collections.Counter(('3d' if spo[str(s)]['shape'] != 'none' else 'none') for s in smalls)
            # where in the body: catalysts AND the proteins that take part (receptors, channels, carriers), at least 4 genes (R1 QA)
            genes = sorted({g for s in set(enz) | set(prot) for g in spo[str(s)].get('genes', [])})
            w = FILM[pid]['where'] if pid in FILM else None
            if not w:
                h = where_hpa(genes, tpm)
                if h and h['enrich_log2'] >= 1.0:
                    w = dict(tissue=h['tissue'], basis=f"Human Protein Atlas RNA consensus: enzymes of this pathway are {2 ** h['enrich_log2']:.1f}x above their own average in {h['tissue']} ({h['genes']} genes); HPA CC BY 4.0")
                else:
                    w = dict(tissue='most cells', basis='enzymes expressed broadly (Human Protein Atlas RNA consensus, CC BY 4.0)' if h else 'too few enzymes with expression data', shown_in='skeletal muscle fibre (the app\'s standard place)')
            # frame cost estimate (instanced: one draw per distinct shape); counts are SIMULATED, illustrative
            cost = window_cost(rs, rxo, spo, info, len(net['n']) if net else 0, bool(tpl.get('membrane')))
            checks = []
            if not rs: checks.append('no reactions of its own (a grouping pathway)')
            if any(not rxo[r]['i'] or not rxo[r]['o'] for r in rs): checks.append(f"{sum(1 for r in rs if not rxo[r]['i'] or not rxo[r]['o'])} reactions without input or output")
            if any(not spo[str(s)]['c'] for s in mets): checks.append('participant without compartment')
            if cov.get('none'): checks.append(f"{cov['none']} proteins shown as PLACEHOLDER (no PDB entry and no AlphaFold model)")
            if scov.get('none'): checks.append(f"{scov['none']} small molecules without a single 3D structure (shown as labelled dots)")
            o = dict(n=ascii_(p['n']), top=top_of(pid), sum=cut(ascii_(sentences(p.get('s', ''), 3, 420)), 420), rx=[int(r) for r in rs], ch=p.get('ch', []), enz=enz,
                     main=[s for s in mets if not spo[str(s)].get('cur') and spo[str(s)]['k'] == 'small'], tpl=tpl, where=w,
                     net=net, layout=lay_src, cov=dict(prot=len(prot), exp=cov.get('pdb', 0), pred=cov.get('af', 0), cl=cov.get('cluster', 0), ph=cov.get('none', 0), small=len(smalls), small3d=scov.get('3d', 0)),
                     cost=cost, checks=checks, tier='A' if pid in FILM else 'C', src=f'Reactome {pid}, release {RELEASE}, data CC0 1.0')
            if win_out: o['win'] = win_out
            if pid in FILM:
                f = FILM[pid]; o['film'] = f['film']
                try:
                    sc = json.load(open(os.path.join(ROOT, f['script']))); tl = json.load(open(os.path.join(ROOT, f['timeline'])))
                    segs = {s_['id']: s_ for s_ in tl.get('segments', [])} if isinstance(tl, dict) else {}
                    o['narration'] = [dict(id=a[0], scene=a[1], text=ascii_(a[2]), start=segs.get(a[0], {}).get('start'), dur=segs.get(a[0], {}).get('dur')) for a in sc]
                    o['voice'] = os.path.basename(f['voice']); o['voice_total'] = tl.get('total')
                except Exception as e: o['checks'].append('film narration not read: ' + repr(e)[:80])
                st = json.load(open(os.path.join(ROOT, f['web'], 'assets/steps.json')))
                o['steps'] = [dict(key=s_.get('key'), id=s_['id'], name=ascii_(s_['name'])) for s_ in st['steps']]
                o['steps_src'] = ascii_(st.get('source', ''))
            pwo[pid] = o
        # curation overrides (data/mech/curation/*.json, written by the QA batches): where / template / tier / hidden, each with its source
        for cf in sorted(glob.glob(os.path.join(MECH, 'curation', '*.json'))):
            try: cur = json.load(open(cf))
            except Exception as e: print('curation file unreadable', cf, e); continue
            for pid, ov in (cur.get('pathways') or {}).items():
                if pid not in pwo: continue
                o = pwo[pid]
                if not ov.get('src'): o['checks'].append('curation without a source ignored: ' + os.path.basename(cf)); continue
                if ov.get('where'): o['where'] = dict(ov['where'], basis=ascii_(ov['where'].get('basis') or ('curated: ' + ov['src'])))
                if ov.get('tpl'):
                    t_ = dict(o['tpl']); t_.update(ov['tpl'])
                    sd = sides_of(t_['membrane']) if t_.get('membrane') else None
                    if t_.get('membrane') and (not sd or t_.get('main') not in sd):
                        o['checks'].append('curated template inconsistent (main not a side of its membrane): computed one kept')   # A1/R3 follow-up
                    else:
                        if sd: t_['side_a'], t_['side_b'] = sd
                        o['tpl'] = t_
                if ov.get('tier') in ('A', 'B', 'C'): o['tier'] = ov['tier']
                if ov.get('note'): o['note'] = ascii_(ov['note'])
                if ov.get('hide'): o['hidden'] = ascii_(ov.get('hide_reason') or 'hidden by curation')
                o['curated'] = ascii_(ov['src'])
        pack = dict(v=1, cat=cat, name=sel, release=RELEASE, licence='Reactome data CC0 1.0; diagram layouts CC BY 4.0 (Reactome); names ChEBI CC BY 4.0, UniProt CC BY 4.0; tissue HPA CC BY 4.0',
                    defaults=dict(kcat_per_s=10, kcat_src='median kcat of about 1,900 enzymes (Bar-Even et al., Biochemistry 2011); used where no measured value is given, labelled',
                                  copies_enzyme=2, copies_molecule=8, copies_src='illustrative counts (SIMULATED), not concentrations'),
                    pw=pwo, rx=rxo, sp=spo)
        fn = os.path.join(OUT, 'packs', slug + '.json'); json.dump(pack, open(fn, 'w'), separators=(',', ':'))
        # ---- index entries (browse tree + search + cost)
        index['cats'][cat] = dict(n=sel if sel != 'films' else 'Films (hand-made)', pack=slug, pw=len(pwo), rx=len(rxo))
        for pid, o in pwo.items():
            e = dict(n=o['n'], pack=slug, tier=o['tier'], rx=len(o['rx']), top=o['top'], tpl=o['tpl']['tpl'], where=o['where'].get('tissue') or o['where'].get('organ'),
                     cov=o['cov'], cost=o['cost']['tris'], draws=o['cost']['draws'], ok=not any('PLACEHOLDER' in c or 'without input' in c for c in o['checks']))
            if o.get('film'): e['film'] = o['film']
            if o.get('hidden'): continue
            if pid in index['pw'] and index['pw'][pid].get('film') and slug != 'films': e['film'] = index['pw'][pid]['film']; e['tier'] = 'A'
            index['pw'][pid] = e
            if o['ch']: index['tree'][pid] = o['ch']
        report.append((sel, len(pwo), len(rxo), len(spo), os.path.getsize(fn)))
    index['tops'] = sorted(tops, key=lambda t: tops[t]); index['release'] = RELEASE; index['built'] = time.strftime('%Y-%m-%d')
    json.dump(index, open(idx_fn, 'w'), separators=(',', ':'))
    for r in report: print('pack', r[0], r[1], 'pathways', r[2], 'reactions', r[3], 'species', round(r[4] / 1e6, 2), 'MB')
    print('index', len(index['pw']), 'pathways', round(os.path.getsize(idx_fn) / 1e3), 'KB')
    if DROPPED: print('characters dropped by the ASCII rule (add them to REPL):', ', '.join(f'U+{ord(c):04X} x{n}' for c, n in DROPPED.most_common(12)))

if __name__ == '__main__':
    cmd = sys.argv[1]
    if cmd == 'diagrams': [diagrams(s) for s in sys.argv[2:]]
    elif cmd == 'build':
        a = sys.argv[2:]
        if '--out' in a: i = a.index('--out'); OUT = os.path.join(ROOT, a[i + 1]); a = a[:i] + a[i + 2:]
        build(a)
