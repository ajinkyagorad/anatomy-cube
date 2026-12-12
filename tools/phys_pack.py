"""Merge the physiology batches into the app: every data/phys/<batch>/<id>.json (schema v1, see PHYSIOLOGY.md) is validated,
its checks must all pass, and it is copied to StreamingAssets/.../cellular/mech/phys/; the HuBMAP organs they use are simplified
and packed into phys/organs.bin; the 'Body physiology' group of the mechanism index is rewritten (sub-groups by 'group').

  tools/venv/bin/python -I tools/phys_pack.py            (all batches)
A failing file is left out and reported; the others still ship.
"""
import os, sys, json, glob, re, struct, subprocess
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, 'mech/unity/Assets/StreamingAssets/anatomy-cube/cellular/mech/phys')
HUB = os.path.join(ROOT, 'data/raw/hubmap/ref-organ'); LIGHT = os.path.join(ROOT, 'data/raw/phys')
REQ = ['v', 'id', 'name', 'group', 'organ', 'where', 'time_unit', 'speed', 'src', 'label', 'cols', 'rows', 'traces', 'checks']
ASCII = re.compile(r'^[\x20-\x7e\n]*$')

def validate(d, fn):
    err = []
    for k in REQ:
        if k not in d: err.append('missing ' + k)
    if err: return err
    if d['v'] != 1: err.append('schema v must be 1')
    if not re.match(r'^[a-z0-9-]+$', d['id']): err.append('id must be lower-case letters, digits, dashes')
    cols = d['cols']; n = len(cols)
    if not d['rows'] or any(len(r) != n for r in d['rows']): err.append('every row needs %d values' % n)
    if len(d['rows']) > 4000: err.append('at most 4,000 rows')
    t = [r[0] for r in d['rows']]
    if any(b < a for a, b in zip(t, t[1:])): err.append('time (first column) must not decrease')
    for tr in d['traces']:
        for c in tr['cols']:
            if c not in cols: err.append('trace column not in cols: ' + c)
        if len(tr.get('colours', [])) != len(tr['cols']): err.append('one colour per trace column: ' + tr['name'])
        if not tr['hi'] > tr['lo']: err.append('trace hi must exceed lo: ' + tr['name'])
    if not 1 <= len(d['traces']) <= 4: err.append('1 to 4 traces')
    for a in d.get('animate', []):
        if a.get('col') not in cols: err.append('animate column not in cols: %s' % a.get('col'))
        if a.get('kind') not in ('volume', 'light', 'stretch', 'scale', 'move', 'visible', 'colour', 'rotate'): err.append('animate kind must be volume, light, stretch, scale, move, visible, colour or rotate')
        if a.get('kind') == 'colour' and not (re.match(r'^#[0-9a-fA-F]{6}$', a.get('from', '')) and re.match(r'^#[0-9a-fA-F]{6}$', a.get('to', '')) and a.get('hi', 0) != a.get('lo', 0)): err.append('colour needs from/to "#rrggbb" and lo != hi')
        if a.get('kind') == 'rotate' and (not isinstance(a.get('axis'), list) or len(a['axis']) != 3): err.append('rotate needs axis [x, y, z] (degrees per unit of the column = its length)')
        if a.get('kind') == 'move' and (not isinstance(a.get('axis'), list) or len(a['axis']) != 3): err.append('move needs axis [x, y, z] in metres per unit of the column')
    if d.get('phase_col') and (d['phase_col'] not in cols or not d.get('phase_names')): err.append('phase_col needs a column and phase_names')
    if d['organ'] not in ('axon', 'none') and not d.get('hubmap') and not d.get('asset'): err.append('an organ scene needs hubmap (a folder of data/raw/hubmap/ref-organ) or asset (a GLB beside the JSON)')
    if d.get('asset'):
        if not os.path.exists(os.path.join(os.path.dirname(fn), d['asset'])): err.append('asset not found: ' + d['asset'])
        if d.get('asset_units') not in ('m', 'mm', 'um', 'nm'): err.append('asset_units must be m, mm, um or nm')
        if not d.get('asset_src'): err.append('asset_src: what the model is built from (references, data, licence)')
    if d.get('hubmap') and not os.path.isdir(os.path.join(HUB, d['hubmap'])): err.append('no HuBMAP organ ' + d['hubmap'])
    if not d['checks']: err.append('at least one check against a published value')
    for c in d['checks']:
        for k in ('what', 'model', 'ref', 'tol', 'unit', 'src'):
            if k not in c: err.append('check missing ' + k)
        if 'model' in c and 'ref' in c and 'tol' in c and abs(c['model'] - c['ref']) > c['tol'] * abs(c['ref']) + 1e-9: err.append('check fails: %s model %s vs %s' % (c.get('what'), c['model'], c['ref']))
    for k in ('name', 'group', 'where', 'src', 'label', 'human'):
        if k in d and not ASCII.match(d[k] or ''): err.append('non-ASCII text in ' + k)
    for tr in d['traces']:
        if not ASCII.match(tr['name'] + tr['unit']): err.append('non-ASCII trace name')
    for x in d.get('phase_names', []) + d.get('notes', []):
        if not ASCII.match(x): err.append('non-ASCII phase name or note')
    return err

