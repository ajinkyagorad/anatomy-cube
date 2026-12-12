"""Generate the atlas migration inventory from the staged catalogue and Unity routing."""
import argparse
import ast
import csv
import json
from pathlib import Path
import re
import sys
from check_atlas_lock import CUBE, ROOT, manifest, verify


def routing():
    scripts = ROOT / 'unity/Assets/Anatomy/Scripts'
    runtime = (scripts / 'AnatomyCubePartsLessons.cs').read_text()
    table = runtime.split('PartsLessons = new HashSet', 1)[1].split('};', 1)[0]
    eligible = set(re.findall(r'"([a-z0-9-]+)"', table))
    groups = {name: keys.split() for name, keys in
              re.findall(r'\("([^"]+)", "(FJ[0-9 MJF]+)"\)', runtime)}
    ids = [key for keys in groups.values() for key in keys]
    if not eligible or not ids or len(ids) != len(set(ids)):
        raise ValueError('Missing or conflicting BodyParts3D definitions')
    section = (scripts / 'AnatomyCubeSection.cs').read_text()
    held = section.split('string[] HeldBack = {', 1)[1].split('}', 1)[0]
    return eligible, groups, set(re.findall(r'"([^"]+)"', held))


def listed_films():
    tree = ast.parse((ROOT / 'tools/film_catalogue.py').read_text())
    return ast.literal_eval(next(n.value for n in tree.body if isinstance(n, ast.Assign)
                                 and any(getattr(t, 'id', '') == 'LISTED' for t in n.targets)))


def inventory(writer):
    eligible, groups, held = routing()
    table = CUBE / 'bodyparts/parts.tsv'
    verify(table, manifest()['bodyparts/parts.tsv'])
    keys = {line.split('\t')[2] for line in table.read_text().splitlines()}
    writer.writerow(['Library', 'ID', 'Title', 'With BP3D selected', 'Cues', 'DBCLS components used',
                     'Dependencies or remaining work'])
    path = CUBE / 'phenomena'
    seen = set()
    for file in json.loads((path / 'index.json').read_text())['files']:
        sc = json.loads((path / file).read_text())
        key = sc['id']
        if key in seen:
            raise ValueError('Duplicate ID ' + key)
        seen.add(key)
        steps = sc['steps']
        names = {name for step in steps for name in step['match']}
        names.update(sc.get('context') or [])
        parts = sorted({fj for name in names for fj in groups.get(name, [])})
        missing = sorted(names - groups.keys())
        if key in held:
            mode, detail = 'Held back', 'Excluded from the normal menu'
        elif key in eligible:
            if (missing or len(steps) != 5 or sc.get('context') or not parts or
                    not keys.issuperset(parts) or sc['category'] not in ('hormones', 'treatments')):
                raise ValueError('Incomplete route ' + key)
            mode, detail = 'BodyParts3D preview', 'Quest timing and visual review pending'
        else:
            mode = 'Original atlas'
            detail = 'Unmapped labels — ' + ', '.join(missing) if missing else 'Review full scene and device anchors'
            if sc['category'] in ('surgery', 'implants', 'imaging', 'sensors'):
                detail += '. Check device geometry, volumes and atlas coordinates.'
        writer.writerow([sc['category'], key, sc['title'], mode, len(steps),
                         ' '.join(parts) if key in eligible else '', detail])
    if not seen.issuperset(eligible) or eligible & held:
        raise ValueError('Missing or unavailable preview lesson')
    for key in sorted(listed_films()):
        film = json.loads((CUBE / 'cellular' / key / 'film.json').read_text())
        meshes = [item['name'] for item in film['meshes'] if item['name'].startswith('body/')]
        mode = 'Embedded body meshes' if meshes else 'No body/ names found'
        detail = ', '.join(meshes) if meshes else 'Inspect other packs and reference data before clearing'
        writer.writerow(['cellular', key, film['title'], mode, '', '', detail])
    writer.writerow(['shared', 'body-map', 'Cellular entry map', 'Original atlas', '', '',
                     'Thigh, liver, pancreas, hip and abdominal wall highlights plus site coordinates'])
    writer.writerow(['shared', 'original-atlas', 'Primary model and fallback', 'Retained in package', '', '',
                     '7 Aug 2026 Z-Anatomy, HuBMAP urinary organs, overview, skin, image volumes and labels'])


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--out', type=Path, help='New CSV file. Default writes to stdout.')
    args = parser.parse_args()
    if args.out:
        with args.out.open('x', newline='', encoding='utf-8-sig') as f:
            inventory(csv.writer(f))
    else:
        inventory(csv.writer(sys.stdout))
