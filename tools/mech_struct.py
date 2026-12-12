"""M4 shapes for the Quest app: pick the real structure of every protein, complex and small molecule used by a set of
Reactome pathways, download it, and build light shapes plus atoms for the selected view.

  protein / complex : UniProt -> best experimental PDB entry (SIFTS chain map; wwPDB resolutions; both CC0 / free)
                      -> biological assembly 1 from RCSB ModelServer, keeping only the chains of that protein or complex
                      -> Gaussian molecular surface (sigma 2.4 A or more; RECONSTRUCTED from OBSERVED atoms), about 1,500 triangles
                      no experimental entry -> AlphaFold DB model (CC BY 4.0), labelled PREDICTED
                      neither -> PLACEHOLDER sphere sized from the number of residues (labelled)
  set (one of A, B, C) : one member is shown, the one with the best structure; the others are listed
  small molecule    : ChEBI -> PDB Chemical Component (ChEBI cross-references, CC BY 4.0; via conjugate acid/base or tautomer)
                      -> CCD ideal coordinates (CC0), ball-and-stick in the app

usage:  tools/venv/bin/python -I tools/mech_struct.py pick  <selection>      selection = a top-level category name, or 'films'
        tools/venv/bin/python -I tools/mech_struct.py fetch                  downloads what pick chose (resumable)
        tools/venv/bin/python -I tools/mech_struct.py mesh                   builds data/mech/shapes/*.npz (resumable)
"""
import os, sys, json, gzip, csv, re, math, time, collections, urllib.request, urllib.error, concurrent.futures as cf
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MECH, SRC = os.path.join(ROOT, 'data/mech'), os.path.join(ROOT, 'data/raw/mech-src')
RAWPDB, RAWAF, RAWCCD = (os.path.join(ROOT, 'data/raw', d) for d in ('mech-pdb', 'mech-af', 'mech-ccd'))
SHAPES = os.path.join(MECH, 'shapes')
UA = {'User-Agent': 'Mozilla/5.0 (research data client)'}
FILMS = ['R-HSA-71403', 'R-HSA-70171', 'R-HSA-77289', 'R-HSA-70635', 'R-HSA-71336']   # Krebs, glycolysis, beta-oxidation (mito fatty acid), urea cycle, pentose phosphate
MAX_ATOMS, MAX_CHAINS = 60000, 24
import threading; PCLOCK = threading.Lock()

def get(url, tries=4):
    for k in range(tries):
        try: return urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=120).read()
        except urllib.error.HTTPError as e:
            if e.code in (400, 404): raise
            time.sleep(2 + 3 * k)
        except Exception: time.sleep(2 + 3 * k)
    raise RuntimeError('failed ' + url)

def load_store():
    P = json.load(open(os.path.join(MECH, 'pathways.json'))); R = json.load(open(os.path.join(MECH, 'reactions.json'))); S = json.load(open(os.path.join(MECH, 'species.json')))
    return P, R, S

def selection(P, sel):
    if sel == 'films': return FILMS
    top = [k for k, v in P.items() if not v.get('pa') and v['n'] == sel]
    if not top: sys.exit('no top-level category named ' + sel)
    out, todo = [], [top[0]]
    while todo:
        k = todo.pop(); out.append(k); todo += P[k].get('ch', [])
    return sorted(set(out))

# ---------------------------------------------------------------------------------------------------------- pick
def load_sifts(need):
    by = collections.defaultdict(lambda: collections.defaultdict(lambda: collections.defaultdict(int)))   # uniprot -> pdb -> chain -> residues
    with gzip.open(os.path.join(SRC, 'pdb_chain_uniprot.csv.gz'), 'rt') as f:
        next(f); rd = csv.DictReader(f)
        for r in rd:
            u = r['SP_PRIMARY']
            if u not in need: continue
            try: n = int(r['SP_END']) - int(r['SP_BEG']) + 1
            except ValueError: continue
            by[u][r['PDB'].lower()][r['CHAIN']] += max(0, n)
    return by

