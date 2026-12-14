"""Check the signed Quest APK itself against the Cube atlas lock and authored lesson data."""
import argparse
import hashlib
import json
from pathlib import Path
import zipfile

from check_atlas_lock import CUBE, manifest
from hormone_lessons import lessons as hormones, speeds
from treatment_lessons import lessons as treatments


def audit(apk):
    base = 'assets/anatomy-cube/'
    pins = manifest()
    with zipfile.ZipFile(apk) as archive:
        names = set(archive.namelist())
        if len(names) != len(archive.infolist()):
            raise ValueError('Duplicate package entries')
        meshes = {n[len(base):] for n in names if n.startswith(base) and n.lower().endswith('.chk')}
        if meshes != {n for n in pins if n.endswith('.chk')}:
            raise ValueError('Packed anatomy mesh banks differ from the approved list')
        for name, digest in pins.items():
            with archive.open(base + name) as f:
                h = hashlib.sha256()
                for block in iter(lambda: f.read(1024 * 1024), b''):
                    h.update(block)
                if h.hexdigest() != digest:
                    raise ValueError('Changed atlas file ' + name)

        def matching(name):
            raw = archive.read(base + name)
            if raw != (CUBE / name).read_bytes():
                raise ValueError('APK differs from the authored content at ' + name)
            return raw

        files = json.loads(matching('phenomena/index.json'))['files']
        count = clips = 0
        for prefix, rows in [('hormone-', hormones), ('care-', treatments)]:
            for short, *_, steps in rows:
                key = prefix + short
                filename = key + '.json'
                if files.count(filename) != 1:
                    raise ValueError('Missing or duplicated lesson ' + key)
                scene = json.loads(matching('phenomena/' + filename))
                if scene['id'] != key or len(scene['steps']) != len(steps):
                    raise ValueError('Unexpected scenario ' + key)
                count += 1
                for speed in speeds:
                    sub = '' if speed == 100 else f'x{speed:03}/'
                    for index in range(len(steps)):
                        name = f'voice/{key}/{sub}{index}.ogg'
                        if not matching(name).startswith(b'OggS'):
                            raise ValueError('Invalid Ogg header at ' + name)
                        clips += 1
        meta = archive.read('assets/bin/Data/Managed/Metadata/global-metadata.dat')
        for symbol in ('BindPartsLessons', 'BeginAtlasLesson', 'TreatmentCutaway', 'LoadParts'):
            if symbol.encode() not in meta:
                raise ValueError('Missing IL2CPP runtime symbol ' + symbol)
        for symbol in ('HormonePlayCheck', 'CaptureLessonSite', 'AnatomicalReview'):
            if symbol.encode() in meta:
                raise ValueError('Editor audit code in APK ' + symbol)
    print(f'PASS {len(pins)} pinned atlas files, {count} lessons, {clips} Ogg clips and IL2CPP checks')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('apk', type=Path)
    audit(parser.parse_args().apk)
