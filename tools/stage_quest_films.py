"""Stage the complete private APK into a new Android project copy. Keep the source tree intact."""
from pathlib import Path
import argparse
import gzip
import json
import shutil
from check_atlas_lock import CUBE, check
from bodyparts_migration import listed_films


def files():
    for path in CUBE.rglob('*'):
        if not path.is_file() or path.suffix == '.meta':
            continue
        rel = path.relative_to(CUBE)
        if rel.parts[0] == 'cellular':
            if path.name in {'perf.tsv', 'perf-draws.tsv', 'sim-keys.json'}:
                continue  # desktop instrumentation and simulation test fixtures only
            if rel == Path('cellular/apk-films.json') or path.suffix == '.acm':
                raise ValueError(f'Split distribution metadata in full source tree: {rel}')
            if path.suffix == '.gz':
                # The Quest reader strips .gz and detects gzip by signature. Giving
                # Gradle the final .bin name avoids expanding it in the package.
                if not path.name.endswith('.bin.gz') or path.with_suffix('').exists():
                    raise ValueError(f'Unexpected or ambiguous gzip file {rel}')
                rel = rel.with_suffix('')
        yield path, rel


def stage(project):
    project = project.resolve()
    dest = project/'Assets/StreamingAssets'
    if dest.exists() or not (project/'ProjectSettings/ProjectVersion.txt').is_file():
        raise ValueError('Use a new Android project copy without StreamingAssets')
    # Reusing a prior split export can silently restore apk-films.json, or give
    # Gradle both meshes.bin.gz and meshes.bin at the same target path.
    if any((project/'Library/Bee/Android/Prj').glob('*/Gradle/unityLibrary/src/main/assets')):
        raise ValueError('Use a fresh Android project copy without previous Gradle exports')
    resources = project/'Assets/Resources'
    if any(resources.glob('AnatomyCubeAddon*.json')):
        raise ValueError('Exclude the obsolete download and size tables when copying the project')
    settings = resources/'DevAgentSettings.asset'
    if settings.exists() and any(line.strip().startswith('accessToken:') and
                                 line.partition(':')[2].strip() not in ('', "''", '""')
                                 for line in settings.read_text().splitlines()):
        raise ValueError('Use a project copy with empty development credentials')
    check(CUBE)
    keys = set(listed_films())
    entries = json.loads((CUBE/'cellular/catalogue.json').read_text())['films']
    if not keys or keys != {item['id'] for item in entries}:
        raise ValueError('Film catalogue mismatch')
    for key in keys:
        if not (CUBE/'cellular'/key/'film.json').is_file():
            raise ValueError('Missing film: ' + key)
    items = list(files())
    if len({rel for _, rel in items}) != len(items):
        raise ValueError('Duplicate target filename')
    dest.mkdir()
    for path in (CUBE, CUBE.parent/'DATA-LICENSES.md'):
        if path.is_file():
            shutil.copy2(path, dest/path.name)
        shutil.copy2(str(path)+'.meta', dest/(path.name+'.meta'))
    size = 0
    for src, rel in items:
        target = dest/CUBE.name/rel
        target.parent.mkdir(exist_ok=True, parents=True)
        if src.suffix == '.gz':
            with gzip.open(src, 'rb') as f:
                while f.read(1024 * 1024):
                    pass
        shutil.copy2(src,target)
        size += src.stat().st_size
        meta = Path(str(src)+'.meta')
        if meta.is_file():
            shutil.copy2(meta, str(target)+'.meta')
    for path in CUBE.rglob('*.meta'):
        if path.with_suffix('').is_dir():
            target = dest/CUBE.name/path.relative_to(CUBE)
            if target.parent.is_dir():
                shutil.copy2(path,target)
    check(dest/CUBE.name)
    print(f'{len(keys)} embedded films, {len(items)} runtime files, {size} bytes')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('project', type=Path)
    stage(parser.parse_args().project)