def load_res():
    res = {}
    for line in open(os.path.join(SRC, 'resolu.idx'), errors='replace'):
        m = re.match(r'^(\w{4})\s*;\s*(-?[\d.]+)', line)
        if m: res[m.group(1).lower()] = float(m.group(2))
    return res

def score_entry(pdb, comps, by, res):
    chains, covered, resid = {}, set(), 0
    for u in comps:
        ch = by.get(u, {}).get(pdb)
        if not ch: continue
        covered.add(u); resid += max(ch.values())
        for c, n in ch.items(): chains[c] = u
    r = res.get(pdb, 9.0); rp = 3.5 if r <= 0 else r      # NMR / other: treated as 3.5 A
    est = sum(by[chains[c]][pdb][c] for c in chains) * 8
    return (len(covered), min(resid, 4000) - 150 * max(0, rp - 2.5), -rp), chains, covered, r, est

UPLEN = {}
def load_uplen():
    fn = os.path.join(ROOT, 'data/raw/mech-hpa/uniprot-human.tsv.gz')
    if os.path.exists(fn):
        with gzip.open(fn, 'rt') as f:
            next(f)
            for l in f:
                a = l.rstrip('\n').split('\t')
                if len(a) >= 4 and a[3].isdigit(): UPLEN[a[0]] = int(a[3])

def coverage(u, pdb, by):
    n = UPLEN.get(u.split('-')[0]); got = max(by.get(u, {}).get(pdb, {0: 0}).values())
    return got / n if n else 1.0

def best_entry(comps, by, res, min_cov=0.0, min_comps=1):
    cand = set(p for u in comps for p in by.get(u, {}))
    best = None
    for pdb in cand:
        s, chains, covered, r, est = score_entry(pdb, comps, by, res)
        if r > 4.5: continue                                 # too coarse to show a surface honestly
        if len(covered) < min_comps: continue
        if min_cov and any(coverage(u, pdb, by) < min_cov for u in covered): continue   # a small fragment does not stand for the protein (R1/R2 QA)
        if best is None or s > best[0]: best = (s, pdb, chains, covered, r, est)
    return best

MIN_COV_SINGLE, MIN_COV_COMPLEX, MAX_CLUSTER = 0.35, 0.5, 6
def load_overrides():
    """data/mech/curation/structures.tsv: old shape key -> new PDB entry + chains, or an AlphaFold model (from the QA batches, each checked at RCSB)."""
    o, fn = {}, os.path.join(MECH, 'curation/structures.tsv')
    if os.path.exists(fn):
        for r in csv.DictReader(open(fn), delimiter='\t'):
            if re.match(r'^[0-9][A-Za-z0-9]{3}$', r['new']) or re.match(r'^AF-[A-Z0-9]+(-\d+)?-F1$', r['new']): o[r['old_shape']] = r   # only real ids (QA rows can say 'keep')
    return o

