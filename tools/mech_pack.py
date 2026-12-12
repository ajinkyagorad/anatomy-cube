"""Pack the mechanism shapes for the Quest app: protein surfaces, small-molecule ball-and-stick, atoms for the selected view.

  tools/venv/bin/python -I tools/mech_pack.py meta      RCSB entry metadata (title, method, year, first author) for the chosen PDB entries, resumable
  tools/venv/bin/python -I tools/mech_pack.py pack [--out DIR] <selection> ...   write shapes/sNN.bin, atoms/aNN.bin and shapes.json for the
        shapes the selected pathways use (default DIR mech/unity/.../cellular/mech, what ships in the APK; other categories go to data/mech/extra)

Coordinates are converted once from the right-handed PDB frame to Unity's left-handed frame by negating z (the same physical
object, not a mirror image: chirality is kept) and the triangle winding is reversed to match. Units: nanometres.

Container (little endian), one per bucket:  "MSH1" | int32 n | n x (u8 keyLen, key, u32 offset, u32 length) | blobs
  surface blob  : u8 1 | u16 nv | u16 ntri | f32 scale | nv x i16[3] pos (x scale = nm) | nv x i8[3] normal | ntri x u16[3]
  molecule blob : u8 2 | u16 na | u16 nb | na x (f32[3] nm, u8 element) | nb x (u16 a, u16 b, u8 order)
  atoms blob    : u8 5 | u32 n | f32 scale | raw DEFLATE of ( x, y, z: each n x i16 deltas from the previous atom, low bytes then high bytes; n x u8 element )
                  (scale 0.002 nm = 0.02 A unless the protein is larger than +-64 nm; about half the raw size)         elements: 0 C 1 N 2 O 3 S 4 P 5 other 6 H 7 Fe 8 Na 9 K 10 Ca 11 Mg 12 Cl 13 Zn 14 Cu 15 Mn 16 Co 17 Se 18 I 19 F 20 Br 21 Mo 22 Ni
"""
import os, sys, json, re, glob, zlib, struct, gzip, time, collections, urllib.request
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MECH = os.path.join(ROOT, 'data/mech'); SHAPES = os.path.join(MECH, 'shapes'); RAWCCD = os.path.join(ROOT, 'data/raw/mech-ccd')
OUT = os.path.join(ROOT, 'mech/unity/Assets/StreamingAssets/anatomy-cube/cellular/mech')
NB = 32
EL = {'C': 0, 'N': 1, 'O': 2, 'S': 3, 'P': 4, 'H': 6, 'D': 6, 'FE': 7, 'NA': 8, 'K': 9, 'CA': 10, 'MG': 11, 'CL': 12, 'ZN': 13, 'CU': 14, 'MN': 15, 'CO': 16, 'SE': 17, 'I': 18, 'F': 19, 'BR': 20, 'MO': 21, 'NI': 22}
UA = {'User-Agent': 'Mozilla/5.0 (research data client)', 'Content-Type': 'application/json'}

def fname(key): return re.sub(r'[^A-Za-z0-9]+', '_', key)
def bucket(key): return zlib.crc32(key.encode()) % NB

def meta():
    pick = json.load(open(os.path.join(MECH, 'shapes-pick.json')))['shapes']
    fn = os.path.join(MECH, 'pdb-meta.json'); have = json.load(open(fn)) if os.path.exists(fn) else {}
    ids = sorted({v['pdb'] for v in pick.values() if v['kind'] == 'pdb'} - set(have))
    q = 'query($ids:[String!]!){entries(entry_ids:$ids){rcsb_id struct{title} exptl{method} rcsb_accession_info{initial_release_date} rcsb_primary_citation{rcsb_authors year rcsb_journal_abbrev pdbx_database_id_DOI}}}'
    for i in range(0, len(ids), 150):
        part = [x.upper() for x in ids[i:i + 150]]
        b = urllib.request.urlopen(urllib.request.Request('https://data.rcsb.org/graphql', data=json.dumps(dict(query=q, variables=dict(ids=part))).encode(), headers=UA), timeout=120).read()
        for e in json.loads(b)['data']['entries'] or []:
            c = e.get('rcsb_primary_citation') or {}
            have[e['rcsb_id'].lower()] = dict(title=(e.get('struct') or {}).get('title'), method=((e.get('exptl') or [{}])[0]).get('method'),
                                              year=c.get('year') or (e.get('rcsb_accession_info') or {}).get('initial_release_date', '')[:4],
                                              author=(c.get('rcsb_authors') or ['?'])[0], journal=c.get('rcsb_journal_abbrev'), doi=c.get('pdbx_database_id_DOI'))
        print(i + len(part), len(ids), flush=True); time.sleep(0.5)
    json.dump(have, open(fn, 'w'))

