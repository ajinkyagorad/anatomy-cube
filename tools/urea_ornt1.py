"""ORNT1 (SLC25A15) AlphaFold model (CC BY 4.0): orient in the inner membrane (hydrophobic belt; termini face the intermembrane space,
as for SLC25 carriers), write surface GLB (nm) + atoms JSON (nm)."""
import json, sys, os, numpy as np, trimesh
from scipy.ndimage import gaussian_filter
from skimage.measure import marching_cubes
cif, glb, atoms_out = sys.argv[1:4]
src = open('tools/pdb_membrane.py').read().split('AXIS = {')[0]; g = {}; sys.argv = [sys.argv[0], '.', '.']; exec(src, g)
L = open(cif).read().splitlines(); i = next(k for k, l in enumerate(L) if l.startswith('_atom_site.')); cols = []
while L[i].startswith('_atom_site.'): cols.append(L[i].split('.', 1)[1].strip()); i += 1
c = {k: j for j, k in enumerate(cols)}; A = []
while i < len(L) and L[i].startswith(('ATOM', 'HETATM')):
    r = L[i].split(); i += 1
    if r[c['type_symbol']] == 'H': continue
    A.append((float(r[c['Cartn_x']]), float(r[c['Cartn_y']]), float(r[c['Cartn_z']]), r[c['type_symbol']], r[c['label_comp_id']], r[c['label_atom_id']], int(r[c['label_seq_id']]), float(r[c['B_iso_or_equiv']])))
P = np.array([a[:3] for a in A]); res = np.array([a[4] for a in A]); nm = np.array([a[5] for a in A]); seq = np.array([a[6] for a in A]); pl = np.array([a[7] for a in A])
conf = pl >= 50   # keep confident residues for orientation and surface
d, mid, score = g['normal'](P[conf], res[conf], nm[conf])
term = P[(seq <= 15) | (seq >= seq.max() - 15)].mean(0); up = (term - mid * d) @ d
if up > 0: d = -d; mid = -mid          # +y = matrix; termini (IMS) end up at -y
R = g['rot_to_y'](d); Q = P @ R.T; Q[:, 1] -= mid; xz = Q[conf][:, [0, 2]].mean(0); Q[:, 0] -= xz[0]; Q[:, 2] -= xz[1]
m = g['surface'](Q[conf]); m.apply_scale(0.1); m.export(glb)
EL = {'C': 0, 'N': 1, 'O': 2, 'S': 3, 'P': 4}
json.dump(dict(unit='nm', n=int(conf.sum()), pos=np.round(Q[conf] / 10, 2).ravel().tolist(), el=[EL.get(a[3], 5) for a, k in zip(A, conf) if k]), open(atoms_out, 'w'), separators=(',', ':'))
print('ornt1 atoms', int(conf.sum()), 'of', len(P), 'membrane score', round(float(score), 1), 'matrix extent nm', round(float(Q[conf][:, 1].max()) / 10, 1), 'ims extent nm', round(float(-Q[conf][:, 1].min()) / 10, 1), 'tris', len(m.faces), 'mean pLDDT', round(float(pl.mean()), 1))