def pick(sel):
    P, R, S = load_store(); pws = selection(P, sel)
    rx = sorted({r for p in pws for r in P[p]['r']}); used = set()
    for r in rx:
        x = R[str(r)]; used.update(x['i']); used.update(x['o']); used.update(m[0] for m in x['m'])
    need = {u for s in used for u in S[str(s)]['u']}
    print(len(pws), 'pathways', len(rx), 'reactions', len(used), 'species', len(need), 'UniProt', flush=True)
    by, res = load_sifts(need), load_res(); load_uplen(); OVR = load_overrides()
    old = json.load(open(os.path.join(MECH, 'shapes-pick.json'))) if os.path.exists(os.path.join(MECH, 'shapes-pick.json')) else {'species': {}, 'shapes': {}}
    sp_map, shapes = old['species'], old['shapes']
    # small molecules: ChEBI -> CCD
    chebi_ccd, rel = {}, collections.defaultdict(set)
    srcid = {r['id']: r['name'] for r in csv.DictReader(gzip.open(os.path.join(SRC, 'chebi-source.tsv.gz'), 'rt'), delimiter='\t')}
    for r in csv.DictReader(gzip.open(os.path.join(SRC, 'chebi-database_accession.tsv.gz'), 'rt'), delimiter='\t'):
        if srcid.get(r['source_id']) == 'PDBeChem':
            m_ = re.match(r'^([A-Za-z0-9]{1,5})(?:_[A-Za-z0-9]+|[a-z][A-Za-z0-9]*)?$', r['accession_number'])   # GLU_LFOH, U5PrF10 -> GLU, U5P (R1 QA)
            if m_: chebi_ccd.setdefault(r['compound_id'], m_.group(1).upper())
    ov_ = os.path.join(MECH, 'curation/chebi-ccd.tsv')
    if os.path.exists(ov_):
        for r in csv.DictReader(open(ov_), delimiter='\t'): chebi_ccd[r['chebi']] = r['ccd'].upper()   # checked by the QA batches
    for r in csv.DictReader(gzip.open(os.path.join(SRC, 'chebi-relation.tsv.gz'), 'rt'), delimiter='\t'):
        if r['relation_type_id'] in ('6', '7', '11'): rel[r['init_id']].add(r['final_id']); rel[r['final_id']].add(r['init_id'])
    csv.field_size_limit(10 ** 9); want = {c for s in used for c in S[str(s)]['ch']}; ikey = {}
    for r in csv.DictReader(gzip.open(os.path.join(SRC, 'chebi-structures.tsv.gz'), 'rt'), delimiter='\t'):
        if r['compound_id'] in want and r['standard_inchi_key'] and (r['default_structure'] in ('t', 'True', 'true', '1') or r['compound_id'] not in ikey): ikey[r['compound_id']] = r['standard_inchi_key']
    def ccd_of(ch):
        if ch in chebi_ccd: return chebi_ccd[ch], 'direct'
        seen, front = {ch}, [ch]
        for depth in (1, 2):
            nxt = []
            for c in front:
                for d in sorted(rel.get(c, ())):
                    if d in seen: continue
                    if d in chebi_ccd: return chebi_ccd[d], 'via CHEBI:' + d
                    seen.add(d); nxt.append(d)
            front = nxt
        return None, None
    reps = {}
    rf = os.path.join(MECH, 'curation/representatives.tsv')
    if os.path.exists(rf):
        for r in csv.DictReader(open(rf), delimiter='\t'): reps[r['species']] = r   # a class shown as ONE sourced representative species (M1 QA)
    n = collections.Counter()
    for s in sorted(used):
        v = S[str(s)]; key = None
        if str(s) in reps:
            r_ = reps[str(s)]; key = 'ccd:' + r_['ccd']
            shapes.setdefault(key, dict(kind='ccd', ccd=r_['ccd'], chebi=(v['ch'] or [''])[0], how=f"one representative species of the class: {r_['name']} ({r_['src']})"))
            sp_map[str(s)] = dict(shape=key, representative=r_['name']); n['small: representative species'] += 1; continue
        if v['k'] == 'small' or (not v['u'] and v['ch']):
            for ch in v['ch']:
                c, how = ccd_of(ch)
                if c: key = 'ccd:' + c; shapes.setdefault(key, dict(kind='ccd', ccd=c, chebi=ch, how=how)); break
            if not key:
                ik = next((ikey[ch] for ch in v['ch'] if ikey.get(ch)), None)
                if ik: key = 'pc:' + ik; shapes.setdefault(key, dict(kind='pc', inchikey=ik, chebi=v['ch'][0])); n['small: PubChem 3D'] += 1
                else: key = 'none'; n['small without a single structure'] += 1
            else: n['small: PDB CCD'] += 1
        elif v['u']:
            comps = sorted(v['u'])
            def entry_key(b):
                _, pdb, chains, covered, r, est = b; keep = sorted(chains)
                if len(keep) > MAX_CHAINS or est > MAX_ATOMS:      # too big: one chain of each covered protein
                    one = {}
                    for c in keep: one.setdefault(chains[c], c)
                    keep = sorted(one.values())
                key_ = f'pdb:{pdb}:' + ','.join(keep); shapes.setdefault(key_, dict(kind='pdb', pdb=pdb, chains=keep, uniprot=sorted(covered), res=r)); return key_, covered
            def single(u):
                # one protein: the best experimental entry that covers at least 35% of it, else its AlphaFold model (PREDICTED)
                b1 = best_entry([u], by, res, MIN_COV_SINGLE)
                if b1: return entry_key(b1)[0]
                key_ = 'af:' + u; shapes.setdefault(key_, dict(kind='af', uniprot=[u])); return key_
            miss = []
            if v['k'] == 'set' and len(comps) > 1:
                opts = [(best_entry([u], by, res, MIN_COV_SINGLE), u) for u in comps]; opts = [o for o in opts if o[0]]
                u = max(opts, key=lambda o: o[0][0])[1] if opts else comps[0]
                key = single(u)
            elif len(comps) == 1:
                key = single(comps[0])
            else:
                # a complex: one entry that holds at least two of its proteins, each at least half covered; otherwise its proteins'
                # own structures side by side (a cluster, labelled: no single structure shows the complex)
                b = best_entry(comps, by, res, MIN_COV_COMPLEX, 2)
                if b:
                    key, covered = entry_key(b); miss = [u for u in comps if u not in covered]
                elif len(comps) <= MAX_CLUSTER:
                    members = [single(u) for u in comps]; key = 'cluster:' + '+'.join(members)
                    shapes.setdefault(key, dict(kind='cluster', members=members, uniprot=comps))
                else:
                    b = best_entry(comps, by, res)
                    if b: key, covered = entry_key(b); miss = [u for u in comps if u not in covered]
                    else: key = single(comps[0]); miss = comps[1:]
            if key in OVR:                                             # a checked better choice from the QA batches
                o_ = OVR[key]; new = o_['new']
                if new.startswith('AF-'): u_ = new.split('-')[1]; key = 'af:' + u_; shapes.setdefault(key, dict(kind='af', uniprot=[u_]))
                else:
                    ch_ = sorted(c for c in o_['chains'].split(',') if c); key = f'pdb:{new.lower()}:' + ','.join(ch_)
                    shapes.setdefault(key, dict(kind='pdb', pdb=new.lower(), chains=ch_, uniprot=comps, res=res.get(new.lower(), 9.0), override=o_['reason'][:200]))
                n['override from QA'] += 1
            kind_ = shapes[key]['kind']; n['protein: ' + {'pdb': 'experimental', 'af': 'AlphaFold', 'cluster': 'cluster of components'}[kind_]] += 1
            sp_map[str(s)] = dict(shape=key, set=v['k'] == 'set' and len(comps) > 1, missing=miss)
            continue
        else:
            key = 'none'; n['no shape (' + v['k'] + ')'] += 1
        sp_map[str(s)] = dict(shape=key)
    json.dump(dict(species=sp_map, shapes=shapes), open(os.path.join(MECH, 'shapes-pick.json'), 'w'))
    print(dict(n), len(shapes), 'distinct shapes', flush=True)

