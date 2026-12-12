"""Narrated mechanism films (owner, 16 Nov 2026: "every mechanism must narrate and explain"): check film scripts.

  tools/venv/bin/python -I tools/film_check.py data/films/<batch> [...]

Film script, one JSON per mechanism, data/films/<batch>/<name>.json (schema v1):
  v: 1
  id: "R-HSA-70171" (a Reactome pathway in the shipped packs) or "phys:<id>" (a physiology scene)
  title: "Glycolysis: sugar into energy"     short, ASCII
  line: "one line: what it does, where in the body"
  group: "Energy from food" | ...            the browser group (a few human words, not Reactome's tree)
  steps: [                                    6-14 steps; a film lasts about 2-4 minutes
    {id: "s1",
     text: "what the narrator says: 1-3 plain sentences, at most 45 words, ASCII, numbers spelled as said",
     reactions: [Reactome reaction ids of this pathway, 0-3; [] for the intro or a summary step],
     focus: [species ids to frame and highlight (enzymes, key molecules) - they must take part in the step's reactions],
     t: [t0, t1]  (physiology only, instead of reactions: the model time this step shows),
     parts: ["part name", ...]  (physiology only: the organ parts to highlight),
     src: "where the facts of this step come from (Reactome id, UniProt id, paper)"}
  ]
  sources: ["full references"]
  label: "Narration written from Reactome <id> (CC0) and the sources listed; facts checked"
Rules: no fact without a source; plain words first, then the name; nothing invented; British spelling; numbers that are not
sourced are not said.
"""
import os, sys, json, glob, re

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PACKS = [os.path.join(ROOT, 'mech/unity/Assets/StreamingAssets/anatomy-cube/cellular/mech/packs')]
PHYS = os.path.join(ROOT, 'mech/unity/Assets/StreamingAssets/anatomy-cube/cellular/mech/phys')
ASCII = re.compile(r'^[\x20-\x7e]*$')

def load_packs():
    pw, rx, sp = {}, {}, {}
    for d in PACKS:
        for fn in glob.glob(os.path.join(d, '*.json')):
            p = json.load(open(fn)); pw.update(p['pw']); rx.update(p['rx']); sp.update(p['sp'])
    return pw, rx, sp

def check(d, pw, rx, sp):
    e = []
    for k in ('v', 'id', 'title', 'line', 'group', 'steps', 'sources', 'label'):
        if k not in d: e.append('missing ' + k)
    if e: return e
    for k in ('title', 'line', 'group', 'label'):
        if not ASCII.match(d[k]): e.append('non-ASCII ' + k)
    if not 6 <= len(d['steps']) <= 14: e.append(f"{len(d['steps'])} steps (6-14)")
    phys = d['id'].startswith('phys:')
    if phys:
        f = os.path.join(PHYS, d['id'][5:] + '.json')
        if not os.path.exists(f): e.append('no physiology scene ' + d['id'])
        else:
            ph = json.load(open(f)); tmax = ph['rows'][-1][0] if ph.get('organ') != 'axon' else 1e9
    elif d['id'] not in pw: e.append('pathway not in the shipped packs: ' + d['id'])
    words = 0
    for s in d['steps']:
        t = s.get('text', ''); n = len(t.split()); words += n
        if not ASCII.match(t): e.append(f"{s.get('id')}: non-ASCII text")
        if n > 45: e.append(f"{s.get('id')}: {n} words (at most 45)")
        if not s.get('src'): e.append(f"{s.get('id')}: no src")
        if phys:
            if 't' in s and not (isinstance(s['t'], list) and len(s['t']) == 2 and 0 <= s['t'][0] <= s['t'][1] <= tmax): e.append(f"{s.get('id')}: t outside the model run")
            continue
        rs = [str(r) for r in s.get('reactions', [])]
        if len(rs) > 3: e.append(f"{s.get('id')}: {len(rs)} reactions (at most 3)")
        for r in rs:
            if d['id'] in pw and int(r) not in pw[d['id']]['rx'] and r not in [str(x) for x in pw[d['id']]['rx']]: e.append(f"{s.get('id')}: reaction {r} is not in {d['id']}")
        parts = {str(x) for r in rs if r in rx for x in rx[r]['i'] + rx[r]['o'] + rx[r].get('cat', [])}
        for f in s.get('focus', []):
            if str(f) not in sp: e.append(f"{s.get('id')}: focus {f} not a species in the pack")
            elif rs and str(f) not in parts: e.append(f"{s.get('id')}: focus {f} does not take part in the step's reactions")
    if words < 120: e.append(f'only {words} words in all')
    return e

if __name__ == '__main__':
    pw, rx, sp = load_packs(); n = bad = 0
    for d_ in sys.argv[1:]:
        for fn in sorted(glob.glob(os.path.join(ROOT, d_, '*.json'))):
            n += 1
            try: e = check(json.load(open(fn)), pw, rx, sp)
            except Exception as ex: e = ['unreadable: ' + str(ex)[:100]]
            print(('OK   ' if not e else 'FAIL ') + os.path.relpath(fn, ROOT) + ('' if not e else ' | ' + '; '.join(e[:6]))); bad += bool(e)
    print(n - bad, 'of', n, 'pass'); sys.exit(1 if bad else 0)
