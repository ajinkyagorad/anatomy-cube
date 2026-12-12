"""Membrane proteins of the urea-cycle film, oriented with the membrane normal along +y (hydrophobic-belt search from tools/pdb_membrane.py):
ORNT1 / SLC25A15 = AlphaFold model AF-Q9Y619-F1 (CC BY 4.0; no experimental structure) - residues with pLDDT >= 50; +y = matrix (termini of SLC25 carriers face the intermembrane space).
VDAC1 = PDB 6G6U (CC0), assembly 1, first chain; which barrel end faces the cytosol is not settled, so its +y is arbitrary.
Writes surface GLB (nm) + atoms JSON (nm) + membrane-urea.json."""
import json, sys, os, gzip, urllib.request, numpy as np
RAW, SURF, ATOMS = sys.argv[1:4]
src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'pdb_membrane.py')).read().split('AXIS = {')[0]; g = {}; argv = sys.argv; sys.argv = [argv[0], '.', '.']; exec(src, g); sys.argv = argv
def read(text):
    L = text.splitlines(); i = next(k for k, l in enumerate(L) if l.startswith('_atom_site.')); cols = []
    while L[i].startswith('_atom_site.'): cols.append(L[i].split('.', 1)[1].strip()); i += 1
    c = {k: j for j, k in enumerate(cols)}; A = []
    while i < len(L) and L[i].startswith(('ATOM', 'HETATM')):
        r = L[i].split(); i += 1
        if r[0] != 'ATOM' or r[c['type_symbol']] in ('H', 'D'): continue
        A.append((float(r[c['Cartn_x']]), float(r[c['Cartn_y']]), float(r[c['Cartn_z']]), r[c['type_symbol']], r[c['label_comp_id']], r[c['label_atom_id']], int(r[c['label_seq_id']]), float(r[c['B_iso_or_equiv']]), r[c['label_asym_id']]))
    return A
EL = {'C': 0, 'N': 1, 'O': 2, 'S': 3, 'P': 4}; meta = {}
def run(key, A, flip_by_termini, note, barrel=False):
    P = np.array([a[:3] for a in A]); res = np.array([a[4] for a in A]); nm = np.array([a[5] for a in A]); seq = np.array([a[6] for a in A])
    d, mid, score = g['normal'](P, res, nm)
    if barrel:   # beta-barrel: the axis is the direction of smallest coordinate variance of the C-alpha atoms; centre = middle of the barrel
        X = P[nm == 'CA']; w, E = np.linalg.eigh(np.cov((X - X.mean(0)).T)); d = E[:, 0]; t = P @ d; mid = (t.min() + t.max()) / 2; score = -1
    if flip_by_termini:
        term = P[(seq <= seq.min() + 12) | (seq >= seq.max() - 12)].mean(0)
        if (term - mid * d) @ d > 0: d = -d; mid = -mid
    R = g['rot_to_y'](d); Q = P @ R.T; Q[:, 1] -= mid; xz = Q[:, [0, 2]].mean(0); Q[:, 0] -= xz[0]; Q[:, 2] -= xz[1]
    m = g['surface'](Q); m.apply_scale(0.1); m.export(os.path.join(SURF, key + '-full.glb'))
    json.dump(dict(unit='nm', n=len(Q), pos=np.round(Q / 10, 2).ravel().tolist(), el=[EL.get(a[3], 5) for a in A]), open(os.path.join(ATOMS, key + '.json'), 'w'), separators=(',', ':'))
    ext = np.ptp(Q, 0) / 10
    meta[key] = dict(atoms=len(Q), membrane_score=round(float(score), 1), plus_y_extent_nm=round(float(Q[:, 1].max()) / 10, 1), minus_y_extent_nm=round(float(-Q[:, 1].min()) / 10, 1), extent_nm=round(float(ext.max()), 1), width_nm=round(float(max(ext[0], ext[2])), 1), tris_full=len(m.faces), note=note)
    print(key, meta[key], flush=True)
A = read(open(os.path.join(RAW, 'AF-Q9Y619-F1.cif')).read()); n0 = len(A); A = [a for a in A if a[7] >= 50]
run('ornt1', A, True, f'AlphaFold AF-Q9Y619-F1, {len(A)} of {n0} heavy atoms kept (pLDDT >= 50), mean pLDDT {np.mean([a[7] for a in A]):.0f}; +y = matrix side')
fn = os.path.join(RAW, 'pdb', '6G6U.cif.gz')
if not os.path.exists(fn): open(fn, 'wb').write(urllib.request.urlopen(urllib.request.Request('https://files.rcsb.org/download/6G6U-assembly1.cif.gz', headers={'User-Agent': 'Mozilla/5.0'}), timeout=120).read())
A = read(gzip.decompress(open(fn, 'rb').read()).decode()); ch = A[0][8]; A = [a for a in A if a[8] == ch]
run('vdac', A, False, 'PDB 6G6U assembly 1, one chain; barrel axis (PCA of C-alpha atoms) = membrane normal; cytosolic end not settled, direction arbitrary', barrel=True)
json.dump(meta, open(os.path.join(SURF, 'membrane-urea.json'), 'w'), indent=1)
