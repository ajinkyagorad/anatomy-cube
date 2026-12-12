"""Compartment templates for the mechanism scenes: data/templates/<id>/<id>.glb + meta.json -> the app
(StreamingAssets/.../cellular/mech/templates/<id>.bin + templates.json). Validates first; --check writes nothing.

  tools/venv/bin/python -I tools/tpl_pack.py [--check]

Template ids: a membrane's GO name as a slug ('plasma-membrane', 'mitochondrial-inner-membrane', 'endoplasmic-reticulum-membrane',
'golgi-membrane', 'nuclear-envelope', 'lysosomal-membrane', ...) or a lumen template id ('cytosol', 'mito_matrix', 'nucleoplasm', ...).
Frame (the scene box's): nanometres, centred on the box; a membrane lies in the plane y = 0 with side A (Reactome's first side:
extracellular / intermembrane space / cytosol for organelles) at y > 0; it must cover at least 240 x 240 nm in x and z (the box is
60-160 nm and is turned by the viewer). meta.json:
  {"id", "label": "what is OBSERVED / RECONSTRUCTED / SIMULATED", "src": "references and data with licences",
   "units": "nm", "parts": {"<node name>": {"colour": [r, g, b] or [r, g, b, a<1 for translucent]}}, "checks": [{what, model, ref, tol, unit, src}]}
"""
import os, sys, json, glob, re, struct
import numpy as np, trimesh

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, 'mech/unity/Assets/StreamingAssets/anatomy-cube/cellular/mech/templates')
ASCII = re.compile(r'^[\x20-\x7e\n]*$')

def blob(v, f, n):
    s = float(np.abs(v).max()) / 32000 or 1e-9; nl = np.linalg.norm(n, axis=1, keepdims=True) + 1e-9
    return struct.pack('<BHHf', 1, len(v), len(f), s) + np.round(v / s).astype('<i2').tobytes() + np.clip(np.round(n / nl * 127), -127, 127).astype('i1').tobytes() + f.astype('<u2').tobytes()

def load(d):
    meta = json.load(open(os.path.join(d, 'meta.json'))); err = []
    for k in ('id', 'label', 'src', 'units', 'parts', 'checks'):
        if k not in meta: err.append('meta missing ' + k)
    if err: return meta, None, err
    glb = os.path.join(d, meta['id'] + '.glb')
    if not os.path.exists(glb): return meta, None, ['no ' + meta['id'] + '.glb']
    u = {'nm': 1.0, 'um': 1e3, 'm': 1e9}.get(meta['units']); sc = trimesh.load(glb, force='scene'); parts = []
    if u is None: err.append('units must be nm, um or m')
    for name in sc.graph.nodes_geometry:
        T, g = sc.graph[name]; m = sc.geometry[g].copy(); m.apply_transform(T)
        if len(m.vertices) >= 65535: err.append(f'part {name}: {len(m.vertices)} vertices (split it below 65,535)'); continue
        parts.append((name, m))
    tris = sum(len(m.faces) for _, m in parts)
    if tris > 40000: err.append(f'{tris} triangles (at most 40,000)')
    if not parts: err.append('no geometry'); return meta, parts, err
    V = np.vstack([m.vertices for _, m in parts]) * (u or 1)
    if 'membrane' in meta['id'] or meta['id'] == 'nuclear-envelope':
        if np.ptp(V[:, 0]) < 240 or np.ptp(V[:, 2]) < 240: err.append('a membrane template must cover 240 x 240 nm in x and z')
    for c in meta['checks']:
        if abs(c['model'] - c['ref']) > c['tol'] * abs(c['ref']) + 1e-9: err.append('check fails: ' + c['what'])
    for k in ('label', 'src'):
        if not ASCII.match(meta[k]): err.append('non-ASCII ' + k)
    for name, _ in parts:
        if name not in meta['parts']: err.append('part without colour in meta: ' + name)
    return meta, parts, err

if __name__ == '__main__':
    check = '--check' in sys.argv; good = []; nfail = 0
    for d in sorted(glob.glob(os.path.join(ROOT, 'data/templates/*/'))):
        try: meta, parts, err = load(d)
        except Exception as e: meta, parts, err = {'id': d}, None, ['unreadable: ' + str(e)[:100]]
        print(('OK   ' if not err else 'FAIL ') + os.path.relpath(d, ROOT) + ('' if not err else ' | ' + '; '.join(err[:5])))
        if not err: good.append((meta, parts))
        else: nfail += 1
    if check: sys.exit(1 if nfail else 0)
    os.makedirs(OUT, exist_ok=True); info = {}
    for meta, parts in good:
        u = {'nm': 1.0, 'um': 1e3, 'm': 1e9}[meta['units']]; items = {}
        for name, m in parts:
            v = np.asarray(m.vertices, float) * u; f = np.asarray(m.faces, np.int64); n = np.asarray(m.vertex_normals, float).copy()
            v = v.copy(); v[:, 2] *= -1; n[:, 2] *= -1; f = f[:, ::-1]                       # glTF right-handed -> Unity, same object
            items[name] = blob(v, f, n)
        head = b'MSH1' + struct.pack('<i', len(items)); hdr = len(head) + sum(1 + len(k.encode()) + 8 for k in items); toc = b''; off = 0; blobs = []
        for k, b in items.items(): toc += struct.pack('<B', len(k.encode())) + k.encode() + struct.pack('<II', hdr + off, len(b)); off += len(b); blobs.append(b)
        open(os.path.join(OUT, meta['id'] + '.bin'), 'wb').write(head + toc + b''.join(blobs))
        info[meta['id']] = dict(label=meta['label'], src=meta['src'], parts=meta['parts'], tris=int(sum(len(m.faces) for _, m in parts)), zones=meta.get('zones'))
    json.dump(dict(v=1, templates=info), open(os.path.join(OUT, 'templates.json'), 'w'), separators=(',', ':'))
    print(len(info), 'templates packed')
