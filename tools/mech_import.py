"""M1: import every human Reactome pathway (SBML export, data CC0) into one normalised store.
Out: data/mech/{pathways,reactions,species}.json + inventory.json (counts, compartments, structure coverage)."""
import os, re, json, sys, gzip, csv, collections, xml.etree.ElementTree as ET, multiprocessing as mp
RAW = 'data/raw/reactome-all'; OUT = 'data/mech'
NS = {'s': 'http://www.sbml.org/sbml/level3/version1/core', 'rdf': 'http://www.w3.org/1999/02/22-rdf-syntax-ns#', 'bq': 'http://biomodels.net/biology-qualifiers/', 'x': 'http://www.w3.org/1999/xhtml'}
SBO = {'SBO:0000297': 'complex', 'SBO:0000253': 'complex', 'SBO:0000243': 'gene', 'SBO:0000252': 'protein', 'SBO:0000247': 'small', 'SBO:0000278': 'rna', 'SBO:0000251': 'dna', 'SBO:0000240': 'other', 'SBO:0000285': 'other'}
ROLE = {'SBO:0000013': 'catalyst', 'SBO:0000020': 'inhibitor', 'SBO:0000459': 'activator', 'SBO:0000461': 'activator', 'SBO:0000019': 'modifier'}
def res(el, q):
    return [li.get('{%s}resource' % NS['rdf']) for b in el.findall('.//bq:' + q, NS) for li in b.findall('.//rdf:li', NS)]
def parse(fn):
    pid = fn[:-5]; root = ET.parse(os.path.join(RAW, 'sbml', fn)).getroot(); m = root.find('s:model', NS)
    comp = {c.get('id'): c.get('name') for c in m.findall('s:listOfCompartments/s:compartment', NS)}
    sp = {}; rx = {}
    for s in m.findall('s:listOfSpecies/s:species', NS):
        sid = int(s.get('id').split('_')[1]); name = re.sub(r'\s*\[[^\]]*\]$', '', s.get('name') or '')
        ids = res(s, 'is') + res(s, 'hasPart')
        up = sorted({r.split('uniprot:')[1] for r in ids if 'uniprot:' in r}); ch = sorted({r.split('CHEBI:')[1] for r in ids if 'CHEBI:' in r})
        sp[sid] = dict(n=name, c=comp.get(s.get('compartment'), ''), k=(SBO.get(s.get('sboTerm'), 'other') if s.get('sboTerm') else 'set'), u=up, ch=ch)
    for r in m.findall('s:listOfReactions/s:reaction', NS):
        rid = int(r.get('id').split('_')[1]); ref = lambda tag: [int(x.get('species').split('_')[1]) for x in r.findall(f's:{tag}/s:speciesReference', NS)]
        mods = [[int(x.get('species').split('_')[1]), ROLE.get(x.get('sboTerm'), 'modifier')] for x in r.findall('s:listOfModifiers/s:modifierSpeciesReference', NS)]
        note = r.find('s:notes/x:p', NS); txt = (note.text or '') if note is not None else ''
        rx[rid] = dict(n=r.get('name'), c=comp.get(r.get('compartment'), ''), rev=r.get('reversible') == 'true', i=ref('listOfReactants'), o=ref('listOfProducts'), m=mods, t=re.split(r'(?<=[.!?])\s', txt.strip())[0][:300])
    mn = m.find('s:notes', NS); summ = ' '.join(''.join(p.itertext()).strip() for p in mn.iter('{%s}p' % NS['x'])) if mn is not None else ''
    return pid, m.get('name'), sp, rx, re.sub(r'\s+', ' ', summ)[:1200]
if __name__ == '__main__':
    files = sorted(os.listdir(os.path.join(RAW, 'sbml'))); species = {}; reactions = {}; pw = {}
    with mp.Pool(8) as pool:
        for pid, name, sp, rx, summ in pool.imap_unordered(parse, files, chunksize=20):
            species.update(sp); reactions.update(rx); pw[pid] = dict(n=name, r=sorted(rx), s=summ)
    hs = {}
    for l in open(f'{RAW}/ReactomePathways.txt', encoding='utf8'):
        i, n, s = l.rstrip('\n').split('\t')
        if s == 'Homo sapiens': hs[i] = n
    for l in open(f'{RAW}/ReactomePathwaysRelation.txt'):
        a, b = l.split()
        if a in pw and b in pw: pw[a].setdefault('ch', []).append(b); pw[b].setdefault('pa', []).append(a)
    for i in pw: pw[i]['n'] = hs.get(i, pw[i]['n'])
    tops = [i for i in pw if not pw[i].get('pa')]
    # structure coverage (SIFTS: UniProt -> PDB entries)
    pdb = collections.defaultdict(set)
    with gzip.open(f'{RAW}/uniprot_pdb.csv.gz', 'rt') as f:
        for row in csv.reader(l for l in f if not l.startswith('#')):
            if row and row[0] != 'SP_PRIMARY': pdb[row[0]].update(row[1].split(';'))
    prot = sorted({u for s in species.values() for u in s['u']}); chebi = sorted({c for s in species.values() for c in s['ch']})
    with_pdb = [u for u in prot if u in pdb]
    comps = collections.Counter(r['c'] for r in reactions.values())
    def desc(i, seen):
        for c in pw[i].get('ch', []):
            if c not in seen: seen.add(c); desc(c, seen)
        return seen
    cats = []
    for t in sorted(tops, key=lambda t: -len(pw[t]['r'])):
        d = desc(t, set()) | {t}; rs = set(pw[t]['r']); pr = {u for r in rs for s in reactions[r]['i'] + reactions[r]['o'] + [m[0] for m in reactions[r]['m']] for u in species[s]['u']}
        cats.append(dict(id=t, name=pw[t]['n'], pathways=len(d), reactions=len(rs), proteins=len(pr), proteins_with_pdb=len([u for u in pr if u in pdb])))
    inv = dict(source='Reactome release 98, human, SBML export; data CC0', pathways=len(pw), top_level=len(tops), reactions=len(reactions), species=len(species),
               distinct_proteins=len(prot), proteins_with_pdb_entry=len(with_pdb), distinct_small_molecules_chebi=len(chebi), reaction_compartments=len(comps),
               top_compartments=comps.most_common(25), categories=cats)
    json.dump(pw, open(f'{OUT}/pathways.json', 'w'), separators=(',', ':')); json.dump(reactions, open(f'{OUT}/reactions.json', 'w'), separators=(',', ':'), ensure_ascii=False)
    json.dump(species, open(f'{OUT}/species.json', 'w'), separators=(',', ':'), ensure_ascii=False); json.dump(inv, open(f'{OUT}/inventory.json', 'w'), indent=1)
    json.dump({u: sorted(pdb[u])[:40] for u in with_pdb}, open(f'{OUT}/uniprot_pdb.json', 'w'), separators=(',', ':'))
    print(json.dumps({k: v for k, v in inv.items() if k not in ('categories', 'top_compartments')}))
    for c in cats[:8]: print(c)
    print(inv['top_compartments'][:12])
