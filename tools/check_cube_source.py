"""Offline checks for a source checkout. No Unity, network or model files needed."""
import ast
import json
import re
from check_atlas_lock import manifest as atlas_manifest
from bodyparts_migration import routing
from hormone_lessons import lessons, speeds, ROOT
from treatment_lessons import lessons as treatments


def require(condition, message):
    if not condition:
        raise ValueError(message)


def main():
    directory = ROOT / 'unity/Assets/Anatomy/Scripts'
    pins = atlas_manifest()
    require(sum(name.endswith('.chk') for name in pins) == 32, 'Missing atlas banks')
    build = (ROOT / 'unity/Assets/ServerBuild/Editor/ServerBuild.cs').read_text()
    require('CubeAtlasLock.Verify(' in build, 'Missing build-time atlas verification')
    credits = (directory / 'AnatomyCubeExtras.cs').read_text()
    for credit in ('7 Aug 2026', 'ee50ea9f', 'Kousaku Okubo', 'CC BY-SA 2.1 Japan',
                   'Winkler', 'CC BY-SA 3.0', 'HuBMAP', 'CC BY 4.0',
                   'BodyParts3D, © The Database Center for Life Science licensed under CC Attribution 4.0 International'):
        require(credit in credits, 'Missing model credit ' + credit)
    catalogue = ast.parse((ROOT / 'tools/film_catalogue.py').read_text())
    listed = next(ast.literal_eval(n.value) for n in catalogue.body
                  if isinstance(n, ast.Assign) and getattr(n.targets[0], 'id', '') == 'LISTED')
    cellular = (directory / 'AnatomyCubeCellular.cs').read_text()
    constants = cellular + (directory / 'AnatomyCubeModules.cs').read_text()
    table = cellular.split('string[] CellListed = {', 1)[1].split('};', 1)[0]
    runtime = []
    for value in table.split(','):
        entry = value.strip()
        if entry:
            runtime.append(entry.strip('"') if entry.startswith('"') else
                           re.search(r'\b' + re.escape(entry) + r'\s*=\s*"([^"]+)"', constants)[1])
    require(len(runtime) == len(set(runtime)) and set(runtime) == listed,
            'Film IDs must be unique and match the authored catalogue')
    routes, groups, held = routing()
    targets = {prefix + row[0]: {organ for _, match, _ in row[-1] for organ in match.split('|')}
               for prefix, library in (('hormone-', lessons), ('care-', treatments)) for row in library}
    require(routes <= targets.keys() and not routes & held, 'Invalid BP3D lesson list')
    for key in routes:
        require(targets[key] <= groups.keys(), 'Unbound BP3D cue in ' + key)
    for library in (lessons, treatments):
        require(len({row[0] for row in library}) == len(library), 'Duplicate lesson ID')
        for key, *_, steps in library:
            require(len(steps) == 5, f'{key} needs five steps')
            require(all(organ and caption and caption.isascii() and len(caption) <= 160
                        for _, organ, caption in steps), f'Invalid cue in {key}')
    story = (directory / 'AnatomyCubeStory.cs').read_text()
    sites = (directory / 'TreatmentCutaway.cs').read_text()
    for key, name, *_ in treatments:
        require(len(name) <= 20, f'Treatment label too long for {key}')
        require(f'"care-{key}"' in sites or f'"care-{key}"' in story,
                f'Missing in-body animation for {key}')
    packages = ROOT / 'unity/Packages'
    manifest = json.loads((packages / 'manifest.json').read_text())['dependencies']
    lock = json.loads((packages / 'packages-lock.json').read_text())['dependencies']
    for name, version in manifest.items():
        require(lock[name]['version'] == version, f'Check package lock for {name}')
    cues = sum(len(row[-1]) for row in lessons + treatments)
    print(f'{len(runtime)} films, {len(lessons)} hormone lessons, {len(treatments)} treatment lessons, {cues} cues, '
          f'{cues * len(speeds)} expected clips, {len(manifest)} direct packages')


if __name__ == '__main__':
    main()
