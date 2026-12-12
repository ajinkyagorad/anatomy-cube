#!/usr/bin/env python3
"""Does every listed Cellular film find its files inside a built APK, by the names the Quest player asks for?

The Android build stores every StreamingAssets "*.gz" inflated and without the ".gz" (0.2.57/0.2.58: film.json still
names "meshes.bin.gz", the APK holds "meshes.bin"), so in those builds every data film but Krebs failed on the headset.
This follows LoadCellular (AnatomyCubeCellular.cs): film.json, its textures, CellDataFiles, ship.meshFiles/dataFiles,
each resolved through ship.files and "pack:" references, one fetch per name without ".gz".

  tools/check_apk_film_paths.py <apk> [film,film,...] [--rule new|old] [--module <file.acm>]
    films  default: CellListed, read from AnatomyCubeCellular.cs
    --module (0.2.60, add-on modules): an APK that lists its own films (assets/anatomy-cube/cellular/apk-films.json) is
           checked for those only, and every other film in the add-on file, whose entries keep the staged names
           ("cellular/<film>/..."; the app asks for the name the module holds). Every film must be in one of the two.
    --rule new (default): CellFetch - the name the device asks first (".gz" dropped), then its other name
           old: the 0.2.58 loader - the name exactly as film.json gives it
Prints one line per film and exits 1 if any required file is missing.
"""
import json, os, re, sys, zipfile

SRC = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'unity', 'Assets', 'Anatomy', 'Scripts', 'AnatomyCubeCellular.cs')
P = 'assets/anatomy-cube/'


def cs_array(src, name, fallback):
    m = re.search(r'\b' + name + r'\s*=\s*\{([^}]*)\}', src)
    if not m:
        return fallback
    return [('krebs' if s == 'CellKrebs' else s.strip('"')) for s in re.findall(r'"[^"]*"|\bCellKrebs\b', m.group(1))]


def main(argv):
    args = [a for a in argv if not a.startswith('--')]
    rule = 'new'; module = None
    if '--rule' in argv:
        rule = argv[argv.index('--rule') + 1]; args.remove(rule)
    if '--module' in argv:
        module = argv[argv.index('--module') + 1]; args.remove(module)
    if not args:
        print(__doc__); return 2
    src = open(SRC, encoding='utf-8').read() if os.path.exists(SRC) else ''
    data_files = cs_array(src, 'CellDataFiles', ["meshes.bin", "meshes-gen.bin", "film-data.bin", "proteins.json", "ligands.json", "img/images.json"])
    krebs_files = cs_array(src, 'CellFiles', ["meshes.bin", "timeline-zoom.json", "body2.json", "vl-section.json", "membrane.json", "proteins.json", "ligands.json", "img/images.json"]) + ["film.json"]
    films = args[1].split(',') if len(args) > 1 else cs_array(src, 'CellListed', [])
    if not films:
        print('no films given and CellListed not found in ' + SRC); return 2
    apk = zipfile.ZipFile(args[0]); apk_names = set(apk.namelist())
    apk_films = None
    if P + 'cellular/apk-films.json' in apk_names:
        apk_films = set(json.loads(apk.read(P + 'cellular/apk-films.json'))['films'])
    mod = zipfile.ZipFile(module) if module else None
    mod_names = set(mod.namelist()) if mod else set()
    if apk_films is not None and mod is None:
        print('the APK lists its own films (apk-films.json: ' + ', '.join(sorted(apk_films)) + ') but no --module was given'); return 1
    if mod is not None and apk_films is None:
        print('--module given but the APK has no apk-films.json: it holds every film itself')

    def ref(film, r, sf):
        if sf and r in sf: r = sf[r]
        return 'cellular/packs/' + r[5:] if r.startswith('pack:') else 'cellular/' + film + '/' + r

    def other(p):
        return p[:-3] if p.endswith('.gz') else p + '.gz'

    def found(p):
        if rule == 'old':
            return pre + p in names
        first = p[:-3] if p.endswith('.gz') else p   # CellApkPath on the device (CellFetch asks a module's own name first)
        return pre + first in names or pre + other(first) in names

    total_miss = 0
    for f in films:
        in_mod = apk_films is not None and f not in apk_films
        names, pre, src, where = (mod_names, '', mod, 'add-on') if in_mod else (apk_names, P, apk, 'APK')
        if pre + 'cellular/' + f + '/film.json' not in names:
            print(f"{f}: film.json MISSING in {where}"); total_miss += 1; continue
        j = json.loads(src.read(pre + 'cellular/' + f + '/film.json'))
        sf = None
        if f == 'krebs':
            files = list(krebs_files)
        else:
            files = list(data_files)
            for t in j.get('textures') or []: files.insert(0, t['file'])
            ship = j.get('ship') or {}; sf = ship.get('files')
            for k in ('meshFiles', 'dataFiles'):
                for s in ship.get(k) or []:
                    if s not in files: files.append(s)
        seen = set(); miss = []; strip = 0
        for x in files:
            k = x[:-3] if x.endswith('.gz') else x
            if k in seen: continue
            seen.add(k); p = ref(f, x, sf)
            if not found(p):
                miss.append(p)
                if p.endswith('.gz') and pre + p[:-3] in names: strip += 1
        total_miss += len(miss)
        if in_mod and any(n.startswith(P + 'cellular/' + f + '/') for n in apk_names):
            print(f"{f}: in the add-on, but the APK also holds files of it"); total_miss += 1
        print(f"{f}: {len(seen)} required, {len(miss)} missing in {where} ({strip} present without .gz){'; first: ' + ', '.join(miss[:2]) if miss else ''}")
    print(f"rule {rule}: {len(films)} films, {total_miss} missing")
    return 1 if total_miss else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