# ---------------------------------------------------------------------------------------------------------- fetch
def fetch_one(key, sh):
    try:
        if sh['kind'] == 'pdb':
            fn = os.path.join(RAWPDB, sh['pdb'] + '-a1.cif.gz')
            if os.path.exists(fn) or os.path.exists(fn + '.big'): return key, 'have'
            b = get(f"https://models.rcsb.org/v1/{sh['pdb']}/assembly?name=1&model_nums=1&encoding=cif")
            if len(b) > 40e6: open(fn + '.big', 'w').write(str(len(b))); return key, 'too big'
            open(fn, 'wb').write(gzip.compress(b)); return key, 'ok'
        if sh['kind'] == 'af':
            fn = os.path.join(RAWAF, sh['uniprot'][0] + '.cif.gz')
            if os.path.exists(fn) or os.path.exists(fn + '.none'): return key, 'have'
            try: meta = json.loads(get('https://alphafold.ebi.ac.uk/api/prediction/' + sh['uniprot'][0]))
            except urllib.error.HTTPError: open(fn + '.none', 'w').write('no model'); return key, 'none'
            m = meta[0]; b = get(m['cifUrl'])
            open(fn, 'wb').write(gzip.compress(b)); json.dump({k: m.get(k) for k in ('modelEntityId', 'latestVersion', 'globalMetricValue', 'uniprotDescription', 'gene', 'modelCreatedDate')}, open(fn + '.json', 'w'))
            return key, 'ok'
        if sh['kind'] == 'ccd':
            fn = os.path.join(RAWCCD, sh['ccd'] + '.cif')
            if os.path.exists(fn) or os.path.exists(fn + '.none'): return key, 'have'
            try: b = get(f"https://files.rcsb.org/ligands/view/{sh['ccd']}.cif")
            except urllib.error.HTTPError: open(fn + '.none', 'w').write('none'); return key, 'none'
            open(fn, 'wb').write(b); return key, 'ok'
        if sh['kind'] == 'cluster': return key, 'skip'
        if sh['kind'] == 'pc':
            fn = os.path.join(RAWCCD, 'pc-' + sh['inchikey'] + '.sdf')
            if os.path.exists(fn) or os.path.exists(fn + '.none'): return key, 'have'
            with PCLOCK:                                       # PubChem asks for at most 5 requests per second: one at a time, 0.3 s apart
                time.sleep(0.3)
                try: b = get(f"https://pubchem.ncbi.nlm.nih.gov/rest/pug/compound/inchikey/{sh['inchikey']}/SDF?record_type=3d")
                except urllib.error.HTTPError: open(fn + '.none', 'w').write('no 3D conformer'); return key, 'none'
            open(fn, 'wb').write(b); return key, 'ok'
    except Exception as e: return key, 'error ' + str(e)[:80]
    return key, 'skip'

