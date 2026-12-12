"""Offline self-test of the mechanism data exactly as the app reads it (mirrors MechData.Parse, MechScene.Window and
MechScene.Build's choice of what goes in the box), so a data fault is caught before a Unity chain.

  tools/venv/bin/python -I tools/mech_selftest.py [folder]      (default: the staged app folder mech/unity/.../cellular/mech)

Fails (exit 1) when a pathway with catalysed reactions would open with no enzyme in the box, when an id does not resolve,
when a shape key is missing from shapes.json, or when a physiology file does not parse the way the app needs.
"""
import os, sys, json, glob

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DIR = os.path.join(ROOT, sys.argv[1]) if len(sys.argv) > 1 else os.path.join(ROOT, 'mech/unity/Assets/StreamingAssets/anatomy-cube/cellular/mech')
MAX_ENZ, MAX_MOL = 14, 24

def ints(a): return [int(x) for x in (a or [])]          # MechPack.Ints: numbers or numeric strings

def window(pack, pw, start):
    rs, enz, end = [], set(), start
    for k in range(max(0, start), len(pw['rx'])):
        rid = str(pw['rx'][k])
        if rid not in pack['rx']: end = k + 1; continue
        rx = pack['rx'][rid]; add = [c for c in ints(rx.get('cat')) if c not in enz]
        if rs and len(enz) + len(add) > MAX_ENZ: break
        enz.update(ints(rx.get('cat'))); rs.append(rid); end = k + 1
    return rs, end

SIDES = {'mitochondrial inner membrane': ('mitochondrial intermembrane space', 'mitochondrial matrix'), 'endoplasmic reticulum membrane': ('cytosol', 'endoplasmic reticulum lumen'),
         'Golgi membrane': ('cytosol', 'Golgi lumen'), 'lysosomal membrane': ('cytosol', 'lysosomal lumen'), 'peroxisomal membrane': ('cytosol', 'peroxisomal matrix'),
         'endosome membrane': ('cytosol', 'endosome lumen'), 'nuclear envelope': ('cytosol', 'nucleoplasm'), 'plasma membrane': ('extracellular region', 'cytosol')}
LUMEN_MEMBRANE = {'mito_matrix': 'mitochondrial inner membrane', 'er_lumen': 'endoplasmic reticulum membrane', 'golgi_lumen': 'Golgi membrane', 'lysosome': 'lysosomal membrane',
                  'peroxisome': 'peroxisomal membrane', 'vesicle': 'endosome membrane', 'nucleoplasm': 'nuclear envelope', 'extracellular': 'plasma membrane'}
TEMPLATES = set()
def slug(x): return ''.join(c if c.isalnum() else '-' for c in x.lower()).strip('-')
def zone(pw, comp):
    t = dict(pw.get('tpl') or {})
    m = LUMEN_MEMBRANE.get(t.get('tpl'))     # MechScene.Build: a lumen box shows the membrane that bounds it, when that template exists
    if not t.get('membrane') and m and slug(m) in TEMPLATES:
        a_, b_ = SIDES[m]; t.update(membrane=m, side_a=t.get('main') if m == 'plasma membrane' else a_, side_b=b_ if m == 'plasma membrane' else t.get('main'))
    if not t.get('membrane') or not comp: return 0
    return 3 if comp == t['membrane'] else 1 if comp == t.get('side_a') else 2 if comp == t.get('side_b') else -1

if __name__ == '__main__':
    shapes = json.load(open(os.path.join(DIR, 'shapes.json')))['shapes']; idx = json.load(open(os.path.join(DIR, 'index.json')))
    tj = os.path.join(DIR, 'templates/templates.json')
    if os.path.exists(tj): TEMPLATES.update(json.load(open(tj))['templates'])
    fails, n_pw, n_win, empty = [], 0, 0, 0
    for fn in sorted(glob.glob(os.path.join(DIR, 'packs/*.json'))):
        pack = json.load(open(fn))
        for pid, pw in pack['pw'].items():
            n_pw += 1; start = 0; seen = 0
            cat_rx = [r for r in pw['rx'] if str(r) in pack['rx'] and pack['rx'][str(r)].get('cat')]
            unresolved = [r for r in pw['rx'] if str(r) not in pack['rx']]
            if unresolved: fails.append(f'{pid}: {len(unresolved)} reaction ids do not resolve (e.g. {unresolved[0]!r})')
            wl = [(w['s'], w['e'], dict(pw, tpl=w['tpl'])) for w in pw.get('win', [])]
            if not wl:
                while start < len(pw['rx']) and seen < 400:
                    rs, end = window(pack, pw, start); wl.append((start, end, pw)); seen += 1; start = max(end, start + 1)
            for ws, we, wp in wl:
                rs = [str(r) for r in pw['rx'][ws:we] if str(r) in pack['rx']]; start = ws; n_win += 1
                enz_kinds = {c for r in rs for c in ints(pack['rx'][r].get('cat')) if str(c) in pack['sp'] and zone(wp, pack['sp'][str(c)]['c']) >= 0}
                mols = {m for r in rs for m in ints(pack['rx'][r]['i']) + ints(pack['rx'][r]['o']) if pack['sp'].get(str(m), {}).get('k') == 'small' and zone(wp, pack['sp'][str(m)]['c']) >= 0}
                if any(pack['rx'][r].get('cat') for r in rs) and not enz_kinds: fails.append(f'{pid} window {start}: catalysed reactions but no enzyme can be placed (compartments outside the box)')
                parts = {m for r in rs for m in ints(pack['rx'][r]['i']) + ints(pack['rx'][r]['o']) if pack['sp'].get(str(m), {}).get('k') not in (None, 'small') and zone(wp, pack['sp'][str(m)]['c']) >= 0}
                if not enz_kinds and not mols and not parts: empty += 1
            for s_ in ints(pw.get('enz')) + ints(pw.get('main')):
                sh = pack['sp'].get(str(s_), {}).get('shape', 'none')
                if str(s_) not in pack['sp']: fails.append(f'{pid}: species {s_} missing from the pack')
                elif sh != 'none' and sh not in shapes: fails.append(f'{pid}: shape {sh} not in shapes.json')
            if pid not in idx['pw'] and not pw.get('hidden'): fails.append(f'{pid}: not in index.json')
    for fn in sorted(glob.glob(os.path.join(DIR, 'phys/*.json'))):
        if os.path.basename(fn) == 'organs.json': continue
        d = json.load(open(fn)); cols = {c: i for i, c in enumerate(d['cols'])}
        for tr in d['traces']:
            for c in tr['cols']:
                if c not in cols: fails.append(f'phys {d["id"]}: trace column {c} missing')
        if d.get('organ') == 'axon' and not d.get('cable'): fails.append(f'phys {d["id"]}: axon without cable data')
        if d.get('model_key') is None and d.get('organ') not in ('axon', 'none'): fails.append(f'phys {d["id"]}: no model_key (not merged by phys_pack)')
    print(f'{n_pw} pathways, {n_win} windows checked; {empty} windows with nothing to draw; {len(fails)} failures')
    for f in fails[:40]: print('FAIL', f)
    sys.exit(1 if fails else 0)