def organ_parts(folder, target, src=None, units=None):
    src = src or glob.glob(os.path.join(HUB, folder, '*.glb'))[0]; light = os.path.join(LIGHT, re.sub(r'[^A-Za-z0-9.-]+', '_', folder) + '-light.glb')
    if not os.path.exists(light) or os.path.getmtime(light) < os.path.getmtime(src):
        subprocess.run(['node', os.path.join(ROOT, 'tools/node/heavy_simplify.mjs'), src, light, str(target)], check=True, cwd=os.path.join(ROOT, 'tools/node'), capture_output=True)
    import trimesh
    sc = trimesh.load(light, force='scene'); parts = []
    for name in sc.graph.nodes_geometry:
        T, g = sc.graph[name]; m = sc.geometry[g].copy(); m.apply_transform(T); parts.append((name, m))
    allv = np.vstack([m.vertices for _, m in parts]); c0 = (allv.min(0) + allv.max(0)) / 2; ext = allv.max(0) - allv.min(0)
    unit = {'m': 1.0, 'mm': 1e-3, 'um': 1e-6, 'nm': 1e-9}[units] if units else 1.0 if ext.max() < 2 else 0.001 if ext.max() < 2000 else 1e-6
    out = []
    for name, m in parts:
        v = (m.vertices - c0) * unit; f = np.asarray(m.faces, np.int64)
        if len(v) >= 65535 or len(f) == 0: continue
        nrm = np.asarray(m.vertex_normals, float).copy(); v = v.copy(); v[:, 2] *= -1; nrm[:, 2] *= -1; f = f[:, ::-1]
        col = None
        try:
            bc = np.array(m.visual.material.baseColorFactor[:3], float); col = [round(float(x), 3) for x in (bc / 255.0 if bc.max() > 1 else bc)]
        except Exception: pass
        out.append((name, v, f, nrm, col))
    return out, [round(float(x) * unit, 3) for x in ext]

def blob(v, f, n):
    s = float(np.abs(v).max()) / 32000 or 1e-9; nl = np.linalg.norm(n, axis=1, keepdims=True) + 1e-9
    return struct.pack('<BHHf', 1, len(v), len(f), s) + np.round(v / s).astype('<i2').tobytes() + np.clip(np.round(n / nl * 127), -127, 127).astype('i1').tobytes() + f.astype('<u2').tobytes()