def fetch():
    for d in (RAWPDB, RAWAF, RAWCCD): os.makedirs(d, exist_ok=True)
    shapes = json.load(open(os.path.join(MECH, 'shapes-pick.json')))['shapes']
    one = {}                                             # one download per file: several shapes can share a PDB entry (two threads must never write one file)
    for k, v in shapes.items(): one.setdefault((v['kind'], v.get('pdb') or v.get('ccd') or v.get('inchikey') or (v.get('uniprot') or [''])[0]), (k, v))
    shapes = dict(one.values())
    n = collections.Counter(); t0 = time.time()
    with cf.ThreadPoolExecutor(6) as ex:
        for i, (key, st) in enumerate(ex.map(lambda kv: fetch_one(*kv), shapes.items())):
            n[st.split()[0]] += 1
            if st.startswith('error'): print(key, st, flush=True)
            if i % 200 == 0: print(i, len(shapes), dict(n), round(time.time() - t0), 's', flush=True)
    print('fetch done', dict(n), flush=True)

# ---------------------------------------------------------------------------------------------------------- mesh
EL = {'C': 0, 'N': 1, 'O': 2, 'S': 3, 'P': 4}
DRAWN = None   # the chains actually found in the assembly (the label names these, not every chain of the entry)
def read_cif_atoms(text, chains=None):
    L = text.splitlines(); i = 0; cols = []
    while i < len(L) and not L[i].startswith('_atom_site.'): i += 1
    while i < len(L) and L[i].startswith('_atom_site.'): cols.append(L[i].split('.', 1)[1].strip()); i += 1
    c = {k: j for j, k in enumerate(cols)}; P, E = [], []
    ca = c.get('auth_asym_id', c.get('label_asym_id'))
    while i < len(L) and L[i].startswith(('ATOM', 'HETATM')):
        r = L[i].split(); i += 1
        if r[0] != 'ATOM': continue
        el = r[c['type_symbol']].upper()
        if el in ('H', 'D'): continue
        if chains is not None and r[ca].split('_')[0] not in chains: continue
        if DRAWN is not None: DRAWN.add(r[ca].split('_')[0])
        alt = r[c['label_alt_id']] if 'label_alt_id' in c else '.'
        if alt not in ('.', '?', 'A'): continue
        P.append((float(r[c['Cartn_x']]), float(r[c['Cartn_y']]), float(r[c['Cartn_z']]))); E.append(EL.get(el, 5))
    return np.array(P, np.float32), np.array(E, np.uint8)

