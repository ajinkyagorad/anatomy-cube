"""Offline checks for a source checkout. No Unity, network or model files needed."""
import ast
import json
import re
from pathlib import Path
from hormone_lessons import lessons, speeds, ROOT


def require(condition, message):
    if not condition:
        raise ValueError(message)


def main():
    directory = ROOT / 'unity/Assets/Anatomy/Scripts'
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
    require(len({row[0] for row in lessons}) == len(lessons), 'Duplicate hormone lesson')
    require(all(len(row[-1]) == 5 for row in lessons), 'Each hormone lesson needs five steps')
    for key, *_, steps in lessons:
        require(all(organ and caption for _, organ, caption in steps), f'Missing cue in {key}')
    packages = ROOT / 'unity/Packages'
    manifest = json.loads((packages / 'manifest.json').read_text())['dependencies']
    lock = json.loads((packages / 'packages-lock.json').read_text())['dependencies']
    for name, version in manifest.items():
        require(lock[name]['version'] == version, f'Check package lock for {name}')
    cues = sum(len(row[-1]) for row in lessons)
    print(f'{len(runtime)} films, {len(lessons)} hormone lessons, {cues} cues, '
          f'{cues * len(speeds)} expected clips, {len(manifest)} direct packages')


if __name__ == '__main__':
    main()