if __name__ == '__main__':
    only = [a for a in sys.argv[1:] if a != '--check']; check_only = '--check' in sys.argv
    approved = [l.strip() for l in open(os.path.join(ROOT, 'data/phys/approved.txt')) if l.strip()] if os.path.exists(os.path.join(ROOT, 'data/phys/approved.txt')) else ['core']
    # merging takes only batches the main session has reviewed (data/phys/approved.txt); --check takes any folder given
    files = sorted(f for b in approved for f in (glob.glob(os.path.join(ROOT, 'data/phys', b, '*.json')) if '/' not in b else [os.path.join(ROOT, 'data/phys', b + '.json')]) if os.path.exists(f)) if not only else sorted(f for d in only for f in glob.glob(os.path.join(ROOT, d, '*.json')))
    if check_only:   # validate only (for batch authors): nothing is written
        n = 0
        for fn in files:
            try: e = validate(json.load(open(fn)), fn)
            except Exception as ex: e = ['not JSON: ' + str(ex)[:80]]
            print(('OK   ' if not e else 'FAIL ') + os.path.relpath(fn, ROOT) + ('' if not e else ' | ' + '; '.join(e[:6]))); n += not e
        print(n, 'of', len(files), 'pass'); sys.exit(0 if n == len(files) else 1)
    os.makedirs(OUT, exist_ok=True); docs, bad = [], []
    for fn in files:
        try: d = json.load(open(fn))
        except Exception as e: bad.append((fn, ['not JSON: ' + str(e)[:80]])); continue
        e = validate(d, fn)
        if e: bad.append((fn, e)); continue
        if any(x['id'] == d['id'] for x, _ in docs): bad.append((fn, ['duplicate id ' + d['id']])); continue
        docs.append((d, fn))
    # organs used
    items, info = {}, {}
    for d, fn in docs:
        d['model_key'] = d['hubmap'] if d.get('hubmap') else ('asset:' + os.path.relpath(os.path.join(os.path.dirname(fn), d['asset']), os.path.join(ROOT, 'data/phys')) if d.get('asset') else None)
    models = {}
    for d, fn in docs:
        if d.get('model_key'): models.setdefault(d['model_key'], (d, fn))
    for folder in sorted(models):
        d0, fn0 = models[folder]; tgt = max([d.get('organ_tris', 30000) for d, _ in docs if d.get('model_key') == folder])
        parts, ext = organ_parts(folder, tgt, os.path.join(os.path.dirname(fn0), d0['asset']) if d0.get('asset') else None, d0.get('asset_units'))
        for name, v, f, nrm, col in parts:
            key = f'{folder}:{name}'; items[key] = blob(v, f, nrm)
            info[key] = dict(organ=folder, part=re.sub(r'^VH_[MF]_', '', name), centroid_m=[round(float(x), 4) for x in v.mean(0)], tris=int(len(f)), colour=col)
        print('organ', folder, len(parts), 'parts, extent', ext, 'm,', sum(len(p[2]) for p in parts), 'triangles')
    head = b'MSH1' + struct.pack('<i', len(items)); hdr = len(head) + sum(1 + len(k.encode()) + 8 for k in items); toc = b''; off = 0; blobs = []
    for k, b in items.items(): toc += struct.pack('<B', len(k.encode())) + k.encode() + struct.pack('<II', hdr + off, len(b)); off += len(b); blobs.append(b)
    open(os.path.join(OUT, 'organs.bin'), 'wb').write(head + toc + b''.join(blobs))
    json.dump(dict(v=1, units='m, Unity frame (z negated: same object)', src='HuBMAP HRA 3D reference organs (https://lod.humanatlas.io/ref-organ/), CC BY 4.0; simplified for the headset; asset: models are named by their scene file (asset_src)', parts=info),
              open(os.path.join(OUT, 'organs.json'), 'w'), separators=(',', ':'))
    for old in glob.glob(os.path.join(OUT, '*.json')):
        if os.path.basename(old) not in ('organs.json',) and os.path.basename(old)[:-5] not in {d['id'] for d, _ in docs}: os.remove(old)   # only our own generated copies
    for d, fn in docs: json.dump(d, open(os.path.join(OUT, d['id'] + '.json'), 'w'), separators=(',', ':'))
    # the index: Body physiology -> groups -> mechanisms
    ixf = os.path.join(os.path.dirname(OUT), 'index.json'); ix = json.load(open(ixf))
    for k in [k for k in ix['pw'] if k.startswith(('phys:', 'physgrp:'))]: del ix['pw'][k]
    for k in [k for k in ix['tree'] if k.startswith(('phys', 'physgrp:'))]: del ix['tree'][k]
    groups = {}
    for d, fn in docs: groups.setdefault(d['group'], []).append(d)
    ix['tree']['phys'] = []
    for g in sorted(groups):
        gid = 'physgrp:' + re.sub(r'[^a-z0-9]+', '-', g.lower()).strip('-'); ix['tree']['phys'].append(gid); ix['tree'][gid] = []
        ix['pw'][gid] = dict(n=g, pack='phys', tier='A', rx=0, top=['phys'], tpl='group', where='', cov=dict(prot=0, exp=0, pred=0, ph=0, small=0, small3d=0), cost=0, draws=0, ok=True)
        for d in sorted(groups[g], key=lambda x: x['name']):
            pid = 'phys:' + d['id']; ix['tree'][gid].append(pid)
            ix['pw'][pid] = dict(n=d['name'], pack='phys', tier='A', rx=0, top=['phys'], tpl='organ', where=d['where'], cov=dict(prot=0, exp=0, pred=0, ph=0, small=0, small3d=0),
                                 cost=int(d.get('cost_tris', 40000)), draws=40, ok=True)
    ix['cats']['phys'] = dict(n='Body physiology (not in Reactome)', pack='phys', pw=len(docs), rx=0)
    json.dump(ix, open(ixf, 'w'), separators=(',', ':'))
    print(len(docs), 'mechanisms in', len(groups), 'groups;', len(bad), 'left out;', round(os.path.getsize(os.path.join(OUT, 'organs.bin')) / 1e6, 2), 'MB organs')
    for fn, e in bad: print('LEFT OUT', os.path.relpath(fn, ROOT), '|', '; '.join(e[:4]))
