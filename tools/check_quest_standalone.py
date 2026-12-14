"""Audit the complete signed private APK against the content workspace."""
import argparse
import gzip
import json
import re
from pathlib import Path
import zipfile

from audit_included_films import audit as check_film
from bodyparts_migration import listed_films
from check_apk_film_paths import main as check_paths
from check_quest_lessons import audit as check_lessons
from stage_quest_films import CUBE, files


def audit(apk):
    base = 'assets/anatomy-cube/'
    keys = sorted(listed_films())
    check_lessons(apk)
    if not keys or check_paths([str(apk), ','.join(keys)]) != 0:
        raise ValueError('Film references failed')
    with zipfile.ZipFile(apk) as z:
        names = set(z.namelist())
        if any(n.endswith(('.acm', '/apk-films.json')) for n in names):
            raise ValueError('Split delivery files in standalone APK')
        # Unity may leave obsolete Resources in a reused Gradle export even
        # when the source files have been excluded from the project copy.
        for meta in (CUBE.parent.parent / 'Resources').glob('AnatomyCubeAddon*.json.meta'):
            guid = re.search(r'^guid: (\w+)', meta.read_text(), re.M).group(1)
            if 'assets/bin/Data/' + guid in names:
                raise ValueError('Obsolete add-on resource ' + meta.stem)
        if z.read('assets/DATA-LICENSES.md') != (CUBE.parent / 'DATA-LICENSES.md').read_bytes():
            raise ValueError('Data credits mismatch')
        expected = set()
        compressed = 0
        for source, rel in files():
            name = base + rel.as_posix()
            if name in expected:
                raise ValueError('Duplicate Android target ' + name)
            expected.add(name)
            with z.open(name) as packaged, source.open('rb') as original:
                while True:
                    block = original.read(1024 * 1024)
                    if block != packaged.read(1024 * 1024):
                        raise ValueError('Source mismatch ' + name)
                    if not block:
                        break
            if source.suffix == '.gz':
                with z.open(name) as stream, gzip.GzipFile(fileobj=stream) as raw:
                    while raw.read(1024 * 1024):
                        pass
                compressed += 1
        extra = {n for n in names if n.startswith(base) and not n.endswith('/')} - expected
        if extra:
            raise ValueError('Unexpected Cube content ' + str(sorted(extra)[:5]))
        rows = []
        for key in keys:
            root = base + 'cellular/' + key + '/'
            row = check_film(json.loads(z.read(root + 'film.json')), lambda n: z.read(root + n))
            if row[-1] or row[0] != key:
                raise ValueError(f'Film mismatch or timing error in {key}: {row}')
            rows.append(row)
        print(f'PASS {len(rows)} films, {sum(r[2] for r in rows)} cues, '
              f'{sum(r[5] for r in rows)} film narration tracks')
        print(f'PASS {len(expected)} runtime files, including {compressed} lossless gzip streams')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('apk', type=Path)
    audit(parser.parse_args().apk)