def read_ccd(fn):
    L = open(fn, errors='replace').read().splitlines(); atoms, bonds = [], []
    def loop(prefix):
        i = 0
        while i < len(L) and not L[i].startswith(prefix): i += 1
        cols, single = [], []
        while i < len(L) and L[i].startswith(prefix):
            kv = L[i].split('.', 1)[1].strip().split(None, 1); cols.append(kv[0])
            if len(kv) > 1: single.append(kv[1].strip())
            i += 1
        if single and len(single) == len(cols): return {k: j for j, k in enumerate(cols)}, [single]   # one atom: key-value form, not a loop
        rows = []
        while i < len(L) and L[i] and not L[i].startswith(('#', '_', 'loop_')):
            rows.append(re.findall(r'"[^"]*"|\'[^\']*\'|\S+', L[i])); i += 1
        return {k: j for j, k in enumerate(cols)}, rows
    c, rows = loop('_chem_comp_atom.')
    names = {}
    for r in rows:
        try:
            x, y, z = (float(r[c[f'pdbx_model_Cartn_{a}_ideal']]) for a in 'xyz')
        except (ValueError, KeyError, IndexError):
            try: x, y, z = (float(r[c[f'model_Cartn_{a}']]) for a in 'xyz')
            except Exception: continue
        names[r[c['atom_id']].strip('"\'')] = len(atoms); atoms.append((x, y, z, EL.get(r[c['type_symbol']].upper(), 5)))
    c, rows = loop('_chem_comp_bond.')
    order = {'SING': 1, 'DOUB': 2, 'TRIP': 3, 'AROM': 4}
    for r in rows:
        a, b = r[c['atom_id_1']].strip('"\''), r[c['atom_id_2']].strip('"\'')
        if a in names and b in names: bonds.append((names[a], names[b], order.get(r[c['value_order']].upper(), 1)))
    return atoms, bonds

def read_sdf(fn):
    L = open(fn, errors='replace').read().splitlines()
    na, nb = int(L[3][:3]), int(L[3][3:6]); atoms, bonds = [], []
    for l in L[4:4 + na]: atoms.append((float(l[0:10]), float(l[10:20]), float(l[20:30]), EL.get(l[31:34].strip().upper(), 5)))
    for l in L[4 + na:4 + na + nb]: bonds.append((int(l[0:3]) - 1, int(l[3:6]) - 1, min(4, int(l[6:9]))))
    return atoms, bonds

def needed(sels):
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    from mech_struct import load_store, selection
    P, R, S = load_store(); sp = json.load(open(os.path.join(MECH, 'shapes-pick.json')))['species']; keys = set()
    for sel in sels:
        for pid in selection(P, sel):
            for r in P[pid]['r']:
                x = R[str(r)]
                for s_ in x['i'] + x['o'] + [m[0] for m in x['m']]:
                    k = sp.get(str(s_), {}).get('shape')
                    if k and k != 'none': keys.add(k)
    return keys

def atoms_blob(A, E):
    s = max(0.002, float(np.abs(A).max()) / 32000); q = np.round(A / s).astype(np.int32)
    d = np.diff(q, axis=0, prepend=np.zeros((1, 3), np.int32)).astype('<i2'); pl = b''
    for a in range(3):
        u = np.ascontiguousarray(d[:, a]).view(np.uint8).reshape(-1, 2); pl += u[:, 0].tobytes() + u[:, 1].tobytes()
    pl += E.astype('u1').tobytes(); c = zlib.compressobj(9, zlib.DEFLATED, -15)
    return struct.pack('<BIf', 5, len(A), s) + c.compress(pl) + c.flush()