def surface(P, target=1500):
    from scipy.ndimage import gaussian_filter
    from skimage.measure import marching_cubes
    def run(h):
        sig = max(2.4, 0.9 * h); lo = P.min(0) - 3 * sig; dims = np.ceil((P.max(0) + 3 * sig - lo) / h).astype(int) + 1
        G = np.zeros(dims, np.float32); idx = np.round((P - lo) / h).astype(int); np.add.at(G, tuple(idx.T), 1.0)
        G = gaussian_filter(G, sig / h); lvl = G.max() * (0.08 if len(P) < 30000 else 0.06)
        v, f, nrm, _ = marching_cubes(G, level=lvl, spacing=(h, h, h)); return v + lo, f[:, ::-1].copy(), nrm   # faces counter-clockwise from outside; skimage normals point down the density gradient = outward
    h = 2.0 if len(P) < 8000 else 3.0 if len(P) < 30000 else 4.0
    v, f, nrm = run(h)
    if len(f) > target * 1.3:
        h = h * math.sqrt(len(f) / target); v, f, nrm = run(h)
    return v, f, nrm, h

def mesh_one(item):
    key, sh = item; out = os.path.join(SHAPES, re.sub(r'[^A-Za-z0-9]+', '_', key) + '.npz')
    if os.path.exists(out): return key, 'have'
    try:
        meta = {}
        if sh['kind'] == 'pdb':
            fn = os.path.join(RAWPDB, sh['pdb'] + '-a1.cif.gz')
            if not os.path.exists(fn): return key, 'missing'
            global DRAWN; DRAWN = set()
            P, E = read_cif_atoms(gzip.decompress(open(fn, 'rb').read()).decode(errors='replace'), set(sh['chains']))
            meta = dict(chains_drawn=sorted(DRAWN)); DRAWN = None
        elif sh['kind'] == 'af':
            fn = os.path.join(RAWAF, sh['uniprot'][0] + '.cif.gz')
            if not os.path.exists(fn): return key, 'missing'
            P, E = read_cif_atoms(gzip.decompress(open(fn, 'rb').read()).decode(errors='replace'))
            meta = json.load(open(fn + '.json'))
        else: return key, 'not a protein'
        if len(P) < 30: return key, 'too few atoms'
        if len(P) > 2 * MAX_ATOMS: return key, "too many atoms"
        P = P - P.mean(0)
        v, f, nrm, h = surface(P)
        np.savez_compressed(out, v=(v / 10).astype(np.float32), f=f.astype(np.int32), n=nrm.astype(np.float32), atoms=(P / 10).astype(np.float32), el=E,
                            meta=json.dumps(dict(atoms=int(len(P)), grid_A=round(float(h), 2), extent_nm=round(float(np.ptp(P, 0).max()) / 10, 2), **meta)))
        return key, 'ok'
    except Exception as e: return key, 'error ' + repr(e)[:100]

def mesh():
    os.makedirs(SHAPES, exist_ok=True)
    shapes = json.load(open(os.path.join(MECH, 'shapes-pick.json')))['shapes']
    items = [(k, v) for k, v in shapes.items() if v['kind'] in ('pdb', 'af')]
    n = collections.Counter(); t0 = time.time()
    import multiprocessing as mp
    with mp.Pool(3) as pool:
        for i, (key, st) in enumerate(pool.imap_unordered(mesh_one, items, chunksize=2)):
            n[st.split()[0]] += 1
            if st.startswith('error'): print(key, st, flush=True)
            if i % 200 == 0: print(i, len(items), dict(n), round(time.time() - t0), 's', flush=True)
    print('mesh done', dict(n), flush=True)

if __name__ == '__main__':
    cmd = sys.argv[1]
    if cmd == 'pick': [pick(s) for s in sys.argv[2:]]
    elif cmd == 'fetch': fetch()
    elif cmd == 'mesh': mesh()