def pack(out, sels):
    pick = json.load(open(os.path.join(MECH, 'shapes-pick.json')))['shapes']
    keep = needed(sels); pick_all = pick; pick = {k: v for k, v in pick.items() if k in keep}
    pm = json.load(open(os.path.join(MECH, 'pdb-meta.json'))) if os.path.exists(os.path.join(MECH, 'pdb-meta.json')) else {}
    sb = [dict() for _ in range(NB)]; ab = [dict() for _ in range(NB)]; info = {}; n = collections.Counter()
    for key, sh in sorted(pick.items()):
        if sh['kind'] in ('pdb', 'af'):
            fn = os.path.join(SHAPES, fname(key) + '.npz')
            if not os.path.exists(fn): n['protein missing'] += 1; continue
            z = np.load(fn); v, f, nr, A, E = z['v'].copy(), z['f'].copy(), z['n'].copy(), z['atoms'].copy(), z['el']; m = json.loads(str(z['meta']))
            if len(v) >= 65535: n['protein too many vertices'] += 1; continue
            if np.einsum('ij,ij->i', nr, v - v.mean(0)).mean() < 0: nr = -nr               # meshes made before the fix stored inward normals
            v[:, 2] *= -1; nr[:, 2] *= -1; A[:, 2] *= -1; f = f[:, ::-1]                    # right-handed PDB frame -> Unity, same object
            s = float(np.abs(v).max()) / 32000 or 1e-6; nl = np.linalg.norm(nr, axis=1, keepdims=True) + 1e-9
            blob = struct.pack('<BHHf', 1, len(v), len(f), s) + np.round(v / s).astype('<i2').tobytes() + np.clip(np.round(nr / nl * 127), -127, 127).astype('i1').tobytes() + f.astype('<u2').tobytes()
            sb[bucket(key)][key] = blob
            sa = float(np.abs(A).max()) / 32000 or 1e-6
            ab[bucket(key)][key] = atoms_blob(A, E)
            if sh['kind'] == 'pdb':
                e = pm.get(sh['pdb'], {}); r = sh.get('res')
                how = f"{(e.get('method') or 'experimental').lower()}" + (f", {r:.2g} A" if r and r > 0 else '')
                src = f"PDB {sh['pdb'].upper()} ({how}; {e.get('author', '?')} et al. {e.get('year') or ''}), biological assembly 1, chains {','.join(m.get('chains_drawn') or sh['chains'])}; CC0"
                lab = 'OBSERVED atoms, RECONSTRUCTED surface'
            else:
                src = f"AlphaFold DB {m.get('modelEntityId') or 'AF-' + sh['uniprot'][0] + '-F1'} v{m.get('latestVersion', '?')} (mean pLDDT {m.get('globalMetricValue', '?')}); CC BY 4.0"
                lab = 'PREDICTED structure (AlphaFold), RECONSTRUCTED surface'
            info[key] = dict(k='prot', b=bucket(key), lab=lab, src=src, ext=m.get('extent_nm'), tris=int(len(f)), atoms=int(len(A)), title=(pm.get(sh.get('pdb'), {}).get('title') or '')[:160])
            n['protein'] += 1
        elif sh['kind'] == 'cluster':
            # a complex with no structure that holds it: its proteins' own structures side by side, in one row, 1.5 nm apart
            mem = []
            for mk in sh['members']:
                fn = os.path.join(SHAPES, fname(mk) + '.npz')
                if os.path.exists(fn): z = np.load(fn); mem.append((mk, z['v'].copy(), z['f'].copy(), z['n'].copy(), z['atoms'].copy(), z['el'].copy()))
            if len(mem) < 2: n['cluster missing members'] += 1; continue
            V, F, N, A, E = [], [], [], [], []; x = 0.0; base = 0
            for mk, v, f, nr, at, el in mem:
                r_ = float(np.abs(v[:, 0]).max()); dx = x + r_; x += 2 * r_ + 1.5
                V.append(v + [dx, 0, 0]); F.append(f + base); N.append(nr); A.append(at + [dx, 0, 0]); E.append(el); base += len(v)
            N = [(-x if np.einsum('ij,ij->i', x, vv - vv.mean(0)).mean() < 0 else x) for x, vv in zip(N, V)]
            v = np.vstack(V); f = np.vstack(F); nr = np.vstack(N); A = np.vstack(A); E = np.concatenate(E); c = v.mean(0); v -= c; A -= c
            if len(v) >= 65535: n['cluster too big'] += 1; continue
            v[:, 2] *= -1; nr[:, 2] *= -1; A[:, 2] *= -1; f = f[:, ::-1]
            s_ = float(np.abs(v).max()) / 32000 or 1e-6; nl = np.linalg.norm(nr, axis=1, keepdims=True) + 1e-9
            sb[bucket(key)][key] = struct.pack('<BHHf', 1, len(v), len(f), s_) + np.round(v / s_).astype('<i2').tobytes() + np.clip(np.round(nr / nl * 127), -127, 127).astype('i1').tobytes() + f.astype('<u2').tobytes()
            ab[bucket(key)][key] = atoms_blob(A, E)
            parts = []
            for mk, *_ in mem:
                ms = pick_all.get(mk, {}); parts.append(('PDB ' + ms['pdb'].upper() if ms.get('kind') == 'pdb' else 'AlphaFold ' + (ms.get('uniprot') or ['?'])[0] + ' (PREDICTED)'))
            info[key] = dict(k='prot', b=bucket(key), lab='RECONSTRUCTED arrangement: the proteins of this complex as their own structures, side by side - no single structure shows the complex',
                             src='; '.join(parts) + '; CC0 / CC BY 4.0', ext=round(float(np.ptp(v, 0).max()), 2), tris=int(len(f)), atoms=int(len(A)), title='')
            n['cluster'] += 1
        elif sh['kind'] in ('ccd', 'pc'):
            fn = os.path.join(RAWCCD, sh['ccd'] + '.cif') if sh['kind'] == 'ccd' else os.path.join(RAWCCD, 'pc-' + sh['inchikey'] + '.sdf')
            if not os.path.exists(fn): n['molecule missing'] += 1; continue
            try: atoms, bonds = read_ccd(fn) if sh['kind'] == 'ccd' else read_sdf(fn)
            except Exception: n['molecule unreadable'] += 1; continue
            if not atoms or len(atoms) > 4000: n['molecule empty or too big'] += 1; continue
            P = np.array([a[:3] for a in atoms], float) / 10; P -= P.mean(0); P[:, 2] *= -1     # A -> nm, centred, Unity frame
            blob = struct.pack('<BHH', 2, len(atoms), len(bonds)) + b''.join(struct.pack('<fffB', *P[i], atoms[i][3]) for i in range(len(atoms))) + b''.join(struct.pack('<HHB', *b) for b in bonds)
            sb[bucket(key)][key] = blob
            src = (f"PDB Chemical Component {sh['ccd']} ideal coordinates; CC0" if sh['kind'] == 'ccd' else f"PubChem 3D conformer (InChIKey {sh['inchikey']}); public domain") + (f" ({sh['how']})" if sh.get('how') and sh['how'] != 'direct' else '')
            lab = 'RECONSTRUCTED 3D model (computed ideal geometry)' + ('; ONE REPRESENTATIVE SPECIES of a class' if 'representative' in (sh.get('how') or '') else '')
            info[key] = dict(k='mol', b=bucket(key), lab=lab, src=src, atoms=len(atoms), ext=round(float(np.ptp(P, 0).max()), 2))
            n['molecule'] += 1
    for d, name, bk in ((os.path.join(out, 'shapes'), 's', sb), (os.path.join(out, 'atoms'), 'a', ab)):
        os.makedirs(d, exist_ok=True); tot = 0
        for i, items in enumerate(bk):
            head = b'MSH1' + struct.pack('<i', len(items)); toc = b''; off = 0; blobs = []
            hdr_len = len(head) + sum(1 + len(k.encode()) + 8 for k in items)
            for k, blob in items.items(): toc += struct.pack('<B', len(k.encode())) + k.encode() + struct.pack('<II', hdr_len + off, len(blob)); off += len(blob); blobs.append(blob)
            data = head + toc + b''.join(blobs); open(os.path.join(d, f'{name}{i:02d}.bin'), 'wb').write(data); tot += len(data)
        print(name, 'buckets', round(tot / 1e6, 1), 'MB', flush=True)
    json.dump(dict(v=1, buckets=NB, frame='Unity left-handed, nm (PDB z negated: same object, not mirrored)', shapes=info), open(os.path.join(out, 'shapes.json'), 'w'), separators=(',', ':'))
    print(dict(n), 'shapes.json', round(os.path.getsize(os.path.join(out, 'shapes.json')) / 1e3), 'KB')

if __name__ == '__main__':
    a = sys.argv[1:]; out = OUT
    if '--out' in a: i = a.index('--out'); out = os.path.join(ROOT, a[i + 1]); a = a[:i] + a[i + 2:]
    if a[0] == 'meta': meta()
    elif a[0] == 'pack': pack(out, a[1:])
